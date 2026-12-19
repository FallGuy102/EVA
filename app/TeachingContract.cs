namespace Luma;

// Both the router and the local compiler use this allowlist. Templates are
// public examples of the grammar, never names from personal app inventory.
static class TeachingContract {
    public const int MaxSteps=5,MaxChange=20,MaxLevel=100,MaxText=320;
    public static readonly string[] Shortcuts=["新建标签页","刷新网页","恢复标签页","网页全屏","放大网页","缩小网页","重置缩放","网页后退","网页前进","下个标签页","上个标签页","向下翻页","向上翻页","显示桌面","回到顶部","移到底部"];
    public static readonly Dictionary<Op,string> Forms=new(){
        [Op.Time]="现在几点 / 今天几号",[Op.Level]="现在音量是多少",[Op.Set]="把音量调到百分之三十",
        [Op.Add]="调大音量 / 调小音量",[Op.Mute]="静音",[Op.Sound]="取消静音",
        [Op.Launch]="打开应用名",[Op.Switch]="切回应用名",[Op.Website]="打开站名 / 用浏览器名打开平台上的账号直播间",
        [Op.WebSearch]="在平台搜索原关键词",[Op.Screenshot]="截图",[Op.WindowShot]="截取应用名窗口",
        [Op.Arrange]="把应用名窗口最大化、最小化、靠左、靠右、居中或恢复",[Op.Place]="打开文件夹名或设置项",
        [Op.Shortcut]=string.Join("、",Shortcuts),[Op.Play]="播放音乐",[Op.Pause]="暂停音乐",
        [Op.Next]="下一首",[Op.Previous]="上一首"
    };
    public static readonly object Grammar=new{
        maxSteps=MaxSteps,separator="然后",maxCommandChars=MaxText,volumeRange=new[]{0,MaxLevel},maxVolumeDelta=MaxChange,
        learnable=Forms.Values.ToArray(),
        limits="只可使用上述操作。网站或频道需本机可解析，浏览器、平台、账号和数值从本句取。搜索保留完整关键词。未知账号或地址先问缺项。截图不含保存路径或发送。不支持任意坐标点击、任意按键、命令行、安装、删除、发消息和创建新功能。"
    };

    // Do not infer a direction, account, private shortcut or app from history.
    // These are candidates, not an instruction to choose one at all costs.
    static IEnumerable<string> Candidates(string request,string[] sites,string[] apps,string[] places){
        foreach(var site in sites)yield return site;
        string s=Sys.Clean(request);
        bool capture=Regex.IsMatch(s,"截|快照|拍|定格|留图|留影|抓图|存图|留一张|留个图");
        foreach(var app in apps){
            if(capture){
                string shot="截取"+app+"窗口";
                yield return Regex.IsMatch(s,"先开|打开|启动")?"打开"+app+"然后"+shot:shot;
                continue;
            }
            if(Regex.IsMatch(s,"最大|最小|靠左|靠右|居中|还原|铺满|收起")){
                foreach(string mode in new[]{"最大化","最小化","靠左","靠右","居中","还原"})
                    if(s.Contains(mode))yield return "把"+app+"窗口"+mode;
            }else if(Regex.IsMatch(s,"切回|切换到|切到|回到"))yield return "切回"+app;
            else if(sites.Length==0&&Regex.IsMatch(s,"打开|启动|唤起|叫出|调出|运行"))yield return "打开"+app;
        }
        foreach(var place in places)if(Regex.IsMatch(s,"打开|进|调出|去"))yield return "打开"+place;
        if(Regex.IsMatch(s,"音量|声音|喇叭|音响|音箱|动静|耳朵|响|吵|小声|大声|听不|静音")){
            if(Regex.IsMatch(s,"取消静音|解除静音|恢复声音"))yield return "取消静音";
            else if(s.Contains("静音"))yield return "静音";
            else if(Regex.IsMatch(s,"调到|调成|设为|改到|百分之")&&LessonBook.Amount(request) is >=0 and <=MaxLevel)
                yield return "把音量调到"+LessonBook.Amount(request);
            else if(Regex.IsMatch(s,"太吵|太响|太大|调低|小点|小声|收小|压一压|受不了|轻点"))yield return "调小音量";
            else if(Regex.IsMatch(s,"太小|调高|大点|大声点|听不清|听不见"))yield return "调大音量";
            else if(Regex.IsMatch(s,"多少|多大"))yield return "现在音量是多少";
        }
    }
    public static string[] Checked(Actions? actions,string request,bool speech,VoiceReading? candidate,
        string[] sites,string[] apps,string[] places){
        if(actions==null||Actions.KeepLocal(request)||Actions.ExplicitTask(request))return [];
        if(candidate?.Suggestion is {} fix){
            var advice=new Advice("teach",0,candidate.Text,"",new([], "",fix.Heard,fix.Intended));
            return actions.FromAdvice(request,advice,speech,candidate)!=null?[candidate.Text]:[];
        }
        return Candidates(request,sites,apps,places).Distinct()
            .Where(s=>actions.FromAdvice(request,new("teach",0,s,""),speech)!=null).Take(5).ToArray();
    }
    public static string Explain(Actions a,string request,Advice failed,bool speech){
        var parts=failed.Command.Split("然后",StringSplitOptions.TrimEntries);
        if(parts.Length>MaxSteps||parts.Any(x=>x.Length==0))return "步骤过多或出现空步骤，不能丢弃任何动作。";
        if(WebTargets.LessonSite(request) is {Kind:Op.Website})return "访问目标或浏览器未匹配。按 verified 中的浏览器、平台和账号生成单步访问，禁止换成搜索。";
        var plan=a.LessonPlan(request,failed.Command);
        if(plan==null)return "本机无法编译此句式，或步骤、应用、平台、数字与原话不符。改用本轮支持的等价句式。";
        if(failed.Guidance is {} g&&(g.Misheard!=""||g.Correction!="")&&
            (!speech||LessonBook.Term(new(request,failed.Command,plan,g)).Item1==""))
            return "纠音证据不足。文字输入和非近音词不允许替换，保持原名。";
        return "原话无法证实操作类型、方向、数量或全部步骤。保留完整原意，缺参数时提具体问题。";
    }
}
