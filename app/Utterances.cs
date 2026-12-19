using SherpaOnnx;

namespace Luma;

// Both live capture and the offline regression suite feed this decoder in 50 ms blocks.
sealed partial class Utterances : IDisposable {
    readonly SpeechEnhancer enhancer;
    readonly Action<float[]>? sample;
    readonly NoiseFilter? filter;
    readonly VoiceGuard? owner;
    readonly bool strict;
    readonly Action<bool>? verified;
    internal Action<string>? Rejected;
    internal Func<bool>? HomeOpen;
    internal Action<string>? HomeOnly;
    // A weak match in a visible personal turn gets a local-only decode.
    // It never enters the verified-result stream or any confirmation path.
    bool TryHomeOnly(float[] clip,bool forced){
        if(strict||HomeOnly==null||HomeOpen?.Invoke()!=true||VoiceGuard.Bounds(clip).active<1600)return false;
        InspectAsrInput?.Invoke(clip);
        AsrDuration?.Invoke(clip.Length);
        var text=enhancer.Resolve(clip,false);
        if(HomeOpen())HomeOnly(text);
        if(forced)ResetVad();
        EndSegment();return true;
    }
    void Reject(string reason){
        Trace?.Result(reason);
        if(Rejected!=null)Rejected(reason);
        else verified?.Invoke(false);
    }
    const string TooShort="声音太短或太轻 · 请说完整一点";
    const string Mismatch="声纹不匹配 · 未执行";
    internal Action<double>? InspectTestScore,InspectPreviewScore;
    internal Action<float[]>? InspectAsrInput,InspectFiltered;
    internal Action<int>? AsrDuration;
    internal Action<string>? WakeObservation;
    // This channel has no transcript or command payload. false lights the
    // orb, true starts a fresh, speaker-checked follow-up after an isolated call.
    internal Action<bool>? GuardedWake;
    bool pendingOwner,checkedMusicPause;
    bool CanDefer=>GuardedWake!=null&&owner!=null&&sample==null&&DotWake.Eva;
    void LightNow(){
        if(CanDefer){
            Trace?.Light("实时唤醒");
            MarkName();
            pendingOwner=true;
            GuardedWake!(false);
        }else notify(DotWake.Name,false,0);
    }
    readonly SpeechPreview? captions;
    readonly Func<bool>? freeCaption;
    int previewAt,lastVoiceAt,shortProbeAt,wakeAt,quietFrames;
    bool freeChecked;
    int nextOwnerCheck;
    // Only the name, never a draft, goes to the command listener before final.
    // Keep the command and its full speaker verification on the final path.
    readonly LiveWake? spot;
    bool signalled,recheckedName;
    int retryAt,retries,firstWakeSample,voiceStart,echoHold;
    bool playback;
    int edgeAt;
    float recentPeak;
    // Keep a short, post-echo copy only for a very soft isolated name.
    // This buffer is never passed to the command decoder.
    readonly float[] softName=new float[19200];
    int softFrames,softRecent;
    bool useSoft;
    void RememberSoftName(float[] block){
        if(spot==null||owner==null||filter==null)return;
        float peak=block.Max(Math.Abs);
        if(echoHold>0||playback||block.Length>softName.Length||peak>.022f){
            if(softFrames>0)Array.Clear(softName);
            softFrames=softRecent=0;
            return;
        }
        softRecent=peak>=.0004f?10400:Math.Max(0,softRecent-block.Length);
        int n=Math.Min(softFrames,softName.Length-block.Length);
        Array.Copy(softName,softFrames-n,softName,0,n);
        block.CopyTo(softName,n);softFrames=n+block.Length;
    }
    bool QuietProbe(float[] data,bool confirm=false){
        if(softFrames<8000||owner==null||spot==null||echoHold>0||playback)return false;
        int len=Math.Min(softFrames,data.Length);
        Array.Clear(data);
        Array.Copy(softName,softFrames-len,data,data.Length-len,len);
        LevelName(data);
        var b=VoiceGuard.Bounds(data);
        int gap=data.Length-b.end;
        if(b.active<2880||b.end-b.start>10000||gap<(confirm?5600:1760)||gap>6560)return false;
        if(!spot.Isolated(data))return false;
        if(confirm||CanDefer)return true;
        owner.Verify(data,strict,out double score);
        InspectPreviewScore?.Invoke(score);
        return VoiceGuard.MayWake(score,strict,data);
    }
    // The VAD and keyword spotter have their own gain, but the speaker
    // encoder used to measure a much quieter copy against a fixed floor.
    // Level only the short wake probe, never the command or enrollment.
    static void LevelName(float[] clip){
        float peak=clip.Max(Math.Abs);
        if(peak<.0004f||peak>=.04f)return;
        float factor=Math.Min(12,.04f/peak);
        for(int i=0;i<clip.Length;i++)clip[i]*=factor;
    }
    bool PreviewOwner(bool wake=false){
        if(owner==null)return true;
        int n=Math.Min(19200,audio.Count);
        var tail=new float[n];
        audio.CopyTo(audio.Count-n,tail,0,n);
        try{
            if(wake)LevelName(tail);
            owner.Verify(tail,strict,out double score);
            InspectPreviewScore?.Invoke(score);
            bool ok=VoiceGuard.MayWake(score,strict,tail);
            if(wake&&!ok)WakeObservation?.Invoke(score<0?"疑似 EVA · 声音太轻或太短":"疑似 EVA · 声纹未通过");
            return ok;
        }
        finally{Array.Clear(tail);}
    }
    // A keyword hit is not permission to promote a draft. If the final
    // contained a complete app action but lost the name, decode the SAME
    // audio with quiet margins. Require both the name and the exact action.
    internal static string RecheckApp(string final,Func<string> retry){
        if(!DotWake.Eva||DotWake.Wake(final,out _))return final;
        var plain=Sys.Clean(final);
        var m=Regex.Match(plain,@"^(?:请|帮我|请帮我)?(?:打开|启动|切换到)([\p{L}0-9]{2,24})$");
        if(!m.Success||!WindowTargets.Known(m.Groups[1].Value))return final;
        string second=retry();
        return DotWake.Wake(second,out var body)&&Sys.Clean(body)==plain?second:final;
    }
    string RetryWithMargins(float[] samples){
        var b=VoiceGuard.Bounds(samples);
        if(b.end<=b.start)return "";
        var padded=new float[b.end-b.start+12800];
        Array.Copy(samples,b.start,padded,6400,b.end-b.start);
        try{return enhancer.Dictate(padded);}
        finally{Array.Clear(padded);}
    }
    void LookForName(float[] block,bool onset){
        if(spot==null||signalled||!started)return;
        // Start with a short replay on speech onset. Feeding several seconds
        // of quiet playback into the keyword model can hide the first word.
        int n=onset?Math.Min(audio.Count,10400):block.Length;
        var keyword=new float[n];
        audio.CopyTo(audio.Count-n,keyword,0,n);
        float[]? raw=null;
        if(audio.Count-voiceStart<25600){
            int count=onset?Math.Min(audio.Count,14400):block.Length;
            raw=new float[count];audio.CopyTo(audio.Count-count,raw,0,count);
        }
        bool hit;
        try{
            float lift=Math.Min(gain,.85f/Math.Max(.0001f,keyword.Max(Math.Abs)));
            if(lift>1.01f)for(int i=0;i<n;i++)keyword[i]*=lift;
            hit=spot.Push(keyword,raw);
        }finally{Array.Clear(keyword);if(raw!=null)Array.Clear(raw);}
        bool retry=retryAt>0&&audio.Count>=retryAt;
        if(!hit&&!retry)return;
        if(!CanDefer&&!PreviewOwner(true)){
            if(hit)retries=0;
            retryAt=retries++<2?audio.Count+2400:0;
            return;
        }
        firstWakeSample=Math.Max(0,audio.Count-19200);
        signalled=true;wakeAt=audio.Count;retryAt=retries=0;
        captions?.Reset();previewAt=audio.Count+(captions?.CanStream==true?0:4800);
        LightNow();
    }
    // At a syllable boundary the streaming keyword detector may still need
    // right context. Flush a throwaway COPY with silence, never the main
    // recognizer. The original waveform remains intact for a continuous command.
    void ProbeNameEdge(float[] block,float peak){
        if(spot==null||signalled||!DotWake.Eva||sample!=null)return;
        recentPeak=Math.Max(peak,recentPeak*.91f);
        if(!started||audio.Count<edgeAt||audio.Count<4800||recentPeak<.0004f)return;
        int n=Math.Min(audio.Count,14400);
        // Check a short falling edge, not the VAD end-of-utterance timeout.
        float tail=0;
        for(int i=Math.Max(0,block.Length-240);i<block.Length;i++)tail=Math.Max(tail,Math.Abs(block[i]));
        if(tail>recentPeak*.16f)return;
        edgeAt=audio.Count+800;
        var probe=new float[n+1600];
        audio.CopyTo(audio.Count-n,probe,0,n);
        try{
            LevelName(probe);
            var b=VoiceGuard.Bounds(probe);
            int gap=n-b.end+960;
            if(b.active<2880||gap<0||gap>1920)return;
            if(!spot.Isolated(probe))return;
            if(owner!=null&&!CanDefer){
                owner.Verify(probe,strict,out double score);
                InspectPreviewScore?.Invoke(score);
                if(!VoiceGuard.MayWake(score,strict,probe))return;
            }
            signalled=true;wakeAt=audio.Count;firstWakeSample=Math.Max(0,audio.Count-19200);
            retryAt=retries=0;
            captions?.Reset();previewAt=audio.Count+(captions?.CanStream==true?0:4800);
            LightNow();
        }finally{Array.Clear(probe);}
    }
    // A very short name may be decoded in the wrong language when it
    // includes music before or after it. Only retry after both the live
    // keyword and the caller passed. Never infer a name from a spelling,
    // drop a detected command or accept a command from this second pass.
    bool ConfirmShortCall(float[] clip,string heard){
        if(!signalled||!playback||owner==null||recheckedName||!DotWake.Eva||
           DotWake.Wake(heard,out _)||Sys.Clean(heard).Length>4)return false;
        var (start,end,active)=VoiceGuard.Bounds(clip);
        if(active<2880||active>12800||end<=start||end-start>17600)return false;
        recheckedName=true;
        var centered=new float[end-start+9600];
        Array.Copy(clip,start,centered,3200,end-start);
        try{
            if(!owner.Verify(centered,strict,out double score)||!VoiceGuard.MayWake(score,strict,centered))return false;
            return DotWake.Bare(enhancer.Resolve(centered));
        }finally{Array.Clear(centered);}
    }
    void ListenAfterPause(int keepFrom=-1){
        int count=Math.Min(audio.Count,keepFrom<0?2400:Math.Max(2400,audio.Count-keepFrom));
        var margin=audio.GetRange(audio.Count-count,count);
        Trace?.Result("已等指令");
        signalled=false;
        ResetVad();frame.Clear();EndSegment();
        audio.AddRange(margin);margin.Clear();
        GuardedWake!(true);
    }
    // Residual vocals can keep the VAD open across a pause. Compare short
    // frames to the name itself and repeat KWS on just the name. Never
    // forward this cropped audio as a command or a speaker match.
    bool PausedOverMusic(){
        if(!CanDefer||!signalled||!playback||spot==null||checkedMusicPause)return false;
        // Denoising emits variable-sized frames. Test once on crossing
        // 400 ms even when there is no frame exactly at that timestamp.
        if(audio.Count-wakeAt<6400)return false;
        checkedMusicPause=true;
        int start=Math.Max(0,wakeAt-14400);
        float PeakEnergy(int from,int to){
            float peak=0;
            for(int i=from;i+320<=to;i+=320){
                float energy=0;
                for(int j=i;j<i+320;j++)energy+=audio[j]*audio[j];
                peak=Math.Max(peak,energy);
            }
            return peak;
        }
        float call=PeakEnergy(start,wakeAt);
        float tail=PeakEnergy(wakeAt+1280,audio.Count);
        // Background singing may have started the VAD well before EVA.
        // Use the last 900 ms around the keyword as the reference instead.
        if(call<=0||tail>call*.04f)return false;
        var clip=audio.GetRange(start,wakeAt-start+800).ToArray();
        try{
            if(!spot.Isolated(clip))return false;
            ListenAfterPause();
            return true;
        }finally{Array.Clear(clip);}
    }
    // End only a confirmed, isolated name early. Continuous commands
    // keep their original audio and the normal VAD hangover.
    bool ShortName(float peak){
        if(spot==null||!DotWake.Eva||sample!=null)return false;
        if(peak*gain>.045f||(softFrames>0&&peak>.00065f&&peak*gain>.006f)){quietFrames=0;return false;}
        quietFrames=Math.Min(12,quietFrames+1);
        if(quietFrames<2||(quietFrames>10&&softRecent==0)||audio.Count<6400||audio.Count<shortProbeAt||
           started&&audio.Count-voiceStart>18400)return false;
        int n=Math.Min(audio.Count,19200);
        var data=new float[n];
        audio.CopyTo(audio.Count-n,data,0,n);
        try{
            LevelName(data);
            var b=VoiceGuard.Bounds(data);
            int pause=n-b.end;
            bool isolatedSpan=b.active>=2880&&b.end-b.start<=14720&&pause>=1760&&pause<=6560;
            if(!signalled){
                if(!isolatedSpan&&(softFrames<8000||b.active>=2880&&b.end-b.start>=4800))return false;
                if(isolatedSpan)shortProbeAt=audio.Count+1600;
                if(!isolatedSpan||!spot.Isolated(data)||!CanDefer&&!PreviewOwner(true)){
                    if(!QuietProbe(data))return false;
                    useSoft=true;
                }
                shortProbeAt=0;
                firstWakeSample=audio.Count-n;signalled=true;wakeAt=audio.Count;
                captions?.Reset();previewAt=audio.Count+4800;
                LightNow();
                return false;
            }
            if(useSoft){
                if(softFrames==0||!QuietProbe(data,true))return false;
                pause=n-VoiceGuard.Bounds(data).end;
            }else if(!isolatedSpan)return false;
            // Light the orb on the first hit. A short comma still belongs
            // to a continuous request, so wait for a distinct name boundary.
            if(audio.Count==wakeAt||audio.Count-wakeAt>9600)return false;
            if(pause<5600&&(!CanDefer||useSoft||pause<3200))return false;
            if(CanDefer&&audio.Count-pause-960<=wakeAt+1600&&spot.Isolated(data)){
                // A second acoustic hit separated by a pause opens a listening
                // window only. No pending task, confirmation or lesson is run.
                ListenAfterPause();
                return true;
            }
            if(pause<5600)return false;
            shortProbeAt=audio.Count+12800;
            if(owner!=null){
                if(!owner.Verify(data,strict,out double score)||!VoiceGuard.MayWake(score,strict,data))return false;
                InspectTestScore?.Invoke(score);
            }
            var isolated=new float[n+8000];
            data.CopyTo(isolated,0);
            string heard;
            try{heard=enhancer.Resolve(isolated);}
            finally{Array.Clear(isolated);}
            if(!DotWake.Bare(heard)&&Sys.Clean(heard)!="爱娃"&&!ConfirmShortCall(data,heard))return false;
            if(owner!=null)verified?.Invoke(true);
            signalled=false;notify(DotWake.Name,true,0);
            ResetVad();frame.Clear();EndSegment();
            return true;
        }finally{Array.Clear(data);}
    }
    void Preview(float peak){
        if(captions==null||!started||audio.Count<previewAt)return;
        if(signalled&&quietFrames>=2&&audio.Count-wakeAt<6400)return;
        // A two-syllable command can finish while Qwen is decoding just
        // the name. Keep a short trailing window for the complete word.
        if(peak*gain>=.012f||signalled&&lastVoiceAt==0)lastVoiceAt=audio.Count;
        if(audio.Count-lastVoiceAt>8000)return;
        bool free=!signalled&&freeCaption?.Invoke()==true;
        if(!signalled&&!free&&DotWake.Eva)return;
        if(pendingOwner){
            if(audio.Count-wakeAt<3200)return;
            previewAt=audio.Count+3200;
            if(!PreviewOwner())return;
            pendingOwner=false;
        }
        if(!signalled&&!freeChecked){
            if(audio.Count-voiceStart<4000)return;
            previewAt=audio.Count+4800;
            if(!PreviewOwner())return;
            freeChecked=true;
        }
        // During playback the speaker can change after the wake. Check
        // the most recent voice again before showing more subtitles.
        if(playback&&owner!=null&&audio.Count-voiceStart>=16000&&audio.Count>=nextOwnerCheck){
            nextOwnerCheck=audio.Count+8000;
            if(!PreviewOwner()){
                captions.Reset();previewAt=nextOwnerCheck;
                return;
            }
        }
        int start=signalled?firstWakeSample:Math.Max(0,voiceStart-10400);
        captions.Offer(audio,start,!free);
    }
    void ResetPreview(){
        staggerHold=0;fieldRendering=false;
        musicWake?.Reset();fastConfirmed=queuedCue=false;
        ResetNameAudio();
        edgeAt=0;recentPeak=0;pendingOwner=checkedMusicPause=false;
        if(softFrames!=0)Array.Clear(softName);
        softFrames=softRecent=0;useSoft=false;
        captions?.Reset();nextOwnerCheck=previewAt=lastVoiceAt=shortProbeAt=wakeAt=quietFrames=0;freeChecked=false;
    }
    void EndSegment(){
        Trace?.Finish(started);
        ResetPreview();
        if(signalled)notify("",true,0);
        signalled=playback=recheckedName=false;retryAt=retries=firstWakeSample=voiceStart=echoHold=0;
        audio.Clear();started=false;spot?.Reset();
    }
    bool sampled;
    readonly VoiceActivityDetector vad;
    long vadSamples;
    void ResetVad(){vad.Reset();vadSamples=0;}
    readonly List<float> audio=new(64000);
    readonly List<float> frame=new(1600);
    readonly Action<string,bool,double> notify;
    bool started;
    float gain=1;
    public Utterances(Action<string,bool,double> receive,SpeechEnhancer enhanced,Action<float[]>? capture=null,
        NoiseFilter? denoiser=null,VoiceGuard? verifier=null,bool strictMode=false,Action<bool>? onVerification=null,
        Action<string>? onDraft=null,Func<bool>? allowFreeDraft=null,LiveSubtitles? gpu=null,bool enrollSentence=false) {
        if(capture==null&&onDraft!=null)captions=new SpeechPreview(enhanced,onDraft,gpu);
        freeCaption=allowFreeDraft;
        filter=denoiser;owner=verifier;strict=strictMode;verified=onVerification;
        sample=capture;
        enhancer=enhanced;
        notify=receive;
        string file=Path.Combine(Sys.Runtime,"silero_vad.onnx");
        if(!File.Exists(file))throw new FileNotFoundException("未找到语音活动检测模型");
        var cfg=new VadModelConfig();
        cfg.SileroVad.Model=file;
        cfg.SileroVad.WindowSize=512;
        cfg.SileroVad.Threshold=filter==null ? .33f : .48f;
        cfg.SileroVad.MinSpeechDuration=.105f;
        cfg.SileroVad.MinSilenceDuration=enrollSentence&&capture!=null?1.25f:.80f;
        cfg.SileroVad.MaxSpeechDuration=28;
        cfg.SampleRate=16000;cfg.NumThreads=1;cfg.Provider="cpu";
        vad=new VoiceActivityDetector(cfg,36);
        if(capture==null&&DotWake.Eva&&LiveWake.Installed)spot=new LiveWake();
    }
    public void Reset(){
        Trace?.Reset();retrySamples=0;
        ResetPreview();filter?.Reset();ResetVad();frame.Clear();audio.Clear();started=signalled=playback=recheckedName=false;retryAt=retries=firstWakeSample=voiceStart=echoHold=0;gain=1;spot?.Reset();
    }
    bool OwnerAtStart(float[] segment){
        if(owner==null)return true;
        var bounds=VoiceGuard.Bounds(segment);
        if(bounds.active<2880)return false;
        int n=Math.Min(segment.Length,bounds.start+19200);
        var beginning=segment[bounds.start..n];
        try{return owner.Verify(beginning,strict,out _);}
        finally{Array.Clear(beginning);}
    }
    bool ChangedSpeaker(float[] clip){
        if(!playback||owner==null)return false;
        var b=VoiceGuard.Bounds(clip);
        if(b.end-b.start<32000)return false;
        var tail=clip[(b.end-19200)..b.end];
        try{
            if(VoiceGuard.Bounds(tail).active<6400)return false;
            return !owner.Verify(tail,strict,out _);
        }finally{Array.Clear(tail);}
    }
    // A soft burst of music after a silent gap can occupy the entire last
    // speaker window. Require both the full utterance and the pre-gap voice
    // to pass. Later, compare BOTH transcripts so no trailing word can
    // authorize a command or change it (including negations).
    string BeforeMusic(float[] clip){
        if(!CanDefer||!signalled||owner==null||clip.Length>112000)return "";
        var energy=new float[clip.Length/320];
        for(int i=0;i<energy.Length;i++)
            for(int j=i*320;j<(i+1)*320;j++)energy[i]+=clip[j]*clip[j];
        float max=energy.Max();
        int strong=Array.FindLastIndex(energy,x=>x>=max*.04f);
        if(strong<0)return "";
        int quiet=0;
        for(int i=strong+1;i<energy.Length;i++){
            quiet=energy[i]<max*.0005f?quiet+1:0;
            if(quiet<20)continue;
            var spoken=clip[..((i-12)*320)];
            try{
                if(!owner.Verify(spoken,strict,out _)||ChangedSpeaker(spoken))return "";
                string text=enhancer.Resolve(spoken);
                return DotWake.Wake(text,out var body)&&Sys.Clean(body)!=""?text:"";
            }finally{Array.Clear(spoken);}
        }
        return "";
    }
    MusicWake? musicWake;
    bool queuedCue;
    public void Push(float[] block,bool echoAligned=false,bool fastCue=false,bool rendering=false,float micScore=-1) {
        if(block.Length==0||sampled)return;
        Trace?.Advance(block.Length,started||signalled);
        echoHold=echoAligned?19200:Math.Max(0,echoHold-block.Length);
        BufferNameAudio(block);
        RememberSoftName(block);
        queuedCue|=fastCue;
        var original=block;
        if(filter!=null)block=filter.Run(block);
        fieldRendering=rendering;
        if(CanDefer&&(echoHold>0||rendering)&&(filter!=null||micScore>=0)&&
           !signalled&&owner?.Personalized==true&&freeCaption?.Invoke()!=true){
            musicWake??=MusicWake.Create(owner.WakeExamples(),owner.QuietNameLimit);
            queuedCue|=musicWake?.Push(original,block,strict?-1:micScore,echoAligned,
                strict?null:owner.Field,Trace,filter!=null,enhancer)==true;
        }else if(musicWake!=null){musicWake.Dispose();musicWake=null;}
        if(block.Length==0)return;
        fastCue=queuedCue;queuedCue=false;
        // A bounded, fast limiter lifts quiet speech before detection, including the first syllable.
        var peak=block.Max(Math.Abs);
        float desired=Math.Clamp(.32f/Math.Max(peak,.0001f),1f,9f);
        gain=desired<gain?desired:gain+.42f*(desired-gain);
        InspectFiltered?.Invoke(block);
        audio.AddRange(block);
        if(musicWake?.Standalone==true&&!strict&&CanDefer&&freeCaption?.Invoke()!=true){
            ListenAfterPause();return;
        }
        bool done=false;
        {
            if(gain>1.01f){foreach(var v in block)frame.Add(v*gain);}
            else frame.AddRange(block);
            while(frame.Count>=512){
                vad.AcceptWaveform(frame.GetRange(0,512).ToArray());frame.RemoveRange(0,512);vadSamples+=512;
            }
            bool onset=!started&&vad.IsSpeechDetected();
            started|=onset;
            playback|=started&&echoHold>0;
            done=!vad.IsEmpty();
            if(done){
                if(playback&&owner!=null&&sample==null){
                    // The detector waits for silence before reporting an end.
                    // Verify the actual last words, not music that filled this
                    // delay. Leave 160 ms of margin. ASR gets the exact same clip.
                    var speech=vad.Front();
                    var gap=vadSamples+frame.Count-speech.Start-speech.Samples.Length;
                    Array.Clear(speech.Samples);
                    if(gap>2560&&gap<=16000&&audio.Count>gap+3200){
                        int trim=(int)gap-2560;
                        audio.RemoveRange(audio.Count-trim,trim);
                    }
                }
                vad.Pop();
            }
            if(onset)voiceStart=audio.Count;
            Trace?.Scene(rendering,echoHold>0);
            if(!done){
                if(FastBoundary(fastCue))return;
                LookForName(block,onset);
                ProbeNameEdge(block,peak);
                ProbeBeforeDenoise();
                if(PersonalProbe(block,false))return;
                if(ShortName(peak)||PausedOverMusic()||PauseAfterName())return;
                Preview(peak);
            }
            if(!started&&!done){
                // Keep the first syllable, even before the detector is certain.
                if(signalled){
                    if(audio.Count-wakeAt>8000)EndSegment();
                }else if(audio.Count>19200){
                    shortProbeAt=Math.Max(0,shortProbeAt-(audio.Count-19200));
                    audio.RemoveRange(0,audio.Count-19200);
                }
                return;
            }
        }
        bool forced=audio.Count>=16000*29;
        done|=forced;
        double level=Math.Min(1,Math.Sqrt(block.Average(v=>v*v))*13);
        if(!done)return;
        if(sample!=null){sampled=true;sample(audio.ToArray());return;}
        if(PersonalProbe(block,true))return;
        // A video can mention EVA before the owner talks. Never let a verified
        // trailing command authenticate an earlier, unrelated speaker's wake.
        // Cut only a non-owner prefix before an independently spotted call.
        if(playback&&owner!=null&&signalled&&firstWakeSample>=12800){
            var prior=audio.GetRange(0,firstWakeSample).ToArray();
            try{if(!OwnerAtStart(prior))audio.RemoveRange(0,firstWakeSample);}
            finally{Array.Clear(prior);}
        }
        bool wakeOnly=false,weakName=false,recovered=false;
        double matchScore=-1;
        string preGap="";
        if(owner!=null){
            var clip=audio.ToArray();
            bool accepted;double score;
            try{
                if(!strict&&CanDefer&&!signalled&&freeCaption?.Invoke()!=true&&spot!=null&&clip.Length<=48000){
                    var (a,b,active)=VoiceGuard.Bounds(clip);
                    if(active is >=2240 and <=11700&&b-a<=12800){
                        var call=clip[a..b];
                        try{
                            LevelName(call);
                            if(spot.IsolatedCall(call)){Trace?.Light("短呼叫");ListenAfterPause();return;}
                        }finally{Array.Clear(call);}
                    }
                }
                accepted=!signalled&&freeCaption?.Invoke()==true
                    ?owner.VerifyReply(clip,strict,out score,out recovered)
                    :owner.Verify(clip,strict,out score);
                matchScore=score;
                Trace?.Speaker(score);
                InspectTestScore?.Invoke(score);
                if(!accepted&&TryHomeOnly(clip,forced))return;
                if(!accepted&&BareRescue(clip)){
                    ListenAfterPause();return;
                }
                if(accepted&&ChangedSpeaker(clip)&&(preGap=BeforeMusic(clip))==""){
                    if(TryHomeOnly(clip,forced))return;
                    Reject("句尾声纹变化 · 未执行");
                    if(forced)ResetVad();
                    EndSegment();return;
                }
                // A borderline short clip may only arm listening. It cannot carry
                // a command, a picker response or authorization to queue a task.
                weakName=!VoiceGuard.MayWake(score,strict,clip)&&!(accepted&&HomeOpen?.Invoke()==true);
                if(!accepted&&!weakName){
                    var b=VoiceGuard.Bounds(clip);wakeOnly=b.end-b.start<20000;
                }
            }
            finally{Array.Clear(clip);}
            if(!accepted&&!wakeOnly){
                if(CanDefer&&signalled&&ShortKeywordOnly()){
                    ListenAfterPause();return;
                }
                Reject(score==-1?TooShort:Mismatch);
                if(forced)ResetVad();
                EndSegment();return;
            }
        }
        var samples=audio.ToArray();
        string result;
        try{
            InspectAsrInput?.Invoke(samples);
            AsrDuration?.Invoke(samples.Length);
            result=enhancer.Resolve(samples,signalled||freeCaption?.Invoke()!=true);
            Trace?.Result(DotWake.Wake(result,out _)?"整句含 EVA":
                HomeOpen?.Invoke()==true||freeCaption?.Invoke()==true?"接续指令":
                signalled?"曾亮圈 · 整句无 EVA":result==""?"无转写":"整句无 EVA");
            if(!strict&&CanDefer&&freeCaption?.Invoke()!=true&&DotWake.NearCall(result)){
                Trace?.Light("近音唤醒");ListenAfterPause();return;
            }
            if(owner?.Personalized==true&&SpeechEnhancer.IsSend(result)&&!VoiceGuard.Match(matchScore,true)){
                Reject("发送确认需要更清晰的声纹 · 未发送");EndSegment();return;
            }
            if(recovered&&(SpeechEnhancer.IsSend(result)||DotWake.Wake(result,out _)||
                Regex.IsMatch(Sys.Clean(result),"发送|转交|发给|交给|确认|确定"))){
                Reject("请完整重说 · 未执行");EndSegment();return;
            }
            if(preGap!=""&&(Sys.Clean(result)!=Sys.Clean(preGap)||!DotWake.Wake(result,out _))){
                Reject("句尾识别不一致 · 未执行");EndSegment();return;
            }
            if(signalled&&!wakeOnly&&!weakName&&owner!=null&&HomeOpen?.Invoke()!=true&&samples.Length<=16000*7)
                result=RecheckApp(result,()=>RetryWithMargins(samples));
            if(forced)ResetVad();
            if(CanDefer&&signalled&&(DotWake.Bare(result)||
                !DotWake.Wake(result,out _)&&Sys.Clean(result).Length<=3&&HomeOpen?.Invoke()!=true&&ShortKeywordOnly())){
                ListenAfterPause();return;
            }
            if(!weakName&&!wakeOnly&&HomeOpen?.Invoke()!=true&&RecheckGreeting(result,samples)){
                ListenAfterPause();return;
            }
            if(playback&&owner!=null&&!signalled&&DotWake.Eva&&DotWake.Wake(result,out _)&&
               samples.Length>19200&&!OwnerAtStart(samples)){
                if(HomeOpen?.Invoke()==true&&HomeOnly!=null)HomeOnly(result);
                else Reject("开头声纹不匹配 · 未执行");
            }else if(weakName){
                bool reject=DotWake.Bare(result)||result=="";
                if(reject)Reject(result==""?"没听清整句 · 未执行":TooShort);else verified?.Invoke(true);
                if(!reject){signalled=false;notify(result,true,level);}
            }else if(!wakeOnly&&result!=""&&HomeOpen?.Invoke()!=true&&ConfirmShortCall(samples,result)){
                verified?.Invoke(true);signalled=false;notify(DotWake.Name,true,level);
            }else if(wakeOnly||owner!=null&&result==""&&DotWake.Eva){
                bool bare=DotWake.Bare(result);
                if(!DotWake.Wake(result,out _)&&Sys.Clean(result).Length<=5){
                    // For a very short, borderline wake the long VAD pre-roll can
                    // contain more background vocal than caller. Retry with a
                    // quiet margin around the same complete, verified interval.
                    var (start,end,_)=VoiceGuard.Bounds(samples);
                    // A confirmed short name can be surrounded by residual room
                    // sound. Retry a slightly wider span, still accepting only a
                    // second explicit bare name, never an inferred action.
                    int maxSpan=signalled&&playback&&!wakeOnly?20000:12800;
                    if(end>start&&end-start<=maxSpan){
                        var centered=new float[end-start+19200];
                        Array.Copy(samples,start,centered,6400,end-start);
                        try{
                            string second=enhancer.Resolve(centered);
                            bare=DotWake.Bare(second);
                        }finally{Array.Clear(centered);}
                    }
                }
                if(wakeOnly&&!bare)Reject(Mismatch);else verified?.Invoke(true);
                if(bare){signalled=false;notify(DotWake.Name,true,level);}
            }else{
                if(CanDefer&&!signalled&&freeCaption?.Invoke()!=true&&owner!=null&&
                    !DotWake.Wake(result,out _)&&VoiceGuard.Bounds(samples).active<=16000)
                    OfferRetry(result,samples);
                if(owner!=null)verified?.Invoke(true);
                signalled=false;notify(result,true,level);
            }
        }finally{Array.Clear(samples);}
        EndSegment();
    }
    bool ShortKeywordOnly(){
        if(spot==null||audio.Count-wakeAt>22400)return false;
        int start=Math.Max(0,audio.Count-32000);
        var clip=audio.GetRange(start,audio.Count-start).ToArray();
        try{
            LevelName(clip);
            var b=VoiceGuard.Bounds(clip);
            return b.active>=2880&&b.end-b.start<=14720&&start+b.end-960<=wakeAt+1600&&spot.Isolated(clip);
        }finally{Array.Clear(clip);}
    }
    public void Dispose(){ResetPreview();musicWake?.Dispose();retryDetector?.Dispose();spot?.Dispose();vad.Dispose();}
}
