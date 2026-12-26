using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Ui;
namespace UiMenuProbe;
/// <summary>調べるメニューの印と、流したフレームの数。</summary>
public struct ProbeMenu {
    public int Frame;
}
/// <summary>
/// 環境変数 <c>UI_PROBE</c> で調べ方を選ぶ。無ければメニューを開くだけ。
/// <c>never</c> は開かない。<c>open</c> は「ファイル」の一覧を開いて 1 つ下を選ぶ。<c>closed</c> は、同じ操作の後で閉じる。<c>pointer</c> は、自動操作のカーソルで押して離す。<c>cost</c> は、100 行の一覧を作り直す時間を書き出す。
/// </summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsBefore(typeof(UiScreenBegin))]
internal struct ProbeMenuInput:ISystem {
    private static readonly string Mode=Environment.GetEnvironmentVariable("UI_PROBE")??string.Empty;
    private const int OpenAt=3,SubmitAt=6,DownAt=9,CloseAt=15;
    public void Update(ref ProbeMenu Probe,ref UiInput Input,ref UiScreen Screen){
        Probe.Frame++;
        if(Mode is "never" or "cost"){ return; }
        if(Probe.Frame==OpenAt){ Screen.Open=true; }
        if(Mode=="pointer"){
            Input=new(){ Held=Probe.Frame is 8 or 9 };
            return;
        }
        if(Mode=="closed"&&Probe.Frame==CloseAt){ Screen.Open=false; }
        Input=new(){ UsePointer=false,Submit=Mode.Length>0&&Probe.Frame==SubmitAt };
        if(Mode.Length>0&&Probe.Frame==DownAt){ Input.MoveY=1f; }
    }
}
/// <summary>動かした結果を書き出す。</summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenWriteback))]
internal struct ProbeMenuReport:ISystem {
    public void Update(in ProbeMenu Probe,in UiScreen Screen,UiScreens Screens){
        if(Probe.Frame!=12){ return; }
        // Console は、日本語の Windows では UTF-8 で書かない。検査役が読めるように、形式を決めて書く。
        using var Output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false));
        Output.WriteLine($"PROBE at {Screen.Path}|{Screen.Selected}");
        Output.WriteLine($"PROBE problems {Screens.Diagnostics.Count}");
        foreach(var Line in Screens.Diagnostics){ Output.WriteLine(Line); }
    }
}
/// <summary>100 行の一覧を、本物の字体で測りながら作り直す時間。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct ProbeMenuCost:ISystem {
    private static readonly bool Active=Environment.GetEnvironmentVariable("UI_PROBE")=="cost";
    public void Update(in ProbeMenu Probe,ScreenUi Ui){
        if(!Active||Probe.Frame!=5){ return; }
        var Problems=new UiProblems();
        var Rows=string.Join(",",Enumerable.Range(0,100).Select(static Index=>$$"""{"kind":"item","name":"行{{Index}}","text":"道具その{{Index}}","help":"使うと元気が出る","value":{{Index}},"action":"使う"}"""));
        var Screen=UiScreenDocument.Read(Encoding.UTF8.GetBytes($$"""{"schema":"cge-ui/1","kind":"screen","name":"画面","children":[{"kind":"menu","name":"外","children":[{{Rows}}]}]}"""),"画面.cgeui",Problems);
        // 100 行が全部見えるように、行を低くする。
        var Look=UiLook.Read(Encoding.UTF8.GetBytes("""{"schema":"cge-ui-theme/2","rules":{"menu":{"width":600,"padding":4,"fill":"#F9F9F9"},"item":{"height":10,"size":8,"font":"Assets/Fonts/NotoSansJP.cgefont","color":"#1A1A1A","parts":["label","value"],"label":{"grow":1}},"item:selected":{"fill":"#CCE4F7"}}}"""),"見た目.cgeuitheme",static _=>null,Problems);
        if(Screen is null||Look is null||Problems.HasErrors){ throw new InvalidOperationException(string.Join("\n",Problems.Items)); }
        var Menu=new UiMenu(Screen,Look);
        var Measure=new UiScreenMeasure(Ui);
        var Draws=new List<UiDraw>();
        var Times=new List<long>();
        var Visible=0;
        for(var Index=0;Index<2400;Index++){
            var Start=Stopwatch.GetTimestamp();
            Draws.Clear();
            UiMenuLayout?Layout=null;
            try{
                var At=Menu.Settle(new("","行"+Index%100));
                Layout=UiMenuLayout.Create(Menu,At,new Vector2(1920f,1080f),Measure);
                UiMenuPainter.Paint(Menu,At,Layout,"","",Measure,Draws);
            }catch(NotImplementedException){
                // 中身が無い時は、「1 行も見えない」という結果にする。
            }
            Times.Add(Stopwatch.GetTimestamp()-Start);
            Visible=Enumerable.Range(0,100).Count(Row=>Layout?.Row("行"+Row) is not null);
        }
        // 最初の方は、まだ速い機械語へ直している途中なので使わない。1 コアで測ると、約 1600 回まで速くなり続けた（2026-12-25）。
        var Settled=Times.Skip(1600).Order().ToArray();
        Console.WriteLine("PROBE cost "+(Settled[Settled.Length/2]*1000f/Stopwatch.Frequency).ToString("F4",CultureInfo.InvariantCulture)+" "+Draws.Count+" "+Visible);
    }
}
