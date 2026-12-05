using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
using AIGameEngine.Numerics.World;
namespace AIGameEngine.Runtime.Physics;
public enum OrbitalStepStatus:byte{Success,InvalidInput,CoincidentBodies,OutOfRange,InsufficientPrecision,OutsideRetainedInterval}
public static partial class Physics<T>where T:unmanaged{
    /// <summary>同じ慣性系に属する天体。重力パラメーターは GM、運動量は GM × 速度。</summary>
    public readonly record struct OrbitalBody(ulong Id,T GravityParameter,Space<T>.Position Position,LinearMomentum ScaledMomentum);
    /// <summary>慣性系で測った保存量。質量に G を掛けた GM を使うため、各値も物理量に G を掛けた値になる。</summary>
    public readonly record struct OrbitalConservation(LinearMomentum LinearMomentum,Space<T>.Vector3 AngularMomentum,
        T KineticEnergy,T PotentialEnergy,T TotalEnergy);
    /// <summary>指定した慣性系の原点まわりの角運動量と、全運動量・エネルギーを調べる。積分状態は更新しない。</summary>
    public static OrbitalStepStatus GetOrbitalConservation<TMath>(ReadOnlySpan<OrbitalBody>Bodies,Space<T>.Position Origin,
        out OrbitalConservation Conservation)where TMath:struct,IScalarMath<T>{
        Conservation=default;
        if(Bodies.IsEmpty||!ValidOrbitalBodies<TMath>(Bodies)||!IsFinitePosition<TMath>(Origin)){
            return OrbitalStepStatus.InvalidInput;
        }
        if(!TMath.TryAdd(TMath.One,TMath.One,out var Two)){return OrbitalStepStatus.OutOfRange;}
        LinearMomentum Linear=default,Angular=default;
        T Kinetic=TMath.Zero,Potential=TMath.Zero;
        for(int I=0;I<Bodies.Length;I++){
            ref readonly var Body=ref Bodies[I];
            var Primary=Body.ScaledMomentum.Primary;
            var Residual=Body.ScaledMomentum.Residual;
            if(!TryAccumulate<TMath>(Linear,Primary,out var LinearMain)
                ||!TryAccumulate<TMath>(LinearMain,Residual,out Linear)
                ||!Space<T>.TryRelativeTo<TMath>(Body.Position,Origin,out var Offset)
                ||!TryOrbitalCross<TMath>(Offset,Primary,out var AngularMain)
                ||!TryOrbitalCross<TMath>(Offset,Residual,out var AngularResidual)
                ||!TryAccumulate<TMath>(Angular,AngularMain,out var PartialAngular)
                ||!TryAccumulate<TMath>(PartialAngular,AngularResidual,out Angular)
                ||!TryGetOrbitalVelocity<TMath>(Body,out var Velocity)
                ||!TryOrbitalDot<TMath>(Primary,Velocity,out var PowerMain)
                ||!TryOrbitalDot<TMath>(Residual,Velocity,out var PowerResidual)
                ||!TMath.TryAdd(PowerMain,PowerResidual,out var TwiceKinetic)
                ||!TMath.TryDivide(TwiceKinetic,Two,out var BodyKinetic)
                ||!TMath.TryAdd(Kinetic,BodyKinetic,out Kinetic)){
                return OrbitalStepStatus.OutOfRange;
            }
            for(int J=I+1;J<Bodies.Length;J++){
                ref readonly var Other=ref Bodies[J];
                var Status=GetOrbitalSeparation<TMath>(Body,Other,out var Distance,out _);
                if(Status!=OrbitalStepStatus.Success){return Status;}
                T Small;
                if(TMath.Compare(Body.GravityParameter,Other.GravityParameter)<0){
                    Small=Body.GravityParameter;
                }else{
                    Small=Other.GravityParameter;
                }
                T Large;
                if(TMath.Compare(Body.GravityParameter,Other.GravityParameter)<0){
                    Large=Other.GravityParameter;
                }else{
                    Large=Body.GravityParameter;
                }
                if(!TMath.TryDivide(Large,Distance,out var Ratio)
                    ||!TMath.TryMultiply(Ratio,Small,out var Magnitude)
                    ||!TMath.TrySubtract(Potential,Magnitude,out Potential)){return OrbitalStepStatus.OutOfRange;}
                if(TMath.Compare(Magnitude,TMath.Zero)==0){return OrbitalStepStatus.InsufficientPrecision;}
            }
        }
        if(!TMath.TryAdd(Kinetic,Potential,out var Total)
            ||!TMath.TryAdd(Angular.Primary.R,Angular.Residual.R,out var R)
            ||!TMath.TryAdd(Angular.Primary.U,Angular.Residual.U,out var U)
            ||!TMath.TryAdd(Angular.Primary.F,Angular.Residual.F,out var F)){
            return OrbitalStepStatus.OutOfRange;
        }
        Conservation=new(Linear,new(R,U,F),Kinetic,Potential,Total);
        return OrbitalStepStatus.Success;
    }
    private static bool TryOrbitalCross<TMath>(in Space<T>.Vector3 A,in Space<T>.Vector3 B,out Space<T>.Vector3 Result)
        where TMath:struct,IScalarMath<T>{
        Result=default;
        if(!TryOrbitalDifferenceOfProducts<TMath>(A.U,B.F,A.F,B.U,out var R)
            ||!TryOrbitalDifferenceOfProducts<TMath>(A.F,B.R,A.R,B.F,out var U)
            ||!TryOrbitalDifferenceOfProducts<TMath>(A.R,B.U,A.U,B.R,out var F)){return false;}
        Result=new(R,U,F);
        return true;
    }
    private static bool TryOrbitalDifferenceOfProducts<TMath>(T A,T B,T C,T D,out T Result)
        where TMath:struct,IScalarMath<T>{
        Result=default;
        return TMath.TryMultiply(A,B,out var First)&&TMath.TryMultiply(C,D,out var Second)
            &&TMath.TrySubtract(First,Second,out Result);
    }
    private static bool TryOrbitalDot<TMath>(in Space<T>.Vector3 A,in Space<T>.Vector3 B,out T Result)
        where TMath:struct,IScalarMath<T>{
        Result=default;
        return TMath.TryMultiply(A.R,B.R,out var R)&&TMath.TryMultiply(A.U,B.U,out var U)
            &&TMath.TryMultiply(A.F,B.F,out var F)&&TMath.TryAdd(R,U,out var RU)&&TMath.TryAdd(RU,F,out Result);
    }
    /// <summary>相互重力を kick–drift–kick で1回進める。天体 ID は昇順。距離・時間・重力パラメーターは一貫した単位を使う。</summary>
    public static OrbitalStepStatus StepOrbitalGravity<TMath>(Span<OrbitalBody>Bodies,T Seconds,Span<OrbitalBody>Scratch)
        where TMath:struct,IScalarMath<T>{
        if(!TMath.IsFinite(Seconds)||TMath.Compare(Seconds,TMath.Zero)==0||Scratch.Length<Bodies.Length
            ||Bodies.Overlaps(Scratch)||!ValidOrbitalBodies<TMath>(Bodies)){return OrbitalStepStatus.InvalidInput;}
        if(!TMath.TryAdd(TMath.One,TMath.One,out var Two)||!TMath.TryDivide(Seconds,Two,out var Half)){
            return OrbitalStepStatus.OutOfRange;
        }
        if(TMath.Compare(Half,TMath.Zero)==0){return OrbitalStepStatus.InsufficientPrecision;}
        Scratch=Scratch[..Bodies.Length];
        Bodies.CopyTo(Scratch);
        var Status=KickOrbitalBodies<TMath>(Scratch,Half);
        if(Status!=OrbitalStepStatus.Success){return Status;}
        for(int Index=0;Index<Scratch.Length;Index++){
            ref var Body=ref Scratch[Index];
            if(!TryGetOrbitalVelocity<TMath>(Body,out var Velocity)
                ||!TryAdvanceOrbitAxis<TMath>(Body.Position.R,Velocity.R,Seconds,out var R)
                ||!TryAdvanceOrbitAxis<TMath>(Body.Position.U,Velocity.U,Seconds,out var U)
                ||!TryAdvanceOrbitAxis<TMath>(Body.Position.F,Velocity.F,Seconds,out var F)){
                return OrbitalStepStatus.OutOfRange;
            }
            Body=Body with{Position=new(R,U,F)};
        }
        Status=KickOrbitalBodies<TMath>(Scratch,Half);
        if(Status==OrbitalStepStatus.Success){Scratch.CopyTo(Bodies);}
        return Status;
    }
    public static bool TryGetOrbitalVelocity<TMath>(in OrbitalBody Body,out Space<T>.Vector3 Velocity)
        where TMath:struct,IScalarMath<T>{
        Velocity=default;
        if(!TMath.IsFinite(Body.GravityParameter)||TMath.Compare(Body.GravityParameter,TMath.Zero)<=0){return false;}
        var P=Body.ScaledMomentum.Primary;
        var E=Body.ScaledMomentum.Residual;
        if(!TryOrbitalVelocityAxis<TMath>(P.R,E.R,Body.GravityParameter,out var R)
            ||!TryOrbitalVelocityAxis<TMath>(P.U,E.U,Body.GravityParameter,out var U)
            ||!TryOrbitalVelocityAxis<TMath>(P.F,E.F,Body.GravityParameter,out var F)){return false;}
        Velocity=new(R,U,F);
        return true;
    }
    internal static bool TryApplyOrbitalMomentum<TMath>(in OrbitalBody Body,in Space<T>.Vector3 Impulse,out OrbitalBody Result)
        where TMath:struct,IScalarMath<T>{
        Result=default;
        if(!TryAccumulate<TMath>(Body.ScaledMomentum,Impulse,out var Momentum)){return false;}
        Result=Body with{ScaledMomentum=Momentum};
        return true;
    }
    public static OrbitalStepStatus GetOrbitalAcceleration<TMath>(ReadOnlySpan<OrbitalBody>Bodies,int Index,out Space<T>.Vector3 Acceleration)
        where TMath:struct,IScalarMath<T>{
        Acceleration=default;
        if((uint)Index>=(uint)Bodies.Length||!ValidOrbitalBodies<TMath>(Bodies)){return OrbitalStepStatus.InvalidInput;}
        LinearMomentum Sum=default;
        for(int Other=0;Other<Bodies.Length;Other++){
            if(Other==Index){continue;}
            var Status=GetOrbitalSeparation<TMath>(Bodies[Index],Bodies[Other],out var Distance,out var Direction);
            if(Status!=OrbitalStepStatus.Success){return Status;}
            if(!TMath.TryDivide(Bodies[Other].GravityParameter,Distance,out var Ratio)
                ||!TMath.TryDivide(Ratio,Distance,out var Magnitude)
                ||!TryScaleOrbitalVector<TMath>(Direction,Magnitude,out var Term)
                ||!TryAccumulate<TMath>(Sum,Term,out var Next)){return OrbitalStepStatus.OutOfRange;}
            if(OrbitalVectorIsZero<TMath>(Term)){return OrbitalStepStatus.InsufficientPrecision;}
            Sum=Next;
        }
        if(TryGetOrbitalVelocity<TMath>(new(0,TMath.One,default,Sum),out Acceleration)){
            return OrbitalStepStatus.Success;
        }else{
            return OrbitalStepStatus.OutOfRange;
        }
    }
    private static OrbitalStepStatus KickOrbitalBodies<TMath>(Span<OrbitalBody>Bodies,T Half)
        where TMath:struct,IScalarMath<T>{
        for(int I=0;I<Bodies.Length;I++){
            for(int J=I+1;J<Bodies.Length;J++){
                ref var First=ref Bodies[I];
                ref var Second=ref Bodies[J];
                var Status=GetOrbitalSeparation<TMath>(First,Second,out var Distance,out var Direction);
                if(Status!=OrbitalStepStatus.Success){return Status;}
                // GM₁ GM₂ Δt / r²。大きな質量積・距離の二乗を作らない。
                if(!TMath.TryDivide(First.GravityParameter,Distance,out var FirstRatio)
                    ||!TMath.TryDivide(Second.GravityParameter,Distance,out var SecondRatio)
                    ||!TMath.TryMultiply(FirstRatio,Half,out var Scaled)
                    ||!TMath.TryMultiply(Scaled,SecondRatio,out var Magnitude)
                    ||!TryScaleOrbitalVector<TMath>(Direction,Magnitude,out var Impulse)
                    ||!TMath.TrySubtract(TMath.Zero,Impulse.R,out var R)
                    ||!TMath.TrySubtract(TMath.Zero,Impulse.U,out var U)
                    ||!TMath.TrySubtract(TMath.Zero,Impulse.F,out var F)
                    ||!TryAccumulate<TMath>(First.ScaledMomentum,Impulse,out var FirstMomentum)
                    ||!TryAccumulate<TMath>(Second.ScaledMomentum,new(R,U,F),out var SecondMomentum)){
                    return OrbitalStepStatus.OutOfRange;
                }
                if(OrbitalVectorIsZero<TMath>(Impulse)){return OrbitalStepStatus.InsufficientPrecision;}
                First=First with{ScaledMomentum=FirstMomentum};
                Second=Second with{ScaledMomentum=SecondMomentum};
            }
        }
        return OrbitalStepStatus.Success;
    }
    private static OrbitalStepStatus GetOrbitalSeparation<TMath>(in OrbitalBody First,in OrbitalBody Second,out T Distance,
        out Space<T>.Vector3 Direction)where TMath:struct,IScalarMath<T>{
        Distance=default;
        Direction=default;
        if(!Space<T>.TryRelativeTo<TMath>(Second.Position,First.Position,out var Delta)
            ||!Space<T>.TryLengthAndDirection<TMath>(Delta,out Distance,out Direction)){return OrbitalStepStatus.OutOfRange;}
        if(TMath.Compare(Distance,TMath.Zero)==0){
            return OrbitalStepStatus.CoincidentBodies;
        }else{
            return OrbitalStepStatus.Success;
        }
    }
    private static bool ValidOrbitalBodies<TMath>(ReadOnlySpan<OrbitalBody>Bodies)where TMath:struct,IScalarMath<T>{
        ulong Previous=0;
        foreach(ref readonly var Body in Bodies){
            if(Body.Id<=Previous||!TMath.IsFinite(Body.GravityParameter)||TMath.Compare(Body.GravityParameter,TMath.Zero)<=0
                ||!IsFinitePosition<TMath>(Body.Position)||!OrbitalVectorIsFinite<TMath>(Body.ScaledMomentum.Primary)
                ||!OrbitalVectorIsFinite<TMath>(Body.ScaledMomentum.Residual)){return false;}
            Previous=Body.Id;
        }
        return true;
    }
    private static bool OrbitalVectorIsFinite<TMath>(in Space<T>.Vector3 V)where TMath:struct,IScalarMath<T> =>
        TMath.IsFinite(V.R)&&TMath.IsFinite(V.U)&&TMath.IsFinite(V.F);
    private static bool OrbitalVectorIsZero<TMath>(in Space<T>.Vector3 V)where TMath:struct,IScalarMath<T> =>
        TMath.Compare(V.R,TMath.Zero)==0&&TMath.Compare(V.U,TMath.Zero)==0&&TMath.Compare(V.F,TMath.Zero)==0;
    private static bool TryScaleOrbitalVector<TMath>(in Space<T>.Vector3 V,T Scale,out Space<T>.Vector3 Result)
        where TMath:struct,IScalarMath<T>{
        Result=default;
        if(!TMath.TryMultiply(V.R,Scale,out var R)||!TMath.TryMultiply(V.U,Scale,out var U)
            ||!TMath.TryMultiply(V.F,Scale,out var F)){return false;}
        Result=new(R,U,F);
        return true;
    }
    private static bool TryAdvanceOrbitAxis<TMath>(T Position,T Velocity,T Seconds,out T Next)where TMath:struct,IScalarMath<T>{
        Next=default;
        return TMath.TryMultiply(Velocity,Seconds,out var Drift)&&TMath.TryAdd(Position,Drift,out Next);
    }
    private static bool TryOrbitalVelocityAxis<TMath>(T Primary,T Residual,T Parameter,out T Velocity)where TMath:struct,IScalarMath<T>{
        Velocity=default;
        if(!TMath.TryDivide(Primary,Parameter,out var Value)){return false;}
        if(TMath.Compare(Residual,TMath.Zero)==0){Velocity=Value;return true;}
        return TMath.TryDivide(Residual,Parameter,out var Correction)&&TMath.TryAdd(Value,Correction,out Velocity);
    }
}
public static class OrbitalReferenceFrames{
    /// <summary>天体の並進状態を、親慣性系を共有する参照枠の次回コミットに入れる。回転はこの枠の子で設定する。</summary>
    public static OrbitalStepStatus Enqueue(ReferenceFrameGraph Graph,ReferenceFrameId Frame,ReferenceFrameId InertialParent,
        ReadOnlySpan<Physics<LogicalScalar>.OrbitalBody>Bodies,int Index,LogicalScalar MetresPerUnit){
        ArgumentNullException.ThrowIfNull(Graph);
        if(MetresPerUnit<=0||!Graph.Current.TryGetParent(Frame,out var Parent)||Parent!=InertialParent){
            return OrbitalStepStatus.InvalidInput;
        }
        var Status=Physics<LogicalScalar>.GetOrbitalAcceleration<ProfileScalarMath>(Bodies,Index,out var Acceleration);
        if(Status!=OrbitalStepStatus.Success){return Status;}
        var Body=Bodies[Index];
        if(!Physics<LogicalScalar>.TryGetOrbitalVelocity<ProfileScalarMath>(Body,out var Velocity)){return OrbitalStepStatus.OutOfRange;}
        try{
            var Position=new Logical.Vector3(Body.Position.R,Body.Position.U,Body.Position.F)*MetresPerUnit;
            var Linear=new Logical.Vector3(Velocity.R,Velocity.U,Velocity.F)*MetresPerUnit;
            var Gravity=new Logical.Vector3(Acceleration.R,Acceleration.U,Acceleration.F)*MetresPerUnit;
            Graph.SetPose(Frame,Graph.Current.GetPose(Frame)with{Position=Position},new(Linear,default),new(Gravity,default));
        }catch(OverflowException){return OrbitalStepStatus.OutOfRange;}
        return OrbitalStepStatus.Success;
    }
}
