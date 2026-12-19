using System.Numerics;

namespace Luma;

// Microphone and both render components are at 16 kHz. The render and recording endpoints have different
// clocks, so track alignment in samples, not by comparing callback arrival times.
sealed class EchoFilter {
    const int Frame=800, Window=3*Frame, MaxDelay=8000, Short=384, Long=2048, Lead=32;
    const int History=10*Frame,Size=MaxDelay+History+Long;
    int taps=Short,reflection=-1;
    bool extend;
    readonly float[] render=new float[Size], edges=new float[Size], voice=new float[Window];
    readonly float[] weights=new float[Long], predicted=new float[Frame];
    // Keep stereo differences. Speakers at unequal distances have different
    // impulse responses even when the microphone records a mono signal.
    readonly float[] side=new float[Size],sideEdges=new float[Size],sideWeights=new float[Long];
    // Adapt a second estimate without changing the signal heard by the ASR.
    // Promote it only on a later frame where its residual is smaller.
    readonly float[] trial=new float[Long],trialSide=new float[Long],estimate=new float[Frame];
    int lag,received,frames,weak;
    bool matched;
    float noiseFloor=1;
    int freeze;
    float previous;
    public void Reset(){
        Array.Clear(render);Array.Clear(edges);Array.Clear(voice);Array.Clear(residual);
        Array.Clear(weights);Array.Clear(predicted);
        Array.Clear(trial);Array.Clear(trialSide);Array.Clear(estimate);
        Array.Clear(side);Array.Clear(sideEdges);Array.Clear(sideWeights);
        lag=received=frames=weak=freeze=0;noiseFloor=1;previous=0;matched=false;
        taps=Short;reflection=-1;extend=false;
    }
    public void Append(ReadOnlySpan<float> samples,ReadOnlySpan<float> difference=default){
        int n=samples.Length;
        if(n==0)return;
        if(n>=Size){Reset();samples=samples[^Size..];n=Size;}
        side.AsSpan(n).CopyTo(side);sideEdges.AsSpan(n).CopyTo(sideEdges);
        if(difference.IsEmpty)side.AsSpan(Size-n).Clear();else difference[^n..].CopyTo(side.AsSpan(Size-n));
        for(int i=Size-n;i<Size;i++)sideEdges[i]=side[i]-(i>0?.89f*side[i-1]:0);
        render.AsSpan(n).CopyTo(render);
        edges.AsSpan(n).CopyTo(edges);
        samples.CopyTo(render.AsSpan(Size-n));
        for(int i=Size-n;i<Size;i++)edges[i]=render[i]-(i>0?.89f*render[i-1]:0);
        received=Math.Min(Size,received+n);
        lag+=n;
    }
    static float Dot(float[] x,int start,float[] y,int offset,int size){
        var sum=Vector<float>.Zero;
        int i=0;
        for(;i<=size-Vector<float>.Count;i+=Vector<float>.Count)
            sum+=new Vector<float>(x,start+i)*new Vector<float>(y,offset+i);
        float result=Vector.Sum(sum);
        for(;i<size;i++)result+=x[start+i]*y[offset+i];
        return result;
    }
    // Normalized correlation on first-order pre-emphasized audio is less
    // sensitive to periodic bass. Do the wide search only when acquiring lock.
    float Locate(int first,int last,out int best){
        best=first;
        int size=Math.Min(frames,3)*Frame;
        float energy=Dot(voice,Window-size,voice,Window-size,size);
        if(energy<.000003f||last<first)return 0;
        int left=Size-first-size;
        double power=Dot(edges,left,edges,left,size);
        float peak=0;
        for(int d=first;d<=last;d++,left--){
            if(power>.00001){
                float c=Dot(edges,left,voice,Window-size,size);
                float score=(float)(c*c/(energy*power));
                if(score>peak){peak=score;best=d;}
            }
            if(d<last)power+=(double)edges[left-1]*edges[left-1]-(double)edges[left+size-1]*edges[left+size-1];
        }
        return MathF.Sqrt(peak);
    }
    void Recenter(float[] response,int change){
        int n=Math.Abs(change);
        if(change>0){response.AsSpan(0,taps-n).CopyTo(response.AsSpan(n));response.AsSpan(0,n).Clear();}
        else{response.AsSpan(n,taps-n).CopyTo(response);response.AsSpan(taps-n,n).Clear();}
    }
    // Keep fast adaptation in a dry room. If the same delayed copy of
    // playback survives twice, learn it instead of repeatedly muting speech
    // over it. Grow toward the past, preserving the direct path's alignment.
    void ExtendRoom(){
        static void Grow(float[] response){
            response.AsSpan(0,Short).CopyTo(response.AsSpan(Long-Short));
            response.AsSpan(0,Long-Short).Clear();
        }
        Grow(weights);Grow(sideWeights);Grow(trial);Grow(trialSide);
        taps=Long;extend=false;
    }
    // Long responses need continuous excitation. On intermittent speech
    // the extra coefficients fit the gaps poorly and can leak words.
    bool SustainedPlayback(){
        int span=Math.Min(History,(received-lag)/Frame*Frame);
        if(span<2*Frame)return false;
        float low=float.MaxValue,high=0;
        for(int p=Size-lag-span;p<Size-lag;p+=Frame){
            float energy=Dot(render,p,render,p,Frame)+Dot(side,p,side,p,Frame);
            low=Math.Min(low,energy);high=Math.Max(high,energy);
        }
        return low*16>high;
    }
    // Even after the direct path is cancelled, a late reflection can
    // contain intelligible speech. Compare the remaining waveform with
    // delayed playback before VAD or automatic gain can amplify it.
    readonly float[] residual=new float[Frame];
    bool PlaybackResidual(float[] block,float direct){
        if(!matched||direct<.23f)return false;
        int first=Math.Max(0,lag-Lead),last=Math.Min(Math.Min(received,Size)-Frame,lag+1920);
        if(first>last)return false;
        residual[0]=0;
        for(int i=1;i<Frame;i++)residual[i]=block[i]-.89f*block[i-1];
        float energy=Dot(residual,0,residual,0,Frame);
        if(energy<.000001f)return false;
        bool Match(float[] reference){
            int p=Size-first-Frame;
            double power=Dot(reference,p,reference,p,Frame);
            for(int delay=first;delay<=last;delay++,p--){
                if(power>.00001){
                    float cross=Dot(reference,p,residual,0,Frame);
                    if(cross*cross>.20*energy*power){
                        int delayFromDirect=delay-lag;
                        if(taps==Short&&delayFromDirect>=Short-Lead){
                            if(Math.Abs(delayFromDirect-reflection)<=4&&SustainedPlayback())extend=true;
                            reflection=delayFromDirect;
                        }
                        return true;
                    }
                }
                if(delay<last)power+=(double)reference[p-1]*reference[p-1]-(double)reference[p+Frame-1]*reference[p+Frame-1];
            }
            return false;
        }
        return Match(edges)||Match(sideEdges);
    }
    public bool Process(float[] mic,bool preferVoice=false){
        if(mic.Length!=Frame){Reset();return false;}
        voice.AsSpan(Frame).CopyTo(voice);
        for(int i=0;i<Frame;i++){
            voice[Window-Frame+i]=mic[i]-.89f*previous;
            previous=mic[i];
        }
        lag-=Frame;frames++;
        int limit=Math.Min(MaxDelay,received-Math.Min(frames,3)*Frame/2);
        if(limit<Lead||Dot(mic,0,mic,0,Frame)<.00001f)return false;
        if(lag<Lead||lag>MaxDelay)matched=false;
        // Reacquire on the first audible frame, even after long silence.
        int best=0;
        float peak=matched?Locate(Math.Max(Lead,lag-10),Math.Min(limit,lag+10),out best):0;
        if(!matched||weak>=5||frames%20==0&&peak<.5f){
            float global=Locate(Lead,limit,out var found);
            if(global>.32f&&global>peak+.08f){best=found;peak=global;}
            weak=0;
        }
        if(!matched&&peak<.30f)return false;
        if(peak<.14f)weak++;else weak=0;
        if(!matched||peak>.36f&&best!=lag){
            int change=best-lag;
            if(!matched||Math.Abs(change)>Lead/2){
                Array.Clear(weights);Array.Clear(sideWeights);noiseFloor=1;freeze=0;
                int start=Size-best-Frame;
                float gain=Dot(render,start,mic,0,Frame)/(.00001f+Dot(render,start,render,start,Frame));
                taps=Short;reflection=-1;extend=false;
                weights[taps-1-Lead]=Math.Clamp(gain,-4,4);
                weights.CopyTo(trial,0);Array.Clear(trialSide);
            }
            // At a channel hand-off the nearest peak may shift by several samples.
            // Recenter both responses to preserve the same absolute sample positions.
            else{Recenter(weights,change);Recenter(sideWeights,change);Recenter(trial,change);Recenter(trialSide,change);}
            lag=best;matched=true;
        }
        if(extend)ExtendRoom();
        int begin=Size-lag-Frame-(taps-1-Lead);
        for(int i=0;i<Frame;i++)predicted[i]=Dot(render,begin+i,weights,0,taps)+Dot(side,begin+i,sideWeights,0,taps);
        float echo=Dot(predicted,0,predicted,0,Frame);
        float input=Dot(mic,0,mic,0,Frame);
        float shared=Dot(predicted,0,mic,0,Frame);
        for(int i=0;i<Frame;i++)estimate[i]=Dot(render,begin+i,trial,0,taps)+Dot(side,begin+i,trialSide,0,taps);
        float testEcho=Dot(estimate,0,estimate,0,Frame),testShared=Dot(estimate,0,mic,0,Frame);
        float loss=Math.Max(0,input+echo-2*shared),testLoss=Math.Max(0,input+testEcho-2*testShared);
        if(testLoss<loss*(freeze>0?.62f:.97f)&&testShared>0&&testShared*testShared>.25f*input*testEcho){
            trial.CopyTo(weights,0);trialSide.CopyTo(sideWeights,0);estimate.CopyTo(predicted,0);
            echo=testEcho;shared=testShared;
        }else if(!float.IsFinite(testLoss)||testLoss>loss*2+.0001f){
            weights.CopyTo(trial,0);sideWeights.CopyTo(trialSide,0);
        }
        // No acoustic coupling (e.g. headphones), silence or a wrong delay:
        // never feed the reference itself into an otherwise quiet microphone.
        if(echo<.000001f||shared<=0||shared*shared<.025f*input*echo){
            if(noiseFloor<.003f||!PlaybackResidual(mic,peak))return false;
            Array.Clear(mic);return true;
        }
        float ratio=Math.Clamp(shared/echo,0,1.3f);
        if(ratio is >.7f and <1.3f)ratio=1;
        float coherence=Math.Min(1,shared*shared/(input*echo));
        if(coherence>.35f){
            // Estimate small clock slips with a projection onto the local slope.
            float cross=0,energy=0;
            for(int j=1;j<Frame-1;j++){
                var slope=(predicted[j+1]-predicted[j-1])*.5f;
                cross+=(mic[j]-ratio*predicted[j])*slope;energy+=slope*slope;
            }
            var drift=Math.Clamp(cross/(energy+.00001f),-.65f,.65f);
            for(int j=1;j<Frame-1;j++)estimate[j]=predicted[j]+drift*(predicted[j+1]-predicted[j-1])*.5f;
            Array.Copy(estimate,1,predicted,1,Frame-2);
        }
        // Slow or stop learning during double talk. Adapt to the room on
        // playback-only frames; keep the near-end speaker out of the model.
        float adaptation=coherence>.94f?.42f:coherence>.7f?.38f:coherence>.34f?.16f:.05f;
        // Suppress residual room tails only when the predicted playback
        // explains almost all of the microphone energy in this frame.
        float fraction=1-coherence;
        // Preserve soft onsets once the predicted music accounts for almost
        // all of the input. Require a rise above the room's own residual.
        float onset=preferVoice?Math.Max(.00035f,noiseFloor*3.5f):Math.Max(.002f,noiseFloor*5);
        if(frames>12&&fraction>onset)freeze=preferVoice?4:3;
        noiseFloor=Math.Min(fraction,noiseFloor*1.12f+.0001f);
        float residualGain=Math.Clamp(fraction*100f,.1f,1);
        if(freeze>0){
            // Avoid tracking local speech after a clean echo estimate.
            if(noiseFloor<.01f&&coherence<.90f)adaptation=0;
            residualGain=1;freeze--;
        }
        // Learn from pre-emphasized samples, so that a loud bass note doesn't
        // dominate learning and leave higher-frequency sung words untouched.
        // Weight the direct acoustic paths more during adaptation. This helps
        // lock quickly on strongly correlated stereo vocals.
        int Direct=taps-64;
        // Refine the independent room model on playback-dominant blocks.
        // Never feed an updated fit back into the same block of microphone audio.
        const float directGain=4;
        int rounds=coherence>.55f&&freeze==0?3:1;
        for(int pass=0;pass<rounds;pass++){
            double norm=Dot(edges,begin,edges,begin,taps)+Dot(sideEdges,begin,sideEdges,begin,taps);
            double near=Dot(edges,begin+Direct,edges,begin+Direct,64)+Dot(sideEdges,begin+Direct,sideEdges,begin+Direct,64);
            for(int i=0;i<Frame;i++){
                int p=begin+i;
                float clean=mic[i]-ratio*predicted[i];
                if(adaptation>0&&norm>.00001){
                    float error=voice[Window-Frame+i]-Dot(edges,p,trial,0,taps)-Dot(sideEdges,p,trialSide,0,taps);
                    var gain=new Vector<float>((float)(adaptation*error/(norm+directGain*near+.0004)));
                    var fast=gain*(1+directGain);
                    for(int j=0;j<taps;j+=Vector<float>.Count){
                        var delta=j>=Direct?fast:gain;
                        var w=new Vector<float>(trial,j)+delta*new Vector<float>(edges,p+j);
                        w.CopyTo(trial,j);
                        var v=new Vector<float>(trialSide,j)+delta*new Vector<float>(sideEdges,p+j);
                        v.CopyTo(trialSide,j);
                    }
                }
                if(pass==0)mic[i]=Math.Clamp(clean*residualGain,-1,1);
                if(i+1<Frame){
                    near+=(double)edges[p+taps]*edges[p+taps]-(double)edges[p+Direct]*edges[p+Direct]
                        +(double)sideEdges[p+taps]*sideEdges[p+taps]-(double)sideEdges[p+Direct]*sideEdges[p+Direct];
                    norm+=(double)edges[p+taps]*edges[p+taps]-(double)edges[p]*edges[p]
                    +(double)sideEdges[p+taps]*sideEdges[p+taps]-(double)sideEdges[p]*sideEdges[p];
                }
            }
        }
        // Once the room estimate has converged, a sudden independent
        // signal is usually nearby speech. Do not mask it as a reflection.
        if(!(freeze>0&&noiseFloor<.003f)&&PlaybackResidual(mic,peak))Array.Clear(mic);
        if(!(Dot(weights,0,weights,0,taps)+Dot(sideWeights,0,sideWeights,0,taps)<64))matched=false;
        return true;
    }
}
