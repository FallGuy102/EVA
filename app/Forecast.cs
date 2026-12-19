namespace Luma;

// Only direct forecast questions. Project work and explicit searches keep
// their own routing. A location can be supplied in this turn or the next.
sealed record Forecast(string Place,string When,string Topic){
    internal const string AskCity="你想查哪个城市的天气？";
    internal string Query(string place)=>place+" "+When+Topic;
    internal Command Command=>Place==""?new(Op.Clarify,AskCity):new(Op.WebSearch,Query(Place));
    const string Day=@"(?:大后天|后天|明天|今天|明早|明晚|今晚|今早|现在|[本这下]周[一二三四五六日天末]?|周[一二三四五六日天末]|未来[一二三四五六七八九十\d]+天|星期[一二三四五六日天])(?:上午|中午|下午|晚上|早上|夜里|白天)?";
    static readonly Regex TopicEnd=new(
        @"(?:(?<weather>天气(?:预报|情况)?)(?:怎么样|怎样|如何|好不好|好吗|好么)?|(?<temp>气温)(?:是多少度?|多少度?|怎么样|如何|有多高)?|(?:天气)?(?:会不会|会|要不要|要|有没有|有)?(?<rain>下雨|降雨|下雪|降雪)(?:吗|么)?)$",
        RegexOptions.NonBacktracking);
    static readonly Regex Request=new(
        @"^(?:(?:请你|请|麻烦你|麻烦|能不能|可不可以|你能|帮忙|帮我|给我|我想要|我想|我想知道|想知道|告诉我|看一下|看下|看看|查一下|查下|查询一下|查询|查查|查|了解一下|了解|知道)[，,、 ]*)+",
        RegexOptions.NonBacktracking);
    static string Trim(string text)=>text.Trim().Trim('，',',','、','。','！','？','.','?','!','吧','呢','呀','啊',' ').TrimEnd('的').Trim();
    static bool Location(string place){
        if(!Regex.IsMatch(place,@"^\p{L}[\p{L} ·-]{0,30}$")||Actions.KeepLocal(place))return false;
        // A reply is sent to a web search engine. Reject instructions,
        // negations and unrelated conversation instead of using them as cities.
        return !Regex.IsMatch(place,@"取消|别查|停下|算了|不用|不要|确认|发送|随便|不知|不对|不是|搜|查|打开|启动|转交|播放|切换|暂停|截图|截屏|音量|关机|静音|关闭|天气|气温|下雨|下雪|codex|项目|代码|游戏|模型|场景|界面|设计|开发|分析|研究|比较|对比|解释|翻译|总结|调研|实现|优化|修改|模拟|设置|程序|脚本|功能|系统|特效|预报|预测|网页|浏览器|谷歌|百度|必应|然后|顺便|并且|如果|假如|假设|为什么|怎么|知道|什么|哪个|哪里|告诉|帮我|发给|联网|上网|隐私|^(?:好|嗯|是|行|不|对|第.个)$|^(?:别|不|请|说|做|写|把|将|让|给|用|我|你|他|她|能否|是否|能不能|可不可以)",RegexOptions.IgnoreCase)
            &&!Regex.IsMatch(place,Day);
    }
    internal static Forecast? Parse(string input){
        if(input.Length>90||!Regex.IsMatch(input,"天气|气温|下雨|降雨|下雪|降雪")||
            Actions.ExplicitTask(input)||Actions.KeepLocal(input))return null;
        DotWake.Split(input,out var body);
        string text=Trim(body);
        var ending=TopicEnd.Match(text);
        if(!ending.Success)return null;
        string head=Trim(Request.Replace(text[..ending.Index],""));
        string when=Regex.Match(head,"^"+Day+"|"+Day+"$").Value;
        if(when!="")head=Trim(head.StartsWith(when,StringComparison.Ordinal)?head[when.Length..]:head[..^when.Length]);
        if(head.StartsWith('在'))head=Trim(head[1..]);
        if(head is "这里" or "这边" or "当地" or "本地" or "我这里" or "我这边" or "附近")head="";
        if(head!=""&&!Location(head))return null;
        string topic=ending.Groups["weather"].Success?"天气预报":
            ending.Groups["temp"].Success?"气温":ending.Groups["rain"].Value+"预报";
        return new(head,when,topic);
    }
    internal static string FollowUp(string previous,string question,string reply){
        if(!Regex.IsMatch(question,"城市|地区|地点|哪里|哪儿|位置")||Actions.ExplicitTask(reply)||Actions.KeepLocal(reply)||
            Parse(previous) is not {Place:""} request)return "";
        var place=Trim(Regex.Replace(Trim(reply),
            @"^(?:我想查|我想看|我想知道|我在|帮我查一下|帮我查|查一下|查查|城市是|我是说|就是|是在|在|是)[，, ]*",""));
        return Location(place)?request.Query(place):"";
    }
}
