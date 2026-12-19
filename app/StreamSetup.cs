using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
namespace Luma;
partial class Floating {
    void StreamSetup(Window owner){
        static Brush Ink(string code)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(code));
        var page=new StackPanel{Margin=new Thickness(25,18,25,24)};
        var popup=new Window{Owner=owner,Title="EVA · 直播设置",WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=465,SizeToContent=SizeToContent.Height,MaxHeight=SystemParameters.WorkArea.Height*.88,ResizeMode=ResizeMode.NoResize,
            Content=new ScrollViewer{Content=page,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},Background=Ink("#1C1D22"),ShowInTaskbar=false};
        TextBlock Line(string value,int size=13){
            var txt=new TextBlock{Text=value,FontSize=size,Foreground=Ink(size>13?"#F2F1FF":"#BDBDCE"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,6)};
            page.Children.Add(txt);return txt;
        }
        Line("按开播状态选择直播间",19);
        Line("直接打开频道无需配置。查询时只向所选平台发送账号和应用凭据。请填开发者应用的 Client ID 和 Client Secret，切勿填写登录密码。");
        foreach(string p in new[]{"kick","twitch"}){
            string title=p=="kick"?"Kick":"Twitch";
            var state=Line("",16);
            void ShowStatus(string hint="")=>state.Text=title+"  ·  "+(hint!=""?hint:StreamStatus.Configured(p)?"已配置，查询时验证":"未配置");
            ShowStatus();
            var id=new TextBox{MaxLength=150};
            var secret=new PasswordBox{MaxLength=512};
            void Field(Control field,string name){
                Line(name);AutomationProperties.SetName(field,title+" "+name);
                field.Background=Ink("#282A32");field.Foreground=Brushes.White;
                field.BorderBrush=Ink("#464854");field.Padding=new Thickness(8,6,8,6);
                page.Children.Add(field);
            }
            Field(id,"Client ID");Field(secret,"Client Secret");
            var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,12,0,9)};
            page.Children.Add(row);
            foreach(bool clear in new[]{false,true}){
                var button=new Button{Content=clear?"清除本机记录":"加密保存",Background=Ink(clear?"#32333A":"#D7D1FF"),
                    Foreground=clear?Brushes.White:Brushes.Black,BorderThickness=new Thickness(0),Padding=new Thickness(14,7,14,7),Margin=new Thickness(0,0,8,0)};
                button.Click+=(_,_)=>{
                    try{
                        streams.Update(p,id.Text.Trim(),secret.Password.Trim(),clear);
                        secret.Clear();id.Clear();ShowStatus();
                    }catch(ArgumentException){ShowStatus("请检查应用 ID 和密钥");}
                    catch{ShowStatus("无法更新本机记录");}
                };
                row.Children.Add(button);
            }
        }
        Line("使用 Windows 当前账户加密保存，不交给 Astra。清除只移除本机保存的记录，环境变量仍有效。");
        popup.ShowDialog();
    }
}
