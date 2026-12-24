using System.Numerics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Runtime.Animation;
/// <summary>
/// 体を物理で動かす（ラグドール）。<see cref="SkeletalMesh"/> と同じ Entity に付ける。<see cref="Active"/> の間、関節ごとに剛体を作って球の関節でつなぎ、
/// その動きを姿勢に写す。<see cref="Strength"/> を上げると、物理で押されながら動きを追いかける（物理アニメ）。
/// Entity 自身の場所は動かない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,9)]
public struct Ragdoll() {
    public bool Active=false;
    /// <summary>物理で動かし始める関節。空なら体の全部。<c>spine</c> なら上半身だけになり、その関節自身は動きに付いたままになる。</summary>
    public string Root="";
    /// <summary>動きを追いかける強さ（0～1）。0 なら力が抜けた体。</summary>
    public LogicalScalar Strength=LogicalScalar.Zero;
    /// <summary>体全体の重さ（kg）。</summary>
    public LogicalScalar Mass=LogicalScalar.FromInt64(60);
    /// <summary>骨の太さ（骨の長さに対する割合）。</summary>
    public float Thickness=0.22f;
    /// <summary>関節が開ける角度。</summary>
    [Angle(AngleUnit.Radians)]public LogicalScalar SwingLimit=LogicalScalar.ParseInvariant("0.9");
    /// <summary>体どうしはぶつけず、この層の物として扱う。</summary>
    public PhysicsLayer Layer=new(30);
    /// <summary>物理から動きへ戻る時間（秒）。</summary>
    public float BlendSeconds=0.5f;
}
public struct RagdollRuntime:IRuntimeComponent<Ragdoll> {
    internal RagdollBones?Bones;
    /// <summary>動きが決めた、物理を当てる前の関節の行列。</summary>
    internal Matrix4x4[]?Animated;
    internal PoseFade?Fade;
    internal JointPose[]?Blended;
    /// <summary>剛体が動いているか。</summary>
    public bool Simulating;
}
/// <summary>ラグドールの骨 1 本の剛体。</summary>
public struct RagdollBody {
    public Entity Owner;
    /// <summary><see cref="RagdollBones"/> の番号。</summary>
    public int Bone;
}
/// <summary>どの関節にどんな剛体を付けるか。骨格の形から決める。</summary>
internal sealed class RagdollBones {
    internal readonly record struct Bone(int Joint,int Parent,Vector3 Centre,Quaternion Turn,float Radius,float HalfHeight);
    internal readonly List<Bone>Items=[];
    internal readonly Entity[]Bodies;
    /// <summary>剛体を作らない骨の長さ（m）。</summary>
    private const float ShortBone=0.09f;
    /// <summary>重さの割合。体積のままだと足先が体の数百分の 1 になり、足だけで体を支えられない。平均との差を、この倍率までに収める。</summary>
    private const float MassSpread=2.5f;
    internal readonly float[]Shares;
    /// <summary>剛体から見た、関節の行列。</summary>
    internal readonly Matrix4x4[]JointInBody;
    internal readonly int Root;
    internal RagdollBones(Skeleton Skeleton,string?RootName,float Thickness){
        var Model=new Matrix4x4[Skeleton.JointCount];
        Skeleton.ComputeModel(Skeleton.Rest,Model);
        this.Root=string.IsNullOrEmpty(RootName)?-1:Skeleton.IndexOf(RootName);
        if(this.Root<0&&!string.IsNullOrEmpty(RootName)){ throw new InvalidDataException($"The skeleton has no joint '{RootName}'."); }
        var BoneOf=new int[Skeleton.JointCount];
        Array.Fill(BoneOf,-1);
        foreach(var Joint in Skeleton.ParentsFirstOrder){
            var Parent=Skeleton.ParentOf(Joint);
            // 骨格のいちばん上（足元の基準点）は体ではない。
            if(Parent<0){ continue; }
            var ParentBone=BoneOf[Parent];
            if(this.Root>=0&&Joint!=this.Root&&ParentBone<0){ continue; }
            // 子が 1 つなら子まで、枝分かれするならいちばん遠い子へ、先端なら親の骨の続きへ伸びる骨とみなす。
            var From=Model[Joint].Translation;
            var To=Vector3.Zero;
            var Children=0;
            var Longest=0f;
            for(var Child=0;Child<Skeleton.JointCount;Child++){
                if(Skeleton.ParentOf(Child)!=Joint){ continue; }
                Children++;
                var Length2=Vector3.Distance(From,Model[Child].Translation);
                if(Length2>Longest){ Longest=Length2;To=Model[Child].Translation; }
            }
            if(Children==0){
                var Before=From-Model[Parent].Translation;
                To=From+(Before.LengthSquared()>1e-8f?Before*0.6f:Vector3.UnitY*0.1f);
            }
            var Along=To-From;
            var Length=Along.Length();
            // 短い骨（つま先や指など）は、親の骨にまとめる。
            if(Length<ShortBone&&ParentBone>=0){ BoneOf[Joint]=ParentBone;continue; }
            var Radius=Math.Clamp(Length*Thickness*(Children>1?1.6f:1f),0.02f,Length*0.5f);
            var Turn=TwoBoneIk.ToQuaternion(TwoBoneIk.FromTo(Vector3.UnitY,Along/Length));
            BoneOf[Joint]=this.Items.Count;
            this.Items.Add(new(Joint,ParentBone,(From+To)*0.5f,Turn,Radius,MathF.Max(Length*0.5f-Radius,0.005f)));
        }
        this.Bodies=new Entity[this.Items.Count];
        this.Shares=new float[this.Items.Count];
        var Volume=0f;
        foreach(var Item in this.Items){ Volume+=VolumeOf(Item); }
        var Total=0f;
        for(var Index=0;Index<this.Items.Count;Index++){ Total+=this.Shares[Index]=Math.Clamp(VolumeOf(this.Items[Index])/Volume*this.Items.Count,1f/MassSpread,MassSpread); }
        for(var Index=0;Index<this.Items.Count;Index++){ this.Shares[Index]/=Total; }
        this.JointInBody=new Matrix4x4[this.Items.Count];
        for(var Index=0;Index<this.Items.Count;Index++){
            var Item=this.Items[Index];
            Matrix4x4.Invert(Matrix4x4.CreateFromQuaternion(Item.Turn)*Matrix4x4.CreateTranslation(Item.Centre),out var Inverse);
            this.JointInBody[Index]=TwoBoneIk.RotationOf(Model[Item.Joint])*Matrix4x4.CreateTranslation(Model[Item.Joint].Translation)*Inverse;
        }
    }
    internal bool AnyAlive(in Entities.World World){
        foreach(var Body in this.Bodies){
            if(World.IsAlive(Body)){ return true; }
        }
        return false;
    }
    private static float VolumeOf(in Bone Item)=>Item.Radius*Item.Radius*(Item.HalfHeight*2f+Item.Radius*1.333f);
    /// <summary>関節の行列から、剛体の置き方（モデルの座標）を求める。</summary>
    internal Matrix4x4 BodyPlace(int Index,ReadOnlySpan<Matrix4x4>Model){
        var Joint=Model[this.Items[Index].Joint];
        Matrix4x4.Invert(this.JointInBody[Index],out var BodyInJoint);
        return BodyInJoint*TwoBoneIk.RotationOf(Joint)*Matrix4x4.CreateTranslation(Joint.Translation);
    }
}
/// <summary>保存から読み直した剛体を、持ち主の骨に戻す。持ち主の骨の一覧は保存されず、読み直した後は空か、消えた剛体を指している。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsBefore(typeof(RagdollBuild))]
internal struct RagdollAdopt:ISystem {
    public void Update(Entity Entity,in RagdollBody Tag,ref State State){
        if(!State.World.TryGetComponent(Tag.Owner,out RagdollRuntime Runtime)||!State.World.TryGetComponent(Tag.Owner,out Ragdoll Settings)||!Settings.Active){ return; }
        if(Runtime.Bones is not { } Bones){
            if(!State.World.TryGetComponent(Tag.Owner,out SkeletalMeshRuntime Mesh)||Mesh.Skeleton is not { } Skeleton||Mesh.Error is not null){ return; }
            // 使えない設定は、この後の RagdollBuild が報告する。
            try{ Bones=new(Skeleton,Settings.Root,Settings.Thickness); }
            catch(InvalidDataException){ return; }
            Runtime.Bones=Bones;
            Runtime.Simulating=true;
            State.World.TrySetComponent(Tag.Owner,in Runtime);
        }
        if((uint)Tag.Bone<(uint)Bones.Bodies.Length&&!State.World.IsAlive(Bones.Bodies[Tag.Bone])){ Bones.Bodies[Tag.Bone]=Entity; }
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct RagdollBuild:ISystem {
    public void Spawn(ref Transform Transform,ref Collider Collider,ref RigidBody Body,ref PhysicsRotation Rotation,ref PhysicsVelocity Velocity,ref Physics.Joint Joint,ref JointState Memory,ref RagdollBody Tag){}
    public void Spawn(ref Transform Transform,ref Collider Collider,ref RigidBody Body,ref PhysicsRotation Rotation,ref PhysicsVelocity Velocity,ref RagdollBody Tag){}
    public void Update(Entity Entity,in Transform Transform,in Ragdoll Settings,ref RagdollRuntime Runtime,ref SkeletalMeshRuntime Mesh,ref State State){
        if(!Settings.Active){
            if(!Runtime.Simulating){ return; }
            Runtime.Simulating=false;
            // 剛体は、骨の一覧が無くなったのを見て自分で消える（RagdollDrive）。
            Runtime.Bones=null;
            Runtime.Fade?.Start(Settings.BlendSeconds);
            return;
        }
        // 剛体を作る前の保存へ巻き戻すと、剛体だけが全部消える。
        if(Runtime.Simulating&&Runtime.Bones is { } Lost&&!Lost.AnyAlive(State.World)){ Runtime.Simulating=false; }
        if(Runtime.Simulating||Mesh.Skeleton is not { } Skeleton||Mesh.Model is not { } Model||Mesh.Error is not null
            ||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success){ return; }
        RagdollBones Bones;
        try{ Bones=new(Skeleton,Settings.Root,Settings.Thickness); }
        catch(InvalidDataException Failure){ Mesh.Error=Failure.Message;return; }
        if(Bones.Items.Count==0){ return; }
        for(var Index=0;Index<Bones.Items.Count;Index++){
            var Item=Bones.Items[Index];
            if(!TryPlace(in World,Bones.BodyPlace(Index,Model),in Transform,out var Placed)){ return; }
            var Shape=new Collider {
                Shape=ColliderShape.Capsule,Radius=LogicalScalar.FromSingle(Item.Radius),HalfHeight=LogicalScalar.FromSingle(Item.HalfHeight),
                Layer=Settings.Layer,CollidesWith=new(PhysicsLayerMask.All.Value&~(1UL<<Settings.Layer.Value)),
            };
            var Rigid=new RigidBody {
                Mass=Settings.Mass*LogicalScalar.FromSingle(Bones.Shares[Index]),LinearDamping=LogicalScalar.FromSingle(0.1f),AngularDamping=LogicalScalar.FromSingle(1.5f),
                MotionType=Item.Joint==Bones.Root?PhysicsMotionType.Kinematic:PhysicsMotionType.Dynamic,
            };
            var Turn=new PhysicsRotation { Value=Placed.Rotation };
            var Tag=new RagdollBody { Owner=Entity,Bone=Index };
            if(Item.Parent<0){
                Bones.Bodies[Index]=State.World.CreateDeferred(Placed,Shape,Rigid,Turn,PhysicsVelocity.Zero,Tag);
                continue;
            }
            // つなぐ点は、子の骨の関節の場所。軸（+U）は子の骨の向き。
            var ParentPlace=Bones.BodyPlace(Item.Parent,Model);
            var ChildPlace=Bones.BodyPlace(Index,Model);
            var Pivot=Model[Item.Joint].Translation;
            var Memory=new JointState { Bound=true,First=Bones.Bodies[Item.Parent],Placement=new(){
                FirstPoint=PointIn(ParentPlace,Pivot),FirstFrame=TurnIn(ParentPlace,ChildPlace),SecondPoint=PointIn(ChildPlace,Pivot),SecondFrame=LogicalQuaternion.Identity,
            } };
            var Joint=new Physics.Joint {
                Type=JointType.Ball,Limited=true,SwingLimit=Settings.SwingLimit,MinimumAngle=LogicalScalar.FromSingle(-0.5f),MaximumAngle=LogicalScalar.FromSingle(0.5f),
            };
            var Body=State.World.CreateDeferred(Placed,Shape,Rigid,Turn,PhysicsVelocity.Zero,Joint,Memory,Tag);
            Bones.Bodies[Index]=Body;
        }
        Runtime.Bones=Bones;
        Runtime.Simulating=true;
    }
    private static Logical.Vector3 PointIn(in Matrix4x4 Place,Vector3 Point){ Matrix4x4.Invert(Place,out var Inverse);return AnimationMath.ToLogical(Vector3.Transform(Point,Inverse)); }
    private static LogicalQuaternion TurnIn(in Matrix4x4 Place,in Matrix4x4 Turned){ Matrix4x4.Invert(Place,out var Inverse);return AnimationMath.ToLogical(TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Turned*Inverse))); }
    /// <summary>モデルの座標の置き方を、世界の置き方にする。</summary>
    internal static bool TryPlace(in FixedAffineTransform World,in Matrix4x4 Model,in Transform Owner,out Transform Placed){
        Placed=new(){ Frame=Owner.Frame };
        if(!World.Logical.TryTransformPoint(AnimationMath.ToLogical(Model.Translation),out var Position)
            ||World.TryToCameraRelativeMatrix(World,out var Turn)!=FixedTransformStatus.Success){ return false; }
        Placed.Position=Position;
        Placed.Rotation=AnimationMath.ToLogical(TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(TwoBoneIk.RotationOf(Model)*Turn)));
        return true;
    }
}
/// <summary>剛体の番号は作った後で決まるので、関節の 2 つ目の剛体（自分）をここで入れる。強さに応じて、動きの置き方へ寄せる速さも足す。持ち主が消えた剛体は片付ける。
/// 作った剛体は次の段から見えるので、同じティックの物理の前にここを通る。通らないと、関節が世界の原点につながったまま 1 回解かれてしまう。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsBefore(typeof(PhysicsSyncBegin))]
internal struct RagdollDrive:ISystem {
    /// <summary>物理の命令の送り元の番号。命令は番号の小さい順に効く。速度を置き換えるので、いちばん先に効かせて、同じティックにゲームが加える力や力積を消さない。</summary>
    private const ulong CommandSource=0;
    public void Update(Entity Entity,ref JointState Memory,in RagdollBody Tag){
        if(Memory.Second==default){ Memory.Second=Entity; }
    }
    public void Update(Entity Entity,in Transform Transform,in PhysicsRotation Rotation,in PhysicsVelocity Velocity,in RigidBody Body,in RagdollBody Tag,IPhysicsHost Host,ref State State){
        if(!State.World.TryGetComponent(Tag.Owner,out RagdollRuntime Runtime)||!State.World.TryGetComponent(Tag.Owner,out Ragdoll Settings)||Runtime.Bones is not { } Bones
            ||(uint)Tag.Bone>=(uint)Bones.Bodies.Length||Bones.Bodies[Tag.Bone]!=Entity){
            if(!Waits(Tag.Owner,in State.World)){ State.World.DestroyDeferred(Entity,ref State); }
            return;
        }
        var Kinematic=Body.MotionType==PhysicsMotionType.Kinematic;
        if(!Kinematic&&!(Settings.Strength>LogicalScalar.Zero)||Runtime.Animated is not { } Animated
            ||!State.World.TryGetComponent(Tag.Owner,out Transform Owner)||RuntimeWorldTransform.TryResolveWorld(Tag.Owner,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||!RagdollBuild.TryPlace(in World,Bones.BodyPlace(Tag.Bone,Animated),in Owner,out var Goal)||!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)){ return; }
        // 動いている剛体の置き方と速度は物理が正本を持ち、ECS に書いても取り込まれない。命令で渡す。
        if(Kinematic){
            Domain.Commands.SetKinematicTarget(State.FixedTick,CommandSource,(uint)Entity.Index,Entity,Goal.Position,Goal.Rotation);
            return;
        }
        // 1 ティックで届く速さに、強さの割合だけ近づける。
        var Rate=LogicalScalar.FromInt64(State.FixedTickRate);
        var Weight=Settings.Strength;
        if(Weight>LogicalScalar.One){ Weight=LogicalScalar.One; }
        var Reach=Rate*LogicalScalar.FromSingle(0.35f);
        var Linear=Velocity.Linear+((Goal.Position-Transform.Position)*Reach-Velocity.Linear)*Weight;
        if(!LogicalQuaternion.TryMultiply(Goal.Rotation,Rotation.Value.Conjugate(),out var Turn)){ return; }
        var Sign=LogicalScalar.FromInt64(2);
        if(Turn.W<LogicalScalar.Zero){ Sign=-Sign; }
        var Angular=Velocity.Angular+(new Logical.Vector3(Turn.R,Turn.U,Turn.F)*(Sign*Reach)-Velocity.Angular)*Weight;
        Domain.Commands.SetVelocity(State.FixedTick,CommandSource,(uint)Entity.Index,Entity,Linear,Angular);
    }
    /// <summary>読み直した直後で、持ち主の骨格がまだ届いていない。届けば <see cref="RagdollAdopt"/> が引き取る。</summary>
    private static bool Waits(Entity Owner,in Entities.World World)=>
        World.TryGetComponent(Owner,out Ragdoll Settings)&&Settings.Active&&World.TryGetComponent(Owner,out RagdollRuntime Runtime)&&Runtime.Bones is null
        &&World.TryGetComponent(Owner,out SkeletalMeshRuntime Mesh)&&Mesh.Skeleton is null&&Mesh.Error is null;
}
/// <summary>剛体の置き方を姿勢に写す。止めた後は、最後の姿勢から動きへ戻す。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(RigGoalApply))]
[RunsBefore(typeof(JointAttachmentUpdate))]
internal struct RagdollPose:ISystem {
    private const float MaximumDeltaSeconds=0.1f;
    public void Update(Entity Entity,ref SkeletalMeshRuntime Mesh,ref RagdollRuntime Runtime,in State State){
        if(Mesh.Skeleton is not { } Skeleton||Mesh.Pose is not { } Pose||Mesh.Model is not { } Model||Mesh.Palette is null){ return; }
        var Animated=Runtime.Animated??=new Matrix4x4[Skeleton.JointCount];
        var Fade=Runtime.Fade??=new(Pose);
        var Blended=Runtime.Blended??=new JointPose[Skeleton.JointCount];
        Skeleton.ComputeModel(Pose,Animated);
        Pose.CopyTo(Blended,0);
        if(Runtime.Simulating&&Runtime.Bones is { } Bones){
            if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success){ return; }
            Animated.CopyTo(Model,0);
            var Next=0;
            foreach(var Joint in Skeleton.ParentsFirstOrder){
                var ParentIndex=Skeleton.ParentOf(Joint);
                var Parent=ParentIndex<0?Skeleton.RootTransform:Model[ParentIndex];
                Model[Joint]=Blended[Joint].ToMatrix()*Parent;
                if(Next>=Bones.Items.Count||Bones.Items[Next].Joint!=Joint){ continue; }
                var Index=Next++;
                if(RuntimeWorldTransform.TryResolveWorld(Bones.Bodies[Index],State.World,out FixedAffineTransform Body,out _)!=FixedTransformResolveStatus.Success
                    ||!AnimationMath.TryRelative(in Body,in World,out var Place)||!Matrix4x4.Invert(Parent,out var Inverse)){ continue; }
                var Local=Bones.JointInBody[Index]*TwoBoneIk.RotationOf(Place)*Matrix4x4.CreateTranslation(Place.Translation)*Inverse;
                Blended[Joint].Translation=Local.Translation;
                Blended[Joint].Rotation=TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Local));
                Model[Joint]=Blended[Joint].ToMatrix()*Parent;
            }
        }
        // 動きの配列は次のフレームで使われるので書き換えず、結果は別の配列に置く。
        Fade.Apply(Math.Min(State.FrameDeltaSeconds,MaximumDeltaSeconds),Blended,Blended);
        Skeleton.ComputePalette(Blended,Model,Mesh.Palette);
    }
}
