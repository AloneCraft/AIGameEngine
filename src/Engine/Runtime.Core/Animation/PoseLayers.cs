using System.Numerics;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Runtime.Animation;
/// <summary>元の姿勢に、別の動きを部位ごとに上書きする、または足し込む計算。</summary>
public static class PoseLayers{
    /// <summary><c>;</c> で区切った関節と、その先の全部を選ぶ。空なら全部の関節。</summary>
    public static bool[]Mask(Skeleton Skeleton,string?Joints){
        ArgumentNullException.ThrowIfNull(Skeleton);
        var Result=new bool[Skeleton.JointCount];
        if(string.IsNullOrWhiteSpace(Joints)){
            Array.Fill(Result,true);
            return Result;
        }
        foreach(var Name in Joints.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
            var Joint=Skeleton.IndexOf(Name);
            if(Joint<0){throw new InvalidDataException(T($"関節 '{Name}' は骨格に無い。",$"Joint '{Name}' is not in the skeleton.",$"La articulación '{Name}' no está en el esqueleto.",$"骨架中没有关节 '{Name}'。",$"관절 '{Name}'이(가) 골격에 없습니다."));}
            Result[Joint]=true;
        }
        foreach(var Joint in Skeleton.ParentsFirstOrder){
            var Parent=Skeleton.ParentOf(Joint);
            if(Parent>=0&&Result[Parent]){Result[Joint]=true;}
        }
        return Result;
    }
    public static void Override(Span<JointPose>Pose,ReadOnlySpan<JointPose>Layer,ReadOnlySpan<bool>Mask,float Weight){
        if(!(Weight>0f)){return;}
        Weight=Math.Min(Weight,1f);
        for(var Joint=0;Joint<Pose.Length;Joint++){
            if(Mask[Joint]){Pose[Joint]=JointPose.Blend(Pose[Joint],Layer[Joint],Weight);}
        }
    }
    /// <summary><paramref name="Reference"/>（重ねる動きの初めの姿勢）からの差を足す。回転は関節の中で後から掛ける。</summary>
    public static void Add(Span<JointPose>Pose,ReadOnlySpan<JointPose>Layer,ReadOnlySpan<JointPose>Reference,ReadOnlySpan<bool>Mask,float Weight){
        if(!(Weight>0f)){return;}
        Weight=Math.Min(Weight,1f);
        for(var Joint=0;Joint<Pose.Length;Joint++){
            if(!Mask[Joint]){continue;}
            var Difference=Quaternion.Normalize(Quaternion.Inverse(Reference[Joint].Rotation)*Layer[Joint].Rotation);
            Pose[Joint].Rotation=Quaternion.Normalize(Pose[Joint].Rotation*Quaternion.Slerp(Quaternion.Identity,Difference,Weight));
            Pose[Joint].Translation+=(Layer[Joint].Translation-Reference[Joint].Translation)*Weight;
            Pose[Joint].Scale*=Vector3.Lerp(Vector3.One,Ratio(Layer[Joint].Scale,Reference[Joint].Scale),Weight);
        }
    }
    private static Vector3 Ratio(Vector3 Value,Vector3 Reference){
        static float One(float Value,float Reference){
            if(Reference==0f){return 1f;}
            return Value/Reference;
        }
        return new(One(Value.X,Reference.X),One(Value.Y,Reference.Y),One(Value.Z,Reference.Z));
    }
}
