using System.Runtime.CompilerServices;
using AIGameEngine.Numerics;
using PhysicsComponents=AIGameEngine.Runtime.Components.Physics;
namespace AIGameEngine.Runtime.Physics;
public static partial class Physics<T>where T:unmanaged{
    /// <summary>二剛体の中心間距離を保つ拘束。Stabilization は1ステップで補正する距離誤差の割合。</summary>
    public readonly record struct DistanceConstraint(T RestLength,T Stabilization);
    /// <summary>同じ参照座標系の動的剛体に対する速度拘束。位置は変更せず、第2剛体へ適用した軸方向の力積を返す。</summary>
    public static bool TryApplyDistanceConstraint<TMath>(
        ref PhysicsComponents.Physics<T>.Velocity FirstVelocity,ref PhysicsComponents.Physics<T>.Velocity SecondVelocity,
        ref PhysicsComponents.Physics<T>.LinearImpulseRemainder FirstRemainder,
        ref PhysicsComponents.Physics<T>.LinearImpulseRemainder SecondRemainder,
        in Space<T>.Position FirstCenter,in Space<T>.Position SecondCenter,
        in PhysicsComponents.Physics<T>.RigidBody FirstBody,in PhysicsComponents.Physics<T>.RigidBody SecondBody,
        in DistanceConstraint Constraint,T Seconds,out T ImpulseOnSecond)
        where TMath:struct,IScalarMath<T>{
        ImpulseOnSecond=default;
        var Zero=TMath.Zero;
        var FirstMass=FirstBody.Mass.Value;
        var SecondMass=SecondBody.Mass.Value;
        if(Unsafe.AreSame(ref FirstVelocity,ref SecondVelocity)||Unsafe.AreSame(ref FirstRemainder,ref SecondRemainder)
            ||!TMath.IsFinite(FirstMass)||!TMath.IsFinite(SecondMass)||!TMath.IsFinite(Seconds)
            ||!TMath.IsFinite(Constraint.RestLength)||!TMath.IsFinite(Constraint.Stabilization)
            ||TMath.Compare(FirstMass,Zero)<=0||TMath.Compare(SecondMass,Zero)<=0||TMath.Compare(Seconds,Zero)<=0
            ||TMath.Compare(Constraint.RestLength,Zero)<=0||TMath.Compare(Constraint.Stabilization,Zero)<0
            ||TMath.Compare(Constraint.Stabilization,TMath.One)>0
            ||!Space<T>.TryRelativeTo<TMath>(SecondCenter,FirstCenter,out var Offset)
            ||!Space<T>.TryLengthAndDirection<TMath>(Offset,out var Length,out var Normal)||TMath.Compare(Length,Zero)<=0
            ||!TMath.TrySubtract(Length,Constraint.RestLength,out var Error)
            ||!TMath.TryMultiply(Error,Constraint.Stabilization,out var Correction)
            ||!TMath.TryDivide(Correction,Seconds,out var TargetClosing)
            ||!TryClosingAxis<TMath>(FirstVelocity.R,SecondVelocity.R,FirstRemainder.R,SecondRemainder.R,FirstMass,SecondMass,Normal.R,out var R)
            ||!TryClosingAxis<TMath>(FirstVelocity.U,SecondVelocity.U,FirstRemainder.U,SecondRemainder.U,FirstMass,SecondMass,Normal.U,out var U)
            ||!TryClosingAxis<TMath>(FirstVelocity.F,SecondVelocity.F,FirstRemainder.F,SecondRemainder.F,FirstMass,SecondMass,Normal.F,out var F)
            ||!TMath.TryAdd(R,U,out var RU)||!TMath.TryAdd(RU,F,out var Closing)
            ||!TMath.TrySubtract(Closing,TargetClosing,out var CorrectionSpeed)){
            return false;
        }
        if(TMath.Compare(CorrectionSpeed,Zero)==0){return true;}
        if(!TryReducedMass<TMath>(FirstMass,SecondMass,out var ReducedMass)
            ||!TMath.TryMultiply(ReducedMass,CorrectionSpeed,out var Impulse)
            ||!TMath.TryMultiply(Impulse,Normal.R,out var IR)||!TMath.TryMultiply(Impulse,Normal.U,out var IU)
            ||!TMath.TryMultiply(Impulse,Normal.F,out var IF)
            ||(TMath.Compare(IR,Zero)==0&&TMath.Compare(IU,Zero)==0&&TMath.Compare(IF,Zero)==0)
            ||!TMath.TrySubtract(Zero,IR,out var AR)||!TMath.TrySubtract(Zero,IU,out var AU)||!TMath.TrySubtract(Zero,IF,out var AF)){
            return false;
        }
        var NextFirst=FirstVelocity;
        var NextSecond=SecondVelocity;
        var RestFirst=FirstRemainder;
        var RestSecond=SecondRemainder;
        if(!PhysicsComponents.Physics<T>.TryApplyLinearImpulse<TMath>(ref NextFirst,ref RestFirst,FirstBody,new(AR,AU,AF))
            ||!PhysicsComponents.Physics<T>.TryApplyLinearImpulse<TMath>(ref NextSecond,ref RestSecond,SecondBody,new(IR,IU,IF))){
            return false;
        }
        FirstVelocity=NextFirst;
        SecondVelocity=NextSecond;
        FirstRemainder=RestFirst;
        SecondRemainder=RestSecond;
        ImpulseOnSecond=Impulse;
        return true;
    }
    public readonly record struct DistanceAnchor(Space<T>.Position Center,Space<T>.Rotation Rotation,
        Space<T>.Vector3 LocalOffset,PhysicsComponents.Physics<T>.RigidBody Body,PhysicsComponents.Physics<T>.PrincipalInertia Inertia){
        /// <summary>参照座標系に固定する。固定側には質量と慣性の設定が不要。</summary>
        public bool IsFixed{get;init;}
    }
    public readonly record struct DistanceAnchorMotion(PhysicsComponents.Physics<T>.Velocity Linear,
        PhysicsComponents.Physics<T>.AngularVelocity Angular,PhysicsComponents.Physics<T>.LinearImpulseRemainder LinearRemainder,
        PhysicsComponents.Physics<T>.AngularImpulseRemainder AngularRemainder);
    /// <summary>固定ステップの開始時点における剛体の姿勢と物理特性。</summary>
    public readonly record struct DistanceConstraintBody(Space<T>.Position Center,Space<T>.Rotation Rotation,
        PhysicsComponents.Physics<T>.RigidBody Body,PhysicsComponents.Physics<T>.PrincipalInertia Inertia,bool IsFixed=false){
        internal DistanceAnchor AtOffset(Space<T>.Vector3 Offset)=>new(Center,Rotation,Offset,Body,Inertia){IsFixed=this.IsFixed};
    }
    /// <summary>拘束の両端は剛体の添字で参照し、接続点を各剛体の主慣性軸で指定する。</summary>
    public readonly record struct DistanceConstraintLink(ulong StableId,int FirstIndex,int SecondIndex,
        Space<T>.Vector3 FirstOffset,Space<T>.Vector3 SecondOffset,DistanceConstraint Constraint);
    /// <summary>
    /// 拘束を安定 ID の昇順で反復し、隣接する拘束間で速度を共有する。
    /// 作業領域は運動状態と重ねず、全反復が成功したときだけ運動状態へ書き戻す。
    /// </summary>
    public static bool TrySolveDistanceConstraints<TMath>(ReadOnlySpan<DistanceConstraintBody>Bodies,
        Span<DistanceAnchorMotion>Motion,ReadOnlySpan<DistanceConstraintLink>Links,
        Span<DistanceAnchorMotion>WorkingMotion,T Seconds,int Iterations)
        where TMath:struct,IScalarMath<T>{
        if(Bodies.Length!=Motion.Length||WorkingMotion.Length<Motion.Length||WorkingMotion.Overlaps(Motion)
            ||Iterations<=0||!TMath.IsFinite(Seconds)||TMath.Compare(Seconds,TMath.Zero)<=0){
            return false;
        }
        for(var Index=0;Index<Links.Length;Index++){
            ref readonly var Link=ref Links[Index];
            if((Index!=0&&Link.StableId<=Links[Index-1].StableId)
                ||(uint)Link.FirstIndex>=(uint)Bodies.Length||(uint)Link.SecondIndex>=(uint)Bodies.Length
                ||Link.FirstIndex==Link.SecondIndex){
                return false;
            }
        }
        if(Links.IsEmpty){return true;}
        var Working=WorkingMotion[..Motion.Length];
        Motion.CopyTo(Working);
        for(var Iteration=0;Iteration<Iterations;Iteration++){
            foreach(ref readonly var Link in Links){
                var First=Bodies[Link.FirstIndex].AtOffset(Link.FirstOffset);
                var Second=Bodies[Link.SecondIndex].AtOffset(Link.SecondOffset);
                if(!TryApplyAnchoredDistanceConstraint<TMath>(ref Working[Link.FirstIndex],ref Working[Link.SecondIndex],
                    First,Second,Link.Constraint,Seconds,out _)){
                    return false;
                }
            }
        }
        Working.CopyTo(Motion);
        return true;
    }
    /// <summary>主慣性軸のローカルアンカーを結ぶ距離拘束。第2アンカーへ作用する軸方向の力積を返し、固定側の状態は保持する。</summary>
    public static bool TryApplyAnchoredDistanceConstraint<TMath>(ref DistanceAnchorMotion FirstMotion,ref DistanceAnchorMotion SecondMotion,
        in DistanceAnchor First,in DistanceAnchor Second,in DistanceConstraint Constraint,T Seconds,out T ImpulseOnSecond)
        where TMath:struct,IScalarMath<T>{
        ImpulseOnSecond=default;
        var Zero=TMath.Zero;
        var One=TMath.One;
        // 固定側の相対速度はゼロ。残差の除算には分母1を渡し、有効質量からは固定側を外す。
        T FirstMass;
        if(First.IsFixed){
            FirstMass=One;
        }else{
            FirstMass=First.Body.Mass.Value;
        }
        T SecondMass;
        if(Second.IsFixed){
            SecondMass=One;
        }else{
            SecondMass=Second.Body.Mass.Value;
        }
        PhysicsComponents.Physics<T>.Velocity LinearA;
        if(First.IsFixed){
            LinearA=default;
        }else{
            LinearA=FirstMotion.Linear;
        }
        PhysicsComponents.Physics<T>.Velocity LinearB;
        if(Second.IsFixed){
            LinearB=default;
        }else{
            LinearB=SecondMotion.Linear;
        }
        PhysicsComponents.Physics<T>.LinearImpulseRemainder LinearRemainderA;
        if(First.IsFixed){
            LinearRemainderA=default;
        }else{
            LinearRemainderA=FirstMotion.LinearRemainder;
        }
        PhysicsComponents.Physics<T>.LinearImpulseRemainder LinearRemainderB;
        if(Second.IsFixed){
            LinearRemainderB=default;
        }else{
            LinearRemainderB=SecondMotion.LinearRemainder;
        }
        if(Unsafe.AreSame(ref FirstMotion,ref SecondMotion)||(First.IsFixed&&Second.IsFixed)
            ||!TMath.IsFinite(FirstMass)||!TMath.IsFinite(SecondMass)
            ||TMath.Compare(FirstMass,Zero)<=0||TMath.Compare(SecondMass,Zero)<=0
            ||!TMath.IsFinite(Seconds)||TMath.Compare(Seconds,Zero)<=0
            ||!TMath.IsFinite(Constraint.RestLength)||TMath.Compare(Constraint.RestLength,Zero)<=0
            ||!TMath.IsFinite(Constraint.Stabilization)||TMath.Compare(Constraint.Stabilization,Zero)<0
            ||TMath.Compare(Constraint.Stabilization,One)>0
            ||!TryReferenceOffset<TMath>(First,out var ArmA)||!TryReferenceOffset<TMath>(Second,out var ArmB)
            ||!Space<T>.TryRelativeTo<TMath>(Second.Center,First.Center,out var Delta)
            ||!TryAnchorOffsetAxis<TMath>(Delta.R,ArmA.R,ArmB.R,out var DR)
            ||!TryAnchorOffsetAxis<TMath>(Delta.U,ArmA.U,ArmB.U,out var DU)
            ||!TryAnchorOffsetAxis<TMath>(Delta.F,ArmA.F,ArmB.F,out var DF)
            ||!Space<T>.TryLengthAndDirection<TMath>(new(DR,DU,DF),out var Length,out var Normal)||TMath.Compare(Length,Zero)<=0
            ||!TMath.TrySubtract(Length,Constraint.RestLength,out var Error)
            ||!TMath.TryMultiply(Error,Constraint.Stabilization,out var Correction)
            ||!TMath.TryDivide(Correction,Seconds,out var TargetClosing)
            ||!TryClosingAxis<TMath>(LinearA.R,LinearB.R,LinearRemainderA.R,LinearRemainderB.R,FirstMass,SecondMass,Normal.R,out var R)
            ||!TryClosingAxis<TMath>(LinearA.U,LinearB.U,LinearRemainderA.U,LinearRemainderB.U,FirstMass,SecondMass,Normal.U,out var U)
            ||!TryClosingAxis<TMath>(LinearA.F,LinearB.F,LinearRemainderA.F,LinearRemainderB.F,FirstMass,SecondMass,Normal.F,out var F)
            ||!TMath.TryAdd(R,U,out var RU)||!TMath.TryAdd(RU,F,out var LinearClosing)){
            return false;
        }
        var Axis=new PhysicsComponents.Physics<T>.LinearImpulse(Normal.R,Normal.U,Normal.F);
        if(!TryAnchorAngularTerms<TMath>(FirstMotion,First,ArmA,Axis,out var AngularA,out var ComplianceA)
            ||!TryAnchorAngularTerms<TMath>(SecondMotion,Second,ArmB,Axis,out var AngularB,out var ComplianceB)
            ||!TMath.TrySubtract(AngularA,AngularB,out var AngularClosing)
            ||!TMath.TryAdd(LinearClosing,AngularClosing,out var Closing)
            ||!TMath.TrySubtract(Closing,TargetClosing,out var Change)){return false;}
        if(TMath.Compare(Change,Zero)==0){return true;}
        // J M^-1 J^T のうち並進項は換算質量の逆数。質量の逆数を直接作らずに解く。
        T Reduced;
        if(First.IsFixed){
            Reduced=SecondMass;
        }else{
            Reduced=FirstMass;
        }
        if((!First.IsFixed&&!Second.IsFixed&&!TryReducedMass<TMath>(FirstMass,SecondMass,out Reduced))
            ||!TMath.TryAdd(ComplianceA,ComplianceB,out var Rotational)
            ||!TMath.TryMultiply(Reduced,Rotational,out var Scaled)
            ||!TMath.TryAdd(One,Scaled,out var Denominator)
            ||!TMath.TryDivide(Reduced,Denominator,out var Effective)
            ||!TMath.TryMultiply(Effective,Change,out var Impulse)
            ||!TMath.TryMultiply(Impulse,Normal.R,out var IR)||!TMath.TryMultiply(Impulse,Normal.U,out var IU)
            ||!TMath.TryMultiply(Impulse,Normal.F,out var IF)
            ||(TMath.Compare(IR,Zero)==0&&TMath.Compare(IU,Zero)==0&&TMath.Compare(IF,Zero)==0)
            ||!TMath.TrySubtract(Zero,IR,out var AR)||!TMath.TrySubtract(Zero,IU,out var AU)||!TMath.TrySubtract(Zero,IF,out var AF)
            ||!TryApplyAnchorImpulse<TMath>(FirstMotion,First,ArmA,new(AR,AU,AF),out var NextFirst)
            ||!TryApplyAnchorImpulse<TMath>(SecondMotion,Second,ArmB,new(IR,IU,IF),out var NextSecond)){
            return false;
        }
        FirstMotion=NextFirst;
        SecondMotion=NextSecond;
        ImpulseOnSecond=Impulse;
        return true;
    }
    private static bool TryReferenceOffset<TMath>(in DistanceAnchor Anchor,out Space<T>.Vector3 Offset)
        where TMath:struct,IScalarMath<T>{
        var One=TMath.One;
        Offset=default;
        return Space<T>.TryCreateAffineTransform<TMath>(new(default,Anchor.Rotation,new(One,One,One)),out var Pose)
            &&Pose.TryTransformVector<TMath>(Anchor.LocalOffset,out Offset);
    }
    private static bool TryAnchorOffsetAxis<TMath>(T Delta,T ArmA,T ArmB,out T Offset)where TMath:struct,IScalarMath<T>{
        Offset=default;
        return TMath.TrySubtract(ArmB,ArmA,out var Difference)&&TMath.TryAdd(Delta,Difference,out Offset);
    }
    private static bool TryAnchorAngularTerms<TMath>(in DistanceAnchorMotion Motion,in DistanceAnchor Anchor,in Space<T>.Vector3 Arm,
        in PhysicsComponents.Physics<T>.LinearImpulse Axis,out T Closing,out T Compliance)
        where TMath:struct,IScalarMath<T>{
        Closing=Compliance=default;
        if(Anchor.IsFixed){return true;}
        var Deferred=Motion.AngularRemainder;
        var DeferredSpeed=default(PhysicsComponents.Physics<T>.AngularVelocity);
        var AxisSpeed=default(PhysicsComponents.Physics<T>.AngularVelocity);
        var AxisRemainder=default(PhysicsComponents.Physics<T>.AngularImpulseRemainder);
        // n・(ω×r) = ω・(r×n)。同じヤコビアンを角速度と有効質量に使う。
        return PhysicsComponents.Physics<T>.TryGetAngularImpulse<TMath>(Arm,Axis,out var Jacobian)
            &&PhysicsComponents.Physics<T>.TryApplyAngularImpulse<TMath>(ref DeferredSpeed,ref Deferred,Anchor.Inertia,Anchor.Rotation,default)
            &&PhysicsComponents.Physics<T>.TryApplyAngularImpulse<TMath>(ref AxisSpeed,ref AxisRemainder,Anchor.Inertia,Anchor.Rotation,Jacobian)
            &&TryAngularDot<TMath>(Motion.Angular,Jacobian,out var StoredClosing)
            &&TryAngularDot<TMath>(DeferredSpeed,Jacobian,out var DeferredClosing)
            &&TMath.TryAdd(StoredClosing,DeferredClosing,out Closing)
            &&TryAngularDot<TMath>(AxisSpeed,Jacobian,out Compliance)
            &&TMath.Compare(Compliance,TMath.Zero)>=0;
    }
    private static bool TryAngularDot<TMath>(in PhysicsComponents.Physics<T>.AngularVelocity Speed,
        in PhysicsComponents.Physics<T>.AngularImpulse Jacobian,out T Dot)where TMath:struct,IScalarMath<T>{
        Dot=default;
        return TMath.TryMultiply(Speed.R,Jacobian.R,out var R)&&TMath.TryMultiply(Speed.U,Jacobian.U,out var U)
            &&TMath.TryMultiply(Speed.F,Jacobian.F,out var F)&&TMath.TryAdd(R,U,out var RU)&&TMath.TryAdd(RU,F,out Dot);
    }
    private static bool TryApplyAnchorImpulse<TMath>(in DistanceAnchorMotion Motion,in DistanceAnchor Anchor,in Space<T>.Vector3 Arm,
        in PhysicsComponents.Physics<T>.LinearImpulse Impulse,out DistanceAnchorMotion Result)where TMath:struct,IScalarMath<T>{
        Result=Motion;
        if(Anchor.IsFixed){return true;}
        var Linear=Motion.Linear;
        var Angular=Motion.Angular;
        var LinearRemainder=Motion.LinearRemainder;
        var AngularRemainder=Motion.AngularRemainder;
        if(!PhysicsComponents.Physics<T>.TryApplyLinearImpulse<TMath>(ref Linear,ref LinearRemainder,Anchor.Body,Impulse)
            ||!PhysicsComponents.Physics<T>.TryGetAngularImpulse<TMath>(Arm,Impulse,out var Twist)
            ||!PhysicsComponents.Physics<T>.TryApplyAngularImpulse<TMath>(ref Angular,ref AngularRemainder,Anchor.Inertia,Anchor.Rotation,Twist)){
            return false;
        }
        Result=new(Linear,Angular,LinearRemainder,AngularRemainder);
        return true;
    }
}
