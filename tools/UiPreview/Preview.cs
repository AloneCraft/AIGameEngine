using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using AIGameEngine.Entities;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Windows;
using AIGameEngine.Ui;
using static AIGameEngine.Contracts.UiText;
namespace UiPreview;
/// <summary>映す画面の印。</summary>
public struct Preview{public int Frame;}
/// <summary>
/// ゲームのプログラムを持たないので、値は見本の物にする。
/// ほかの字と並べて書いた値と、目盛りの値は数。値だけを書いた所は、項目の名前を字にする。見える・見えないは、すべて「見える」。
/// </summary>
internal sealed partial class SampleValues:IUiValues{
    private const int Rows=3;
    private readonly HashSet<string>Numbers=new(StringComparer.Ordinal);
    private readonly HashSet<string>Flags=new(StringComparer.Ordinal);
    private readonly HashSet<string>Enables=new(StringComparer.Ordinal);
    [GeneratedRegex(@"\{[^{}.]+\.([^{}]+)\}")]private static partial Regex Binding();
    internal SampleValues(UiJsonNode?Screen){if(Screen is not null){this.Scan("",Screen);}}
    private void Scan(string Name,UiJsonNode Node){
        foreach(var Member in Node.Members){this.Scan(Member.Name,Member.Value);}
        foreach(var Item in Node.Items){this.Scan(Name,Item);}
        if(Node.Kind!=JsonValueKind.String){return;}
        foreach(Match Found in Binding().Matches(Node.Text)){
            var Member=Found.Groups[1].Value;
            if(Name=="visible"||Name=="enabled"){
                this.Flags.Add(Member);
                if(Name=="enabled"){this.Enables.Add(Member);}
            }
            else if(Name is "value" or "max" or "sort"||Found.Value!=Node.Text){this.Numbers.Add(Member);}
        }
    }
    /// <summary>真なら、押せるかどうかの値を全部偽にする。無効の見た目を映すため。</summary>
    public bool IsDisabled{get;init;}
    public IReadOnlyList<UiRow>?RowsOf(string Type)=>[.. Enumerable.Range(1,Rows).Select(static Number=>new UiRow(Number,1U))];
    public UiValue Read(string Type,string Member,UiRow?Row){
        if(this.Flags.Contains(Member)){return UiValue.Flag(!(this.IsDisabled&&this.Enables.Contains(Member)));}
        if(!this.Numbers.Contains(Member)){return UiValue.Words(Member);}
        if(Member.StartsWith("最大",StringComparison.Ordinal)){return UiValue.Whole(100);}
        return UiValue.Whole(60+(Row?.Number??0));
    }
}
/// <summary>
/// 環境変数で指された画面を、本物の描画器で出す。<c>UI_PREVIEW_ROOT</c> はゲームのフォルダー、<c>UI_PREVIEW_SCREEN</c> と <c>UI_PREVIEW_LOOK</c> は、そこからの道。
/// <c>UI_PREVIEW_STATE</c> は選んでいる部品の状態（<c>selected</c>、<c>hover</c>、<c>pressed</c>、<c>disabled</c>、<c>open</c>）、
/// <c>UI_PREVIEW_TIME</c> は画面を開いてからの秒数（空なら、動きが終わった姿）、<c>UI_PREVIEW_PLAY</c> は時間を進めながら映す秒数。
/// <c>UI_PREVIEW_PATH</c> は開いている下位メニュー、<c>UI_PREVIEW_SELECTED</c> は選んでいる部品の名前、<c>UI_PREVIEW_CANVAS</c> はドット絵の画面の大きさ（<c>256x240</c>）。
/// </summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(PixelScreenApply))]
[RunsBefore(typeof(ScreenTextCollect))]
internal struct PreviewDraw:IWorldSystem{
    private static string Of(string Name)=>Environment.GetEnvironmentVariable(Name)??"";
    private static UiMenu?Menu;
    private static UiScreenMeasure?Measure;
    private static bool Loaded,Reported;
    private static UiMotion?Motion;
    private static int Frame;
    /// <summary>撮り始めるまでの、描画器が落ち着くのを待つフレーム数。<c>UiPreviewRunner</c> と合わせる。</summary>
    private const int Warmup=20;
    private const float Step=1f/60f;
    private static float?Seconds(string Name){
        if(float.TryParse(Of(Name),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var Value)){return Value;}
        return null;
    }
    /// <summary>Studio が読む出力。部品の名前は日本語なので、UTF-8 で書く。</summary>
    private static readonly TextWriter Out=new StreamWriter(Console.OpenStandardOutput(),new System.Text.UTF8Encoding(false)){AutoFlush=true};
    private static string Word(UiKind Kind)=>char.ToLowerInvariant(Kind.ToString()[0])+Kind.ToString()[1..];
    /// <summary>絵の上で部品を選べるように、部品の場所を画素で出す。</summary>
    private static void Report(UiBox Box,float Scale,Vector2 Origin){
        if(Box.Part is {}Part&&Box.Inner.Length==0){
            var At=Origin+Box.Place*Scale;
            var Size=Box.Size*Scale;
            Out.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,$"UIPREVIEW-PART\t{Word(Box.Kind)}\t{Part.Name}\t{At.X}\t{At.Y}\t{Size.X}\t{Size.Y}"));
        }
        foreach(var Child in Box.Children){Report(Child,Scale,Origin);}
    }
    public void Update(EngineHost Host,ref State State){
        if(Host.Screen is not{}Surface||Surface.SurfaceWidth<=0){return;}
        var Ui=Host.Ui;
        var Canvas=Of("UI_PREVIEW_CANVAS").Split('x');
        if(Canvas.Length==2){Ui.Canvas=(int.Parse(Canvas[0],System.Globalization.CultureInfo.InvariantCulture),int.Parse(Canvas[1],System.Globalization.CultureInfo.InvariantCulture));}
        if(!Loaded){
            Loaded=true;
            Menu=Load();
        }
        if(Menu is null){return;}
        var (Scale,Origin)=ScreenUi.Placement(Surface.SurfaceWidth,Surface.SurfaceHeight,Ui.ReferenceShortestSide,Ui.Canvas);
        var Size=new Vector2(Surface.SurfaceWidth,Surface.SurfaceHeight)/Scale;
        if(Ui.Canvas is{}Dots){Size=new(Dots.Width,Dots.Height);}
        Measure??=new UiScreenMeasure(Ui);
        var Wanted=Of("UI_PREVIEW_STATE");
        var Chosen=Of("UI_PREVIEW_SELECTED");
        var Path=Of("UI_PREVIEW_PATH");
        if(Wanted=="open"){Path=Chosen;}
        var At=Menu.Settle(new(Path,Chosen));
        var Key=Menu.Chosen(At)?.Key??"";
        var (Hovered,Pressed)=("","");
        if(Wanted=="hover"){Hovered=Key;}
        if(Wanted=="pressed"){Pressed=Key;}
        var Play=Seconds("UI_PREVIEW_PLAY");
        var Time=Seconds("UI_PREVIEW_TIME");
        if(Play is{}Length){Time=Math.Clamp((++Frame-Warmup)*Step,0f,Length);}
        if(Time is{}Now){At=At with{RevealSeconds=Now};}
        var Layout=UiMenuLayout.Create(Menu,At,Size,Measure);
        if(!Reported){
            Reported=true;
            foreach(var Layer in Layout.Layers){Report(Layer,Scale,Origin);}
        }
        var Draws=new List<UiDraw>();
        var Clock=default(UiClock);
        if(Time is{}Elapsed){
            Clock=new(UiClock.From(Elapsed));
            if(Motion is null){
                // 状態を指した時は、開き終えた画面がふだんの姿から変わる所を映す。指さなければ、画面が開く所を映す。
                var HasState=Wanted.Length>0;
                Motion=new(HasState);
                var Usual=At;
                if(Wanted=="selected"){Usual=At with{Selected="",Row=null};}
                UiMenuPainter.Paint(Menu,Usual,Layout,"","",Measure,new List<UiDraw>(),default,Motion);
                for(var Passed=Step;Play is null&&Passed<Elapsed;Passed+=Step){
                    UiMenuPainter.Paint(Menu,At,Layout,Hovered,Pressed,Measure,new List<UiDraw>(),new(UiClock.From(Passed)),Motion);
                }
            }
        }
        UiMenuPainter.Paint(Menu,At,Layout,Hovered,Pressed,Measure,Draws,Clock,Motion);
        if(UiMenuPainter.BackdropOf(Menu,Motion) is {}Stain){Ui.Add(in Stain,0);}
        foreach(var Part in Ui.Mesh.Build([new(Menu.Document.Root.Name,Draws)],Scale,Origin,Ui.Canvas is not null)){Ui.Add(Part,0);}
        Ui.Mesh.Flush(Surface.UpdateTextureRegion);
        Dump(Ui);
    }
    private static int Painted;
    /// <summary>
    /// <c>UI_PREVIEW_DUMP</c> のファイルへ、頂点の場所と色を書く。ゲームの絵と同じかを調べるため。
    /// 字と絵を置いた 1 枚の中の座標は、読んだ順で変わるので書かない。
    /// </summary>
    private static void Dump(ScreenUi Ui){
        var File_=Of("UI_PREVIEW_DUMP");
        if(File_.Length==0||++Painted!=Warmup-1){return;}
        File.WriteAllLines(File_,Ui.Mesh.Vertices.Select(static Vertex=>string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{Vertex.Position.X:R} {Vertex.Position.Y:R} {Vertex.Color.X:R} {Vertex.Color.Y:R} {Vertex.Color.Z:R} {Vertex.Color.W:R}")));
    }
    private static UiMenu?Load(){
        if(Of("UI_PREVIEW_ROOT").Length>0){GameFiles.PreviewRoot=Of("UI_PREVIEW_ROOT");}
        var Problems=new UiProblems();
        var Screen=Of("UI_PREVIEW_SCREEN");
        var Look=Of("UI_PREVIEW_LOOK");
        UiScreenDocument?Document=null;
        UiJsonNode?Json=null;
        UiLook?Style=null;
        if(GameFiles.Read(Screen) is {}ScreenBytes){
            Document=UiScreenDocument.Read(ScreenBytes,Screen,Problems);
            Json=UiJsonNode.Parse(ScreenBytes,Screen,new UiProblems());
        }
        if(GameFiles.Read(Look) is {}LookBytes){Style=UiLook.Read(LookBytes,Look,static Path=>{
                if(GameFiles.Read(Path) is {}Found){return Found;}
                return null;
            },Problems);}
        foreach(var Problem in Problems.Items){Out.WriteLine("UIPREVIEW "+Problem);}
        if(Document is null||Style is null){
            Out.WriteLine(T("UIPREVIEW 画面か見た目のファイルを読めない。","UIPREVIEW Cannot read the screen or look file.","UIPREVIEW No se puede leer el archivo de pantalla o de apariencia.","UIPREVIEW 无法读取界面或外观文件。","UIPREVIEW 화면 또는 모양 파일을 읽을 수 없습니다."));
            return null;
        }
        var Result=new UiMenu(Document,Style);
        Result.Refresh(new SampleValues(Json){IsDisabled=Of("UI_PREVIEW_STATE")=="disabled"});
        return Result;
    }
}
