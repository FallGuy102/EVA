using System.Windows;
namespace Luma;
partial class Floating {
    internal static readonly string[] EnrollLines=[
        "伊娃，今天的天气很好，我想听一首喜欢的歌。",
        "伊娃，请帮我打开浏览器，搜索附近的咖啡店。",
        "这是我的日常说话声音，请记住我的声音。"
    ];

    bool ownerTrial,profilePresent,pairPresent;
    readonly EnrollmentBatch batch=new();
    int RecordIndex=>batch.Next;
    bool enrollmentPaused;
    int recordTurn;
    DateTime deleteUntil;

    void ClearExamples(){enrollmentPaused=false;batch.Clear();ResetField();}
    void OwnerDefaults(){
        deleteUntil=default;
        fieldSaved=File.Exists(FieldCalls.FileName);
        if(!fieldSaved)fieldResult="";
        profilePresent=VoiceGuard.Enrolled;
        pairPresent=profilePresent&&VoiceGuard.HasPair;
        OwnerHint.Text=profilePresent?(pairPresent?(microphone.Strict?"严格模式 · 完整指令核验声纹":"独居模式 · 紫圈亮起就能说指令"):"原声纹仍可用 · 重新录入可启用双模型和个人唤醒"):
            "读三句，再喊三次名字。特征仅在本机加密保存。";
    }
    void UpdateOwnerControls(){
        bool idle=!busy&&!pending&&!testing;
        OwnerTitle.Text=enrollmentPaused?"声纹 · 暂停":ownerTrial?"声纹 · 采集中":pairPresent?"声纹 · 双模型":profilePresent?"声纹 · 已启用":"声纹 · 未录入";
        OwnerRecord.Content=enrollmentPaused?"继续录入":ownerTrial?"取消采集":profilePresent?"重新录入":"录入声纹";
        OwnerRecord.IsEnabled=!calibrating&&(ownerTrial||idle);
        ShowField(idle);
        OwnerLevel.Visibility=OwnerTest.Visibility=OwnerRemove.Visibility=profilePresent?Visibility.Visible:Visibility.Collapsed;
        OwnerLevel.IsEnabled=OwnerTest.IsEnabled=OwnerRemove.IsEnabled=ReduceNoise.IsEnabled=EchoCancel.IsEnabled=idle;
        OwnerLevel.Content=microphone.Strict?"严格":"独居";
        OwnerLevel.Background=Ink(microphone.Strict?"#55452B":"#34363D");
        UpdateVoiceStatus(microphone.Listening,microphone.EchoReady,microphone.EchoActive);
        ReduceNoise.Content=microphone.Denoise?"降噪 开":"降噪 关";
        ReduceNoise.Background=Ink(microphone.Denoise?"#1D453C":"#32333A");
        OwnerRemove.Content=DateTime.Now<deleteUntil?"确认移除":"移除";
    }
    void ToggleEcho(object sender,RoutedEventArgs e){
        if(testing||busy||pending)return;
        if(microphone.Listening)Stop();
        microphone.EchoEnabled=!microphone.EchoEnabled;
        SaveSettings();UpdateOwnerControls();
        OwnerHint.Text=microphone.EchoEnabled?"重新开麦后，用电脑默认播放声消除回声。仅在本机内存处理。":"回声消除已关。开麦时只使用麦克风。";
    }
    void ToggleNoise(object sender,RoutedEventArgs e){
        if(testing||busy||pending)return;
        if(microphone.Listening)Stop();
        microphone.Denoise=!microphone.Denoise;
        SaveSettings();UpdateOwnerControls();
        OwnerHint.Text=(microphone.Denoise?"降噪已开":"降噪已关")+"。重新开麦后生效。";
    }
    void ToggleStrict(object sender,RoutedEventArgs e){
        if(testing||busy||pending)return;
        if(microphone.Listening)Stop();
        microphone.Strict=!microphone.Strict;
        SaveSettings();UpdateOwnerControls();
        OwnerHint.Text=microphone.Strict?"要求更高的相似度。短句容易漏听，请连着说唤醒词和指令。":"独居模式 · 亮紫圈就接话，日常操作放宽声纹。";
    }
    void RemoveOwner(object sender,RoutedEventArgs e){
        if(testing||pending||busy||!profilePresent)return;
        if(DateTime.Now>=deleteUntil){
            deleteUntil=DateTime.Now.AddSeconds(6);
            OwnerHint.Text="再次点击确认移除。之后其他人的声音也能执行指令。";
            UpdateOwnerControls();return;
        }
        if(microphone.Listening)Stop();
        try{
            File.Delete(FieldCalls.FileName);
            File.Delete(VoiceGuard.ProfilePath);
            OwnerDefaults();UpdateOwnerControls();
            OwnerHint.Text="声纹已移除，麦克风已关。";
        }catch{OwnerHint.Text="无法移除本地声纹，请检查文件权限。";}
    }
    CancellationTokenSource? ResumeOwner(){
        if(!enrollmentPaused||trialToken==null)return null;
        enrollmentPaused=false;return trialToken;
    }
    void PauseOwner(){
        sampling=false;readCycle++;microphone.Stop();tray.Text="EVA · 麦克风已关";
        enrollmentPaused=true;
        Reply.Text="录入暂停 · 麦克风已关";
        OwnerHint.Text="进度保留 2 分钟。点继续录入，按 Esc 放弃。";
        UpdateAsr();
    }
    void RecordOwner(object sender,RoutedEventArgs e){
        if(ResumeOwner() is {} session){_=OwnerSegment(session,false);return;}
        if(ownerTrial){CancelTrial();return;}
        StartOwner(false);
    }
    void TestOwner(object sender,RoutedEventArgs e)=>StartOwner(true);
    void StartOwner(bool test){
        if(testing||busy||pending||checking||preview)return;
        if(microphone.Listening)Stop();
        ClearTurn();EraseResults();ClearExamples();deleteUntil=default;
        var session=new CancellationTokenSource();
        trialToken=session;ownerTrial=true;
        LabNote.Text="录入和验证均不执行命令，结束时自动关麦。";
        _=OwnerSegment(session,test);
    }
    async Task OwnerSegment(CancellationTokenSource session,bool test,string retry=""){
        int index=RecordIndex,turn=++recordTurn;
        sampling=true;
        string prompt=index<3?EnrollLines[index]:index switch{
            3=>"按平时的语速说「伊娃」",4=>"保持自然，再说一声「伊娃」",_=>"自然地说「嘿，伊娃」"};
        string hint=retry.Length>0?retry:batch.Hint;
        OwnerHint.Text=test?"请说一条日常指令，例如「伊娃，打开微信」。":
            (hint.Length==0?$"第 {index+1} / 6 步 · 说完停一下":hint)+"\n"+prompt;
        Reply.Text=test?"验证中 · 不执行指令":$"正在录入声纹 {index+1}/6";
        UpdateAsr();
        try{
            readCycle++;microphone.Start(audio=>{
                if(session.IsCancellationRequested){Array.Clear(audio);return;}
                Dispatcher.InvokeAsync(()=>_=ProcessOwner(audio,session,test,index,turn));
            },enrollSentence:!test&&index<3);
            tray.Text="EVA · 采集声纹，不执行命令";
            await Task.Delay(18000,session.Token);
            if(trialToken!=session||!sampling||turn!=recordTurn)return;
            if(test||!batch.HasProgress){EndOwner("没听到完整的一句话，已关麦。");return;}
            PauseOwner();
            await Task.Delay(TimeSpan.FromMinutes(2),session.Token);
            if(trialToken==session&&turn==recordTurn&&enrollmentPaused)EndOwner("暂停已超时，本次录入未保存。");
        }catch(OperationCanceledException){}
        catch(Exception ex){if(trialToken==session)EndOwner("录入停止 · "+ex.Message.Clip(36));}
    }
    void EndOwner(string message){
        CancelTrial();OwnerHint.Text=message;LabNote.Text=labHint;Reply.Text="麦克风已关 · 未执行指令";
    }
    async Task ProcessOwner(float[] audio,CancellationTokenSource session,bool test,int index,int turn){
        VoiceGuard.Reference? x=null;float[]? pattern=null;
        try{
            if(trialToken!=session||turn!=recordTurn||!sampling||RecordIndex!=index)return;
            sampling=false;readCycle++;microphone.Stop();
            tray.Text="EVA · 麦克风已关";
            bool strict=microphone.Strict;
            if(test){
                var result=await Task.Run(()=>{
                    using var guard=new VoiceGuard(true);
                    var ok=guard.Verify(audio,strict,out double score);
                    return (ok,score);
                });
                if(trialToken==session)EndOwner((result.ok?"核验通过":"未通过")+
                    (result.score<0?" · 说话时间不足":$" · 匹配分 {result.score:F2} / 门槛 {VoiceGuard.Threshold(strict):F2}"));
                return;
            }
            Reply.Text="正在核对 · 请稍候";
            OwnerHint.Text="正在核对，看到下一句再说。";
            if(index<3){
                x=await Task.Run(()=>{using var model=new VoiceGuard(false,trainingPair:true);return model.Learn(audio);});
                if(trialToken!=session)return;
                batch.AddVoice(x);x=null;
            }else{
                pattern=await Task.Run(()=>PersonalWake.Describe(audio));
                if(trialToken!=session)return;
                batch.AddCall(pattern);pattern=null;
            }
            if(batch.Complete){
                VoiceGuard.Save(batch.Examples,batch.Calls);
                EndOwner("已启用个人唤醒和双模型声纹。开麦后可使用。");
                return;
            }
            _=OwnerSegment(session,false);
        }catch(InvalidDataException ex) when(!test&&trialToken==session&&RecordIndex==index){
            _=OwnerSegment(session,false,ex.Message.Clip(28));
            Reply.Text="只需重说当前这一步";
        }catch(Exception ex){if(trialToken==session)EndOwner("未保存 · "+ex.Message.Clip(48));}
        finally{Array.Clear(audio);x?.Clear();if(pattern!=null)Array.Clear(pattern);}
    }
}
