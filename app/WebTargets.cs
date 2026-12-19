namespace Luma;

// Names are resolved here. Neither the teacher nor the intent model supplies a URL.
record Room(string Id,string Platform){
    public string Key=>Platform+":"+Id;
    public string Label=>Platform switch{"kick"=>"Kick","twitch"=>"Twitch",_=>"B站"};
    public string Name=>Label+"上的"+Id+"直播间";
    public string? Url=>Platform switch{
        "kick" when Regex.IsMatch(Id,@"^[a-z0-9][a-z0-9_-]{0,39}$")=>"https://kick.com/"+Id,
        "twitch" when Regex.IsMatch(Id,@"^[a-z0-9_]{1,25}$")=>"https://www.twitch.tv/"+Id,
        "b站" when Regex.IsMatch(Id,@"^[1-9][0-9]{0,11}$")=>"https://live.bilibili.com/"+Id,
        _=>null
    };
    public static Room? FromKey(string key){
        int i=key.IndexOf(':');
        if(i<=0)return null;
        var room=new Room(key[(i+1)..],key[..i]);
        return room.Url==null?null:room;
    }
}
record SiteMention(string Text,string Key,string Name);

static class WebTargets {
    const string Platform=@"(?:twitch|kick|b站|哔哩哔哩|bilibili)";
    const string Visit=@"(?:打开|进到|进入|进去|点击进入|点击|点一下|点进去|点进|点开|访问|跳到|跳转到|前往|转到|带我去看看|带我去看|带我去|带我到|去看看|去看|看一看|看一下|看看|去|看|进)";
    const string Channel=@"(?<id>@?[a-z0-9_][a-z0-9_-]{0,39}|[\u4e00-\u9fff]{1,16}?)";
    const string At=@"(?:在|上|去|用)?(?<platform>"+Platform+@")(?:上面的|上面|上的|上|里面的|里面|里的|里|的)?";
    const string End=@"(?:的)?(?:直播间|直播频道|直播|频道)";
    static readonly Regex RoomSyntax=new(@"^(?:"+At+@")?(?:主播)?"+Channel+@"(?:的|在)?(?:"+At+@")?"+End+@"$",RegexOptions.CultureInvariant);
    static readonly Regex VisitSyntax=new(@"^(?:(?:在|上|用|去)(?<where>"+Platform+@")(?:上|里|里面)?)?(?:用浏览器|在浏览器里)?(?:直接|帮忙|帮我|给我|想|要)*"+Visit+@"(?:一下|那个|这个|看看)?(?<name>.+?)$",RegexOptions.CultureInvariant);
    static readonly Regex Known=new(string.Join("|",Actions.Sites.Keys.OrderByDescending(x=>x.Length)
        .Select(x=>x.All(char.IsAscii)?@"(?<![a-z0-9_./])"+Regex.Escape(x)+@"(?![a-z0-9_./])":Regex.Escape(x))),RegexOptions.CultureInvariant);
    static string Canonical(string platform)=>platform is "bilibili" or "哔哩哔哩"?"b站":platform;
    static bool Unsafe(string s)=>Regex.IsMatch(s,@"怎么|如何|为什么|总结|分析|编写|开发|设计|调研|搜|转交|发给|复制|不要|不想|别|禁止|没让|如果|假如|然后|接着|并且|同时|顺便|或者|还是|以及|确认|安装|下载|删除|举报|取消|脚本|代码|项目|录屏|截图|截屏|[\\<>$;；]");
    const string BrowserName=@"(?<client>谷歌浏览器|谷歌|googlechrome|google|chrome浏览器|chrome|edge浏览器|微软浏览器|edge|浏览器)";
    const string VisitAhead=@"(?=(?:请|帮我|给我|直接|帮忙)*(?:(?:在|去|上)"+Platform+@"(?:里|上)?)?"+Visit+@")";
    static readonly Regex BrowserStart=new(@"^(?:请|帮我|给我|麻烦你)*(?:用|使用|从|通过|在)"+BrowserName+@"(?:里面|上|里|中)?"+VisitAhead,RegexOptions.CultureInvariant);
    // Interpret the browser as the means of visiting one destination, never as
    // an extra Google homepage. A search or an arbitrary on-screen click is distinct.
    static readonly Regex BrowserFirst=new(@"^(?:(?:打开|启动|开启|开一下|调出|切到|切换到)(?:一下|我的)?"+BrowserName+@"|(?:把)?"+BrowserName+@"(?:先)?(?:打开|启动|调出来))(?:接下来|紧接着|然后|接着|之后|随后|并且|并)?(?:再)?"+VisitAhead,RegexOptions.CultureInvariant);
    // "打开谷歌 X 的直播间" uses a single verb for both the browser and
    // the destination. Also accept an explicitly named browser after the object.
    // Infer a visit only for a complete site or channel slot, never a search,
    // a generic UI object, a raw URL, or a request with more actions.
    static readonly Regex CompactBrowser=new(
        @"^(?:打开|启动|开启|开一下)(?:一下|我的)?"+BrowserName+@"(?:里面|里)?(?:的)?(?<target>.+)$",RegexOptions.CultureInvariant);
    static readonly Regex TrailingBrowser=new(
        @"^(?:把|将|打开|点击|点开|进入|访问)?(?<target>.+?)(?:帮我|给我|请)?(?:用|使用|通过|在)"+BrowserName+@"(?:里面|里|上|中)?(?:打开|点开|访问|进入)$",RegexOptions.CultureInvariant);
    static string? BrowserObject(Match m){
        if(!m.Success)return null;
        string target=m.Groups["target"].Value;
        if(target.Length>120||Unsafe(target)||Regex.IsMatch(target,@"[.:/?#&%]|查找|百度一下|检索|关闭|刷新|选择|登录|允许|关注|取消|发送|打开|点击|启动|播放|暂停|搜索|调整|修改|请问|告诉我"))return null;
        string plain=Regex.Replace(target,@"(?:的)?(?:首页|网站|官网|网页)$","");
        if(plain!="浏览器"&&Actions.Sites.ContainsKey(plain))return "打开"+plain;
        string visit="打开"+target;
        if(RequestedRoom(visit) is not {} room)return null;
        // A missing part may be clarified. Do not absorb a product name as a Chinese nickname.
        return room.Platform!=""||Regex.IsMatch(room.Id,@"^[a-z0-9_-]+$")?visit:null;
    }
    public static string WithoutBrowser(string input,out WebBrowserChoice client){
        var m=BrowserStart.Match(input);
        if(!m.Success)m=BrowserFirst.Match(input);
        string? normalized=null;
        if(!m.Success&&input.Length<=240){
            m=CompactBrowser.Match(input);
            normalized=BrowserObject(m);
            if(normalized==null){
                m=TrailingBrowser.Match(input);
                normalized=BrowserObject(m);
            }
            if(normalized==null){client=WebBrowserChoice.Default;return input;}
        }
        client=BrowserChoice(m);
        return normalized??(m.Success?Actions.TrimRequest(input[m.Length..]):input);
    }
    static WebBrowserChoice BrowserChoice(Match m)=>m.Groups["client"].Value switch{
            "edge" or "微软浏览器" or "edge浏览器"=>WebBrowserChoice.Edge,
            "" or "浏览器"=>WebBrowserChoice.Default,
            _=>WebBrowserChoice.Chrome
        };
    public static Command? BrowserSite(string input,Func<string,string?>? preference=null){
        if(input.Length>240)return null;
        string s=Actions.TrimRequest(Sys.Clean(input)).TrimEnd('吧','啊','呀');
        string body=WithoutBrowser(s,out var browser);
        if(body==s||Unsafe(body))return null;
        if(VisitRoom(body,preference) is {} room)return room with{Browser=browser};
        var visit=VisitSyntax.Match(body);
        if(!visit.Success||visit.Groups["where"].Success)return null;
        string name=Regex.Replace(visit.Groups["name"].Value,@"(?:的)?(?:官网|首页|网站|网页)$","");
        return Actions.Sites.ContainsKey(name)?new(Op.Website,name){Browser=browser}:null;
    }
    // A lesson may use a different verb than the live parser. Separate the browser
    // and a single exact destination before validating the intervening navigation.
    static readonly Regex Instrument=new(@"^(?:用|使用|从|通过|在|拿|借助|让)"+BrowserName+@"(?:里面|里|上|中)?",RegexOptions.CultureInvariant);
    public static Command? LessonSite(string input,Func<string,string?>? preference=null){
        if(BrowserSite(input,preference) is {} direct)return direct;
        if(input.Length>200)return null;
        string s=Actions.TrimRequest(Sys.Clean(input)).TrimEnd('吧','啊','呀');
        var via=Instrument.Match(s);
        if(!via.Success||Unsafe(s))return null;
        string body=s[via.Length..];
        var site=Single(body);
        if(site==null||!body.EndsWith(site.Text,StringComparison.Ordinal))return null;
        var verb=body[..^site.Text.Length];
        // Reject unaccounted-for objects, compound actions and commentary.
        if(verb.Length>32||!Regex.IsMatch(verb,@"^(?:请|帮我|替我|给我|麻烦你|直接|赶紧|快点|现在|一下)*(?:打开|点开|访问|进|跳|转|去|看|逛|奔|带我|领我|前往|直奔|直达|直通|切到|冲到|跳转)(?:一趟|一下|进去|过去|过去看|到|去|看|看看|一眼|一下子|里|进|这个|那个)*$"))return null;
        return new Command(Op.Website,site.Key){Browser=BrowserChoice(via)};
    }
    public static SiteMention? LessonMention(string input)=>LessonSite(input) is {Kind:Op.Website} site
        ?Single(VisitCommand(site)):Single(input);
    public static string VisitCommand(Command site)=>WithBrowser("打开"+(Room.FromKey(site.Value)?.Name??site.Value),site.Browser);
    public static bool SameSite(Command a,Command b)=>a.Kind==Op.Website&&b.Kind==Op.Website&&a.Browser==b.Browser&&
        KnownUrl(a.Value) is {} url&&url==KnownUrl(b.Value);
    public static string WithBrowser(string command,WebBrowserChoice browser)=>browser switch{
        WebBrowserChoice.Chrome=>"用Chrome"+command,WebBrowserChoice.Edge=>"用Edge"+command,_=>command
    };
    public static ProcessStartInfo? LaunchRequest(WebBrowserChoice browser,string url){
        if(!Uri.TryCreate(url,UriKind.Absolute,out var address)||address.Scheme!="https"||!string.IsNullOrEmpty(address.UserInfo))return null;
        if(browser==WebBrowserChoice.Default)return new ProcessStartInfo(url){UseShellExecute=true};
        // Fixed executable paths and one data argument. Speech never chooses a path or flags.
        string relative=browser==WebBrowserChoice.Chrome?@"Google\Chrome\Application\chrome.exe":@"Microsoft\Edge\Application\msedge.exe";
        foreach(var folder in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}){
            string root=Environment.GetFolderPath(folder);
            if(!Path.IsPathFullyQualified(root))continue;
            string target=Path.Combine(root,relative);
            if(!File.Exists(target))continue;
            var psi=new ProcessStartInfo(target){UseShellExecute=false};
            psi.ArgumentList.Add(url);
            return psi;
        }
        return null;
    }
    public static string Describe(string key)=>Room.FromKey(key)?.Name??(key is "xqc直播间" or "xqc的直播间"?"Twitch 上的 xQc 直播间":key);
    public static string? KnownUrl(string key)=>Actions.Sites.GetValueOrDefault(key)??Room.FromKey(key)?.Url;
    public static bool IsQuestion(Command c)=>c.Kind==Op.Clarify&&(c.Value.StartsWith("直播间 · ")||c.Value.StartsWith("网址 · "));
    public static string? MissingSite(string clean){
        var m=Regex.Match(NormalizeVisit(clean),@"^(?:打开|进入|访问|去)(?:一下)?(?<name>[a-z0-9\u4e00-\u9fff_-]{1,30}?)(?:的)?(?:官网|网站|网页|首页)$");
        if(!m.Success||Unsafe(clean))return null;
        string name=m.Groups["name"].Value;
        return Actions.Sites.ContainsKey(name)||Regex.IsMatch(name,"这个|那个|哪个|他的|她的|我的|刚才|当前|直播|网站|官网|网页|浏览器|^(?:一个|个|的)$")?null:name;
    }
    // Local, explicit replies only. A model-generated string cannot create a bookmark.
    public static string? Address(string reply){
        var s=reply.Trim();
        if(s.Length>100||!Regex.IsMatch(s,@"^(?:https://)?(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,18}(?:/[a-z0-9_-]+)*/?$",RegexOptions.CultureInvariant))return null;
        return s.StartsWith("https://",StringComparison.Ordinal)?s[8..]:s;
    }
    public static Command[]? BookmarkPlan(string name,string address){
        if(name.Length==0||MissingSite("打开"+name+"官网")!=name||Address(address)!=address)return null;
        return [new(Op.Website,address)];
    }
    static Command Ask(string name,string question)=>new(Op.Clarify,"直播间 · "+name+" "+question);
    public static string NormalizeVisit(string text){
        var s=Regex.Replace(text,@"^(?:(?:用|通过|在)浏览器(?:里|上)?)(?=打开|点开|点进|进入|访问)","");
        var clicked=Regex.Match(s,@"^(?:点击进入|点击|点一下)(?:一下)?(?<name>.+?)(?:的)?(?:首页|网站|官网|网页)?$");
        if(clicked.Success&&Actions.Sites.ContainsKey(clicked.Groups["name"].Value))
            return "打开"+clicked.Groups["name"].Value;
        s=Regex.Replace(s,@"^(?:点进去|点进|点开|前往|跳转到|跳到|带我去|带我到)(?:一下)?(?=.+)","打开");
        return Regex.Replace(s,@"^(?:把|将)(.+?)(?:给我|帮我)?(?:点开|点进去)$","打开$1");
    }
    public static Room? RequestedRoom(string clean){
        if(clean.Length>120||Unsafe(clean))return null;
        var m=VisitSyntax.Match(clean);
        if(!m.Success)return null;
        string name=m.Groups["name"].Value;
        var unspecified=Regex.Match(name,@"^(?:"+At+@")?"+End+"$");
        if(unspecified.Success){
            string active=Canonical(unspecified.Groups["platform"].Value);
            return new("",active==""?Canonical(m.Groups["where"].Value):active);
        }
        var r=RoomSyntax.Match(name);
        string where=Canonical(m.Groups["where"].Value);
        if(!r.Success){
            // Preserve a clear host when the platform was not identified.
            var missing=Regex.Match(name,@"^(?<handle>[a-z0-9_][a-z0-9_-]{0,39})的[a-z]{2,18}(?:的)?(?:直播间|直播频道)$");
            if(missing.Success&&where=="")return new(missing.Groups["handle"].Value,"?");
            if(where!=""&&Regex.IsMatch(name,@"^@?[a-z0-9_-]{1,40}$"))return new(name.TrimStart('@'),where);
            return null;
        }
        var sites=r.Groups["platform"].Captures.Select(c=>Canonical(c.Value)).Append(where).Where(x=>x!="").Distinct().ToList();
        string id=r.Groups["id"].Value.TrimStart('@');
        if(sites.Count>1||Regex.IsMatch(id,@"^(?:kick|twitch|b站|哔哩哔哩|bilibili|什么|哪个|他的|她的|他|她|这个|那个|当前|刚才|我的|的)$|[和或及跟与]|打开|点进|访问|进入|帮我|调低|暂停|播放"))return null;
        return new(id,sites.FirstOrDefault()??"");
    }
    public static Command? VisitRoom(string s,Func<string,string?>? preference){
        if(!s.Contains("直播")&&!s.Contains("频道")&&!Regex.IsMatch(s,Platform))return null;
        var r=RequestedRoom(s);
        if(r==null)return null;
        if(r.Platform=="?")return Ask(r.Id,"平台没听清，想用 Kick、Twitch 还是搜索？");
        if(r.Id=="")return Ask(r.Platform,"想看谁？说平台和账号，或 B 站房间号。");
        if(r.Platform==""){
            string? saved=preference?.Invoke(r.Id);
            if(saved!=null&&Room.FromKey(saved) is { } known)return new(Op.Website,known.Key);
            if(r.Id=="xqc")return new(Op.Website,"xqc的直播间");
            if(Regex.IsMatch(r.Id,@"^[a-z0-9_-]+$"))
                return Ask(r.Id,"在哪看？说 Kick、Twitch、B站或“搜索”。");
            return Ask(r.Id,"需要平台和账号或房间号。也可以说“搜索”。");
        }
        return r.Url==null?Ask(r.Id,"需要有效的账号或房间号，也可以说“搜索”。"):new(Op.Website,r.Key);
    }
    public static string? Reply(string previous,string answer,out string remember){
        remember="";
        var body=WithoutBrowser(Actions.TrimRequest(Sys.Clean(previous)).TrimEnd('吧','啊','呀'),out var browser);
        var r=RequestedRoom(body);
        if(r==null)return null;
        string s=Regex.Replace(Sys.Clean(answer).TrimEnd('吧','啊','呀'),@"^(?:呃|嗯|啊|那个|不是|不对|我说的是|我是说|我说的|我要的是|应该是|换成|改成)+","");
        if(r.Id!=""&&s is ("搜" or "搜一下" or "搜索" or "帮我搜一下"))return "搜索"+r.Id+"直播间";
        var m=Regex.Match(s,@"^(?:在|用|去|选|上)?(?<platform>"+Platform+@")?(?:上|的|账号|房间号|是)*(?<handle>@?[a-z0-9_-]{1,40})?(?:的)?(?:直播间)?$");
        if(!m.Success)return null;
        string platform=Canonical(m.Groups["platform"].Value);
        if(platform==""&&r.Platform is not ("" or "?")&&m.Groups["handle"].Success)platform=r.Platform;
        if(platform==""&&r.Id==""&&m.Groups["handle"].Success)return WithBrowser("打开"+m.Groups["handle"].Value+"的直播间",browser);
        if(platform=="")return null;
        string id=m.Groups["handle"].Success?m.Groups["handle"].Value.TrimStart('@'):r.Id;
        var selected=new Room(id,platform);
        if(selected.Url==null)return WithBrowser("打开"+selected.Name,browser);
        if(!Actions.KeepLocal(previous))remember=r.Id==""?id:r.Id;
        return WithBrowser("打开"+selected.Name,browser);
    }
    // A site slot binds one exact, recognized destination. Ambiguous mentions
    // and unmapped rooms never inherit the destination from the previous turn.
    public static SiteMention? Single(string input){
        string s=WithoutBrowser(Actions.TrimRequest(Sys.Clean(input)),out _);
        if(s.Length>220||Unsafe(s))return null;
        if(s.Contains("直播")||s.Contains("频道")){
            var match=Regex.Match(s,@"(?:(?:在|上|用)?"+Platform+@"(?:上的|里的|上|的|里)?)?@?[a-z0-9_-]{1,40}?(?:(?:在|的)?"+Platform+@"(?:上|的)?)?"+End);
            if(!match.Success||Regex.Matches(s,@"直播|频道").Count>1&&!s.Contains("直播频道"))return null;
            var mention=match.Value;
            var rest=s.Remove(match.Index,match.Length);
            if(Known.IsMatch(rest)||Regex.IsMatch(rest,@"[a-z0-9]"))return null;
            if(VisitRoom("打开"+mention,null) is not {Kind:Op.Website} site)return null;
            return new(mention,site.Value,Room.FromKey(site.Value)?.Name??site.Value);
        }
        var hits=Known.Matches(s);
        if(hits.Count!=1)return null;
        string key=hits[0].Value;
        return new(key,key,key);
    }
    public static string[] SiteHints(string request){
        if(LessonSite(request) is {Kind:Op.Website} site)return [VisitCommand(site)];
        var unwrapped=Actions.TrimRequest(Sys.Clean(request));
        if(WithoutBrowser(unwrapped,out _)!=unwrapped||Instrument.IsMatch(unwrapped))return [];
        string s=Sys.Clean(request);
        var hit=Single(s);
        if(hit!=null)return ["打开"+hit.Name];
        if(VisitRoom(Actions.TrimRequest(s),null) is {Kind:Op.Website} matched&&Room.FromKey(matched.Value) is {} room)
            return ["打开"+room.Name];
        if(s.Contains("直播")||s.Contains("频道"))return [];
        return Known.Matches(s).Select(m=>"打开"+m.Value).Distinct().Take(5).ToArray();
    }
}
