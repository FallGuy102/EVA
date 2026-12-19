using System.Security.Cryptography;
namespace Luma;

sealed record ModeLesson(int Start,string Source,string Canonical);
sealed record SavedMode(string Name,string Trigger,string[] Lines,ModeLesson[]? Lessons=null){
    public string Summary=>Name+" · "+string.Join(" → ",Lines);
}
sealed record ModeBook(SavedMode[] Modes,string[] Requests);
sealed record ModeEdit(SavedMode Mode,string Original="",int Missing=-1,bool Private=false,bool Suggested=false);
sealed record ModeAnswer(string Message,Command[]? Run=null,ModeEdit? Draft=null,bool List=false,SavedMode? Saved=null);

sealed partial class PersonalModes(string path) {
    // The old application stored a dictionary of application names with this same purpose.
    static readonly byte[] purpose=Encoding.UTF8.GetBytes("EVA.Desktop.Modes.v1");
    static readonly string[] extras=["记事本","计算器","浏览器","文件资源管理器","微信","codex","gpt","chatgpt","chrome","edge","谷歌浏览器","微软浏览器","网易云音乐","steam","vscode"];
    internal const int Limit=TeachingContract.MaxSteps;
    static readonly Regex dangerous=new(@"删除|关机|格式化|不要|关闭(?!声音|音量)|执行|运行|安装|卸载|发送|上传|密码|命令行|脚本|终端|管理器权限|命令提示符|注册表|powershell|pwsh|cmd|regedit|terminal|rundll|wscript|cscript|mshta|重启|启动器参数|[\\/:;；|<>&$@=\x00-\x1f]",RegexOptions.IgnoreCase);
    ModeBook? cache;
    DateTime lastWrite;
    internal ModeBook Read(){
        if(!File.Exists(path))return new([],[]);
        var stamp=File.GetLastWriteTimeUtc(path);
        if(cache!=null&&stamp==lastWrite)return cache;
        var raw=ProtectedData.Unprotect(File.ReadAllBytes(path),purpose,DataProtectionScope.CurrentUser);
        using var doc=JsonDocument.Parse(raw);
        ModeBook result;
        if(doc.RootElement.TryGetProperty("Modes",out _)){
            result=JsonSerializer.Deserialize<ModeBook>(raw)??throw new InvalidDataException();
            if(result.Modes==null||result.Requests==null||result.Modes.Any(x=>x?.Name==null||x.Trigger==null||x.Lines==null||x.Lines.Any(t=>t==null)))
                throw new InvalidDataException("模式记录不完整，保留原文件");
        }else{
            var legacy=JsonSerializer.Deserialize<Dictionary<string,string[]>>(raw)??throw new InvalidDataException();
            result=new(legacy.Select(x=>new SavedMode(x.Key,"",x.Value.Select(a=>"打开"+a).ToArray())).ToArray(),[]);
        }
        lastWrite=stamp;return cache=result;
    }
    void Save(ModeBook book){
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".new";
        var data=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(book),purpose,DataProtectionScope.CurrentUser);
        try{File.WriteAllBytes(tmp,data);File.Move(tmp,path,true);}
        finally{if(File.Exists(tmp))File.Delete(tmp);}
        cache=null;
    }
    internal static string Clean(string raw)=>Regex.Replace(raw.Trim().ToLowerInvariant(),@"^(?:请你|帮我|麻烦你|请|只在本机|本机执行|给我|[，,：:\s])+","").TrimEnd('。','！','!','吧',' ');
    internal static string Label(string name){
        var s=Sys.Clean(name);
        return s.EndsWith("模式")||s==""?s:s+"模式";
    }
    internal bool Remove(string label){
        var book=Read();
        if(!book.Modes.Any(x=>x.Name==label))return false;
        Save(book with{Modes=book.Modes.Where(x=>x.Name!=label).ToArray()});return true;
    }
    internal bool HasRequest(string raw)=>Read().Requests.Any(x=>Sys.Clean(raw)==Sys.Clean(x));
    internal bool Request(string raw,bool remove=false){
        string s=raw.Trim();
        if(!remove&&(s.Length is <2 or >100||Actions.KeepLocal(s)||Regex.IsMatch(s,@"[\\/:@#\r\n]|https?|[0-9]{6}|取消|不要|别|如果|假如|发送|上传|转账|密码|支付|验证码|秘密|私密|账户|邮箱|地址|手机号|身份证|令牌",RegexOptions.IgnoreCase)))return false;
        var book=Read();
        if(remove)Save(book with{Requests=book.Requests.Where(x=>x!=s).ToArray()});
        else if(!HasRequest(s))Save(book with{Requests=book.Requests.Prepend(s).Take(32).ToArray()});
        return true;
    }
    internal static bool AppName(string name)=>!dangerous.IsMatch(name)&&Regex.IsMatch(name,@"^[\p{L}\d\+\-_.]{1,48}$");
    internal static bool Allowed(Command c,Actions a){
        if(c.Kind==Op.Skill)return SkillRequest.Parse(c.Value) is {Kind:not SkillKind.SearchBox};
        var key=Sys.Clean(c.Value);
        if((c.Kind!=Op.Website&&dangerous.IsMatch(key))||!Enum.IsDefined(c.Browser)||!Enum.IsDefined(c.Engine))return false;
        bool app=AppName(key)&&(a.Apps.ContainsKey(key)||extras.Contains(key)||Actions.BrowserActivation(c)||Music.IsPlayer(key));
        return c.Kind switch{
            Op.Launch=>app,
            Op.Switch=>app||WindowTargets.Known(key),
            Op.Website=>WebTargets.KnownUrl(c.Value)!=null,
            Op.Arrange=>Enum.IsDefined((Layout)c.N)&&key!=""&&(app||WindowTargets.Known(key)),
            Op.Set=>c.N is >=0 and <=100,
            Op.Add=>c.N is >=-20 and <=20 and not 0,
            Op.Mute or Op.Sound=>true,
            Op.Pause or Op.Play or Op.Previous or Op.Next=>key==""||Music.IsPlayer(key),
            Op.Place=>Routine.Places.ContainsKey(c.Value),
            Op.Shortcut=>TeachingContract.Shortcuts.Contains(c.Value),
            _=>false
        };
    }
    static string AppTitle(string s)=>s switch{"googlechrome"=>"Chrome","microsoftedge"=>"Edge","chatgpt"=>"Codex","steam"=>"Steam","discord"=>"Discord","visualstudiocode"=>"VSCode",_=>s};
    internal static string Describe(Command c){
        string target=AppTitle(c.Value);
        return c.Kind switch{
            Op.Skill=>c.Value,Op.Launch=>"打开"+target,Op.Switch=>"切回"+target,Op.Website=>WebTargets.VisitCommand(c),
            Op.Arrange=>"把"+target+"窗口"+(c.N switch{0=>"最小化",1=>"最大化",2=>"恢复",3=>"靠左",4=>"靠右",_=>"居中"}),
            Op.Set=>$"音量调到{c.N}%",Op.Add=>(c.N<0?"调低音量":"调高音量")+Math.Abs(c.N),
            Op.Mute=>"静音",Op.Sound=>"取消静音",
            Op.Play or Op.Pause or Op.Next or Op.Previous=>target+(c.Kind switch{Op.Play=>"播放音乐",Op.Pause=>"暂停音乐",Op.Next=>"下一首",_=>"上一首"}),
            Op.Place=>"打开"+target,Op.Shortcut=>c.Value,_=>""
        };
    }
    internal static bool Compile(string input,Actions a,out Command c){
        c=new(Op.Ignore);
        if(SkillRequest.Compile(input) is {} skill&&Allowed(skill,a)){c=skill;return true;}
        string line=Clean(input),key=Sys.Clean(line);
        if(key.Length is 0 or >100||dangerous.IsMatch(line)||line.Contains('?')||line.Contains('？')||
            Regex.IsMatch(key,@"如果|别|不用|取消(?!静音)|假如|是否|然后|并且|交给|发给|能不能|吗$|呢$"))return false;
        var result=a.Local(line);
        if(!Allowed(result,a))return false;
        c=result;return true;
    }
    // Only keep actions whose editable description compiles back to the same target and arguments.
    internal static string Replay(Command c,Actions a){
        if(!Allowed(c,a))return "";
        var text=Describe(c);
        return Compile(text,a,out var parsed)&&(parsed==c||c.Kind==Op.Website&&WebTargets.SameSite(parsed,c))?text:"";
    }
    internal static int Check(string[] lines,Actions a,out Command[] plan){
        plan=[];
        var list=new List<Command>();
        for(int i=0;i<lines.Length;i++){
            if(VolumeGap(lines[i])||!Compile(lines[i],a,out var cmd))return i;
            list.Add(cmd);
        }
        plan=list.ToArray();return -1;
    }
    static bool ValidName(string id)=>Regex.IsMatch(id,@"^[\p{L}0-9]{1,20}模式$")&&!dangerous.IsMatch(id)&&
        !Regex.IsMatch(id,@"^(我的|查看|哪些|取消|所有|有什么|有哪些|新建|编辑|创建|列出|忘记|删除)模式$");
    static bool ValidTrigger(string trigger)=>trigger==""||Regex.IsMatch(trigger,@"^[\p{L}0-9][\p{L}0-9_%％-]{1,35}$")&&Regex.IsMatch(trigger,@"\p{L}")&&!dangerous.IsMatch(trigger)&&
        !Regex.IsMatch(trigger,@"^(?:不|别|不要|取消|清空|停(?!靠)|如果|假如|算了|关|重来|忘记|移除|查看|创建|修改|新建|更新|让codex|交给|转交|发给|选择|第[一二三四五]|确认|退出|闭麦|伊娃|一瓦|eva|嘿伊娃)|^(?:是|好的|可以|谢谢|我的模式|模式列表|dot)$|[吗呢么]$");
    internal ModeAnswer Commit(ModeEdit edit,Actions a,bool preview=false){
        var m=edit.Mode with{Name=Label(edit.Mode.Name),Trigger=Sys.Clean(edit.Mode.Trigger)};
        if(!ValidName(m.Name))return new("请取一个 1 至 20 字的模式名");
        if(!ValidTrigger(m.Trigger)||Actions.ExplicitTask(m.Trigger)||m.Trigger!=""&&Matches(m.Trigger)&&m.Trigger!=m.Name&&m.Trigger!="进入"+m.Name)return new("请换一个明确的触发短语，或留空");
        var book=Read();
        if(edit.Original!=""&&!book.Modes.Any(x=>x.Name==edit.Original))return new("原模式已变化，请重新打开");
        foreach(var other in book.Modes.Where(x=>x.Name!=edit.Original)){
            if(other.Name==m.Name)return new(m.Name+"已存在。请说“修改"+m.Name+"”或换个名称");
            if(Keys(m).Intersect(Keys(other)).Any())return new("这个说法已用于"+other.Name+"，请换个说法");
        }
        if(edit.Original==""&&book.Modes.Length>=32)return new("已保存 32 个模式，请移除不用的模式");
        if(m.Lines.Length>Limit)return new("一个模式最多 5 步，请拆成两组");
        if(m.Lines.Length==0)return new(m.Name+"要做哪些操作？例如打开浏览器，然后暂停音乐",Draft:edit with{Mode=m,Missing=-1});
        var bad=Check(m.Lines,a,out _);
        if(bad>=0){
            string part=m.Lines[bad],q=VolumeGap(part)?"音量要调到百分之多少？":
                "「"+part.Clip(20)+"」还不能用。换个操作，或说“跳过”";
            return new($"第 {bad+1} 步 · "+q,Draft:edit with{Mode=m,Missing=bad});
        }
        if(!preview)Save(book with{Modes=edit.Original==""?[..book.Modes,m]:book.Modes.Select(x=>x.Name==edit.Original?m:x).ToArray()});
        return new((preview?"将保存":"已保存")+m.Name+" · "+m.Lines.Length+" 步。说“"+(m.Trigger==""?"进入"+m.Name:m.Trigger)+"”运行");
    }
}
