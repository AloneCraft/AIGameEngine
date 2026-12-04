using AIGameEngine.Numerics;

namespace AIGameEngine.Runtime.Components.Physics;

public static partial class Physics<T> where T:unmanaged {
    public readonly record struct PrincipalInertia(T R,T U,T F);
    public readonly record struct AngularVelocity(T R,T U,T F);
    public readonly record struct Torque(T R,T U,T F);
    public readonly record struct AngularImpulse(T R,T U,T F);
    public readonly record struct AngularImpulseRemainder(T R,T U,T F);

    /// <summary>参照座標系の角速度で姿勢を進める。負の時間は逆向きの姿勢評価に使える。失敗時は姿勢を保持する。</summary>
    public static bool TryAdvanceRotation<TMath>(ref Space<T>.Rotation Rotation,in AngularVelocity Velocity,T Seconds)
        where TMath:struct,IScalarMath<T>{
        if(!TMath.IsFinite(Seconds)||!TryAngularLength<TMath>(Velocity,out var Speed)){return false;}
        if(TMath.Compare(Speed,TMath.Zero)==0){
            return Space<T>.TryNormalizeRotation<TMath>(Rotation,out _);
        }
        if(!TryDivideAngular<TMath>(Velocity,Speed,out var Axis)
            ||!TryAngularLength<TMath>(Axis,out var AxisLength)||!TryDivideAngular<TMath>(Axis,AxisLength,out var Unit)
            ||!TMath.TryMultiply(Speed,Seconds,out var Angle)
            ||!TMath.TryAdd(TMath.One,TMath.One,out var Two)||!TMath.TryDivide(Angle,Two,out var HalfAngle)
            ||!TMath.TrySinCos(HalfAngle,out var Sin,out var Cos)
            ||!TMath.TryMultiply(Unit.R,Sin,out var R)||!TMath.TryMultiply(Unit.U,Sin,out var U)
            ||!TMath.TryMultiply(Unit.F,Sin,out var F)
            ||!Space<T>.TryNormalizeRotation<TMath>(new(R,U,F,Cos),out var Delta)
            ||!Space<T>.TryMultiplyRotation<TMath>(Delta,Rotation,out var Candidate)
            ||!Space<T>.TryNormalizeRotation<TMath>(Candidate,out var Updated)){return false;}
        Rotation=Updated;
        return true;
    }

    /// <summary>トルクと減衰で角速度を更新してから姿勢を進める。途中で失敗した場合は全状態を保持する。</summary>
    public static bool TryAdvanceAngular<TMath>(ref Space<T>.Rotation Rotation,ref AngularVelocity Velocity,
        ref AngularImpulseRemainder Remainder,in PrincipalInertia Inertia,in Torque Torque,T Damping,T Seconds)
        where TMath:struct,IScalarMath<T>{
        var NextRotation=Rotation;
        var NextVelocity=Velocity;
        var NextRemainder=Remainder;
        if(!TryAdvanceAngularVelocity<TMath>(ref NextVelocity,ref NextRemainder,Inertia,Rotation,Torque,Damping,Seconds)
            ||!TryAdvanceRotation<TMath>(ref NextRotation,NextVelocity,Seconds)){return false;}
        Rotation=NextRotation;
        Velocity=NextVelocity;
        Remainder=NextRemainder;
        return true;
    }

    /// <summary>同じ固定ステップで並進と回転を進め、両方が成功したときだけ ECS に書き戻す。</summary>
    public static bool TryAdvanceBody<TMath>(ref Space<T>.Transform Transform,ref Velocity Velocity,
        ref AngularVelocity AngularVelocity,ref AngularImpulseRemainder AngularRemainder,in RigidBody Body,
        in PrincipalInertia Inertia,in Force Force,in Torque Torque,in Acceleration Acceleration,
        T LinearDamping,T AngularDamping,T Seconds) where TMath:struct,IScalarMath<T>{
        var Next=Transform;
        var NextVelocity=Velocity;
        var NextAngularVelocity=AngularVelocity;
        var NextAngularRemainder=AngularRemainder;
        if(!TryAdvanceLinear<TMath>(ref Next.Position,ref NextVelocity,Body,Force,Acceleration,LinearDamping,Seconds)
            ||!TryAdvanceAngular<TMath>(ref Next.Rotation,ref NextAngularVelocity,ref NextAngularRemainder,Inertia,Torque,AngularDamping,Seconds)){
            return false;
        }
        Transform=Next;
        Velocity=NextVelocity;
        AngularVelocity=NextAngularVelocity;
        AngularRemainder=NextAngularRemainder;
        return true;
    }

    private static bool TryAngularLength<TMath>(in AngularVelocity Value,out T Length) where TMath:struct,IScalarMath<T>{
        Length=default;
        return TMath.TryMultiply(Value.R,Value.R,out var RR)&&TMath.TryMultiply(Value.U,Value.U,out var UU)
            &&TMath.TryMultiply(Value.F,Value.F,out var FF)&&TMath.TryAdd(RR,UU,out var RU)
            &&TMath.TryAdd(RU,FF,out var Squared)&&TMath.TrySquareRoot(Squared,out Length);
    }

    private static bool TryDivideAngular<TMath>(in AngularVelocity Value,T Divisor,out AngularVelocity Result)
        where TMath:struct,IScalarMath<T>{
        Result=default;
        if(TMath.Compare(Divisor,TMath.Zero)==0||!TMath.TryDivide(Value.R,Divisor,out var R)
            ||!TMath.TryDivide(Value.U,Divisor,out var U)||!TMath.TryDivide(Value.F,Divisor,out var F)){return false;}
        Result=new(R,U,F);
        return true;
    }

    /// <summary>一定のトルクから、指定時間に加わる角力積を求める。</summary>
    public static bool TryIntegrateTorque<TMath>(in Torque Torque,T Seconds,out AngularImpulse Impulse)
        where TMath:struct,IScalarMath<T>{
        Impulse=default;
        if(!TMath.IsFinite(Seconds)||TMath.Compare(Seconds,TMath.Zero)<=0
            ||!TMath.TryMultiply(Torque.R,Seconds,out var R)||!TMath.TryMultiply(Torque.U,Seconds,out var U)
            ||!TMath.TryMultiply(Torque.F,Seconds,out var F)){return false;}
        Impulse=new(R,U,F);
        return true;
    }

    /// <summary>一定のトルクを反映してから減衰を適用する。失敗時は角速度と角力積残差を両方保持する。</summary>
    public static bool TryAdvanceAngularVelocity<TMath>(ref AngularVelocity Velocity,ref AngularImpulseRemainder Remainder,
        in PrincipalInertia Inertia,in Space<T>.Rotation PrincipalToReference,in Torque Torque,T Damping,T Seconds)
        where TMath:struct,IScalarMath<T>{
        var NextVelocity=Velocity;
        var NextRemainder=Remainder;
        if(!TMath.IsFinite(Damping)||TMath.Compare(Damping,TMath.Zero)<0
            ||!TryIntegrateTorque<TMath>(Torque,Seconds,out var Impulse)
            ||!TryGetDampingFactor<TMath>(Damping,Seconds,out var Factor)
            ||!TryApplyAngularImpulse<TMath>(ref NextVelocity,ref NextRemainder,Inertia,PrincipalToReference,Impulse)){
            return false;
        }
        if(TMath.Compare(Factor,TMath.One)!=0){
            if(!TMath.TryMultiply(NextVelocity.R,Factor,out var R)||!TMath.TryMultiply(NextVelocity.U,Factor,out var U)
                ||!TMath.TryMultiply(NextVelocity.F,Factor,out var F)
                ||!TMath.TryMultiply(NextRemainder.R,Factor,out var RestR)||!TMath.TryMultiply(NextRemainder.U,Factor,out var RestU)
                ||!TMath.TryMultiply(NextRemainder.F,Factor,out var RestF)){return false;}
            NextVelocity=new(R,U,F);
            NextRemainder=new(RestR,RestU,RestF);
        }
        Velocity=NextVelocity;
        Remainder=NextRemainder;
        return true;
    }

    /// <summary>重心から作用点への腕と線形力積から、同じ RUF 座標系で角力積を求める。</summary>
    public static bool TryGetAngularImpulse<TMath>(in Space<T>.Vector3 Lever,in LinearImpulse Impulse,out AngularImpulse Result)
        where TMath:struct,IScalarMath<T> {
        Result=default;
        if(!TryCrossAxis<TMath>(Lever.U,Impulse.F,Lever.F,Impulse.U,out var R)
            ||!TryCrossAxis<TMath>(Lever.F,Impulse.R,Lever.R,Impulse.F,out var U)
            ||!TryCrossAxis<TMath>(Lever.R,Impulse.U,Lever.U,Impulse.R,out var F)){
            return false;
        }
        Result=new(R,U,F);
        return true;
    }

    /// <summary>主慣性軸へ変換済みの角力積を適用し、角速度で表現できなかった分を保持する。</summary>
    public static bool TryApplyPrincipalAngularImpulse<TMath>(ref AngularVelocity Velocity,ref AngularImpulseRemainder Remainder,
        in PrincipalInertia Inertia,in AngularImpulse Impulse) where TMath:struct,IScalarMath<T> {
        if(!TryApplyPrincipalAxis<TMath>(Velocity.R,Remainder.R,Impulse.R,Inertia.R,out var R,out var RestR)
            ||!TryApplyPrincipalAxis<TMath>(Velocity.U,Remainder.U,Impulse.U,Inertia.U,out var U,out var RestU)
            ||!TryApplyPrincipalAxis<TMath>(Velocity.F,Remainder.F,Impulse.F,Inertia.F,out var F,out var RestF)){
            return false;
        }
        Velocity=new(R,U,F);
        Remainder=new(RestR,RestU,RestF);
        return true;
    }

    /// <summary>主慣性軸から参照座標系への姿勢を使い、角速度・入力の角力積・残差を参照座標系で扱う。</summary>
    public static bool TryApplyAngularImpulse<TMath>(ref AngularVelocity Velocity,ref AngularImpulseRemainder Remainder,
        in PrincipalInertia Inertia,in Space<T>.Rotation PrincipalToReference,in AngularImpulse Impulse)
        where TMath:struct,IScalarMath<T> {
        if(!TryProjectAngularResponse<TMath>(Velocity,Remainder,Inertia,PrincipalToReference,Impulse,out var Response)
            ||!TryGetAngularRemainder<TMath>(Velocity,Response.Speed,Inertia,Response,out var Remaining)){
            return false;
        }
        Velocity=Response.Speed;
        Remainder=Remaining;
        return true;
    }

    /// <summary>角速度のみを格納精度で保持し、姿勢・主慣性モーメント・角力積と残差を作業精度で扱う。</summary>
    public static bool TryApplyAngularImpulse<TAccumulator,TMath,TStorageEncoding,TAccumulatorEncoding>(
        ref AngularVelocity Velocity,ref Physics<TAccumulator>.AngularImpulseRemainder Remainder,
        in Physics<TAccumulator>.PrincipalInertia Inertia,in Space<TAccumulator>.Rotation PrincipalToReference,
        in Physics<TAccumulator>.AngularImpulse Impulse)
        where TAccumulator:unmanaged
        where TMath:struct,IScalarMath<TAccumulator>
        where TStorageEncoding:struct,ICoordinateEncoding<T>
        where TAccumulatorEncoding:struct,ICoordinateEncoding<TAccumulator> {
        if(!TryWidenAngularVelocity<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(Velocity,out var Initial)
            ||!Physics<TAccumulator>.TryProjectAngularResponse<TMath>(
                Initial,Remainder,Inertia,PrincipalToReference,Impulse,out var Response)
            ||!TryNarrow<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(Response.Speed.R,out var R)
            ||!TryNarrow<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(Response.Speed.U,out var U)
            ||!TryNarrow<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(Response.Speed.F,out var F)
            ||!TryWidenAngularVelocity<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(new(R,U,F),out var Stored)
            ||!Physics<TAccumulator>.TryGetAngularRemainder<TMath>(Initial,Stored,Inertia,Response,out var Remaining)){
            return false;
        }
        Velocity=new(R,U,F);
        Remainder=Remaining;
        return true;
    }

    private static bool TryWidenAngularVelocity<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(
        in AngularVelocity Velocity,out Physics<TAccumulator>.AngularVelocity Wide)
        where TAccumulator:unmanaged
        where TStorageEncoding:struct,ICoordinateEncoding<T>
        where TAccumulatorEncoding:struct,ICoordinateEncoding<TAccumulator> {
        Wide=default;
        if(!TryWidenExactly<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(Velocity.R,out var R)
            ||!TryWidenExactly<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(Velocity.U,out var U)
            ||!TryWidenExactly<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(Velocity.F,out var F)){
            return false;
        }
        Wide=new(R,U,F);
        return true;
    }

    private readonly record struct AngularResponse(AngularVelocity Speed,Space<T>.Vector3 Total,
        Space<T>.AffineTransform ToPrincipal,Space<T>.AffineTransform ToReference);

    private static bool TryProjectAngularResponse<TMath>(in AngularVelocity Velocity,in AngularImpulseRemainder Remainder,
        in PrincipalInertia Inertia,in Space<T>.Rotation PrincipalToReference,in AngularImpulse Impulse,out AngularResponse Response)
        where TMath:struct,IScalarMath<T> {
        Response=default;
        var One=TMath.One;
        if(!IsValidMoment<TMath>(Inertia.R)||!IsValidMoment<TMath>(Inertia.U)||!IsValidMoment<TMath>(Inertia.F)
            ||!Space<T>.TryCreateAffineTransform<TMath>(new(default,PrincipalToReference,new(One,One,One)),out var ToReference)
            ||!TMath.TryAdd(Impulse.R,Remainder.R,out var TotalR)
            ||!TMath.TryAdd(Impulse.U,Remainder.U,out var TotalU)
            ||!TMath.TryAdd(Impulse.F,Remainder.F,out var TotalF)){
            return false;
        }
        // 回転のみの逆変換は直交基底の転置。残差は剛体に固定せず参照座標系へ戻す。
        var ToPrincipal=new Space<T>.AffineTransform(
            new(ToReference.RAxis.R,ToReference.UAxis.R,ToReference.FAxis.R),
            new(ToReference.RAxis.U,ToReference.UAxis.U,ToReference.FAxis.U),
            new(ToReference.RAxis.F,ToReference.UAxis.F,ToReference.FAxis.F),default);
        if(!ToPrincipal.TryTransformVector<TMath>(new(TotalR,TotalU,TotalF),out var Local)
            ||!TMath.TryDivide(Local.R,Inertia.R,out var SpinR)
            ||!TMath.TryDivide(Local.U,Inertia.U,out var SpinU)
            ||!TMath.TryDivide(Local.F,Inertia.F,out var SpinF)
            ||!ToReference.TryTransformVector<TMath>(new(SpinR,SpinU,SpinF),out var Change)
            ||!TMath.TryAdd(Velocity.R,Change.R,out var R)
            ||!TMath.TryAdd(Velocity.U,Change.U,out var U)
            ||!TMath.TryAdd(Velocity.F,Change.F,out var F)){
            return false;
        }
        Response=new(new(R,U,F),new(TotalR,TotalU,TotalF),ToPrincipal,ToReference);
        return true;
    }

    private static bool TryGetAngularRemainder<TMath>(in AngularVelocity Initial,in AngularVelocity Stored,
        in PrincipalInertia Inertia,in AngularResponse Response,out AngularImpulseRemainder Remaining)
        where TMath:struct,IScalarMath<T> {
        Remaining=default;
        if(!TMath.TrySubtract(Stored.R,Initial.R,out var ActualR)
            ||!TMath.TrySubtract(Stored.U,Initial.U,out var ActualU)
            ||!TMath.TrySubtract(Stored.F,Initial.F,out var ActualF)
            ||!Response.ToPrincipal.TryTransformVector<TMath>(new(ActualR,ActualU,ActualF),out var ActualLocal)
            ||!TMath.TryMultiply(ActualLocal.R,Inertia.R,out var AppliedR)
            ||!TMath.TryMultiply(ActualLocal.U,Inertia.U,out var AppliedU)
            ||!TMath.TryMultiply(ActualLocal.F,Inertia.F,out var AppliedF)
            ||!Response.ToReference.TryTransformVector<TMath>(new(AppliedR,AppliedU,AppliedF),out var Applied)
            ||!TMath.TrySubtract(Response.Total.R,Applied.R,out var RestR)
            ||!TMath.TrySubtract(Response.Total.U,Applied.U,out var RestU)
            ||!TMath.TrySubtract(Response.Total.F,Applied.F,out var RestF)){
            return false;
        }
        Remaining=new(RestR,RestU,RestF);
        return true;
    }

    private static bool TryApplyPrincipalAxis<TMath>(T InitialSpeed,T Deferred,T Impulse,T Moment,out T Speed,out T Remainder)
        where TMath:struct,IScalarMath<T> {
        Speed=default;
        Remainder=default;
        return IsValidMoment<TMath>(Moment)
            &&TryApplyImpulseAxis<TMath>(InitialSpeed,Deferred,Impulse,Moment,out Speed,out Remainder);
    }

    private static bool IsValidMoment<TMath>(T Moment) where TMath:struct,IScalarMath<T> =>
        TMath.IsFinite(Moment)&&TMath.Compare(Moment,TMath.Zero)>0;

    private static bool TryCrossAxis<TMath>(T First,T Second,T Third,T Fourth,out T Result) where TMath:struct,IScalarMath<T> {
        Result=default;
        return TMath.TryMultiply(First,Second,out var Left)&&TMath.TryMultiply(Third,Fourth,out var Right)
            &&TMath.TrySubtract(Left,Right,out Result);
    }
}
