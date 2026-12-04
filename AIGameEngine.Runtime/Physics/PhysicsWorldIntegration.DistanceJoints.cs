using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Runtime.Physics;

internal sealed partial class PhysicsDomainRuntime {
    private PhysicsDistanceJoint[] CodeDistanceJoints=[];
    private readonly List<PhysicsDistanceJoint> SceneDistanceJoints=[];
    private readonly List<PhysicsDistanceJoint> MergedDistanceJoints=[];
    private readonly HashSet<ulong> UsedDistanceJointIds=[];
    private int DistanceIterations=8;
    internal int SceneDistanceJointFailureCount { get; private set; }

    internal void ConfigureDistanceJoints(ReadOnlySpan<PhysicsDistanceJoint> Joints,int Iterations){
        this.WorldStorage.ConfigureDistanceJoints(Joints,Iterations);
        this.CodeDistanceJoints=Joints.ToArray();
        this.DistanceIterations=Iterations;
    }

    private void BeginDistanceJointSynchronization(){
        this.SceneDistanceJoints.Clear();
        this.SceneDistanceJointFailureCount=0;
    }

    internal void StageDistanceJoint(Entity Owner,in DistanceJoint Joint,ref CSharpGameEngine.Entities.World World){
        if(!TryResolveDistanceJointTarget(Owner,Joint,ref World,out var Target)||Owner==Target
            ||!this.SeenEntities.Contains(Owner)||(!this.SeenEntities.Contains(Target)&&!this.ManagedTerrain.Contains(Target))
            ||!ProfileScalarMath.IsFinite(Joint.RestLength)||Joint.RestLength<=0
            ||!ProfileScalarMath.IsFinite(Joint.Stabilization)||Joint.Stabilization<0||Joint.Stabilization>1){
            this.SceneDistanceJointFailureCount++;
            return;
        }

        this.SceneDistanceJoints.Add(new(ResolveStableId(Owner,World),Owner,Target,
            Joint.LocalOffset,Joint.TargetOffset,Joint.RestLength,Joint.Stabilization));
    }

    private static bool TryResolveDistanceJointTarget(Entity Owner,in DistanceJoint Joint,ref CSharpGameEngine.Entities.World World,out Entity Target){
        if(string.IsNullOrEmpty(Joint.TargetNodeId)){return World.TryResolve(Joint.Target,out Target);}
        Target=default;
        return !Joint.Target.IsValid&&Guid.TryParse(Joint.TargetNodeId,out var NodeId)
            &&World.TryResolveSceneNode(World.GetOwningScene(Owner),NodeId,out Target);
    }

    private void EndDistanceJointSynchronization(){
        this.UsedDistanceJointIds.Clear();
        this.MergedDistanceJoints.Clear();
        foreach(var Joint in this.CodeDistanceJoints){
            this.UsedDistanceJointIds.Add(Joint.StableId);
            this.MergedDistanceJoints.Add(Joint);
        }
        this.SceneDistanceJoints.Sort(static(A,B)=>A.StableId.CompareTo(B.StableId));
        for(int Index=0;Index<this.SceneDistanceJoints.Count;Index++){
            var Joint=this.SceneDistanceJoints[Index];
            // 同一 ID の複数宣言は列挙順で勝者を決めない。
            if((Index>0&&this.SceneDistanceJoints[Index-1].StableId==Joint.StableId)
                ||(Index+1<this.SceneDistanceJoints.Count&&this.SceneDistanceJoints[Index+1].StableId==Joint.StableId)
                ||!this.UsedDistanceJointIds.Add(Joint.StableId)){
                this.SceneDistanceJointFailureCount++;
                continue;
            }
            this.MergedDistanceJoints.Add(Joint);
        }
        this.MergedDistanceJoints.Sort(static(A,B)=>A.StableId.CompareTo(B.StableId));
        this.WorldStorage.ConfigureDistanceJoints(CollectionsMarshal.AsSpan(this.MergedDistanceJoints),this.DistanceIterations);
    }
}
