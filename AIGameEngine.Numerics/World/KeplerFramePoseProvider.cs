using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
namespace AIGameEngine.Numerics.World;
public readonly record struct ReferenceFrameTime(ulong Tick,LogicalScalar TimeScale){
    public static ReferenceFrameTime Fixed(ulong Tick)=>new(Tick,LogicalScalar.One);
}
public readonly record struct KeplerOrbit(
    LogicalScalar SemiMajorAxis,
    LogicalScalar Eccentricity,
    LogicalScalar Inclination,
    LogicalScalar LongitudeOfAscendingNode,
    LogicalScalar ArgumentOfPeriapsis,
    LogicalScalar MeanAnomalyAtEpoch,
    LogicalScalar MeanMotionPerTick,
    ulong EpochTick){
    public bool TryValidate(out string Error){
        if(this.SemiMajorAxis<=LogicalScalar.Zero){Error="Semi-major axis must be positive.";return false;}
        if(this.Eccentricity<LogicalScalar.Zero||this.Eccentricity>=LogicalScalar.One){Error="Elliptic eccentricity must be in [0,1).";return false;}
        if(this.MeanMotionPerTick<=LogicalScalar.Zero){Error="Mean motion per tick must be positive.";return false;}
        if(!LogicalScalar.TrySubtract(LogicalScalar.One,this.Eccentricity,out var PeriapsisFactor)
            ||!LogicalScalar.TryMultiply(this.SemiMajorAxis,PeriapsisFactor,out var Periapsis)
            ||Periapsis<=LogicalScalar.Zero){Error="Periapsis must be representable and positive.";return false;}
        Error=string.Empty;
        return true;
    }
}
/// <param name="Velocity">親参照系での1ティックあたりの速度。基準時刻の前後とも、時刻を進める向きを正に取る。</param>
/// <param name="Pose">親参照系から見た軌道上の姿勢。</param>
/// <param name="MeanAnomaly">評価時刻の平均近点角。</param>
/// <param name="EccentricAnomaly">評価時刻の離心近点角。</param>
public readonly record struct KeplerFrameState(FramePose Pose,Logical.Vector3 Velocity,LogicalScalar MeanAnomaly,LogicalScalar EccentricAnomaly);
public enum KeplerPropagationErrorCode{None,InvalidFrame,MissingFrame,ArithmeticOverflow,NonConvergent}
public readonly record struct KeplerPropagationError(KeplerPropagationErrorCode Code,string Message){
    public static KeplerPropagationError None=>new(KeplerPropagationErrorCode.None,string.Empty);
}
public sealed class KeplerFramePoseProvider{
    private const int MaximumSolverIterations=24;
    private static readonly LogicalScalar SolverTolerance=LogicalNumeric.Tolerance(58,8);
    private static readonly LogicalScalar HighEccentricityThreshold=LogicalScalar.ParseInvariant("0.8");
    public KeplerFramePoseProvider(ReferenceFrameId Frame,KeplerOrbit Orbit){
        if(!Frame.IsValid){throw new ArgumentException("A valid target frame is required.",nameof(Frame));}
        if(!Orbit.TryValidate(out var Error)){throw new ArgumentException(Error,nameof(Orbit));}
        this.Frame=Frame;
        this.Orbit=Orbit;
    }
    public ReferenceFrameId Frame{get;}
    public KeplerOrbit Orbit{get;}
    public bool TryEvaluate(ReferenceFrameTime Time,out KeplerFrameState State,out KeplerPropagationError Error){
        State=default;
        Error=KeplerPropagationError.None;
        if(!LogicalScalar.TryMultiply(this.Orbit.MeanMotionPerTick,Time.TimeScale,out var EffectiveMotion)){
            return Fail(KeplerPropagationErrorCode.ArithmeticOverflow,"Scaled mean motion is not representable.",out Error);
        }
        var Reverse=Time.Tick<this.Orbit.EpochTick;
        ulong Elapsed;
        if(Reverse){
            Elapsed=this.Orbit.EpochTick-Time.Tick;
        }else{
            Elapsed=Time.Tick-this.Orbit.EpochTick;
        }
        // 基準時刻より前は位相を逆にたどる。速度は評価時刻を進めたときの微分で返す。
        var PhaseStep=EffectiveMotion;
        if(Reverse&&!LogicalScalar.TrySubtract(LogicalScalar.Zero,EffectiveMotion,out PhaseStep)){
            return Fail(KeplerPropagationErrorCode.ArithmeticOverflow,"Reverse mean motion is not representable.",out Error);
        }
        if(!LogicalMath.TryAdvanceRadians(this.Orbit.MeanAnomalyAtEpoch,PhaseStep,Elapsed,out var MeanAnomaly)){
            return Fail(KeplerPropagationErrorCode.ArithmeticOverflow,"Mean anomaly is not representable.",out Error);
        }
        if(!TrySolveEccentricAnomaly(MeanAnomaly,this.Orbit.Eccentricity,out var EccentricAnomaly,out var Converged)){
            return Fail(KeplerPropagationErrorCode.ArithmeticOverflow,"Kepler arithmetic overflowed.",out Error);
        }
        if(!Converged){return Fail(KeplerPropagationErrorCode.NonConvergent,"Kepler equation did not converge within the fixed iteration budget.",out Error);}
        if(!LogicalMath.TrySinCos(EccentricAnomaly,out var SinE,out var CosE)
            ||!LogicalScalar.TryMultiply(this.Orbit.Eccentricity,this.Orbit.Eccentricity,out var EccentricitySquared)
            ||!LogicalScalar.TrySubtract(LogicalScalar.One,EccentricitySquared,out var OneMinusEccentricitySquared)
            ||!LogicalScalar.TrySquareRoot(OneMinusEccentricitySquared,out var MinorAxisFactor)
            ||!LogicalScalar.TrySubtract(CosE,this.Orbit.Eccentricity,out var RadialR)
            ||!LogicalScalar.TryMultiply(this.Orbit.SemiMajorAxis,RadialR,out RadialR)
            ||!LogicalScalar.TryMultiply(MinorAxisFactor,SinE,out var RadialF)
            ||!LogicalScalar.TryMultiply(this.Orbit.SemiMajorAxis,RadialF,out RadialF)
            ||!TryCreateOrbitalRotation(this.Orbit,out var OrbitalRotation)
            ||!OrbitalRotation.TryRotate(new Logical.Vector3(RadialR,LogicalScalar.Zero,RadialF),out var Position)
            ||!LogicalScalar.TryMultiply(this.Orbit.Eccentricity,CosE,out var EccentricCosine)
            ||!LogicalScalar.TrySubtract(LogicalScalar.One,EccentricCosine,out var VelocityDenominator)
            ||!LogicalScalar.TryDivide(EffectiveMotion,VelocityDenominator,out var EccentricAnomalyRate)
            ||!LogicalScalar.TryMultiply(this.Orbit.SemiMajorAxis,SinE,out var VelocityR)
            ||!LogicalScalar.TrySubtract(LogicalScalar.Zero,VelocityR,out VelocityR)
            ||!LogicalScalar.TryMultiply(VelocityR,EccentricAnomalyRate,out VelocityR)
            ||!LogicalScalar.TryMultiply(this.Orbit.SemiMajorAxis,MinorAxisFactor,out var ScaledMinorAxis)
            ||!LogicalScalar.TryMultiply(ScaledMinorAxis,CosE,out var VelocityF)
            ||!LogicalScalar.TryMultiply(VelocityF,EccentricAnomalyRate,out VelocityF)
            ||!OrbitalRotation.TryRotate(new Logical.Vector3(VelocityR,LogicalScalar.Zero,VelocityF),out var Velocity)){
            return Fail(KeplerPropagationErrorCode.ArithmeticOverflow,"Kepler state is not representable in Q64.64.",out Error);
        }
        State=new KeplerFrameState(new FramePose(Position,OrbitalRotation,Logical.Vector3.One),Velocity,MeanAnomaly,EccentricAnomaly);
        return true;
    }
    public bool TryEnqueue(ReferenceFrameGraph Graph,ReferenceFrameTime Time,out KeplerFrameState State,out KeplerPropagationError Error){
        ArgumentNullException.ThrowIfNull(Graph);
        State=default;
        if(!Graph.Current.Contains(this.Frame)){return Fail(KeplerPropagationErrorCode.MissingFrame,"The target frame is not present in the current snapshot.",out Error);}
        if(!this.TryEvaluate(Time,out State,out Error)){return false;}
        Graph.SetPose(this.Frame,State.Pose);
        return true;
    }
    /// <summary>軌道の位置に加え、固定更新周期で m/s に換算した原点速度を登録する。</summary>
    public bool TryEnqueueMotion(ReferenceFrameGraph Graph,ReferenceFrameTime Time,int TicksPerSecond,
        out KeplerFrameState State,out KeplerPropagationError Error)=>
        this.TryEnqueueMotion(Graph,Time,TicksPerSecond,false,out State,out Error);
    /// <summary>軌道の位置、原点速度（m/s）、重力中心へ向かう原点加速度（m/s²）を登録する。</summary>
    public bool TryEnqueueDynamics(ReferenceFrameGraph Graph,ReferenceFrameTime Time,int TicksPerSecond,
        out KeplerFrameState State,out KeplerPropagationError Error)=>
        this.TryEnqueueMotion(Graph,Time,TicksPerSecond,true,out State,out Error);
    private bool TryEnqueueMotion(ReferenceFrameGraph Graph,ReferenceFrameTime Time,int TicksPerSecond,bool IncludeAcceleration,
        out KeplerFrameState State,out KeplerPropagationError Error){
        ArgumentNullException.ThrowIfNull(Graph);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(TicksPerSecond);
        State=default;
        if(!Graph.Current.Contains(this.Frame)){return Fail(KeplerPropagationErrorCode.MissingFrame,"The target frame is not present in the current snapshot.",out Error);}
        if(!this.TryEvaluate(Time,out var Evaluated,out Error)){return false;}
        try{
            var Rate=LogicalScalar.FromInt64(TicksPerSecond);
            FrameAcceleration Acceleration=default;
            if(IncludeAcceleration){
                var Position=Evaluated.Pose.Position;
                if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Position.R,Position.U,Position.F),
                    out var Radius,out var Direction)){
                    return Fail(KeplerPropagationErrorCode.ArithmeticOverflow,"Orbital acceleration direction is not representable.",out Error);
                }
                var Fraction=Radius/this.Orbit.SemiMajorAxis;
                if(Fraction.IsZero){
                    return Fail(KeplerPropagationErrorCode.ArithmeticOverflow,"Orbital radius ratio rounds to zero.",out Error);
                }
                var MeanRate=this.Orbit.MeanMotionPerTick*Time.TimeScale*Rate;
                // a * n² / (r/a)²。小さい n の二乗を先に丸めない。
                var Magnitude=(this.Orbit.SemiMajorAxis*MeanRate*MeanRate/Fraction)/Fraction;
                Acceleration=new(new Logical.Vector3(Direction.R,Direction.U,Direction.F)*-Magnitude,default);
            }
            Graph.SetPose(this.Frame,Evaluated.Pose,new FrameMotion(Evaluated.Velocity*Rate,default),Acceleration);
        }catch(OverflowException){
            return Fail(KeplerPropagationErrorCode.ArithmeticOverflow,"Orbital motion in SI units is not representable.",out Error);
        }
        State=Evaluated;
        return true;
    }
    private static bool TrySolveEccentricAnomaly(LogicalScalar MeanAnomaly,LogicalScalar Eccentricity,out LogicalScalar EccentricAnomaly,out bool Converged){
        if(Eccentricity<HighEccentricityThreshold){
            EccentricAnomaly=MeanAnomaly;
        }else{
            EccentricAnomaly=LogicalMath.Pi;
        }
        Converged=false;
        for(var Iteration=0;Iteration<MaximumSolverIterations;Iteration++){
            if(!LogicalMath.TrySinCos(EccentricAnomaly,out var Sin,out var Cos)
                ||!LogicalScalar.TryMultiply(Eccentricity,Sin,out var EccentricSin)
                ||!LogicalScalar.TrySubtract(EccentricAnomaly,EccentricSin,out var Function)
                ||!LogicalScalar.TrySubtract(Function,MeanAnomaly,out Function)
                ||!LogicalScalar.TryMultiply(Eccentricity,Cos,out var EccentricCosine)
                ||!LogicalScalar.TrySubtract(LogicalScalar.One,EccentricCosine,out var Derivative)
                ||!LogicalScalar.TryDivide(Function,Derivative,out var Delta)
                ||!LogicalScalar.TrySubtract(EccentricAnomaly,Delta,out EccentricAnomaly)){return false;}
            if(Delta>=-SolverTolerance&&Delta<=SolverTolerance){Converged=true;return true;}
        }
        return true;
    }
    private static bool TryCreateOrbitalRotation(KeplerOrbit Orbit,out LogicalQuaternion Rotation){
        Rotation=default;
        return LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,Orbit.LongitudeOfAscendingNode,out var AscendingNode)
            &&LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitR,Orbit.Inclination,out var Inclination)
            &&LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,Orbit.ArgumentOfPeriapsis,out var Periapsis)
            &&LogicalQuaternion.TryMultiply(AscendingNode,Inclination,out var Plane)
            &&LogicalQuaternion.TryMultiply(Plane,Periapsis,out var Candidate)
            &&Candidate.TryNormalize(out Rotation);
    }
    private static bool Fail(KeplerPropagationErrorCode Code,string Message,out KeplerPropagationError Error){Error=new KeplerPropagationError(Code,Message);return false;}
}
