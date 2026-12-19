using System.Windows;
using System.Windows.Controls;

namespace Luma;
partial class Floating {
    CancellationTokenSource? trialToken;
    bool testing=>trialToken!=null;
    bool sampling;
    bool labShown=>Lab.Visibility==Visibility.Visible;
    const string labHint="预判只显示处理方式，不执行指令。";
    void ToggleAsr(object sender,RoutedEventArgs e){
        if(labShown){CloseLab();return;}
        if(pending||busy){Reply.Text="请先完成或取消当前任务";return;}
        EngineScroll.MaxHeight=Math.Clamp(SystemParameters.WorkArea.Height-315,144,480);
        Lab.Visibility=Visibility.Visible;OwnerDefaults();UpdateAsr();
    }
    void CloseLab(){Lab.Visibility=Visibility.Collapsed;CancelTrial();ResetDictation();EraseResults();}
    void ToggleSubtitles(object sender,RoutedEventArgs e){
        if(busy||testing||pending)return;
        if(microphone.Listening)Stop();
        microphone.GpuSubtitles=!microphone.GpuSubtitles;
        UpdateAsr();SaveSettings();
    }
    void UpdateSubtitleMode(){
        bool installed=preview||HaoSpeech.Installed;
        bool enabled=microphone.GpuSubtitles&&installed;
        CaptionMode.IsEnabled=!testing&&!busy&&!pending&&installed;
        CaptionMode.Content=enabled?"实时 开":"实时 关";
        CaptionMode.Background=Ink(enabled?"#21423D":"#363841");
        CaptionMode.Foreground=Ink(enabled?"#C5E5DC":"#DFE0E6");
        var e=microphone.Enhancer;
        var name=e.EngineName;
        CaptionInfo.Text=!enabled?name+" · 分段字幕与整句识别":microphone.SubtitleStatus switch {
            "就绪" when e.Shared=>"R2T2 · 实时字幕和整句共用模型",
            "预热中"=>"正在预热本地识别",
            "不可用"=>name+" · 已切换为分段字幕",
            _=>name+" · 实时字幕与整句识别"
        };
    }
    static readonly Lazy<string> BuildId=new(()=>{
        try{
            using var file=File.OpenRead(typeof(Floating).Assembly.Location);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file))[..8];
        }catch{return typeof(Floating).Module.ModuleVersionId.ToString("N")[..8];}
    });
    // The wake indicator describes the turn, regardless of speaker playback.
    string WakeHint(bool listening){
        if(calibrating)return "正在校准伊娃 · 不执行指令";
        if(testing)return dictating?"纯听写 · 无需唤醒":ownerTrial?"声纹测试中 · 无需唤醒":"试说中 · 不执行指令";
        if(!listening)return "说「嘿，伊娃」，也可以单喊「伊娃」";
        string name=DotWake.Name;
        if(busy)return earlyWake||DateTime.Now<heldWakeUntil?$"已听到 {name} · 正在完成上一步":"正在处理指令";
        if(microphone.Speaking)return "正在回复";
        if(Following)return pending&&Options.SelectedItem!=null?"请确认或取消当前任务":"正在听你的回答";
        if(earlyWake||AwaitingCommand)return $"已听到 {name} · 正在听指令";
        if(capturing)return "正在听指令";
        if(JustWoke)return $"已听到 {name}";
        if(DotWake.Eva&&microphone.WakeStatus is {Length:>0} observation)return observation;
        return DotWake.Eva?DotWake.Cue+" · 亮紫圈后直接说指令":DotWake.Cue;
    }
    void UpdateVoiceStatus(bool listening,bool echoReady,bool echoActive){
        WakeInfo.Text=WakeHint(listening);
        WakeInfo.ToolTip=listening&&microphone.CheckingOwner?microphone.WakeDetails:null;
        bool enabled=microphone.EchoEnabled;
        bool unavailable=listening&&enabled&&!echoReady;
        bool filtering=listening&&enabled&&echoReady&&echoActive;
        EchoCancel.Content=!enabled?"消回声 关":unavailable?"回声不可用":filtering?"正在消回声":"消回声 开";
        EchoCancel.Background=Ink(unavailable?"#55452B":enabled?"#1D453C":"#32333A");
        EchoCancel.ToolTip=unavailable?"播放设备不可用，麦克风仍可收音。切换输出设备后请重新开麦。":
            (filtering?"正在消除电脑外放声。":enabled?"有外放声时自动消除回声，安静时可直接说话。":"已关闭回声消除。")+
            "仅开麦时在本机处理，不保存、不上传。切换会先关麦。";
    }
    void UpdateAsr(){
        var e=microphone.Enhancer;
        Asr.Content=labShown?"收起":"设置";
        EngineStatus.Text=e.Ready?e.EngineName+" "+e.ModelSize+(e.OnGpu?" · GPU 就绪":" · CPU 就绪"):"语音识别 · "+e.State;
        EngineStatus.ToolTip="EVA · "+BuildId.Value+"\n"+Sys.Home+(e.Error==""?"":"\n"+e.Error);
        UpdateDictation();UpdateSubtitleMode();
        Trial.IsEnabled=!dictating&&!ownerTrial&&(testing||(!pending&&!busy));
        RouteCheck.IsEnabled=!testing&&!busy&&!pending;
        UpdateOwnerControls();UpdateTeaching();
    }
    void EraseResults(){LabNote.Text=labHint;UpdateAsr();}
    void TrialClick(object sender,RoutedEventArgs e){
        if(testing){CancelTrial();EraseResults();return;}
        if(busy||pending||checking||preview)return;
        if(microphone.Listening)Stop();
        ClearTurn();EraseResults();
        StartVoiceModels();
        var session=new CancellationTokenSource();trialToken=session;sampling=true;
        var token=session.Token;
        Trial.Content="停止";LabNote.Text="请说“"+DotWake.Call+"，打开微信”，只测试不执行。";
        Reply.Text="仅测试，不执行指令";UpdateAsr();
        try{
            readCycle++;microphone.Start(audio=>{
                if(!token.IsCancellationRequested)Dispatcher.InvokeAsync(()=>_=TestPhrase(audio,session));
                else Array.Clear(audio);
            });
            tray.Text="EVA · 试说中，不执行命令";_=ExpireTrial(session);
        }catch(Exception ex){CancelTrial();LabNote.Text=ex.Message.Clip(36);}
    }
    async Task TestPhrase(float[] audio,CancellationTokenSource session){
        if(trialToken!=session){Array.Clear(audio);return;}
        var echo=microphone.EchoActive;var protect=VoiceGuard.Enrolled;var strict=microphone.Strict;
        sampling=false;readCycle++;microphone.Stop();tray.Text="EVA · 麦克风已关";
        try{
            var state=await Task.Run(()=>{
                if(!protect)return "未录声纹";
                using var owner=new VoiceGuard(true);
                bool matched=owner.Verify(audio,strict,out double score);
                if(matched)return "声纹通过";
                return score<0?"语音太短":!strict&&VoiceGuard.MayWake(score,false,audio)&&VoiceGuard.Bounds(audio) is var b&&b.end-b.start<20000?"仅可单喊":"声纹未过";
            });
            var raw=await Task.Run(()=>microphone.Enhancer.Resolve(audio));
            if(session.IsCancellationRequested)return;
            bool woke=Spoken.Read(raw,out var heard);
            DotWake.Wake(raw,out var verbatim);
            if(!woke&&state=="声纹通过"&&(DotWake.ListenOnly(raw,false)||DotWake.VerifiedGreeting(raw)||!strict&&DotWake.NearCall(raw))){
                woke=true;heard=verbatim="";
            }
            var reading=SpeechContext.Resolve(heard,lessons);
            var tail=lessons.CorrectSpokenTarget(reading.Text,actions);
            var known=lessons.Lookup(tail,actions);
            if(known!=null&&!LessonBook.CanRun(known))known=null;
            var plan=known?.Plan??await actions.Plan(tail,session.Token);
            var learned=Actions.NeedTeacher(plan[0])?await lessons.Predict(tail,actions,brain,session.Token):null;
            if(learned!=null&&!LessonBook.CanRun(learned))learned=null;
            if(trialToken!=session)return;
            CancelTrial();
            string debug=state+" · "+(woke?"识别到 "+DotWake.Name:"没听到 "+DotWake.Name)+(echo?" · 外放已对齐":"");
            string display=verbatim==""?(woke?"已唤醒，等待指令":"没听清，请重试"):verbatim.Clip(45);
            if(Sys.Clean(verbatim)!=Sys.Clean(tail))display+="\n"+(reading.Suggestion==null? "纠音 → ":consult?"存疑 · 正式使用时请教 Astra → ":"存疑 · 需要补充名称 → ")+tail.Clip(42);
            LabNote.Text=debug+"\n"+display+(tail==""?"":"\n"+PreviewDescription(tail,plan,known,learned));
            Reply.Text="仅预览，未执行";
        }catch(OperationCanceledException){}
        catch(Exception ex){if(trialToken==session){CancelTrial();LabNote.Text=ex.Message.Clip(42);}}
        finally{Array.Clear(audio);}
    }
    string PreviewDescription(string text,Command[] plan,Lesson? known,Lesson? suggested){
        if(FeaturePreview(text) is string feature)return feature;
        if(known!=null)return "已学 · "+actions.Describe(plan,text);
        if(suggested!=null)return "本机推断 · "+actions.Describe(suggested.Plan,text);
        var label=actions.Describe(plan,text);
        return LessonBook.LocalVisit(text,plan)!=null?label+" · 首次成功后记住":label;
    }
    async void PreviewRoute(object sender,RoutedEventArgs e){
        if(testing||busy||pending)return;
        var text=Input.Text.Trim();
        if(text==""){LabNote.Text="先输入一句话，再点“预判输入”。";Input.Focus();return;}
        Begin();var ct=op!.Token;
        try{
            if(FeaturePreview(text) is string feature){LabNote.Text=feature;return;}
            LabNote.Text="正在预判 · 不执行";
            var known=lessons.Lookup(text,actions);
            if(known!=null&&!LessonBook.CanRun(known))known=null;
            var plan=known?.Plan??await actions.Plan(text,ct);
            ct.ThrowIfCancellationRequested();
            var suggested=Actions.NeedTeacher(plan[0])?await lessons.Predict(text,actions,brain,ct):null;
            if(suggested!=null&&!LessonBook.CanRun(suggested))suggested=null;
            LabNote.Text=PreviewDescription(text,plan,known,suggested);
            Reply.Text="仅预览分流 · 未执行，未发送";
        }catch(OperationCanceledException){}
        catch(Exception ex){LabNote.Text="预判未完成 · "+ex.Message.Clip(36);}
        finally{if(op?.Token==ct){End();UpdateAsr();}}
    }
    async Task ExpireTrial(CancellationTokenSource session){
        await Task.Delay(TimeSpan.FromSeconds(15));
        if(!closed&&trialToken==session&&sampling){CancelTrial();LabNote.Text="没有收到完整的一句话，已关麦。请再试一次。";}
    }
    void CancelTrial(){
        if(!testing)return;
        trialToken!.Cancel();trialToken=null;sampling=false;
        if(dictating)ResetDictation();
        if(ownerTrial){ownerTrial=false;ClearExamples();OwnerDefaults();LabNote.Text=labHint;}
        readCycle++;microphone.Stop();
        tray.Text="EVA · 麦克风已关";
        Trial.Content="试说一句";Reply.Text="麦克风已关";Caption("");UpdateAsr();
    }
}
