using System.Numerics;
using CSharpGameEngine.Ui;
using static CSharpGameEngine.Tests.UiMenuSamples;
using static CSharpGameEngine.Tests.UiShapeSamples;
namespace CSharpGameEngine.Tests;
/// <summary>乱数で決まる値。どの試験も、描く物の並びから外から見える結果だけを調べる。</summary>
public class UiDiceSpec{
    private static UiMenu Rows(int Count,string Item,int Seed=5,string Extra="")=>new(Samples.Screen(InMenu(string.Join(",",Enumerable.Range(0,Count).Select(Index=>UiMenuSamples.Item("行"+Index)))+Extra)),
        Samples.Look($$"""{"schema":"cge-ui-theme/2","seed":{{Seed}},"rules":{"menu":{"place":"top-left"},"item":{{Item}} } }"""));
    private static List<UiDraw>Paint(UiMenu Menu,UiClock Clock=default)=>UiShapeSamples.Paint(Menu,Menu.Settle(default),Clock,Measure);
    private static UiClock After(float Seconds,int Opens=0,bool IsStill=false)=>new(UiClock.From(Seconds),Opens,IsStill);
    private static UiDraw[]Texts(List<UiDraw>Draws)=>[.. Draws.Where(static Draw=>Draw.Kind==UiDrawKind.Text)];
    private static float TiltOf(UiDraw Draw){
        var Turn=Draw.Turn??Matrix3x2.Identity;
        return MathF.Atan2(Turn.M12,Turn.M11)*(180f/MathF.PI);
    }

    [Fact,Trait("Category","Unit")]
    public void 作り直しても頂点が一致する(){
        foreach(var State in Explore(Cut())){
            var (First,Second)=(Mesh((List<string>?)null),Mesh((List<string>?)null));
            var Clock=After(1.23f,2);
            First.Build([new("画面",UiShapeSamples.Paint(Cut(),State,Clock))],1f,Vector2.Zero);
            Second.Build([new("画面",UiShapeSamples.Paint(Cut(),State,Clock))],1f,Vector2.Zero);
            Assert.NotEmpty(First.Vertices);
            Assert.Equal(First.Vertices,Second.Vertices);
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 部品を足してもほかの部品の値は変わらない(){
        const string Look="""{"size":20,"tilt":{"random":[-5,5]},"color":{"pick":["#FF0000","#00FF00","#0000FF"]},"label":{"letters":{"tilt":{"random":[-9,9]},"scale":{"random":[0.8,1.2]}}}}""";
        var Before=Texts(Paint(Rows(4,Look)));
        var After=Texts(Paint(Rows(4,Look,Extra:","+Item("足した行"))));
        Assert.Equal(4,Before.Length);
        for(var Index=0;Index<Before.Length;Index++){
            Assert.Equal(Before[Index].Text,After[Index].Text);
            Assert.Equal(TiltOf(Before[Index]),TiltOf(After[Index]),4);
            Assert.Equal(Before[Index].Color,After[Index].Color);
            Assert.Equal(Before[Index].Letters!,After[Index].Letters!);
        }
        //値を 1 つ足しても、ほかの値は変わらない
        var Added=Texts(Paint(Rows(4,Look.Replace("\"size\"","\"scale\":{\"random\":[0.9,1.1]},\"size\""))));
        Assert.Equal(Before.Select(static Draw=>Draw.Color),Added.Select(static Draw=>Draw.Color));
        Assert.Equal(Before.Select(TiltOf),Added.Select(TiltOf),(Left,Right)=>MathF.Abs(Left-Right)<1e-3f);
    }
    [Fact,Trait("Category","Unit")]
    public void 範囲と種と行(){
        const string Look="""{"size":20,"tilt":{"random":[-5,5]}}""";
        var Tilts=Texts(Paint(Rows(60,Look))).Select(TiltOf).ToArray();
        Assert.All(Tilts,Tilt=>Assert.InRange(Tilt,-5.001f,5.001f));
        //行ごとに違い、範囲の両側へ散る
        Assert.True(Tilts.Distinct().Count()>=Tilts.Length-1);
        Assert.InRange(Tilts.Average(),-1.6f,1.6f);
        Assert.True(Tilts.Min()<-3f&&Tilts.Max()>3f);
        //種を替えると変わる
        Assert.NotEqual(Tilts,Texts(Paint(Rows(60,Look,6))).Select(TiltOf));
        //並べて書いた値は、行ごとに順に使い、最後まで来たら最初へ戻る
        var Listed=Texts(Paint(Rows(5,"""{"size":20,"tilt":[1,2,3]}"""))).Select(TiltOf);
        Assert.Equal([1f,2f,3f,1f,2f],Listed.Select(static Tilt=>MathF.Round(Tilt,3)));
    }
    [Fact,Trait("Category","Unit")]
    public void 隣の字は違う字体になる(){
        const string Look="""{"size":20,"label":{"letters":{"font":{"pick":["Assets/甲.cgefont","Assets/乙.cgefont","Assets/丙.cgefont"]}}}}""";
        var Screen=InMenu("""{"kind":"item","name":"長い","text":"あいうえおかきくけこさしすせそたちつてとなにぬねのはひふへほ","action":"押す"}""");
        var Menu=new UiMenu(Samples.Screen(Screen),Samples.Look($$"""{"schema":"cge-ui-theme/2","seed":3,"rules":{"menu":{},"item":{{Look}} } }"""));
        var Fonts=Texts(Paint(Menu)).Single().Letters!.Select(static Letter=>Letter.Font).ToArray();
        Assert.Equal(30,Fonts.Length);
        Assert.Equal(["Assets/丙.cgefont","Assets/乙.cgefont","Assets/甲.cgefont"],Fonts.Distinct().Order(StringComparer.Ordinal));
        for(var Index=1;Index<Fonts.Length;Index++){ Assert.NotEqual(Fonts[Index-1],Fonts[Index]); }
    }
    [Fact,Trait("Category","Unit")]
    public void 引き直す時(){
        Vector4 ColorAt(string Color,UiClock Clock)=>Texts(Paint(Rows(1,$$"""{"size":20,"color":{{Color}} }"""),Clock)).Single().Color;
        float OpacityAt(string Every,UiClock Clock)=>Texts(Paint(Rows(1,$$"""{"size":20,"opacity":{"random":[0.1,0.9]{{Every}} } }"""),Clock)).Single().Color.W;
        {
            //書かなければ、いつも同じ
            Assert.Equal(OpacityAt("",After(0f)),OpacityAt("",After(99f,7)));
        }
        {
            //秒ごとに引き直す。同じ間は変わらない
            const string Every=",\"every\":0.08";
            Assert.Equal(OpacityAt(Every,After(0f)),OpacityAt(Every,After(0.079f)));
            Assert.NotEqual(OpacityAt(Every,After(0.079f)),OpacityAt(Every,After(0.081f)));
            Assert.Equal(20,Enumerable.Range(0,20).Select(Index=>OpacityAt(Every,After(Index*0.08f+0.01f))).Distinct().Count());
        }
        {
            //「動きを減らす」では、最初の値のまま
            const string Every=",\"every\":0.08";
            Assert.Equal(OpacityAt(Every,After(0f)),OpacityAt(Every,After(5f,0,true)));
        }
        {
            //開くたびに引き直す。開いている間は変わらない
            const string Every=",\"every\":\"open\"";
            Assert.Equal(OpacityAt(Every,After(0f,1)),OpacityAt(Every,After(50f,1)));
            Assert.NotEqual(OpacityAt(Every,After(0f,1)),OpacityAt(Every,After(0f,2)));
        }
        {
            //cycle は、書いた順に出て、先頭へ戻る
            const string Cycle="""{"cycle":["#FF0000","#00FF00","#0000FF"],"every":0.5}""";
            var Colors=Enumerable.Range(0,4).Select(Index=>ColorAt(Cycle,After(Index*0.5f+0.1f))).ToArray();
            Assert.Equal([new(1f,0f,0f,1f),new(0f,1f,0f,1f),new(0f,0f,1f,1f),new(1f,0f,0f,1f)],Colors);
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 飾りの角は別々に揺れる(){
        const string Rules="""{"size":20,"decor":{"三角":{"fill":"#FF0000","points":[[0,0],[1,0],[1,1]],"jitter":{"random":[-0.03,0.03],"every":0.1}}}}""";
        var Menu=Rows(1,Rules);
        var Box=UiMenuLayout.Create(Menu,Menu.Settle(default),Wide,Measure).Row("行0")!;
        Vector2[]PointsAt(float Seconds)=>[.. Paint(Menu,After(Seconds)).Single(static Draw=>Draw.Rank==UiRank.Decor).Points!.Select(Point=>(Point-Box.Place)/Box.Size)];
        Vector2[]Still=[new(0f,0f),new(1f,0f),new(1f,1f)];
        var Moves=PointsAt(0f).Zip(Still,static (Now,Usual)=>Now-Usual).ToArray();
        Assert.All(Moves,static Move=>Assert.True(MathF.Abs(Move.X)<=0.0301f&&MathF.Abs(Move.Y)<=0.0301f));
        //縦と横、角ごとに違う
        Assert.Equal(6,Moves.SelectMany(static Move=>new[]{Move.X,Move.Y}).Distinct().Count());
        Assert.Equal(PointsAt(0f),PointsAt(0.09f));
        Assert.NotEqual(PointsAt(0f),PointsAt(0.11f));
    }
}
