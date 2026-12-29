using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

public enum DccViewportEditMode{
    None,
    Sculpt,
    Curve3D,
    BoneRig
}

public sealed record DccViewportBoneOverlay(string BoneName,Vector3 Head,Vector3 Tail,bool Selected);

/// <summary>
/// 3D ビューポート上での直接編集（In-Viewport スカルプト・3D カーブ制御点操作・17 ボーン骨格操作）を管理する純 C# セッション。
/// カメラのレイ (Origin, Direction) を受け取り、3D 空間でのヒットテスト・ドラッグ変形・メッシュ構築を行う。
/// </summary>
public sealed class DccViewportEditSession{
    private readonly DccSculptLayer SculptLayer=new();
    private readonly List<Vector3> CurvePoints=[
        new(-0.85f,0.75f,0f),
        new(-0.25f,1.35f,0.15f),
        new(0.35f,0.85f,-0.15f),
        new(0.85f,1.25f,0f),
    ];
    private readonly Dictionary<string,Vector3> BoneOffsets=new(StringComparer.Ordinal);
    private int ActiveCurveIndex=-1;
    private string? ActiveBoneName;
    private Vector3 DragPlanePoint;
    private Vector3 DragPlaneNormal=Vector3.UnitZ;
    private float DragDepth=4f;

    public DccViewportEditMode Mode{get;private set;}=DccViewportEditMode.None;
    public Vector3 AnchorOrigin{get;set;}=new(0f,1.0f,0f);
    public float SculptRadius{get;set;}=0.22f;
    public float SculptStrength{get;set;}=1.0f;
    public bool SculptSubtract{get;set;}
    public float CurveRadius{get;set;}=0.12f;
    public float CharHeight{get;set;}=1.75f;
    public float CharWidth{get;set;}=0.68f;
    public bool GroundFeet{get;set;}=true;
    public Vector3? LastHitWorld{get;private set;}
    public int SelectedCurveIndex=>this.ActiveCurveIndex;
    public string? SelectedBoneName=>this.ActiveBoneName;
    public IReadOnlyList<DccSculptStroke> SculptStrokes=>this.SculptLayer.Strokes;
    public IReadOnlyList<Vector3> CurveControlPoints=>this.CurvePoints;

    public void SetMode(DccViewportEditMode NextMode){
        this.Mode=NextMode;
        this.ActiveCurveIndex=-1;
        this.ActiveBoneName=null;
        this.LastHitWorld=null;
    }

    public void ResetCurrentMode(){
        if(this.Mode==DccViewportEditMode.Sculpt){
            this.SculptLayer.Strokes.Clear();
            this.LastHitWorld=null;
        }else if(this.Mode==DccViewportEditMode.Curve3D){
            this.CurvePoints.Clear();
            this.CurvePoints.AddRange([
                this.AnchorOrigin+new Vector3(-0.85f,-0.25f,0f),
                this.AnchorOrigin+new Vector3(-0.25f,0.35f,0.15f),
                this.AnchorOrigin+new Vector3(0.35f,-0.15f,-0.15f),
                this.AnchorOrigin+new Vector3(0.85f,0.25f,0f),
            ]);
            this.ActiveCurveIndex=-1;
        }else if(this.Mode==DccViewportEditMode.BoneRig){
            this.BoneOffsets.Clear();
            this.ActiveBoneName=null;
        }
    }

    public bool TryBeginPointer(Vector3 RayOrigin,Vector3 RayDirection,Vector3 CameraForward){
        var Dir=NormalizeSafe(RayDirection);
        if(Dir==Vector3.Zero){return false;}
        this.DragPlaneNormal=NormalizeSafe(-CameraForward);
        if(this.DragPlaneNormal==Vector3.Zero){this.DragPlaneNormal=Vector3.UnitZ;}

        if(this.Mode==DccViewportEditMode.Sculpt){
            return this.TryApplySculptRay(RayOrigin,Dir);
        }
        if(this.Mode==DccViewportEditMode.Curve3D){
            var HitIndex=this.FindNearestCurvePoint(RayOrigin,Dir,0.28f);
            if(HitIndex>=0){
                this.ActiveCurveIndex=HitIndex;
                this.DragPlanePoint=this.CurvePoints[HitIndex];
                this.DragDepth=MathF.Max(0.5f,Vector3.Dot(this.DragPlanePoint-RayOrigin,Dir));
                this.LastHitWorld=this.DragPlanePoint;
                return true;
            }
            if(IntersectPlane(RayOrigin,Dir,this.AnchorOrigin,this.DragPlaneNormal,out var Added)){
                this.CurvePoints.Add(Added);
                this.ActiveCurveIndex=this.CurvePoints.Count-1;
                this.DragPlanePoint=Added;
                this.DragDepth=MathF.Max(0.5f,Vector3.Dot(Added-RayOrigin,Dir));
                this.LastHitWorld=Added;
                return true;
            }
            return false;
        }
        if(this.Mode==DccViewportEditMode.BoneRig){
            var Bones=this.GetBoneOverlays();
            var BestDist=0.22f;
            string? BestBone=null;
            var BestPoint=this.AnchorOrigin;
            foreach(var Bone in Bones){
                var Dist=DistancePointToRay(Bone.Tail,RayOrigin,Dir);
                if(Dist<BestDist){
                    BestDist=Dist;
                    BestBone=Bone.BoneName;
                    BestPoint=Bone.Tail;
                }
            }
            if(BestBone!=null){
                this.ActiveBoneName=BestBone;
                this.DragPlanePoint=BestPoint;
                this.DragDepth=MathF.Max(0.5f,Vector3.Dot(BestPoint-RayOrigin,Dir));
                this.LastHitWorld=BestPoint;
                return true;
            }
            return false;
        }
        return false;
    }

    public bool TryMovePointer(Vector3 RayOrigin,Vector3 RayDirection){
        var Dir=NormalizeSafe(RayDirection);
        if(Dir==Vector3.Zero){return false;}

        if(this.Mode==DccViewportEditMode.Sculpt){
            return this.TryApplySculptRay(RayOrigin,Dir);
        }
        if(this.Mode==DccViewportEditMode.Curve3D&&this.ActiveCurveIndex>=0&&this.ActiveCurveIndex<this.CurvePoints.Count){
            var Target=IntersectPlane(RayOrigin,Dir,this.DragPlanePoint,this.DragPlaneNormal,out var Hit)
                ?Hit
                :RayOrigin+Dir*this.DragDepth;
            this.CurvePoints[this.ActiveCurveIndex]=Target;
            this.LastHitWorld=Target;
            return true;
        }
        if(this.Mode==DccViewportEditMode.BoneRig&&this.ActiveBoneName!=null){
            var Target=IntersectPlane(RayOrigin,Dir,this.DragPlanePoint,this.DragPlaneNormal,out var Hit)
                ?Hit
                :RayOrigin+Dir*this.DragDepth;
            var Delta=Target-this.DragPlanePoint;
            this.DragPlanePoint=Target;
            this.BoneOffsets.TryGetValue(this.ActiveBoneName,out var Prev);
            this.BoneOffsets[this.ActiveBoneName]=Prev+Delta;
            this.LastHitWorld=Target;
            return true;
        }
        return false;
    }

    public void EndPointer(){
        // 選択状態はハイライト表示のため保持し、ドラッグだけ終了する
    }

    public bool TryApplySculptRay(Vector3 RayOrigin,Vector3 RayDirection){
        var Dir=NormalizeSafe(RayDirection);
        if(Dir==Vector3.Zero){return false;}
        if(!IntersectSphere(RayOrigin,Dir,this.AnchorOrigin,0.85f,out var WorldHit)){
            if(!IntersectPlane(RayOrigin,Dir,this.AnchorOrigin,this.DragPlaneNormal,out WorldHit)){
                return false;
            }
            var LocalOffset=WorldHit-this.AnchorOrigin;
            if(LocalOffset.Length()>1.05f){
                WorldHit=this.AnchorOrigin+Vector3.Normalize(LocalOffset)*1.05f;
            }
        }
        this.LastHitWorld=WorldHit;
        var Local=WorldHit-this.AnchorOrigin;
        var Norm=new Vector3(
            Math.Clamp((Local.X+1.2f)/2.4f,0.05f,0.95f),
            Math.Clamp((Local.Y+1.2f)/2.4f,0.05f,0.95f),
            Math.Clamp((Local.Z+1.2f)/2.4f,0.05f,0.95f));
        var Id=DccElementId.FromName("VpSculpt",$"s{this.SculptLayer.Strokes.Count}");
        this.SculptLayer.Strokes.Add(new DccSculptStroke(Id,Norm,this.SculptRadius,this.SculptStrength,this.SculptSubtract));
        return true;
    }

    public bool RemoveLastCurvePoint(){
        if(this.CurvePoints.Count<=2){return false;}
        this.CurvePoints.RemoveAt(this.CurvePoints.Count-1);
        if(this.ActiveCurveIndex>=this.CurvePoints.Count){this.ActiveCurveIndex=-1;}
        return true;
    }

    public IReadOnlyList<DccViewportBoneOverlay> GetBoneOverlays(){
        var BaseOrigin=new Vector3(this.AnchorOrigin.X,0f,this.AnchorOrigin.Z);
        var Bones=DccAutoRig.FitHumanoid(
            BaseOrigin+new Vector3(-this.CharWidth*0.5f,0f,-0.25f),
            BaseOrigin+new Vector3(this.CharWidth*0.5f,this.CharHeight,0.25f));
        var HipShift=this.BoneOffsets.TryGetValue("Hips",out var H)?H:Vector3.Zero;
        var LeftFootOff=this.BoneOffsets.TryGetValue("LeftFoot",out var Lf)?Lf:Vector3.Zero;
        var RightFootOff=this.BoneOffsets.TryGetValue("RightFoot",out var Rf)?Rf:Vector3.Zero;
        var BaseFrame=new DccPoseFrame(
            0,
            BaseOrigin+new Vector3(0f,this.CharHeight*0.5f,0f)+HipShift,
            BaseOrigin+new Vector3(-this.CharWidth*0.22f,-0.02f,0f)+LeftFootOff,
            BaseOrigin+new Vector3(this.CharWidth*0.22f,-0.02f,0f)+RightFootOff,
            LeftPlanted:true,
            RightPlanted:true,
            TorsoPitchDegrees:0f);
        var Grounded=this.GroundFeet?DccMotionEngine.ApplyFootGrounding([BaseFrame],0f)[0]:BaseFrame;
        var GroundDeltaY=Grounded.HipPosition.Y-(BaseOrigin.Y+this.CharHeight*0.5f);

        var Result=new List<DccViewportBoneOverlay>(Bones.Count);
        foreach(var Bone in Bones){
            this.BoneOffsets.TryGetValue(Bone.Name,out var TailOffset);
            var HeadOffset=Bone.ParentIndex>=0&&Bone.ParentIndex<Bones.Count&&this.BoneOffsets.TryGetValue(Bones[Bone.ParentIndex].Name,out var ParentOff)?ParentOff:Vector3.Zero;
            var Head=Bone.Head+HeadOffset+new Vector3(0f,GroundDeltaY,0f);
            var Tail=Bone.Tail+TailOffset+new Vector3(0f,GroundDeltaY,0f);
            if(this.GroundFeet){
                Head=Head with{Y=MathF.Max(0f,Head.Y)};
                Tail=Tail with{Y=MathF.Max(0f,Tail.Y)};
            }
            Result.Add(new DccViewportBoneOverlay(Bone.Name,Head,Tail,string.Equals(Bone.Name,this.ActiveBoneName,StringComparison.Ordinal)));
        }
        return Result;
    }

    public DccMeshData BuildCurrentMesh(){
        if(this.Mode==DccViewportEditMode.Curve3D&&this.CurvePoints.Count>=2){
            var LocalPoints=this.CurvePoints.Select(P=>P-this.AnchorOrigin).ToArray();
            return DccCurveTube.Sweep(LocalPoints,this.CurveRadius,RadialSegments:10);
        }
        var BaseSphere=DccSdfNode.Sphere(Vector3.Zero,0.65f);
        var Min=new Vector3(-1.2f,-1.2f,-1.2f);
        var Max=new Vector3(1.2f,1.2f,1.2f);
        var Sdf=this.SculptLayer.ApplyToSdf(BaseSphere,Min,Max);
        return DccSdfMesher.ToMesh(Sdf,Min,Max,Resolution:14);
    }

    public string BuildSummary()=>this.Mode switch{
        DccViewportEditMode.Sculpt=>$"3D ビューポート粘土スカルプト · ストローク {this.SculptLayer.Strokes.Count} 件 / モード {(this.SculptSubtract?"削る":"盛る")} / 半径 {this.SculptRadius:0.00}",
        DccViewportEditMode.Curve3D=>$"3D ビューポートカーブ編集 · 制御点 {this.CurvePoints.Count} 点 / 半径 {this.CurveRadius:0.00}（ドラッグで移動・空白クリックで追加）",
        DccViewportEditMode.BoneRig=>$"3D ビューポートボーン編集 · 17 ボーン / 選択 {(this.ActiveBoneName??"なし")} / 調整済 {this.BoneOffsets.Count} 箇所 / 足接地 {(this.GroundFeet?"ON":"OFF")}",
        _=>"通常ビューポート操作",
    };

    private int FindNearestCurvePoint(Vector3 RayOrigin,Vector3 RayDir,float MaxDistance){
        var BestIndex=-1;
        var BestDist=MaxDistance;
        for(var I=0;I<this.CurvePoints.Count;I++){
            var Dist=DistancePointToRay(this.CurvePoints[I],RayOrigin,RayDir);
            if(Dist<BestDist){
                BestDist=Dist;
                BestIndex=I;
            }
        }
        return BestIndex;
    }

    private static Vector3 NormalizeSafe(Vector3 V){
        var Len=V.Length();
        return Len>1e-6f?V/Len:Vector3.Zero;
    }

    private static float DistancePointToRay(Vector3 Point,Vector3 RayOrigin,Vector3 RayDir){
        var Offset=Point-RayOrigin;
        var Proj=MathF.Max(0f,Vector3.Dot(Offset,RayDir));
        var Closest=RayOrigin+RayDir*Proj;
        return Vector3.Distance(Point,Closest);
    }

    private static bool IntersectPlane(Vector3 RayOrigin,Vector3 RayDir,Vector3 PlanePoint,Vector3 PlaneNormal,out Vector3 Hit){
        var Denom=Vector3.Dot(RayDir,PlaneNormal);
        if(MathF.Abs(Denom)<1e-5f){
            Hit=PlanePoint;
            return false;
        }
        var T=Vector3.Dot(PlanePoint-RayOrigin,PlaneNormal)/Denom;
        if(T<=0.05f){
            Hit=PlanePoint;
            return false;
        }
        Hit=RayOrigin+RayDir*T;
        return true;
    }

    private static bool IntersectSphere(Vector3 RayOrigin,Vector3 RayDir,Vector3 Center,float Radius,out Vector3 Hit){
        var Oc=RayOrigin-Center;
        var B=Vector3.Dot(Oc,RayDir);
        var C=Vector3.Dot(Oc,Oc)-Radius*Radius;
        var Disc=B*B-C;
        if(Disc<0f){
            Hit=Center;
            return false;
        }
        var T=-B-MathF.Sqrt(Disc);
        if(T<=0.05f){T=-B+MathF.Sqrt(Disc);}
        if(T<=0.05f){
            Hit=Center;
            return false;
        }
        Hit=RayOrigin+RayDir*T;
        return true;
    }
}
