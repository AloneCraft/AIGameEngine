using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Ui;
namespace UiMenuProbe;
/// <summary>
/// 環境変数 <c>UI_SCENE</c> で、画面全体の飾りと止めた画面を調べる。<c>UI_PROBE</c> は使わない。
/// <c>cut</c> は、<c>Assets/場面</c> の見た目で 3 フレーム目に開き、40 で「ファイル」を開く。
/// <c>hold</c> は、標準の見た目で 63 フレーム目に開き、72 で閉じる。奥の赤い箱は、止めている間も右へ進み続ける。
/// </summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(ProbeMotions))]
[RunsBefore(typeof(UiScreenBegin))]
internal struct ProbeScenes:ISystem {
    internal static readonly string Mode=Environment.GetEnvironmentVariable("UI_SCENE")??string.Empty;
    private const int OpenAt=3,SubmitAt=40,HoldAt=63,CloseAt=72;
    public void Update(in ProbeMenu Probe,ref UiInput Input,ref UiScreen Screen){
        if(Mode.Length==0){ return; }
        if(Mode=="cut"){
            Screen.Look="Assets/場面/切り抜き場面.cgeuitheme";
            Screen.Open=Probe.Frame>=OpenAt;
        }else{
            Screen.Open=Probe.Frame is >=HoldAt and <CloseAt;
        }
        Input=new(){ Submit=Mode=="cut"&&Probe.Frame==SubmitAt };
    }
}
/// <summary>ゲームが止まっていても動き続ける物。髪や粒子の代わり。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct ProbeSpin:ISystem {
    public void Update(ref PrimitiveMaterial Material,ref Transform Place){
        if(ProbeScenes.Mode!="hold"||Material.ColorR<0.8f){ return; }
        Place.Position=Place.Position with { R=Place.Position.R+LogicalScalar.FromRatio(1,60) };
    }
}
/// <summary>場面のある画面を作り直す時間と、読めなかった物の数を書き出す。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct ProbeScenesReport:ISystem {
    public void Update(in ProbeMenu Probe,in UiScreen Screen,ScreenUi Ui){
        if(Probe.Frame!=38||ProbeScenes.Mode!="cut"){ return; }
        using var Output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false));
        Output.WriteLine($"SCENE problems {Ui.Diagnostics.Count}");
        foreach(var Line in Ui.Diagnostics){ Output.WriteLine(Line); }
        if(Environment.GetEnvironmentVariable("UI_SCENE_COST") is null){ return; }
        Output.WriteLine("SCENE cost "+Measure(Ui,Screen));
    }
    /// <summary>開閉と、メニューの切り替えを繰り返す。</summary>
    private static string Measure(ScreenUi Ui,in UiScreen Shown){
        var Problems=new UiProblems();
        var Screen=UiScreenDocument.Read(Read(Shown.Screen),Shown.Screen,Problems);
        var Look=UiLook.Read(Read(Shown.Look),Shown.Look,static Path=>Read(Path),Problems);
        var Menu=new UiMenu(Screen!,Look!);
        var Ruler=new UiScreenMeasure(Ui);
        UiMenuState[]Places=[Menu.Settle(default),Menu.Settle(new("ファイル",""))];
        var Layouts=Array.ConvertAll(Places,At=>UiMenuLayout.Create(Menu,At,new Vector2(1920f,1080f),Ruler));
        var Draws=new List<UiDraw>();
        var Times=new List<long>();
        var Motion=new UiMotion();
        var Most=0;
        for(var Index=0;Index<2400;Index++){
            if(Index%120==90){ Motion.Close(); }
            if(Index%120==0){ Motion.Open(); }
            var Now=Index%120/30%2;
            var Start=Stopwatch.GetTimestamp();
            Draws.Clear();
            UiMenuPainter.Paint(Menu,Places[Now],Layouts[Now],"","",Ruler,Draws,new(Index*16667L,0),Motion);
            Ui.Mesh.Build([new UiMeshSource("画面",Draws)],1f,Vector2.Zero);
            Times.Add(Stopwatch.GetTimestamp()-Start);
            Most=Math.Max(Most,Draws.Count);
        }
        // 最初の方は、まだ速い機械語へ直している途中なので使わない。
        var Settled=Times.Skip(1600).Order().ToArray();
        return (Settled[Settled.Length*9/10]*1000f/Stopwatch.Frequency).ToString("F4",CultureInfo.InvariantCulture)+" "+Most;
    }
    private static byte[]Read(string Name)=>File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,Name));
}
