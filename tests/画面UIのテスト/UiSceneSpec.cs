using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Tests;
/// <summary>
/// 画面全体の飾り、切り抜き、メニューごとの姿、連番の絵、後ろの画面の染め方、止めた画面の描く順。
/// 正しい答えは、設計書「見た目ファイル」と「動きと乱数」の決まりから、手で計算した場所と色。
/// 開き始めた最初のフレームは 0 秒、メニューが替わった最初のフレームは 1 フレーム分進んだ所とする。絵は 64×32 と測る。
/// </summary>
public sealed class UiSceneSpec{
    private const float Tick=UiMotionRig.Tick;
    private const string Square="""[[100,100],[300,100],[300,200],[100,200]]""";
    private static void Near(float Expected,float?Actual,float Most=0.02f){
        Assert.NotNull(Actual);
        Assert.InRange(Actual.Value,Expected-Most,Expected+Most);
    }
    private static void Near(Vector2 Expected,Vector2 Actual,float Most=0.02f){
        Near(Expected.X,Actual.X,Most);
        Near(Expected.Y,Actual.Y,Most);
    }
    private static UiMenu Menu(string Scene,string Views="{}",string Rules="",string Backdrop="{}")=>new(Samples.Screen(UiMotionRig.Three),
        Samples.Look($$"""{"schema":"cge-ui-theme/2","scene":{{Scene}},"views":{{Views}},"backdrop":{{Backdrop}},"rules":{"menu":{},"item":{"height":40,"width":200,"fill":"#FFFFFF"}{{Rules}} } }"""));
    private static UiMotionRig Rig(string Scene,string Views="{}",string Rules="",bool IsStill=false)=>new(Menu(Scene,Views,Rules),IsStill);
    /// <summary>動きの控えを渡さずに描いた、止まった絵。</summary>
    private static List<UiDraw>Still(UiMenu Menu,UiMenuState At=default){
        var Settled=Menu.Settle(At);
        var Result=new List<UiDraw>();
        UiMenuPainter.Paint(Menu,Settled,UiMenuLayout.Create(Menu,Settled,UiShapeSamples.Wide,UiMenuSamples.Measure),"","",UiMenuSamples.Measure,Result);
        return Result;
    }
    private static UiDraw One(IEnumerable<UiDraw>Draws,string Name)=>Assert.Single(Draws,Draw=>Draw.Part==Name);
    private static Vector2 Put(UiDraw Draw,Vector2 Point)=>Vector2.Transform(Point,Draw.Turn??Matrix3x2.Identity);
    /// <summary>絵なら左上、形なら最初の角の、画面での場所。</summary>
    private static Vector2 PlaceOf(UiDraw Draw)=>Put(Draw,Draw.Points?[0]??Draw.Place);

    // ---- 場面の飾り ----

    [Fact,Trait("Category","Unit")]
    public void 場面の飾りは一番奥と一番手前に番号の順で描く(){
        var Draws=Still(Menu($$"""{"手前":{"points":{{Square}},"layer":"front"},"奥2":{"points":{{Square}},"order":2},"奥1":{"points":{{Square}},"order":1} }"""));
        Assert.Equal(["奥1","奥2"],Draws.Take(2).Select(static Draw=>Draw.Part));
        Assert.Equal("手前",Draws[^1].Part);
        Assert.Contains(Draws,static Draw=>Draw.Part=="甲");
        Assert.All(Draws.Where(static Draw=>Draw.Part[0]is '奥' or '手'),static Draw=>Assert.Equal(UiRank.Decor,Draw.Rank));
    }
    [Fact,Trait("Category","Unit")]
    public void 場面の絵は置き場所に合わせ形は置き場所からの長さで描く(){
        var Draws=Still(Menu($$"""{"中":{"source":"Assets/絵.png","place":"center"},"右下":{"source":"Assets/絵.png","place":"bottom-right","order":1},"形":{"points":{{Square}},"place":"top-right","order":2,"fill":"#FF0000","shift":[-400,10]} }"""));
        Near(new(960f-32f,540f-16f),PlaceOf(One(Draws,"中")));
        Near(new(1920f-64f,1080f-32f),PlaceOf(One(Draws,"右下")));
        Near(new(1920f+100f-400f,110f),PlaceOf(One(Draws,"形")));
        Assert.Equal(new Vector4(1f,0f,0f,1f),One(Draws,"形").Color);
    }
    [Fact,Trait("Category","Unit")]
    public void 傾きと大きさの中心は絵の中央か形を囲む四角の中央(){
        var Draws=Still(Menu($$"""{"絵":{"source":"Assets/絵.png","shift":[100,0],"scale":2,"tilt":90},"形":{"points":{{Square}},"scale":2,"order":1} }"""));
        // 絵の中央は (32,16)。右へ 90 度回すと、左上の角は右上へ来る。
        Near(new(132f+32f,16f-64f),PlaceOf(One(Draws,"絵")));
        // 形の中央は (200,150)。
        Near(new(0f,50f),PlaceOf(One(Draws,"形")));
    }
    [Fact,Trait("Category","Unit")]
    public void 場面の飾りがあっても部品の並びと押せる場所は同じ(){
        var (With,Without)=(Menu($$"""{"形":{"points":{{Square}} } }"""),Menu("{}"));
        var At=With.Settle(default);
        Assert.Equal(Without.Settle(default),At);
        var Layouts=new[]{With,Without}.Select(Menu=>UiMenuLayout.Create(Menu,At,UiShapeSamples.Wide,UiMenuSamples.Measure)).ToArray();
        for(var X=5f;X<400f;X+=10f){
            for(var Y=5f;Y<400f;Y+=10f){ Assert.Equal(Layouts[1].HitAt(new(X,Y)).Box?.Node?.Key,Layouts[0].HitAt(new(X,Y)).Box?.Node?.Key); }
        }
        Assert.Equal(Still(Without).Count+1,Still(With).Count);
    }

    // ---- 切り抜き ----

    [Fact,Trait("Category","Unit")]
    public void 切り抜きは飾り自身と中の飾りにだけ掛かる(){
        var Draws=Still(Menu($$"""{"窓":{"source":"Assets/絵.png","clip":{{Square}},"shift":[50,0],"opacity":0.5,"children":{"中":{"source":"Assets/絵.png","shift":[10,20],"opacity":0.5} } },"外":{"points":{{Square}},"order":1} }"""));
        var (Window,Inside,Outside)=(One(Draws,"窓"),One(Draws,"中"),One(Draws,"外"));
        Assert.Null(Outside.Clips);
        Near(new(50f,0f),PlaceOf(Window));
        // 中の飾りは、入れた飾りのずれと濃さも受け継ぐ。切り抜く形は、入れた飾りと一緒に動く。
        Near(new(60f,20f),PlaceOf(Inside));
        Near(0.5f,Window.Color.W);
        Near(0.25f,Inside.Color.W);
        foreach(var Draw in new[]{Window,Inside}){
            var Hole=Assert.Single(Draw.Clips!);
            Near(new(150f,100f),Hole[0]);
            Near(new(350f,200f),Hole[2]);
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 二重の切り抜きは両方の中だけを残す(){
        var Draws=Still(Menu("""{"外":{"clip":[[0,0],[100,0],[100,100],[0,100]],"children":{"内":{"clip":[[50,0],[200,0],[200,100],[50,100]],"children":{"面":{"points":[[0,0],[400,0],[400,400],[0,400]],"fill":"#FFFFFF"}}}}}}"""));
        var Face=One(Draws,"面");
        Assert.Equal(2,Face.Clips!.Count);
        // 残るのは横 50、縦 100。縁のなめらかにする分だけ、少しずれる。
        Assert.InRange(UiShapeSamples.Coverage(UiShapeSamples.Mesh(Face)),4700f,5300f);
    }
    [Fact,Trait("Category","Unit")]
    public void 部品の飾りの切り抜きは部品の幅と高さを1とする(){
        var Rules=""","item:selected":{"decor":{"窓":{"points":[[-1,-1],[2,-1],[2,2],[-1,2]],"fill":"#00FF00","clip":[[0,0],[0.5,0],[0.5,1],[0,1]],"children":{"中":{"points":[[0,0],[1,0],[1,1],[0,1]],"fill":"#0000FF"}}}}}""";
        var Menu=UiSceneSpec.Menu("{}",Rules:Rules);
        var Row=UiMenuLayout.Create(Menu,Menu.Settle(default),UiShapeSamples.Wide,UiMenuSamples.Measure).Row("甲")!;
        var Decors=Still(Menu).Where(static Draw=>Draw.Part=="甲"&&Draw.Rank==UiRank.Decor).ToArray();
        Assert.Equal([new Vector4(0f,1f,0f,1f),new Vector4(0f,0f,1f,1f)],Decors.Select(static Draw=>Draw.Color));
        foreach(var Draw in Decors){
            var Hole=Assert.Single(Draw.Clips!);
            Near(Row.Place,Hole[0]);
            Near(Row.Place+new Vector2(100f,40f),Hole[2]);
            Assert.InRange(UiShapeSamples.Coverage(UiShapeSamples.Mesh(Draw)),3800f,4200f);
        }
        // 字と面は切り抜かない。
        Assert.All(Still(Menu).Where(static Draw=>Draw.Rank!=UiRank.Decor),static Draw=>Assert.Null(Draw.Clips));
    }

    // ---- 開閉 ----

    [Fact,Trait("Category","Unit")]
    public void 切り口だけが走り中の絵は止まって見える(){
        var Rig=UiSceneSpec.Rig("""{"切り口":{"clip":[[1000,0],[1920,0],[1920,1080],[1000,1080]],"closed":{"shift":[900,0]},"motion":{"time":0.2},"children":{"柄":{"source":"Assets/絵.png","shift":[1200,40],"closed":{"shift":[300,40]},"motion":{"time":0.2}}}}}""");
        var Opening=new List<(float Hole,float Picture)>();
        for(var Index=0;Index<16;Index++){
            Rig.Frame();
            var Draw=Rig.Draws.Where(static Draw=>Draw.Part=="柄").ToArray();
            if(Draw.Length==0){ Opening.Add((float.NaN,float.NaN));continue; }
            Opening.Add((Draw[0].Clips![0][0].X,PlaceOf(Draw[0]).X));
        }
        // 最初の 1 枚は、まだ出ていない姿なので描かない。
        Assert.True(float.IsNaN(Opening[0].Hole));
        for(var Index=1;Index<16;Index++){
            var Share=Math.Min(1f,Index*Tick/0.2f);
            Near(1000f+900f*(1f-Share),Opening[Index].Hole,0.1f);
            // 切り口が右へずれている分だけ、中の絵は左へ戻している。
            Near(1200f,Opening[Index].Picture,0.1f);
        }
        // 閉じる時は逆にたどり、出ていない姿になったら終わる。部品には動きが無いので、長さは場面で決まる。
        Rig.Motion.Close();
        var Closing=new List<float>();
        while(!Rig.Motion.IsGone){
            Rig.Frame();
            Closing.AddRange(Rig.Draws.Where(static Draw=>Draw.Part=="柄").Select(static Draw=>Draw.Clips![0][0].X));
            Assert.True(Closing.Count<30);
        }
        Assert.InRange(Closing.Count,11,12);
        for(var Index=1;Index<Closing.Count;Index++){ Near(75f,Closing[Index]-Closing[Index-1],0.5f); }
        Assert.Empty(Rig.Draws);
    }
    [Fact,Trait("Category","Unit")]
    public void 開閉を途中で逆にしても場面は飛ばない(){
        for(var Turn=1;Turn<=20;Turn++){
            var Rig=UiSceneSpec.Rig($$"""{"形":{"points":{{Square}},"closed":{"shift":[600,0]},"motion":{"time":0.3,"ease":"out"} } }""");
            float?Before=null;
            void Step(){
                Rig.Frame();
                var Now=700f;
                foreach(var Draw in Rig.Draws.Where(static Draw=>Draw.Part=="形")){ Now=PlaceOf(Draw).X; }
                // 一番速い所は、平均の 2 倍。
                if(Before is { }Last){ Assert.InRange(MathF.Abs(Now-Last),0f,600f/18f*2f+0.5f); }
                Before=Now;
            }
            for(var Index=0;Index<Turn;Index++){ Step(); }
            Rig.Motion.Close();
            for(var Index=0;Index<Turn/2;Index++){ Step(); }
            Rig.Motion.Open();
            for(var Index=0;Index<30;Index++){ Step(); }
            Near(100f,Before);
        }
    }

    // ---- メニューごとの姿 ----

    private const string Person="""{"人物":{"source":"Assets/絵.png","shift":[100,0]}}""",
        Turned="""{"甲":{"人物":{"shift":[400,60],"scale":2,"opacity":0.5,"motion":{"time":0.2}}}}""";
    private static (float X,float Opacity)Of(UiMotionRig Rig,string Name="人物"){
        var Draw=One(Rig.Draws,Name);
        // 大きさを変えても動かない、絵の中央の場所。
        return (Put(Draw,Draw.Place+Draw.Size*0.5f).X-32f,Draw.Color.W);
    }
    [Fact,Trait("Category","Unit")]
    public void 下位メニューを開くとその姿へ動き戻ると同じ速さで戻る(){
        var Rig=UiSceneSpec.Rig(Person,Turned);
        Rig.Frames(3);
        Near(100f,Of(Rig).X);
        Rig.Frame(UiMotionRig.Submit);
        for(var Index=1;Index<=14;Index++){
            var Share=Math.Min(1f,Index*Tick/0.2f);
            Near(100f+300f*Share,Of(Rig).X,0.1f);
            Near(1f-0.5f*Share,Of(Rig).Opacity);
            Rig.Frame();
        }
        Assert.Equal("甲",Rig.At.Path);
        Rig.Frame(UiMotionRig.Cancel);
        for(var Index=1;Index<=14;Index++){
            Near(400f-300f*Math.Min(1f,Index*Tick/0.2f),Of(Rig).X,0.1f);
            Rig.Frame();
        }
        Near(1f,Of(Rig).Opacity);
        Near(2f,One(Still(Rig.Menu,new("甲","")),"人物").Turn!.Value.M11);
    }
    [Fact,Trait("Category","Unit")]
    public void 切り替えを途中で逆にしても今の姿から動く(){
        for(var Turn=1;Turn<=20;Turn++){
            var Rig=UiSceneSpec.Rig(Person,Turned);
            Rig.Frames(3);
            var Before=Of(Rig).X;
            foreach(var Now in new[]{UiMotionRig.Submit,UiMotionRig.Cancel,UiMotionRig.Submit}){
                for(var Index=0;Index<=Turn;Index++){
                    var Used=default(UiMenuInput);
                    if(Index==0){ Used=Now; }
                    Rig.Frame(Used);
                    Assert.InRange(MathF.Abs(Of(Rig).X-Before),0f,300f/12f+0.1f);
                    Before=Of(Rig).X;
                }
            }
            Rig.Frames(20);
            Near(400f,Of(Rig).X);
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 描く物を替える姿はすぐに替わる(){
        var Rig=UiSceneSpec.Rig(Person,$$"""{"甲":{"人物":{"source":"Assets/別の絵.png","shift":[400,0],"motion":{"time":0.2} } },"丙":{"人物":{"points":{{Square}},"fill":"#FF0000"} } }""");
        Rig.Frames(3);
        Assert.Equal("Assets/絵.png",One(Rig.Draws,"人物").Source);
        Rig.Frame(UiMotionRig.Submit);
        Assert.Equal("Assets/別の絵.png",One(Rig.Draws,"人物").Source);
        Near(125f,Of(Rig).X,0.1f);
        // 形にすると、元の絵は出さない。書いていない値は、ふだんの物を使う。
        var Shape=One(Still(Rig.Menu,new("丙","")),"人物");
        Assert.Equal(UiDrawKind.Fill,Shape.Kind);
        Near(new(200f,100f),PlaceOf(Shape));
    }
    [Fact,Trait("Category","Unit")]
    public void 中の飾りもメニューごとに変わり閉じる間は替えない(){
        var Rig=UiSceneSpec.Rig("""{"窓":{"clip":[[0,0],[1920,0],[1920,1080],[0,1080]],"closed":{"shift":[0,600]},"motion":{"time":0.2},"children":{"人物":{"source":"Assets/絵.png","shift":[100,0]}}}}""",Turned);
        Rig.Frames(20);
        Rig.Frame(UiMotionRig.Submit);
        Rig.Frames(20);
        Near(400f,Of(Rig).X);
        Rig.Motion.Close();
        for(var Index=0;Index<8;Index++){
            Rig.Frame();
            Near(400f,Of(Rig).X);
        }
        Assert.True(PlaceOf(One(Rig.Draws,"人物")).Y>100f);
    }
    [Fact,Trait("Category","Unit")]
    public void 動きを減らすと場面もすぐに終わりの姿になる(){
        var Rig=UiSceneSpec.Rig("""{"人物":{"source":"Assets/絵.png","shift":[100,0],"closed":{"shift":[900,0]},"motion":{"time":0.3},"frames":{"columns":2,"count":4,"rate":10}}}""",Turned,IsStill:true);
        Rig.Frame();
        Assert.Equal(Still(Rig.Menu).Where(static Draw=>Draw.Part=="人物"),Rig.Draws.Where(static Draw=>Draw.Part=="人物"));
        Rig.Frame(UiMotionRig.Submit);
        Near(0.5f,One(Rig.Draws,"人物").Color.W);
        Assert.Equal(Vector2.Zero,new Vector2(One(Rig.Draws,"人物").Cut.X,One(Rig.Draws,"人物").Cut.Y));
        Rig.Motion.Close();
        Rig.Frame();
        Assert.Empty(Rig.Draws);
    }

    // ---- 連番の絵 ----

    [Theory,Trait("Category","Unit")]
    [InlineData("",0f,new[]{0,0,0,1,1,1,2,2,2,0,0,0,1})]
    [InlineData(""","loop":false""",0f,new[]{0,0,0,1,1,1,2,2,2,2,2,2,2})]
    [InlineData("",0.1f,new[]{0,0,0,0,0,0,0,0,0,1,1,1,2})]
    public void 連番の絵は画面を開いた時から決めた速さで進む(string More,float Delay,int[]Expected){
        // 横 2 枚、縦 2 段に、3 枚の絵。1 枚は 32×16。1 秒に 20 枚なので、3 フレームで 1 枚。
        var Rig=UiSceneSpec.Rig($$"""{"炎":{"source":"Assets/絵.png","place":"bottom-right","motion":{"delay":{{Delay.ToString(System.Globalization.CultureInfo.InvariantCulture)}} },"frames":{"columns":2,"count":3,"rate":20{{More}} } } }""");
        foreach(var Index in Expected){
            Rig.Frame();
            var Draw=One(Rig.Draws,"炎");
            Assert.Equal(new Vector4(32f*(Index%2),16f*(Index/2),32f,16f),Draw.Cut);
            Assert.Equal(new Vector2(32f,16f),Draw.Size);
            Near(new(1920f-32f,1080f-16f),PlaceOf(Draw));
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 連番の絵は別の絵に替わると1枚目から始め止まった画面では決まった1枚を見せる(){
        const string Sheet=""" "frames":{"columns":4,"count":4,"rate":20} """;
        var Rig=UiSceneSpec.Rig($$"""{"炎":{"source":"Assets/絵.png",{{Sheet}} } }""",$$"""{"甲":{"炎":{"source":"Assets/別の絵.png"} } }""");
        Rig.Frames(7);
        Near(32f,One(Rig.Draws,"炎").Cut.X);
        Rig.Frame(UiMotionRig.Submit);
        Near(0f,One(Rig.Draws,"炎").Cut.X);
        Rig.Frames(3);
        Near(16f,One(Rig.Draws,"炎").Cut.X);
        // 繰り返す絵は 1 枚目、1 回だけの絵は最後の 1 枚。
        Near(0f,One(Still(Rig.Menu),"炎").Cut.X);
        Near(48f,One(Still(Menu($$"""{"炎":{"source":"Assets/絵.png",{{Sheet.Replace("20","20,\"loop\":false")}} } }""")),"炎").Cut.X);
    }

    // ---- 後ろの画面 ----

    [Fact,Trait("Category","Unit")]
    public void 後ろの画面は開閉に合わせてだんだん染まる(){
        Assert.Null(UiMenuPainter.BackdropOf(Menu("{}")));
        const string Slide=""","item:closed":{"opacity":0,"motion":{"time":0.2}}""";
        var Red=Menu("{}",Rules:Slide,Backdrop:"""{"saturation":0,"tint":"#FF0000","opacity":0.8}""");
        Assert.Equal(new UiBackdrop(0f,new(1f,0f,0f,1f),0.8f),UiMenuPainter.BackdropOf(Red));
        // 書いていない値は、元の色のまま、全部近づける。
        Assert.Equal(new UiBackdrop(0f,Vector4.One,1f),UiMenuPainter.BackdropOf(Menu("{}",Backdrop:"""{"saturation":0}""")));
        var Rig=new UiMotionRig(Red);
        var Before=0f;
        for(var Index=0;Index<13;Index++){
            Rig.Frame();
            var Now=UiMenuPainter.BackdropOf(Red,Rig.Motion)?.Opacity??0f;
            Near(0.8f*Math.Min(1f,Index*Tick/0.2f),Now);
            Assert.True(Now>=Before);
            Before=Now;
        }
        Rig.Motion.Close();
        while(!Rig.Motion.IsGone){
            Rig.Frame();
            var Now=UiMenuPainter.BackdropOf(Red,Rig.Motion)?.Opacity??0f;
            Assert.True(Now<Before);
            Before=Now;
        }
        Assert.Null(UiMenuPainter.BackdropOf(Red,Rig.Motion));
    }

    // ---- 止めた画面 ----

    private static StagePass[]Passes(StageSceneHold Hold,bool Capture=false)=>[.. StagePipelinePlanner.Build(new(new StageFrameInputs(RenderPresentationMode.Lit,false,false,true,true,Hold),Capture)).Passes];
    [Fact,Trait("Category","Unit")]
    public void 止めている間は3Dを描かず取っておいた絵にUIだけを重ねる(){
        Assert.Equal([StagePass.Skinning,StagePass.SceneUpload,StagePass.HeldScene,StagePass.ScreenLayer,StagePass.PresentTransition],Passes(StageSceneHold.Show));
        Assert.Equal(StagePass.Capture,Passes(StageSceneHold.Show,true)[^1]);
        var Usual=Passes(StageSceneHold.None);
        Assert.DoesNotContain(StagePass.KeepScene,Usual);
        Assert.DoesNotContain(StagePass.HeldScene,Usual);
        // 取っておくフレームは、ふだんの描き方に、UI を重ねる前の写しを足すだけ。
        var Keep=Passes(StageSceneHold.Keep);
        Assert.Equal(Usual,Keep.Where(static Pass=>Pass!=StagePass.KeepScene));
        Assert.Equal(Array.IndexOf(Keep,StagePass.ScreenLayer)-1,Array.IndexOf(Keep,StagePass.KeepScene));
    }
}
