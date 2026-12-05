using AIGameEngine.Numerics;
using PhysicsComponents=AIGameEngine.Runtime.Components.Physics;
namespace AIGameEngine.Runtime.Physics;
public static partial class Physics<T>where T:unmanaged{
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
        where TMath:struct,IScalarMath<T>{
        Result=default;
        if(!TryComputeCentralImpulse<TMath>(FirstMass,SecondMass,ClosingSpeed,Restitution,Normal,out var Impulse,out var Directional)
            ||!TMath.TrySubtract(TMath.Zero,Directional.R,out var OppositeR)
            ||!TMath.TrySubtract(TMath.Zero,Directional.U,out var OppositeU)
            ||!TMath.TrySubtract(TMath.Zero,Directional.F,out var OppositeF)
            ||!TryAccumulate<TMath>(First,new(OppositeR,OppositeU,OppositeF),out var FirstResult)
            ||!TryAccumulate<TMath>(Second,Directional,out var SecondResult)){
            return false;
        }
        Result=new(FirstResult,SecondResult,Impulse);
        return true;
    }
    /// <summary>接触の単位法線から摩擦のない中心衝突を解き、異なる格納型の速度と作業型の残差をまとめて更新する。</summary>
    public static bool TryApplyCentralImpactFrom<TFirst,TSecond,TFirstEncoding,TSecondEncoding,TWorkEncoding,TWorkMath>(
        ref PhysicsComponents.Physics<TFirst>.Velocity FirstVelocity,
        ref PhysicsComponents.Physics<TSecond>.Velocity SecondVelocity,
        ref PhysicsComponents.Physics<T>.LinearImpulseRemainder FirstRemainder,
        ref PhysicsComponents.Physics<T>.LinearImpulseRemainder SecondRemainder,
        in PhysicsComponents.Physics<TFirst>.RigidBody FirstBody,in PhysicsComponents.Physics<TSecond>.RigidBody SecondBody,
        in Contact Contact,T Restitution,out T Impulse)
        where TFirst:unmanaged where TSecond:unmanaged
        where TFirstEncoding:struct,ICoordinateEncoding<TFirst>
        where TSecondEncoding:struct,ICoordinateEncoding<TSecond>
        where TWorkEncoding:struct,ICoordinateEncoding<T>
        where TWorkMath:struct,IScalarMath<T>{
        Impulse=default;
        var Normal=Contact.Normal;
        if(Space<TFirst>.ConvertScalar<T,TFirstEncoding,TWorkEncoding>(FirstBody.Mass.Value,out var FirstMass)!=CoordinateConversionStatus.Exact
            ||Space<TSecond>.ConvertScalar<T,TSecondEncoding,TWorkEncoding>(SecondBody.Mass.Value,out var SecondMass)!=CoordinateConversionStatus.Exact
            ||Space<TFirst>.ConvertVector<T,TFirstEncoding,TWorkEncoding>(new(FirstVelocity.R,FirstVelocity.U,FirstVelocity.F),out var A)!=CoordinateConversionStatus.Exact
            ||Space<TSecond>.ConvertVector<T,TSecondEncoding,TWorkEncoding>(new(SecondVelocity.R,SecondVelocity.U,SecondVelocity.F),out var B)!=CoordinateConversionStatus.Exact
            ||!TryClosingAxis<TWorkMath>(A.R,B.R,FirstRemainder.R,SecondRemainder.R,FirstMass,SecondMass,Normal.R,out var R)
            ||!TryClosingAxis<TWorkMath>(A.U,B.U,FirstRemainder.U,SecondRemainder.U,FirstMass,SecondMass,Normal.U,out var U)
            ||!TryClosingAxis<TWorkMath>(A.F,B.F,FirstRemainder.F,SecondRemainder.F,FirstMass,SecondMass,Normal.F,out var F)
            ||!TWorkMath.TryAdd(R,U,out var RU)||!TWorkMath.TryAdd(RU,F,out var ClosingSpeed)
            ||!TryComputeCentralImpulse<TWorkMath>(FirstMass,SecondMass,ClosingSpeed,Restitution,Normal,out var Magnitude,out var Directional)
            ||!TWorkMath.TrySubtract(TWorkMath.Zero,Directional.R,out var OppositeR)
            ||!TWorkMath.TrySubtract(TWorkMath.Zero,Directional.U,out var OppositeU)
            ||!TWorkMath.TrySubtract(TWorkMath.Zero,Directional.F,out var OppositeF)){
            return false;
        }
        var NextFirst=FirstVelocity;
        var NextSecond=SecondVelocity;
        var RemainingFirst=FirstRemainder;
        var RemainingSecond=SecondRemainder;
        if(!PhysicsComponents.Physics<TFirst>.TryApplyLinearImpulse<T,TWorkMath,TFirstEncoding,TWorkEncoding>(
                ref NextFirst,ref RemainingFirst,FirstBody,new(OppositeR,OppositeU,OppositeF))
            ||!PhysicsComponents.Physics<TSecond>.TryApplyLinearImpulse<T,TWorkMath,TSecondEncoding,TWorkEncoding>(
                ref NextSecond,ref RemainingSecond,SecondBody,new(Directional.R,Directional.U,Directional.F))){
            return false;
        }
        FirstVelocity=NextFirst;
        SecondVelocity=NextSecond;
        FirstRemainder=RemainingFirst;
        SecondRemainder=RemainingSecond;
        Impulse=Magnitude;
        return true;
    }
    private static bool TryClosingAxis<TMath>(T First,T Second,T FirstRemainder,T SecondRemainder,
        T FirstMass,T SecondMass,T Normal,out T Closing)where TMath:struct,IScalarMath<T>{
        Closing=default;
        // 大きな絶対速度へ補正を足すと、作業型でも微小な相対速度を失う。
        return TMath.TrySubtract(First,Second,out var Difference)
            &&TMath.TryDivide(FirstRemainder,FirstMass,out var FirstCorrection)
            &&TMath.TryDivide(SecondRemainder,SecondMass,out var SecondCorrection)
            &&TMath.TrySubtract(FirstCorrection,SecondCorrection,out var Correction)
            &&TMath.TryAdd(Difference,Correction,out var Relative)
            &&TMath.TryMultiply(Relative,Normal,out Closing);
    }
    private static bool TryComputeCentralImpulse<TMath>(T FirstMass,T SecondMass,T ClosingSpeed,T Restitution,
        in Space<T>.Vector3 Normal,out T Impulse,out Space<T>.Vector3 Directional)
        where TMath:struct,IScalarMath<T>{
        Impulse=default;
        Directional=default;
        var Zero=TMath.Zero;
        var One=TMath.One;
        if(!TMath.IsFinite(FirstMass)||!TMath.IsFinite(SecondMass)||!TMath.IsFinite(ClosingSpeed)||!TMath.IsFinite(Restitution)
            ||TMath.Compare(FirstMass,Zero)<=0||TMath.Compare(SecondMass,Zero)<=0
            ||TMath.Compare(ClosingSpeed,Zero)<=0||TMath.Compare(Restitution,Zero)<0||TMath.Compare(Restitution,One)>0){
            return false;
        }
        if(!TryReducedMass<TMath>(FirstMass,SecondMass,out var ReducedMass)
            ||!TMath.TryMultiply(ReducedMass,ClosingSpeed,out var Inelastic)
            ||!TMath.TryAdd(One,Restitution,out var Bounce)||!TMath.TryMultiply(Inelastic,Bounce,out Impulse)
            ||TMath.Compare(Impulse,Zero)<=0
            ||!TMath.TryMultiply(Normal.R,Impulse,out var R)||!TMath.TryMultiply(Normal.U,Impulse,out var U)
            ||!TMath.TryMultiply(Normal.F,Impulse,out var F)
            ||(TMath.Compare(R,Zero)==0&&TMath.Compare(U,Zero)==0&&TMath.Compare(F,Zero)==0)){
            return false;
        }
        Directional=new(R,U,F);
        return true;
    }
    private static bool TryReducedMass<TMath>(T First,T Second,out T ReducedMass)
        where TMath:struct,IScalarMath<T>{
        ReducedMass=default;
        var FirstIsSmaller=TMath.Compare(First,Second)<=0;
        T Small;
        if(FirstIsSmaller){
            Small=First;
        }else{
            Small=Second;
        }
        T Large;
        if(FirstIsSmaller){
            Large=Second;
        }else{
            Large=First;
        }
        // 質量の積や逆数の和を作らず、大小の比から換算質量を求める。
        return TMath.TryDivide(Small,Large,out var Ratio)&&TMath.TryAdd(TMath.One,Ratio,out var Denominator)
            &&TMath.TryDivide(Small,Denominator,out ReducedMass);
    }
    private static bool TryAccumulate<TMath>(in LinearMomentum Momentum,in Space<T>.Vector3 Impulse,out LinearMomentum Result)
        where TMath:struct,IScalarMath<T>{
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
        where TMath:struct,IScalarMath<T>{
        Sum=default;
        Remainder=default;
        return TrySumWithError<TMath>(Primary,Impulse,out var Rounded,out var Error)
            &&TMath.TryAdd(Residual,Error,out var Correction)
            &&TrySumWithError<TMath>(Rounded,Correction,out Sum,out Remainder);
    }
    // TwoSum は浮動小数点の加算で失われた項を復元する。範囲内の固定小数点の加算では誤差はゼロ。
    private static bool TrySumWithError<TMath>(T Left,T Right,out T Sum,out T Error)
        where TMath:struct,IScalarMath<T>{
        Error=default;
        return TMath.TryAdd(Left,Right,out Sum)&&TMath.TrySubtract(Sum,Left,out var RightPart)
            &&TMath.TrySubtract(Sum,RightPart,out var LeftPart)
            &&TMath.TrySubtract(Left,LeftPart,out var LeftError)&&TMath.TrySubtract(Right,RightPart,out var RightError)
            &&TMath.TryAdd(LeftError,RightError,out Error);
    }
}
