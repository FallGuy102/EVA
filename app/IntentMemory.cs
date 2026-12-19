using System.Security.Cryptography;

namespace Luma;

// A single entry represents an action sequence with typed parameters.
// No regular expression or executable instruction comes from the teacher.
record IntentRule(string Shape,string Template,string[] Examples,string Contrast,string[] Confirmed,bool General,SkillTemplate[]? Recipes=null);
record IntentData(IntentRule[] Rules,Dictionary<string,string> Terms,Dictionary<string,string>? Rooms=null,Dictionary<string,string>? Bookmarks=null,Dictionary<string,string>? VoiceNames=null,TeachingDraft[]? Drafts=null);
record FilledRule(IntentRule Rule,Lesson Lesson,string Pattern,int Overlap);
sealed partial class LessonBook(string path){
    static readonly byte[] Purpose=Encoding.UTF8.GetBytes("DOT-local-lessons-1");
    const string Target="〈应用〉",Level="〈数值〉",Site="〈网站〉",Query="〈搜索词〉";
    static readonly Regex Number=new(@"(?:百分之)?(?<n>[0-9]+|[零〇一二两三四五六七八九十百]+)(?:[%％])?",RegexOptions.CultureInvariant);
    internal static readonly Regex App=new(string.Join("|",WindowTargets.RegisteredNames
        .Concat(["wechat","weixin","notepad","网易云","网抑云","cloudmusic","谷歌浏览器","谷歌","微软浏览器","microsoftedge","googlechrome","文件资源管理器","visualstudiocode","虚幻引擎"])
        .Where(x=>x.Length>=2&&x!="设置").Distinct().OrderByDescending(x=>x.Length)
        .Select(x=>x.All(char.IsAscii)?@"(?<![a-z0-9])"+Regex.Escape(x)+@"(?![a-z0-9])":Regex.Escape(x))),
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static string Key(string input)=>input.Trim().TrimEnd('。','！','!').ToLowerInvariant();
    static string Fingerprint(string input,Command[] plan)=>Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(Key(input)+"\n"+JsonSerializer.Serialize(plan))));
    static bool Blocked(string input)=>input.Length is <2 or >200||Actions.KeepLocal(input)||Actions.ExplicitTask(input)||
        Regex.IsMatch(Sys.Clean(input),@"[〈〉/\\<>$;；]|codex|代码|项目|开发|游戏中|游戏里|修复|修改|如果|假如|假设|要是|不要|别|不用|取消(?!静音)|不想|不需要|算了|禁止|为什么|怎么|教程|举例|能否教|确认|发送|删除|卸载|关机|转交|解释|翻译|脚本");
    static string Simplify(string phrase){
        string s=Sys.Clean(phrase).TrimEnd('.');
        s=Regex.Replace(s,@"^(?:你好|请问|麻烦你|麻烦|能不能|可不可以|请你|帮忙|请|给我|帮我|替我|我想要|我想|能帮我|现在)+","");
        s=Regex.Replace(s,@"(?:好吗|可以吗|一下吧|一下子|一下|谢谢|吧|啊|啦|呀|哦)+$","");
        return Regex.Replace(s,@"(?:帮我|给我|稍微|稍稍|一下儿|一下|一点儿|一点点|一点|的)","").Replace("点儿","点");
    }
    static string AppKey(string word)=>WindowTargets.Key(word);
    static string[] Objects(string s)=>App.Matches(Sys.Clean(s)).Select(m=>AppKey(m.Value)).Distinct().ToArray();
    internal static int Amount(string s){
        var matches=Number.Matches(Sys.Clean(s).Replace("一下","").Replace("一点",""));
        return matches.Count==1?Actions.Number(matches[0].Groups["n"].Value):-1;
    }
    static string TrimQueryRequest(string phrase)=>Regex.Replace(phrase.Trim().TrimEnd('。','！','!'),@"^(?:(?:请你|请|麻烦你|麻烦|帮我|替我|给我|能不能|可不可以)[，,\s]*)+","");
    static string? QueryFrame(string phrase,string term){
        var s=TrimQueryRequest(phrase);
        int i=s.IndexOf(term,StringComparison.OrdinalIgnoreCase);
        if(i<0||i!=s.LastIndexOf(term,StringComparison.OrdinalIgnoreCase))return null;
        string frame=s[..i]+Query+s[(i+term.Length)..];
        if(!Regex.IsMatch(frame,"搜|查|找|检索|翻翻|看看")||frame.Length<Query.Length+2)return null;
        return frame;
    }
    static (string,string)? FillQuery(IntentRule rule,string input){
        var s=TrimQueryRequest(input);
        var hits=new List<(string,string)>();
        foreach(string example in rule.Examples){
            var parts=example.Split(Query);
            if(parts.Length!=2||s.Length<=parts[0].Length+parts[1].Length||
               !s.StartsWith(parts[0],StringComparison.OrdinalIgnoreCase)||!s.EndsWith(parts[1],StringComparison.OrdinalIgnoreCase))continue;
            var query=s[parts[0].Length..(s.Length-parts[1].Length)].Trim();
            if(query.Length is <1 or >120||Regex.IsMatch(query,@"然后|同时|并且|顺便|接着|并帮我|打开|发给|转交|上传|总结|分析|编写|调用|帮我|指令|不要|关闭|再帮我"))continue;
            hits.Add((query,example));
        }
        // Prefer the most specific frame, for example "查一下 X" over "查 X".
        return hits.Count==0?null:hits.MinBy(p=>p.Item1.Length);
    }
    static string Pattern(string phrase,string template){
        if(template.Contains(Site)&&WebTargets.LessonSite(phrase) is {Kind:Op.Website})return "用浏览器打开"+Site;
        if(template.Contains(Site)&&WebTargets.LessonMention(phrase) is { } hit)
            return Simplify(Sys.Clean(phrase).Replace(hit.Text,Site));
        var s=Sys.Clean(phrase);
        if(template.Contains(Target))s=App.Replace(s,Target);
        if(template.Contains(Level))s=Number.Replace(s,Level);
        return Simplify(s);
    }
    static bool TargetAction(Command c)=>c.Kind is Op.Launch or Op.WindowShot or Op.Switch or Op.Arrange;
    static string Signature(Command[] plan,bool target,bool amount,bool site=false,bool query=false)=>string.Join("|",plan.Select(c=>
        $"{c.Kind}:{(target&&TargetAction(c)?Target:site?Site:query?Query:c.Value)}:{(amount&&c.Kind==Op.Set?Level:c.N.ToString())}:{c.Engine}"));
    internal static bool ConflictingArguments(string request,IReadOnlyList<Command> plan){
        if(plan.Count==0)return true;
        if(CountSteps(request)>plan.Count)return true;
        if(plan.Count==1&&plan[0].Kind==Op.Set){
            int stated=Amount(request);
            if(stated>=0&&plan[0].N!=stated)return true;
        }
        if(!plan.Any(TargetAction))return false;
        var named=Objects(request);
        if(named.Length==0)return false; // The teacher can still suggest a homophone.
        return plan.Any(c=>TargetAction(c)&&c.Value!=""&&!named.Contains(AppKey(c.Value))&&App.IsMatch(c.Value));
    }
    static int CountSteps(string s)=>WebTargets.LessonSite(s) is {Kind:Op.Website}?1:Regex.Matches(Sys.Clean(s),@"然后|接着|顺便|并且|同时|之后|再帮我|再给我|再(?=开|把|截|搜|播|关|调)").Count+1;
    static IntentRule Compile(Lesson lesson){
        var plan=lesson.Plan;
        var canonical=lesson.Canonical.Trim();
        var request=lesson.Request;
        var (bad,good)=Term(lesson);
        if(bad!="")request=Sys.Clean(request).Replace(bad,good);
        string[] apps=Objects(request),to=Objects(canonical);
        bool hasTarget=plan.Any(c=>TargetAction(c)&&c.Value!="");
        bool target=hasTarget&&apps.Length==1&&to.Length==1&&apps[0]==to[0]&&
            plan.Where(TargetAction).All(c=>AppKey(c.Value)==apps[0]);
        bool amount=plan.Length==1&&plan[0].Kind==Op.Set&&Amount(request)==plan[0].N&&Amount(canonical)==plan[0].N;
        bool site=plan is [{Kind:Op.Website}]&&WebTargets.LessonMention(request) is { } web&&
            WebTargets.KnownUrl(web.Key) is string address&&address==WebTargets.KnownUrl(plan[0].Value);
        bool query=plan is [{Kind:Op.WebSearch}]&&canonical.EndsWith(plan[0].Value,StringComparison.Ordinal)&&QueryFrame(request,plan[0].Value)!=null;
        string template=site?"打开"+Site:query?canonical[..^plan[0].Value.Length]+Query:canonical;
        if(target)template=App.Replace(template,Target);
        if(amount)template=Number.Replace(template,Level);
        bool general=!Blocked(request)&&(!hasTarget||target)&&!plan.Any(c=>c.Kind==Op.Website&&!site||c.Kind==Op.WebSearch&&!query||c.Kind==Op.Set&&!amount)&&
            (!plan.Any(c=>c.Kind==Op.Add)||!Regex.IsMatch(request,@"\d|百分之"))&&
            (plan.Length==1||plan.Length==CountSteps(request))&&
            !request.Contains(Target)&&!request.Contains(Level);
        string signature=Signature(plan,target,amount,site,query);
        string mark=Fingerprint(lesson.Request,plan);
        var examples=new[]{request}.Concat(lesson.Guidance?.Examples??[])
            .Where(s=>s.Length>0&&s.Length<=200&&!Blocked(s)&&
                      (!target||Objects(s).SequenceEqual(apps))&&(!amount||Amount(s)==Amount(request)))
            .Where(s=>!site||WebTargets.LessonMention(s) is { } dest&&WebTargets.KnownUrl(dest.Key)==WebTargets.KnownUrl(plan[0].Value))
            .Select(s=>query?QueryFrame(s,plan[0].Value)??"":Pattern(s,template)).Where(s=>s.Length>=2).Distinct().Take(5).ToArray();
        if(examples.Length==0)general=false;
        var recipe=TemplateFor(lesson.Request,canonical.Split("然后",StringSplitOptions.TrimEntries),plan);
        return new(signature,template,examples,lesson.Guidance?.Contrast??"",[mark],general,recipe==null?[]:[recipe]);
    }
    volatile IntentData state=new([],new());
    bool unreadable;
    public int Count=>state.Rules.Length;
    public int TermCount=>state.Terms.Count+(state.VoiceNames?.Count??0);
    public string? VoiceName(string slot,string heard)=>state.VoiceNames?.GetValueOrDefault(slot+"/"+heard);
    public IEnumerable<string> HostNames=>state.Rooms?.Values.Select(v=>Room.FromKey(v)?.Id??"").Where(s=>s.Length>0)??[];
    public bool KnownHost(string name)=>HostNames.Contains(name);
    public int RoomCount=>state.Rooms?.Count??0;
    public int BookmarkCount=>state.Bookmarks?.Count??0;
    public string? Bookmark(string name)=>state.Bookmarks?.GetValueOrDefault(name);
    public string? RoomPreference(string id)=>state.Rooms?.GetValueOrDefault(id);
    public string[] Vocabulary=>state.Terms.Values.Reverse().Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray();
    public void Load(){
        state=new([],new());unreadable=false;
        try{
            if(!File.Exists(path))return;
            var bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),Purpose,DataProtectionScope.CurrentUser);
            try{
                if(bytes[0]=='['){
                    // Upgrade legacy exact phrases in memory. Persist on the next successful lesson.
                    foreach(var lesson in JsonSerializer.Deserialize<Lesson[]>(bytes)??[])state=Merge(state,lesson);
                }else state=JsonSerializer.Deserialize<IntentData>(bytes)??throw new InvalidDataException();
            }finally{CryptographicOperations.ZeroMemory(bytes);}
        }catch{unreadable=true;state=new([],new());}
    }
    static IntentData Merge(IntentData current,Lesson add){
        if(add.Correction is {} correction){
            var dest=add.Plan is [{Kind:Op.Website}]?Room.FromKey(add.Plan[0].Value):null;
            bool reserved=add.Plan is [{Kind:Op.Website,Value:"xqc的直播间" or "xqc直播间"}];
            string? expected=correction.Slot switch{
                "host"=>reserved?"xqc":dest?.Id,
                "platform"=>dest?.Platform,
                _=>null
            };
            if(expected==null||expected!=correction.Intended||correction.Heard.Length is <2 or >25)
                throw new InvalidDataException("纠音与目标不一致");
            var entries=current.VoiceNames==null?new Dictionary<string,string>():new Dictionary<string,string>(current.VoiceNames);
            entries.Remove(correction.Key);
            if(entries.Count>=64)entries.Remove(entries.Keys.First());
            entries[correction.Key]=expected;
            return current with{VoiceNames=entries};
        }
        if(add.RememberSite!=""){
            if(add.Plan is not [{Kind:Op.Website}]||WebTargets.BookmarkPlan(add.RememberSite,add.Canonical)==null||add.Plan[0].Value!=add.Canonical)
                throw new InvalidDataException("网址无效");
            var bookmarks=current.Bookmarks==null?new Dictionary<string,string>():new Dictionary<string,string>(current.Bookmarks);
            bookmarks.Remove(add.RememberSite);
            if(bookmarks.Count>=64)bookmarks.Remove(bookmarks.Keys.First());
            bookmarks[add.RememberSite]=add.Canonical;
            return current with{Bookmarks=bookmarks};
        }
        var rule=Compile(add);
        var terms=new Dictionary<string,string>(current.Terms);
        var rooms=current.Rooms==null?new Dictionary<string,string>():new Dictionary<string,string>(current.Rooms);
        if(add.RememberRoom!=""&&add.Plan is [{Kind:Op.Website}]&&Room.FromKey(add.Plan[0].Value)!=null){
            rooms.Remove(add.RememberRoom);
            if(rooms.Count>=64)rooms.Remove(rooms.Keys.First());
            rooms[add.RememberRoom]=add.Plan[0].Value;
        }
        var (mistake,word)=Term(add);
        if(mistake!=""){
            terms.Remove(mistake);
            if(terms.Count>=64)terms.Remove(terms.Keys.First());
            terms[mistake]=word;
        }
        var prior=current.Rules.FirstOrDefault(r=>r.Shape==rule.Shape&&r.General==rule.General&&(r.General||r.Template==rule.Template));
        if(prior!=null)rule=rule with{
            Recipes=(rule.Recipes??[]).Concat(prior.Recipes??[]).DistinctBy(x=>x.Frame+"\n"+string.Join("\n",x.Lines)).Take(6).ToArray(),
            Examples=rule.Examples.Concat(prior.Examples).Distinct().Take(6).ToArray(),
            Contrast=rule.Contrast==""?prior.Contrast:rule.Contrast,
            Confirmed=rule.Confirmed.Concat(prior.Confirmed).Distinct().Take(12).ToArray()
        };
        return new(new[]{rule}.Concat(current.Rules.Where(r=>r!=prior)).Take(128).ToArray(),terms,rooms,current.Bookmarks,current.VoiceNames,current.Drafts);
    }
    internal static (string,string) Term(Lesson lesson){
        var hints=lesson.Guidance;
        if(hints==null)return ("","");
        string bad=Sys.Clean(hints.Misheard),good=Sys.Clean(hints.Correction);
        if(!Regex.IsMatch(bad,@"^[a-z\u4e00-\u9fff]{2,10}$")||bad==good||!WindowTargets.Known(good)||
           !App.IsMatch(good)||App.IsMatch(bad)||Blocked(bad)||!Sys.Clean(lesson.Request).Contains(bad)||
           !lesson.Plan.Any(c=>TargetAction(c)&&AppKey(c.Value)==AppKey(good))||
           Regex.IsMatch(bad,"打开|播放|音量|截屏|当前|窗口|浏览器|电脑|关闭|暂停|搜索|切换|发给|启动|软件|程序|小点|帮我|然后"))return ("","");
        return (bad,good);
    }
    public string CorrectSpokenTarget(string request,Actions actions){
        if(state.Terms.Count==0||Blocked(request)||CountSteps(request)!=1||Objects(request).Length>0)return request;
        string s=Sys.Clean(request);
        if(!Regex.IsMatch(s,@"^(?:请|帮我|给我|麻烦|能不能|请你)*(?:打开|启动|切回|切换到|截取|截图|截屏|把|将|最大化|最小化)"))return request;
        var hits=state.Terms.Where(p=>s.Contains(p.Key)).Take(2).ToArray();
        if(hits.Length!=1)return request;
        var hit=hits[0];string revised=s.Replace(hit.Key,hit.Value);
        var step=actions.Local(revised);
        return TargetAction(step)&&AppKey(step.Value)==AppKey(hit.Value)?revised:request;
    }
    static FilledRule? Bind(IntentRule rule,string input,Actions actions){
        bool target=rule.Template.Contains(Target),number=rule.Template.Contains(Level);
        string command=rule.Template;
        bool site=command.Contains(Site),query=command.Contains(Query);
        string? frame=null;
        if(site){
            var mention=WebTargets.LessonMention(input);
            if(mention==null)return null;
            command=command.Replace(Site,mention.Name);
            if(WebTargets.LessonSite(input) is {Kind:Op.Website} visit)
                command=WebTargets.WithBrowser(command,visit.Browser);
        }
        if(query){
            if(FillQuery(rule,input) is not { } found)return null;
            command=command.Replace(Query,found.Item1);
            frame=found.Item2;
        }
        if(target){
            var names=Objects(input);
            if(names.Length!=1)return null;
            command=command.Replace(Target,names[0]);
        }
        if(number){
            int n=Amount(input);
            if(n<0||n>100)return null;
            command=command.Replace(Level,n.ToString());
        }
        var plan=actions.LessonPlan(input,command);
        if(plan==null||Signature(plan,target,number,site,query)!=rule.Shape)return null;
        var lesson=new Lesson(input,command,plan);
        string key=frame??Pattern(input,rule.Template);
        int score=rule.Examples.Select(s=>Similarity(s,key)).DefaultIfEmpty().Max();
        return new(rule,lesson,key,score);
    }
    static int Similarity(string a,string b){
        if(a==b)return 100;
        a=a.Replace(Target,"").Replace(Level,"").Replace(Site,"");b=b.Replace(Target,"").Replace(Level,"").Replace(Site,"");
        if(a.Length==0||b.Length==0)return 0;
        var aa=a.ToHashSet();var bb=b.ToHashSet();
        return Math.Min(95,200*aa.Intersect(bb).Count()/(aa.Count+bb.Count));
    }
    // A user-specified browser plus a known site is one reusable operation.
    // Only the site & browser parsed from this request are eligible.
    internal static Lesson? LocalVisit(string input,Command[] plan){
        if(plan is not [{Kind:Op.Website}]||Blocked(input)||
            WebTargets.LessonSite(input) is not {Kind:Op.Website} site||
            !WebTargets.SameSite(site,plan[0])||WebTargets.LessonMention(input)==null)return null;
        var lesson=new Lesson(input,WebTargets.VisitCommand(site),plan);
        return CanRun(lesson)?lesson:null;
    }
    public Lesson? Lookup(string input,Actions actions){
        foreach(var rule in state.Rules){
            var filled=Bind(rule,input,actions);
            if(filled==null)continue;
            if(rule.Confirmed.Contains(Fingerprint(input,filled.Lesson.Plan)))return filled.Lesson;
            // A learned browser pattern may bind new, locally validated slots.
            if(rule.General&&rule.Template.Contains(Site)&&filled.Overlap==100&&
               LocalVisit(input,filled.Lesson.Plan) is {} visit)return visit;
        }
        return null;
    }
    // Rebind parameters from this request. The caller validates the whole plan before execution.
    public async Task<Lesson?> Predict(string input,Actions actions,Brain brain,CancellationToken ct){
        if(Count==0||Blocked(input))return null;
        var candidates=state.Rules.Where(r=>r.General).Select(r=>Bind(r,input,actions))
            .OfType<FilledRule>().Where(p=>Compatible(input,p)).OrderByDescending(p=>p.Overlap).Take(6).ToList();
        if(candidates.Count==0)return null;
        if(candidates[0].Overlap==100){
            if(candidates.Count>1&&candidates[1].Overlap==100)return null;
            return candidates[0].Lesson;
        }
        if(!brain.Ready&&!brain.OnDemand)return null;
        var data=string.Join("\n",candidates.Select((p,i)=>$"{i+1} {p.Lesson.Canonical}。同义表达 {string.Join("、",p.Rule.Examples.Take(4))}。反例 {p.Rule.Contrast}"));
        string query="本句："+input+"\n候选：\n"+data;
        string id=await brain.Choose("判断中文指令和哪个候选意图完全相同。按语义忽略口气、近音错字和语序差异，应用及数值按本句。只有动作、方向、范围、所有步骤均相同才选编号。相反、否定、闲聊、涉及开发、举例、额外动作或不确定选 0",query,
            Enumerable.Range(0,candidates.Count+1).Select(n=>n.ToString()).ToArray(),ct);
        return int.TryParse(id,out int n)&&n>=1&&n<=candidates.Count?candidates[n-1].Lesson:null;
    }
    static bool Compatible(string request,FilledRule p){
        var plan=p.Lesson.Plan;
        if(CountSteps(request)!=plan.Length||p.Pattern==Simplify(p.Rule.Contrast))return false;
        if(p.Rule.Template.Contains(Target)&&p.Rule.Contrast!=""&&Pattern(request,p.Rule.Template)==Pattern(p.Rule.Contrast,p.Rule.Template))return false;
        string s=Sys.Clean(request);
        if(plan.Any(c=>c.Kind==Op.Website)){
            if(!p.Rule.Template.Contains(Site)||Regex.IsMatch(s,@"关闭|退出|关掉|停掉|截屏|保存|刷新|最小化|转发|复制|缩小|放大|录制|收藏|关注|取消|暂停|点赞|发消息|修改|聊天|登录|注册|下载|卸载|评论|投币|什么|怎么|推荐|是不是|好看"))return false;
            return p.Overlap==100||p.Overlap>=20&&Regex.IsMatch(s,"去|看|开|进|逛|到|访问|跳|浏览|带|瞧");
        }
        if(plan.Any(c=>c.Kind==Op.WebSearch))return p.Rule.Template.Contains(Query)&&p.Overlap==100;
        if(!p.Rule.Template.Contains(Target)&&Objects(s).Length>0&&p.Overlap!=100)return false;
        if(!p.Rule.Template.Contains(Level)&&Regex.IsMatch(s,@"[0-9]|百分之")&&p.Overlap!=100)return false;
        if(plan.Any(c=>c.Kind==Op.Add)){
            if(plan[0].N<0&&Regex.IsMatch(s,"调高|大点|响点|高点|调大|加大|增大|听不见|听不清|提高|放大|太小|小了|太轻"))return false;
            if(plan[0].N>0&&Regex.IsMatch(s,"小点|低点|调小|降低|太吵|太响|太大|减小|安静"))return false;
        }
        if(p.Overlap==100)return true;
        if(plan.Any(c=>c.Kind==Op.Play)&&Regex.IsMatch(s,"停|别放|安静"))return false;
        if(plan.Any(c=>c.Kind==Op.Pause)&&Regex.IsMatch(s,"继续|恢复|接着|播放一下"))return false;
        return p.Overlap>=20||p.Rule.Template.Contains(Target)||p.Rule.Template.Contains(Level);
    }
    public bool Save(Lesson? add){
        if(unreadable&&add!=null)return false;
        try{
            var next=add==null?new IntentData([],new()):Merge(state,add);
            if(add is {Receipt.Length:>0}&&next.Drafts!=null)
                next=next with{Drafts=next.Drafts.Where(d=>d.Key!=add.Receipt).ToArray()};
            return Commit(next);
        }catch{return false;}
    }
    bool Commit(IntentData next){
        var temp=path+".new";
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var plain=JsonSerializer.SerializeToUtf8Bytes(next);
            try{File.WriteAllBytes(temp,ProtectedData.Protect(plain,Purpose,DataProtectionScope.CurrentUser));}
            finally{CryptographicOperations.ZeroMemory(plain);}
            File.Move(temp,path,true);unreadable=false;state=next;
            return true;
        }catch{return false;}
    }
}
