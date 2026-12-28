namespace AIGameEngine.Studio;

/// <summary>画面の見た目を直すタブ。中身は <see cref="UiLookPane"/> が持つ。</summary>
public sealed partial class StudioPage{
    private readonly UiLookPane LookPane=new();

    private void InitializeLook()=>this.LookDock.Children.Add(this.LookPane);
    private void ShowLook(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game is not { } Name){throw new InvalidOperationException("ゲームを開いてください。");}
        this.DccShell.SwitchTab(AIGameEngine.Authoring.Dcc.DccMainTab.GraphCode);
        this.SetCenter(Center.Look);
        this.LookPane.Open(this.Workspace.EngineRoot,this.Workspace.GameDirectory(Name));
    });
    private bool GameHasScreens(){
        if(this.Game is not { } Name){return false;}
        var Assets=Path.Combine(this.Workspace.GameDirectory(Name),"Assets");
        return Directory.Exists(Assets)&&Directory.EnumerateFiles(Assets,"*.cgeui",SearchOption.AllDirectories).Any();
    }
}
