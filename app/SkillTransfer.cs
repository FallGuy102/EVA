namespace Luma;

// Only values evidenced in the trigger AND in the validated action can vary.
// Reparse the filled plan, and require it to reproduce exactly the same shape.
sealed record SkillTemplate(string Frame,string[] Lines,string Shape) {
    static readonly Regex slot=new(@"〈(应用[1-5]|主播|音量)〉");
    internal static string Normal(string input){
        var text=Regex.Replace(Sys.Clean(input),@"^(?:请你|帮我|麻烦你|请|给我|替我)+","").TrimEnd('吧','啊','呀','啦','哦');
        text=Regex.Replace(text,@"(?<=音量|声音)(?:调至|调到|调整到|设成|设置为|设为|调成)","调到");
        return Regex.Replace(text,@"(?:然后|接着|之后再|再帮我)","然后");
    }
    internal static bool Safe(string raw)=>raw.Length is >=2 and <=180&&!Actions.ExplicitTask(raw)&&!Actions.KeepLocal(raw)&&
        !Regex.IsMatch(raw,@"[〈〉/\\<>$;；&|@{}？?]|不要|不想|别|禁止|没让|不用|撤销|取消|如果|假如|假设|要是|举例|为什么|怎么|教程|什么意思|是否|吗|呢|发送|删除|卸载|关机|重启|执行脚本|命令行|项目|开发|代码|转交|修改|创建|设置|确认|codex|powershell|cmd\.exe",RegexOptions.IgnoreCase);
    internal string[]? Fill(string input){
        if(!Safe(input))return null;
        var phrase=Normal(input);
        // No regex fragments are read from disk or a model.
        var parts=slot.Split(Frame);
        if(parts.Length is <3 or >21)return null;
        var values=new Dictionary<string,string>();
        int pos=0;
        for(int i=0;i<parts.Length;i+=2){
            if(!phrase.AsSpan(pos).StartsWith(parts[i],StringComparison.Ordinal))return null;
            pos+=parts[i].Length;
            if(i+1==parts.Length)break;
            string type=parts[i+1];
            var m=(type switch{"音量"=>LessonBook.SlotNumber,"主播"=>LessonBook.SlotHost,_=>LessonBook.App}).Match(phrase,pos);
            if(!m.Success||m.Index!=pos||values.TryGetValue(type,out var prior)&&m.Value!=prior)return null;
            values[type]=m.Value;
            pos+=m.Length;
        }
        if(pos!=phrase.Length)return null;
        return Lines.Select(l=>slot.Replace(l,m=>values.GetValueOrDefault(m.Groups[1].Value,m.Value))).ToArray();
    }
    internal bool Same(SkillTemplate? other)=>other!=null&&other.Shape==Shape&&other.Frame==Frame&&other.Lines.SequenceEqual(Lines);
}

sealed partial class LessonBook {
    internal static readonly Regex SlotNumber=new(@"(?:百分之)?(?<n>[0-9]{1,3}|[零〇一二两三四五六七八九十百]{1,4})(?:[%％])?");
    internal static readonly Regex SlotHost=new(@"(?<![a-z0-9_-])[a-z0-9_][a-z0-9_-]{0,39}(?![a-z0-9_-])");
    internal static SkillTemplate? TemplateFor(string source,string[] steps,Command[] commands){
        if(!SkillTemplate.Safe(source)||commands.Length!=steps.Length||steps.Length is 0 or >5||steps.Any(s=>s.Contains('〈')||s.Contains('〉')))return null;
        string stem=SkillTemplate.Normal(source);
        var lines=steps.Select(t=>Sys.Clean(t)).ToArray();
        var ids=Objects(stem);
        var slots=new HashSet<string>();
        var shape=new List<string>();
        for(int i=0;i<commands.Length;i++){
            var c=commands[i];
            SkillRequest? skill=c.Kind==Op.Skill?SkillRequest.Parse(c.Value):null;
            shape.Add($"{c.Kind}/{c.Browser}/{(c.Kind==Op.Set?0:c.N)}/{skill?.Kind}/{skill?.Action}/{skill?.Argument}");
            if(c.Kind==Op.Set){
                if(Amount(stem)!=c.N||Amount(lines[i])!=c.N||slots.Contains("〈音量〉"))return null;
                // Don't turn filler like 一下 or a number in an app name into a parameter.
                bool HasSingle(string x)=>SlotNumber.Matches(x).Count==1&&Actions.Number(SlotNumber.Match(x).Groups["n"].Value)==c.N;
                if(!HasSingle(stem)||!HasSingle(lines[i]))return null;
                stem=SlotNumber.Replace(stem,"〈音量〉");lines[i]=SlotNumber.Replace(lines[i],"〈音量〉");slots.Add("〈音量〉");
                continue;
            }
            var room=c.Kind==Op.Website?Room.FromKey(c.Value):null;
            if(skill?.Kind==SkillKind.Live||room!=null){
                string id=room?.Id??skill!.Target;
                if(id is "kick" or "twitch"||id.Length==0)return null;
                string Mark(string s)=>SlotHost.Replace(s,m=>m.Value==id?"〈主播〉":m.Value);
                var frame=Mark(stem);var line=Mark(lines[i]);
                if(!frame.Contains("〈主播〉")||!line.Contains("〈主播〉")||slots.Contains("〈主播〉"))return null;
                stem=frame;lines[i]=line;slots.Add("〈主播〉");continue;
            }
            if(c.Kind is not (Op.Launch or Op.Switch or Op.Arrange or Op.WindowShot)&&skill?.Kind is not (SkillKind.Window or SkillKind.Player))return null;
            string key=AppKey(skill?.Target??c.Value);
            int k=Array.IndexOf(ids,key);
            if(k<0||k>=5||!WindowTargets.Known(key))return null;
            string marker="〈应用"+(k+1)+"〉";
            lines[i]=App.Replace(lines[i],m=>AppKey(m.Value)==key?marker:m.Value);
            if(!lines[i].Contains(marker))return null;
            slots.Add(marker);
        }
        stem=App.Replace(stem,m=>{
            var marker="〈应用"+(Array.IndexOf(ids,AppKey(m.Value))+1)+"〉";
            return slots.Contains(marker)?marker:m.Value;
        });
        if(slots.Count==0||slots.Any(t=>!stem.Contains(t))||Regex.Replace(stem,@"〈[^〉]+〉","").Length<2)return null;
        return new(stem,lines,string.Join("|",shape));
    }
    internal Lesson? Transfer(string input,Actions actions){
        if(Count==0||!SkillTemplate.Safe(input))return null;
        Lesson? match=null;
        foreach(var rule in state.Rules){
            foreach(var recipe in rule.Recipes??[]){
                if(recipe.Fill(input) is not {} lines)continue;
                string canonical=string.Join("然后",lines);
                if(actions.LessonPlan(input,canonical) is not {} plan||!recipe.Same(TemplateFor(input,lines,plan)))continue;
                var lesson=new Lesson(input,canonical,plan);
                if(!CanRun(lesson))continue;
                if(match!=null&&!match.Plan.SequenceEqual(plan))return null;
                match=lesson;
            }
        }
        return match;
    }
    // Combine known, exact parts only. A partial match never runs a prefix.
    internal Lesson? Reuse(string input,Actions actions){
        if(Count==0||!SkillTemplate.Safe(input))return null;
        if(Transfer(input,actions) is {} whole)return whole;
        var parts=Regex.Split(input,@"(?:[，,、 ]*(?:然后|接着|之后再|再帮我)[，,、 ]*)");
        if(parts.Length is <2 or >5||parts.Any(x=>x.Trim()==""))return null;
        var pieces=new List<Command>();
        var lines=new List<string>();
        bool learned=false;
        foreach(string s in parts){
            var known=Lookup(s,actions)??Transfer(s,actions);
            if(known!=null&&CanRun(known)){learned=true;lines.Add(known.Canonical);pieces.AddRange(known.Plan);}
            else if(actions.LessonPlan(s,s) is {Length:1} direct&&CanRun(new(s,s,direct))){lines.Add(s);pieces.AddRange(direct);}
            else return null;
        }
        if(!learned||pieces.Count>5)return null;
        string phrase=string.Join("然后",lines);
        if(actions.LessonPlan(input,phrase) is not {} plan||!plan.SequenceEqual(pieces))return null;
        var joined=new Lesson(input,phrase,plan);
        return CanRun(joined)?joined:null;
    }
}
sealed partial class PersonalModes {
    internal static SkillTemplate? Pattern(SavedMode m,Actions a)=>m.Trigger!=""&&Check(m.Lines,a,out var plan)==-1?
        LessonBook.TemplateFor(m.Trigger,m.Lines,plan):null;
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<SavedMode,SkillTemplate> patterns=new();
    SkillTemplate? Cached(SavedMode m,Actions a){
        if(patterns.TryGetValue(m,out var prior))return prior;
        var recipe=Pattern(m,a);
        if(recipe!=null)patterns.AddOrUpdate(m,recipe);
        return recipe;
    }
    internal ModeAnswer? Variation(string text,Actions a){
        if(!SkillTemplate.Safe(text)||text.Length>80||Matches(text)||Find(text)!=null)return null;
        ModeAnswer? match=null;
        foreach(var m in Read().Modes){
            if(Cached(m,a) is not {} pattern||pattern.Fill(text) is not {} lines||
                Check(lines,a,out var plan)!=-1||!pattern.Same(LessonBook.TemplateFor(text,lines,plan)))continue;
            if(match?.Run is {} other&&!plan.SequenceEqual(other))return new("多个模式匹配，请说具体的模式名");
            match=new(m.Name+" · "+string.Join(" → ",lines),plan);
        }
        return match;
    }
}
