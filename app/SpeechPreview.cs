namespace Luma;

// Display only. Choose the renderer once per utterance. Never feed an
// incremental transcript to the command/learning pipeline.
sealed class SpeechPreview(SpeechEnhancer recognizer,Action<string> publish,LiveSubtitles? gpu=null){
    readonly object gate=new();
    int revision,next,working;
    LiveSubtitles.Turn? turn;
    int sent;
    bool selected,streamed;
    public bool CanStream=>gpu?.Ready==true;
    bool sawWake,shown;
    string last="";
    // A numeric-only draft can be a valid answer, but can also be a
    // misheard name. Ask the other recognizer; never convert digits into EVA.
    internal static bool NeedsSecondRead(string text)=>Regex.IsMatch(Sys.Clean(text),
        @"^(?:[零〇一二两三四五六七八九十百千万亿点\d]+|(.{2,8})\1{2,})$");
    public void Reset(){
        lock(gate){
            turn?.Dispose();turn=null;selected=streamed=false;sent=0;
            revision++;next=0;sawWake=false;last="";
            if(shown)publish("");
            shown=false;
        }
    }
    void StreamText(int version,bool requireName,string heard){
        // A detector hit authorizes only the halo. A continuous phrase
        // must also have a textual boundary before any words can appear.
        bool matched=DotWake.Wake(heard,out var body);
        if(requireName&&!matched)return;
        string text=matched?body:heard;
        if(Sys.Clean(text).Length==0)return;
        lock(gate){
            if(revision!=version||turn?.Active!=true)return;
            if(NeedsSecondRead(text)){
                streamed=false;turn.Dispose();return;
            }
            // A snapshot can be ahead of the streaming decoder while it
            // catches up with the start of an inline wake. Never roll it back.
            if(!streamed&&shown&&Sys.Clean(text).Length<Sys.Clean(last).Length)return;
            streamed=true;
            if(text==last)return;
            if(gpu!=null)Interlocked.Increment(ref gpu.Published);
            last=text;shown=true;publish(text);
        }
    }
    bool Stream(List<float> samples,int start,bool requireName){
        if(!selected){
            selected=true;
            int version=revision;
            sent=start;
            turn=gpu?.Begin(s=>StreamText(version,requireName,s));
        }
        if(turn?.Active!=true||gpu?.Ready!=true)return false;
        // A replay at speech onset can exceed a single pipe frame. After
        // that, append only the newly accepted microphone samples.
        while(sent<samples.Count){
            int n=Math.Min(3200,samples.Count-sent);
            var chunk=new float[n];
            samples.CopyTo(sent,chunk,0,n);
            if(!turn.Add(chunk))return false;
            sent+=n;
        }
        // R2T2 serializes both paths. Do not contend with an active session.
        if(recognizer.Shared)return true;
        // The streaming decoder must catch up on the initial keyword buffer.
        // Allow one early CPU snapshot, then leave Qwen free for the final.
        // If the GPU misses the name, keep the same explicit prefix gate.
        lock(gate)return streamed||next!=0&&sent-start<(requireName?33600:25600);
    }
    public void Offer(List<float> samples,int start,bool requireName){
        if(gpu!=null&&Stream(samples,start,requireName))return;
        if(samples.Count<next||samples.Count-start<6400||!recognizer.Ready||recognizer.Decoding)return;
        if(Interlocked.CompareExchange(ref working,1,0)!=0)return;
        int version,from;
        bool needName;
        lock(gate){
            version=revision;
            from=Math.Max(start,samples.Count-80000);
            // Never show words from before the name. A rolling tail is only
            // allowed after a previous decode confirmed that boundary.
            // The trigger can be anywhere in the detector's 1.2 s history.
            // Keep stripping it until the rolling window is past that history.
            needName=requireName&&(!sawWake||from-start<19200);
        }
        next=samples.Count+5600;
        var audio=new float[samples.Count-from];
        samples.CopyTo(from,audio,0,audio.Length);
        _=Task.Run(()=>{
            try{
                if(Volatile.Read(ref revision)!=version)return;
                string heard=recognizer.Preview(audio);
                if(heard.Length==0)return;
                var matched=DotWake.Wake(heard,out var body);
                if(needName&&!matched)return;
                var text=needName||DotWake.Bare(heard)?body:heard;
                lock(gate){
                    if(revision!=version||streamed&&turn?.Active==true&&gpu?.Ready==true)return;
                    sawWake|=matched;
                    if(text.Length==0||text==last)return;
                    last=text;shown=true;publish(text);
                }
            }catch(Exception){/* Optional captions must never stop listening. */}
            finally{Array.Clear(audio);Volatile.Write(ref working,0);}
        });
    }
}
