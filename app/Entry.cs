namespace Luma;
static partial class Entry {
    [STAThread] public static void Main(string[] args) {
        if(args is ["--verify-release"]){ReleaseCheck.Run();return;}
        Launch(args);
    }
    static partial void Launch(string[] args);
}
