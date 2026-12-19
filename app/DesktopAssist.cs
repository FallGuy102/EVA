using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Luma;

sealed record RelativeWindow(bool Previous,Layout? LayoutAction){
    internal static RelativeWindow? Parse(string text){
        var s=Regex.Replace(Sys.Clean(text),@"^(?:请|帮我|麻烦你|然后|再|接着|把|将|给我|顺便|先|也|让|给)+","").TrimEnd('吧','啊');
        var prev=@"(?:刚才的?那个|之前的?那个|刚才|前一个|上一[个個]|上个|刚刚的?那个|之前的?|另一个|刚才那个|刚刚)(?:的)?(?:窗口|软件|程序|应用)?";
        if(Regex.IsMatch(s,"^(?:切回|切换到|切到|回到|返回)"+prev+"$"))return new(true,null);
        var m=Regex.Match(s,"^(?:(?<prev>"+prev+")|(?:这个|当前|现在这个|眼前这个|它|这个应用)(?:的)?(?:窗口|软件|应用)?)(?:也|给我|帮我|再)*(?:摆|移动|放|放在|挪|移|放到|停靠|靠|贴|排|分屏)*(?:在|到|至)?(?:屏幕)?(?<side>左|右|居中|最大化|最小化|还原)(?:边|侧|半边|半屏|边去|一半|半部分|边屏幕|面)?$");
        if(!m.Success)return null;
        return new(m.Groups["prev"].Success,m.Groups["side"].Value switch{"左"=>Layout.Left,"右"=>Layout.Right,"最大化"=>Layout.Maximize,"最小化"=>Layout.Minimize,"还原"=>Layout.Restore,_=>Layout.Center});
    }
}
partial class Floating {
    static bool IsAssistHelp(string s)=>Sys.Clean(s) is "桌面助手用法" or "本地功能帮助" or "工作模式怎么用" or "新功能怎么用" or "模式怎么用";
    static string FeatureText(string input){
        var s=input.Trim();
        if(Regex.IsMatch(s,@"^(?:嘿[，,\s]*)?(?:eva\b|eva(?=[\u4e00-\u9fff])|伊娃|一瓦)[，,、\s]*",RegexOptions.IgnoreCase)&&DotWake.Split(s,out var clean))s=clean;
        return s;
    }
    string? FeaturePreview(string text){
        var s=FeatureText(text);
        if(CodexDictation.Matches(s))return CodexDictation.Preview;
        if(NamedButton.Parse(s) is {} target)return target.Preview;
        if(IsAssistHelp(s))return "本机显示使用示例";
        if(RelativeWindow.Parse(s) is {} win)return "只操作"+(win.Previous?"上一个窗口":"当前窗口");
        if(ModeRequest(s))return Modes.Handle(s,actions,true).Message;
        if(Modes.Variation(s,actions) is {} variant)return variant.Message;
        if(ActiveLessons?.Reuse(s,actions) is {} match)return "本机复用 · "+match.Canonical;
        if(SkillRequest.Parse(s) is {} skill)return skill.Title;
        return null;
    }
    async Task<bool> RunDeskFeature(string input,CancellationToken ct){
        var text=FeatureText(input);
        if(IsAssistHelp(text)){
            if(!checking&&!preview)OpenModes();
            Respond("我的模式 · 可添加步骤，或说“把刚才三个操作保存为工作模式”",false);return true;
        }
        if(RelativeWindow.Parse(text) is {} cmd){
            if(preview||checking){Respond("窗口操作预判",false);return true;}
            WindowTargets.Observe();
            var target=cmd.Previous?WindowTargets.Previous():WindowTargets.Resolve("");
            if(target==null){Respond("最近没有可用的上一个窗口。请先切换一次窗口。",false);return true;}
            ct.ThrowIfCancellationRequested();
            var msg=cmd.LayoutAction is {} layout?(await WindowTargets.Arrange(target,layout,ct)).Text:
                await WindowTargets.Focus(target,ct)?"已切回上一个窗口":"无法切回，请先还原窗口";
            ct.ThrowIfCancellationRequested();
            Respond(msg,false);return true;
        }
        return false;
    }
}
