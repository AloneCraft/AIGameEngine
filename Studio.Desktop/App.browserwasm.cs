using Microsoft.UI.Xaml;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace AIGameEngine.Studio;

public sealed partial class App:Application{
    private Window? StudioWindow;

    internal App()=>this.InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        var Page=new ViewportCheckPage();
        var Workspace=new BrowserFilesPane();
        Workspace.PreviewReady+=Page.ShowWorkspaceScene;
        Page.WorkspaceNodePicked+=Workspace.SelectFromViewport;
        Page.WorkspaceTransformChanged+=Workspace.ApplyViewportTransform;
        Page.AttachWorkspace(Workspace);
        Page.AttachPlay(Workspace);
        Page.Loaded+=(_,_)=>DismissLoader();
        this.StudioWindow=new Window{Content=Page};
        this.StudioWindow.Activated+=(_,Args)=>{if(Args.WindowActivationState==WindowActivationState.Deactivated){Page.ClearInput();}};
        this.StudioWindow.Activate();
        if(OperatingSystem.IsBrowser()){BindFlightKeys(Page);}
    }

    [SupportedOSPlatform("browser")]
    private static void BindFlightKeys(ViewportCheckPage Page){
        // The WebAssembly canvas receives browser keyboard events at document level.
        // Keep ownership with the last pointer target and clear it on browser focus loss.
        var ViewportActive=false;
        var Looking=false;
        (double X,double Y)? PanFrom=null;
        int? DragPointer=null;
        ListenToDocument("pointerdown",Pointer=>{
            using(Pointer){
                var X=Pointer.GetPropertyAsDouble("clientX");
                var Y=Pointer.GetPropertyAsDouble("clientY");
                var Button=Pointer.GetPropertyAsInt32("button");
                ViewportActive=Page.ContainsViewportPoint(X,Y);
                Looking=ViewportActive&&Button==2;
                PanFrom=null;
                if(ViewportActive&&Button==1){
                    PanFrom=(X,Y);
                    Page.BeginPan(X,Y);
                }
                if(ViewportActive&&Button==0&&Pointer.GetPropertyAsBoolean("isPrimary")&&Page.BeginWorkspacePointer(X,Y)){
                    DragPointer=Pointer.GetPropertyAsInt32("pointerId");
                }
                if(!ViewportActive){DragPointer=null;Page.ClearInput();}
            }
        },true);
        // 中ボタンは視点の平行移動に使う。ブラウザーの自動スクロールは、mousedown の既定の動作を止めると始まらない。
        ListenToDocument("mousedown",Pointer=>{
            using(Pointer){
                if(Pointer.GetPropertyAsInt32("button")==1&&Page.ContainsViewportPoint(Pointer.GetPropertyAsDouble("clientX"),Pointer.GetPropertyAsDouble("clientY"))){PreventDefault(Pointer);}
            }
        },true);
        ListenToDocument("pointermove",Pointer=>{
            using(Pointer){
                if(!Page.ViewportOpen){return;}
                if(PanFrom is { } From){
                    var X=Pointer.GetPropertyAsDouble("clientX");
                    var Y=Pointer.GetPropertyAsDouble("clientY");
                    Page.PanViewport((float)(X-From.X),(float)(Y-From.Y));
                    PanFrom=(X,Y);
                    return;
                }
                if(!Looking){
                    Page.MoveWorkspacePointer(Pointer.GetPropertyAsDouble("clientX"),Pointer.GetPropertyAsDouble("clientY"));
                    return;
                }
                Page.TurnViewport((float)Pointer.GetPropertyAsDouble("movementX"),(float)Pointer.GetPropertyAsDouble("movementY"));
            }
        },true);
        ListenToDocument("pointerup",Pointer=>{
            using(Pointer){
                Looking=false;
                PanFrom=null;
                if(DragPointer==Pointer.GetPropertyAsInt32("pointerId")){
                    DragPointer=null;
                    Page.EndWorkspacePointer(Pointer.GetPropertyAsDouble("clientX"),Pointer.GetPropertyAsDouble("clientY"));
                }
            }
        },true);
        ListenToDocument("pointercancel",Pointer=>{using(Pointer){Looking=false;PanFrom=null;DragPointer=null;Page.CancelWorkspaceDrag();}},true);
        ListenToDocument("contextmenu",Pointer=>{
            using(Pointer){
                if(Page.ContainsViewportPoint(Pointer.GetPropertyAsDouble("clientX"),Pointer.GetPropertyAsDouble("clientY"))){PreventDefault(Pointer);}
            }
        },true);
        void Key(JSObject Event,bool Pressed){
            using(Event){
                if(!ViewportActive||!Page.ViewportOpen){return;}
                if(Pressed&&(Event.GetPropertyAsBoolean("ctrlKey")||Event.GetPropertyAsBoolean("altKey")||Event.GetPropertyAsBoolean("metaKey"))){return;}
                var Code=Event.GetPropertyAsString("code");
                if(Pressed&&Code is "Tab" or "Escape"){ViewportActive=false;Looking=false;PanFrom=null;DragPointer=null;Page.ClearInput();return;}
                var Movement=Code switch{
                    "KeyW"=>FlightKeys.Forward,"KeyS"=>FlightKeys.Back,"KeyA"=>FlightKeys.Left,"KeyD"=>FlightKeys.Right,
                    "KeyQ"=>FlightKeys.Down,"KeyE"=>FlightKeys.Up,"ShiftLeft" or "ShiftRight"=>FlightKeys.Fast,_=>FlightKeys.None,
                };
                Page.SetFlightKey(Movement,Pressed);
            }
        }
        ListenToDocument("keydown",Event=>Key(Event,true),true);
        ListenToDocument("keyup",Event=>Key(Event,false),true);
        ListenToWindow("blur",Event=>{using(Event){ViewportActive=false;Looking=false;PanFrom=null;DragPointer=null;Page.ClearInput();}},false);
    }

    [JSImport("globalThis.document.addEventListener")]
    private static partial void ListenToDocument(string Name,[JSMarshalAs<JSType.Function<JSType.Object>>] Action<JSObject> Callback,bool Capture);

    [JSImport("globalThis.addEventListener")]
    private static partial void ListenToWindow(string Name,[JSMarshalAs<JSType.Function<JSType.Object>>] Action<JSObject> Callback,bool Capture);

    [JSImport("globalThis.Event.prototype.preventDefault.call")]
    private static partial void PreventDefault(JSObject Event);

    private static void DismissLoader(){
        if(!OperatingSystem.IsBrowser()){return;}
        // Uno's browser host can retain the bootstrapper's loader with uno-keep-loader.
        using var Loader=GetElementById("loading");
        if(Loader?.GetPropertyAsString("className")?.Contains("uno-loader",StringComparison.Ordinal)!=true){return;}
        using var Style=Loader.GetPropertyAsJSObject("style");
        Style?.SetProperty("display","none");
    }

    [JSImport("globalThis.document.getElementById")]
    private static partial JSObject? GetElementById(string Id);
}
