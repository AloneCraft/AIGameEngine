using System.Numerics;
using AIGameEngine.Content.Models;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Animation;
namespace AIGameEngine.Entities.Tests;
/// <summary>握り密着（腕 IK・5 指の距離場表面フィット・形状変更追従・非破壊差分・両手持ち）の検査。</summary>
public sealed class HandGraspSpec{
    /// <summary>テスト用の解析円柱表面（X 軸沿いの棒。半径と長さを動的変更可能）。</summary>
    private sealed class CylinderGraspSurface:IGraspSurface{
        public float Radius{get;set;}
        public float HalfLength{get;set;}
        public long GeometryRevision{get;set;}=1;
        public CylinderGraspSurface(float Radius,float HalfLength=0.25f){
            this.Radius=Radius;
            this.HalfLength=HalfLength;
        }
        public float SampleDistance(Vector3 LocalPoint){
            var Radial=new Vector2(LocalPoint.Y,LocalPoint.Z).Length()-this.Radius;
            var Axial=MathF.Abs(LocalPoint.X)-this.HalfLength;
            var Outside=new Vector2(MathF.Max(Radial,0f),MathF.Max(Axial,0f)).Length();
            var Inside=MathF.Min(MathF.Max(Radial,Axial),0f);
            return Outside+Inside;
        }
        public Vector3 AutoGripPoint()=>Vector3.Zero;
    }

    /// <summary>肩 → 肘 → 手首 → 5 本の指（X 方向に並び、+Z へ伸びて +X 軸正回転で -Y へ巻き込む）の片手テスト骨格。</summary>
    private static Skeleton HandSkeleton(string Suffix){
        List<string> Names=["root",$"upperarm_{Suffix}",$"lowerarm_{Suffix}",$"hand_{Suffix}"];
        List<int> Parents=[-1,0,1,2];
        List<ModelLocalTransform> Rest=[
            new(Vector3.Zero,Quaternion.Identity,Vector3.One),
            new(new(0f,1.3f,0f),Quaternion.Identity,Vector3.One),
            new(new(0f,-0.3f,0f),Quaternion.Identity,Vector3.One),
            new(new(0f,-0.3f,0f),Quaternion.Identity,Vector3.One),
        ];
        string[] Fingers=["thumb","index","middle","ring","pinky"];
        // X 方向に 5 本の指が並び、手のひら（手首）から +Z 方向へ伸びる
        float[] FingerOffsetsX=[0.03f,0.015f,0f,-0.015f,-0.03f];
        for(var F=0;F<Fingers.Length;F++){
            var Parent=3; // hand
            for(var Seg=1;Seg<=3;Seg++){
                Names.Add($"{Fingers[F]}_0{Seg}_{Suffix}");
                Parents.Add(Parent);
                var Offset=Seg==1
                    ?new Vector3(FingerOffsetsX[F],0.02f,0.04f)
                    :new Vector3(0f,0f,0.03f);
                Rest.Add(new(Offset,Quaternion.Identity,Vector3.One));
                Parent=Names.Count-1;
            }
        }
        return Skeleton.FromModel(
            new($"手_{Suffix}",[..Names],[..Parents],[..Rest],[..new byte[Names.Count]],Matrix4x4.Identity),
            new("皮",0,[..Enumerable.Range(0,Names.Count)],[..Enumerable.Repeat(Matrix4x4.Identity,Names.Count)],Matrix4x4.Identity));
    }

    private static JointPose[] CopyRest(Skeleton Skeleton){
        var Pose=new JointPose[Skeleton.JointCount];
        Skeleton.Rest.CopyTo(Pose);
        return Pose;
    }

    private static HandGrasp RightHandSettings()=>new(){
        Hand=GraspHand.Right,
        Weight=1f,
        BlendSeconds=0f,
        FingerRadiusScale=1f,
        UpperArm="upperarm_r",
        Forearm="lowerarm_r",
        HandJoint="hand_r",
        ThumbRoot="thumb_01_r",
        IndexRoot="index_01_r",
        MiddleRoot="middle_01_r",
        RingRoot="ring_01_r",
        PinkyRoot="pinky_01_r",
        FingerCurlAxis=Vector3.UnitX,
        ElbowBendHint=new(0f,0f,-1f),
    };

    private static HandGrasp LeftHandSettings()=>new(){
        Hand=GraspHand.Left,
        Weight=1f,
        BlendSeconds=0f,
        FingerRadiusScale=1f,
        UpperArm="upperarm_l",
        Forearm="lowerarm_l",
        HandJoint="hand_l",
        ThumbRoot="thumb_01_l",
        IndexRoot="index_01_l",
        MiddleRoot="middle_01_l",
        RingRoot="ring_01_l",
        PinkyRoot="pinky_01_l",
        FingerCurlAxis=Vector3.UnitX,
        ElbowBendHint=new(0f,0f,-1f),
    };

    /// <summary>X 軸に長い閉じた箱メッシュから MeshDistanceField を生成する。</summary>
    private static MeshDistanceField BuildBoxField(float HalfX,float HalfY,float HalfZ){
        Vector3[] V=[
            new(-HalfX,-HalfY,-HalfZ),new(HalfX,-HalfY,-HalfZ),new(HalfX,HalfY,-HalfZ),new(-HalfX,HalfY,-HalfZ),
            new(-HalfX,-HalfY,HalfZ),new(HalfX,-HalfY,HalfZ),new(HalfX,HalfY,HalfZ),new(-HalfX,HalfY,HalfZ),
        ];
        uint[] I=[
            0,2,1, 0,3,2,
            4,5,6, 4,6,7,
            0,1,5, 0,5,4,
            2,3,7, 2,7,6,
            0,4,7, 0,7,3,
            1,2,6, 1,6,5,
        ];
        var Field=MeshDistanceFieldBuilder.Build(V,I,MaximumResolution:24);
        Assert.NotNull(Field);
        return Field!;
    }

    [Fact]
    public void FitsThinAndThickCylindersWithoutPenetration(){
        var Skeleton=HandSkeleton("r");
        var Settings=RightHandSettings();
        var Grasp=new HandGraspPose(Skeleton,Settings);
        var Model=new Matrix4x4[Skeleton.JointCount];
        var ObjectPose=Matrix4x4.CreateTranslation(new Vector3(0f,1.0f,0.35f));

        // 細い棒（半径 1.2 cm）
        var ThinSurface=new CylinderGraspSurface(Radius:0.012f);
        var Anchor=new GraspAnchor{
            AnchorMode=GraspAnchorMode.Manual,
            LocalOffset=new(LogicalScalar.Zero,LogicalScalar.FromSingle(0.03f),LogicalScalar.FromSingle(-0.06f)),
        };
        var PoseThin=CopyRest(Skeleton);
        Grasp.Solve(PoseThin,Model,Settings,Anchor,ThinSurface,ObjectPose,1f/60f);
        var DiagThin=Grasp.Diagnostics;
        Assert.True(DiagThin.MaxPenetrationMeters<0.002f,$"Thin penetration {DiagThin.MaxPenetrationMeters:F4} m");
        Assert.True(DiagThin.MaxGapMeters<0.004f,$"Thin gap {DiagThin.MaxGapMeters:F4} m");
        Assert.True(DiagThin.AverageCurlRadians>0.15f,$"Thin curl too small: {DiagThin.AverageCurlRadians:F3}");

        // 太い棒（半径 3.2 cm）：細い棒より指が浅く曲がり、貫通せずに密着する
        var ThickSurface=new CylinderGraspSurface(Radius:0.032f){GeometryRevision=2};
        var PoseThick=CopyRest(Skeleton);
        Grasp.Solve(PoseThick,Model,Settings,Anchor,ThickSurface,ObjectPose,1f/60f);
        var DiagThick=Grasp.Diagnostics;
        Assert.True(DiagThick.MaxPenetrationMeters<0.002f,$"Thick penetration {DiagThick.MaxPenetrationMeters:F4} m");
        Assert.True(DiagThick.MaxGapMeters<0.004f,$"Thick gap {DiagThick.MaxGapMeters:F4} m");
        Assert.True(DiagThick.AverageCurlRadians<DiagThin.AverageCurlRadians-0.05f,
            $"Expected thick cylinder curl ({DiagThick.AverageCurlRadians:F3}) < thin ({DiagThin.AverageCurlRadians:F3})");
    }

    [Fact]
    public void FitsRealMeshDistanceFieldSurface(){
        var Skeleton=HandSkeleton("r");
        var Settings=RightHandSettings();
        var Grasp=new HandGraspPose(Skeleton,Settings);
        var Model=new Matrix4x4[Skeleton.JointCount];
        var BoxField=BuildBoxField(0.12f,0.022f,0.022f);
        var Surface=new DistanceFieldGraspSurface(BoxField,GeometryRevision:7);
        var Anchor=new GraspAnchor{
            AnchorMode=GraspAnchorMode.Auto,
            LocalOffset=new(LogicalScalar.Zero,LogicalScalar.FromSingle(0.03f),LogicalScalar.FromSingle(-0.06f)),
        };
        var ObjectPose=Matrix4x4.CreateTranslation(new Vector3(0f,1.0f,0.35f));
        var Pose=CopyRest(Skeleton);

        Grasp.Solve(Pose,Model,Settings,Anchor,Surface,ObjectPose,1f/60f);
        var Diag=Grasp.Diagnostics;
        Assert.Equal(7,Diag.GeometryRevision);
        Assert.True(Diag.MaxPenetrationMeters<0.003f,$"MDF penetration {Diag.MaxPenetrationMeters:F4} m");
        Assert.True(Diag.MaxGapMeters<0.005f,$"MDF gap {Diag.MaxGapMeters:F4} m");
        Assert.True(Diag.AverageCurlRadians>0.10f,$"Expected fingers to curl onto box, got {Diag.AverageCurlRadians:F3}");
    }

    [Fact]
    public void FollowsGeometryRevisionChangeAutomatically(){
        var Skeleton=HandSkeleton("r");
        var Settings=RightHandSettings();
        var Grasp=new HandGraspPose(Skeleton,Settings);
        var Model=new Matrix4x4[Skeleton.JointCount];
        var Surface=new CylinderGraspSurface(Radius:0.015f){GeometryRevision=1};
        var Anchor=new GraspAnchor{
            AnchorMode=GraspAnchorMode.Manual,
            LocalOffset=new(LogicalScalar.Zero,LogicalScalar.FromSingle(0.03f),LogicalScalar.FromSingle(-0.06f)),
        };
        var ObjectPose=Matrix4x4.CreateTranslation(new Vector3(0f,1.0f,0.35f));

        var Pose1=CopyRest(Skeleton);
        Grasp.Solve(Pose1,Model,Settings,Anchor,Surface,ObjectPose,1f/60f);
        var Curl1=Grasp.Diagnostics.AverageCurlRadians;
        Assert.Equal(1,Grasp.Diagnostics.GeometryRevision);

        // ユーザーが物体の太さを 2 倍へ変更し、GeometryRevision を進める
        Surface.Radius=0.032f;
        Surface.GeometryRevision=2;
        var Pose2=CopyRest(Skeleton);
        Grasp.Solve(Pose2,Model,Settings,Anchor,Surface,ObjectPose,1f/60f);
        var Diag2=Grasp.Diagnostics;
        Assert.Equal(2,Diag2.GeometryRevision);
        Assert.True(Diag2.MaxPenetrationMeters<0.002f,$"Penetration after resize {Diag2.MaxPenetrationMeters:F4} m");
        Assert.True(Diag2.AverageCurlRadians<Curl1-0.05f,$"Expected fingers to open for wider object ({Curl1:F3} -> {Diag2.AverageCurlRadians:F3})");
    }

    [Fact]
    public void PreservesNonDestructiveFingerBiasAcrossShapeChanges(){
        var Skeleton=HandSkeleton("r");
        var BaseSettings=RightHandSettings();
        var BiasedSettings=BaseSettings with{FingerBias=new FingerPoseBias(Index:-0.25f)};
        var GraspBase=new HandGraspPose(Skeleton,BaseSettings);
        var GraspBiased=new HandGraspPose(Skeleton,BiasedSettings);
        var Model=new Matrix4x4[Skeleton.JointCount];
        var Surface=new CylinderGraspSurface(Radius:0.015f){GeometryRevision=1};
        var Anchor=new GraspAnchor{
            AnchorMode=GraspAnchorMode.Manual,
            LocalOffset=new(LogicalScalar.Zero,LogicalScalar.FromSingle(0.03f),LogicalScalar.FromSingle(-0.06f)),
        };
        var ObjectPose=Matrix4x4.CreateTranslation(new Vector3(0f,1.0f,0.35f));

        // 形状変更後も、人差し指の非破壊差分 (-0.25 rad 開く) がベースに対して維持される
        Surface.Radius=0.024f;
        Surface.GeometryRevision=2;
        GraspBase.Solve(CopyRest(Skeleton),Model,BaseSettings,Anchor,Surface,ObjectPose,1f/60f);
        GraspBiased.Solve(CopyRest(Skeleton),Model,BiasedSettings,Anchor,Surface,ObjectPose,1f/60f);

        Assert.True(GraspBiased.Diagnostics.IndexCurlRadians<GraspBase.Diagnostics.IndexCurlRadians-0.15f,
            $"Expected index finger bias to reduce curl ({GraspBase.Diagnostics.IndexCurlRadians:F3} -> {GraspBiased.Diagnostics.IndexCurlRadians:F3})");
    }

    [Fact]
    public void ReachesAnchorWithArmIkAndBlendsSmoothly(){
        var Skeleton=HandSkeleton("r");
        var Settings=RightHandSettings() with{Weight=1f,BlendSeconds=0.1f};
        var Grasp=new HandGraspPose(Skeleton,Settings);
        var Model=new Matrix4x4[Skeleton.JointCount];
        var Surface=new CylinderGraspSurface(Radius:0.02f);
        var Anchor=new GraspAnchor{
            AnchorMode=GraspAnchorMode.Manual,
            LocalOffset=new(LogicalScalar.Zero,LogicalScalar.FromSingle(0.03f),LogicalScalar.FromSingle(-0.06f)),
        };
        var ObjectPose=Matrix4x4.CreateTranslation(new Vector3(0f,1.0f,0.35f));

        // 途中フレーム（0.05 秒）では中間ウェイトで補間中
        Grasp.Solve(CopyRest(Skeleton),Model,Settings,Anchor,Surface,ObjectPose,0.05f);
        Assert.InRange(Grasp.CurrentWeight,0.35f,0.65f);

        // さらに 0.1 秒後には Weight=1 に到達し、手首誤差 2 mm 未満
        Grasp.Solve(CopyRest(Skeleton),Model,Settings,Anchor,Surface,ObjectPose,0.10f);
        Assert.True(Grasp.CurrentWeight>=0.99f);
        Assert.True(Grasp.Diagnostics.WristErrorMeters<0.002f,$"Wrist error {Grasp.Diagnostics.WristErrorMeters:F4} m");
    }

    [Fact]
    public void SupportsTwoHandedGraspWithPrimaryAndSubAnchors(){
        var RightSkel=HandSkeleton("r");
        var LeftSkel=HandSkeleton("l");
        var RightSettings=RightHandSettings();
        var LeftSettings=LeftHandSettings();
        var RightGrasp=new HandGraspPose(RightSkel,RightSettings);
        var LeftGrasp=new HandGraspPose(LeftSkel,LeftSettings);
        var ModelR=new Matrix4x4[RightSkel.JointCount];
        var ModelL=new Matrix4x4[LeftSkel.JointCount];

        var LongStaff=new CylinderGraspSurface(Radius:0.02f,HalfLength:0.4f);
        var Primary=new GraspAnchor{
            Name="Primary",
            AllowedHand=GraspHand.Right,
            AnchorMode=GraspAnchorMode.Manual,
            LocalOffset=new(LogicalScalar.FromSingle(0.10f),LogicalScalar.FromSingle(0.03f),LogicalScalar.FromSingle(-0.06f)),
        };
        var Sub=new GraspAnchor{
            Name="Sub",
            AllowedHand=GraspHand.Left,
            AnchorMode=GraspAnchorMode.Manual,
            LocalOffset=new(LogicalScalar.FromSingle(-0.10f),LogicalScalar.FromSingle(0.03f),LogicalScalar.FromSingle(-0.06f)),
        };
        var ObjectPose=Matrix4x4.CreateTranslation(new Vector3(0f,1.0f,0.35f));

        RightGrasp.Solve(CopyRest(RightSkel),ModelR,RightSettings,Primary,LongStaff,ObjectPose,1f/60f);
        LeftGrasp.Solve(CopyRest(LeftSkel),ModelL,LeftSettings,Sub,LongStaff,ObjectPose,1f/60f);

        Assert.True(RightGrasp.Diagnostics.WristErrorMeters<0.002f);
        Assert.True(LeftGrasp.Diagnostics.WristErrorMeters<0.002f);
        Assert.True(RightGrasp.Diagnostics.MaxPenetrationMeters<0.002f);
        Assert.True(LeftGrasp.Diagnostics.MaxPenetrationMeters<0.002f);
    }
}
