using NAudio.CoreAudioApi;
namespace Luma;
enum Op { Ignore, Help, Time, Level, Set, Add, Mute, Sound, Launch, Switch, Website, WebSearch, Screenshot, WindowShot, Arrange, Place, Shortcut, Play, Pause, Next, Previous, Codex, Clarify, Stop, Skill }
enum WebBrowserChoice { Default, Chrome, Edge }
record Command(Op Kind,string Value="",int N=0,SearchEngine Engine=SearchEngine.Bing){
    // Leave pre-existing lesson fingerprints unchanged for default-browser commands.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public WebBrowserChoice Browser {get;init;}
}
sealed partial class Actions(Brain brain,ThreadIndex? projects=null) {
    public IReadOnlyDictionary<string,string> Links=>Sites;
    internal Func<string,string?>? RoomPreference,Bookmark;
    internal static readonly Dictionary<string,string> Sites=new(StringComparer.OrdinalIgnoreCase) {
        ["bilibili"]="https://www.bilibili.com/",["b站"]="https://www.bilibili.com/",["哔哩哔哩"]="https://www.bilibili.com/",["百度"]="https://www.baidu.com/",
        ["抖音"]="https://www.douyin.com/",["小红书"]="https://www.xiaohongshu.com/",["淘宝"]="https://www.taobao.com/",["京东"]="https://www.jd.com/",
        ["必应"]="https://www.bing.com/",["维基百科"]="https://zh.wikipedia.org/",["google"]="https://www.google.com/",["gmail"]="https://mail.google.com/",["豆瓣"]="https://www.douban.com/",["腾讯视频"]="https://v.qq.com/",
        ["youtube"]="https://www.youtube.com/",["油管"]="https://www.youtube.com/",["谷歌"]="https://www.google.com/",
        ["github"]="https://github.com/",["知乎"]="https://www.zhihu.com/",["微博"]="https://weibo.com/",
        ["xqc直播间"]="https://www.twitch.tv/xqc",["xqc的直播间"]="https://www.twitch.tv/xqc",
        ["kick"]="https://kick.com/",["twitch"]="https://www.twitch.tv/",["chatgpt"]="https://chatgpt.com/",["浏览器"]="https://www.bing.com/"
    };
    public Dictionary<string,(string Name,string Id)> Apps=new();
    static readonly Dictionary<string,string> aliases=new(){
        ["网易云"]=Music.NetEase,["网抑云"]=Music.NetEase,["cloudmusic"]=Music.NetEase,["网易云音乐"]=Music.NetEase,["苹果音乐"]="applemusic",
        ["vscode"]="Visual Studio Code",["weixin"]="微信",["wechat"]="微信",["微软浏览器"]="Microsoft Edge",["edge"]="Microsoft Edge",["谷歌浏览器"]="Google Chrome",["chrome"]="Google Chrome",["搅拌机"]="Blender",["计算器"]="计算器",["notepad"]="记事本",["记事本"]="记事本",["资源管理器"]="文件资源管理器",["文件管理器"]="文件资源管理器",["微信"]="微信",["b站"]="b站",["逼站"]="b站",["笔站"]="b站",["比站"]="b站",["哔站"]="b站",["皮站"]="b站",["币站"]="b站",["必站"]="b站",["壁站"]="b站",["比战"]="b站",["b战"]="b站",["vs扣的"]="Visual Studio Code",["浏览器"]="浏览器"
    };
    readonly object appLock=new();
    Task? pendingApps;
    public Task LoadApps(){
        lock(appLock){
            if(pendingApps==null||pendingApps.IsCompleted)pendingApps=ReadApps();
            return pendingApps;
        }
    }
    async Task ReadApps() {
        string ps=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
        var r=await Sys.Run(Sys.Info(ps,"-NoProfile","-NonInteractive","-Command","[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false); Get-StartApps | Select-Object Name,AppID | ConvertTo-Json -Compress"),20);
        if(r.Exit!=0)return;
        var dict=new Dictionary<string,(string Name,string Id)>();
        using var doc=JsonDocument.Parse(r.Output.Trim('\uFEFF'));
        foreach(var a in doc.RootElement.EnumerateArray()){
            var name=a.Str("Name");var id=a.Str("AppID");
            if(name.Length>0&&id.Length>0&&!Regex.IsMatch(name,"卸载|uninstall|remove|删除|shutdown|关机|重置|recovery",RegexOptions.IgnoreCase))
                dict[Sys.Clean(name)]=(name,id);
        }
        MapChatApp(dict);
        Apps=dict;
    }
    // The Windows display name is ChatGPT even when the registered package is OpenAI.Codex.
    internal static void MapChatApp(Dictionary<string,(string Name,string Id)> apps){
        var chat=apps.Values.FirstOrDefault(x=>Regex.IsMatch(x.Id,@"^OpenAI\.Codex_[a-z0-9]+!App$",RegexOptions.IgnoreCase));
        if(chat.Id==null&&!apps.TryGetValue("chatgpt",out chat)&&!apps.TryGetValue("codex",out chat)&&!apps.TryGetValue("gpt",out chat))return;
        apps["chatgpt"]=chat;
    }
    const string ChatAlias=@"(?:chatgpt|gpt|codex|g\.p\.t\.?|chatg\.p\.t\.?|扣[代带德的得迪]克斯)";
    static bool Has(string s,string pattern)=>Regex.IsMatch(s,pattern,RegexOptions.CultureInvariant);
    public static string Fix(string s) {
        s=Regex.Replace(s.Trim(),@"传送[宋松送]?[代带戴袋]","传送带");
        s=Regex.Replace(s,@"^(把)?(音量|声音)\2+","$1$2");
        s=Regex.Replace(s,@"^(打开|帮我打开|启动)记+事本$","$1记事本");
        return Regex.Replace(s,@"^(打开|去|帮我打开)[霹雳噼批哔比必皮丽厉里利哩力]{4,}$","$1哔哩哔哩");
    }
    public static int Number(string str){
        str=str.Replace("两","二").Replace("〇","零");
        if(int.TryParse(str,out var n))return n;
        if(str is "一百" or "百")return 100;
        int Digit(string v)=>v.Length==1?"零一二三四五六七八九".IndexOf(v[0]):-1;
        if(str.Contains('十')){
            var parts=str.Split('十');if(parts.Length!=2)return -1;
            var a=parts[0]==""?1:Digit(parts[0]); var b=parts[1]==""?0:Digit(parts[1]);
            return a>0&&b>=0?a*10+b:-1;
        }
        return Digit(str);
    }
    public static string TrimRequest(string raw)=>Regex.Replace(raw,@"^(?:请你|请|麻烦你|麻烦|快点|能不能|可不可以|帮我|给我|我想要|我想|你能|可以|再|现在|一下|先)+","");
    public Command Local(string original) {
        if(SkillRequest.Compile(original) is {} skill)return skill;
        var s=TrimRequest(Sys.Clean(Fix(original).Replace("https://","").Replace("http://","")));
        s=Regex.Replace(s,@"(吧|一下|一下子|好吗|好么|谢谢|就行)$","");
        if(s.Length==0)return new(Op.Ignore);
        if(Has(s,@"^(?:这个|那个|这次|刚才的|要不)?(?:就|先|还是)?(?:算了|算啦|算了吧|不弄了|不需要了|取消吧|停下|不用了|没事了|不要了)$"))return new(Op.Ignore);
        if(Has(s,@"^(?:还?是|你|这次|先|就|千万|暂时)*(?:勿|不要|别|不用|不需要|不要再|不想|先别|别再)"))return new(Op.Ignore);
        s=Regex.Replace(s,@"^(?:把|将)(.{1,34}?)(?:给我|帮我|再)?(?:调出来|叫出来|打开|打开来|启动|切出来|切回来|切到前台|切到前面|调到前台|放到前台)$","打开$1");
        if(s=="打开我的电脑")return new(Op.Place,"此电脑");
        s=Regex.Replace(s,@"^(打开|切换到|切回|调出|回到|切到|启动)(?:刚才的?|之前的?|上次的?)?(?:那个|这个|我的|一下)","$1");
        s=Regex.Replace(s,@"^(?:开一下|开个|开一下那个|帮忙打开|帮忙启动|开启)(.+)$","打开$1");
        s=Regex.Replace(s,@"^(调高|调低|提高|降低|设置|调整|调节|调)(?:一下)?(?:系统|电脑)?(?:的)?(音量|声音)((?:至|到|为|成|百分之|\d|[一二两三四五六七八九十]).*)$","$2$1$3");
        if(Has(s,@"^(把|将)?(电脑|系统|扬声器|电脑上)?的?(声音|音量)")){
            s=Regex.Replace(s,@"^(把|将)?(电脑|系统|扬声器|电脑上)?的?(声音|音量)(?:再|给我|稍微|稍稍|帮我)*","音量");
            s=Regex.Replace(s,@"(一点|点)(?:儿|儿吧|点儿)$","$1");
            s=Regex.Replace(s,@"^音量(?:往|朝)(上|下)(?:调|调节)","音量调$1").Replace("音量调上点","音量调高点").Replace("音量调下点","音量调低点");
        }
        if(Has(s,@"^(停止监听|停止听写|关掉麦克风|关闭麦克风|暂停监听|休息一下|停止录音|闭麦|暂停听写)$"))return new(Op.Stop);
        if(Has(s,@"^(取消(?!静音|电脑静音)|算了|没事|算啦|没事了|不要|别|不用|别再|请勿|我说的是|如果)"))return new(Op.Ignore);
        if(Has(s,@"^(?:(?:检查|查看)(?:一下)?|查一下|告诉我|查查|看一下|看看|查询|报一下)(?:现在|当前|电脑|系统|的)*(?:时间|几点了?|几号|星期几|日期)$"))return new(Op.Time);
        if(Has(s,@"^(?:(?:检查|查看)(?:一下)?|查一下|告诉我|查查|看一下|看看|查询|检查|报一下)(?:现在|当前|电脑|系统|的)*(?:声音|音量)(?:是多少|多少|多大)?$"))return new(Op.Level);
        if(Has(s,@"^(你好|在吗|在不在|你能做什么|帮助|你是谁|哈喽|你在吗|有什么功能)$"))return new(Op.Help);
        if(Has(s,@"^(?:都|已经)?(几点|几点钟|报时|时间|告诉我几点|今天[星期几号]+|日期|星期几)(了|钟|啦|是多少)?(呀|啊|呢)?$"))return new(Op.Time);
        if(Has(s,@"^(?:用|通过|在)(?:浏览器|网页)(?:上|里|中)?(?:打开|访问|进入)"+ChatAlias+@"(?:官网|首页|网站|网页|网页版)?$"))return new(Op.Website,"chatgpt");
        if(Has(s,@"^(?:让|请|发给|交给|转到|叫|转交给?|转给|通知|通过|用)?(?:codex|扣带克斯|扣德克斯|扣的克斯|扣得克斯|扣戴克斯|扣迪克斯|科德克斯|扣代克斯|扣迪斯|科迪斯|扣得斯|扣带斯|扣滴克斯|code克斯).+"))return new(Op.Codex);
        if(DesktopCommands.Parse(original,s) is Command desktop)return desktop;
        if(WebTargets.BrowserSite(s,RoomPreference) is {} navigation)return navigation;
        var webBody=WebTargets.WithoutBrowser(s,out var browser);
        if(WebTargets.VisitRoom(webBody,RoomPreference) is Command site)return site with{Browser=browser};
        if(browser!=WebBrowserChoice.Default&&webBody.Length<s.Length){
            var visitOnly=Local(webBody);
            if(visitOnly.Kind==Op.Website)return visitOnly with{Browser=browser};
        }
        if(Routine.Parse(s) is Command routine)return routine;
        var visit=WebTargets.NormalizeVisit(s);
        if(visit!=s&&Routine.Parse(visit) is Command destination)return destination;
        s=visit;
        if(Music.Parse(s) is Command media)return media;
        if(Has(s,"(然后|并且|同时|接着|再帮我|再给我|不要打开|不要调|帮忙分析)"))return new(Op.Clarify);
        if(Has(s,@"^(静音|关掉声音|关掉音量|关闭声音|把声音关掉|把声音关了|把音量关掉|把电脑静音|电脑静音)$"))return new(Op.Mute);
        if(Has(s,@"^(恢复声音|解除静音|取消静音|打开声音|打开音量|取消电脑静音|恢复音量)$"))return new(Op.Sound);
        if(Has(s,@"^(音量|声音)(多大|是多少|多少|有多大)?$"))return new(Op.Level);
        if(Has(s,@"^(?:把|将)?(?:电脑|系统|扬声器)?(?:音量|声音|音量大小)(?:调|调节|调得|调的|开|再)?(?:大|高|加|响|小|低|减|轻)(?:点|一点|一些|一点点|点儿|一格|些)?$")||Has(s,@"^(调高|调低|调小|调大|减小|增大|提高|降低)(音量|声音)$"))
            return new(Op.Add,"",Has(s,"小|低|减|轻")?-5:5);
        var vm=Regex.Match(s,@"^(?:把|将)?(?:电脑|系统|扬声器)?(?:的)?(?:音量|声音)(?:给我)?(?:设置|设|调整|调节|调|开|变|降低|增加|减少|提高|调高|调低|调大|调小|增大|减小|加|减)?(?:至|到|成|为)?(?:百分之)?([0-9零〇一二两三四五六七八九十百]+)(?:%|％|格)?$");
        if(vm.Success){
            var n=Number(vm.Groups[1].Value);if(n<0||n>100)return new(Op.Ignore,"音量可设为 0 到 100");
            if(Has(s,@"(降低|增加|减少|提高|调高|调低|调大|调小|增大|减小|加|减)")&&!Has(s,"到|至|成|为"))return new(Op.Add,"",n*(Has(s,"低|减少|调小|减小|减")?-1:1));
            return new(Op.Set,"",n);
        }
        if(Has(s,@"^(?:设置|调节|调高|调低|切换)?(?:音量|声音)(?:小一点|低一点|小点|调小点)$"))return new(Op.Add,"",-5);
        var open=Regex.Match(s,@"^(打开|启动|运行|进入|访问|切换到|切到|切回|回到|去|看一下|调出|唤起|切换)(?:一下|我的|一个)?(.+)$");
        if(open.Success){
            var target=open.Groups[2].Value;
            if(Has(target,@"^(?:网页|网站|网页版|桌面版|软件|应用)?"+ChatAlias+@"(?:的)?(?:网页版|网页|网站|官网|首页|桌面版|客户端|软件|程序|应用|窗口|主窗口)?$")){
                bool web=open.Groups[1].Value=="访问"||Has(target,"网页|网站|官网|首页");
                return new(web?Op.Website:Op.Launch,"chatgpt");
            }
            string obj=Regex.Replace(open.Groups[2].Value,@"(的)?(网页|网站|窗口|官网|首页)$","");
            obj=Regex.Replace(obj,@"^(网站|网页)","");
            if(string.IsNullOrEmpty(obj))return new(Op.Ignore,"请告诉我应用名或网址");
            bool switching=open.Groups[1].Value.StartsWith("切")||open.Groups[1].Value.StartsWith("回");
            if(!Has(target,@"网页|网站|官网|首页|页面")&&open.Groups[1].Value!="访问"&&
               (switching||target.EndsWith("窗口")||obj is not ("谷歌" or "google"))){
                var browserApp=WindowTargets.Key(obj) switch{
                    "chrome"=>"googlechrome","edge"=>"microsoftedge","浏览器"=>"浏览器",
                    "google" when switching||target.EndsWith("窗口")=>"googlechrome",_=>""
                };
                if(browserApp!="")return new(switching?Op.Switch:Op.Launch,browserApp);
            }
            obj=Sys.Clean(aliases.GetValueOrDefault(obj,obj));
            if(Links.ContainsKey(obj))return new(Op.Website,obj);
            if(IsDomain(obj))return new(Op.Website,obj);
            if(WebTargets.MissingSite(s) is string label){
                var address=Bookmark?.Invoke(label);
                if(address!=null&&WebTargets.Address(address)==address)return new(Op.Website,address);
                return new(Op.Clarify,"网址 · "+label+" 的地址是什么？输入域名，或说“搜索”。");
            }
            if(Apps.ContainsKey(obj)||Music.IsPlayer(obj)||obj is "微信" or "steam" or "记事本" or "codex" or "计算器" or "文件资源管理器")return new(Op.Launch,obj);
            if(switching)return new(Op.Switch,obj);
            return new(Op.Clarify,obj);
        }
        if(WorkRequest(s))return new(Op.Codex);
        return new(Op.Clarify);
    }
    static bool IsDomain(string s)=>s.Length<200&&Regex.IsMatch(s,@"^(?:https?://)?(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,18}(/[a-z0-9/_-]*)?$");
    internal Func<bool>? PreferAstra;
    public async Task<Command> Parse(string input,CancellationToken token) {
        var cmd=Local(input);
        if(cmd.Kind!=Op.Clarify)return cmd;
        if(cmd.Value==Routine.AskWindow||WebTargets.IsQuestion(cmd))return cmd;
        if(cmd.Value!="")return new(Op.Switch,cmd.Value);
        string key=Sys.Clean(input);
        if(Has(key,@"取消|算了|没事了|别再|不要|先别|不用了|不需要|先停|别打开|别调|别发"))return new(Op.Ignore);
        if(Has(key,@"然后|并且|同时|接着|再帮我|再给我"))return new(Op.Clarify);
        var everyday=await InferRoutine(input,token);
        if(everyday!=null)return everyday;
        // The small local model handles bounded desktop intents only when
        // the dedicated router is available. It cannot pick the project.
        if(PreferAstra?.Invoke()==true&&!KeepLocal(input))return new(Op.Clarify);
        var semantic=await RouteUnclear(input,key,token);
        if(semantic!=null)return semantic;
        // Give the classifier real local choices. Never let a model generate an executable, address or number.
        var objects=Links.Keys.Concat(Apps.Keys).Concat(aliases.Keys).Concat(["steam","codex","gpt","blender"])
            .Where(k=>k.Length>=2&&key.Contains(k)).OrderByDescending(k=>k.Length).Distinct().ToList();
        string? named=objects.FirstOrDefault();
        bool oneObject=named!=null&&objects.All(name=>named.Contains(name));
        const string goal="判断用户想做什么。open=打开已有软件、网站或切换窗口，quieter=调低系统音量，louder=调高系统音量，volume=问音量，time=问时间日期，hello=问候，task=要求开发、修改项目、调查或解答复杂问题，ignore=撤销、否定、闲聊、背景音或没说清楚。简单电脑操作不能选task。";
        var result=await brain.Choose(goal,input,["open","quieter","louder","volume","time","hello","task","ignore"],token);
        bool volume=Has(key,@"音量|声音|音响|喇叭|听不清|听不见|好吵|太吵|太响");
        bool step=volume&&!Has(key,@"\d|百分之|静音|多少|什么|怎么|设置|游戏|视频里|代码");
        return result switch{
            "open" when oneObject&&Has(key,"打开|启动|切|调出|看一下|进一下|唤|前台|调一下|拉起来|弄出来|叫出来")=>Local("打开"+named),
            "quieter" when step&&Has(key,"低|小|轻|安静|吵|太响|降")=>new(Op.Add,"",-5),
            "louder" when step&&Has(key,"高|大|加|听不清|听不见|响一点")=>new(Op.Add,"",5),
            "time" when Has(key,"几|时间|日期|星期|钟")=>new(Op.Time),
            "volume" when volume=>new(Op.Level),"hello" when Has(key,"你好|哈喽|在吗|在不在|你会什么|你能做什么|帮助|功能介绍|嗨|hello")=>new(Op.Help),
            "task" when Has(key,"改|查|优化|修|项目|代码|分析|为什么|怎么|如何|解释|帮我做|设计|游戏|实现|codex|开发|处理|工作区|继续|你觉得|制作|建议|写|排除|找|搜|解决|调整|画|测试|加一个|一下原因|哪里|什么是|总结|调研|翻译|研究|能不能做")||Has(key,@"把.+(再|弄|换|成|做|变)")&&!volume&&!oneObject=>new(Op.Codex),
            _=>new(Op.Clarify)};
    }
    public string Do(Command c)=>Execute(c).Text;
    public StepResult Execute(Command c){
        switch(c.Kind) {
            case Op.Help:return "我是 EVA。可以说“截取微信窗口”“打开下载文件夹”或“把浏览器靠左”。也可以连说几步。";
            case Op.Time:return DateTime.Now.ToString("M 月 d 日 dddd HH:mm",System.Globalization.CultureInfo.GetCultureInfo("zh-CN"));
            case Op.Website:
                string? url=WebTargets.KnownUrl(c.Value);
                if(url==null&&!IsDomain(c.Value))return StepResult.Fail("没有找到网址");
                url??="https://"+c.Value;
                var request=WebTargets.LaunchRequest(c.Browser,url);
                if(request==null)return StepResult.Fail("未找到指定浏览器或网址无效");
                Process.Start(request)?.Dispose();return "已请求"+WebTargets.WithBrowser("打开 "+WebTargets.Describe(c.Value),c.Browser);
            case Op.Switch:case Op.Launch:
                if(BrowserActivation(c))return ActivateApp(c,WindowTargets.BrowserToActivate,BringForward,LaunchApp);
                if(WeChatActivation(c))return ActivateWeChat(c);
                var matched=Focus(c.Value);
                if(matched!=null)return matched;
                return LaunchApp(c);
            case Op.Level:case Op.Set:case Op.Add:case Op.Mute:case Op.Sound:
                using(var devices=new MMDeviceEnumerator())
                using(var dev=devices.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia)){
                    var v=dev.AudioEndpointVolume;
                    if(c.Kind==Op.Mute)v.Mute=true;
                    if(c.Kind==Op.Sound)v.Mute=false;
                    if(c.Kind==Op.Set||c.Kind==Op.Add) v.MasterVolumeLevelScalar=Math.Clamp((c.Kind==Op.Add?v.MasterVolumeLevelScalar:0)+c.N/100f,0f,1f);
                    return "系统音量 "+Math.Round(v.MasterVolumeLevelScalar*100)+"%"+(v.Mute?" · 已静音":"");
                }
            default:return StepResult.Fail("无法执行这个动作");
        }
    }
    [DllImport("user32.dll")] static extern bool EnumWindows(WinCallback callback,IntPtr l);
    delegate bool WinCallback(IntPtr hwnd,IntPtr l);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder s,int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int n);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint cmd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    internal static IntPtr ChatWindow(){
        // Match the desktop process, not a browser tab or console with "GPT" in its title.
        var ids=new HashSet<uint>();
        foreach(var name in new[]{"ChatGPT","Codex"}){
            foreach(var p in Process.GetProcessesByName(name)){
                using(p)try{
                    if(name=="ChatGPT"||p.MainModule?.FileName.EndsWith(@"\app\Codex.exe",StringComparison.OrdinalIgnoreCase)==true)
                        ids.Add((uint)p.Id);
                }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            }
        }
        IntPtr found=IntPtr.Zero;
        if(ids.Count>0)EnumWindows((h,_)=>{
            if(!IsWindowVisible(h)||GetWindow(h,4)!=IntPtr.Zero)return true;
            GetWindowThreadProcessId(h,out var pid);
            if(!ids.Contains(pid))return true;
            var title=new StringBuilder(128);
            if(GetWindowText(h,title,title.Capacity)==0)return true;
            found=h;return false;
        },IntPtr.Zero);
        return found;
    }
    internal static bool ChatIsForeground(){
        var h=ChatWindow();
        return h!=IntPtr.Zero&&GetForegroundWindow()==h&&!IsIconic(h);
    }
    internal static bool BrowserActivation(Command c)=>c.Kind is (Op.Switch or Op.Launch)&&WindowTargets.Key(c.Value) is ("chrome" or "edge" or "浏览器");
    internal static bool WeChatActivation(Command c)=>c.Kind is (Op.Switch or Op.Launch)&&WindowTargets.Key(c.Value)=="微信";
    // Weixin can have an untitled main window, several helper processes, or
    // only a tray icon. Inspect process ownership, not document/chat titles.
    internal static bool WeChatForeground(){
        nint h=GetForegroundWindow();
        if(h==0||IsIconic(h))return false;
        GetWindowThreadProcessId(h,out var pid);
        try{
            using var p=Process.GetProcessById((int)pid);
            return p.ProcessName.ToLowerInvariant() is "weixin" or "wechat";
        }catch{return false;}
    }
    static TargetWindow? WeChatMain(out bool running){
        running=false;
        TargetWindow? chosen=null;
        foreach(var name in new[]{"Weixin","WeChat"})
        foreach(var p in Process.GetProcessesByName(name)){
            using(p)try{
                if(p.HasExited)continue;
                running=true;
                var h=p.MainWindowHandle;
                if(h==0||!IsWindowVisible(h))continue;
                var window=new TargetWindow(h,(uint)p.Id,"",name.ToLowerInvariant());
                if(WindowTargets.Valid(window)&&(chosen==null||IsIconic(chosen.Handle)))chosen=window;
            }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        }
        return chosen;
    }
    StepResult ActivateWeChat(Command c){
        if(WeChatForeground())return "微信已在前台";
        var target=WeChatMain(out bool running);
        if(target!=null){
            BringForward(target);
            if(WeChatForeground())return "已切换到微信";
        }
        if(!running&&c.Kind==Op.Switch)return StepResult.Fail("微信还没有启动");
        var request=LaunchApp(c with {Value="微信"});
        if(!request.Ok)return request;
        for(int i=0;i<24;i++){
            Thread.Sleep(125);
            if(WeChatForeground())return "已打开微信";
            if(i==6&&target==null&&WeChatMain(out _) is {} opened)BringForward(opened);
        }
        return StepResult.Fail("已请求微信，但没能确认切到前台");
    }
    StepResult LaunchApp(Command c){
        if(c.Value=="浏览器")return Execute(new(Op.Website,"浏览器"));
        if(c.Value=="文件资源管理器"){Process.Start(Path.Combine(Environment.SystemDirectory,@"..\explorer.exe"));return "已打开资源管理器";}
        if(!Apps.TryGetValue(c.Value,out var app))return StepResult.Fail("没找到「"+c.Value.Clip(20)+"」，请换个名称");
        if(Regex.IsMatch(app.Id,@"^steam://rungameid/[0-9]+$"))Process.Start(new ProcessStartInfo(app.Id){UseShellExecute=true});
        else {
            if(!Regex.IsMatch(app.Id,@"^[^""\r\n]+$"))return StepResult.Fail("该应用无法启动");
            var start=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){UseShellExecute=false};
            start.ArgumentList.Add(@"shell:AppsFolder\"+app.Id);Process.Start(start);
        }
        return "已请求打开 "+app.Name;
    }
    // Browser activation runs on a worker, never block the WPF dispatcher.
    internal static bool BringForward(TargetWindow win){
        if(!WindowTargets.Valid(win))return false;
        if(IsIconic(win.Handle)){
            ShowWindowAsync(win.Handle,9);
            for(int i=0;i<16&&IsIconic(win.Handle);i++)Thread.Sleep(30);
        }
        if(!WindowTargets.Valid(win)||IsIconic(win.Handle))return false;
        if(WindowTargets.IsFocused(win))return true;
        SetForegroundWindow(win.Handle);
        for(int i=0;i<6&&!WindowTargets.IsFocused(win);i++)Thread.Sleep(25);
        return WindowTargets.IsFocused(win);
    }
    internal static StepResult ActivateApp(Command c,Func<string,TargetWindow?> resolve,Func<TargetWindow,bool> bringForward,Func<Command,StepResult> launch){
        var label=WindowTargets.Key(c.Value) switch{"chrome"=>"Chrome","edge"=>"Edge",_=>"浏览器"};
        TargetWindow? window;
        try{window=resolve(c.Value);}
        catch(InvalidOperationException ex){return StepResult.Fail(ex.Message);}
        if(window==null)return c.Kind==Op.Launch?launch(c):StepResult.Fail(label+" 没有打开的窗口");
        if(!bringForward(window))return StepResult.Fail(label+" 已打开，请点任务栏切换");
        return "已切换到 "+label;
    }
    static string? Focus(string what) {
        if(Music.IsPlayer(what)){
            var window=Music.Window(what);
            if(window==IntPtr.Zero)return null;
            if(IsIconic(window))ShowWindowAsync(window,9);
            return GetForegroundWindow()==window||SetForegroundWindow(window)?"已切换到 "+Music.Name(what):null;
        }
        if(what=="chatgpt"){
            var h=ChatWindow();
            if(h==IntPtr.Zero)return null;
            if(IsIconic(h))ShowWindowAsync(h,9);
            if(GetForegroundWindow()==h||SetForegroundWindow(h))return "已切换到 ChatGPT";
            // Ask the registered app to activate itself when Windows declined focus.
            return null;
        }
        // A tab, document or search result can contain the app name in its title.
        if(WindowTargets.Known(what)&&WindowTargets.Key(what)!="浏览器"){
            try{
                var win=WindowTargets.Resolve(what);
                if(!WindowTargets.Valid(win))return null;
                if(IsIconic(win.Handle))ShowWindowAsync(win.Handle,9);
                return GetForegroundWindow()==win.Handle||SetForegroundWindow(win.Handle)?"已切换到 "+what:null;
            }catch(InvalidOperationException){return null;}
        }
        if(what.Length<2)return null;
        IntPtr chosen=IntPtr.Zero;int best=0;
        EnumWindows((h,_)=>{
            if(!IsWindowVisible(h))return true;
            GetWindowThreadProcessId(h,out var pid);if(pid==Environment.ProcessId)return true;
            var b=new StringBuilder(512);GetWindowText(h,b,b.Capacity);
            var title=Sys.Clean(b.ToString());
            int score=title==what?3:title.EndsWith("-"+what)||title.EndsWith("—"+what)?2:title.Contains(what)?1:0;
            if(score>best){chosen=h;best=score;}
            return true;
        },IntPtr.Zero);
        if(best==0)return null;
        if(IsIconic(chosen))ShowWindowAsync(chosen,9);
        bool shown=SetForegroundWindow(chosen);return shown?"已切换到 "+what:"已定位窗口，请点任务栏切换";
    }
}
