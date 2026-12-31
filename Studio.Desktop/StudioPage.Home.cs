namespace AIGameEngine.Studio;

/// <summary>ホームのタブと、ゲームを開く・作る処理をつなぐ。</summary>
public sealed partial class StudioPage{
    private void InitializeHome(){
        this.Home.OpenWanted=Name=>this.Command(this.Home,()=>this.ChooseGame(Name));
        this.Home.CreateWanted=(Name,Template)=>this.Command(this.Home,()=>{
            this.SavePending();
            this.ChooseGame(this.Workspace.Create(Name,Template).Name);
        });
        this.Home.ArchiveWanted=this.ImportGameArchive;
        this.Home.KeysWanted=()=>this.OpenHelp(this.HomeTab,new RoutedEventArgs());
        this.Home.DocumentWanted=Relative=>this.Command(this.Home,()=>OpenDocument(FileReveal.ResolveTargetPath(this.Workspace.EngineRoot,Relative)));
        this.Home.Failed=this.ShowError;
        this.Home.ShowGames(this.Workspace,this.Game);
    }
    /// <summary>ゲームを開いて、レベルの画面に移る。保存していない変更があれば、先にどうするかを選ばせる。</summary>
    internal void ChooseGame(string Name){
        if(Name==this.Game){this.ShowHome(false);}
        else if(this.AskBeforeSwitch(Name)||!this.SwitchGame(Name)){return;}
        // 開いた後は、レベルの物をすぐ選べるようにする。
        this.DispatcherQueue.TryEnqueue(()=>{
            if(!this.AtHome&&!this.SheetOpen){this.FocusNodes();}
        });
    }
    private string? FirstGame(){
        var Names=this.Workspace.Games();
        if(StudioSettings.LastGame is {Length:>0} Last&&this.CanOpenGame(Last)){return Last;}
        return Names.FirstOrDefault(this.CanOpenGame);
    }
    private bool CanOpenGame(string Name){
        try{
            this.Workspace.Inspect(Name);
            return true;
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException){return false;}
    }
}
