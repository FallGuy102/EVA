namespace Luma;
record Project(string name,string root,string[] aliases);
record Chat(string Id,string Title,string Folder,string Preview,long When,string Project,bool Busy=false){
    public string More="";
    public string Caption=>Project+"  ·  "+(Title.Length>0?Title:Preview).Clip(35);
    public string Detail=>DateTimeOffset.FromUnixTimeSeconds(When).LocalDateTime.ToString("MM/dd HH:mm")+"    "+(Busy?"进行中  ":"")+Regex.Replace(Preview,@"\s+"," ").Clip(55);
}
record Pick(Chat Thread,int Score);
sealed class AppRpc: IDisposable {
    readonly Process p;
    int id;
    public AppRpc(bool routing=false) {
        var psi=Sys.Info(Sys.Codex,"app-server","--listen","stdio://");
        if(routing){
            psi.WorkingDirectory=DotRouter.Home;
            foreach(string feature in new[]{"apps","plugins","unified_exec","shell_tool","multi_agent"}){
                psi.ArgumentList.Add("--disable");psi.ArgumentList.Add(feature);
            }
            psi.ArgumentList.Add("-c");psi.ArgumentList.Add("web_search=\"disabled\"");
        }
        p=Process.Start(psi)!; p.ErrorDataReceived+=(_,_)=>{};p.BeginErrorReadLine();
    }
    public async Task Initialize(CancellationToken ct) {
        await Call("initialize",new {clientInfo=new{name="luma_desktop",title="EVA",version="1.0"},capabilities=new{experimentalApi=true}},ct);
        await p.StandardInput.WriteLineAsync("{\"method\":\"initialized\",\"params\":{}}");
    }
    public async Task<JsonElement> Call(string method,object args,CancellationToken cancel) {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(18));
        int tag=++id;
        await p.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new{jsonrpc="2.0",id=tag,method,@params=args}));
        while(await p.StandardOutput.ReadLineAsync(limit.Token) is string s) {
            if(!s.StartsWith('{'))continue;
            using var doc=JsonDocument.Parse(s);var root=doc.RootElement;
            if(!root.TryGetProperty("id",out var key)||key.ToString()!=tag.ToString())continue;
            if(root.TryGetProperty("error",out var err))throw new IOException(err.Str("message").Clip(150));
            return root.GetProperty("result").Clone();
        }
        throw new IOException("Codex 连接已结束，请检查登录");
    }
    public async Task<string> FinalMessage(string thread,string turn,CancellationToken cancel){
        string result="";
        while(await p.StandardOutput.ReadLineAsync(cancel) is string s){
            if(!s.StartsWith('{'))continue;
            using var doc=JsonDocument.Parse(s);var root=doc.RootElement;
            if(!root.TryGetProperty("params",out var e)||e.Str("threadId")!=thread)continue;
            if(root.TryGetProperty("id",out _))throw new IOException("分流请求了额外权限，已停止");
            if(root.Str("method")=="item/completed"&&e.Str("turnId")==turn){
                var item=e.GetProperty("item");
                if(item.Str("type")=="agentMessage")result=item.Str("text");
            }
            if(root.Str("method")!="turn/completed")continue;
            var t=e.GetProperty("turn");
            if(t.Str("id")!=turn)continue;
            if(t.Str("status")!="completed"||result=="")throw new IOException("没有收到分流结果 "+(t.TryGetProperty("error",out var err)?err.Str("message").Clip(100):""));
            return result;
        }
        throw new IOException("分流会话断开");
    }
    public void Dispose(){try{p.StandardInput.Close();if(!p.WaitForExit(350))Sys.Stop(p);}catch{Sys.Stop(p);}p.Dispose();}
}

sealed class ThreadIndex:IDisposable {
    readonly SemaphoreSlim guard=new(1,1);
    readonly CancellationTokenSource life=new();
    readonly Brain brain;
    volatile AppRpc? client;
    public bool Connected=>client!=null;
    public volatile string AccountStatus="Codex · 等待连接";
    internal static async Task<bool> SignedIn(AppRpc rpc,CancellationToken ct){
        var result=await rpc.Call("account/read",new{refreshToken=false},ct);
        return result.TryGetProperty("account",out var account)&&account.ValueKind==JsonValueKind.Object;
    }
    DateTime refreshed;
    public string LastError="";
    public int TailsRead;
    public List<Chat> Chats=new();
    public Project[] Roots;
    readonly Project[] configured;
    public ThreadIndex(Brain b) {
        brain=b;
        try { Roots=JsonSerializer.Deserialize<Project[]>(File.ReadAllText(Path.Combine(Sys.Home,"projects.json")))??[]; }
        catch{Roots=[];}
        configured=Roots;
    }
    static string Norm(string p)=>p.Replace(@"\\?\", "").TrimEnd('\\','/').ToLowerInvariant();
    Project? MatchPath(string p)=>configured.Where(r=>Norm(p)==Norm(r.root)||Norm(p).StartsWith(Norm(r.root)+"\\")).OrderByDescending(r=>r.root.Length).FirstOrDefault();
    Chat? Parse(JsonElement t) {
        string id=t.Str("id"),folder=t.Str("cwd").Replace(@"\\?\",""),title=t.Str("name"),preview=t.Str("preview");
        if(Norm(folder)==Norm(DotRouter.Home)||title is DotRouter.Name or DotRouter.LegacyName||!Guid.TryParse(id,out _)||t.Str("parentThreadId")!=""||t.Str("attachedToThreadId")!=""||t.Str("agentRole")!=""||folder==""||
           (t.TryGetProperty("canAcceptDirectInput",out var can)&&can.ValueKind==JsonValueKind.False)||
           (t.TryGetProperty("ephemeral",out var ep)&&ep.ValueKind==JsonValueKind.True)||!Directory.Exists(folder))return null;
        var project=MatchPath(folder)?.name??Path.GetFileName(folder);
        var busy=t.TryGetProperty("status",out var st)&&st.Str("type")=="active";
        return new(id,title,folder,preview.Clip(400),t.GetProperty("updatedAt").GetInt64(),project,busy);
    }
    async Task<AppRpc> Client(CancellationToken ct) {
        if(client==null){client=new AppRpc();await client.Initialize(ct);}
        return client;
    }
    void Reset(){Interlocked.Exchange(ref client,null)?.Dispose();refreshed=default;}
    public async Task Disconnect(){
        // Only release our private stdio bridge, never the user's Codex app.
        await guard.WaitAsync().ConfigureAwait(false);
        try{Reset();AccountStatus="Codex · 休眠";}finally{guard.Release();}
    }
    public async Task Refresh(bool force=false) {
        await guard.WaitAsync(life.Token);
        try{
            if(!force && DateTime.Now-refreshed<TimeSpan.FromSeconds(55))return;
            var rpc=await Client(life.Token);
            if(!await SignedIn(rpc,life.Token))throw new IOException("请先登录 Codex");
            var all=new List<Chat>();string? cursor=null;
            for(int i=0;i<8;i++){
                var list=await rpc.Call("thread/list",new{archived=false,limit=100,cursor,currentAccountOnly=true,sortKey="updated_at"},life.Token);
                foreach(var item in list.GetProperty("data").EnumerateArray())if(Parse(item) is Chat c)all.Add(c);
                cursor=list.Str("nextCursor");if(cursor=="")break;
            }
            Chats=all.DistinctBy(c=>c.Id).ToList();
            Roots=configured.Concat(Chats.Where(c=>MatchPath(c.Folder)==null&&c.Project.Length>1).DistinctBy(c=>Norm(c.Folder)).Select(c=>new Project(c.Project,c.Folder,[]))).ToArray();
            refreshed=DateTime.Now;LastError="";AccountStatus="Codex · 已连接";
        }catch(Exception e){AccountStatus=e is FileNotFoundException?"Codex · 未找到 CLI":e.Message=="请先登录 Codex"?"Codex · 请登录":"Codex · 连接失败";LastError=e.Message;Chats=[];Roots=configured;Reset();}finally{guard.Release();}
    }
    async Task Recent(IEnumerable<Chat> choices,CancellationToken token){
        await guard.WaitAsync(token);
        try {
            var rpc=await Client(token);
            foreach(var c in choices.Where(c=>c.More=="").Take(10)){
                token.ThrowIfCancellationRequested();
                try{
                    var turns=await rpc.Call("thread/turns/list",new {threadId=c.Id,limit=4,itemsView="summary",sortDirection="desc"},token);
                    List<string> prompts=new();
                    foreach(var turn in turns.GetProperty("data").EnumerateArray())
                        foreach(var item in turn.GetProperty("items").EnumerateArray())
                            if(item.Str("type")=="userMessage"&&item.TryGetProperty("content",out var items))
                                foreach(var input in items.EnumerateArray())if(input.Str("type")=="text")prompts.Add(input.Str("text").Clip(180));
                    c.More=string.Join(" ",prompts);if(c.More.Length>0)TailsRead++;
                } catch(IOException){break;}
                catch(KeyNotFoundException){break;}
            }
        }finally{guard.Release();}
    }
    public IEnumerable<Project> Hints(string request){
        string key=Sys.Clean(request);
        return Roots.Where(p=>p.aliases.Append(p.name).Append(Path.GetFileName(p.root)).Any(alias=>alias.Length>=2&&key.Contains(Sys.Clean(alias))));
    }
    static IEnumerable<string> Features(string req){
        string s=Regex.Replace(Sys.Clean(req),@"帮我|继续|交给|发给|转给|让|codex|扣带克斯|请|一下|之前|上次|看看|怎么|这个|那个|的|项目"," ");
        return Regex.Matches(s,@"[a-z0-9]{2,}|[\u4e00-\u9fff]{2,}").Cast<Match>()
          .SelectMany(m=>char.IsAscii(m.Value[0])?new[]{m.Value}.AsEnumerable():Enumerable.Range(0,m.Length-1).Select(i=>m.Value.Substring(i,2))).Distinct();
    }
    public List<Pick> Rank(string query,IEnumerable<Chat> source) {
        var names=Hints(query).Select(p=>p.name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var words=Features(query).ToArray();
        return source.Where(c=>names.Count==0||names.Contains(c.Project)).Select(c=>{
            string title=Sys.Clean(c.Title),body=Sys.Clean(c.Preview+" "+c.More);
            int score=words.Sum(k=>(title.Contains(k)?8:0)+(body.Contains(k)?4:0)+(Sys.Clean(c.Project).Contains(k)?3:0));
            return new Pick(c,score);
        }).OrderByDescending(x=>x.Score).ThenByDescending(x=>x.Thread.Busy).ThenByDescending(x=>x.Thread.When).ToList();
    }
    public async Task<List<Pick>> Search(string request,CancellationToken ct,bool rerank=true){
        await Refresh();ct.ThrowIfCancellationRequested();
        var shortlist=Rank(request,Chats);
        if(shortlist.Count==0)return [];
        using var soft=CancellationTokenSource.CreateLinkedTokenSource(ct);
        soft.CancelAfter(4400);
        try {await Recent(shortlist.Select(x=>x.Thread),soft.Token);}catch(Exception) when(!ct.IsCancellationRequested){}
        var results=Rank(request,Chats);
        if(rerank&&results.Count>=2&&(brain.Ready||brain.OnDemand)) {
            var first=results.Take(5).ToList();
            var prompt="请求="+request.Clip(240)+"\n"+string.Join("\n",first.Select((p,i)=>$"{i+1} {p.Thread.Caption} {p.Thread.Preview.Clip(55)} {p.Thread.More.Clip(110)}"));
            var id=await brain.Choose("根据语义选最匹配用户请求的一条已有开发会话，考虑工程名、标题、近期内容，无匹配返回0",prompt,Enumerable.Range(0,first.Count+1).Select(i=>i.ToString()).ToArray(),ct);
            if(int.TryParse(id,out var n)&&n>=2&&n<=first.Count&&first[n-1].Score+8>=first[0].Score){
                results.RemoveAt(n-1);results.Insert(0,first[n-1]);
            }
        }
        return results;
    }
    public static ProcessStartInfo QueueArgs(string exe,Chat c,string message) {
        if(!Guid.TryParseExact(c.Id,"D",out _)||string.IsNullOrWhiteSpace(message)||message.Length>3000)throw new ArgumentException("请核对会话和输入");
        var p=Sys.Info(exe,"queue","--thread",c.Id,"--message",message.Trim(),"--resume");
        p.WorkingDirectory=c.Folder;
        return p;
    }
    public async Task<string> Queue(Chat c,string request,CancellationToken ct) {
        await guard.WaitAsync(ct);
        try{
            var rpc=await Client(ct);
            var list=await rpc.Call("thread/list",new{archived=false,currentAccountOnly=true,includedThreadIds=new[]{c.Id},limit=1},ct);
            if(!list.GetProperty("data").EnumerateArray().Any(t=>Parse(t) is Chat check&&check.Id==c.Id&&Norm(check.Folder)==Norm(c.Folder)))
                return "原会话已不可用，未发送";
            ct.ThrowIfCancellationRequested();
            var r=await Sys.Run(QueueArgs(Sys.Codex,c,request),28,ct);
            if(r.Exit!=0)return "未确认入队，请先检查 Codex 中的原会话";
            if(Regex.IsMatch(r.Output+" "+r.Error,"failed to resume|could not resume|not resumed|未能恢复|unable to resume|warning:|queued but",RegexOptions.IgnoreCase))return "已排队，请在 Codex 打开原会话确认运行状态";
            return "已提交到原会话 · "+c.Caption;
        }finally{guard.Release();}
    }
    public void Dispose(){life.Cancel();Reset();}
}
