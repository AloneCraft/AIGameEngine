using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Runtime.Physics;

public static partial class Physics<T> where T:unmanaged {
    /// <summary>運動量の各成分を主値と残差の和で保持する。</summary>
    public readonly record struct LinearMomentum(Space<T>.Vector3 Primary,Space<T>.Vector3 Residual);

    public readonly record struct CentralImpact(LinearMomentum First,LinearMomentum Second,T Impulse);

    /// <summary>
    /// 二球の中心を結ぶ単位法線と正の接近速度から、摩擦のない衝突を解く。
    /// <paramref name="Normal"/> は第1球から第2球へ向ける。成功時は作用と反作用を対で返す。
    /// </summary>
    public static bool TrySolveCentralImpact<TMath>(
        T FirstMass,T SecondMass,T ClosingSpeed,T Restitution,in Space<T>.Vector3 Normal,
        in LinearMomentum First,in LinearMomentum Second,out CentralImpact Result)
        where TMath:struct,IScalarMath<T> {
        Result=default;
        var Zero=TMath.Zero;
        var One=TMath.One;
        if(!TMath.IsFinite(FirstMass)||!TMath.IsFinite(SecondMass)||!TMath.IsFinite(ClosingSpeed)||!TMath.IsFinite(Restitution)
            ||TMath.Compare(FirstMass,Zero)<=0||TMath.Compare(SecondMass,Zero)<=0
            ||TMath.Compare(ClosingSpeed,Zero)<=0||TMath.Compare(Restitution,Zero)<0||TMath.Compare(Restitution,One)>0){
            return false;
        }

        var FirstIsSmaller=TMath.Compare(FirstMass,SecondMass)<=0;
        var Small=FirstIsSmaller?FirstMass:SecondMass;
        var Large=FirstIsSmaller?SecondMass:FirstMass;
        // Reduced mass = small / (1 + small / large). 質量の積も逆数も直接作らない。
        if(!TMath.TryDivide(Small,Large,out var Ratio)||!TMath.TryAdd(One,Ratio,out var Denominator)
            ||!TMath.TryDivide(Small,Denominator,out var ReducedMass)
            ||!TMath.TryMultiply(ReducedMass,ClosingSpeed,out var Inelastic)
            ||!TMath.TryAdd(One,Restitution,out var Bounce)||!TMath.TryMultiply(Inelastic,Bounce,out var Impulse)
            ||TMath.Compare(Impulse,Zero)<=0
            ||!TMath.TryMultiply(Normal.R,Impulse,out var R)||!TMath.TryMultiply(Normal.U,Impulse,out var U)
            ||!TMath.TryMultiply(Normal.F,Impulse,out var F)
            ||(TMath.Compare(R,Zero)==0&&TMath.Compare(U,Zero)==0&&TMath.Compare(F,Zero)==0)
            ||!TMath.TrySubtract(Zero,R,out var OppositeR)||!TMath.TrySubtract(Zero,U,out var OppositeU)
            ||!TMath.TrySubtract(Zero,F,out var OppositeF)
            ||!TryAccumulate<TMath>(First,new(OppositeR,OppositeU,OppositeF),out var FirstResult)
            ||!TryAccumulate<TMath>(Second,new(R,U,F),out var SecondResult)){
            return false;
        }
        Result=new(FirstResult,SecondResult,Impulse);
        return true;
    }

    private static bool TryAccumulate<TMath>(in LinearMomentum Momentum,in Space<T>.Vector3 Impulse,out LinearMomentum Result)
        where TMath:struct,IScalarMath<T> {
        Result=default;
        if(!TryAccumulateAxis<TMath>(Momentum.Primary.R,Momentum.Residual.R,Impulse.R,out var R,out var RemainderR)
            ||!TryAccumulateAxis<TMath>(Momentum.Primary.U,Momentum.Residual.U,Impulse.U,out var U,out var RemainderU)
            ||!TryAccumulateAxis<TMath>(Momentum.Primary.F,Momentum.Residual.F,Impulse.F,out var F,out var RemainderF)){
            return false;
        }
        Result=new(new(R,U,F),new(RemainderR,RemainderU,RemainderF));
        return true;
    }

    private static bool TryAccumulateAxis<TMath>(T Primary,T Residual,T Impulse,out T Sum,out T Remainder)
        where TMath:struct,IScalarMath<T> {
        Sum=default;
        Remainder=default;
        return TrySumWithError<TMath>(Primary,Impulse,out var Rounded,out var Error)
            &&TMath.TryAdd(Residual,Error,out var Correction)
            &&TrySumWithError<TMath>(Rounded,Correction,out Sum,out Remainder);
    }

    // TwoSum は浮動小数点の加算で失われた項を復元する。範囲内の固定小数点の加算では誤差はゼロ。
    private static bool TrySumWithError<TMath>(T Left,T Right,out T Sum,out T Error)
        where TMath:struct,IScalarMath<T> {
        Error=default;
        return TMath.TryAdd(Left,Right,out Sum)&&TMath.TrySubtract(Sum,Left,out var RightPart)
            &&TMath.TrySubtract(Sum,RightPart,out var LeftPart)
            &&TMath.TrySubtract(Left,LeftPart,out var LeftError)&&TMath.TrySubtract(Right,RightPart,out var RightError)
            &&TMath.TryAdd(LeftError,RightError,out Error);
    }
}
