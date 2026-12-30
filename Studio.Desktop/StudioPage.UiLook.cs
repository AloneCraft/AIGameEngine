namespace AIGameEngine.Studio;

/// <summary>画面の見た目を直すタブ。中身は <see cref="UiLookPane"/> が持つ。</summary>
public sealed partial class StudioPage{
    private readonly UiLookPane LookPane=new();

    /// <summary>閉じる前、切り替える前に尋ねる物 1 つ。<c>Save</c> は、できなければ理由を返す。</summary>
    private sealed record UnsavedWork(string Kind,string What,Func<string?> Save,Action Discard);
    private UnsavedWork? PendingWork(){
        if(this.MapEditor is {HasUnsaved:true} Map&&!this.Dropped.Exists(static Item=>Item.Kind=="地図")){
            return new("地図","地図 "+Map.OpenPath,()=>{
                if(Map.Save()){return null;}
                return Map.Report;
            },Map.Close);
        }
        if(this.LookPane.HasUnsaved&&!this.Dropped.Exists(static Item=>Item.Kind=="見た目")){
            return new("見た目","画面の見た目 "+this.LookPane.UnsavedNames,this.LookPane.SaveAll,this.LookPane.DiscardUnsaved);
        }
        return null;
    }
    private void InitializeLook()=>this.LookDock.Children.Add(this.LookPane);
    private void ShowLook(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game is not {} Name){throw new InvalidOperationException("ゲームを開いてください。");}
        this.DccShell.SwitchTab(AIGameEngine.Authoring.Dcc.DccMainTab.GraphCode);
        this.SetCenter(Center.Look);
        this.LookPane.Open(this.Workspace.EngineRoot,this.Workspace.GameDirectory(Name));
    });
    private readonly Dictionary<string,bool> CachedGameHasScreens=new(StringComparer.Ordinal);
    private void InvalidateGameScreens()=>this.CachedGameHasScreens.Clear();
    private bool GameHasScreens(){
        if(this.Game is not {} Name){return false;}
        if(this.CachedGameHasScreens.TryGetValue(Name,out var Has)){return Has;}
        var Assets=Path.Combine(this.Workspace.GameDirectory(Name),"Assets");
        Has=Directory.Exists(Assets)&&Directory.EnumerateFiles(Assets,"*.cgeui",SearchOption.AllDirectories).Any();
        this.CachedGameHasScreens[Name]=Has;
        return Has;
    }
}
