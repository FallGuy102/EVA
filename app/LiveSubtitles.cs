using System.Threading.Channels;

namespace Luma;

// User commands and dictation each borrow the same R2T2 engine. Never block the audio callback.
sealed class LiveSubtitles : IDisposable {
    internal sealed class Turn(Action<string> update) : IDisposable {
        readonly Channel<float[]> frames=Channel.CreateBounded<float[]>(28);
        volatile bool closed;
        public bool Active=>!closed;
        public bool Add(float[] frame){
            if(!closed&&frames.Writer.TryWrite(frame))return true;
            Array.Clear(frame);Dispose();return false;
        }
        public void Dispose(){closed=true;frames.Writer.TryComplete();}
        public async Task Decode(HaoSpeech engine,CancellationToken token,Action<string>? trace){
            string? id=null;
            // Keep at most one inference in flight. Batch queued frames after
            // an inline wake, never send a previous partial as fresh audio.
            var buffer=new float[32000];
            int count=0;
            try{
                while(await frames.Reader.WaitToReadAsync(token)){
                    if(closed)break;
                    while(frames.Reader.TryRead(out var frame)){
                        try{
                            if(count+frame.Length>buffer.Length)return;
                            frame.CopyTo(buffer,count);count+=frame.Length;
                        }finally{Array.Clear(frame);}
                        if(count>=16000)break;
                    }
                    // A very short prefix can trigger a long speculative
                    // decode before the first syllable has arrived.
                    if(closed||count<(id==null?10240:2560))continue;
                    trace?.Invoke("batch "+count);
                    id??=await engine.Begin(token);
                    if(closed)break;
                    string text=await engine.Append(id,buffer.AsMemory(0,count),token);
                    Array.Clear(buffer,0,count);count=0;
                    trace?.Invoke("response chars="+text.Length);
                    if(!closed&&!token.IsCancellationRequested&&text.Length>0&&
                       !text.Contains("<asr_text>",StringComparison.OrdinalIgnoreCase))update(text);
                }
            }finally{
                Dispose();Array.Clear(buffer);
                while(frames.Reader.TryRead(out var frame))Array.Clear(frame);
                if(id!=null)await engine.End(id);
            }
        }
    }
    readonly Channel<Turn> turns=Channel.CreateBounded<Turn>(2);
    readonly CancellationTokenSource life=new();
    volatile string status="预热中";
    public string Status=>status;
    internal int Published;
    internal Action<string>? Trace;
    public bool Ready=>status=="就绪";
    public Task Completion {get;}
    readonly SpeechEnhancer shared;
    public LiveSubtitles(SpeechEnhancer recognizer){
        shared=recognizer;
        Completion=Task.Run(Run);
    }
    public Turn? Begin(Action<string> update){
        if(!Ready)return null;
        var turn=new Turn(update);
        if(turns.Writer.TryWrite(turn))return turn;
        turn.Dispose();return null;
    }
    async Task Run(){
        var token=life.Token;
        try{

            var engine=shared.CaptionEngine();

            status="就绪";
            await foreach(var turn in turns.Reader.ReadAllAsync(token)){
                if(!turn.Active)continue;
                try{await turn.Decode(engine,token,Trace);}
                catch(Exception ex) when(!token.IsCancellationRequested&&shared.Shared&&engine.Alive){
                    Trace?.Invoke(ex.GetType().Name+" "+ex.Message);
                    // One expired or overlong session must not disable later turns.
                }
            }
        }catch(Exception){
            // GPU failure must not stop wake recognition, verification or whole-utterance recognition.
        }finally{
            status=token.IsCancellationRequested?"已关闭":"不可用";
            turns.Writer.TryComplete();
            while(turns.Reader.TryRead(out var turn))turn.Dispose();
        }
    }
    public void Dispose(){
        turns.Writer.TryComplete();
        _=life.CancelAsync();
    }
}
