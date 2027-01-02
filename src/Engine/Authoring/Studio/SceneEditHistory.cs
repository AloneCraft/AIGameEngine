using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Studio;

/// <summary>シーン編集の 1 操作ぶんの履歴項目。</summary>
internal sealed record SceneEditEntry(
    string Icon,
    string Title,
    string Detail,
    string Text,
    string? SelectedNodeId,
    DateTimeOffset At);

/// <summary>
/// 1 つのシーンファイルに対する変更履歴（元に戻す・やり直す・任意時点へのジャンプ）。
/// 0 番目には読み込み時（最初の変更前）の状態が入る。
/// </summary>
internal sealed class SceneEditHistory{
    internal const int MaxEntries=100;
    private readonly List<SceneEditEntry> Items=[];

    internal IReadOnlyList<SceneEditEntry> Entries=>this.Items;
    internal int Cursor{get;private set;}=-1;
    internal bool CanUndo=>this.Cursor>0;
    internal bool CanRedo=>this.Cursor>=0&&this.Cursor<this.Items.Count-1;
    internal SceneEditEntry? Current=>this.Cursor>=0&&this.Cursor<this.Items.Count?this.Items[this.Cursor]:null;

    internal void Reset(string InitialText,string? SelectedNodeId=null){
        this.Items.Clear();
        this.Items.Add(new("file",T("初期状態","Initial state","Estado inicial","初始状态","초기 상태"),T("シーンを開いた時点","When the scene was opened","Al abrir la escena","打开场景时","씬을 연 시점"),InitialText,SelectedNodeId,DateTimeOffset.Now));
        this.Cursor=0;
    }

    internal bool Record(string Icon,string Title,string Detail,string BeforeText,string AfterText,string? SelectedNodeId,string? BeforeNodeId=null){
        if(BeforeText==AfterText){return false;}
        if(this.Items.Count==0){
            this.Items.Add(new("file",T("初期状態","Initial state","Estado inicial","初始状态","초기 상태"),T("シーンを開いた時点","When the scene was opened","Al abrir la escena","打开场景时","씬을 연 시점"),BeforeText,BeforeNodeId,DateTimeOffset.Now));
            this.Cursor=0;
        }else if(this.Cursor<this.Items.Count-1){
            this.Items.RemoveRange(this.Cursor+1,this.Items.Count-this.Cursor-1);
        }
        this.Items.Add(new(Icon,Title,Detail,AfterText,SelectedNodeId,DateTimeOffset.Now));
        if(this.Items.Count>MaxEntries){
            var Drop=this.Items.Count-MaxEntries;
            this.Items.RemoveRange(0,Drop);
            this.Cursor=Math.Max(0,this.Items.Count-1);
        }else{
            this.Cursor=this.Items.Count-1;
        }
        return true;
    }

    internal SceneEditEntry? Undo(){
        if(!this.CanUndo){return null;}
        this.Cursor--;
        return this.Items[this.Cursor];
    }

    internal SceneEditEntry? Redo(){
        if(!this.CanRedo){return null;}
        this.Cursor++;
        return this.Items[this.Cursor];
    }

    internal SceneEditEntry? JumpTo(int Index){
        if(Index<0||Index>=this.Items.Count||Index==this.Cursor){return null;}
        this.Cursor=Index;
        return this.Items[this.Cursor];
    }

    internal (SceneEditEntry[] Entries,int Cursor) Capture()=>([..this.Items],this.Cursor);

    internal void Restore((SceneEditEntry[] Entries,int Cursor) Snapshot){
        this.Items.Clear();
        this.Items.AddRange(Snapshot.Entries);
        this.Cursor=Math.Clamp(Snapshot.Cursor,-1,this.Items.Count-1);
    }
}
