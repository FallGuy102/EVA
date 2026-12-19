namespace Luma;

// User data enters fixed typed operations only. Nothing here evaluates a script,
// an arbitrary URL or a command supplied by a model.
enum SkillKind { Live, Window, Player, Volume, SearchBox, Locate }
sealed record SkillRequest(SkillKind Kind,string Target,string Action="check",string Argument="",int Threshold=0){
    internal const string Digits=@"[0-9零〇一二两三四五六七八九十百]{1,4}";
    static readonly string app=@"(?<app>[\p{L}\d._+-]{1,36}?)";
    static readonly Regex window=new(@"^(?:如果|要是)?"+app+@"(?:的)?(?:软件|应用)?(?:窗口)?(?:现在|已经|是否|是不是|有没有|还|正在)?(?<state>没打开|没有打开|没开|没在运行|没启动|打开了没有|开了没有|打开了没|开着|开了|打开了|在运行|运行中|运行|启动了|启动|打开|开没开|开着没|在不在|在不在运行)(?:着|了)?(?:吗|么|嘛|没|没有|呢|了没)?(?:(?:的话)?(?:那)?就(?:帮我|给我|把它|把窗口|让它|把它的窗口|将它|把这个窗口)*(?<then>打开它|打开|启动它|启动|切回来|切过去|切回去|切到前台|切回|最大化|最小化|居中|靠左|靠右|恢复)(?<else>否则就?(?:打开|启动)它?|没开就(?:打开|启动)它?)?)?$");
    static readonly Regex volume=new(@"^(?:如果|要是)?(?:现在|当前)?(?:系统|电脑)?(?:音量|声音)(?<op>超过|大于|高于|低于|小于)(?:百分之)?(?<from>"+Digits+@")[%％]?(?:的话)?(?:那)?就(?:帮我|给我)?(?:把音量|把声音)?(?:调到|降到|提高到|设为|改成|调成)(?:百分之)?(?<to>"+Digits+@")[%％]?$");
    static readonly Regex player=new(@"^(?:如果|要是)?(?<p>"+Music.PlayerPattern+@"|音乐|播放器)(?:里|里面)?(?:当前|现在|还)?(?:是不是|是否|有没有)?(?:正在|在)?(?:放歌|播放音乐|播歌|播放|放音乐)(?:中|了)?(?:吗|没|么|呢|没有)?(?<then>(?:的话)?就(?:帮我)?(?:暂停|暂停它|暂停音乐|停掉|停下|停一下))?$");
    static readonly Regex control=new(@"^(?:在|到|去|把|查找|找找|找一下|看看|定位)(?<app>[\p{L}\d._+-]{1,32}?)(?:的|里|里边|里面|中|上|窗口里|窗口中)(?:的)?(?:找找|找一下|查找|定位|找到|看看|有没有)?(?<label>[\p{L}0-9_+\-]{1,25}?)(?<role>按钮|选项卡|搜索框|输入框|复选框|开关)(?:在哪|在哪里|有没有|吗)?$");
    static readonly Regex search=new(@"^(?:在|去|到|帮我在|用)(?<app>微信|wechat|网易云音乐|网易云|qq音乐|spotify|qq|steam|文件资源管理器|资源管理器)(?:里|里面|中|上|的)?(?:搜索框(?:里|中)?)?(?:搜一下|搜索|搜搜|查找|输入|填入|搜)(?<query>.+)$",RegexOptions.IgnoreCase);
    static readonly Regex lead=new(@"^(?:请问|请你|帮我|替我|麻烦你|麻烦|请|给我|看看|看一下|查一下|查询|查查|检查一下|检查|告诉我|现在|当前)+");
    static readonly Regex blocked=new(@"不要|别再|先别|取消|不想|不用|别帮|不要再|假设|例如|举例|为什么|怎么实现|怎么做|确认发送|发给|转交|上传|删除|卸载|关机|命令行|脚本|转账|支付|密码|验证码|项目|写代码|开发|教学|[;；/\\<>$|&@{}]");
    internal static bool Named(string app)=>WindowTargets.Known(app)&&WindowTargets.Key(app)!=""&&app.Length<=36;
    internal static SkillRequest? Parse(string raw){
        if(raw.Length is <3 or >240||Actions.ExplicitTask(raw)||blocked.IsMatch(raw))return null;
        string original=PersonalModes.Clean(raw);
        string s=lead.Replace(Sys.Clean(original),"");
        if(s.Length<3||Regex.IsMatch(s,@"^(别|不|从来|你说|我说|刚才|昨天|以后|下次|创建|新建|设置|修改)"))return null;
        if(Live(s) is {} live)return live;
        if(s.Contains("音量")||s.Contains("声音")){
            var v=volume.Match(s);
            if(v.Success){
                int before=Actions.Number(v.Groups["from"].Value),after=Actions.Number(v.Groups["to"].Value);
                if(before is >=0 and <=100&&after is >=0 and <=100)
                    return new(SkillKind.Volume,"音量",v.Groups["op"].Value is "低于" or "小于"?"below":"above",after.ToString(),before);
            }
        }
        var p=player.Match(s);
        if(p.Success&&(p.Groups["then"].Success||Regex.IsMatch(Sys.Clean(raw),@"^(检查|查|看看|看一下|请问|告诉我)|吗|么|没|是不是|是否|正在播放中$"))){
            string who=p.Groups["p"].Value;
            return new(SkillKind.Player,who is "音乐" or "播放器"?"":Music.Key(who),p.Groups["then"].Success?"pause":"check");
        }
        var win=window.Match(s);
        if(win.Success&&Named(win.Groups["app"].Value)){
            string name=win.Groups["app"].Value,then=win.Groups["then"].Value;
            bool negative=win.Groups["state"].Value.StartsWith("没");
            if(then==""){
                if(negative||!Regex.IsMatch(Sys.Clean(raw),@"^(检查|查|看看|看一下|请问|告诉我)|吗|么|没|是不是|是否|在不在|开着$|开没开"))return null;
                return new(SkillKind.Window,name);
            }
            if(raw.Contains('？')||raw.Contains('?'))return null;
            bool launch=then.StartsWith("打开")||then.StartsWith("启动");
            if(negative)return launch&&!win.Groups["else"].Success?new(SkillKind.Window,name,"ensure"):null;
            bool focus=then.StartsWith("切");
            if(win.Groups["else"].Success)return focus?new(SkillKind.Window,name,"activate"):null;
            return launch?null:new(SkillKind.Window,name,focus?"focus":"layout",focus?"":then);
        }
        if(!Regex.IsMatch(s,@"按钮|选项卡|搜索框|输入框|复选框|开关|搜|查找|填入|输入"))return null;
        var ui=control.Match(s);
        if(ui.Success&&Named(ui.Groups["app"].Value)&&!Regex.IsMatch(s,@"点击|点开|按下|然后|并且|发送|执行|关闭|打开|启用|禁用"))
            return new(SkillKind.Locate,ui.Groups["app"].Value,ui.Groups["role"].Value,ui.Groups["label"].Value);
        // Keep spaces and case inside a search term. Do not treat prose as steps.
        var box=search.Match(Regex.Replace(raw.Trim().TrimEnd('。','！','!'),@"^(?:请你|请|帮我|麻烦你|给我|替我)+",""));
        if(!box.Success)return null;
        var query=box.Groups["query"].Value.Trim().Trim('“','”','"');
        if(query.Length is <1 or >60||!Regex.IsMatch(query,@"^[\p{L}\d ._+-]+$")||
           Regex.IsMatch(query,@"然后|再帮我|并且|接着|播放|打开|点击|发消息|搜索框|消息|回车|关闭|发送|确认|按下|顺便|下载|第[一二\d]+个"))return null;
        return new(SkillKind.SearchBox,WindowTargets.Key(box.Groups["app"].Value),"fill",query);
    }
    static readonly Regex platform=new(@"(?<![a-z0-9_])(?:kick|twitch)(?![a-z0-9_])");
    static readonly Regex status=new(@"开播了没有|开直播了吗|开播了没|开没开播|有没有开播|有没有直播|有没有在直播|是否开播|是否在直播|是不是在直播|正在直播吗|在直播吗|在播吗|开播了吗|开播没|直播了吗|直播了没|直播状态|有没有在播|有开播吗|开播的话|在播的话|直播的话|开播了|开播|在播|正在直播|在直播|直播没");
    static readonly Regex host=new(@"[a-z0-9_][a-z0-9_-]{0,39}");
    static readonly Regex rightGrammar=new(@"^(?:吗|呢|了|么|没|没有|如果|要是|有|就|开了|开播|在播|在直播|的话|那|优先|首选|先|用|去|看|帮我|给我|的|打开|进入|点进|切到|否则|不在|不开播|没开|不是|没播|再|换|换到|改用|不然|直播间|频道|kick|twitch|平台|上|那里|两个|都|查|一下|他|它|在|直播|有没有|有的话|看看)*$",RegexOptions.NonBacktracking);
    static readonly Regex frameGrammar=new(@"^(?:kick|twitch|在|的|主播|直播间|现在|今天|目前|如果|要是|还|正在|是否|已经|有|和|或|跟|上|那边|里|平台|查|看看|优先|先|去|看)*$",RegexOptions.NonBacktracking);
    static SkillRequest? Live(string s){
        var state=status.Match(s);
        if(!state.Success||Regex.IsMatch(s,@"搜索|网页|预告|几点|回放|通知|观看人数|时间|视频|总结|为什么|关注|取消|标题|昨天|明天|录制|聊天|订阅|每隔|定时|一直|提醒|查询记录"))return null;
        var left=s[..state.Index];
        var right=s[(state.Index+state.Length)..];
        if(!rightGrammar.IsMatch(right))return null;
        var handles=host.Matches(left).Where(m=>m.Value is not ("kick" or "twitch")).ToArray();
        if(handles.Length!=1)return null;
        string id=handles[0].Value;
        string frame=left.Remove(handles[0].Index,id.Length);
        if(!frameGrammar.IsMatch(frame))return null;
        var sites=platform.Matches(s).Select(m=>m.Value).Distinct().ToList();
        if(Regex.IsMatch(right,@"(?:没开|不在|未开|没播|不开播|没有)(?:了|播|的话|就|再|那|帮我)*(?:打开|点进|进入|切到)")&&sites.Count<2)return null;
        bool open=Regex.IsMatch(right,@"打开|点进|进入|切到|开直播间|换到|优先去|就去看");
        if(!open&&!Regex.IsMatch(state.Value,@"吗|没|是|状态")&&!s.EndsWith("没")&&!s.EndsWith("吗"))return null;
        if(sites.Count>1&&Regex.Match(right,@"(?:优先|首选)(?:打开|看|去|进入)?(?<site>kick|twitch)") is {Success:true} pref){
            string first=pref.Groups["site"].Value;sites.Remove(first);sites.Insert(0,first);
        }
        if(sites.Count==0)sites.AddRange(["kick","twitch"]);
        if(sites.Any(site=>new Room(id,site).Url==null))return null;
        return new(SkillKind.Live,id,open?"watch":"check",string.Join(",",sites));
    }
    internal string Title=>Kind switch{
        SkillKind.Live=>Target+" · "+Argument.Replace(","," → ")+" "+(Action=="watch"?"开播才打开":"仅查状态"),
        SkillKind.Window=>Target+" · "+(Action switch{"check"=>"检查窗口","ensure"=>"没开才打开","activate"=>"切回或打开","focus"=>"已开才切回",_=>"已开才"+Argument}),
        SkillKind.Player=>(Target==""?"当前播放器":Target)+" · "+(Action=="pause"?"播放中才暂停":"检查播放状态"),
        SkillKind.Volume=>$"音量{(Action=="above"?"高于":"低于")}{Threshold}% 才调到 {Argument}%",
        SkillKind.Locate=>Target+" · 定位"+Argument+Action,
        _=>Target+" · 填入搜索框「"+Argument+"」"
    };
    public static Command? Compile(string text)=>Parse(text) is {} skill?new(Op.Skill,text.Trim()):null;
}
