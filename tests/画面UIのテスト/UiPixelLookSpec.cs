using System.Numerics;
using System.Text;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Ui;
using static CSharpGameEngine.Tests.UiMenuSamples;
namespace CSharpGameEngine.Tests;
/// <summary>小さな画面を詰めて作るための値：行の高さ、4 方向の余白、続きの印の絵。</summary>
public class UiPixelLookSpec{
    private static readonly Vector2 Small=new(256f,240f);
    private static UiMenuState At(string Selected="")=>new("",Selected);
    private static UiMenuLayout Lay(UiMenu Menu,string Selected="")=>UiMenuLayout.Create(Menu,Menu.Settle(At(Selected)),Small,Measure);
    private static List<UiDraw>Paint(UiMenu Menu,string Selected="",IUiMeasure?Ruler=null){
        var Used=Ruler??Measure;
        var Result=new List<UiDraw>();
        var Now=Menu.Settle(At(Selected));
        UiMenuPainter.Paint(Menu,Now,UiMenuLayout.Create(Menu,Now,Small,Used),"","",Used,Result);
        return Result;
    }
    private static UiMenu Words(string Text,string Rules)=>UiMenuSamples.Menu($$"""{"schema":"cge-ui/1","kind":"screen","name":"画面","children":[{"kind":"text","name":"文","text":"{{Text}}"}]}""",Rules);
    private static UiProblems Read(string Rules){
        var Problems=new UiProblems();
        UiLook.Read(Encoding.UTF8.GetBytes($$"""{"schema":"cge-ui-theme/2","rules":{{Rules}}}"""),"見た目.cgeuitheme",static _=>null,Problems);
        return Problems;
    }

    [Fact,Trait("Category","Unit")]
    public void 行の高さを書くと箱の高さも次の行の場所も変わる(){
        //何も書かなければ、行の高さは字の大きさの 1.5 倍
        Assert.Equal(new Vector2(20f,45f),Lay(Words("一二\\n三\\n四","""{"text":{"size":10}}""")).Row("文")!.Size);
        var Narrow=Words("一二\\n三\\n四","""{"text":{"size":10,"lineHeight":13}}""");
        Assert.Equal(new Vector2(20f,39f),Lay(Narrow).Row("文")!.Size);
        //折り返した行にも効く
        Assert.Equal(new Vector2(30f,26f),Lay(Words("一二三四五","""{"text":{"size":10,"lineHeight":13,"width":30}}""")).Row("文")!.Size);
        //1 行だけの項目は、その高さになる
        var Item=UiMenuSamples.Menu(InMenu(UiMenuSamples.Item("買う")),"""{"menu":{},"item":{"size":10,"lineHeight":13}}""");
        Assert.Equal(13f,Lay(Item).Row("買う")!.Size.Y);
        {
            //三角形にした字の場所。最初の行は動かず、次の行からずれる
            float[]Tops(string Rules){
                var Mesh=UiShapeSamples.Mesh((List<string>?)null);
                Mesh.Build([new("画面",Paint(Words("口\\n口\\n口",Rules),Ruler:UiShapeSamples.Real))],3f,Vector2.Zero,true);
                return [.. Mesh.Vertices.Chunk(6).Select(static Quad=>Quad.Min(static Vertex=>Vertex.Position.Y))];
            }
            var Font="\"font\":\""+UiShapeSamples.Body+"\"";
            var Usual=Tops($$$"""{"text":{{{{Font}}},"size":11}}""");
            var Set=Tops($$$"""{"text":{{{{Font}}},"size":11,"lineHeight":13}}""");
            Assert.Equal(3,Set.Length);
            Assert.Equal(Usual[0],Set[0],2);
            Assert.Equal(39f,Set[1]-Set[0],2);
            Assert.Equal(39f,Set[2]-Set[1],2);
            Assert.NotEqual(39f,Usual[1]-Usual[0],2);
        }
        foreach(var Wrong in new[]{"0","-1","\"広い\"","{\"random\":[10,13],\"every\":1}"}){ Assert.True(Read($$$"""{"text":{"lineHeight":{{{Wrong}}}}}""").HasErrors,Wrong); }
    }

    [Fact,Trait("Category","Unit")]
    public void 余白は左上右下で別に書ける(){
        {
            //字だけの部品
            var Menu=Words("一二","""{"text":{"size":10,"padding":[3,5,7,11]}}""");
            Assert.Equal(new Vector2(30f,31f),Lay(Menu).Row("文")!.Size);
            Assert.Equal(new Vector2(3f,5f),Assert.Single(Paint(Menu)).Place);
            //幅を書いた時は、左右の余白を引いた幅で折り返す
            Assert.Equal(new Vector2(30f,46f),Lay(Words("一二三","""{"text":{"size":10,"width":30,"padding":[3,5,7,11]}}""")).Row("文")!.Size);
        }
        {
            //入れ物と、項目の中
            const string Rules="""{"menu":{"padding":[6,19,8,4],"align":"stretch","width":100},"item":{"size":10,"padding":[11,1,2,3]}}""";
            var Menu=UiMenuSamples.Menu(InMenu(string.Join(",",UiMenuSamples.Item("買う"),UiMenuSamples.Item("売る"))),Rules);
            var Layout=Lay(Menu);
            var Surface=Layout.Surface("外")!;
            Assert.Equal(new Vector2(100f,19f+19f*2f+4f),Surface.Size);
            var (First,Second)=(Layout.Row("買う")!,Layout.Row("売る")!);
            Assert.Equal((Surface.Place+new Vector2(6f,19f),new Vector2(86f,19f)),(First.Place,First.Size));
            Assert.Equal(Surface.Place+new Vector2(6f,38f),Second.Place);
            Assert.Equal(First.Place+new Vector2(11f,1f),First.Children.Single(static Part=>Part.Inner=="label").Place);
        }
        {
            //高さで行を送る時も、上と下の余白を引く
            var Items=string.Join(",",Enumerable.Range(0,9).Select(Index=>UiMenuSamples.Item("行"+Index)));
            var Layout=Lay(UiMenuSamples.Menu(InMenu(Items),"""{"menu":{"height":100,"padding":[0,30,0,10]},"item":{"height":20,"size":10}}"""));
            Assert.Equal(3,Enumerable.Range(0,9).Count(Index=>Layout.Row("行"+Index) is not null));
        }
        {
            //今までの書き方
            Assert.Equal(new Vector2(26f,25f),Lay(Words("一二","""{"text":{"size":10,"padding":[3,5]}}""")).Row("文")!.Size);
            Assert.Equal(new Vector2(28f,23f),Lay(Words("一二","""{"text":{"size":10,"padding":4}}""")).Row("文")!.Size);
        }
        foreach(var Wrong in new[]{"[1,2,3]","[1,2,3,4,5]","[]","[1,2,3,-4]"}){ Assert.True(Read($$$"""{"text":{"padding":{{{Wrong}}}}}""").HasErrors,Wrong); }
    }

    [Fact,Trait("Category","Unit")]
    public void 続きの印は見た目の絵に替えられる(){
        var Items=string.Join(",",Enumerable.Range(0,9).Select(Index=>UiMenuSamples.Item("行"+Index)));
        UiMenu Menu(string Icons,string Layout)=>new(Samples.Screen(InMenu(Items)),Samples.Look($$$"""{"schema":"cge-ui-theme/2",{{{Icons}}}"rules":{"menu":{"rows":3,"padding":8,"layout":"{{{Layout}}}"},"item":{"height":40,"width":100,"size":10} } }"""));
        const string Icons="\"icons\":{\"before\":\"Assets/絵/前.png\",\"after\":\"Assets/絵/後.png\"},";
        //絵は、測ったままの大きさ（64×32）で、並ぶ向きの端に付ける
        foreach(var (Layout,Before,After) in new[]{("column",new Vector2(0.5f,0f),new Vector2(0.5f,1f)),("row",new Vector2(0f,0.5f),new Vector2(1f,0.5f))}){
            var Used=Menu(Icons,Layout);
            var Surface=Lay(Used,"行4").Surface("外")!;
            (string,Vector2,Vector2)[]Marks(string Selected)=>[.. Paint(Used,Selected).Where(static Draw=>Draw.Kind==UiDrawKind.Image).Select(static Draw=>(Draw.Source,Draw.Place,Draw.Size))];
            var Picture=new Vector2(64f,32f);
            var First=("Assets/絵/前.png",Surface.Place+(Surface.Size-Picture)*Before,Picture);
            var Last=("Assets/絵/後.png",Surface.Place+(Surface.Size-Picture)*After,Picture);
            Assert.Equal([Last],Marks("行0"));
            Assert.Equal([First,Last],Marks("行4"));
            Assert.Equal([First],Marks("行8"));
            Assert.DoesNotContain(Paint(Used,"行4"),static Draw=>Draw.Points is not null);
        }
        //書いた方だけを替える
        Assert.Single(Paint(Menu("\"icons\":{\"after\":\"Assets/絵/後.png\"},","column"),"行4"),static Draw=>Draw.Kind==UiDrawKind.Image);
        Assert.DoesNotContain(Paint(Menu("","column"),"行4"),static Draw=>Draw.Kind==UiDrawKind.Image);
        {
            //エンジンが使う名前なので、項目の印には使えない
            var Problems=new UiProblems();
            UiScreenDocument.Read(Encoding.UTF8.GetBytes(InMenu("""{"kind":"item","name":"買う","text":"買う","icon":"after","action":"買う"}""")),"画面.cgeui",Problems);
            Assert.True(Problems.HasErrors);
        }
    }
}
