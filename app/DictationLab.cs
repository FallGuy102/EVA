using System.Windows;

namespace Luma;
partial class Floating {
    const int DictationSeconds=20;
    const string DictationHelp="仅显示文字 · 不唤醒、不执行";
    TaskCompletionSource? dictationEnd;
    bool dictating=>dictationEnd!=null;
    bool comparing;
    void ResetDictation(){
        dictationEnd?.TrySetCanceled();
        dictationEnd=null;comparing=false;
        CompareWords.Text="";
        CompareResult.Visibility=DictateOutput.Visibility=Visibility.Collapsed;
        DictateState.Text="R2T2";
        DictateHint.Text=DictationHelp;
        DictateButton.Content="开始听写";
    }
    void UpdateDictation(){
        if(!labShown)return;
        bool installed=preview||HaoSpeech.Installed;
        DictateButton.IsEnabled=dictating||(!busy&&!pending&&!testing&&installed);
        if(!dictating&&!installed)DictateHint.Text="未找到 R2T2";
    }
    async void ToggleDictation(object sender,RoutedEventArgs e){
        if(dictationEnd!=null){
            if(sampling)dictationEnd.TrySetResult();
            else CancelTrial();
            return;
        }
        if(testing||busy||pending||checking||preview)return;
        await RunDictation();
    }
    // Same local R2T2 as daily mode. Only the read-only lab box receives text.
    async Task RunDictation(float[]? fixture=null){
        if(fixture==null&&(checking||preview))return;
        if(microphone.Listening)Stop();
        ClearTurn(false);
        modelClock.Open();
        var asr=microphone.Enhancer;
        asr.Warm();
        var session=trialToken=new CancellationTokenSource();
        var token=session.Token;
        var stop=dictationEnd=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        comparing=sampling=false;
        CompareWords.Text="";
        DictateOutput.Visibility=CompareResult.Visibility=Visibility.Collapsed;
        DictateButton.Content="取消";
        DictateState.Text="正在加载 R2T2";
        DictateHint.Text="麦克风已关 · 等待「请说话」";
        Reply.Text="仅本机听写，不执行、不转交";
        EngineScroll.ScrollToTop();
        UpdateAsr();RefreshTurn();
        var audio=new float[16000*(DictationSeconds+1)];
        int samples=0;
        bool aligned=false;
        long first=-1;
        var clock=new Stopwatch();
        try{
            var engine=await Task.Run(asr.CaptionEngine,token).WaitAsync(token);
            token.ThrowIfCancellationRequested();
            using var previewTurn=new LiveSubtitles.Turn(words=>{
                Dispatcher.InvokeAsync(()=>{
                    if(closed||trialToken!=session||!sampling)return;
                    if(first<0)first=clock.ElapsedMilliseconds;
                    CompareWords.Text=words;CompareWords.ScrollToEnd();
                    DictateOutput.Visibility=CompareResult.Visibility=Visibility.Visible;
                });
            });
            async Task Preview(){
                try{await previewTurn.Decode(engine,token,null);}
                catch(Exception){/* Final recognition is independent of preview failures. */}
            }
            var previewTask=Preview();
            void Push(float[] block){
                if(token.IsCancellationRequested||block.Length==0)return;
                if(samples+block.Length>audio.Length){stop.TrySetResult();return;}
                aligned|=microphone.EchoActive;
                block.CopyTo(audio,samples);samples+=block.Length;
                if(previewTurn.Active)previewTurn.Add(block.ToArray());
            }
            readCycle++;
            if(fixture==null)microphone.Start(dictation:Push);
            sampling=true;clock.Restart();
            CompareStatus.Text="R2T2 · 临时字幕";
            DictateState.Text="请说话";
            DictateHint.Text=$"直接说，停顿也会继续听 · 最长 {DictationSeconds} 秒";
            DictateButton.Content="结束听写";
            tray.Text="EVA · 纯听写，不执行命令";
            RefreshTurn();
            if(fixture!=null){
                foreach(var part in fixture.Chunk(800)){
                    token.ThrowIfCancellationRequested();
                    Push(part);
                    await Task.Delay(50,token);
                }
                stop.TrySetResult();
            }
            await Task.WhenAny(stop.Task,Task.Delay(TimeSpan.FromSeconds(DictationSeconds),token));
            token.ThrowIfCancellationRequested();
            sampling=false;comparing=true;
            DictateButton.Content="取消";
            DictateState.Text="正在定稿";
            DictateHint.Text="结束收音 · R2T2 确认整句";
            if(fixture==null)await microphone.EndDictation();
            token.ThrowIfCancellationRequested();
            string echo=!microphone.EchoEnabled?"消回声已关":!microphone.EchoReady?"仅麦克风":aligned?"检测到外放回声":"";
            readCycle++;microphone.Stop();
            tray.Text="EVA · 麦克风已关";
            previewTurn.Dispose();
            CompareStatus.Text="R2T2 · 正在定稿";
            var clip=audio[..samples];
            var final=await Task.Run(()=>{
                try{return token.IsCancellationRequested?"":asr.Dictate(clip);}
                finally{Array.Clear(clip);}
            });
            token.ThrowIfCancellationRequested();
            CompareWords.Text=final.Length==0?"未识别到文字":final;
            DictateOutput.Visibility=CompareResult.Visibility=Visibility.Visible;
            DictateState.Text="R2T2";
            CompareStatus.Text="R2T2 · 整句";
            DictateHint.Text="已关麦"+(echo==""?"":" · "+echo)+(first>=0?$" · 首字 {first/1000.0:F1} 秒":"");
            DictateButton.Content="再试一次";
            dictationEnd=null;comparing=false;
            CancelTrial();RefreshTurn();
            await previewTask;
        }catch(Exception ex){
            if(!closed&&trialToken==session){
                CancelTrial();
                DictateHint.Text="听写中断 · 已关麦";
                Reply.Text=ex is TimeoutException?"听写超时，请重试":"听写未完成 · "+ex.Message.Clip(36);
            }
        }finally{Array.Clear(audio);}
    }
}
