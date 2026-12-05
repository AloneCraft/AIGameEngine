namespace AIGameEngine.Studio;
internal sealed class SceneEditHistory{
    private const int Limit=32;
    internal sealed record Draft(string Text,string?Selection);
    private sealed record Change(Draft Before,Draft After);
    private readonly List<Change>Undo=[];
    private readonly List<Change>Redo=[];
    private(string?Project,string?Path)Scope;
    internal void Open(string?Project,string?Path){
        if(this.Scope==(Project,Path)){return;}
        this.Scope=(Project,Path);
        this.Undo.Clear();
        this.Redo.Clear();
    }
    internal void Record(string Before,string After,string?BeforeSelection,string?AfterSelection){
        if(SameText(Before,After)){return;}
        if(this.Undo.Count>0&&!SameText(this.Undo[^1].After.Text,Before)){this.Undo.Clear();}
        if(this.Undo.Count==Limit){this.Undo.RemoveAt(0);}
        this.Undo.Add(new(new(Before,BeforeSelection),new(After,AfterSelection)));
        this.Redo.Clear();
    }
    internal bool CanUndo(string Text)=>this.Undo.Count>0&&SameText(this.Undo[^1].After.Text,Text);
    internal bool CanRedo(string Text)=>this.Redo.Count>0&&SameText(this.Redo[^1].Before.Text,Text);
    internal Draft?Move(string Text,bool Forward){
        bool 選んだ真偽値か;
        if(Forward){
            選んだ真偽値か=this.CanRedo(Text);
        }else{
            選んだ真偽値か=this.CanUndo(Text);
        }
        if(!選んだ真偽値か){return null;}
        List<Change>From;
        if(Forward){
            From=this.Redo;
        }else{
            From=this.Undo;
        }
        List<Change>To;
        if(Forward){
            To=this.Undo;
        }else{
            To=this.Redo;
        }
        var Change=From[^1];
        From.RemoveAt(From.Count-1);
        To.Add(Change);
        if(Forward){
            return Change.After;
        }else{
            return Change.Before;
        }
    }
    private static bool SameText(string Left,string Right)=>Left==Right||Left.ReplaceLineEndings("\n")==Right.ReplaceLineEndings("\n");
}
