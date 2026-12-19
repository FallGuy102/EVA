using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Controls;
namespace Luma;
static class ReleaseCheck {
    // All real application probes are selection only. No focus or invocation.
    static void ExerciseButton(Action<string,bool> check){
        // This invisible, non-activating fixture belongs to the test process.
        // Never invoke an element from another process.
        var window=new Window{ShowInTaskbar=false,ShowActivated=false,Opacity=0,Width=300,Height=230,
            WindowStyle=WindowStyle.None,IsHitTestVisible=false,Left=1,Top=1};
        var stack=new StackPanel();
        window.Content=stack;
        int first=0,second=0;
        var a=new Button{Content="Play",Height=54};
        var b=new Button{Content="Play",Height=54};
        a.Click+=(_,_)=>first++;
        b.Click+=(_,_)=>second++;
        stack.Children.Add(a);stack.Children.Add(b);
        stack.Children.Add(new Button{Content="Play",Height=54,IsEnabled=false});
        try{
            window.Show();window.UpdateLayout();
            nint hwnd=new WindowInteropHelper(window).Handle;
            var loop=new DispatcherFrame();
            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(6)};
            timer.Tick+=(_,_)=>loop.Continue=false;timer.Start();
            var job=Task.Run(()=>{
                var root=AutomationElement.FromHandle(hwnd);
                var cmd=NamedButton.Parse("点击第二个播放按钮")!;
                var list=cmd.FindIn(root,CancellationToken.None);
                if(list.Count!=2)throw new InvalidOperationException("visible controls "+list.Count);
                var hit=cmd.Pick(list);
                var invoke=NamedButton.Activation(hit.Element)??throw new InvalidOperationException("no Invoke");
                CodexDictation.InvokeOnce(()=>hit.Element.Current.ProcessId==Environment.ProcessId&&NamedButton.StillVisible(hit),invoke,CancellationToken.None);
            });
            _=job.ContinueWith(_=>window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>loop.Continue=false)),TaskScheduler.Default);
            Dispatcher.PushFrame(loop);timer.Stop();
            if(!job.IsCompleted)throw new TimeoutException("fixture");
            job.GetAwaiter().GetResult();
            window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            check("real UIA fixture only second enabled button clicked",first==0&&second==1);
        }finally{window.Close();}
    }    public static void Run(){
        string path=Path.Combine(Sys.Home,"verification.txt");
        void Check(string name,bool ok){
            File.AppendAllText(path,(ok?"PASS ":"FAIL ")+name+Environment.NewLine);
            if(!ok)Environment.ExitCode=1;
        }
        File.WriteAllText(path,"");
        try{
            Check("no bundled user configuration",!File.Exists(Path.Combine(Sys.Home,"projects.json")));
            Check("ordinary button",NamedButton.Parse("点击第二个播放按钮") is {Sensitive:false});
            Check("sensitive button",NamedButton.Parse("点击发送按钮") is {Sensitive:true});
            ExerciseButton(Check);
            using(var wake=new LiveWake())
            using(var speaker=new VoiceGuard(false,trainingPair:true))
            using(var filter=new NoiseFilter())Check("KWS / speaker / denoise",true);
            using(var asr=new HaoSpeech())Check("R2T2 "+HaoSpeech.Backend,asr.Alive);
            using var brain=new Brain();
            Task.Run(brain.Start).GetAwaiter().GetResult();
            Check("Qwen "+brain.State,brain.Ready);
            Task.Run(async()=>{
                try{
                    using var index=new ThreadIndex(brain);
                    await index.Refresh();
                    File.AppendAllText(path,index.Connected?"Codex connected\n":"Codex not connected\n");
                    if(index.Connected){
                        Directory.CreateDirectory(DotRouter.Home);
                        using var rpc=new AppRpc(true);
                        await rpc.Initialize(CancellationToken.None);
                        var list=await rpc.Call("model/list",new{limit=100},CancellationToken.None);
                        var ok=list.GetProperty("data").EnumerateArray().Any(m=>m.Str("model")==DotRouter.Model||m.Str("id")==DotRouter.Model);
                        File.AppendAllText(path,ok?"Astra listed\n":"Astra not listed\n");
                    }
                }catch(Exception e){File.AppendAllText(path,"Codex optional "+e.GetType().Name);}
            }).GetAwaiter().GetResult();
        }catch(Exception e){Check(e.GetType().Name+" "+e.Message,false);}
    }
}
