using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>画面に出す字体と絵で、大きさを測る。毎フレーム同じ字を測るので、結果を覚える。</summary>
internal sealed class UiScreenMeasure(ScreenUi Ui):IUiMeasure {
    /// <summary>覚える数の上限。値が変わり続ける字で増え続けないように、超えたら最初から覚え直す。</summary>
    private const int MostKept=4096;
    private readonly Dictionary<(string Font,string Text,float Size),Vector2>Kept=[];
    public Vector2 Text(string Font,string Text,float Size){
        if(this.Kept.TryGetValue((Font,Text,Size),out var Found)){ return Found; }
        if(this.Kept.Count>=MostKept){ this.Kept.Clear(); }
        return this.Kept[(Font,Text,Size)]=Ui.MeasureText(Font,Text,Size);
    }
    public Vector2 Image(string Path)=>Ui.MeasureImage(Path);
}
/// <summary>カーソルか指の場所を、画面の部品と同じ座標にして渡す。</summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenBegin))]
[RunsBefore(typeof(UiScreenSolve))]
internal struct UiScreenPointer:IWorldSystem {
    public void Update(UiScreens Screens,EngineHost Host,ref State State){
        if(Host.Screen is not{ }Surface){ return; }
        if(Host.IsFingerLifted){
            // OS が途中で取り消した指は、離しても決めない。どの部品からも遠い場所で離したことにする。
            if(!Host.Cursor.Inside){ Screens.Pointer=new(-1e6f); }
            return;
        }
        if(!Host.Cursor.Inside){ return; }
        var (Scale,Origin)=Host.Ui.LastPlacement;
        Screens.Pointer=(new Vector2(Host.Cursor.X*Surface.SurfaceWidth,Host.Cursor.Y*Surface.SurfaceHeight)-Origin)/Scale;
        Screens.Reach=Host.FingerReach/Scale;
    }
}
/// <summary>描く時に開いている画面を集め直す。ゲームの処理の間に開閉した分も、同じフレームに映る。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct UiScreenGather:ISystem {
    public void Update(Entity Entity,in UiScreen Screen,UiScreens Screens){
        if(Screen.Open){ Screens.Add(Entity,in Screen); }
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(UiScreenGather))]
[RunsAfter(typeof(PixelScreenApply))]
[RunsBefore(typeof(ScreenTextCollect))]
internal struct UiScreenDraw:IWorldSystem {
    public void Update(UiScreens Screens,EngineHost Host,Audio Audio,ref State State){
        var Opened=Screens.TakePictures();
        if(Host.Screen is not{ }Surface||Surface.SurfaceWidth<=0||Surface.SurfaceHeight<=0){ return; }
        var Ui=Host.Ui;
        var (Scale,Origin)=ScreenUi.Placement(Surface.SurfaceWidth,Surface.SurfaceHeight,Ui.ReferenceShortestSide,Ui.Canvas);
        var Size=new Vector2(Surface.SurfaceWidth,Surface.SurfaceHeight)/Scale;
        if(Ui.Canvas is{ }Dots){ Size=new(Dots.Width,Dots.Height); }
        var Measure=Screens.Measure??=new UiScreenMeasure(Ui);
        var Sources=new List<UiMeshSource>();
        var Layers=new List<(int Layer,UiBackdrop?Backdrop)>();
        var IsHeld=false;
        foreach(var (Entity,Screen,View) in Opened){
            if(View.Picture(in Screen,Size,Measure) is not var (Menu,At,Layout)){ continue; }
            View.IsPainted=true;
            var (Hovered,Pressed)=Screens.TouchedIn(Entity);
            var Draws=new List<UiDraw>();
            UiMenuPainter.Paint(Menu,At,Layout,Hovered,Pressed,Measure,Draws,Screens.ClockOf(Entity),View.Motion);
            foreach(var Sound in View.Motion.Sounds){ Audio.PlayLocal(new(Sound)); }
            View.Motion.Sounds.Clear();
            Sources.Add(new(Menu.Document.Root.Name,Draws));
            Layers.Add((View.Layer,UiMenuPainter.BackdropOf(Menu,View.Motion)));
            IsHeld|=Menu.IsPausing&&!View.Motion.IsClosing;
        }
        // 固定ティックを止めても、髪や粒子は描くフレームの秒で進み続ける。止まって見えるように、3D の絵を 1 枚取っておいて敷く。
        Surface.HoldsScene=IsHeld;
        Host.IsHeldByScreen=IsHeld;
        if(Sources.Count==0){ return; }
        var Parts=Ui.Mesh.Build(Sources,Scale,Origin,Ui.Canvas is not null);
        for(var Index=0;Index<Parts.Length;Index++){
            var (Layer,Backdrop)=Layers[Index];
            if(Backdrop is { }Stain){ Ui.Add(in Stain,Layer); }
            Ui.Add(Parts[Index],Layer);
        }
        Ui.Mesh.Flush(Surface.UpdateTextureRegion);
    }
}
