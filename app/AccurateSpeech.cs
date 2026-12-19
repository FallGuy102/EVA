using SherpaOnnx;
namespace Luma;

static class AccurateSpeech {
#if ASR_COMPARISON
    public const string DirectoryName="sherpa-onnx-qwen3-asr-0.6B-int8-2026-03-25";
    static string FileAt(string name)=>Path.Combine(Sys.Runtime,DirectoryName,name);
    static readonly string[] Required=["conv_frontend.onnx","encoder.int8.onnx","decoder.int8.onnx","tokenizer/merges.txt","tokenizer/tokenizer_config.json","tokenizer/vocab.json"];
    public static bool Installed=>Required.All(name=>File.Exists(FileAt(name)));
#endif
    static readonly string[] CoreNames=["XQC","Kick","Codex","GitHub","ChatGPT","YouTube","Blender","Steam","Chrome","VS Code","Discord","Unreal Engine","Unity","哔哩哔哩","夜市","网易云音乐"];
    static readonly string[] Echoes=Enumerable.Range(0,CoreNames.Length-4)
        .Select(i=>Sys.Clean(string.Concat(CoreNames.Skip(i).Take(5)))).ToArray();
    public static string Vocabulary(string[]? learned=null){
        var names=new List<string>{DotWake.Eva?"EVA":"Dot"};
        names.AddRange(CoreNames);
        if(learned!=null)names.InsertRange(1,learned.Where(WindowTargets.Known).Take(6));
        try{
            var projects=JsonSerializer.Deserialize<Project[]>(File.ReadAllText(Path.Combine(Sys.Home,"projects.json")));
            foreach(var p in projects??[])
                if(Regex.IsMatch(p.name,@"^[A-Za-z][A-Za-z0-9]{3,24}$"))names.Add(p.name);
        }catch{}
        return string.Join(",",names.Distinct(StringComparer.OrdinalIgnoreCase).Take(22));
    }
    // Qwen can echo the hotword prompt on weak audio. A run of five literal
    // adjacent vocabulary items should not become a user request or an Astra turn.
    public static bool VocabularyEcho(string raw){
        if(raw.Length<20)return false;
        string compact=Sys.Clean(raw);
        return Echoes.Any(compact.Contains);
    }
#if ASR_COMPARISON
    public static OfflineRecognizer Create(string[]? learned=null){
        if(!Installed)throw new FileNotFoundException("未找到 Qwen3-ASR 模型");
        var config=new OfflineRecognizerConfig();
        config.ModelConfig.Qwen3Asr.ConvFrontend=FileAt("conv_frontend.onnx");
        config.ModelConfig.Qwen3Asr.Encoder=FileAt("encoder.int8.onnx");
        config.ModelConfig.Qwen3Asr.Decoder=FileAt("decoder.int8.onnx");
        config.ModelConfig.Qwen3Asr.Tokenizer=FileAt("tokenizer");
        config.ModelConfig.Qwen3Asr.Hotwords=Vocabulary(learned);
        config.ModelConfig.Qwen3Asr.MaxTotalLen=512;
        config.ModelConfig.Qwen3Asr.MaxNewTokens=180;
        config.ModelConfig.Qwen3Asr.Temperature=0;
        config.ModelConfig.Qwen3Asr.Seed=42;
        config.ModelConfig.Provider="cpu";config.ModelConfig.NumThreads=5;
        config.ModelConfig.Tokens="";
        return new OfflineRecognizer(config);
    }
    public static string Decode(OfflineRecognizer model,float[] data){
        using var pass=model.CreateStream();
        pass.AcceptWaveform(16000,data);model.Decode(pass);
        return pass.Result.Text.Trim().TrimEnd('。','！','？','，','.',',','?','!');
    }
#endif
}


sealed class SpeechEnhancer:IDisposable {
    readonly object gate=new();
    #if ASR_COMPARISON
    OfflineRecognizer? model;
    DictationPipe? gpu;
    volatile HaoSpeech? hao;
    internal string? CudaModel;
    internal bool RequireCuda;
    internal int GpuPid=>hao?.Pid??gpu?.Pid??0;
    internal bool OnGpu=>(hao!=null||gpu!=null)&&Ready;
    internal bool Shared=>hao!=null&&Ready;
    internal string EngineName=>Shared?"R2T2":"Qwen3-ASR";
    internal HaoSpeech? CaptionEngine(){ lock(gate){ Ensure();return hao; } }
    internal string ModelSize=>Shared?"Q4_K":OnGpu&&large?"1.7B":"0.6B";
    bool large;
    void StartGpu(string name){
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(50));
        var next=new DictationPipe(CancellationToken.None,name,AccurateSpeech.Vocabulary(loadedTerms));
        try{next.Ready(limit.Token).GetAwaiter().GetResult();}
        catch{next.Dispose();throw;}
        large=name=="qwen17-gpu";
        gpu=next;
    }
    void CloseModel(){var old=hao;hao=null;old?.Dispose();gpu?.Dispose();gpu=null;model?.Dispose();model=null;}
    bool disposed;
    volatile bool sleeping;
    public bool Sleeping=>sleeping;
    internal bool Loaded=>model!=null||gpu!=null||hao!=null;
    public volatile string State="加载中",Error="";
    public volatile bool Decoding;
    public bool Ready=>State=="就绪";
    bool loadedEva;
    volatile string[] terms=[];
    public Func<string,bool>? ExactCreator;
    string[]? loadedTerms;
    public void LearnTerms(string[] words){
        if(words.SequenceEqual(terms))return;
        terms=words;
        if(Ready&&!sleeping)Warm();
    }
    public void Reload(){if(!sleeping)Warm();}
    public void Warm(){
        sleeping=false;
        if(State=="休眠")State="加载中";
        _=Task.Run(()=>{try{lock(gate){if(!disposed&&!sleeping)Ensure();}}catch{}});
    }
    public Task Unload(){
        sleeping=true;
        return Task.Run(()=>{
            lock(gate){
                if(!sleeping||disposed)return;
                CloseModel();loadedTerms=null;
                State="休眠";Error="";
            }
        });
    }
    void Ensure(){
        if(disposed)throw new ObjectDisposedException(nameof(SpeechEnhancer));
        if(sleeping)throw new OperationCanceledException();
        if(hao?.Alive==true)return;
        if(hao==null&&Loaded&&loadedEva==DotWake.Eva&&ReferenceEquals(loadedTerms,terms))return;
        CloseModel();loadedEva=DotWake.Eva;State="加载中";Error="";
        try{
            loadedTerms=terms;
            if(CudaModel is string name){
                try{
                    if(name=="auto"){
                        if(HaoSpeech.Installed){
                            try{hao=new HaoSpeech();}
                            catch(Exception e){Error="R2T2 启动失败 · "+e.GetType().Name+" · 备用 0.6B";}
                        }else Error="未安装 R2T2 · 备用 0.6B";
                        if(hao==null)StartGpu("qwen-gpu");
                    }else StartGpu(name);
                }catch(Exception e){
                    if(RequireCuda)throw;
                    Error="GPU 未就绪 · 已转 CPU "+e.GetType().Name;
                }
            }
            if(hao==null&&gpu==null)model=AccurateSpeech.Create(loadedTerms);
            State="就绪";
        }catch(Exception ex){Error=ex.Message;State="不可用";throw;}
    }
    string Decode(float[] samples){
        if(hao!=null||gpu!=null){
            try{return hao!=null?hao.Decode(samples):gpu!.Decode(samples);}
            catch(Exception) when(!RequireCuda){
                bool retrySmall=hao!=null||large;
                CloseModel();
                if(retrySmall&&CudaModel=="auto"){
                    try{Error="识别进程中断 · 备用 0.6B";StartGpu("qwen-gpu");return gpu!.Decode(samples);}
                    catch{CloseModel();}
                }
                Error="GPU 中断 · 已转 CPU";
                model=AccurateSpeech.Create(loadedTerms);
            }
        }
        return AccurateSpeech.Decode(model!,samples);
    }
    #else
    volatile HaoSpeech? hao;
    internal int GpuPid=>hao?.Pid??0;
    internal bool OnGpu=>Shared&&HaoSpeech.Backend!="cpu";
    internal bool Shared=>hao!=null&&Ready;
    internal string EngineName=>"R2T2";
    internal string ModelSize=>"Q4_K";
    internal HaoSpeech CaptionEngine(){lock(gate){Ensure();return hao!;}}
    void CloseModel(){var old=hao;hao=null;old?.Dispose();}
    bool disposed;
    volatile bool sleeping;
    public bool Sleeping=>sleeping;
    internal bool Loaded=>hao!=null;
    public volatile string State="加载中",Error="";
    public volatile bool Decoding;
    public bool Ready=>State=="就绪";
    public Func<string,bool>? ExactCreator;
    // R2T2 has no decoder hotword argument. Corrections run after transcription.
    public void LearnTerms(string[] words){}
    public void Reload(){if(!sleeping)Warm();}
    public void Warm(){
        sleeping=false;
        if(!Ready)State="加载中";
        _=Task.Run(()=>{try{lock(gate){if(!disposed&&!sleeping)Ensure();}}catch{}});
    }
    public Task Unload(){
        sleeping=true;
        return Task.Run(()=>{
            lock(gate){
                if(!sleeping||disposed)return;
                CloseModel();
                State="休眠";Error="";
            }
        });
    }
    void Ensure(){
        if(disposed)throw new ObjectDisposedException(nameof(SpeechEnhancer));
        if(sleeping)throw new OperationCanceledException();
        if(hao?.Alive==true)return;
        CloseModel();State="加载中";Error="";
        try{
            if(!HaoSpeech.Installed)throw new FileNotFoundException("未找到 R2T2 或 HaoLive");
            hao=new HaoSpeech();
            State="就绪";
        }catch(Exception ex){
            Error=ex.Message;State="R2T2 不可用";
            throw new IOException("请检查 R2T2 与显卡，重新开麦",ex);
        }
    }
    string Decode(float[] samples){
        try{return hao!.Decode(samples);}
        catch(Exception ex){
            CloseModel();Error=ex.Message;State="R2T2 不可用";
            throw new IOException("R2T2 已中断，请重新开麦",ex);
        }
    }
    #endif
    // Share the active engine's loaded weights. A preview is expendable if a final,
    // a vocabulary refresh or a previous decode already owns the model.
    public string Preview(float[] audio){
        if(!Monitor.TryEnter(gate))return "";
        try{
            if(disposed||sleeping||!Loaded||!Ready||Decoding)return "";
            if(!Normalize(audio))return "";
            string text=Decode(audio);
            if(text.Contains("<asr_text>",StringComparison.OrdinalIgnoreCase))return "";
            if(AccurateSpeech.VocabularyEcho(text)||Regex.IsMatch(text,@"(.{2,18})\1{3,}"))return "";
            return text;
        }finally{Monitor.Exit(gate);}
    }
    static bool Normalize(float[] audio){
        if(audio.Length<3200)return false;
        float peak=audio.Max(Math.Abs);
        if(peak<.0005f)return false;
        if(peak<.35f){
            float gain=Math.Min(12f,.5f/peak);
            for(int i=0;i<audio.Length;i++)audio[i]*=gain;
        }
        return true;
    }
    // Same microphone samples as the streaming worker. No command retries or routing.
    public string Dictate(float[] audio){
        lock(gate){
            if(!Normalize(audio))return "";
            Ensure();string text=Decode(audio);
            return AccurateSpeech.VocabularyEcho(text)?"":text;
        }
    }
    public string Resolve(float[] audio,bool requireWake=true){
        lock(gate){
            Decoding=true;
            try{
                if(!Normalize(audio))return "";
                Ensure();
                string s=Decode(audio);
                bool woke=DotWake.Wake(s,out var body);
                if(AccurateSpeech.VocabularyEcho(body))return "";
                if(Regex.IsMatch(body,@"(.{2,18})\1{4,}"))return "";
                // Once a separate call has armed the turn there is no missing
                // name to recover. Confirmation checks below still run.
                // Retry with padding, never invent a wake word or change the body.
                if(requireWake&&!woke&&audio.Length<=16000*7&&Regex.IsMatch(Sys.Clean(s),@"^(帮我|给我|请|麻烦|截取|截屏|打开|启动|播放|暂停|把音量|切换)")){
                    var retry=new float[audio.Length+6400];audio.CopyTo(retry,4800);
                    try{
                        var other=Decode(retry);
                        if(DotWake.Wake(other,out var rest)&&Sys.Clean(s)==Sys.Clean(rest))s=other;
                    }finally{Array.Clear(retry);}
                }
                if(woke&&audio.Length<=16000*8&&SpeechContext.RetryCandidate(s,out string expected,ExactCreator)){
                    var retry=new float[audio.Length+6400];audio.CopyTo(retry,4800);
                    try{
                        var second=Decode(retry);
                        if(SpeechContext.Agrees(expected,second))s=second;
                    }finally{Array.Clear(retry);}
                }
                if(IsSend(s)){
                    var padded=new float[audio.Length+3200];
                    audio.CopyTo(padded,1600);
                    try{
                        var again=Decode(padded);
                        if(!IsSend(again))return "请再确认";
                    }finally{Array.Clear(padded);}
                }
                return s;
            }finally{Decoding=false;}
        }
    }
    internal static bool IsSend(string text){
        DotWake.Wake(text,out var body);
        return Regex.IsMatch(Sys.Clean(body).TrimEnd('.','啊','吧','呀'),
            @"^(?:确认发送|确认转交|确认转交给codex|确定发送|确认发给codex)$");
    }
    public void Dispose(){lock(gate){disposed=true;CloseModel();}}
}
