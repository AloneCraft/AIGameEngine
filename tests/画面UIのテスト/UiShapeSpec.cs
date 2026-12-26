using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Ui;
using static CSharpGameEngine.Tests.UiMenuSamples;
using static CSharpGameEngine.Tests.UiShapeSamples;
namespace CSharpGameEngine.Tests;
/// <summary>傾き、多角形、字ごとの指定の付いた見た目の、描く物の並びと押せる場所。</summary>
public class UiShapeSpec{
    private static UiMenu Of(string Children,string Rules)=>UiMenuSamples.Menu(InMenu(Children),Rules);
    private static void Near(Vector2 Expected,Vector2 Actual)=>Assert.True(Vector2.Distance(Expected,Actual)<0.01f,$"{Expected} のはずが {Actual}");

    [Fact,Trait("Category","Unit")]
    public void 傾いた四角で押せる(){
        //200×40 の行を中央 (200,120) で時計回りに 90 度回すと、x は 180～220、y は 20～220 になる
        var Menu=Of(Item("甲"),"""{"menu":{"place":"top-left","x":100,"y":100},"item":{"width":200,"height":40,"size":20,"tilt":90}}""");
        var Layout=UiMenuLayout.Create(Menu,Menu.Settle(default),Wide,Measure);
        foreach(var Point in new Vector2[]{new(200f,30f),new(182f,22f),new(218f,218f)}){ Assert.Equal("甲",Layout.HitAt(Point).Box?.Part?.Name); }
        foreach(var Point in new Vector2[]{new(110f,120f),new(290f,120f),new(177f,120f)}){ Assert.Null(Layout.HitAt(Point).Box); }
        //大きさは中央から広がる
        var Large=Of(Item("甲"),"""{"menu":{"place":"top-left","x":100,"y":100},"item":{"width":200,"height":40,"size":20,"scale":2}}""");
        var Wider=UiMenuLayout.Create(Large,Large.Settle(default),Wide,Measure);
        Assert.Equal("甲",Wider.HitAt(new(5f,82f)).Box?.Part?.Name);
        Assert.Equal("甲",Wider.HitAt(new(395f,158f)).Box?.Part?.Name);
        Assert.Null(Wider.HitAt(new(200f,162f)).Box);
    }
    [Fact,Trait("Category","Unit")]
    public void 傾いた行の下位は傾いた角から出る(){
        var Menu=Of(Submenu("甲",Item("子")),"""{"menu@1":{"place":"top-left","x":300,"y":300,"submenu":"beside"},"item":{"width":200,"height":40,"size":20,"tilt":90}}""");
        var Layout=UiMenuLayout.Create(Menu,Menu.Settle(new("甲","子")),Wide,Measure);
        //中央は (400,320)。右上の角 (+100,-20) は、90 度回すと (+20,+100) へ行く
        Near(new(420f,420f),Layout.Surface("甲")!.Place);
    }
    [Fact,Trait("Category","Unit")]
    public void 描く場所と押せる場所の傾きが一致する(){
        var Menu=Cut();
        foreach(var State in Explore(Menu)){
            var Layout=UiMenuLayout.Create(Menu,State,Wide,Real);
            foreach(var Draw in Paint(Menu,State).Where(static Draw=>Draw.Kind==UiDrawKind.Text)){
                if(Layout.Row(Draw.Part) is not { }Row){ continue; }
                var (Drawn,Pressed)=(Draw.Turn??Matrix3x2.Identity,Row.Turn);
                Near(Vector2.Transform(Row.Place,Pressed),Vector2.Transform(Row.Place,Drawn));
                Near(Vector2.Transform(Row.Place+Row.Size,Pressed),Vector2.Transform(Row.Place+Row.Size,Drawn));
            }
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 見える字の8割以上が押せる場所に入る(){
        var Rows=0;
        foreach(var Menu in new[]{Cut(),UiShapeSamples.Menu(Samples.Text("標準.cgeuitheme"))}){
            foreach(var State in Explore(Menu)){
                var Layout=UiMenuLayout.Create(Menu,State,Wide,Real);
                foreach(var Group in Paint(Menu,State).Where(static Draw=>Draw.Kind==UiDrawKind.Text).GroupBy(static Draw=>Draw.Part)){
                    if(Layout.Row(Group.Key) is not { Part.IsPressable:true }){ continue; }
                    var Centers=Group.SelectMany(CentersOf).ToArray();
                    var Inside=Centers.Count(Center=>Layout.HitAt(Center).Box?.Part?.Name==Group.Key);
                    Assert.True(Inside>=Centers.Length*0.8f,$"{State}: {Group.Key} は {Centers.Length} 字のうち {Inside} 字しか押せない");
                    Rows++;
                }
            }
        }
        Assert.True(Rows>20);
    }
    [Fact,Trait("Category","Unit")]
    public void 状態が変わっても押せる場所は動かない(){
        var Menu=Of(Item("甲")+","+Item("乙"),"""{"menu":{"place":"top-left"},"item":{"width":200,"height":40,"size":20,"tilt":3},"item:selected":{"tilt":45,"scale":2,"shift":[50,0],"size":60}}""");
        var (First,Second)=(UiMenuLayout.Create(Menu,new("","甲"),Wide,Measure),UiMenuLayout.Create(Menu,new("","乙"),Wide,Measure));
        foreach(var Name in new[]{"甲","乙"}){
            Assert.Equal((First.Row(Name)!.Place,First.Row(Name)!.Size,First.Row(Name)!.Turn),(Second.Row(Name)!.Place,Second.Row(Name)!.Size,Second.Row(Name)!.Turn));
        }
        //描く方は変わる
        var Chosen=Paint(Menu,new("","甲"),Measure:Measure).Single(static Draw=>Draw.Text=="甲").Turn!.Value;
        Assert.Equal(2f,MathF.Sqrt(Chosen.GetDeterminant()),3);
        //中央 (100,20) は、shift の分だけ右へずれる
        Near(new(150f,20f),Vector2.Transform(new(100f,20f),Chosen));
    }
    [Fact,Trait("Category","Unit")]
    public void 見た目を替えても同じ操作で同じ物に届く(){
        var Menus=new[]{UiShapeSamples.Menu(Samples.Text("標準.cgeuitheme")),Cut(),UiShapeSamples.Menu(Samples.Text("切り抜き.cgeuitheme"))};
        Assert.All(Menus,Menu=>{
            var Found=Explore(Menu);
            foreach(var (Name,Path) in Reachable(Menu.Document)){ Assert.Contains(Found,State=>State.Selected==Name&&State.Path==Path); }
        });
        //「次へ、前へ、決定、戻る」の同じ並びを流す。向きの違いは、並べる向きで読み替える
        string Trace(UiMenu Menu,int Seed){
            var Random=new Random(Seed);
            var State=Menu.Settle(default);
            var Signals=new List<UiMenuSignal>();
            var Result=new List<string>();
            for(var Step=0;Step<200;Step++){
                var IsRow=IsInRow(UiMenuLayout.Create(Menu,State,Wide,Measure).Layers[^1]);
                switch(Random.Next(5)){
                    case 0 or 1:Menu.Arrow(ref State,IsRow?UiArrow.Right:UiArrow.Down,Signals);break;
                    case 2:Menu.Arrow(ref State,IsRow?UiArrow.Left:UiArrow.Up,Signals);break;
                    case 3:Menu.Decide(ref State,Signals);break;
                    default:Menu.Back(ref State,Signals);break;
                }
                Result.Add($"{State.Path}|{State.Selected}");
            }
            return string.Join('\n',Result.Concat(Signals.Select(static Signal=>Signal.Part.Name+"="+Signal.Value)));
        }
        static bool IsInRow(UiBox Layer)=>Layer.Children.Count>1&&Layer.Children[1].Place.X-Layer.Children[0].Place.X>MathF.Abs(Layer.Children[1].Place.Y-Layer.Children[0].Place.Y);
        for(var Seed=0;Seed<20;Seed++){
            var First=Trace(Menus[0],Seed);
            Assert.Equal(First,Trace(Menus[1],Seed));
            Assert.Equal(First,Trace(Menus[2],Seed));
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 面と飾りと字の順(){
        const string Rules="""
            {"menu":{"place":"top-left"},"item":{"height":40,"size":20,"fill":"#101010","line":{"color":"#FFFFFF","width":2},
            "decor":{"後":{"layer":"front","order":0,"fill":"#0000FF","points":[[0,0],[1,0],[1,1]]},"奥2":{"order":2,"fill":"#00FF00","points":[[0,0],[1,0],[1,1]]},"奥1":{"order":1,"fill":"#FF0000","points":[[0,0],[1,0],[1,1]]}}}}
            """;
        var Draws=Paint(Of(Item("甲")+","+Item("乙"),Rules),new("","甲"),Measure:Measure);
        //面と縁 → 奥の飾り（order の順）→ 字 → 手前の飾り。行ごとではなく、全部の行をまとめて重ねる
        Assert.Equal([
            "甲 Surface","甲 Surface","甲 Surface","甲 Surface","甲 Surface","乙 Surface","乙 Surface","乙 Surface","乙 Surface","乙 Surface",
            "甲 Decor","甲 Decor","乙 Decor","乙 Decor","甲 Letter","乙 Letter","甲 Decor","乙 Decor",
        ],Draws.Select(static Draw=>$"{Draw.Part} {Draw.Rank}"));
        Assert.Equal([new(1f,0f,0f,1f),new(0f,1f,0f,1f)],Draws.Where(static Draw=>Draw is { Part:"甲",Rank:UiRank.Decor }).Take(2).Select(static Draw=>Draw.Color));
    }
    [Fact,Trait("Category","Unit")]
    public void 選んだ行の三角と多角形の面(){
        var Menu=Cut();
        var State=Menu.Settle(new("ファイル","上書き保存"));
        var Decors=Paint(Menu,State).Where(static Draw=>Draw.Rank==UiRank.Decor).ToArray();
        Assert.Equal(2,Decors.Length);
        Assert.All(Decors,static Draw=>Assert.Equal("上書き保存",Draw.Part));
        //水色が奥、赤が手前
        Assert.True(Decors[0].Color.Z>0.8f&&Decors[1].Color.X>0.8f);
        Assert.All(Decors,static Draw=>Assert.Equal(3,Draw.Points!.Length));
        //部品に points を書くと、面と縁がその形になる。角は部品の幅と高さを 1 とした場所
        var Shaped=Of(Item("甲"),"""{"menu":{"place":"top-left"},"item":{"width":200,"height":40,"size":20,"fill":"#FF0000","line":{"color":"#00FF00","width":3},"points":[[0,0],[1,0.5],[0,1]]}}""");
        var Faces=Paint(Shaped,Shaped.Settle(default),Measure:Measure).Where(static Draw=>Draw.Rank==UiRank.Surface).ToArray();
        Assert.Equal(2,Faces.Length);
        Assert.All(Faces,static Draw=>Assert.Equal([new(0f,0f),new(200f,20f),new(0f,40f)],Draw.Points!));
        Assert.Equal((0f,3f),(Faces[0].LineWidth,Faces[1].LineWidth));
    }
    [Fact,Trait("Category","Unit")]
    public void 手で決めた字と言い換え(){
        var Menu=Cut();
        var Draw=Paint(Menu,Menu.Settle(new("","設定"))).Single(static Draw=>Draw.Text=="CONFIG");
        Assert.Equal(6,Draw.Letters!.Count);
        Assert.Equal((1.3f,-6f),(Draw.Letters[0].Scale,Draw.Letters[0].Tilt));
        Assert.Equal(UiLetterLook.Inverted,Draw.Letters[1].Look);
        //手で決めていない字は、乱数のまま
        Assert.All(Draw.Letters.Skip(2),static Letter=>Assert.InRange(Letter.Scale,0.85f,1.2f));
        Assert.Equal((8f,new Vector4(10f,10f,10f,255f)/255f),(Draw.LineWidth,Draw.LineColor));
    }
    [Fact,Trait("Category","Unit")]
    public void 字は後ろの色と見分けられる(){
        var Count=0;
        foreach(var Menu in new[]{Cut(),UiShapeSamples.Menu(Samples.Text("標準.cgeuitheme"))}){
            foreach(var State in Explore(Menu)){
                var Draws=Paint(Menu,State);
                for(var Index=0;Index<Draws.Count;Index++){
                    var Draw=Draws[Index];
                    if(Draw.Kind!=UiDrawKind.Text){ continue; }
                    for(var Letter=0;Letter<CentersOf(Draw).Count;Letter++){
                        var Own=new UiLetter("");
                        if(Draw.Letters is { }Letters){ Own=Letters[Letter]; }
                        var Behind=Draw.LineColor;
                        if(Own.Look==UiLetterLook.Plain&&Draw.LineWidth<=0f){ Behind=Back(Draws,Index,CentersOf(Draw)[Letter]); }
                        var Least=4.5f;
                        if(Draw.FontSize*Own.Scale>=24f){ Least=3f; }
                        var Ratio=Contrast(Draw.Color,Behind);
                        Assert.True(Ratio>=Least,$"{State}: 「{Draw.Text}」の比は {Ratio:F2}。{Least} 以上が要る");
                        Count++;
                    }
                }
            }
        }
        Assert.True(Count>200);
        static Vector4 Back(List<UiDraw>Draws,int Before,Vector2 Point){
            for(var Index=Before-1;Index>=0;Index--){
                var Draw=Draws[Index];
                if(Draw.Kind!=UiDrawKind.Fill||Draw.Points is not null||Draw.Color.W<1f||!Matrix3x2.Invert(Draw.Turn??Matrix3x2.Identity,out var Turn)){ continue; }
                var Local=Vector2.Transform(Point,Turn)-Draw.Place;
                if(Local.X>=0f&&Local.Y>=0f&&Local.X<=Draw.Size.X&&Local.Y<=Draw.Size.Y){ return Draw.Color; }
            }
            throw new InvalidOperationException("字の後ろに、色の決まった面が無い。");
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 飾りの字体の字がつぶれない(){
        //升目（送り幅×1em）のうち、塗られた割合。太い字体でも、本文の字体の 2.2 倍を超えず、7 割を超えない
        var Letters=Reachable(Cut().Document).Keys.SelectMany(static Name=>Name).Where(static Letter=>Letter>0x7F).Distinct().ToArray();
        Assert.True(Letters.Length>15);
        foreach(var Name in new[]{Bold,Slant}){
            foreach(var Letter in Letters){
                var (Usual,Own)=(Ink(Font(Body)!,Letter),Ink(Font(Name)!,Letter));
                Assert.True(Own<=Usual*2.2f&&Own<=0.7f,$"{Name} の「{Letter}」は {Own:P0} が塗られている。本文の字体は {Usual:P0}");
            }
        }
        static float Ink(FontAtlas Font,char Letter){
            Assert.True(Font.TryGetGlyph(Letter,out var Glyph));
            var (Left,Top)=((int)MathF.Round(Glyph.U0*Font.AtlasWidth),(int)MathF.Round(Glyph.V0*Font.AtlasHeight));
            var (Right,Bottom)=((int)MathF.Round(Glyph.U1*Font.AtlasWidth),(int)MathF.Round(Glyph.V1*Font.AtlasHeight));
            var Count=0;
            for(var Y=Top;Y<Bottom;Y++){
                for(var X=Left;X<Right;X++){ if(Font.Distance[Y*Font.AtlasWidth+X]>=128){ Count++; } }
            }
            var Em=(Right-Left)/(Glyph.PlaneRight-Glyph.PlaneLeft);
            return Count/(Em*Em*Glyph.Advance);
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 描画の上限の8割以下に収まる(){
        var Menu=Cut();
        foreach(var State in Explore(Menu)){
            var Reports=new List<string>();
            var Mesh=UiShapeSamples.Mesh(Reports);
            Mesh.Build([new("画面",Paint(Menu,State))],1f,Vector2.Zero);
            Assert.InRange(Mesh.Vertices.Count,1,RenderScreenLayer.MaximumVertices*8/10);
            Assert.InRange(Mesh.Batches.Count,1,RenderScreenLayer.MaximumBatches*8/10);
            //字体が何種類あっても、1 枚の絵にまとまる
            Assert.Single(Mesh.Batches.Select(static Batch=>Batch.Texture).Distinct());
            Assert.Empty(Reports);
        }
    }
}
