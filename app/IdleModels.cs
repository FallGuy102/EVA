using System.Windows;
using System.Windows.Input;
namespace Luma;

// Only a closed microphone starts this clock. Muting the speaker, hiding
// the window, silence, and the pause between wake word and command do not.
sealed class MicOffClock {
    public const int Default=10,Max=1440;
    public int Minutes=Default;
    long? since;
    public void Open()=>since=null;
    public long Remaining(long now){
        since??=now;
        return Math.Max(0,Minutes*60000L-(now-since.Value));
    }
    public static int Read(JsonElement e)=>e.TryGetProperty("modelIdleMinutes",out var value)
        &&value.ValueKind==JsonValueKind.Number&&value.TryGetInt32(out int n)&&n is >=0 and <=Max?n:Default;
}

partial class Floating {
    readonly MicOffClock modelClock=new();
    Task unloading=Task.CompletedTask;
    bool unloadFailed;
    bool ModelsAsleep=>!brain.Active&&microphone.Enhancer.Sleeping;
    void StartVoiceModels(){
        modelClock.Open();
        microphone.Enhancer.Warm();
        _=brain.Start();
    }
    void InitModels(){
        IdleMinutes.Text=modelClock.Minutes.ToString();
        brain.OnDemand=true;
        if(modelClock.Minutes!=0)StartVoiceModels();
        CheckModels(Environment.TickCount64);
    }
    void CheckModels(long now){
        if(closed)return;
        var inUse=microphone.Listening||testing||dictating;
        if(inUse)modelClock.Open();
        long remaining=inUse?0:modelClock.Remaining(now);
        bool workingNow=busy||microphone.Speaking||microphone.Enhancer.Decoding;
        if(!inUse&&!workingNow&&remaining==0&&unloading.IsCompleted&&(!ModelsAsleep||index.Connected))
            unloading=ReleaseModels();
        if(!labShown)return;
        IdleHint.Text=inUse?"使用语音中 · 关麦后计时":
            !unloading.IsCompleted?"正在释放内存和显存":
            unloadFailed?"释放未完成 · 请检查模型进程":
            ModelsAsleep?"已休眠 · 开麦时自动加载":
            remaining==0?"任务结束后释放":
            $"还剩 {(remaining+999)/60000}:{(remaining+999)/1000%60:00} · 开麦取消";
    }
    async Task ReleaseModels(){
        // Detach each old resource on the dispatcher before yielding. A new
        // request can immediately acquire a fresh worker or rearm a warmup.
        unloadFailed=false;
        try{
            await Task.WhenAll(brain.Unload(),microphone.Enhancer.Unload(),Task.Run(index.Disconnect));
            if(!closed&&ModelsAsleep)
                await Task.Run(()=>GC.Collect(GC.MaxGeneration,GCCollectionMode.Aggressive,true,true));
        }catch(Exception){unloadFailed=true;}
    }
    void ChangeIdleMinutes(int n){
        n=Math.Clamp(n,0,MicOffClock.Max);
        IdleMinutes.Text=n.ToString();
        if(n==modelClock.Minutes)return;
        modelClock.Minutes=n;
        SaveSettings();
        if(!preview)CheckModels(Environment.TickCount64);
    }
    void CommitIdleMinutes(object sender,RoutedEventArgs e){
        if(int.TryParse(IdleMinutes.Text.Trim(),out int n)&&n is >=0 and <=MicOffClock.Max)ChangeIdleMinutes(n);
        else IdleMinutes.Text=modelClock.Minutes.ToString();
    }
    void StepIdleMinutes(object sender,RoutedEventArgs e)=>ChangeIdleMinutes(modelClock.Minutes+(sender==IdleLess?-1:1));
    void IdleKey(object sender,KeyEventArgs e){
        if(e.Key==Key.Enter){CommitIdleMinutes(sender,e);Keyboard.ClearFocus();}
        else if(e.Key==Key.Up||e.Key==Key.Down)ChangeIdleMinutes(modelClock.Minutes+(e.Key==Key.Up?1:-1));
        else return;
        e.Handled=true;
    }
}
