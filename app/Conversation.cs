namespace Luma;
enum AnswerKind { Cancel, Reselect, Send, Stop, Open, Matches, Repeat }
record Answer(AnswerKind Kind, List<Chat>? Matches=null);

static class Conversation {
    static string Short(string text,int n) {
        string normal=Regex.Replace(text,@"https?://\S+|\S*[/\\]\S*|[\r\n\t]+"," ").Trim();
        return Regex.Replace(normal,@"[，。？！,?!].*$","").Trim().Clip(n);
    }
    static string Topic(Chat c)=>Short(c.Title,14) is {Length:>0} title?title:"最近会话";
    static string Date(Chat c)=>DateTimeOffset.FromUnixTimeSeconds(c.When).LocalDateTime.ToString("M月d日H点mm分");
    public static string Confirm(Chat c,IEnumerable<Chat> list) {
        bool duplicate=list.Any(x=>x.Id!=c.Id&&x.Project==c.Project&&Topic(x)==Topic(c));
        string suffix=duplicate?"，"+Date(c):"";
        return $"发到 {Short(c.Project,18)} 的「{Topic(c)}」{suffix}吗？请说“确认发送”或“取消”。";
    }
    public static string Ask(IReadOnlyList<Chat> items) {
        if(items.Count==0)return "没找到匹配的会话。你想交给哪个项目？";
        if(items.Count==1)return "你指的是「"+Topic(items[0])+"」吗？可以说“选第一个”。";
        var a=items[0];var b=items[1];
        bool sameProject=a.Project==b.Project;
        bool duplicate=sameProject&&Topic(a)==Topic(b);
        string Label(Chat c)=>duplicate?Date(c):sameProject?Topic(c):Short(c.Project,14)+" · "+Topic(c).Clip(8);
        var start=sameProject?Short(a.Project,15)+" 里，":"";
        return $"{start}你指的是「{Label(a)}」还是「{Label(b)}」？请说选第几个。";
    }
    public static Answer Interpret(string input,IReadOnlyList<Chat> shown,IReadOnlyList<Chat> all, ThreadIndex index){
        string key=Sys.Clean(Spoken.Normalize(input)).TrimEnd('.','吧','啊','呀');
        if(key is "停止监听" or "关闭麦克风" or "闭麦")return new(AnswerKind.Stop);
        if(Regex.IsMatch(key,@"取消|算了|别发|不发|不[要用]发|不要转|不用转|先停|撤销|^不用了?$|别转|暂停"))return new(AnswerKind.Cancel);
        if(key is "确认发送" or "确认转交" or "确认转交给codex" or "确定发送" or "确认发给codex")return new(AnswerKind.Send);
        if(key is "打开面板" or "展开" or "看列表" or "更多" or "打开列表")return new(AnswerKind.Open);
        if(Regex.IsMatch(key,@"^(不是|不选|不要|别选)(?:第|这|那|[一二三四五六七八九])"))return new(AnswerKind.Reselect);
        key=Regex.Replace(key,@"^(?:不对|我说的是|我是说|我要的是|我要|那就|就|请|麻烦|帮我|改为|改成|换成|换到|切到|选中|选择|选|用|发给|转到|发到|换|交给)+","");
        if(key is "" or "重选" or "不" or "重新选" or "另一个" or "换一个" or "都不对" or "都不是")return new(AnswerKind.Reselect);
        var n=Regex.Match(key,@"^第?([一二两三四五六七八九十1-9]|10)(?:个|条|项)?(?:会话|任务|项目)?$");
        if(n.Success){
            int i=Actions.Number(n.Groups[1].Value)-1;
            return i>=0&&i<shown.Count?new(AnswerKind.Matches,[shown[i]]):new(AnswerKind.Repeat);
        }
        if(Regex.IsMatch(key,@"发送|转交|确认|确定|^不|^没|^别|^不要|或者|还是"))return new(AnswerKind.Repeat);
        key=Regex.Replace(key,@"(?:的|那个|那一个|这个|项目|会话|任务|里面|里的|里|那条|那个会话)+$","");
        if(key.Length<2)return new(AnswerKind.Repeat);
        // Only resolve homophones inside the project picker, and never override a real match.
        if(key is "夜视" or "夜时" or "夜石" && !all.Any(c=>Sys.Clean(c.Caption).Contains(key))&&index.Hints("夜市").Any())
            key="夜市";
        var projects=index.Hints(key).ToArray();
        var pool=projects.Length>0?all.Where(c=>projects.Any(p=>p.name==c.Project)).ToList():shown.ToList();
        string topic=key;
        foreach(var p in projects)
            foreach(string alias in p.aliases.Append(p.name).Select(Sys.Clean).Where(a=>a.Length>=2).OrderByDescending(a=>a.Length))
                topic=topic.Replace(alias,"");
        topic=Regex.Replace(topic,@"^(?:那条|里的|里|那个|的|项目)+","");
        if(topic.Length>=2){
            bool Match(Chat c)=>Sys.Clean(c.Title).Contains(topic)||Sys.Clean(c.Project)==topic;
            var found=pool.Where(Match).ToList();
            if(found.Count==0&&projects.Length==0)found=all.Where(Match).ToList();
            if(found.Count==0)found=pool.Where(c=>Sys.Clean(c.Preview+" "+c.More).Contains(topic)).ToList();
            pool=found;
        }else if(projects.Length==0)return new(AnswerKind.Repeat);
        return pool.Count>0?new(AnswerKind.Matches,pool):new(AnswerKind.Repeat);
    }
}
