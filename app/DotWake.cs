namespace Luma;

static class DotWake {
    const RegexOptions Options=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    const string After=@"[，,。:：!?！？.、；;…—\s]*";
    // A Latin name can touch Chinese text, but not another word, path or domain.
    // ASR often omits spaces at a language change, e.g. "BGM伊娃打开微信".
    const string Boundary=@"(?<![@/\\])(?<![a-z0-9_]\.)(?:(?<![a-z0-9_-])|(?=[\u4e00-\u9fff]))";
    const string EndLatin=@"(?![a-z0-9_@/\\-]|[.][a-z0-9])";
    const string EvaToken=@"(?:e[\s.·]*v[\s.·]*a"+EndLatin+@"|[伊依艾][娃瓦](?!斯|特|尔|娜|来了)|(?:一娃|(?<!功率)(?<!耗电)(?<!只有)(?<![每为是约])一瓦|[衣壹][娃瓦]|[伊依一]哇)(?=$|[，,。:：!?！？、\s]|打开|点进|点开|进入|访问|帮我|请|播放|暂停|把|截|切|设置|调|现在|今天|给我|搜索|让|交给|转交|转给|在谷歌|用谷歌|在浏览器|用浏览器))";
    const string EvaIntro=@"(?:(?:hey|嘿|hi|嗨|喂)"+After+@")?";
    static readonly Regex EvaPrefix=new(@"^[\s，,。.]*"+EvaIntro+EvaToken+After,Options);
    static readonly Regex SpokenEva=new(Boundary+EvaIntro+EvaToken+After,Options);
    public static bool Eva=>true;
    public static string Name=>"EVA";
    public static string Call=>"嘿，EVA";
    public static string Cue=>"请说"+"「"+Call+"」";

    // Match left to right once. A repeated call immediately after the name is
    // redundant, but another mention inside the command belongs to its payload.
    static bool Extract(string input,Regex first,Regex repeat,out string rest){
        var m=first.Match(input);
        if(!m.Success){rest=input;return false;}
        rest=input[(m.Index+m.Length)..].Trim();
        while(repeat.Match(rest) is {Success:true,Length:>0} again)
            rest=rest[again.Length..].Trim();
        return true;
    }
    public static bool Wake(string input,out string rest)=>Extract(input,SpokenEva,EvaPrefix,out rest);
    // Borderline voice matches may only arm on an isolated call.
    public static bool Bare(string input){
        var prefix=EvaPrefix;
        return Extract(input,prefix,prefix,out var tail)&&tail.Length==0;
    }
    // Deliberately isolated. These variants may start a fresh turn, never
    // strip a command prefix, fill in an answer, or authorize an action.
    static readonly Regex Alternate=new(
        @"^(?:(?:嘿|嗨|喂|黑|hey|hi)?(?:[一伊衣依医宜姨移以亦易义意忆亿艺译异壹艾爱哎诶咿噫语e][娃瓦洼哇挖蛙袜娲吧巴八拔把爸霸叭扒坝晚婉万玩丸碗完湾弯腕外歪崴百白柏佰啊呀]|(?:伊|一|依|艾|爱)华|姬[娃哇]|yi(?:wa|ba|wan|wai|bai)|[ae]va|ivy)[啊呀呢]?){1,4}$",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static bool NearCall(string input)=>input.Length<=48&&Alternate.IsMatch(Sys.Clean(input).TrimEnd('.'));
    // Only the verified microphone callback may use these short ASR variants.
    // Never use them in Wake, Split, command routing or unverified rescue.
    internal static bool VerifiedGreeting(string input)=>input.Length<=32&&
        Regex.IsMatch(Sys.Clean(input),@"^(?:hey|嘿|嗨)?[e语][瓦娃哇][.]?$");
    // For a verified, isolated greeting only. Deliberately separate from
    // Wake(): a fuzzy match must never strip a prefix and yield an action.
    internal static bool ListenOnly(string input,bool spotted){
        if(!Eva||input.Length>48)return false;
        var s=Sys.Clean(input);
        if(Bare(s)||s.Length>1&&"啊呀哎诶唉哦".Contains(s[^1])&&Bare(s[..^1]))return true;
        if(Regex.IsMatch(s,@"^(?:hey|嘿|嗨)?[伊衣依壹艾爱诶][哇娃瓦](?:啊|呀)?$"))return true;
        // A phonetic hit and a short greeting can agree even if the final
        // decoder used a homophone. No command text may follow this match.
        if(spotted&&Regex.IsMatch(s,@"^(?:hey|嘿|黑|嗨)(?:[一衣伊依壹艾爱诶][晚婉挖洼蛙哇娃瓦歪啊丸]|[姬吉][哇娃瓦])$"))return true;
        return spotted&&Regex.IsMatch(s,@"^(?:hey|嘿|嗨)?[一衣伊依壹艾爱诶][晚婉挖洼蛙哇娃瓦歪啊](?:啊|呀)?$");
    }
    // Typed requests and the local command parser never discard arbitrary text.
    public static bool Split(string input,out string rest)=>Extract(input,EvaPrefix,EvaPrefix,out rest);
    public static string Restore(string fast,string selected){
        if(!Split(fast,out var tail)||Split(selected,out _))return selected;
        string name=Name;
        if(tail.Length==0)return name;
        if(string.IsNullOrWhiteSpace(selected))return fast;
        return name+"，"+selected;
    }
}
