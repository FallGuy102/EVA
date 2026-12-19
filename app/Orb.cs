using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls;

namespace Luma;
partial class Floating {
    bool docked=true,draggingOrb,checking;
    Point pressed;
    DateTime subtitleUntil,voiceConfirmUntil;
    bool simulatingVoice;
    void TopCenter(){
        docked=true;
        Left=(SystemParameters.PrimaryScreenWidth-Width)/2;
        Top=SystemParameters.WorkArea.Top+2;
    }
    void OrbDown(object sender,MouseButtonEventArgs e){
        pressed=e.GetPosition(this);draggingOrb=false;OrbBtn.CaptureMouse();e.Handled=true;
    }
    void OrbMove(object sender,MouseEventArgs e){
        if(!OrbBtn.IsMouseCaptured||e.LeftButton!=MouseButtonState.Pressed||draggingOrb)return;
        var delta=e.GetPosition(this)-pressed;
        if(Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance)return;
        draggingOrb=true;OrbBtn.ReleaseMouseCapture();docked=false;
        try{DragMove();Clamp();}catch(InvalidOperationException){}
    }
    void OrbUp(object sender,MouseButtonEventArgs e){
        if(!OrbBtn.IsMouseCaptured)return;
        OrbBtn.ReleaseMouseCapture();e.Handled=true;
        if(!draggingOrb&&OrbBtn.IsMouseOver)Flip();
    }
    void OrbKey(object sender,KeyEventArgs e){
        if(e.Key==Key.Space){Flip();e.Handled=true;}
        if(e.Key==Key.Enter){Reveal();e.Handled=true;}
    }
    void OrbMenu(object sender,MouseButtonEventArgs e){
        if(folded)Reveal();else ChangeFold(true);
        e.Handled=true;
    }
    void SeeMore(object sender,MouseButtonEventArgs e){Reveal();e.Handled=true;}
    DateTime transcriptUntil;
    bool draftVisible;
    void Transcript(string text,bool draft=false){
        draftVisible=draft&&text.Length>0;
        if(text.Length==0){
            SpokenLine.Text="";SpeechBubble.Visibility=Visibility.Collapsed;transcriptUntil=default;return;
        }
        int cut=Math.Max(0,text.Length-46);
        if(cut>0&&char.IsLowSurrogate(text[cut]))cut++;
        SpokenLine.Text=cut>0?"…"+text[cut..]:text;
        DraftDot.Visibility=draft?Visibility.Visible:Visibility.Collapsed;
        SpokenLine.Foreground=Ink(draft?"#F6F4FF":"#E0D9F7");
        SpeechBubble.Visibility=Visibility.Visible;
        transcriptUntil=DateTime.Now.AddSeconds(draft?5:Math.Clamp(1.6+text.Length*.035,1.8,3.2));
    }
    void ShowDraft(string text){
        if(text==""){if(draftVisible)Transcript("");return;}
        if(testing||busy||microphone.Speaking||WaitingForDot&&!earlyWake&&DotWake.Eva)return;
        if(Input.IsKeyboardFocused&&Input.Text!=""&&!folded&&!pending)return;
        if(!Following||Line.Text=="在听")Caption("");
        Transcript(text,true);
    }
    void Caption(string text,bool partial=false,double seconds=0){
        if(text==""){Subtitle.Visibility=Visibility.Collapsed;Line.Text="";subtitleUntil=default;return;}
        string visible=partial&&text.Length>48?"…"+text[^48..]:text;
        Line.Text=visible;
        Line.Foreground=Ink(partial?"#B4F7E5":"#FAFAFA");
        Subtitle.Visibility=folded?Visibility.Visible:Visibility.Collapsed;
        subtitleUntil=DateTime.Now.AddSeconds(seconds>0?seconds:Math.Clamp(2+text.Length*.12,3,10));
    }
    void RenderOrb(bool active){
        // Keyword callbacks can draw the halo between settings refreshes.
        if(labShown)WakeInfo.Text=WakeHint(active);
        if(transcriptUntil!=default&&DateTime.Now>=transcriptUntil)Transcript("");
        if(draftVisible)DraftDot.Opacity=.77+.23*Math.Sin(tick*.35);
        bool speaking=microphone.Speaking||simulatingVoice;
        bool lit=active||testing||Following||speaking;
        string light=Light(active);
        var color=Ink(light);
        bool awake=light==AwakePurple;
        bool quiet=light==ReadyGreen&&WaitingForDot;
        Halo.Stroke=color;
        Halo.StrokeThickness=awake?3.25:1.75;
        OrbCore.Fill=Ink(awake?"#4B268C":"#161719");
        double wave=(Math.Sin(tick*.36)+1)*.5;
        Halo.Opacity=!lit?0:quiet?.86:awake?1:.80;
        HaloScale.ScaleX=HaloScale.ScaleY=awake?1.055+.045*wave:1;
        if(!speaking&&subtitleUntil!=default&&DateTime.Now>subtitleUntil)Caption("");
    }
    void AskTarget(string question){
        voiceConfirmUntil=default;
        Respond(question,true);
        if(Options.SelectedItem is Chat)voiceConfirmUntil=DateTime.Now.AddSeconds(50);
    }
    void SelectTarget(Chat target) {
        if(!Options.Items.Contains(target)){
            Search.Text="";Options.ItemsSource=choices=index.Chats;
        }
        Options.SelectedItem=target;
        if(!folded)Options.ScrollIntoView(target);
        AskTarget(Conversation.Confirm(target,index.Chats));
    }
    void Discuss(string s){
        var shown=Options.Items.Cast<Chat>().ToList();
        if(Sys.Clean(s) is "另一个" or "换另一个" or "换一个" && shown.Count==2&&Options.SelectedItem is Chat previous){
            SelectTarget(shown.First(c=>c.Id!=previous.Id));return;
        }
        var answer=Conversation.Interpret(s,shown,index.Chats,index);
        switch(answer.Kind){
            case AnswerKind.Stop:Stop();break;
            case AnswerKind.Cancel:Dismiss(this,new RoutedEventArgs());break;
            case AnswerKind.Open:Reveal();break;
            case AnswerKind.Send:
                if(Options.SelectedItem is not Chat selected){AskTarget(Conversation.Ask(shown));return;}
                if(voiceConfirmUntil<DateTime.Now){AskTarget(Conversation.Confirm(selected,index.Chats));return;}
                _=Dispatch();break;
            case AnswerKind.Reselect:
                Options.SelectedItem=null;Search.Text="";choices=index.Chats;Options.ItemsSource=choices;
                ListLabel.Text="已有会话 · "+choices.Count+" 项";
                AskTarget("好，先不发。你指的是哪个项目或会话？");break;
            case AnswerKind.Matches:
                var matches=answer.Matches!;
                if(matches.Count==1){SelectTarget(matches[0]);return;}
                Options.SelectedItem=null;Search.Text="";choices=matches;Options.ItemsSource=matches;
                ListLabel.Text="已有会话 · "+matches.Count+" 项";
                AskTarget(Conversation.Ask(matches));break;
            default:
                Options.SelectedItem=null;
                AskTarget("我没听清。请说项目名、选第几个，或者说取消。");break;
        }
    }
}
