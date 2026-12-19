using System.Windows.Automation;
using System.Windows;
using Condition=System.Windows.Automation.Condition;

namespace Luma;

// Only the user's literal request supplies a target. Not part of downloaded
// lessons, model plans, implicit follow-up replies, or arbitrary-coordinate input.
sealed record NamedButton(string App,string Label,int Ordinal=0) {
    const string Verb=@"(?:点击(?:一下)?|点一下|按一下|按下|单击|戳一下|点)";
    const string Which=@"^第(?<n>[零〇一二两三四五六七八九十0-9]{1,3})个";
    static readonly Regex Direct=new("^"+Verb+@"(?<target>.+)$",RegexOptions.CultureInvariant);
    static readonly Regex InApp=new(@"^(?:在|去|切换到|切到)?(?<app>[^，,。]{1,35}?)(?:里面|里|上面|中|上|窗口)?[，,]?(?:帮我|给我)?"+Verb+@"(?<target>.+)$",RegexOptions.CultureInvariant);
    static readonly Regex Qualified=new(@"^(?<app>.{1,35}?)(?:里面的?|里的?|上的|中的|的)(?<name>.+)$",RegexOptions.CultureInvariant);
    static readonly string[] Common=WindowTargets.RegisteredNames
        .Concat(["网易云","谷歌浏览器","谷歌","微软浏览器","文件资源管理器","codex","wechat","cloudmusic","当前窗口","当前软件"])
        .Where(x=>x!="设置").OrderByDescending(x=>x.Length).ToArray();
    internal string Where=>App.Length==0?"当前窗口":App;
    internal string What=>(Ordinal>0?"第"+Ordinal+"个":"")+"「"+Label+"」";
    internal string Preview=>"本机点击 · "+Where+" · "+What+(Sensitive?" · 需确认":"");
    // Explicit, local dictation is a one-step operation. Do not exempt
    // composite names such as "允许使用麦克风" or "录音并发送".
    internal bool Sensitive=>Key(Label) switch{
        "语音" or "听写" or "开始听写" or "语音输入" or "语音听写" or "语音录入" or "语音识别" or
        "语音转文字" or "麦克风" or "话筒" or "录音" or "dictation" or "dictate" or "microphone" or "voiceinput"=>false,
        var key=>Regex.IsMatch(key,@"删除|清空|移除|卸载|发送|提交|确认|确定|同意|允许|授权|付款|支付|购买|下单|转账|分享|发布|上传|订阅|退出|关机|重启|关闭|强制|拨打|呼叫|通话|接听|录音|录制|听写|麦克风|摄像头|共享|执行|运行|安装|delete|remove|send|submit|confirm|allow|approve|purchase|pay|buy|order|install|publish|share|record|dictate|microphone|call|grant|transfer|checkout|close|quit|shutdown|^ok$",RegexOptions.IgnoreCase)
    };
    internal static NamedButton? Parse(string input){
        if(input.Length>100||input.IndexOfAny(['?','？','\r','\n'])>=0||CodexDictation.Matches(input))return null;
        string s=Regex.Replace(input.Trim(),@"\s+","").TrimEnd('。','！','!','吧');
        if(Regex.IsMatch(s,@"^(?:别|不|不要|如果|假如|能否|是否|怎么|如何|为什么|看看|教我|帮我写|取消|停止|禁止)|不要|别点击|别点|别按|然后|接着|之后|再点|再按|并且|同时|(?:吗|么|呢)$"))return null;
        s=Regex.Replace(s,@"^(?:麻烦你?|请你?|帮我|给我|替我|现在){1,4}","");
        if(Regex.IsMatch(s,"^"+Verb+"$")||s.StartsWith("点开")||s.StartsWith("点进"))return null;
        var m=Direct.Match(s);
        string app="",target="";
        if(m.Success){
            target=m.Groups["target"].Value;
            if(target.StartsWith("进去")||target.StartsWith("进入"))return null;
            if(!target.StartsWith('「')&&!target.StartsWith('“')&&!target.StartsWith('"')){
                var q=Qualified.Match(target);
                if(q.Success&&!target.StartsWith("我的")){app=q.Groups["app"].Value;target=q.Groups["name"].Value;}
                else if(target.EndsWith("按钮")&&Common.FirstOrDefault(x=>target.Length>x.Length+2&&target.StartsWith(x,StringComparison.OrdinalIgnoreCase)) is {} prefix){
                    app=target[..prefix.Length];target=target[prefix.Length..];
                }
            }
        }else{
            m=InApp.Match(s);
            if(!m.Success)return null;
            app=m.Groups["app"].Value;target=m.Groups["target"].Value;
            if(!s.StartsWith('在')&&!s.StartsWith('去')&&!s.StartsWith("切")&&!WindowTargets.Known(app)&&!target.EndsWith("按钮"))return null;
            if(app.StartsWith("打开")||Regex.IsMatch(app,"不要|别|禁止|请勿|如果|能不能|如何|怎么|搜索|告诉|让我|帮我写|给游戏|写个|开发|添加|交给|发给"))return null;
        }
        // Keep URL, streaming-room and search requests on their own paths.
        if(Regex.IsMatch(target,@"直播间|官网|网址|网站|https?[:：]|www\.|^进入|^进去|^进到|[，,。;；]|/|\\")||
           app.IndexOfAny(['，',',','。','/','\\',':'])>=0)return null;
        if(Regex.IsMatch(app,"如果|不要|怎么|取消|禁止|请勿|别再|能否|是否|帮我写|打开|搜索"))return null;
        target=Regex.Replace(target,@"^(?:那个|这个|名为|叫做|叫)","");
        int ordinal=0;
        var pos=Regex.Match(target,Which);
        if(pos.Success){
            ordinal=Actions.Number(pos.Groups["n"].Value);
            if(ordinal<1||ordinal>99)return null;
            target=target[pos.Length..];
        }
        target=Regex.Replace(target,@"(?:的)?(?:按钮|按键|图标|键)$","").Trim('「','」','“','”','"','\'');
        if(target.Length is 0 or >48||target is "一下" or "这里" or "那里" or "它" or "这个" or "那个"||target.StartsWith("第")&&target.Contains("个"))return null;
        if(app.Length>0&&WindowTargets.Key(app)=="")app="";
        return new(app,target,ordinal);
    }

    // Only whole names and known translations. No substring or fuzzy action.
    static readonly string[][] Equivalents=[
        ["设置","settings","preferences"],["搜索","search"],["返回","后退","back","goback"],
        ["前进","forward"],["刷新","重新加载","reload","refresh"],
        ["新建标签页","新标签页","新建标签","newtab","newtabpage"],
        ["下载","downloads","download"],["收藏夹","favorites","bookmarks"],
        ["播放","play"],["暂停","pause"],["下一首","下一曲","nexttrack","nextsong","next"],
        ["上一首","上一曲","previoustrack","previoussong","previous","prev","pre"],
        ["静音","mute"],["取消静音","unmute"],["全屏","fullscreen"],["历史记录","history"],
        ["最小化","minimize"],["最大化","maximize"],["还原","restore"],["保存","save"],
        ["复制","copy"],["粘贴","paste"],["撤销","undo"],["重做","redo"],
        ["取消","cancel"],["关闭","close"],["帮助","help"],["打印","print"]
    ];
    internal static string Key(string value){
        string s=Regex.Replace(value.Trim().ToLowerInvariant(),@"\s+","");
        return Regex.Replace(s,@"(?:[（(](?:ctrl|alt|shift|win|command|f\d)(?:[^()（）]{0,20})[)）]|…|\.{3})$","");
    }
    internal int Grade(string actual){
        if(actual.Length>100)return 0;
        string wanted=Key(Label),offered=Key(actual);
        if(wanted==""||offered=="")return 0;
        if(wanted==offered)return 2;
        return Equivalents.Any(g=>g.Contains(wanted)&&g.Contains(offered))?1:0;
    }
    internal TargetWindow Resolve(){
        var w=WindowTargets.Resolve(App);
        if(App!=""&&!WindowTargets.Known(App)){
            string k=WindowTargets.Key(App),title=Sys.Clean(w.Title);
            if(k!=w.App&&k!=title&&!title.EndsWith("-"+k)&&!title.EndsWith("—"+k))
                throw new InvalidOperationException("无法确认软件，请切到目标窗口后说「点击"+Label+"按钮」");
        }
        return w;
    }
    internal sealed record Hit(AutomationElement Element,string Name,Rect Bounds,int Rank,bool Composer=false);
    static readonly Condition ButtonType=new OrCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.SplitButton));
    internal List<Hit> Find(TargetWindow w,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        if(!WindowTargets.Valid(w))throw new InvalidOperationException("目标窗口已关闭");
        if(CodexDictation.ForWindow(this,w)){
            var (button,_)=CodexDictation.Locate(w,ct);
            return [new Hit(button,button.Current.Name,button.Current.BoundingRectangle,2,true)];
        }
        return FindIn(AutomationElement.FromHandle(w.Handle),ct);
    }
    internal List<Hit> FindIn(AutomationElement root,CancellationToken ct){
        var bounds=root.Current.BoundingRectangle;
        var cache=new CacheRequest();
        foreach(var prop in new[]{AutomationElement.NameProperty,AutomationElement.IsEnabledProperty,
                AutomationElement.IsOffscreenProperty,AutomationElement.BoundingRectangleProperty})cache.Add(prop);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase){Label};
        foreach(var group in Equivalents)if(group.Contains(Key(Label)))names.UnionWith(group);
        var props=names.Select(n=>(Condition)new PropertyCondition(AutomationElement.NameProperty,n,PropertyConditionFlags.IgnoreCase)).ToArray();
        var byName=new AndCondition(ButtonType,props.Length==1?props[0]:new OrCondition(props));
        // Some CEF apps expose duplicate, hidden document trees. Media controls
        // normally live in a compact playback bar. Scope the name query to it,
        // never infer which button to click from its position.
        if(Regex.IsMatch(Key(Label),@"^(?:上一首|下一首|上一曲|下一曲|播放|暂停|静音|取消静音|play|pause|next|prev|previous)$")){
            var bars=MediaBars(root,bounds,ct);
            if(bars.Count>0){
                var controls=Best(bars.SelectMany(x=>Scan(x,byName)).ToList());
                if(controls.Count>0)return controls;
                if(root.Current.ClassName=="OrpheusBrowserHost")return [];
            }
        }
        var first=Scan(root,byName);
        if(first.Count>0)return first;
        ct.ThrowIfCancellationRequested();
        return Scan(root,ButtonType);
        List<Hit> Scan(AutomationElement container,Condition filter){
            var hits=new List<Hit>();
            using(cache.Activate()){
                var all=container.FindAll(TreeScope.Descendants,filter);
                foreach(AutomationElement candidate in all){
                    ct.ThrowIfCancellationRequested();
                    var info=candidate.Cached;
                    if(info.IsOffscreen||!info.IsEnabled)continue;
                    var r=info.BoundingRectangle;
                    if(r.IsEmpty||r.Width<=0||r.Height<=0||!r.IntersectsWith(bounds))continue;
                    int rank=Grade(info.Name);
                    if(rank!=0)hits.Add(new(candidate,info.Name,r,rank));
                }
            }
            return Best(hits);
        }
    }
    static List<AutomationElement> MediaBars(AutomationElement root,Rect bounds,CancellationToken ct){
        var bars=new List<AutomationElement>();
        if(bounds.IsEmpty)return bars;
        var cef=root.FindFirst(TreeScope.Children,new PropertyCondition(AutomationElement.ClassNameProperty,"CefBrowserWindow"));
        if(cef==null)return bars;
        Queue<(AutomationElement node,int level)> queue=new();
        queue.Enqueue((cef,0));
        var request=new CacheRequest();
        request.Add(AutomationElement.IsOffscreenProperty);
        request.Add(AutomationElement.BoundingRectangleProperty);
        request.Add(AutomationElement.ControlTypeProperty);
        using(request.Activate()){
            for(int i=0;i<18&&queue.TryDequeue(out var pair);i++){
                ct.ThrowIfCancellationRequested();
                if(pair.level>8)break;
                var children=pair.node.FindAll(TreeScope.Children,Condition.TrueCondition);
                foreach(AutomationElement child in children){
                    var data=child.Cached;
                    var r=data.BoundingRectangle;
                    if(data.IsOffscreen||r.IsEmpty||r.Width<bounds.Width*.52||r.Height<24||!r.IntersectsWith(bounds))continue;
                    if(r.Height<=bounds.Height*.22&&r.Bottom>=bounds.Bottom-bounds.Height*.10)bars.Add(child);
                    else if(r.Height>=bounds.Height*.7&&r.Width>=bounds.Width*.82&&
                        (data.ControlType==ControlType.Document||data.ControlType==ControlType.Custom||data.ControlType==ControlType.Pane))
                        queue.Enqueue((child,pair.level+1));
                }
                if(bars.Count>0)break;
            }
        }
        return bars;
    }
    internal static List<Hit> Best(List<Hit> hits){
        if(hits.Count==0)return hits;
        int top=hits.Max(x=>x.Rank);
        return hits.Where(h=>h.Rank==top).OrderBy(h=>h.Bounds.Top).ThenBy(h=>h.Bounds.Left).ToList();
    }
    internal Hit Pick(List<Hit> hits){
        if(hits.Count==0)throw new InvalidOperationException("没找到可点的「"+Label+"」，请检查按钮名称和可见性");
        if(hits.Count>1&&Ordinal==0)throw new InvalidOperationException("有 "+hits.Count+" 个同名按钮，按从上到下、从左到右说「点击第几个"+Label+"」");
        if(Ordinal>hits.Count)throw new InvalidOperationException("只找到 "+hits.Count+" 个匹配按钮，未点击");
        return hits[Math.Max(0,Ordinal-1)];
    }
    internal static Action? Activation(AutomationElement element){
        if(element.TryGetCurrentPattern(InvokePattern.Pattern,out var invoke)&&invoke is InvokePattern press)return press.Invoke;
        if(element.TryGetCurrentPattern(TogglePattern.Pattern,out var toggle)&&toggle is TogglePattern flip)return flip.Toggle;
        if(element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out var expand)&&expand is ExpandCollapsePattern menu&&
            menu.Current.ExpandCollapseState==ExpandCollapseState.Collapsed)return menu.Expand;
        return null;
    }
    internal static bool StillVisible(Hit hit){
        if(hit.Composer&&!CodexDictation.Usable(hit.Element))return false;
        var info=hit.Element.Current;
        return info.IsEnabled&&!info.IsOffscreen&&info.Name==hit.Name&&info.BoundingRectangle==hit.Bounds&&
            (info.ControlType==ControlType.Button||info.ControlType==ControlType.SplitButton);
    }
    internal async Task<string> Run(Window owner,CancellationToken ct){
        var w=Resolve();
        if(Sensitive&&MessageBox.Show(owner,"在 "+w.App+" 中点击"+What+"？","EVA · 确认按钮",
           MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return "已取消点击";
        ct.ThrowIfCancellationRequested();
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(4500);var token=limit.Token;
        try{
            if(!await WindowTargets.Focus(w,token))return "请先切到目标窗口";
            bool composer=await Task.Run(()=>{
                if(!WindowTargets.IsFocused(w))throw new InvalidOperationException("目标窗口已变化，未点击");
                var hit=Pick(Find(w,token));
                var fire=Activation(hit.Element)??throw new InvalidOperationException("这个按钮没有提供可用的点击接口");
                CodexDictation.InvokeOnce(()=>(!hit.Composer||CodexDictation.ForWindow(this,w))&&StillVisible(hit)&&WindowTargets.IsFocused(w),fire,token);
                return hit.Composer;
            },token).WaitAsync(token);
            return composer?"已点击 Codex 听写 · 请看输入框":"已点击 "+What;
        }catch(OperationCanceledException) when(!ct.IsCancellationRequested){return "按钮响应超时，请查看目标窗口";}
        catch(ElementNotAvailableException){return "按钮已变化，请重新说出目标";}
        catch(COMException){return "目标软件暂时无法响应点击";}
    }
}
