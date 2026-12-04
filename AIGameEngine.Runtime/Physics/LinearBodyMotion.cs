using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Components.Physics;

public static partial class Physics<T> where T:unmanaged {
    public struct Mass(T Value) {
        public T Value=Value;
    }

    public struct RigidBody(Mass Mass) {
        public Mass Mass=Mass;
    }

    public struct Velocity(T R,T U,T F) {
        public T R=R;
        public T U=U;
        public T F=F;
    }

    public struct Force(T R,T U,T F) {
        public T R=R;
        public T U=U;
        public T F=F;
    }

    public readonly record struct Acceleration(T R,T U,T F);
    public readonly record struct LinearImpulse(T R,T U,T F);

    /// <summary>線形速度の更新で表現できなかった運動量。速度と同じ参照座標系で保持する。</summary>
    public readonly record struct LinearImpulseRemainder(T R,T U,T F);

    /// <summary>同じ参照座標系で力を一定として、速度、位置の順に1ステップ進める。計算失敗時は両方の状態を保持する。</summary>
    public static bool TryAdvanceLinear<TMath>(ref Space<T>.Position Position,ref Velocity Velocity,
        in RigidBody Body,in Force Force,T Seconds) where TMath:struct,IScalarMath<T> {
        var Zero=TMath.Zero;
        return TryAdvanceLinear<TMath>(ref Position,ref Velocity,Body,Force,new(Zero,Zero,Zero),Zero,Seconds);
    }

    /// <summary>一定の外力、参照座標系の加速度、線形減衰をこの順に速度へ適用してから位置を進める。</summary>
    public static bool TryAdvanceLinear<TMath>(ref Space<T>.Position Position,ref Velocity Velocity,
        in RigidBody Body,in Force Force,in Acceleration Acceleration,T Damping,T Seconds) where TMath:struct,IScalarMath<T> {
        var Mass=Body.Mass.Value;
        if(!TMath.IsFinite(Mass)||TMath.Compare(Mass,TMath.Zero)<=0
            ||!TMath.IsFinite(Seconds)||TMath.Compare(Seconds,TMath.Zero)<=0
            ||!TMath.IsFinite(Damping)||TMath.Compare(Damping,TMath.Zero)<0
            ||!TryGetDampingFactor<TMath>(Damping,Seconds,out var Factor)
            ||!TryAdvanceAxis<TMath>(Position.R,Velocity.R,Force.R,Acceleration.R,Mass,Seconds,Factor,out var R,out var SpeedR)
            ||!TryAdvanceAxis<TMath>(Position.U,Velocity.U,Force.U,Acceleration.U,Mass,Seconds,Factor,out var U,out var SpeedU)
            ||!TryAdvanceAxis<TMath>(Position.F,Velocity.F,Force.F,Acceleration.F,Mass,Seconds,Factor,out var F,out var SpeedF)){
            return false;
        }
        Position=new(R,U,F);
        Velocity=new(SpeedR,SpeedU,SpeedF);
        return true;
    }

    private static bool TryAdvanceAxis<TMath>(T Position,T Velocity,T Force,T Acceleration,T Mass,T Seconds,T Factor,
        out T NextPosition,out T NextVelocity)
        where TMath:struct,IScalarMath<T> {
        NextPosition=default;
        NextVelocity=default;
        return TMath.TryDivide(Force,Mass,out var ForceAcceleration)
            &&TryAddScaled<TMath>(Velocity,ForceAcceleration,Seconds,out NextVelocity)
            &&(TMath.Compare(Acceleration,TMath.Zero)==0||TryAddScaled<TMath>(NextVelocity,Acceleration,Seconds,out NextVelocity))
            &&(TMath.Compare(Factor,TMath.One)==0||TMath.TryMultiply(NextVelocity,Factor,out NextVelocity))
            &&TryAddScaled<TMath>(Position,NextVelocity,Seconds,out NextPosition);
    }

    internal static bool TryGetDampingFactor<TMath>(T Damping,T Seconds,out T Factor) where TMath:struct,IScalarMath<T> {
        Factor=TMath.One;
        if(TMath.Compare(Damping,TMath.Zero)==0){return true;}
        if(!TMath.TryMultiply(Damping,Seconds,out var Loss)||!TMath.TrySubtract(TMath.One,Loss,out Factor)){return false;}
        if(TMath.Compare(Factor,TMath.Zero)<0){Factor=TMath.Zero;}
        return true;
    }

    internal static bool TryAddScaled<TMath>(T Initial,T Rate,T Seconds,out T Result) where TMath:struct,IScalarMath<T> {
        Result=default;
        return TMath.TryMultiply(Rate,Seconds,out var Change)&&TMath.TryAdd(Initial,Change,out Result);
    }

    /// <summary>衝撃量を速度へ適用し、丸め残差を次回へ繰り越す。失敗時はどちらの成分も更新しない。</summary>
    public static bool TryApplyLinearImpulse<TMath>(ref Velocity Velocity,ref LinearImpulseRemainder Remainder,
        in RigidBody Body,in LinearImpulse Impulse) where TMath:struct,IScalarMath<T> {
        var Mass=Body.Mass.Value;
        if(!TMath.IsFinite(Mass)||TMath.Compare(Mass,TMath.Zero)<=0
            ||!TryApplyImpulseAxis<TMath>(Velocity.R,Remainder.R,Impulse.R,Mass,out var R,out var RestR)
            ||!TryApplyImpulseAxis<TMath>(Velocity.U,Remainder.U,Impulse.U,Mass,out var U,out var RestU)
            ||!TryApplyImpulseAxis<TMath>(Velocity.F,Remainder.F,Impulse.F,Mass,out var F,out var RestF)){
            return false;
        }
        Velocity=new(R,U,F);
        Remainder=new(RestR,RestU,RestF);
        return true;
    }

    /// <summary>速度の格納型を保ち、力積と残差を別の精度で扱う。速度や質量を作業精度へ厳密に移せない場合は失敗する。</summary>
    public static bool TryApplyLinearImpulse<TAccumulator,TMath,TStorageEncoding,TAccumulatorEncoding>(
        ref Velocity Velocity,ref Physics<TAccumulator>.LinearImpulseRemainder Remainder,
        in RigidBody Body,in Physics<TAccumulator>.LinearImpulse Impulse)
        where TAccumulator:unmanaged
        where TMath:struct,IScalarMath<TAccumulator>
        where TStorageEncoding:struct,ICoordinateEncoding<T>
        where TAccumulatorEncoding:struct,ICoordinateEncoding<TAccumulator> {
        if(!TryWidenExactly<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(Body.Mass.Value,out var Mass)
            ||TMath.Compare(Mass,TMath.Zero)<=0
            ||!TryApplyWideImpulseAxis<TAccumulator,TMath,TStorageEncoding,TAccumulatorEncoding>(
                Velocity.R,Remainder.R,Impulse.R,Mass,out var R,out var RestR)
            ||!TryApplyWideImpulseAxis<TAccumulator,TMath,TStorageEncoding,TAccumulatorEncoding>(
                Velocity.U,Remainder.U,Impulse.U,Mass,out var U,out var RestU)
            ||!TryApplyWideImpulseAxis<TAccumulator,TMath,TStorageEncoding,TAccumulatorEncoding>(
                Velocity.F,Remainder.F,Impulse.F,Mass,out var F,out var RestF)){
            return false;
        }
        Velocity=new(R,U,F);
        Remainder=new(RestR,RestU,RestF);
        return true;
    }

    private static bool TryApplyWideImpulseAxis<TAccumulator,TMath,TStorageEncoding,TAccumulatorEncoding>(
        T InitialSpeed,TAccumulator Deferred,TAccumulator Impulse,TAccumulator Mass,out T Speed,out TAccumulator Remainder)
        where TAccumulator:unmanaged
        where TMath:struct,IScalarMath<TAccumulator>
        where TStorageEncoding:struct,ICoordinateEncoding<T>
        where TAccumulatorEncoding:struct,ICoordinateEncoding<TAccumulator> {
        Speed=default;
        Remainder=default;
        return TryWidenExactly<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(InitialSpeed,out var WideInitial)
            &&TryProjectImpulse<TAccumulator,TMath>(WideInitial,Deferred,Impulse,Mass,out var Projected,out var Total)
            &&TryNarrow<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(Projected,out Speed)
            &&TryWidenExactly<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(Speed,out var WideStored)
            &&TryGetImpulseRemainder<TAccumulator,TMath>(WideInitial,WideStored,Mass,Total,out Remainder);
    }

    private static bool TryNarrow<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(TAccumulator Wide,out T Value)
        where TAccumulator:unmanaged
        where TStorageEncoding:struct,ICoordinateEncoding<T>
        where TAccumulatorEncoding:struct,ICoordinateEncoding<TAccumulator> {
        Value=default;
        return TAccumulatorEncoding.TryEncode(Wide,out var Encoded)
            &&TStorageEncoding.TryDecode(Encoded,out Value);
    }

    private static bool TryWidenExactly<TAccumulator,TStorageEncoding,TAccumulatorEncoding>(T Value,out TAccumulator Wide)
        where TAccumulator:unmanaged
        where TStorageEncoding:struct,ICoordinateEncoding<T>
        where TAccumulatorEncoding:struct,ICoordinateEncoding<TAccumulator> {
        Wide=default;
        return TStorageEncoding.TryEncode(Value,out var Encoded)
            &&TAccumulatorEncoding.TryDecode(Encoded,out Wide)
            &&TAccumulatorEncoding.TryEncode(Wide,out var RoundTrip)
            &&Encoded.AsSpan().SequenceEqual(RoundTrip);
    }

    private static bool TryApplyImpulseAxis<TMath>(T InitialSpeed,T Deferred,T Impulse,T Mass,out T Speed,out T Remainder)
        where TMath:struct,IScalarMath<T> {
        Remainder=default;
        return TryProjectImpulse<T,TMath>(InitialSpeed,Deferred,Impulse,Mass,out Speed,out var Total)
            &&TryGetImpulseRemainder<T,TMath>(InitialSpeed,Speed,Mass,Total,out Remainder);
    }

    private static bool TryProjectImpulse<TWork,TMath>(TWork Speed,TWork Deferred,TWork Impulse,TWork Mass,
        out TWork Projected,out TWork Total)
        where TWork:unmanaged where TMath:struct,IScalarMath<TWork> {
        Projected=default;
        return TMath.TryAdd(Deferred,Impulse,out Total)
            &&TMath.TryDivide(Total,Mass,out var Change)
            &&TMath.TryAdd(Speed,Change,out Projected);
    }

    private static bool TryGetImpulseRemainder<TWork,TMath>(TWork InitialSpeed,TWork StoredSpeed,TWork Mass,TWork Total,out TWork Remainder)
        where TWork:unmanaged where TMath:struct,IScalarMath<TWork> {
        // 速度への加算で丸まった分も残すため、実際に保存できた速度差から運動量を戻す。
        Remainder=default;
        return TMath.TrySubtract(StoredSpeed,InitialSpeed,out var AppliedChange)
            &&TMath.TryMultiply(AppliedChange,Mass,out var AppliedImpulse)
            &&TMath.TrySubtract(Total,AppliedImpulse,out Remainder);
    }
}
