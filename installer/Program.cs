using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

record Asset(string name,string url,string target,string hash,long size,string kind,string variant);
static class Package {
    static Stream Resource(string name)=>Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!;
    static readonly HttpClient http=new(){Timeout=TimeSpan.FromMinutes(60)};
    public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","EVA");
    static readonly string[] Keywords=["tokens.txt","encoder-epoch-13-avg-2-chunk-8-left-64.int8.onnx","decoder-epoch-13-avg-2-chunk-8-left-64.onnx","joiner-epoch-13-avg-2-chunk-8-left-64.int8.onnx"];
    static async Task Fetch(Asset a,string file,Action<long> tick,CancellationToken cancel){
        for(int i=0;;i++){
            try{
                long offset=File.Exists(file)?new FileInfo(file).Length:0;
                if(offset!=a.size){
                    using var req=new HttpRequestMessage(HttpMethod.Get,a.url);
                    if(offset>0&&offset<a.size)req.Headers.Range=new RangeHeaderValue(offset,null);
                    using var res=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,cancel);
                    res.EnsureSuccessStatusCode();
                    if(res.StatusCode!=HttpStatusCode.PartialContent)offset=0;
                    else if(res.Content.Headers.ContentRange?.From!=offset)throw new IOException("下载位置不匹配");
                    using var src=await res.Content.ReadAsStreamAsync(cancel);
                    using var dst=new FileStream(file,offset>0?FileMode.Append:FileMode.Create,FileAccess.Write,FileShare.None);
                    byte[] buf=new byte[262144];int n;long last=0;
                    while(true){
                        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
                        timeout.CancelAfter(90000);
                        n=await src.ReadAsync(buf,timeout.Token);
                        if(n==0)break;
                        if((offset+=n)>a.size)throw new IOException("文件大小不匹配");
                        await dst.WriteAsync(buf.AsMemory(0,n),cancel);
                        if(offset-last>1048576){tick(offset);last=offset;}
                    }
                }
                if(new FileInfo(file).Length!=a.size)throw new IOException("下载中断");
                using(var data=File.OpenRead(file)){
                    if(Convert.ToHexStringLower(await SHA256.HashDataAsync(data,cancel))==a.hash){tick(a.size);return;}
                }
                File.Delete(file);throw new IOException("SHA-256 校验失败");
            }catch(Exception e)when(!cancel.IsCancellationRequested){
                if(i>=2)throw new IOException(a.name+" 下载失败。可重新打开安装程序续传。\n"+e.Message);
                await Task.Delay(1500,cancel);
            }
        }
    }
    static void CheckTarget(string root){
        if(!Directory.Exists(root))return;
        if(!File.Exists(Path.Combine(root,".eva-install"))||File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("安装目录被其他文件占用。");
        if(Process.GetProcessesByName("Luma").Any(p=>{try{return p.MainModule?.FileName==Path.Combine(root,"Luma.exe");}catch{return false;}}))
            throw new IOException("请先在托盘退出 EVA。");
    }
    public static async Task Install(string root,string mode,IProgress<(int,string)> progress,CancellationToken cancel){
        CheckTarget(root);
        using var manifest=Resource("assets.json");
        var assets=JsonSerializer.Deserialize<Asset[]>(manifest)!.Where(x=>x.variant=="all"||x.variant==mode).ToArray();
        long total=assets.Sum(a=>a.size),done=0;
        var cache=root+".downloads";
        Directory.CreateDirectory(cache);
        if(File.GetAttributes(cache).HasFlag(FileAttributes.ReparsePoint))throw new IOException("下载目录不能是链接。");
        var stage=root+".stage-"+Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try{
            using(var zip=Resource("app.zip"))ZipFile.ExtractToDirectory(zip,stage);
            string rt=Path.Combine(stage,"runtime");
            Directory.CreateDirectory(rt);
            foreach(var a in assets){
                cancel.ThrowIfCancellationRequested();
                var f=Path.Combine(cache,a.hash);
                void Update(long n)=>progress.Report(((int)((done+n)*100/total),$"{a.name}   ·   {(done+n)/1048576} / {total/1048576} MiB"));
                Update(0);
                await Fetch(a,f,Update,cancel);
                done+=a.size;
                var target=Path.Combine(rt,a.target);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if(a.kind=="file")File.Copy(f,target);
                else if(a.kind=="tar"){
                    var psi=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"tar.exe")){UseShellExecute=false,CreateNoWindow=true};
                    foreach(string s in new[]{"-xf",f,"-C",rt}.Concat(Keywords.Select(k=>a.target+"/"+k)))psi.ArgumentList.Add(s);
                    using var tar=Process.Start(psi)!;await tar.WaitForExitAsync();
                    if(tar.ExitCode!=0||Keywords.Any(k=>!File.Exists(Path.Combine(target,k))))throw new IOException("无法解压唤醒模型");
                    File.Move(Path.Combine(stage,"eva.txt"),Path.Combine(target,"eva.txt"));
                }else {
                    using var z=ZipFile.OpenRead(f);
                    Directory.CreateDirectory(target);
                    foreach(var entry in z.Entries){
                        if(entry.Name==""||a.name=="llama"&&!(entry.Name.EndsWith(".dll")||entry.Name=="llama-server.exe"||entry.Name.StartsWith("LICENSE")))continue;
                        entry.ExtractToFile(Path.Combine(target,entry.Name));
                    }
                }
            }
            if(mode!="cuda126")File.WriteAllText(Path.Combine(rt,"haolive",mode+".flag"),"");
            foreach(string rel in new[]{"Luma.exe","Luma.dll","sherpa-onnx.dll","runtime/haolive/haolive-server.exe","runtime/llama/llama-server.exe"})
                if(!File.Exists(Path.Combine(stage,rel)))throw new IOException("组件缺失 "+rel);
            File.WriteAllText(Path.Combine(stage,".eva-install"),"1");
            cancel.ThrowIfCancellationRequested();
            CheckTarget(root);
            var backup=root+".previous-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            bool upgrade=Directory.Exists(root);
            if(upgrade){
                if(Directory.Exists(backup))throw new IOException("请先检查并移走上次备份 "+backup);
                Directory.Move(root,backup);
            }
            try{
                Directory.Move(stage,root);
                if(upgrade){
                    foreach(string d in new[]{"preferences","logs"}){
                        var old=Path.Combine(backup,d);
                        if(Directory.Exists(old))Directory.Move(old,Path.Combine(root,d));
                    }
                    var projects=Path.Combine(backup,"projects.json");
                    if(File.Exists(projects))File.Copy(projects,Path.Combine(root,"projects.json"));
                }
            }catch{
                if(upgrade&&Directory.Exists(backup)){
                    foreach(string d in new[]{"preferences","logs"}){
                        var current=Path.Combine(root,d);
                        if(Directory.Exists(current)&&!Directory.Exists(Path.Combine(backup,d)))Directory.Move(current,Path.Combine(backup,d));
                    }
                    if(Directory.Exists(root))Directory.Move(root,stage);
                    Directory.Move(backup,root);
                }
                throw;
            }
            foreach(var a in assets)try{File.Delete(Path.Combine(cache,a.hash));}catch(IOException){}
        }finally{
            if(Directory.Exists(stage)&&!File.GetAttributes(stage).HasFlag(FileAttributes.ReparsePoint))Directory.Delete(stage,true);
        }
    }
    public static void Shortcut(){
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"EVA.lnk");
        string exe=Path.Combine(Root,"Luma.exe");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic link=shell.CreateShortcut(path);
        if(File.Exists(path)&&!exe.Equals((string)link.TargetPath,StringComparison.OrdinalIgnoreCase))throw new IOException("已保留原桌面快捷方式。");
        link.TargetPath=exe;link.WorkingDirectory=Root;link.IconLocation=exe+",0";link.Arguments="";link.Save();
    }
}

sealed class Setup:Form{
    static readonly string[] modes=["cpu","cuda126","vulkan"];
    readonly CancellationTokenSource stop=new();
    bool working;
    public Setup(){
        Text="EVA   /   Windows x64";
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font=new Font("Microsoft YaHei UI",10);StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.Dpi;FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;
        ClientSize=new Size(574,405);
        var title=new Label{Text="安装 EVA",Font=new Font(Font.FontFamily,23,FontStyle.Bold),Location=new(30,18),Size=new(514,56)};
        var note=new Label{Text="自带 .NET，联网下载并校验约 2.3–2.9 GB 组件。请预留 7 GB。\n启动时保持关麦。自动识别本机 Codex，使用你自己的登录。\n开启 Astra 时，未识别的指令文字、候选项目和会话标题可能\n发给 Codex，消耗该账号额度。可在 EVA 设置中关闭。",Location=new(32,86),Size=new(517,100)};
        var pick=new ComboBox{Location=new(34,190),Size=new(507,38),DropDownStyle=ComboBoxStyle.DropDownList};
        pick.Items.AddRange(["CPU   ·   通用，速度取决于处理器","NVIDIA   ·   CUDA 12.6，需兼容的显卡驱动","Vulkan   ·   AMD / Intel / NVIDIA，需兼容的驱动"]);
        pick.SelectedIndex=File.Exists(Path.Combine(Environment.SystemDirectory,"nvcuda.dll"))?1:0;
        var state=new Label{Text=Package.Root,AutoEllipsis=true,Location=new(32,243),Size=new(510,26)};
        var bar=new ProgressBar{Location=new(34,279),Size=new(507,9)};
        var start=new Button{Text="安装并启动",Location=new(378,322),Size=new(163,48)};
        var shortcut=new CheckBox{Text="创建桌面快捷方式",Location=new(32,332),Size=new(232,32),Checked=true};
        Controls.AddRange([title,note,pick,state,bar,start,shortcut]);
        FormClosing+=(_,e)=>{if(working){e.Cancel=true;stop.Cancel();state.Text="正在安全停止…";}};
        start.Click+=async(_,_)=>{
            start.Enabled=pick.Enabled=shortcut.Enabled=false;working=true;
            var progress=new Progress<(int,string)>(p=>{state.Text=p.Item2;bar.Value=p.Item1;});
            var mode=modes[pick.SelectedIndex];
            try{
                await Task.Run(()=>Package.Install(Package.Root,mode,progress,stop.Token));
                if(shortcut.Checked)try{Package.Shortcut();}catch(Exception ex){MessageBox.Show("安装完成。"+ex.Message);}
                Process.Start(new ProcessStartInfo(Path.Combine(Package.Root,"Luma.exe"),"--panel"){WorkingDirectory=Package.Root,UseShellExecute=false});
                working=false;Close();
            }catch(Exception ex){
                working=false;
                if(stop.IsCancellationRequested){Close();return;}
                MessageBox.Show(this,ex.Message,"EVA");start.Enabled=pick.Enabled=shortcut.Enabled=true;
            }
        };
    }
    [STAThread]static void Main(string[] args){
#if SETUP_TEST
        if(args is ["--test",string root,string mode]){Package.Install(root,mode,new Progress<(int,string)>(),CancellationToken.None).GetAwaiter().GetResult();return;}
#endif
        ApplicationConfiguration.Initialize();Application.Run(new Setup());}
}
