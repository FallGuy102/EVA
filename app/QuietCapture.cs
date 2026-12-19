using SherpaOnnx;

namespace Luma;

// Supervised basic calibration. The user supplies the label. An acoustic
// phrase boundary and speech check replace the old pronunciation gate.
// This decoder is never used for ordinary listening or authorizing actions.
sealed class QuietCapture : IDisposable {
    readonly VoiceActivityDetector vad;
    readonly float[] clip=new float[35200];
    const int Pre=2400, Pause=4800;
    int used,span,quiet;
    float peak,noise=.000018f;
    int stable;
    float previous;
    bool waitQuiet;
    public string Status {get;private set;}="";
    internal QuietCapture(){
        var cfg=new VadModelConfig();
        cfg.SileroVad.Model=Path.Combine(Sys.Runtime,"silero_vad.onnx");
        cfg.SileroVad.WindowSize=512;cfg.SileroVad.Threshold=.23f;
        cfg.SileroVad.MinSpeechDuration=.08f;cfg.SileroVad.MinSilenceDuration=.16f;
        cfg.SileroVad.MaxSpeechDuration=3;
        cfg.SampleRate=16000;cfg.NumThreads=1;cfg.Provider="cpu";
        vad=new VoiceActivityDetector(cfg,4);
    }
    void Reset(){
        used=span=quiet=0;peak=0;Array.Clear(clip);vad.Reset();
    }
    internal float[]? Push(float[] frame){
        if(frame.Length==0)return null;
        float sum=0,squares=0;
        foreach(float x in frame){sum+=x;squares+=x*x;}
        float mean=sum/frame.Length;
        float rms=MathF.Sqrt(Math.Max(0,squares/frame.Length-mean*mean));
        // A steady fan or low electronic tone should not hold the phrase open.
        stable=previous>0&&rms>=previous*.86f&&rms<=previous*1.16f?stable+1:0;
        previous=rms;
        if(stable>=5)noise=Math.Max(noise,rms);
        float gate=Math.Max(.000075f,noise*2.7f);
        if(waitQuiet){
            quiet=rms<Math.Max(gate,peak*.15f)?quiet+frame.Length:0;
            if(quiet>=2400){waitQuiet=false;Reset();}
            else noise=Math.Min(.012f,.94f*noise+.06f*rms);
            return null;
        }
        if(stable>=5&&span<=4800&&rms>=.000075f){
            Reset();Status="检测到持续底噪 · 正在听人声";return null;
        }
        if(used+frame.Length>clip.Length){
            Status="声音持续太久 · 停一下，再单说一次伊娃";
            waitQuiet=true;quiet=0;return null;
        }
        frame.CopyTo(clip,used);used+=frame.Length;
        if(span==0&&rms<gate){
            noise=rms<noise*.30f?.55f*noise+.45f*rms:.92f*noise+.08f*rms;
            if(used>Pre){Array.Copy(clip,used-Pre,clip,0,Pre);used=Pre;}
            return null;
        }
        span+=frame.Length;peak=Math.Max(peak,rms);
        quiet=rms<Math.Max(gate,peak*.09f)?quiet+frame.Length:0;
        Status=quiet>0?"听到声音 · 正在检查":"收到声音 · 请说完后停一下";
        if(quiet<Pause)return null;
        try{
            if(span-quiet<1600){Status="声音太短 · 请完整说一次伊娃";return null;}
            var part=new float[used+6400];
            try{
                Array.Copy(clip,0,part,3200,used);
                float scale=Math.Min(512f,.45f/Math.Max(.00001f,part.Max(Math.Abs)));
                for(int i=0;i<part.Length;i++)part[i]*=scale;
                var (a,b,active)=VoiceGuard.Bounds(part,.008f);
                if(active<2240){Status="声音太短或太轻 · 请靠近一点";return null;}
                if(b-a>26000){Status="声音太长 · 每次只说一声伊娃";return null;}
                vad.AcceptWaveform(part);
                if(vad.IsEmpty()&&!vad.IsSpeechDetected()){
                    Status="收到声音 · 没辨出人声，请再说一次";return null;
                }
                var item=FieldCalls.Features(part);
                if(!FieldCalls.Valid(item)){Array.Clear(item);item=PersonalWake.Describe(part,.008f);}
                if(!FieldCalls.Valid(item)){
                    Array.Clear(item);Status="没收全 · 请再说一次伊娃";return null;
                }
                Status="已录入";return item;
            }finally{Array.Clear(part);}
        }finally{Reset();}
    }
    public void Dispose(){Array.Clear(clip);vad.Dispose();}
}

sealed class CaptureMeter {
    internal volatile float Level;
    internal volatile string Detail="";
    long last,heard;
    internal void Update(float[] input){
        float power=0;
        foreach(float x in input)power+=x*x;
        float rms=MathF.Sqrt(power/Math.Max(1,input.Length));
        var now=Environment.TickCount64;
        float amplitude=Math.Clamp((20*MathF.Log10(MathF.Max(1e-6f,rms))+88)/68,0,1);
        Level=Math.Max(amplitude,Level*.76f);
        if(rms>.000075f)Interlocked.Exchange(ref heard,now);
        Interlocked.Exchange(ref last,now);
    }
    internal (float level,string label) Read(bool music){
        long now=Environment.TickCount64,t=Interlocked.Read(ref last);
        if(t==0)return (0,"正在打开麦克风…");
        if(now-t>1200)return (0,"没有收到音频 · 请检查输入设备");
        var detail=Detail;
        bool audible=now-Interlocked.Read(ref heard)<380;
        if(music)return (Level,audible?"收到声音 · 正在找伊娃":"麦克风已开 · 等待声音");
        if(detail!=""&&detail!="已录入")return (Level,detail);
        return (Level,audible?"收到声音 · 正在检测":"麦克风已开 · 等待声音");
    }
}
