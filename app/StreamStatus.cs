using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

namespace Luma;

sealed record StreamKey(string Id,string Secret);
enum Broadcast { Online, Offline, Unknown, NeedsSetup, Denied }
sealed record StreamAnswer(string Platform,Broadcast State);
sealed class StreamStatus {
    static readonly byte[] purpose="EVA.stream.app.v1"u8.ToArray();
    static readonly HttpClient http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
    readonly Dictionary<string,(string Token,DateTime Until)> leases=new();
    static string KeyFile(string platform)=>Path.Combine(Sys.Home,"preferences",platform switch{"kick"=>"kick.bin","twitch"=>"twitch.bin",_=>throw new ArgumentException()});
    static string Env(string platform,string key)=>Environment.GetEnvironmentVariable("EVA_"+platform.ToUpperInvariant()+"_"+key)?.Trim()??"";
    public static bool Configured(string p)=>File.Exists(KeyFile(p))||Env(p,"CLIENT_ID")!=""&&Env(p,"CLIENT_SECRET")!=""||
        Env(p,"ACCESS_TOKEN")!=""&&(p=="kick"||Env(p,"CLIENT_ID")!="");
    internal void Update(string p,string id,string secret,bool clear=false){
        string path=KeyFile(p);
        if(clear){File.Delete(path);leases.Remove(p);return;}
        if(!Regex.IsMatch(id,@"^[a-zA-Z0-9._-]{4,150}$")||!Regex.IsMatch(secret,@"^[!-~]{6,512}$"))throw new ArgumentException();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] raw=JsonSerializer.SerializeToUtf8Bytes(new StreamKey(id,secret));
        try{
            var data=ProtectedData.Protect(raw,purpose,DataProtectionScope.CurrentUser);
            File.WriteAllBytes(path+".new",data);File.Move(path+".new",path,true);leases.Remove(p);
        }finally{CryptographicOperations.ZeroMemory(raw);}
    }
    static StreamKey? Credentials(string p){
        if(!File.Exists(KeyFile(p)))return new(Env(p,"CLIENT_ID"),Env(p,"CLIENT_SECRET"));
        var data=ProtectedData.Unprotect(File.ReadAllBytes(KeyFile(p)),purpose,DataProtectionScope.CurrentUser);
        try{return JsonSerializer.Deserialize<StreamKey>(data);}
        finally{CryptographicOperations.ZeroMemory(data);}
    }
    static async Task<JsonDocument> Body(HttpResponseMessage response,CancellationToken ct){
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(1024*512,ct);
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
    }
    async Task<string> Token(string p,StreamKey key,CancellationToken ct){
        if(!File.Exists(KeyFile(p))&&Env(p,"ACCESS_TOKEN") is {Length:>0} direct)return direct;
        if(leases.TryGetValue(p,out var lease)&&lease.Until>DateTime.UtcNow)return lease.Token;
        if(key.Id.Length==0||key.Secret.Length==0)return "";
        using var form=new FormUrlEncodedContent(new Dictionary<string,string>{{"grant_type","client_credentials"},{"client_id",key.Id},{"client_secret",key.Secret}});
        var endpoint=p=="kick"?"https://id.kick.com/oauth/token":"https://id.twitch.tv/oauth2/token";
        using var message=new HttpRequestMessage(HttpMethod.Post,endpoint){Content=form};
        using var reply=await http.SendAsync(message,HttpCompletionOption.ResponseHeadersRead,ct);
        using var doc=await Body(reply,ct);
        var token=doc.RootElement.Str("access_token");
        if(token.Length>0&&doc.RootElement.TryGetProperty("expires_in",out var duration)&&duration.TryGetInt32(out int seconds)&&seconds>120)
            leases[p]=(token,DateTime.UtcNow.AddSeconds(Math.Min(7200,seconds-60)));
        return token;
    }
    internal static Broadcast Decode(string service,string id,JsonElement json){
        if(!json.TryGetProperty("data",out var items)||items.ValueKind!=JsonValueKind.Array)return Broadcast.Unknown;
        if(service=="twitch"&&items.GetArrayLength()==0)return Broadcast.Offline;
        foreach(var item in items.EnumerateArray()){
            if(!string.Equals(item.Str(service=="kick"?"slug":"user_login"),id,StringComparison.OrdinalIgnoreCase))continue;
            if(service=="twitch"&&item.Str("type")=="live")return Broadcast.Online;
            if(service=="kick"&&item.TryGetProperty("stream",out var stream)&&stream.ValueKind==JsonValueKind.Object&&stream.TryGetProperty("is_live",out var on))
                return on.ValueKind switch{JsonValueKind.True=>Broadcast.Online,JsonValueKind.False=>Broadcast.Offline,_=>Broadcast.Unknown};
        }
        return Broadcast.Unknown;
    }
    async Task<Broadcast> Lookup(string p,string id,CancellationToken ct){
        if(!Configured(p))return Broadcast.NeedsSetup;
        var key=Credentials(p);
        if(key==null||p=="twitch"&&key.Id.Length==0)return Broadcast.NeedsSetup;
        var token=await Token(p,key,ct);
        if(token=="")return Broadcast.Denied;
        string url=p=="kick"?"https://api.kick.com/public/v1/channels?slug=":"https://api.twitch.tv/helix/streams?user_login=";
        using var req=new HttpRequestMessage(HttpMethod.Get,url+Uri.EscapeDataString(id));
        if(p=="twitch")req.Headers.Add("Client-Id",key.Id);
        req.Headers.Authorization=new("Bearer",token);
        using var reply=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);
        if(reply.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden){leases.Remove(p);return Broadcast.Denied;}
        using var doc=await Body(reply,ct);
        return Decode(p,id,doc.RootElement);
    }
    // Both lookups run concurrently. A slow or unreachable preferred provider is
    // never considered proof of being offline. Do not retry clicks or opens.
    internal async Task<StepResult> Check(SkillRequest skill,Func<Command,StepResult> open,CancellationToken ct,
        Func<string,string,CancellationToken,Task<Broadcast>>? fetch=null,int timeoutMs=1750){
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        async Task<StreamAnswer> Read(string platform){
            try{
                if(new Room(skill.Target,platform).Url==null)return new(platform,Broadcast.Unknown);
                return new(platform,await (fetch??Lookup)(platform,skill.Target,timeout.Token).WaitAsync(timeout.Token));
            }catch(HttpRequestException e) when(e.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest){return new(platform,Broadcast.Denied);}
            catch(Exception) when(!ct.IsCancellationRequested){return new(platform,Broadcast.Unknown);}
        }
        var tasks=skill.Argument.Split(',').Select(Read).ToArray();
        var answers=new List<StreamAnswer>();
        foreach(var task in tasks){
            var ans=await task;
            answers.Add(ans);
            ct.ThrowIfCancellationRequested();
            // The higher priority service already settled the action. An optional
            // provider cannot delay an opening or authorize a second one.
            if(skill.Action=="watch"&&ans.State!=Broadcast.Offline){
                timeout.Cancel();
                break;
            }
        }
        ct.ThrowIfCancellationRequested();
        string status=string.Join(" · ",answers.Select(r=>(r.Platform=="kick"?"Kick":"Twitch")+(r.State switch{
            Broadcast.Online=>" 直播中",Broadcast.Offline=>" 未查到直播",Broadcast.NeedsSetup=>" 未配置",Broadcast.Denied=>" 授权失效",_=>" 未知"})));
        var info=skill.Target+" · "+status;
        if(answers.Any(a=>a.State is Broadcast.NeedsSetup or Broadcast.Denied))info+=" · 我的模式 → 直播设置";
        foreach(var r in answers){
            if(r.State==Broadcast.Offline)continue;
            if(r.State!=Broadcast.Online)return StepResult.Fail(info);
            if(skill.Action=="watch"){
                ct.ThrowIfCancellationRequested();
                var result=open(new(Op.Website,new Room(skill.Target,r.Platform).Key));
                return new(result.Ok,info+" · "+result.Text);
            }
            break;
        }
        return new(answers.All(x=>x.State is Broadcast.Online or Broadcast.Offline),info);
    }
}
