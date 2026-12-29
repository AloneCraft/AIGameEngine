using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Ui;
namespace UiMenuProbe;
// 画面ファイル「メニュー」が使う型と知らせ。
public struct 文書 {
    public bool 窓を増やせる;
}
public struct 道具() {
    public string 名前="";
    public int 個数,並び;
}
public struct 財布 {
    public int お金;
}
internal readonly record struct メニューを閉じる:IEvent;
internal readonly record struct 新しく作る:IEvent;
internal readonly record struct 別の窓で開く:IEvent;
internal readonly record struct 上書き保存する:IEvent;
internal readonly record struct 文字コードで開き直す(int 番号):IEvent;
internal readonly record struct 道具を使う(Entity 道具):IEvent;
internal readonly record struct 設定を開く:IEvent;
/// <summary>時期を書かない、普通の受け手。道具は、使うと 1 つ減る。</summary>
internal struct MenuEvents:ISystem {
    private int Count;
    public void Update(in メニューを閉じる Event)=>this.Count++;
    public void Update(in 新しく作る Event)=>this.Count++;
    public void Update(in 別の窓で開く Event)=>this.Count++;
    public void Update(in 上書き保存する Event)=>this.Count++;
    public void Update(in 文字コードで開き直す Event)=>this.Count++;
    public void Update(in 設定を開く Event)=>this.Count++;
    public void Update(in 道具を使う Event,ref State State){
        if(!State.World.TryGetComponent(Event.道具,out 道具 Tool)){ return; }
        State.World.TrySetComponent(Event.道具,Tool with { 個数=Tool.個数-1 });
    }
}
/// <summary>
/// 環境変数 <c>UI_BINDING</c> で調べ方を選ぶ。無ければ、画面が読む値を 1 つずつ置くだけ。
/// <c>bound</c> は、道具の行を選び、値と並びを変えてから使う。<c>plain</c> は、使い終わった後と同じ字を直接書いた画面で、同じ行を選ぶ。
/// </summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(ProbeMenuInput))]
[RunsBefore(typeof(UiScreenBegin))]
internal struct ProbeBindingInput:ISystem {
    internal static readonly string Mode=Environment.GetEnvironmentVariable("UI_BINDING")??string.Empty;
    private const int RightAt=6,OpenAt=9,DownAt=12,UseAt=15;
    public void Update(in ProbeMenu Probe,ref UiInput Input,ref UiScreen Screen,ref State State){
        if(Probe.Frame==1){
            State.World.CreateDeferred(new 文書());
            State.World.CreateDeferred(new 財布{ お金=5 });
            if(Mode=="bound"){
                // 番号の順と、並びの順を違える。
                State.World.CreateDeferred(new 道具{ 名前="薬",個数=4,並び=2 });
                State.World.CreateDeferred(new 道具{ 名前="鍵",個数=1,並び=3 });
                State.World.CreateDeferred(new 道具{ 名前="縄",個数=12,並び=9 });
            }
        }
        if(Mode=="plain"){ Screen.Screen="Assets/結び付け/直書き.cgeui"; }
        if(Mode.Length==0){ return; }
        Input=new(){ UsePointer=false,Submit=Probe.Frame==OpenAt||(Probe.Frame==UseAt&&Mode=="bound") };
        if(Probe.Frame==RightAt){ Input.MoveX=1f; }
        // 「bound」では、選んだ道具が並べ替えで 2 行目へ移る。動かさなくても、同じ道具が選ばれたままになる。
        if(Probe.Frame==DownAt&&Mode=="plain"){ Input.MoveY=1f; }
    }
}
/// <summary>画面を開いている間に、値と並びを変える。</summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(ProbeMenuInput))]
[RunsBefore(typeof(UiScreenBegin))]
internal struct ProbeBindingChange:ISystem {
    private int Frame;
    public void Update(in ProbeMenu Probe)=>this.Frame=Probe.Frame;
    public void Update(ref 財布 Purse){
        if(this.Frame==10&&ProbeBindingInput.Mode=="bound"){ Purse.お金=1234; }
    }
    public void Update(ref 道具 Tool){
        if(this.Frame==10&&Tool.名前=="縄"){ Tool.並び=1; }
    }
}
/// <summary>
/// <c>UI_VERTICES</c> のファイルへ、頂点の場所と色を書く。Studio の絵を撮る道具（<c>tools/UiPreview</c>）と同じかを調べるため。
/// </summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(UiScreenDraw))]
[RunsBefore(typeof(ScreenTextCollect))]
internal struct ProbeVertices:ISystem {
    private const int DumpAt=60;
    public void Update(in ProbeMenu Probe,in UiScreen Screen,ScreenUi Ui){
        var File_=Environment.GetEnvironmentVariable("UI_VERTICES");
        if(File_ is null||Probe.Frame!=DumpAt){ return; }
        File.WriteAllLines(File_,Ui.Mesh.Vertices.Select(static Vertex=>string.Create(CultureInfo.InvariantCulture,
            $"{Vertex.Position.X:R} {Vertex.Position.Y:R} {Vertex.Color.X:R} {Vertex.Color.Y:R} {Vertex.Color.Z:R} {Vertex.Color.W:R}")));
        using var Output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false));
        Output.WriteLine($"VERTICES\t{Screen.Path}\t{Screen.Selected}");
    }
}
[SystemPhase(SystemPhase.Presentation)]
internal struct ProbeBindingReport:ISystem {
    public void Update(in ProbeMenu Probe,in UiScreen Screen,UiScreens Screens){
        if(Probe.Frame!=20||ProbeBindingInput.Mode.Length==0){ return; }
        using var Output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false));
        Output.WriteLine($"BINDING at {Screen.Path}|{Screen.Selected}|{Screen.SelectedIndex} problems {Screens.Diagnostics.Count}");
        foreach(var Line in Screens.Diagnostics){ Output.WriteLine(Line); }
    }
}
/// <summary>
/// 値を結び付けた 100 行の画面を開いている時の、1 フレームの時間。実際のゲームと同じ口を通し、入力を調べる時と描く時の 2 回、集めて読み直す。
/// <c>UI_PROBE=never</c> と一緒に使う。
/// </summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct ProbeBindingCost:ISystem {
    public void Update(in ProbeMenu Probe,ScreenUi Ui){
        if(ProbeBindingInput.Mode!="cost"||Probe.Frame!=5){ return; }
        var Tools=Enumerable.Range(0,100).Select(static Index=>new 道具{ 名前="道具その"+Index,個数=Index,並び=Index*37%100 }).ToArray();
        var Owner=new Entity(1000);
        var Screens=new UiScreens();
        var Measure=new UiScreenMeasure(Ui);
        var Draws=new List<UiDraw>();
        var Times=new List<(long Input,long Draw)>();
        var Visible=0;
        UiMenuLayout?Last=null;
        void Collect(in UiScreen Screen){
            Screens.Add(Owner,in Screen);
            for(var Row=0;Row<Tools.Length;Row++){ Screens.Keep("道具",new Entity(Row),in Tools[Row]); }
        }
        for(var Index=0;Index<2400;Index++){
            // 毎回、値と選んでいる行が変わる。前の結果を使い回せるだけの速さにしない。
            Tools[Index%100].個数=Index;
            var Screen=new UiScreen{ Screen="Assets/結び付け/百行.cgeui",Look="Assets/結び付け/百行.cgeuitheme",Open=true,Selected="行",Row=new Entity(Index%100) };
            var Start=Stopwatch.GetTimestamp();
            Screens.Begin(0f);
            Screens.Set(new UiInput{ UsePointer=true });
            Screens.Pointer=new Vector2(100f,500f);
            Collect(in Screen);
            Screens.Solve(1f/60f);
            Screens.Write(Owner,ref Screen);
            var Middle=Stopwatch.GetTimestamp();
            Draws.Clear();
            Collect(in Screen);
            foreach(var (Entity,Shown,View) in Screens.Take()){
                var Menu=View.Refresh()??throw new InvalidOperationException(string.Join("\n",Screens.Diagnostics));
                var At=Menu.Settle(UiScreens.StateOf(in Shown),Shown.SelectedIndex);
                var (Hovered,Pressed)=Screens.TouchedIn(Entity);
                var Layout=View.Arrange(Menu,At,new Vector2(1920f,1080f),Measure);
                UiMenuPainter.Paint(Menu,At,Layout,Hovered,Pressed,Measure,Draws);
                Last=Layout;
            }
            Times.Add((Middle-Start,Stopwatch.GetTimestamp()-Middle));
            Visible=Enumerable.Range(0,100).Count(Row=>Last!.Row($"行:{Row}.1") is not null);
        }
        string Middlemost(Func<(long Input,long Draw),long>Pick){
            var Settled=Times.Skip(1600).Select(Pick).Order().ToArray();
            return (Settled[Settled.Length/2]*1000f/Stopwatch.Frequency).ToString("F4",CultureInfo.InvariantCulture);
        }
        Console.WriteLine($"BINDING cost {Middlemost(static Time=>Time.Input+Time.Draw)} {Draws.Count} {Visible} {Middlemost(static Time=>Time.Input)} {Middlemost(static Time=>Time.Draw)}");
    }
}
