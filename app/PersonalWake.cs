using NAudio.Dsp;
namespace Luma;

// Text-dependent wake examples, separate from the text-independent owner
// embeddings. Template matches may only request a fresh listening window.
static class PersonalWake {
    const int Width=24, Size=512, Step=160, Frame=400;
    internal const int Limit=Width*170;
    static readonly float[] Window=Enumerable.Range(0,Frame).Select(i=>
        (float)(.54-.46*Math.Cos(2*Math.PI*i/(Frame-1)))).ToArray();
    static readonly int[] Bands=Enumerable.Range(0,Width+2).Select(i=>
        (int)Math.Round((800*Math.Pow(10,i/(double)(Width+1))-700)*Size/16000)).ToArray();
    internal static float[] Describe(float[] clip)=>Describe(clip,.003f);
    internal static float[] Describe(float[] clip,float floor){
        var (a,b,active)=VoiceGuard.Bounds(clip,floor);
        if(active<2240||b-a<3200||b-a>26000)return [];
        a+=640;b-=640;
        int frames=1+(b-a-Frame)/Step;
        var features=new float[frames*Width];
        var bins=new Complex[Size];
        Span<float> power=stackalloc float[Size/2+1];
        for(int t=0;t<frames;t++){
            Array.Clear(bins);
            int offset=a+t*Step;
            for(int j=0;j<Frame;j++){
                int k=offset+j;
                bins[j].X=Window[j]*(clip[k]-.965f*clip[k-1]);
            }
            FastFourierTransform.FFT(true,9,bins);
            for(int j=0;j<power.Length;j++)power[j]=bins[j].X*bins[j].X+bins[j].Y*bins[j].Y;
            var vector=features.AsSpan(t*Width,Width);
            float peak=0;
            for(int j=0;j<Width;j++){
                int l=Bands[j],c=Bands[j+1],r=Bands[j+2];
                float sum=0;
                for(int k=l;k<c;k++)sum+=power[k]*(k-l)/(c-l);
                for(int k=c;k<r;k++)sum+=power[k]*(r-k)/(r-c);
                vector[j]=sum/(r-l);peak=Math.Max(peak,vector[j]);
            }
            if(peak<1e-14f){vector.Clear();continue;}
            float mean=0,norm=0;
            for(int j=0;j<Width;j++)mean+=vector[j]=MathF.Log(.0001f+vector[j]/peak);
            for(int j=0;j<Width;j++){vector[j]-=mean/Width;norm+=vector[j]*vector[j];}
            norm=MathF.Sqrt(norm+.00001f);
            for(int j=0;j<Width;j++)vector[j]/=norm;
        }
        Array.Clear(bins);power.Clear();
        return features;
    }
    // Bounded dynamic time warping. Penalize repeated frames and keep the
    // beginning and end of both syllables in the comparison.
    internal static float Distance(float[] a,float[] b){
        int n=a.Length/Width,m=b.Length/Width;
        if(Math.Min(m,n)<10||Math.Max(m,n)>1.85*Math.Min(m,n))return 2;
        Span<float> prev=stackalloc float[m+1],row=stackalloc float[m+1];
        prev.Fill(float.PositiveInfinity);prev[0]=0;
        for(int i=1;i<=n;i++){
            row.Fill(float.PositiveInfinity);
            int center=i*m/n,span=4+m/5;
            for(int j=Math.Max(1,center-span);j<=Math.Min(m,center+span);j++){
                float dot=0,energy=0;
                for(int k=0;k<Width;k++){
                    float x=a[(i-1)*Width+k],y=b[(j-1)*Width+k];
                    dot+=x*y;energy+=x*x+y*y;
                }
                float cost=energy<.1f?.2f:1-Math.Clamp(dot,-1f,1f);
                row[j]=Math.Min(prev[j-1]+2*cost,Math.Min(prev[j],row[j-1])+cost+.11f);
            }
            var tmp=row;row=prev;prev=tmp;
        }
        return prev[m]/(n+m);
    }
    internal static float Score(float[][] patterns,float[] samples){
        var probe=Describe(samples);
        try{
            if(probe.Length==0)return 2;
            float first=Distance(patterns[0],probe),second=Distance(patterns[1],probe);
            return Math.Min(.70f*Math.Min(first,second)+.30f*Math.Max(first,second),Distance(patterns[2],probe)+.035f);
        }finally{Array.Clear(probe);}
    }
}
