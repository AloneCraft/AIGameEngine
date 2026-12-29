using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Ui;
using static CSharpGameEngine.Tests.UiShapeSamples;
namespace CSharpGameEngine.Tests;
/// <summary>描く物の並びから作った三角形。答えは、多角形の面積と、今ある字の並べ方から作る。</summary>
public class UiMeshSpec{
    private static readonly Vector4 Red=new(1f,0f,0f,1f);
    private static UiDraw Shape(params Vector2[]Points)=>new(UiDrawKind.Fill,Vector2.Zero,Vector2.One,Red){ Points=Points };
    private static UiDraw Text(string Text,Vector2 Place,float Size,string Font=Body)=>new(UiDrawKind.Text,Place,Vector2.One,Vector4.One,Font,Text,Size);
    private static (int Way,float Red)Decoded(RenderScreenVertex Vertex)=>((int)MathF.Floor(Vertex.Color.X),(Vertex.Color.X-MathF.Floor(Vertex.Color.X)-0.25f)*2f);

    [Fact,Trait("Category","Unit")]
    public void 傾きの無い四角は画素にそろえる(){
        var Mesh=UiShapeSamples.Mesh(new UiDraw(UiDrawKind.Fill,new(10.4f,20.6f),new(30.5f,8f),new(0.25f,0.5f,0.75f,0.5f)));
        //左上だけを丸め、大きさは丸めない。帯は付けない
        Assert.Equal([new(10f,21f),new(40.5f,21f),new(10f,29f),new(40.5f,21f),new(40.5f,29f),new(10f,29f)],Mesh.Vertices.Select(static Vertex=>Vertex.Position));
        Assert.All(Mesh.Vertices,static Vertex=>{
            Assert.Equal((0,0.25f),Decoded(Vertex));
            Assert.Equal((0.5f,0.75f,0.5f),(Vertex.Color.Y,Vertex.Color.Z,Vertex.Color.W));
        });
        //倍率と原点
        var Scaled=UiShapeSamples.Mesh((List<string>?)null);
        Scaled.Build([new("画面",[new(UiDrawKind.Fill,new(10f,20f),new(30f,8f),Red)])],1.5f,new(100f,50f));
        Assert.Equal(new Vector2(115f,80f),Scaled.Vertices[0].Position);
        Assert.Equal(new Vector2(160f,92f),Scaled.Vertices[4].Position);
    }
    [Fact,Trait("Category","Unit")]
    public void 傾きの無い字は今までと同じ場所に出る(){
        foreach(var (Line,Size,Place) in new[]{("上書き保存(S)",22f,new Vector2(38.3f,127.6f)),("2 行の\n文です",31f,new Vector2(0f,0f))}){
            var Expected=new List<RenderScreenVertex>();
            ScreenTextLayout.Append(Expected,Font(Body)!,Line,Size,TextAlignment.Left,new(MathF.Round(Place.X),MathF.Round(Place.Y)),Vector4.One);
            var Actual=UiShapeSamples.Mesh(Text(Line,Place,Size)).Vertices;
            Assert.Equal(Expected.Count,Actual.Count);
            for(var Index=0;Index<Actual.Count;Index++){ Assert.True(Vector2.Distance(Expected[Index].Position,Actual[Index].Position)<0.01f); }
        }
    }
    /// <summary>1 枚の絵へ写した字を、元の字体の絵と 1 点ずつ比べる。</summary>
    private static void SheetHolds(UiMesh Mesh,string Line,string Name){
        var Font=UiShapeSamples.Font(Name)!;
        var Side=Mesh.Batches[0].Texture.Width;
        var Quads=Mesh.Vertices.Chunk(6).ToArray();
        var Index=0;
        foreach(var Rune in Line.EnumerateRunes()){
            Assert.True(Font.TryGetGlyph(Rune.Value,out var Glyph));
            if(!Glyph.HasQuad){ continue; }
            var Quad=Quads[Index++];
            var Channel=(Decoded(Quad[0]).Way-1)&3;
            var (From,Own)=(Quad[0].Uv*Side,new Vector2(Glyph.U0*Font.AtlasWidth,Glyph.V0*Font.AtlasHeight));
            var Size=(Quad[4].Uv-Quad[0].Uv)*Side;
            for(var Y=0;Y<(int)MathF.Round(Size.Y);Y++){
                for(var X=0;X<(int)MathF.Round(Size.X);X++){
                    var Expected=Font.Distance[((int)MathF.Round(Own.Y)+Y)*Font.AtlasWidth+(int)MathF.Round(Own.X)+X];
                    var Actual=Mesh.Batches[0].Texture.Pixels[(((int)MathF.Round(From.Y)+Y)*Side+(int)MathF.Round(From.X)+X)*4+Channel];
                    if(Expected!=Actual){ Assert.Fail($"「{Rune}」の {X},{Y} が {Expected} ではなく {Actual}"); }
                }
            }
        }
        Assert.Equal(Quads.Length,Index);
    }
    [Fact,Trait("Category","Unit")]
    public void 字をまとめた絵は元の字と同じ点になる(){
        const string Line="新規作成別の窓で開く上書き保存道具設定ABCabc012";
        SheetHolds(UiShapeSamples.Mesh(Text(Line,Vector2.Zero,40f)),Line,Body);
        SheetHolds(UiShapeSamples.Mesh(Text(Line,Vector2.Zero,40f,Bold)),Line,Bold);
    }
    [Fact,Trait("Category","Unit")]
    public void 絵がいっぱいになったら作り直す(){
        var All=Font(Body)!.Glyphs.Where(static Glyph=>Glyph.HasQuad).Select(static Glyph=>char.ConvertFromUtf32(Glyph.CodePoint)).ToArray();
        //字を替えながら、1 枚に入る量を大きく超えるまで描く
        var Parts=All.Chunk(400).Select(static Part=>string.Concat(Part)).ToArray();
        Assert.True(All.Length>2000);
        var Reports=new List<string>();
        var Mesh=UiShapeSamples.Mesh(Reports);
        string[]Names=[Body,"写し/"+Body,"写し2/"+Body];
        foreach(var Name in Names){
            foreach(var Part in Parts){
                Mesh.Build([new("画面",[Text(Part,Vector2.Zero,10f,Name)])],1f,Vector2.Zero);
                SheetHolds(Mesh,Part,Name);
            }
        }
        Assert.Empty(Reports);
        //1 フレームの字が 1 枚に入らなければ、知らせて、入った分だけを出す
        var Many=Names.SelectMany(Name=>Parts.Select(Part=>Text(Part,Vector2.Zero,10f,Name))).ToArray();
        Mesh.Build([new("画面",Many)],1f,Vector2.Zero,false,int.MaxValue);
        Assert.Contains(Reports,static Line=>Line.Contains("1 枚の絵に入らない"));
        Assert.NotEmpty(Mesh.Vertices);
    }
    [Fact,Trait("Category","Unit")]
    public void 変わった所だけを送る(){
        var Mesh=UiShapeSamples.Mesh((List<string>?)null);
        var Sent=new List<(int Width,int Height)>();
        void Draw(string Line){
            Mesh.Build([new("画面",[Text(Line,Vector2.Zero,20f)])],1f,Vector2.Zero);
            Mesh.Flush((_,_,_,Width,Height,Pixels)=>{
                Assert.Equal(Width*Height*4,Pixels.Length);
                Sent.Add((Width,Height));
            });
        }
        Draw("設定");
        Draw("設定");
        Assert.Single(Sent);
        Draw("設定を");
        Assert.Equal(2,Sent.Count);
        Assert.True(Sent[1].Width*Sent[1].Height<200*200);
    }
    [Fact,Trait("Category","Unit")]
    public void 多角形は面積の分だけ塗る(){
        (string Name,Vector2[]Points)[]Cases=[
            ("三角",[new(10f,10f),new(210f,40f),new(60f,160f)]),
            ("逆回り",[new(60f,160f),new(210f,40f),new(10f,10f)]),
            ("へこみ",[new(0f,0f),new(200f,0f),new(200f,200f),new(100f,60f),new(0f,200f)]),
            ("星",[.. Enumerable.Range(0,10).Select(static Index=>new Vector2(150f,150f)+(Index%2==0?140f:60f)*new Vector2(MathF.Sin(Index*MathF.PI/5f),-MathF.Cos(Index*MathF.PI/5f)))]),
            ("重なった角",[new(0f,0f),new(0f,0f),new(200f,0f),new(200f,100f),new(200f,100f),new(0f,100f),new(0f,0f)]),
        ];
        foreach(var (Name,Points) in Cases){
            var Mesh=UiShapeSamples.Mesh(Shape(Points));
            Assert.True(MathF.Abs(Coverage(Mesh)/Area(Points)-1f)<0.01f,$"{Name}: {Coverage(Mesh)} は {Area(Points)} と違う");
            //重ねて塗らない。重なると、半透明の時に濃くなる
            foreach(var Point in Enumerable.Range(0,400).Select(static Index=>new Vector2(Index%20*15.3f+1.7f,Index/20*15.1f+2.3f))){
                Assert.True(Triangles(Mesh).Count(Item=>Holds(Item,Point))<=1,$"{Name}: {Point} を 2 回塗る");
            }
        }
        //面にならない物は描かない
        Assert.Empty(UiShapeSamples.Mesh(Shape(new(0f,0f),new(10f,0f))).Vertices);
        static bool Holds(RenderScreenVertex[]Item,Vector2 Point){
            var Sides=Enumerable.Range(0,3).Select(Index=>Cross(Item[(Index+1)%3].Position-Item[Index].Position,Point-Item[Index].Position)).ToArray();
            return Sides.All(static Side=>Side>1e-3f)||Sides.All(static Side=>Side<-1e-3f);
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 斜めの辺は1画素で透明になる(){
        var Mesh=UiShapeSamples.Mesh(Shape(new(0f,0f),new(100f,50f),new(0f,100f)));
        var Clear=Mesh.Vertices.Where(static Vertex=>Vertex.Color.W==0f).Select(static Vertex=>Vertex.Position).ToArray();
        Assert.NotEmpty(Clear);
        //辺 (0,0)-(100,50) から外へ半画素。とがった先は少し伸びる
        var Outward=Vector2.Normalize(new(50f,-100f));
        Assert.Equal(0.5f,Clear.Max(Point=>Vector2.Dot(Point,Outward)),2);
        //傾いた四角にも付く。濃さは変わらない
        var Turned=UiShapeSamples.Mesh(new UiDraw(UiDrawKind.Fill,new(100f,100f),new(80f,40f),Red){ Turn=Matrix3x2.CreateRotation(0.3f) });
        Assert.Contains(Turned.Vertices,static Vertex=>Vertex.Color.W==0f);
        Assert.InRange(Coverage(Turned),3200f*0.99f,3200f*1.01f);
    }
    [Fact,Trait("Category","Unit")]
    public void 縁は内側に付く(){
        Vector2[]Points=[new(0f,0f),new(200f,0f),new(200f,100f),new(0f,100f)];
        var Mesh=UiShapeSamples.Mesh(Shape(Points) with { LineWidth=10f });
        //外 200×100 から、内 180×80 を引く
        Assert.InRange(Coverage(Mesh),5600f*0.99f,5600f*1.01f);
        Assert.All(Mesh.Vertices,static Vertex=>Assert.InRange(Vertex.Position.X,-0.51f,200.51f));
        //1 画素より細い縁は、薄くして 1 画素で描く
        Assert.InRange(Coverage(UiShapeSamples.Mesh(Shape(Points) with { LineWidth=0.5f })),300f*0.97f,300f*1.03f);
    }
    [Fact,Trait("Category","Unit")]
    public void 切り抜きの外は出ない(){
        Vector2[]Clip=[new(0f,0f),new(100f,0f),new(0f,100f)];
        var Fill=new UiDraw(UiDrawKind.Fill,Vector2.Zero,new(200f,200f),Red){ Clips=[Clip] };
        Assert.InRange(Coverage(UiShapeSamples.Mesh(Fill)),5000f*0.98f,5000f*1.02f);
        var Slope=Vector2.Normalize(new(1f,1f));
        Assert.All(UiShapeSamples.Mesh(Fill).Vertices.Where(static Vertex=>Vertex.Color.W>0f),Vertex=>Assert.True(Vector2.Dot(Vertex.Position-new Vector2(100f,0f),Slope)<0.51f));
        //角の順が逆でも同じ。2 つあれば、重なった所だけ
        Assert.InRange(Coverage(UiShapeSamples.Mesh(Fill with { Clips=[[.. Clip.Reverse()]] })),4900f,5100f);
        Vector2[]Half=[new(0f,0f),new(50f,0f),new(50f,200f),new(0f,200f)];
        Assert.InRange(Coverage(UiShapeSamples.Mesh(Fill with { Clips=[Clip,Half] })),3750f*0.97f,3750f*1.03f);
        Assert.Empty(UiShapeSamples.Mesh(Fill with { Clips=[[new(300f,300f),new(400f,300f),new(300f,400f)]] }).Vertices);
        //字も切れる
        var Line=Text("設定設定",Vector2.Zero,50f);
        Assert.All(UiShapeSamples.Mesh(Line with { Clips=[Half] }).Vertices.Where(static Vertex=>Vertex.Color.W>0f),static Vertex=>Assert.True(Vertex.Position.X<50.51f));
    }
    [Fact,Trait("Category","Unit")]
    public void 字ごとの指定(){
        var Plain=UiShapeSamples.Mesh(Text("設定開",new(100f,100f),40f)).Vertices.Chunk(6).ToArray();
        Vector2 Center(RenderScreenVertex[]Quad)=>(Quad[0].Position+Quad[4].Position)*0.5f;
        {
            //大きさを変えても、升目の中央に残り、隣の字は動かない
            var Mesh=UiShapeSamples.Mesh(Text("設定開",new(100f,100f),40f) with { Letters=[new(""),new("",Scale:0.5f),new("")] }).Vertices.Chunk(6).ToArray();
            Assert.Equal(Plain[0].Select(static Item=>Item.Position),Mesh[0].Select(static Item=>Item.Position));
            Assert.Equal(Plain[2].Select(static Item=>Item.Position),Mesh[2].Select(static Item=>Item.Position));
            Assert.True(Vector2.Distance(Center(Plain[1]),Center(Mesh[1]))<2f);
            Assert.Equal((Plain[1][4].Position.X-Plain[1][0].Position.X)*0.5f,Mesh[1][4].Position.X-Mesh[1][0].Position.X,2);
        }
        {
            //縦のずれと傾き
            var Mesh=UiShapeSamples.Mesh(Text("設定開",new(100f,100f),40f) with { Letters=[new("",Y:-7f),new("",Tilt:90f),new("")] }).Vertices.Chunk(6).ToArray();
            Assert.True(Vector2.Distance(Plain[0][0].Position-new Vector2(0f,7f),Mesh[0][0].Position)<0.01f);
            //時計回りに 90 度なら、上の辺は右の縦になる
            Assert.True(MathF.Abs(Mesh[1][0].Position.X-Mesh[1][1].Position.X)<0.01f&&Mesh[1][1].Position.Y>Mesh[1][0].Position.Y);
        }
        {
            //字の間
            var Mesh=UiShapeSamples.Mesh(Text("設定開",new(100f,100f),40f) with { Spacing=5f }).Vertices.Chunk(6).ToArray();
            Assert.Equal(Plain[2][0].Position.X+10f,Mesh[2][0].Position.X,2);
        }
        {
            //箱は字より先に全部描く。箱の色と字の色
            var Draw=Text("設定",new(100f,100f),40f) with { Color=Red,LineColor=new(0f,1f,0f,1f),Letters=[new("",Look:UiLetterLook.Inverted),new("",Look:UiLetterLook.Box)] };
            var Vertices=UiShapeSamples.Mesh(Draw).Vertices;
            var Boxes=Vertices.TakeWhile(static Vertex=>Decoded(Vertex).Way==0).ToArray();
            var Letters=Vertices.Skip(Boxes.Length).ToArray();
            Assert.Equal(12,Letters.Length);
            Assert.All(Letters,static Vertex=>Assert.NotEqual(0,Decoded(Vertex).Way));
            bool IsRed(RenderScreenVertex Vertex)=>Decoded(Vertex).Red>0.9f&&Vertex.Color.Y<0.1f;
            Assert.Equal((true,false),(IsRed(Boxes[0]),IsRed(Boxes[^1])));
            Assert.Equal((false,true),(IsRed(Letters[0]),IsRed(Letters[^1])));
            Assert.InRange(Boxes.Max(static Vertex=>Vertex.Position.X)-Boxes.Min(static Vertex=>Vertex.Position.X),80f,95f);
        }
        {
            //飾りの字体に無い字は、文の字体で出す
            Assert.False(Font(Bold)!.TryGetGlyph('魔',out _));
            var Mesh=UiShapeSamples.Mesh(Text("魔",Vector2.Zero,40f) with { Letters=[new(Bold)] });
            SheetHolds(Mesh,"魔",Body);
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 字の縁は字より先に太く描く(){
        var Draw=Text("設定",Vector2.Zero,64f) with { LineWidth=4f,LineColor=new(0f,0f,0f,1f) };
        var Quads=UiShapeSamples.Mesh(Draw).Vertices.Chunk(6).Select(static Quad=>(Decoded(Quad[0]).Way-1)>>2).ToArray();
        Assert.Equal(4,Quads.Length);
        //輪郭とみなす値は 256 分の 128。縁の分は、太さ ÷（大きさ × 広がり × 2）だけ下がる。広がりは 1/8 em
        Assert.Equal([64,64,128,128],Quads);
    }
    [Fact,Trait("Category","Unit")]
    public void 上限を超えたら飾りから省く(){
        UiDraw Fill(float X,UiRank Rank,string Part)=>new(UiDrawKind.Fill,new(X,0f),new(5f,5f),Red){ Rank=Rank,Part=Part };
        var Draws=new[]{Fill(0f,UiRank.Surface,"面の行"),Fill(10f,UiRank.Decor,"飾りの行"),Fill(20f,UiRank.Letter,"字の行"),Fill(30f,UiRank.Decor,"手前の行")};
        float[]Places(int Most,out List<string>Reports){
            Reports=[];
            var Mesh=UiShapeSamples.Mesh(Reports);
            Mesh.Build([new("試しの画面",Draws)],1f,Vector2.Zero,false,Most);
            return [.. Mesh.Vertices.Chunk(6).Select(static Quad=>Quad[0].Position.X)];
        }
        Assert.Equal([0f,10f,20f,30f],Places(24,out var Reports));
        Assert.Empty(Reports);
        Assert.Equal([0f,20f],Places(23,out Reports));
        var Line=Assert.Single(Reports);
        foreach(var Name in new[]{"試しの画面","飾りの行","手前の行"}){ Assert.Contains(Name,Line); }
        Assert.Equal([20f],Places(6,out Reports));
        Assert.Equal(2,Reports.Count);
    }
}
