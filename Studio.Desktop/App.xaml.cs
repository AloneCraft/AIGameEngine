using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;

namespace AIGameEngine.Studio;

public sealed partial class App:Application{
    private readonly WorkspaceOptions? Options;
    private Window? StudioWindow;

    private readonly bool Controlled;
    internal App(WorkspaceOptions? Options=null,bool Controlled=false){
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
        var Studio=new StudioPage(this.Options);
        this.StudioWindow=new Window{Content=Studio};
        Studio.AttachWindow(this.StudioWindow);
        this.StudioWindow.Activated+=(_,Args)=>{if(Args.WindowActivationState==WindowActivationState.Deactivated){Studio.ClearViewportInput();}};
        this.StudioWindow.AppWindow.Closing+=(_,Args)=>Args.Cancel=!Studio.TrySaveOnClose();
        this.StudioWindow.Closed+=(_,_)=>Studio.Stop();
        if(this.Controlled){
            //コマンドから動かすときは、利用者が使っている窓からキー入力を奪わずに表示する。
            this.StudioWindow.AppWindow.Show(false);
            Studio.StartControl(this.StudioWindow);
        }else{
            this.StudioWindow.Activate();
        }
    }
}
