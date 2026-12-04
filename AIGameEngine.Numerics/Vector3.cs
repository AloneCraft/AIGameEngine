using AIGameEngine.Numerics;
#if CGE_FIXED_192
namespace Logical192;
#elif CGE_FIXED_64
namespace Logical64;
#elif CGE_NUMERIC_FLOAT
namespace LogicalFloat;
#elif CGE_NUMERIC_DOUBLE
namespace LogicalDouble;
#else
namespace Logical128;
#endif
public readonly record struct Vector3(LogicalScalar R,LogicalScalar U,LogicalScalar F){
    public static Vector3 Zero=>default;
    public static Vector3 One=>new(LogicalScalar.One,LogicalScalar.One,LogicalScalar.One);
    public static Vector3 UnitR=>new(LogicalScalar.One,LogicalScalar.Zero,LogicalScalar.Zero);
    public static Vector3 UnitU=>new(LogicalScalar.Zero,LogicalScalar.One,LogicalScalar.Zero);
    public static Vector3 UnitF=>new(LogicalScalar.Zero,LogicalScalar.Zero,LogicalScalar.One);
    public LogicalScalar LengthSquared=>Dot(this,this);
    /// <summary>単位ベクトル。受け取り側を <paramref name="Result"/> に書き込む前に読み取るため、<c>V.TryNormalize(out V)</c> を呼び出せる。</summary>
    public bool TryNormalize(out Vector3 Result){
        if(LogicalScalar.TrySquareRoot(this.LengthSquared,out var Length)&&!Length.IsZero
            &&LogicalScalar.TryDivide(this.R,Length,out var R)
            &&LogicalScalar.TryDivide(this.U,Length,out var U)
            &&LogicalScalar.TryDivide(this.F,Length,out var F)){
            Result=new Vector3(R,U,F);
            return true;
        }
        Result=default;
        return false;
    }
    public Vector3 Normalize(){
        if(this.TryNormalize(out var Result)){
            return Result;
        }else{
            throw new InvalidOperationException("The vector cannot be normalized.");
        }
    }
    public bool TryToSingle(out System.Numerics.Vector3 Result){
        Result=default;
        if(!this.R.TryToSingle(out var R)||!this.U.TryToSingle(out var U)||!this.F.TryToSingle(out var F)){return false;}
        Result=new System.Numerics.Vector3(R,U,F);
        return true;
    }
    public static LogicalScalar Dot(Vector3 Left,Vector3 Right)=>Left.R*Right.R+Left.U*Right.U+Left.F*Right.F;
    public static Vector3 Cross(Vector3 Left,Vector3 Right)=>new(Left.U*Right.F-Left.F*Right.U,Left.F*Right.R-Left.R*Right.F,Left.R*Right.U-Left.U*Right.R);
    public static Vector3 operator+(Vector3 Left,Vector3 Right)=>new(Left.R+Right.R,Left.U+Right.U,Left.F+Right.F);
    public static Vector3 operator-(Vector3 Left,Vector3 Right)=>new(Left.R-Right.R,Left.U-Right.U,Left.F-Right.F);
    public static Vector3 operator-(Vector3 Value)=>new(-Value.R,-Value.U,-Value.F);
    public static Vector3 operator*(Vector3 Value,LogicalScalar Factor)=>new(Value.R*Factor,Value.U*Factor,Value.F*Factor);
    public static Vector3 operator*(LogicalScalar Factor,Vector3 Value)=>Value*Factor;
    public static Vector3 operator/(Vector3 Value,LogicalScalar Factor)=>new(Value.R/Factor,Value.U/Factor,Value.F/Factor);
}
