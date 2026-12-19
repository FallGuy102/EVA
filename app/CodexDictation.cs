using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Threading;

namespace Luma;

// A single opt-in desktop control. Never search web content for a button,
// infer a coordinate, click a toggle to stop recording, or submit a draft.
static class CodexDictation {
    const string App=@"(?:codex|codeks|codecs|扣代克斯|科德克斯|扣德克斯|寇德克斯|科迪克斯|扣迪克斯|扣得克斯)(?:桌面版|客户端|窗口)?";
    const string Mic=@"(?:语音(?:输入|听写|录入|识别|转文字)?|听写|麦克风|话筒|录音|dictation|dictate)(?:的)?(?:按钮|按键|键|图标|功能)?";
    const string Action=@"(?:点击|点开|点|按下|按|戳|打开|开启|启动|开始|启用)(?:一下)?";
    const string Link=@"(?:里(?:面)?|上(?:面)?|中|输入框旁边|输入框右边|输入框|右下角|上面)?的?(?:那个|这个)?";
    static readonly Regex Request=new("^(?:麻烦你?|请|帮我|给我|替我|现在|请你|先|能不能帮我){0,4}(?:"+
        Action+App+Link+Mic+"|(?:在|到|去|切换到|切到|打开|进入)?"+App+Link+
        "(?:然后|再)?(?:帮我|给我)?"+Action+Mic+"|(?:把|将)"+App+Link+Mic+Action+
        "|(?:用|让)"+App+"(?:开始|打开|开启)?(?:语音输入|听写|语音听写))(?:(?:一下)?(?:吧|啊|呀)?)$",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    internal const string Preview="本机点击 Codex「听写」· 不发送消息";
    internal static bool Matches(string input)=>input.Length<=96&&input.IndexOfAny(['?','？'])<0&&Request.IsMatch(Sys.Clean(input).TrimEnd('.'));
    static readonly string[] Names=["听写","开始听写","语音输入","开始语音输入","Dictate","Start dictation","Start voice input"];
    // Never switch apps to resolve a bare "voice" request. The caller has
    // already resolved the current external window for this command.
    static readonly Regex ShortMic=new("^"+Mic+"$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static bool ForWindow(NamedButton request,TargetWindow w)=>
        (request.App==""||WindowTargets.Key(request.App)=="chatgpt")&&
        ShortMic.IsMatch(request.Label)&&w.App is ("chatgpt" or "codex")&&IsCodex(w);
    internal static bool IsCodex(TargetWindow w){
        if(!WindowTargets.Valid(w))return false;
        using var p=Process.GetProcessById((int)w.Pid);
        string file=p.MainModule?.FileName??"";
        return Regex.IsMatch(file,@"\\WindowsApps\\OpenAI\.Codex_[^\\]+\\app\\(?:ChatGPT|Codex)\.exe$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    }
    internal static bool Usable(AutomationElement b){
        var info=b.Current;
        if(!info.IsEnabled||info.IsOffscreen||info.ControlType!=ControlType.Button||
           !Names.Contains(info.Name,StringComparer.OrdinalIgnoreCase)||
           !info.ClassName.Contains("button-composer",StringComparison.Ordinal))return false;
        var bounds=info.BoundingRectangle;
        return !bounds.IsEmpty&&bounds.Width>0&&bounds.Height>0;
    }
    internal static (AutomationElement Button,InvokePattern Pattern) Locate(TargetWindow w,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        if(!IsCodex(w))throw new InvalidOperationException("请先打开 Codex 桌面版");
        var root=AutomationElement.FromHandle(w.Handle);
        var labels=Names.Select(n=>(Condition)new PropertyCondition(AutomationElement.NameProperty,n,PropertyConditionFlags.IgnoreCase)).ToArray();
        var condition=new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),new OrCondition(labels));
        var buttons=root.FindAll(TreeScope.Descendants,condition).Cast<AutomationElement>().Where(Usable).Take(2).ToList();
        ct.ThrowIfCancellationRequested();
        if(buttons.Count>1)throw new InvalidOperationException("有多个听写按钮，请先选中目标对话");
        if(buttons.Count!=1||!buttons[0].TryGetCurrentPattern(InvokePattern.Pattern,out var action)||action is not InvokePattern invoke)
            throw new InvalidOperationException("未找到可用的听写按钮，请检查 Codex 输入框");
        return (buttons[0],invoke);
    }
    internal static void InvokeOnce(Func<bool> valid,Action invoke,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        if(!valid())throw new InvalidOperationException("目标窗口或按钮已变，未点击");
        ct.ThrowIfCancellationRequested();
        invoke();
    }
    internal static async Task<string> Start(CancellationToken ct){
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(4500);
        var token=deadline.Token;
        try{
            var w=WindowTargets.Bound("codex");
            if(w==null||!IsCodex(w))return "请先打开 Codex 桌面版的目标对话";
            if(!await WindowTargets.Focus(w,token))return "请先切到 Codex，再说一次";
            await Task.Run(()=>{
                var (button,invoke)=Locate(w,token);
                InvokeOnce(()=>IsCodex(w)&&Usable(button)&&WindowTargets.IsFocused(w),invoke.Invoke,token);
            },token).WaitAsync(token);
            return "已点击 Codex 听写 · 请看输入框";
        }catch(OperationCanceledException) when(!ct.IsCancellationRequested){return "听写按钮响应超时，请查看 Codex";}
        catch(ElementNotAvailableException){return "听写按钮已变化，请检查 Codex";}
        catch(InvalidOperationException e){return e.Message;}
        catch(COMException){return "Codex 暂时无法响应，请检查听写按钮";}
    }
    // Test path cannot activate a window or invoke a real button.
    internal static void Inspect(string root){
        string path=Path.Combine(root,"checks","codex-button.txt");
        File.WriteAllText(path,"");
        void Check(string name,bool ok){
            File.AppendAllText(path,(ok?"PASS ":"FAIL ")+name+"\n");
            if(!ok)Environment.ExitCode=1;
        }
        try{
            foreach(string phrase in new[]{"点击 Codex 的语音按钮","点一下 Codex 的听写","帮我按下Codex麦克风","在 Codex 里面点一下语音输入","Codex开始听写","打开 Codex 的语音输入","把扣代克斯的听写打开","切换到Codex然后点击话筒","用 Codex 听写","点击一下 Codex 里面的那个语音按钮"})
                Check(phrase,Matches(phrase));
            foreach(string phrase in new[]{"别点击Codex的语音按钮","如果点击Codex听写","点击麦克风","打开Codex","点击保存","点击Codex发送","点击Codex语音按钮然后发送","怎么点击Codex语音按钮","给Codex加个听写按钮","点击Codex语音按钮？","关闭Codex听写","搜索Codex语音输入"})
                Check("ignore "+phrase,!Matches(phrase));
            var fake=new System.Windows.Controls.Button{Content="听写"};
            int calls=0;fake.Click+=(_,_)=>calls++;
            var peer=new ButtonAutomationPeer(fake);
            var pattern=(IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!;
            try{InvokeOnce(()=>false,pattern.Invoke,CancellationToken.None);}catch(InvalidOperationException){}
            try{InvokeOnce(()=>true,pattern.Invoke,new CancellationToken(true));}catch(OperationCanceledException){}
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            Check("no stale or cancelled click",calls==0);
            InvokeOnce(()=>true,pattern.Invoke,CancellationToken.None);
            Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            Check("local WPF button invoked once",calls==1);
            var timer=Stopwatch.StartNew();
            var target=WindowTargets.Bound("codex")??throw new InvalidOperationException("Codex missing");
            var spoken=NamedButton.Parse("点击语音按钮")!;
            var generic=Task.Run(()=>spoken.Find(target,CancellationToken.None)).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            Check("spoken voice resolves to composer dictation",generic.Count==1&&generic[0].Composer&&Usable(generic[0].Element)&&NamedButton.StillVisible(generic[0]));
            foreach(var text in new[]{"点击语音按钮","点一下麦克风","点击当前窗口的听写按钮","点击语音输入","点击话筒图标"}){
                var request=NamedButton.Parse(text)!;
                Check("same-window no prompt "+text,request.App==""&&!request.Sensitive&&ForWindow(request,target));
                Check("do not redirect from another window "+text,!ForWindow(request,target with{App="chrome"}));
            }
            foreach(var text in new[]{"点击发送","点击语音通话","点击微信的语音按钮","点击停止录音","点击共享屏幕","点击语音模式"})
                Check("not dictation "+text,NamedButton.Parse(text) is {} other&&!ForWindow(other,target));
            Check("no repeat confirmation",!NamedButton.Parse("点击麦克风按钮")!.Preview.Contains("需确认"));
            timer.Restart();
            var result=Task.Run(()=>Locate(target,CancellationToken.None)).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            Check("read-only composer lookup "+timer.ElapsedMilliseconds+" ms",result.Pattern!=null&&Automation.Compare(result.Button,generic[0].Element));
        }catch(Exception e){Check(e.GetType().Name+" "+e.Message.Clip(96),false);}
    }
}
