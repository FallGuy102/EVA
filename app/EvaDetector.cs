using NAudio.Dsp;
namespace Luma;

// Streaming, text-dependent second opinion. No authorization or transcript.
// 25 ms Hamming frames / 20 ms hop; two-frame pooling, 24 x 18 features.
sealed class EvaDetector {
    const int Width=18,Frames=48,Input=432;
    static readonly int[] edges=[2,4,6,9,12,16,20,25,31,38,47,58,71,87,107,132,165,208,248];
    static readonly float[] window=Enumerable.Range(0,400).Select(i=>(float)(.54-.46*Math.Cos(Math.PI*2*i/399))).ToArray();
    readonly float[] pcm=new float[400],hist=new float[Width*Frames],input=new float[Input],h1=new float[64],h2=new float[24],outp=new float[1];
    readonly Complex[] fft=new Complex[512];
    readonly float[] weights;
    int count,head,samples,cooldown;
    float prior;
    internal float LastScore {get;private set;}
    internal float Peak {get;private set;}
    public EvaDetector(byte[] data){
        if(data.Length!=4+4*(Input*64+64+64*24+24+24+1)||!data.AsSpan(0,4).SequenceEqual("EVA1"u8))throw new InvalidDataException();
        weights=MemoryMarshal.Cast<byte,float>(data.AsSpan(4)).ToArray();
        if(weights.Any(x=>!float.IsFinite(x)))throw new InvalidDataException();
    }
    public static EvaDetector? Load(){
        try{
            using var stream=typeof(EvaDetector).Assembly.GetManifestResourceStream("EVA.wake");
            if(stream==null)return null;
            byte[] data=new byte[stream.Length];stream.ReadExactly(data);return new(data);
        }catch(Exception){return null;}
    }
    public void Reset(){
        count=head=samples=cooldown=0;prior=Peak=LastScore=0;
        Array.Clear(hist);Array.Clear(pcm);Array.Clear(input);Array.Clear(fft);
        Array.Clear(h1);Array.Clear(h2);Array.Clear(outp);
    }
    void Dense(float[] x,float[] y,ref int offset){
        int bias=offset+x.Length*y.Length;
        for(int i=0;i<y.Length;i++){
            float v=weights[bias+i];
            for(int j=0;j<x.Length;j++)v+=x[j]*weights[offset++];
            y[i]=y.Length>1?Math.Max(0,v):v;
        }
        offset+=y.Length;
    }
    float Score(){
        for(int t=0;t<Frames;t+=2){
            int a=(head+t)%Frames*Width,b=(head+t+1)%Frames*Width;
            for(int i=0;i<Width;i++)input[t/2*Width+i]=.5f*(hist[a+i]+hist[b+i]);
        }
        int p=0;Dense(input,h1,ref p);Dense(h1,h2,ref p);Dense(h2,outp,ref p);
        return 1f/(1f+MathF.Exp(-outp[0]));
    }
    void Encode(){
        Array.Clear(fft);
        float last=0;
        for(int i=0;i<400;i++){fft[i].X=window[i]*(pcm[i]-.95f*last);last=pcm[i];}
        FastFourierTransform.FFT(true,9,fft);
        int start=head*Width;
        float avg=0;
        for(int i=0;i<Width;i++){
            float energy=0;
            for(int b=edges[i];b<edges[i+1];b++)energy+=fft[b].X*fft[b].X+fft[b].Y*fft[b].Y;
            avg+=hist[start+i]=MathF.Log(1e-8f+energy*262144/(edges[i+1]-edges[i]));
        }
        float ss=0;
        for(int i=start;i<start+Width;i++){float d=hist[i]-=avg/Width;ss+=d*d;}
        float k=1/MathF.Sqrt(1+ss/Width);
        for(int i=start;i<start+Width;i++)hist[i]*=k;
        head=(head+1)%Frames;
    }
    internal const float Threshold=.90f;
    internal bool Push(ReadOnlySpan<float> block){
        bool hit=false;LastScore=0;
        while(!block.IsEmpty){
            int n=Math.Min(block.Length,400-count);block[..n].CopyTo(pcm.AsSpan(count));block=block[n..];count+=n;
            if(count<400)continue;
            Encode();Array.Copy(pcm,320,pcm,0,80);count=80;
            samples=Math.Min(Frames,samples+1);if(cooldown>0)cooldown--;
            if(samples<12)continue;
            float p=Score();
            LastScore=Math.Max(LastScore,Math.Min(prior,p));
            Peak=Math.Max(Peak,LastScore);
            if(cooldown==0&&p>=Threshold&&prior>=Threshold){hit=true;cooldown=32;}
            prior=p;
        }
        return hit;
    }
}
