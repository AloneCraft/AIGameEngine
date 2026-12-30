namespace AIGameEngine.GiReference;

/// <summary>位置と向き（右、上、前）、または線形の光（赤、緑、青）。計算はすべて double で行う。</summary>
internal readonly struct Vector(double X,double Y,double Z){
    internal readonly double X=X,Y=Y,Z=Z;
    internal static Vector Zero=>default;
    internal static Vector One=>new(1,1,1);
    internal static Vector Right=>new(1,0,0);
    internal static Vector Up=>new(0,1,0);
    internal static Vector Forward=>new(0,0,1);
    internal static Vector Gray(double Value)=>new(Value,Value,Value);
    public static Vector operator+(Vector A,Vector B)=>new(A.X+B.X,A.Y+B.Y,A.Z+B.Z);
    public static Vector operator-(Vector A,Vector B)=>new(A.X-B.X,A.Y-B.Y,A.Z-B.Z);
    public static Vector operator-(Vector A)=>new(-A.X,-A.Y,-A.Z);
    public static Vector operator*(Vector A,Vector B)=>new(A.X*B.X,A.Y*B.Y,A.Z*B.Z);
    public static Vector operator*(Vector A,double B)=>new(A.X*B,A.Y*B,A.Z*B);
    public static Vector operator/(Vector A,double B)=>new(A.X/B,A.Y/B,A.Z/B);
    internal static double Dot(Vector A,Vector B)=>A.X*B.X+A.Y*B.Y+A.Z*B.Z;
    internal static Vector Cross(Vector A,Vector B)=>new(A.Y*B.Z-A.Z*B.Y,A.Z*B.X-A.X*B.Z,A.X*B.Y-A.Y*B.X);
    internal static Vector Min(Vector A,Vector B)=>new(Math.Min(A.X,B.X),Math.Min(A.Y,B.Y),Math.Min(A.Z,B.Z));
    internal static Vector Max(Vector A,Vector B)=>new(Math.Max(A.X,B.X),Math.Max(A.Y,B.Y),Math.Max(A.Z,B.Z));
    internal double LengthSquared=>Dot(this,this);
    internal double Length=>Math.Sqrt(this.LengthSquared);
    internal double Largest=>Math.Max(this.X,Math.Max(this.Y,this.Z));
    internal double LargestMagnitude=>Math.Max(Math.Abs(this.X),Math.Max(Math.Abs(this.Y),Math.Abs(this.Z)));
    /// <summary>人の目に感じる明るさ（Rec.709）。</summary>
    internal double Luminance=>0.2126*this.X+0.7152*this.Y+0.0722*this.Z;
    internal bool IsZero=>this.X==0&&this.Y==0&&this.Z==0;

    /// <summary>太陽の距離でも 2 乗であふれないように、一番大きい成分で割ってから長さを求める。</summary>
    internal Vector Normalized{
        get{
            var Scaled=this/this.LargestMagnitude;
            return Scaled/Scaled.Length;
        }
    }

    /// <summary>この向きを 3 番目の軸とする、互いに直角な残り 2 つの軸（Duff ほか 2017）。</summary>
    internal (Vector A,Vector B) Tangents(){
        var Sign=Math.CopySign(1,this.Z);
        var P=-1/(Sign+this.Z);
        var Q=this.X*this.Y*P;
        return (new(1+Sign*this.X*this.X*P,Sign*Q,-Sign*this.X),new(Q,Sign+this.Y*this.Y*P,-this.Y));
    }
}

/// <summary>3 本の列で表す、回転と拡大。</summary>
internal readonly struct Matrix(Vector A,Vector B,Vector C){
    internal readonly Vector A=A,B=B,C=C;
    internal static Matrix Identity=>new(Vector.Right,Vector.Up,Vector.Forward);
    internal static Matrix Scale(Vector Value)=>new(new(Value.X,0,0),new(0,Value.Y,0),new(0,0,Value.Z));
    public static Vector operator*(in Matrix M,Vector V)=>M.A*V.X+M.B*V.Y+M.C*V.Z;
    public static Matrix operator*(in Matrix M,in Matrix N)=>new(M*N.A,M*N.B,M*N.C);
    internal double Determinant=>Vector.Dot(this.A,Vector.Cross(this.B,this.C));
    internal Matrix Transposed=>new(new(this.A.X,this.B.X,this.C.X),new(this.A.Y,this.B.Y,this.C.Y),new(this.A.Z,this.B.Z,this.C.Z));

    internal Matrix Inverted(){
        var Determinant=this.Determinant;
        if(Determinant==0){throw new InvalidDataException("大きさが 0 の軸があります。");}
        return new Matrix(Vector.Cross(this.B,this.C)/Determinant,Vector.Cross(this.C,this.A)/Determinant,Vector.Cross(this.A,this.B)/Determinant).Transposed;
    }

    /// <summary>長さ 1 の四元数から作る。</summary>
    internal static Matrix Rotation(double X,double Y,double Z,double W)=>new(
        new(1-2*(Y*Y+Z*Z),2*(X*Y+Z*W),2*(X*Z-Y*W)),
        new(2*(X*Y-Z*W),1-2*(X*X+Z*Z),2*(Y*Z+X*W)),
        new(2*(X*Z+Y*W),2*(Y*Z-X*W),1-2*(X*X+Y*Y)));

    /// <summary>エンジンの角度（1 で 1 回転）。前後の軸、左右の軸、上下の軸の順に回す。</summary>
    internal static Matrix EulerTurns(Vector Turns){
        static (double Sin,double Cos) Of(double Value)=>Precise.SinCosTurns(Value-Math.Floor(Value));
        var (Sr,Cr)=Of(Turns.X);
        var (Su,Cu)=Of(Turns.Y);
        var (Sf,Cf)=Of(Turns.Z);
        var Yaw=new Matrix(new(Cu,0,-Su),Vector.Up,new(Su,0,Cu));
        var Pitch=new Matrix(Vector.Right,new(0,Cr,Sr),new(0,-Sr,Cr));
        var Roll=new Matrix(new(Cf,Sf,0),new(-Sf,Cf,0),Vector.Forward);
        return Yaw*Pitch*Roll;
    }
}

/// <summary>
/// 四則演算と平方根だけで作った関数。標準の <see cref="Math.Sin"/> などは OS ごとに最後の桁が違うことがあり、
/// 光の道筋が変わる。四則演算と平方根は IEEE 754 で結果が決まるので、どの OS でも同じ絵になる。
/// </summary>
internal static class Precise{
    /// <summary>0 以上 1 以下の回転数の、正弦と余弦。</summary>
    internal static (double Sin,double Cos) SinCosTurns(double Turns){
        // 1/8 回転ごとに分け、展開する角度を ±45 度に収める。
        var Quarter=Math.Floor(Turns*4+0.5);
        var X=(Turns-Quarter*0.25)*(2*Math.PI);
        var S=X*X;
        var Sin=X*(1+S*(-1/6d+S*(1/120d+S*(-1/5040d+S*(1/362880d+S*(-1/39916800d+S*(1/6227020800d+S*(-1/1307674368000d))))))));
        var Cos=1+S*(-1/2d+S*(1/24d+S*(-1/720d+S*(1/40320d+S*(-1/3628800d+S*(1/479001600d+S*(-1/87178291200d+S*(1/20922789888000d))))))));
        switch((int)Quarter&3){
            case 0:return (Sin,Cos);
            case 1:return (Cos,-Sin);
            case 2:return (-Sin,-Cos);
            default:return (-Cos,Sin);
        }
    }

    /// <summary>光を反射する割合の近似に使う 5 乗。</summary>
    internal static double Power5(double Value){
        var Square=Value*Value;
        return Square*Square*Value;
    }
}
