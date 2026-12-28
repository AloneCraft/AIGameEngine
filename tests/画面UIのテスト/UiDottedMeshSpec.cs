using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Ui;
using static CSharpGameEngine.Tests.UiShapeSamples;
namespace CSharpGameEngine.Tests;
/// <summary>ドット絵の画面の三角形。1 点は、全部塗るか、全部塗らないかのどちらかになる。答えは、点の中央が形の中にあるかで決める。</summary>
public class UiDottedMeshSpec{
    private const float Dot=3f;
    private const float Close=1e-3f;
    private static readonly Vector2 Origin=new(100f,50f);
    private static readonly Vector4 Red=new(1f,0f,0f,0.5f);
    private static UiMesh Dotted(params UiDraw[]Draws){
        var Result=Mesh((List<string>?)null);
        Result.Build([new("画面",Draws)],Dot,Origin,true);
        return Result;
    }
    /// <summary>塗った点と、その中央で読む絵の場所。どの三角形も、点の目に乗った四角の半分でなければならない。</summary>
    private static Dictionary<(int X,int Y),Vector2>DotsOf(UiMesh Mesh,Vector4?Color=null){
        var Result=new Dictionary<(int X,int Y),Vector2>();
        foreach(var Quad in Mesh.Vertices.Chunk(6)){
            var Places=Array.ConvertAll(Quad,static Vertex=>(Vertex.Position-Origin)/Dot);
            Assert.All(Places,static Place=>Assert.True(Vector2.Distance(Place,new(MathF.Round(Place.X),MathF.Round(Place.Y)))<Close,$"{Place} は点の目に乗っていない"));
            var From=Places.Aggregate(Vector2.Min);
            var To=Places.Aggregate(Vector2.Max);
            //2 枚の三角形で、四角をちょうど 1 回塗る
            Assert.Equal((To.X-From.X)*(To.Y-From.Y),Places.Chunk(3).Sum(static Item=>MathF.Abs(Cross(Item[1]-Item[0],Item[2]-Item[0]))*0.5f),2);
            var Start=Array.FindIndex(Places,Place=>Vector2.Distance(Place,From)<Close);
            var Right=Array.FindIndex(Places,Place=>Vector2.Distance(Place,new(To.X,From.Y))<Close);
            var Below=Array.FindIndex(Places,Place=>Vector2.Distance(Place,new(From.X,To.Y))<Close);
            var Across=(Quad[Right].Uv-Quad[Start].Uv)/(To.X-From.X);
            var Down=(Quad[Below].Uv-Quad[Start].Uv)/(To.Y-From.Y);
            if(Color is { }Wanted){ Assert.All(Quad,Vertex=>Assert.Equal(Wanted.W,Vertex.Color.W)); }
            for(var Y=(int)MathF.Round(From.Y);Y<(int)MathF.Round(To.Y);Y++){
                for(var X=(int)MathF.Round(From.X);X<(int)MathF.Round(To.X);X++){
                    Assert.True(Result.TryAdd((X,Y),Quad[Start].Uv+Across*(X+0.5f-From.X)+Down*(Y+0.5f-From.Y)),$"{X},{Y} を 2 回塗る");
                }
            }
        }
        return Result;
    }
    /// <summary>点の中央が中にあるか。辺の近くすぎて決められない時は <see langword="null"/>。</summary>
    private static bool?Holds(Vector2[]Points,Vector2 At){
        var Inside=false;
        for(var Index=0;Index<Points.Length;Index++){
            var (From,To)=(Points[Index],Points[(Index+1)%Points.Length]);
            if(DistanceTo(From,To,At)<Close){ return null; }
            if(From.Y>At.Y!=To.Y>At.Y&&At.X<From.X+(At.Y-From.Y)/(To.Y-From.Y)*(To.X-From.X)){ Inside=!Inside; }
        }
        return Inside;
    }
    private static float DistanceTo(Vector2 From,Vector2 To,Vector2 At){
        var Edge=To-From;
        return Vector2.Distance(At,From+Edge*Math.Clamp(Vector2.Dot(At-From,Edge)/Edge.LengthSquared(),0f,1f));
    }
    private static void Same(Func<Vector2,bool?>Expected,Dictionary<(int X,int Y),Vector2>Actual,string Name){
        var Count=0;
        for(var Y=-20;Y<120;Y++){
            for(var X=-20;X<160;X++){
                if(Expected(new(X+0.5f,Y+0.5f)) is not { }Wanted){ continue; }
                if(Wanted){ Count++; }
                Assert.True(Wanted==Actual.ContainsKey((X,Y)),$"{Name}: {X},{Y} は {Wanted} のはず");
            }
        }
        Assert.True(Count>0,Name);
    }
    private static Vector2[]Star(Vector2 Center)=>[.. Enumerable.Range(0,10).Select(Index=>Center+(18f-Index%2*10f)*new Vector2(MathF.Sin(Index*MathF.PI/5f+0.1f),-MathF.Cos(Index*MathF.PI/5f+0.1f)))];

    [Fact,Trait("Category","Unit")]
    public void 四角は点の目にそろい細い線も消えない(){
        var Mesh=Dotted(new UiDraw(UiDrawKind.Fill,new(10.4f,20.6f),new(30.5f,8f),Red));
        var Dots=DotsOf(Mesh,Red);
        //左上を丸め、大きさは切り上げる
        Assert.Equal(31*8,Dots.Count);
        Assert.True(Dots.ContainsKey((10,21))&&Dots.ContainsKey((40,28)));
        Assert.Equal("PixelSheet",Assert.Single(Mesh.Batches).Shading.ToString());
        Assert.Equal((Dot,Origin),(Mesh.Batches[0].PixelScale,Mesh.Batches[0].PixelOrigin));
        //計算の誤差で 1 点増えない
        Assert.Equal(13,DotsOf(Dotted(new UiDraw(UiDrawKind.Fill,new(0f,0f),new(13.000001f,1f),Red))).Count);
        Assert.Equal(6,DotsOf(Dotted(new UiDraw(UiDrawKind.Fill,new(0f,0f),new(6f,0.2f),Red))).Count);
        Assert.Empty(Dotted(new UiDraw(UiDrawKind.Fill,new(0f,0f),new(6f,0f),Red)).Vertices);
    }
    [Fact,Trait("Category","Unit")]
    public void 動いている途中も点の目にそろう(){
        UiDraw Moved(float X)=>new(UiDrawKind.Fill,new(10.4f,20f),new(5f,5f),Red){ Turn=Matrix3x2.CreateTranslation(X,0f) };
        Assert.Equal(10,DotsOf(Dotted(Moved(0.4f))).Keys.Min(static Item=>Item.X));
        Assert.Equal(11,DotsOf(Dotted(Moved(0.6f))).Keys.Min(static Item=>Item.X));
        //字も同じ量だけ動く
        UiDraw Text(float X)=>new(UiDrawKind.Text,new(10.4f,20.6f),Vector2.One,Vector4.One,Body,"灯守",11f){ Turn=Matrix3x2.CreateTranslation(X,0f) };
        var Still=Dotted(Text(0f)).Vertices;
        foreach(var (Shift,Expected) in new[]{(0.4f,0f),(0.6f,Dot)}){
            var Actual=Dotted(Text(Shift)).Vertices;
            Assert.Equal(Still.Count,Actual.Count);
            for(var Index=0;Index<Still.Count;Index++){ Assert.True(Vector2.Distance(Still[Index].Position+new Vector2(Expected,0f),Actual[Index].Position)<0.01f); }
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 傾いた形も点ごとに塗る(){
        var Turn=Matrix3x2.CreateRotation(0.31f,new(40.3f,40.2f));
        Vector2[]Box=[new(20.3f,30.2f),new(60.3f,30.2f),new(60.3f,50.2f),new(20.3f,50.2f)];
        var Tilted=Array.ConvertAll(Box,Point=>Vector2.Transform(Point,Turn));
        Same(At=>Holds(Tilted,At),DotsOf(Dotted(new UiDraw(UiDrawKind.Fill,Box[0],new(40f,20f),Red){ Turn=Turn }),Red),"傾いた四角");
        (string Name,Vector2[]Points)[]Cases=[
            ("三角",[new(10.2f,10.3f),new(70.1f,22.4f),new(25.3f,60.6f)]),
            ("逆回り",[new(25.3f,60.6f),new(70.1f,22.4f),new(10.2f,10.3f)]),
            ("へこみ",[new(0.2f,0.3f),new(60.2f,0.3f),new(60.2f,60.3f),new(30.1f,20.4f),new(0.2f,60.3f)]),
            ("星",Star(new(50.3f,40.2f))),
        ];
        foreach(var (Name,Points) in Cases){
            Same(At=>Holds(Points,At),DotsOf(Dotted(new UiDraw(UiDrawKind.Fill,Vector2.Zero,Vector2.One,Red){ Points=Points }),Red),Name);
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 多角形の縁は太さの分だけ塗る(){
        Vector2[]Points=[new(10.2f,10.3f),new(90.1f,22.4f),new(70.3f,60.6f),new(20.3f,55.2f)];
        foreach(var (Written,Width) in new[]{(4f,4f),(0.3f,1f)}){
            bool?Expected(Vector2 At){
                if(Holds(Points,At) is not { }Inside){ return null; }
                if(!Inside){ return false; }
                var Near=Enumerable.Range(0,Points.Length).Min(Index=>MathF.Abs(Cross(Vector2.Normalize(Points[(Index+1)%Points.Length]-Points[Index]),At-Points[Index])));
                if(MathF.Abs(Near-Width)<Close){ return null; }
                return Near<Width;
            }
            Same(Expected,DotsOf(Dotted(new UiDraw(UiDrawKind.Fill,Vector2.Zero,Vector2.One,Red){ Points=Points,LineWidth=Written })),$"縁 {Written}");
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 切り抜いた形も点ごとに塗る(){
        Vector2[]Window=[new(30.2f,5.3f),new(80.4f,30.1f),new(30.3f,55.2f)],Other=[new(0.2f,20.3f),new(100.2f,20.3f),new(100.2f,45.3f),new(0.2f,45.3f)];
        var Clips=new[]{Window,Other};
        bool?Seen(Vector2 At,Vector2[]Shape){
            bool?[]All=[Holds(Shape,At),Holds(Window,At),Holds(Other,At)];
            if(All.Contains(null)){ return null; }
            return All.All(static Item=>Item==true);
        }
        Vector2[]Box=[new(20f,10f),new(70f,10f),new(70f,50f),new(20f,50f)];
        Same(At=>Seen(At,Box),DotsOf(Dotted(new UiDraw(UiDrawKind.Fill,Box[0],new(50f,40f),Red){ Clips=Clips }),Red),"四角");
        var Shape=Star(new(45.3f,35.2f));
        Same(At=>Seen(At,Shape),DotsOf(Dotted(new UiDraw(UiDrawKind.Fill,Vector2.Zero,Vector2.One,Red){ Points=Shape,Clips=Clips })),"星");
    }
    [Fact,Trait("Category","Unit")]
    public void 絵は傾けても元の絵の点を読む(){
        //16×16 の絵を、1 点ずつそのまま出した時の場所を答えにする
        var Straight=DotsOf(Dotted(new UiDraw(UiDrawKind.Image,new(20f,20f),new(16f,16f),Vector4.One,"絵")));
        Assert.Equal(256,Straight.Count);
        var Turn=Matrix3x2.CreateRotation(0.4f,new(28f,28f));
        Assert.True(Matrix3x2.Invert(Turn,out var Back));
        var Tilted=DotsOf(Dotted(new UiDraw(UiDrawKind.Image,new(20f,20f),new(16f,16f),Vector4.One,"絵"){ Turn=Turn }));
        Assert.InRange(Tilted.Count,230,280);
        var Texel=Vector2.Distance(Straight[(20,20)],Straight[(21,20)]);
        foreach(var ((X,Y),Uv) in Tilted){
            var Local=Vector2.Transform(new Vector2(X+0.5f,Y+0.5f),Back);
            var Expected=Straight[(20,20)]+(Local-new Vector2(20.5f))*Texel;
            Assert.True(Vector2.Distance(Expected,Uv)<Texel*0.02f,$"{X},{Y}");
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 字は点の目に合わせて読む描き方で今までと同じ所に出る(){
        //字の四角は余白で重なるので、1 字ずつ調べる
        foreach(var (Text,Place) in new[]{("旅",new Vector2(10.4f,20.6f)),("。",new(11.7f,3f)),("\nも",new(0f,7.3f)),("暮",new(200.1f,150.9f))}){
            var Line=new UiDraw(UiDrawKind.Text,Place,Vector2.One,Vector4.One,Body,Text,11f);
            var Usual=Mesh((List<string>?)null);
            Usual.Build([new("画面",[Line])],Dot,Origin);
            var Actual=Dotted(Line);
            Assert.Equal("PixelSheet",Assert.Single(Actual.Batches).Shading.ToString());
            Assert.Equal(6,Usual.Vertices.Count);
            var Corners=Usual.Vertices.Select(static Vertex=>((Vertex.Position-Origin)/Dot,Vertex.Uv)).ToArray();
            var (From,FromUv)=Corners.MinBy(static Corner=>Corner.Item1.X+Corner.Item1.Y);
            var (To,ToUv)=Corners.MaxBy(static Corner=>Corner.Item1.X+Corner.Item1.Y);
            var Dots=DotsOf(Actual);
            //塗るのは、中央が字の四角の中に入る点。どの点も、今までの描き方がその中央で読む所を読む
            var Middles=Enumerable.Range((int)From.X-1,(int)(To.X-From.X)+4).SelectMany(X=>Enumerable.Range((int)From.Y-1,(int)(To.Y-From.Y)+4).Select(Y=>(X,Y)))
                .Where(Item=>Item.X+0.5f>=From.X&&Item.X+0.5f<To.X&&Item.Y+0.5f>=From.Y&&Item.Y+0.5f<To.Y);
            Assert.Equal(Middles.Order(),Dots.Keys.Order());
            Assert.All(Dots,Item=>{
                var Wanted=FromUv+(new Vector2(Item.Key.X+0.5f,Item.Key.Y+0.5f)-From)/(To-From)*(ToUv-FromUv);
                Assert.True(Vector2.Distance(Item.Value,Wanted)*UiSheet.Side<0.02f,$"{Item.Key} が {Vector2.Distance(Item.Value,Wanted)*UiSheet.Side} だけ違う所を読む");
                //読む所は、絵の点の 1024 分の 1 の目の真ん中。境から離れた所を読めば、点の中の画素の答えが割れない
                foreach(var Part in new[]{Item.Value.X,Item.Value.Y}){
                    var Rest=Part*UiSheet.Side*1024f;
                    Assert.InRange(Rest-MathF.Floor(Rest),0.25f,0.75f);
                }
            });
        }
    }
}
