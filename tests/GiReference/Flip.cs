namespace AIGameEngine.GiReference;

/// <summary>
/// 人の見え方に合わせた、2 枚の絵の差（FLIP。Andersson ほか 2020 の論文の式）。
/// 画面で見える色どうしを比べる。0 は違いが分からず、1 は一番大きな違い。
/// </summary>
internal static class Flip{
    /// <summary>論文の標準の見方。幅 0.7 m、3840 画素の画面を 0.7 m 離れて見たときの、1 度に入る画素の数。</summary>
    internal const double PixelsPerDegree=0.7*(3840/0.7)*(Math.PI/180);
    private const double ColorPower=0.7,ColorKnee=0.4,ColorKneeValue=0.95,FeaturePower=0.5,FeatureWidthDegrees=0.082;
    private static readonly Vector White=ToXyz(Vector.One);

    /// <summary>画素ごとの差。入力は、画面に出す 0～1 の値（sRGB）。</summary>
    internal static double[] Compare(LinearImage Reference,LinearImage Test,double PixelsPerDegree=PixelsPerDegree){
        if(!Reference.SameSize(Test)){throw new InvalidDataException("絵の大きさが違います。");}
        var (Width,Height)=(Reference.Width,Reference.Height);
        var (A,B)=(Prepare(Reference,PixelsPerDegree),Prepare(Test,PixelsPerDegree));
        // 起こりうる一番大きな色の差（緑と青）で割り、0～1 にする。
        var Largest=Math.Pow(HyAb(ToHuntLab(new(0,1,0)),ToHuntLab(new(0,0,1))),ColorPower);
        var Knee=ColorKnee*Largest;
        var Result=new double[Width*Height];
        for(var I=0;I<Result.Length;I++){
            var Color=Math.Pow(HyAb(A.Color[I],B.Color[I]),ColorPower);
            if(Color<Knee){Color*=ColorKneeValue/Knee;}else{Color=ColorKneeValue+(Color-Knee)/(Largest-Knee)*(1-ColorKneeValue);}
            var Feature=Math.Pow(Math.Max(Math.Abs(A.Edges[I]-B.Edges[I]),Math.Abs(A.Points[I]-B.Points[I]))/Math.Sqrt(2),FeaturePower);
            Result[I]=Math.Pow(Color,1-Feature);
        }
        return Result;
    }

    private readonly record struct Seen(Vector[] Color,double[] Edges,double[] Points);

    private static Seen Prepare(LinearImage Source,double Ppd){
        var (Width,Height)=(Source.Width,Source.Height);
        var Opponent=new Vector[Width*Height];
        for(var I=0;I<Opponent.Length;I++){Opponent[I]=ToOpponent(FromSrgb(Source[I]));}
        // 目は細かい模様ほど見分けにくい。明るさ、赤緑、青黄ごとに違う幅でぼかす。
        var Radius=(int)Math.Ceiling(3*Math.Sqrt(0.04/(2*Math.PI*Math.PI))*Ppd);
        var Light=Blur(Opponent,Width,Height,Radius,Ppd,static Value=>Value.X,(1,0.0047));
        var RedGreen=Blur(Opponent,Width,Height,Radius,Ppd,static Value=>Value.Y,(1,0.0053));
        var BlueYellow=Blur(Opponent,Width,Height,Radius,Ppd,static Value=>Value.Z,(34.1,0.04),(13.5,0.025));
        var Color=new Vector[Opponent.Length];
        for(var I=0;I<Color.Length;I++){Color[I]=ToHuntLab(FromOpponent(new(Light[I],RedGreen[I],BlueYellow[I])));}
        // ふちと点は、ぼかす前の明るさから探す。
        var Gray=new double[Opponent.Length];
        for(var I=0;I<Gray.Length;I++){Gray[I]=(Opponent[I].X+16)/116;}
        var Deviation=0.5*FeatureWidthDegrees*Ppd;
        var Reach=(int)Math.Ceiling(3*Deviation);
        var Smooth=Kernel(Reach,X=>Math.Exp(-X*X/(2*Deviation*Deviation)));
        var Edge=Kernel(Reach,X=>-X*Math.Exp(-X*X/(2*Deviation*Deviation)));
        var Point=Kernel(Reach,X=>(X*X/(Deviation*Deviation)-1)*Math.Exp(-X*X/(2*Deviation*Deviation)));
        return new(Color,Both(Gray,Width,Height,Edge,Smooth),Both(Gray,Width,Height,Point,Smooth));
    }

    /// <summary>横向きと縦向きの反応を、長さにまとめる。</summary>
    private static double[] Both(double[] Source,int Width,int Height,double[] Along,double[] Across){
        var X=Convolve(Source,Width,Height,Along,Across);
        var Y=Convolve(Source,Width,Height,Across,Along);
        for(var I=0;I<X.Length;I++){X[I]=Math.Sqrt(X[I]*X[I]+Y[I]*Y[I]);}
        return X;
    }

    /// <summary>正の重みの合計を 1、負の重みの合計を −1 にそろえた、1 方向の重み。</summary>
    private static double[] Kernel(int Radius,Func<double,double> Weight){
        var Result=new double[2*Radius+1];
        for(var I=0;I<Result.Length;I++){Result[I]=Weight(I-Radius);}
        var Positive=Result.Where(static Value=>Value>0).Sum();
        var Negative=-Result.Where(static Value=>Value<0).Sum();
        for(var I=0;I<Result.Length;I++){
            if(Result[I]>0){Result[I]/=Positive;}else if(Result[I]<0){Result[I]/=Negative;}
        }
        return Result;
    }

    /// <summary>山の形の重み <c>a√(π/b)·exp(−π²x²/b)</c> の和でぼかす。重みの合計は 1 にする。</summary>
    private static double[] Blur(Vector[] Source,int Width,int Height,int Radius,double Ppd,Func<Vector,double> Channel,params (double A,double B)[] Hills){
        var Values=Array.ConvertAll(Source,Value=>Channel(Value));
        var Result=new double[Values.Length];
        double Total=0;
        foreach(var (A,B) in Hills){
            var Weights=new double[2*Radius+1];
            for(var I=0;I<Weights.Length;I++){
                var X=(I-Radius)/Ppd;
                Weights[I]=Math.Exp(-Math.PI*Math.PI*X*X/B);
            }
            var Height2=A*Math.Sqrt(Math.PI/B);
            var Sum=Weights.Sum();
            Total+=Height2*Sum*Sum;
            var Part=Convolve(Values,Width,Height,Weights,Weights);
            for(var I=0;I<Result.Length;I++){Result[I]+=Height2*Part[I];}
        }
        for(var I=0;I<Result.Length;I++){Result[I]/=Total;}
        return Result;
    }

    /// <summary>横、縦の順に重みを掛けて足す。絵の外は、ふちの値が続くとみなす。</summary>
    private static double[] Convolve(double[] Source,int Width,int Height,double[] Horizontal,double[] Vertical){
        var Middle=new double[Source.Length];
        var Result=new double[Source.Length];
        var Radius=Horizontal.Length/2;
        Parallel.For(0,Height,Y=>{
            for(var X=0;X<Width;X++){
                double Sum=0;
                for(var K=-Radius;K<=Radius;K++){Sum+=Horizontal[K+Radius]*Source[Y*Width+Math.Clamp(X+K,0,Width-1)];}
                Middle[Y*Width+X]=Sum;
            }
        });
        Parallel.For(0,Height,Y=>{
            for(var K=-Radius;K<=Radius;K++){
                var Row=Math.Clamp(Y+K,0,Height-1)*Width;
                var Weight=Vertical[K+Radius];
                for(var X=0;X<Width;X++){Result[Y*Width+X]+=Weight*Middle[Row+X];}
            }
        });
        return Result;
    }

    private static double HyAb(Vector A,Vector B){
        var D=A-B;
        return Math.Abs(D.X)+Math.Sqrt(D.Y*D.Y+D.Z*D.Z);
    }

    private static Vector FromSrgb(Vector Color)=>new(FromSrgb(Color.X),FromSrgb(Color.Y),FromSrgb(Color.Z));
    private static double FromSrgb(double Value){
        if(Value<=0.04045){return Value/12.92;}
        return Math.Pow((Value+0.055)/1.055,2.4);
    }

    /// <summary>線形の sRGB（D65）から XYZ。</summary>
    private static Vector ToXyz(Vector C)=>new(
        10135552d/24577794*C.X+8788810d/24577794*C.Y+4435075d/24577794*C.Z,
        2613072d/12288897*C.X+8788810d/12288897*C.Y+887015d/12288897*C.Z,
        1425312d/73733382*C.X+8788810d/73733382*C.Y+70074185d/73733382*C.Z);
    private static readonly Matrix FromXyz=new Matrix(ToXyz(Vector.Right),ToXyz(Vector.Up),ToXyz(Vector.Forward)).Inverted();

    /// <summary>明るさ、赤緑、青黄に分けた色（YCxCz）。</summary>
    private static Vector ToOpponent(Vector Linear){
        var P=ToXyz(Linear);
        var (X,Y,Z)=(P.X/White.X,P.Y/White.Y,P.Z/White.Z);
        return new(116*Y-16,500*(X-Y),200*(Y-Z));
    }

    private static Vector FromOpponent(Vector Value){
        var Y=(Value.X+16)/116;
        var Linear=FromXyz*(new Vector(Y+Value.Y/500,Y,Y-Value.Z/200)*White);
        return Vector.Max(Vector.Zero,Vector.Min(Vector.One,Linear));
    }

    /// <summary>CIELAB。暗い色ほど鮮やかさを見分けにくい効果（Hunt 効果）を入れる。</summary>
    private static Vector ToHuntLab(Vector Linear){
        static double Curve(double Value){
            const double Delta=6d/29;
            if(Value>Delta*Delta*Delta){return Math.Cbrt(Value);}
            return Value/(3*Delta*Delta)+4d/29;
        }
        var P=ToXyz(Linear);
        var (X,Y,Z)=(Curve(P.X/White.X),Curve(P.Y/White.Y),Curve(P.Z/White.Z));
        var L=116*Y-16;
        return new(L,0.01*L*500*(X-Y),0.01*L*200*(Y-Z));
    }
}
