using System.Text.Json.Nodes;

namespace AIGameEngine.GiReference;

/// <summary>画面の中の四角い範囲。</summary>
internal readonly record struct Region(int Left,int Top,int Width,int Height){
    internal IEnumerable<int> Pixels(LinearImage Image){
        if(this.Left<0||this.Top<0||this.Width<1||this.Height<1||this.Left+this.Width>Image.Width||this.Top+this.Height>Image.Height){throw new ArgumentException($"範囲 {this} が絵（{Image.Width}x{Image.Height}）からはみ出しています。");}
        for(var Y=this.Top;Y<this.Top+this.Height;Y++){
            for(var X=this.Left;X<this.Left+this.Width;X++){yield return Y*Image.Width+X;}
        }
    }
}

/// <summary>
/// 明るさの差を、対数（段）で表した値。1 段は 2 倍の違い。
/// <c>Mean</c> は大きさの平均、<c>Worst5</c> は悪い方から 5 % の値、<c>Bias</c> は符号つきの平均（正なら、比べる絵のほうが明るい）。
/// </summary>
internal readonly record struct StopDifference(double Mean,double Worst5,double Bias,int Pixels);

/// <summary>暗いはずの場所へ漏れた光。隣の明るい場所の平均に対する割合（%）。</summary>
internal readonly record struct Leak(double MeanPercent,double MaximumPercent);

/// <summary>設計書の指標で、2 枚の絵の差を測る。入力は、露出を掛けた線形の値。</summary>
internal static class ImageComparison{
    /// <summary>これより暗い所は、どちらの絵でも同じ黒とみなす。露出を掛けた値で、8 ビットの絵の 1 段の約 1/10。</summary>
    internal const double Darkest=0.001;

    internal static StopDifference Stops(LinearImage Reference,LinearImage Test,IEnumerable<int>? Pixels=null){
        RequireSameSize(Reference,Test);
        static double Level(Vector Color)=>Math.Log2(Math.Max(Color.Luminance,Darkest));
        var Values=(Pixels??Enumerable.Range(0,Reference.Count)).Select(I=>Level(Test[I])-Level(Reference[I])).ToArray();
        if(Values.Length==0){return new(double.NaN,double.NaN,double.NaN,0);}
        var Sizes=Array.ConvertAll(Values,Math.Abs);
        return new(Sizes.Average(),FromWorst(Sizes,0.05),Values.Average(),Values.Length);
    }

    /// <summary>色ごとの差の平均が、基準の絵の平均の何 % か。</summary>
    internal static double MeanPercent(LinearImage Reference,LinearImage Test,IEnumerable<int>? Pixels=null){
        RequireSameSize(Reference,Test);
        double Difference=0,Total=0;
        foreach(var I in Pixels??Enumerable.Range(0,Reference.Count)){
            var (A,B)=(Reference[I],Test[I]);
            Difference+=Math.Abs(A.X-B.X)+Math.Abs(A.Y-B.Y)+Math.Abs(A.Z-B.Z);
            Total+=A.X+A.Y+A.Z;
        }
        if(Total==0){
            if(Difference==0){return 0;}
            return double.PositiveInfinity;
        }
        return 100*Difference/Total;
    }

    internal static Leak LeakOf(LinearImage Test,Region Dark,Region Bright){
        var Neighbor=Bright.Pixels(Test).Average(I=>Test[I].Luminance);
        var Values=Dark.Pixels(Test).Select(I=>Test[I].Luminance).ToArray();
        return new(100*Values.Average()/Neighbor,100*Values.Max()/Neighbor);
    }

    /// <summary>光源の光が直接は届かず、間接光だけで見えている画素。間接光を別に書き出せない方式を比べるときに使う。</summary>
    internal static int[] IndirectOnly(LinearImage Direct,LinearImage Emission,LinearImage Indirect){
        RequireSameSize(Direct,Indirect);
        RequireSameSize(Direct,Emission);
        var Shaded=Enumerable.Range(0,Direct.Count).Select(I=>Direct[I].Luminance+Emission[I].Luminance<=1e-3*Indirect[I].Luminance&&Indirect[I].Luminance>0).ToArray();
        // 影のふちは、画素の中で取る点の違いだけで変わる。周りの 2 画素もすべて影の中にある所だけを使う。
        bool Inside(int I){
            var (X,Y)=(I%Direct.Width,I/Direct.Width);
            for(var V=Y-2;V<=Y+2;V++){
                for(var U=X-2;U<=X+2;U++){
                    if(U<0||V<0||U>=Direct.Width||V>=Direct.Height||!Shaded[V*Direct.Width+U]){return false;}
                }
            }
            return true;
        }
        return [..Enumerable.Range(0,Direct.Count).Where(Inside)];
    }

    /// <summary>大きい方から <paramref name="Part"/> の割合の所にある値。</summary>
    internal static double FromWorst(double[] Values,double Part)=>Values.OrderDescending().ElementAt((int)(Values.Length*Part));

    /// <summary>よく使う指標をまとめて測る。<paramref name="Covered"/> があれば、その画素だけを数える。</summary>
    internal static JsonObject Measure(LinearImage Reference,LinearImage Test,int[]?IndirectPixels=null,int[]?Covered=null){
        Covered??=[..Enumerable.Range(0,Reference.Count)];
        var Pixels=Covered.ToHashSet();
        var Result=new JsonObject();
        void Add(string Name,double Value)=>Result[Name]=Math.Round(Value,4);
        var All=Stops(Reference,Test,Covered);
        Result["pixels"]=All.Pixels;
        Add("meanStops",All.Mean);
        Add("worst5Stops",All.Worst5);
        Add("biasStops",All.Bias);
        Add("meanPercent",MeanPercent(Reference,Test,Covered));
        // 数えない画素は基準の色にそろえ、ぼかしを通じて隣の画素へ差が広がらないようにする。
        var Shown=new LinearImage(Test.Width,Test.Height);
        for(var I=0;I<Shown.Count;I++){
            var Source=Reference;
            if(Pixels.Contains(I)){Source=Test;}
            Shown[I]=DisplayCurve.Apply(Source[I]);
        }
        var Map=Flip.Compare(Reference.Map(DisplayCurve.Apply),Shown);
        var Seen=Array.ConvertAll(Covered,I=>Map[I]);
        Add("flipMean",Seen.Average());
        Add("flipWorst5",FromWorst(Seen,0.05));
        if(IndirectPixels is not null){
            var Part=Stops(Reference,Test,IndirectPixels.Where(Pixels.Contains));
            Result["indirectOnlyPixels"]=Part.Pixels;
            if(Part.Pixels>0){
                Add("indirectMeanStops",Part.Mean);
                Add("indirectWorst5Stops",Part.Worst5);
                Add("indirectBiasStops",Part.Bias);
            }
        }
        return Result;
    }

    private static void RequireSameSize(LinearImage A,LinearImage B){
        if(!A.SameSize(B)){throw new InvalidDataException($"絵の大きさが違います（{A.Width}x{A.Height} と {B.Width}x{B.Height}）。");}
    }
}
