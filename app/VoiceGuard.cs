using SherpaOnnx;
using System.Security.Cryptography;

namespace Luma;

sealed class NoiseFilter : IDisposable {
    readonly OnlineSpeechDenoiser model;
    public NoiseFilter(){
        var path=Path.Combine(Sys.Runtime,"gtcrn_simple.onnx");
        if(!File.Exists(path))throw new FileNotFoundException("未找到实时降噪模型，请先关闭降噪");
        var config=new OnlineSpeechDenoiserConfig();
        config.Model.Gtcrn.Model=path;
        config.Model.Provider="cpu";config.Model.NumThreads=1;
        model=new(config);
        if(model.SampleRate!=16000)throw new InvalidDataException("降噪模型采样率错误");
    }
    public float[] Run(float[] input){
        var audio=model.Run(input,16000);
        try{return audio?.Samples??[];}
        finally{audio?.Dispose();}
    }
    public void Reset()=>model.Reset();
    public void Dispose()=>model.Dispose();
}

sealed partial class VoiceGuard : IDisposable {
    const string FileName="3dspeaker_speech_campplus_sv_zh_en_16k-common_advanced.onnx";
    static readonly byte[] Purpose=Encoding.UTF8.GetBytes("DOT speaker v1 "+FileName);
    public static string ProfilePath=>Path.Combine(Sys.Home,"preferences","speaker.bin");
    public static bool Enrolled=>File.Exists(ProfilePath);
    readonly SpeakerEmbeddingExtractor extractor;
    readonly float[]? enrolled;
    public VoiceGuard(bool verify,byte[]? sealedTest=null,bool trainingPair=false,FieldCalls? testField=null){
        string path=Path.Combine(Sys.Runtime,FileName);
        if(!File.Exists(path))throw new FileNotFoundException("缺少本地声纹模型");
        extractor=new(new SpeakerEmbeddingExtractorConfig{Model=path,Provider="cpu",NumThreads=2});
        try{
            if(verify){
                var data=sealedTest??File.ReadAllBytes(ProfilePath);
                if(data.AsSpan().StartsWith(Header)){
                    second=CreateSecond();
                    (references,names)=ReadPair(data,extractor.Dim,second.Dim);
                    Field=sealedTest==null?FieldCalls.Load(FieldCalls.FileName,data):testField;
                    QuietNameLimit=Math.Clamp(PersonalWake.Distance(names[0],names[1])+.025f,.085f,.12f);
                    enrolled=Average(references.Select(r=>r.Cam).ToList());
                    secondaryCenter=Average(references.Select(r=>r.Er).ToList());
                }else enrolled=Unseal(data,extractor.Dim);
            }else if(trainingPair)second=CreateSecond();
        }catch{
            second?.Dispose();extractor.Dispose();
            if(trainingPair)throw;
            throw new InvalidDataException("声纹无法读取，已阻止收音，请重新录入或移除");
        }
    }
    internal static byte[] Seal(float[] vector){
        var bytes=MemoryMarshal.AsBytes(vector.AsSpan()).ToArray();
        try{return ProtectedData.Protect(bytes,Purpose,DataProtectionScope.CurrentUser);}
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    internal static float[] Unseal(byte[] cipher,int dim){
        var data=ProtectedData.Unprotect(cipher,Purpose,DataProtectionScope.CurrentUser);
        try{
            if(data.Length!=dim*sizeof(float))throw new InvalidDataException();
            return Unit(MemoryMarshal.Cast<byte,float>(data).ToArray());
        }finally{CryptographicOperations.ZeroMemory(data);}
    }
    public static void Save(List<Reference> vectors,List<float[]> patterns){
        var data=SealPair(vectors,patterns);
        string file=ProfilePath,temp=file+".new";
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        try{
            File.WriteAllBytes(temp,data);
            File.Move(temp,file,true);
            // Old features are also bound to the previous encrypted profile.
            try{File.Delete(FieldCalls.FileName);}catch(IOException){}catch(UnauthorizedAccessException){}
        }finally{Array.Clear(data);if(File.Exists(temp))File.Delete(temp);}
    }
    static float[] Unit(float[] x){
        float norm=MathF.Sqrt(x.Sum(v=>v*v));
        if(!float.IsFinite(norm)||norm<1e-6f)throw new InvalidDataException("没有收到清晰的说话声");
        for(int i=0;i<x.Length;i++)x[i]/=norm;
        return x;
    }
    internal static float[] Average(List<float[]> examples){
        var mean=new float[examples[0].Length];
        foreach(var x in examples)
            for(int i=0;i<mean.Length;i++)mean[i]+=x[i];
        return Unit(mean);
    }
    internal static double Similarity(float[] a,float[] b){
        if(a.Length!=b.Length||a.Length==0)return -1;
        double score=0;for(int i=0;i<a.Length;i++)score+=a[i]*b[i];
        return score;
    }
    // Trim the recognizer's look-back and trailing pause. Do not treat quiet padding as voice.
    internal static (int start,int end,int active) Bounds(float[] audio,float relativeFloor=.003f){
        const int frame=320;
        float max=0;
        var power=new float[audio.Length/frame];
        for(int j=0;j<power.Length;j++){
            float sum=0;
            for(int i=j*frame;i<(j+1)*frame;i++)sum+=audio[i]*audio[i];
            max=Math.Max(max,power[j]=sum/frame);
        }
        float floor=Math.Max(0.00000032f,max*relativeFloor);
        int start=power.Length,end=0,active=0;
        for(int j=0;j<power.Length;j++)if(power[j]>=floor){
            start=Math.Min(start,j);end=j+1;active+=frame;
        }
        return (Math.Max(0,(start-3)*frame),Math.Min(audio.Length,(end+3)*frame),active);
    }
    public float[] Extract(float[] audio,bool training=false){
        var (start,end,active)=Bounds(audio);
        if(active<(training?16000:2880)||end-start<(training?24000:4800))
            throw new InvalidDataException(training?"声音太短或太轻，请完整读出示例句":"语音太短，请把唤醒词和指令连起来说");
        if(training&&end-start>16000*12)throw new InvalidDataException("环境声音持续太久，请在安静处重试");
        return ExtractRange(audio,start,end);
    }
    float[] ExtractRange(float[] audio,int start,int end,SpeakerEmbeddingExtractor? model=null){
        var encoder=model??extractor;
        var data=audio[start..end];
        try{
            using var stream=encoder.CreateStream();
            stream.AcceptWaveform(16000,data);stream.InputFinished();
            if(!encoder.IsReady(stream))throw new InvalidDataException("说话时间不足");
            return Unit(encoder.Compute(stream));
        }finally{Array.Clear(data);}
    }
    internal static double Threshold(bool strict)=>strict?.53:.33;
    internal static bool Match(double score,bool strict)=>score>=Threshold(strict);
    double MeasureRange(float[] audio,int start,int end,int margin){
        var v=ExtractRange(audio,start-margin,end+margin);
        try{return Compare(v,audio,start-margin,end+margin);}finally{Array.Clear(v);}
    }
    // Only while answering or already awake. Use two real margins from the
    // current utterance, never another turn, duplicated sound or synthetic padding.
    internal bool VerifyReply(float[] audio,bool strict,out double score,out bool recovered){
        recovered=false;
        if(Verify(audio,strict,out score))return true;
        if(enrolled==null||score!=-1&&score<(strict?.35:.28))return false;
        var (start,end,active)=Bounds(audio);
        if(active<2240||active>8000||end-start>14080||start<1920||end+1920>audio.Length)return false;
        try{
            double a=MeasureRange(audio,start,end,960),b=MeasureRange(audio,start,end,1920);
            // Below 180 ms both padded views must still meet the old floor.
            double floor=active<2880?Math.Max(.40,Threshold(strict)):Threshold(strict);
            if(!(a>=floor&&b>=floor))return false;
            score=Math.Min(a,b);recovered=true;return true;
        }catch(InvalidDataException){return false;}
    }
    // Very short names give the speaker encoder less evidence. A weak
    // partial must wait for more speech. Full commands still require Match.
    internal static bool MayWake(double score,bool strict,float[] audio){
        if(strict)return Match(score,true);
        return score>=.30||score>=.28&&Bounds(audio).active>=8000;
    }
    public bool Verify(float[] audio,bool strict,out double score){
        score=-1;
        if(enrolled==null)return false;
        try{
            var (start,end,active)=Bounds(audio);
            if(active<2880||end-start<4800)return false;
            var vector=ExtractRange(audio,start,end);
            try{score=Compare(vector,audio,start,end);}
            finally{Array.Clear(vector);}
            return Match(score,strict);
        }catch(InvalidDataException){return false;}
    }
    public void Dispose(){
        Field?.Dispose();if(enrolled!=null)Array.Clear(enrolled);
        if(secondaryCenter!=null)Array.Clear(secondaryCenter);
        foreach(var vector in references)vector.Clear();
        foreach(var name in names)Array.Clear(name);
        second?.Dispose();
        extractor.Dispose();
    }
}
