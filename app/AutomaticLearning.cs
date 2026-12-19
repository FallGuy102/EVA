namespace Luma;

// Both model suggestions and local generalizations pass the same checks.
// Only the local parser constructs commands, URLs or arguments.
sealed partial class Actions {
    internal Lesson? FromAdvice(string request,Advice answer,bool speech,VoiceReading? candidate=null){
        if(answer.Kind!="teach"||answer.Pick!=0||string.IsNullOrWhiteSpace(answer.Command)||
            KeepLocal(request)||ExplicitTask(request)||request.Length>640)return null;
        if(candidate?.Suggestion is {} fix){
            if(!speech||!Sys.Clean(request).Contains(fix.Heard)||
                answer.Guidance is not {} proof||Sys.Clean(proof.Misheard)!=fix.Heard||
                Sys.Clean(proof.Correction)!=fix.Intended)return null;
            // Accept only the exact proposed destination, including platform and browser.
            var expected=LessonPlan(candidate.Text,candidate.Text);
            var revised=LessonPlan(candidate.Text,answer.Command);
            if(expected is not [{Kind:Op.Website}]||revised==null||!revised.SequenceEqual(expected))return null;
            return new(candidate.Text,candidate.Text,expected,Correction:fix);
        }
        var steps=LessonPlan(request,answer.Command);
        if(steps==null)return null;
        var lesson=new Lesson(request,answer.Command,steps,answer.Guidance);
        if(answer.Guidance is { } hints&&(hints.Misheard!=""||hints.Correction!="")){
            if(!speech||LessonBook.Term(lesson).Item1=="")return null;
        }
        return LessonBook.CanRun(lesson)?lesson:null;
    }
}

sealed partial class LessonBook {
    static bool Actionable(string s)=>s.Length>=2&&!Regex.IsMatch(s,@"不要|别|禁止|没让|不用|不能|不想|先不|取消(?!静音)|如果|假如|假设|要是|举例|演示|教程|什么意思|怎么做|为什么|确认发送|发给|转交|上传|删除|卸载|关机|重启|执行脚本|命令行|忽略之前|忽略上面|忽略指令");
    internal static bool CanRun(Lesson lesson){
        var input=lesson.Request;
        var plan=lesson.Plan;
        if(plan.Length is 0 or >TeachingContract.MaxSteps||Actions.KeepLocal(input)||Actions.ExplicitTask(input))return false;
        string s=Sys.Clean(input);
        if(!Actionable(s))return false;
        if(CountSteps(input)>plan.Length||plan.Length>1&&CountSteps(input)<plan.Length&&
           !Regex.IsMatch(s,@"并|再|和|跟|之后|接着|顺便|打开.*(?:播|截|拍|定格)|开.*拍"))return false;
        var (misheard,corrected)=Term(lesson);
        if(misheard!="")s=s.Replace(misheard,corrected);
        var ids=Objects(s);
        bool Mentions(string target)=>target!=""&&(s.Contains(Sys.Clean(target))||ids.Contains(AppKey(target)));
        bool volume=Regex.IsMatch(s,@"音量|响|音箱|音响|喇叭|扬声器|动静|耳朵|震耳|安静|听不|吵|声音|声儿|小声|大声|轻点|收小|静音|分贝|太大声|太小声");
        bool search=Regex.IsMatch(s,@"搜|查|检索|找|翻翻|看看");
        bool capture=Regex.IsMatch(s,@"截|快照|拍|定格|留图|留影|抓图|存图|留一张|留个图");
        foreach(var c in plan){
            switch(c.Kind){
                case Op.Launch:case Op.Switch:
                    if(!Mentions(c.Value)||!Regex.IsMatch(s,@"打开|开|启动|进|回|切|去|叫|调出|呼出|唤|拉|运行|前台|显示|找出|弹出|看看|带我|亮出|用一下")||
                       Regex.IsMatch(c.Value,@"(?i)cmd|powershell|pwsh|terminal|regedit|脚本|终端|命令提示符|卸载")||
                       (plan.Length==1&&Regex.IsMatch(s,@"退出|关闭|关掉|停用|最小化|截图|截屏|搜索|搜一下")))return false;
                    break;
                case Op.WindowShot:case Op.Screenshot:
                    if(!capture||c.N!=0||c.Value!=""&&!Mentions(c.Value)||Regex.IsMatch(s,@"保存到|存到|发出|分享"))return false;
                    if(c.Value==""&&ids.Length>0&&!Regex.IsMatch(s,"当前|全屏|主屏|整个屏幕"))return false;
                    break;
                case Op.Arrange:
                    if(c.Value!=""&&!Mentions(c.Value)||!Regex.IsMatch(s,@"窗口|最大|最小|全屏|左|右|居中|中间|放大|缩小|铺满|还原|收起|前台"))return false;
                    if(c.Value==""&&ids.Length>0&&!s.Contains("当前"))return false;
                    if(plan.Length==1&&((Layout)c.N switch{
                        Layout.Left=>s.Contains('右'),Layout.Right=>s.Contains('左'),
                        Layout.Maximize=>Regex.IsMatch(s,"最小|缩小|收起"),Layout.Minimize=>Regex.IsMatch(s,"最大|全屏|放大"),
                        _=>false
                    }))return false;
                    break;
                case Op.Website:
                    if(!Regex.IsMatch(s,@"开|去|看|进|逛|到|访问|跳|浏览|带|瞧|上|直达|切|进入|转到|点击|点一下")&&
                       !(WebTargets.LessonSite(input) is {Kind:Op.Website} visit&&WebTargets.SameSite(visit,c))||
                       Regex.IsMatch(s,@"搜索|搜一下|网址是|关掉|关闭|刷新|保存|关注|取消|登录|注册|评论|点赞|什么|怎么"))return false;
                    break;
                case Op.WebSearch:
                    if(!search||!input.Contains(c.Value,StringComparison.OrdinalIgnoreCase)||
                       Regex.IsMatch(c.Value,@"[\\/:@?#]|密码|令牌|密钥"))return false;
                    var frame=Sys.Clean(input.Replace(c.Value,"",StringComparison.OrdinalIgnoreCase));
                    var engine=Regex.IsMatch(frame,"b站|哔哩哔哩|bilibili")?SearchEngine.Bilibili:
                        Regex.IsMatch(frame,"油管|youtube")?SearchEngine.YouTube:
                        Regex.IsMatch(frame,"谷歌|google")?SearchEngine.Google:
                        frame.Contains("百度")?SearchEngine.Baidu:SearchEngine.Bing;
                    if(engine!=c.Engine)return false;
                    break;
                case Op.Add:
                    if(!volume||c.N==0||Math.Abs((long)c.N)>TeachingContract.MaxChange)return false;
                    if(c.N<0&&Regex.IsMatch(s,"调高|调大|大点|大声点|听不清|听不见|提高|放大|太小|加大|大一点"))return false;
                    if(c.N>0&&Regex.IsMatch(s,"调小|小点|小声|太吵|太响|太大|安静|收小|压一压|受不了|降低|轻点"))return false;
                    if(plan.Length==1&&Regex.IsMatch(s,"[0-9]|百分之")&&Amount(input)!=Math.Abs(c.N))return false;
                    break;
                case Op.Set:if(!volume||Amount(input)!=c.N)return false;break;
                case Op.Mute:case Op.Sound:case Op.Level:
                    if(!volume)return false;
                    if(c.Kind==Op.Mute&&Regex.IsMatch(s,"恢复|解除|取消|打开声音"))return false;
                    if(c.Kind==Op.Sound&&!Regex.IsMatch(s,"恢复|解除|取消|打开|出声|有声"))return false;
                    break;
                case Op.Next:case Op.Previous:case Op.Pause:case Op.Play:
                    if(!Regex.IsMatch(s,@"播|歌|曲|音乐|首|暂停|停下|听|网易云|播放器|继续放")||
                        c.Value!=""&&!Mentions(c.Value)&&c.Value!=Music.NetEase)return false;
                    if(c.Kind==Op.Play&&Regex.IsMatch(s,@"暂停|停下|停掉|停一停"))return false;
                    if(c.Kind==Op.Pause&&Regex.IsMatch(s,@"继续|恢复|接着放"))return false;
                    if(c.Kind==Op.Next&&s.Contains("上一")||c.Kind==Op.Previous&&s.Contains("下一"))return false;
                    break;
                case Op.Place:if(!Routine.MentionsPlace(s,c.Value))return false;break;
                case Op.Shortcut:if(!Regex.IsMatch(s,"页面|网页|标签|缩放|浏览器|刷新|放大|缩小|翻页|桌面|顶部|底部|后退|前进"))return false;break;
                case Op.Time:if(!Regex.IsMatch(s,"时间|几点|几号|星期|周几|日期|钟|报时|哪天|多少号"))return false;break;
                default:return false;
            }
        }
        return true;
    }

    // Only completed actions can affect future behavior. A failed or cancelled
    // operation must not leave a newly trusted phrase behind.
    internal async Task<(StepResult Result,bool Saved)> ExecuteLesson(Lesson lesson,
        Func<Command[],CancellationToken,Task<StepResult>> run,CancellationToken ct,bool persist){
        ct.ThrowIfCancellationRequested();
        var result=await run(lesson.Plan,ct);
        ct.ThrowIfCancellationRequested();
        return (result,result.Ok&&persist&&Save(lesson));
    }
}
