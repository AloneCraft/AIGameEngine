namespace AIGameEngine.Numerics;
public static partial class Space<T>where T:unmanaged{
    /// <summary>論理ベクトルの長さを保存型の精度で求める。</summary>
    public static bool TryLength<TMath>(in Vector3 Value,out T Length)where TMath:struct,IScalarMath<T>{
        var Success=Measure<TMath>(Value,out var Magnitude,out _,out _);
        if(Success){
            Length=Magnitude;
        }else{
            Length=default;
        }
        return Success;
    }
    /// <summary>零ベクトルの長さと方向はどちらもゼロ。非有限または範囲外なら false。</summary>
    public static bool TryLengthAndDirection<TMath>(in Vector3 Value,out T Length,out Vector3 Direction)
        where TMath:struct,IScalarMath<T>{
        if(Measure<TMath>(Value,out var Magnitude,out var Components,out var Divisor)){
            if(TMath.Compare(Divisor,TMath.Zero)==0){
                Length=TMath.Zero;
                Direction=default;
                return true;
            }
            if(TryDivide<TMath>(Components,Divisor,out Direction)){Length=Magnitude;return true;}
        }
        Length=default;
        Direction=default;
        return false;
    }
    private static bool Measure<TMath>(in Vector3 Value,out T Length,out Vector3 Components,out T Divisor)
        where TMath:struct,IScalarMath<T>{
        Length=Divisor=default;
        Components=Value;
        if(!TryMagnitude<TMath>(Value.R,out var R)||!TryMagnitude<TMath>(Value.U,out var U)||!TryMagnitude<TMath>(Value.F,out var F)){return false;}
        T Max;
        if(TMath.Compare(R,U)>=0){
            Max=R;
        }else{
            Max=U;
        }
        if(TMath.Compare(F,Max)>0){Max=F;}
        if(TMath.Compare(Max,TMath.Zero)==0){return true;}
        // 1 軸だけなら二乗・平方根のどちらにも丸めを持ち込まない。
        int 選んだ値;
        if(TMath.Compare(R,TMath.Zero)!=0){
            選んだ値=1;
        }else{
            選んだ値=0;
        }
        int 選んだ値2;
        if(TMath.Compare(U,TMath.Zero)!=0){
            選んだ値2=1;
        }else{
            選んだ値2=0;
        }
        int 前の値=選んだ値+選んだ値2;
        int 選んだ値3;
        if(TMath.Compare(F,TMath.Zero)!=0){
            選んだ値3=1;
        }else{
            選んだ値3=0;
        }
        var NonZero=前の値+選んだ値3;
        if(NonZero==1){Length=Divisor=Max;return true;}
        if(TMath.Compare(Max,TMath.One)>=0&&TryNorm<TMath>(Value,out Length)){
            Divisor=Length;
            return true;
        }
        // 小さい距離の二乗が量子化される前に成分を拡大する。方向もこのスケールで割り、
        // 最終的な長さを保存型の最小単位へ丸めた誤差が法線に伝わるのを防ぐ。
        return TryDivide<TMath>(Value,Max,out Components)&&TryNorm<TMath>(Components,out Divisor)
            &&TMath.TryMultiply(Max,Divisor,out Length);
    }
    private static bool TryMagnitude<TMath>(T Value,out T Magnitude)where TMath:struct,IScalarMath<T>{
        Magnitude=default;
        if(!TMath.IsFinite(Value)){return false;}
        if(TMath.Compare(Value,TMath.Zero)<0){return TMath.TrySubtract(TMath.Zero,Value,out Magnitude);}
        Magnitude=Value;
        return true;
    }
    private static bool TryNorm<TMath>(in Vector3 Value,out T Length)where TMath:struct,IScalarMath<T>{
        Length=default;
        return TMath.TryMultiply(Value.R,Value.R,out var R)&&TMath.TryMultiply(Value.U,Value.U,out var U)
            &&TMath.TryMultiply(Value.F,Value.F,out var F)&&TMath.TryAdd(R,U,out var RU)&&TMath.TryAdd(RU,F,out var Squared)
            &&TMath.TrySquareRoot(Squared,out Length);
    }
    private static bool TryDivide<TMath>(in Vector3 Value,T Divisor,out Vector3 Result)where TMath:struct,IScalarMath<T>{
        Result=default;
        if(!TMath.TryDivide(Value.R,Divisor,out var R)||!TMath.TryDivide(Value.U,Divisor,out var U)
            ||!TMath.TryDivide(Value.F,Divisor,out var F)){return false;}
        Result=new(R,U,F);
        return true;
    }
}
