namespace AIGameEngine.Maps;
/// <summary>
/// 地図を編集する操作と、元に戻す・やり直す。1 回のドラッグは <see cref="Begin"/> から <see cref="End"/> までが 1 手になる。
/// 画面に依存しないので、エディタの操作は試験でそのまま呼べる。
/// </summary>
public sealed class TileMapEditing(TileMapDocument Map){
    public const int MaximumHistory=200;
    private readonly record struct State(char[][]Rows,char[][]Blocked,TileMapEvent[]Events);
    private readonly List<State>Done=[];
    private readonly List<State>Undone=[];
    private State?Stroke;
    private bool Touched;
    public TileMapDocument Map{get;}=Map??throw new ArgumentNullException(nameof(Map));
    public bool CanUndo=>this.Done.Count>0;
    public bool CanRedo=>this.Undone.Count>0;
    /// <summary>保存してから変わったか。保存したら <see cref="MarkSaved"/>。</summary>
    public bool Changed{get;private set;}
    public void MarkSaved()=>this.Changed=false;
    public void Begin(){
        this.End();
        this.Stroke=this.Capture();
        this.Touched=false;
    }
    public void End(){
        if(this.Stroke is{}Before&&this.Touched){this.Remember(Before);}
        this.Stroke=null;
    }
    public bool Paint(int X,int Y,char Symbol)=>this.Set(this.Map.Rows,X,Y,Symbol);
    /// <summary>消す。地図の外と同じタイルに戻し、通行の指定も外す。</summary>
    public bool Erase(int X,int Y){
        var First=this.Set(this.Map.Rows,X,Y,this.Map.Outside);
        var Second=this.Set(this.Map.Blocked,X,Y,TileMapDocument.Default);
        return First||Second;
    }
    /// <summary>通れる、通れない、タイル任せのいずれかを指定する。</summary>
    public bool Mark(int X,int Y,char Passage){
        if(Passage is not (TileMapDocument.Default or TileMapDocument.Closed or TileMapDocument.Open)){throw new ArgumentOutOfRangeException(nameof(Passage));}
        return this.Set(this.Map.Blocked,X,Y,Passage);
    }
    /// <summary>上下左右につながる同じタイルを塗りつぶす。</summary>
    public int Fill(int X,int Y,char Symbol){
        if(!this.Map.Contains(X,Y)||this.Map.Rows[Y][X]==Symbol){return 0;}
        var Single=this.Stroke is null;
        if(Single){this.Begin();}
        var From=this.Map.Rows[Y][X];
        var Count=0;
        var Waiting=new Stack<(int X,int Y)>();
        Waiting.Push((X,Y));
        while(Waiting.TryPop(out var Cell)){
            if(!this.Map.Contains(Cell.X,Cell.Y)||this.Map.Rows[Cell.Y][Cell.X]!=From){continue;}
            this.Map.Rows[Cell.Y][Cell.X]=Symbol;
            Count++;
            Waiting.Push((Cell.X+1,Cell.Y));
            Waiting.Push((Cell.X-1,Cell.Y));
            Waiting.Push((Cell.X,Cell.Y+1));
            Waiting.Push((Cell.X,Cell.Y-1));
        }
        this.Touch();
        if(Single){this.End();}
        return Count;
    }
    /// <summary>イベントを置く。同じ id があれば置き換える。同じマスに別のイベントがあれば false。</summary>
    public bool Place(TileMapEvent Event){
        ArgumentNullException.ThrowIfNull(Event);
        if(Event.Id.Length==0||!this.Map.Contains(Event.X,Event.Y)||this.Map.Events.Exists(Other=>Other.Id!=Event.Id&&Other.X==Event.X&&Other.Y==Event.Y)){return false;}
        var Before=this.Capture();
        var At=this.Map.Events.FindIndex(Other=>Other.Id==Event.Id);
        if(At<0){this.Map.Events.Add(Event);}else{this.Map.Events[At]=Event;}
        this.Commit(Before);
        return true;
    }
    /// <summary>
    /// <paramref name="OldId"/> の出来事を <paramref name="Event"/> に置き換える。元に戻すは 1 回分。
    /// 置けないとき（識別名が空、地図の外、別の出来事と重なる）は何も変えずに false。
    /// </summary>
    public bool Replace(string OldId,TileMapEvent Event){
        ArgumentNullException.ThrowIfNull(Event);
        var At=this.Map.Events.FindIndex(Other=>Other.Id==OldId);
        if(At<0||Event.Id.Length==0||!this.Map.Contains(Event.X,Event.Y)
            ||this.Map.Events.Exists(Other=>Other.Id!=OldId&&(Other.Id==Event.Id||Other.X==Event.X&&Other.Y==Event.Y))){return false;}
        var Before=this.Capture();
        this.Map.Events[At]=Event;
        this.Commit(Before);
        return true;
    }
    public bool Remove(string Id){
        var At=this.Map.Events.FindIndex(Other=>Other.Id==Id);
        if(At<0){return false;}
        var Before=this.Capture();
        this.Map.Events.RemoveAt(At);
        this.Commit(Before);
        return true;
    }
    public bool Undo()=>this.Step(this.Done,this.Undone);
    public bool Redo()=>this.Step(this.Undone,this.Done);
    private bool Step(List<State>From,List<State>To){
        this.End();
        if(From.Count==0){return false;}
        To.Add(this.Capture());
        var Back=From[^1];
        From.RemoveAt(From.Count-1);
        this.Map.Rows=Back.Rows;
        this.Map.Blocked=Back.Blocked;
        this.Map.Events.Clear();
        this.Map.Events.AddRange(Back.Events);
        this.Changed=true;
        return true;
    }
    private State Capture()=>new([.. this.Map.Rows.Select(static Row=>(char[])Row.Clone())],[.. this.Map.Blocked.Select(static Row=>(char[])Row.Clone())],[.. this.Map.Events]);
    private bool Set(char[][]Layer,int X,int Y,char Value){
        if(!this.Map.Contains(X,Y)||Layer[Y][X]==Value){return false;}
        var Before=this.Stroke is null?this.Capture():default(State?);
        Layer[Y][X]=Value;
        if(Before is{}Saved){this.Commit(Saved);}else{this.Touch();}
        return true;
    }
    private void Commit(State Before){
        this.End();
        this.Remember(Before);
        this.Changed=true;
    }
    private void Touch(){
        this.Touched=true;
        this.Changed=true;
        this.Undone.Clear();
    }
    private void Remember(State Before){
        this.Done.Add(Before);
        if(this.Done.Count>MaximumHistory){this.Done.RemoveAt(0);}
        this.Undone.Clear();
    }
}
/// <summary>マス単位の歩きの規則。ゲームの <c>GridMover</c> とエディタの試し歩きが、同じものを使う。</summary>
public static class GridWalk{
    public static (int X,int Y)Next(int X,int Y,GridDirection Facing)=>Facing switch{
        GridDirection.Up=>(X,Y-1),
        GridDirection.Left=>(X-1,Y),
        GridDirection.Right=>(X+1,Y),
        _=>(X,Y+1),
    };
    /// <summary>向きを変え、前が空いていれば進み先を返す。</summary>
    public static bool TryStep(TileMapDocument Map,TileSetDocument Tiles,int X,int Y,GridDirection Facing,out int ToX,out int ToY){
        ArgumentNullException.ThrowIfNull(Map);
        (ToX,ToY)=Next(X,Y,Facing);
        if(!Map.IsBlocked(ToX,ToY,Tiles)){return true;}
        (ToX,ToY)=(X,Y);
        return false;
    }
}
