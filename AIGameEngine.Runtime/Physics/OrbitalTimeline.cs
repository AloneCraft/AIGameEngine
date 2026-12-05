using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
using AIGameEngine.Numerics.World;
using Orbit=AIGameEngine.Runtime.Physics.Physics<AIGameEngine.Numerics.LogicalScalar>;
namespace AIGameEngine.Runtime.Physics;
public readonly record struct OrbitalFrameSample(Logical.Vector3 Position,Logical.Vector3 Velocity,Logical.Vector3 Acceleration);
public readonly record struct OrbitalFrameBinding(ReferenceFrameId Frame,int BodyIndex);
public readonly record struct OrbitalPhysicalImpulse(int BodyIndex,LogicalScalar MassKg,Logical.Vector3 Impulse);
internal readonly record struct OrbitalConservationSample(OrbitalStepStatus Status,ReferenceFrameId InertialRoot,
    ulong PublishedTick,ulong IntegratedTick,int BodyCount,LogicalScalar MetresPerUnit,Orbit.OrbitalConservation Values);
/// <summary>局所物理の整数ティックから軌道を読み取る。軌道の積分は指定した間隔で行う。</summary>
public sealed partial class OrbitalTimeline{
    private sealed class Endpoint(int Count){
        internal readonly Orbit.OrbitalBody[]Bodies=new Orbit.OrbitalBody[Count];
        internal readonly OrbitalFrameSample[]Samples=new OrbitalFrameSample[Count];
    }
    private readonly record struct Segment(Logical.Vector3 C1,Logical.Vector3 C2,Logical.Vector3 C3,
        Logical.Vector3 C4,Logical.Vector3 C5){
        internal static Segment Build(in OrbitalFrameSample Start,in OrbitalFrameSample End,LogicalScalar Seconds){
            var C1=Start.Velocity*Seconds;
            var C2=Start.Acceleration*Seconds*Seconds/2;
            var D=End.Position-Start.Position-C1-C2;
            var V=End.Velocity*Seconds-C1-C2*2;
            var A=End.Acceleration*Seconds*Seconds/2-C2;
            return new(C1,C2,D*10-V*4+A,V*7-D*15-A*2,D*6-V*3+A);
        }
        internal OrbitalFrameSample Evaluate(Logical.Vector3 Origin,LogicalScalar U,LogicalScalar Seconds){
            var Position=Origin+((((this.C5*U+this.C4)*U+this.C3)*U+this.C2)*U+this.C1)*U;
            var Velocity=((((this.C5*5*U+this.C4*4)*U+this.C3*3)*U+this.C2*2)*U+this.C1)/Seconds;
            var Acceleration=(((this.C5*20*U+this.C4*12)*U+this.C3*6)*U+this.C2*2)/Seconds/Seconds;
            return new(Position,Velocity,Acceleration);
        }
    }
    private readonly int StepTicks;
    private readonly LogicalScalar Seconds;
    private readonly LogicalScalar MetresPerUnit;
    private readonly Orbit.OrbitalBody[]Scratch;
    private Endpoint Start;
    private Endpoint End;
    private Endpoint Candidate;
    private Endpoint Restart;
    private Segment[]Segments;
    private Segment[]CandidateSegments;
    private Logical.Vector3[]Deferred;
    private Logical.Vector3[]CandidateDeferred;
    private readonly Logical.Vector3[]Kicks;
    private ulong LastImpulseTick;
    public ulong StartTick{get;private set;}
    public ulong EndTick{get;private set;}
    internal int LocalTicksPerSecond{get;}
    internal int BodyCount=>this.Start.Bodies.Length;
    internal OrbitalConservationSample ReadConservation(ReferenceFrameSnapshot Published){
        // 補間途中の値や、まだ公開していない予測端点を積分済みの保存量として表示しない。
        bool AtEnd=Published.Tick==this.EndTick;
        ulong Tick;
        if(AtEnd){
            Tick=this.EndTick;
        }else{
            Tick=this.StartTick;
        }
        Orbit.OrbitalConservation Values=default;
        OrbitalStepStatus Status;
        if(Published.Tick>=this.StartTick&&Published.Tick<=this.EndTick){
            Endpoint 選んだ値;
            if(AtEnd){
                選んだ値=this.End;
            }else{
                選んだ値=this.Start;
            }
            Status=Orbit.GetOrbitalConservation<ProfileScalarMath>(選んだ値.Bodies,default,out Values);
        }else{
            Status=OrbitalStepStatus.OutsideRetainedInterval;
        }
        return new(Status,Published.Root,Published.Tick,Tick,this.BodyCount,this.MetresPerUnit,Values);
    }
    private OrbitalTimeline(int Count,ulong Tick,int LocalTicksPerSecond,int StepTicks,LogicalScalar Seconds,LogicalScalar MetresPerUnit){
        this.StepTicks=StepTicks;
        this.Seconds=Seconds;
        this.MetresPerUnit=MetresPerUnit;
        this.StartTick=this.EndTick=Tick;
        this.LocalTicksPerSecond=LocalTicksPerSecond;
        this.LastImpulseTick=Tick;
        this.Start=new(Count);
        this.End=new(Count);
        this.Candidate=new(Count);
        this.Restart=new(Count);
        this.Scratch=new Orbit.OrbitalBody[Count];
        this.Segments=new Segment[Count];
        this.CandidateSegments=new Segment[Count];
        this.Deferred=new Logical.Vector3[Count];
        this.CandidateDeferred=new Logical.Vector3[Count];
        this.Kicks=new Logical.Vector3[Count];
    }
    public static OrbitalStepStatus Create(ReadOnlySpan<Orbit.OrbitalBody>Bodies,ulong StartTick,int LocalTicksPerSecond,
        int OrbitStepTicks,LogicalScalar MetresPerUnit,out OrbitalTimeline?Timeline){
        Timeline=null;
        if(Bodies.IsEmpty||LocalTicksPerSecond<=0||OrbitStepTicks<=0||MetresPerUnit<=0){return OrbitalStepStatus.InvalidInput;}
        try{
            var Seconds=LogicalScalar.FromRatio(OrbitStepTicks,LocalTicksPerSecond);
            var Result=new OrbitalTimeline(Bodies.Length,StartTick,LocalTicksPerSecond,OrbitStepTicks,Seconds,MetresPerUnit);
            Bodies.CopyTo(Result.Start.Bodies);
            var Status=Result.InitializeWindow(KeepPosition:false);
            if(Status!=OrbitalStepStatus.Success){return Status;}
            Timeline=Result;
            return OrbitalStepStatus.Success;
        }catch(OverflowException){return OrbitalStepStatus.OutOfRange;}
    }
    private OrbitalStepStatus InitializeWindow(bool KeepPosition){
        var Status=this.ReadEndpoint(this.Start,KeepPosition);
        if(Status!=OrbitalStepStatus.Success){return Status;}
        Status=this.BuildNext(this.Start,this.StartTick,out var Tick);
        if(Status!=OrbitalStepStatus.Success){return Status;}
        (this.End,this.Candidate)=(this.Candidate,this.End);
        (this.Segments,this.CandidateSegments)=(this.CandidateSegments,this.Segments);
        this.EndTick=Tick;
        return OrbitalStepStatus.Success;
    }
    public OrbitalStepStatus Sample(ulong Tick,int BodyIndex,out OrbitalFrameSample Sample){
        Sample=default;
        if((uint)BodyIndex>=(uint)this.Start.Samples.Length){return OrbitalStepStatus.InvalidInput;}
        var Status=this.AdvanceWindow(Tick);
        if(Status==OrbitalStepStatus.Success){
            return this.ReadSample(Tick,BodyIndex,out Sample);
        }else{
            return Status;
        }
    }
    /// <summary>保存範囲内で時刻順に、軌道の親慣性系の kg·m/s を適用する。同じ天体の力積は呼び出し側で合計する。</summary>
    public OrbitalStepStatus ApplyPhysicalImpulses(ulong Tick,ReadOnlySpan<OrbitalPhysicalImpulse>Impulses){
        if(Tick<this.StartTick||Tick>this.EndTick||Tick<this.LastImpulseTick){return OrbitalStepStatus.OutsideRetainedInterval;}
        int Previous=-1;
        foreach(ref readonly var Impulse in Impulses){
            if(Impulse.BodyIndex<=Previous||(uint)Impulse.BodyIndex>=(uint)this.Deferred.Length
                ||!ProfileScalarMath.IsFinite(Impulse.MassKg)||Impulse.MassKg<=0){return OrbitalStepStatus.InvalidInput;}
            Previous=Impulse.BodyIndex;
        }
        if(Impulses.IsEmpty){return OrbitalStepStatus.Success;}
        try{
            this.Deferred.CopyTo(this.CandidateDeferred,0);
            Array.Clear(this.Kicks);
            bool Changed=false;
            foreach(ref readonly var Impulse in Impulses){
                var Index=Impulse.BodyIndex;
                var Mu=this.Start.Bodies[Index].GravityParameter;
                var Total=this.Deferred[Index]+Impulse.Impulse;
                if(!TryScaleImpulse(Total.R,Mu,Impulse.MassKg,this.MetresPerUnit,out var R,out var RestR)
                    ||!TryScaleImpulse(Total.U,Mu,Impulse.MassKg,this.MetresPerUnit,out var U,out var RestU)
                    ||!TryScaleImpulse(Total.F,Mu,Impulse.MassKg,this.MetresPerUnit,out var F,out var RestF)){
                    return OrbitalStepStatus.OutOfRange;
                }
                var Kick=new Logical.Vector3(R,U,F);
                this.Kicks[Index]=Kick;
                this.CandidateDeferred[Index]=new(RestR,RestU,RestF);
                Changed|=Kick!=Logical.Vector3.Zero;
            }
            if(Changed){
                var Status=this.RestartFromSample(Tick);
                if(Status!=OrbitalStepStatus.Success){return Status;}
            }
            (this.Deferred,this.CandidateDeferred)=(this.CandidateDeferred,this.Deferred);
            this.LastImpulseTick=Tick;
            return OrbitalStepStatus.Success;
        }catch(OverflowException){return OrbitalStepStatus.OutOfRange;}
    }
    public Logical.Vector3 GetDeferredPhysicalImpulse(int BodyIndex)=>this.Deferred[BodyIndex];
    private OrbitalStepStatus RestartFromSample(ulong Tick){
        Endpoint Origin;
        if(Tick==this.EndTick){
            Origin=this.End;
        }else{
            Origin=this.Start;
        }
        for(int Index=0;Index<this.Restart.Bodies.Length;Index++){
            var Status=this.ReadSample(Tick,Index,out var Sample);
            if(Status!=OrbitalStepStatus.Success){return Status;}
            var Body=Origin.Bodies[Index];
            var Kick=this.Kicks[Index];
            if(Tick!=this.StartTick&&Tick!=this.EndTick){
                // 絶対座標や運動量を単位変換し直さず、既知の端点に補間差分を加える。
                var Position=(Sample.Position-Origin.Samples[Index].Position)/this.MetresPerUnit;
                Body=Body with{Position=new(Body.Position.R+Position.R,Body.Position.U+Position.U,Body.Position.F+Position.F)};
                Kick+=(Sample.Velocity-Origin.Samples[Index].Velocity)/this.MetresPerUnit*Body.GravityParameter;
            }
            if(!Orbit.TryApplyOrbitalMomentum<ProfileScalarMath>(Body,new(Kick.R,Kick.U,Kick.F),out this.Restart.Bodies[Index])){
                return OrbitalStepStatus.OutOfRange;
            }
            this.Restart.Samples[Index]=Sample;
        }
        var EndpointStatus=this.ReadEndpoint(this.Restart,KeepPosition:true);
        if(EndpointStatus!=OrbitalStepStatus.Success){return EndpointStatus;}
        EndpointStatus=this.BuildNext(this.Restart,Tick,out var NextTick);
        if(EndpointStatus!=OrbitalStepStatus.Success){return EndpointStatus;}
        (this.Start,this.Restart)=(this.Restart,this.Start);
        (this.End,this.Candidate)=(this.Candidate,this.End);
        (this.Segments,this.CandidateSegments)=(this.CandidateSegments,this.Segments);
        this.StartTick=Tick;
        this.EndTick=NextTick;
        return OrbitalStepStatus.Success;
    }
    private static bool TryScaleImpulse(LogicalScalar Total,LogicalScalar Mu,LogicalScalar Mass,LogicalScalar MetresPerUnit,
        out LogicalScalar Kick,out LogicalScalar Remaining){
        Kick=default;
        Remaining=default;
        if(!ProfileScalarMath.IsFinite(Total)){return false;}
        if(Total.IsZero){return true;}
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
        Kick=(Total/Mass)/MetresPerUnit*Mu;
        Remaining=Total-(Kick/Mu)*MetresPerUnit*Mass;
        return ProfileScalarMath.IsFinite(Kick)&&ProfileScalarMath.IsFinite(Remaining);
#else
        var F=LogicalScalar.FractionalBits;
        var MuRaw=ProfileScalarMath.ReadFixedInteger(Mu);
        var Denominator=ProfileScalarMath.ReadFixedInteger(Mass)*ProfileScalarMath.ReadFixedInteger(MetresPerUnit);
        var Scaled=WideFixedInteger.Divide(ProfileScalarMath.ReadFixedInteger(Total)*MuRaw,Denominator,F);
        if(Scaled.IsZero){Remaining=Total;return true;}
        if(!ProfileScalarMath.TryCreateFixedInteger(Scaled,out Kick)
            ||!ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.Divide(Scaled*Denominator,MuRaw<<F,0),out var Used)
            ||!LogicalScalar.TrySubtract(Total,Used,out Remaining)){return false;}
        return true;
#endif
    }
    /// <summary>全枠を同じティックで評価してから登録する。参照枠のコミットは既存のグラフに任せる。</summary>
    public OrbitalStepStatus Enqueue(ReferenceFrameGraph Graph,ReferenceFrameId InertialParent,ulong Tick,
        ReadOnlySpan<OrbitalFrameBinding>Bindings,Span<OrbitalFrameSample>Samples){
        ArgumentNullException.ThrowIfNull(Graph);
        if(Graph.Current.Tick>=Tick||Samples.Length<Bindings.Length){return OrbitalStepStatus.InvalidInput;}
        for(int Index=0;Index<Bindings.Length;Index++){
            ref readonly var Binding=ref Bindings[Index];
            if((uint)Binding.BodyIndex>=(uint)this.Start.Samples.Length
                ||!Graph.Current.TryGetParent(Binding.Frame,out var Parent)||Parent!=InertialParent){return OrbitalStepStatus.InvalidInput;}
            for(int Previous=0;Previous<Index;Previous++){
                if(Bindings[Previous].Frame==Binding.Frame){return OrbitalStepStatus.InvalidInput;}
            }
        }
        var Status=this.AdvanceWindow(Tick);
        if(Status!=OrbitalStepStatus.Success){return Status;}
        for(int Index=0;Index<Bindings.Length;Index++){
            Status=this.ReadSample(Tick,Bindings[Index].BodyIndex,out Samples[Index]);
            if(Status!=OrbitalStepStatus.Success){return Status;}
        }
        for(int Index=0;Index<Bindings.Length;Index++){
            var Frame=Bindings[Index].Frame;
            var Sample=Samples[Index];
            Graph.Current.TryGetLocalKinematics(Frame,out var Motion,out var Acceleration);
            Graph.SetPose(Frame,Graph.Current.GetPose(Frame)with{Position=Sample.Position},
                Motion with{Linear=Sample.Velocity},Acceleration with{Linear=Sample.Acceleration});
        }
        return OrbitalStepStatus.Success;
    }
    internal OrbitalStepStatus AdvanceWindow(ulong Tick){
        if(Tick<this.StartTick){return OrbitalStepStatus.OutsideRetainedInterval;}
        try{
            while(Tick>this.EndTick){
                var Status=this.BuildNext(this.End,this.EndTick,out var NextTick);
                if(Status!=OrbitalStepStatus.Success){return Status;}
                (this.Start,this.End,this.Candidate)=(this.End,this.Candidate,this.Start);
                (this.Segments,this.CandidateSegments)=(this.CandidateSegments,this.Segments);
                this.StartTick=this.EndTick;
                this.EndTick=NextTick;
            }
            return OrbitalStepStatus.Success;
        }catch(OverflowException){return OrbitalStepStatus.OutOfRange;}
    }
    private OrbitalStepStatus BuildNext(Endpoint From,ulong Tick,out ulong NextTick){
        NextTick=checked(Tick+(ulong)this.StepTicks);
        From.Bodies.CopyTo(this.Candidate.Bodies,0);
        var Status=Orbit.StepOrbitalGravity<ProfileScalarMath>(this.Candidate.Bodies,this.Seconds,this.Scratch);
        if(Status!=OrbitalStepStatus.Success){return Status;}
        Status=this.ReadEndpoint(this.Candidate);
        if(Status!=OrbitalStepStatus.Success){return Status;}
        for(int Index=0;Index<this.CandidateSegments.Length;Index++){
            this.CandidateSegments[Index]=Segment.Build(From.Samples[Index],this.Candidate.Samples[Index],this.Seconds);
        }
        return OrbitalStepStatus.Success;
    }
    private OrbitalStepStatus ReadEndpoint(Endpoint Point,bool KeepPosition=false){
        for(int Index=0;Index<Point.Bodies.Length;Index++){
            var Body=Point.Bodies[Index];
            var Status=Orbit.GetOrbitalAcceleration<ProfileScalarMath>(Point.Bodies,Index,out var Acceleration);
            if(Status!=OrbitalStepStatus.Success){return Status;}
            if(!Orbit.TryGetOrbitalVelocity<ProfileScalarMath>(Body,out var Velocity)){return OrbitalStepStatus.OutOfRange;}
            Logical128.Vector3 Position;
            if(KeepPosition){
                Position=Point.Samples[Index].Position;
            }else{
                Position=new Logical.Vector3(Body.Position.R,Body.Position.U,Body.Position.F)*this.MetresPerUnit;
            }
            Point.Samples[Index]=new(Position,
                new Logical.Vector3(Velocity.R,Velocity.U,Velocity.F)*this.MetresPerUnit,
                new Logical.Vector3(Acceleration.R,Acceleration.U,Acceleration.F)*this.MetresPerUnit);
        }
        return OrbitalStepStatus.Success;
    }
    private OrbitalStepStatus ReadSample(ulong Tick,int Index,out OrbitalFrameSample Sample){
        Sample=default;
        if(Tick==this.StartTick){Sample=this.Start.Samples[Index];return OrbitalStepStatus.Success;}
        if(Tick==this.EndTick){Sample=this.End.Samples[Index];return OrbitalStepStatus.Success;}
        try{
            var U=LogicalScalar.FromRatio((long)(Tick-this.StartTick),this.StepTicks);
            Sample=this.Segments[Index].Evaluate(this.Start.Samples[Index].Position,U,this.Seconds);
            return OrbitalStepStatus.Success;
        }catch(OverflowException){return OrbitalStepStatus.OutOfRange;}
    }
}
