using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Ui;
namespace UiPreview;
/// <summary>映す画面の印。</summary>
public struct Preview { public int Frame; }
/// <summary>
/// ゲームのプログラムを持たないので、値は見本の物にする。
/// ほかの字と並べて書いた値と、目盛りの値は数。値だけを書いた所は、項目の名前を字にする。見える・見えないは、すべて「見える」。
/// </summary>
internal sealed partial class SampleValues:IUiValues {
    private const int Rows=3;
    private readonly HashSet<string>Numbers=new(StringComparer.Ordinal);
    private readonly HashSet<string>Flags=new(StringComparer.Ordinal);
    [GeneratedRegex(@"\{[^{}.]+\.([^{}]+)\}")]private static partial Regex Binding();
    internal SampleValues(UiJsonNode?Screen){ if(Screen is not null){ this.Scan("",Screen); } }
    private void Scan(string Name,UiJsonNode Node){
        foreach(var Member in Node.Members){ this.Scan(Member.Name,Member.Value); }
        foreach(var Item in Node.Items){ this.Scan(Name,Item); }
        if(Node.Kind!=JsonValueKind.String){ return; }
        foreach(Match Found in Binding().Matches(Node.Text)){
            var Member=Found.Groups[1].Value;
            if(Name=="visible"||Name=="enabled"){ this.Flags.Add(Member); }
            else if(Name is "value" or "max" or "sort"||Found.Value!=Node.Text){ this.Numbers.Add(Member); }
        }
    }
    public IReadOnlyList<UiRow>?RowsOf(string Type)=>[.. Enumerable.Range(1,Rows).Select(static Number=>new UiRow(Number,1U))];
    public UiValue Read(string Type,string Member,UiRow?Row){
        if(this.Flags.Contains(Member)){ return UiValue.Flag(true); }
        if(!this.Numbers.Contains(Member)){ return UiValue.Words(Member); }
        if(Member.StartsWith("最大",StringComparison.Ordinal)){ return UiValue.Whole(100); }
        return UiValue.Whole(60+(Row?.Number??0));
    }
}
/// <summary>
/// 環境変数で指された画面を、本物の描画器で出す。<c>UI_PREVIEW_ROOT</c> はゲームのフォルダー、<c>UI_PREVIEW_SCREEN</c> と <c>UI_PREVIEW_LOOK</c> は、そこからの道。
/// <c>UI_PREVIEW_PATH</c> は開いている下位メニュー、<c>UI_PREVIEW_SELECTED</c> は選んでいる部品の名前、<c>UI_PREVIEW_CANVAS</c> はドット絵の画面の大きさ（<c>256x240</c>）。
/// </summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(PixelScreenApply))]
[RunsBefore(typeof(ScreenTextCollect))]
internal struct PreviewDraw:IWorldSystem {
    private static string Of(string Name)=>Environment.GetEnvironmentVariable(Name)??"";
    private static UiMenu?Menu;
    private static UiScreenMeasure?Measure;
    private static bool Loaded,Reported;
    /// <summary>Studio が読む出力。部品の名前は日本語なので、UTF-8 で書く。</summary>
    private static readonly TextWriter Out=new StreamWriter(Console.OpenStandardOutput(),new System.Text.UTF8Encoding(false)){AutoFlush=true};
    private static string Word(UiKind Kind)=>char.ToLowerInvariant(Kind.ToString()[0])+Kind.ToString()[1..];
    /// <summary>絵の上で部品を選べるように、部品の場所を画素で出す。</summary>
    private static void Report(UiBox Box,float Scale,Vector2 Origin){
        if(Box.Part is { }Part&&Box.Inner.Length==0){
            var At=Origin+Box.Place*Scale;
            var Size=Box.Size*Scale;
            Out.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,$"UIPREVIEW-PART\t{Word(Box.Kind)}\t{Part.Name}\t{At.X}\t{At.Y}\t{Size.X}\t{Size.Y}"));
        }
        foreach(var Child in Box.Children){ Report(Child,Scale,Origin); }
    }
    public void Update(EngineHost Host,ref State State){
        if(Host.Screen is not{ }Surface||Surface.SurfaceWidth<=0){ return; }
        var Ui=Host.Ui;
        var Canvas=Of("UI_PREVIEW_CANVAS").Split('x');
        if(Canvas.Length==2){ Ui.Canvas=(int.Parse(Canvas[0],System.Globalization.CultureInfo.InvariantCulture),int.Parse(Canvas[1],System.Globalization.CultureInfo.InvariantCulture)); }
        if(!Loaded){
            Loaded=true;
            Menu=Load();
        }
        if(Menu is null){ return; }
        var (Scale,Origin)=ScreenUi.Placement(Surface.SurfaceWidth,Surface.SurfaceHeight,Ui.ReferenceShortestSide,Ui.Canvas);
        var Size=new Vector2(Surface.SurfaceWidth,Surface.SurfaceHeight)/Scale;
        if(Ui.Canvas is{ }Dots){ Size=new(Dots.Width,Dots.Height); }
        Measure??=new UiScreenMeasure(Ui);
        var At=Menu.Settle(new(Of("UI_PREVIEW_PATH"),Of("UI_PREVIEW_SELECTED")));
        var Layout=UiMenuLayout.Create(Menu,At,Size,Measure);
        if(!Reported){
            Reported=true;
            foreach(var Layer in Layout.Layers){ Report(Layer,Scale,Origin); }
        }
        var Draws=new List<UiDraw>();
        UiMenuPainter.Paint(Menu,At,Layout,"","",Measure,Draws);
        if(UiMenuPainter.BackdropOf(Menu) is { }Stain){ Ui.Add(in Stain,0); }
        foreach(var Part in Ui.Mesh.Build([new(Menu.Document.Root.Name,Draws)],Scale,Origin,Ui.Canvas is not null)){ Ui.Add(Part,0); }
        Ui.Mesh.Flush(Surface.UpdateTextureRegion);
    }
    private static UiMenu?Load(){
        if(Of("UI_PREVIEW_ROOT").Length>0){ GameFiles.PreviewRoot=Of("UI_PREVIEW_ROOT"); }
        var Problems=new UiProblems();
        var Screen=Of("UI_PREVIEW_SCREEN");
        var Look=Of("UI_PREVIEW_LOOK");
        UiScreenDocument?Document=null;
        UiJsonNode?Json=null;
        UiLook?Style=null;
        if(GameFiles.Read(Screen) is { }ScreenBytes){
            Document=UiScreenDocument.Read(ScreenBytes,Screen,Problems);
            Json=UiJsonNode.Parse(ScreenBytes,Screen,new UiProblems());
        }
        if(GameFiles.Read(Look) is { }LookBytes){ Style=UiLook.Read(LookBytes,Look,static Path=>GameFiles.Read(Path) is { }Found?Found:(ReadOnlyMemory<byte>?)null,Problems); }
        foreach(var Problem in Problems.Items){ Out.WriteLine("UIPREVIEW "+Problem); }
        if(Document is null||Style is null){
            Out.WriteLine("UIPREVIEW 画面か見た目のファイルを読めない。");
            return null;
        }
        var Result=new UiMenu(Document,Style);
        Result.Refresh(new SampleValues(Json));
        return Result;
    }
}
