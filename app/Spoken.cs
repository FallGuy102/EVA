namespace Luma;

// Keep pronunciation hints out of typed requests, addresses and arbitrary file paths.
static class Spoken {
    static readonly Lazy<Dictionary<string,string>> Names=new(()=>{
        var terms=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string word in new[]{"Codex","GitHub","ChatGPT","YouTube","Blender","Steam","Chrome","VS Code","Visual Studio Code","Discord","Spotify","WeChat","Unreal Engine","Unity","Twitch"})terms[Sys.Clean(word)]=word;
        try{
            var projects=JsonSerializer.Deserialize<Project[]>(File.ReadAllText(Path.Combine(Sys.Home,"projects.json")));
            foreach(var p in projects??[]){
                foreach(string alias in p.aliases.Append(p.name))
                    if(Regex.IsMatch(alias,@"^[A-Za-z][A-Za-z0-9 ]{3,}$"))terms.TryAdd(Sys.Clean(alias),Sys.Clean(alias)==Sys.Clean(p.name)?p.name:alias);
            }
        }catch{}
        return terms;
    });
    static readonly Dictionary<string,string> HeardAs=new(){
        ["gitup"]="GitHub",["githab"]="GitHub",["steem"]="Steam"
    };
    internal static int Distance(string a,string b){
        var row=Enumerable.Range(0,b.Length+1).ToArray();
        for(int i=1;i<=a.Length;i++){
            int old=row[0];row[0]=i;
            for(int j=1;j<=b.Length;j++){
                int tmp=row[j];row[j]=Math.Min(old+(a[i-1]==b[j-1]?0:1),Math.Min(tmp,row[j-1])+1);old=tmp;
            }
        }
        return row[b.Length];
    }
    // Do not let a path, app name or other context before the call bias the command.
    public static bool Read(string input,out string body){
        bool woke=DotWake.Wake(input,out var tail);
        body=Normalize(tail);
        return woke;
    }
    public static string Normalize(string input){
        string s=Actions.Fix(input.Trim().TrimEnd('。','！','？','，','.',',','?','!'));
        s=Regex.Replace(s,@"(搜(?:索|一搜)?(?:一下|下)?[\s，,:：]*)[“「『](.*)[”」』]$","$1$2");
        s=Regex.Replace(s,@"(搜(?:索|一搜)?(?:一下|下)?[\s，,:：]*)[哔比必皮霹][哩里利丽雳][哔比必皮霹哩里利丽雳]{2,6}$","$1哔哩哔哩");
        if(s.Contains('.')||s.Contains("直播")||s.Contains("频道"))return s;
        if(!Regex.IsMatch(s,@"^(?:确认|确定|不|别|禁止|请勿|如果|假如)|[\\/:@#]"))s=SpeechContext.Agent(s);
        if(SpeechContext.Literal(s))return s;
        const RegexOptions ic=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        s=Regex.Replace(s,@"^(?:(?:eva|伊娃)[，, ]*)?(?:你好[，, ]*)?(打开|启动|切换到|切回|帮我打开|帮我启动)\s*(斯蒂姆|史蒂姆|斯提姆)$",m=>m.Value.Replace(m.Groups[2].Value,"Steam"),ic);
        s=Regex.Replace(s,@"(?<![A-Za-z])[A-Za-z][A-Za-z0-9]*(?: +[A-Za-z0-9]+)*(?![A-Za-z])",m=>{
            string key=Sys.Clean(m.Value);
            if(Names.Value.TryGetValue(key,out var name))return name;
            if(key.Length<4||key.Length>26)return m.Value;
            string before=s[..m.Index];
            bool app=Regex.IsMatch(before,@"打开|启动|切|回到|访问|调出|唤起|进入|运行|看一下|用|让|给|叫");
            bool task=Regex.IsMatch(s,@"检查|修改|继续|项目|修复|开发|优化|改|游戏|会话|换成|那个|界面|传送带|选|发到|交给");
            if(!app&&!task)return m.Value;
            if(HeardAs.TryGetValue(key,out var term))return term;
            // Only choose a unique, nearby known term. Short words are especially error-prone.
            var hits=Names.Value.Where(p=>p.Key!="codex"&&p.Key.Length>=5&&Math.Abs(key.Length-p.Key.Length)<=2
                &&(key[0]==p.Key[0]||key.Skip(1).SequenceEqual(p.Key.Skip(1)))
                &&Distance(key,p.Key)<=(p.Key.Length>=7?2:1)).Select(p=>p.Value).Distinct().Take(2).ToList();
            return hits.Count==1?hits[0]:m.Value;
        },ic);
        return s;
    }
}
