namespace Luma;

readonly record struct StepResult(bool Ok,string Text){
    internal static StepResult Fail(string message)=>new(false,message);
    public static implicit operator StepResult(string message)=>new(true,message);
}

sealed partial class Actions {
    const string Verb=@"(?:打开|点击|点一下|点进|点开|前往|带我去|跳转到|启动|运行|进入|访问|切到|切回|切换|调出|回到|去|把|将|调整|设置|调高|调低|减小|增大|音量|声音|静音|取消静音|解除静音|恢复声音|截|搜|查找|在|用|播放|听歌|暂停|停掉|放歌|放音乐|放点|放一|放首|来首|来点|来一首|整点|换歌|切歌|换一首|下一首|上一首|继续播放|恢复播放|现在几点|几点|报时|关掉|关闭|不要|别|取消|让|交给|最小化|最大化|还原|居中|复制|全选|粘贴|撤销|刷新|新建标签|上一页|下一页|给他|发给|转给|转交|给她)";
    const string Lead=@"(?:请你|请|麻烦你|麻烦|帮我|给我|顺便|再|先|也|接着)*";
    static readonly Regex Breaks=new(
        @"[\s，,、。；;]*(?:然后|接下来|接着(?!播放)|随后|并且|同时|顺便|再帮我|再给我|完了以后|之后|再接着|再(?="+Lead+Verb+@")|并(?="+Lead+Verb+@"))[\s，,、。；;]*|[，,、。；;]\s*(?="+Lead+Verb+@")",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150));
    static readonly Regex StartPlayer=new(@"^(?:打开|启动|运行|调出|切到|切换到|进入)(?:一下|我的)?(?<player>"+Music.PlayerPattern+@")(?:给我|帮我|去)?(?<verb>播放|暂停|听|放|继续|恢复播放|上[一1]?首|下[一1]?首|切歌|换歌|点歌|来|整点).*$");
    static readonly Regex StartSearch=new(@"^(?:打开|启动|进入|访问|去|用|在)(?:一下|一个)?(?:浏览器|网页|网站|必应|bing|百度|谷歌|google|b站|哔哩哔哩|bilibili|youtube|油管)(?:上|里|网站|网页)?$");
    static string WithoutFirst(string raw)=>Regex.Replace(raw.Trim(),@"^((?:请你|请|麻烦你|麻烦|帮我|给我|现在|你)*?)先[，,、\s]*","$1");
    static bool Allowed(Command c)=>c.Kind is Op.Skill or Op.Time or Op.Level or Op.Mute or Op.Sound or Op.Set or Op.Add or Op.Website or Op.WebSearch or Op.Launch or Op.Screenshot||BrowserActivation(c)||Music.IsControl(c.Kind)||Routine.DesktopAction(c.Kind);
    static Command[] Reject(string message)=>[new(Op.Ignore,message)];
    static string KeyOf(string raw)=>TrimRequest(Sys.Clean(raw)).TrimEnd('吧','啊','呀');

    // Keep searches and explicitly delegated tasks intact. A model may classify a
    // single request, but cannot supply arguments or add actions to a chain.
    async Task<Command[]> DesktopPlan(string input,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        DotWake.Split(input,out var body);
        string text=WithoutFirst(body);
        var key=KeyOf(text);
        if(Has(key,@"^(?:让|发给|交给|转到|叫|转交给?|转给|通知|通过|用)?(?:codex|扣[代带德的得迪]克斯).+"))return [new(Op.Codex)];
        if(text.Length>640)return [Local(text).Kind==Op.Codex?new(Op.Codex):new(Op.Ignore,"指令太长，请分开说")];
        if(Has(key,@"^(?:不要|别|不用|先别|不要再|不想|如果|假如|假设|算了|取消(?!静音|电脑静音))"))return Reject("未执行");
        if(Has(key,@"(?:存到|保存到|保存至|保存在|存放到|存放在)(?:我的)?(?:桌面|图片|图片文件夹|相册)$")&&Routine.Parse(key) is {Kind: Op.WindowShot or Op.Screenshot,N:>0} saved)
            return [saved];
        if(Has(key,@"到(?:系统)?剪贴板$")&&Routine.Parse(key) is {Kind:Op.WindowShot or Op.Screenshot} clipboard)
            return [clipboard];
        if(WebTargets.BrowserSite(text,RoomPreference) is {} visit)return [visit];
        var parts=new List<string>();
        int start=0;
        foreach(Match m in Breaks.Matches(text)){
            if(m.Index<=start)continue;
            var before=text[start..m.Index].Trim();
            var after=text[(m.Index+m.Length)..].Trim();
            if(after.Length==0)return Reject("后半句没听清，整句未执行");
            var left=KeyOf(before);
            // “打开 B 站，然后搜索 …” is one site-specific search.
            if(StartSearch.IsMatch(left)&&Has(KeyOf(after),"^(搜|查找)")){
                text=text[..m.Index]+new string(' ',m.Length)+text[(m.Index+m.Length)..];
                continue;
            }
            if(Local(before).Kind==Op.WebSearch&&!Has(m.Value,@"然后|接着|接下来|随后|再帮我|再给我|并且|同时|顺便|再|并"))continue;
            parts.Add(before);
            start=m.Index+m.Length;
        }
        parts.Add(text[start..].Trim());
        // Keep later actions in order when a browser and a site occupy two clauses.
        for(int i=0;i+1<parts.Count;i++){
            if(WebTargets.BrowserSite(parts[i]+"然后"+parts[i+1],RoomPreference) is not {Kind:Op.Website} merged)continue;
            parts[i]=WebTargets.VisitCommand(merged);
            parts.RemoveAt(i+1);
        }
        if(parts.Count>1&&Local(parts[0]).Kind==Op.Codex)return [new(Op.Codex)];
        if(parts.Count>1&&parts.Any(p=>Has(KeyOf(p),@"^(?:别|不|取消(?!静音)|千万别|算了|停下|勿|没事)")))return Reject("听到了取消或否定，整句未执行");
        if(parts.Count>1&&parts.Any(p=>Local(p).Kind==Op.Codex)){
            if(Local(parts[0]).Kind==Op.WebSearch)return [new(Op.Codex)];
            return Reject("请把电脑操作和交给 Codex 的任务分开说");
        }
        var steps=new List<Command>();
        foreach(var part in parts){
            var phrase=WithoutFirst(part);
            var clean=KeyOf(phrase);
            var first=Local(phrase);
            if(WebTargets.IsQuestion(first))return parts.Count==1?[first]:Reject("请先补充网址或直播平台，整句未执行");
            if(first.Kind==Op.WebSearch){steps.Add(first);continue;}
            if(first.Kind==Op.Codex&&parts.Count==1)return [first];
            clean=Regex.Replace(clean,@"^(?:把|将)("+Music.PlayerPattern+@")(?:给我|帮我)?(?:调出来|打开|启动)(.+)$","打开$1$2");
            clean=Regex.Replace(clean,@"^(?:开一下|开启|开个|帮忙打开)(?:一下)?","打开");
            clean=Regex.Replace(clean,@"^(打开|启动)一下","$1");
            var joined=StartPlayer.Match(clean);
            if(joined.Success){
                var player=Music.Key(joined.Groups["player"].Value);
                var command=Music.Parse(player+clean[joined.Groups["verb"].Index..]);
                if(command==null||!Music.IsControl(command.Kind))return Reject("暂时不能点歌，可以说“打开网易云播放音乐”");
                steps.Add(new(Op.Launch,player));
                steps.Add(command);
                continue;
            }
            // Shared verb (“打开微信和记事本”) must resolve on both sides.
            if(Has(clean,@"^(?:打开|启动|运行).+(?:以及|还有|和|跟).+")&&first.Kind!=Op.Launch){
                var names=Regex.Split(clean[2..],@"以及|还有|和|跟");
                if(Apps.Count==0)await LoadApps().WaitAsync(ct);
                for(int i=0;i<names.Length;i++){
                    var name=names[i];
                    var action=Local(i==0||!Has(name,"^"+Lead+Verb)?"打开"+name:name);
                    if(!Allowed(action))return Reject("没认出「"+name.Clip(14)+"」，整句未执行");
                    steps.Add(action);
                }
                continue;
            }
            // ASR often drops the comma between two adjacent, unambiguous commands.
            if(!Allowed(first)&&first.Kind!=Op.Ignore&&Has(clean,@"^(?:打开|启动|音量|声音|把|将|播放|暂停|静音|截图|截屏)")){
                bool found=false;
                foreach(Match mark in Regex.Matches(clean,@"(?<=.)(?:打开|启动|播放|暂停|截屏|截图|把音量|把声音|音量|声音|静音|取消静音)")){
                    var a=Local(clean[..mark.Index]);var b=Local(clean[mark.Index..]);
                    if(!Allowed(a)||!Allowed(b))continue;
                    steps.Add(a);steps.Add(b);found=true;break;
                }
                if(found)continue;
            }
            if(parts.Count==1){
                if(first.Kind==Op.Clarify&&Has(clean,@"^(播放|放一首|放首|听一首|来一首|点歌)"))
                    return Reject("暂时不能点歌，可以说“播放音乐”继续原歌单");
                return [await Parse(phrase,ct)];
            }
            if(first.Kind==Op.Clarify&&first.Value==""&&Has(clean,@"音量|声音|好吵|太响|太吵|听不清|听不见|时间|几点|调出|切回|叫出来|拉起来|弄出来|前台")){
                var inferred=await Parse(phrase,ct);
                if(inferred.Kind is Op.Time or Op.Level or Op.Add or Op.Website or Op.Launch)first=inferred;
            }
            if(first.Kind==Op.Clarify&&first.Value!=""&&Apps.Count==0){
                await LoadApps().WaitAsync(ct);first=Local(phrase);
            }
            if(!Allowed(first))return Reject("没听懂「"+phrase.Clip(14)+"」，整句未执行");
            steps.Add(first);
        }
        if(steps.Count>5)return Reject("一次最多执行五步，请分开说");
        if(steps.Count>1){
            if(steps.Any(c=>c.Kind==Op.Launch)&&Apps.Count==0)await LoadApps().WaitAsync(ct);
            string player="";
            for(int i=0;i<steps.Count;i++){
                var step=steps[i];
                if(step.Kind==Op.Launch){
                    if(!Apps.ContainsKey(step.Value)&&step.Value is not ("文件资源管理器" or "浏览器"))return Reject("没找到「"+step.Value.Clip(14)+"」，整句未执行");
                    if(Music.IsPlayer(step.Value))player=step.Value;
                }
                if(Music.IsControl(step.Kind)){
                    if(step.Value!="")player=step.Value;
                    if(player!="")steps[i]=step with{Value=player};
                }
            }
        }
        for(int i=1;i<steps.Count;i++){
            // In "open X then capture this window" bind X explicitly. Never capture
            // whichever window happens to be foreground while X starts up.
            var last=steps[i-1];
            if(last.Kind is (Op.Launch or Op.Switch or Op.Arrange)&&last.Value!=""){
                if(steps[i].Kind==Op.Screenshot&&i==steps.Count-1&&!Has(parts[^1],"全屏|整个屏幕|桌面截图|主屏幕|电脑屏幕")){
                    steps[i]=steps[i] with{Kind=Op.WindowShot,Value=WindowTargets.Key(last.Value)};
                }else if(steps[i].Kind is (Op.WindowShot or Op.Arrange)&&steps[i].Value=="")
                    steps[i]=steps[i] with{Value=WindowTargets.Key(last.Value)};
            }
        }
        return steps.ToArray();
    }
}

static class Sequence {
    internal static async Task<StepResult> Run(Command[] tasks,Func<Command,int,Task<StepResult>> execute,CancellationToken ct){
        var messages=new List<string>();
        for(int i=0;i<tasks.Length;i++){
            ct.ThrowIfCancellationRequested();
            StepResult outcome;
            try{outcome=await execute(tasks[i],i);}
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(Exception e){outcome=StepResult.Fail("未完成 · "+e.Message.Clip(48));}
            ct.ThrowIfCancellationRequested();
            if(!outcome.Ok)return tasks.Length==1?outcome:StepResult.Fail($"第 {i+1} 步失败 · "+outcome.Text);
            messages.Add(outcome.Text);
        }
        return string.Join(" · ",messages);
    }
}
