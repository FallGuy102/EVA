using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Luma;

partial class Floating {
    bool Following=>pending||unclear!=""&&DateTime.Now<clarifyUntil;
    bool WaitingForDot=>!Following&&DateTime.Now>=freeUntil;
    string ReadyCue=>WaitingForDot?DotWake.Cue:"可以说下一句";
    // One visible turn. Keep the acoustic splitter running during the initial
    // syllables, even though the UI is already accepting the next command.
    bool HomeTurn=>!microphone.Strict&&AwaitingCommand&&!Following&&!testing&&!busy&&!microphone.Speaking;
    void OpenHomeTurn(){
        if(microphone.Strict||testing||Following||microphone.Speaking)return;
        if(busy){heldWakeUntil=DateTime.Now.AddSeconds(3);return;}
        if(!AwaitingCommand)freeUntil=DateTime.Now.AddSeconds(12);
    }
    void FastLight(){
        if(!microphone.Strict)OnGuardedWake(false);
        else {wakeFlash=DateTime.Now.AddMilliseconds(900);RenderOrb(true);}
    }
    bool earlyWake;
    DateTime wakeFlash,heldWakeUntil,answerGlowUntil;
    bool JustWoke=>DateTime.Now<wakeFlash||busy&&DateTime.Now<heldWakeUntil||Following&&DateTime.Now<answerGlowUntil;
    bool AwaitingCommand=>DateTime.Now<freeUntil;
    bool working=>busy||(!WaitingForDot&&microphone.Enhancer.Decoding);
    const string ReadyGreen="#56DDB0",AwakePurple="#B48AFF";
    string Light(bool active)=>testing?"#61C1F5":
        active&&(earlyWake||AwaitingCommand||JustWoke)?AwakePurple:
        Following?"#FFCF74":microphone.Speaking?"#79C4FF":active?ReadyGreen:"#8D98A9";
    void CheckLights(List<string> report){
        ClearTurn(false);
        bool Is(string color){
            RenderOrb(true);
            return Halo.Stroke==Ink(color)&&Halo.Opacity>0;
        }
        bool Centered(){
            var center=Halo.TranslatePoint(new Point(Halo.ActualWidth/2,Halo.ActualHeight/2),Brand);
            return Math.Abs(center.X-Brand.ActualWidth/2)<.01&&Math.Abs(center.Y-Brand.ActualHeight/2)<.01;
        }
        var original=microphone.Enhancer.Decoding;
        microphone.Enhancer.Decoding=true;
        level=1;
        bool quiet=Is(ReadyGreen)&&Halo.Width==42&&HaloScale.ScaleX==1&&!working;
        microphone.Enhancer.Decoding=original;
        foreach(var fragment in new[]{"音乐播放中","今天去多特蒙德","多特蒙德","dot.com","Dot.net","dots"}){
            Heard(fragment,true,1);
            quiet&=Is(ReadyGreen)&&WaitingForDot;
        }
        Heard("音乐还在播放",false,1);
        report.Add("greenBeforeWake="+(quiet&&Is(ReadyGreen)));
        report.Add("greenCentered="+Centered());
        Heard(DotWake.Name,false,1);
        report.Add("purpleBeforeEnd="+(Is(AwakePurple)&&Halo.StrokeThickness>=3&&(microphone.Strict?WaitingForDot&&!AwaitingCommand:HomeTurn)));
        Heard("",true,0);
        report.Add("emptyFinalMatchesMode="+(!capturing&&(microphone.Strict?Is(ReadyGreen)&&WaitingForDot:Is(AwakePurple)&&HomeTurn)));
        Heard(DotWake.Name,true,1);wakeFlash=default;
        report.Add("purpleAfterWake="+(Is(AwakePurple)&&AwaitingCommand&&HaloScale.ScaleX>1));
        report.Add("purpleCentered="+Centered());
        freeUntil=DateTime.Now.AddSeconds(-1);RefreshTurn();
        report.Add("greenAfterTimeout="+(WaitingForDot&&Is(ReadyGreen)));
        Heard(DotWake.Name+"，几点了",true,0);
        report.Add("purpleInline="+Is(AwakePurple));
        ClearTurn(false);busy=true;
        report.Add("greenOnBusy="+Is(ReadyGreen));busy=false;
        pending=true;report.Add("amberConfirm="+Is("#FFCF74"));
        ClearTurn(false);RenderOrb(false);
        report.Add("offClearsRing="+(Halo.Opacity==0));
        report.Add("liveWakeModel="+LiveWake.Installed);
        var echo=microphone.EchoEnabled;
        ToggleEcho(this,new RoutedEventArgs());
        bool toggled=microphone.EchoEnabled!=echo&&!microphone.Listening;
        ToggleEcho(this,new RoutedEventArgs());
        report.Add("echoControl="+(toggled&&echo==microphone.EchoEnabled&&!microphone.Listening));
        OwnerDefaults();
    }
    void SaveSettings(){
        if(preview||checking)return;
        try{
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Path.Combine(Folder,"preferences.json"),JsonSerializer.Serialize(new{
                modelIdleMinutes=modelClock.Minutes,wakeName=DotWake.Name,astraRouter=consult,denoise=microphone.Denoise,echoCancel=microphone.EchoEnabled,strictOwner=microphone.Strict,gpuSubtitles=microphone.GpuSubtitles,engine="R2T2",docked,x=Left,y=Top
            }));
        }catch{}
    }
    void WindowKey(object sender,KeyEventArgs e){
        if(e.Key!=Key.Escape)return;
        e.Handled=true;
        if(IdleMinutes.IsKeyboardFocused){IdleMinutes.Text=modelClock.Minutes.ToString();Keyboard.ClearFocus();return;}
        if(testing){CancelTrial();EraseResults();return;}
        if(!busy)ClearTurn();else if(waitingAstra)Stop();
    }
    void ClearClick(object sender,RoutedEventArgs e){if(!busy)ClearTurn();}
    void ClearTurn(bool announce=true){
        modeDraft=null;
        heldWakeUntil=answerGlowUntil=default;
        readCycle++;microphone.Flush();Transcript("");
        earlyWake=capturing=false;lastPartial=unclear=clarification="";wakeFlash=freeUntil=clarifyUntil=hideAt=default;
        ResetPicker();Put("");Caption("");Keyboard.ClearFocus();
        Reply.Text=microphone.Listening?ReadyCue:"麦克风已关";
        Reply.ToolTip=null;
        if(announce&&microphone.Listening)Caption(ReadyCue,false,1.6);
        RefreshTurn();
    }
    void FinishTurn(){
        bool next=DateTime.Now<heldWakeUntil;
        heldWakeUntil=default;
        if(pending||unclear!=""){
            if(next)answerGlowUntil=DateTime.Now.AddSeconds(12);
            return;
        }
        capturing=false;lastPartial="";freeUntil=clarifyUntil=default;
        Put("");
        if(next&&!microphone.Speaking){OnGuardedWake(true);return;}
        if(!microphone.Speaking)ShowReady();
    }
    void ShowReady(){
        if(!microphone.Listening||testing||busy||Following||capturing)return;
        if(Line.Text!=""&&folded){
            var brief=Reply.Text!="我在，请说"?Reply.Text.Clip(62)+"   ·   ":"";
            Caption(brief+ReadyCue,false,brief.Length>26?4:2.1);
        }else if(folded)Caption(ReadyCue,false,1.6);
    }
    void RefreshTurn(){
        bool active=microphone.Listening||preview&&capturing;
        microphone.HomeTurn=active&&HomeTurn;
        microphone.FreeDraft=active&&!testing&&!busy&&!microphone.Speaking&&!WaitingForDot&&!(earlyWake&&HomeTurn);
        if(earlyWake&&(testing||microphone.Speaking||!microphone.Listening&&!preview&&!checking))earlyWake=false;
        if(freeUntil!=default&&freeUntil<DateTime.Now&&!busy&&(!capturing||earlyWake)){
            earlyWake=false;
            freeUntil=default;
            if(!Following){Reply.Text=active?ReadyCue:"麦克风已关";Caption("");}
        }
        if(unclear!=""&&DateTime.Now>=clarifyUntil&&!busy&&!capturing&&!microphone.Speaking){
            modeDraft=null;unresolvedName=null;unclear=clarification="";Put("");Reply.Text=active?ReadyCue:"麦克风已关";Caption("");
        }
        State.Text=dictating?(sampling?"听写中":comparing?"定稿中":"准备中"):testing?(ownerTrial?(enrollmentPaused?"录入暂停":sampling?"采集中":"核验中"):(sampling?"试说中":"识别中")):microphone.Speaking?"回复中":waitingAstra?"请教 Astra":working?"处理中":
            !active?"待机":earlyWake?"正在听":AwaitingCommand?"已唤醒":pending?"等待确认":capturing?"转写中":Following?"等待回答":WaitingForDot?DotWake.Cue:"可以说下一句";
        Lamp.Fill=Ink(Light(active));
        Hint.Text=testing?(ownerTrial?"声纹采集期间不执行命令":"试说不执行命令"):microphone.Speaking?"请等语音结束":working?"正在处理…":
            !active?"输入指令…":earlyWake?"正在听…":WaitingForDot?$"说“{DotWake.Call}”开始新指令":"可以说下一句";
        ClearText.Visibility=!busy&&(Input.Text.Length>0||Following||microphone.Speaking||capturing)?Visibility.Visible:Visibility.Collapsed;
        Input.IsReadOnly=busy||testing;
        Send.IsEnabled=!testing;
    }
    void OnGuardedWake(bool wait){
        if(!DotWake.Eva||testing||microphone.Speaking)return;
        if(labShown&&microphone.CheckingOwner&&!busy&&!Following)
            OwnerHint.Text=wait?"已听到 EVA · 正在等指令":"检测到 EVA · 正在听";
        if(!wait){
            OpenHomeTurn();
            earlyWake=true;
            if(!Following&&!busy)Caption("在听",true,12);
        }else{
            earlyWake=false;
            if(busy){
                // A desktop action can already be visible while its completion
                // callback is pending. Remember a name only, never a command.
                heldWakeUntil=DateTime.Now.AddSeconds(3);
                Caption("听到 EVA · 正在完成上一步",false,3);
            }else if(Following){
                answerGlowUntil=DateTime.Now.AddSeconds(12);
                Caption(pending?"在听 · "+Reply.Text.Clip(38):"请继续回答",false,4);
            }else{
                freeUntil=DateTime.Now.AddSeconds(12);
                Caption("请说指令",false,2.4);
            }
        }
        RenderOrb(true);RefreshTurn();
        if(labShown)UpdateAsr();
    }
    Command? HomeAction(string text){
        if(!HomeTurn||modeDraft!=null||pending||string.IsNullOrWhiteSpace(text))return null;
        Spoken.Read(text,out string words);
        if(words.Length==0||words.Length>64||
           Regex.IsMatch(words,"不要|取消(?!静音)|不准|别|禁止|请勿|如果|然后|发送|确认|确定|交给|发给|转交|删除|密码|付款|支付|[/:@\\\\]"))return null;
        var cmd=actions.Local(words);
        return cmd.Kind switch {
            Op.Time or Op.Level or Op.Play or Op.Pause or Op.Previous or Op.Next or
            Op.Add or Op.Mute or Op.Sound or Op.Set or Op.Screenshot or Op.WindowShot or
            Op.Switch or Op.Arrange or Op.Launch=>cmd,
            Op.Website when Actions.Sites.ContainsKey(cmd.Value)=>cmd,
            _=>null
        };
    }
    async void AcceptHomeOnly(string text){
        if(!HomeTurn||Input.IsKeyboardFocused&&Input.Text!=""&&!capturing&&!folded)return;
        if(HomeAction(text) is not {} cmd){
            Transcript("");Caption("还在听 · 可以直接说指令",false,2);return;
        }
        // No routing, arbitrary text, training, saved routine or send fallback.
        earlyWake=capturing=false;freeUntil=wakeFlash=default;
        Transcript(text);Put("");Begin();var ct=op!.Token;
        try{
            var result=await RunLocal([cmd],ct);
            if(!ct.IsCancellationRequested){
                if(labShown)OwnerHint.Text="独居模式 · 本机指令";
                Respond(result.Text,false);
            }
        }catch(OperationCanceledException){}catch(Exception ex){
            if(!ct.IsCancellationRequested)Respond("操作未完成 · "+ex.Message.Clip(62),false);
        }finally{if(op?.Token==ct){End();if(!ct.IsCancellationRequested)FinishTurn();RefreshTurn();}}
    }
    void Heard(string s,bool end,double energy){
        if(end&&draftVisible)Transcript("");
        bool previewed=earlyWake;
        if(end&&earlyWake){
            earlyWake=false;
            if(Line.Text=="在听")Caption("");
            RenderOrb(microphone.Listening||preview);RefreshTurn();
        }
        level=energy;if(testing||microphone.Speaking)return;
        if(busy){
            if(end&&DotWake.Bare(s))OnGuardedWake(true);
            else if(end&&s.Length>0){
                heldWakeUntil=default;
                if(DotWake.Wake(s,out var body)&&body.Length>0){
                    // Two dispatcher callbacks may run in a single paint.
                    // Acknowledge the name visibly, without queuing an action.
                    wakeFlash=DateTime.Now.AddMilliseconds(950);
                    Caption("听到 EVA · 上一步还在执行，请稍后重说",false,2.4);
                    RenderOrb(true);
                }
            }
            return;
        }
        if(Input.IsKeyboardFocused&&Input.Text!=""&&!capturing&&!folded&&!pending)return;
        bool hasWake=end?Spoken.Read(s,out var rest):DotWake.Wake(s,out rest);
        if(end&&HomeTurn&&!hasWake){
            // Blank decodes, split wake syllables and music are not commands.
            if(string.IsNullOrWhiteSpace(rest)||DotWake.ListenOnly(s,true)||DotWake.VerifiedGreeting(s)||
               previewed&&Sys.Clean(rest).Length<=3&&actions.Local(rest).Kind==Op.Clarify){
                capturing=false;lastPartial="";Put("");
                Reply.Text="我在，请说";Caption("在听",false,2);RefreshTurn();return;
            }
        }
        if(end&&Following&&hasWake&&DotWake.Eva&&rest.Length==0){OnGuardedWake(true);return;}
        if(!end&&hasWake){
            if(!earlyWake){
                OpenHomeTurn();
                Transcript("");earlyWake=true;
                RenderOrb(true);
                RefreshTurn();
                if(!Following){Caption("在听",true,30);Line.Foreground=Ink("#DAC9FF");}
            }
            return;
        }
        if(WaitingForDot&&(!end||!hasWake)){
            if(end&&capturing){capturing=false;lastPartial="";Put("");Caption("");Reply.Text=ReadyCue;}
            if(end&&previewed&&!hasWake&&!Line.Text.Contains("未执行")&&!Line.Text.Contains("声音太短")){
                var reason=rest.Length==0?"没听清整句 · 未执行":"整句没确认 "+DotWake.Name+" · 未执行";
                Reply.Text=reason;Caption(reason,false,3);
            }
            return;
        }
        if(end&&rest.Length>0&&Sys.Clean(rest) is not ("清空" or "清空这句" or "清空上一句" or "清空输入" or "重新开始"))
            Transcript(rest);
        s=rest;
        if(!end){
            if(s==""&&!hasWake)return;
            if(capturing&&lastPartial==s)return;
            capturing=true;lastPartial=s;hideAt=default;
            if(!pending)Put(s);
            Caption(s==""?"我在，请说":s,true,5);
            Reply.Text=pending?"听到 · "+s.Clip(65):"正在听…";return;
        }
        capturing=false;lastPartial="";hideAt=default;
        bool renewed=hasWake||DateTime.Now<answerGlowUntil;
        answerGlowUntil=default;
        bool fresh=renewed&&Following&&Regex.IsMatch(Sys.Clean(s),
            @"^(?:麻烦|请|帮我|请帮我)?(?:打开(?!面板|列表)|启动|播放|暂停|搜索|截屏|截图|关闭(?!麦克风)|切换|静音|音量|调高|调低|现在几点|今天几号|下一首|上一首|codex)");
        if(fresh||hasWake&&!Following){
            // Give fast one-shot commands a visible acknowledgement even if they
            // complete synchronously, before WPF's next render tick.
            wakeFlash=previewed&&s.Length==0?default:DateTime.Now.AddMilliseconds(previewed?500:850);
            // A new wake word starts a new task. Never append it to an old draft.
            modeDraft=null;ResetPicker();unclear=clarification="";clarifyUntil=default;
        }
        if(s.Length==0){
            if(!pending)Put("");
            if(hasWake){
                freeUntil=DateTime.Now.AddSeconds(12);
                Respond("我在，请说",false);
            }else if(!pending)Caption("");
            return;
        }
        freeUntil=default;
        if(Sys.Clean(s) is "清空" or "清空输入" or "清空这句" or "重新开始" or "清空上一句"){
            ClearTurn();return;
        }
        if(pending){Discuss(s);return;}
        if(ModeFollow||ModeRequest(s)){Put(s);_=Run(s,true,false);return;}
        if(unresolvedName!=null&&Following){Put(s);_=Run(s,true,false);return;}
        if(CodexDictation.Matches(s)||NamedButton.Parse(s)!=null){Put(s);_=Run(s,true,false);return;}
        var read=SpeechContext.Answer(s,DateTime.Now<clarifyUntil?unclear:"",lessons);
        if(read.Suggestion!=null){
            unclear=clarification="";clarifyUntil=default;
            Put(s);Caption(s,true,5);
            _=Run(read.Source!=""?read.Source:s,true,false,read);return;
        }
        s=lessons.CorrectSpokenTarget(read.Text,actions);
        Put(Actions.Fix(s));Caption(Input.Text,true,5);
        _=Run(Input.Text,true,false);
    }
}
