using System.Drawing;
using System.Drawing.Imaging;
using Forms=System.Windows.Forms;

namespace Luma;

enum SearchEngine { Bing, Baidu, Google, Bilibili, YouTube }

static class DesktopCommands {
    // Match the request separately from its payload. The query can contain spaces,
    // punctuation, mixed-case names and literal URL characters like '+' and '&'.
    const string Intro=@"(?:(?:请你|请|麻烦你|麻烦|快点|能不能|可不可以|帮我|给我|我想要|我想|你能|可以|再|现在|一下)[\s，,、]*)*";
    const string Site=@"(?<site>浏览器|网页|网站|网上|网|必应|bing|百度|谷歌|google|B\s*站|哔哩哔哩|bilibili|youtube|油管)";
    const string Connector=@"[\s，,、]*(?:然后|接着|再)?[\s，,、]*(?:帮我|给我)?\s*";
    static readonly Regex Search=new(
        @"^\s*"+Intro+@"(?:(?:打开|启动|进入|访问|上|去|使用|用|通过|在)?(?:一下|一个)?\s*"+Site+
        @"\s*(?:的)?(?:网页|网站)?(?:里|上|中)?"+Connector+@")?(?:搜索|搜一搜|搜搜|搜|查找)(?:一下|下)?[\s，,：:]*",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    static readonly Regex Capture=new(
        @"^(?:给我|来|帮忙|帮我)?(?:把)?(?:当前|现在的|整个|我的|电脑|主屏幕的|主屏幕|屏幕|全屏|桌面)?(?:截(?:一?下|一?张|一?个|一次)?(?:屏幕|屏|图)|截取(?:当前|整个)?(?:屏幕|桌面)|截(?:一?张|个)?(?:当前|全屏|屏幕|桌面)(?:的)?图)(?:到剪贴板|复制到剪贴板|一下|吧|谢谢)?$",
        RegexOptions.NonBacktracking);
    public static Command? Parse(string original,string clean) {
        if(Capture.IsMatch(clean.TrimEnd('.')))return new(Op.Screenshot);
        if(clean is "打开网页" or "打开网站" or "打开一个网页" or "打开一个浏览器")return new(Op.Website,"浏览器");
        var m=Search.Match(original);
        if(!m.Success)return null;
        string query=original[m.Length..].Trim().TrimEnd('。','！','，').Trim();
        if(query.Length==0)return new(Op.Ignore,"请在“搜索”后说出关键词");
        if(Regex.IsMatch(query,@"(?:然后|接着|再帮我|并且|同时|并帮我|并总结|并分析|并整理|并告诉我|并翻译|并对比|并写|并把|发给|转交给)"))
            return new(Op.Codex);
        if(Regex.IsMatch(query,@"^(?:取消|算了|不用了|别搜了|不要搜了)$"))return new(Op.Ignore);
        var engine=Sys.Clean(m.Groups["site"].Value) switch {
            "百度"=>SearchEngine.Baidu,"谷歌" or "google"=>SearchEngine.Google,
            "b站" or "哔哩哔哩" or "bilibili"=>SearchEngine.Bilibili,
            "youtube" or "油管"=>SearchEngine.YouTube,
            _=>SearchEngine.Bing
        };
        return new(Op.WebSearch,query,Engine:engine);
    }
    public static ProcessStartInfo SearchRequest(Command command){
        if(command.Kind!=Op.WebSearch||string.IsNullOrWhiteSpace(command.Value))
            throw new ArgumentException("缺少搜索关键词");
        string prefix=command.Engine switch {
            SearchEngine.Baidu=>"https://www.baidu.com/s?wd=",
            SearchEngine.Google=>"https://www.google.com/search?q=",
            SearchEngine.Bilibili=>"https://search.bilibili.com/all?keyword=",
            SearchEngine.YouTube=>"https://www.youtube.com/results?search_query=",
            _=>"https://www.bing.com/search?q="
        };
        return new ProcessStartInfo(prefix+Uri.EscapeDataString(command.Value)){UseShellExecute=true};
    }
    public static Bitmap CapturePixels(Rectangle area){
        var pixels=new Bitmap(area.Width,area.Height,PixelFormat.Format24bppRgb);
        try{
            using var g=Graphics.FromImage(pixels);
            g.CopyFromScreen(area.Location,Point.Empty,area.Size,CopyPixelOperation.SourceCopy);
            return pixels;
        }catch{pixels.Dispose();throw;}
    }
    public static Rectangle PrimaryBounds()=>Forms.Screen.PrimaryScreen?.Bounds??throw new InvalidOperationException("没有找到主屏幕");
}
