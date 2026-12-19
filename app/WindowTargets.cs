namespace Luma;
enum Layout { Minimize, Maximize, Restore, Left, Right, Center }
record TargetWindow(nint Handle,uint Pid,string Title,string App);
static class WindowTargets {
    delegate bool Callback(nint h,nint arg);
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback callback,nint arg);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint h,out uint id);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(nint h,StringBuilder title,int length);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(nint h,StringBuilder cls,int length);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] static extern bool IsZoomed(nint h);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint h,int action);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern nint GetWindow(nint hwnd,uint cmd);
    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h,nint after,int x,int y,int width,int height,uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h,int attribute,out int value,int size);

    static readonly Dictionary<string,string[]> Names=new(){
        ["微信"]=["wechat","weixin"],["qq"]=["qq"],["网易云音乐"]=["cloudmusic"],
        ["chatgpt"]=["chatgpt","codex"],["记事本"]=["notepad"],["计算器"]=["calculatorapp","calculator","calc"],
        ["chrome"]=["chrome"],["edge"]=["msedge"],["浏览器"]=["chrome","msedge","firefox","brave","vivaldi","opera"],
        ["资源管理器"]=["explorer"],["vscode"]=["code"],["visualstudio"]=["devenv"],["blender"]=["blender"],
        ["steam"]=["steam","steamwebhelper"],["spotify"]=["spotify"],["qq音乐"]=["qqmusic"],["applemusic"]=["applemusic"],["unity"]=["unity"],["ue"]=["unrealeditor","ue4editor"],
        ["word"]=["winword"],["excel"]=["excel"],["powerpoint"]=["powerpnt"],["设置"]=["systemsettings"],
        ["任务管理器"]=["taskmgr"],["飞书"]=["feishu","lark"],["钉钉"]=["dingtalk"],
        ["画图"]=["mspaint"],["截图工具"]=["snippingtool"],["文件夹"]=["explorer"]
    };
    internal static IEnumerable<string> RegisteredNames=>Names.Keys;
    internal static bool Known(string name)=>Names.ContainsKey(Key(name));
    public static string Key(string input){
        var s=Sys.Clean(input);
        s=Regex.Replace(s,@"^(?:当前的?|前台的?|正在用的?|这个|那个|我的|刚才的?|上一个|现在的?|这一个|一下|软件|应用程序|应用)+","");
        s=Regex.Replace(s,@"(?:的)?(?:当前)?(?:主窗口|窗口|软件界面|界面|画面|页面|客户端|软件|应用程序|应用|程序|屏幕|桌面版|的)+$","");
        return s switch {
            "wechat" or "weixin"=>"微信","gpt" or "codex" or "chatgpt" or "扣代克斯"=>"chatgpt",
            "微软浏览器" or "edgebrowser" or "microsoftedge" or "edge浏览器"=>"edge",
            "谷歌" or "谷歌浏览器" or "chrome浏览器" or "googlechrome" or "google浏览器" or "谷歌chrome" or "谷歌chrome浏览器" or "googlechrome浏览器"=>"chrome",
            "网易云" or "网抑云" or "cloudmusic"=>"网易云音乐",
            "文件资源管理器" or "文件管理器" or "explorer"=>"资源管理器",
            "notepad"=>"记事本","visualstudiocode" or "vs扣的"=>"vscode",
            "虚幻" or "虚幻引擎" or "ue5" or "unrealengine"=>"ue","ppt"=>"powerpoint",
            "它" or "它的" or "当前活动" or "我正在用的" or "活动" or "当前" or "前台" or "这个" or "这" or "正在使用" or "正在打开" or "激活" or "使用中" or "我正在用"=>"",
            _=>s
        };
    }
    static nint last,previous;static uint lastPid,previousPid;static long switchedAt;
    static bool External(nint h,out uint pid){
        GetWindowThreadProcessId(h,out pid);
        return h!=0&&pid!=0&&pid!=Environment.ProcessId&&IsWindowVisible(h)&&h!=GetShellWindow();
    }
    public static void Observe(){
        var h=GetForegroundWindow();if(h==last||!External(h,out var pid))return;
        var cls=new StringBuilder(100);GetClassName(h,cls,100);
        if(cls.ToString() is "Shell_TrayWnd" or "Progman" or "WorkerW" or "Windows.UI.Core.CoreWindow" or "#32768")return;
        previous=last;previousPid=lastPid;switchedAt=Environment.TickCount64;
        last=h;lastPid=pid;
    }
    internal static bool StillCurrent(TargetWindow w)=>Valid(w)&&last==w.Handle&&lastPid==w.Pid;
    internal static TargetWindow? Previous(){
        Observe();
        if(previous==0||Environment.TickCount64-switchedAt>90000||previous==last)return null;
        var w=Read(previous);
        return w!=null&&w.Pid==previousPid?w:null;
    }
    static TargetWindow? Read(nint h,bool includeCloaked=false){
        if(!External(h,out var pid)||!includeCloaked&&DwmGetWindowAttribute(h,14,out var cloaked,4)==0&&cloaked!=0)return null;
        var title=new StringBuilder(512);
        if(GetWindowText(h,title,title.Capacity)==0)return null;
        try{
            using var p=Process.GetProcessById((int)pid);
            string app=p.ProcessName.ToLowerInvariant();
            if(app is "explorer"){
                var cls=new StringBuilder(80);GetClassName(h,cls,80);
                if(cls.ToString() is not ("CabinetWClass" or "ExploreWClass"))return null;
            }
            return new(h,pid,title.ToString(),app);
        }catch{return null;}
    }
    public static bool Valid(TargetWindow w)=>External(w.Handle,out var id)&&id==w.Pid;
    public static bool IsBrowser(TargetWindow w)=>Names["浏览器"].Contains(w.App);
    internal static TargetWindow? Pick(string key,List<TargetWindow> windows,nint current,out bool ambiguous){
        ambiguous=false;
        if(key=="")return windows.FirstOrDefault(x=>x.Handle==current);
        bool hasNames=Names.TryGetValue(key,out var apps);
        int Rank(TargetWindow w){
            if(hasNames)return apps!.Contains(w.App)?4:0;
            string title=Sys.Clean(w.Title);
            if(w.App==key||title==key)return 4;
            if(key.Length<2)return 0;
            if(title.EndsWith("-"+key)||title.EndsWith("—"+key))return 3;
            return title.Contains(key)?1:0;
        }
        var best=windows.GroupBy(Rank).Where(g=>g.Key>0).OrderByDescending(g=>g.Key).FirstOrDefault()?.ToList()??[];
        if(best.Count<2)return best.FirstOrDefault();
        var focused=best.Find(w=>w.Handle==current);
        ambiguous=focused==null;
        return focused;
    }
    // Activation alone can prefer the topmost matching window. Screenshots,
    // keystrokes and layout changes still require unambiguous resolution.
    internal static TargetWindow? PickBrowser(string key,List<TargetWindow> windows,nint current){
        if(key is not ("chrome" or "edge" or "浏览器"))return null;
        bool Match(TargetWindow w)=>Names[key].Contains(w.App);
        return windows.Find(w=>w.Handle==current&&Match(w))??windows.Find(w=>Match(w));
    }
    public static TargetWindow? BrowserToActivate(string query){
        Observe();
        var key=Key(query);
        var all=new List<TargetWindow>();
        bool hidden=false;
        if(!EnumWindows((h,arg)=>{
            if(!External(h,out _)||GetWindow(h,4)!=0)return true;
            var w=Read(h,true);
            if(w==null||!Names[key].Contains(w.App))return true;
            if(DwmGetWindowAttribute(h,14,out var cloaked,4)==0&&cloaked!=0)hidden=true;
            else all.Add(w);
            return true;
        },0))throw new InvalidOperationException("暂时无法读取窗口，未重新启动浏览器");
        var current=External(last,out var pid)&&pid==lastPid?last:0;
        var target=PickBrowser(key,all,current);
        if(target==null&&hidden)throw new InvalidOperationException("浏览器窗口在其他桌面或已隐藏，未新开标签页");
        return target;
    }

    internal static bool Belongs(TargetWindow window,string name)=>
        Names.TryGetValue(Key(name),out var names)&&names.Contains(window.App);
    internal static TargetWindow? Bound(string query){
        Observe();string key=Key(query);
        if(!Names.ContainsKey(key))throw new InvalidOperationException("没有可验证的应用身份");
        var windows=new List<TargetWindow>();
        if(!EnumWindows((h,arg)=>{
            if(GetWindow(h,4)==0&&Read(h) is {} win&&Belongs(win,key))windows.Add(win);
            return true;
        },0))throw new InvalidOperationException("暂时无法读取窗口");
        var current=External(last,out var pid)&&pid==lastPid?last:0;
        var target=Pick(key,windows,current,out bool ambiguous);
        if(ambiguous)throw new InvalidOperationException("有多个同名窗口，请先点目标窗口");
        return target;
    }
    public static TargetWindow Resolve(string query){
        Observe();string key=Key(query);
        var current=External(last,out var pid)&&pid==lastPid?last:0;
        var all=new List<TargetWindow>();
        if(key==""){
            var win=Read(current);
            if(win==null)throw new InvalidOperationException("请先点一下要操作的窗口");
            return win;
        }
        EnumWindows((h,_)=>{var w=Read(h);if(w!=null)all.Add(w);return true;},0);
        var target=Pick(key,all,current,out bool ambiguous);
        return target??throw new InvalidOperationException(ambiguous?"有多个匹配窗口，请先点目标窗口，或说出标题":"没找到「"+key.Clip(20)+"」窗口，请先打开它");
    }
    public static async Task<TargetWindow> WaitFor(string query,bool wasOpened,CancellationToken ct){
        for(int i=0;;i++){
            ct.ThrowIfCancellationRequested();
            try{return Resolve(query);}
            catch(InvalidOperationException) when(wasOpened&&i<24){await Task.Delay(150,ct);}
        }
    }
    public static async Task Restore(TargetWindow w,CancellationToken ct){
        if(!Valid(w))throw new InvalidOperationException("窗口已关闭");
        if(IsIconic(w.Handle)){
            ShowWindowAsync(w.Handle,9);
            for(int i=0;i<20&&IsIconic(w.Handle);i++)await Task.Delay(45,ct);
            if(IsIconic(w.Handle))throw new InvalidOperationException("窗口仍然最小化，请先还原");
            await Task.Delay(240,ct);
        }
        if(!Valid(w))throw new InvalidOperationException("窗口已关闭");
    }
    public static async Task<bool> Focus(TargetWindow w,CancellationToken ct){
        await Restore(w,ct);
        if(GetForegroundWindow()!=w.Handle){
            SetForegroundWindow(w.Handle);await Task.Delay(120,ct);
        }
        return IsFocused(w);
    }
    public static bool IsFocused(TargetWindow w)=>Valid(w)&&GetForegroundWindow()==w.Handle;
    public static async Task<StepResult> Arrange(TargetWindow w,Layout action,CancellationToken ct){
        if(!Valid(w))return StepResult.Fail("窗口已关闭");
        nint h=w.Handle;
        if(action is Layout.Minimize or Layout.Maximize or Layout.Restore){
            ShowWindowAsync(h,action==Layout.Minimize?6:action==Layout.Maximize?3:9);
            for(int i=0;i<12;i++){
                await Task.Delay(45,ct);
                if(!Valid(w))break;
                if(action==Layout.Minimize?IsIconic(h):action==Layout.Maximize?IsZoomed(h):!IsZoomed(h)&&!IsIconic(h))
                    return action switch{Layout.Minimize=>"已最小化",Layout.Maximize=>"已最大化",_=>"已还原窗口"};
            }
            return StepResult.Fail("窗口未响应，可能不支持此操作");
        }
        await Restore(w,ct);
        if(IsZoomed(h)){ShowWindowAsync(h,9);await Task.Delay(230,ct);}
        var area=System.Windows.Forms.Screen.FromHandle(h).WorkingArea;
        int width=action==Layout.Center?area.Width*3/4:area.Width/2;
        int height=action==Layout.Center?area.Height*4/5:area.Height;
        int x=action==Layout.Left?area.Left:action==Layout.Right?area.Right-width:area.Left+(area.Width-width)/2;
        if(!Valid(w)||!SetWindowPos(h,0,x,area.Top+(area.Height-height)/2,width,height,0x14))
            return StepResult.Fail("未能调整窗口大小");
        return action switch {Layout.Left=>"窗口已靠左",Layout.Right=>"窗口已靠右",_=>"窗口已居中"};
    }
}
