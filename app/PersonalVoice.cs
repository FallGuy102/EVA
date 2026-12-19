using SherpaOnnx;
using System.Security.Cryptography;
namespace Luma;

sealed partial class VoiceGuard {
    internal const string SecondFile="3dspeaker_speech_eres2netv2_sv_zh-cn_16k-common.onnx";
    static readonly byte[] Header="EVA-SV2"u8.ToArray();
    readonly SpeakerEmbeddingExtractor? second;
    readonly Reference[] references=[];
    readonly float[]? secondaryCenter;
    readonly float[][] names=[];
    internal bool Personalized=>names.Length==3;
    // The enrolment includes two short calls and one longer greeting.
    // Compare voiced time to the caller's own pace, in 10 ms feature frames.
    internal bool LongerGreeting(int active){
        if(!Personalized||active<8000)return false;
        int meanShort=(names[0].Length+names[1].Length)/48;
        int longFrames=names[2].Length/24;
        return active>=meanShort*160*1.15 && active<=longFrames*160*1.25;
    }
    // Two very similar reference calls permit a tighter radius. Do not
    // use this rule for the speaker score or to authorize any action.
    internal float QuietNameLimit {get; private set;}=.12f;
    internal static bool HasPair {
        get{
            try{
                using var f=File.OpenRead(ProfilePath);
                Span<byte> header=stackalloc byte[Header.Length];
                return f.Read(header)==Header.Length&&header.SequenceEqual(Header);
            }catch{return false;}
        }
    }
    internal sealed record Reference(float[] Cam,float[] Er,float[] LowA,float[] LowB,float[] HighA,float[] HighB){
        internal float[][] Parts=>[Cam,Er,LowA,LowB,HighA,HighB];
        internal void Clear(){foreach(var v in Parts)Array.Clear(v);}
    }
    static SpeakerEmbeddingExtractor CreateSecond(){
        var path=Path.Combine(Sys.Runtime,SecondFile);
        if(!File.Exists(path))throw new FileNotFoundException("新声纹模型缺失，原声纹保留");
        return new(new SpeakerEmbeddingExtractorConfig{Model=path,Provider="cpu",NumThreads=2});
    }
    internal Reference Learn(float[] audio){
        if(second==null)throw new InvalidOperationException();
        var a=Extract(audio,true);
        var (start,end,_)=Bounds(audio);
        var b=ExtractRange(audio,start,end,second);
        // Generate two modest pitch/speed variations at enrollment only.
        // No incoming command can change the stored references.
        (float[] cam,float[] er) Variation(double scale){
            var x=new float[(int)((end-start-1)/scale)];
            try{
                for(int i=0;i<x.Length;i++){
                    double t=i*scale;
                    int k=start+(int)t;
                    x[i]=audio[k]+(audio[k+1]-audio[k])*(float)(t-(int)t);
                }
                return (ExtractRange(x,0,x.Length),ExtractRange(x,0,x.Length,second));
            }finally{Array.Clear(x);}
        }
        var lo=Variation(.94);var hi=Variation(1.06);
        return new(a,b,lo.cam,lo.er,hi.cam,hi.er);
    }
    internal static byte[] SealPair(List<Reference> refs,List<float[]> patterns){
        if(refs.Count!=3||patterns.Count!=3)throw new InvalidOperationException();
        using var buffer=new MemoryStream();
        using var w=new BinaryWriter(buffer);
        byte[] plain=[];
        try{
            foreach(var v in refs.SelectMany(x=>x.Parts).Concat(patterns)){
                w.Write(v.Length);w.Write(MemoryMarshal.AsBytes(v.AsSpan()));
            }
            w.Flush();plain=buffer.ToArray();
            return [..Header,..ProtectedData.Protect(plain,Header,DataProtectionScope.CurrentUser)];
        }finally{CryptographicOperations.ZeroMemory(plain);CryptographicOperations.ZeroMemory(buffer.GetBuffer());}
    }
    static (Reference[],float[][]) ReadPair(byte[] bytes,int dim,int dim2){
        var data=ProtectedData.Unprotect(bytes[Header.Length..],Header,DataProtectionScope.CurrentUser);
        try{
            using var r=new BinaryReader(new MemoryStream(data));
            float[] Read(int size){
                int n=r.ReadInt32();
                if(size>0?n!=size:n<240||n>PersonalWake.Limit||n%24!=0)throw new InvalidDataException();
                var v=new float[n];
                r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(v.AsSpan()));
                if(v.Any(x=>!float.IsFinite(x)))throw new InvalidDataException();
                return size==0?v:Unit(v);
            }
            var refs=Enumerable.Range(0,3).Select(_=>new Reference(Read(dim),Read(dim2),Read(dim),Read(dim2),Read(dim),Read(dim2))).ToArray();
            var patterns=Enumerable.Range(0,3).Select(_=>Read(0)).ToArray();
            if(r.BaseStream.Position!=data.Length)throw new InvalidDataException();
            return (refs,patterns);
        }finally{CryptographicOperations.ZeroMemory(data);}
    }
    internal float NameDistance(float[] clip)=>Personalized?PersonalWake.Score(names,clip):2;
    static double PairScore(double a,double b)=>Math.Min(.5*(a+b),Math.Min(a,b)+.13);
    internal static double Fuse(double cam,double er,double lower,double higher){
        double center=PairScore(cam,er);
        if(cam<.26||er<.22)return Math.Min(center,.30);
        // Both models must support the same variation. Require stronger
        // agreement for augmented references than for the original voice.
        return Math.Max(center-.055,Math.Max(lower,higher)-.09);
    }
    internal double PairScoreFor(float[] cam,float[] er){
        double a=Similarity(enrolled!,cam),b=Similarity(secondaryCenter!,er);
        double Variant(bool high){
            double x=0,y=0;
            foreach(var r in references){
                x+=Similarity(high?r.HighA:r.LowA,cam);
                y+=Similarity(high?r.HighB:r.LowB,er);
            }
            return PairScore(x/references.Length,y/references.Length);
        }
        return Fuse(a,b,Variant(false),Variant(true));
    }
    double Compare(float[] vector,float[] audio,int start,int end){
        if(second==null)return Similarity(enrolled!,vector);
        var er=ExtractRange(audio,start,end,second);
        try{return PairScoreFor(vector,er);}finally{Array.Clear(er);}
    }
}
