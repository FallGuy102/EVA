namespace Luma;

// Shared by explicit playback enrollment and calibrated music wake detection.
// A daily match is immediately discarded and never updates the profile.
sealed class NameCapture : IDisposable {
    readonly float[][] patterns;
    readonly float[] history=new float[32000];
    readonly LiveWake phonemes=new();
    readonly EvaDetector? net=EvaDetector.Load();
    int recent,nextVote,strong;
    readonly int duration;
    readonly bool daily;
    float recentPeak;
    int activity;
    public void Restart(){ResetWindow();rest=activity=0;recentPeak=0;}
    int used,elapsed,next,settle,keyword,remaining,rest;
    float best=2;
    float[]? choice;
    internal NameCapture(float[][] templates,int count,bool daily=false){
        this.daily=daily;
        patterns=templates;
        if(patterns.Length<2||count<=0)throw new InvalidDataException("请先录入声纹");
        duration=Math.Clamp(patterns.Select(p=>p.Length/24*160+1440).Order().ElementAt(patterns.Length/2),4800,19200);
        remaining=count;
    }
    void ResetWindow(){
        used=elapsed=next=settle=keyword=0;best=2;
        if(choice!=null)Array.Clear(choice);
        choice=null;Array.Clear(history);phonemes.Reset();net?.Reset();recent=nextVote=strong=0;
    }
    // Daily mode borrows calibration's rolling detector. Discard its feature
    // output immediately. This path can only signal a wake, never write a sample.
    internal bool Heard(float[] frame){
        if(frame.Length==0)return false;
        float top=frame.Max(Math.Abs);
        recentPeak=Math.Max(top,recentPeak*.95f);
        if(top>=.0007f)activity=12800;else activity=Math.Max(0,activity-frame.Length);
        if(activity==0){
            if(used>0)Restart();
            return false;
        }
        var copy=frame.ToArray();
        try{
            float scale=Math.Clamp(.12f/Math.Max(.0005f,recentPeak),1,40);
            for(int i=0;i<copy.Length;i++)copy[i]*=scale;
            if(Push(copy) is {} vector){Array.Clear(vector);return true;}
            return false;
        }finally{Array.Clear(copy);}
    }
    internal float[]? Push(float[] frame){
        if(remaining==0||frame.Length==0)return null;
        if(rest>0){rest-=frame.Length;return null;}
        int n=Math.Min(frame.Length,history.Length),keep=Math.Min(used,history.Length-n);
        Array.Copy(history,used-keep,history,0,keep);
        Array.Copy(frame,frame.Length-n,history,keep,n);
        used=keep+n;elapsed+=n;
        if(phonemes.Push(frame))keyword=elapsed+4800;
        net?.Push(frame);
        if(net?.LastScore>.55f)recent=elapsed+6400;
        if(net?.LastScore>=.78f)strong=elapsed+4000;
        if(used<4000||elapsed<next)return null;
        next=elapsed+1440;
        // A late phonetic hit may coincide with the end of the name plus
        // 200-350 ms of vocals. Search back as well as right up to the edge.
        bool hit=keyword>=elapsed;
        if(!hit&&elapsed>=nextVote&&used>=duration){
            nextVote=elapsed+(recent>=elapsed?1600:4000);
            var replay=history[Math.Max(0,used-duration-3520)..used];
            try{
                var b=VoiceGuard.Bounds(replay,.035f);
                if(b.active>=2240&&Utterances.OffsetVotes(phonemes,replay,b.start,b.end)>0){
                    keyword=elapsed+3200;hit=true;
                }
            }finally{Array.Clear(replay);}
        }
        int lookback=hit?6400:0;
        for(int lag=0;lag<=lookback;lag+=1600){
            int end=used-lag;
            if(end<4000)break;
            foreach(int length in new[]{duration+1600,duration*3/2+1280}){
                int start=Math.Max(0,end-length);
                var clip=history[start..end];
                float[] item;
                try{item=FieldCalls.Features(clip);}
                finally{Array.Clear(clip);}
                if(!FieldCalls.Valid(item)){Array.Clear(item);continue;}
                float d=patterns.Min(p=>PersonalWake.Distance(p,item));
                bool close=d<=.115f;
                bool plausible=d<=.235f;
                bool candidate=close||hit&&d<=.38f||
                    daily&&strong>=elapsed&&d<=.265f;
                if(!candidate&&plausible&&d<best&&recent>=elapsed){
                    var probe=history[start..end];
                    try{
                        var (a,b,_)=VoiceGuard.Bounds(probe,.035f);
                        candidate=Utterances.OffsetVotes(phonemes,probe,a,b)>0;
                    }finally{Array.Clear(probe);}
                }
                if(candidate&&d<best){
                    if(choice!=null)Array.Clear(choice);
                    choice=item;best=d;
                    if(settle==0)settle=elapsed+3200;
                }else Array.Clear(item);
                if(start==0)break;
            }
        }
        if(choice==null||elapsed<settle)return null;
        var ready=choice;choice=null;
        ResetWindow();rest=1600;remaining--;
        return ready;
    }
    public void Dispose(){
        if(choice!=null)Array.Clear(choice);
        foreach(var p in patterns)Array.Clear(p);
        Array.Clear(history);net?.Reset();phonemes.Dispose();
    }
}
