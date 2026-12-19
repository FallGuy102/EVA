namespace Luma;

static class Routine {
    internal const string AskWindow="想截哪个软件？请说窗口名，比如微信。";
    internal static bool NeedTarget(string key)=>Regex.IsMatch(key,@"^(?:给|对|把|截取|截屏|截图|截|帮我截取|帮我截一下|为)(?:一下)?(?:一个|某个?|指定|任意|其中一个|某一个)(?:软件|应用程序|应用|程序|窗口)(?:的)?(?:界面|窗口|画面)?(?:截个图|截图|截个屏|截屏)?$");
    // All destinations, accelerator keys and allowed verbs are defined locally.
    internal static readonly Dictionary<string,string> Places=new(){
        ["下载"]="shell:Downloads",["文档"]="shell:Personal",["图片"]="shell:My Pictures",["视频"]="shell:My Video",
        ["音乐"]="shell:My Music",["桌面"]="shell:Desktop",["此电脑"]="shell:MyComputerFolder",["回收站"]="shell:RecycleBinFolder",
        ["设置"]="ms-settings:",["蓝牙"]="ms-settings:bluetooth",["无线网络"]="ms-settings:network-wifi",
        ["网络"]="ms-settings:network-status",["声音"]="ms-settings:sound",["显示"]="ms-settings:display",
        ["音量合成器"]="ms-settings:apps-volume",["麦克风权限"]="ms-settings:privacy-microphone",["相机权限"]="ms-settings:privacy-webcam",
        ["存储"]="ms-settings:storagesense",["电源"]="ms-settings:powersleep",["个性化"]="ms-settings:personalization",
        ["壁纸"]="ms-settings:personalization-background",["任务栏"]="ms-settings:taskbar",["通知"]="ms-settings:notifications",
        ["剪贴板"]="ms-settings:clipboard",["应用管理"]="ms-settings:appsfeatures",["开机启动"]="ms-settings:startupapps",
        ["系统更新"]="ms-settings:windowsupdate",["日期和时间"]="ms-settings:dateandtime",["语言"]="ms-settings:regionlanguage",
        ["系统信息"]="ms-settings:about",["默认应用"]="ms-settings:defaultapps",["夜间模式"]="ms-settings:nightlight",
        ["任务管理器"]="Taskmgr.exe",["控制面板"]="control.exe",["计算器"]="calc.exe",["记事本"]="notepad.exe"
    };
    static readonly Dictionary<string,string> PlaceNames=new(){
        ["下载目录"]="下载",["下载文件夹"]="下载",["下载文件"]="下载",["downloads"]="下载",["我的电脑"]="此电脑",
        ["电脑设置"]="设置",["windows设置"]="设置",["系统设置"]="设置",["系统偏好设置"]="设置",["电脑属性"]="系统信息",
        ["网络和internet"]="网络",["互联网"]="网络",["wifi"]="无线网络",["wi-fi"]="无线网络",["无线网"]="无线网络",
        ["蓝牙和设备"]="蓝牙",["音频"]="声音",["声卡"]="声音",["系统声音"]="声音",["音量"]="声音",["扬声器"]="声音",
        ["音量混合器"]="音量合成器",["混音器"]="音量合成器",["屏幕"]="显示",["显示器"]="显示",["屏幕分辨率"]="显示",
        ["分辨率"]="显示",["亮度"]="显示",["麦克风"]="麦克风权限",["摄像头"]="相机权限",["相机"]="相机权限",
        ["磁盘空间"]="存储",["存储空间"]="存储",["电池"]="电源",["电源和睡眠"]="电源",["桌面背景"]="壁纸",
        ["windows更新"]="系统更新",["更新"]="系统更新",["时间"]="日期和时间",["启动项"]="开机启动",
        ["开机启动项"]="开机启动",["已安装的应用"]="应用管理",["应用和功能"]="应用管理",["关于本机"]="系统信息",
        ["设备信息"]="系统信息",["照片文件夹"]="图片",["桌面文件夹"]="桌面",["音乐文件夹"]="音乐"
    };
    internal static bool MentionsPlace(string text,string place)=>Places.ContainsKey(place)&&
        (text.Contains(place)||PlaceNames.Any(x=>x.Value==place&&text.Contains(x.Key)));
    internal static readonly Dictionary<string,(int[] Keys,bool Web)> Shortcuts=new(){
        ["新建标签页"]=([17,84],true),["恢复标签页"]=([17,16,84],true),["下个标签页"]=([17,9],true),
        ["上个标签页"]=([17,16,9],true),["地址栏"]=([17,76],true),["浏览历史"]=([17,72],true),["浏览器下载"]=([17,74],true),
        ["网页后退"]=([18,37],true),["网页前进"]=([18,39],true),["刷新网页"]=([116],true),["网页全屏"]=([122],true),
        ["放大网页"]=([17,187],true),["缩小网页"]=([17,189],true),["重置缩放"]=([17,48],true),
        ["向下翻页"]=([34],false),["向上翻页"]=([33],false),["回到顶部"]=([17,36],false),["移到底部"]=([17,35],false),
        ["查找"]=([17,70],false),["全选"]=([17,65],false),["复制"]=([17,67],false),["粘贴"]=([17,86],false),
        ["撤销"]=([17,90],false),["重做"]=([17,89],false),["保存"]=([17,83],false),
        ["显示桌面"]=([91,68],false),["任务视图"]=([91,9],false),["剪贴板历史"]=([91,86],false),
        ["区域截图"]=([91,16,83],false),["表情面板"]=([91,190],false),["通知中心"]=([91,78],false),
        ["快速设置"]=([91,65],false)
    };
    static readonly Dictionary<string,string> Keys=new(){
        ["新建一个标签页"]="新建标签页",["打开新标签页"]="新建标签页",["开一个新标签"]="新建标签页",["开个新标签页"]="新建标签页",
        ["恢复刚才关闭的标签页"]="恢复标签页",["重新打开关闭的标签页"]="恢复标签页",["恢复上一个标签页"]="恢复标签页",["恢复刚才的网页"]="恢复标签页",
        ["下一个标签页"]="下个标签页",["上一个标签页"]="上个标签页",["下一个标签"]="下个标签页",["上一个标签"]="上个标签页",
        ["去地址栏"]="地址栏",["打开地址栏"]="地址栏",["选中地址栏"]="地址栏",["打开浏览历史"]="浏览历史",["打开历史记录"]="浏览历史",
        ["打开浏览记录"]="浏览历史",["打开下载记录"]="浏览器下载",["打开下载列表"]="浏览器下载",
        ["后退"]="网页后退",["返回上一页"]="网页后退",["回到上一页"]="网页后退",["前进"]="网页前进",["前进一页"]="网页前进",
        ["刷新"]="刷新网页",["刷新页面"]="刷新网页",["刷新当前页面"]="刷新网页",["刷新一下网页"]="刷新网页",["重新加载网页"]="刷新网页",
        ["全屏显示网页"]="网页全屏",["浏览器全屏"]="网页全屏",["放大页面"]="放大网页",["缩小页面"]="缩小网页",["网页恢复原始大小"]="重置缩放",
        ["往下翻"]="向下翻页",["下一页"]="向下翻页",["向下滚动"]="向下翻页",["往下滚动"]="向下翻页",["往下翻一页"]="向下翻页",
        ["往上翻"]="向上翻页",["上一页"]="向上翻页",["往上翻一页"]="向上翻页",["向上滚动"]="向上翻页",
        ["滚到顶部"]="回到顶部",["回到最上面"]="回到顶部",["滚到底部"]="移到底部",["回到底部"]="移到底部",
        ["页面查找"]="查找",["页内查找"]="查找",["打开查找"]="查找",["全部选中"]="全选",["全选文字"]="全选",
        ["复制选中内容"]="复制",["复制选中的文字"]="复制",["复制一下"]="复制",["粘贴剪贴板内容"]="粘贴",
        ["撤销上一步"]="撤销",["撤回上一步"]="撤销",["恢复上一步"]="重做",["保存文件"]="保存",["保存文档"]="保存",
        ["返回桌面"]="显示桌面",["回到桌面"]="显示桌面",["切到桌面"]="显示桌面",["打开任务视图"]="任务视图",
        ["打开剪贴板"]="剪贴板历史",["打开剪贴板历史记录"]="剪贴板历史",["剪贴板历史记录"]="剪贴板历史",
        ["截取区域"]="区域截图",["区域截屏"]="区域截图",["局部截图"]="区域截图",["框选截图"]="区域截图",["截取部分屏幕"]="区域截图",
        ["截取屏幕的一部分"]="区域截图",["打开表情面板"]="表情面板",["打开通知中心"]="通知中心",["打开快速设置"]="快速设置"
    };
    const string CaptureVerb=@"(?:截取|截屏|截图|截下|截|抓取|捕获|拍下)(?:一下|一张|一个|一幅|个|张|次|下)?";
    const string Objects=@"(?:的)?(?:当前)?(?:应用程序|软件|应用)?(?:主窗口|窗口|界面|页面|画面|屏幕)?(?:的)?(?:屏幕截图|窗口截图|截图|截屏|图片|照片|图|屏|下来)?";
    const string Placement=@"(?:最小化|最大化|还原|恢复大小|恢复原状|恢复原大小|放到左边|放到右边|移到左边|移到右边|靠左|靠右|左对齐|右对齐|左半屏|右半屏|左分屏|右分屏|左侧分屏|右侧分屏|居中)";
    static Command PlaceWindow(string target,string verb){
        var layout=verb switch{
            "最大化"=>Layout.Maximize,"最小化"=>Layout.Minimize,"居中"=>Layout.Center,
            _ when verb.Contains('左')=>Layout.Left,_ when verb.Contains('右')=>Layout.Right,_=>Layout.Restore
        };
        return new(Op.Arrange,WindowTargets.Key(target),(int)layout);
    }
    static Command? Capture(string s){
        if(NeedTarget(s))return new(Op.Clarify,AskWindow);
        s=Regex.Replace(s,@"(?:并且|然后|并|再)?(?:自动)?(?:复制|拷贝)?到(?:系统)?剪贴板$","");
        int file=0;
        var save=Regex.Match(s,@"(?:并且|然后|并|再)?(?:自动)?(?:保存|存放|存)(?:至|到|在)?(?:我的)?(桌面|图片(?:文件夹)?|相册)$");
        if(save.Success){file=save.Groups[1].Value=="桌面"?1:2;s=s[..save.Index];}
        if(Regex.IsMatch(s,@"(?:发给|发送|上传|分享|删除|不要|取消|并且|然后|顺便|并把|另存为|保存到|只截取一部分)"))return null;
        if(!Regex.IsMatch(s,@"截|抓取|捕获|拍下"))return null;
        s=Regex.Replace(s,@"(?:给我|帮我|来)一?张(?:屏幕)?截图$","截图");
        s=Regex.Replace(s,@"(?:这个|那个)窗口","窗口");
        s=Regex.Replace(s,@"(?:吗|嘛|好吗|好么)$","");
        if(Regex.IsMatch(s,@"^(?:抓取|截取|截|截图|截屏)(?:一下|一张|一个|个|张)?(?:全屏|主屏幕|电脑屏幕|整个屏幕|桌面|屏幕|当前屏幕|全屏幕)?(?:截图|截屏|图|屏)?$")&&s!="截")return new(Op.Screenshot,"",file);
        if(Regex.IsMatch(s,@"(?:代码|功能|按钮|教程|问题|方法|报错|失败|不能|为什么|怎么|图片识别|分析|修改|做一个|设计|项目里|添加)"))return null;
        string? target=null;
        var m=Regex.Match(s,@"^(?:只|给我|帮忙|帮我|来)?"+CaptureVerb+@"(?:一张|一个|一下)?(?<target>.+?)"+Objects+"$");
        if(m.Success)target=m.Groups["target"].Value;
        var end=Regex.Match(s,@"^(?:给|对|为|将|把)?(?<target>.+?)(?:的|给我|帮我|给|来|做|进行|弄个|拍个)?"+CaptureVerb+@"(?:屏幕|屏|图|来|下来|保存|一下)?$");
        if(target==null&&end.Success)target=end.Groups["target"].Value;
        if(target==null)return null;
        if(Regex.IsMatch(target,@"^(?:要|想要|需要|我想要|我想|能不能|请问|想看|我需要|教我|如何|这张|给我看|可以|你能|有没有|我在|刚才的截图|(?:再)?帮我找)"))return null;
        target=Regex.Replace(target,@"^(?:给|为|把|将|对)(?=.+)","");
        if(Regex.IsMatch(target,@"^(?:一个|某个?|指定|任意|那个)(?:软件|应用|程序|窗口)?$"))
            return new(Op.Ignore,"请说出窗口名，例如“截取微信窗口”");
        if(Regex.IsMatch(target,@"^(?:全屏|整个屏幕|主屏幕|当前屏幕|桌面|电脑屏幕|屏幕)$"))return new(Op.Screenshot,"",file);
        string name=WindowTargets.Key(target);
        if(Regex.IsMatch(target,@"^(?:窗口|当前|当前的|活动|前台|这个|正在使用的|正在使用|当前活动|正在用的|当前这个|刚才|当前应用|当前软件|应用|软件|当前打开的|这个程序)$"))name="";
        if(Regex.IsMatch(name,@"(?:然后|接着|再打开|并|发给|打开|搜索|截|保存|复制|不要|启动|修改|地址|网页上|下来|://)"))return null;
        return new(Op.WindowShot,name,file);
    }

    internal static Command? Parse(string text){
        string s=Regex.Replace(text,@"^(?:帮忙|帮我|给我|请你|麻烦你|请|只要|能帮我|能否帮我)+","");
        s=Regex.Replace(s,@"(?:一下吧|一下|谢谢|可以吗|好不好|好吗|行吗|行不行|吧|呗)$","");
        if(s.Length==0||Regex.IsMatch(s,@"^(?:别|不|取消|如果|假如|让codex|为什么|怎么|搜索|搜一下|查一下|分析|写|修改|设计)"))return null;
        string hotkey=Keys.GetValueOrDefault(s,s);
        if(Shortcuts.ContainsKey(hotkey))return new(Op.Shortcut,hotkey);
        var browser=Regex.Match(s,@"^(?:在|让|用)?(浏览器|chrome|谷歌浏览器|edge|微软浏览器|火狐)(?:上|里|中)?(?:帮我|给我)?(.+)$");
        if(browser.Success){
            hotkey=Keys.GetValueOrDefault(browser.Groups[2].Value,browser.Groups[2].Value);
            if(Shortcuts.TryGetValue(hotkey,out var key)&&key.Web)
                return new(Op.Shortcut,hotkey,browser.Groups[1].Value switch{"chrome" or "谷歌浏览器"=>1,"edge" or "微软浏览器"=>2,"火狐"=>3,_=>0});
        }
        if(Capture(s) is Command capture)return capture;
        if(Regex.IsMatch(s,@"然后|再帮我|接着|并且|同时|顺便|不要|帮我分析|截图功能"))return null;
        if(Regex.IsMatch(s,@"^(?:在|让|用)?浏览器(?:里|上)?(?:切换到|切到|切换)?(?:上一?个|下一?个)标签页?$"))
            return new(Op.Shortcut,s.Contains('下')?"下个标签页":"上个标签页");
        if(Regex.IsMatch(s,@"^(?:切换到|切到|换到|跳到)(?:浏览器的?)?(?:下一?个|上一?个)标签页?$"))
            return new(Op.Shortcut,s.Contains('下')?"下个标签页":"上个标签页");
        var pos=Regex.Match(s,@"^(?:把|将|让)?(?<target>.{0,42}?)(?:给我|帮我|给|设置为|调整为|改成)?(?<verb>"+Placement+@")(?:显示|一下)?$");
        if(!pos.Success)pos=Regex.Match(s,@"^(?<verb>"+Placement+@")(?<target>.{1,42})$");
        if(pos.Success&&!Regex.IsMatch(s,@"游戏里|项目里|实现|写代码|功能|按钮|修复|问题|分析|如何|网页搜"))return PlaceWindow(pos.Groups["target"].Value,pos.Groups["verb"].Value);
        var dest=Regex.Match(s,@"^(?:打开|启动|进入|切到|去|调出|显示|查看|看一下|带我去|跳转到|我想看)(?:一下|我的|系统的|电脑的)?(.+)$");
        if(!dest.Success)return null;
        var arg=dest.Groups[1].Value;
        if(arg.StartsWith("蓝牙设备设置"))arg=arg.Replace("蓝牙设备设置","蓝牙设置");
        if(s=="打开我的电脑")arg="此电脑";
        if(arg is "声音" or "音量" or "音乐" or "照片" or "相机" or "麦克风" or "计算器" or "记事本")return null;
        var clean=Regex.Replace(arg,@"(?:的)?(?:文件夹|目录|的设置|设置页面|设置界面|设置|选项|面板)$","");
        string place=PlaceNames.GetValueOrDefault(arg,Places.ContainsKey(arg)?arg:PlaceNames.GetValueOrDefault(clean,clean));
        if(Places.ContainsKey(place))return new(Op.Place,place);
        return null;
    }
    internal static bool DesktopAction(Op op)=>op is Op.Arrange or Op.Place or Op.WindowShot or Op.Shortcut;
    internal static string Describe(Command c)=>c.Kind switch{
        Op.WindowShot=>"截取"+(c.Value==""?"当前":c.Value)+"窗口"+(c.N==1?"到桌面":c.N==2?"到图片":""),
        Op.Arrange=>(c.Value==""?"当前窗口":c.Value)+" · "+((Layout)c.N switch{
            Layout.Maximize=>"最大化",Layout.Minimize=>"最小化",Layout.Left=>"靠左",Layout.Right=>"靠右",Layout.Restore=>"还原",_=>"居中"}),
        Op.Place=>"打开"+c.Value,Op.Shortcut=>c.Value,_=>"截屏"
    };
    internal static StepResult Open(string key){
        if(!Places.TryGetValue(key,out var path))return StepResult.Fail("不支持这个位置");
        if(path.StartsWith("shell:")){
            var start=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){UseShellExecute=false};
            start.ArgumentList.Add(path);Process.Start(start)?.Dispose();
        }else if(path.StartsWith("ms-settings:"))Process.Start(new ProcessStartInfo(path){UseShellExecute=true})?.Dispose();
        else Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,path)){UseShellExecute=false})?.Dispose();
        return "已请求打开"+key;
    }
}
