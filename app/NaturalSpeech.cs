using SherpaOnnx;
namespace Luma;

// Synthetic test fixtures only. No playback engine is attached to EVA.
static partial class Speaker {
    internal const string Package="kokoro-int8-multi-lang-v1_1";
    public static readonly int[] Voices=[12,3,60,66];
    internal static OfflineTts CreateNatural(){
        string F(string name)=>Path.Combine(Sys.Runtime,Package,name);
        foreach(var file in new[]{"model.int8.onnx","voices.bin","tokens.txt","lexicon-us-en.txt","lexicon-zh.txt"})
            if(!File.Exists(F(file)))throw new FileNotFoundException("未找到 Kokoro 语音包");
        var c=new OfflineTtsConfig();
        c.Model.Kokoro.Model=F("model.int8.onnx");c.Model.Kokoro.Voices=F("voices.bin");
        c.Model.Kokoro.Tokens=F("tokens.txt");
        c.Model.Kokoro.Lexicon=F("lexicon-us-en.txt")+","+F("lexicon-zh.txt");
        c.Model.NumThreads=4;c.Model.Provider="cpu";c.MaxNumSentences=1;
        c.RuleFsts=F("date-zh.fst")+","+F("number-zh.fst");
        return new OfflineTts(c);
    }
    internal static byte[] Render(OfflineTts model,int index,string message){
        string line=Regex.Replace(message,"https?://\\S+","链接").Replace(" · ","，").Replace("EVA","伊娃");
        var wave=model.Generate(line,1.02f,Voices[index]);
        try{
            if(wave.NumSamples<500)throw new InvalidDataException("朗读内容过短");
            float[] x=wave.Samples;
            var bytes=new byte[x.Length*2];
            for(int i=0;i<x.Length;i++)BitConverter.TryWriteBytes(bytes.AsSpan(i*2,2),(short)(Math.Clamp(x[i],-1f,1f)*31000));
            return bytes;
        }finally{wave.Dispose();}
    }
}
