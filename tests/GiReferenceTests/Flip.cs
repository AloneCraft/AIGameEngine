using Target=AIGameEngine.GiReference.Flip;

namespace AIGameEngine.GiReference.Tests;

public sealed class Flip{
    private const int Width=96,Height=64;

    private static GiReference.LinearImage Draw(Func<int,int,(int R,int G,int B)> Color){
        var Result=new GiReference.LinearImage(Width,Height);
        for(var I=0;I<Result.Count;I++){
            var (R,G,B)=Color(I%Width,I/Width);
            Result[I]=new Vector(R,G,B)/255;
        }
        return Result;
    }

    /// <summary>期待値は、論文の作者が公開している flip-evaluator 1.7 に、同じ式で作った絵を渡して得た。</summary>
    [Fact,Trait("Category","Unit")]
    public void Compare(){
        void Check(GiReference.LinearImage A,GiReference.LinearImage B,double Mean,double Worst5,double At45){
            var Seen=Target.Compare(A,B);
            Assert.Equal(Mean,Seen.Average(),4);
            Assert.Equal(Worst5,GiReference.ImageComparison.FromWorst(Seen,0.05),4);
            Assert.Equal(At45,Seen[30*Width+45],4);
        }
        static (int,int,int) Stripe(int X,int Y)=>((X*37+Y*11)%256,(X*X+Y*5)%256,(X*3+Y*Y)%256);
        {
            //細かい模様を 1 画素ずらす
            Check(Draw(Stripe),Draw(static (X,Y)=>Stripe(X+1,Y)),0.373657,0.625460,0.294596);
        }
        {
            //一様な灰色と、わずかに色の付いた灰色
            Check(Draw(static (_,_)=>(100,100,100)),Draw(static (_,_)=>(110,100,90)),0.147416,0.147426,0.147426);
        }
        {
            //なめらかな絵に、赤い四角を置く
            Check(Draw(static (X,Y)=>(X*2,Y*3,128)),Draw(static (X,Y)=>{
                if(X is >=30 and <60&&Y is >=20 and <40){return (255,0,0);}
                return (X*2,Y*3,128);
            }),0.117615,0.961921,0.963819);
        }
        {
            //同じ絵は 0、緑と青は一番大きな差の 1
            Assert.All(Target.Compare(Draw(Stripe),Draw(Stripe)),static Value=>Assert.Equal(0,Value));
            Check(Draw(static (_,_)=>(0,255,0)),Draw(static (_,_)=>(0,0,255)),1,1,1);
        }
    }
}
