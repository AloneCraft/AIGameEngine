using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Tests;
/// <summary>傾き、多角形、字ごとの指定、乱数の試験で使う、本物の字体と、描く物の読み方。</summary>
internal static class UiShapeSamples{
    internal const string Body="Assets/Fonts/NotoSansJP.cgefont",Bold="Assets/形/飾り太.cgefont",Slant="Assets/形/飾り斜め.cgefont";
    internal static readonly Vector2 Wide=new(1920f,1080f);
    private static readonly Dictionary<string,FontAtlas>Fonts=[];
    /// <summary>段階 4 の合格条件の、止まった 1 画面。検査役のゲームと同じファイルを使う。</summary>
    internal static readonly string CutLook=File.ReadAllText(Path.Combine(Samples.Repository,"tests","UiMenuProbe","Assets","形","切り抜き.cgeuitheme"));
    /// <summary>先頭に <c>写し/</c> か <c>写し2/</c> を付けると、中身が同じ、別の字体になる。</summary>
    internal static FontAtlas?Font(string Name){
        lock(Fonts){
            if(Fonts.TryGetValue(Name,out var Found)){ return Found; }
            string[]Folders=["Games/灯守の旅","tests/UiMenuProbe"];
            foreach(var Folder in Folders){
                var Full=Path.Combine(Samples.Repository,Folder,Name.Replace("写し/","").Replace("写し2/",""));
                if(File.Exists(Full)){ return Fonts[Name]=FontAtlas.Parse(File.ReadAllBytes(Full)); }
            }
            return null;
        }
    }
    /// <summary>画面に出す時と同じ字体で測る。</summary>
    internal sealed class RealRuler:IUiMeasure{
        public Vector2 Text(string Font,string Text,float Size)=>ScreenTextLayout.Measure(UiShapeSamples.Font(Font)??throw new FileNotFoundException(Font),Text,Size);
        public Vector2 Image(string Path)=>new(16f,16f);
    }
    internal static readonly RealRuler Real=new();
    private static readonly RenderTextureResource Picture=RenderTextureResource.CreateDynamic(16,16,RenderTextureColorSpace.Linear);
    internal static UiMenu Menu(string Look)=>new(Samples.Screen(Samples.Text("メニュー.cgeui")),Samples.Look(Look));
    internal static UiMenu Cut()=>Menu(CutLook);
    internal static List<UiDraw>Paint(UiMenu Menu,UiMenuState At,UiClock Clock=default,IUiMeasure?Measure=null,string Hovered="",string Pressed=""){
        var Used=Measure??Real;
        var Result=new List<UiDraw>();
        UiMenuPainter.Paint(Menu,At,UiMenuLayout.Create(Menu,At,Wide,Used),Hovered,Pressed,Used,Result,Clock);
        return Result;
    }
    internal static UiMesh Mesh(List<string>?Reports=null)=>new(Font,static _=>Picture,Line=>Reports?.Add(Line));
    /// <summary>1 枚の画面を、1 が 1 画素の大きさで三角形にする。</summary>
    internal static UiMesh Mesh(params UiDraw[]Draws){
        var Result=Mesh((List<string>?)null);
        Result.Build([new("画面",Draws)],1f,Vector2.Zero);
        return Result;
    }
    /// <summary>三角形ごとの、面積と濃さの積の合計。塗られた画素の数になる。</summary>
    internal static float Coverage(UiMesh Mesh)=>Triangles(Mesh).Sum(Item=>MathF.Abs(Cross(Item[1].Position-Item[0].Position,Item[2].Position-Item[0].Position))*0.5f*Item.Average(Corner=>Corner.Color.W));
    internal static IEnumerable<RenderScreenVertex[]>Triangles(UiMesh Mesh)=>Mesh.Vertices.Chunk(3);
    internal static float Cross(Vector2 Left,Vector2 Right)=>Left.X*Right.Y-Left.Y*Right.X;
    internal static float Area(Vector2[]Points)=>MathF.Abs(Enumerable.Range(0,Points.Length).Sum(Index=>Cross(Points[Index],Points[(Index+1)%Points.Length])))*0.5f;
    /// <summary>字の並びの、1 字ごとの升目の中央。傾きを当てた後の場所。</summary>
    internal static List<Vector2>CentersOf(UiDraw Draw){
        var Result=new List<Vector2>();
        var Font=UiShapeSamples.Font(Draw.Source)!;
        var Pen=Draw.Place;
        foreach(var Letter in Draw.Text.EnumerateRunes().Select(static Rune=>Rune.ToString())){
            if(Letter=="\n"){
                Pen=new(Draw.Place.X,Pen.Y+Font.LineHeight*Draw.FontSize);
                continue;
            }
            var Width=ScreenTextLayout.Measure(Font,Letter,Draw.FontSize).X;
            Result.Add(Vector2.Transform(Pen+new Vector2(Width,Font.LineHeight*Draw.FontSize)*0.5f,Draw.Turn??Matrix3x2.Identity));
            Pen.X+=Width+Draw.Spacing;
        }
        return Result;
    }
    /// <summary>WCAG の明るさの比。1 から 21。</summary>
    internal static float Contrast(Vector4 Left,Vector4 Right){
        static float Light(Vector4 Color){
            static float Linear(float Value){
                if(Value<=0.04045f){ return Value/12.92f; }
                return MathF.Pow((Value+0.055f)/1.055f,2.4f);
            }
            return 0.2126f*Linear(Color.X)+0.7152f*Linear(Color.Y)+0.0722f*Linear(Color.Z);
        }
        var (High,Low)=(Light(Left),Light(Right));
        return (MathF.Max(High,Low)+0.05f)/(MathF.Min(High,Low)+0.05f);
    }
}
