namespace Luma;
sealed partial class Actions {
    internal static bool ExplicitTask(string text)=>Regex.IsMatch(KeyOf(text),External,RegexOptions.IgnoreCase);
    internal static bool KeepLocal(string text)=>Regex.IsMatch(text.Trim(),LocalPrefix,RegexOptions.IgnoreCase)||
        Regex.IsMatch(Sys.Clean(text),@"密码|验证码|密钥|私钥|口令|银行卡|身份证|令牌|授权码|token|apikey|sk-[a-z0-9]|不要联网|不要发|别发给|不许转|别转交|不要转交|不准发|不要交给|本地处理|只在本机|仅本地");
    internal static bool NeedTeacher(Command c)=>c.Kind switch{
        Op.Codex=>true,
        Op.Clarify=>!WebTargets.IsQuestion(c)&&c.Value!=Routine.AskWindow&&c.Value!=Forecast.AskCity&&!c.Value.StartsWith("想让 Codex 做什么"),
        Op.Ignore=>c.Value.StartsWith("没找到")||c.Value.StartsWith("没听懂")||c.Value.StartsWith("没认出")||c.Value.StartsWith("请把电脑操作")||c.Value.StartsWith("暂时不能点歌"),
        _=>false
    };
    // Compile the lesson with the deterministic local parser, never the model.
    // Unknowns, arbitrary domains, system commands and edits fail closed.
    public Command[]? LessonPlan(string request,string canonical){
        if(canonical.Length is 0 or >TeachingContract.MaxText||KeepLocal(request)||ExplicitTask(request)||
           Has(Sys.Clean(request),@"^(取消(?!静音)|先别|算了|假如|如果|不要|别|暂时不|不用|停下)|不要执行|不要打开|不要播放")||
           Regex.IsMatch(canonical,@"[\\/:;；|<>&$\x00-\x1f]|https?|powershell|cmd\.exe|脚本|执行命令|交给|发给|上传|删除|卸载|关机|重启|终端",RegexOptions.IgnoreCase))return null;
        if(WebTargets.LessonSite(request,RoomPreference) is {Kind:Op.Website} target){
            // Validate both the original and the suggested browser + site. Never
            // discard an additional action, change browser or substitute a URL.
            var suggested=WebTargets.BrowserSite(canonical,RoomPreference)??Local(canonical);
            return WebTargets.SameSite(target,suggested)?[target]:null;
        }
        var parts=canonical.Split("然后",StringSplitOptions.TrimEntries);
        if(parts.Length>TeachingContract.MaxSteps||parts.Any(x=>x.Length==0))return null;
        var plan=new List<Command>();
        foreach(var part in parts){
            Command c=Local(part);
            if(!TeachingContract.Forms.ContainsKey(c.Kind))return null;
            bool ok=c.Kind switch{
                Op.Time or Op.Level or Op.Mute or Op.Sound or Op.Play or Op.Pause or Op.Previous or Op.Next=>true,
                Op.Add=>Math.Abs((long)c.N)<=TeachingContract.MaxChange,
                Op.Set=>c.N is >=0 and <=TeachingContract.MaxLevel,
                Op.Launch=>Apps.ContainsKey(c.Value)||Music.IsPlayer(c.Value)||c.Value is "微信" or "计算器" or "记事本" or "文件资源管理器" or "chatgpt" or "steam",
                Op.Switch=>WindowTargets.Known(c.Value)||Apps.ContainsKey(c.Value),
                Op.Website=>WebTargets.KnownUrl(c.Value)!=null&&
                    WebTargets.WithoutBrowser(Actions.TrimRequest(Sys.Clean(request)),out var browser).Length>0&&browser==c.Browser&&WebTargets.SiteHints(request)
                    .Any(h=>Local(h) is {Kind:Op.Website} matched&&WebTargets.KnownUrl(matched.Value)==WebTargets.KnownUrl(c.Value)),
                Op.WebSearch=>c.Value.Length>0&&Sys.Clean(request).Contains(Sys.Clean(c.Value)),
                Op.WindowShot or Op.Screenshot=>c.N==0,
                Op.Place or Op.Arrange=>true,
                Op.Shortcut=>TeachingContract.Shortcuts.Contains(c.Value),
                _=>false
            };
            if(!ok)return null;
            if(plan.Count>0&&plan[^1].Kind is Op.Launch or Op.Switch && c.Kind is Op.Screenshot or Op.WindowShot or Op.Arrange && c.Value==""){
                c=c with{Kind=c.Kind==Op.Arrange?Op.Arrange:Op.WindowShot,Value=WindowTargets.Key(plan[^1].Value)};
            }
            plan.Add(c);
        }
        return LessonBook.ConflictingArguments(request,plan)?null:plan.ToArray();
    }
}

record Lesson(string Request,string Canonical,Command[] Plan,Hints? Guidance=null,string RememberRoom="",string RememberSite="",NameFix? Correction=null,string Receipt="");
