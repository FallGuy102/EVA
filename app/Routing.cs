namespace Luma;

sealed partial class Actions {
    const string ProjectTerms=@"项目|游戏里|游戏中|游戏内|游戏的|代码|脚本|场景|界面|关卡|角色|灯光|配色|台词|玩法|特效|模型材质|游戏画面|传送带|材质|贴图|按钮|交互|动画|原型|功能|模型|预制体|蓝图|仓库|工作区|程序里|程序中";
    const string Change=@"改一下|改下|改成|调整|修改|改动|优化|修复|修一下|修好|重做|重构|实现|替换|换成|调成|调整为|调小|调大|调低|调高|加个|加一|增加|加上|做个|做一|做成|设计|删掉|移除|换掉|改回|改为|加点|再.{0,8}(?:点|些|一版)|弄成|做出|重新|弄一下|调一下";
    const string Bug=@"报错|有问题|出错|错位|穿模|闪退|重叠|崩溃|卡住|卡顿|卡死|不生效|没反应|不起作用|打不开|跑不起来|无法启动|启动不了|运行不了|失效";
    const string Analysis=@"调研|分析|整理|写(?:个|一|篇|段|份)|总结|解读|对比|比较|翻译|解释|推荐|评估|研究|排查|修复|开发|设计|重构|制作|实现|修改|优化|润色|调查|规划|列出|生成";
    const string External=@"^(?:让|发给|交给|转到|叫|转交给?|转给|通知|通过|用|请)?(?:codex|扣[代带德的得迪]克斯).+|(?:交给|转给|转交给?|发给)codex(?:来做|来处理|处理|做|吧)?$";
    const string LocalPrefix=@"^(?:(?:让|交给)\s*(?:eva(?![a-z0-9_])|伊娃)|(?:eva|伊娃)\s*自己|你自己|只在本机|仅在本机|本机执行|本地执行|自己处理|不要(?:交给|转给|转交给?|发给)\s*codex[，,、 ]+)(?:来处理|处理|来|执行)?[，,、：: ]*";
    bool KnownProject(string key)=>projects?.Hints(key).Any()==true;
    bool WorkRequest(string key){
        if(key.Length<3)return false;
        if(Has(key,@"^(?:我(?:现在|正在|在|刚才|昨天|已经)|刚才我|最近我|他在|她在|音乐里|歌词|听说).+")&&!Has(key,"怎么办|怎么|为什么|帮我|能否|请你"))return false;
        if(Has(key,@"^(?:继续|接着)?(?:检查|排查|调试|编写|写代码|做一下|做一个|做个|改一下|改下|改改|修一下|修好|实现|"+Analysis+@").+"))return true;
        if(Has(key,@"^(?:继续|接着)(?:之前|上次|刚才|昨天|开发|改|做|写|优化|设计|调试|修|完成|把|弄|测试|处理|推进|帮我).+"))return true;
        if(Has(key,@"^(?:为什么|为何|如何|什么是|怎么(?:做|用|才能|实现|解决)|你觉得|你认为|能否解释|帮忙看看|想知道).+|(?:怎么(?:办|做|实现|解决|优化|处理|修改|写|用)|有什么区别|哪个更好|是什么原因|是怎么回事|是什么|为什么|有什么办法|有啥区别)"))return true;
        if(Has(key,@"^(?:看看|看下|看一下|查查|查一下|找一下|帮忙|把|将|给|为|做|需要|想要|来|用|让|在).*(?:"+Analysis+@"|"+Bug+@"|写个|写份|改成|改一下|加一个|加个|做一个|做个|做成)"))return true;
        if(Has(key,@"^(?:继续|接着|把|将|完善|改|做|给|查|看看|找|处理|修|检查|调试|测试|添加|创建|新建).*(?:"+ProjectTerms+")"))return true;
        bool project=KnownProject(key)||Has(key,ProjectTerms);
        return project&&Has(key,Change+"|"+Bug+"|调试|排查|测试一下|看一下|看看|查一下|检查|继续开发|需要改|改一改|修改一下|帮我做|修一修|做一下|做一下调整|写个|写一|写段|重写|修正|继续做|继续改");
    }

    // Only classify uncertain speech. The language model can suggest a destination,
    // never a shell command, an arbitrary app, or permission to send a message.
    async Task<Command?> RouteUnclear(string text,string key,CancellationToken ct){
        bool project=KnownProject(key)||Has(key,ProjectTerms);
        bool ask=Has(key,@"帮我|能不能|可不可以|需要|看看|想要|我要|想知道|请|一下|什么|怎么|哪|为什么|如何|能否|做|改|换|调|找|查|加|卡|修|出了|问题|出错|继续|建议|处理|重新|设计|排查|完成|完善|想让|教我|推荐");
        if(!ask&&!project)return null;
        if(Has(key,@"^(?:打开|启动|切换|切到|切回|截屏|截图|搜索|搜一下|调出|播放|暂停|开个|放首|静音|音量|声音|好吵|太吵|恢复声音)"))return null;
        if(Has(key,@"^(?:和|告诉|给|向|替|帮)?(?:她|他|朋友|同事|老板|大家|他们).*(?:发消息|发微信|发送|发个|联系|打电话)"))return new(Op.Ignore,"暂不支持代发消息");
        if(!ask&&project)return new(Op.Clarify);
        bool desktop=Has(key,"调出|切|打开|启动|前台|拉起来|叫出来|弄出来|放大|声音|音量|好吵|太吵|听不清|时间|几点|星期");
        if(desktop&&!project)return null;
        const string goal="给中文语音助手判断请求归属。work 表示需要推理、查资料、写作、编程、排错、设计、修改项目或回答知识问题。desktop 表示只需打开软件/网址、普通网页搜索、切换窗口、截屏、查询时间、控制音乐或系统音量。unclear 表示信息不够或有歧义。ignore 表示没有在请求操作、只是陈述或环境声音。不要猜测具体操作。";
        var choice=await brain.Choose(goal,(project?"提到项目或开发内容。":"")+"原话："+text,["work","desktop","unclear","ignore"],ct);
        return choice switch {
            "work" when ask&&(project||!desktop)&&!Has(key,"^这个|^那个|^把它")=>new(Op.Codex),
            "work" when project&&key.Length>=6=>new(Op.Codex),
            "ignore" when !project&&!Has(key,"帮我|请你")=>new(Op.Ignore),
            "desktop" when desktop=>null,
            _=>new(Op.Clarify)
        };
    }

    public async Task<Command[]> Plan(string input,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        // Keep the entire request for the picker. Never split the contents of
        // a delegated coding task into executable desktop commands.
        var raw=input.Trim();
        bool localOnly=Regex.IsMatch(raw,LocalPrefix,RegexOptions.IgnoreCase);
        if(localOnly)raw=Regex.Replace(raw,LocalPrefix,"",RegexOptions.IgnoreCase);
        DotWake.Split(raw,out var body);
        string key=KeyOf(WithoutFirst(body));
        if(key.Length==0)return [new(Op.Ignore)];
        if(SkillRequest.Compile(body) is {} skill)return localOnly&&SkillRequest.Parse(body)?.Kind==SkillKind.Live?Reject("开播状态查询需要联网，未执行"):[skill];
        if(Has(key,@"^(?:别|不必|不要|不需要|不用|先别|如果|假如|假设|要是|算了|取消(?!静音|电脑静音))|(?:别|不要|不用|不准)(?:发给|交给|转给|转交给?)codex"))return Reject("未执行");
        Command[] Delegate()=>localOnly?Reject("这超出了本机操作范围，未转交 Codex"):[new(Op.Codex)];
        if(Has(key,@"^(?:让|叫|交给|转给|发给|转交给?)codex$"))return [new(Op.Clarify,"想让 Codex 做什么？请把需求一起说出来。")];
        if(Has(key,External)&&!Has(key,@"^(?:打开|启动|切到|切换到|切回|访问|搜|查找)"))return Delegate();
        if(Has(key,@"^(?:音乐|声音|音量|这个|那个|把它|刚才那个|把刚才那个|把声音|把音乐|把音量)(?:改一改|改下|改一下|调整一下|弄一下|处理一下|调一下|改改|调整下|改一改吧)$"))
            return [new(Op.Clarify,"请说具体的电脑操作，或说“交给 Codex”来处理刚才的请求。")];
        if(Has(key,@"^打开.+(?:项目|工程)$")&&!Has(key,"网页|浏览器|网站")&&KnownProject(key))
            return [new(Op.Clarify,"请说要切换的窗口名，或说“交给 Codex”继续这个项目。")];
        if(Has(key,@"^(?:查一下|看看|查查|查询|告诉我)(?:现在|当前|电脑|系统|的)*(?:时间|几点了?|几号|星期几|日期|声音|音量)(?:是多少|多少|多大)?$"))return [Local(body)];
        if(Routine.NeedTarget(key))return [new(Op.Clarify,Routine.AskWindow)];
        if(Forecast.Parse(body) is {} weather)
            return localOnly?Reject("天气搜索需要联网，未执行"):[weather.Command];
        var full=Local(body);
        bool search=full.Kind==Op.WebSearch||Has(key,@"^(?:搜索|搜一下|查找|在.{0,8}搜|打开.{0,10}搜)");
        bool startsDesktop=Has(key,@"^(?:打开|启动|切换|切回|切到|网页|搜索|查找|截屏|截图|播放|暂停|下一首|上一首|静音|取消静音|音量|声音|把声音|把音量)");
        if(search&&Has(key,@"(?:并|然后|顺便|再|帮我|给我)(?:帮我|给我)?(?:"+Analysis+@"|告诉我|提炼|列个|写个)"))return Delegate();
        if(!search&&!startsDesktop&&full.Kind is (Op.Codex or Op.Clarify or Op.Switch)&&WorkRequest(key))return Delegate();
        if(!search&&full.Kind==Op.Clarify&&full.Value!=""&&Has(key,Bug+"|为什么|怎么解决|并分析|并修复|帮我修改|帮我检查|帮我修复|修一下|看看.*问题"))
            return Delegate();
        if(!search&&Has(key,@"^(?:我正在|我在|刚才我在|他在|她在|我昨天|我刚刚|歌词里|我刚才在)")&&!Has(key,@"为什么|怎么|帮我|能不能|请你"))return Reject("未执行");
        if(!search&&Has(key,@"^(?:这个|那个|我的|刚才的|今天的|这首|那首|刚才这首|这个游戏的)?(?:歌|音乐|项目|游戏|代码|传送带|配色|画面)(?:真好|很好|挺好|真不错|真好看|挺好看|真有意思|好看|不错|很好看|真棒|好玩|挺好听|真好听|很好听)(?:啊|的|了)?$"))return Reject("未执行");
        if(!search&&Has(key,@"^(?:把|将)?(?:游戏|项目)(?:里|中|内|的)+(?:背景)?(?:声音|音乐|音量).*(?:调|改|降低|提高|小点|大点)"))return Delegate();
        var result=await DesktopPlan(body,ct);
        if(localOnly&&result.Any(c=>c.Kind==Op.Codex))return Delegate();
        if(localOnly&&result.Any(c=>c.Kind==Op.Skill&&SkillRequest.Parse(c.Value)?.Kind==SkillKind.Live))return Reject("开播状态查询需要联网，未执行");
        return result;
    }

    public string Describe(Command[] plan,string text){
        var c=plan[0];
        if(c.Kind==Op.Codex){
            var names=projects?.Hints(text).Select(p=>p.name).Distinct().Take(2).ToArray()??[];
            return "Codex · "+(names.Length==0?"匹配已有会话":string.Join(" / ",names))+"，发送前确认";
        }
        if(WebTargets.IsQuestion(c)||c is {Kind:Op.Clarify,Value:Forecast.AskCity})return c.Value;
        if(c.Kind==Op.Clarify)return "需要澄清 · 暂不执行";
        if(c.Kind==Op.Ignore)return c.Value.Length==0?"不执行":c.Value;
        string Step(Command a)=>a.Kind switch{
            Op.Skill=>SkillRequest.Parse(a.Value)?.Title??"未知操作",
            Op.Website=>WebTargets.WithBrowser("访问 "+WebTargets.Describe(a.Value),a.Browser),Op.WebSearch=>"网页搜索",Op.Launch=>"打开 "+Music.Name(a.Value),Op.Switch=>"查找窗口 "+a.Value,
            Op.WindowShot or Op.Arrange or Op.Place or Op.Shortcut=>Routine.Describe(a),Op.Time=>"报时",Op.Level=>"查询音量",Op.Set=>$"音量 {a.N}%",Op.Add=>$"音量 {a.N:+#;-#;0}",
            Op.Mute=>"静音",Op.Sound=>"取消静音",Op.Screenshot=>"截屏",Op.Stop=>"停止监听",Op.Help=>"帮助",
            _=>Music.Name(a.Value==""?Music.NetEase:a.Value)+Music.Verb(a.Kind)
        };
        return "EVA 本机 · "+string.Join(" → ",plan.Select(Step));
    }
}
