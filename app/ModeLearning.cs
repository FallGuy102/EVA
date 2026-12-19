namespace Luma;
sealed partial class PersonalModes {
    internal void Learned(SavedMode saved){
        var book=Read();
        if(book.Modes.Contains(saved))Save(book with{Modes=book.Modes.Select(m=>m==saved?m with{Lessons=null}:m).ToArray()});
    }
}
partial class Floating {
    bool RememberModeTeaching(SavedMode saved,Command[] executed){
        if(saved.Lessons is not {Length:>0} parts||ActiveLessons is not {} book||modeTesting||testing)return false;
        bool added=false;
        try{
            if(!Modes.Read().Modes.Contains(saved))return false;
            foreach(var part in parts){
                var lesson=actions.FromAdvice(part.Source,new("teach",0,part.Canonical,""),false);
                if(lesson==null||part.Start<0||!executed.Skip(part.Start).Take(lesson.Plan.Length).SequenceEqual(lesson.Plan))continue;
                if(book.Lookup(part.Source,actions)?.Plan.SequenceEqual(lesson.Plan)==true)continue;
                if(!book.Save(lesson))return added;
                added=true;
            }
            Modes.Learned(saved);
        }catch{/* An unavailable lesson store must never retry the action. */}
        return added;
    }
}
