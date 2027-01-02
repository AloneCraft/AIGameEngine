namespace AIGameEngine.Numerics;
/// <name ja="回転" en="Rotation" es="Rotación" zh="旋转" ko="회전"/>
/// <name of="R" ja="R" en="R" es="R" zh="R" ko="R"/>
/// <name of="U" ja="U" en="U" es="U" zh="U" ko="U"/>
/// <name of="F" ja="F" en="F" es="F" zh="F" ko="F"/>
/// <name of="W" ja="W" en="W" es="W" zh="W" ko="W"/>
/// <name of="EulerRuf" ja="オイラー角" en="Euler angles" es="Ángulos de Euler" zh="欧拉角" ko="오일러 각"/>
public readonly record struct LogicalQuaternion(LogicalScalar R,LogicalScalar U,LogicalScalar F,LogicalScalar W){
    public LogicalQuaternion([AIGameEngine.Contracts.Angle(AIGameEngine.Contracts.AngleUnit.Radians)]Logical.Vector3 EulerRuf):this(FromEulerRuf(EulerRuf),0){}
    private LogicalQuaternion(LogicalQuaternion Value,byte _):this(Value.R,Value.U,Value.F,Value.W){}
    public static LogicalQuaternion Identity=>new(LogicalScalar.Zero,LogicalScalar.Zero,LogicalScalar.Zero,LogicalScalar.One);
    public LogicalScalar LengthSquared=>this.R*this.R+this.U*this.U+this.F*this.F+this.W*this.W;
    /// <summary>単位クォータニオン。受け取り側を <paramref name="Result"/> に書き込む前に読み取るため、<c>Q.TryNormalize(out Q)</c> を呼び出せる。</summary>
    public bool TryNormalize(out LogicalQuaternion Result){
        if(this==Identity){
            Result=this;
            return true;
        }
        if(LogicalScalar.TrySquareRoot(this.LengthSquared,out var Length)&&!Length.IsZero
            &&LogicalScalar.TryDivide(this.R,Length,out var R)
            &&LogicalScalar.TryDivide(this.U,Length,out var U)
            &&LogicalScalar.TryDivide(this.F,Length,out var F)
            &&LogicalScalar.TryDivide(this.W,Length,out var W)){
            Result=new LogicalQuaternion(R,U,F,W);
            return true;
        }
        Result=default;
        return false;
    }
    public LogicalQuaternion Conjugate()=>new(-this.R,-this.U,-this.F,this.W);
    public bool TryToSingle(out System.Numerics.Quaternion Result){
        Result=default;
        if(!this.R.TryToSingle(out var R)||!this.U.TryToSingle(out var U)
            ||!this.F.TryToSingle(out var F)||!this.W.TryToSingle(out var W)){return false;}
        Result=new System.Numerics.Quaternion(R,U,F,W);
        return float.IsFinite(R)&&float.IsFinite(U)&&float.IsFinite(F)&&float.IsFinite(W);
    }
    public static bool TryFromEulerRuf(Logical.Vector3 Euler,out LogicalQuaternion Result){
        Result=default;
        if(!TryCreateAxisAngle(Logical.Vector3.UnitU,Euler.U,out var Yaw)
            ||!TryCreateAxisAngle(Logical.Vector3.UnitR,Euler.R,out var Pitch)
            ||!TryCreateAxisAngle(Logical.Vector3.UnitF,Euler.F,out var Roll)
            ||!TryMultiply(Yaw,Pitch,out var YawPitch)
            ||!TryMultiply(YawPitch,Roll,out var Candidate)){return false;}
        return Candidate.TryNormalize(out Result);
    }
    public static LogicalQuaternion FromEulerRuf(Logical.Vector3 Euler)=>
        TryFromEulerRuf(Euler,out var Result)?Result:throw new OverflowException("Euler rotation cannot be represented as a normalized LogicalQuaternion.");
    public static bool TryMultiply(LogicalQuaternion Left,LogicalQuaternion Right,out LogicalQuaternion Result){
        Result=default;
        if(!LogicalScalar.TryMultiply(Left.W,Right.R,out var Wr)||!LogicalScalar.TryMultiply(Left.R,Right.W,out var Rw)
            ||!LogicalScalar.TryMultiply(Left.U,Right.F,out var Uf)||!LogicalScalar.TryMultiply(Left.F,Right.U,out var Fu)
            ||!TryNegate(Fu,out Fu)||!TrySum(Wr,Rw,Uf,Fu,out var R)
            ||!LogicalScalar.TryMultiply(Left.W,Right.U,out var Wu)||!LogicalScalar.TryMultiply(Left.R,Right.F,out var Rf)
            ||!LogicalScalar.TryMultiply(Left.U,Right.W,out var Uw)||!LogicalScalar.TryMultiply(Left.F,Right.R,out var Fr)
            ||!TryNegate(Rf,out Rf)||!TrySum(Wu,Rf,Uw,Fr,out var U)
            ||!LogicalScalar.TryMultiply(Left.W,Right.F,out var Wf)||!LogicalScalar.TryMultiply(Left.R,Right.U,out var Ru)
            ||!LogicalScalar.TryMultiply(Left.U,Right.R,out var Ur)||!LogicalScalar.TryMultiply(Left.F,Right.W,out var Fw)
            ||!TryNegate(Ur,out Ur)||!TrySum(Wf,Ru,Ur,Fw,out var F)
            ||!LogicalScalar.TryMultiply(Left.W,Right.W,out var Ww)||!LogicalScalar.TryMultiply(Left.R,Right.R,out var Rr)
            ||!LogicalScalar.TryMultiply(Left.U,Right.U,out var Uu)||!LogicalScalar.TryMultiply(Left.F,Right.F,out var Ff)
            ||!TryNegate(Rr,out Rr)||!TryNegate(Uu,out Uu)||!TryNegate(Ff,out Ff)||!TrySum(Ww,Rr,Uu,Ff,out var W)){return false;}
        Result=new LogicalQuaternion(R,U,F,W);
        return true;
    }
    public static bool TryCreateAxisAngle(Logical.Vector3 Axis,LogicalScalar Angle,out LogicalQuaternion Result){
        Result=default;
        if(!Axis.TryNormalize(out var Unit)
            ||!LogicalScalar.TryMultiply(Angle,LogicalScalar.FromRatio(1,2),out var HalfAngle)
            ||!LogicalMath.TrySinCos(HalfAngle,out var Sin,out var Cos)
            ||!LogicalScalar.TryMultiply(Unit.R,Sin,out var R)
            ||!LogicalScalar.TryMultiply(Unit.U,Sin,out var U)
            ||!LogicalScalar.TryMultiply(Unit.F,Sin,out var F)){return false;}
        return new LogicalQuaternion(R,U,F,Cos).TryNormalize(out Result);
    }
    public bool TryRotate(Logical.Vector3 Value,out Logical.Vector3 Result){
        // 単位元との乗算は1を掛けて0を加えるだけなので、Q64.64 では正確。
        // 静的メッシュと軸平行問い合わせでは、接触判定のたびにこの回転を使う。
        if(this==Identity){
            Result=Value;
            return true;
        }
        Result=default;
        var Point=new LogicalQuaternion(Value.R,Value.U,Value.F,LogicalScalar.Zero);
        if(!TryMultiply(this,Point,out var Rotated)||!TryMultiply(Rotated,this.Conjugate(),out Rotated)){return false;}
        Result=new Logical.Vector3(Rotated.R,Rotated.U,Rotated.F);
        return true;
    }
    private static bool TrySum(LogicalScalar First,LogicalScalar Second,LogicalScalar Third,LogicalScalar Fourth,out LogicalScalar Result){
        Result=default;
        return LogicalScalar.TryAdd(First,Second,out var FirstPair)&&LogicalScalar.TryAdd(Third,Fourth,out var SecondPair)&&LogicalScalar.TryAdd(FirstPair,SecondPair,out Result);
    }
    private static bool TryNegate(LogicalScalar Value,out LogicalScalar Result)=>LogicalScalar.TrySubtract(LogicalScalar.Zero,Value,out Result);
}
