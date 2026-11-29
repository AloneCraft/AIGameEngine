using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Runtime.Physics;

/// <summary>同じ参照座標系を使う2剛体の接続。オフセットは剛体のローカル物理寸法。</summary>
public readonly record struct PhysicsDistanceJoint(ulong StableId,Entity First,Entity Second,
    Logical.Vector3 FirstOffset,Logical.Vector3 SecondOffset,LogicalScalar RestLength,LogicalScalar Stabilization);

public sealed partial class DeterministicPhysicsWorld {
    private PhysicsDistanceJoint[] DistanceJoints=[];
    private int DistanceJointIterations=8;
    private readonly Dictionary<Entity,int> DistanceJointIndices=[];
    private Body[] DistanceJointBodies=[];
    private Physics<LogicalScalar>.DistanceConstraintBody[] DistanceJointPoses=[];
    private Physics<LogicalScalar>.DistanceAnchorMotion[] DistanceJointMotion=[],DistanceJointWorking=[];
    private Physics<LogicalScalar>.DistanceConstraintLink[] DistanceJointLinks=[];

    /// <summary>直近のサブステップで拘束群を解けたか。拘束が未実行または未登録の場合は null。</summary>
    public bool? LastDistanceJointSolve { get; private set; }

    /// <summary>次の固定ステップから使う距離ジョイントを設定する。空の入力で登録を解除する。</summary>
    public void ConfigureDistanceJoints(ReadOnlySpan<PhysicsDistanceJoint> Joints,int Iterations=8){
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Iterations);
        if(Iterations==this.DistanceJointIterations&&Joints.SequenceEqual(this.DistanceJoints)){return;}
        var Sorted=Joints.ToArray();
        Array.Sort(Sorted,static(A,B)=>A.StableId.CompareTo(B.StableId));
        for(int Index=0;Index<Sorted.Length;Index++){
            ref readonly var Joint=ref Sorted[Index];
            if((Index!=0&&Joint.StableId==Sorted[Index-1].StableId)||Joint.First==Joint.Second
                ||!ProfileScalarMath.IsFinite(Joint.RestLength)||!ProfileScalarMath.IsFinite(Joint.Stabilization)
                ||Joint.RestLength<=0||Joint.Stabilization<0||Joint.Stabilization>1){
                throw new ArgumentException("Invalid distance joint or duplicate stable ID.",nameof(Joints));
            }
        }
        var Capacity=checked(Sorted.Length*2);
        this.DistanceJointBodies=new Body[Capacity];
        this.DistanceJointPoses=new Physics<LogicalScalar>.DistanceConstraintBody[Capacity];
        this.DistanceJointMotion=new Physics<LogicalScalar>.DistanceAnchorMotion[Capacity];
        this.DistanceJointWorking=new Physics<LogicalScalar>.DistanceAnchorMotion[Capacity];
        this.DistanceJointLinks=new Physics<LogicalScalar>.DistanceConstraintLink[Sorted.Length];
        this.DistanceJoints=Sorted;
        this.DistanceJointIterations=Iterations;
        this.LastDistanceJointSolve=null;
    }

    private void SolveDistanceJoints(ulong Tick,LogicalScalar Seconds){
        if(this.DistanceJoints.Length==0){return;}
        this.LastDistanceJointSolve=false;
        this.DistanceJointIndices.Clear();
        try{
            for(int Index=0;Index<this.DistanceJoints.Length;Index++){
                ref readonly var Joint=ref this.DistanceJoints[Index];
                if(!this.TryAddDistanceJointBody(Joint.First,out var First)||!this.TryAddDistanceJointBody(Joint.Second,out var Second)){
                    return;
                }
                this.DistanceJointLinks[Index]=new(Joint.StableId,First,Second,
                    new(Joint.FirstOffset.R,Joint.FirstOffset.U,Joint.FirstOffset.F),
                    new(Joint.SecondOffset.R,Joint.SecondOffset.U,Joint.SecondOffset.F),
                    new(Joint.RestLength,Joint.Stabilization));
            }
            var Count=this.DistanceJointIndices.Count;
            var Motion=this.DistanceJointMotion.AsSpan(0,Count);
            if(!Physics<LogicalScalar>.TrySolveDistanceConstraints<ProfileScalarMath>(this.DistanceJointPoses.AsSpan(0,Count),
                Motion,this.DistanceJointLinks,this.DistanceJointWorking,Seconds,this.DistanceJointIterations)){
                return;
            }
            for(int Index=0;Index<Count;Index++){
                if(this.DistanceJointPoses[Index].IsFixed){continue;}
                var Body=this.DistanceJointBodies[Index];
                ref readonly var Update=ref Motion[Index];
                var Velocity=new PhysicsVelocity{
                    Linear=new(Update.Linear.R,Update.Linear.U,Update.Linear.F),
                    Angular=new(Update.Angular.R,Update.Angular.U,Update.Angular.F)
                };
                var Linear=new Logical.Vector3(Update.LinearRemainder.R,Update.LinearRemainder.U,Update.LinearRemainder.F);
                var Angular=new Logical.Vector3(Update.AngularRemainder.R,Update.AngularRemainder.U,Update.AngularRemainder.F);
                if(Body.IsSleeping&&(Velocity.Linear!=Body.Velocity.Linear||Velocity.Angular!=Body.Velocity.Angular
                    ||Linear!=Body.DeferredLinearImpulse||Angular!=Body.DeferredAngularImpulse)){
                    Wake(Body,Tick,this.MutableEvents);
                }
                Body.Velocity=Velocity;
                Body.DeferredLinearImpulse=Linear;
                Body.DeferredAngularImpulse=Angular;
            }
            this.LastDistanceJointSolve=true;
        }catch(OverflowException){
            // 慣性が計算範囲を超えた場合も、未適用の拘束群として扱う。
        }finally{
            Array.Clear(this.DistanceJointBodies,0,this.DistanceJointIndices.Count);
        }
    }

    private bool TryAddDistanceJointBody(Entity Entity,out int Index){
        if(this.DistanceJointIndices.TryGetValue(Entity,out Index)){return true;}
        if(!this.StableIdByEntity.TryGetValue(Entity,out var Id)||!this.Bodies.TryGetValue(Id,out var Body)||Body.Faulted
            ||Body.RigidBody is { MotionType:PhysicsMotionType.Kinematic }||Body.PrescribedTerrain.HasValue||Body.TerrainOwner!=null){
            return false;
        }
        var Fixed=Body.RigidBody==null;
        LogicalScalar Mass=default;
        Logical.Vector3 Inertia=default;
        if(!Fixed){
            Mass=Body.RigidBody!.Value.Mass;
            if(Body.Collider.Shape==ColliderShape.Sphere){
                if(!TryGetSphereInertiaFactors(Body,out var Factors)||Factors.U!=1||Factors.F!=1){return false;}
                Inertia=new(Factors.R,Factors.R,Factors.R);
            }else{Inertia=CalculateInertia(Body,Mass);}
        }
        Index=this.DistanceJointIndices.Count;
        this.DistanceJointIndices.Add(Entity,Index);
        this.DistanceJointBodies[Index]=Body;
        this.DistanceJointPoses[Index]=new(new(Body.Position.R,Body.Position.U,Body.Position.F),
            new(Body.Rotation.R,Body.Rotation.U,Body.Rotation.F,Body.Rotation.W),new(new(Mass)),new(Inertia.R,Inertia.U,Inertia.F),Fixed);
        var Linear=Body.Velocity.Linear;
        var Angular=Body.Velocity.Angular;
        var LinearRest=Body.DeferredLinearImpulse;
        var AngularRest=Body.DeferredAngularImpulse;
        this.DistanceJointMotion[Index]=new(new(Linear.R,Linear.U,Linear.F),new(Angular.R,Angular.U,Angular.F),
            new(LinearRest.R,LinearRest.U,LinearRest.F),new(AngularRest.R,AngularRest.U,AngularRest.F));
        return true;
    }
}
