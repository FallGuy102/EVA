using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Path=System.IO.Path;
namespace Luma;

static partial class Entry {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
    public static uint Wake=RegisterWindowMessage("Luma.Desktop.Restore.07B54");
    static partial void Launch(string[] args){
        var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
        using var guard=new Mutex(true,@"Local\Luma.Desktop.917BE9",out bool fresh);
        if(!fresh){PostMessage(new IntPtr(0xffff),Wake,IntPtr.Zero,IntPtr.Zero);return;}
        var ui=new Floating();
        if(args is ["--panel"]){ui.ShowInTaskbar=true;ui.Loaded+=(_,_)=>ui.Reveal();}
        app.Run(ui);
    }
}
partial class Floating:Window {
    readonly Brain brain=new();
    readonly VoiceIn microphone=new();
    readonly ThreadIndex index;
    readonly Actions actions;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(100)};
    readonly Forms.NotifyIcon tray=new();
    CancellationTokenSource? op;
    bool closed,folded=true,updating,started,capturing,busy,pending,hotkey;
    string lastPartial="",hotkeyName="",keyErrors="";
    DateTime freeUntil,hideAt;
    double level;
    int tick,readCycle;
    readonly List<Border> bars=[];
    List<Chat> choices=[];
    string draft="",unclear="";
    DateTime clarifyUntil;
    readonly bool preview;
    IntPtr hwnd;
    [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
    public Floating(bool design=false) {
        preview=design; InitializeComponent();index=new(brain);actions=new(brain,index){PreferAstra=()=>OnlineRouter||checking&&testAdvice!=null,RoomPreference=lessons.RoomPreference,Bookmark=lessons.Bookmark};SetPrefs();
        for(int i=0;i<7;i++){
            var bar=new Border{Width=2.6,Height=3,CornerRadius=new CornerRadius(2),Margin=new Thickness(1.3,0,1.3,0),VerticalAlignment=VerticalAlignment.Center,Background=Ink("#ABB6CA")};
            bars.Add(bar);Bars.Children.Add(bar);
        }
        if(preview)return;
        microphone.Enhancer.ExactCreator=id=>lessons.KnownHost(id)||lessons.RoomPreference(id)!=null||lessons.VoiceName("host",id)!=null;
        SourceInitialized+=(_,_)=>{
            hwnd=new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd)?.AddHook(Messages);
            foreach(var k in new (uint mod,uint key,string name)[]{(3,0x20,"Ctrl + Alt + 空格"),(3,0x4C,"Ctrl + Alt + L"),(6,0x78,"Ctrl + Shift + F9"),(3,0x77,"Ctrl + Alt + F8")}){
                if(RegisterHotKey(hwnd,50,0x4000|k.mod,k.key)){hotkeyName=k.name;hotkey=true;break;}
                keyErrors+=Marshal.GetLastWin32Error()+" ";
            }
            Reply.Text=hotkey?"":"热键已占用 · 点击左侧图标开关麦克风";
            Mic.ToolTip="开关麦克风  "+hotkeyName;
            SetPrefs();
        };
        Loaded+=(_,_)=>{
            if(started)return;started=true;
            TopCenter();
            try {
                var store=Folder;string p=Path.Combine(store,"preferences.json");
                if(File.Exists(p)){
                    using var d=JsonDocument.Parse(File.ReadAllText(p));var e=d.RootElement;
                    modelClock.Minutes=MicOffClock.Read(e);
                    consult=!e.TryGetProperty("astraRouter",out var a)||a.GetBoolean();
                    microphone.Denoise=!e.TryGetProperty("denoise",out var reduce)||reduce.GetBoolean();
                    microphone.EchoEnabled=!e.TryGetProperty("echoCancel",out var echo)||echo.GetBoolean();
                    microphone.Strict=e.TryGetProperty("strictOwner",out var strict)&&strict.GetBoolean();
                    microphone.GpuSubtitles=!e.TryGetProperty("gpuSubtitles",out var gpu)||gpu.GetBoolean();
                    if(e.TryGetProperty("docked",out var pos)&&!pos.GetBoolean()){
                        double l=e.GetProperty("x").GetDouble(),t=e.GetProperty("y").GetDouble();
                        if(l+Width/2>SystemParameters.VirtualScreenLeft&&l+Width/2<SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth&&t>=SystemParameters.VirtualScreenTop-5&&t<SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight-45){
                            Left=l;Top=t;docked=false;
                        }
                    }
                }
            }catch{}
            lessons.Load();SetPrefs();microphone.Enhancer.LearnTerms(lessons.Vocabulary);InitModels();OwnerDefaults();UpdateAsr();
            var trayMenu=new Forms.ContextMenuStrip();
            trayMenu.Items.Add("展开输入面板",null,(_,_)=>Reveal());
            trayMenu.Items.Add("语音设置",null,(_,_)=>{Reveal();if(!labShown)ToggleAsr(this,new RoutedEventArgs());});
            trayMenu.Items.Add("回到顶部居中",null,(_,_)=>{if(!IsVisible)Show();TopCenter();ChangeFold(true);});
            trayMenu.Items.Add("开关麦克风",null,(_,_)=>Flip());
            trayMenu.Items.Add("关闭麦克风并隐藏",null,(_,_)=>{restoreAfterShot=false;Stop();Hide();});
            trayMenu.Items.Add("退出并释放显存",null,(_,_)=>Close());
            tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??System.Drawing.SystemIcons.Application;
            tray.Text="EVA · 麦克风已关"; tray.ContextMenuStrip=trayMenu;tray.Visible=true;
            tray.MouseClick+=(_,a)=>{if(a.Button==Forms.MouseButtons.Left)Reveal();};
            timer.Tick+=(_,_)=>Pulse();timer.Start();
            _=Task.Run(async()=>{try{await actions.LoadApps();}catch{}});
            if(modelClock.Minutes>0)_=Task.Run(async()=>{try{await index.Refresh();}catch{}});
        };
        microphone.Draft+=text=>{
            int k=readCycle;
            Dispatcher.InvokeAsync(()=>{if(!closed&&k==readCycle&&microphone.Listening)ShowDraft(text);});
        };
        microphone.Result+=(s,done,energy)=>{
            int k=readCycle;
            Dispatcher.InvokeAsync(()=>{if(!closed&&k==readCycle&&microphone.Listening)Heard(s,done,energy);});
        };
        microphone.CandidateGlow+=()=>{
            int k=readCycle;
            Dispatcher.InvokeAsync(()=>{
                if(closed||testing||dictating||k!=readCycle||!microphone.Listening||microphone.Speaking||!WaitingForDot)return;
                FastLight();
            });
        };
        microphone.GuardedWake+=wait=>{
            int k=readCycle;
            Dispatcher.InvokeAsync(()=>{if(!closed&&k==readCycle&&microphone.Listening)OnGuardedWake(wait);});
        };
        microphone.HomeOnly+=text=>{
            int k=readCycle;
            Dispatcher.InvokeAsync(()=>{if(!closed&&k==readCycle&&microphone.Listening)AcceptHomeOnly(text);});
        };
        microphone.OwnerResult+=(ok,reason)=>{
            int k=readCycle;
            Dispatcher.InvokeAsync(()=>{
                if(!closed&&k==readCycle&&microphone.Listening&&!testing&&!busy&&!ok&&(earlyWake||draftVisible||AwaitingCommand||Following)){
                    Transcript("");
                    if(HomeTurn)reason="还在听 · 可以直接说指令";
                    Reply.Text=reason;Caption(reason,false,3);
                }
                if(!closed&&k==readCycle&&microphone.Listening&&labShown&&!ownerTrial)
                    OwnerHint.Text=reason;
            });
        };
        microphone.Failure+=msg=>Dispatcher.InvokeAsync(()=>{if(!closed){if(testing)CancelTrial();else Stop();ChangeFold(false);Reply.Text=msg;}});
        SizeChanged+=(_,_)=>{if(IsLoaded)Clamp();};
        Closing+=(_,_)=>{
            closed=true;timer.Stop();
            if(IdleMinutes.IsKeyboardFocused)CommitIdleMinutes(IdleMinutes,new());
            trialToken?.Cancel();ResetDictation();ClearExamples();SaveSettings();
            op?.Cancel();modeWindow?.Close();microphone.Dispose();brain.Dispose();index.Dispose();
            if(hotkey)UnregisterHotKey(hwnd,50);
            tray.Visible=false;tray.Dispose();
        };
    }
    static string Folder=>Path.Combine(Sys.Home,"preferences");
    static readonly Dictionary<string,Brush> inks=new();
    static Brush Ink(string hex){
        if(!inks.TryGetValue(hex,out var value)){
            value=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));value.Freeze();inks.Add(hex,value);
        }
        return value;
    }
    void Clamp(){
        if(double.IsNaN(Top)||double.IsNaN(Left)||hwnd==IntPtr.Zero)return;
        var area=Forms.Screen.FromHandle(hwnd).WorkingArea;
        var matrix=PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice??Matrix.Identity;
        var min=matrix.Transform(new Point(area.Left,area.Top));var max=matrix.Transform(new Point(area.Right,area.Bottom));
        Top=Math.Clamp(Top,min.Y-3,Math.Max(min.Y,max.Y-ActualHeight+3));
        Left=Math.Clamp(Left,min.X-3,Math.Max(min.X,max.X-ActualWidth+3));
    }
    IntPtr Messages(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled) {
        if(msg==0x312&&w.ToInt32()==50){Flip();handled=true;}
        if(msg==Entry.Wake&&Entry.Wake!=0){Reveal();handled=true;}
        return IntPtr.Zero;
    }
    internal void Reveal(){if(!IsVisible)Show();ChangeFold(false);Activate();Clamp();}
    void Drag(object sender,MouseButtonEventArgs e){if(e.ChangedButton!=MouseButton.Left)return;try{docked=false;DragMove();Clamp();}catch(InvalidOperationException){}}
    void Folding(object sender,RoutedEventArgs e){ChangeFold(!folded);}
    void ChangeFold(bool compact){
        if(compact&&labShown)CloseLab();
        folded=compact;
        Shell.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        Subtitle.Visibility=compact&&Line.Text.Length>0&&DateTime.Now<subtitleUntil?Visibility.Visible:Visibility.Collapsed;
        if(!preview){if(compact)Keyboard.ClearFocus();InvalidateMeasure();UpdateLayout();Dispatcher.InvokeAsync(Clamp);}
    }
    void Pulse() {
        tick++;if(!preview&&!checking)WindowTargets.Observe();
        if(calibrating)RefreshCapture();
        if(!preview)CheckModels(Environment.TickCount64);
        if(tick%4==1)UpdateAsr();
        if(tick%100==0&&recentActions.Count!=0)recentActions.RemoveAll(p=>Environment.TickCount64-p.At>=600000);
        bool active=microphone.Listening||preview&&capturing;
        if(active&&!preview)level=microphone.InputLevel;
        RefreshTurn();RenderOrb(active);
        Mic.Content=busy?"\uE71A":active?"\uE71A":"\uE720";
        Mic.Background=Ink(active?"#20463E":"#32343B");
        Mic.Foreground=Ink(active?"#84EED2":"#EBEDF2");
        for(int i=0;i<bars.Count;i++){
            bars[i].Height=active||busy?4+Math.Max(0,Math.Sin(tick*.85+i*1.35)*.5+.5)*(busy?14:Math.Min(16,level*24)):3;
            bars[i].Background=Ink(active?Light(active):busy?"#79DAEB":"#676B75");
        }
        level*=.76;
        Reply.Visibility=Reply.Text==""||Reply.Text=="麦克风已关"||Reply.Text=="已停止监听"||Reply.Text==ReadyCue?Visibility.Collapsed:Visibility.Visible;
        Backend.Text=!unloading.IsCompleted?"释放中":unloadFailed?"释放异常":ModelsAsleep?"模型休眠":brain.Ready||preview?"本地就绪":"本机";
        if(tick%10==1)Backend.ToolTip=brain.State+" "+brain.Device+"\n"+index.AccountStatus+" · "+index.Chats.Count+" 个已有会话 · "+actions.Apps.Count+" 个应用";
        if(!preview&&hideAt!=default&&DateTime.Now>hideAt&&!pending&&!busy&&!Input.IsKeyboardFocused){
            hideAt=default;if(!capturing&&!Following){Reply.Text=active?ReadyCue:"麦克风已关";Reply.ToolTip=null;}
        }
    }
    void Toggle(object sender,RoutedEventArgs e)=>Flip();
    void Flip() {
        if(testing){CancelTrial();EraseResults();return;}
        if(!IsVisible)Show();
        if(microphone.Listening||busy){Stop();return;}
        try {
            StartVoiceModels();
            readCycle++;earlyWake=false;microphone.Start();wakeFlash=freeUntil=default;
            tray.Text=microphone.CheckingOwner?"EVA · 声纹核验中":"EVA · 麦克风开启";
            if(pending){Caption(Reply.Text,false,10);}
            else {Reply.Text=DotWake.Cue;Caption(Reply.Text,false,1.8);}
        }catch(Exception e){Stop();ChangeFold(false);Reply.Text="无法访问默认麦克风 · 请检查 Windows 权限";Reply.ToolTip=e.Message;}
        Pulse();
    }
    void Stop(){
        modeDraft=null;recentActions.Clear();
        if(testing)CancelTrial();
        heldWakeUntil=answerGlowUntil=default;
        readCycle++;Transcript("");earlyWake=capturing=false;lastPartial=unclear=clarification="";wakeFlash=freeUntil=clarifyUntil=default;
        op?.Cancel();End();microphone.Stop();
        tray.Text="EVA · 麦克风已关";
        ResetPicker();Put("");Reply.Text="已停止监听";Caption("麦克风已关",false,1.6);Input.IsReadOnly=false;Pulse();
    }
    void Put(string s){updating=true;Input.Text=s;Input.CaretIndex=s.Length;Input.ScrollToEnd();updating=false;}

    void SetPrefs(){
        OrbBtn.ToolTip=$"绿色 · 已开麦　紫色 · 已听到 {DotWake.Name}　金色 · 等你回答\n左键开关麦克风  ·  右键展开面板  ·  拖动移位\n"+hotkeyName;
    }
    void Typed(object s,TextChangedEventArgs e){
        if(Hint==null)return;
        Hint.Visibility=string.IsNullOrEmpty(Input.Text)?Visibility.Visible:Visibility.Collapsed;
        if(!updating&&started&&!testing&&labShown)LabNote.Text=labHint;
        if(!updating){if(modeDraft==null&&clarification==""&&unresolvedName==null&&!(unclear!=""&&WebTargets.IsQuestion(actions.Local(unclear))))unclear="";hideAt=default;if(pending){ResetPicker();Caption("");Reply.Text="内容有改动，请重新匹配";}}
    }
    void InputKey(object s,KeyEventArgs e){
        if(testing){e.Handled=true;return;}
        if(e.Key!=Key.Enter)return;
        e.Handled=true;
        if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)){Input.SelectedText="\n";Input.CaretIndex=Input.SelectionStart+1;return;}
        Submit(s,e);
    }
    void Submit(object s,RoutedEventArgs e){
        if(testing)return;
        if(busy){Stop();return;}
        if(pending){Reply.Text="请核对目标，然后点击「发到这个会话」";return;}
        if(string.IsNullOrWhiteSpace(Input.Text)){Input.Focus();return;}
        if(Input.IsKeyboardFocused)Keyboard.ClearFocus();
        _=Run(Input.Text,false,false);
    }
    void Respond(string message,bool speak){
        Reply.Text=message;Reply.ToolTip=message;hideAt=DateTime.Now.AddSeconds(pending?50:5);
        Caption(message,false,pending?14:0);
    }
    void ResetPicker(){unresolvedName=null;voiceConfirmUntil=default;pending=false;Picker.Visibility=Visibility.Collapsed;choices=[];Options.ItemsSource=null;Search.Text="";draft="";}
    void Begin(){
        heldWakeUntil=answerGlowUntil=default;
        // The previous command consumed the open reply slot. Re-arm on the
        // same UI event instead of waiting for the next timer tick.
        microphone.HomeTurn=microphone.FreeDraft=false;
        busy=true;Input.IsReadOnly=true;Send.Content="\uE71A";Send.ToolTip="停止";op?.Cancel();op=new CancellationTokenSource();
    }
    void End(){waitingAstra=false;busy=false;Input.IsReadOnly=false;Send.Content="\uE74A";Send.ToolTip="执行 · Enter";}
    async Task Run(string entered,bool spoken,bool forward,VoiceReading? candidate=null){
        if(testing||busy||string.IsNullOrWhiteSpace(entered))return;
        // A preview describes the last input, not the result of the next action.
        if(labShown)LabNote.Text=labHint;
        var editing=!forward&&ModeFollow?modeDraft:null;
        modeDraft=null;
        var nameQuestion=!forward&&candidate==null&&unclear!=""&&DateTime.Now<clarifyUntil?unresolvedName:null;
        ResetPicker();
        string text=entered.Trim();
        string rememberRoom="",rememberSite="";
        NameFix? chosen=null;
        if(nameQuestion?.Suggestion is {} fix){
            var original=unclear;
            unclear=clarification="";clarifyUntil=default;
            string selected=Regex.Replace(Sys.Clean(text),@"^(?:呃|嗯|不对|不是|我说的是|我是说|我要看|选|是)+","");
            if(selected==fix.Intended||selected is "第二个" or "后者"){
                text=nameQuestion.Text;chosen=fix;Put(text);
            }else if(selected==fix.Heard||selected is "第一个" or "前者" or "按原话"){
                text=original;Put(text);
            }
        }
        if(!forward&&unclear!=""&&DateTime.Now<clarifyUntil&&WebTargets.IsQuestion(actions.Local(unclear))&&
            WebTargets.MissingSite(Actions.TrimRequest(Sys.Clean(unclear)).TrimEnd('吧','啊','呀')) is string label){
            if(WebTargets.Address(text) is string address){
                unclear=clarification="";clarifyUntil=default;
                rememberSite=label;text=address;
            }
            else if(Sys.Clean(text) is "搜索" or "搜" or "搜一下" or "帮我搜一下"){
                text="搜索"+label+"官网";unclear=clarification="";Put(text);
            }else if(Regex.IsMatch(text,@"[.:/\\@?#]")){
                Respond("请输入小写域名或简单的 HTTPS 地址，不要含参数、账号或密码。",false);
                Put("");RefreshTurn();return;
            }
        }
        if(!forward&&unclear!=""&&DateTime.Now<clarifyUntil&&WebTargets.IsQuestion(actions.Local(unclear))&&
            WebTargets.Reply(unclear,text,out rememberRoom) is string filled){
            text=filled;unclear=clarification="";Put(text);
        }
        string weather="";
        if(text.Length<=40&&clarification!=""&&DateTime.Now<clarifyUntil&&!forward&&!Actions.ExplicitTask(text)&&!Actions.KeepLocal(text)){
            string previous=clarification;clarification="";
            if(!Regex.IsMatch(Sys.Clean(text),@"^(取消|算了|算啦|别|不要|不用|撤销|停止|没事|交给|发给|转给|转交|codex|清空|打开|启动|播放|暂停|搜索|截屏|截图|关闭|切换|静音|下一首|上一首|音量|调高|调低|调大|调小)")){
                weather=Forecast.FollowUp(previous,detailQuestion,text);
                if(weather==""&&Forecast.Parse(text)==null){text=previous+"，补充："+text;Put(text);}
            }
        }
        clarification=detailQuestion="";
        if(editing==null&&spoken&&unclear!=""&&DateTime.Now<clarifyUntil){
            string reply=Sys.Clean(text);
            if(Routine.NeedTarget(Actions.TrimRequest(Sys.Clean(unclear)))&&reply.Length is >0 and <42&&
               !Regex.IsMatch(reply,@"取消|算了|不要|别|等一下|不了|不用|打开|启动|设置为|调整|修改|换一个|没事|交给|发给|转给|让|停止|截|先不|不对|否|然后|再帮我")&&
               (actions.Apps.ContainsKey(WindowTargets.Key(reply))||WindowTargets.Known(reply)||reply is "当前窗口" or "这个窗口" or "前台窗口")){
                text="截取"+reply;Put(text);
            }else if(Regex.IsMatch(reply,@"^(?:交给|发给|转给|转交给?|让)?codex(?:来做|来处理|处理|做|吧)?$")){
                forward=true;text=unclear;Put(text);
            }else if(Regex.IsMatch(reply,@"^(?:打开|启动|切换到)(?:它|那个|这个|吧)?$")){
                var specific=actions.Local("打开"+Actions.TrimRequest(Sys.Clean(unclear)));
                if(specific.Kind is Op.Launch or Op.Website){text="打开"+Actions.TrimRequest(Sys.Clean(unclear));Put(text);}
            }
        }
        unclear="";
        Begin();var ct=op!.Token;
        try{
            Reply.Text="正在理解…";
            if(!forward&&editing==null&&candidate==null&&CodexDictation.Matches(FeatureText(text))){
                var status=preview||checking?CodexDictation.Preview:await CodexDictation.Start(ct);
                if(!ct.IsCancellationRequested)Respond(status,false);
                return;
            }
            if(!forward&&editing==null&&candidate==null&&weather==""&&NamedButton.Parse(FeatureText(text)) is {} button){
                var status=preview||checking?button.Preview:await button.Run(this,ct);
                if(!ct.IsCancellationRequested)Respond(status,false);
                return;
            }
            if(!forward&&weather==""&&chosen==null&&rememberSite==""&&rememberRoom==""&&await TryMode(FeatureText(text),editing,spoken,ct))return;
            if(!forward&&candidate==null&&weather==""&&await RunDeskFeature(text,ct))return;
            if(weather!=""){
                var search=await RunLocal([new(Op.WebSearch,weather)],ct);
                Respond(search.Text,false);return;
            }
            if(candidate!=null){
                if(!await Consult(text,new(Op.Clarify),false,ct,true,candidate))ClarifyName(text,candidate);
                return;
            }
            if(rememberSite!=""){
                var book=WebTargets.BookmarkPlan(rememberSite,text);
                if(book==null){Respond("网址无效，未执行。",false);return;}
                await ApplyTeaching(new(text,text,book,RememberSite:rememberSite),ct);return;
            }
            var known=!forward&&chosen==null&&rememberRoom==""&&SkillRequest.Parse(text)==null&&ActiveLessons is {} bookOfActions?bookOfActions.Lookup(text,actions)??bookOfActions.Reuse(text,actions):null;
            if(known!=null&&!LessonBook.CanRun(known))known=null;
            Command[] plan=forward?[new(Op.Codex)]:known?.Plan??await actions.Plan(text,ct);
            var c=plan[0];
            ct.ThrowIfCancellationRequested();
            if(c.Kind==Op.Stop){Stop();return;}
            if((chosen!=null||rememberRoom!=""&&Room.FromKey(c.Value)!=null)&&plan is [{Kind:Op.Website}]&&WebTargets.KnownUrl(c.Value)!=null){
                await ApplyTeaching(new(text,text,plan,RememberRoom:rememberRoom,Correction:chosen),ct);return;
            }
            if(known==null&&!forward&&!preview&&!testing&&!checking&&lessons.DraftCount>0&&
               lessons.Recheck(text,spoken,null,actions) is {} pendingLesson&&pendingLesson.Plan.SequenceEqual(plan)){
                await ApplyTeaching(pendingLesson,ct);return;
            }
            if(known==null&&!forward&&LessonBook.LocalVisit(text,plan) is {} localVisit){
                await ApplyTeaching(localVisit,ct);return;
            }
            if(known==null&&await Consult(text,c,forward,ct,spoken))return;
            if(c.Kind==Op.Codex){
                Reply.Text="Codex · 正在查找已有项目和会话…";Caption("Codex · 正在查找已有会话…");
                var matches=await Task.Run(()=>index.Search(text,ct,false),ct);ct.ThrowIfCancellationRequested();
                bool none=matches.Count==0||(!index.Hints(text).Any()&&!matches.Any(p=>p.Score>0));
                bool auto=!none&&((matches.Count==1&&index.Hints(text).Any())||(matches.Count>1&&matches[0].Score>=8&&matches[0].Score>matches[1].Score+3));
                ShowProjects(text,none?[]:matches.Select(p=>p.Thread).ToList(),auto?matches[0].Thread:null,
                    none?"我还没确定目标。你指的是哪个项目或会话？":"");
                return;
            }
            if(c.Kind==Op.Ignore){Respond(c.Value!=""?c.Value:"未执行",false);return;}
            if(c.Kind==Op.Clarify){
                if(c.Value==Forecast.AskCity){AskForDetail(text,c.Value);return;}
                if(WebTargets.IsQuestion(c))Put("");
                if((spoken||WebTargets.IsQuestion(c))&&!c.Value.StartsWith("想让 Codex 做什么")){unclear=text;clarifyUntil=DateTime.Now.AddSeconds(35);}
                bool ask=spoken;
                Respond(c.Value!=""?c.Value:"请说具体的电脑操作，或说“交给 Codex”处理刚才的需求。",ask);return;
            }
            var result=await RunLocal(plan,ct);
            bool unknownTarget=c.Kind is (Op.Switch or Op.Launch)&&!Actions.BrowserActivation(c)&&!Actions.WeChatActivation(c)||
                c.Kind is (Op.WindowShot or Op.Arrange)&&c.Value!=""&&!WindowTargets.Known(c.Value)&&!actions.Apps.ContainsKey(c.Value);
            if(!result.Ok&&known==null&&plan.Length==1&&unknownTarget&&!WindowTargets.Known(c.Value)&&await Consult(text,new(Op.Clarify),false,ct,spoken))return;
            Respond(result.Text+(result.Ok&&known!=null?" · 本机复用":""),spoken&&(!result.Ok||plan.Any(step=>step.Kind is Op.Time or Op.Level or Op.Help)));
            if(!spoken)Input.SelectAll();
        }catch(OperationCanceledException){}catch(Exception ex){if(!ct.IsCancellationRequested)Respond("操作未完成 · "+ex.Message.Clip(62),false);}
        finally{if(op?.Token==ct){End();if(spoken&&!ct.IsCancellationRequested)FinishTurn();RefreshTurn();}}
    }
    void Filter(object s,TextChangedEventArgs e){
        if(SearchHint!=null)SearchHint.Visibility=Search.Text==""?Visibility.Visible:Visibility.Collapsed;
        if(!pending||Options==null)return;
        var key=Sys.Clean(Search.Text);
        Options.ItemsSource=key==""?choices:index.Chats.Where(x=>Sys.Clean(x.Caption+" "+x.Preview+" "+x.Folder+" "+x.More).Contains(key)).ToList();
        Options.SelectedItem=null;ListLabel.Text="已有会话 · "+Options.Items.Count+" 项";
    }
    void Selected(object s,SelectionChangedEventArgs e){voiceConfirmUntil=default;if(Confirm!=null)Confirm.IsEnabled=Options.SelectedItem is Chat&&pending;}
    void Dismiss(object s,RoutedEventArgs e){ResetPicker();Respond("已取消，未发送",false);FinishTurn();}
    void SubmitChat(object s,RoutedEventArgs e)=>_=Dispatch();
    async Task Dispatch(){
        if(!pending||busy||Options.SelectedItem is not Chat selected||draft!=Input.Text.Trim())return;
        var target=draft;ResetPicker();Begin();var ct=op!.Token;
        try {
            Reply.Text="正在转交 "+selected.Project+"…";
            var msg=await Task.Run(()=>index.Queue(selected,target,ct),ct);
            if(!ct.IsCancellationRequested)Respond(msg,true);
        }catch(OperationCanceledException){if(!ct.IsCancellationRequested)Respond("请检查原会话的队列，避免重复提交",false);}
        catch(Exception ex){if(!ct.IsCancellationRequested)Respond("转交未确认 · "+ex.Message.Clip(52),false);}
        finally{if(op?.Token==ct){End();if(!ct.IsCancellationRequested)FinishTurn();RefreshTurn();}}
    }
    void Exiting(object s,RoutedEventArgs e)=>Close();
}
