namespace Luma;

// Only interpret a word after identifying what it names. Never feed an alternate
// decode into a command parser as a replacement for the user's whole request.
record NameFix(string Slot,string Heard,string Intended) {
    public string Key=>Slot+"/"+Heard;
    public string Label=>(Slot=="host"?"主播":"平台")+" "+Heard+" → "+Intended;
}
record VoiceReading(string Text,NameFix? Suggestion=null,string Source="");
static class SpeechContext {
    static readonly Regex NotACommand=new(@"不要|别|禁止|没让|不用|不想|先不|取消|算了|假如|假设|要是|如果|真的|是不是|原话|原样|确认|按字面|字面意思|示例|搜索|搜一下|查找|检索|查一下|发给|转交|转给|交给|帮我写|分析|解释|翻译|总结|开发|脚本|代码|录制|截屏|截图|[.\\/:@?#&%<>\x22“”「」]",RegexOptions.CultureInvariant);
    static readonly Regex PlatformWord=new(@"(?<p>spea?k|kicks|kic|kik|kek|奇克|基克|踢克|twi[ch]{1,2}|twicth|推奇|推趣|图奇)(?=(?:上的?|里的?|的)[a-z0-9_]|(?:的)?直播间$|(?:的)?频道$)",RegexOptions.CultureInvariant);
    static readonly Regex CodexRole=new(@"^(?<intro>(?:请你|请|我想|能不能|麻烦你?|帮我|给我|你|现在|再|直接|去|把这个任务|把这个问题|把这件事|把这个需求)*(?:让|叫|请|用|转交给|交给|转给|发给|转到|打开|启动|切换到|切到|切回|回到|调出|唤起|点开|进入)(?:一下|刚才的|那个|我的)?[\s，,]*)(?<name>(?:科|寇|扣|口|考|可|酷|阔)(?:德|得|的|带|代|戴|迪|滴|地|帝|蒂|达|泰)(?:克|可|科|客)?(?:斯|思|丝|司|士|四|克丝|克斯|x)|code\s*(?:[dx]\s*)?(?:克斯|艾克斯|艾克思|埃克斯|ex|ks|cks|cs)|co(?:de|di|da|do|te|ta|du)(?:[ck]s|x)|codex[sx]?|codedex|codeess|code\s+x|co\s+dex|code\s*decks)(?![a-z0-9_])",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
    public static bool Literal(string s)=>Regex.IsMatch(s,@"[\\/:@#？?「」“”\x22]|不要|先别|别把|别让|不想|不需要|禁止|取消|假设|如果|假如|原样|按字面|我说的是|确认发送|确认转交|确认发给|确定发送|搜索|查找|搜一下|搜一搜|检索");
    public static string Agent(string text){
        var m=CodexRole.Match(text);
        if(!m.Success)return text;
        var subject=m.Groups["name"];
        string suffix=Sys.Clean(text[(subject.Index+subject.Length)..]);
        if(Regex.IsMatch(suffix,"直播|频道|编解码|解码器|编码器|格式|是什么|是什么意思|教程"))return text;
        if(!Regex.IsMatch(m.Groups["intro"].Value,"让|转给|转交给|转到|交给|发给|叫|用|请")&&
            !Regex.IsMatch(suffix,@"^(?:的)?(?:软件|程序|应用|桌面版|窗口|客户端|主窗口)?(?:一下|吧|啊|呀|然后.*)?$"))return text;
        return text[..subject.Index]+"Codex"+text[(subject.Index+subject.Length)..];
    }
    static string? Near(string id,IEnumerable<string> options){
        if(!Regex.IsMatch(id,@"^[a-z0-9_]{3,25}$"))return null;
        var hits=options.Where(n=>n.Length>=3&&n!=id&&Math.Abs(id.Length-n.Length)<=1&&
            (id.Length>4||id.Length==n.Length)&&(id.Length<=4||n[0]==id[0])&&Spoken.Distance(id,n)==1)
            .Distinct().Take(2).ToArray();
        return hits.Length==1?hits[0]:null;
    }
    static bool IsRoom(string key)=>key.EndsWith("直播间")||key.EndsWith("直播")||key.EndsWith("频道");
    static bool GetFrame(string text,out string s,out WebBrowserChoice browser){
        s="";browser=WebBrowserChoice.Default;
        if(text.Length>144||NotACommand.IsMatch(text)||Actions.KeepLocal(text)||Actions.ExplicitTask(text))return false;
        s=WebTargets.WithoutBrowser(Actions.TrimRequest(Sys.Clean(text)).TrimEnd('吧','啊','呀'),out browser);
        return IsRoom(s);
    }
    // A one-word answer belongs to a still-open room question only. A fresh
    // wake has already cleared the question before this method is called.
    public static VoiceReading Answer(string text,string previous,LessonBook memory){
        if(previous!=""&&GetFrame(previous,out var body,out _)&&
            WebTargets.RequestedRoom(body) is {} prior){
            string reply=Sys.Clean(text);
            if(prior.Id=="xqc"&&Regex.IsMatch(reply,@"^(?:呃|嗯|我说的是|我是说|在|用)*(?:speak|kicks|kik|kic)$"))
                return new("Kick");
            if(prior.Id==""&&WebTargets.Reply(previous,text,out _) is string full){
                var corrected=Resolve(full,memory);
                if(corrected.Text!=full)return corrected;
            }
        }
        return Resolve(text,memory);
    }
    public static VoiceReading Resolve(string text,LessonBook? memory=null){
        if(!GetFrame(text,out var body,out var browser))return new(text);
        var original=WebTargets.RequestedRoom(body);
        // Speech can omit 的 between a spoken account and a platform. Preserve
        // that word boundary before Clean merges both into a different handle.
        // A joined or previously known handle must keep its literal identity.
        if(original is {Platform:"",Id.Length:>0}&&memory?.KnownHost(original.Id)!=true&&
           memory?.RoomPreference(original.Id)==null){
            var split=Regex.Match(text,@"(?<=[a-z0-9_])\s+(?=(?:kick|twitch)\s*(?:的\s*)?(?:直播间|直播频道|直播|频道)\s*[吧呀啊]?$)",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if(split.Success){
                var expanded=text.Insert(split.Index,"的");
                if(GetFrame(expanded,out var parsed,out var same)&&same==browser&&
                   WebTargets.RequestedRoom(parsed) is {Platform:"kick" or "twitch",Url:not null} separate&&
                   separate.Id+separate.Platform==original.Id){
                    original=separate;body=parsed;text=expanded;
                }
            }
        }
        var room=original;
        string? platformHeard=null;
        if(room==null||room.Platform is "" or "?"){
            // A platform must occupy the platform slot and leave a separate, valid host.
            var matches=PlatformWord.Matches(body);
            if(matches.Count==1){
                var token=matches[0];
                var before=body[..token.Index];
                var after=body[(token.Index+token.Length)..];
                string intended=Regex.IsMatch(token.Value,"^tw|推|图")?"twitch":"kick";
                var other=WebTargets.RequestedRoom(before+intended+after);
                if(other!=null&&other.Id!=""&&other.Platform==intended&&other.Url!=null&&
                    (room==null||room.Id!=token.Value)&&
                    (before.EndsWith("的")||before.EndsWith("在")||after.StartsWith("上")||after.StartsWith("里"))){
                    platformHeard=token.Value;room=other;
                }
            }
        }
        if(room==null||room.Id==""||room.Platform is "b站" or "?")return new(text);
        string id=room.Id;
        NameFix? weak=null;
        bool known=memory?.RoomPreference(id)!=null||id=="xqc"||memory?.KnownHost(id)==true;
        if(!known){
            var saved=memory?.VoiceName("host",id);
            if(saved!=null)id=saved;
            else if(id=="sqc")id="xqc"; // User-reported confusion only in a live-channel request.
            else {
                string? guess=id=="codex"?"xqc":Near(id,(memory?.HostNames??[]).Append("xqc"));
                if(guess!=null){weak=new("host",id,guess);id=guess;}
            }
        }
        if(platformHeard!=null&&memory?.VoiceName("platform",platformHeard)!=room.Platform&&
            !(room.Platform=="kick"&&id=="xqc"&&platformHeard is "speak" or "kicks" or "kik" or "kic")){
            if(weak!=null)return new(text); // Never guess two uncertain names at once.
            weak=new("platform",platformHeard,room.Platform);
        }
        if(id==room.Id&&platformHeard==null)return new(text);
        var target=room with{Id=id};
        if(target.Platform!=""&&target.Url==null)return new(text);
        string label=target.Platform==""?id+"的直播间":target.Name;
        return new(WebTargets.WithBrowser("打开"+label,browser),weak,text);
    }
    // A second acoustic view can corroborate an uncertain creator. It may not
    // change the wake decision, browser, platform, verb, or anything else.
    public static bool RetryCandidate(string first,out string expected,Func<string,bool>? exactCreator=null){
        expected="";
        if(!DotWake.Wake(first,out var body))return false;
        var scan=Resolve(body);
        if(scan.Suggestion is not {Slot:"host"} fix||fix.Heard=="codex"||exactCreator?.Invoke(fix.Heard)==true)return false;
        string s=Sys.Clean(body);
        int start=s.IndexOf(fix.Heard,StringComparison.Ordinal);
        if(start<0||start!=s.LastIndexOf(fix.Heard,StringComparison.Ordinal))return false;
        expected=s[..start]+fix.Intended+s[(start+fix.Heard.Length)..];
        return true;
    }
    public static bool Agrees(string expected,string second)=>expected!=""&&DotWake.Wake(second,out var body)&&Sys.Clean(body)==expected;
}
