using System.Windows.Automation;
using NAudio.CoreAudioApi;
using Windows.Media.Control;
using PlayerStatus=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Luma;

static class BoundControls {
    // All UIA requests run on a worker (MTA). Validate the window and its owner
    // again immediately before a single write. Never synthesize keystrokes.
    static readonly SemaphoreSlim one=new(1,1);
    internal static async Task<StepResult> Run(TargetWindow window,SkillRequest task,CancellationToken cancel,bool fixture=false){
        if(!await one.WaitAsync(0,cancel))return StepResult.Fail("上次控件查询还在结束，请稍后再试");
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(1550);
        var ct=limit.Token;
        try{
            return await Task.Run(()=>{
                try{return Inspect(window,task,ct,fixture);}
                catch(Exception) when(!ct.IsCancellationRequested){return StepResult.Fail("控件不可用，未确认操作");}
                finally{one.Release();}
            }).WaitAsync(ct);
        }catch(OperationCanceledException) when(!cancel.IsCancellationRequested){return StepResult.Fail("应用响应超时，结果未确认");}
    }
    static bool SafeElement(AutomationElement item,AutomationElement root,int pid){
        var node=item;
        for(int i=0;i<32&&node!=null;i++){
            if(node.Current.IsPassword||node.Current.ProcessId!=pid)return false;
            if(Automation.Compare(node,root))return true;
            node=TreeWalker.ControlViewWalker.GetParent(node);
        }
        return false;
    }
    static StepResult Inspect(TargetWindow win,SkillRequest request,CancellationToken ct,bool fixture){
        bool Bound()=>fixture?win.Pid==Environment.ProcessId:WindowTargets.Valid(win)&&WindowTargets.Belongs(win,request.Target);
        if(!Bound())return StepResult.Fail("目标窗口已更换");
        var root=AutomationElement.FromHandle(win.Handle);
        var type=request.Action switch{
            "按钮"=>ControlType.Button,"选项卡"=>ControlType.TabItem,"复选框" or "开关"=>ControlType.CheckBox,_=>ControlType.Edit
        };
        bool write=request.Kind==SkillKind.SearchBox;
        var filter=new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,type),
            new PropertyCondition(AutomationElement.IsOffscreenProperty,false),
            new PropertyCondition(AutomationElement.IsPasswordProperty,false));
        AutomationElement? target=null;
        foreach(AutomationElement element in root.FindAll(TreeScope.Descendants,filter)){
            ct.ThrowIfCancellationRequested();
            if(!SafeElement(element,root,(int)win.Pid))continue;
            var name=Sys.Clean(element.Current.Name);
            if(write){
                if(!Regex.IsMatch(name,@"^(?:搜索|搜索内容|搜索框|搜索音乐|搜索歌曲|搜索歌曲歌手专辑|搜索联系人|查找|search|searchbox|find|searchmusic|searchsongs)(?:\.*)?$")&&
                    !Regex.IsMatch(element.Current.AutomationId,@"^(?:SearchBox|SearchInput|SearchTextBox|SearchField|SearchEdit|MusicSearch|PART_SearchBox)$",RegexOptions.IgnoreCase))continue;
            }else if(name!=request.Argument&&name!=request.Argument+request.Action)continue;
            if(target!=null)return StepResult.Fail("有多个匹配控件，未操作");
            target=element;
        }
        if(target==null)return StepResult.Fail("窗口未提供可用的"+(write?"搜索框":request.Action)+"，未操作");
        if(!Bound()||!SafeElement(target,root,(int)win.Pid))return StepResult.Fail("目标已改变，未操作");
        if(!write){
            var box=root.Current.BoundingRectangle;
            var rect=target.Current.BoundingRectangle;
            if(box.IsEmpty||rect.IsEmpty)return StepResult.Fail("找到了控件，但没有可用的位置");
            var px=(rect.X+rect.Width/2-box.X)/Math.Max(1,box.Width);
            var py=(rect.Y+rect.Height/2-box.Y)/Math.Max(1,box.Height);
            var area=(py<.33?"上":py>.67?"下":"中")+(px<.33?"方偏左":px>.67?"方偏右":"部");
            return request.Argument+request.Action+"在窗口"+area+(target.Current.IsEnabled?"":" · 当前不可用");
        }
        if(!target.Current.IsEnabled||!target.TryGetCurrentPattern(ValuePattern.Pattern,out var obj)||obj is not ValuePattern field||field.Current.IsReadOnly)
            return StepResult.Fail("搜索框不支持直接输入");
        if(field.Current.Value==request.Argument)return "搜索词已在框中";
        if(field.Current.Value.Length!=0)return StepResult.Fail("搜索框已有内容，请先清空");
        ct.ThrowIfCancellationRequested();
        if(!Bound()||!SafeElement(target,root,(int)win.Pid))return StepResult.Fail("目标已改变，未输入");
        ct.ThrowIfCancellationRequested();
        field.SetValue(request.Argument);
        for(int i=0;i<4;i++){
            ct.ThrowIfCancellationRequested();
            if(!Bound()||!SafeElement(target,root,(int)win.Pid))break;
            if(field.Current.Value==request.Argument)return "已填入并核对搜索词 · 没有按回车";
            Thread.Sleep(40);
        }
        return StepResult.Fail("应用尚未确认搜索词，不重复输入");
    }
}

partial class Floating {
    readonly StreamStatus streams=new();
    static async Task<StepResult> PlayerSkill(SkillRequest s,CancellationToken ct){
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(1800);
        try{
            var token=timeout.Token;
            var current=s.Target==""?(await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(token)).GetCurrentSession():await Music.Find(s.Target,token);
            if(current==null)return StepResult.Fail("没有找到可读取的播放会话");
            var state=current.GetPlaybackInfo().PlaybackStatus;
            if(state is PlayerStatus.Changing or PlayerStatus.Closed)return StepResult.Fail("播放器状态未稳定");
            if(state!=PlayerStatus.Playing)return state==PlayerStatus.Paused?"当前已暂停":"当前没有播放";
            if(s.Action=="check")return "当前正在播放";
            return await Music.Send(current,new(Op.Pause,s.Target),s.Target==""?"当前播放器":Music.Name(s.Target),token);
        }catch(OperationCanceledException) when(!ct.IsCancellationRequested){return StepResult.Fail("播放器未响应");}
    }
    internal static bool Meets(SkillRequest request,int current)=>request.Action=="above"?current>request.Threshold:current<request.Threshold;
    static StepResult VolumeSkill(SkillRequest s,CancellationToken ct){
        using var devices=new MMDeviceEnumerator();
        using var dev=devices.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
        var v=dev.AudioEndpointVolume;
        int now=(int)Math.Round(v.MasterVolumeLevelScalar*100);
        if(!Meets(s,now))return "当前音量 "+now+"% · 条件未满足，保持不变";
        ct.ThrowIfCancellationRequested();
        int n=int.Parse(s.Argument);
        v.MasterVolumeLevelScalar=n/100f;
        int after=(int)Math.Round(v.MasterVolumeLevelScalar*100);
        return new(Math.Abs(after-n)<=1,"当前音量 "+after+"%"+(Math.Abs(after-n)>1?" · 未达到目标":""));
    }
    async Task<StepResult> SkillStep(Command command,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        var s=SkillRequest.Parse(command.Value);
        if(s==null)return StepResult.Fail("无法验证操作");
        if(s.Kind==SkillKind.Live)return await streams.Check(s,actions.Execute,ct);
        if(s.Kind==SkillKind.Volume)return VolumeSkill(s,ct);
        if(s.Kind==SkillKind.Player)return await PlayerSkill(s,ct);
        var bound=WindowTargets.Bound(s.Target);
        ct.ThrowIfCancellationRequested();
        if(s.Kind is SkillKind.SearchBox or SkillKind.Locate){
            if(bound==null)return StepResult.Fail("请先打开「"+s.Target+"」并显示目标控件");
            return await BoundControls.Run(bound,s,ct);
        }
        if(s.Action=="check")return s.Target+(bound==null?" · 没找到可见窗口":" · 窗口已打开");
        if(bound==null&&s.Action is "ensure" or "activate"){
            if(actions.Apps.Count==0)await actions.LoadApps().WaitAsync(ct);
            var launch=actions.Local("打开"+s.Target);
            if(launch.Kind!=Op.Launch)return StepResult.Fail("未找到可启动的应用");
            ct.ThrowIfCancellationRequested();
            var sent=await Task.Run(()=>actions.Execute(launch),ct);
            if(!sent.Ok)return sent;
            return await VerifyLaunch(s.Target,sent,ct);
        }
        if(bound==null)return "没找到目标窗口，未更改";
        if(s.Action=="ensure")return "窗口已经打开，无需重复启动";
        if(s.Action is "focus" or "activate")return await WindowTargets.Focus(bound,ct)?"已切回"+s.Target:StepResult.Fail("未能切回"+s.Target);
        if(actions.Local("把"+s.Target+"窗口"+s.Argument) is {Kind:Op.Arrange} layout)
            return await WindowTargets.Arrange(bound,(Layout)layout.N,ct);
        return StepResult.Fail("不支持这种窗口布局");
    }
    static async Task<StepResult> VerifyLaunch(string key,StepResult sent,CancellationToken ct){
        // Re-observe rather than submitting the launch a second time.
        for(int i=0;i<9;i++){
            ct.ThrowIfCancellationRequested();
            if(WindowTargets.Bound(key)!=null)return "已确认窗口 · "+key;
            if(i<8)await Task.Delay(130,ct);
        }
        return StepResult.Fail(sent.Text+" · 尚未找到窗口，未重复打开");
    }
}
