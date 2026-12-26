using System.Numerics;
using CSharpGameEngine.Import.Gltf;
using CSharpGameEngine.Recipes.Cook;
using CSharpGameEngine.Runtime.Windows;
using StbImageSharp;

namespace CSharpGameEngine.Recipes.Tests;

/// <summary>作り方から焼いた素材。</summary>
public sealed class RecipeCookerSpec {
    private const string Rock="""{"recipe":"Rock","seed":3,"settings":{"Detail":12,"Stretch":[1.5,0.75,1]}}""";
    private const string Flag="""{"recipe":"Flag","seed":5,"seconds":2,"settings":{"Columns":16,"Rows":10}}""";
    private const string Puff="""{"recipe":"SmokePictures","seed":2,"seconds":0.5,"frames":6,"columns":3,"size":24,"settings":{"Resolution":16,"Warmup":0.5}}""";

    public static TheoryData<string>Kinds=>[Rock,Flag,Puff];
    [Theory,MemberData(nameof(Kinds))]public void Cook(string Recipe){
        using var Kitchen=new Kitchen();
        var First=Kitchen.Bake(Recipe);
        Assert.NotEmpty(First);
        // 時計が進んでから焼き直す。
        Thread.Sleep(1100);
        var Second=Kitchen.Bake(Recipe);
        {
            //同じ種からは、1 バイトも違わない
            Assert.Equal(First.Keys,Second.Keys);
            foreach(var (Name,Bytes) in First){ Assert.True(Bytes.AsSpan().SequenceEqual(Second[Name]),$"{Name} が 2 回目で変わった"); }
        }
        {
            //種を変えると、違う物になる
            var Other=Kitchen.Bake(Recipe.Replace("\"seed\":","\"seed\":9"));
            foreach(var (Name,Bytes) in First){ Assert.False(Bytes.AsSpan().SequenceEqual(Other[Name]),$"{Name} が種で変わらない"); }
        }
    }

    [Fact]public void Shape(){
        using var Kitchen=new Kitchen();
        var (Source,Recipe,Loaded)=Kitchen.Open(Rock);
        using(Loaded){
            var Wanted=new ProceduralShape();
            var Random=Source.Random();
            ((IShapeRecipe)Recipe).Make(Wanted,ref Random);
            var Mesh=Wanted.ToStage(false)!.Value;
            var Baked=Kitchen.Bake(Rock,"Assets/石/大きい石.cgerecipe");
            {
                //Assets の中の分け方のまま、Baked に置く
                Assert.Equal("Assets/Baked/石/大きい石.glb",Assert.Single(Baked.Keys));
            }
            {
                //エンジンの読み取り側で読むと、元の形に戻る
                var Read=GltfImporter.ImportGlbScene(new MemoryStream(Baked.Values.Single()));
                Assert.True(Read.Success,string.Join(Environment.NewLine,Read.Diagnostics));
                var Found=Assert.Single(Read.Scene!.Meshes);
                Assert.Equal(Mesh.Positions.ToArray(),Found.Positions);
                Assert.Equal(Mesh.Normals.ToArray(),Found.Normals);
                Assert.Equal(Mesh.Tangents.ToArray(),Found.Tangents);
                Assert.Equal(Mesh.Uvs.ToArray(),Found.Uvs);
                Assert.Equal(Mesh.Indices.ToArray(),Found.Indices);
            }
            {
                //設定が効いている。横に長く、上下に短い
                var Size=Mesh.Positions.Aggregate(Vector3.Max)-Mesh.Positions.Aggregate(Vector3.Min);
                Assert.True(Size.X>Size.Z*1.2f&&Size.Z>Size.Y);
                Assert.Equal(6*13*13,Mesh.Positions.Count);
            }
        }
    }

    public static TheoryData<string,float,float>Motions=>new(){ { "Flag",0.002f,0f },{ "Flag",0.02f,0.5f },{ "Slide",0.001f,0f } };
    [Theory,MemberData(nameof(Motions))]public void Motion(string Name,float Tolerance,float Blend){
        using var Kitchen=new Kitchen();
        var Json=FormattableString.Invariant($$"""{"recipe":"{{Name}}","seed":5,"seconds":2,"blend":{{Blend}},"tolerance":{{Tolerance}}}""");
        var Clip=MotionClip.Read(new MemoryStream(Kitchen.Bake(Json)["Assets/Baked/Made.cgemotion"]));
        var (Source,Recipe,Loaded)=Kitchen.Open(Json);
        using(Loaded){
            var Shape=new ProceduralShape();
            var Random=Source.Random();
            ((IMotionRecipe)Recipe).Start(Shape,ref Random);
            var Points=Shape.ToStage(false)!.Value.Positions.ToArray();
            var Frames=new List<Vector3[]>{ (Vector3[])Points.Clone() };
            for(var Tick=0;Tick<150;Tick++){
                ((IMotionRecipe)Recipe).Step(Points,Tick/60f,1f/60f,ref Random);
                if(Tick%2==1){ Frames.Add((Vector3[])Points.Clone()); }
            }
            var Shown=new Vector3[Points.Length];
            {
                //形はそのままで、2 秒ある
                Assert.Equal((61,30f,2f),(Clip.FrameCount,Clip.FramesPerSecond,Clip.Length));
                Assert.Equal(Shape.ToStage(false)!.Value.Indices.ToArray(),Clip.Indices);
            }
            {
                //つないでいない所は、どのコマも、続けて計算した動きと決めた幅で合う
                var Start=(int)(Blend*30f);
                var Moved=0f;
                for(var Frame=Start;Frame<60;Frame++){
                    Clip.Sample(Frame/30f,Shown);
                    Assert.InRange(Apart(Frames[Frame],Shown),0f,Tolerance);
                    Moved=MathF.Max(Moved,Apart(Frames[Frame],Frames[Start]));
                }
                Assert.True(Moved>Tolerance*20f,$"動きが小さい: {Moved}");
            }
            if(Blend>0f){
                //最後のコマは最初のコマと同じで、つなぎ目の動きは、ほかの所より大きく跳ばない
                var Next=new Vector3[Points.Length];
                Clip.Sample(0f,Shown);
                Clip.Sample(Clip.Length,Next);
                Assert.InRange(Apart(Shown,Next),0f,Tolerance*2f);
                var Largest=Enumerable.Range(16,43).Max(Frame=>Apart(Frames[Frame],Frames[Frame+1]));
                Clip.Sample(Clip.Length-1f/30f,Shown);
                Assert.InRange(Apart(Shown,Next),0f,Largest*1.5f+Tolerance*2f);
            }
            {
                //コマの間は、なめらかに続く
                Clip.Sample(0.75f,Shown);
                var Half=Frames[22].Zip(Frames[23],static (Before,After)=>(Before+After)*0.5f).ToArray();
                Assert.InRange(Apart(Half,Shown),0f,Tolerance+Apart(Frames[22],Frames[23])*0.5f);
            }
        }
        if(Name=="Slide"){
            //まっすぐ動く間は、曲がる所と端のコマだけで足りる
            Assert.InRange(Clip.Keys.Length,3,6);
        }
    }
    private static float Apart(Vector3[]Left,Vector3[]Right)=>Left.Zip(Right,Vector3.Distance).Max();

    [Fact]public void Picture(){
        using var Kitchen=new Kitchen();
        {
            //コマは左上から右へ、次の段へ並び、色は sRGB で書く
            var Baked=Kitchen.Bake("""{"recipe":"Dials","seconds":1,"frames":5,"columns":3,"size":8}""");
            var Color=ImageResult.FromMemory(Baked["Assets/Baked/Made.png"],ColorComponents.RedGreenBlueAlpha);
            var Glow=ImageResult.FromMemory(Baked["Assets/Baked/Made.glow.png"],ColorComponents.RedGreenBlueAlpha);
            Assert.Equal((24,16,24,16),(Color.Width,Color.Height,Glow.Width,Glow.Height));
            for(var Frame=0;Frame<5;Frame++){
                var (Left,Top)=(Frame%3*8,Frame/3*8);
                var Part=Frame/5f;
                Assert.InRange(At(Color,Left+1,Top+3)[3],Part*255f-3f,Part*255f+3f);
                if(Frame>0){ Assert.Equal([188,0,0],At(Color,Left+1,Top+3)[..3]); }
                Assert.Equal(0,At(Color,Left+6,Top+3)[3]);
                Assert.InRange(At(Glow,Left+6,Top+3)[0],Srgb(1f-Part)-3f,Srgb(1f-Part)+3f);
                Assert.True(At(Glow,Left+6,Top+7)[2]>At(Glow,Left+6,Top)[2]);
            }
            // 使わないコマは空く。
            Assert.Equal(0,At(Color,17,11)[3]);
        }
        {
            //煙は、下から上へ伸びる
            var Baked=Kitchen.Bake("""{"recipe":"SmokePictures","seconds":1,"frames":4,"columns":4,"size":32,"settings":{"Resolution":20,"Warmup":0.2}}""");
            var Color=ImageResult.FromMemory(Baked["Assets/Baked/Made.png"],ColorComponents.RedGreenBlueAlpha);
            float Top(int Frame)=>Enumerable.Range(0,32).First(Row=>Enumerable.Range(0,32).Any(Column=>At(Color,Frame*32+Column,Row)[3]>40));
            Assert.True(Top(3)<Top(0)-6f,$"{Top(0)} → {Top(3)}");
            Assert.Contains("Assets/Baked/Made.glow.png",Baked.Keys);
            Assert.InRange(Enumerable.Range(0,32).Max(Row=>(int)At(Color,96+16,Row)[3]),150,255);
            //箱の外に当たる絵の角には、何もない
            Assert.Equal(0,At(Color,96,0)[3]);
        }
        {
            //終わりと始めをつなぐと、最後のコマから最初のコマへの変わり方が、ほかの所と同じくらいになる
            const string Loop="""{"recipe":"SmokePictures","seconds":0.8,"frames":8,"columns":8,"size":24,"blend":0.4,"settings":{"Resolution":16,"Warmup":1.5}}""";
            var Color=ImageResult.FromMemory(Kitchen.Bake(Loop)["Assets/Baked/Made.png"],ColorComponents.RedGreenBlueAlpha);
            float Between(int One,int Two)=>Enumerable.Range(0,24*24).Average(Index=>MathF.Abs(At(Color,One*24+Index%24,Index/24)[3]-At(Color,Two*24+Index%24,Index/24)[3]));
            var Usual=Enumerable.Range(0,7).Average(Frame=>Between(Frame,Frame+1));
            Assert.InRange(Between(7,0),0f,Usual*1.6f);
        }
    }
    private static float Srgb(float Value){
        if(Value<=0f){ return 0f; }
        return (1.055f*MathF.Pow(Value,1f/2.4f)-0.055f)*255f;
    }
    private static byte[]At(ImageResult Image,int X,int Y)=>Image.Data[((Y*Image.Width+X)*4)..((Y*Image.Width+X)*4+4)];

    [Fact]public void Mistakes(){
        using var Kitchen=new Kitchen();
        {
            //直す所が分かる知らせを返し、何も書かない
            Assert.StartsWith("Made.cgerecipe: error RCP001: 'recipe'",Kitchen.Fail("{}"));
            Assert.StartsWith("Made.cgerecipe: error RCP001: 'sed'",Kitchen.Fail("""{"recipe":"Rock","sed":1}"""));
            Assert.StartsWith("Made.cgerecipe: error RCP001: 'seconds'",Kitchen.Fail("""{"recipe":"Flag","seconds":-1}"""));
            Assert.StartsWith("Made.cgerecipe: error RCP001: The file",Kitchen.Fail("{"));
            var Missing=Kitchen.Fail("""{"recipe":"Rok"}""");
            Assert.StartsWith("Made.cgerecipe: error RCP002:",Missing);
            Assert.Contains("Rock",Missing);
            Assert.StartsWith("Made.cgerecipe: error RCP004: Rock has no public field 'Radios'",Kitchen.Fail("""{"recipe":"Rock","settings":{"Radios":1}}"""));
            Assert.StartsWith("Made.cgerecipe: error RCP004: 'Radius'",Kitchen.Fail("""{"recipe":"Rock","settings":{"Radius":"big"}}"""));
            Assert.StartsWith("Made.cgerecipe: error RCP005:",Kitchen.Fail("""{"recipe":"Dials","size":4096,"frames":64}"""));
            Assert.StartsWith("Made.cgerecipe: error RCP006:",Kitchen.Fail("""{"recipe":"Nothing"}"""));
            Assert.StartsWith("Made.cgerecipe: error RCP008:",Kitchen.Fail("""{"recipe":"Vanish"}"""));
            Assert.StartsWith("Made.cgerecipe: error RCP009:",Kitchen.Fail("""{"recipe":"Slide","tolerance":0.00001}"""));
        }
        {
            //同じ短い名前が 2 つあれば、長い名前で選ぶ
            Kitchen.Write("Recipes/Other.cs","namespace Other;\npublic sealed class Rock:CSharpGameEngine.Recipes.IShapeRecipe {\n    public void Make(CSharpGameEngine.Runtime.Windows.ProceduralShape Shape,ref CSharpGameEngine.Effects.EffectRandom Random)=>Shape.Box(default,System.Numerics.Vector3.One);\n}\n");
            Assert.StartsWith("Made.cgerecipe: error RCP003:",Kitchen.Fail("""{"recipe":"Rock"}"""));
            Assert.Single(Kitchen.Bake("""{"recipe":"Other.Rock"}"""));
        }
        {
            //C# の誤りは、そのファイルと行で知らせる
            var Wrong=Kitchen.Write("Recipes/Wrong.cs","namespace Samples;\npublic sealed class Wrong {\n    int Value=\"text\";\n}\n");
            Assert.StartsWith($"{Wrong}(3,15): error CS0029:",Kitchen.Fail("""{"recipe":"Rock"}"""));
        }
        {
            //レシピのフォルダーがなくても、備え付けの煙は焼ける
            using var Empty=new Kitchen(HasSamples:false);
            Assert.NotEmpty(Empty.Bake(Puff));
        }
    }
}
