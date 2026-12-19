using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation;
namespace Luma;

partial class Floating {
    Window? modeWindow;
    void ManageModes(object sender,RoutedEventArgs e){
        if(busy||testing||dictating||pending){Respond("请先结束当前操作或待确认的请求",false);return;}
        try{OpenModes();}
        catch{Respond("无法读取模式，已保留原文件。请检查当前 Windows 账户",false);}
    }
    void OpenModes(bool showRequests=false){
        if(modeWindow!=null){modeWindow.Activate();return;}
        ModeEdit? carry=ModeFollow?modeDraft:null;
        if(carry!=null){modeDraft=null;unclear="";clarifyUntil=default;Put("");Caption("");}
        var book=Modes.Read();
        var box=new Window{Title="EVA · 我的模式",Owner=this,Width=748,Height=550,MaxHeight=SystemParameters.WorkArea.Height,MaxWidth=SystemParameters.WorkArea.Width,
            MinWidth=Math.Min(640,SystemParameters.WorkArea.Width),MinHeight=Math.Min(430,SystemParameters.WorkArea.Height),
            FontFamily=FontFamily,FontSize=13,Background=Ink("#191A1F"),Foreground=Ink("#F4F4F7"),Topmost=true,
            WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.CanResizeWithGrip,WindowStartupLocation=WindowStartupLocation.CenterScreen,UseLayoutRounding=true};
        box.Resources[typeof(Button)]=FindResource(typeof(Button));
        var scrollBar=typeof(System.Windows.Controls.Primitives.ScrollBar);
        box.Resources[scrollBar]=EngineScroll.Resources[scrollBar];
        var root=new DockPanel{Background=Ink("#191A1F")};
        box.Content=new Border{BorderBrush=Ink("#3C3D46"),BorderThickness=new Thickness(1),Child=root};
        void Docked(DockPanel p,UIElement e,Dock side){DockPanel.SetDock(e,side);p.Children.Add(e);}
        TextBlock Text(string text,string color="#B5B6C2",double size=12)=>new(){Text=text,Foreground=Ink(color),FontSize=size,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        StackPanel Row()=>new(){Orientation=Orientation.Horizontal};
        TextBox InputBox(string value,string label,int max){
            var field=new TextBox{Text=value,FontSize=14,MaxLength=max,VerticalContentAlignment=VerticalAlignment.Center,
                Background=Ink("#2B2C34"),Foreground=Ink("#F5F5FB"),CaretBrush=Brushes.White,Padding=new Thickness(7,7,7,7),
                BorderThickness=new Thickness(0),ToolTip=label,MinWidth=55};
            AutomationProperties.SetName(field,label);return field;
        }
        var status=Text("");status.TextWrapping=TextWrapping.Wrap;status.Margin=new Thickness(0,8,2,2);
        void HintLine(string s,bool warn=false){status.Text=s;status.Foreground=Ink(warn?"#FFC096":"#B4C7C4");}
        Button Btn(string label,Action click,bool primary=false,string tip=""){
            var button=new Button{Content=label,Padding=new Thickness(10,6,10,6),Margin=new Thickness(2,0,2,0),VerticalAlignment=VerticalAlignment.Center,
                Background=Ink(primary?"#DAD4FF":"#30313A"),Foreground=Ink(primary?"#201E2E":"#E3E3EE"),ToolTip=tip==""?label:tip};
            button.Click+=(_,_)=>{try{click();}catch{HintLine("操作未完成，请检查模式文件和当前账户",true);}};
            return button;
        }
        var head=new DockPanel{Margin=new Thickness(21,15,14,14)};
        Docked(head,Btn("✕",box.Close,false,"关闭 · Esc"),Dock.Right);
        var title=Text("我的模式","#F6F5FB",19);title.FontWeight=FontWeights.SemiBold;
        Docked(head,title,Dock.Left);
        var local=Text("   /   EVA   ·   本机保存","#999BAA",12);
        head.Children.Add(local);head.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState==MouseButtonState.Pressed)box.DragMove();};
        Docked(root,head,Dock.Top);
        var nav=new DockPanel{Width=183,Margin=new Thickness(12,6,12,16)};
        var sidebar=new Border{Background=Ink("#202127"),Child=nav};
        Docked(root,sidebar,Dock.Left);
        var menu=new StackPanel();
        var panel=new DockPanel{Margin=new Thickness(20,12,19,17)};
        root.Children.Add(panel);
        var fields=new List<TextBox>();
        var labelBox=InputBox("","模式名称",22);
        var phraseBox=InputBox("","触发短语",36);
        var steps=new StackPanel();
        var editor=new StackPanel();
        string original="",screen="";
        SavedMode? baseline=null;
        bool dirty=false,loading=false;
        string[] recent=[];
        var banner=Text("","#C8C1FF");banner.Margin=new Thickness(0,0,0,10);
        void Changed(){if(!loading)dirty=true;}
        labelBox.TextChanged+=(_,_)=>Changed();phraseBox.TextChanged+=(_,_)=>Changed();
        bool MayLeave()=>!dirty||MessageBox.Show(box,"放弃当前还没保存的修改？","EVA · 我的模式",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;
        void EnableNav(){
            menu.Children.Clear();
            foreach(var m in book.Modes){
                var item=Btn(m.Name,()=>{if(MayLeave())Select(m);},false,m.Summary);
                item.Margin=new Thickness(0,3,0,3);item.Padding=new Thickness(9,9,9,9);
                item.Background=Ink(screen=="edit"&&m.Name==original?"#3E3A55":"#292A31");
                item.Foreground=Ink(m.Name==original?"#DED8FF":"#DDDEE7");
                item.Content=Text(m.Name,m.Name==original?"#E8E3FF":"#DDDEE7",13);
                menu.Children.Add(item);
            }
            if(book.Modes.Length==0){
                var empty=Text("还没有保存的模式");empty.HorizontalAlignment=HorizontalAlignment.Center;empty.Margin=new Thickness(0,20,0,0);menu.Children.Add(empty);
            }
        }
        async Task Perform(string[] lines,bool isTest){
            if(busy||testing||pending||dictating||closed){HintLine("请先结束当前任务",true);return;}
            if(lines.Length is 0 or >PersonalModes.Limit){HintLine("请添加 1 到 5 步操作",true);return;}
            int bad=PersonalModes.Check(lines,actions,out var plan);
            if(bad>=0){HintLine("第 "+(bad+1)+" 步无法识别，未执行",true);return;}
            Begin();var ct=op!.Token;modeTesting=isTest;panel.IsEnabled=false;nav.IsEnabled=false;
            try{
                HintLine("正在执行…");
                var outcome=await RunLocal(plan,ct);
                if(!isTest&&!ct.IsCancellationRequested&&outcome.Ok&&baseline!=null&&lines.SequenceEqual(baseline.Lines)&&RememberModeTeaching(baseline,plan))UpdateTeaching();
                if(!ct.IsCancellationRequested){HintLine(outcome.Text,!outcome.Ok);Respond(outcome.Text,false);}
            }catch(OperationCanceledException){HintLine("已停止");}
            catch{HintLine("执行失败，请检查应用是否可用",true);}
            finally{modeTesting=false;panel.IsEnabled=nav.IsEnabled=true;if(op?.Token==ct){End();RefreshTurn();}}
        }
        void Pick(Button anchor,TextBox field){
            var choices=new ContextMenu{PlacementTarget=anchor,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,MaxHeight=380};
            void Group(string name,IEnumerable<string> options){
                var group=new MenuItem{Header=name};
                foreach(string option in options.Distinct()){
                    var item=new MenuItem{Header=option.Replace("_","__")};
                    item.Click+=(_,_)=>{field.Text=option;field.Focus();field.SelectAll();};
                    group.Items.Add(item);
                }
                if(group.Items.Count>0)choices.Items.Add(group);
            }
            Group("常用应用",new[]{"打开浏览器","打开Chrome","打开微信","打开Codex","打开Steam","打开记事本","打开计算器"});
            Group("已安装应用",actions.Apps.Values.Select(x=>x.Name).Distinct().OrderBy(x=>x).Select(name=>"打开"+name)
                .Where(t=>PersonalModes.Compile(t,actions,out var c)&&c.Kind==Op.Launch));
            Group("状态和条件",new[]{"检查微信是否打开","如果微信开着就把它靠左","如果记事本没开就打开它","如果音乐正在播放就暂停","如果音量高于50%就调到30%","看看xQc有没有开播，优先打开Kick，没有就去Twitch"});
            Group("网站与直播",new[]{"用Chrome打开Kick上xQc的直播间","打开B站","打开YouTube","打开GitHub","打开Twitch"});
            Group("媒体与音量",new[]{"暂停音乐","播放音乐","下一首","上一首","音量调到40%","静音","取消静音"});
            Group("窗口与浏览器",new[]{"把浏览器最大化","把浏览器靠左","把微信靠右","把记事本居中","恢复标签页","刷新网页","网页全屏","显示桌面"});
            Group("文件夹与设置",new[]{"打开下载文件夹","打开文档文件夹","打开蓝牙设置","打开声音设置"});
            choices.IsOpen=true;
        }
        string[] Lines()=>fields.Select(x=>x.Text.Trim()).ToArray();
        void Rows(string[] lines){
            fields.Clear();steps.Children.Clear();
            for(int j=0;j<lines.Length;j++){
                int i=j;
                var row=new DockPanel{Margin=new Thickness(0,3,0,3)};
                var num=Text((i+1).ToString("00"),"#AEA9CB");num.Width=26;Docked(row,num,Dock.Left);
                TextBox field=InputBox(lines[i],"第 "+(i+1)+" 步",100);
                fields.Add(field);
                void Mark(){
                    bool invalid=field.Text!=""&&(PersonalModes.VolumeGap(field.Text)||!PersonalModes.Compile(field.Text,actions,out _));
                    field.Background=Ink(invalid?"#482F34":"#2B2C34");num.Foreground=Ink(invalid?"#FFB399":"#AAA6CB");
                }
                field.TextChanged+=(_,_)=>{Mark();Changed();};Mark();
                void Shift(int offset){
                    var copy=Lines();(copy[i],copy[i+offset])=(copy[i+offset],copy[i]);Rows(copy);Changed();
                }
                var controls=Row();controls.Margin=new Thickness(4,0,0,0);
                Button? pick=null;pick=Btn("选",()=>Pick(pick!,field),false,"选择操作");
                var up=Btn("↑",()=>Shift(-1),false,"上移");up.IsEnabled=i>0;
                var down=Btn("↓",()=>Shift(1),false,"下移");down.IsEnabled=i<lines.Length-1;
                foreach(var b in new[]{pick,up,down,Btn("试",()=>_=Perform([field.Text],true),false,"立即执行这一步"),Btn("−",()=>{Rows(Lines().Where((_,k)=>k!=i).ToArray());Changed();},false,"删除这一步")}){
                    b.Padding=new Thickness(8,5,8,5);b.Margin=new Thickness(2,0,2,0);controls.Children.Add(b);
                }
                Docked(row,controls,Dock.Right);row.Children.Add(field);steps.Children.Add(row);
            }
        }
        void RefreshBook(){book=Modes.Read();EnableNav();}
        void SaveEdit(){
            if(busy||pending||testing||dictating)return;
            var fresh=Modes.Read().Modes.FirstOrDefault(x=>x.Name==original);
            if(original!=""&&(fresh==null||baseline==null||fresh.Trigger!=baseline.Trigger||!fresh.Lines.SequenceEqual(baseline.Lines))){
                HintLine("此模式已经在其他地方修改，请重新选择",true);return;
            }
            var item=new SavedMode(PersonalModes.Label(labelBox.Text),phraseBox.Text,Lines());
            if(item.Name==""||item.Lines.Length==0){HintLine("请填写模式名和至少一项操作",true);return;}
            var reply=Modes.Commit(new(item,original),actions);
            if(!reply.Message.StartsWith("已保存")){HintLine(reply.Message,true);return;}
            RefreshBook();Select(book.Modes.First(m=>m.Name==item.Name));HintLine(reply.Message);
        }
        void Drop(){
            if(busy||original==""||MessageBox.Show(box,"移除“"+original+"”？应用和文件不受影响。","EVA",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            Modes.Remove(original);RefreshBook();Select(book.Modes.FirstOrDefault());HintLine("已移除模式");
        }
        void Labelled(Panel target,string title,TextBox field){
            var t=Text(title);t.Margin=new Thickness(0,1,0,5);target.Children.Add(t);target.Children.Add(field);
        }
        void ResetView(){
            if(editor.Parent is ScrollViewer old)old.Content=null;
            foreach(FrameworkElement child in new FrameworkElement[]{status,labelBox,phraseBox})if(child.Parent is Panel holder)holder.Children.Remove(child);
            panel.Children.Clear();editor.Children.Clear();
        }
        void Select(SavedMode? m=null,bool fresh=false){
            loading=true;screen="edit";original=fresh?"":m?.Name??"";baseline=fresh?null:m;
            ResetView();
            banner.Text=original==""?"新建模式":"说「伊娃，进入"+original+"」或使用下方短语";
            if(m!=null&&PersonalModes.Pattern(m,actions) is {} template)banner.Text="可换参数 · "+template.Frame+"　也能说「进入"+m.Name+"」";
            editor.Children.Add(banner);
            var pair=new Grid();pair.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(0.39,GridUnitType.Star)});pair.ColumnDefinitions.Add(new ColumnDefinition());
            var left=new StackPanel{Margin=new Thickness(0,0,10,0)};var right=new StackPanel();
            Labelled(left,"名称",labelBox);Labelled(right,"触发短语 · 可留空",phraseBox);
            Grid.SetColumn(right,1);pair.Children.Add(left);pair.Children.Add(right);editor.Children.Add(pair);
            labelBox.Text=m?.Name??"";phraseBox.Text=m?.Trigger??"";
            var stepTitle=Text("按顺序执行   /   最多 5 步     ·     选操作或直接输入","#C5C6D1",12);
            stepTitle.Margin=new Thickness(0,17,0,5);editor.Children.Add(stepTitle);editor.Children.Add(steps);
            Rows(m?.Lines??[""]);
            var tools=Row();tools.Margin=new Thickness(0,9,0,0);
            tools.Children.Add(Btn("＋ 添加步骤",()=>{if(fields.Count>=5){HintLine("一个模式最多 5 步",true);return;}Rows([..Lines(),""]);fields.Last().Focus();Changed();}));
            tools.Children.Add(Btn("填入示例",()=>{
                if(!MayLeave())return;
                if(original==""){labelBox.Text="看直播";phraseBox.Text="看看XQC";}
                Rows(["打开Chrome","用Chrome打开Kick上xQc的直播间","把浏览器最大化"]);Changed();
            },false,"替换步骤为示例，保存前可修改"));
            editor.Children.Add(tools);
            var bottom=new StackPanel();var foot=new DockPanel{LastChildFill=false};
            Docked(foot,Btn("保存模式",SaveEdit,true),Dock.Right);
            Docked(foot,Btn("运行全部",()=>_=Perform(Lines(),false),false,"执行编辑区中的步骤，不自动保存"),Dock.Right);
            if(original!="")Docked(foot,Btn("移除",Drop),Dock.Left);
            bottom.Children.Add(foot);bottom.Children.Add(status);Docked(panel,bottom,Dock.Bottom);
            panel.Children.Add(new ScrollViewer{Content=editor,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
            HintLine("保存不会执行。点「试」会实际执行这一步。");EnableNav();loading=false;dirty=false;
        }
        async Task SubmitGap(string gap){
            if(checking||preview||pending||busy||testing||dictating||closed)return;
            try{
                await index.Refresh();
                if(closed||pending||busy||testing||dictating||modeWindow!=box)return;
                if(index.Chats.Count==0){HintLine("没有可用会话，尚未发送",true);return;}
                var choices=index.Chats.Where(x=>Regex.IsMatch(x.Title,@"\bEVA\b|语音助手|伊娃",RegexOptions.IgnoreCase)&&x.Title!=DotRouter.Name).ToList();
                box.Close();Reveal();ShowProjects("请为 EVA 评估并实现以下尚不支持的操作，补充安全校验、使用说明和测试。仅开发，不执行该操作。\n需求原话："+gap,choices,null,"请选择维护 EVA 的已有会话，确认后才发送");
            }catch{HintLine("无法读取会话，未发送",true);}
        }
        void Other(bool backlog){
            if(!MayLeave())return;
            screen=backlog?"gaps":"recent";dirty=false;original="";RefreshBook();
            ResetView();
            var heading=Text(backlog?"待开发":"最近成功的操作","#E4E2FA",17);heading.Margin=new Thickness(0,0,0,12);editor.Children.Add(heading);
            recent=Recent();
            if(backlog){
                HintLine("仅本机记录。选择开发会话后，还需确认发送。");
                if(book.Requests.Length==0)editor.Children.Add(Text("还没有记录。这里会列出 Astra 明确指出暂不支持的操作。"));
                foreach(string request in book.Requests){
                    var line=new DockPanel{Margin=new Thickness(0,5,0,5)};
                    Docked(line,Btn("移除",()=>{Modes.Request(request,true);Other(true);}),Dock.Right);
                    Docked(line,Btn("选择会话",()=>_=SubmitGap(request)),Dock.Right);
                    var gap=Text(request,"#EFEFF4",13);gap.TextWrapping=TextWrapping.Wrap;line.Children.Add(gap);editor.Children.Add(line);
                }
            }else{
                HintLine("仅保留 10 分钟内最多 5 步。关麦时清空。");
                if(recent.Length==0)editor.Children.Add(Text("还没有可复用的操作。试试让 EVA 打开浏览器。"));
                foreach(string step in recent){
                    var t=Text(step,"#F3F3FA",14);t.Margin=new Thickness(0,9,0,9);editor.Children.Add(t);
                }
                if(recent.Length>0){
                    var pick=Row();pick.Margin=new Thickness(0,20,0,0);
                    pick.Children.Add(Btn("用这些步骤新建",()=>{if(!Recent().SequenceEqual(recent)){Other(false);HintLine("最近操作已变化，请重新选择",true);return;}Select(new("","",recent),true);dirty=true;labelBox.Focus();},true));
                    pick.Children.Add(Btn("清空",()=>{recentActions.Clear();Other(false);}));editor.Children.Add(pick);
                }
            }
            Docked(panel,status,Dock.Bottom);
            panel.Children.Add(new ScrollViewer{Content=editor,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        }
        var create=Btn("＋  新建模式",()=>{if(MayLeave()){Select();labelBox.Focus();}},true);create.Margin=new Thickness(0,12,0,13);Docked(nav,create,Dock.Top);
        foreach(var b in new[]{Btn("直播设置",()=>StreamSetup(box)),Btn("待开发",()=>Other(true)),Btn("最近操作",()=>Other(false))}){
            b.Margin=new Thickness(0,4,0,2);Docked(nav,b,Dock.Bottom);
        }
        nav.Children.Add(new ScrollViewer{Content=menu,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        if(showRequests)Other(true);
        else if(carry?.Suggested==true)Select(carry.Mode);
        else if(carry!=null){Select(carry.Mode,carry.Original=="");baseline=book.Modes.FirstOrDefault(x=>x.Name==carry.Original);dirty=true;HintLine("已带入语音草稿，请补全并保存");}
        else Select(book.Modes.FirstOrDefault());
        box.PreviewKeyDown+=(_,k)=>{
            if(k.Key==Key.Escape){k.Handled=true;box.Close();}
            if(k.Key==Key.S&&Keyboard.Modifiers.HasFlag(ModifierKeys.Control)&&screen=="edit"){k.Handled=true;try{SaveEdit();}catch{HintLine("保存失败，原文件已保留",true);}}
        };
        box.Closing+=(_,e)=>{if(!closed&&!MayLeave())e.Cancel=true;};
        box.Closed+=(_,_)=>{if(modeWindow==box)modeWindow=null;};
        modeWindow=box;box.Show();box.Activate();
    }
}
