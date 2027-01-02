using System.Numerics;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAutoRig{
    /// <summary>
    /// 頂点の集まりに、人の形の骨を合わせる。正面は +Z、左は -X。腕は手先の場所から、脚は膝と足首の高さの断面から決める。
    /// 腕を横に広げた姿勢でも、斜めに下ろした姿勢でもよい。
    /// </summary>
    /// <param name="Hip">身長を 1 としたときの、脚の付け根、肩、首の高さ。</param>
    public static IReadOnlyList<DccRigBone> FitHumanoid(IReadOnlyList<Vector3> Vertices,float Hip=0.5f,float Shoulder=0.81f,float Neck=0.86f){
        ArgumentNullException.ThrowIfNull(Vertices);
        if(Vertices.Count==0){throw new ArgumentException(T("頂点がありません。","There are no vertices.","No hay vértices.","没有顶点。","정점이 없습니다."),nameof(Vertices));}
        var (Low,High)=(Vertices.Aggregate(Vector3.Min),Vertices.Aggregate(Vector3.Max));
        var Height=High.Y-Low.Y;
        var Middle=(Low.X+High.X)/2f;
        var Names=FitHumanoid(Low,High);
        // 条件に合う頂点の真ん中。無ければ、決まった割合の場所を使う。
        Vector3 Center(Func<Vector3,bool> Chosen,Vector3 Otherwise){
            var (Sum,Count)=(Vector3.Zero,0);
            foreach(var Value in Vertices){
                if(Chosen(Value)){
                    Sum+=Value;
                    Count++;
                }
            }
            return Count>0?Sum/Count:Otherwise;
        }
        Vector3 Trunk(float Ratio){
            var Y=Low.Y+Ratio*Height;
            var Found=Center(Value=>MathF.Abs(Value.Y-Y)<0.03f*Height&&MathF.Abs(Value.X-Middle)<0.1f*Height,new(Middle,Y,(Low.Z+High.Z)/2f));
            return new(Middle,Y,Found.Z);
        }
        var Result=new Dictionary<string,(Vector3 Head,Vector3 Tail)>();
        var Waist=Hip+(Shoulder-Hip)*0.25f;
        var Ribs=Hip+(Shoulder-Hip)*0.6f;
        var (HipsAt,WaistAt,RibsAt,NeckAt,HeadAt)=(Trunk(Hip),Trunk(Waist),Trunk(Ribs),Trunk((Shoulder+Neck)/2f+0.01f),Trunk(Neck+0.02f));
        Result["Hips"]=(HipsAt,WaistAt);
        Result["Spine"]=(WaistAt,RibsAt);
        Result["Chest"]=(RibsAt,NeckAt);
        Result["Neck"]=(NeckAt,HeadAt);
        Result["Head"]=(HeadAt,new(Middle,High.Y,HeadAt.Z));
        foreach(var (Side,Name) in new[]{(-1f,"Left"),(1f,"Right")}){
            var Reach=0f;
            foreach(var Value in Vertices){
                if(Value.Y>Low.Y+0.3f*Height){Reach=Math.Max(Reach,Side*(Value.X-Middle));}
            }
            var Tip=Center(Value=>Value.Y>Low.Y+0.3f*Height&&Side*(Value.X-Middle)>Reach-0.02f*Height,new(Middle+Side*Reach,Low.Y+0.76f*Height,HipsAt.Z));
            var ShoulderAt=new Vector3(Middle+Side*Math.Min(0.11f*Height,0.45f*Reach),Low.Y+Shoulder*Height,Trunk(Shoulder).Z);
            // 腕の線の上で、まわりの頂点の真ん中に関節を寄せる。
            Vector3 Along(float Share){
                var Guess=Vector3.Lerp(ShoulderAt,Tip,Share);
                var Line=Vector3.Normalize(Tip-ShoulderAt);
                var Found=Center(Value=>Vector3.DistanceSquared(Value,Guess)<0.0036f*Height*Height&&MathF.Abs(Vector3.Dot(Value-Guess,Line))<0.02f*Height,Guess);
                return Found-Line*Vector3.Dot(Found-Guess,Line);
            }
            var (Elbow,Wrist)=(Along(0.42f),Along(0.76f));
            Result[Name+"UpperArm"]=(ShoulderAt,Elbow);
            Result[Name+"LowerArm"]=(Elbow,Wrist);
            Result[Name+"Hand"]=(Wrist,Tip);
            Vector3 Leg(float Ratio){
                var Y=Low.Y+Ratio*Height;
                var Found=Center(Value=>Side*(Value.X-Middle)>0.005f*Height&&Side*(Value.X-Middle)<0.2f*Height&&MathF.Abs(Value.Y-Y)<0.025f*Height,new(Middle+Side*0.06f*Height,Y,HipsAt.Z));
                return new(Found.X,Y,Found.Z);
            }
            var (Knee,Ankle)=(Leg(Hip*0.53f),Leg(0.05f));
            var Front=float.MinValue;
            foreach(var Value in Vertices){
                if(Side*(Value.X-Middle)>0f&&Value.Y<Low.Y+0.05f*Height){Front=Math.Max(Front,Value.Z);}
            }
            if(Front<Ankle.Z+0.02f*Height){Front=Ankle.Z+0.08f*Height;}
            Result[Name+"UpperLeg"]=(new(Knee.X*0.85f+Middle*0.15f,Low.Y+Hip*Height,HipsAt.Z),Knee);
            Result[Name+"LowerLeg"]=(Knee,Ankle);
            Result[Name+"Foot"]=(Ankle,new(Ankle.X,Low.Y+0.01f*Height,Ankle.Z+(Front-Ankle.Z)*0.85f));
        }
        return [..Names.Select(Bone=>Bone with{Head=Result[Bone.Name].Head,Tail=Result[Bone.Name].Tail})];
    }
}
