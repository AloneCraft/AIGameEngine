using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Maps;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// ドット絵の 2D 画面の基本設定。<see cref="Width"/>×<see cref="Height"/> の画面を、整数倍に拡大して真ん中に置く。
/// この部品があると、<see cref="ScreenText"/> や <see cref="ScreenImage"/> の長さはこの画面の 1 ドットが単位になり、外側は塗りつぶす。
/// 画面の層へそのまま描くので、光やトーンマッピングは掛からない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,26)]
public struct PixelScreen() {
    public int Width=256;
    public int Height=240;
    public float BackgroundR=0f;
    public float BackgroundG=0f;
    public float BackgroundB=0f;
}
/// <summary>
/// <c>.cgemap</c> の地図を画面に描く。<see cref="ScrollX"/> と <see cref="ScrollY"/> は、画面の左上に来る地図の点（ドット）。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,27)]
public struct TileMapView() {
    /// <summary>ゲームの Assets からの地図の道。</summary>
    public string Map="";
    public float ScrollX=0f;
    public float ScrollY=0f;
    public int Layer=0;
    public bool Visible=true;
}
public struct TileMapViewRuntime:IRuntimeComponent<TileMapView> {
    /// <summary>描いて、歩きの判定に使う地図。null なら <see cref="TileMapView.Map"/> を読む。ゲームが書き換えた写しを入れてもよい。</summary>
    public TileMapDocument?Document;
    /// <summary>イベントの id ごとに、重ねるタイルを差し替える。<c>'\0'</c> は何も重ねず、通れるようにもする。</summary>
    public IReadOnlyDictionary<string,char>?Replaced;
}
/// <summary>
/// 地図のマスを 1 つずつ歩く。ゲームは <see cref="Want"/> と <see cref="Moving"/> の指示を書き、<see cref="GridMoverState"/> で進み具合を読む。
/// 通れるかは、<see cref="TileMapView"/> の地図で決まる。固定ティックで動くので、同じ入力なら同じ歩きになる。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Gameplay,31)]
public struct GridMover() {
    public int X=0;
    public int Y=0;
    public GridDirection Facing=GridDirection.Down;
    /// <summary>1 マスにかける時間（秒）。</summary>
    public float StepSeconds=0.16f;
    /// <summary><see cref="Want"/> の向きへ歩く。</summary>
    public bool Walking=false;
    public GridDirection Want=GridDirection.Down;
}
[EcsSnapshotOutsideCells]
public struct GridMoverState:IRuntimeComponent<GridMover> {
    public int FromX;
    public int FromY;
    /// <summary>今の 1 マスの進み具合（0～1）。</summary>
    public float Progress;
    public bool Moving;
    /// <summary>歩き終えたマスの数。増えたら、新しいマスに着いた。</summary>
    public int Steps;
    /// <summary>描く場所（マス単位の小数）。</summary>
    public readonly (float X,float Y)Position(in GridMover Mover)=>this.Moving
        ?(this.FromX+(Mover.X-this.FromX)*this.Progress,this.FromY+(Mover.Y-this.FromY)*this.Progress):(Mover.X,Mover.Y);
}
/// <summary>画面全体を 1 色で覆い、濃さを <see cref="Target"/> へ近づける。場面の切り替えに使う。</summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,28)]
public struct ScreenFade() {
    public float Target=0f;
    public float Seconds=0.25f;
    public float ColorR=0f;
    public float ColorG=0f;
    public float ColorB=0f;
    public int Layer=10000;
}
public struct ScreenFadeState:IRuntimeComponent<ScreenFade> {
    public float Alpha;
}
/// <summary>地図とタイル定義を、ゲームの隣のファイルから一度だけ読む。</summary>
[EngineService]
public sealed class TileMapLibrary {
    private readonly Dictionary<string,TileMapDocument?>Maps=new(StringComparer.Ordinal);
    private readonly Dictionary<string,TileSetDocument?>Sets=new(StringComparer.Ordinal);
    public TileMapDocument?Map(string Path)=>Load(this.Maps,Path,static Bytes=>TileMapDocument.Parse(Bytes));
    public TileSetDocument?TileSet(string Path)=>Load(this.Sets,Path,static Bytes=>TileSetDocument.Parse(Bytes));
    private static T?Load<T>(Dictionary<string,T?>Cache,string Path,Func<byte[],T>Parse) where T:class {
        if(string.IsNullOrEmpty(Path)){ return null; }
        if(Cache.TryGetValue(Path,out var Found)){ return Found; }
        T?Result=null;
        try {
            if(ScreenUi.ReadBesideTheGame(Path) is{ }Bytes){ Result=Parse(Bytes); }
            else { Console.Error.WriteLine($"CGE-TILEMAP '{Path}' was not found."); }
        } catch(Exception Error) when(Error is FormatException or IOException or UnauthorizedAccessException){
            Console.Error.WriteLine($"CGE-TILEMAP '{Path}' could not be read: {Error.Message}");
        }
        return Cache[Path]=Result;
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsBefore(typeof(ScreenTextCollect))]
internal struct PixelScreenApply:ISystem {
    public void Update(in PixelScreen Screen,EngineHost Host){
        var Ui=Host.Ui;
        Ui.Canvas=(Math.Max(Screen.Width,1),Math.Max(Screen.Height,1));
        Ui.Backdrop=new(Screen.BackgroundR,Screen.BackgroundG,Screen.BackgroundB,1f);
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(PixelScreenApply))]
[RunsBefore(typeof(ScreenUiSubmit))]
internal struct TileMapViewDraw:ISystem {
    public void Update(in TileMapView View,ref TileMapViewRuntime Runtime,TileMapLibrary Library,EngineHost Host){
        Runtime.Document??=Library.Map(View.Map);
        if(!View.Visible||Runtime.Document is not{ }Map||Library.TileSet(Map.TileSet) is not{ }Tiles){ return; }
        var Ui=Host.Ui;
        var (Width,Height)=Ui.Canvas??(1920,1080);
        var Size=Tiles.TilePixels;
        var ScrollX=(int)MathF.Round(View.ScrollX);
        var ScrollY=(int)MathF.Round(View.ScrollY);
        var FirstColumn=(int)MathF.Floor((float)ScrollX/Size);
        var FirstRow=(int)MathF.Floor((float)ScrollY/Size);
        for(var Row=FirstRow;Row*Size-ScrollY<Height;Row++){
            for(var Column=FirstColumn;Column*Size-ScrollX<Width;Column++){
                Draw(Ui,Tiles,Map.At(Column,Row),Column*Size-ScrollX,Row*Size-ScrollY,View.Layer);
            }
        }
        foreach(var Event in Map.Events){
            var Symbol=Event.Tile;
            if(Runtime.Replaced is{ }Replaced&&Replaced.TryGetValue(Event.Id,out var Other)){ Symbol=Other; }
            var X=Event.X*Size-ScrollX;
            var Y=Event.Y*Size-ScrollY;
            if(Symbol!='\0'&&X>-Size&&Y>-Size&&X<Width&&Y<Height){ Draw(Ui,Tiles,Symbol,X,Y,View.Layer+1); }
        }
    }
    private static void Draw(ScreenUi Ui,TileSetDocument Tiles,char Symbol,int X,int Y,int Layer){
        if(Tiles.Find(Symbol) is not{ }Tile){ return; }
        var Size=Tiles.TilePixels;
        Ui.Add(new ScreenImage {
            Image=Tiles.Image,Width=Size,Height=Size,OffsetX=X,OffsetY=Y,Layer=Layer,Pixelated=true,
            SourceX=Tile.Index%Tiles.Columns*Size,SourceY=Tile.Index/Tiles.Columns*Size,SourceWidth=Size,SourceHeight=Size,
        });
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct GridMoverStep:ISystem {
    private TileMapDocument?Map;
    private IReadOnlyDictionary<string,char>?Replaced;
    public void Update(in TileMapView View,ref TileMapViewRuntime Runtime,TileMapLibrary Library){
        Runtime.Document??=Library.Map(View.Map);
        this.Map=Runtime.Document;
        this.Replaced=Runtime.Replaced;
    }
    public void Update(ref GridMover Mover,ref GridMoverState Walk,TileMapLibrary Library,ref State State){
        if(Walk.Moving){
            Walk.Progress+=State.FixedDeltaSeconds/MathF.Max(Mover.StepSeconds,0.01f);
            // 着いたティックでは次の一歩を始めない。ゲームが着いたマスを調べてから、次を決められる。
            if(Walk.Progress>=1f){
                Walk.Progress=0f;
                Walk.Moving=false;
                Walk.Steps++;
            }
            return;
        }
        if(!Mover.Walking||this.Map is not{ }Current||Library.TileSet(Current.TileSet) is not{ }Tiles){ return; }
        Mover.Facing=Mover.Want;
        var (ToX,ToY)=GridWalk.Next(Mover.X,Mover.Y,Mover.Facing);
        if(IsBlocked(Current,Tiles,this.Replaced,ToX,ToY)){ return; }
        (Walk.FromX,Walk.FromY)=(Mover.X,Mover.Y);
        (Mover.X,Mover.Y)=(ToX,ToY);
        Walk.Moving=true;
        Walk.Progress=0f;
    }
    private static bool IsBlocked(TileMapDocument Map,TileSetDocument Tiles,IReadOnlyDictionary<string,char>?Replaced,int X,int Y){
        if(Replaced is not null&&Map.EventAt(X,Y) is{ }Event&&Replaced.TryGetValue(Event.Id,out var Symbol)&&Symbol=='\0'&&Map.Contains(X,Y)){
            return Map.Blocked[Y][X] switch{ TileMapDocument.Closed=>true,TileMapDocument.Open=>false,_=>Tiles.Find(Map.Rows[Y][X])?.Blocked??false };
        }
        return Map.IsBlocked(X,Y,Tiles);
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(PixelScreenApply))]
[RunsBefore(typeof(ScreenUiSubmit))]
internal struct ScreenFadeDraw:ISystem {
    public void Update(in ScreenFade Fade,ref ScreenFadeState Current,EngineHost Host,ref State State){
        var Step=Fade.Seconds>0f?Math.Clamp(State.FrameDeltaSeconds,0f,0.1f)/Fade.Seconds:1f;
        var Target=Math.Clamp(Fade.Target,0f,1f);
        Current.Alpha=Current.Alpha<Target?Math.Min(Target,Current.Alpha+Step):Math.Max(Target,Current.Alpha-Step);
        if(Current.Alpha<=0f){ return; }
        var (Width,Height)=Host.Ui.Canvas??(1920,1080);
        Host.Ui.Add(new ScreenImage { Width=Width,Height=Height,ColorR=Fade.ColorR,ColorG=Fade.ColorG,ColorB=Fade.ColorB,ColorA=Current.Alpha,Layer=Fade.Layer });
    }
}
