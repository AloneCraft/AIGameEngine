using System.Numerics;
using CSharpGameEngine.Entities;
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
/// <summary>カーソルの場所を、画面の部品と同じ座標にして渡す。</summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenBegin))]
[RunsBefore(typeof(UiScreenSolve))]
internal struct UiScreenPointer:IWorldSystem {
    public void Update(UiScreens Screens,EngineHost Host,ref State State){
        if(Host.Renderer is not{ }Renderer||!Host.Cursor.Inside){ return; }
        var (Scale,Origin)=Host.Ui.LastPlacement;
        Screens.Pointer=(new Vector2(Host.Cursor.X*Renderer.SurfaceWidth,Host.Cursor.Y*Renderer.SurfaceHeight)-Origin)/Scale;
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
    public void Update(UiScreens Screens,EngineHost Host,ref State State){
        var Opened=Screens.Take();
        if(Host.Renderer is not{ }Renderer||Renderer.SurfaceWidth<=0||Renderer.SurfaceHeight<=0){ return; }
        var Ui=Host.Ui;
        var (Scale,_)=ScreenUi.Placement(Renderer.SurfaceWidth,Renderer.SurfaceHeight,Ui.ReferenceShortestSide,Ui.Canvas);
        var Size=new Vector2(Renderer.SurfaceWidth,Renderer.SurfaceHeight)/Scale;
        if(Ui.Canvas is{ }Dots){ Size=new(Dots.Width,Dots.Height); }
        var Measure=Screens.Measure??=new UiScreenMeasure(Ui);
        var Draws=new List<UiDraw>();
        foreach(var (Entity,Screen,View) in Opened){
            if(View.Refresh() is not{ }Menu){ continue; }
            var At=Menu.Settle(UiScreens.StateOf(in Screen),Screen.SelectedIndex);
            var (Hovered,Pressed)=Screens.TouchedIn(Entity);
            Draws.Clear();
            UiMenuPainter.Paint(Menu,At,View.Arrange(Menu,At,Size,Measure),Hovered,Pressed,Measure,Draws);
            foreach(var Draw in Draws){ Show(Ui,in Draw,Screen.Layer); }
        }
    }
    private static void Show(ScreenUi Ui,in UiDraw Draw,int Layer){
        var Color=Draw.Color;
        if(Draw.Kind==UiDrawKind.Text){
            Ui.Add(new ScreenText { Text=Draw.Text,Font=Draw.Source,Size=Draw.FontSize,OffsetX=Draw.Place.X,OffsetY=Draw.Place.Y,ColorR=Color.X,ColorG=Color.Y,ColorB=Color.Z,ColorA=Color.W,Layer=Layer });
            return;
        }
        Ui.Add(new ScreenImage {
            Image=Draw.Source,Width=Draw.Size.X,Height=Draw.Size.Y,OffsetX=Draw.Place.X,OffsetY=Draw.Place.Y,ColorR=Color.X,ColorG=Color.Y,ColorB=Color.Z,ColorA=Color.W,Layer=Layer,
            SourceX=Draw.Cut.X,SourceY=Draw.Cut.Y,SourceWidth=Draw.Cut.Z,SourceHeight=Draw.Cut.W,
        });
    }
}
