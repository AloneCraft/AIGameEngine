using System.Numerics;
using AIGameEngine.Content.Models;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Animation;
namespace AIGameEngine.Entities.Tests;
/// <summary>足滑り防止（フットロッキング・動く床追従・地面法線傾き・遠方論理座標・歩幅伸縮・手動上書き・つま先ロール）の検査。</summary>
public sealed class FootLockingSpec{
    /// <summary>pelvis → thigh_l → calf_l → foot_l → ball_l、および右脚の最小骨格。股関節高さ 1.0 m、大腿 0.5 m、下腿 0.5 m。</summary>
    private static Skeleton Biped(){
        string[] Names=["pelvis","thigh_l","calf_l","foot_l","ball_l","thigh_r","calf_r","foot_r","ball_r"];
        int[] Parents=[-1,0,1,2,3,0,5,6,7];
        ModelLocalTransform[] Rest=[
            new(new(0f,1.0f,0f),Quaternion.Identity,Vector3.One),
            new(new(-0.15f,0f,0f),Quaternion.Identity,Vector3.One),
            new(new(0f,-0.5f,0f),Quaternion.Identity,Vector3.One),
            new(new(0f,-0.5f,0f),Quaternion.Identity,Vector3.One),
            new(new(0f,0f,0.15f),Quaternion.Identity,Vector3.One),
            new(new(0.15f,0f,0f),Quaternion.Identity,Vector3.One),
            new(new(0f,-0.5f,0f),Quaternion.Identity,Vector3.One),
            new(new(0f,-0.5f,0f),Quaternion.Identity,Vector3.One),
            new(new(0f,0f,0.15f),Quaternion.Identity,Vector3.One),
        ];
        return Skeleton.FromModel(
            new("人型",[..Names],[..Parents],[..Rest],[..new byte[Names.Length]],Matrix4x4.Identity),
            new("皮",0,[0,1,2,3,4,5,6,7,8],[..Enumerable.Repeat(Matrix4x4.Identity,Names.Length)],Matrix4x4.Identity));
    }

    private static JointPose[] CopyRest(Skeleton Skeleton){
        var Pose=new JointPose[Skeleton.JointCount];
        Skeleton.Rest.CopyTo(Pose);
        return Pose;
    }

    private static Vector3 ToWorld(Logical.Vector3 CharPos,LogicalQuaternion CharRot,Vector3 ModelPos){
        var World=ToWorldLogical(CharPos,CharRot,ModelPos);
        Assert.True(World.TryToSingle(out Vector3 Result));
        return Result;
    }

    private static Logical.Vector3 ToWorldLogical(Logical.Vector3 CharPos,LogicalQuaternion CharRot,Vector3 ModelPos){
        var P=new Logical.Vector3(
            LogicalScalar.FromSingle(ModelPos.X),
            LogicalScalar.FromSingle(ModelPos.Y),
            LogicalScalar.FromSingle(ModelPos.Z));
        CharRot.TryRotate(P,out var Rotated);
        return CharPos+Rotated;
    }

    [Fact]
    public void LocksPlantedFootOnFlatGround(){
        var Skeleton=Biped();
        var Settings=new FootIk{
            LockEnabled=true,
            PlantSource=FootPlantSource.Auto,
            PlantSpeedThreshold=0.4f,
            PlantHeightThreshold=0.06f,
            InterpolationSpeed=100f,
            ReleaseBlendSeconds=0.1f,
            StrideWarpStrength=0f,
        };
        var Ik=new FootIkPose(Skeleton,Settings);
        var Model=new Matrix4x4[Skeleton.JointCount];
        var Scratch=new Matrix4x4[Skeleton.JointCount];
        var FootIndex=Skeleton.IndexOf("foot_l");

        // キャラが 0 -> 0.20 m 前進する間、左足は接地（高さ 0、モデル空間でわずかに滑るアニメ）
        var Ground=new FootGroundSample(0f,Vector3.UnitY);
        var CharPos0=Logical.Vector3.Zero;
        var Pose0=CopyRest(Skeleton);
        Skeleton.ComputeModel(Pose0,Model);
        Ik.UpdateGrounding(1f/60f,true,Model,CharPos0,LogicalQuaternion.Identity,Ground,Ground,Tick:0);
        Ik.Apply(Pose0,Scratch);
        Skeleton.ComputeModel(Pose0,Model);
        var InitialLeftWorld=ToWorld(CharPos0,LogicalQuaternion.Identity,Model[FootIndex].Translation);

        Assert.True(Ik.Diagnostics.LeftLocked);

        // 5 フレーム前進（合計 0.15 m 前進）しても、左足のワールド水平位置が固定され続ける
        for(var Step=1;Step<=5;Step++){
            var CharPos=new Logical.Vector3(LogicalScalar.Zero,LogicalScalar.Zero,LogicalScalar.FromSingle(Step*0.03f));
            var Pose=CopyRest(Skeleton);
            Skeleton.ComputeModel(Pose,Model);
            Ik.UpdateGrounding(1f/60f,true,Model,CharPos,LogicalQuaternion.Identity,Ground,Ground,Tick:Step);
            Ik.Apply(Pose,Scratch);
            Skeleton.ComputeModel(Pose,Model);
            var CurrentLeftWorld=ToWorld(CharPos,LogicalQuaternion.Identity,Model[FootIndex].Translation);
            var HorizontalSlip=new Vector2(CurrentLeftWorld.X-InitialLeftWorld.X,CurrentLeftWorld.Z-InitialLeftWorld.Z).Length();
            Assert.True(HorizontalSlip<0.002f,$"Step {Step}: left foot slipped {HorizontalSlip:F4} m");
        }
    }

    [Fact]
    public void FollowsMovingPlatformWithoutSlip(){
        var Skeleton=Biped();
        var Settings=new FootIk{
            LockEnabled=true,
            PlantSource=FootPlantSource.Auto,
            InterpolationSpeed=100f,
            StrideWarpStrength=0f,
        };
        var Ik=new FootIkPose(Skeleton,Settings);
        var Model=new Matrix4x4[Skeleton.JointCount];
        var Scratch=new Matrix4x4[Skeleton.JointCount];
        var FootIndex=Skeleton.IndexOf("foot_l");
        var Platform=new Entity(42,1);

        // フレーム 0: 床 (0,0,0)、キャラ (0,0,0) で接地ロック
        var PlatPos0=Logical.Vector3.Zero;
        var PlatRot0=LogicalQuaternion.Identity;
        var Ground0=new FootGroundSample(0f,Vector3.UnitY,Platform,PlatPos0,PlatRot0);
        var Pose0=CopyRest(Skeleton);
        Skeleton.ComputeModel(Pose0,Model);
        Ik.UpdateGrounding(1f/60f,true,Model,Logical.Vector3.Zero,LogicalQuaternion.Identity,Ground0,Ground0,Tick:0);
        Ik.Apply(Pose0,Scratch);
        Skeleton.ComputeModel(Pose0,Model);
        var FootLocalOnPlatform0=Model[FootIndex].Translation;

        // フレーム 1: 床が +0.20 m (R 方向) に移動し、キャラも +0.10 m ずれた状態
        var PlatPos1=new Logical.Vector3(LogicalScalar.FromSingle(0.20f),LogicalScalar.Zero,LogicalScalar.Zero);
        var CharPos1=new Logical.Vector3(LogicalScalar.FromSingle(0.10f),LogicalScalar.Zero,LogicalScalar.Zero);
        var Ground1=new FootGroundSample(0f,Vector3.UnitY,Platform,PlatPos1,PlatRot0);
        var Pose1=CopyRest(Skeleton);
        Skeleton.ComputeModel(Pose1,Model);
        Ik.UpdateGrounding(1f/60f,true,Model,CharPos1,LogicalQuaternion.Identity,Ground1,Ground1,Tick:1);
        Ik.Apply(Pose1,Scratch);
        Skeleton.ComputeModel(Pose1,Model);
        var FootWorld1=ToWorld(CharPos1,LogicalQuaternion.Identity,Model[FootIndex].Translation);
        var ExpectedWorld1=new Vector3(FootLocalOnPlatform0.X+0.20f,FootLocalOnPlatform0.Y,FootLocalOnPlatform0.Z);
        var Slip=Vector3.Distance(FootWorld1,ExpectedWorld1);
        Assert.True(Slip<0.002f,$"Moving platform slip {Slip:F4} m");
    }

    [Fact]
    public void AlignsAnkleToSlopeNormalAndClampsMaxSlope(){
        var Skeleton=Biped();
        var Settings=new FootIk{
            LockEnabled=false,
            AlignToGroundNormal=true,
            MaxAnkleSlopeRadians=0.5f,
            InterpolationSpeed=100f,
            StrideWarpStrength=0f,
        };
        var Ik=new FootIkPose(Skeleton,Settings);
        var Model=new Matrix4x4[Skeleton.JointCount];
        var Scratch=new Matrix4x4[Skeleton.JointCount];
        var FootIndex=Skeleton.IndexOf("foot_l");

        // 20 度の坂道（Z 方向に上り）
        var Angle20=20f*MathF.PI/180f;
        var SlopeNormal=Vector3.Normalize(new Vector3(0f,MathF.Cos(Angle20),-MathF.Sin(Angle20)));
        var Ground20=new FootGroundSample(0f,SlopeNormal);
        var Pose=CopyRest(Skeleton);
        Skeleton.ComputeModel(Pose,Model);
        Ik.UpdateGrounding(0.1f,true,Model,Logical.Vector3.Zero,LogicalQuaternion.Identity,Ground20,Ground20,Tick:0);
        Ik.Apply(Pose,Scratch);
        Skeleton.ComputeModel(Pose,Model);

        var FootUp=Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY,Model[FootIndex]));
        var ErrorRad=MathF.Acos(Math.Clamp(Vector3.Dot(FootUp,SlopeNormal),-1f,1f));
        Assert.True(ErrorRad<0.02f,$"Ankle slope error {ErrorRad:F4} rad");

        // 70 度の急斜面では MaxAnkleSlopeRadians (0.5 rad) 以下にクランプされる
        var Angle70=70f*MathF.PI/180f;
        var SteepNormal=Vector3.Normalize(new Vector3(0f,MathF.Cos(Angle70),-MathF.Sin(Angle70)));
        var Ground70=new FootGroundSample(0f,SteepNormal);
        var PoseSteep=CopyRest(Skeleton);
        Skeleton.ComputeModel(PoseSteep,Model);
        Ik.UpdateGrounding(0.1f,true,Model,Logical.Vector3.Zero,LogicalQuaternion.Identity,Ground70,Ground70,Tick:1);
        Ik.Apply(PoseSteep,Scratch);
        Skeleton.ComputeModel(PoseSteep,Model);
        var SteepUp=Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY,Model[FootIndex]));
        var TiltFromVertical=MathF.Acos(Math.Clamp(Vector3.Dot(SteepUp,Vector3.UnitY),-1f,1f));
        Assert.True(TiltFromVertical<=Settings.MaxAnkleSlopeRadians+0.02f,$"Ankle tilted {TiltFromVertical:F4} rad > max {Settings.MaxAnkleSlopeRadians}");
    }

    [Fact]
    public void PreservesPrecisionAtFarLogicalCoordinates(){
        var Skeleton=Biped();
        var Settings=new FootIk{
            LockEnabled=true,
            InterpolationSpeed=100f,
            StrideWarpStrength=0f,
        };
        var Ik=new FootIkPose(Skeleton,Settings);
        var Model=new Matrix4x4[Skeleton.JointCount];
        var Scratch=new Matrix4x4[Skeleton.JointCount];
        var FootIndex=Skeleton.IndexOf("foot_l");
        var Ground=new FootGroundSample(0f,Vector3.UnitY);

        // 100 km 先の遠方座標
        var BaseR=LogicalScalar.FromInt64(100_000);
        var CharPos0=new Logical.Vector3(BaseR,LogicalScalar.Zero,BaseR);
        var Pose0=CopyRest(Skeleton);
        Skeleton.ComputeModel(Pose0,Model);
        Ik.UpdateGrounding(1f/60f,true,Model,CharPos0,LogicalQuaternion.Identity,Ground,Ground,Tick:0);
        Ik.Apply(Pose0,Scratch);
        Skeleton.ComputeModel(Pose0,Model);
        var InitialWorld=ToWorldLogical(CharPos0,LogicalQuaternion.Identity,Model[FootIndex].Translation);

        var CharPos1=new Logical.Vector3(BaseR,LogicalScalar.Zero,BaseR+LogicalScalar.FromSingle(0.08f));
        var Pose1=CopyRest(Skeleton);
        Skeleton.ComputeModel(Pose1,Model);
        Ik.UpdateGrounding(1f/60f,true,Model,CharPos1,LogicalQuaternion.Identity,Ground,Ground,Tick:1);
        Ik.Apply(Pose1,Scratch);
        Skeleton.ComputeModel(Pose1,Model);
        var NextWorld=ToWorldLogical(CharPos1,LogicalQuaternion.Identity,Model[FootIndex].Translation);

        var Diff=NextWorld-InitialWorld;
        Assert.True(Diff.TryToSingle(out Vector3 DiffSingle));
        var Slip=new Vector2(DiffSingle.X,DiffSingle.Z).Length();
        Assert.True(Slip<0.002f,$"Far coordinate slip {Slip:F5} m");
    }

    [Fact]
    public void WarpsStrideProportionalToSpeed(){
        var Skeleton=Biped();
        var Settings=new FootIk{
            LockEnabled=false,
            AlignToGroundNormal=false,
            StrideWarpStrength=1.0f,
            InterpolationSpeed=100f,
        };
        var Ik=new FootIkPose(Skeleton,Settings);
        var Model=new Matrix4x4[Skeleton.JointCount];
        var Scratch=new Matrix4x4[Skeleton.JointCount];
        var FootIndex=Skeleton.IndexOf("foot_l");

        // 左脚を前に 0.25 m 踏み出した姿勢
        var BasePose=CopyRest(Skeleton);
        BasePose[Skeleton.IndexOf("thigh_l")].Rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitX,-0.35f);
        Skeleton.ComputeModel(BasePose,Model);
        var UnwarpedZ=Model[FootIndex].Translation.Z;

        var Ground=new FootGroundSample(0f,Vector3.UnitY);
        Ik.UpdateGrounding(0.1f,true,Model,Logical.Vector3.Zero,LogicalQuaternion.Identity,Ground,Ground,Tick:0,StrideWarpRatio:1.4f);
        Ik.Apply(BasePose,Scratch);
        Skeleton.ComputeModel(BasePose,Model);
        var WarpedZ=Model[FootIndex].Translation.Z;

        Assert.True(MathF.Abs(WarpedZ)>MathF.Abs(UnwarpedZ)*1.15f,$"Expected stride warp to extend foot Z ({UnwarpedZ:F3} -> {WarpedZ:F3})");
    }

    [Fact]
    public void AppliesManualOverrideAndDynamicSettingChanges(){
        var Skeleton=Biped();
        var Settings=new FootIk{
            LockEnabled=true,
            PlantSource=FootPlantSource.Auto,
            InterpolationSpeed=100f,
            StrideWarpStrength=0f,
        };
        var Ik=new FootIkPose(Skeleton,Settings);
        var Model=new Matrix4x4[Skeleton.JointCount];
        var Ground=new FootGroundSample(0f,Vector3.UnitY);
        var Pose=CopyRest(Skeleton);
        Skeleton.ComputeModel(Pose,Model);

        // 手動上書きで左足を強制解除（Planted=false）
        ReadOnlySpan<FootPlantOverride> ForceRelease=[new FootPlantOverride(0,10,FootIkPose.Left,false)];
        Ik.UpdateGrounding(1f/60f,true,Model,Logical.Vector3.Zero,LogicalQuaternion.Identity,Ground,Ground,Tick:2,Overrides:ForceRelease);
        Assert.False(Ik.Diagnostics.LeftLocked);
        Assert.True(Ik.Diagnostics.RightLocked);

        // ユーザーがインスペクタで LockEnabled=false に変えると即時追従して右足も解除される
        Settings.LockEnabled=false;
        Ik.ConfigureGrounding(Settings);
        Ik.UpdateGrounding(1f/60f,true,Model,Logical.Vector3.Zero,LogicalQuaternion.Identity,Ground,Ground,Tick:3);
        Assert.False(Ik.Diagnostics.RightLocked);
    }

    [Fact]
    public void AppliesToeRollOnRelease(){
        var Skeleton=Biped();
        var Settings=new FootIk{
            LockEnabled=true,
            ToeRollEnabled=true,
            ReleaseBlendSeconds=0.1f,
            InterpolationSpeed=100f,
            StrideWarpStrength=0f,
        };
        var Ik=new FootIkPose(Skeleton,Settings);
        var Model=new Matrix4x4[Skeleton.JointCount];
        var Scratch=new Matrix4x4[Skeleton.JointCount];
        var BallIndex=Skeleton.IndexOf("ball_l");
        var Ground=new FootGroundSample(0f,Vector3.UnitY);

        // Tick 0: 左足接地ロック
        var Pose0=CopyRest(Skeleton);
        Skeleton.ComputeModel(Pose0,Model);
        Ik.UpdateGrounding(1f/60f,true,Model,Logical.Vector3.Zero,LogicalQuaternion.Identity,Ground,Ground,Tick:0);
        Ik.Apply(Pose0,Scratch);

        // Tick 1: 手動上書きでロック解除直後（リリース遷移中）にボールジョイントが回転する
        var Pose1=CopyRest(Skeleton);
        Skeleton.ComputeModel(Pose1,Model);
        ReadOnlySpan<FootPlantOverride> Release=[new FootPlantOverride(1,5,FootIkPose.Left,false)];
        Ik.UpdateGrounding(0.03f,true,Model,new Logical.Vector3(LogicalScalar.Zero,LogicalScalar.Zero,LogicalScalar.FromSingle(0.08f)),LogicalQuaternion.Identity,Ground,Ground,Tick:1,Overrides:Release);
        Ik.Apply(Pose1,Scratch);

        var BallRotationAngle=2f*MathF.Acos(Math.Clamp(MathF.Abs(Pose1[BallIndex].Rotation.W),0f,1f));
        Assert.True(BallRotationAngle>0.03f,$"Expected toe roll angle > 0.03 rad, got {BallRotationAngle:F4}");
    }
}
