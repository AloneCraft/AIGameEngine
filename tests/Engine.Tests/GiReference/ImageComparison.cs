using Target=AIGameEngine.GiReference.ImageComparison;

namespace AIGameEngine.GiReference.Tests;

public sealed class ImageComparison{
    private static GiReference.LinearImage Fill(int Width,int Height,Func<int,int,double> Value){
        var Result=new GiReference.LinearImage(Width,Height);
        for(var I=0;I<Result.Count;I++){Result[I]=Vector.Gray(Value(I%Width,I/Width));}
        return Result;
    }

    [Fact,Trait("Category","Unit")]
    public void Stops(){
        var Base=Fill(20,10,static (_,_)=>0.25);
        {
            //2 倍明るいと 1 段、半分の明るさだと偏りが −1 段
            Assert.Equal(new StopDifference(1,1,1,200),Target.Stops(Base,Fill(20,10,static (_,_)=>0.5)));
            Assert.Equal(new StopDifference(1,1,-1,200),Target.Stops(Base,Fill(20,10,static (_,_)=>0.125)));
        }
        {
            //1 割の画素だけが 4 倍なら、平均は 0.2 段、悪い方から 5 % は 2 段
            var Part=Target.Stops(Base,Fill(20,10,static (_,Y)=>{
                if(Y==0){return 1;}
                return 0.25;
            }));
            Assert.Equal(0.2,Part.Mean,9);
            Assert.Equal(2,Part.Worst5,9);
        }
        {
            //ほとんど見えない暗さどうしは、差に数えない
            Assert.Equal(0,Target.Stops(Fill(4,4,static (_,_)=>0),Fill(4,4,static (_,_)=>0.0009)).Mean);
        }
        {
            //大きさの違う絵は比べない
            Assert.Throws<InvalidDataException>(()=>Target.Stops(Base,Fill(10,20,static (_,_)=>1)));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void MeanPercent(){
        {
            //1 割明るい絵との差は 10 %
            Assert.Equal(10,Target.MeanPercent(Fill(8,8,static (_,_)=>1),Fill(8,8,static (_,_)=>1.1)),5);
        }
        {
            //真っ暗な絵どうしは 0、片方だけ明るければ無限大
            Assert.Equal(0,Target.MeanPercent(Fill(2,2,static (_,_)=>0),Fill(2,2,static (_,_)=>0)));
            Assert.Equal(double.PositiveInfinity,Target.MeanPercent(Fill(2,2,static (_,_)=>0),Fill(2,2,static (_,_)=>1)));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void LeakOf(){
        {
            //左半分の明るさは 8、右半分は 0.2 で、1 画素だけ 0.8
            var Image=Fill(20,10,static (X,Y)=>{
                if(X<10){return 8;}
                if((X,Y)==(15,5)){return 0.8;}
                return 0.2;
            });
            var Leak=Target.LeakOf(Image,new(10,0,10,10),new(0,0,10,10));
            Assert.Equal(100*0.206/8,Leak.MeanPercent,5);
            Assert.Equal(10,Leak.MaximumPercent,5);
        }
        {
            //絵からはみ出す範囲は受け付けない
            Assert.Throws<ArgumentException>(()=>Target.LeakOf(Fill(4,4,static (_,_)=>1),new(2,2,4,4),new(0,0,1,1)));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Measure(){
        {
            //背景（上の 4 行）の色だけが違う絵は、背景を除けば差が無い。除かなければ差が出る
            var (A,B)=(Fill(20,10,static (_,_)=>0.2),Fill(20,10,static (_,Y)=>{
                if(Y<4){return 0.9;}
                return 0.2;
            }));
            var Part=Target.Measure(A,B,null,[..Enumerable.Range(80,120)]);
            Assert.Equal(120,(int)Part["pixels"]!);
            Assert.All(new[]{"meanStops","worst5Stops","biasStops","meanPercent","flipMean","flipWorst5"},Name=>Assert.Equal(0,(double)Part[Name]!));
            Assert.True((double)Target.Measure(A,B)["meanStops"]!>0.8);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void IndirectOnly(){
        {
            //左半分に直接の光が当たる。境目と絵のふちから 2 画素を除いた、影の内側だけを選ぶ
            var Direct=Fill(20,10,static (X,_)=>{
                if(X<10){return 5;}
                return 0;
            });
            var Pixels=Target.IndirectOnly(Direct,Fill(20,10,static (_,_)=>0),Fill(20,10,static (_,_)=>1));
            Assert.Equal(6*6,Pixels.Length);
            Assert.All(Pixels,static I=>Assert.True(I%20 is >=12 and <18&&I/20 is >=2 and <8));
        }
    }
}
