namespace Luma;
static class DesktopShortcuts {
    [StructLayout(LayoutKind.Sequential)] struct Keyboard {
        public ushort Key,Scan;public uint Flags,Time;public nint Extra;
    }
    // EVA is published for x64. INPUT's union is the size of MOUSEINPUT (32 bytes).
    [StructLayout(LayoutKind.Explicit,Size=40)] struct Input {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public Keyboard Key;
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count,Input[] inputs,int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    internal static async Task<StepResult> Run(Command cmd,CancellationToken ct){
        string name=cmd.Value;
        if(!Routine.Shortcuts.TryGetValue(name,out var choice))return StepResult.Fail("未找到快捷操作");
        TargetWindow? window=null;
        if(choice.Keys[0]!=91){
            window=WindowTargets.Resolve("");
            if(cmd.N!=0&&window.App!=(cmd.N switch{1=>"chrome",2=>"msedge",3=>"firefox",_=>""}))return StepResult.Fail("请先切到指定的浏览器");
            if(choice.Web&&!WindowTargets.IsBrowser(window))return StepResult.Fail("请先切到要操作的浏览器");
            if(!choice.Web&&!WindowTargets.IsBrowser(window)&&window.App is not ("notepad" or "winword" or "excel" or "powerpnt" or "code" or "explorer" or "acrobat" or "acrord32" or "wps" or "wpsoffice" or "obsidian" or "wordpad" or "notepad++" or "onenote"))
                return StepResult.Fail("请先切到浏览器、文档或编辑器");
            if(window.App=="explorer"&&name is "粘贴" or "撤销" or "重做" or "保存")return StepResult.Fail("不操作资源管理器里的文件");
            if(!await WindowTargets.Focus(window,ct))return StepResult.Fail("焦点不在目标窗口，未发送快捷键");
        }
        ct.ThrowIfCancellationRequested();
        if(new[]{16,17,18,91,92}.Any(k=>GetAsyncKeyState(k)<0))return StepResult.Fail("请先松开功能键");
        if(window!=null&&!WindowTargets.IsFocused(window))return StepResult.Fail("窗口已切换，未发送快捷键");
        Input Key(int code,bool up)=>new(){Type=1,Key=new Keyboard{Key=(ushort)code,Flags=(up?2u:0)|(code is >=33 and <=40 or 91?1u:0)}};
        var sequence=choice.Keys.Select(k=>Key(k,false)).Concat(choice.Keys.Reverse().Select(k=>Key(k,true))).ToArray();
        uint count=SendInput((uint)sequence.Length,sequence,Marshal.SizeOf<Input>());
        if(count!=sequence.Length){
            if(count>0){
                var release=choice.Keys.Reverse().Select(k=>Key(k,true)).ToArray();
                SendInput((uint)release.Length,release,Marshal.SizeOf<Input>());
            }
            return StepResult.Fail("系统未接受快捷键");
        }
        await Task.Delay(90,ct);
        return "已请求"+name;
    }
}
