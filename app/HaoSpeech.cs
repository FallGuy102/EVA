using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Luma;

// One local engine for all previews and whole-utterance decodes. Each preview
// has its own disposable session. Only /transcribe can produce a command.
sealed class HaoSpeech : IDisposable {
    static string Folder=>Path.Combine(Sys.Runtime,"haolive");
    internal static string Backend=>File.Exists(Path.Combine(Folder,"cpu.flag"))?"cpu":File.Exists(Path.Combine(Folder,"vulkan.flag"))?"vulkan":"cuda";
    static string Exe=>Path.Combine(Folder,"haolive-server.exe");
    static string Model=>Path.Combine(Folder,"confucius4-r2t2-q4_k.gguf");
    public static bool Installed=>File.Exists(Exe)&&File.Exists(Model);
    readonly Process worker;
    readonly HttpClient http=new(new SocketsHttpHandler{UseProxy=false,AllowAutoRedirect=false,UseCookies=false}){
        Timeout=Timeout.InfiniteTimeSpan,MaxResponseContentBufferSize=65536
    };
    public int Pid=>worker.Id;
    public bool Alive=>!worker.HasExited;
    readonly SafeFileHandle job;
    // The upstream server doesn't watch stdin. A private job also frees its
    // CUDA context when the desktop host is terminated unexpectedly.
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateJobObjectW(IntPtr attributes,string? name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(SafeFileHandle h,int c,byte[] b,uint n);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);

    public HaoSpeech(){
        string secret=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",secret);
        var si=Sys.Info(Exe,"--model",Model,"--host","127.0.0.1","--port","0","--token",secret,
                        "--backend",Backend,"--threads","4","--step-ms","160","--max-tokens","96");
        si.WorkingDirectory=Folder;
        job=CreateJobObjectW(IntPtr.Zero,null);
        try{
            // JOBOBJECT_EXTENDED_LIMIT_INFORMATION (x64), LimitFlags at byte 16.
            byte[] info=new byte[144];
            BitConverter.GetBytes(0x2000u).CopyTo(info,16);
            if(job.IsInvalid||!SetInformationJobObject(job,9,info,(uint)info.Length))
                throw new IOException("无法建立语音进程保护");
            worker=Process.Start(si)??throw new IOException("无法启动 R2T2");
            if(!AssignProcessToJobObject(job,worker.Handle))throw new IOException("无法绑定语音进程");
            _=worker.StandardError.BaseStream.CopyToAsync(Stream.Null);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(65));
            Init(timeout.Token).GetAwaiter().GetResult();
        }catch{
            Sys.Stop(worker);worker?.Dispose();job.Dispose();http.Dispose();throw;
        }
    }
    async Task Init(CancellationToken token){
        var line=await worker.StandardOutput.ReadLineAsync(token).ConfigureAwait(false);
        if(line==null)throw new IOException("R2T2 初始化中断");
        using var doc=JsonDocument.Parse(line);
        var start=doc.RootElement;
        if(start.Str("event")!="ready"||start.GetProperty("api_version").GetInt32()!=1)
            throw new InvalidDataException("HaoLive 版本不匹配");
        int port=start.GetProperty("port").GetInt32();
        http.BaseAddress=new Uri($"http://127.0.0.1:{port}/");
        var health=await Request(HttpMethod.Get,"health",null,token).ConfigureAwait(false);
        if(health.Str("status")!="ok"||health.Str("backend")!=Backend||health.Str("model")!="qwen3asr")
            throw new InvalidDataException("R2T2 "+Backend+" 未就绪");
        // Pay the first-kernel startup cost without recording any microphone data.
        var warm=await Request(HttpMethod.Post,"v1/transcribe",new byte[16000],token).ConfigureAwait(false);
        if(warm.Str("type")!="final")throw new InvalidDataException("R2T2 预热失败");
        // The streaming path initializes a separate decoder cache. Prime
        // the first two typical frame sizes before advertising readiness.
        var id=await Begin(token).ConfigureAwait(false);
        try{
            await Append(id,new float[10400],token,true).ConfigureAwait(false);
            await Append(id,new float[3200],token,true).ConfigureAwait(false);
        }finally{await End(id).ConfigureAwait(false);}
    }
    async Task<JsonElement> Request(HttpMethod method,string path,byte[]? audio,CancellationToken cancel){
        using var msg=new HttpRequestMessage(method,path);
        if(audio!=null){
            msg.Content=new ByteArrayContent(audio);
            msg.Content.Headers.ContentType=new MediaTypeHeaderValue("audio/pcm");
        }
        try{
            using var response=await http.SendAsync(msg,cancel).ConfigureAwait(false);
            byte[] body=await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
            using var doc=JsonDocument.Parse(body);
            var root=doc.RootElement;
            if(!response.IsSuccessStatusCode&&root.TryGetProperty("error",out var error)&&
               error.Str("message").Contains("generation token limit reached",StringComparison.Ordinal))
                throw new OutputLimit();
            response.EnsureSuccessStatusCode();
            return root.Clone();
        }finally{if(audio!=null)Array.Clear(audio);}
    }
    sealed class OutputLimit:Exception {}
    static byte[] Pcm(ReadOnlySpan<float> samples){
        var bytes=new byte[samples.Length*2];
        var pcm=MemoryMarshal.Cast<byte,short>(bytes.AsSpan());
        for(int i=0;i<samples.Length;i++)
            pcm[i]=(short)Math.Clamp(MathF.Round(samples[i]*32768),short.MinValue,short.MaxValue);
        return bytes;
    }
    public string Decode(float[] samples){
        if(samples.Length is 0 or >480000)return "";
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try{
            var result=Request(HttpMethod.Post,"v1/transcribe",Pcm(samples),limit.Token).GetAwaiter().GetResult();
            if(result.Str("type")!="final"||result.Str("model")!="qwen3asr"||
               Math.Abs(result.GetProperty("audio_ms").GetInt32()-samples.Length/16)>1)
                throw new InvalidDataException("整句转写不完整");
            string text=result.Str("text").Trim().TrimEnd('。','！','？','，','.',',','?','!');
            return text.Contains("<asr_text>",StringComparison.OrdinalIgnoreCase)||
                Regex.IsMatch(text,@"(.{2,18})\1{4,}")?"":text;
        }catch(OutputLimit){return "";}
    }

    public async Task<string> Begin(CancellationToken token){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(3000);
        var r=await Request(HttpMethod.Post,"v1/sessions",null,limit.Token).ConfigureAwait(false);
        var id=r.Str("session_id");
        if(!Regex.IsMatch(id,@"^[0-9]{1,48}$")||r.Str("model")!="qwen3asr")
            throw new InvalidDataException("字幕会话错误");
        return id;
    }
    public async Task<string> Append(string id,ReadOnlyMemory<float> frame,CancellationToken token,bool warm=false){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        if(!warm)limit.CancelAfter(2500);
        var r=await Request(HttpMethod.Post,$"v1/sessions/{id}/audio",Pcm(frame.Span),limit.Token).ConfigureAwait(false);
        if(r.Str("session_id")!=id||r.Str("type")!="partial")throw new InvalidDataException("字幕会话已切换");
        return r.GetProperty("updated").GetBoolean()?r.Str("text"):"";
    }
    public async Task End(string id){
        try{
            using var limit=new CancellationTokenSource(1500);
            using var response=await http.DeleteAsync("v1/sessions/"+id,limit.Token).ConfigureAwait(false);
        }catch(Exception e) when(e is HttpRequestException or OperationCanceledException or ObjectDisposedException){}
    }
    public void Dispose(){
        http.Dispose();job.Dispose();
        try{if(!worker.WaitForExit(1500))Sys.Stop(worker);}finally{worker.Dispose();}
    }
}
