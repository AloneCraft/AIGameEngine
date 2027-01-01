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
    private void OpenStudio(){
        var Studio=new StudioPage(this.Options!,this.InitialGame,this.InitialScene,AtHome:this.InitialGame==null&&StudioSettings.StartAtHome);
        this.StudioWindow=new Window{Content=Studio};
        Studio.AttachWindow(this.StudioWindow);
        this.StudioWindow.Activated+=(_,Args)=>{if(Args.WindowActivationState==WindowActivationState.Deactivated){Studio.ClearViewportInput();}};
        this.StudioWindow.AppWindow.Closing+=(_,Args)=>{
            Args.Cancel=!Studio.ConfirmClose();
            // 親の窓が消えると、外へ出した窓も OS が壊すので、先に自分で閉じる。
            if(!Args.Cancel){Studio.CloseOutside();}
        };
        this.StudioWindow.Closed+=(_,_)=>Studio.Stop();
        if(this.Controlled){
            this.StudioWindow.AppWindow.Show(false);
            Studio.StartControl();
        }else{
            this.StudioWindow.Activate();
        }
    }
}
