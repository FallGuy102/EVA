using System.Security.Cryptography;

namespace Luma;

// Speaker-bound pronunciation features. Four base calls and optional playback samples.
sealed class FieldCalls : IDisposable {
    internal const int Basic=4,Count=6;
    const int RecordSize=4+PersonalWake.Limit*4;
    internal float[][] CopyCalls()=>calls.Select(x=>x.ToArray()).ToArray();
    internal float[][] BaseCopy()=>calls.Take(Basic).Select(x=>x.ToArray()).ToArray();
    internal static string FileName=>Path.Combine(Sys.Home,"preferences","eva-calls.bin");
    readonly float[][] calls;
    internal readonly float Limit;
    internal static bool Valid(float[] x)=>x.Length is >=240 and <=PersonalWake.Limit&&x.Length%24==0&&x.All(float.IsFinite);
    internal FieldCalls(float[][] items){
        if(items.Length is not (Basic or Count)||!items.All(Valid))throw new InvalidDataException("校准样本不完整");
        var nearest=items.Select((x,i)=>items.Where((_,j)=>j!=i).Min(y=>PersonalWake.Distance(x,y))).Order().ToArray();
        int pivot=items.Length==Basic?2:3;
        if(nearest[pivot]>.22f)throw new InvalidDataException("样本差异过大，请减少外放干扰后重试");
        Limit=Math.Clamp(nearest[pivot]+.025f,.092f,.145f);
        calls=items;
    }
    internal static float[] Features(float[] audio)=>PersonalWake.Describe(audio,.035f);
    internal bool Match(float[] audio)=>Match(audio,out _);
    internal bool Match(float[] audio,out bool close){
        close=false;
        var x=Features(audio);
        try{
            if(!Valid(x))return false;
            float best=2,next=2;
            foreach(var y in calls){
                float d=PersonalWake.Distance(y,x);
                if(d<best){next=best;best=d;}else if(d<next)next=d;
            }
            close=next<=.070f&&best<=.055f;
            return best<=Limit&&next<=Limit+.04f&&best*.7f+next*.3f<=Limit;
        }finally{Array.Clear(x);}
    }
    static byte[] Key(byte[] owner)=>SHA256.HashData([.."EVA-calls-v1"u8,..owner]);
    internal static void Save(string file,byte[] owner,List<float[]> entries){
        var fit=new FieldCalls(entries.ToArray());
        var buffer=new byte[fit.calls.Length*RecordSize];
        try{
            using var stream=new MemoryStream(buffer);
            using var writer=new BinaryWriter(stream);
            foreach(var x in fit.calls){writer.Write(x.Length);foreach(float v in x)writer.Write(v);}
            var cipher=ProtectedData.Protect(buffer,Key(owner),DataProtectionScope.CurrentUser);
            try{File.WriteAllBytes(file+".new",cipher);File.Move(file+".new",file,true);}
            finally{Array.Clear(cipher);if(File.Exists(file+".new"))File.Delete(file+".new");}
        }finally{Array.Clear(buffer);}
    }
    internal static FieldCalls? Load(string file,byte[] owner){
        if(!File.Exists(file))return null;
        var list=new List<float[]>();
        try{
            if(new FileInfo(file).Length>128*1024)return null;
            var bytes=ProtectedData.Unprotect(File.ReadAllBytes(file),Key(owner),DataProtectionScope.CurrentUser);
            try{
                using var reader=new BinaryReader(new MemoryStream(bytes));
                if(bytes.Length!=Basic*RecordSize&&bytes.Length!=Count*RecordSize)throw new InvalidDataException();
                for(int i=0;i<bytes.Length/RecordSize;i++){
                    int size=reader.ReadInt32();
                    if(size is <240 or >PersonalWake.Limit||size%24!=0)throw new InvalidDataException();
                    var x=new float[size];list.Add(x);
                    for(int j=0;j<size;j++)x[j]=reader.ReadSingle();
                }
                return new FieldCalls(list.ToArray());
            }finally{Array.Clear(bytes);}
        }catch(Exception e) when(e is IOException or InvalidDataException or CryptographicException or UnauthorizedAccessException){
            foreach(var x in list)Array.Clear(x);
            return null;
        }
    }
    public void Dispose(){foreach(var x in calls)Array.Clear(x);}
}

sealed partial class VoiceGuard {
    internal FieldCalls? Field {get; private set;}
}

sealed partial class Utterances {
    internal WakeTrace? Trace;
    int staggerHold;
    int nextBed;
    // Singing or percussion may keep the ordinary VAD active. Only examine
    // the local energy peak for an enrolled name, never trim the ASR input.
    bool OverBed(float[] clip){
        if(strict||signalled||owner?.Field==null||spot==null||nextBed>0||
           !(playback||echoHold>0||fieldRendering)||HomeOpen?.Invoke()==true)return false;
        var (a,b,active)=VoiceGuard.Bounds(clip,.035f);
        if(active<2240||active>16800||b-a>21120||clip.Length-b<480||clip.Length-b>11200)return false;
        nextBed=4000;
        if(!owner.Field.Match(clip))return false;
        Trace?.Personal();
        int votes=OffsetVotes(spot,clip,a,b);
        Trace?.Votes(votes);
        if(votes==0)return false;
        Trace?.Light("外放校准");
        signalled=true;wakeAt=audio.Count;firstWakeSample=Math.Max(0,audio.Count-clip.Length+a);
        retryAt=retries=0;
        captions?.Reset();previewAt=wakeAt+4800;
        LightNow();
        return true;
    }
    // Replay the SAME complete voiced span at two offsets. Padding changes
    // chunk alignment without feeding synthetic silence into live VAD or ASR.
    internal static int OffsetVotes(LiveWake detector,float[] clip,int a,int b){
        int hits=0;
        foreach(int pad in new[]{4800,10400}){
            var window=new float[pad+b-a];
            try{
                Array.Copy(clip,a,window,pad,b-a);
                if(detector.Isolated(window))hits++;
            }finally{Array.Clear(window);}
        }
        return hits;
    }
    bool FieldProbe(float[] clip,int start,int end,int active,float d){
        if(strict||signalled||spot==null||owner==null||HomeOpen?.Invoke()==true||
           active>17600||end-start>21300||staggerHold>0)return false;
        bool close=false;
        bool enrolled=owner.Field?.Match(clip,out close)==true;
        if(enrolled)Trace?.Personal();
        if(!enrolled&&d>.215f)return false;
        staggerHold=12800;
        int hits=OffsetVotes(spot,clip,start,end);
        Trace?.Votes(hits);
        bool music=playback||echoHold>0||fieldRendering;
        // A tight pair of personal examples can open listening alone only in quiet.
        bool ok=AcceptField(enrolled,hits,music,d,close);
        if(ok)Trace?.Light(enrolled?"个人校准":"错位复听");
        return ok;
    }
    internal static bool AcceptField(bool enrolled,int hits,bool music,float d,bool close=false)=>
        enrolled&&(hits>0||close&&!music)||hits==2&&d<=(music?.175f:.205f)||
        hits==1&&d<=(music?.14f:.155f);
    bool fieldRendering;
}

// Single decoder writer. UI reads immutable strings. No text or audio is retained.
sealed class WakeTrace {
    internal Action<WakeSnapshot>? Record;
    void Save(){
        var write=Record;if(write==null)return;
        var path=light switch {
            ""=>WakePath.None,"实时唤醒"=>WakePath.Live,"个人发音" or "个人校准"=>WakePath.Personal,
            "外放复听" or "外放校准"=>WakePath.Music,"双路命中"=>WakePath.Joint,"原声辅助"=>WakePath.MicAssist,
            "近音唤醒"=>WakePath.Alias,"短呼叫"=>WakePath.Short,"错位复听"=>WakePath.Offset,_=>WakePath.Other
        };
        var code=result switch {
            "已等指令"=>WakeEvent.Listening,"未检测到连续人声"=>WakeEvent.NoSpeech,
            "整句含 EVA"=>WakeEvent.Name,"接续指令"=>WakeEvent.FollowUp,
            "曾亮圈 · 整句无 EVA" or "整句无 EVA"=>WakeEvent.NoName,"无转写"=>WakeEvent.NoText,
            "声纹不匹配 · 未执行" or "开头声纹不匹配 · 未执行" or "句尾声纹变化 · 未执行"=>WakeEvent.SpeakerMiss,
            "声音太短或太轻 · 请说完整一点"=>WakeEvent.TooShort,""=>WakeEvent.Segment,_=>WakeEvent.Rejected
        };
        write(new(code,path,music,aligned,personal,mic,aec,clean,distance,hits,score));
    }
    readonly Queue<string> rows=new();
    internal volatile string Summary="";
    bool music,aligned,personal;
    float mic=-1,aec=-1,clean=-1,distance=2;
    int hits=-1;
    double? score;
    string light="",result="";
    int preRoll;
    internal void Advance(int samples,bool open){
        if(open||light!=""){preRoll=0;return;}
        preRoll+=samples;
        if(preRoll>=19200){
            if(personal||hits>=0){
                result="未检测到连续人声";
                Finish(true);
            }else{
                if(Record!=null&&Math.Max(mic,Math.Max(aec,clean))>=.25f){result="未检测到连续人声";Save();}
                Reset();
            }
        }
    }
    internal void Scene(bool render,bool echo){music|=render||echo;aligned|=echo;}
    internal void Paths(float input,float post,float filtered){
        mic=Math.Max(mic,input);aec=Math.Max(aec,post);clean=Math.Max(clean,filtered);
    }
    internal void Distance(float d)=>distance=Math.Min(distance,d);
    internal void Personal()=>personal=true;
    internal void Votes(int count)=>hits=count;
    internal void Speaker(double value)=>score=value;
    internal void Light(string source){if(light=="")light=source;}
    internal void Result(string state)=>result=state;
    static string Value(float v)=>v<0?"—":v.ToString("F2");
    internal void Finish(bool speech){
        if(speech||light!=""||result!=""){
            Save();
            string scene=aligned?"外放已对齐":music?"外放未对齐":"无外放参考";
            string state=result!=""?result:light!=""?"已亮圈":"未确认唤醒";
            string voice=score is double x?(x<0?"过短":x.ToString("F2")):"未测";
            string label=light!=""?" · "+light:"";
            var row=$"{DateTime.Now:HH:mm:ss}  {state}{label} · {scene}\n声纹 {voice}  ·  发音距离 {(distance<2?Value(distance):"—")}"+(personal?" · 校准命中":"")+(hits<0?"":$" · 复听 {hits}/2");
            if(aec>=0)row+=$"\n原声 {Value(mic)}  /  消回声后 {Value(aec)}  /  降噪后 {Value(clean)}";
            if(light==""&&state=="整句无 EVA"){
                if(music&&!aligned)row+="\n未对齐外放，原声只用于诊断";
                else if(mic>=.92f&&aec<.5f&&clean<.5f)row+="\n原声像 EVA，消回声后证据不足";
                else if(aec>=.89f&&clean is >=0 and <.5f)row+="\n降噪后唤醒特征减弱";
                else if(hits==0)row+="\n两个复听窗口都未检出名字";
            }
            if(rows.Count==3)rows.Dequeue();
            rows.Enqueue(row);Summary=string.Join("\n\n",rows.Reverse());
        }
        Reset();
    }
    internal void Reset(){preRoll=0;music=aligned=personal=false;mic=aec=clean=-1;distance=2;score=null;hits=-1;light=result="";}
}
