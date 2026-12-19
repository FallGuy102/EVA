using SherpaOnnx;
using NAudio.Wave;
using System.Speech.Synthesis;
using System.Collections.Concurrent;
using System.Speech.AudioFormat;

namespace Luma;
sealed class VoiceIn:IDisposable {
    WaveInEvent? mic;
    PlaybackEcho? echo;
    public bool EchoEnabled=true;
    public bool EchoReady=>echo?.Ready==true;
    public bool EchoActive=>echo?.Active==true;
    CancellationTokenSource? active;
    public volatile bool Speaking;
    public bool Denoise=true,Strict;
    public bool GpuSubtitles=true;
    LiveSubtitles? live;
    public string SubtitleStatus=>live?.Status??"待机";
    volatile string wakeInfo="";
    long wakeUntil;
    internal string RecentWake=>Environment.TickCount64<Interlocked.Read(ref wakeUntil)?wakeInfo:"";
    public string WakeStatus=>Listening?RecentWake:"";
    internal void ObserveWake(string reason){
        wakeInfo=reason;
        Interlocked.Exchange(ref wakeUntil,Environment.TickCount64+Utterances.RetryMs);
    }
    // The local journal gets numeric snapshots and fixed event codes only.
    sealed class WakeTiming {
        internal void Event(WakeEvent kind)=>trace.Record?.Invoke(new(kind));
        internal FastWake? lane;
        internal readonly WakeTrace trace=new();
        internal long captured,processed,lit=-1;
        internal int cues,lights,waits,lag,interval=-1,passes,rejections,asrSamples;
        internal void Mark(bool wait){
            long at=Interlocked.Read(ref processed);
            if(!wait){Event(WakeEvent.EarlyLight);Interlocked.Increment(ref lights);Interlocked.Exchange(ref lit,at);return;}
            Event(WakeEvent.Armed);
            Interlocked.Increment(ref waits);
            long start=Interlocked.Exchange(ref lit,-1);
            interval=start>=0&&at>=start&&at-start<48000?(int)((at-start)/16):-1;
        }
        public override string ToString(){
            var channel=Volatile.Read(ref lane)?.Running==true?"独立检测中":"标准检测";
            var gap=interval<0?"—":interval+" ms";
            var span=asrSamples>0?$"{asrSamples/16000d:F2} 秒（含前后留白）":"—";
            return $"{channel} · 本次开麦\n快速命中 {cues} 次 · 提前提示 {lights} 次 · 单独等待 {waits} 次\n最近提示到等待 {gap} · 解码积压 {lag} ms\n声纹通过 {passes} 次 · 拒绝 {rejections} 次\n最近送入整句识别的音频 {span}";
        }
    }
    volatile WakeTiming timing=new();
    internal string WakeDetails=>timing.ToString();
    internal string WakeHistory=>timing.trace.Summary;
    int previewGeneration=-1;
    internal void DeliverGuarded(bool wait){
        previewGeneration=wait?-1:Volatile.Read(ref generation);
        wakeInfo="";
        timing.Mark(wait);
        GuardedWake?.Invoke(wait);
    }
    // Describe the completed turn, never a partial transcript. The status
    // has no command text and no bearing on the action/authorization path.
    internal static string VerifiedStatus(string? text,bool open,bool spotted,bool strict=false){
        if(string.IsNullOrWhiteSpace(text))return "声纹通过 · 没有识别出文字";
        if(DotWake.Bare(text)||!open&&(DotWake.ListenOnly(text,spotted)||DotWake.VerifiedGreeting(text)||!strict&&DotWake.NearCall(text)))
            return "已听到 EVA · 正在等指令";
        if(!open&&!DotWake.Wake(text,out _))return "声纹通过 · 整句未确认 EVA，未执行";
        return "声纹通过 · 已转写指令";
    }
    internal void Deliver(string text,bool end,double rms,bool check){
        bool spotted=previewGeneration==Volatile.Read(ref generation);
        if(end)previewGeneration=-1;
        bool named=DotWake.Wake(text,out _);
        if(end&&text.Length>0&&check&&!FreeDraft&&DotWake.Eva&&GuardedWake!=null&&
            (DotWake.ListenOnly(text,spotted)||DotWake.VerifiedGreeting(text)||!Strict&&DotWake.NearCall(text))){
            // A short name is allowed to open a new turn. Do not send an
            // uncertain transcript to the command, confirmation or lesson path.
            DeliverGuarded(true);
            return;
        }
        if(named||spotted)wakeInfo="";
        Result?.Invoke(text,end,rms);
    }
    public volatile bool CheckingOwner;
    public volatile float InputLevel;
    internal volatile CaptureMeter? Calibration;
    public volatile bool FreeDraft,HomeTurn;
    internal event Action<string>? HomeOnly;
    public event Action<string>? Draft;
    public event Action<bool,string>? OwnerResult;
    public event Action<bool>? GuardedWake;
    internal event Action? CandidateGlow;
    public readonly SpeechEnhancer Enhancer=new();
    public event Action<string,bool,double>? Result;
    public event Action<string>? Failure;
    public bool Listening=>mic!=null;
    public static float[] Samples(byte[] buf,int count) {
        float[] x=new float[count/2];
        for(int i=0;i<x.Length;i++)x[i]=BitConverter.ToInt16(buf,2*i)/32768f;
        return x;
    }
    int generation;
    public void Flush(){Interlocked.Increment(ref generation);Interlocked.Exchange(ref timing.lit,-1);wakeInfo="";}
    Func<Task>? finishDictation;
    public Task EndDictation()=>finishDictation?.Invoke()??Task.CompletedTask;
    public void Start(Action<float[]>? sample=null,Action<float[]>? dictation=null,bool enrollSentence=false,int fieldCount=0,bool basicField=false) {
        if(fieldCount>0&&(sample==null||dictation!=null))throw new ArgumentException();
        Stop();var cancel=new CancellationTokenSource();active=cancel;
        bool reduce=Denoise,strict=Strict,check=sample==null&&dictation==null&&VoiceGuard.Enrolled;
        var meter=Calibration=fieldCount>0?new CaptureMeter():null;
        CheckingOwner=check;
        // A cold GPU model may take longer than six seconds to load. Keep
        // the first turn intact through warm-up. Never replay a cancelled turn.
        var blocks=new BlockingCollection<(int generation,float[] data,bool aligned,long end,bool rendering,float micScore)>(
            sample==null&&dictation==null&&!Enhancer.Ready?360:120);
        var capture=new WaveInEvent {DeviceNumber=-1,WaveFormat=new WaveFormat(16000,16,1),BufferMilliseconds=50,NumberOfBuffers=4};
        mic=capture;
        var reference=echo=EchoEnabled?new PlaybackEcho():null;
        float[]? held=null;
        var session=timing=new WakeTiming();
        if(check){
            int sessionId=Random.Shared.Next();
            bool echoOn=EchoEnabled,calibrated=File.Exists(FieldCalls.FileName);
            session.trace.Record=value=>WakeJournal.Local.Post(sessionId,strict,echoOn,reduce,calibrated,Volatile.Read(ref session.lag),value);
        }
        long position=0;
        int previous=-1,rawGeneration=-1;
        float rawPeak=0,postPeak=0;
        bool playing=false,aligned=false;
        long nextStats=160000;
        static int Db(float peak)=>(int)Math.Round(20*Math.Log10(Math.Max(.000001f,peak)));
        var source=check&&!strict&&reference!=null?EvaDetector.Load():null;
        bool softOnset=source!=null&&reduce&&File.Exists(FieldCalls.FileName);
        capture.DataAvailable+=(_,e)=>{
            if(cancel.IsCancellationRequested||e.BytesRecorded==0)return;
            int id=Volatile.Read(ref generation);
            if(Speaking){
                held=null;
                blocks.TryAdd((id,[],false,position,false,-1));return;
            }
            var input=Samples(e.Buffer,e.BytesRecorded);
            meter?.Update(input);
            float sourceScore=-1;
            if(reference?.Ready==true){
                // One 50 ms microphone frame of look-ahead absorbs callback jitter.
                var next=previous==id?held:null;held=input;previous=id;
                if(next==null)return;
                input=next;
                // Retain just the classifier score. No second PCM queue.
                if(source!=null&&!FreeDraft&&(reference.Active||reference.HasOutput)){
                    if(rawGeneration!=id)source.Reset();
                    source.Push(input);sourceScore=source.LastScore;rawGeneration=id;
                }else if(rawGeneration>=0){source?.Reset();rawGeneration=-1;}
                if(check)foreach(float x in input)rawPeak=Math.Max(rawPeak,Math.Abs(x));
                reference.Clean(input,softOnset&&!FreeDraft&&!HomeTurn);
            }else{held=null;if(check)foreach(float x in input)rawPeak=Math.Max(rawPeak,Math.Abs(x));}
            position+=input.Length;Interlocked.Exchange(ref session.captured,position);
            bool echoOn=reference?.Active==true;
            if(check){
                foreach(float x in input)postPeak=Math.Max(postPeak,Math.Abs(x));
                playing|=reference?.HasOutput==true;aligned|=echoOn;
                if(position>=nextStats){
                    session.trace.Record?.Invoke(new(WakeEvent.Monitor,Playback:playing,Aligned:aligned,
                        PeakDb:Db(rawPeak),ResidualDb:Db(postPeak)));
                    rawPeak=postPeak=0;playing=aligned=false;nextStats=position+160000;
                }
            }
            if(!cancel.IsCancellationRequested&&!FreeDraft)Volatile.Read(ref session.lane)?.Offer(new(id,position),input,echoOn,reference?.HasOutput==true);
            if(!cancel.IsCancellationRequested&&!blocks.TryAdd((id,input,echoOn,position,reference?.HasOutput==true,sourceScore))){
                Flush();
                session.Event(WakeEvent.BufferFull);
                Failure?.Invoke("语音积压，已丢弃不完整的指令");
            }
        };
        var drained=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int ending=0;
        capture.RecordingStopped+=(_,e)=>{
            source?.Reset();drained.TrySetResult();
            if(!cancel.IsCancellationRequested&&Volatile.Read(ref ending)==0){session.Event(WakeEvent.Disconnected);Failure?.Invoke("麦克风已断开，请重新打开");}
        };
        try{capture.StartRecording();reference?.Start();session.Event(WakeEvent.Start);}catch{Stop();throw;}
        var subtitles=live=GpuSubtitles&&sample==null&&dictation==null&&HaoSpeech.Installed
            ?new LiveSubtitles(Enhancer):null;
        var pump=Task.Run(()=>{
            try{
                using var filter=reduce&&!basicField?new NoiseFilter():null;
                if(dictation!=null){
                    // This path never constructs the wake, speaker or command decoders.
                    foreach(var block in blocks.GetConsumingEnumerable(cancel.Token)){
                        if(block.data.Length==0||cancel.IsCancellationRequested)continue;
                        InputLevel=(float)Math.Min(1,Math.Sqrt(block.data.Average(v=>v*v))*13);
                        dictation(filter?.Run(block.data)??block.data);
                    }
                    if(filter!=null&&!cancel.IsCancellationRequested)dictation(filter.Run(new float[800]));
                    return;
                }
                if(fieldCount>0){
                    // Keep the AEC reference running, never create a command decoder.
                    using var basic=basicField?new QuietCapture():null;
                    using var profile=basicField?null:new VoiceGuard(true);
                    var refs=profile?.WakeExamples()??[];
                    foreach(var extra in refs.Skip(2))Array.Clear(extra);
                    using var recording=profile==null?null:new NameCapture([..refs.Take(2),..(profile.Field?.BaseCopy()??[])],fieldCount);
                    int left=fieldCount;
                    foreach(var block in blocks.GetConsumingEnumerable(cancel.Token)){
                        if(cancel.IsCancellationRequested)break;
                        if(block.data.Length==0||block.generation!=Volatile.Read(ref generation))continue;
                        InputLevel=(float)Math.Min(1,Math.Sqrt(block.data.Average(v=>v*v))*13);
                        var clean=filter?.Run(block.data)??block.data;
                        try{
                            var item=basic!=null?basic.Push(clean):recording!.Push(clean);
                            if(basic!=null)meter!.Detail=basic.Status;
                            if(item is {} vector){
                                if(cancel.IsCancellationRequested)Array.Clear(vector);else sample!(vector);
                                if(--left==0)break;
                            }
                        }finally{Array.Clear(clean);if(clean!=block.data)Array.Clear(block.data);}
                    }
                    return;
                }
                using var owner=check?new VoiceGuard(true):null;
                bool Valid(int id)=>!cancel.IsCancellationRequested&&!Speaking&&!FreeDraft&&Volatile.Read(ref generation)==id;
                using var independent=sample==null&&check&&DotWake.Eva&&LiveWake.Installed?new FastWake(owner,at=>{
                    if(Valid(at.Generation)){Interlocked.Increment(ref session.cues);CandidateGlow?.Invoke();}
                },Valid,!strict,reduce):null;
                Volatile.Write(ref session.lane,independent);
                int current=Volatile.Read(ref generation);
                bool verifiedFrame=false;
                string? outcome=null;
                using var decoder=new Utterances((text,end,rms)=>{
                    if(!cancel.IsCancellationRequested&&!Speaking&&current==Volatile.Read(ref generation)){
                        if(verifiedFrame&&end)outcome=VerifiedStatus(text,FreeDraft||HomeTurn,previewGeneration==current,strict);
                        Deliver(text,end,rms,check);
                    }
                },Enhancer,sample==null?null:audio=>{
                    if(!cancel.IsCancellationRequested)sample(audio);else Array.Clear(audio);
                },filter,owner,strict,accepted=>{
                    if(!cancel.IsCancellationRequested&&current==Volatile.Read(ref generation)){
                        if(accepted)Interlocked.Increment(ref session.passes);else Interlocked.Increment(ref session.rejections);
                        verifiedFrame=accepted;
                        if(!accepted)OwnerResult?.Invoke(false,"声纹未通过 · 未执行");
                    }
                },sample==null?text=>{
                    if(!cancel.IsCancellationRequested&&!Speaking&&current==Volatile.Read(ref generation))Draft?.Invoke(text);
                }:null,()=>FreeDraft,subtitles,enrollSentence);
                if(check&&!strict&&sample==null){
                    decoder.HomeOpen=()=>HomeTurn&&!cancel.IsCancellationRequested&&!Speaking&&current==Volatile.Read(ref generation);
                    decoder.HomeOnly=text=>{if(decoder.HomeOpen())HomeOnly?.Invoke(text);};
                }
                if(check)decoder.Trace=session.trace;
                decoder.AsrDuration=n=>Volatile.Write(ref session.asrSamples,n);
                decoder.Rejected=reason=>{
                    if(!cancel.IsCancellationRequested&&current==Volatile.Read(ref generation)){Interlocked.Increment(ref session.rejections);OwnerResult?.Invoke(false,reason);}
                };
                if(check&&sample==null&&GuardedWake!=null)decoder.GuardedWake=wait=>{
                    if(cancel.IsCancellationRequested||Speaking||current!=Volatile.Read(ref generation))return;
                    DeliverGuarded(wait);
                };
                decoder.WakeObservation=reason=>{
                    if(cancel.IsCancellationRequested||current!=Volatile.Read(ref generation))return;
                    ObserveWake(reason);
                };
                foreach(var block in blocks.GetConsumingEnumerable(cancel.Token)){
                    if(cancel.IsCancellationRequested)break;
                    if(block.generation!=Volatile.Read(ref generation))continue;
                    if(current!=block.generation){current=block.generation;decoder.Reset();}
                    if(Speaking||block.data.Length==0){decoder.Reset();continue;}
                    InputLevel=(float)Math.Min(1,Math.Sqrt(block.data.Average(v=>v*v))*13);
                    Interlocked.Exchange(ref session.processed,block.end);
                    session.lag=(int)Math.Max(0,(Interlocked.Read(ref session.captured)-block.end)/16);
                    bool fast=independent?.Take(new(current,block.end))==true;
                    verifiedFrame=false;outcome=null;
                    decoder.Push(block.data,block.aligned,fast,block.rendering,block.micScore);
                    if(verifiedFrame&&!cancel.IsCancellationRequested&&!Speaking&&current==Volatile.Read(ref generation))
                        OwnerResult?.Invoke(true,outcome??VerifiedStatus(null,false,false));
                }
            }catch(OperationCanceledException){}catch(Exception e){
                if(!cancel.IsCancellationRequested){
                    session.Event(WakeEvent.DecoderError);
                    Failure?.Invoke("识别未就绪 · "+e.Message.Clip(36));
                    if(dictation!=null)throw;
                }
            }
        });
        if(dictation!=null)finishDictation=async ()=>{
            Interlocked.Exchange(ref ending,1);
            capture.StopRecording();
            await drained.Task.WaitAsync(TimeSpan.FromSeconds(2),cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            if(held!=null){
                reference?.Clean(held);
                if(!blocks.TryAdd((previous,held,false,position+held.Length,false,-1)))throw new IOException("听写处理跟不上输入");
                held=null;
            }
            blocks.CompleteAdding();
            await pump.WaitAsync(TimeSpan.FromSeconds(4),cancel.Token);
        };
    }
    public void Stop(){
        finishDictation=null;active?.Cancel();active=null;timing.Event(WakeEvent.Stop);timing.trace.Record=null;timing=new();Calibration=null;CheckingOwner=HomeTurn=FreeDraft=false;InputLevel=0;
        live?.Dispose();live=null;wakeInfo="";previewGeneration=-1;
        var tap=echo;echo=null;tap?.Dispose();
        var m=mic;mic=null;
        try{m?.StopRecording();}catch{}finally{m?.Dispose();}
    }
    public void Dispose(){Stop();Enhancer.Dispose();}
}

static partial class Speaker {
    public static SpeechSynthesizer Create(){
        var t=new SpeechSynthesizer();
        var voice=t.GetInstalledVoices().FirstOrDefault(v=>v.Enabled&&v.VoiceInfo.Culture.Name.StartsWith("zh"));
        if(voice!=null)t.SelectVoice(voice.VoiceInfo.Name);
        t.Rate=1;return t;
    }
}
