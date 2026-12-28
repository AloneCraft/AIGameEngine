using System.Numerics;
namespace CSharpGameEngine.Runtime.Animation;
/// <summary>関節ごとの目標を当てる計算。姿勢（親から見た値）を書き換える。</summary>
public static class RigSolver {
    private const int ChainIterations=8;
    public static void Aim(Skeleton Skeleton,Span<JointPose>Pose,Span<Matrix4x4>Model,int Joint,int Parents,Vector3 Target,Vector3 Axis,float MaximumAngle,float Weight){
        // 親から順に、残りの角度を等分して受け持つ。
        Span<int>Chain=stackalloc int[Math.Clamp(Parents,0,16)+1];
        var Count=Ancestors(Skeleton,Joint,Chain);
        for(var Index=Count-1;Index>=0;Index--){
            Skeleton.ComputeModel(Pose,Model);
            var Direction=Target-Model[Joint].Translation;
            if(Direction.LengthSquared()<1e-8f){ return; }
            var Forward=Vector3.Normalize(Vector3.TransformNormal(Axis,TwoBoneIk.RotationOf(Model[Joint])));
            var Angle=MathF.Acos(Math.Clamp(Vector3.Dot(Forward,Vector3.Normalize(Direction)),-1f,1f));
            var Turn=Math.Min(Angle,MaximumAngle*(Index+1)/Count)/(Index+1)*Weight;
            var Around=Vector3.Cross(Forward,Vector3.Normalize(Direction));
            if(Around.LengthSquared()<1e-10f||Turn<=0f){ continue; }
            Rotate(Skeleton,Pose,Model,Chain[Index],Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(Around),Turn));
        }
    }
    public static void Chain(Skeleton Skeleton,Span<JointPose>Pose,Span<Matrix4x4>Model,int Joint,int Parents,Vector3 Target,float Weight){
        Span<int>Joints=stackalloc int[Math.Clamp(Parents,1,32)+1];
        var Count=Ancestors(Skeleton,Joint,Joints);
        Skeleton.ComputeModel(Pose,Model);
        Target=Vector3.Lerp(Model[Joint].Translation,Target,Weight);
        for(var Iteration=0;Iteration<ChainIterations;Iteration++){
            for(var Index=1;Index<Count;Index++){
                Skeleton.ComputeModel(Pose,Model);
                var Pivot=Model[Joints[Index]].Translation;
                var End=Model[Joint].Translation-Pivot;
                var Goal=Target-Pivot;
                if(End.LengthSquared()<1e-8f||Goal.LengthSquared()<1e-8f){ continue; }
                Rotate(Skeleton,Pose,Model,Joints[Index],TwoBoneIk.FromTo(Vector3.Normalize(End),Vector3.Normalize(Goal)));
            }
            if(Vector3.DistanceSquared(Model[Joint].Translation,Target)<1e-6f){ break; }
        }
    }
    /// <summary>関節をモデルの向きで回す。</summary>
    internal static void Rotate(Skeleton Skeleton,Span<JointPose>Pose,ReadOnlySpan<Matrix4x4>Model,int Joint,in Matrix4x4 Turn){
        var ParentIndex=Skeleton.ParentOf(Joint);
        var Parent=TwoBoneIk.RotationOf(ParentIndex<0?Skeleton.RootTransform:Model[ParentIndex]);
        Pose[Joint].Rotation=TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Model[Joint])*Turn*Matrix4x4.Transpose(Parent));
    }
    /// <summary>関節自身と、その親を順に並べる。</summary>
    private static int Ancestors(Skeleton Skeleton,int Joint,Span<int>Result){
        var Count=0;
        for(var Current=Joint;Current>=0&&Count<Result.Length;Current=Skeleton.ParentOf(Current)){ Result[Count++]=Current; }
        return Count;
    }
}
