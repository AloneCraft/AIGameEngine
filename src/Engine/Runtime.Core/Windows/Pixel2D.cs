using AIGameEngine.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Maps;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// ドット絵の 2D 画面の基本設定。<see cref="Width"/>×<see cref="Height"/> の画面を、整数倍に拡大して真ん中に置く。
/// この部品があると、<see cref="ScreenText"/> や <see cref="ScreenImage"/> の長さはこの画面の 1 ドットが単位になり、外側は塗りつぶす。
/// 画面の層へそのまま描くので、光やトーンマッピングは掛からない。
/// </summary>
/// <name ja="ドット絵の画面" en="Pixel screen" es="Pantalla de píxeles" zh="像素屏幕" ko="픽셀 화면"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,26)]
public struct PixelScreen(){
    /// <name ja="幅" en="Width" es="Ancho" zh="宽度" ko="너비"/>
    public int Width=256;
    /// <name ja="高さ" en="Height" es="Alto" zh="高度" ko="높이"/>
    public int Height=240;
    /// <name ja="背景色 R" en="Background R" es="Fondo R" zh="背景色 R" ko="배경색 R"/>
    public float BackgroundR=0f;
    /// <name ja="背景色 G" en="Background G" es="Fondo G" zh="背景色 G" ko="배경색 G"/>
    public float BackgroundG=0f;
    /// <name ja="背景色 B" en="Background B" es="Fondo B" zh="背景色 B" ko="배경색 B"/>
    public float BackgroundB=0f;
}
/// <summary>
/// <c>.cgemap</c> の地図を画面に描く。<see cref="ScrollX"/> と <see cref="ScrollY"/> は、画面の左上に来る地図の点（ドット）。
/// </summary>
/// <name ja="タイルマップ表示" en="Tile map view" es="Vista de mapa de mosaicos" zh="瓦片地图显示" ko="타일 맵 표시"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,27)]
public struct TileMapView(){
    /// <summary>ゲームの Assets からの地図の道。</summary>
    /// <summary xml:lang="en">Path of the map from the game Assets.</summary>
    /// <summary xml:lang="es">Ruta del mapa desde Assets del juego.</summary>
    /// <summary xml:lang="zh">相对于游戏 Assets 的地图路径。</summary>
    /// <summary xml:lang="ko">게임의 Assets 기준 맵 경로.</summary>
    /// <name ja="地図ファイル" en="Map" es="Mapa" zh="地图文件" ko="맵 파일"/>
    public string Map="";
    /// <name ja="スクロール X" en="Scroll X" es="Desplazamiento X" zh="滚动 X" ko="스크롤 X"/>
    public float ScrollX=0f;
    /// <name ja="スクロール Y" en="Scroll Y" es="Desplazamiento Y" zh="滚动 Y" ko="스크롤 Y"/>
    public float ScrollY=0f;
    /// <name ja="レイヤー" en="Layer" es="Capa" zh="图层" ko="레이어"/>
    public int Layer=0;
    /// <name ja="表示" en="Visible" es="Visible" zh="可见" ko="표시"/>
    public bool Visible=true;
}
public struct TileMapViewRuntime:IRuntimeComponent<TileMapView>{
    /// <summary>描いて、歩きの判定に使う地図。null なら <see cref="TileMapView.Map"/> を読む。ゲームが書き換えた写しを入れてもよい。</summary>
    public TileMapDocument?Document;
    /// <summary>イベントの id ごとに、重ねるタイルを差し替える。<c>'\0'</c> は何も重ねず、通れるようにもする。</summary>
    public IReadOnlyDictionary<string,char>?Replaced;
}
/// <summary>
/// 地図のマスを 1 つずつ歩く。ゲームは <see cref="Want"/> と <see cref="Moving"/> の指示を書き、<see cref="GridMoverState"/> で進み具合を読む。
/// 通れるかは、<see cref="TileMapView"/> の地図で決まる。固定ティックで動くので、同じ入力なら同じ歩きになる。
/// </summary>
/// <name ja="マス移動" en="Grid mover" es="Movimiento en cuadrícula" zh="网格移动" ko="그리드 이동"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,31)]
public struct GridMover(){
    /// <name ja="X" en="X" es="X" zh="X" ko="X"/>
    public int X=0;
    /// <name ja="Y" en="Y" es="Y" zh="Y" ko="Y"/>
    public int Y=0;
    /// <name ja="向き" en="Facing" es="Orientación" zh="朝向" ko="방향"/>
    public GridDirection Facing=GridDirection.Down;
    /// <summary>1 マスにかける時間（秒）。</summary>
    /// <summary xml:lang="en">Time taken per cell (seconds).</summary>
    /// <summary xml:lang="es">Tiempo por casilla (segundos).</summary>
    /// <summary xml:lang="zh">走一格所用时间（秒）。</summary>
    /// <summary xml:lang="ko">한 칸에 걸리는 시간(초).</summary>
    /// <name ja="1 マスの時間" en="Step time" es="Tiempo por paso" zh="每步时间" ko="한 칸 시간"/>
    public float StepSeconds=0.16f;
    /// <summary><see cref="Want"/> の向きへ歩く。</summary>
    /// <summary xml:lang="en">Walks in the direction of <see cref="Want"/>.</summary>
    /// <summary xml:lang="es">Camina en la dirección de <see cref="Want"/>.</summary>
    /// <summary xml:lang="zh">朝 <see cref="Want"/> 的方向行走。</summary>
    /// <summary xml:lang="ko"><see cref="Want"/> 방향으로 걷습니다.</summary>
    /// <name ja="歩く" en="Walking" es="Caminando" zh="行走" ko="걷기"/>
    public bool Walking=false;
    /// <name ja="行きたい向き" en="Wanted direction" es="Dirección deseada" zh="目标方向" ko="가려는 방향"/>
    public GridDirection Want=GridDirection.Down;
}
[EcsSnapshotOutsideCells]
public struct GridMoverState:IRuntimeComponent<GridMover>{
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
/// <name ja="画面のフェード" en="Screen fade" es="Fundido de pantalla" zh="屏幕淡化" ko="화면 페이드"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,28)]
public struct ScreenFade(){
    /// <name ja="目標の濃さ" en="Target opacity" es="Opacidad objetivo" zh="目标不透明度" ko="목표 불투명도"/>
    public float Target=0f;
    /// <name ja="フェード時間" en="Fade time" es="Tiempo de fundido" zh="淡化时间" ko="페이드 시간"/>
    public float Seconds=0.25f;
    /// <name ja="色 R" en="Color R" es="Color R" zh="颜色 R" ko="색 R"/>
    public float ColorR=0f;
    /// <name ja="色 G" en="Color G" es="Color G" zh="颜色 G" ko="색 G"/>
    public float ColorG=0f;
    /// <name ja="色 B" en="Color B" es="Color B" zh="颜色 B" ko="색 B"/>
    public float ColorB=0f;
    /// <name ja="レイヤー" en="Layer" es="Capa" zh="层" ko="레이어"/>
    public int Layer=10000;
}
public struct ScreenFadeState:IRuntimeComponent<ScreenFade>{
    public float Alpha;
}
/// <summary>地図とタイル定義を、ゲームの隣のファイルから一度だけ読む。</summary>
[EngineService]
public sealed class TileMapLibrary{
    private readonly Dictionary<string,TileMapDocument?>Maps=new(StringComparer.Ordinal);
    private readonly Dictionary<string,TileSetDocument?>Sets=new(StringComparer.Ordinal);
    public TileMapDocument?Map(string Path)=>Load(this.Maps,Path,static Bytes=>TileMapDocument.Parse(Bytes));
    public TileSetDocument?TileSet(string Path)=>Load(this.Sets,Path,static Bytes=>TileSetDocument.Parse(Bytes));
    private static T?Load<T>(Dictionary<string,T?>Cache,string Path,Func<byte[],T>Parse) where T:class {
        if(string.IsNullOrEmpty(Path)){return null;}
        if(Cache.TryGetValue(Path,out var Found)){return Found;}
        T?Result=null;
        try{
            if(GameFiles.Read(Path) is{}Bytes){Result=Parse(Bytes);}
            else{Console.Error.WriteLine($"CGE-TILEMAP '{Path}' was not found.");}
        }catch(Exception Error) when(Error is FormatException or IOException or UnauthorizedAccessException){
            Console.Error.WriteLine($"CGE-TILEMAP '{Path}' could not be read: {Error.Message}");
        }
        return Cache[Path]=Result;
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsBefore(typeof(ScreenTextCollect))]
public struct PixelScreenApply:ISystem{
    public void Update(in PixelScreen Screen,EngineHost Host){
        var Ui=Host.Ui;
        Ui.Canvas=(Math.Max(Screen.Width,1),Math.Max(Screen.Height,1));
        Ui.Backdrop=new(Screen.BackgroundR,Screen.BackgroundG,Screen.BackgroundB,1f);
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(PixelScreenApply))]
[RunsBefore(typeof(ScreenUiSubmit))]
public struct TileMapViewDraw:ISystem{
    public void Update(in TileMapView View,ref TileMapViewRuntime Runtime,TileMapLibrary Library,EngineHost Host){
        Runtime.Document??=Library.Map(View.Map);
        if(!View.Visible||Runtime.Document is not{}Map||Library.TileSet(Map.TileSet) is not{}Tiles){return;}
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
            if(Runtime.Replaced is{}Replaced&&Replaced.TryGetValue(Event.Id,out var Other)){Symbol=Other;}
            var X=Event.X*Size-ScrollX;
            var Y=Event.Y*Size-ScrollY;
            if(Symbol!='\0'&&X>-Size&&Y>-Size&&X<Width&&Y<Height){Draw(Ui,Tiles,Symbol,X,Y,View.Layer+1);}
        }
    }
    private static void Draw(ScreenUi Ui,TileSetDocument Tiles,char Symbol,int X,int Y,int Layer){
        if(Tiles.Find(Symbol) is not{}Tile){return;}
        var Size=Tiles.TilePixels;
        Ui.Add(new ScreenImage{
            Image=Tiles.Image,Width=Size,Height=Size,OffsetX=X,OffsetY=Y,Layer=Layer,Pixelated=true,
            SourceX=Tile.Index%Tiles.Columns*Size,SourceY=Tile.Index/Tiles.Columns*Size,SourceWidth=Size,SourceHeight=Size,
        });
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
public struct GridMoverStep:ISystem{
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
        if(!Mover.Walking||this.Map is not{}Current||Library.TileSet(Current.TileSet) is not{}Tiles){return;}
        Mover.Facing=Mover.Want;
        var (ToX,ToY)=GridWalk.Next(Mover.X,Mover.Y,Mover.Facing);
        if(IsBlocked(Current,Tiles,this.Replaced,ToX,ToY)){return;}
        (Walk.FromX,Walk.FromY)=(Mover.X,Mover.Y);
        (Mover.X,Mover.Y)=(ToX,ToY);
        Walk.Moving=true;
        Walk.Progress=0f;
    }
    private static bool IsBlocked(TileMapDocument Map,TileSetDocument Tiles,IReadOnlyDictionary<string,char>?Replaced,int X,int Y){
        if(Replaced is not null&&Map.EventAt(X,Y) is{}Event&&Replaced.TryGetValue(Event.Id,out var Symbol)&&Symbol=='\0'&&Map.Contains(X,Y)){
            return Map.Blocked[Y][X] switch{TileMapDocument.Closed=>true,TileMapDocument.Open=>false,_=>Tiles.Find(Map.Rows[Y][X])?.Blocked??false};
        }
        return Map.IsBlocked(X,Y,Tiles);
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(PixelScreenApply))]
[RunsBefore(typeof(ScreenUiSubmit))]
public struct ScreenFadeDraw:ISystem{
    public void Update(in ScreenFade Fade,ref ScreenFadeState Current,EngineHost Host,ref State State){
        var Step=Fade.Seconds>0f?Math.Clamp(State.FrameDeltaSeconds,0f,0.1f)/Fade.Seconds:1f;
        var Target=Math.Clamp(Fade.Target,0f,1f);
        Current.Alpha=Current.Alpha<Target?Math.Min(Target,Current.Alpha+Step):Math.Max(Target,Current.Alpha-Step);
        if(Current.Alpha<=0f){return;}
        var (Width,Height)=Host.Ui.Canvas??(1920,1080);
        Host.Ui.Add(new ScreenImage{Width=Width,Height=Height,ColorR=Fade.ColorR,ColorG=Fade.ColorG,ColorB=Fade.ColorB,ColorA=Current.Alpha,Layer=Fade.Layer});
    }
}
