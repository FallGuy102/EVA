namespace Luma;

sealed partial class PersonalModes {
    static readonly Regex list=new(@"^(?:有哪些模式|查看模式|我的模式|查看我的模式|模式列表|列出模式|列出我的模式|我有哪些模式|打开我的模式|管理模式|我的快捷指令|查看待开发)$");
    static readonly Regex recent=new(@"^(?:把|将|记住|保存)?(?:刚才|刚刚|最近|上)(?:的|这|那|面|最后)*(?<count>[0-9一二两三四五六七八九十]+)(?:个|次|条|步)?(?:的)?(?:操作|动作|指令|命令|步骤|步)?(?:给我|帮我|都|先|记住|记下来|保存下来|存起来|组合起来|保存|存|设|做|成|为|一个|模式|以后|就|叫做|叫|取名|命名|名字是|下次|起名|说|作为|快捷指令)*(?<id>[\p{L}0-9]{0,22})$");
    static readonly Regex define=new(@"^(?<update>修改|重设|更新|编辑)?(?:以后每当|以后|下次|每当|当|每次|记住|创建|新建|设置|添加|建)?(?:一个|个)?(?:我说|我喊|听到|我叫)?(?:叫做|叫|名为)?(?:进入|打开|开启|切换到|切到|启动)?(?<id>[\p{L}\d]{1,20}?模式)(?:时|你就|就|改为|改成|为|是|请|帮我|给我|同时|依次|分别|先|需要|包括)*(?<body>.*)$");
    static readonly Regex perform=new(@"^(?<verb>进入|切到|切换到|开启|启动|执行|运行|打开|退出|删除|忘记|移除|查看|看看|来个|切换成|启用)?(?<id>[\p{L}\d]{1,20}模式)$");
    static readonly Regex shortcut=new(@"^(?:以后|下次|每当|每次|当|记住|之后|今后)?(?:我说|我喊|听到我说|听到|只要我说)(?<alias>.+?)(?:的时候|时你|你就|就帮我|就给我|就|帮我|给我|[，,：:])+(?<body>.*)$");
    static readonly Regex append=new(@"^(?:给|在|往|向)?(?<id>[\p{L}\d]{1,20}?模式)(?:中|里|里面)?(?:再)?(?<verb>加上|加入|加个|新增|添加|追加|去掉|移除|删掉|增加|加)(?:一步|一个)?(?<body>.+)$");
    static readonly Regex rename=new(@"^(?:把|将|给)?(?<id>[\p{L}\d]{1,20}?模式)的?(?:口令|触发词|触发短语|暗号)(?:改为|设为|改成|换成|设置为|叫)(?<alias>.+)$");
    static string Raw(string s)=>Regex.Replace(Clean(s),@"[\s""“”’‘「」『』]+","").TrimEnd('。','！','!');
    internal static bool Matches(string raw){
        var s=Sys.Clean(Clean(raw));
        if(s.Length>400||s.StartsWith("我说的是")||s.StartsWith("我说错了")||Actions.ExplicitTask(raw)||Regex.IsMatch(s,@"^(?:给|帮|为|在).{0,14}(?:游戏|代码|项目|程序|应用)(?:里|中)?(?:加|增加|实现|开发|优化|设计|做|写)"))return false;
        return list.IsMatch(s)||perform.IsMatch(s)||append.IsMatch(s)||rename.IsMatch(s)||shortcut.IsMatch(Raw(raw))||
            Regex.IsMatch(s,@"^(?:(?:以后|下次|每次|记住|当|每当|今后|之后)(?:我说|我喊|听到|只要我说)|(?:以后|下次|当|每次|记住|创建|新建|设置|修改|重设|编辑|更新|添加|建).{0,30}(?:模式|快捷指令)|(?:把|将|记住|保存)?(?:刚才|刚刚|最近|上).{0,14}(?:操作|动作|指令|步骤|步).*(?:记住|存|叫|模式|命名)|(?:把|将)?(?:刚刚|刚才|最近).{0,12}保存为|自定义模式)");
    }
    static IEnumerable<string> Keys(SavedMode m){
        yield return m.Name;yield return "进入"+m.Name;
        if(m.Trigger!="")yield return m.Trigger;
    }
    internal SavedMode? Find(string text){
        var key=Sys.Clean(Clean(text));
        return Read().Modes.FirstOrDefault(x=>Keys(x).Contains(key));
    }
    internal static bool VolumeGap(string s)=>Regex.IsMatch(Sys.Clean(s),@"^(?:(?:把|将)?(?:系统|电脑)?(?:声音|音量)(?:再|给我|稍微)*(?:调|调到|调小|调大|调低|调高|设置为|调成|调整到|设为|调小一点|调大一点|调低一点|调高一点)?|调[高低大小](?:音量|声音))$");
    static string names=>string.Join("|",extras.OrderByDescending(x=>x.Length).Select(Regex.Escape));
    internal static string[] Split(string input){
        var s=Regex.Replace(Raw(input),@"^(?:你就|就|你|请|给我|帮我|依次|分别|同时|先|然后|[，、,：:])+","");
        if(SkillRequest.Parse(s)!=null)return [s];
        s=Regex.Replace(s,"("+names+")(?="+names+")","$1、");
        s=Regex.Replace(s,@"(?<=[\p{L}\d%])(?=暂停音乐|播放音乐|把音量|把声音|打开(?!的)|启动)(?<!帮我|给我|用|里|然后|接着|再|先|就|同时|依次|请|chrome|edge|浏览器|谷歌)","、");
        var parts=Regex.Split(s,@"(?:和|以及|还有|然后|接着|并且|同时|再(?=打开|启动|帮我|把|将|用|调|播放|暂停|进入)|[，、,；;。])+");
        var lines=new List<string>();
        bool group=false;
        foreach(var part in parts){
            string t=Regex.Replace(part,@"^(?:请|帮我|给我|再|先|接着|顺便|并)+","");
            if(t.Length==0)continue;
            if(group&&!Regex.IsMatch(t,@"^(?:把|将|调|音量|声音|用|在|上|下|切|去|开|启动|暂停|播放|静音|取消|进入|访问|放大|缩小|恢复|刷新|新建|显示|最大化|最小化)"))t="打开"+t;
            group=Regex.IsMatch(t,@"^(?:打开|启动)");
            lines.Add(t);
        }
        return lines.ToArray();
    }
    static string AutoLabel(string trigger){
        string key=Regex.Replace(trigger,@"^(?:(?:我要|我想要|我想|我要去|我要开始|我准备|准备|开始|进入|切换到|开启|启动|打开|来个|要|去))+","").TrimEnd('了','啦');
        key=Regex.Replace(key,@"[_%％-]","");
        if(key=="打游戏")key="游戏";
        return Label(key.Length>20?key[..20]:key);
    }
    internal ModeAnswer Continue(ModeEdit d,string raw,Actions a,bool preview){
        string clean=Sys.Clean(Clean(raw));
        if(Regex.IsMatch(clean,@"^(?:取消|算了|算啦|不保存|不要了|不用了|退出|放弃|撤销|停止|清空|结束|取消编辑)$"))
            return new("已取消，原模式不变");
        if(d.Suggested){
            if(clean is not ("是" or "是的" or "对" or "对的" or "好" or "好的" or "运行" or "确认" or "执行" or "没错" or "可以"))return new("已取消，未运行模式");
            var current=Read().Modes.FirstOrDefault(x=>x.Name==d.Mode.Name);
            if(current==null||!current.Lines.SequenceEqual(d.Mode.Lines))return new("模式已更改，未运行");
            return Interpret("进入"+current.Name,a,preview);
        }
        if(raw.Contains('?')||raw.Contains('？')||Regex.IsMatch(clean,@"不要|别|假如|不需要|发给|交给|吗$|呢$")||clean.Contains("如果")&&SkillRequest.Parse(raw)==null)
            return new("未修改。说“取消”可以退出",Draft:d);
        var lines=d.Mode.Lines.ToList();
        string value=Regex.Replace(Raw(raw),@"^(?:换成|改为|换为|改成|改用|替换为|设置为|我说的是|我是说|就是|设为)+","");
        if(d.Mode.Name==""){
            string name=Regex.Replace(clean,@"^(?:名字叫|就叫|取名|叫做|叫|命名为|名字是)","");
            if(!ValidName(Label(name))||Regex.IsMatch(name,"^(?:打开|取消|启动|停止|暂停|关闭|删除|发送|交给)"))return new("请只说模式名称，或说“取消”",Draft:d);
            return Commit(d with{Mode=d.Mode with{Name=Label(name),Trigger=name.EndsWith("模式")?"":name}},a,preview);
        }
        if(d.Missing<0)return Commit(d with{Mode=d.Mode with{Lines=Split(value)}},a,preview);
        int i=d.Missing;
        if(clean is "跳过" or "跳过这步" or "跳过这一步" or "删掉这步" or "不要这一步"){
            lines.RemoveAt(i);
            if(lines.Count==0)return new("没有可保存的操作，未修改");
        }else{
            if(VolumeGap(lines[i])){
                var number=Regex.Match(value,@"^(?:调到|就|到|调成|百分之)*(?<v>[0-9零〇一二两三四五六七八九十百]+)(?:%|％|就行|吧)?$");
                if(number.Success&&Actions.Number(number.Groups["v"].Value) is int n&&n is >=0 and <=100)value="音量调到"+n+"%";
                else if(!Compile(value,a,out var replacement)||replacement.Kind!=Op.Set)return new("请说 0 到 100 之间的音量，或说“跳过”",Draft:d);
            }else if(WebTargets.Reply(lines[i],value,out _) is {} room)value=room;
            else if(!Compile(value,a,out _)&&Compile("打开"+value,a,out _))value="打开"+value;
            if(!Compile(value,a,out _))return new($"第 {i+1} 步还没识别，换个操作或说“跳过”",Draft:d);
            lines[i]=value;
        }
        return Commit(d with{Mode=d.Mode with{Lines=lines.ToArray()}},a,preview);
    }
    internal ModeAnswer Interpret(string raw,Actions a,bool preview=false,string[]? history=null){
        string source=Raw(raw),key=Sys.Clean(source);
        if(raw.Length>400||Regex.IsMatch(raw,@"不要|先别|别再|假如|为什么|[?？]|[吗呢]$"))return new("未修改或执行模式");
        var example=shortcut.Match(source);
        var namedExample=define.Match(key);
        bool hasCondition=raw.Contains("如果")||raw.Contains("要是");
        if(hasCondition){
            string body=example.Success?example.Groups["body"].Value:namedExample.Success?namedExample.Groups["body"].Value:"";
            if(!Regex.IsMatch(body,@"^(?:如果|要是)")||SkillRequest.Parse(body)==null)return new("请把条件和对应动作一起说清楚，未修改模式");
        }

        var book=Read();
        if(list.IsMatch(key))return new(book.Modes.Length==0?"还没有模式。可以说“以后我说开工，就打开浏览器和微信”。":string.Join("\n",book.Modes.Select(m=>m.Summary)),List:true);
        if(key is "创建模式" or "新建模式" or "自定义模式" or "创建一个模式" or "新建一个模式" or "新建快捷指令" or "创建快捷指令")
            return new("这个模式叫什么？",Draft:new(new("","",[])));
        var hist=recent.Match(key);
        if(hist.Success){
            var n=Actions.Number(hist.Groups["count"].Value);
            if(n is <1 or >Limit||history==null||history.Length<n)return new("最近可复用的操作不足。可以选择最近 1 到 5 步");
            var lines=history.TakeLast(n).ToArray();
            string title=hist.Groups["id"].Value;
            var edit=new ModeEdit(new(Label(title),title.EndsWith("模式")?"":title,lines));
            if(title=="")return new("这组操作叫什么？",Draft:edit);
            return Commit(edit,a,preview);
        }
        ModeAnswer Run(SavedMode m){
            if(m.Lines.Length is 0 or >Limit||Check(m.Lines,a,out var plan)>=0)return new("有操作已不可用，未执行。请编辑"+m.Name);
            return new(m.Summary,plan,Saved:m);
        }
        var add=append.Match(key);var alias=rename.Match(key);
        if(add.Success||alias.Success){
            var m=book.Modes.FirstOrDefault(x=>x.Name==(add.Success?add:alias).Groups["id"].Value);
            if(m==null)return new("没找到该模式，请查看我的模式");
            if(alias.Success)return Commit(new(m with{Trigger=alias.Groups["alias"].Value},m.Name),a,preview);
            string body=add.Groups["body"].Value;
            var lines=m.Lines.ToList();
            if(add.Groups["verb"].Value is "去掉" or "移除" or "删掉"){
                var index=lines.FindIndex(x=>Sys.Clean(x)==body||Sys.Clean(x)=="打开"+body);
                if(index<0||lines.Count==1)return new("没有找到可移除的步骤，或只剩一步");
                lines.RemoveAt(index);
            }else lines.AddRange(Split(body).Select(t=>!Compile(t,a,out _)&&Compile("打开"+t,a,out var extra)&&extra.Kind is Op.Launch or Op.Website?"打开"+t:t));
            return Commit(new(m with{Lines=lines.ToArray()},m.Name),a,preview);
        }
        if(Find(raw) is {} direct)return Run(direct);
        var verb=perform.Match(key);
        if(verb.Success&&!Regex.IsMatch(key,@"^(?:创建|设置|添加|重设|新建|编辑|更新|修改|建|以后|下次|我说)")){
            var id=verb.Groups["id"].Value;
            var mode=book.Modes.FirstOrDefault(x=>x.Name==id);
            if(mode==null)return new("还没保存"+id+"。可以说“创建"+id+"”");
            switch(verb.Groups["verb"].Value){
                case "删除":case "忘记":case "移除":
                    if(!preview)Remove(id);return new((preview?"将移除":"已移除")+id+"，应用不受影响");
                case "查看":case "看看":return new(mode.Summary);
                case "退出":return new("模式只运行一次，无需退出");
                default:return Run(mode);
            }
        }
        var say=example;
        var named=namedExample;
        string name="",trigger="",steps="",original="";
        if(say.Success){
            trigger=Sys.Clean(say.Groups["alias"].Value);
            name=AutoLabel(trigger);
            if(trigger=="进入"+name||trigger==name||trigger=="打开"+name||trigger=="启动"+name||trigger=="开启"+name)trigger="";
            steps=say.Groups["body"].Value;
        }else if(named.Success){
            name=named.Groups["id"].Value;
            // Keep the original pauses between applications.
            int start=source.IndexOf(name,StringComparison.Ordinal);
            steps=start>=0?Regex.Replace(source[(start+name.Length)..],@"^(?:[，,:：、]|时|你就|就|改为|改成|为|是|请|给我|帮我|先|依次|需要|包括)+",""):named.Groups["body"].Value;
            if(named.Groups["update"].Success){
                var old=book.Modes.FirstOrDefault(x=>x.Name==name);
                if(old==null)return new("没找到"+name+"，请先创建");
                trigger=old.Trigger;original=name;
            }
        }else return new("说“以后我说开工，就打开浏览器和微信”，也可点「我的模式」");
        return Commit(new(new(name,trigger,Split(steps)),original,Private:Actions.KeepLocal(raw)),a,preview);
    }
    internal (Command[] Steps,string Message) Handle(string raw,Actions a,bool preview=false){
        var r=Interpret(raw,a,preview);return (r.Run??[],r.Message);
    }
}
