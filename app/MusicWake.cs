namespace Luma;

// Reuse the live denoiser output. Playback can mask a call in the raw
// signal, while strong filtering can make other words sound like it.
// Require the two streams to agree in time and check the enrolled call.
sealed class MusicWake : IDisposable {
    readonly EvaDetector raw,clean;
    readonly float[][] patterns;
    internal bool Standalone {get;private set;}
    NameCapture? enrolled;
    int alignedFrames,awaiting,cooldown;
    readonly float[] scene=new float[25600];
    // Isolate only a short utterance at a drop in energy. Weak music matches
    // are proposals. The local decoder can confirm a name, never a command.
    bool CheckCall(float[] frame,SpeechEnhancer recognizer,bool hint){
        int n=Math.Min(frame.Length,scene.Length);
        Array.Copy(scene,n,scene,0,scene.Length-n);
        Array.Copy(frame,frame.Length-n,scene,scene.Length-n,n);
        awaiting=hint?8000:Math.Max(0,awaiting-n);
        cooldown=Math.Max(0,cooldown-n);
        if(n==0||alignedFrames<4800||(cooldown>0&&!hint)||!recognizer.Shared)return false;
        Span<float> e=stackalloc float[80];
        float top=0;
        for(int i=0;i<80;i++){
            float p=0;for(int j=320*i;j<320*(i+1);j++)p+=scene[j]*scene[j];
            top=Math.Max(top,e[i]=p);
        }
        if(top<.00012f||e[79]+e[78]>top*.05f)return false;
        int a=0,b=80;
        while(a<b&&e[a]<top*.007f)a++;
        while(b>a&&e[b-1]<top*.007f)b--;
        if(b-a<8||b-a>63||80-b<6||80-b>22)return false;
        int start=Math.Max(a*320-1280,0),end=Math.Min(b*320+1280,scene.Length);
        var clip=new float[end-start+9600];
        try{
            Array.Copy(scene,start,clip,3200,end-start);
            float gain=Math.Min(180,.32f/Math.Max(.0005f,clip.Max(Math.Abs)));
            for(int j=0;j<clip.Length;j++)clip[j]*=gain;
            if(awaiting==0){
                var item=PersonalWake.Describe(clip,.005f);
                try{
                    if(!FieldCalls.Valid(item)||patterns.Min(p=>PersonalWake.Distance(p,item))>.52f)return false;
                }finally{Array.Clear(item);}
            }
            cooldown=12000;
            // A short personal match followed by quiet is sufficient for listening.
            // No text from this path can enter the command stream.
            if(awaiting>0&&(b-a<=38||b-a<=56&&80-b>=8))return true;
            string r=recognizer.Dictate(clip);
            return DotWake.Bare(r)||DotWake.NearCall(r);
        }finally{Array.Clear(clip);}
    }
    readonly float limit;
    readonly float[] history=new float[15200];
    int used,rawAge,cleanAge,lockout,sourceAge;
    MusicWake(EvaDetector first,EvaDetector second,float[][] samples,float radius){
        raw=first;clean=second;patterns=samples;limit=Math.Min(.17f,radius+.05f);
    }
    internal static MusicWake? Create(float[][] samples,float radius){
        if(samples.Length==3&&EvaDetector.Load() is {} a&&EvaDetector.Load() is {} b)
            return new MusicWake(a,b,samples,radius);
        foreach(var p in samples)Array.Clear(p);
        return null;
    }
    internal void Reset(){
        Standalone=false;used=rawAge=cleanAge=lockout=sourceAge=0;
        Array.Clear(history);raw.Reset();clean.Reset();
        enrolled?.Restart();alignedFrames=awaiting=cooldown=0;Array.Clear(scene);
    }
    internal bool Push(float[] input,float[] output,float mic=-1,bool aligned=false,FieldCalls? personal=null,WakeTrace? trace=null,bool filtered=true,SpeechEnhancer? recognizer=null){
        Standalone=false;
        int n=Math.Min(output.Length,history.Length),keep=Math.Min(used,history.Length-n);
        Array.Copy(history,used-keep,history,0,keep);
        Array.Copy(output,output.Length-n,history,keep,n);used=n+keep;
        raw.Push(input);clean.Push(output);
        trace?.Paths(mic,raw.LastScore,filtered?clean.LastScore:-1);
        sourceAge=aligned&&mic>=.92f?4800:!aligned||mic<0?0:Math.Max(0,sourceAge-input.Length);
        rawAge=raw.LastScore>=.89f?6400:Math.Max(0,rawAge-input.Length);
        cleanAge=clean.LastScore>=.90f?4800:Math.Max(0,cleanAge-input.Length);
        lockout=Math.Max(0,lockout-input.Length);
        // A matched render reference separates the user's voice from the
        // computer's song. Do not feed unaligned audio to the extra path.
        if(aligned&&personal!=null&&filtered&&lockout==0&&recognizer!=null){
            enrolled??=new NameCapture([..patterns.Take(2).Select(x=>x.ToArray()),..personal.CopyCalls()],int.MaxValue,true);
            alignedFrames+=input.Length;
            if(CheckCall(output,recognizer,enrolled.Heard(output))){
                trace?.Light("外放复听");Standalone=true;lockout=11200;
                return true;
            }
        }else if(alignedFrames!=0){enrolled?.Restart();alignedFrames=awaiting=cooldown=0;Array.Clear(scene);}
        bool classic=filtered&&rawAge>0&&cleanAge>0;
        bool support=sourceAge>0&&(rawAge>0||filtered&&cleanAge>0);
        if(lockout>0||(!classic&&!support)||used<4800||output.Length==0)return false;
        var tail=history[..used];
        try{
            float distance=Math.Min(PersonalWake.Score(patterns,tail),FastProbe.PlaybackDistance(tail,patterns));
            trace?.Distance(distance);
            bool learned=personal?.Match(tail)==true;
            if(learned)trace?.Personal();
            if(!learned&&distance>(classic?limit:Math.Min(.145f,limit)))return false;
            trace?.Light(classic?"双路命中":"原声辅助");
            lockout=11200;sourceAge=rawAge=cleanAge=0;
            return true;
        }finally{Array.Clear(tail);}
    }
    public void Dispose(){
        Reset();enrolled?.Dispose();foreach(var p in patterns)Array.Clear(p);
    }
}
