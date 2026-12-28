using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Input;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Ui;
namespace UiPortableProbe;
/// <summary>
/// 出す場面 1 つ。画面の時間は、どの環境でも 1 フレームに 1/60 秒だけ進め、<paramref name="StopAt"/> で止める。止まった絵を、検査役が撮る。
/// </summary>
/// <param name="Look">見た目ファイルの名前。空なら、画面を開かない。</param>
/// <param name="SubmitAt">選んでいる項目を決めるフレーム。0 なら決めない。</param>
/// <param name="HasBack">3D の絵は環境ごとに違うので、不透明の絵で隠すか。</param>
internal readonly record struct ProbeScene(string Name,string Look,int StopAt,int SubmitAt=0,bool HasBack=true) {
    internal static readonly ProbeScene[]All=[
        new("standard","Standard",16,5),
        new("cut","Cut",12),
        new("motion","Motion",19),
        new("early","Scene",7),
        new("scene","Scene",28),
        new("turning","Scene",40,30),
        // 3D が動いている所。前の画面が閉じ終わるまで待ってから止める。検査役は、時間をあけて 2 枚撮る。
        new("moving","",36,0,false),
        // 3D を止めた画面を敷いている所。
        new("held","Standard",16,5,false),
        // 指で押す所。検査役が押した結果を、書き出し続ける。
        new("touch","Standard",16)
    ];
    /// <summary>Windows では自動で次へ進む。止まってから、この数のフレームを出す。</summary>
    internal const int WindowsHold=3;
}
/// <summary>場面の番号と、場面が始まってからのフレームの数。</summary>
public struct ProbeStage {
    public int Scene,Frame,Total;
    public bool WasPressed;
    public Entity?Screen,Back,Photo;
}
[InputActions]
public partial struct ProbeActions {
    [Mouse(MouseButton.Left)]
    public Button Next;
}
internal static class ProbeReport {
    /// <summary>ブラウザーは console、Android は logcat に出る。どこでも読めるように、英数字だけで書く。</summary>
    internal static void Write(string Line)=>Console.WriteLine("UIPROBE "+Line);
    internal static string Name(string?Text)=>Uri.EscapeDataString(Text??"");
}
/// <summary>場面を順に出す。ブラウザーと Android では、押すたびに次へ進む。</summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsBefore(typeof(UiScreenBegin))]
internal struct ProbeStageStep:ISystem {
    private const float Step=1f/60f;
    public void Update(ref ProbeStage Stage,ref UiInput Input,in ProbeActions Actions,ref State State){
        var IsPressed=Actions.Next.Held&&!Stage.WasPressed;
        Stage.WasPressed=Actions.Next.Held;
        if(Stage.Frame==0){
            State.World.CreateDeferred(new 文書());
            State.World.CreateDeferred(new 財布{ お金=1234 });
            State.World.CreateDeferred(new 道具{ 名前="薬",個数=4,並び=2 });
            State.World.CreateDeferred(new 道具{ 名前="鍵",個数=1,並び=1 });
            this.Begin(ref Stage,ref State);
        }
        var Now=ProbeScene.All[Stage.Scene];
        var IsLast=Stage.Scene+1==ProbeScene.All.Length;
        var IsOver=IsPressed&&Stage.Frame>Now.StopAt;
        if(OperatingSystem.IsWindows()){ IsOver=Stage.Frame>=Now.StopAt+ProbeScene.WindowsHold; }
        if(IsOver&&!IsLast){
            foreach(var Old in new[]{ Stage.Screen,Stage.Back,Stage.Photo }){
                if(Old is { }Entity){ State.World.DestroyDeferred(Entity,ref State); }
            }
            Stage.Scene++;
            Stage.Frame=0;
            this.Begin(ref Stage,ref State);
            Now=ProbeScene.All[Stage.Scene];
        }
        Stage.Frame++;
        Stage.Total++;
        Input=new(){ UsePointer=IsLast,Held=IsLast&&Actions.Next.Held,Submit=Stage.Frame==Now.SubmitAt };
        // 動いている 3D は、画面の時間とは別に進める（ProbeDriftMove）。
        State.FrameDeltaSeconds=0f;
        if(Stage.Frame<=Now.StopAt){ State.FrameDeltaSeconds=Step; }
        if(Stage.Frame==Now.StopAt+1){ ProbeReport.Write($"ready {Now.Name} {Stage.Total}"); }
    }
    private readonly void Begin(ref ProbeStage Stage,ref State State){
        var Now=ProbeScene.All[Stage.Scene];
        (Stage.Screen,Stage.Back,Stage.Photo)=(null,null,null);
        if(Now.HasBack){
            Stage.Back=State.World.CreateDeferred(new ScreenImage{ Image="Assets/Picture/Back.png",Width=1920f,Height=1080f,ColorR=1f,ColorG=1f,ColorB=1f,ColorA=1f,Visible=true });
            Stage.Photo=State.World.CreateDeferred(new ScreenImage{ Image="Assets/Picture/Photo.jpg",Anchor=ScreenAnchor.BottomLeft,Pivot=ScreenAnchor.BottomLeft,OffsetX=600f,OffsetY=-60f,ColorR=1f,ColorG=1f,ColorB=1f,ColorA=1f,Layer=1,Visible=true });
        }
        if(Now.Look.Length>0){ Stage.Screen=State.World.CreateDeferred(new UiScreen{ Screen="Assets/UI/Menu.cgeui",Look=$"Assets/UI/{Now.Look}.cgeuitheme",Open=true }); }
    }
}
/// <summary>選んでいる物が替わるたびに書き出す。</summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenWriteback))]
internal struct ProbeSelection:ISystem {
    private string?Last;
    public void Update(in UiScreen Screen){
        var Now=$"at {ProbeReport.Name(Screen.Path)}|{ProbeReport.Name(Screen.Selected)}";
        if(Now==this.Last){ return; }
        this.Last=Now;
        ProbeReport.Write(Now);
    }
}
/// <summary>奥で動き続ける物。ゲームが止まっている間も、描くフレームごとに動く。</summary>
public struct ProbeDrift {
    public int Frame;
}
[SystemPhase(SystemPhase.Presentation)]
internal struct ProbeDriftMove:ISystem {
    /// <summary>この数のフレームで、右の端まで行って戻る。</summary>
    private const int Turn=240;
    public void Update(ref ProbeDrift Drift,ref Transform Place){
        Drift.Frame++;
        var At=Math.Abs(Drift.Frame%Turn-Turn/2);
        Place.Position=Place.Position with { R=LogicalScalar.FromRatio(At*10,Turn/2)-LogicalScalar.FromRatio(5,1) };
    }
}
/// <summary>止まった時の三角形と、読めなかった物を書き出す。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(UiScreenDraw))]
internal struct ProbeVertices:ISystem {
    public void Update(in ProbeStage Stage,ScreenUi Ui,UiScreens Screens){
        var Now=ProbeScene.All[Stage.Scene];
        if(Stage.Scene==0&&Stage.Frame==2){ ProbeReport.Write("dice "+ProbeDice.Roll(Ui)); }
        if(Stage.Frame!=Now.StopAt+1){ return; }
        ProbeReport.Write($"problems {Now.Name} {Ui.Diagnostics.Count+Screens.Diagnostics.Count}");
        if(Now.Look.Length==0){ return; }
        var Vertices=Ui.Mesh.Vertices.ToArray();
        ulong Batches=0UL;
        foreach(var Batch in Ui.Mesh.Batches){ Batches=Batches*1000003UL+(ulong)Batch.Shading*7UL+(ulong)Batch.FirstVertex*31UL+(ulong)Batch.VertexCount; }
        // 違った時に場所が分かるように、16 に分けた指紋も出す。
        var Part=Math.Max(1,(Vertices.Length+15)/16);
        ProbeReport.Write($"mesh {Now.Name} {Vertices.Length} {Ui.Mesh.Batches.Count} {ScreenUi.Fingerprint(Vertices):x16} {Batches:x16} {string.Join(",",Vertices.Chunk(Part).Select(static Some=>((uint)ScreenUi.Fingerprint(Some)).ToString("x8",CultureInfo.InvariantCulture)))}");
    }
}
/// <summary>乱数の検査を、動いている環境の中で行う。</summary>
internal static class ProbeDice {
    /// <summary>答えの数、全部の答えの指紋、作り直して違った数、部品を 1 つ足して変わった数、範囲の外に出た数、違う傾きの数。</summary>
    internal static string Roll(ScreenUi Ui){
        var Measure=new UiScreenMeasure(Ui);
        var (Plain,Longer)=(Menu(false),Menu(true));
        var Bytes=new List<byte>();
        var (Count,Redone,Changed,Outside)=(0,0,0,0);
        var Tilts=new HashSet<float>();
        for(var Turn=0;Turn<40;Turn++){
            var Clock=new UiClock(Turn*50_000L,Turn%5);
            var First=Answers(Plain,Clock,Measure);
            var Again=Answers(Plain,Clock,Measure);
            var Added=Answers(Longer,Clock,Measure);
            for(var Index=0;Index<First.Count;Index++){
                Count++;
                if(!Same(First[Index],Again[Index])){ Redone++; }
                if(!Same(First[Index],Added[Index])){ Changed++; }
                foreach(var Value in First[Index]){ Bytes.AddRange(BitConverter.GetBytes(BitConverter.SingleToInt32Bits(Value))); }
                Tilts.Add(First[Index][0]);
                if(First[Index][0] is <-9f or >9f||First[Index][1] is <0.8f or >1.2f){ Outside++; }
            }
        }
        var Vertices=MemoryMarshal.Cast<byte,RenderScreenVertex>(CollectionsMarshal.AsSpan(Bytes)[..(Bytes.Count/32*32)]);
        return $"{Count} {ScreenUi.Fingerprint(Vertices):x16} {Redone} {Changed} {Outside} {Tilts.Count}";
    }
    private static bool Same(float[]Left,float[]Right)=>Left.AsSpan().SequenceEqual(Right);
    private static UiMenu Menu(bool IsLonger){
        var Rows=string.Join(",",Enumerable.Range(0,12).Select(static Index=>$$"""{"kind":"item","name":"row{{Index}}","text":"道具その{{Index}}","action":"押す"}"""));
        if(IsLonger){ Rows+=""",{"kind":"item","name":"added","text":"足した行","action":"押す"}"""; }
        var Problems=new UiProblems();
        var Screen=UiScreenDocument.Read(System.Text.Encoding.UTF8.GetBytes($$"""{"schema":"cge-ui/1","kind":"screen","name":"画面","children":[{"kind":"menu","name":"外","children":[{{Rows}}]}]}"""),"dice.cgeui",Problems);
        var Look=UiLook.Read(System.Text.Encoding.UTF8.GetBytes("""{"schema":"cge-ui-theme/2","seed":5,"rules":{"menu":{"place":"top-left"},"item":{"size":20,"font":"Assets/Fonts/NotoSansJP.cgefont","opacity":{"random":[0.1,0.9],"every":0.08},"color":{"pick":["#FF0000","#00FF00","#0000FF"],"every":"open"},"label":{"letters":{"tilt":{"random":[-9,9],"every":0.08},"scale":{"random":[0.8,1.2]}}}}}}"""),"dice.cgeuitheme",static _=>null,Problems);
        if(Screen is null||Look is null){ throw new InvalidOperationException(string.Join("\n",Problems.Items)); }
        return new(Screen,Look);
    }
    /// <summary>字ごとに、傾き、大きさ、行の色 3 つと濃さ。</summary>
    private static List<float[]>Answers(UiMenu Menu,UiClock Clock,IUiMeasure Measure){
        var At=Menu.Settle(default);
        var Draws=new List<UiDraw>();
        UiMenuPainter.Paint(Menu,At,UiMenuLayout.Create(Menu,At,new Vector2(1920f,1080f),Measure),"","",Measure,Draws,Clock);
        return [.. Draws.Where(static Draw=>Draw.Kind==UiDrawKind.Text).SelectMany(static Draw=>Draw.Letters!.Select(Letter=>new[]{ Letter.Tilt,Letter.Scale,Draw.Color.X,Draw.Color.Y,Draw.Color.Z,Draw.Color.W }))];
    }
}
