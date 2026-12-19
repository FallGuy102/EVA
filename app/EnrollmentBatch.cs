namespace Luma;

// Transient features only. A complete profile still requires three different
// sentence slots, two agreeing short calls and one longer greeting.
sealed class EnrollmentBatch {
    readonly VoiceGuard.Reference?[] slots=new VoiceGuard.Reference?[3];
    readonly List<float[]> shortCalls=new();
    internal readonly List<VoiceGuard.Reference> Examples=new();
    internal readonly List<float[]> Calls=new();
    internal int Next {get;private set;}
    internal string Hint {get;private set;}="";
    internal bool Complete=>Examples.Count==3&&Calls.Count==3;
    internal bool HasProgress=>slots.Any(x=>x!=null);

    static (double a,double b) Pair(VoiceGuard.Reference x,VoiceGuard.Reference y)
        =>(VoiceGuard.Similarity(x.Cam,y.Cam),VoiceGuard.Similarity(x.Er,y.Er));
    static bool Agrees((double a,double b) p)=>p.a>=.40&&p.b>=.32;
    // Leave out the sample being judged. All embeddings are unit vectors,
    // so the norm of the sum of the other two is sqrt(2+2*cos).
    static bool Consensus((double a,double b)[] pairs){
        if(pairs.All(Agrees))return true;
        if(pairs.Count(Agrees)<2||pairs.Any(p=>p.a<.32||p.b<.25))return false;
        for(int i=0;i<3;i++){
            var x=pairs[(i+1)%3];var y=pairs[(i+2)%3];var other=pairs[i];
            if((x.a+y.a)/Math.Sqrt(2+2*other.a)<.40||
               (x.b+y.b)/Math.Sqrt(2+2*other.b)<.32)return false;
        }
        return true;
    }
    int oldest;
    internal void AddVoice(VoiceGuard.Reference x){
        if(Next>=3)throw new InvalidOperationException();
        slots[Next]?.Clear();slots[Next]=x;Hint="";
        int missing=Array.FindIndex(slots,v=>v==null);
        if(missing>=0){Next=missing;return;}
        var p=new[]{Pair(slots[1]!,slots[2]!),Pair(slots[0]!,slots[2]!),Pair(slots[0]!,slots[1]!)};
        if(Consensus(p)){
            Examples.AddRange(slots.Select(v=>v!));Next=3;return;
        }
        // Each pair index is the missing sentence. If there is no pair,
        // rotate through the three slots instead of pinning the first voice.
        int keep=-1;
        for(int i=0;i<p.Length;i++){
            if(!Agrees(p[i]))continue;
            if(keep<0||p[i].a+p[i].b>p[keep].a+p[keep].b)keep=i;
        }
        Next=keep>=0?keep:oldest;
        oldest=(Next+1)%3;
        slots[Next]!.Clear();slots[Next]=null;
        Hint=keep>=0?"已保留两句，只需补读下方这句":"请按平时的音量补读下方这句";
    }
    internal void AddCall(float[] pattern){
        if(pattern.Length<240||pattern.Length>PersonalWake.Limit||pattern.Length%24!=0||
           pattern.Any(x=>!float.IsFinite(x))||!pattern.Any(x=>x!=0)||Calls.Count<2&&pattern.Length>24*135)
            throw new InvalidDataException("没录到完整的名字，请单独喊一声");
        Hint="";
        if(Calls.Count==2){Calls.Add(pattern);Next=6;return;}
        if(Calls.Count>=3)throw new InvalidOperationException();
        if(shortCalls.Count==0){
            shortCalls.Add(pattern);Next=4;return;
        }
        float best=.48f;float[]? match=null;
        foreach(var prior in shortCalls){
            float d=PersonalWake.Distance(prior,pattern);
            if(d<=best){best=d;match=prior;}
        }
        if(match!=null){
            foreach(var prior in shortCalls)if(prior!=match)Array.Clear(prior);
            shortCalls.Clear();Calls.Add(match);Calls.Add(pattern);Next=5;return;
        }
        if(shortCalls.Count==2){Array.Clear(shortCalls[0]);shortCalls.RemoveAt(0);}
        shortCalls.Add(pattern);Next=4;
        Hint="三句声纹已保留，再自然地喊一次";
    }
    internal void Clear(){
        foreach(var x in slots)x?.Clear();
        foreach(var x in shortCalls)Array.Clear(x);
        foreach(var x in Calls)Array.Clear(x);
        Array.Clear(slots);shortCalls.Clear();Examples.Clear();Calls.Clear();
        Next=oldest=0;Hint="";
    }
}