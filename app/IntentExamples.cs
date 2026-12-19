namespace Luma;
sealed partial class Actions {
    // Constrained few-shot routing for conversational phrases. The model sees only
    // relevant actions with fixed parameters and a "none" option. It never writes
    // a path, command line, URL, clipboard payload, arbitrary key or target.
    internal async Task<Command?> InferRoutine(string text,CancellationToken ct){
        var s=TrimRequest(Sys.Clean(text));
        if(s.Length<3||s.Length>68||Regex.IsMatch(text,@"[?？]|我刚才说|刚才说的|我说的是|举例|复述|假设|是不是|会不会|[吗呢么]$")||Has(s,@"不要|别|禁止|没让|不想|如果|假如|能否教|怎么|教程|为何|为什么|代码|功能|游戏里|项目|codex|搜索|分析|发给|发送|上传|保存|删除|然后|接着|并且|同时|先不|取消|不了|[?？]|[\\/]|不行|不对|坏了|怎么回事|失败|出错"))return null;
        var examples=new List<(string label,string demo,Command command)>();
        void Offer(string label,string demo,Command c)=>examples.Add((label,demo,c));
        if(Has(s,"窗口|软件|应用|这一页|屏幕|画面|屏|截图|截张图|照片|图像|留张图")){
            var names=Apps.Keys.Concat(aliases.Keys).Concat(["微信","浏览器","记事本","chrome","edge","gpt","chatgpt","word","excel","网易云音乐","网易云","blender","vscode","qq"])
                .Where(n=>n.Length>1&&s.Contains(n)&&n!="截图工具"&&n!="设置").OrderByDescending(n=>n.Length).Distinct().ToList();
            var name=names.FirstOrDefault();
            bool explicitActive=Has(s,"当前|前台|这个窗口|正在用|正在使用|面前这个|眼前这个|这个软件|这一个窗口|活动窗口");
            if(name!=null&&names.Any(n=>!name.Contains(n)))return null;
            if(name==null&&!explicitActive)return null;
            var target=name==null?"":WindowTargets.Key(name);
            if(Has(s,"截图|截下|截个|截张|截一|截屏|留张图|留一张图|拍张|抓图|拍个|留个图|抓一张|弄张图|截成图|存成图|留个影"))
                Offer("capture","帮我把这个软件的画面留张图，给当前窗口拍个照，想要微信的截图",new(Op.WindowShot,target));
            if(Has(s,"铺满|铺开|最大|放大|大一点|占满|放到最大"))
                Offer("maximize","把这软件铺满显示器，让这个窗口大到占满屏幕",new(Op.Arrange,target,(int)Layout.Maximize));
            if(Has(s,"收到任务栏|收起来|最小|缩到任务栏"))
                Offer("minimize","先把这个窗口收到任务栏里",new(Op.Arrange,target,(int)Layout.Minimize));
            if(Has(s,"左半|左边|左侧|右半|右边|右侧")){
                if(Has(s,"左")&&Has(s,"右"))return null;
                Offer("snap","让窗口占左半边，帮我把它挪到右半边",new(Op.Arrange,target,(int)(s.Contains('左')?Layout.Left:Layout.Right)));
            }
        }
        if(Has(s,@"(?:网页|页面|浏览器|标签页).*(?:重新加载|刷新|重载|往前|回退|后退|太小|看不清|放大|太大|缩小|下一|上一)")){
            if(Has(s,"刷新|重载|重新加载"))Offer("refresh","这个网页再重新载入一次",new(Op.Shortcut,"刷新网页"));
            if(Has(s,"太小|看不清|放大"))Offer("zoom_in","网页上的字看不清，要大一号",new(Op.Shortcut,"放大网页"));
            if(Has(s,"太大|缩小"))Offer("zoom_out","页面显示得太大，缩一档",new(Op.Shortcut,"缩小网页"));
            if(Has(s,"后退|回退|上一页"))Offer("back","浏览器退回上一页",new(Op.Shortcut,"网页后退"));
        }
        if(Has(s,"设置|面板|选项|管理|连蓝牙|连无线|连wifi")){
            if(Has(s,"蓝牙"))Offer("bluetooth","我想看看蓝牙设备，带我去蓝牙设置",new(Op.Place,"蓝牙"));
            if(Has(s,"wifi|无线网"))Offer("wifi","去连无线网络的设置界面",new(Op.Place,"无线网络"));
            if(Has(s,"分辨率|显示器|亮度"))Offer("display","去调一下分辨率的地方",new(Op.Place,"显示"));
            if(Has(s,"扬声器|音频|声音"))Offer("sound","帮我找到选扬声器的设置页",new(Op.Place,"声音"));
        }
        if(examples.Count==0)return null;
        var goal="你是 Windows 语音助手。只有用户明确要求实际操作时才选择对应代号。问题、引用、闲聊、拒绝、会改变未指定对象的指令、不确定或多重请求都选 none。例句是同义表达参考。"+
            string.Join("。",examples.Select(e=>e.label+"="+e.demo))+"。none=举例说说、讨论、否定、没有可执行的明确指令。";
        var id=await brain.Choose(goal,text,examples.Select(e=>e.label).Append("none").ToArray(),ct);
        return examples.FirstOrDefault(e=>e.label==id).command??new Command(Op.Clarify);
    }
}
