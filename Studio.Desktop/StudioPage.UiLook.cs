using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>画面の見た目を直すタブ。中身は <see cref="UiLookPane"/> が持つ。</summary>
public sealed partial class StudioPage{
    private readonly UiLookPane LookPane=new();

    /// <summary>閉じる前、切り替える前に尋ねる物 1 つ。<c>Save</c> は、できなければ理由を返す。</summary>
    private sealed record UnsavedWork(string Kind,string What,Func<string?> Save,Action Discard);
    private UnsavedWork? PendingWork(){
        if(this.MapEditor is {HasUnsaved:true} Map&&!this.Dropped.Exists(static Item=>Item.Kind==T("地図","Map","Mapa","地图","지도"))){
            return new(T("地図","Map","Mapa","地图","지도"),T("地図 ","Map ","Mapa ","地图 ","지도 ")+Map.OpenPath,()=>{
                if(Map.Save()){return null;}
                return Map.Report;
            },Map.Close);
        }
        if(this.LookPane.HasUnsaved&&!this.Dropped.Exists(static Item=>Item.Kind==T("見た目","Look","Aspecto","外观","모양"))){
            return new(T("見た目","Look","Aspecto","外观","모양"),T("画面の見た目 ","Screen look ","Aspecto de pantalla ","界面外观 ","화면 모양 ")+this.LookPane.UnsavedNames,this.LookPane.SaveAll,this.LookPane.DiscardUnsaved);
        }
        return null;
    }
    private void InitializeLook()=>this.LookDock.Children.Add(this.LookPane);
    private void ShowLook(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game is not {} Name){throw new InvalidOperationException(T("ゲームを開いてください。","Open a game.","Abre un juego.","请打开游戏。","게임을 여세요."));}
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
