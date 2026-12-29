using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Ui;
namespace UiMenuProbe;
/// <summary>
/// 環境変数 <c>UI_SHAPES</c> に見た目ファイルの名前を書くと、<c>Assets/形</c> のその見た目で画面を出す。<c>UI_PROBE</c> と一緒に使う。
/// <c>UI_SHAPES_AT</c> に「道|名前」を書くと、その項目を選ぶ。時間は止めるので、乱数の形はいつも同じになる。
/// </summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(ProbeMenuInput))]
[RunsBefore(typeof(UiScreenBegin))]
internal struct ProbeShapes:ISystem {
    internal static readonly string Mode=Environment.GetEnvironmentVariable("UI_SHAPES")??string.Empty;
    private static readonly string[]Chosen=(Environment.GetEnvironmentVariable("UI_SHAPES_AT")??string.Empty).Split('|');
    public void Update(in ProbeMenu Probe,ref UiScreen Screen,UiScreens Screens){
        if(Mode.Length==0){ return; }
        Screen.Look=$"Assets/形/{Mode}.cgeuitheme";
        Screens.FixedClock=default(UiClock);
        if(Probe.Frame==10&&Chosen.Length==2){ (Screen.Path,Screen.Selected)=(Chosen[0],Chosen[1]); }
    }
}
/// <summary>三角形の数と、描く物と三角形を毎フレーム作り直す時間を書き出す。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct ProbeShapesReport:ISystem {
    public void Update(in ProbeMenu Probe,in UiScreen Screen,ScreenUi Ui){
        if(Probe.Frame!=20||ProbeShapes.Mode.Length==0){ return; }
        using var Output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false));
        Output.WriteLine($"SHAPES {Screen.Path}|{Screen.Selected} vertices {Ui.Mesh.Vertices.Count} batches {Ui.Mesh.Batches.Count} problems {Ui.Diagnostics.Count}");
        foreach(var Line in Ui.Diagnostics){ Output.WriteLine(Line); }
        if(Environment.GetEnvironmentVariable("UI_SHAPES_COST") is null){ return; }
        var Menu=new UiMenu(Read(Screen.Screen,UiScreenDocument.Read),Read(Screen.Look,static (Bytes,Name,Problems)=>UiLook.Read(Bytes,Name,static _=>null,Problems)));
        var (Path,Selected)=(Screen.Path,Screen.Selected);
        // 絵になる画面と、100 行の一覧。
        Output.WriteLine("SHAPES cost "+Measure(Ui,Menu,new(Path,Selected))+" "+Measure(Ui,Hundred(),new("","行3")));
    }
    private static T Read<T>(string Name,Func<ReadOnlyMemory<byte>,string,UiProblems,T?>Of) where T:class{
        var Problems=new UiProblems();
        return Of(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,Name)),Name,Problems)??throw new InvalidOperationException(string.Join("\n",Problems.Items));
    }
    private static UiMenu Hundred(){
        var Rows=string.Join(",",Enumerable.Range(0,100).Select(static Index=>$$"""{"kind":"item","name":"行{{Index}}","text":"道具その{{Index}}","value":{{Index}},"action":"使う"}"""));
        var Problems=new UiProblems();
        var Screen=UiScreenDocument.Read(Encoding.UTF8.GetBytes($$"""{"schema":"cge-ui/1","kind":"screen","name":"画面","children":[{"kind":"menu","name":"外","children":[{{Rows}}]}]}"""),"画面.cgeui",Problems);
        var Look=UiLook.Read(Encoding.UTF8.GetBytes("""{"schema":"cge-ui-theme/2","rules":{"menu":{"width":600,"padding":4,"fill":"#F9F9F9"},"item":{"height":10,"size":8,"font":"Assets/Fonts/NotoSansJP.cgefont","color":"#1A1A1A","parts":["label","value"],"label":{"grow":1}},"item:selected":{"fill":"#CCE4F7"}}}"""),"見た目.cgeuitheme",static _=>null,Problems);
        return new(Screen!,Look!);
    }
    private static string Measure(ScreenUi Ui,UiMenu Menu,UiMenuState State){
        var Ruler=new UiScreenMeasure(Ui);
        var At=Menu.Settle(State);
        var Layout=UiMenuLayout.Create(Menu,At,new Vector2(1920f,1080f),Ruler);
        var Draws=new List<UiDraw>();
        var Times=new List<long>();
        for(var Index=0;Index<2400;Index++){
            var Start=Stopwatch.GetTimestamp();
            Draws.Clear();
            UiMenuPainter.Paint(Menu,At,Layout,"","",Ruler,Draws);
            Ui.Mesh.Build([new UiMeshSource("画面",Draws)],1f,Vector2.Zero);
            Times.Add(Stopwatch.GetTimestamp()-Start);
        }
        // 最初の方は、まだ速い機械語へ直している途中なので使わない。
        var Settled=Times.Skip(1600).Order().ToArray();
        return (Settled[Settled.Length/2]*1000f/Stopwatch.Frequency).ToString("F4",CultureInfo.InvariantCulture)+" "+Ui.Mesh.Vertices.Count;
    }
}
