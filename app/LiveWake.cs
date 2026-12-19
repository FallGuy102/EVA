using SherpaOnnx;

namespace Luma;

// Streaming phonetic detector. A hit is an early light only, never a command.
// R2T2 and the existing owner check still decide what the full utterance said.
sealed class LiveWake : IDisposable {
    internal const string Folder="sherpa-onnx-kws-zipformer-zh-en-3M-2025-12-20";
    static string FileAt(string file)=>Path.Combine(Sys.Runtime,Folder,file);
    const string Chunk="-epoch-13-avg-2-chunk-8-left-64";
    static readonly string[] Files=["encoder"+Chunk+".int8.onnx","decoder"+Chunk+".onnx","joiner"+Chunk+".int8.onnx","tokens.txt","eva.txt"];
    internal static bool Installed=>Files.All(file=>File.Exists(FileAt(file)));
    readonly KeywordSpotter spot;
    OnlineStream stream;
    OnlineStream? original;
    public LiveWake(float threshold=.20f){
        var cfg=new KeywordSpotterConfig();
        cfg.FeatConfig.SampleRate=16000;cfg.FeatConfig.FeatureDim=80;
        cfg.ModelConfig.Transducer.Encoder=FileAt(Files[0]);
        cfg.ModelConfig.Transducer.Decoder=FileAt(Files[1]);
        cfg.ModelConfig.Transducer.Joiner=FileAt(Files[2]);
        cfg.ModelConfig.Tokens=FileAt(Files[3]);
        cfg.ModelConfig.Provider="cpu";cfg.ModelConfig.NumThreads=1;
        cfg.KeywordsFile=FileAt(Files[4]);
        cfg.MaxActivePaths=8;cfg.NumTrailingBlanks=1;
        cfg.KeywordsScore=1.6f;cfg.KeywordsThreshold=threshold;
        spot=new KeywordSpotter(cfg);
        stream=spot.CreateStream();
    }
    public void Reset(){stream.Dispose();original?.Dispose();original=null;stream=spot.CreateStream();}
    public bool Push(float[] frame,float[]? raw=null){
        // Share one model. Keep a second short context at the caller's original
        // level so applying gain cannot mask a previously clear name.
        if(Detect(stream,frame))return true;
        if(raw==null){original?.Dispose();original=null;return false;}
        return Detect(original??=spot.CreateStream(),raw);
    }
    // A caller who pauses supplies no next syllable to advance the live
    // keyword decoder. Complete a separate short stream with silence.
    public bool Isolated(float[] samples){
        using var probe=spot.CreateStream();
        return Detect(probe,samples)||Detect(probe,new float[6400]);
    }
    // The distributed vocabulary groups yi-ba and yi-wan under @skip.
    // Only include them on a clipped, standalone, listen-only probe.
    internal bool IsolatedCall(float[] samples){
        using var probe=spot.CreateStream();
        if(Detect(probe,samples,true)||Detect(probe,new float[6400],true))return true;
        using var shifted=spot.CreateStream();
        Detect(shifted,new float[4800],true);
        return Detect(shifted,samples,true)||Detect(shifted,new float[6400],true);
    }
    bool Detect(OnlineStream stream,float[] frame,bool includeNear=false){
        stream.AcceptWaveform(16000,frame);
        bool hit=false;
        while(spot.IsReady(stream)){
            spot.Decode(stream);
            var word=spot.GetResult(stream).Keyword;
            if(!string.IsNullOrEmpty(word)){
                // Close-sounding distractors compete with the keyword but never fire.
                if(includeNear?word=="skip":word is "yiwa" or "aiwa" or "eva" or "heyeva")hit=true;
                spot.Reset(stream);
            }
        }
        return hit;
    }
    public void Dispose(){original?.Dispose();stream.Dispose();spot.Dispose();}
}
