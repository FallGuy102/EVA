namespace Luma;

sealed partial class PersonalModes {
    internal static readonly string[] Forms=TeachingContract.Forms.Where(x=>x.Key is
        Op.Set or Op.Add or Op.Mute or Op.Sound or Op.Launch or Op.Switch or Op.Website or Op.Arrange or Op.Place or Op.Shortcut or Op.Play or Op.Pause or Op.Previous or Op.Next)
        .Select(x=>x.Value).ToArray();
    // Try only the rejected fragment. A model reply is never an executable command.
    internal static ModeEdit? Merge(ModeEdit draft,Actions a,Advice answer,bool speech){
        int i=draft.Missing;
        if(i<0||draft.Private||answer.Kind!="teach"||answer.Command==""||answer.Pick!=0)return null;
        var source=draft.Mode.Lines[i];
        var lesson=a.FromAdvice(source,answer,speech);
        if(lesson==null||lesson.Plan.Length+draft.Mode.Lines.Length-1>Limit)return null;
        var parts=answer.Command.Split("然后",StringSplitOptions.TrimEntries);
        if(Check(parts,a,out var steps)!=-1||!steps.SequenceEqual(lesson.Plan))return null;
        var lines=draft.Mode.Lines.ToList();
        lines.RemoveAt(i);lines.InsertRange(i,parts);
        return draft with{Mode=draft.Mode with{Lines=lines.ToArray(),Lessons=[..draft.Mode.Lessons??[],new(i,source,answer.Command)]},Missing=-1};
    }
    internal static bool CanAsk(ModeEdit d){
        if(d.Missing<0||d.Private)return false;
        string line=d.Mode.Lines[d.Missing];
        return line.Length is >=2 and <=100&&!VolumeGap(line)&&!dangerous.IsMatch(line)&&!Actions.KeepLocal(line)&&
            !Actions.ExplicitTask(line)&&!Regex.IsMatch(line,@"[.\\/:@#\r\n]|https?|[0-9]{6}|取消|不要|确认|如果|假如|密码|发给|转账|支付|验证码|秘密|私密|账户|邮箱|地址|手机号|身份证|令牌");
    }
}
partial class Floating {
    bool modeFixture,modeTesting;
    LessonBook? fixtureBook;
    LessonBook? ActiveLessons=>checking||preview?fixtureBook:lessons;
    ModeEdit? modeDraft;
    PersonalModes? localModes;
    PersonalModes Modes=>localModes??=new(Path.Combine(Folder,"modes.bin"));
    bool ModeFollow=>modeDraft!=null&&unclear=="编辑本地模式"&&DateTime.Now<clarifyUntil;
    bool ModeRequest(string text){
        if(PersonalModes.Matches(text))return true;
        if(text.Length>80||Actions.ExplicitTask(text))return false;
        try{return Modes.Find(text)!=null;}catch{return false;}
    }
    bool IsFeatureGap(string text){
        if(checking||preview)return false;
        try{return Modes.HasRequest(text);}catch{return false;}
    }
    bool RecordGap(string text,string note){
        if(checking||preview||!Regex.IsMatch(note,@"暂不支持|目前不支持|暂时不支持|没有这项能力|不具备此功能")||
           note.EndsWith('？')||note.EndsWith('?')||Actions.ExplicitTask(text))return false;
        try{return Modes.Request(text);}catch{return false;}
    }
    readonly List<(long At,string Action)> recentActions=[];
    void RememberActions(Command[] steps){
        foreach(var step in steps){
            string description;
            try{description=PersonalModes.Replay(step,actions);}catch{description="";}
            if(description==""){recentActions.Clear();continue;}
            recentActions.Add((Environment.TickCount64,description));
            if(recentActions.Count>PersonalModes.Limit)recentActions.RemoveAt(0);
        }
    }
    string[] Recent(){
        recentActions.RemoveAll(p=>Environment.TickCount64-p.At>=600000);
        return recentActions.Select(p=>p.Action).ToArray();
    }
    async Task<ModeAnswer> CompleteMode(ModeAnswer result,bool spoken,CancellationToken ct){
        // Bound each turn to one Astra call. Never send the other steps, triggers,
        // recent history, custom inventory or project names with an unresolved fragment.
        bool triedModel=false;
        for(int i=0;i<PersonalModes.Limit&&ActiveLessons is {} book&&book.Count>0;i++){
            if(result.Draft is not {} draft||!PersonalModes.CanAsk(draft))return result;
            var fragment=draft.Mode.Lines[draft.Missing];
            var prior=book.Lookup(fragment,actions)??book.Reuse(fragment,actions);
            if(prior==null&&!triedModel&&brain.Ready){
                // Only rerank existing lessons. Do not wake an idle model or
                // ask it to invent a target. Expiry falls back to the editor.
                triedModel=true;
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(1100);
                try{prior=await book.Predict(fragment,actions,brain,limit.Token);}
                catch(OperationCanceledException) when(!ct.IsCancellationRequested){}
            }
            ct.ThrowIfCancellationRequested();
            if(prior==null||!LessonBook.CanRun(prior)||
               PersonalModes.Merge(draft,actions,new("teach",0,prior.Canonical,""),spoken) is not {} merged)break;
            result=Modes.Commit(merged,actions);
        }
        if(result.Draft is not {} d||!PersonalModes.CanAsk(d))return result;
        string part=d.Mode.Lines[d.Missing];
        if(!OnlineRouter&&!(modeFixture&&testAdvice!=null&&consult)||IsFeatureGap(part))return result;
        if(WebTargets.IsQuestion(actions.Local(part)))return result with{Message=actions.Local(part).Value};
        waitingAstra=true;
        Reply.Text="仅请教第 "+(d.Missing+1)+" 步 · Astra";Caption(Reply.Text,false,32);
        try{
            Advice answer=modeFixture?testAdvice!(part,null):await Task.Run(()=>DotRouter.Ask(part,[],false,ct,speech:spoken,verifier:actions,modeSteps:true),ct);
            ct.ThrowIfCancellationRequested();
            if(PersonalModes.Merge(d,actions,answer,spoken) is {} fixedEdit)return Modes.Commit(fixedEdit,actions);
            if(answer.Kind=="teach"&&answer.Command==""){
                if(RecordGap(part,answer.Note))return result with{Message="已记到待开发。第 "+(d.Missing+1)+" 步换成什么？也可说“跳过”"};
                if(answer.Note.EndsWith('？')||answer.Note.EndsWith('?'))return result with{Message=answer.Note+" 也可以跳过"};
            }
        }catch(Exception) when(!ct.IsCancellationRequested){return result with{Message="未获得可用教学 · "+result.Message};}
        finally{waitingAstra=false;}
        return result;
    }

    static string Theme(string text)=>Regex.Replace(Sys.Clean(text),
        @"^(?:今天|现在|可以|帮我|麻烦|准备|我想要|我想|我要|要|我准备|咱们|我们|该|让我|进入|切到|切换到|切成|开启|启动|开始|开一下|来个|来点|来一局|去|玩|打|看|一下|那个|我的)+","").TrimEnd('吧','啊','呀','啦','了');
    async Task<ModeAnswer?> SuggestMode(string text,CancellationToken ct){
        // Keep fuzzy matching off the direct execution path, including when
        // the local classifier selects a plausible but incorrect mode.
        var key=Sys.Clean(text);
        if(!brain.Ready||checking||preview||key.Length is <3 or >28||Actions.ExplicitTask(text)||
            !Regex.IsMatch(key,@"^(?:今天|现在|我想|我要|我准备|咱们|我们|准备|该|帮我|切成|来个|来点|进入|开启|我该)")||
            Regex.IsMatch(text,@"不|别|忘记|如果|取消|修改|创建|删除|编辑|设置|退出|打开|关|调|搜索|如何|吗|呢|[？?]|为什么|能不能|然后|项目|代码|假如")||
            actions.Local(text).Kind is not (Op.Clarify or Op.Ignore))return null;
        string topic=Theme(key).Replace("模式","");
        if(topic.Length<2)return null;
        static bool Similar(string a,string b)=>a.Length>=2&&(b.Contains(a)||a.Contains(b));
        var candidates=Modes.Read().Modes.Where(m=>Similar(Theme(m.Name[..^2]),topic)||Similar(Theme(m.Trigger),topic)).Take(6).ToList();
        if(candidates.Count==0)return null;
        var ids=Enumerable.Range(1,candidates.Count).Select(i=>i.ToString()).ToArray();
        string labels=string.Join("，",candidates.Select((m,i)=>ids[i]+"="+m.Name+" "+m.Trigger));
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(1250);
        string selected;
        try{selected=await brain.Choose("判断是否请求启动已有模式。只选择明确匹配的编号，否则选0。"+labels,text,["0",..ids],limit.Token);}
        catch(OperationCanceledException) when(!ct.IsCancellationRequested){return null;}
        int index=Array.IndexOf(ids,selected);
        if(index<0)return null;
        var chosen=candidates[index];
        return new("要运行「"+chosen.Name+"」的 "+chosen.Lines.Length+" 步吗？",Draft:new(chosen,chosen.Name,Suggested:true));
    }
    async Task<bool> TryMode(string text,ModeEdit? draft,bool spoken,CancellationToken ct){
        ModeAnswer? suggestion=null;
        if(draft==null&&!ModeRequest(text)){
            suggestion=Modes.Variation(text,actions)??await SuggestMode(text,ct);
            if(suggestion==null)return false;
        }
        bool dry=(checking||preview)&&!modeFixture;
        if(!dry&&!modeFixture&&actions.Apps.Count==0)await actions.LoadApps().WaitAsync(ct);
        ct.ThrowIfCancellationRequested();
        if(draft!=null&&PersonalModes.Matches(text)&&!Regex.IsMatch(Sys.Clean(text),@"^(?:取消|退出|停止)")){
            // While naming a new group “游戏模式” is an answer, not an instruction to run it.
            if(draft.Mode.Name!=""&&!Sys.Clean(text).EndsWith("叫什么"))draft=null;
        }
        ModeAnswer result=suggestion??(draft!=null?Modes.Continue(draft,text,actions,dry):Modes.Interpret(text,actions,dry,Recent()));
        if(!dry&&draft==null&&!Actions.KeepLocal(text))result=await CompleteMode(result,spoken,ct);
        ct.ThrowIfCancellationRequested();
        if(result.Run is {Length:>0} plan&&!dry){
            if(Actions.KeepLocal(text)&&plan.Any(c=>c.Kind==Op.Skill&&SkillRequest.Parse(c.Value)?.Kind==SkillKind.Live)){
                Respond("直播查询需要联网，整组未执行",false);return true;
            }
            var outcome=await RunLocal(plan,ct);
            ct.ThrowIfCancellationRequested();
            if(outcome.Ok&&result.Saved!=null&&RememberModeTeaching(result.Saved,plan)&&!checking&&!preview)UpdateTeaching();
            Respond(outcome.Ok&&!plan.Any(c=>c.Kind==Op.Skill)?"已执行 · "+result.Message:outcome.Text,false);
        }else if(result.List&&!dry&&!modeFixture){
            OpenModes(showRequests:Sys.Clean(text).Contains("待开发"));Respond("已打开我的模式",false);
        }else if(result.Draft!=null&&!dry){
            modeDraft=result.Draft;unclear="编辑本地模式";clarification="";
            clarifyUntil=DateTime.Now.AddSeconds(45);Put("");Respond(result.Message,false);
            hideAt=clarifyUntil;Caption(result.Message,false,45);
        }else{
            Respond(result.Message,false);
            if(!dry)Put("");
        }
        return true;
    }
}
