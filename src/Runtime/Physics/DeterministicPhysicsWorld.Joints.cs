using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Runtime.Physics;

public sealed partial class DeterministicPhysicsWorld {
    private sealed class JointConstraint(Entity Entity,ulong StableId) {
        internal readonly Entity Entity=Entity;
        internal readonly ulong StableId=StableId;
        internal PhysicsJointDescription Description;
        internal Joint Settings;
        internal JointPlacement Placement;
        internal Body First=null!;
        internal Body Second=null!;
        internal Logical.Vector3 PointImpulse;
        internal Logical.Vector3 TurnImpulse;
        internal LogicalScalar Position;
        internal LogicalScalar Force;
        internal LogicalScalar Torque;
        internal uint SnapshotRevision;
        internal bool Broken;
        internal bool Seen;
    }

    /// <summary>世界に固定した関節の相手。動かない剛体としてワールド単位で所有する。</summary>
    private readonly Body Ground=new(new PhysicsBodyDescription(default,0,new Collider(),null,Logical.Vector3.Zero,LogicalQuaternion.Identity,PhysicsVelocity.Zero),null);
    /// <summary>安定 ID の順。解く順番を、足した順に頼らせない。</summary>
    private readonly SortedList<ulong,JointConstraint>Joints=[];
    private readonly Dictionary<Entity,ulong>JointIdByEntity=[];
    /// <summary>つながっていて、互いにぶつからない組。</summary>
    private readonly HashSet<(ulong First,ulong Second)>JoinedPairs=[];
    private readonly List<JointConstraint>SolvingJoints=[];
    private readonly List<Entity>JointRemovalScratch=[];

    public int JointCount=>this.Joints.Count;

    /// <summary>関節を足すか、設定を変える。2 つの剛体は先に足しておく。<paramref name="Second"/> が既定値なら世界に固定する。</summary>
    public PhysicsUpdateStatus UpsertJoint(in PhysicsJointDescription Description,uint SnapshotRevision=0){
        var Settings=Description.Settings;
        if(!this.TryFindBody(Description.First,out var First)){ return PhysicsUpdateStatus.InvalidInput; }
        var Second=this.Ground;
        if(Description.Second!=default&&!this.TryFindBody(Description.Second,out Second!)||ReferenceEquals(First,Second)
            ||!Enum.IsDefined(Settings.Type)
            ||Settings.MinimumAngle>Settings.MaximumAngle||Settings.MinimumDistance>Settings.MaximumDistance
            ||Settings.SwingLimit<0||Settings.MotorForce<0||Settings.Stiffness<0||Settings.Damping<0||Settings.BreakForce<0||Settings.BreakTorque<0){
            return PhysicsUpdateStatus.InvalidInput;
        }
        if(!ContactRowSolver.CanJoin(First)||!ContactRowSolver.CanJoin(Second)){ return PhysicsUpdateStatus.InvalidMass; }
        if(this.JointIdByEntity.TryGetValue(Description.Entity,out var OldId)&&OldId!=Description.StableId){ this.RemoveJoint(Description.Entity); }
        var Restored=false;
        if(!this.Joints.TryGetValue(Description.StableId,out var Joint)||Joint.Entity!=Description.Entity){
            if(Joint is not null){ this.RemoveJoint(Joint.Entity); }
            Joint=new(Description.Entity,Description.StableId);
            this.Joints.Add(Description.StableId,Joint);
            this.JointIdByEntity.Add(Description.Entity,Description.StableId);
            Restored=true;
        }else if(SnapshotRevision!=0&&SnapshotRevision!=Joint.SnapshotRevision){ Restored=true; }
        Joint.Seen=true;
        if(Restored){
            Joint.PointImpulse=Description.PointImpulse;
            Joint.TurnImpulse=Description.TurnImpulse;
            Joint.SnapshotRevision=SnapshotRevision;
            Joint.Broken=false;
        }
        var Same=!Restored&&ReferenceEquals(Joint.First,First)&&ReferenceEquals(Joint.Second,Second)
            &&EqualityComparer<Joint>.Default.Equals(Joint.Settings,Settings)&&EqualityComparer<JointPlacement>.Default.Equals(Joint.Placement,Description.Placement);
        if(Same){ return PhysicsUpdateStatus.Success; }
        Joint.Description=Description;
        Joint.Settings=Settings;
        Joint.Placement=Description.Placement;
        Joint.First=First;
        Joint.Second=Second;
        // 設定が変わったら（モーターを回す、範囲を変える）、眠っている物も動き出す。復元した直後は、保存した眠りのままにする。
        if(!Restored||SnapshotRevision==0){
            First.WakeRequested=true;
            if(!ReferenceEquals(Second,this.Ground)){ Second.WakeRequested=true; }
        }
        this.RefreshJoinedPairs();
        return PhysicsUpdateStatus.Success;
    }

    public bool RemoveJoint(Entity Entity){
        if(!this.JointIdByEntity.Remove(Entity,out var Id)){ return false; }
        var Joint=this.Joints[Id];
        this.Joints.Remove(Id);
        Joint.First.WakeRequested=true;
        if(!ReferenceEquals(Joint.Second,this.Ground)){ Joint.Second.WakeRequested=true; }
        this.RefreshJoinedPairs();
        return true;
    }

    public bool TryGetJointState(Entity Entity,out PhysicsJointState State){
        State=default;
        if(!this.JointIdByEntity.TryGetValue(Entity,out var Id)){ return false; }
        var Joint=this.Joints[Id];
        State=new(Joint.Broken,Joint.PointImpulse,Joint.TurnImpulse,Joint.Position,Joint.Force,Joint.Torque);
        return true;
    }

    internal void BeginJointSynchronization(){
        foreach(var Joint in this.Joints.Values){ Joint.Seen=false; }
    }

    /// <summary>このティックに届かなかった関節を外す。</summary>
    internal void EndJointSynchronization(){
        if(this.Joints.Count==0){ return; }
        foreach(var Joint in this.Joints.Values){ if(!Joint.Seen){ this.JointRemovalScratch.Add(Joint.Entity); } }
        foreach(var Entity in this.JointRemovalScratch){ this.RemoveJoint(Entity); }
        this.JointRemovalScratch.Clear();
    }

    private bool TryFindBody(Entity Entity,out Body Body){
        if(this.StableIdByEntity.TryGetValue(Entity,out var Id)){ return this.Bodies.TryGetValue(Id,out Body!); }
        Body=null!;
        return false;
    }

    private void RemoveJointsOf(Body Body){
        if(this.Joints.Count==0){ return; }
        foreach(var Joint in this.Joints.Values){
            if(ReferenceEquals(Joint.First,Body)||ReferenceEquals(Joint.Second,Body)){ this.JointRemovalScratch.Add(Joint.Entity); }
        }
        foreach(var Entity in this.JointRemovalScratch){ this.RemoveJoint(Entity); }
        this.JointRemovalScratch.Clear();
    }

    private bool IsJoined(Body Body){
        foreach(var Joint in this.Joints.Values){ if(ReferenceEquals(Joint.First,Body)||ReferenceEquals(Joint.Second,Body)){ return true; } }
        return false;
    }

    private void RefreshJoinedPairs(){
        this.JoinedPairs.Clear();
        foreach(var Joint in this.Joints.Values){
            if(Joint.Broken||Joint.Settings.CollideConnected||ReferenceEquals(Joint.Second,this.Ground)){ continue; }
            this.JoinedPairs.Add(PairKey(Joint.First,Joint.Second));
        }
    }

    private bool AreJoined(Body First,Body Second)=>this.JoinedPairs.Count!=0&&this.JoinedPairs.Contains(PairKey(First,Second));

    private static (ulong,ulong) PairKey(Body First,Body Second)=>First.StableId<Second.StableId?(First.StableId,Second.StableId):(Second.StableId,First.StableId);

    /// <summary>このティックに解く関節を集める。片方が起きていれば、つながった相手も起こす。</summary>
    private void CollectSolvingJoints(ulong Tick){
        this.SolvingJoints.Clear();
        if(this.Joints.Count==0){ return; }
        for(var Changed=true;Changed;){
            // 鎖の端が起きたら、同じティックのうちに全部が起きる。
            Changed=false;
            foreach(var Joint in this.Joints.Values){
                if(Joint.Broken||Joint.First.Faulted||Joint.Second.Faulted){ continue; }
                var FirstAwake=IsAwakeDynamic(Joint.First);
                var SecondAwake=IsAwakeDynamic(Joint.Second);
                if(FirstAwake==SecondAwake){ continue; }
                var Sleeper=FirstAwake?Joint.Second:Joint.First;
                if(!IsDynamic(Sleeper)){ continue; }
                Wake(Sleeper,Tick,this.MutableEvents);
                Changed=true;
            }
        }
        foreach(var Joint in this.Joints.Values){
            if(!Joint.Broken&&!Joint.First.Faulted&&!Joint.Second.Faulted
                &&(IsDynamic(Joint.First)&&!Joint.First.IsSleeping||IsDynamic(Joint.Second)&&!Joint.Second.IsSleeping)){ this.SolvingJoints.Add(Joint); }
        }
    }

    /// <summary>支えた力が限りを超えた関節を外し、知らせる。</summary>
    private void BreakJoints(ulong Tick){
        var Changed=false;
        foreach(var Joint in this.SolvingJoints){
            var Settings=Joint.Settings;
            var Snapped=Settings.BreakForce>0&&Joint.Force>Settings.BreakForce||Settings.BreakTorque>0&&Joint.Torque>Settings.BreakTorque;
            if(!Snapped){ continue; }
            Joint.Broken=true;
            Joint.PointImpulse=Joint.TurnImpulse=default;
            Changed=true;
            this.MutableEvents.Add(new PhysicsEvent(Tick,BondPairId(Joint.StableId,0),PhysicsEventType.JointBroken,Joint.First.Entity,Joint.Second.Entity,Joint.Force,default));
        }
        if(Changed){ this.RefreshJoinedPairs(); }
        this.SolvingJoints.Clear();
    }

    private ulong HashJoints(ulong Hash,ulong Prime){
        foreach(var (Id,Joint) in this.Joints){
            Hash=(Hash^Id^(Joint.Broken?0x4aUL:0x4bUL))*Prime;
            foreach(var Value in (ReadOnlySpan<Logical.Vector3>)[Joint.PointImpulse,Joint.TurnImpulse]){
                Hash=HashScalar(Hash,Value.R,Prime);
                Hash=HashScalar(Hash,Value.U,Prime);
                Hash=HashScalar(Hash,Value.F,Prime);
            }
        }
        return Hash;
    }

    /// <summary>関節 1 つの、このティックの姿勢。</summary>
    private readonly struct JointPose {
        internal readonly Logical.Vector3 FirstArm;
        internal readonly Logical.Vector3 SecondArm;
        internal readonly LogicalQuaternion FirstFrame;
        internal readonly LogicalQuaternion SecondFrame;
        /// <summary>1 つ目の点から見た 2 つ目の点。</summary>
        internal readonly Logical.Vector3 Gap;
        internal JointPose(JointConstraint Joint){
            if(!Joint.First.Rotation.TryRotate(Joint.Placement.FirstPoint,out this.FirstArm)||!Joint.Second.Rotation.TryRotate(Joint.Placement.SecondPoint,out this.SecondArm)
                ||!LogicalQuaternion.TryMultiply(Joint.First.Rotation,Joint.Placement.FirstFrame,out var First)||!First.TryNormalize(out this.FirstFrame)
                ||!LogicalQuaternion.TryMultiply(Joint.Second.Rotation,Joint.Placement.SecondFrame,out var Second)||!Second.TryNormalize(out this.SecondFrame)){ throw new OverflowException(); }
            this.Gap=Joint.Second.Position+this.SecondArm-Joint.First.Position-this.FirstArm;
        }
        internal Logical.Vector3 Axis=>Rotate(this.FirstFrame,Logical.Vector3.UnitU);
        internal Logical.Vector3 SecondAxis=>Rotate(this.SecondFrame,Logical.Vector3.UnitU);
        /// <summary>1 つ目の向きを 2 つ目に重ねる回転（回転の向きと大きさ）。小さいときだけ正しい。</summary>
        internal Logical.Vector3 Twist {
            get {
                if(!LogicalQuaternion.TryMultiply(this.SecondFrame,this.FirstFrame.Conjugate(),out var Turn)){ throw new OverflowException(); }
                var Scale=LogicalScalar.FromInt64(Turn.W<0?-2:2);
                return new Logical.Vector3(Turn.R,Turn.U,Turn.F)*Scale;
            }
        }
        /// <summary>軸のまわりに、2 つ目が 1 つ目からどれだけ回っているか。-π から π。</summary>
        internal LogicalScalar AngleAboutAxis {
            get {
                if(!LogicalQuaternion.TryMultiply(this.FirstFrame.Conjugate(),this.SecondFrame,out var Turn)){ throw new OverflowException(); }
                if(Turn.U.IsZero&&Turn.W.IsZero){ return LogicalScalar.Zero; }
                if(!LogicalMath.TryAtan2(Turn.U,Turn.W,out var Half)){ throw new OverflowException(); }
                return LogicalMath.NormalizeRadians(Half*2);
            }
        }
        internal static Logical.Vector3 Rotate(LogicalQuaternion Rotation,Logical.Vector3 Value)=>Rotation.TryRotate(Value,out var Result)?Result:throw new OverflowException();
    }

    private sealed partial class ContactRowSolver {
        /// <summary>関節のある Island の反復回数。つなぐ拘束はまとめて直接解くので、反復は接触・範囲・モーターとの兼ね合いにだけ使う。</summary>
        private const int JointIterations=16;
        /// <summary>つなぐ拘束だけのときの回数。2 回目は、輪になったつなぎに足した柔らかさの分を直す。</summary>
        private const int HoldIterations=4;
        private const int JointPositionIterations=3;
        private static readonly LogicalScalar LimitRecovery=LogicalScalar.FromSingle(0.2f);

        private struct JointRow {
            internal Row Row;
            /// <summary>ばねの柔らかさ。0 なら硬い。</summary>
            internal LogicalScalar Softness;
            internal LogicalScalar Minimum;
            internal LogicalScalar Maximum;
            /// <summary>剛体を回す力の分。支えた力を知らせるのに使う。</summary>
            internal Logical.Vector3 Twist;
        }

        [System.Runtime.CompilerServices.InlineArray(6)]
        private struct HoldAxes { private Logical.Vector3 First; }

        [System.Runtime.CompilerServices.InlineArray(36)]
        private struct HoldMatrix { private LogicalScalar First; }

        [System.Runtime.CompilerServices.InlineArray(6)]
        private struct HoldVector { private LogicalScalar First; }

        private struct JointWork {
            internal JointConstraint Joint;
            internal int First;
            internal int Second;
            internal Logical.Vector3 FirstArm;
            internal Logical.Vector3 SecondArm;
            /// <summary>動きを止める向き。1 つの関節の分は、まとめて直接解く。別々に解くと、腕の長い関節がいつまでも収束しない。</summary>
            internal HoldAxes Axes;
            /// <summary>ほかの関節を考えないときの、支える力積から速度への行列と、その逆。</summary>
            internal HoldMatrix Response;
            internal HoldMatrix Inverse;
            /// <summary>直接解くときの、右辺と答え。</summary>
            internal HoldVector Value;
            internal int Holds;
            /// <summary>先頭からこの数までは点の向き、残りは回る向き。</summary>
            internal int PointHolds;
            internal Logical.Vector3 FixedPoint;
            internal Logical.Vector3 FixedTurn;
            internal Logical.Vector3 PointImpulse;
            internal Logical.Vector3 TurnImpulse;
            internal int Start;
            internal int End;
        }

        private JointWork[] JointWorks=[];
        private JointRow[] JointRows=[];
        private int JointRowCount;

        internal static bool CanJoin(Body Body)=>Body.RigidBody is not { MotionType:PhysicsMotionType.Dynamic,Mass:var Mass }
            ||Mass>=MinimumMass&&Mass<=MaximumMass;

        /// <summary>
        /// 強く引かれた軽い物は、つなぐ点のまわりで刻みより速く震え、そのままでは刻むたびに揺れが育って鎖がちぎれる。直前の刻みに支えた力から
        /// 震えの硬さを求め、その分だけ回りにくくする。ゆっくりした揺れはほとんど変わらず、速い震えだけが刻みで追える速さに収まる。
        /// </summary>
        private void SteadyJoints(List<JointConstraint>Joints,LogicalScalar DeltaSeconds){
            foreach(var Joint in Joints){
                if(Joint.PointImpulse==Logical.Vector3.Zero){ continue; }
                var Pose=new JointPose(Joint);
                var FirstArm=Pose.FirstArm;
                if(Joint.Settings.Type==JointType.Slider){ FirstArm+=Pose.Gap; }
                if(IsMoving(Joint.First)){ this.Steady(Joint.First.SolverSlot,FirstArm,-Joint.PointImpulse,DeltaSeconds); }
                if(IsMoving(Joint.Second)){ this.Steady(Joint.Second.SolverSlot,Pose.SecondArm,Joint.PointImpulse,DeltaSeconds); }
            }
        }

        private void Steady(int Slot,Logical.Vector3 Arm,Logical.Vector3 Impulse,LogicalScalar DeltaSeconds){
            // 押されているとき（腕の内向き）は震えない。
            var Added=Logical.Vector3.Dot(Arm,Impulse)*DeltaSeconds;
            if(Added<=LogicalScalar.Zero||!Arm.TryNormalize(out var Axis)){ return; }
            ref var Motion=ref this.Motions[Slot];
            if(!TryInvert(Motion.InverseInertiaR,Motion.InverseInertiaU,Motion.InverseInertiaF,out var R,out var U,out var F)){ return; }
            // 腕の軸のまわりだけは、引かれても震えない。
            R+=(Logical.Vector3.UnitR-Axis*Axis.R)*Added;
            U+=(Logical.Vector3.UnitU-Axis*Axis.U)*Added;
            F+=(Logical.Vector3.UnitF-Axis*Axis.F)*Added;
            if(!TryInvert(R,U,F,out R,out U,out F)){ return; }
            Motion.InverseInertiaR=R;
            Motion.InverseInertiaU=U;
            Motion.InverseInertiaF=F;
        }

        /// <summary>対称な 3×3 の逆行列。小さな慣性でも桁を失わないよう、大きさを 1 くらいにそろえてから求める。</summary>
        private static bool TryInvert(Logical.Vector3 R,Logical.Vector3 U,Logical.Vector3 F,out Logical.Vector3 InverseR,out Logical.Vector3 InverseU,out Logical.Vector3 InverseF){
            InverseR=InverseU=InverseF=default;
            var Size=R.R+U.U+F.F;
            if(Size<=LogicalScalar.Zero){ return false; }
            R/=Size;
            U/=Size;
            F/=Size;
            var Volume=Logical.Vector3.Dot(R,Logical.Vector3.Cross(U,F));
            if(Volume<=SmallestPivot){ return false; }
            InverseR=Logical.Vector3.Cross(U,F)/Volume/Size;
            InverseU=Logical.Vector3.Cross(F,R)/Volume/Size;
            InverseF=Logical.Vector3.Cross(R,U)/Volume/Size;
            return true;
        }

        private void BuildJoints(List<JointConstraint>Joints,LogicalScalar DeltaSeconds){
            if(this.JointWorks.Length<Joints.Count){ this.JointWorks=new JointWork[Math.Max(Joints.Count,this.JointWorks.Length*2)]; }
            this.JointRowCount=0;
            for(var Index=0;Index<Joints.Count;Index++){ this.BuildJoint(ref this.JointWorks[Index],Joints[Index],DeltaSeconds); }
            this.FactorHolds(Joints.Count);
        }

        private void BuildJoint(ref JointWork Work,JointConstraint Joint,LogicalScalar DeltaSeconds){
            var Settings=Joint.Settings;
            var First=Joint.First;
            var Second=Joint.Second;
            var Pose=new JointPose(Joint);
            Work=default;
            Work.Joint=Joint;
            Work.First=IsMoving(First)?First.SolverSlot:-1;
            Work.Second=IsMoving(Second)?Second.SolverSlot:-1;
            Work.FirstArm=Pose.FirstArm;
            Work.SecondArm=Pose.SecondArm;
            if(Work.First<0){
                Work.FixedPoint-=PointVelocity(First,First.Position+Pose.FirstArm);
                Work.FixedTurn-=First.Velocity.Angular;
            }
            if(Work.Second<0){
                Work.FixedPoint+=PointVelocity(Second,Second.Position+Pose.SecondArm);
                Work.FixedTurn+=Second.Velocity.Angular;
            }
            var Side=JointPose.Rotate(Pose.FirstFrame,Logical.Vector3.UnitR);
            var Across=JointPose.Rotate(Pose.FirstFrame,Logical.Vector3.UnitF);
            // 直動は 2 つ目の点で支えるので、引き出した分だけ 1 つ目の腕が伸びる。
            if(Settings.Type==JointType.Slider){ Work.FirstArm+=Pose.Gap; }
            switch(Settings.Type){
                case JointType.Hinge:this.BuildHolds(ref Work,3,Logical.Vector3.UnitR,Logical.Vector3.UnitU,Logical.Vector3.UnitF,Side,Across);break;
                case JointType.Ball:this.BuildHolds(ref Work,3,Logical.Vector3.UnitR,Logical.Vector3.UnitU,Logical.Vector3.UnitF);break;
                case JointType.Fixed:this.BuildHolds(ref Work,3,Logical.Vector3.UnitR,Logical.Vector3.UnitU,Logical.Vector3.UnitF,Logical.Vector3.UnitR,Logical.Vector3.UnitU,Logical.Vector3.UnitF);break;
                case JointType.Slider:this.BuildHolds(ref Work,2,Side,Across,Logical.Vector3.UnitR,Logical.Vector3.UnitU,Logical.Vector3.UnitF);break;
                case JointType.Distance when Settings.Stiffness.IsZero&&!Settings.Limited&&Pose.Gap.TryNormalize(out var Along):this.BuildHolds(ref Work,1,Along);break;
            }
            Work.Start=this.JointRowCount;
            // 位置は解く前の速度で先へ進めてある。範囲とばねは、進める前の開きから数える。
            var Turning=Second.Velocity.Angular-First.Velocity.Angular;
            var Moving=PointVelocity(Second,Second.Position+Pose.SecondArm)-PointVelocity(First,Second.Position+Pose.SecondArm);
            switch(Settings.Type){
                case JointType.Hinge:{
                    var Axis=Pose.Axis;
                    this.AddDrive(ref Work,default,Axis,Pose.AngleAboutAxis-Logical.Vector3.Dot(Turning,Axis)*DeltaSeconds,
                        Settings.Limited,Settings.MinimumAngle,Settings.MaximumAngle,Settings.MotorTurnRate,Settings.RestAngle,Settings,DeltaSeconds);
                    break;
                }
                case JointType.Ball:{
                    var Axis=Pose.Axis;
                    var Other=Pose.SecondAxis;
                    var Bend=Logical.Vector3.Cross(Axis,Other);
                    if(Settings.SwingLimit>0&&LogicalScalar.TrySquareRoot(Bend.LengthSquared,out var Sine)&&Bend.TryNormalize(out var Hinge)
                        &&LogicalMath.TryAtan2(Sine,Logical.Vector3.Dot(Axis,Other),out var Swing)){
                        this.AddLimit(ref Work,default,Hinge,Swing-Logical.Vector3.Dot(Turning,Hinge)*DeltaSeconds,Settings.SwingLimit,true,DeltaSeconds);
                    }
                    if(Settings.Limited){
                        var Twist=Pose.AngleAboutAxis-Logical.Vector3.Dot(Turning,Other)*DeltaSeconds;
                        this.AddLimit(ref Work,default,Other,Twist,Settings.MinimumAngle,false,DeltaSeconds);
                        this.AddLimit(ref Work,default,Other,Twist,Settings.MaximumAngle,true,DeltaSeconds);
                    }
                    if(Settings.Stiffness>0||Settings.Damping>0){
                        // 始めの向きへ戻すばね。
                        var Offset=Pose.Twist;
                        foreach(var Direction in (ReadOnlySpan<Logical.Vector3>)[Logical.Vector3.UnitR,Logical.Vector3.UnitU,Logical.Vector3.UnitF]){
                            this.AddSpring(ref Work,default,Direction,Logical.Vector3.Dot(Offset,Direction)-Logical.Vector3.Dot(Turning,Direction)*DeltaSeconds,Settings,DeltaSeconds);
                        }
                    }
                    break;
                }
                case JointType.Slider:{
                    var Axis=Pose.Axis;
                    this.AddDrive(ref Work,Axis,default,Logical.Vector3.Dot(Pose.Gap,Axis)-Logical.Vector3.Dot(Moving,Axis)*DeltaSeconds,
                        Settings.Limited,Settings.MinimumDistance,Settings.MaximumDistance,Settings.MotorSpeed,Settings.RestDistance,Settings,DeltaSeconds);
                    break;
                }
                case JointType.Distance:{
                    if(Work.Holds!=0||!Pose.Gap.TryNormalize(out var Axis)){ break; }
                    var Between=PointVelocity(Second,Second.Position+Pose.SecondArm)-PointVelocity(First,First.Position+Pose.FirstArm);
                    var Length=Logical.Vector3.Dot(Pose.Gap,Axis)-Logical.Vector3.Dot(Between,Axis)*DeltaSeconds;
                    this.AddDrive(ref Work,Axis,default,Length,Settings.Limited,Settings.MinimumDistance,Settings.MaximumDistance,
                        Settings.MotorSpeed,Settings.RestDistance,Settings,DeltaSeconds);
                    break;
                }
            }
            Work.End=this.JointRowCount;
            // 前のティックに支えていた力から始める。支える向きの成分だけを引き継ぐ。
            for(var Index=0;Index<Work.Holds;Index++){
                var Axis=Work.Axes[Index];
                if(Index<Work.PointHolds){ Work.PointImpulse+=Axis*Logical.Vector3.Dot(Axis,Joint.PointImpulse); }
                else{ Work.TurnImpulse+=Axis*Logical.Vector3.Dot(Axis,Joint.TurnImpulse); }
            }
            this.ApplyHold(in Work,Work.PointImpulse,Work.TurnImpulse);
        }

        private void BuildHolds(ref JointWork Work,int PointHolds,params ReadOnlySpan<Logical.Vector3>Axes){
            var Count=Axes.Length;
            Span<LogicalScalar>Matrix=stackalloc LogicalScalar[36];
            for(var Column=0;Column<Count;Column++){
                var Axis=Axes[Column];
                Work.Axes[Column]=Axis;
                Logical.Vector3 Linear;
                Logical.Vector3 Angular;
                if(Column<PointHolds){
                    Linear=this.Respond(Work.First,Work.FirstArm,Axis)+this.Respond(Work.Second,Work.SecondArm,Axis);
                    Angular=(Work.First>=0?this.Motions[Work.First].Turn(Logical.Vector3.Cross(Work.FirstArm,Axis)):default)
                        +(Work.Second>=0?this.Motions[Work.Second].Turn(Logical.Vector3.Cross(Work.SecondArm,Axis)):default);
                }else{
                    var FirstTurn=Work.First>=0?this.Motions[Work.First].Turn(Axis):default;
                    var SecondTurn=Work.Second>=0?this.Motions[Work.Second].Turn(Axis):default;
                    Linear=Logical.Vector3.Cross(FirstTurn,Work.FirstArm)+Logical.Vector3.Cross(SecondTurn,Work.SecondArm);
                    Angular=FirstTurn+SecondTurn;
                }
                for(var Row=0;Row<Count;Row++){ Matrix[Row*6+Column]=Logical.Vector3.Dot(Axes[Row],Row<PointHolds?Linear:Angular); }
            }
            for(var Index=0;Index<36;Index++){ Work.Response[Index]=Matrix[Index]; }
            if(!TryInvert(Matrix,Count,ref Work.Inverse)){ return; }
            Work.Holds=Count;
            Work.PointHolds=PointHolds;
        }

        /// <summary>正定値の対称行列の逆行列。大きさのそろわない行（点と回転）は、対角が 1 になるようにそろえてから解く。</summary>
        private static bool TryInvert(Span<LogicalScalar>Matrix,int Count,ref HoldMatrix Inverse){
            Span<LogicalScalar>Scale=stackalloc LogicalScalar[6];
            for(var Index=0;Index<Count;Index++){
                if(Matrix[Index*7]<=LogicalScalar.Zero||!LogicalScalar.TrySquareRoot(Matrix[Index*7],out var Root)||Root.IsZero){ return false; }
                Scale[Index]=LogicalScalar.One/Root;
            }
            for(var Row=0;Row<Count;Row++){
                for(var Column=0;Column<Count;Column++){
                    Matrix[Row*6+Column]=Matrix[Row*6+Column]*Scale[Row]*Scale[Column];
                    Inverse[Row*6+Column]=Row==Column?LogicalScalar.One:LogicalScalar.Zero;
                }
            }
            for(var Pivot=0;Pivot<Count;Pivot++){
                var Value=Matrix[Pivot*7];
                if(Value<=SmallestPivot){ return false; }
                for(var Column=0;Column<Count;Column++){
                    Matrix[Pivot*6+Column]/=Value;
                    Inverse[Pivot*6+Column]/=Value;
                }
                for(var Row=0;Row<Count;Row++){
                    var Factor=Matrix[Row*6+Pivot];
                    if(Row==Pivot||Factor.IsZero){ continue; }
                    for(var Column=0;Column<Count;Column++){
                        Matrix[Row*6+Column]-=Factor*Matrix[Pivot*6+Column];
                        Inverse[Row*6+Column]-=Factor*Inverse[Pivot*6+Column];
                    }
                }
            }
            for(var Row=0;Row<Count;Row++){
                for(var Column=0;Column<Count;Column++){ Inverse[Row*6+Column]=Inverse[Row*6+Column]*Scale[Row]*Scale[Column]; }
            }
            return true;
        }
        private static readonly LogicalScalar SmallestPivot=LogicalScalar.FromRatio(1,1<<30);

        /// <summary>腕の先に単位の力積を加えたときに、その点の速度がどう変わるか。</summary>
        private Logical.Vector3 Respond(int Slot,Logical.Vector3 Arm,Logical.Vector3 Unit){
            if(Slot<0){ return default; }
            ref var Motion=ref this.Motions[Slot];
            return Unit*Motion.InverseMass+Logical.Vector3.Cross(Motion.Turn(Logical.Vector3.Cross(Arm,Unit)),Arm);
        }

        /// <summary>1 つの剛体に、支える向きの単位の力積を加えたときの速度の変わり方。</summary>
        private void PushHold(in JointWork Work,int Index,int Slot,out Logical.Vector3 Linear,out Logical.Vector3 Angular){
            ref var Motion=ref this.Motions[Slot];
            var Axis=Slot==Work.First?-Work.Axes[Index]:Work.Axes[Index];
            if(Index<Work.PointHolds){
                Linear=Axis*Motion.InverseMass;
                Angular=Motion.Turn(Logical.Vector3.Cross(Slot==Work.First?Work.FirstArm:Work.SecondArm,Axis));
            }else{
                Linear=default;
                Angular=Motion.Turn(Axis);
            }
        }

        private static LogicalScalar MeasureHold(in JointWork Work,int Index,Logical.Vector3 Point,Logical.Vector3 Turn)=>
            Logical.Vector3.Dot(Work.Axes[Index],Index<Work.PointHolds?Point:Turn);

        private readonly record struct HoldLink(int Other,int Cell);
        private sealed class HoldNode {
            internal readonly List<int>Near=[];
            /// <summary>自分より後に消す関節と、その間の行列。</summary>
            internal readonly List<HoldLink>Links=[];
            internal HoldMatrix Pivot;
            internal bool Done;
        }
        private HoldNode[] HoldNodes=[];
        private int[] HoldOrder=[];
        private int HoldCount;
        /// <summary>関節 2 つの間の行列。行が番号の大きいほう、列が小さいほう。</summary>
        private HoldMatrix[] HoldCells=[];
        private readonly Dictionary<(int Small,int Large),int>HoldCellByPair=[];
        /// <summary>輪になったつなぎでは、同じ動きを 2 重に止める。わずかな柔らかさを足して、力が決まるようにする。</summary>
        private static readonly LogicalScalar HoldSoftness=LogicalScalar.FromRatio((1<<17)+1,1<<17);

        private int CellOf(int Left,int Right){
            var Pair=Left<Right?(Left,Right):(Right,Left);
            if(this.HoldCellByPair.TryGetValue(Pair,out var Cell)){ return Cell; }
            Cell=this.HoldCellByPair.Count;
            if(Cell==this.HoldCells.Length){ Array.Resize(ref this.HoldCells,Math.Max(16,Cell*2)); }
            this.HoldCells[Cell]=default;
            this.HoldCellByPair.Add(Pair,Cell);
            this.HoldNodes[Left].Near.Add(Right);
            this.HoldNodes[Right].Near.Add(Left);
            return Cell;
        }

        /// <summary>
        /// つなぐ拘束の全部を、1 つの連立方程式として分解する。反復だけで解くと、軽い鎖の先の重い物のように、力が端まで伝わらず鎖が伸び続ける。
        /// 端の関節から順に消すので、輪の無いつなぎ（鎖、人の体）では関節の数に比例した手間で済む。
        /// </summary>
        private void FactorHolds(int Count){
            this.HoldCount=0;
            this.HoldCellByPair.Clear();
            if(this.HoldNodes.Length<Count){
                var Old=this.HoldNodes.Length;
                Array.Resize(ref this.HoldNodes,Math.Max(Count,Old*2));
                for(var Index=Old;Index<this.HoldNodes.Length;Index++){ this.HoldNodes[Index]=new HoldNode(); }
                this.HoldOrder=new int[this.HoldNodes.Length];
            }
            for(var Index=0;Index<Count;Index++){
                var Node=this.HoldNodes[Index];
                Node.Near.Clear();
                Node.Links.Clear();
                Node.Done=this.JointWorks[Index].Holds==0;
                Node.Pivot=this.JointWorks[Index].Response;
                for(var Diagonal=0;Diagonal<this.JointWorks[Index].Holds;Diagonal++){ Node.Pivot[Diagonal*7]*=HoldSoftness; }
            }
            var Latest=new Dictionary<int,List<int>>();
            for(var Index=0;Index<Count;Index++){
                if(this.HoldNodes[Index].Done){ continue; }
                foreach(var Slot in (ReadOnlySpan<int>)[this.JointWorks[Index].First,this.JointWorks[Index].Second]){
                    if(Slot<0){ continue; }
                    if(!Latest.TryGetValue(Slot,out var Same)){ Latest.Add(Slot,Same=[]); }
                    foreach(var Earlier in Same){ this.AddCoupling(Earlier,Index,Slot); }
                    Same.Add(Index);
                }
            }
            for(;;){
                var Best=-1;
                for(var Index=0;Index<Count;Index++){
                    if(!this.HoldNodes[Index].Done&&(Best<0||this.HoldNodes[Index].Near.Count<this.HoldNodes[Best].Near.Count)){ Best=Index; }
                }
                if(Best<0){ break; }
                this.Eliminate(Best);
                this.HoldOrder[this.HoldCount++]=Best;
            }
        }

        /// <summary>同じ剛体につながる 2 つの関節が、互いの速度へ与える影響。</summary>
        private void AddCoupling(int Small,int Large,int Slot){
            // 表は、番号を取るときに広がることがある。
            var CellIndex=this.CellOf(Small,Large);
            ref var Cell=ref this.HoldCells[CellIndex];
            ref var Left=ref this.JointWorks[Small];
            ref var Right=ref this.JointWorks[Large];
            var Arm=Slot==Right.First?Right.FirstArm:Right.SecondArm;
            for(var Column=0;Column<Left.Holds;Column++){
                this.PushHold(in Left,Column,Slot,out var Linear,out var Angular);
                var Point=Linear+Logical.Vector3.Cross(Angular,Arm);
                for(var Row=0;Row<Right.Holds;Row++){
                    var Change=MeasureHold(in Right,Row,Point,Angular);
                    Cell[Row*6+Column]+=Slot==Right.First?-Change:Change;
                }
            }
        }

        private void Eliminate(int Index){
            var Node=this.HoldNodes[Index];
            var Size=this.JointWorks[Index].Holds;
            Node.Done=true;
            Span<LogicalScalar>Matrix=stackalloc LogicalScalar[36];
            for(var Cell=0;Cell<36;Cell++){ Matrix[Cell]=Node.Pivot[Cell]; }
            if(!TryInvert(Matrix,Size,ref Node.Pivot)){ Node.Pivot=default; }
            foreach(var Other in Node.Near){
                Node.Links.Add(new(Other,this.CellOf(Index,Other)));
                this.HoldNodes[Other].Near.Remove(Index);
            }
            Span<LogicalScalar>Scaled=stackalloc LogicalScalar[36];
            for(var First=0;First<Node.Links.Count;First++){
                var Left=Node.Links[First];
                var Rows=this.JointWorks[Left.Other].Holds;
                Scaled.Clear();
                for(var Row=0;Row<Rows;Row++){
                    for(var Middle=0;Middle<Size;Middle++){
                        var Value=Cross(ref this.HoldCells[Left.Cell],Left.Other>Index,Row,Middle);
                        if(Value.IsZero){ continue; }
                        for(var Column=0;Column<Size;Column++){ Scaled[Row*6+Column]+=Value*Node.Pivot[Middle*6+Column]; }
                    }
                }
                for(var Second=First;Second<Node.Links.Count;Second++){
                    var Right=Node.Links[Second];
                    var Columns=this.JointWorks[Right.Other].Holds;
                    var Fill=First==Second?-1:this.CellOf(Left.Other,Right.Other);
                    for(var Row=0;Row<Rows;Row++){
                        for(var Column=0;Column<Columns;Column++){
                            var Value=LogicalScalar.Zero;
                            for(var Middle=0;Middle<Size;Middle++){ Value+=Scaled[Row*6+Middle]*Cross(ref this.HoldCells[Right.Cell],Right.Other>Index,Column,Middle); }
                            if(Fill<0){ this.HoldNodes[Left.Other].Pivot[Row*6+Column]-=Value; }
                            else if(Left.Other>Right.Other){ this.HoldCells[Fill][Row*6+Column]-=Value; }
                            else{ this.HoldCells[Fill][Column*6+Row]-=Value; }
                        }
                    }
                }
            }
        }

        private static LogicalScalar Cross(ref HoldMatrix Cell,bool Stored,int Row,int Column){
            if(Stored){ return Cell[Row*6+Column]; }
            return Cell[Column*6+Row];
        }

        /// <summary>分解した連立方程式で、<see cref="JointWork.Value"/> の右辺を力積に置き換える。</summary>
        private void SolveHoldValues(){
            for(var Step=0;Step<this.HoldCount;Step++){
                var Index=this.HoldOrder[Step];
                var Node=this.HoldNodes[Index];
                if(Node.Links.Count==0){ continue; }
                var Value=this.JointWorks[Index].Value;
                Multiply(ref Node.Pivot,this.JointWorks[Index].Holds,ref Value);
                foreach(var Link in Node.Links){
                    ref var Other=ref this.JointWorks[Link.Other];
                    for(var Row=0;Row<Other.Holds;Row++){
                        for(var Column=0;Column<this.JointWorks[Index].Holds;Column++){
                            Other.Value[Row]-=Cross(ref this.HoldCells[Link.Cell],Link.Other>Index,Row,Column)*Value[Column];
                        }
                    }
                }
            }
            for(var Step=this.HoldCount-1;Step>=0;Step--){
                var Index=this.HoldOrder[Step];
                var Node=this.HoldNodes[Index];
                ref var Work=ref this.JointWorks[Index];
                foreach(var Link in Node.Links){
                    ref var Other=ref this.JointWorks[Link.Other];
                    for(var Row=0;Row<Other.Holds;Row++){
                        for(var Column=0;Column<Work.Holds;Column++){
                            Work.Value[Column]-=Cross(ref this.HoldCells[Link.Cell],Link.Other>Index,Row,Column)*Other.Value[Row];
                        }
                    }
                }
                Multiply(ref Node.Pivot,Work.Holds,ref Work.Value);
            }
        }

        private static void Multiply(ref HoldMatrix Matrix,int Size,ref HoldVector Value){
            var Input=Value;
            for(var Row=0;Row<Size;Row++){
                var Sum=LogicalScalar.Zero;
                for(var Column=0;Column<Size;Column++){ Sum+=Matrix[Row*6+Column]*Input[Column]; }
                Value[Row]=Sum;
            }
        }

        private static void ReadHold(in JointWork Work,out Logical.Vector3 Point,out Logical.Vector3 Turn){
            Point=default;
            Turn=default;
            for(var Index=0;Index<Work.Holds;Index++){
                if(Index<Work.PointHolds){ Point+=Work.Axes[Index]*Work.Value[Index]; }
                else{ Turn+=Work.Axes[Index]*Work.Value[Index]; }
            }
        }

        private ref JointRow AddRow(ref JointWork Work,Logical.Vector3 Direction,Logical.Vector3 Spin){
            if(this.JointRowCount==this.JointRows.Length){ Array.Resize(ref this.JointRows,Math.Max(32,this.JointRows.Length*2)); }
            ref var Added=ref this.JointRows[this.JointRowCount++];
            Added=default;
            Added.Minimum=-Unlimited;
            Added.Maximum=Unlimited;
            // 自分のつなぐ拘束を壊さない力に直す。回す力だけで見積もると、支点から遠い物の重さを軽く見て、端で止まらない。
            var Linear=this.Respond(Work.First,Work.FirstArm,Direction)+this.Respond(Work.Second,Work.SecondArm,Direction);
            var Angular=default(Logical.Vector3);
            if(Work.First>=0){
                ref var Motion=ref this.Motions[Work.First];
                var Turned=Motion.Turn(Spin);
                Angular+=Motion.Turn(Logical.Vector3.Cross(Work.FirstArm,Direction))+Turned;
                Linear+=Logical.Vector3.Cross(Turned,Work.FirstArm);
            }
            if(Work.Second>=0){
                ref var Motion=ref this.Motions[Work.Second];
                var Turned=Motion.Turn(Spin);
                Angular+=Motion.Turn(Logical.Vector3.Cross(Work.SecondArm,Direction))+Turned;
                Linear+=Logical.Vector3.Cross(Turned,Work.SecondArm);
            }
            for(var Index=0;Index<Work.Holds;Index++){ Work.Value[Index]=-MeasureHold(in Work,Index,Linear,Angular); }
            Multiply(ref Work.Inverse,Work.Holds,ref Work.Value);
            ReadHold(in Work,out var HeldPoint,out var HeldTurn);
            Direction+=HeldPoint;
            Spin+=HeldTurn;
            Added.Twist=Spin;
            ref var Row=ref Added.Row;
            Row.Axis=Direction;
            var Effective=LogicalScalar.Zero;
            if(Work.First>=0){
                ref var Motion=ref this.Motions[Work.First];
                Row.FirstLever=Logical.Vector3.Cross(Work.FirstArm,Direction)+Spin;
                Row.FirstTurn=Motion.Turn(Row.FirstLever);
                Effective+=Logical.Vector3.Dot(Row.FirstLever,Row.FirstTurn)+Direction.LengthSquared*Motion.InverseMass;
            }
            if(Work.Second>=0){
                ref var Motion=ref this.Motions[Work.Second];
                Row.SecondLever=Logical.Vector3.Cross(Work.SecondArm,Direction)+Spin;
                Row.SecondTurn=Motion.Turn(Row.SecondLever);
                Effective+=Logical.Vector3.Dot(Row.SecondLever,Row.SecondTurn)+Direction.LengthSquared*Motion.InverseMass;
            }
            if(Effective>LogicalScalar.Zero){ Row.InverseEffective=LogicalScalar.One/Effective; }
            Row.Target=-Logical.Vector3.Dot(Work.FixedTurn,Spin)-Logical.Vector3.Dot(Work.FixedPoint,Direction);
            return ref Added;
        }

        private static readonly LogicalScalar Unlimited=LogicalScalar.FromInt64(1L<<40);

        private void AddLimit(ref JointWork Work,Logical.Vector3 Direction,Logical.Vector3 Spin,LogicalScalar Now,LogicalScalar Limit,bool Upper,LogicalScalar DeltaSeconds){
            ref var Added=ref this.AddRow(ref Work,Direction,Spin);
            var Room=Limit-Now;
            // まだ届いていなければ、次に端へ着く速さまでは許す。越えていれば、少しずつ戻す。
            var Beyond=Upper?Room<LogicalScalar.Zero:Room>LogicalScalar.Zero;
            Added.Row.Target+=Beyond?Room*LimitRecovery/DeltaSeconds:Room/DeltaSeconds;
            if(Upper){ Added.Maximum=LogicalScalar.Zero; }
            else{ Added.Minimum=LogicalScalar.Zero; }
        }

        private void AddSpring(ref JointWork Work,Logical.Vector3 Direction,Logical.Vector3 Spin,LogicalScalar Offset,in Joint Settings,LogicalScalar DeltaSeconds){
            // 陰的に解くので、硬いばねでも発散しない。
            var Give=DeltaSeconds*(Settings.Damping+DeltaSeconds*Settings.Stiffness);
            if(Give<=LogicalScalar.Zero){ return; }
            ref var Added=ref this.AddRow(ref Work,Direction,Spin);
            Added.Softness=LogicalScalar.One/Give;
            Added.Row.Target-=Offset*DeltaSeconds*Settings.Stiffness*Added.Softness;
            if(!Added.Row.InverseEffective.IsZero){ Added.Row.InverseEffective=LogicalScalar.One/(LogicalScalar.One/Added.Row.InverseEffective+Added.Softness); }
        }

        private void AddDrive(ref JointWork Work,Logical.Vector3 Direction,Logical.Vector3 Spin,LogicalScalar Now,
            bool Limited,LogicalScalar Minimum,LogicalScalar Maximum,LogicalScalar Speed,LogicalScalar Rest,in Joint Settings,LogicalScalar DeltaSeconds){
            this.AddSpring(ref Work,Direction,Spin,Now-Rest,in Settings,DeltaSeconds);
            if(Settings.MotorForce>0){
                ref var Motor=ref this.AddRow(ref Work,Direction,Spin);
                Motor.Row.Target+=Speed;
                Motor.Maximum=Settings.MotorForce*DeltaSeconds;
                Motor.Minimum=-Motor.Maximum;
            }
            if(!Limited){ return; }
            this.AddLimit(ref Work,Direction,Spin,Now,Minimum,false,DeltaSeconds);
            this.AddLimit(ref Work,Direction,Spin,Now,Maximum,true,DeltaSeconds);
        }

        private void ApplyHold(in JointWork Work,Logical.Vector3 Point,Logical.Vector3 Turn){
            if(Work.First>=0){
                ref var Motion=ref this.Motions[Work.First];
                Motion.Linear-=Point*Motion.InverseMass;
                Motion.Angular-=Motion.Turn(Logical.Vector3.Cross(Work.FirstArm,Point)+Turn);
            }
            if(Work.Second>=0){
                ref var Motion=ref this.Motions[Work.Second];
                Motion.Linear+=Point*Motion.InverseMass;
                Motion.Angular+=Motion.Turn(Logical.Vector3.Cross(Work.SecondArm,Point)+Turn);
            }
        }

        private void SolveJoint(ref JointWork Work){
            for(var Index=Work.Start;Index<Work.End;Index++){
                ref var Joint=ref this.JointRows[Index];
                ref var Row=ref Joint.Row;
                var Change=this.Correction(in Row,Work.First,Work.Second);
                if(!Joint.Softness.IsZero){ Change-=Joint.Softness*Row.Impulse*Row.InverseEffective; }
                var Next=Clamp(Row.Impulse+Change,Joint.Minimum,Joint.Maximum);
                this.Apply(in Row,Work.First,Work.Second,Next-Row.Impulse);
                Row.Impulse=Next;
            }
        }

        private void SolveHolds(int Count){
            if(this.HoldCount==0){ return; }
            for(var Index=0;Index<Count;Index++){
                ref var Work=ref this.JointWorks[Index];
                var Point=Work.FixedPoint;
                var Turn=Work.FixedTurn;
                if(Work.Second>=0){
                    ref var Motion=ref this.Motions[Work.Second];
                    Point+=Motion.Linear+Logical.Vector3.Cross(Motion.Angular,Work.SecondArm);
                    Turn+=Motion.Angular;
                }
                if(Work.First>=0){
                    ref var Motion=ref this.Motions[Work.First];
                    Point-=Motion.Linear+Logical.Vector3.Cross(Motion.Angular,Work.FirstArm);
                    Turn-=Motion.Angular;
                }
                for(var Axis=0;Axis<Work.Holds;Axis++){ Work.Value[Axis]=-MeasureHold(in Work,Axis,Point,Turn); }
            }
            this.SolveHoldValues();
            for(var Index=0;Index<Count;Index++){
                ref var Work=ref this.JointWorks[Index];
                ReadHold(in Work,out var Point,out var Turn);
                Work.PointImpulse+=Point;
                Work.TurnImpulse+=Turn;
                this.ApplyHold(in Work,Point,Turn);
            }
        }

        /// <summary>解いた力を関節へ返す。支えた力には、範囲の端・ばね・モーターの分も含める。</summary>
        private void PublishJoints(int Count,LogicalScalar DeltaSeconds){
            for(var Index=0;Index<Count;Index++){
                ref var Work=ref this.JointWorks[Index];
                var TotalPoint=Work.PointImpulse;
                var TotalTurn=Work.TurnImpulse;
                for(var RowIndex=Work.Start;RowIndex<Work.End;RowIndex++){
                    ref var Joint=ref this.JointRows[RowIndex];
                    TotalPoint+=Joint.Row.Axis*Joint.Row.Impulse;
                    TotalTurn+=Joint.Twist*Joint.Row.Impulse;
                }
                Work.Joint.PointImpulse=Work.PointImpulse;
                Work.Joint.TurnImpulse=Work.TurnImpulse;
                Work.Joint.Force=Length(TotalPoint)/DeltaSeconds;
                Work.Joint.Torque=Length(TotalTurn)/DeltaSeconds;
            }
        }

        /// <summary>つなぐ点と向きのずれを、位置だけで直す。速度には足さないので、直しても揺れが増えない。</summary>
        private void AlignJoints(int Count){
            for(var Index=0;Index<Count;Index++){
                ref var Work=ref this.JointWorks[Index];
                var Pose=new JointPose(Work.Joint);
                if(Work.Joint.Settings.Type==JointType.Distance){
                    this.AlignDistance(ref Work,in Pose);
                    continue;
                }
                var Tilt=Work.Joint.Settings.Type switch {
                    JointType.Hinge=>Logical.Vector3.Cross(Pose.Axis,Pose.SecondAxis),
                    JointType.Ball=>default,
                    _=>Pose.Twist,
                };
                for(var Axis=0;Axis<Work.Holds;Axis++){ Work.Value[Axis]=-MeasureHold(in Work,Axis,Pose.Gap,Tilt); }
            }
            this.SolveHoldValues();
            for(var Index=0;Index<Count;Index++){
                ref var Work=ref this.JointWorks[Index];
                if(Work.Holds==0){ continue; }
                ReadHold(in Work,out var Point,out var Turn);
                this.Shift(in Work,Point,Turn);
            }
        }

        private void AlignDistance(ref JointWork Work,in JointPose Pose){
            var Settings=Work.Joint.Settings;
            if(!Settings.Limited&&!Settings.Stiffness.IsZero||!Pose.Gap.TryNormalize(out var Axis)){ return; }
            var Span=Logical.Vector3.Dot(Pose.Gap,Axis);
            if(Work.Holds!=0){
                Work.Value[0]=(Settings.RestDistance-Span)*Logical.Vector3.Dot(Axis,Work.Axes[0]);
                return;
            }
            // 端に届いていないひもは、そのままにする。
            var Wanted=Clamp(Span,Settings.MinimumDistance,Settings.MaximumDistance);
            if(!Settings.Limited){ Wanted=Settings.RestDistance; }
            Work.FirstArm=Pose.FirstArm;
            Work.SecondArm=Pose.SecondArm;
            var Effective=Logical.Vector3.Dot(Axis,this.Respond(Work.First,Pose.FirstArm,Axis)+this.Respond(Work.Second,Pose.SecondArm,Axis));
            if(Span==Wanted||Effective<=LogicalScalar.Zero){ return; }
            this.Shift(in Work,Axis*((Wanted-Span)/Effective),default);
        }

        private void Shift(in JointWork Work,Logical.Vector3 Point,Logical.Vector3 Turn){
            if(Work.First>=0){
                ref var Motion=ref this.Motions[Work.First];
                this.Push(Work.First,-Point*Motion.InverseMass);
                this.Rotate(Work.First,-Motion.Turn(Logical.Vector3.Cross(Work.FirstArm,Point)+Turn));
            }
            if(Work.Second>=0){
                ref var Motion=ref this.Motions[Work.Second];
                this.Push(Work.Second,Point*Motion.InverseMass);
                this.Rotate(Work.Second,Motion.Turn(Logical.Vector3.Cross(Work.SecondArm,Point)+Turn));
            }
        }

        private void Rotate(int Slot,Logical.Vector3 Turn){
            var Body=this.Motions[Slot].Body;
            Body.Rotation=IntegrateRotation(Body.Rotation,Turn,LogicalScalar.One);
        }

        private static void Measure(JointConstraint Joint){
            var Pose=new JointPose(Joint);
            Joint.Position=Joint.Settings.Type switch {
                JointType.Slider=>Logical.Vector3.Dot(Pose.Gap,Pose.Axis),
                JointType.Distance=>Length(Pose.Gap),
                _=>Pose.AngleAboutAxis,
            };
        }
    }
}
