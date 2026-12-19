using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

namespace Luma;
partial class Floating {
    ProcessStartInfo? checkedRequest;
    Drawing.Rectangle? checkPatch;
    bool checkedPixels;
    string pixelStatus="not sampled";

    readonly List<Command> simulatedSteps=new();
    async Task<StepResult> RunLocal(Command[] plan,CancellationToken ct){
        var opened=new HashSet<string>();
        var result=await Sequence.Run(plan,async (step,index)=>{
            bool media=Music.IsControl(step.Kind);
            if(plan.Length>1||media){
                string progress=(plan.Length>1?$"{index+1}/{plan.Length} · ":"")+
                    (media?"正在请求"+Music.Verb(step.Kind)+"…":"正在执行…");
                Reply.Text=progress;Caption(progress,false,8);
            }
            if(step.Kind==Op.WebSearch)return SearchWeb(step);
            if(step.Kind==Op.Screenshot){
                var response=await Screenshot(step,ct);
                return response.StartsWith("已截屏")?new StepResult(true,response):StepResult.Fail(response);
            }
            if(checking&&step.Kind is not (Op.Level or Op.Time or Op.Help)){
                simulatedSteps.Add(step);return "模拟 "+step.Kind;
            }
            if(step.Kind==Op.Skill)return await SkillStep(step,ct);
            if(step.Kind==Op.Place)return Routine.Open(step.Value);
            if(step.Kind==Op.Shortcut)return await DesktopShortcuts.Run(step,ct);
            if(step.Kind is Op.Arrange or Op.WindowShot){
                var justOpened=opened.Contains(WindowTargets.Key(step.Value));
                if(justOpened)await Task.Delay(260,ct);
                var w=await WindowTargets.WaitFor(step.Value,justOpened,ct);
                if(step.Kind==Op.Arrange)return await WindowTargets.Arrange(w,(Layout)step.N,ct);
                return await WindowShot(step,w,ct);
            }
            if(media)return await Music.Control(actions,step,opened.Contains(step.Value),ct);
            if(step.Kind==Op.Launch&&actions.Apps.Count==0)await actions.LoadApps().WaitAsync(ct);
            ct.ThrowIfCancellationRequested();
            var outcome=Actions.BrowserActivation(step)||Actions.WeChatActivation(step)?await Task.Run(()=>actions.Execute(step),ct):actions.Execute(step);
            if(outcome.Ok&&step.Kind==Op.Launch){opened.Add(step.Value);opened.Add(WindowTargets.Key(step.Value));}
            if(outcome.Ok&&step.Kind==Op.Launch&&WindowTargets.Known(step.Value)&&!Music.IsPlayer(step.Value)&&!Actions.BrowserActivation(step)&&!Actions.WeChatActivation(step))
                return await VerifyLaunch(step.Value,outcome,ct);
            return outcome;
        },ct);
        if(result.Ok&&!ct.IsCancellationRequested&&(!preview&&!checking||modeFixture)&&!modeTesting)RememberActions(plan);
        return result;
    }

    string SearchWeb(Command cmd){
        var request=DesktopCommands.SearchRequest(cmd);
        if(checking)checkedRequest=request;
        else Process.Start(request)?.Dispose();
        return "已请求搜索「"+cmd.Value.Clip(36)+"」";
    }

    static string SaveScreen(int where,Action<Stream> write){
        var folder=Environment.GetFolderPath(where==1?Environment.SpecialFolder.DesktopDirectory:Environment.SpecialFolder.MyPictures);
        if(string.IsNullOrEmpty(folder)||!Directory.Exists(folder))throw new IOException("找不到保存目录");
        string name="EVA-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".png";
        using var output=new FileStream(Path.Combine(folder,name),FileMode.CreateNew,FileAccess.Write);
        write(output);return "已截屏 · "+(where==1?"桌面":"图片")+" / "+name;
    }
    static async Task<StepResult> WindowShot(Command step,TargetWindow w,CancellationToken ct){
        await WindowTargets.Restore(w,ct);
        BitmapSource bitmap;
        try{bitmap=await Task.Run(()=>WindowCapture.Read(w.Handle,ct),ct);}
        catch(COMException){return StepResult.Fail("系统未允许截取该窗口，请检查窗口是否受保护");}
        ct.ThrowIfCancellationRequested();
        if(!WindowTargets.Valid(w))return StepResult.Fail("目标窗口已关闭，未复制图像");
        if(step.N!=0)return SaveScreen(step.N,stream=>{
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));encoder.Save(stream);
        });
        for(int i=0;;i++){
            try{Clipboard.SetImage(bitmap);break;}
            catch(ExternalException) when(i<4){await Task.Delay(70,ct);}
            catch(ExternalException){return StepResult.Fail("剪贴板正忙，请重试");}
        }
        return "窗口已复制 · "+bitmap.PixelWidth+" × "+bitmap.PixelHeight;
    }
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    bool restoreAfterShot;
    async Task<string> Screenshot(Command cmd,CancellationToken ct){
        var area=checking?checkPatch??throw new InvalidOperationException("缺少测试色块"):DesktopCommands.PrimaryBounds();
        var previous=Opacity;
        bool activate=ShowActivated;
        restoreAfterShot=IsVisible;
        try{
            // WPF's logical opacity may already be 0 while the last composited
            // frame still includes the orb. Hide the HWND and wait for DWM.
            Opacity=0;
            if(restoreAfterShot)Hide();
            if(await Task.Run(()=>DwmFlush(),ct)<0)await Task.Delay(160,ct);
            ct.ThrowIfCancellationRequested();
            if(IsVisible)throw new InvalidOperationException("浮窗已重新打开，请再试一次");
            using var image=DesktopCommands.CapturePixels(area);
            ct.ThrowIfCancellationRequested();
            if(cmd.N!=0&&!checking)return SaveScreen(cmd.N,stream=>image.Save(stream,Drawing.Imaging.ImageFormat.Png));
            var data=new Forms.DataObject();
            data.SetImage(image);
            if(checking){
                // Exercise the real pixel path using our own test swatch, leaving the clipboard alone.
                var raw=image.GetPixel(1,1);
                var result=data.GetImage() as Drawing.Bitmap;
                pixelStatus=$"sample={raw.R},{raw.G},{raw.B} data={result!=null} opacity={Opacity}";
                checkedPixels=Opacity==0&&!IsVisible&&result!=null&&result.GetPixel(1,1).ToArgb()==raw.ToArgb()&&
                    Math.Abs(raw.R-32)<=3&&Math.Abs(raw.G-169)<=3&&Math.Abs(raw.B-112)<=3;
            }else{
                try{Forms.Clipboard.SetDataObject(data,true,5,60);}
                catch(ExternalException){return "剪贴板正忙，没能复制截图，请重试";}
            }
            return "已截屏并复制到剪贴板 · Ctrl + V 粘贴";
        }finally{
            if(!closed){
                Opacity=previous;
                if(restoreAfterShot&&!IsVisible){
                    ShowActivated=false;
                    try{Show();}finally{ShowActivated=activate;}
                }
            }
            restoreAfterShot=false;
        }
    }

    async Task CheckDesktopCommands(List<string> report){
        await actions.LoadApps();
        simulatedSteps.Clear();
        Put("EVA，打开网易云播放音乐");await Run(Input.Text,true,false);
        report.Add("musicChain="+(simulatedSteps.SequenceEqual([new Command(Op.Launch,Music.NetEase),new Command(Op.Play,Music.NetEase)])&&!pending&&unclear==""&&Input.Text=="")+" "+Reply.Text);
        simulatedSteps.Clear();
        Put("播放音乐");await Run(Input.Text,true,false);
        report.Add("musicSingle="+(simulatedSteps.SequenceEqual([new Command(Op.Play)])&&!pending&&unclear==""&&Input.Text==""));
        simulatedSteps.Clear();
        Put("先打开网易云，然后给他发消息");await Run(Input.Text,true,false);
        report.Add("noPartialExecution="+(simulatedSteps.Count==0&&!pending&&unclear=="")+" "+Reply.Text);
        simulatedSteps.Clear();Put("截屏一个软件的窗口");await Run(Input.Text,true,false);
        bool clarification=Following&&simulatedSteps.Count==0;
        Put("微信");await Run(Input.Text,true,false);
        report.Add("windowFollowUp="+(clarification&&!Following&&simulatedSteps.SequenceEqual([new Command(Op.WindowShot,"微信")])));
        simulatedSteps.Clear();
        Put("打开网页搜索哔哩哔哩");await Run(Input.Text,false,false);
        report.Add("webSearch="+(checkedRequest?.UseShellExecute==true&&checkedRequest.FileName=="https://www.bing.com/search?q="+Uri.EscapeDataString("哔哩哔哩")&&!pending));
        var swatch=new Window{
            Width=68,Height=52,Left=Left+Width/2-34,Top=Top,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            ShowActivated=false,ShowInTaskbar=false,Topmost=true,Background=new SolidColorBrush(Color.FromRgb(32,169,112))
        };
        try{
            swatch.Show();swatch.UpdateLayout();await Task.Delay(250);
            var center=swatch.PointToScreen(new Point(swatch.ActualWidth/2,swatch.ActualHeight/2));
            checkPatch=new Drawing.Rectangle((int)center.X-2,(int)center.Y-2,4,4);
            Topmost=false;Topmost=true;
            Put("截屏");await Run(Input.Text,true,false);
            report.Add("screenshot="+(checkedPixels&&Opacity==1&&!pending&&Reply.Text.Contains("已截屏"))+" clipboardUntouched=True "+pixelStatus+" "+Reply.Text);
        }finally{swatch.Close();checkPatch=null;}
    }
}
