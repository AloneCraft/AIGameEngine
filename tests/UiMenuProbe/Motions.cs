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
/// 環境変数 <c>UI_MOTION</c> に見た目ファイルの名前を書くと、<c>Assets/動き</c> のその見た目で、時間を進めながら画面を出す。<c>UI_PROBE</c> と一緒に使う。
/// 自動操作では 1 フレームがいつも 1/60 秒なので、動きの途中の絵も毎回同じになる。<c>UI_MOTION_LESS=1</c> は「動きを減らす」。
/// </summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(ProbeShapes))]
[RunsBefore(typeof(UiScreenBegin))]
internal struct ProbeMotions:ISystem {
    internal static readonly string Mode=Environment.GetEnvironmentVariable("UI_MOTION")??string.Empty;
    private static readonly bool IsLess=Environment.GetEnvironmentVariable("UI_MOTION_LESS")=="1";
    public void Update(in ProbeMenu Probe,ref UiScreen Screen,UiScreens Screens){
        if(Mode.Length==0){ return; }
        Screen.Look=$"Assets/動き/{Mode}.cgeuitheme";
        Screens.ReducesMotion=IsLess;
    }
}
/// <summary>鳴らした音の数と、動いている間に描く物を作り直す時間を書き出す。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct ProbeMotionsReport:ISystem {
    private const int ReportAt=40;
    public void Update(in ProbeMenu Probe,in UiScreen Screen,ScreenUi Ui,Audio Audio){
        if(Probe.Frame!=ReportAt||ProbeMotions.Mode.Length==0){ return; }
        using var Output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false));
        Output.WriteLine($"MOTION {Screen.Path}|{Screen.Selected} sounds {Audio.FlushedRequests+Audio.DroppedRequests} problems {Ui.Diagnostics.Count}");
        foreach(var Line in Ui.Diagnostics){ Output.WriteLine(Line); }
        if(Environment.GetEnvironmentVariable("UI_MOTION_COST") is null){ return; }
        Output.WriteLine("MOTION cost "+Measure(Ui));
    }
    /// <summary>100 行が全部、いつも動いている一覧。開き終わったら閉じ、閉じ終わったら開く。</summary>
    private static string Measure(ScreenUi Ui){
        var Rows=string.Join(",",Enumerable.Range(0,100).Select(static Index=>$$"""{"kind":"item","name":"行{{Index}}","text":"道具その{{Index}}","value":{{Index}},"action":"使う"}"""));
        var Problems=new UiProblems();
        var Screen=UiScreenDocument.Read(Encoding.UTF8.GetBytes($$"""{"schema":"cge-ui/1","kind":"screen","name":"画面","children":[{"kind":"menu","name":"外","children":[{{Rows}}]}]}"""),"画面.cgeui",Problems);
        var Look=UiLook.Read(Encoding.UTF8.GetBytes("""{"schema":"cge-ui-theme/2","rules":{"menu":{"width":600,"padding":4,"fill":"#F9F9F9"},"item":{"height":10,"size":8,"font":"Assets/Fonts/NotoSansJP.cgefont","color":"#1A1A1A","parts":["label","value"],"label":{"grow":1}},"item:selected":{"fill":"#CCE4F7","motion":{"time":0.1}},"item:closed":{"shift":[60,0],"opacity":0,"motion":{"time":0.2,"each":0.01,"ease":"out"}}}}"""),"見た目.cgeuitheme",static _=>null,Problems);
        var Menu=new UiMenu(Screen!,Look!);
        var Ruler=new UiScreenMeasure(Ui);
        var At=Menu.Settle(new("","行3"));
        var Layout=UiMenuLayout.Create(Menu,At,new Vector2(1920f,1080f),Ruler);
        var Draws=new List<UiDraw>();
        var Times=new List<long>();
        var Motion=new UiMotion();
        var Most=0;
        for(var Index=0;Index<2400;Index++){
            // 全部が出そろうのは 1.2 秒。0.8 秒ごとに向きを変えるので、いつもどこかの行が動いている。
            if(Index%96==48){ Motion.Close(); }
            if(Index%96==0){ Motion.Open(); }
            var Start=Stopwatch.GetTimestamp();
            Draws.Clear();
            UiMenuPainter.Paint(Menu,At,Layout,"","",Ruler,Draws,new(Index*16667L,0),Motion);
            Ui.Mesh.Build([new UiMeshSource("画面",Draws)],1f,Vector2.Zero);
            Times.Add(Stopwatch.GetTimestamp()-Start);
            Most=Math.Max(Most,Draws.Count);
        }
        // 最初の方は、まだ速い機械語へ直している途中なので使わない。動きの山を見落とさないように、遅い方から 1 割の所を取る。
        var Settled=Times.Skip(1600).Order().ToArray();
        return (Settled[Settled.Length*9/10]*1000f/Stopwatch.Frequency).ToString("F4",CultureInfo.InvariantCulture)+" "+Most;
    }
}
