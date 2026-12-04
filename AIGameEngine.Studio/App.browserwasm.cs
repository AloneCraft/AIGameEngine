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
        Workspace.PreviewSelectionChanged+=Page.SelectWorkspaceNode;
        Page.WorkspaceNodePicked+=Workspace.SurfacePicked;
        Page.WorkspaceTransformChanged+=Workspace.ApplyViewportTransform;
        Page.AttachWorkspace(Workspace,Workspace.AttachViewport,Workspace.ShowViewport,Workspace.SetViewportStatus);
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
        SetCanvasTouchAction();
        Page.Loaded+=(_,_)=>SetCanvasTouchAction();
        var ViewportActive=false;
        var Looking=false;
        int? DragPointer=null;
        int? TouchPointer=null;
        var TouchStartX=0d;
        var TouchStartY=0d;
        var TouchLastX=0d;
        var TouchLastY=0d;
        var TouchMoved=false;
        ListenToDocument("pointerdown",Pointer=>{
            using(Pointer){
                var X=Pointer.GetPropertyAsDouble("clientX");
                var Y=Pointer.GetPropertyAsDouble("clientY");
                var Button=Pointer.GetPropertyAsInt32("button");
                var IsTouch=Pointer.GetPropertyAsString("pointerType")=="touch";
                ViewportActive=Page.ContainsViewportPoint(X,Y);
                Looking=ViewportActive&&Button==2;
                if(IsTouch&&ViewportActive&&Page.ViewportOpen){
                    var PointerId=Pointer.GetPropertyAsInt32("pointerId");
                    if(Page.BeginWorkspacePointer(X,Y,SelectOnMiss:false)){DragPointer=PointerId;}
                    else{
                        TouchPointer=PointerId;
                        TouchStartX=TouchLastX=X;
                        TouchStartY=TouchLastY=Y;
                        TouchMoved=false;
                    }
                    PreventDefault(Pointer);
                    return;
                }
                if(ViewportActive&&Button==0&&Pointer.GetPropertyAsBoolean("isPrimary")&&Page.BeginWorkspacePointer(X,Y)){
                    DragPointer=Pointer.GetPropertyAsInt32("pointerId");
                }
                if(!ViewportActive){DragPointer=null;TouchPointer=null;Page.ClearInput();}
            }
        },true);
        ListenToDocument("pointermove",Pointer=>{
            using(Pointer){
                if(TouchPointer==Pointer.GetPropertyAsInt32("pointerId")){
                    var X=Pointer.GetPropertyAsDouble("clientX");
                    var Y=Pointer.GetPropertyAsDouble("clientY");
                    if(!TouchMoved){
                        var FromStartX=X-TouchStartX;
                        var FromStartY=Y-TouchStartY;
                        if(FromStartX*FromStartX+FromStartY*FromStartY<36){TouchLastX=X;TouchLastY=Y;return;}
                        TouchMoved=true;
                    }
                    Page.TurnViewport((float)(TouchLastX-X),(float)(Y-TouchLastY));
                    TouchLastX=X;
                    TouchLastY=Y;
                    PreventDefault(Pointer);
                    return;
                }
                if(DragPointer==Pointer.GetPropertyAsInt32("pointerId")){
                    Page.MoveWorkspacePointer(Pointer.GetPropertyAsDouble("clientX"),Pointer.GetPropertyAsDouble("clientY"),
                        Pointer.GetPropertyAsBoolean("shiftKey"));
                    return;
                }
                if(!Looking||!Page.ViewportOpen){
                    if(Page.ViewportOpen){Page.HoverWorkspacePointer(Pointer.GetPropertyAsDouble("clientX"),Pointer.GetPropertyAsDouble("clientY"));}
                    return;
                }
                Page.TurnViewport((float)Pointer.GetPropertyAsDouble("movementX"),(float)Pointer.GetPropertyAsDouble("movementY"));
            }
        },true);
        ListenToDocument("pointerup",Pointer=>{
            using(Pointer){
                Looking=false;
                if(TouchPointer==Pointer.GetPropertyAsInt32("pointerId")){
                    if(!TouchMoved){Page.PickWorkspaceNode(Pointer.GetPropertyAsDouble("clientX"),Pointer.GetPropertyAsDouble("clientY"));}
                    TouchPointer=null;
                    return;
                }
                if(DragPointer==Pointer.GetPropertyAsInt32("pointerId")){
                    DragPointer=null;
                    Page.EndWorkspacePointer(Pointer.GetPropertyAsDouble("clientX"),Pointer.GetPropertyAsDouble("clientY"),Pointer.GetPropertyAsBoolean("shiftKey"));
                }
            }
        },true);
        ListenToDocument("pointercancel",Pointer=>{using(Pointer){Looking=false;DragPointer=null;TouchPointer=null;TouchMoved=false;Page.CancelWorkspaceDrag();}},true);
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
                if(Pressed&&Code is "Tab" or "Escape"){ViewportActive=false;Looking=false;DragPointer=null;TouchPointer=null;Page.ClearInput();return;}
                if(Pressed&&!Looking){
                    var Transform=Code switch{
                        "KeyW"=>Windows.System.VirtualKey.W,"KeyE"=>Windows.System.VirtualKey.E,"KeyR"=>Windows.System.VirtualKey.R,
                        _=>Windows.System.VirtualKey.None,
                    };
                    if(Transform!=Windows.System.VirtualKey.None&&Page.ApplyWorkspaceTransformShortcut(Transform)){PreventDefault(Event);return;}
                }
                var Movement=Code switch{
                    "KeyW"=>FlightKeys.Forward,"KeyS"=>FlightKeys.Back,"KeyA"=>FlightKeys.Left,"KeyD"=>FlightKeys.Right,
                    "KeyQ"=>FlightKeys.Down,"KeyE"=>FlightKeys.Up,"ShiftLeft" or "ShiftRight"=>FlightKeys.Fast,_=>FlightKeys.None,
                };
                Page.SetFlightKey(Movement,Pressed);
            }
        }
        ListenToDocument("keydown",Event=>Key(Event,true),true);
        ListenToDocument("keyup",Event=>Key(Event,false),true);
        ListenToWindow("blur",Event=>{using(Event){ViewportActive=false;Looking=false;DragPointer=null;TouchPointer=null;Page.ClearInput();}},false);
    }

    [JSImport("globalThis.document.addEventListener")]
    private static partial void ListenToDocument(string Name,[JSMarshalAs<JSType.Function<JSType.Object>>] Action<JSObject> Callback,bool Capture);

    [JSImport("globalThis.addEventListener")]
    private static partial void ListenToWindow(string Name,[JSMarshalAs<JSType.Function<JSType.Object>>] Action<JSObject> Callback,bool Capture);

    [JSImport("globalThis.Event.prototype.preventDefault.call")]
    private static partial void PreventDefault(JSObject Event);

    [JSImport("globalThis.document.querySelector")]
    private static partial JSObject? QuerySelector(string Selector);

    [SupportedOSPlatform("browser")]
    private static void SetCanvasTouchAction(){
        using var Canvas=QuerySelector("canvas");
        using var Style=Canvas?.GetPropertyAsJSObject("style");
        Style?.SetProperty("touchAction","none");
    }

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
