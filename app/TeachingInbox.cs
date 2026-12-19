using System.Security.Cryptography;

namespace Luma;

// A receipt is private, inert data. It cannot participate in rule matching or
// prediction. Only a fresh request with identical input can retry this lesson.
record TeachingDraft(string Key,Advice Suggestion);
record TeachingResult(Lesson? Action,bool Kept,string Question="");

sealed partial class LessonBook {
    public bool Unreadable=>unreadable;
    public bool HasReceipt(Lesson lesson)=>lesson.Receipt!=""&&state.Drafts?.Any(d=>d.Key==lesson.Receipt)==true;
    public int DraftCount=>state.Drafts?.Length??0;
    const int MaxDrafts=32;
    static string ReceiptKey(string text,bool spoken,VoiceReading? voice){
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new{text=text.Trim(),spoken,suggestion=voice?.Suggestion});
        try{return Convert.ToHexString(SHA256.HashData(bytes));}
        finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    static bool Eligible(string text,Advice advice){
        if(advice.Kind!="teach"||advice.Pick!=0||string.IsNullOrWhiteSpace(advice.Command)||
            advice.Command.Length>TeachingContract.MaxText||text.Length is <2 or >640||Actions.KeepLocal(text)||
            Actions.ExplicitTask(text)||Actions.KeepLocal(advice.Command))return false;
        return Actionable(Sys.Clean(text));
    }
    bool Stage(string key,Advice advice){
        if(unreadable)return false;
        var hints=advice.Guidance;
        if(hints!=null&&hints.Examples.Append(hints.Contrast).Append(hints.Misheard).Append(hints.Correction)
            .Any(s=>Actions.KeepLocal(s)))hints=null;
        var item=new TeachingDraft(key,advice with{Note="",Guidance=hints});
        var rest=(state.Drafts??[]).Where(x=>x.Key!=key).Take(MaxDrafts-1);
        return Commit(state with{Drafts=new[]{item}.Concat(rest).ToArray()});
    }
    internal Advice? Pending(string text,bool spoken,VoiceReading? voice){
        if(DraftCount==0||Actions.KeepLocal(text)||Actions.ExplicitTask(text))return null;
        string key=ReceiptKey(text,spoken,voice);
        return state.Drafts?.FirstOrDefault(d=>d.Key==key)?.Suggestion;
    }
    internal Lesson? Recheck(string text,bool spoken,VoiceReading? voice,Actions actions){
        var draft=Pending(text,spoken,voice);
        if(draft==null||!Eligible(text,draft))return null;
        var vetted=actions.FromAdvice(text,draft,spoken,voice);
        return vetted==null?null:vetted with{Receipt=ReceiptKey(text,spoken,voice)};
    }
    // Stage before attempting the action, promote and remove the receipt in
    // the same encrypted write on success. A retry only proposes a new spelling.
    internal async Task<TeachingResult> Receive(string text,Advice advice,bool spoken,VoiceReading? voice,
        Actions actions,bool persist,Func<CancellationToken,Task<Advice>>? repair,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        var action=actions.FromAdvice(text,advice,spoken,voice);
        if(!Eligible(text,advice))return new(null,false);
        var key=ReceiptKey(text,spoken,voice);
        bool kept=persist&&Stage(key,advice);
        if(action!=null)return new(action with{Receipt=key},kept);
        if(voice?.Suggestion!=null||repair==null)return new(null,kept);
        Advice revised;
        try{revised=await repair(ct);}
        catch(Exception) when(!ct.IsCancellationRequested){return new(null,kept);}
        ct.ThrowIfCancellationRequested();
        if(revised.Kind!="teach"||revised.Pick!=0)return new(null,kept);
        if(revised.Command==""){
            string note=revised.Note.Trim();
            return new(null,kept,note.EndsWith('？')||note.EndsWith('?')?note:"");
        }
        if(!Eligible(text,revised))return new(null,kept);
        var fixedAction=actions.FromAdvice(text,revised,spoken,voice);
        if(fixedAction==null)return new(null,kept);
        if(persist)kept=Stage(key,revised)||kept;
        return new(fixedAction with{Receipt=key},kept);
    }
}
