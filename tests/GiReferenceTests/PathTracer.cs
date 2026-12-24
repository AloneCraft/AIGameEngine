using Target=AIGameEngine.GiReference.PathTracer;

namespace AIGameEngine.GiReference.Tests;

public sealed class PathTracer{
    private static readonly Scene Room=new([new Box(Vector.Zero,Matrix.Scale(Vector.Gray(4)),Material.Lambert(new(0.7,0.4,0.2))),new Ball(new(0.5,-1,1),Matrix.Identity,new(new(0.9,0.8,0.3),0.3,1))],[new PointLight(new(0,1.5,0),Vector.Gray(100))]);
    private static readonly Camera Camera=new(new(0,0,-1.5),Matrix.Identity,1);
    private static Picture Paint(TraceOptions Options)=>Target.Render(Room,Camera,40,24,Options);
    private static string Hash(Picture Source)=>Source.Image(static Item=>Item.Total).Hash();

    [Fact,Trait("Category","Unit")]
    public void Render(){
        var First=Paint(new(7,4,8,Threads:1));
        {
            //同じ種なら、何度計算しても、スレッドの数を変えても、1 ビットも変わらない
            Assert.Equal(Hash(First),Hash(Paint(new(7,4,8,Threads:1))));
            Assert.Equal(Hash(First),Hash(Paint(new(7,4,8,Threads:7))));
        }
        {
            //種を変えると、別の雑音の絵になる
            Assert.NotEqual(Hash(First),Hash(Paint(new(8,4,8))));
        }
        {
            //同じ組を 2 回に分けて計算しても、まとめて計算した絵と合う。足す順番による丸めの差だけを許す
            var Part=Paint(new(7,2,8));
            Part.Merge(Paint(new(7,2,8,2)));
            Assert.Equal(First.Samples,Part.Samples);
            Assert.True(GiReference.ImageComparison.MeanPercent(First.Image(static Item=>Item.Total),Part.Image(static Item=>Item.Total))<1e-5);
        }
        {
            //層の合計は、全体の絵と合う。光る面と空の無い部屋では、直接見える光は 0
            for(var I=0;I<First.Width*First.Height;I++){
                var Item=First.At(I);
                Assert.True(Item.Emission.IsZero);
                Assert.Equal(Item.Total.Luminance,(Item.Direct+Item.Diffuse+Item.Specular).Luminance,9);
            }
        }
        {
            //量を 16 倍にすると、雑音は 1/4 以下になる
            Assert.True(GiReference.Studio.NoisePercent(Paint(new(7,8,64)))<GiReference.Studio.NoisePercent(Paint(new(7,8,4)))/3);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Covered(){
        {
            //画面の下半分だけが床。境目の行は、物に当たらない所を含むので数えない
            var Floor=new Scene([new Box(new(0,-1.5,0),Matrix.Scale(new(1e9,1,1e9)),Material.Lambert(Vector.One))]);
            var Pixels=Target.Covered(Floor,new(Vector.Zero,Matrix.Identity,1),8,6);
            Assert.Equal(Enumerable.Range(32,16),Pixels);
        }
        {
            //閉じた部屋では、すべての画素を数える
            Assert.Equal(40*24,Target.Covered(Room,Camera,40,24).Length);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Estimate(){
        {
            //光を返さない床は、光と空があっても真っ黒に見える
            var Black=new Scene([new Box(new(0,-0.5,0),Matrix.Scale(new(10,1,10)),Material.Lambert(Vector.Zero))],[new PointLight(new(0,2,0),Vector.Gray(100))],Vector.One);
            Assert.True(Target.Estimate(Black,new(Vector.Up,-Vector.Up),new(1,2,16)).Mean.Total.IsZero);
        }
        {
            //標準誤差は、実際のばらつきと合う。種を 40 回変えると、平均からの差の 2 乗平均が誤差の 2 乗と近い
            var Ray=new Ray(new(0,0,-1.5),new Vector(0.2,-0.4,1).Normalized);
            var Values=Enumerable.Range(1,40).Select(Seed=>Target.Estimate(Room,Ray,new((ulong)Seed,16,16))).ToArray();
            var Mean=Values.Average(static Item=>Item.Mean.Total.Luminance);
            var Spread=Math.Sqrt(Values.Sum(Item=>Math.Pow(Item.Mean.Total.Luminance-Mean,2))/39);
            var Claimed=Math.Sqrt(Values.Average(static Item=>Item.Error*Item.Error));
            Assert.InRange(Claimed/Spread,0.7,1.4);
        }
    }
}
