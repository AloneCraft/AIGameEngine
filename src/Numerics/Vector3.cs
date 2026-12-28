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

public readonly record struct Vector3(LogicalScalar R,LogicalScalar U,LogicalScalar F) {
    public static Vector3 Zero=>default;
    public static Vector3 One=>new(LogicalScalar.One,LogicalScalar.One,LogicalScalar.One);
    public static Vector3 UnitR=>new(LogicalScalar.One,LogicalScalar.Zero,LogicalScalar.Zero);
    public static Vector3 UnitU=>new(LogicalScalar.Zero,LogicalScalar.One,LogicalScalar.Zero);
    public static Vector3 UnitF=>new(LogicalScalar.Zero,LogicalScalar.Zero,LogicalScalar.One);
    public LogicalScalar LengthSquared=>Dot(this,this);
    public bool TryLengthSquared(out LogicalScalar Result)=>TryDot(this,this,out Result);
    /// <summary>単位ベクトル。受け取り側を <paramref name="Result"/> に書き込む前に読み取るため、<c>V.TryNormalize(out V)</c> を呼び出せる。</summary>
    public bool TryNormalize(out Vector3 Result){
        if(this.TryLengthSquared(out var Squared)
            &&LogicalScalar.TrySquareRoot(Squared,out var Length)&&!Length.IsZero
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
        if(this.TryNormalize(out var Result)){ return Result; }
        throw new InvalidOperationException("The vector cannot be normalized.");
    }
    public bool TryToSingle(out System.Numerics.Vector3 Result){
        Result=default;
        if(!this.R.TryToSingle(out var R)||!this.U.TryToSingle(out var U)||!this.F.TryToSingle(out var F)){ return false; }
        Result=new System.Numerics.Vector3(R,U,F);
        return true;
    }
    public static bool TryAdd(Vector3 Left,Vector3 Right,out Vector3 Result){
        if(LogicalScalar.TryAdd(Left.R,Right.R,out var R)
            &&LogicalScalar.TryAdd(Left.U,Right.U,out var U)
            &&LogicalScalar.TryAdd(Left.F,Right.F,out var F)){
            Result=new Vector3(R,U,F);
            return true;
        }
        Result=default;
        return false;
    }
    public static bool TrySubtract(Vector3 Left,Vector3 Right,out Vector3 Result){
        if(LogicalScalar.TrySubtract(Left.R,Right.R,out var R)
            &&LogicalScalar.TrySubtract(Left.U,Right.U,out var U)
            &&LogicalScalar.TrySubtract(Left.F,Right.F,out var F)){
            Result=new Vector3(R,U,F);
            return true;
        }
        Result=default;
        return false;
    }
    public static bool TryNegate(Vector3 Value,out Vector3 Result)=>TrySubtract(Zero,Value,out Result);
    public static bool TryMultiply(Vector3 Value,LogicalScalar Factor,out Vector3 Result){
        if(LogicalScalar.TryMultiply(Value.R,Factor,out var R)
            &&LogicalScalar.TryMultiply(Value.U,Factor,out var U)
            &&LogicalScalar.TryMultiply(Value.F,Factor,out var F)){
            Result=new Vector3(R,U,F);
            return true;
        }
        Result=default;
        return false;
    }
    public static bool TryDivide(Vector3 Value,LogicalScalar Factor,out Vector3 Result){
        if(LogicalScalar.TryDivide(Value.R,Factor,out var R)
            &&LogicalScalar.TryDivide(Value.U,Factor,out var U)
            &&LogicalScalar.TryDivide(Value.F,Factor,out var F)){
            Result=new Vector3(R,U,F);
            return true;
        }
        Result=default;
        return false;
    }
    public static bool TryDot(Vector3 Left,Vector3 Right,out LogicalScalar Result){
        if(LogicalScalar.TryMultiply(Left.R,Right.R,out var RR)
            &&LogicalScalar.TryMultiply(Left.U,Right.U,out var UU)
            &&LogicalScalar.TryMultiply(Left.F,Right.F,out var FF)
            &&LogicalScalar.TryAdd(RR,UU,out var Sum)
            &&LogicalScalar.TryAdd(Sum,FF,out Result)){
            return true;
        }
        Result=default;
        return false;
    }
    public static bool TryCross(Vector3 Left,Vector3 Right,out Vector3 Result){
        if(LogicalScalar.TryMultiply(Left.U,Right.F,out var UF)&&LogicalScalar.TryMultiply(Left.F,Right.U,out var FU)
            &&LogicalScalar.TrySubtract(UF,FU,out var R)
            &&LogicalScalar.TryMultiply(Left.F,Right.R,out var FR)&&LogicalScalar.TryMultiply(Left.R,Right.F,out var RF)
            &&LogicalScalar.TrySubtract(FR,RF,out var U)
            &&LogicalScalar.TryMultiply(Left.R,Right.U,out var RU)&&LogicalScalar.TryMultiply(Left.U,Right.R,out var UR)
            &&LogicalScalar.TrySubtract(RU,UR,out var F)){
            Result=new Vector3(R,U,F);
            return true;
        }
        Result=default;
        return false;
    }
    public static LogicalScalar Dot(Vector3 Left,Vector3 Right)=>Left.R*Right.R+Left.U*Right.U+Left.F*Right.F;
    public static Vector3 Cross(Vector3 Left,Vector3 Right)=>new(Left.U*Right.F-Left.F*Right.U,Left.F*Right.R-Left.R*Right.F,Left.R*Right.U-Left.U*Right.R);
    public static Vector3 operator +(Vector3 Left,Vector3 Right)=>new(Left.R+Right.R,Left.U+Right.U,Left.F+Right.F);
    public static Vector3 operator -(Vector3 Left,Vector3 Right)=>new(Left.R-Right.R,Left.U-Right.U,Left.F-Right.F);
    public static Vector3 operator -(Vector3 Value)=>new(-Value.R,-Value.U,-Value.F);
    public static Vector3 operator *(Vector3 Value,LogicalScalar Factor)=>new(Value.R*Factor,Value.U*Factor,Value.F*Factor);
    public static Vector3 operator *(LogicalScalar Factor,Vector3 Value)=>Value*Factor;
    public static Vector3 operator /(Vector3 Value,LogicalScalar Factor)=>new(Value.R/Factor,Value.U/Factor,Value.F/Factor);
}
