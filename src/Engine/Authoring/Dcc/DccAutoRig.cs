using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccRigBone(string Name,int ParentIndex,Vector3 Head,Vector3 Tail);

public readonly record struct DccBoneInfluence(int BoneIndex,float Weight);

public sealed record DccVertexSkinWeights(IReadOnlyList<DccBoneInfluence> Influences);

public static partial class DccAutoRig{
    public static IReadOnlyList<DccRigBone> FitHumanoid(Vector3 BoundsMin,Vector3 BoundsMax){
        var CenterX=(BoundsMin.X+BoundsMax.X)*0.5f;
        var CenterZ=(BoundsMin.Z+BoundsMax.Z)*0.5f;
        var HalfWidth=(BoundsMax.X-BoundsMin.X)*0.5f;
        var Height=BoundsMax.Y-BoundsMin.Y;
        var BaseY=BoundsMin.Y;
        Vector3 P(float RelX,float RelY,float RelZ)=>new(CenterX+RelX*HalfWidth,BaseY+RelY*Height,CenterZ+RelZ*HalfWidth);
        return [
            new("Hips",-1,P(0f,0.50f,0f),P(0f,0.58f,0f)),
            new("Spine",0,P(0f,0.58f,0f),P(0f,0.72f,0f)),
            new("Chest",1,P(0f,0.72f,0f),P(0f,0.83f,0f)),
            new("Neck",2,P(0f,0.83f,0f),P(0f,0.88f,0f)),
            new("Head",3,P(0f,0.88f,0f),P(0f,1.00f,0f)),
            new("LeftUpperArm",2,P(-0.28f,0.81f,0f),P(-0.62f,0.78f,0f)),
            new("LeftLowerArm",5,P(-0.62f,0.78f,0f),P(-0.88f,0.76f,0f)),
            new("LeftHand",6,P(-0.88f,0.76f,0f),P(-1.00f,0.76f,0f)),
            new("RightUpperArm",2,P(0.28f,0.81f,0f),P(0.62f,0.78f,0f)),
            new("RightLowerArm",8,P(0.62f,0.78f,0f),P(0.88f,0.76f,0f)),
            new("RightHand",9,P(0.88f,0.76f,0f),P(1.00f,0.76f,0f)),
            new("LeftUpperLeg",0,P(-0.22f,0.50f,0f),P(-0.22f,0.26f,0f)),
            new("LeftLowerLeg",11,P(-0.22f,0.26f,0f),P(-0.22f,0.05f,0f)),
            new("LeftFoot",12,P(-0.22f,0.05f,0f),P(-0.22f,0.00f,0.16f)),
            new("RightUpperLeg",0,P(0.22f,0.50f,0f),P(0.22f,0.26f,0f)),
            new("RightLowerLeg",14,P(0.22f,0.26f,0f),P(0.22f,0.05f,0f)),
            new("RightFoot",15,P(0.22f,0.05f,0f),P(0.22f,0.00f,0.16f))
        ];
    }

    /// <param name="Sharpness">大きいほど、いちばん近い骨だけに付く。</param>
    /// <param name="Radii">骨の太さ（m）。胴のように太い所の表面を、近くの腕に取られないようにする。</param>
    /// <param name="ConnectedOnly">いちばん近い骨と、それにつながる骨だけを使う。左右の脚が互いに引かれない。</param>
    public static IReadOnlyList<DccVertexSkinWeights> ComputeWeights(IReadOnlyList<DccRigBone> Bones,IReadOnlyList<Vector3> Vertices,int MaxInfluences=4,IReadOnlyDictionary<int,int>? ManualBoneOverrides=null,
        float Sharpness=1f,IReadOnlyList<float>? Radii=null,bool ConnectedOnly=false){
        ArgumentNullException.ThrowIfNull(Bones);
        ArgumentNullException.ThrowIfNull(Vertices);
        if(Bones.Count==0){
            throw new ArgumentException("At least one bone is required.",nameof(Bones));
        }
        var Limit=Math.Clamp(MaxInfluences,1,Bones.Count);
        var Results=new List<DccVertexSkinWeights>(Vertices.Count);
        for(var VertexIndex=0;VertexIndex<Vertices.Count;VertexIndex++){
            if(ManualBoneOverrides is not null&&ManualBoneOverrides.TryGetValue(VertexIndex,out var ForcedBone)&&ForcedBone>=0&&ForcedBone<Bones.Count){
                Results.Add(new DccVertexSkinWeights([new DccBoneInfluence(ForcedBone,1f)]));
                continue;
            }
            var Vertex=Vertices[VertexIndex];
            var Scored=new List<(int BoneIndex,float RawWeight)>(Bones.Count);
            for(var BoneIndex=0;BoneIndex<Bones.Count;BoneIndex++){
                var Dist=Radii==null?PointToSegmentDistance(Vertex,Bones[BoneIndex].Head,Bones[BoneIndex].Tail):PointToCylinderDistance(Vertex,Bones[BoneIndex],Radii[BoneIndex]);
                var Raw=1f/(Dist*Dist+0.0004f);
                Scored.Add((BoneIndex,Sharpness==1f?Raw:MathF.Pow(Raw*0.0004f,Sharpness)));
            }
            Scored.Sort(static (Left,Right)=>Right.RawWeight.CompareTo(Left.RawWeight));
            if(ConnectedOnly){
                var Near=Scored[0].BoneIndex;
                Scored.RemoveAll(Item=>Item.BoneIndex!=Near&&Bones[Near].ParentIndex!=Item.BoneIndex&&Bones[Item.BoneIndex].ParentIndex!=Near);
            }
            var Top=Scored.Take(Limit).ToList();
            var Total=0f;
            foreach(var Item in Top){
                Total+=Item.RawWeight;
            }
            var Influences=new List<DccBoneInfluence>(Top.Count);
            foreach(var Item in Top){
                Influences.Add(new DccBoneInfluence(Item.BoneIndex,Item.RawWeight/Total));
            }
            Results.Add(new DccVertexSkinWeights(Influences));
        }
        return Results;
    }

    /// <summary>骨を、両端が平らな筒と見たときの、筒の外側までの距離。中なら 0。</summary>
    private static float PointToCylinderDistance(Vector3 Point,DccRigBone Bone,float Radius){
        var Line=Bone.Tail-Bone.Head;
        var Length=Line.Length();
        if(Length<=1e-4f){return Math.Max(0f,Vector3.Distance(Point,Bone.Head)-Radius);}
        Line/=Length;
        var Along=Vector3.Dot(Point-Bone.Head,Line);
        var Beyond=Math.Max(0f,Math.Max(-Along,Along-Length));
        var Outside=Math.Max(0f,(Point-Bone.Head-Line*Along).Length()-Radius);
        return MathF.Sqrt(Beyond*Beyond+Outside*Outside);
    }

    private static float PointToSegmentDistance(Vector3 Point,Vector3 Start,Vector3 End){
        var Ba=End-Start;
        var LenSq=Vector3.Dot(Ba,Ba);
        if(LenSq<=1e-8f){
            return Vector3.Distance(Point,Start);
        }
        var T=Math.Clamp(Vector3.Dot(Point-Start,Ba)/LenSq,0f,1f);
        var Closest=Start+Ba*T;
        return Vector3.Distance(Point,Closest);
    }
}
