using Windows.Media.Control;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Luma;

static class Music {
    internal const string NetEase="网易云音乐";
    internal const string PlayerPattern=@"(?:网易云(?:音乐)?|网抑云(?:音乐)?|cloudmusic|applemusic|苹果音乐|qq音乐|spotify)";
    internal static string Key(string name)=>name switch{
        "网易云" or "网抑云" or "网抑云音乐" or "cloudmusic"=>NetEase,
        "苹果音乐"=>"applemusic",_=>name
    };
    public static bool IsPlayer(string key)=>key is NetEase or "applemusic" or "qq音乐" or "spotify";
    public static string Name(string key)=>key switch{"applemusic"=>"Apple Music","qq音乐"=>"QQ 音乐","spotify"=>"Spotify",_=>key};
    public static bool IsControl(Op op)=>op is Op.Play or Op.Pause or Op.Next or Op.Previous;
    public static string Verb(Op op)=>op switch{Op.Play=>"播放",Op.Pause=>"暂停",Op.Next=>"下一首",Op.Previous=>"上一首",_=>""};
    static string ProcessName(string key)=>key switch{
        NetEase=>"cloudmusic","applemusic"=>"AppleMusic","qq音乐"=>"QQMusic","spotify"=>"Spotify",_=>throw new ArgumentException()
    };
    public static IntPtr Window(string key){
        IntPtr found=IntPtr.Zero;
        foreach(var p in Process.GetProcessesByName(ProcessName(key))){
            using(p)try{
                if(p.MainWindowHandle!=IntPtr.Zero)found=p.MainWindowHandle;
            }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        }
        return found;
    }
    // Never use the system-wide play/pause key. It may target a browser or another player.
    internal static bool Matches(string player,string id){
        if(!IsPlayer(player))return false;
        string app=id.ToLowerInvariant();
        return Path.GetFileName(app)==ProcessName(player).ToLowerInvariant()+".exe"||player switch{
            "applemusic"=>app=="appleinc.applemusicwin_nzyj5cx40ttqa!app",
            "spotify"=>app=="spotifyab.spotifymusic_zpdnekdrzrea0!spotify",_=>false
        };
    }
    static readonly Regex Prefix=new(@"^(?:用|使用|在|让|从|通过|叫)?(?<player>"+PlayerPattern+@")(?:上|里面|里)?(?:给我|帮我)?");
    public static Command? Parse(string text){
        var m=Prefix.Match(text);
        string player=Key(m.Groups["player"].Value);
        string s=text[m.Length..];
        if(m.Success&&s.Length==0)return new(Op.Launch,player);
        s=Regex.Replace(s,@"(?:一下吧|一下儿|吧|呗|呀|啊|一下|好吗|好不好|可以吗|行吗|就好)$","");
        s=Regex.Replace(s,@"^(?:我)?(?:想|要|想要)?听(?:一会儿?|会儿?|一些|点儿?|一点儿?)?(歌|音乐|歌曲)(?:了)?$","听$1");
        s=Regex.Replace(s,@"^(?:给我|帮我)?(?:来|整|放|播|播放)(?:上)?(?:一?点儿?|一?首|几首|个|段|一段)(歌|音乐|歌曲|曲子)(?:来)?(?:听听|听一下|听)?$","放$1");
        var tail=Regex.Match(s,@"^(?<action>播放|暂停|停掉|停止|继续播放|恢复播放|继续)(?<player>"+PlayerPattern+@")(?:的)?(?:音乐|歌曲|歌)?$");
        if(tail.Success&&!m.Success){
            player=Key(tail.Groups["player"].Value);s=tail.Groups["action"].Value;
        }
        if(Regex.IsMatch(s,@"^(?:(?:继续|恢复|开始|接着|重新)?播放(?:一?下|一点|一些|点|个|一?首|几首|一段)?(?:音乐|歌|歌曲|曲子)?|(?:放|来|听|想听)(?:一?下|点儿?|一点|一些|个|一?首|几首|一段)?(?:音乐|歌曲|歌|曲子)|(?:继续|恢复|开始)(?:音乐|听歌|放歌)|(?:把)?音乐(?:播放|继续播放|放起来|播起来|开起来)|放一首|来点歌听|来一首)$")||player!=""&&s=="继续")
            return new(Op.Play,player);
        if(Regex.IsMatch(s,@"^(?:暂停|暂停播放|停止|停止播放|停掉|停下|关掉)(?:音乐|歌曲|歌|放歌)?$|^(?:把)?(?:音乐|歌曲|歌)(?:暂停|停|停一停|停一下|停了|停下|停掉|关掉)(?:播放)?$")){
            if(player==""&&s is ("停止" or "停下" or "关掉" or "停掉"))return null;
            return new(Op.Pause,player);
        }
        if(Regex.IsMatch(s,@"^(?:(?:播放|切到|切换到|切|换|换到|跳到|来)?下(?:一|1)?首(?:歌|歌曲)?|换一?首(?:歌)?|切歌|换歌|跳过这首(?:歌)?)$"))return new(Op.Next,player);
        if(Regex.IsMatch(s,@"^(?:播放|切到|切换到|切|换到|回到|回)?上(?:一|1)?首(?:歌|歌曲)?$"))return new(Op.Previous,player);
        // A request for a particular song is not permission to resume an arbitrary queue.
        if(m.Success&&Regex.IsMatch(s,@"^(?:播放|放|搜|听|来首|点歌)"))
            return new(Op.Ignore,"暂时不能点歌，可以说“播放音乐”继续原歌单");
        return null;
    }

    internal static async Task<Session?> Find(string key,CancellationToken cancel){
        var manager=await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(cancel);
        return Select(manager,key);
    }
    static Session? Select(GlobalSystemMediaTransportControlsSessionManager manager,string key)=>
        manager.GetSessions().FirstOrDefault(session=>Matches(key,session.SourceAppUserModelId));

    public static async Task<StepResult> Control(Actions actions,Command c,bool justOpened,CancellationToken ct){
        var player=c.Value.Length>0?c.Value:NetEase;
        var name=Name(player);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var cancel=timeout.Token;
        try{
            var manager=await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(cancel);
            var session=Select(manager,player);
            if(session==null&&!justOpened&&c.Kind==Op.Play){
                if(actions.Apps.Count==0)await actions.LoadApps().WaitAsync(cancel);
                cancel.ThrowIfCancellationRequested();
                var result=actions.Execute(new(Op.Launch,player));
                if(!result.Ok)return result;
                justOpened=true;
            }
            if(justOpened){
                for(int attempt=0;attempt<36;attempt++){
                    if(session!=null&&session.GetPlaybackInfo().PlaybackStatus is not (Status.Changing or Status.Closed))break;
                    await Task.Delay(180,cancel);
                    session=Select(manager,player);
                }
            }
            if(session==null)return StepResult.Fail(justOpened?$"{name} 没有可控歌单，请先在里面选一首歌":$"{name} 没有可控制的播放会话");
            return await Send(session,c,name,cancel);
        }catch(OperationCanceledException) when(!ct.IsCancellationRequested){return StepResult.Fail(name+" 响应超时");}
        catch(COMException){return StepResult.Fail("无法控制"+name+"，请检查播放器是否可用");}
    }

    internal static async Task<StepResult> Send(Session session,Command c,string name,CancellationToken cancel){
        var status=session.GetPlaybackInfo().PlaybackStatus;
        if(c.Kind==Op.Play&&status==Status.Playing)return name+" 正在播放";
        if(c.Kind==Op.Pause&&status is Status.Paused or Status.Stopped)return name+" 已暂停";
        cancel.ThrowIfCancellationRequested();
        bool accepted=c.Kind switch{
            Op.Play=>await session.TryPlayAsync().AsTask(cancel),
            Op.Pause=>await session.TryPauseAsync().AsTask(cancel),
            Op.Next=>await session.TrySkipNextAsync().AsTask(cancel),
            Op.Previous=>await session.TrySkipPreviousAsync().AsTask(cancel),
            _=>false
        };
        if(!accepted)return StepResult.Fail($"{name} 未接受{Verb(c.Kind)}请求，请检查歌单");
        if(c.Kind is Op.Play or Op.Pause){
            for(int i=0;i<12;i++){
                var after=session.GetPlaybackInfo().PlaybackStatus;
                if(c.Kind==Op.Play&&after==Status.Playing)return name+" 已播放";
                if(c.Kind==Op.Pause&&after is Status.Paused or Status.Stopped)return name+" 已暂停";
                await Task.Delay(125,cancel);
            }
            return StepResult.Fail($"已请求{name}{Verb(c.Kind)}，状态未确认");
        }
        return name+" · 已请求"+Verb(c.Kind);
    }
}
