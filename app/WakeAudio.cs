namespace Luma;

sealed partial class Utterances {
    // The microphone callback has already cancelled playback. Keep at most
    // 1.5 s before the noise filter. This private buffer is for KWS only.
    const int NameWindow=14400;
    readonly float[] nameAudio=new float[24000];
    int bufferedName,nextNameProbe,sinceName=-1;
    int retrySamples;
    internal const int RetryMs=4000;
    LiveWake? retryDetector;
    internal Action<float>? InspectDistance;
    int nextDistance;
    bool PersonalProbe(float[] block,bool final){
        if(!CanDefer||owner?.Personalized!=true||freeCaption?.Invoke()==true||audio.Count<4800)return false;
        if(!final&&(nextDistance>0||block.Length==0||!started&&!signalled&&recentPeak<.0004f))return false;
        int n=Math.Min(audio.Count,27200);
        if(started&&audio.Count-voiceStart>36000)return false;
        var clip=audio.GetRange(audio.Count-n,n).ToArray();
        try{
            LevelName(clip);
            if(OverBed(clip)){
                if(final){ListenAfterPause();return true;}
                return false;
            }
            var (start,end,active)=VoiceGuard.Bounds(clip);
            int gap=n-end+960;
            if(active<2240||end-start>25280||(!final&&(gap<1120||gap>8400)))return false;
            if(!final&&gap>2400&&gap<5440&&(!signalled||gap<3200))return false;
            nextDistance=1280;
            float distance=owner.NameDistance(clip);
            Trace?.Distance(distance);
            InspectDistance?.Invoke(distance);
            // A short call needs a close personal match. A longer greeting
            // has a different rhythm, especially with a legacy "你好" template.
            float limit=owner.QuietNameLimit;
            if(playback||echoHold>0){
                if(signalled)limit=.175f;
                else if(owner.LongerGreeting(active))limit=.16f;
            }
            if(distance>limit&&!FieldProbe(clip,start,end,active,distance))return false;
            Trace?.Light("个人发音");
            if(!signalled){
                signalled=true;wakeAt=audio.Count;firstWakeSample=Math.Max(0,audio.Count-n);
                retryAt=retries=0;
                captions?.Reset();previewAt=wakeAt+4800;
                LightNow();
            }
            if(!final&&gap<5600&&(gap<3200||audio.Count==wakeAt||distance>owner.QuietNameLimit))return false;
            // End only an isolated name. Its score is never a speaker score,
            // a confirmation, or a command. A new voice must pass independently.
            ListenAfterPause();return true;
        }finally{Array.Clear(clip);}
    }

    // A weak match on the name alone must not veto an exact acoustic
    // transcription. Discard every other result, including inline commands.
    bool BareRescue(float[] clip){
        if(!CanDefer||freeCaption?.Invoke()==true||clip.Length>48000)return false;
        var (a,b,active)=VoiceGuard.Bounds(clip);
        if(active<2240||active>18000||b-a>24400)return false;
        var isolated=new float[b-a+9600];
        Array.Copy(clip,a,isolated,3200,b-a);
        try{
            string word=enhancer.Dictate(isolated);
            return DotWake.Bare(word)||DotWake.ListenOnly(word,false)||!strict&&DotWake.NearCall(word);
        }finally{Array.Clear(isolated);}
    }
    internal bool Retrying=>retrySamples>0;
    // Music may mask the greeting while the final two syllables survive.
    // Only recheck a short owner-verified phrase at the end of playback VAD.
    // Both the name window and the longer greeting must agree at the same
    // instant. Neither the transcript nor this audio can be used as an action.
    bool RecheckGreeting(string heard,float[] clip){
        if(!CanDefer||spot==null||!playback||signalled||freeCaption?.Invoke()==true||
           clip.Length>48000||DotWake.Wake(heard,out _))return false;
        if(!Regex.IsMatch(Sys.Clean(heard),@"^[\u4e00-\u9fff][一衣伊依壹艾爱诶][晚婉挖洼蛙哇娃瓦歪啊丸]$"))return false;
        var (_,end,active)=VoiceGuard.Bounds(clip);
        if(active<4800||active>19200)return false;
        bool MatchAt(int t,int n){
            var window=clip[Math.Max(0,t-n)..t];
            try{return spot.Isolated(window);}
            finally{Array.Clear(window);}
        }
        // The last 300 ms can be residual backing audio, including VAD padding.
        for(int t=end/800*800;t>=Math.Max(9600,end-4800);t-=800)
            if(MatchAt(t,12800)&&MatchAt(t,17600))return true;
        return false;
    }
    internal void OfferRetry(string heard,float[]? evidence=null){
        if(!CanDefer||spot==null)return;
        var text=Sys.Clean(heard);
        bool near=Regex.IsMatch(text,@"^(?:hey|嘿|嗨)?[一衣伊依壹艾爱诶][晚婉挖洼蛙哇娃瓦歪啊万碗丸玩完]$");
        if(!near&&text.Length is >0 and <=3&&evidence!=null){
            // A borderline phonetic match can open a brief retry even if
            // the ASR spelling is unfamiliar. This attempt never lights the orb.
            var (start,end,active)=VoiceGuard.Bounds(evidence);
            if(active>=2880&&end-start<=19200){
                var speech=evidence[start..end];
                try{near=(retryDetector??=new LiveWake(.08f)).Isolated(speech);}
                finally{Array.Clear(speech);}
            }
        }
        if(!near)return;
        retrySamples=RetryMs*16;
        WakeObservation?.Invoke("像是 EVA · 请再喊一声");
    }
    bool secondChance;
    void MarkName(){sinceName=0;secondChance=Retrying;retrySamples=0;}
    void ResetNameAudio(){
        nextBed=nextDistance=0;
        if(bufferedName>0)Array.Clear(nameAudio,0,bufferedName);
        bufferedName=nextNameProbe=0;sinceName=-1;
    }
    void BufferNameAudio(float[] block){
        staggerHold=Math.Max(0,staggerHold-block.Length);
        nextBed=Math.Max(0,nextBed-block.Length);
        nextDistance=Math.Max(0,nextDistance-block.Length);
        if(!CanDefer||spot==null)return;
        retrySamples=Math.Max(0,retrySamples-block.Length);
        if(sinceName>=0)sinceName=Math.Min(nameAudio.Length,sinceName+block.Length);
        nextNameProbe=Math.Max(0,nextNameProbe-block.Length);
        int n=Math.Min(block.Length,nameAudio.Length);
        int keep=Math.Min(bufferedName,nameAudio.Length-n);
        if(keep<bufferedName)Array.Copy(nameAudio,bufferedName-keep,nameAudio,0,keep);
        Array.Copy(block,block.Length-n,nameAudio,keep,n);
        bufferedName=keep+n;
    }
    float MaxPower(int start,int end){
        float max=0;
        for(int i=start;i+320<=end;i+=320){
            float energy=0;
            for(int j=i;j<i+320;j++)energy+=nameAudio[j]*nameAudio[j];
            max=Math.Max(max,energy);
        }
        return max;
    }
    bool CheckNameSlice(int end,bool sensitive){
        if(spot==null||end<4800)return false;
        var copy=nameAudio[Math.Max(0,end-NameWindow)..end];
        try{
            LevelName(copy);
            return spot.Isolated(copy)||sensitive&&(retryDetector??=new LiveWake(.08f)).Isolated(copy);
        }finally{Array.Clear(copy);}
    }
    void ProbeBeforeDenoise(){
        if(!CanDefer||spot==null||signalled||nextNameProbe>0||bufferedName<4800||
            filter==null&&!Retrying)return;
        int start=Math.Max(0,bufferedName-NameWindow);
        float peak=MaxPower(start,bufferedName);
        if(peak<.0001f||MaxPower(bufferedName-640,bufferedName)>peak*.15f)return;
        // Avoid continually running a second stream through silence or music.
        if(MaxPower(Math.Max(0,bufferedName-5600),bufferedName)<peak*.08f)return;
        nextNameProbe=Retrying?800:2400;
        if(!CheckNameSlice(bufferedName,Retrying))return;
        signalled=true;wakeAt=audio.Count;firstWakeSample=Math.Max(0,wakeAt-19200);
        retryAt=retries=0;
        captions?.Reset();previewAt=wakeAt+(captions?.CanStream==true?0:4800);
        LightNow();
    }
    bool PauseAfterName(){
        if(!signalled||sinceName<6400||!CanDefer)return false;
        int end=bufferedName-sinceName;
        sinceName=-1;
        if(end<4800)return false;
        float peak=MaxPower(Math.Max(0,end-NameWindow),end);
        float tail=MaxPower(end+1280,bufferedName);
        if(peak<=0||tail>peak*.18f)return false;
        if(tail>peak*.04f){
            // A steady residual bed is acceptable only with a playback
            // reference. A new burst separated by quiet may be a command.
            if(!playback&&echoHold==0)return false;
            for(int i=end+1600;i+800<=bufferedName;i+=800)
                if(MaxPower(i,i+800)<tail*.20f)return false;
        }
        if(!CheckNameSlice(end+800,secondChance))return false;
        ListenAfterPause();
        return true;
    }
}
