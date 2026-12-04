using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;

namespace AIGameEngine.Studio;

public sealed partial class App:Application{
    private readonly WorkspaceOptions? Options;
    private readonly string? InitialGame;
    private Window? StudioWindow;

    internal App(WorkspaceOptions? Options=null,string? InitialGame=null){
        this.Options=Options;
        this.InitialGame=InitialGame;
        this.InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        if(this.Options==null){
            var Page=new ViewportCheckPage();
            this.StudioWindow=new Window{Title="AIGameEngine Studio · WebGPU",Content=Page};
            this.StudioWindow.Activated+=(_,Args)=>{if(Args.WindowActivationState==WindowActivationState.Deactivated){Page.ClearInput();}};
            this.StudioWindow.Activate();
            return;
        }
        var Studio=new StudioPage(this.Options,this.InitialGame);
        this.StudioWindow=new Window{Title="AIGameEngine Studio",Content=Studio};
        this.StudioWindow.Activated+=(_,Args)=>{if(Args.WindowActivationState==WindowActivationState.Deactivated){Studio.ClearViewportInput();}};
        this.StudioWindow.AppWindow.Closing+=(_,Args)=>Args.Cancel=!Studio.TrySaveOnClose();
        this.StudioWindow.Closed+=(_,_)=>Studio.Stop();
        this.StudioWindow.Activate();
    }
}
