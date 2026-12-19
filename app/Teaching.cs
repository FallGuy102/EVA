using System.Windows;

namespace Luma;
partial class Floating {
    bool consult=true,waitingAstra;
    bool OnlineRouter=>consult&&!preview&&!checking&&!testing;
    readonly LessonBook lessons=new(Path.Combine(Folder,"lessons.bin"));
    string clarification="";
    DateTime forgetUntil;
    void UpdateTeaching(){
        bool idle=!busy&&!testing&&!pending;
        RouterToggle.IsEnabled=idle;
        RouterToggle.ToolTip=index.AccountStatus+"\n听不懂时请教 GPT-6.3 Astra low。指令文字、候选项目和会话标题可能发送至 Codex，使用当前账号额度。";
        RouterToggle.Content=consult?"Astra 开":"Astra 关";
        RouterToggle.Background=Ink(consult?"#1D453C":"#32333A");
        LearnedCount.Text=$"{lessons.Count} 类 · {lessons.TermCount} 纠音"+(lessons.RoomCount+lessons.BookmarkCount>0?$" · {lessons.RoomCount+lessons.BookmarkCount} 链接":"");
        if(lessons.DraftCount>0)LearnedCount.Text+=$" · {lessons.DraftCount} 待核";
        LearnedCount.ToolTip="类数只统计已学操作。待核表示已收下教学，未作为可执行规则。再次提出相同请求时会复核，不会后台执行。";
        if(lessons.Unreadable){LearnedCount.Text="记忆读取失败";LearnedCount.ToolTip="原记录已保留。请检查当前 Windows 账户和文件权限。";}
        ForgetLessons.Content=DateTime.Now<forgetUntil?"确认清空":"清空";
        ForgetLessons.IsEnabled=idle&&!lessons.Unreadable&&(lessons.Count+lessons.BookmarkCount+lessons.TermCount+lessons.DraftCount>0);
    }
    void ToggleRouter(object s,RoutedEventArgs e){
        if(busy||testing||pending)return;
        consult=!consult;SaveSettings();UpdateTeaching();
        if(consult)_=Task.Run(async()=>{try{await index.Refresh(true);}catch{}});
        LabNote.Text=consult?"听不懂时自动请教 Astra，执行成功后记住。发送到开发项目仍需确认。":"已关闭自动分流。已学说法仍可本地使用。";
    }
    void ForgetClick(object s,RoutedEventArgs e){
        if(busy||testing||pending)return;
        if(DateTime.Now>=forgetUntil){
            forgetUntil=DateTime.Now.AddSeconds(5);
            LabNote.Text="再次点击清空本地规则、待核教学、链接和纠音。声纹和 Codex 会话不变。";
        }else{
            forgetUntil=default;
            LabNote.Text=lessons.Save(null)?"已清空规则、待核教学、链接和纠音。":"未能清空，请检查文件权限。";
            microphone.Enhancer.LearnTerms(lessons.Vocabulary);
        }
        UpdateTeaching();
    }
    VoiceReading? unresolvedName;
    string detailQuestion="";
    void AskForDetail(string text,string message,VoiceReading? candidate=null){
        detailQuestion=message;
        unresolvedName=candidate;
        unclear=text;clarification=candidate==null?text:"";
        clarifyUntil=DateTime.Now.AddSeconds(35);
        Put("");Respond(message,false);
    }
    static bool ProjectQuestion(string note)=>Regex.IsMatch(note,
        @"项目|会话|工作区|仓库|对话|选第几|哪个任务|发到哪|要交给谁|转交给谁|交给哪个|哪个工程|哪个目录");
    void ClarifyName(string text,VoiceReading candidate){
        var fix=candidate.Suggestion!;
        AskForDetail(text,$"想看的是 {fix.Heard} 还是 {fix.Intended}？",candidate);
    }
    void ShowLessonResult(Lesson lesson,bool ok,bool saved){
        LabNote.Text=!ok?"执行未成功 · 未学习":!saved?"本次操作未保存":
            PreviewDescription(lesson.Request,lesson.Plan,lesson,null);
    }
    async Task ApplyTeaching(Lesson lesson,CancellationToken ct){
        var (result,saved)=await lessons.ExecuteLesson(lesson,RunLocal,ct,!checking&&!preview&&!testing);
        if(saved){
            microphone.Enhancer.LearnTerms(lessons.Vocabulary);UpdateTeaching();
        }
        if(labShown&&!checking)ShowLessonResult(lesson,result.Ok,saved);
        var detail=lesson.Correction?.Label;
        bool kept=lessons.HasReceipt(lesson);
        if(kept&&labShown)LabNote.Text="教学已保留 · 下次同一请求时复核";
        string status=checking?"":saved?" · 已记住":kept?" · 教学已保留，待核":!result.Ok?" · 未学习":" · 未能保存";
        Respond((detail==null?"":detail+" · ")+result.Text+status,false);
    }
    async Task HandleAdvice(string text,Advice answer,bool speech,VoiceReading? candidate,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        async Task<Advice> Repair(CancellationToken token){
            UpdateTeaching();
            waitingAstra=true;
            Reply.Text="Astra · 正在修正教学…";Caption(Reply.Text,false,36);
            var reason=TeachingContract.Explain(actions,text,answer,speech);
            try{return await Task.Run(()=>DotRouter.Ask(text,[],false,token,speech:speech,verifier:actions,repair:reason),token);}
            finally{if(op?.Token==ct)waitingAstra=false;}
        }
        var result=await lessons.Receive(text,answer,speech,candidate,actions,!checking&&!preview&&!testing,
            OnlineRouter?Repair:null,ct);
        ct.ThrowIfCancellationRequested();
        UpdateTeaching();
        if(result.Action is {} action){await ApplyTeaching(action,ct);return;}
        if(result.Question!=""){AskForDetail(text,result.Question);return;}
        if(candidate?.Suggestion!=null){ClarifyName(text,candidate);return;}
        if(answer.Command==""){
            string hint=answer.Note.Trim();
            if(!checking&&!preview&&RecordGap(text,hint)){Respond(hint.Clip(50)+" · 已记到待开发",false);return;}
            if(hint.EndsWith('？')||hint.EndsWith('?'))AskForDetail(text,hint);
            else Respond(hint==""?"没听清，请重新说出目标和操作。":hint,false);
        }else {
            string hint=TeachingContract.Explain(actions,text,answer,speech);
            if(labShown)LabNote.Text=hint;
            Respond(result.Kept?"教学已保留 · 未通过核对，未执行":checking?"教学未通过核对，未执行":"教学无法保存或不适用 · 未执行",false);
        }
    }
    // A recommendation is never a send. Preserve the original wording, select
    // an existing chat by index only, and use the standard confirmation flow.
    void ShowProjects(string text,List<Chat> ranked,Chat? selected,string question=""){
        if(labShown)CloseLab();
        if(index.Chats.Count==0){Respond(index.LastError==""?"没有可用会话，未新建":"无法连接 Codex，请检查登录后重试",false);return;}
        draft=text;Put(text);
        choices=ranked.Count==0?index.Chats:ranked;
        pending=true;Picker.Visibility=Visibility.Visible;Search.Text="";
        Options.ItemsSource=choices;
        Options.SelectedItem=selected;
        Search.ToolTip="按项目、会话或内容筛选";
        ListLabel.Text="已有会话 · "+choices.Count+" 个候选   /   上方可筛选";
        AskTarget(selected!=null?Conversation.Confirm(selected,index.Chats):
            question!=""?question:Conversation.Ask(choices));
    }
    // The UI self-check exercises the same paths without consuming quota.
    Func<string,VoiceReading?,Advice>? testAdvice;
    async Task<bool> Consult(string text,Command c,bool forward,CancellationToken ct,bool speech=false,VoiceReading? candidate=null){
        bool force=forward||Actions.ExplicitTask(text);
        if(preview&&!(checking&&testAdvice!=null)||testing||Actions.KeepLocal(text)||!Actions.NeedTeacher(c))return false;
        if(checking&&testAdvice==null)return false;
        if(!force&&candidate==null&&c.Kind!=Op.Codex&&IsFeatureGap(text)){
            Respond("这项操作还不支持 · 可在「我的模式 → 待开发」管理",false);return true;
        }
        if(!checking&&!force&&lessons.Pending(text,speech,candidate) is {} prior){
            if(lessons.Recheck(text,speech,candidate,actions) is {} recovered){
                await ApplyTeaching(recovered,ct);return true;
            }
            if(OnlineRouter&&candidate==null&&!index.Hints(text).Any()){
                await HandleAdvice(text,prior,speech,null,ct);return true;
            }
        }
        if(candidate==null&&!force&&!index.Hints(text).Any()&&lessons.Count>0&&!checking){
            Reply.Text="正在匹配已学操作…";
            var found=await lessons.Predict(text,actions,brain,ct);
            ct.ThrowIfCancellationRequested();
            if(found!=null&&LessonBook.CanRun(found)){
                await ApplyTeaching(found,ct);return true;
            }
        }
        if(!OnlineRouter&&!checking)return false;
        waitingAstra=true;
        Reply.Text="Astra · 正在理解…";Caption(Reply.Text,false,36);
        Advice answer;
        List<Chat> choices=[],candidates=[];
        try{
            if(checking)answer=testAdvice!(text,candidate);
            else{
                // A speech ambiguity never needs the user's project list.
                if(candidate==null){
                    await index.Refresh();ct.ThrowIfCancellationRequested();
                    var ranked=index.Rank(text,index.Chats);
                    choices=ranked.Select(p=>p.Thread).ToList();
                    bool named=index.Hints(text).Any();
                    candidates=ranked.Where(p=>named||p.Score>0).Take(12).Select(p=>p.Thread).ToList();
                    if(candidates.Count==0&&c.Kind==Op.Codex&&!named)candidates=choices.Take(8).ToList();
                }
                answer=await Task.Run(()=>DotRouter.Ask(text,candidates,force,ct,speech:speech,candidate:candidate,verifier:actions),ct);
                ct.ThrowIfCancellationRequested();
            }
        }catch(Exception) when(!ct.IsCancellationRequested){
            if(candidate!=null)ClarifyName(text,candidate);
            else if(c.Kind==Op.Codex){
                var matching=index.Rank(text,index.Chats).Select(p=>p.Thread).ToList();
                ShowProjects(text,matching,null,"Astra 暂不可用，请选择已有项目和会话。");
            }else Respond("请检查 Codex 是否已登录，以及账号能否使用 Astra。此指令未执行。",false);
            return true;
        }finally{if(op?.Token==ct)waitingAstra=false;}
        ct.ThrowIfCancellationRequested();
        if(answer.Kind=="teach"||candidate!=null){
            await HandleAdvice(text,answer,speech,candidate,ct);
        }else{
            bool question=answer.Note.EndsWith('？')||answer.Note.EndsWith('?');
            if(answer.Pick==0&&question&&!ProjectQuestion(answer.Note)&&!force){
                AskForDetail(text,answer.Note);
                return true;
            }
            var selected=answer.Pick>0?candidates[answer.Pick-1]:null;
            ShowProjects(text,choices,selected,selected==null&&question&&ProjectQuestion(answer.Note)?answer.Note:"");
        }
        return true;
    }
}
