using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;

namespace AIGameEngine.Studio;

public sealed partial class App:Application{
    private readonly WorkspaceOptions? Options;
    private Window? StudioWindow;

    private readonly bool Controlled;
    private readonly string? InitialGame;
    private readonly string? InitialScene;
    internal App(WorkspaceOptions? Options=null,bool Controlled=false,string? InitialGame=null,string? InitialScene=null){
        this.InitialGame=InitialGame;
        this.InitialScene=InitialScene;
        this.Controlled=Controlled;
        this.Options=Options;
        this.InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        if(this.Options==null){
            var Page=new ViewportCheckPage();
            this.StudioWindow=new Window{Content=Page};
            this.StudioWindow.Activated+=(_,Args)=>{if(Args.WindowActivationState==WindowActivationState.Deactivated){Page.ClearInput();}};
            this.StudioWindow.Activate();
            // Uno は窓を作るときに題名を自分の名前へ替えるので、作った後で決める。
            this.StudioWindow.Title="AIGameEngine Studio · WebGPU";
            return;
        }
        //コマンドから動かすときは、利用者が使っている窓からキー入力を奪わずに表示する。
        if(this.Controlled){QuietWindow.Run(this.OpenStudio);}else{this.OpenStudio();}
    }
    private StudioPage? Studio;
    private void OpenStudio(){
        AIGameEngine.Contracts.UiText.Current=StudioSettings.Language;
        AIGameEngine.Contracts.UiText.ApiNames=StudioSettings.ApiNames;
        this.StudioWindow=new Window();
        this.ShowStudio(this.InitialGame,this.InitialScene,this.InitialGame==null&&StudioSettings.StartAtHome);
        this.StudioWindow.Activated+=(_,Args)=>{if(Args.WindowActivationState==WindowActivationState.Deactivated){this.Studio!.ClearViewportInput();}};
        this.StudioWindow.AppWindow.Closing+=(_,Args)=>{
            Args.Cancel=!this.Studio!.ConfirmClose();
            // 親の窓が消えると、外へ出した窓も OS が壊すので、先に自分で閉じる。
            if(!Args.Cancel){this.Studio.CloseOutside();}
        };
        this.StudioWindow.Closed+=(_,_)=>this.Studio!.Stop();
        if(this.Controlled){
            this.StudioWindow.AppWindow.Show(false);
            this.Studio!.StartControl();
        }else{
            this.StudioWindow.Activate();
        }
    }
    private void ShowStudio(string? Game,string? Scene,bool AtHome){
        var Page=new StudioPage(this.Options!,Game,Scene,AtHome);
        this.Studio=Page;
        this.StudioWindow!.Content=Page;
        Page.AttachWindow(this.StudioWindow);
        Page.LanguageChanged+=this.RebuildStudio;
    }
    /// <summary>表示言語を替えたら、同じゲームと場面を開いて画面を作り直す。</summary>
    private void RebuildStudio(){
        var Old=this.Studio!;
        var (Game,Scene)=Old.Opened;
        Old.LanguageChanged-=this.RebuildStudio;
        Old.CloseOutside();
        Old.DetachWindow();
        Old.Stop();
        this.ShowStudio(Game,Scene,Game==null);
        //操作コマンドの受け口は、古い画面と一緒に閉じている。
        if(this.Controlled){this.Studio!.StartControl();}
    }
}
