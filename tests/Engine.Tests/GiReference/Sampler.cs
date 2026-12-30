using Target=AIGameEngine.GiReference.Sampler;

namespace AIGameEngine.GiReference.Tests;

public sealed class Sampler{
    [Fact,Trait("Category","Unit")]
    public void Next(){
        {
            //同じ番号からは同じ値、違う番号からは違う値
            var (A,B)=(new Target(1,2,3,4),new Target(1,2,3,4));
            Assert.Equal(A.Next(),B.Next());
            Assert.Equal(A.Next(),B.Next());
            double First(ulong Seed,int Pixel,int Batch,int Index)=>new Target(Seed,Pixel,Batch,Index).Next();
            Assert.Equal(5,new[]{First(1,2,3,4),First(2,2,3,4),First(1,3,3,4),First(1,2,4,4),First(1,2,3,5)}.Distinct().Count());
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Next2(){
        {
            //256 個の点は、縦横どう 256 等分しても、1 つの升に 1 つずつ入る（かたよりの少ない並びの性質）
            for(var Dimension=0;Dimension<20;Dimension++){
                var Points=Enumerable.Range(0,256).Select(I=>{
                    var Random=new Target(9,5,1,I);
                    for(var K=0;K<Dimension;K++){Random.Next2();}
                    return Random.Next2();
                }).ToArray();
                Assert.All(Points,static Item=>Assert.True(Item is {A:>0 and <1,B:>0 and <1}));
                for(var Wide=1;Wide<=256;Wide*=2){
                    var Tall=256/Wide;
                    Assert.Equal(256,Points.Select(Item=>((int)(Item.A*Wide),(int)(Item.B*Tall))).Distinct().Count());
                }
            }
        }
        {
            //別の次元の値どうしに、つながりが無い
            var Pairs=Enumerable.Range(0,64).SelectMany(static Batch=>Enumerable.Range(0,256).Select(I=>{
                var Random=new Target(3,1,Batch,I);
                return (Random.Next2().A-0.5,Random.Next2().A-0.5);
            })).ToArray();
            Assert.True(Math.Abs(Pairs.Average(static Item=>Item.Item1*Item.Item2)*12)<0.03);
        }
    }
}
