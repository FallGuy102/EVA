using System.Windows;

namespace Luma;

partial class Floating {
    bool calibrating,fieldSaved,addingMusic;
    long savedFlash;
    string fieldResult="";
    void RefreshCapture(){
        int offset=addingMusic?FieldCalls.Basic:0;
        var (level,label)=microphone.Calibration?.Read(addingMusic)??(0f,"正在打开麦克风…");
        MeterFill.Width=Math.Max(0,MeterTrack.ActualWidth*level);
        bool success=Environment.TickCount64<savedFlash&&label is not ("收到声音 · 请说完后停一下" or "听到声音 · 正在检查");
        CaptureCount.Text=$"已收 {Math.Max(0,fieldBatch.Count-offset)} / {FieldGoal-offset}";
        CaptureState.Text=success?"✓ 已录入 · 可以说下一次":label;
        CaptureState.Foreground=Ink(success?"#8EE9C4":label.Contains("太")||label.Contains("没")?"#FFCF87":"#ACD7F2");
    }
    readonly List<float[]> fieldBatch=new();
    DateTime removeFieldUntil;
    static readonly string[] FieldPrompts=[
        "按平时的音量说「伊娃」","轻一点，再说「伊娃」",
        "离麦克风远些，说「伊娃」","保持距离，再说「伊娃」",
        "播放音乐，按平时音量说「伊娃」","保持平时的环境，再说「伊娃」"
    ];
    void ResetField(){
        foreach(var x in fieldBatch)Array.Clear(x);
        fieldBatch.Clear();savedFlash=0;addingMusic=calibrating=false;removeFieldUntil=default;
    }
    void ShowField(bool idle){
        CapturePanel.Visibility=calibrating?Visibility.Visible:Visibility.Collapsed;
        FieldDetails.Visibility=calibrating?Visibility.Collapsed:Visibility.Visible;
        if(calibrating){
            FieldLog.Visibility=Visibility.Collapsed;FieldDetails.Content="唤醒诊断";
            RefreshCapture();
        }
        FieldStart.Content=calibrating?"取消校准":fieldSaved?"重新校准":"校准伊娃";
        FieldStart.IsEnabled=calibrating||idle&&pairPresent;
        FieldExtra.IsEnabled=idle&&pairPresent;
        FieldExtra.Visibility=FieldReset.Visibility=fieldSaved&&!calibrating?Visibility.Visible:Visibility.Collapsed;
        FieldReset.Content=DateTime.Now<removeFieldUntil?"确认清除":"清除";
        FieldReset.IsEnabled=idle;
        if(!calibrating)FieldHint.Text=fieldResult!=""?fieldResult:!pairPresent?"录入双模型声纹后可校准。":fieldSaved?
            (microphone.Strict?"已校准 · 切换到独居模式后使用":"已保存 · 补录外放可选，独居模式开麦生效"):
            "说 4 次「伊娃」自动保存。可另外补录外放环境。";
        if(FieldLog.Visibility!=Visibility.Visible){FieldLog.Text="";}else{
            var rows=microphone.WakeHistory;
            FieldLog.ToolTip="本地诊断日志 · "+System.IO.Path.Combine(WakeJournal.Folder,"wake.jsonl");
            FieldLog.Text=(rows.Length>0?rows+"\n":"")+(WakeJournal.Failed?"本地日志写入失败":"本地日志 · 只保存检测数据，不含原声和文字");
        }
    }
    void ToggleFieldLog(object sender,RoutedEventArgs e){
        bool show=FieldLog.Visibility!=Visibility.Visible;
        FieldLog.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        FieldDetails.Content=show?"收起诊断":"唤醒诊断";
        UpdateAsr();
    }
    void DeleteField(object sender,RoutedEventArgs e){
        if(testing||pending||busy||checking||preview)return;
        if(DateTime.Now>=removeFieldUntil){removeFieldUntil=DateTime.Now.AddSeconds(5);UpdateAsr();return;}
        if(microphone.Listening)Stop();
        try{File.Delete(FieldCalls.FileName);fieldSaved=false;fieldResult="";removeFieldUntil=default;UpdateAsr();Reply.Text="已清除校准，原声纹保留";}
        catch{Reply.Text="无法清除，请检查文件权限";}
    }
    void CalibrateField(object sender,RoutedEventArgs e){
        if(calibrating){EndOwner(addingMusic?"补录已取消 · 基础校准仍可用":"已取消校准 · 原设置不变");return;}
        if(testing||pending||busy||checking||preview||!pairPresent)return;
        if(microphone.Listening)Stop();
        ClearTurn();EraseResults();ClearExamples();deleteUntil=default;
        fieldResult="";addingMusic=ReferenceEquals(sender,FieldExtra);
        if(addingMusic){
            try{
                using var saved=FieldCalls.Load(FieldCalls.FileName,File.ReadAllBytes(VoiceGuard.ProfilePath));
                if(saved==null)throw new InvalidDataException();
                fieldBatch.AddRange(saved.BaseCopy());
            }catch{ResetField();OwnerHint.Text="无法读取原校准，请重新校准。";return;}
        }
        trialToken=new CancellationTokenSource();
        ownerTrial=calibrating=true;
        LabNote.Text="每次只说名字，等提示更新。校准期间不执行指令。";
        BeginFieldCapture(trialToken);
    }
    int FieldGoal=>addingMusic?FieldCalls.Count:FieldCalls.Basic;
    void ShowNextCall(){
        int offset=addingMusic?FieldCalls.Basic:0;
        FieldHint.Text=$"{(addingMusic?"外放":"基础")}  {fieldBatch.Count+1-offset} / {FieldGoal-offset}  {FieldPrompts[fieldBatch.Count]}";
        OwnerHint.Text=addingMusic?"补录期间基础校准仍保留":"正在校准唤醒词 · 原声纹保留";
        Reply.Text="看到下一条提示再说 · 不执行指令";
        UpdateAsr();
    }
    void BeginFieldCapture(CancellationTokenSource session){
        int turn=++recordTurn;
        sampling=true;
        ShowNextCall();
        try{
            readCycle++;
            microphone.Start(vector=>{
                if(session.IsCancellationRequested){Array.Clear(vector);return;}
                Dispatcher.InvokeAsync(()=>ReadField(vector,session,turn));
            },fieldCount:FieldGoal-fieldBatch.Count,basicField:!addingMusic);
            tray.Text="EVA · 校准唤醒词，不执行命令";
            _=FieldDeadline(session,turn,fieldBatch.Count);
        }catch(Exception ex){if(trialToken==session)EndOwner("未保存 · "+ex.Message.Clip(36));}
    }
    async Task FieldDeadline(CancellationTokenSource session,int turn,int count){
        bool Current()=>trialToken==session&&sampling&&turn==recordTurn&&count==fieldBatch.Count;
        try{
            await Task.Delay(35000,session.Token);
            if(Current())EndOwner(addingMusic?"补录超时 · 基础校准仍可用":"校准超时，原设置不变。");
        }catch(OperationCanceledException){}
    }
    void ReadField(float[] vector,CancellationTokenSource session,int turn){
        if(trialToken!=session||turn!=recordTurn||!sampling||!calibrating){
            Array.Clear(vector);return;
        }
        fieldBatch.Add(vector);savedFlash=Environment.TickCount64+1000;
        if(fieldBatch.Count<FieldGoal){
            ShowNextCall();_=FieldDeadline(session,turn,fieldBatch.Count);return;
        }
        sampling=false;readCycle++;microphone.Stop();
        tray.Text="EVA · 麦克风已关";
        try{
            FieldCalls.Save(FieldCalls.FileName,File.ReadAllBytes(VoiceGuard.ProfilePath),fieldBatch);
            fieldResult=addingMusic?"✓ 已保存 2 次外放补录 · 开麦后生效":"✓ 已保存 4 次基础校准 · 可直接开麦使用";
            EndOwner(fieldResult);
        }catch(InvalidDataException){
            if(addingMusic){EndOwner("这次补录差异较大 · 基础校准仍可用");return;}
            int worst=Enumerable.Range(0,fieldBatch.Count).MaxBy(i=>
                fieldBatch.Where((_,j)=>i!=j).Min(y=>PersonalWake.Distance(fieldBatch[i],y)));
            Array.Clear(fieldBatch[worst]);fieldBatch.RemoveAt(worst);
            savedFlash=0;BeginFieldCapture(session);
            if(trialToken==session)FieldHint.Text+="\n保留了其余样本，请补说一次。";
        }catch(Exception ex){EndOwner("未保存 · "+ex.Message.Clip(44));}
    }
}
