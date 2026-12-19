using System.Collections.Concurrent;
namespace Luma;

sealed partial class VoiceGuard {
    internal float[][] WakeExamples()=>names.Select(n=>n.ToArray()).ToArray();
}

// A private 1.5 s ring and a small classifier. Only a second acoustic
// observation can promote a score. The result is a sample position, never text.
sealed class FastProbe : IDisposable {
    readonly EvaDetector net;
    readonly float[] ring=new float[24000];
    readonly LiveWake kws=new(.15f);
    readonly float[][] examples;
    readonly float radius;
    readonly bool home;
    int used,pending,delay,lockout;
    float confidence;
    int edgeDelay,nearLife,nearGap,recentStrong,recentSpeech;
    NoiseFilter? edgeFilter;
    bool allowFilter;
    internal float EdgeScore {get;private set;}=2;
    // A soft isolated name can disappear before the neural gate fires.
    // On a falling edge, compare a level-balanced copy directly with the
    // enrolled pronunciation. Do not change the command or speaker audio.
    bool PersonalEdge(int elapsed,bool playback){
        edgeDelay=Math.Max(0,edgeDelay-elapsed);
        nearLife=Math.Max(0,nearLife-elapsed);
        nearGap=Math.Max(0,nearGap-elapsed);
        if(playback){nearLife=nearGap=0;return false;}
        if(used<6400||edgeDelay>0)return false;
        int n=Math.Min(used,20800)/320;
        Span<float> energy=stackalloc float[n];
        float peak=0;
        for(int i=0;i<n;i++){
            int a=used-(n-i)*320;
            float e=0;
            for(int j=a;j<a+320;j++)e+=ring[j]*ring[j];
            peak=Math.Max(peak,energy[i]=e/320);
        }
        // Require speech contrast relative to the recent noise, not just gain.
        if(peak<1e-8f||Math.Max(energy[^1],energy[^2])>peak*.025f)return false;
        float bed=Math.Max(energy[^1],energy[^2]);
        float gate=Math.Max(peak*.009f,bed*4);
        int a0=0,b=n;
        while(a0<b&&energy[a0]<gate)a0++;
        while(b>a0&&energy[b-1]<gate)b--;
        if(b-a0<9||n-b<4||n-b>10||b-a0>55)return false;
        edgeDelay=1920;
        var copy=ring[Math.Max(0,used-(n-a0+3)*320)..used];
        try{
            float top=copy.Max(Math.Abs);
            if(top<.00028f)return false;
            float scale=Math.Min(320,.15f/top);
            for(int i=0;i<copy.Length;i++)copy[i]*=scale;
            float distance;
            bool phonetic=false;
            if(top<.015f&&allowFilter){
                var padded=new float[copy.Length+4800];
                copy.CopyTo(padded,1600);
                float[]? clean=null;
                try{
                    edgeFilter??=new NoiseFilter();
                    edgeFilter.Reset();
                    clean=edgeFilter.Run(padded);
                    distance=PersonalWake.Score(examples,clean);
                    if(distance>.105f&&distance<=.185f)phonetic=kws.Isolated(clean);
                }catch(Exception){
                    allowFilter=false;
                    return false;
                }finally{if(clean!=null)Array.Clear(clean);Array.Clear(padded);}
            }else distance=PersonalWake.Score(examples,copy);
            EdgeScore=Math.Min(EdgeScore,distance);
            Nearest=Math.Min(Nearest,distance);
            bool second=nearLife>0&&nearGap==0;
            // With no phonetic support require a very close pronunciation.
            // A strong recent two-frame hit can corroborate a very quiet name.
            float threshold=top>=.015f||recentSpeech==0?.085f:recentStrong>0?.155f:.105f;
            if(distance<=threshold||phonetic||second&&distance<=threshold+.035f)return true;
            if(distance<=threshold+.04f&&nearGap==0){
                nearLife=Utterances.RetryMs*16;nearGap=8000;
            }
            return false;
        }finally{Array.Clear(copy);}
    }
    internal FastProbe(EvaDetector model,float[][] names,float limit,bool home=true,bool denoise=true){
        this.home=home;allowFilter=denoise;
        net=model;examples=names;radius=limit;
    }
    internal void Reset(){
        EdgeScore=2;recentSpeech=recentStrong=edgeDelay=nearLife=nearGap=used=pending=delay=lockout=0;net.Reset();confidence=0;Nearest=2;Array.Clear(ring);
    }
    internal float Nearest { get; private set; }=2;
    // In a playback mix the background often fills the margins of the
    // template. Compare only the high-energy syllables with short margins.
    internal static float PlaybackDistance(float[] x,float[][] examples){
        int count=x.Length/320;
        Span<float> rms=stackalloc float[count];
        float top=0;
        for(int i=0;i<count;i++){
            float e=0;
            for(int j=320*i;j<320*(i+1);j++)e+=x[j]*x[j];
            top=Math.Max(top,rms[i]=e);
        }
        int a=0,b=count;
        while(a<b&&rms[a]<top*.045f)a++;
        while(b>a&&rms[b-1]<top*.045f)b--;
        if(b-a<8)return 2;
        var cropped=x[Math.Max(0,a*320-640)..Math.Min(x.Length,b*320+640)];
        try{return PersonalWake.Score(examples,cropped);}
        finally{Array.Clear(cropped);}
    }
    internal bool Push(float[] x,bool playback,bool rendering=false){
        int n=Math.Min(ring.Length,x.Length),keep=Math.Min(used,ring.Length-n);
        Array.Copy(ring,used-keep,ring,0,keep);
        Array.Copy(x,x.Length-n,ring,keep,n);used=n+keep;
        bool hint=net.Push(x);
        recentSpeech=playback||rendering?0:net.LastScore>=.28f?8000:Math.Max(0,recentSpeech-x.Length);
        recentStrong=playback||rendering?0:net.LastScore>=.95f?8000:Math.Max(0,recentStrong-x.Length);
        // Probe a lower-confidence pair of frames when we can check the
        // enrolled call. This threshold alone never opens the microphone turn.
        if(home&&examples.Length==3&&net.LastScore>=(playback?.70f:.28f))hint=true;
        lockout=Math.Max(0,lockout-x.Length);
        if(lockout>0)return false;
        if(home&&examples.Length==3&&PersonalEdge(x.Length,playback||rendering)){
            pending=nearLife=nearGap=recentSpeech=recentStrong=0;lockout=11200;return true;
        }
        if(hint&&pending==0){pending=3;delay=0;confidence=net.LastScore;}
        if(pending>0)confidence=Math.Max(confidence,net.LastScore);
        if(pending==0||(delay-=x.Length)>0||used<4800)return false;
        pending--;delay=1600;
        var tail=ring[Math.Max(0,used-15200)..used];
        try{
            float top=tail.Max(Math.Abs);
            if(top<.0005f)return false;
            if(top<.06f){
                float scale=Math.Min(home&&!playback&&!rendering?120:12,.06f/top);
                for(int i=0;i<tail.Length;i++)tail[i]*=scale;
            }
            var b=VoiceGuard.Bounds(tail);
            if(b.active<2240)return false;
            float distance=examples.Length==3?PersonalWake.Score(examples,tail):2;
            if(playback&&examples.Length==3)distance=Math.Min(distance,PlaybackDistance(tail,examples));
            Nearest=Math.Min(Nearest,distance);
            // Require a close template match or a second phonetic hit. Strong
            // noise-mixed candidates still need an enrolled pronunciation.
            bool personal=distance<=radius || playback&&confidence>=.94f&&distance<=.235f;
            if(home&&examples.Length==3){
                if(!playback&&confidence<.68f)personal&=distance<=.105f;
                if(confidence>=.68f)personal|=distance<=(playback?.14f:.15f);
                // A weak classifier plus an unrelated pronunciation (e.g.
                // sung syllables) cannot be promoted just by the general KWS.
                if(!personal&&confidence<EvaDetector.Threshold&&
                    (distance>.20f||confidence<.68f))return false;
            }
            if(!personal&&!kws.Isolated(tail))return false;
            // Do not admit a loudspeaker-only hit as a new independent wake.
            if(playback&&examples.Length==3&&!personal&&distance>.24f)return false;
            pending=nearLife=nearGap=recentSpeech=recentStrong=0;lockout=11200;
            return true;
        }finally{Array.Clear(tail);}
    }
    public void Dispose(){
        Reset();edgeFilter?.Dispose();foreach(var template in examples)Array.Clear(template);kws.Dispose();
    }
}

sealed class FastWake : IDisposable {
    internal readonly record struct Cue(int Generation,long End);
    sealed record Mark(Cue Sample);
    readonly BlockingCollection<(Cue at,float[] block,bool echo,bool rendering)> frames=new(30);
    readonly Action<Cue> light;
    readonly Func<int,bool> current;
    readonly CancellationTokenSource stop=new();
    readonly Task thread;
    Mark? latest;
    int retired;
    int loaded;
    internal bool Running=>Volatile.Read(ref retired)==0&&Volatile.Read(ref loaded)==1;
    internal FastWake(VoiceGuard? guard,Action<Cue> callback,Func<int,bool> isCurrent,bool home=true,bool denoise=true){
        current=isCurrent;light=callback;
        var examples=guard?.WakeExamples()??[];
        float limit=guard?.QuietNameLimit??.12f;
        thread=Task.Factory.StartNew(()=>Pump(examples,limit,home,denoise),CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }
    internal void Offer(Cue at,float[] data,bool echo,bool rendering=false){
        if(Volatile.Read(ref retired)!=0||data.Length==0)return;
        var copy=data.ToArray();
        // Keep the most recent 1.5 s even if model initialization is late.
        // On overload, discard an old frame. A gap resets temporal features.
        if(!frames.TryAdd((at,copy,echo,rendering))){
            if(frames.TryTake(out var oldest))Array.Clear(oldest.block);
            if(!frames.TryAdd((at,copy,echo,rendering)))Array.Clear(copy);
        }
        if(Volatile.Read(ref retired)!=0)while(frames.TryTake(out var abandoned))Array.Clear(abandoned.block);
    }
    void Pump(float[][] examples,float limit,bool home,bool denoise){
        try{
            if(EvaDetector.Load() is not {} net)return;
            using var probe=new FastProbe(net,examples,limit,home,denoise);
            Volatile.Write(ref loaded,1);
            Cue previous=new(-1,-1);
            foreach(var (at,block,echo,rendering) in frames.GetConsumingEnumerable(stop.Token)){
                try{
                    if(!current(at.Generation)){previous=new(-1,-1);continue;}
                    if(at.Generation!=previous.Generation||at.End!=previous.End+block.Length)probe.Reset();
                    previous=at;
                    if(!probe.Push(block,echo,rendering)||stop.IsCancellationRequested||!current(at.Generation))continue;
                    Volatile.Write(ref latest,new(at));
                    if(frames.Count<=5)light(at);
                }finally{Array.Clear(block);}
            }
        }catch(OperationCanceledException){}
        catch(Exception){/* The original detector remains available. */}
        finally{
            Interlocked.Exchange(ref retired,1);
            foreach(var v in examples)Array.Clear(v);
            while(frames.TryTake(out var item))Array.Clear(item.block);
        }
    }
    internal bool Take(Cue position){
        var m=Volatile.Read(ref latest);
        if(m==null||position.End<m.Sample.End)return false;
        if(m.Sample.Generation!=position.Generation&&current(m.Sample.Generation))return false;
        if(Interlocked.CompareExchange(ref latest,null,m)!=m)return false;
        return m.Sample.Generation==position.Generation&&position.End-m.Sample.End<=4000&&current(position.Generation);
    }
    public void Dispose(){
        Interlocked.Exchange(ref retired,1);stop.Cancel();
        // Wait on the decoder's worker, never the UI or the recording callback.
        thread.GetAwaiter().GetResult();stop.Dispose();Volatile.Write(ref latest,null);
    }
}
sealed partial class Utterances {
    bool fastConfirmed;
    // Keep continuous speech intact. Split only on a real valley at the end
    // of the name. The last 150 ms are retained as pre-roll for the next word.
    // A user reacting to the first light may only leave a short acoustic
    // gap. Search in 5 ms increments so a buffer boundary cannot hide it.
    // Keep every sample from the gap, including any new onset in this block.
    internal static bool HasCallGap(List<float> pcm,int at){
        const int frame=320, valley=3*frame;
        int stop=Math.Min(pcm.Count,at+3200);
        int start=Math.Max(at-960,frame);
        if(stop-start<valley)return false;
        double Power(int i){
            double e=0;
            for(int j=i;j<i+frame;j++)e+=pcm[j]*pcm[j];
            return e;
        }
        double peak=0;
        for(int i=start-frame;i>=Math.Max(0,at-16000);i-=frame)peak=Math.Max(peak,Power(i));
        if(peak<=.00012)return false;
        for(int i=start;i+valley<=stop;i+=80){
            double limit=peak*.012;
            if(Power(i)>=limit||Power(i+frame)>=limit||Power(i+frame*2)>=limit)continue;
            // Keep the existing long-pause path when there is no new onset.
            // A short gap counts only when the next syllable has arrived.
            for(int j=i+valley;j+frame<=pcm.Count;j+=80)
                if(Power(j)>=limit)return true;
            return false;
        }
        return false;
    }
    bool FastBoundary(bool cue){
        if(!CanDefer||sample!=null||freeCaption?.Invoke()==true)return false;
        if(cue&&!signalled&&audio.Count>=3200){
            firstWakeSample=Math.Max(0,audio.Count-19200);
            wakeAt=audio.Count;signalled=true;retryAt=retries=0;
            captions?.Reset();previewAt=wakeAt;LightNow();
        }
        if(cue&&signalled&&audio.Count-wakeAt<=7200)fastConfirmed=true;
        if(!fastConfirmed||!signalled||audio.Count-wakeAt>6400||audio.Count<6400)return false;
        if(HasCallGap(audio,wakeAt)){ListenAfterPause(wakeAt);return true;}
        int split=audio.Count-2880;
        if(split>wakeAt+800)return false;
        double peak=0,tail=0;
        for(int i=audio.Count-320;i>=Math.Max(0,audio.Count-16000);i-=320){
            double e=0;for(int j=i;j<i+320;j++)e+=audio[j]*audio[j];
            if(i>=split)tail=Math.Max(tail,e);else peak=Math.Max(peak,e);
        }
        if(peak<=.00012||tail>peak*(playback?.04:.011))return false;
        ListenAfterPause();return true;
    }
}
