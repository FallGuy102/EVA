using NAudio.Wave;
using NAudio.CoreAudioApi;

namespace Luma;

// Resample the default renderer to sum and difference channels, preserving fractional phase
// between packets (including renderers running at 44.1 kHz).
sealed class RenderMix {
    readonly int rate,frameBytes,step;
    readonly bool ieee;
    int filled;
    double sum,sideSum;
    public RenderMix(WaveFormat f){
        rate=f.SampleRate;frameBytes=f.BlockAlign;step=f.BitsPerSample/8;
        ieee=f.Encoding==WaveFormatEncoding.IeeeFloat;
        if(rate<8000||rate>384000||f.Channels<1||frameBytes!=step*f.Channels||
           (ieee?step!=4:f.Encoding!=WaveFormatEncoding.Pcm||step is <2 or >4))
            throw new NotSupportedException("Unsupported render format");
    }
    float Read(byte[] data,int at){
        if(ieee){
            float v=BitConverter.ToSingle(data,at);
            return float.IsFinite(v)?Math.Clamp(v,-2,2):0;
        }
        if(step==2)return BitConverter.ToInt16(data,at)/32768f;
        if(step==3)return ((data[at]<<8)|(data[at+1]<<16)|(data[at+2]<<24))/2147483648f;
        return BitConverter.ToInt32(data,at)/2147483648f;
    }
    public void Reset(){filled=0;sum=sideSum=0;}
    public bool Feed(byte[] data,int count,EchoFilter filter){
        double power=0;
        Span<float> mono=stackalloc float[1600],side=stackalloc float[1600];int n=0;
        for(int p=0;p+frameBytes<=count;p+=frameBytes){
            float left=Read(data,p),right=frameBytes>step?Read(data,p+step):left;
            float x=(left+right)*.5f,y=(left-right)*.5f;
            power+=x*x+y*y;
            int units=16000;
            while(units>0){
                int take=Math.Min(units,rate-filled);
                sum+=take*x;sideSum+=take*y;filled+=take;units-=take;
                if(filled==rate){
                    mono[n]=(float)(sum/rate);side[n++]=(float)(sideSum/rate);Reset();
                    if(n==mono.Length){filter.Append(mono,side);n=0;}
                }
            }
        }
        filter.Append(mono[..n],side[..n]);
        return count>=frameBytes&&power>.000001*(count/frameBytes);
    }
}

// One session per open microphone. Keep the loopback out of the transcription
// queue. Work at capture speed, independent of how long the decoder takes.
sealed class PlaybackEcho:IDisposable {
    sealed class OutputTap(MMDevice endpoint):WasapiCapture(endpoint,false,40){
        protected override AudioClientStreamFlags GetAudioClientStreamFlags()=>
            base.GetAudioClientStreamFlags()|AudioClientStreamFlags.Loopback;
    }
    readonly object gate=new();
    readonly EchoFilter filter=new();
    OutputTap? capture;
    RenderMix? mix;
    long lastPacket,alignedUntil,outputUntil;
    // A render signal can precede alignment. It only requests an extra
    // keyword check and cannot relax any speaker or playback policy.
    public bool HasOutput=>ready&&Environment.TickCount64<Interlocked.Read(ref outputUntil);
    public bool Active=>ready&&Environment.TickCount64<Interlocked.Read(ref alignedUntil);
    volatile bool ready;
    bool closed;
    public bool Ready=>ready;
    public void Start(){
        try{
            using var devices=new MMDeviceEnumerator();
            using var endpoint=devices.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
            var loop=new OutputTap(endpoint);
            capture=loop;
            mix=new RenderMix(loop.WaveFormat);
            loop.DataAvailable+=Reference;
            loop.RecordingStopped+=(_,_)=>Disable();
            ready=true;
            loop.StartRecording();
        }catch{Dispose();} // Unsupported endpoint: keep the original microphone path.
    }
    void Reset(){
        mix?.Reset();filter.Reset();lastPacket=0;Interlocked.Exchange(ref alignedUntil,0);Interlocked.Exchange(ref outputUntil,0);
    }
    void Disable(){
        lock(gate){ready=false;Reset();}
    }
    void Reference(object? sender,WaveInEventArgs e){
        if(e.BytesRecorded==0)return;
        lock(gate){
            if(!ready||closed)return;
            try{
                long now=Environment.TickCount64;
                if(now-lastPacket>200)Reset();
                if(mix!.Feed(e.Buffer,e.BytesRecorded,filter))Interlocked.Exchange(ref outputUntil,now+600);
                lastPacket=now;
            }catch{Disable();}
            finally{Array.Clear(e.Buffer,0,e.BytesRecorded);}
        }
    }
    public void Clean(float[] mic,bool preferVoice=false){
        lock(gate){
            if(!ready||closed||lastPacket==0)return;
            if(Environment.TickCount64-lastPacket>200){Reset();return;}
            if(filter.Process(mic,preferVoice))Interlocked.Exchange(ref alignedUntil,Environment.TickCount64+800);
        }
    }
    public void Dispose(){
        OutputTap? loop;
        lock(gate){
            if(closed)return;
            closed=true;ready=false;
            loop=capture;capture=null;Reset();
        }
        if(loop==null)return;
        loop.DataAvailable-=Reference;
        try{loop.StopRecording();}catch{}
        try{loop.Dispose();}catch{}
    }
}
