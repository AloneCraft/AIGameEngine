using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Runtime.Animation;
/// <summary>
/// 体を物理で動かす（ラグドール）。<see cref="SkeletalMesh"/> と同じ Entity に付ける。<see cref="Active"/> の間、関節ごとに剛体を作って球の関節でつなぎ、
/// その動きを姿勢に写す。<see cref="Strength"/> を上げると、物理で押されながら動きを追いかける（物理アニメ）。
/// Entity 自身の場所は動かない。
/// </summary>
/// <name ja="ラグドール" en="Ragdoll" es="Ragdoll" zh="布娃娃" ko="랙돌"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,9)]
public struct Ragdoll(){
    /// <name ja="有効" en="Active" es="Activo" zh="启用" ko="활성"/>
    public bool Active=false;
    /// <summary>物理で動かし始める関節。空なら体の全部。<c>spine</c> なら上半身だけになり、その関節自身は動きに付いたままになる。</summary>
    /// <name ja="起点の関節" en="Root joint" es="Articulación raíz" zh="根关节" ko="루트 관절"/>
    /// <summary xml:lang="en">Joint where physics starts. Empty means the whole body. <c>spine</c> gives only the upper body, and that joint itself stays attached to the motion.</summary>
    /// <summary xml:lang="es">Articulación donde empieza la física. Si está vacío, es todo el cuerpo. Con <c>spine</c> solo la parte superior, y esa articulación sigue unida a la animación.</summary>
    /// <summary xml:lang="zh">开始用物理驱动的关节。留空表示全身。填 <c>spine</c> 则只有上半身，该关节本身仍跟随动作。</summary>
    /// <summary xml:lang="ko">물리로 움직이기 시작하는 관절. 비우면 몸 전체. <c>spine</c>이면 상반신만 되며, 그 관절 자체는 움직임에 붙어 있습니다.</summary>
    public string Root="";
    /// <summary><see cref="Root"/> の関節自身も物理で動かす。親の関節を動きに付いた留め具にして、そこからぶら下げる。</summary>
    /// <name ja="起点も動かす" en="Simulate root joint" es="Simular la raíz" zh="根关节也模拟" ko="루트 관절도 시뮬레이션"/>
    /// <summary xml:lang="en">Also moves the <see cref="Root"/> joint itself by physics, using its parent joint as a fastener that follows the motion and hanging from it.</summary>
    /// <summary xml:lang="es">También mueve por física la propia articulación <see cref="Root"/>, usando la articulación padre como anclaje que sigue la animación, del que cuelga.</summary>
    /// <summary xml:lang="zh">让 <see cref="Root"/> 关节本身也由物理驱动。以父关节作为跟随动作的固定点，从那里垂挂。</summary>
    /// <summary xml:lang="ko"><see cref="Root"/> 관절 자체도 물리로 움직입니다. 부모 관절을 움직임에 붙은 고정구로 삼아 거기에 매답니다.</summary>
    public bool RootMoves=false;
    /// <summary>物理の姿勢を混ぜる割合（0～1）。0 なら、剛体は動くが見た目は動きのまま。</summary>
    /// <name ja="ウェイト" en="Weight" es="Peso" zh="权重" ko="가중치"/>
    /// <summary xml:lang="en">Blend ratio of the physics pose (0 to 1). At 0 the bodies move but the appearance follows the motion.</summary>
    /// <summary xml:lang="es">Proporción de mezcla de la pose física (de 0 a 1). Con 0 los cuerpos se mueven, pero se ve la animación.</summary>
    /// <summary xml:lang="zh">混合物理姿势的比例（0～1）。为 0 时刚体仍在运动，但外观保持动作。</summary>
    /// <summary xml:lang="ko">물리 포즈를 섞는 비율(0~1). 0이면 강체는 움직이지만 겉모습은 움직임 그대로입니다.</summary>
    public float Weight=1f;
    /// <summary>剛体を作る関節の名前を「|」で区切って並べる。空なら骨格の形から選ぶ。</summary>
    /// <name ja="剛体を作る関節" en="Simulated joints" es="Articulaciones simuladas" zh="模拟关节" ko="시뮬레이션 관절"/>
    /// <summary xml:lang="en">Names of joints that get rigid bodies, separated by "|". Empty picks them from the skeleton shape.</summary>
    /// <summary xml:lang="es">Nombres de las articulaciones con cuerpo rígido, separados por «|». Si está vacío, se eligen según la forma del esqueleto.</summary>
    /// <summary xml:lang="zh">用“|”分隔、要创建刚体的关节名称。留空则根据骨骼形状选择。</summary>
    /// <summary xml:lang="ko">강체를 만들 관절 이름을 「|」로 구분해 나열합니다. 비우면 스켈레톤 모양에서 고릅니다.</summary>
    public string Joints="";
    /// <summary>動きを追いかける強さ（0～1）。0 なら力が抜けた体。</summary>
    /// <name ja="追従の強さ" en="Drive strength" es="Fuerza de seguimiento" zh="驱动强度" ko="추종 강도"/>
    /// <summary xml:lang="en">Strength of following the motion (0 to 1). 0 is a limp body.</summary>
    /// <summary xml:lang="es">Fuerza con la que sigue la animación (de 0 a 1). Con 0 el cuerpo queda sin fuerza.</summary>
    /// <summary xml:lang="zh">跟随动作的强度（0～1）。为 0 时身体完全无力。</summary>
    /// <summary xml:lang="ko">움직임을 따라가는 강도(0~1). 0이면 힘이 빠진 몸.</summary>
    public LogicalScalar Strength=LogicalScalar.Zero;
    /// <summary>体全体の重さ（kg）。</summary>
    /// <name ja="体重" en="Mass" es="Masa" zh="质量" ko="질량"/>
    /// <summary xml:lang="en">Total body weight (kg).</summary>
    /// <summary xml:lang="es">Peso total del cuerpo (kg).</summary>
    /// <summary xml:lang="zh">整个身体的重量（kg）。</summary>
    /// <summary xml:lang="ko">몸 전체의 무게(kg).</summary>
    public LogicalScalar Mass=LogicalScalar.FromInt64(60);
    /// <summary>骨の太さ（骨の長さに対する割合）。</summary>
    /// <name ja="骨の太さ" en="Bone thickness" es="Grosor de los huesos" zh="骨骼粗细" ko="뼈 두께"/>
    /// <summary xml:lang="en">Bone thickness (relative to bone length).</summary>
    /// <summary xml:lang="es">Grosor de los huesos (proporción respecto a su longitud).</summary>
    /// <summary xml:lang="zh">骨骼粗细（相对于骨骼长度的比例）。</summary>
    /// <summary xml:lang="ko">뼈의 굵기(뼈 길이에 대한 비율).</summary>
    public float Thickness=0.22f;
    /// <summary>関節が開ける角度。</summary>
    /// <name ja="曲がる角度の上限" en="Swing limit" es="Límite de balanceo" zh="摆动限制" ko="스윙 제한"/>
    /// <summary xml:lang="en">Angle a joint can open.</summary>
    /// <summary xml:lang="es">Ángulo que puede abrirse una articulación.</summary>
    /// <summary xml:lang="zh">关节可张开的角度。</summary>
    /// <summary xml:lang="ko">관절이 벌어질 수 있는 각도.</summary>
    [Angle(AngleUnit.Radians)]public LogicalScalar SwingLimit=LogicalScalar.ParseInvariant("0.9");
    /// <summary>体どうしはぶつけず、この層の物として扱う。</summary>
    /// <name ja="物理レイヤー" en="Physics layer" es="Capa de física" zh="物理层" ko="물리 레이어"/>
    /// <summary xml:lang="en">Bodies of the same figure do not collide with each other; they are treated as objects of this layer.</summary>
    /// <summary xml:lang="es">Las partes del cuerpo no chocan entre sí y se tratan como objetos de esta capa.</summary>
    /// <summary xml:lang="zh">身体各部分之间不发生碰撞，按此层的物体处理。</summary>
    /// <summary xml:lang="ko">몸끼리는 부딪히지 않으며, 이 레이어의 물체로 취급합니다.</summary>
    public PhysicsLayer Layer=new(30);
    /// <summary>物理から動きへ戻る時間（秒）。</summary>
    /// <name ja="戻りの秒数" en="Blend out time" es="Tiempo de retorno" zh="恢复混合时间" ko="복귀 블렌드 시간"/>
    /// <summary xml:lang="en">Time to return from physics to the motion (seconds).</summary>
    /// <summary xml:lang="es">Tiempo para volver de la física a la animación (segundos).</summary>
    /// <summary xml:lang="zh">从物理回到动作的时间（秒）。</summary>
    /// <summary xml:lang="ko">물리에서 움직임으로 돌아오는 시간(초).</summary>
    public float BlendSeconds=0.5f;
}
public struct RagdollRuntime:IRuntimeComponent<Ragdoll>{
    internal RagdollBones?Bones;
    /// <summary>動きが決めた、物理を当てる前の関節の行列。</summary>
    internal Matrix4x4[]?Animated;
    internal PoseFade?Fade;
    internal JointPose[]?Blended;
    /// <summary>剛体が動いているか。</summary>
    public bool Simulating;
}
/// <summary>ラグドールの骨 1 本の剛体。</summary>
public struct RagdollBody{
    public Entity Owner;
    /// <summary><see cref="RagdollBones"/> の番号。</summary>
    public int Bone;
}
/// <summary>保存から読み直した剛体を、持ち主の骨に戻す。持ち主の骨の一覧は保存されず、読み直した後は空か、消えた剛体を指している。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsBefore(typeof(RagdollBuild))]
public struct RagdollAdopt:ISystem{
    public void Update(Entity Entity,in RagdollBody Tag,ref State State){
        if(!State.World.TryGetComponent(Tag.Owner,out RagdollRuntime Runtime)||!State.World.TryGetComponent(Tag.Owner,out Ragdoll Settings)||!Settings.Active){return;}
        if(Runtime.Bones is not {} Bones){
            if(!TryList(Tag.Owner,in Settings,ref Runtime,ref State,out Bones)){return;}
        }else if(!Bones.IsFor(Settings.Root,Settings.RootMoves,Settings.Joints)&&!Bones.AnyAlive(State.World)&&!TryList(Tag.Owner,in Settings,ref Runtime,ref State,out Bones)){
            // 一覧と設定が違っても、剛体が残っているなら、遊んでいる途中の変更なので RagdollBuild に任せる。
            return;
        }
        if((uint)Tag.Bone<(uint)Bones.Bodies.Length&&!State.World.IsAlive(Bones.Bodies[Tag.Bone])){Bones.Bodies[Tag.Bone]=Entity;}
    }
    /// <summary>読み直した設定に合う骨の一覧を作り、持ち主に持たせる。</summary>
    private static bool TryList(Entity Owner,in Ragdoll Settings,ref RagdollRuntime Runtime,ref State State,[NotNullWhen(true)]out RagdollBones?Bones){
        Bones=null;
        if(!State.World.TryGetComponent(Owner,out SkeletalMeshRuntime Mesh)||Mesh.Skeleton is not {} Skeleton||Mesh.Error is not null){return false;}
        // 使えない設定は、この後の RagdollBuild が報告する。
        try{Bones=new(Skeleton,Settings.Root,Settings.Thickness,Settings.RootMoves,Settings.Joints);}
        catch(InvalidDataException){return false;}
        Runtime.Bones=Bones;
        Runtime.Simulating=true;
        State.World.TrySetComponent(Owner,in Runtime);
        return true;
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
public struct RagdollBuild:ISystem{
    public void Spawn(ref Transform Transform,ref Collider Collider,ref RigidBody Body,ref PhysicsRotation Rotation,ref PhysicsVelocity Velocity,ref Physics.Joint Joint,ref JointState Memory,ref RagdollBody Tag){}
    public void Spawn(ref Transform Transform,ref Collider Collider,ref RigidBody Body,ref PhysicsRotation Rotation,ref PhysicsVelocity Velocity,ref RagdollBody Tag){}
    public void Update(Entity Entity,in Transform Transform,in Ragdoll Settings,ref RagdollRuntime Runtime,ref SkeletalMeshRuntime Mesh,ref State State){
        if(!Settings.Active){
            if(!Runtime.Simulating){return;}
            Runtime.Simulating=false;
            // 剛体は、骨の一覧が無くなったのを見て自分で消える（RagdollDrive）。
            Runtime.Bones=null;
            Runtime.Fade?.Start(Settings.BlendSeconds);
            return;
        }
        // 剛体を作る前の保存へ巻き戻すと、剛体だけが全部消える。
        if(Runtime.Simulating&&Runtime.Bones is {} Lost&&!Lost.AnyAlive(State.World)){Runtime.Simulating=false;}
        // 始めの関節が変わったら、いったん外して、次のティックで作り直す。
        if(Runtime.Simulating&&Runtime.Bones?.IsFor(Settings.Root,Settings.RootMoves,Settings.Joints)==false){
            Runtime.Simulating=false;
            Runtime.Bones=null;
            return;
        }
        if(Runtime.Simulating||Mesh.Skeleton is not {} Skeleton||Mesh.Model is not {} Model||Mesh.Error is not null
            ||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success){return;}
        RagdollBones Bones;
        try{Bones=new(Skeleton,Settings.Root,Settings.Thickness,Settings.RootMoves,Settings.Joints);}
        catch(InvalidDataException Failure){Mesh.Error=Failure.Message;return;}
        if(Bones.Items.Count==0){return;}
        for(var Index=0;Index<Bones.Items.Count;Index++){
            var Item=Bones.Items[Index];
            if(!TryPlace(in World,Bones.BodyPlace(Index,Model),in Transform,out var Placed)){return;}
            var Shape=new Collider{
                Shape=ColliderShape.Capsule,Radius=LogicalScalar.FromSingle(Item.Radius),HalfHeight=LogicalScalar.FromSingle(Item.HalfHeight),
                Layer=Settings.Layer,CollidesWith=new(PhysicsLayerMask.All.Value&~(1UL<<Settings.Layer.Value)),
            };
            var Rigid=new RigidBody{
                Mass=Settings.Mass*LogicalScalar.FromSingle(Bones.Shares[Index]),LinearDamping=LogicalScalar.FromSingle(0.1f),AngularDamping=LogicalScalar.FromSingle(1.5f),
                MotionType=Item.Joint==Bones.Anchor?PhysicsMotionType.Kinematic:PhysicsMotionType.Dynamic,
            };
            var Turn=new PhysicsRotation{Value=Placed.Rotation};
            var Tag=new RagdollBody{Owner=Entity,Bone=Index};
            if(Item.Parent<0){
                Bones.Bodies[Index]=State.World.CreateDeferred(Placed,Shape,Rigid,Turn,PhysicsVelocity.Zero,Tag);
                continue;
            }
            // つなぐ点は、子の骨の関節の場所。軸（+U）は子の骨の向き。
            var ParentPlace=Bones.BodyPlace(Item.Parent,Model);
            var ChildPlace=Bones.BodyPlace(Index,Model);
            var Pivot=Model[Item.Joint].Translation;
            var Memory=new JointState{Bound=true,First=Bones.Bodies[Item.Parent],Placement=new(){
                FirstPoint=PointIn(ParentPlace,Pivot),FirstFrame=TurnIn(ParentPlace,ChildPlace),SecondPoint=PointIn(ChildPlace,Pivot),SecondFrame=LogicalQuaternion.Identity,
            }};
            var Joint=new Physics.Joint{Type=JointType.Ball,Limited=true};
            Limit(ref Joint,in Settings);
            var Body=State.World.CreateDeferred(Placed,Shape,Rigid,Turn,PhysicsVelocity.Zero,Joint,Memory,Tag);
            Bones.Bodies[Index]=Body;
        }
        Runtime.Bones=Bones;
        Runtime.Simulating=true;
    }
    /// <summary>関節の開ける角度。ねじれは 0.5 ラジアンまでで、開ける角度の方が小さければそれに合わせる。</summary>
    internal static void Limit(ref Physics.Joint Joint,in Ragdoll Settings){
        var Twist=LogicalScalar.FromSingle(0.5f);
        if(Settings.SwingLimit<Twist){Twist=Settings.SwingLimit;}
        Joint.SwingLimit=Settings.SwingLimit;
        Joint.MinimumAngle=-Twist;
        Joint.MaximumAngle=Twist;
    }
    private static Logical.Vector3 PointIn(in Matrix4x4 Place,Vector3 Point){Matrix4x4.Invert(Place,out var Inverse);return AnimationMath.ToLogical(Vector3.Transform(Point,Inverse));}
    private static LogicalQuaternion TurnIn(in Matrix4x4 Place,in Matrix4x4 Turned){Matrix4x4.Invert(Place,out var Inverse);return AnimationMath.ToLogical(TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Turned*Inverse)));}
    /// <summary>モデルの座標の置き方を、世界の置き方にする。</summary>
    internal static bool TryPlace(in FixedAffineTransform World,in Matrix4x4 Model,in Transform Owner,out Transform Placed){
        Placed=new(){Frame=Owner.Frame};
        if(!World.Logical.TryTransformPoint(AnimationMath.ToLogical(Model.Translation),out var Position)
            ||World.TryToCameraRelativeMatrix(World,out var Turn)!=FixedTransformStatus.Success){return false;}
        Placed.Position=Position;
        Placed.Rotation=AnimationMath.ToLogical(TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(TwoBoneIk.RotationOf(Model)*Turn)));
        return true;
    }
}
/// <summary>剛体の番号は作った後で決まるので、関節の 2 つ目の剛体（自分）をここで入れる。強さに応じて、動きの置き方へ寄せる速さも足す。持ち主が消えた剛体は片付ける。
/// 作った剛体は次の段から見えるので、同じティックの物理の前にここを通る。通らないと、関節が世界の原点につながったまま 1 回解かれてしまう。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsBefore(typeof(PhysicsSyncBegin))]
public struct RagdollDrive:ISystem{
    /// <summary>物理の命令の送り元の番号。命令は番号の小さい順に効く。速度を置き換えるので、いちばん先に効かせて、同じティックにゲームが加える力や力積を消さない。</summary>
    private const ulong CommandSource=0;
    public void Update(Entity Entity,ref JointState Memory,ref Physics.Joint Joint,in RagdollBody Tag,ref State State){
        if(Memory.Second==default){Memory.Second=Entity;}
        if(State.World.TryGetComponent(Tag.Owner,out Ragdoll Settings)&&Joint.SwingLimit!=Settings.SwingLimit){RagdollBuild.Limit(ref Joint,in Settings);}
    }
    public void Update(Entity Entity,in Transform Transform,in PhysicsRotation Rotation,in PhysicsVelocity Velocity,in RigidBody Body,in RagdollBody Tag,IPhysicsHost Host,ref State State){
        if(!State.World.TryGetComponent(Tag.Owner,out RagdollRuntime Runtime)||!State.World.TryGetComponent(Tag.Owner,out Ragdoll Settings)||Runtime.Bones is not {} Bones
            ||(uint)Tag.Bone>=(uint)Bones.Bodies.Length||Bones.Bodies[Tag.Bone]!=Entity){
            if(!Waits(Tag.Owner,State.World)){State.World.DestroyDeferred(Entity);}
            return;
        }
        var Kinematic=Body.MotionType==PhysicsMotionType.Kinematic;
        if(!Kinematic&&!(Settings.Strength>LogicalScalar.Zero)||Runtime.Animated is not {} Animated
            ||!State.World.TryGetComponent(Tag.Owner,out Transform Owner)||RuntimeWorldTransform.TryResolveWorld(Tag.Owner,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||!RagdollBuild.TryPlace(in World,Bones.BodyPlace(Tag.Bone,Animated),in Owner,out var Goal)||!Host.Physics.TryGetSimulatedDomain(Transform.Frame,out var Domain)){return;}
        // 動いている剛体の置き方と速度は物理が正本を持ち、ECS に書いても取り込まれない。命令で渡す。
        if(Kinematic){
            Domain.Commands.SetKinematicTarget(State.FixedTick,CommandSource,(uint)Entity.Index,Entity,Goal.Position,Goal.Rotation);
            return;
        }
        // 1 ティックで届く速さに、強さの割合だけ近づける。
        var Rate=LogicalScalar.FromInt64(State.FixedTickRate);
        var Weight=Settings.Strength;
        if(Weight>LogicalScalar.One){Weight=LogicalScalar.One;}
        var Reach=Rate*LogicalScalar.FromSingle(0.35f);
        var Linear=Velocity.Linear+((Goal.Position-Transform.Position)*Reach-Velocity.Linear)*Weight;
        if(!LogicalQuaternion.TryMultiply(Goal.Rotation,Rotation.Value.Conjugate(),out var Turn)){return;}
        var Sign=LogicalScalar.FromInt64(2);
        if(Turn.W<LogicalScalar.Zero){Sign=-Sign;}
        var Angular=Velocity.Angular+(new Logical.Vector3(Turn.R,Turn.U,Turn.F)*(Sign*Reach)-Velocity.Angular)*Weight;
        Domain.Commands.SetVelocity(State.FixedTick,CommandSource,(uint)Entity.Index,Entity,Linear,Angular);
    }
    /// <summary>読み直した直後で、持ち主の骨格がまだ届いていない。届けば <see cref="RagdollAdopt"/> が引き取る。</summary>
    private static bool Waits(Entity Owner,Entities.World World)=>
        World.TryGetComponent(Owner,out Ragdoll Settings)&&Settings.Active&&World.TryGetComponent(Owner,out RagdollRuntime Runtime)&&Runtime.Bones is null
        &&World.TryGetComponent(Owner,out SkeletalMeshRuntime Mesh)&&Mesh.Skeleton is null&&Mesh.Error is null;
}
/// <summary>剛体の置き方を姿勢に写す。止めた後は、最後の姿勢から動きへ戻す。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(RigGoalApply))]
[RunsBefore(typeof(JointAttachmentUpdate))]
public struct RagdollPose:ISystem{
    private const float MaximumDeltaSeconds=0.1f;
    public void Update(Entity Entity,ref SkeletalMeshRuntime Mesh,ref RagdollRuntime Runtime,in Ragdoll Settings,in State State){
        if(Mesh.Skeleton is not {} Skeleton||Mesh.Pose is not {} Pose||Mesh.Model is not {} Model||Mesh.Palette is null){return;}
        var Animated=Runtime.Animated??=new Matrix4x4[Skeleton.JointCount];
        var Fade=Runtime.Fade??=new(Pose);
        var Blended=Runtime.Blended??=new JointPose[Skeleton.JointCount];
        Skeleton.ComputeModel(Pose,Animated);
        Pose.CopyTo(Blended,0);
        if(Runtime.Simulating&&Runtime.Bones is {} Bones){
            if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success){return;}
            Animated.CopyTo(Model,0);
            var Weight=Math.Clamp(Settings.Weight,0f,1f);
            var Next=0;
            foreach(var Joint in Skeleton.ParentsFirstOrder){
                var ParentIndex=Skeleton.ParentOf(Joint);
                var Parent=ParentIndex<0?Skeleton.RootTransform:Model[ParentIndex];
                Model[Joint]=Blended[Joint].ToMatrix()*Parent;
                if(Next>=Bones.Items.Count||Bones.Items[Next].Joint!=Joint){continue;}
                var Index=Next++;
                if(RuntimeWorldTransform.TryResolveWorld(Bones.Bodies[Index],State.World,out FixedAffineTransform Body,out _)!=FixedTransformResolveStatus.Success
                    ||!AnimationMath.TryRelative(in Body,in World,out var Place)||!Matrix4x4.Invert(Parent,out var Inverse)){continue;}
                var Local=Bones.JointInBody[Index]*TwoBoneIk.RotationOf(Place)*Matrix4x4.CreateTranslation(Place.Translation)*Inverse;
                Blended[Joint].Translation=Vector3.Lerp(Blended[Joint].Translation,Local.Translation,Weight);
                Blended[Joint].Rotation=Quaternion.Normalize(Quaternion.Slerp(Blended[Joint].Rotation,TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Local)),Weight));
                Model[Joint]=Blended[Joint].ToMatrix()*Parent;
            }
        }
        // 動きの配列は次のフレームで使われるので書き換えず、結果は別の配列に置く。
        Fade.Apply(Math.Min(State.FrameDeltaSeconds,MaximumDeltaSeconds),Blended,Blended);
        Skeleton.ComputePalette(Blended,Model,Mesh.Palette);
    }
}
