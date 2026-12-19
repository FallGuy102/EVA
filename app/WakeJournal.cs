using System.Collections.Concurrent;
using System.Text.Json;

namespace Luma;

// No free-form field from the microphone, UI, transcription or model may
// enter this file. Serialize only typed snapshots on a bounded worker.
enum WakeEvent { Start, Stop, Monitor, Armed, BufferFull, Disconnected, DecoderError, EarlyLight, Listening,
    NoSpeech, NoName, NoText, Name, FollowUp, SpeakerMiss, TooShort, Rejected, Segment }
enum WakePath { None, Live, Personal, Music, Joint, MicAssist, Alias, Short, Offset, Other }
readonly record struct WakeSnapshot(WakeEvent Event,WakePath Path=WakePath.None,
    bool Playback=false,bool Aligned=false,bool Personal=false,float Mic=-1,float Echo=-1,
    float Clean=-1,float Distance=2,int Votes=-1,double? Score=null,int? PeakDb=null,int? ResidualDb=null);
sealed class WakeJournal {
    internal const int Limit=256*1024;
    internal static string Folder=>Path.Combine(Sys.Home,"logs");
    static readonly Lazy<WakeJournal> local=new(()=>new(Folder));
    internal static WakeJournal Local=>local.Value;
    readonly string folder;
    readonly int limit;
    readonly BlockingCollection<Entry> queue=new(128);
    readonly record struct Entry(DateTimeOffset At,int Session,bool Strict,bool EchoOn,bool Denoise,bool Calibrated,int LagMs,WakeSnapshot Value);
    readonly Task worker;
    internal static volatile bool Failed;
    internal WakeJournal(string path,int bytes=Limit){
        folder=path;limit=bytes;
        worker=Task.Factory.StartNew(WriteLoop,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }
    internal void Post(int session,bool strict,bool echo,bool denoise,bool calibrated,int lag,WakeSnapshot value){
        if(!queue.TryAdd(new(DateTimeOffset.Now,session,strict,echo,denoise,calibrated,lag,value)))Failed=true;
    }
    internal bool FinishTest(){queue.CompleteAdding();return worker.Wait(5000);}
    void WriteLoop(){
        var file=Path.Combine(folder,"wake.jsonl");
        var prior=Path.Combine(folder,"wake.previous.jsonl");
        foreach(var x in queue.GetConsumingEnumerable()){
            try{
                var v=x.Value;
                static double? Number(double n)=>double.IsFinite(n)&&n>=0?Math.Round(n,3):null;
                var row=JsonSerializer.Serialize(new {
                    time=x.At,version=1,session=x.Session,kind=v.Event.ToString(),path=v.Path.ToString(),
                    strict=x.Strict,threshold=VoiceGuard.Threshold(x.Strict),echoOn=x.EchoOn,denoise=x.Denoise,
                    calibrated=x.Calibrated,lagMs=x.LagMs,playback=v.Playback,aligned=v.Aligned,
                    personal=v.Personal,mic=Number(v.Mic),afterEcho=Number(v.Echo),afterDenoise=Number(v.Clean),
                    distance=v.Distance<2?Number(v.Distance):null,votes=v.Votes<0?(int?)null:v.Votes,
                    speaker=Number(v.Score??-1),micPeakDb=v.PeakDb,residualPeakDb=v.ResidualDb
                })+"\n";
                Directory.CreateDirectory(folder);
                if(File.Exists(file)&&new FileInfo(file).Length+Encoding.UTF8.GetByteCount(row)>limit)
                    File.Move(file,prior,true);
                File.AppendAllText(file,row);
                Failed=false;
            }catch(Exception){Failed=true;} // audio must continue on read-only/full disks
        }
    }
}

