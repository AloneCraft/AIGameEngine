using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.World;
using SimulationCommand=AIGameEngine.Runtime.Simulation.SimulationCommand<AIGameEngine.Runtime.Physics.PhysicsCommand>;

namespace AIGameEngine.Runtime.Physics;

public sealed partial class DeterministicPhysicsWorld {
    /// <summary>
    /// このティックのボディ対の接触パッチを保存する（M0124：面の向きごとに1つ、最も深いものが先）。形状要素と法線（約18度以内）が前ティックのパッチと一致するパッチは、そのパッチのウォームスタート済み
    /// 力積を要素ごとに引き継ぐ。一致しない場合はゼロから始める。同じボディ対に同一ティック中2つ目の接触（CCD の接触に続いて狭域判定の接触が発生する場合など）があるときは、より深い場合に限って先の接触を
    /// 置き換える。
    /// </summary>
    private void AddContact(Body First,Body Second,List<PhysicsContactCandidate>Candidates){
        this.TryGetContact((First.StableId,Second.StableId),out CachedContact? Known);
        this.AddContact(First,Second,Known,CollectionsMarshal.AsSpan(Candidates));
    }

    /// <param name="Known">この組の、前からある接触。なければ null。</param>
    private void AddContact(Body First,Body Second,CachedContact? Known,ReadOnlySpan<PhysicsContactCandidate>Candidates){
        var Contact=Known;
        if(Contact is null){
            Contact=new CachedContact(First,Second);
            this.ContactCache.Add((First.StableId,Second.StableId),Contact);
        }
        var Deepest=LogicalScalar.Zero;
        foreach(var Candidate in Candidates){ if(Candidate.Penetration>Deepest){ Deepest=Candidate.Penetration; } }
        if(Contact.Active&&Contact.MaximumPenetration>=Deepest){ return; }
        Array.Copy(Contact.Points,Contact.Previous,Contact.PointCount);
        var PreviousPatches=Contact.Patches;
        Span<bool>Taken=stackalloc bool[PhysicsNarrowPhase.MaximumContactPatches];
        Span<int>PreviousStart=stackalloc int[PhysicsNarrowPhase.MaximumContactPatches];
        Span<int>PreviousCount=stackalloc int[PhysicsNarrowPhase.MaximumContactPatches];
        Span<uint>PreviousFeature=stackalloc uint[PhysicsNarrowPhase.MaximumContactPatches];
        Span<Logical.Vector3>PreviousNormal=stackalloc Logical.Vector3[PhysicsNarrowPhase.MaximumContactPatches];
        for(var Patch=0;Patch<PreviousPatches;Patch++){
            PreviousStart[Patch]=Contact.PatchStart[Patch];
            PreviousCount[Patch]=Contact.PatchCount[Patch];
            PreviousFeature[Patch]=Contact.PatchFeature[Patch];
            PreviousNormal[Patch]=Contact.PatchNormal[Patch];
        }
        Array.Clear(Contact.Points,0,Contact.PointCount);
        var Count=0;
        var Patches=0;
        foreach(var Candidate in Candidates){
            if(Patches==PhysicsNarrowPhase.MaximumContactPatches||Count+Candidate.Count>Contact.Points.Length){ break; }
            Logical.Vector3 Normal=Candidate.Normal.TryNormalize(out Logical.Vector3 Unit)?Unit:Logical.Vector3.UnitU;
            var Match=-1;
            for(var Patch=0;Patch<PreviousPatches&&Match<0;Patch++){
                if(!Taken[Patch]&&PreviousFeature[Patch]==Candidate.FeatureId&&Logical.Vector3.Dot(PreviousNormal[Patch],Normal)>=LogicalScalar.FromSingle(0.95f)){ Match=Patch; }
            }
            if(Match>=0){ Taken[Match]=true; }
            Contact.PatchStart[Patches]=Count;
            Contact.PatchCount[Patches]=Candidate.Count;
            Contact.PatchFeature[Patches]=Candidate.FeatureId;
            Contact.PatchNormal[Patches]=Normal;
            for(int Index=0;Index<Candidate.Count;Index++){
                ref CachedPoint Point=ref Contact.Points[Count+Index];
                if(Match>=0&&Index<PreviousCount[Match]){ Point=Contact.Previous[PreviousStart[Match]+Index]; }
                Point.Normal=Normal;
                Point.Position=Candidate.GetPosition(Index);
                Point.Penetration=Candidate.GetPenetration(Index);
            }
            Count+=Candidate.Count;
            Patches++;
        }
        Contact.PointCount=Count;
        Contact.Patches=Patches;
        Contact.SphereArithmetic=Patches==1?Candidates[0].SphereArithmetic:null;
        Contact.IsTrigger=First.Collider.IsTrigger||Second.Collider.IsTrigger;
        Contact.Active=true;
        Contact.SolvedAtImpact=false;
    }

    /// <summary>
    /// ADR-0078/M0113：起きている動的ボディに触れたスリープ中のボディは起きる（押されているため）。起きている動的ボディが関与しない接触は解決しないので、静止中のボディは姿勢とスリープ状態を維持
    /// する。接触順に処理するため、同じ接触からは常に同じボディが起きる。
    /// </summary>
    private void SolveContacts(ulong Tick,LogicalScalar DeltaSeconds){
        this.CollectSolvingJoints(Tick);
        this.SolvingContacts.Clear();
        for(int ContactIndex=0;ContactIndex<this.ContactCache.Count;ContactIndex++){
            CachedContact Contact=this.ContactCache.Values[ContactIndex];
            if(!Contact.Active||Contact.IsTrigger||Contact.SolvedAtImpact){ continue; }
            var First=Contact.FirstResponse;
            var Second=Contact.SecondResponse;
            var FirstAwake=IsAwakeDynamic(First);
            var SecondAwake=IsAwakeDynamic(Second);
            if(FirstAwake&&Second.IsSleeping&&IsDynamic(Second)){ Wake(Second,Tick,this.MutableEvents);SecondAwake=true; }
            if(SecondAwake&&First.IsSleeping&&IsDynamic(First)){ Wake(First,Tick,this.MutableEvents);FirstAwake=true; }
            if(FirstAwake||SecondAwake){ this.SolvingContacts.Add(Contact); }
        }
        // 接触で起きた物に、関節でつながる物も起こす。
        this.CollectSolvingJoints(Tick);
        try {
            this.SolveIndependentContacts(DeltaSeconds);
        } finally {
            this.BreakJoints(Tick);
            this.SolvingContacts.Clear();
        }
    }

    private Body FindContactRoot(Body Body){
        Body Parent=this.ContactParents[Body];
        while(!ReferenceEquals(Body,Parent)){
            Body Grandparent=this.ContactParents[Parent];
            this.ContactParents[Body]=Grandparent;
            Body=Parent;
            Parent=Grandparent;
        }
        return Body;
    }

    private ContactIsland IslandOf(Body Body,ref int IslandCount){
        Body Root=this.FindContactRoot(Body);
        if(!this.ContactIslandByRoot.TryGetValue(Root,out var Island)){
            if(IslandCount==this.ContactIslands.Count){ this.ContactIslands.Add(new ContactIsland()); }
            Island=this.ContactIslands[IslandCount++];
            this.ContactIslandByRoot.Add(Root,Island);
        }
        return Island;
    }

    private void SolveIndependentContacts(LogicalScalar DeltaSeconds){
        int IslandCount=0;
        try {
            // 静的・キネマティックボディは読取り専用。反作用を受ける動的ボディだけを結合する。
            foreach(var Contact in this.SolvingContacts){
                Body First=Contact.FirstResponse,Second=Contact.SecondResponse;
                bool FirstDynamic=IsDynamic(First),SecondDynamic=IsDynamic(Second);
                if(FirstDynamic){ this.ContactParents.TryAdd(First,First); }
                if(SecondDynamic){ this.ContactParents.TryAdd(Second,Second); }
                if(!FirstDynamic||!SecondDynamic){ continue; }
                Body Left=this.FindContactRoot(First),Right=this.FindContactRoot(Second);
                if(Left.StableId<Right.StableId){ this.ContactParents[Right]=Left; }
                else if(Right.StableId<Left.StableId){ this.ContactParents[Left]=Right; }
            }
            foreach(var Joint in this.SolvingJoints){
                bool FirstDynamic=IsDynamic(Joint.First),SecondDynamic=IsDynamic(Joint.Second);
                if(FirstDynamic){ this.ContactParents.TryAdd(Joint.First,Joint.First); }
                if(SecondDynamic){ this.ContactParents.TryAdd(Joint.Second,Joint.Second); }
                if(!FirstDynamic||!SecondDynamic){ continue; }
                Body Left=this.FindContactRoot(Joint.First),Right=this.FindContactRoot(Joint.Second);
                if(Left.StableId<Right.StableId){ this.ContactParents[Right]=Left; }
                else if(Right.StableId<Left.StableId){ this.ContactParents[Left]=Right; }
            }
            // 接触キャッシュの安定 ID 順を各 Island の中でも維持する。
            foreach(var Contact in this.SolvingContacts){
                this.IslandOf(IsDynamic(Contact.FirstResponse)?Contact.FirstResponse:Contact.SecondResponse,ref IslandCount).Contacts.Add(Contact);
            }
            foreach(var Joint in this.SolvingJoints){ this.IslandOf(IsDynamic(Joint.First)?Joint.First:Joint.Second,ref IslandCount).Joints.Add(Joint); }
            var Recorder=AIGameEngine.Execution.FrameRecorder.Active;
            // 反復の回数は塊ごとに決まる。並列に解かないときも同じ塊に分けて、結果を並列数に頼らせない。
            if(IslandCount==1||this.MaximumContactWorkers==1||this.SolvingContacts.Count+this.SolvingJoints.Count<32){
                Recorder?.AddRows(this.SolvingContacts.Count);
                for(int Index=0;Index<IslandCount;Index++){
                    ContactIsland Island=this.ContactIslands[Index];
                    SolveContactIsland(Island.Contacts,Island.Joints,Island.Rows,DeltaSeconds);
                }
                return;
            }
            var (Started,Frame,Section)=Recorder is null?default:(System.Diagnostics.Stopwatch.GetTimestamp(),Recorder.CurrentFrame,Recorder.CurrentSection);
            Parallel.For(0,IslandCount,new ParallelOptions {
                MaxDegreeOfParallelism=this.MaximumContactWorkers,TaskScheduler=TaskScheduler.Default,
            },Index=>{
                ContactIsland Island=this.ContactIslands[Index];
                var IslandStarted=Recorder is null?0:System.Diagnostics.Stopwatch.GetTimestamp();
                try { SolveContactIsland(Island.Contacts,Island.Joints,Island.Rows,DeltaSeconds); }
                catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){ Island.Failure=ExceptionDispatchInfo.Capture(Error); }
                Recorder?.AddWork(Frame,Section,IslandStarted,1);
            });
            Recorder?.AddSplit(Started,this.SolvingContacts.Count,this.MaximumContactWorkers,IslandCount);
            for(int Index=0;Index<IslandCount;Index++){ this.ContactIslands[Index].Failure?.Throw(); }
        } finally {
            this.ContactParents.Clear();
            this.ContactIslandByRoot.Clear();
            for(int Index=0;Index<IslandCount;Index++){
                this.ContactIslands[Index].Contacts.Clear();
                this.ContactIslands[Index].Joints.Clear();
                this.ContactIslands[Index].Failure=null;
            }
        }
    }

    private static void SolveContactIsland(List<CachedContact> Contacts,List<JointConstraint> Joints,ContactRowSolver Rows,LogicalScalar DeltaSeconds){
        foreach(var Contact in Contacts){
            for(int PointIndex=0;PointIndex<Contact.PointCount;PointIndex++){ PrepareBounce(Contact,PointIndex,DeltaSeconds); }
        }
        if(Rows.TrySolve(Contacts,Joints,DeltaSeconds)){ return; }
        // 接触側に極端な質量や地形反作用がある場合は接触を逐次経路で解き、関節拘束は単独パスで維持する。
        foreach(var Contact in Contacts){
            for(int PointIndex=0;PointIndex<Contact.PointCount;PointIndex++){
                CachedPoint Point=Contact.Points[PointIndex];
                Logical.Vector3 WarmImpulse=Point.Normal*Point.NormalImpulse+Point.Tangent*Point.TangentImpulse;
                ApplyImpulse(Contact,Point,WarmImpulse);
            }
        }
        for(int Iteration=0;Iteration<8;Iteration++){
            foreach(var Contact in Contacts){
                for(int PointIndex=0;PointIndex<Contact.PointCount;PointIndex++){
                    SolveVelocity(Contact,PointIndex,DeltaSeconds);
                }
            }
        }
        for(int Iteration=0;Iteration<3;Iteration++){
            foreach(var Contact in Contacts){
                for(int PointIndex=0;PointIndex<Contact.PointCount;PointIndex++){ SolvePosition(Contact,PointIndex); }
            }
        }
        if(Joints.Count>0&&!Rows.TrySolve(EmptyContacts,Joints,DeltaSeconds)){
            foreach(var Joint in Joints){ Joint.PointImpulse=Joint.TurnImpulse=default; }
        }
    }
    private static readonly List<CachedContact>EmptyContacts=[];

    /// <summary>
    /// 普通の大きさの質量・慣性・速度だけから成る Island を、拘束の行に直して解く。反復の間に変わらない値（てこの腕、慣性、有効質量）は
    /// 行を作るときに 1 度だけ求める。摩擦は接触面の 2 方向の力積として持ち、摩擦円の中へ収めるので、すべる向きが変わっても支える力を失わない。
    /// 丸めで消える力積を持ち越す必要がある極端な値と、地形への反作用を集める接触は <see cref="TrySolve"/> が false を返し、逐次の経路で解く。
    /// </summary>
    private sealed partial class ContactRowSolver {
        private struct Motion {
            public Body Body;
            public Logical.Vector3 Linear;
            public Logical.Vector3 Angular;
            /// <summary>めり込みの押し戻しで、このティックに動いた量。</summary>
            public Logical.Vector3 Pushed;
            public LogicalScalar InverseMass;
            public Logical.Vector3 InverseInertiaR;
            public Logical.Vector3 InverseInertiaU;
            public Logical.Vector3 InverseInertiaF;
            public readonly Logical.Vector3 Turn(Logical.Vector3 Torque)=>new(Logical.Vector3.Dot(this.InverseInertiaR,Torque),
                Logical.Vector3.Dot(this.InverseInertiaU,Torque),Logical.Vector3.Dot(this.InverseInertiaF,Torque));
        }

        private struct Row {
            public Logical.Vector3 Axis;
            public Logical.Vector3 FirstLever;
            public Logical.Vector3 SecondLever;
            public Logical.Vector3 FirstTurn;
            public Logical.Vector3 SecondTurn;
            public LogicalScalar InverseEffective;
            /// <summary>動的ボディの分だけで見た、目標の相対速度。動かない側の速度は差し引いてある。</summary>
            public LogicalScalar Target;
            public LogicalScalar Impulse;
        }

        private struct ContactPoint {
            public int First;
            public int Second;
            public LogicalScalar Friction;
        }

        private static readonly LogicalScalar MinimumMass=LogicalScalar.FromRatio(1,1024);
        private static readonly LogicalScalar MaximumMass=LogicalScalar.FromInt64(1<<20);
        private static readonly LogicalScalar MinimumInertia=LogicalScalar.FromRatio(1,1<<20);
        private static readonly LogicalScalar MaximumInertia=LogicalScalar.FromInt64(1<<28);
        private static readonly LogicalScalar MaximumSpeedSquared=LogicalScalar.FromInt64(1<<18);
        private const int RowsPerPoint=3;
        private const int SingleIterations=8;
        /// <summary>動的ボディどうしが触れている Island の反復回数。重さは反復ごとに隣へ伝わるので、積んだ物には多く要る。</summary>
        private const int StackIterations=16;
        /// <summary>
        /// 押し戻さずに残す重なり。ゼロまで押し戻すと、面が離れたり触れたりを繰り返して支える力が途切れ、積んだ物が跳ねる。
        /// </summary>
        private static readonly LogicalScalar RestingOverlap=LogicalScalar.FromSingle(0.004f);
        /// <summary>残りの重なりを 1 反復で押し戻す割合。急に戻すと上の段を突き上げる。</summary>
        private static readonly LogicalScalar SeparationRate=LogicalScalar.FromSingle(0.2f);
        private bool HasStack;
        private Motion[] Motions=[];
        private Row[] Rows=[];
        private ContactPoint[] Points=[];
        private int MotionCount;

        public bool TrySolve(List<CachedContact> Contacts,List<JointConstraint> Joints,LogicalScalar DeltaSeconds){
            if(Contacts.Count==0&&Joints.Count==0){ return true; }
            var Jointed=Joints.Count>0;
            var PointCount=0;
            foreach(var Contact in Contacts){
                PointCount+=Contact.PointCount;
                if(IsMoving(Contact.FirstResponse)){ Contact.FirstResponse.SolverSlot=-1; }
                if(IsMoving(Contact.SecondResponse)){ Contact.SecondResponse.SolverSlot=-1; }
            }
            foreach(var Joint in Joints){
                if(IsMoving(Joint.First)){ Joint.First.SolverSlot=-1; }
                if(IsMoving(Joint.Second)){ Joint.Second.SolverSlot=-1; }
            }
            this.MotionCount=0;
            try {
                foreach(var Joint in Joints){
                    if(!this.TryAddMotion(Joint.First,true)||!this.TryAddMotion(Joint.Second,true)){ return false; }
                }
                this.JointedMotions=this.MotionCount;
                foreach(var Contact in Contacts){
                    if(!Jointed&&(Contact.KeepLinearRemainder||Contact.First.TerrainReactionOrigin is not null||Contact.Second.TerrainReactionOrigin is not null)
                        ||!this.TryAddMotion(Contact.FirstResponse,Jointed)||!this.TryAddMotion(Contact.SecondResponse,Jointed)){ return false; }
                }
                if(this.Points.Length<PointCount){
                    this.Points=new ContactPoint[Math.Max(PointCount,this.Points.Length*2)];
                    this.Rows=new Row[this.Points.Length*RowsPerPoint];
                }
                this.HasStack=false;
                this.SteadyJoints(Joints,DeltaSeconds);
                this.BuildRows(Contacts,DeltaSeconds);
                this.BuildJoints(Joints,DeltaSeconds);
                // 1 回おきに逆順へ流す。同じ順だけでは、積んだ物の重さが 1 反復に 1 段ずつしか伝わらず、支える力が正解の周りで揺れ続ける。
                var Iterations=this.HasStack?StackIterations:SingleIterations;
                if(Jointed){ Iterations=PointCount==0&&this.JointRowCount==0?HoldIterations:JointIterations; }
                for(int Iteration=0;Iteration<Iterations;Iteration+=2){
                    for(int Index=Joints.Count-1;Index>=0;Index--){ this.SolveJoint(ref this.JointWorks[Index]); }
                    for(int Index=PointCount-1;Index>=0;Index--){ this.SolvePoint(Index); }
                    if(Jointed){ this.SolveHolds(Joints.Count); }
                    for(int Index=0;Index<Joints.Count;Index++){ this.SolveJoint(ref this.JointWorks[Index]); }
                    for(int Index=0;Index<PointCount;Index++){ this.SolvePoint(Index); }
                    if(Jointed){ this.SolveHolds(Joints.Count); }
                }
                this.PublishJoints(Joints.Count,DeltaSeconds);
                this.Publish(Contacts,DeltaSeconds);
                for(int Iteration=0;Iteration<JointPositionIterations&&Jointed;Iteration++){ this.AlignJoints(Joints.Count); }
                foreach(var Joint in Joints){ Measure(Joint); }
                return true;
            } finally {
                Array.Clear(this.Motions,0,this.MotionCount);
            }
        }

        private static bool IsMoving(Body Body)=>Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic };

        /// <summary>先頭からこの数までは、関節のある剛体。</summary>
        private int JointedMotions;

        private bool TryAddMotion(Body Body,bool Jointed){
            if(Body.RigidBody is not { MotionType:PhysicsMotionType.Dynamic,Mass:var Mass }||Body.SolverSlot>=0){ return true; }
            if(Mass<MinimumMass||Mass>MaximumMass||!Jointed&&(Body.DeferredLinearImpulse!=Logical.Vector3.Zero||Body.DeferredAngularImpulse!=Logical.Vector3.Zero
                ||!IsOrdinary(Body.Velocity.Linear)||!IsOrdinary(Body.Velocity.Angular))){ return false; }
            Logical.Vector3 Inertia;
            if(Body.Collider.Shape==ColliderShape.Sphere){
                var Radius=Body.Collider.Radius;
                if(Radius>MaximumMass||!LogicalScalar.TryMultiply(Radius,Radius,out var Squared)
                    ||!LogicalScalar.TryMultiply(LogicalScalar.FromSingle(0.4f)*Mass,Squared,out var Moment)){ return false; }
                Inertia=new(Moment,Moment,Moment);
            }else{
                Inertia=CalculateInertia(Body,Mass);
            }
            if(!IsOrdinaryInertia(Inertia.R)||!IsOrdinaryInertia(Inertia.U)||!IsOrdinaryInertia(Inertia.F)){ return false; }
            if(this.MotionCount==this.Motions.Length){ Array.Resize(ref this.Motions,Math.Max(16,this.Motions.Length*2)); }
            Body.SolverSlot=this.MotionCount;
            ref var Added=ref this.Motions[this.MotionCount++];
            Added.Body=Body;
            Added.Linear=Body.Velocity.Linear;
            Added.Angular=Body.Velocity.Angular;
            Added.InverseMass=LogicalScalar.One/Mass;
            var Zero=LogicalScalar.Zero;
            var Inverse=new Logical.Vector3(LogicalScalar.One/Inertia.R,LogicalScalar.One/Inertia.U,LogicalScalar.One/Inertia.F);
            if(Body.Collider.Shape==ColliderShape.Sphere||Body.Rotation==LogicalQuaternion.Identity){
                Added.InverseInertiaR=new(Inverse.R,Zero,Zero);
                Added.InverseInertiaU=new(Zero,Inverse.U,Zero);
                Added.InverseInertiaF=new(Zero,Zero,Inverse.F);
                return true;
            }
            if(!Body.Rotation.TryRotate(Logical.Vector3.UnitR,out var AxisR)||!Body.Rotation.TryRotate(Logical.Vector3.UnitU,out var AxisU)
                ||!Body.Rotation.TryRotate(Logical.Vector3.UnitF,out var AxisF)){ throw new OverflowException(); }
            // ワールド軸の逆慣性は R・diag(1/I)・Rᵀ。
            var ScaledR=AxisR*Inverse.R;
            var ScaledU=AxisU*Inverse.U;
            var ScaledF=AxisF*Inverse.F;
            Added.InverseInertiaR=AxisR*ScaledR.R+AxisU*ScaledU.R+AxisF*ScaledF.R;
            Added.InverseInertiaU=AxisR*ScaledR.U+AxisU*ScaledU.U+AxisF*ScaledF.U;
            Added.InverseInertiaF=AxisR*ScaledR.F+AxisU*ScaledU.F+AxisF*ScaledF.F;
            return true;
        }

        private static bool IsOrdinary(Logical.Vector3 Velocity){
            var Limit=LogicalScalar.FromInt64(1<<9);
            return Velocity.R<Limit&&Velocity.R>-Limit&&Velocity.U<Limit&&Velocity.U>-Limit&&Velocity.F<Limit&&Velocity.F>-Limit
                &&Velocity.LengthSquared<MaximumSpeedSquared;
        }

        private static bool IsOrdinaryInertia(LogicalScalar Inertia)=>Inertia>=MinimumInertia&&Inertia<=MaximumInertia;

        private void BuildRows(List<CachedContact> Contacts,LogicalScalar DeltaSeconds){
            var Index=0;
            foreach(var Contact in Contacts){
                var First=Contact.FirstResponse;
                var Second=Contact.SecondResponse;
                var FirstSlot=IsMoving(First)?First.SolverSlot:-1;
                var SecondSlot=IsMoving(Second)?Second.SolverSlot:-1;
                this.HasStack|=FirstSlot>=0&&SecondSlot>=0;
                var Friction=Min(Contact.First.Collider.Material.Friction,Contact.Second.Collider.Material.Friction);
                for(int PointIndex=0;PointIndex<Contact.PointCount;PointIndex++,Index++){
                    ref var Point=ref Contact.Points[PointIndex];
                    this.Points[Index]=new ContactPoint { First=FirstSlot,Second=SecondSlot,Friction=Friction };
                    var Fixed=Logical.Vector3.Zero;
                    if(FirstSlot<0){ Fixed-=PointVelocity(First,Point.Position); }
                    if(SecondSlot<0){ Fixed+=PointVelocity(Second,Point.Position); }
                    var FirstArm=Point.Position-First.Position;
                    var SecondArm=Point.Position-Second.Position;
                    var Side=SideAxis(Point.Normal);
                    var Held=Point.Tangent*Point.TangentImpulse;
                    // このステップで面に届かない予測接触点は拘束しない。届く点は接触中の点と同じように拘束する。
                    this.BuildRow(Index*RowsPerPoint,Point.Normal,FirstArm,SecondArm,FirstSlot,SecondSlot,Fixed,
                        Point.Reaching?Point.Bounce:Point.Penetration/DeltaSeconds,Point.NormalImpulse);
                    this.BuildRow(Index*RowsPerPoint+1,Side,FirstArm,SecondArm,FirstSlot,SecondSlot,Fixed,LogicalScalar.Zero,Logical.Vector3.Dot(Held,Side));
                    var Across=Logical.Vector3.Cross(Point.Normal,Side);
                    this.BuildRow(Index*RowsPerPoint+2,Across,FirstArm,SecondArm,FirstSlot,SecondSlot,Fixed,LogicalScalar.Zero,Logical.Vector3.Dot(Held,Across));
                }
            }
        }

        /// <summary>法線に垂直な単位ベクトル。成分がいちばん小さい軸との外積から作るので、法線だけで決まる。</summary>
        private static Logical.Vector3 SideAxis(Logical.Vector3 Normal){
            var R=Normal.R<LogicalScalar.Zero?-Normal.R:Normal.R;
            var U=Normal.U<LogicalScalar.Zero?-Normal.U:Normal.U;
            var F=Normal.F<LogicalScalar.Zero?-Normal.F:Normal.F;
            var Least=R<=U&&R<=F?Logical.Vector3.UnitR:F<=U?Logical.Vector3.UnitF:Logical.Vector3.UnitU;
            return Logical.Vector3.Cross(Normal,Least).TryNormalize(out var Unit)?Unit:Logical.Vector3.UnitR;
        }

        private void BuildRow(int Index,Logical.Vector3 Axis,Logical.Vector3 FirstArm,Logical.Vector3 SecondArm,int First,int Second,
            Logical.Vector3 Fixed,LogicalScalar Target,LogicalScalar Impulse){
            ref var Row=ref this.Rows[Index];
            Row=default;
            Row.Axis=Axis;
            Row.Target=Target-Logical.Vector3.Dot(Fixed,Axis);
            Row.Impulse=Impulse;
            var Effective=LogicalScalar.Zero;
            if(First>=0){
                ref var Motion=ref this.Motions[First];
                Row.FirstLever=Logical.Vector3.Cross(FirstArm,Axis);
                Row.FirstTurn=Motion.Turn(Row.FirstLever);
                Effective+=Motion.InverseMass+Logical.Vector3.Dot(Row.FirstLever,Row.FirstTurn);
            }
            if(Second>=0){
                ref var Motion=ref this.Motions[Second];
                Row.SecondLever=Logical.Vector3.Cross(SecondArm,Axis);
                Row.SecondTurn=Motion.Turn(Row.SecondLever);
                Effective+=Motion.InverseMass+Logical.Vector3.Dot(Row.SecondLever,Row.SecondTurn);
            }
            if(Effective>LogicalScalar.Zero){ Row.InverseEffective=LogicalScalar.One/Effective; }
            this.Apply(in Row,First,Second,Impulse);
        }

        private LogicalScalar Correction(in Row Row,int First,int Second){
            var Velocity=LogicalScalar.Zero;
            if(Second>=0){
                ref var Motion=ref this.Motions[Second];
                Velocity=Logical.Vector3.Dot(Row.Axis,Motion.Linear)+Logical.Vector3.Dot(Row.SecondLever,Motion.Angular);
            }
            if(First>=0){
                ref var Motion=ref this.Motions[First];
                Velocity-=Logical.Vector3.Dot(Row.Axis,Motion.Linear)+Logical.Vector3.Dot(Row.FirstLever,Motion.Angular);
            }
            return (Row.Target-Velocity)*Row.InverseEffective;
        }

        private void Apply(in Row Row,int First,int Second,LogicalScalar Impulse){
            if(Impulse.IsZero){ return; }
            if(First>=0){
                ref var Motion=ref this.Motions[First];
                Motion.Linear-=Row.Axis*(Impulse*Motion.InverseMass);
                Motion.Angular-=Row.FirstTurn*Impulse;
            }
            if(Second>=0){
                ref var Motion=ref this.Motions[Second];
                Motion.Linear+=Row.Axis*(Impulse*Motion.InverseMass);
                Motion.Angular+=Row.SecondTurn*Impulse;
            }
        }

        private void SolvePoint(int Index){
            ref var Point=ref this.Points[Index];
            ref var Normal=ref this.Rows[Index*RowsPerPoint];
            var Pressed=Max(LogicalScalar.Zero,Normal.Impulse+this.Correction(in Normal,Point.First,Point.Second));
            this.Apply(in Normal,Point.First,Point.Second,Pressed-Normal.Impulse);
            Normal.Impulse=Pressed;

            ref var Side=ref this.Rows[Index*RowsPerPoint+1];
            ref var Across=ref this.Rows[Index*RowsPerPoint+2];
            var Maximum=Point.Friction*Pressed;
            var NextSide=LogicalScalar.Zero;
            var NextAcross=LogicalScalar.Zero;
            if(!Maximum.IsZero){
                NextSide=Side.Impulse+this.Correction(in Side,Point.First,Point.Second);
                NextAcross=Across.Impulse+this.Correction(in Across,Point.First,Point.Second);
                var Held=NextSide*NextSide+NextAcross*NextAcross;
                if(Held>Maximum*Maximum&&LogicalScalar.TrySquareRoot(Held,out var Length)){
                    NextSide=NextSide*Maximum/Length;
                    NextAcross=NextAcross*Maximum/Length;
                }
            }
            this.Apply(in Side,Point.First,Point.Second,NextSide-Side.Impulse);
            this.Apply(in Across,Point.First,Point.Second,NextAcross-Across.Impulse);
            Side.Impulse=NextSide;
            Across.Impulse=NextAcross;
        }

        private void Publish(List<CachedContact> Contacts,LogicalScalar DeltaSeconds){
            var Index=0;
            foreach(var Contact in Contacts){
                for(int PointIndex=0;PointIndex<Contact.PointCount;PointIndex++,Index++){
                    ref var Point=ref Contact.Points[PointIndex];
                    ref var Side=ref this.Rows[Index*RowsPerPoint+1];
                    ref var Across=ref this.Rows[Index*RowsPerPoint+2];
                    Point.NormalImpulse=this.Rows[Index*RowsPerPoint].Impulse;
                    var Held=Side.Axis*Side.Impulse+Across.Axis*Across.Impulse;
                    Point.Tangent=Logical.Vector3.Zero;
                    Point.TangentImpulse=LogicalScalar.Zero;
                    if(Held.TryNormalize(out var Tangent)){
                        Point.Tangent=Tangent;
                        Point.TangentImpulse=Logical.Vector3.Dot(Held,Tangent);
                    }
                }
            }
            for(int Slot=0;Slot<this.MotionCount;Slot++){
                ref var Motion=ref this.Motions[Slot];
                this.TakeBackSupportedMotion(Slot,DeltaSeconds);
                Motion.Body.Velocity=new PhysicsVelocity { Linear=Motion.Linear,Angular=Motion.Angular };
            }
            for(int Iteration=0;Iteration<4;Iteration+=2){
                foreach(var Contact in Contacts){ this.Separate(Contact); }
                for(int Contact=Contacts.Count-1;Contact>=0;Contact--){ this.Separate(Contacts[Contact]); }
            }
        }

        /// <summary>
        /// めり込みを位置だけで押し戻す。面の向きごとに最も深い点を使い、同じ反復の中でほかの接触が動かした分も差し引くので、
        /// 積み重なった物でも下の段の押し戻しが上の段へ伝わる。
        /// </summary>
        private void Separate(CachedContact Contact){
            var First=Contact.FirstResponse;
            var Second=Contact.SecondResponse;
            var FirstSlot=IsMoving(First)?First.SolverSlot:-1;
            var SecondSlot=IsMoving(Second)?Second.SolverSlot:-1;
            for(int Patch=0;Patch<Contact.Patches;Patch++){
                var Start=Contact.PatchStart[Patch];
                var Deepest=Start;
                for(int Index=Start+1;Index<Start+Contact.PatchCount[Patch];Index++){
                    if(Contact.Points[Index].Penetration>Contact.Points[Deepest].Penetration){ Deepest=Index; }
                }
                var Normal=Contact.PatchNormal[Patch];
                var Depth=Contact.Points[Deepest].Penetration-RestingOverlap;
                if(Depth<=LogicalScalar.Zero){ continue; }
                if(SecondSlot>=0){ Depth-=Logical.Vector3.Dot(this.Motions[SecondSlot].Pushed,Normal); }
                if(FirstSlot>=0){ Depth+=Logical.Vector3.Dot(this.Motions[FirstSlot].Pushed,Normal); }
                if(Depth<=LogicalScalar.Zero){ continue; }
                var FirstInverse=FirstSlot>=0?this.Motions[FirstSlot].InverseMass:LogicalScalar.Zero;
                var SecondInverse=SecondSlot>=0?this.Motions[SecondSlot].InverseMass:LogicalScalar.Zero;
                var Offset=Normal*(Depth*SeparationRate/(FirstInverse+SecondInverse));
                if(FirstSlot>=0){ this.Push(FirstSlot,-Offset*FirstInverse); }
                if(SecondSlot>=0){ this.Push(SecondSlot,Offset*SecondInverse); }
            }
        }

        /// <summary>
        /// 位置は接触を解く前の速度で進めてあるので、支えられて止まっている物も毎ティック g·Δt² だけ動いている。そのままでは坂の上の箱が
        /// 摩擦で止まっていても滑り続け、積んだ物が揺れる。支える力が変えた速度の分を位置と向きからも差し引き、解いた後の速度で進めたのと
        /// 同じ場所へ戻す。速度が大きく変わる衝突では、めり込みの押し戻しと連続衝突判定が位置を決めるので何もしない。
        /// </summary>
        private void TakeBackSupportedMotion(int Slot,LogicalScalar DeltaSeconds){
            ref var Motion=ref this.Motions[Slot];
            var Body=Motion.Body;
            var Linear=Motion.Linear-Body.Velocity.Linear;
            var Angular=Motion.Angular-Body.Velocity.Angular;
            // 関節のある物は、いつも解いた後の速度で進める。振り子のように向きが変わり続ける物が、外へずれない。
            if(Slot>=this.JointedMotions&&(!IsGentle(Linear)||!IsGentle(Angular))){ return; }
            this.Push(Slot,Linear*DeltaSeconds);
            Body.Rotation=IntegrateRotation(Body.Rotation,Angular,DeltaSeconds);
        }

        private static bool IsGentle(Logical.Vector3 Change)=>Change.R<RestitutionVelocityThreshold&&Change.R>-RestitutionVelocityThreshold
            &&Change.U<RestitutionVelocityThreshold&&Change.U>-RestitutionVelocityThreshold
            &&Change.F<RestitutionVelocityThreshold&&Change.F>-RestitutionVelocityThreshold;

        private void Push(int Slot,Logical.Vector3 Offset){
            ref var Motion=ref this.Motions[Slot];
            Motion.Pushed+=Offset;
            Motion.Body.Position+=Offset;
        }
    }

    /// <summary>
    /// このステップで力積を適用する前の接近速度を使って、接触点の跳ね返りを求める。すべての反復処理で同じ値を目標にすることで、面に正面から当たったときの各接触点の値が揃う。反復処理で速度が変わるたびに跳ね返
    /// りを計算すると、接触点ごとに値が異なり、ボディが回転してしまう。予測接触点（貫入量が負で、面よりわずかに上にある角。ADR-0078/M0109）は、このティック中に面へ到達した場合だけ跳ね返る。
    /// </summary>
    private static void PrepareBounce(CachedContact Contact,int PointIndex,LogicalScalar DeltaSeconds){
        ref CachedPoint Point=ref Contact.Points[PointIndex];
        Logical.Vector3 Relative=PointVelocity(Contact.SecondResponse,Point.Position)-PointVelocity(Contact.FirstResponse,Point.Position);
        LogicalScalar NormalVelocity=Logical.Vector3.Dot(Relative,Point.Normal);
        LogicalScalar Restitution=Min(Contact.First.Collider.Material.Restitution,Contact.Second.Collider.Material.Restitution);
        LogicalScalar Gap=Point.Penetration<LogicalScalar.Zero?-Point.Penetration:LogicalScalar.Zero;
        // 衝撃を止めた力積は、その後ボディを支える力ではない。ウォームスタートすると衝撃時の速度で面から跳ね返り、また、
        // 反復処理で力積を再び取り除くと、各接触点に残った力積が回転力になる（速度30 m/sで壁に衝突する車など）。
        if(Point.Impacted){
            Point.NormalImpulse=LogicalScalar.Zero;
            Point.TangentImpulse=LogicalScalar.Zero;
        }
        Point.Impacted=NormalVelocity<-RestitutionVelocityThreshold;
        Point.Reaching=Gap.IsZero||-NormalVelocity*DeltaSeconds>Gap;
        Point.Bounce=Point.Reaching&&NormalVelocity<-RestitutionVelocityThreshold?-NormalVelocity*Restitution:LogicalScalar.Zero;
    }

    private static void SolveVelocity(CachedContact Contact,int PointIndex,LogicalScalar DeltaSeconds){
        ref CachedPoint Point=ref Contact.Points[PointIndex];
        Logical.Vector3 Relative=PointVelocity(Contact.SecondResponse,Point.Position)-PointVelocity(Contact.FirstResponse,Point.Position);
        LogicalScalar NormalVelocity=Logical.Vector3.Dot(Relative,Point.Normal);
        // このステップで面に届かない予測接触点は拘束しない。届く点は接触中の点と同じように拘束する（壁から数ミリ離れた角が、なお接近していたときに、
        // ボディを回転させてしまうため）。
        LogicalScalar Target=Point.Reaching?Point.Bounce:Point.Penetration/DeltaSeconds;
        LogicalScalar Effective=EffectiveMass(Contact,Point,Point.Normal);
        if(Effective<=LogicalScalar.Zero){ return; }
        LogicalScalar Delta=(Target-NormalVelocity)/Effective;
        LogicalScalar Previous=Point.NormalImpulse;
        Point.NormalImpulse=Max(LogicalScalar.Zero,Previous+Delta);
        ApplyImpulse(Contact,Point,Point.Normal*(Point.NormalImpulse-Previous));

        Relative=PointVelocity(Contact.SecondResponse,Point.Position)-PointVelocity(Contact.FirstResponse,Point.Position);
        Logical.Vector3 TangentVelocity=Relative-Point.Normal*Logical.Vector3.Dot(Relative,Point.Normal);
        if(!TangentVelocity.TryNormalize(out Logical.Vector3 Tangent)){ return; }
        if(Point.Tangent.LengthSquared.IsZero||Logical.Vector3.Dot(Point.Tangent,Tangent)<LogicalScalar.Zero){
            Point.Tangent=Tangent;
            Point.TangentImpulse=LogicalScalar.Zero;
        }
        LogicalScalar TangentEffective=EffectiveMass(Contact,Point,Point.Tangent);
        if(TangentEffective<=LogicalScalar.Zero){ return; }
        LogicalScalar Friction=Min(Contact.First.Collider.Material.Friction,Contact.Second.Collider.Material.Friction);
        LogicalScalar Maximum=Friction*Point.NormalImpulse;
        LogicalScalar TangentDelta=-Logical.Vector3.Dot(Relative,Point.Tangent)/TangentEffective;
        LogicalScalar OldTangent=Point.TangentImpulse;
        Point.TangentImpulse=Clamp(OldTangent+TangentDelta,-Maximum,Maximum);
        ApplyImpulse(Contact,Point,Point.Tangent*(Point.TangentImpulse-OldTangent));
    }

    private static void SolvePosition(CachedContact Contact,int PointIndex){
        ref CachedPoint Point=ref Contact.Points[PointIndex];
        LogicalScalar Penetration=Max(LogicalScalar.Zero,Point.Penetration-ContactSlop);
        if(Penetration.IsZero){ return; }
        var First=Contact.FirstResponse;
        var Second=Contact.SecondResponse;
        LogicalScalar FirstInverse=InverseMass(First);
        LogicalScalar SecondInverse=InverseMass(Second);
        LogicalScalar Total=FirstInverse+SecondInverse;
        if(Total.IsZero){ return; }
        LogicalScalar Correction=Penetration*PositionCorrection
            /LogicalScalar.FromInt64(checked(3*Contact.PointCount));
        Logical.Vector3 Offset=Point.Normal*(Correction/Total);
        // ADR-0078/M0113：補正によってボディは動くが、この動きはスリープ解除の判定には使わない。静止中のボディは毎ティック支持面から押し出される。
        // （重力で g·Δt² だけ沈み、その分を押し戻す）。これを動きとして数えると、静止中のボディがいつまでもスリープに入らない。
        if(!FirstInverse.IsZero){ First.Position-=Offset*FirstInverse; }
        if(!SecondInverse.IsZero){ Second.Position+=Offset*SecondInverse; }
        Point.Penetration=Max(ContactSlop,Point.Penetration-Correction);
    }

    private void PublishContactEvents(ulong Tick){
        this.ContactRemovalScratch.Clear();
        for(int ContactIndex=0;ContactIndex<this.ContactCache.Count;ContactIndex++){
            CachedContact Contact=this.ContactCache.Values[ContactIndex];
            (ulong First,ulong Second) Key=this.ContactCache.Keys[ContactIndex];
            ulong PairId=BuildPairId(Key.First,Key.Second);
            if(Contact.Active){
                if(Contact.IsTrigger){
                    if(!Contact.WasActive){ this.MutableEvents.Add(new PhysicsEvent(Tick,PairId,PhysicsEventType.TriggerBegin,Contact.First.Entity,Contact.Second.Entity,default,default)); }
                }
                else {
                    PhysicsEventType Type=Contact.WasActive?PhysicsEventType.ContactPersist:PhysicsEventType.ContactBegin;
                    this.MutableEvents.Add(new PhysicsEvent(Tick,PairId,Type,Contact.First.Entity,Contact.Second.Entity,Contact.TotalNormalImpulse,default));
                }
            }
            else {
                if(Contact.WasActive){
                    PhysicsEventType Type=Contact.IsTrigger?PhysicsEventType.TriggerEnd:PhysicsEventType.ContactEnd;
                    this.MutableEvents.Add(new PhysicsEvent(Tick,PairId,Type,Contact.First.Entity,Contact.Second.Entity,default,default));
                }
                this.ContactRemovalScratch.Add(Key);
            }
        }
        foreach((ulong First,ulong Second) Key in this.ContactRemovalScratch){ this.ContactCache.Remove(Key); }
    }

    private static void ApplyImpulse(CachedContact Contact,in CachedPoint Point,Logical.Vector3 Impulse){
        if(Impulse==Logical.Vector3.Zero){return;}
        var First=Contact.FirstResponse;
        var Second=Contact.SecondResponse;
        LogicalScalar FirstInverse=InverseMass(First);
        var FirstVelocity=First.Velocity;
        var FirstDeferred=First.DeferredLinearImpulse;
        var FirstAngularDeferred=First.DeferredAngularImpulse;
        bool FirstDynamic=First.RigidBody is {MotionType:PhysicsMotionType.Dynamic};
        if(First.RigidBody is {MotionType:PhysicsMotionType.Dynamic,Mass:var FirstMass}){
            FirstVelocity.Linear+=Contact.KeepLinearRemainder?ResolveLinearImpulseKeepingRemainder(-Impulse,FirstMass,ref FirstDeferred)
                :ResolveLinearImpulse(-Impulse,-(Impulse*FirstInverse),FirstMass,ref FirstDeferred);
            if(CanResolveContactRotation(First,FirstInverse)){
                var Angular=Logical.Vector3.Cross(Point.Position-First.Position,Impulse);
                FirstVelocity.Angular+=ResolveAngularImpulse(First,-Angular,-ApplyInverseInertia(First,Angular),ref FirstAngularDeferred);
            }
        }
        LogicalScalar SecondInverse=InverseMass(Second);
        var SecondVelocity=Second.Velocity;
        var SecondDeferred=Second.DeferredLinearImpulse;
        var SecondAngularDeferred=Second.DeferredAngularImpulse;
        bool SecondDynamic=Second.RigidBody is {MotionType:PhysicsMotionType.Dynamic};
        if(Second.RigidBody is {MotionType:PhysicsMotionType.Dynamic,Mass:var SecondMass}){
            SecondVelocity.Linear+=Contact.KeepLinearRemainder?ResolveLinearImpulseKeepingRemainder(Impulse,SecondMass,ref SecondDeferred)
                :ResolveLinearImpulse(Impulse,Impulse*SecondInverse,SecondMass,ref SecondDeferred);
            if(CanResolveContactRotation(Second,SecondInverse)){
                var Angular=Logical.Vector3.Cross(Point.Position-Second.Position,Impulse);
                SecondVelocity.Angular+=ResolveAngularImpulse(Second,Angular,ApplyInverseInertia(Second,Angular),ref SecondAngularDeferred);
            }
        }
        // 接触ごとに保持し、Island の並列処理ではキネマティックセルに書き込まない。
        if(Contact.First.TerrainReactionOrigin is { } FirstOrigin){
            Contact.FirstReaction=Contact.FirstReaction.AddAt(Point.Position-FirstOrigin,-Impulse);
        }
        if(Contact.Second.TerrainReactionOrigin is { } SecondOrigin){
            Contact.SecondReaction=Contact.SecondReaction.AddAt(Point.Position-SecondOrigin,Impulse);
        }
        if(FirstDynamic){
            First.Velocity=FirstVelocity;
            First.DeferredLinearImpulse=FirstDeferred;
            First.DeferredAngularImpulse=FirstAngularDeferred;
        }
        if(SecondDynamic){
            Second.Velocity=SecondVelocity;
            Second.DeferredLinearImpulse=SecondDeferred;
            Second.DeferredAngularImpulse=SecondAngularDeferred;
        }
    }

    private static void ApplyTorque(Body Body,Logical.Vector3 Torque,LogicalScalar DeltaSeconds){
        var Deferred=Body.DeferredAngularImpulse;
        var Projected=ApplyInverseInertia(Body,Torque)*DeltaSeconds;
        Body.Velocity.Angular+=CanAccumulateAngularImpulse(Body.Collider.Shape)
            ?ResolveAngularImpulse(Body,Torque*DeltaSeconds,Projected,ref Deferred)
            :Projected;
        Body.DeferredAngularImpulse=Deferred;
    }

    private static Logical.Vector3 ResolveAngularImpulse(Body Body,Logical.Vector3 Impulse,Logical.Vector3 Projected,
        ref Logical.Vector3 Deferred){
        if(!CanAccumulateAngularImpulse(Body.Collider.Shape)||Impulse==Logical.Vector3.Zero){
            return Projected;
        }
        if(Body.Collider.Shape!=ColliderShape.Sphere){
            return ResolvePrincipalAxisAngularImpulse(Body,Impulse,Projected,ref Deferred);
        }
        if(CanReturnProjection(Impulse,Projected,Deferred)){return Projected;}
        var Radius=Body.Collider.Radius;
        var ScaledMass=LogicalScalar.FromSingle(.4f)*Body.RigidBody!.Value.Mass;
        var One=LogicalScalar.One;
        var Factors=new Logical.Vector3(Radius,Radius,ScaledMass);
        if(LogicalScalar.TryMultiply(ScaledMass,Radius,out var Partial)){
            Factors=new(Radius,Partial,One);
            if(LogicalScalar.TryMultiply(Partial,Radius,out var Moment)){
                if(Moment.IsZero){return Projected;}
                Factors=new(Moment,One,One);
            }
        }
        var R=ResolveAngularAxis(Impulse.R,Projected.R,Deferred.R,Factors,out var NextR);
        var U=ResolveAngularAxis(Impulse.U,Projected.U,Deferred.U,Factors,out var NextU);
        var F=ResolveAngularAxis(Impulse.F,Projected.F,Deferred.F,Factors,out var NextF);
        Deferred=new(NextR,NextU,NextF);
        return new(R,U,F);
    }

    private static bool CanAccumulateAngularImpulse(ColliderShape Shape)=>
        Shape is ColliderShape.Sphere or ColliderShape.Box or ColliderShape.Capsule;

    private static Logical.Vector3 ResolvePrincipalAxisAngularImpulse(Body Body,Logical.Vector3 Impulse,Logical.Vector3 Projected,
        ref Logical.Vector3 Deferred){
        if(Deferred==Logical.Vector3.Zero){
            Deferred=UnprojectedAngularImpulse(Body.Rotation,Impulse,Projected);
            return Projected;
        }

        // 未反映の運動量はワールド軸で保存し、今回の姿勢で主慣性軸へ変換する。
        var Rotation=Body.Rotation;
        var Inverse=Rotation.Conjugate();
        var Sum=Deferred+Impulse;
        var Inertia=CalculateInertia(Body,Body.RigidBody!.Value.Mass);
        if(!Inverse.TryRotate(Sum,out var Local)){throw new OverflowException();}
        var LocalChange=new Logical.Vector3(
            Inertia.R.IsZero?LogicalScalar.Zero:Local.R/Inertia.R,
            Inertia.U.IsZero?LogicalScalar.Zero:Local.U/Inertia.U,
            Inertia.F.IsZero?LogicalScalar.Zero:Local.F/Inertia.F);
        if(!Rotation.TryRotate(LocalChange,out var Change)){throw new OverflowException();}
        if(Change==Logical.Vector3.Zero){
            Deferred=Sum;
            return Change;
        }
        if(!Inverse.TryRotate(Change,out var ActualLocalChange)
            ||!Rotation.TryRotate(new(ActualLocalChange.R*Inertia.R,ActualLocalChange.U*Inertia.U,ActualLocalChange.F*Inertia.F),out var Applied)){
            throw new OverflowException();
        }
        Deferred=Sum-Applied;
        return Change;
    }

    private static Logical.Vector3 UnprojectedAngularImpulse(LogicalQuaternion Rotation,Logical.Vector3 Impulse,
        Logical.Vector3 Projected){
        if(Projected==Logical.Vector3.Zero){return Impulse;}
        var Inverse=Rotation.Conjugate();
        if(!Inverse.TryRotate(Impulse,out var LocalImpulse)||!Inverse.TryRotate(Projected,out var LocalChange)){
            throw new OverflowException();
        }
        // 変換済みの軸は既存の角速度に反映し、丸めでゼロになった軸だけをワールド軸で持ち越す。
        var Zero=LogicalScalar.Zero;
        var Unprojected=new Logical.Vector3(
            LocalChange.R.IsZero?LocalImpulse.R:Zero,
            LocalChange.U.IsZero?LocalImpulse.U:Zero,
            LocalChange.F.IsZero?LocalImpulse.F:Zero);
        if(Unprojected==Logical.Vector3.Zero){return Unprojected;}
        return Rotation.TryRotate(Unprojected,out var World)?World:throw new OverflowException();
    }

    private static LogicalScalar ResolveAngularAxis(LogicalScalar Impulse,LogicalScalar Projected,LogicalScalar Deferred,
        Logical.Vector3 Factors,out LogicalScalar NextDeferred){
        NextDeferred=Deferred;
        if(Impulse.IsZero){return LogicalScalar.Zero;}
        if(Deferred.IsZero){
            if(Projected.IsZero){NextDeferred=Impulse;}
            return Projected;
        }
        var Sum=Deferred+Impulse;
        var Change=Sum/Factors.R/Factors.U/Factors.F;
        // 除算と逆順に掛けて、表現できない慣性の積を作らずに反映分を求める。
        NextDeferred=Change.IsZero?Sum:Sum-Change*Factors.F*Factors.U*Factors.R;
        return Change;
    }

    private static bool CanReturnProjection(Logical.Vector3 Impulse,Logical.Vector3 Projected,Logical.Vector3 Deferred)=>
        Deferred==Logical.Vector3.Zero&&(Impulse.R.IsZero||!Projected.R.IsZero)
        &&(Impulse.U.IsZero||!Projected.U.IsZero)&&(Impulse.F.IsZero||!Projected.F.IsZero);

    private static Logical.Vector3 ResolveLinearImpulse(Logical.Vector3 Impulse,Logical.Vector3 Projected,
        LogicalScalar Mass,ref Logical.Vector3 Deferred){
        if(CanReturnProjection(Impulse,Projected,Deferred)){
            return Projected;
        }
        var R=ResolveImpulseAxis(Impulse.R,Projected.R,Mass,Deferred.R,out var NextR);
        var U=ResolveImpulseAxis(Impulse.U,Projected.U,Mass,Deferred.U,out var NextU);
        var F=ResolveImpulseAxis(Impulse.F,Projected.F,Mass,Deferred.F,out var NextF);
        Deferred=new(NextR,NextU,NextF);
        return new(R,U,F);
    }

    private static Logical.Vector3 ResolveLinearImpulseKeepingRemainder(Logical.Vector3 Impulse,LogicalScalar Mass,
        ref Logical.Vector3 Deferred){
        var Total=Deferred+Impulse;
        var Change=Total/Mass;
        Deferred=Total-Change*Mass;
        return Change;
    }

    private static LogicalScalar ResolveImpulseAxis(LogicalScalar Impulse,LogicalScalar Projected,
        LogicalScalar Mass,LogicalScalar Deferred,out LogicalScalar NextDeferred){
        NextDeferred=Deferred;
        if(Impulse.IsZero){return LogicalScalar.Zero;}
        if(Deferred.IsZero){
            if(Projected.IsZero){NextDeferred=Impulse;}
            return Projected;
        }
        var Sum=Deferred+Impulse;
        var Change=Sum/Mass;
        NextDeferred=Change.IsZero?Sum:Sum-Change*Mass;
        return Change;
    }

    private static LogicalScalar EffectiveMass(CachedContact Contact,in CachedPoint Point,Logical.Vector3 Direction){
        var First=Contact.FirstResponse;
        var Second=Contact.SecondResponse;
        LogicalScalar FirstInverse=InverseMass(First);
        LogicalScalar SecondInverse=InverseMass(Second);
        LogicalScalar Result=FirstInverse+SecondInverse;
        Logical.Vector3 FirstArm=Point.Position-First.Position;
        Logical.Vector3 SecondArm=Point.Position-Second.Position;
        if(CanResolveContactRotation(First,FirstInverse)){
            Logical.Vector3 Angular=ApplyInverseInertia(First,Logical.Vector3.Cross(FirstArm,Direction));
            Result+=Logical.Vector3.Dot(Logical.Vector3.Cross(Angular,FirstArm),Direction);
        }
        if(CanResolveContactRotation(Second,SecondInverse)){
            Logical.Vector3 Angular=ApplyInverseInertia(Second,Logical.Vector3.Cross(SecondArm,Direction));
            Result+=Logical.Vector3.Dot(Logical.Vector3.Cross(Angular,SecondArm),Direction);
        }
        return Result;
    }

    // 球の慣性は因子ごとに扱えるため、逆質量が丸めでゼロでも角力積を反映または保持できる。
    private static bool CanResolveContactRotation(Body Body,LogicalScalar InverseMass)=>
        !InverseMass.IsZero||Body.Collider.Shape==ColliderShape.Sphere&&IsDynamic(Body);

    private static Logical.Vector3 ApplyInverseInertia(Body Body,Logical.Vector3 WorldTorque){
        if(WorldTorque==Logical.Vector3.Zero
            ||Body.RigidBody is not { MotionType:PhysicsMotionType.Dynamic,Mass:var Mass }){ return Logical.Vector3.Zero; }
        Logical.Vector3 Inertia;
        if(Body.Collider.Shape==ColliderShape.Sphere){
            var Radius=Body.Collider.Radius;
            var ScaledMass=LogicalScalar.FromSingle(0.4f)*Mass;
            // 球は全方向で慣性が等しい。表現できる因子はまとめ、段階的な除算の丸めを減らす。
            if(!LogicalScalar.TryMultiply(ScaledMass,Radius,out var Partial)){
                return WorldTorque/Radius/Radius/ScaledMass;
            }
            if(!LogicalScalar.TryMultiply(Partial,Radius,out var Moment)){
                return WorldTorque/Radius/Partial;
            }
            Inertia=new Logical.Vector3(Moment,Moment,Moment);
        }else{
            Inertia=CalculateInertia(Body,Mass);
        }
        LogicalQuaternion InverseRotation=Body.Rotation.Conjugate();
        if(!InverseRotation.TryRotate(WorldTorque,out Logical.Vector3 Local)){ throw new OverflowException(); }
        Local=new Logical.Vector3(
            Inertia.R.IsZero?LogicalScalar.Zero:Local.R/Inertia.R,
            Inertia.U.IsZero?LogicalScalar.Zero:Local.U/Inertia.U,
            Inertia.F.IsZero?LogicalScalar.Zero:Local.F/Inertia.F);
        return Body.Rotation.TryRotate(Local,out Logical.Vector3 World)?World:throw new OverflowException();
    }

    private static Logical.Vector3 CalculateInertia(Body Body,LogicalScalar Mass){
        if(Body.Collider.Shape==ColliderShape.Capsule){
            LogicalScalar Radius=Body.Collider.Radius;
            LogicalScalar HalfHeight=Body.Collider.HalfHeight;
            LogicalScalar CylinderWeight=LogicalScalar.FromInt64(2)*Radius*Radius*HalfHeight;
            LogicalScalar SphereWeight=LogicalScalar.FromSingle(4f/3f)*Radius*Radius*Radius;
            LogicalScalar TotalWeight=CylinderWeight+SphereWeight;
            LogicalScalar CylinderMass=TotalWeight.IsZero?LogicalScalar.Zero:Mass*CylinderWeight/TotalWeight;
            LogicalScalar SphereMass=Mass-CylinderMass;
            LogicalScalar RadiusSquared=Radius*Radius;
            LogicalScalar Height=LogicalScalar.FromInt64(2)*HalfHeight;
            LogicalScalar Axis=LogicalScalar.FromSingle(0.5f)*CylinderMass*RadiusSquared
                +LogicalScalar.FromSingle(0.4f)*SphereMass*RadiusSquared;
            LogicalScalar Transverse=CylinderMass*(LogicalScalar.FromInt64(3)*RadiusSquared+Height*Height)
                /LogicalScalar.FromInt64(12)
                +LogicalScalar.FromSingle(0.4f)*SphereMass*RadiusSquared+SphereMass*HalfHeight*HalfHeight;
            return new Logical.Vector3(Transverse,Axis,Transverse);
        }
        Logical.Vector3 Half=Body.Asset is null
            ?Body.Collider.HalfExtents
            :(Body.Asset.Bounds.Max-Body.Asset.Bounds.Min)/LogicalScalar.FromInt64(2);
        LogicalScalar Third=LogicalScalar.One/LogicalScalar.FromInt64(3);
        return new Logical.Vector3(
            Mass*Third*(Half.U*Half.U+Half.F*Half.F),
            Mass*Third*(Half.R*Half.R+Half.F*Half.F),
            Mass*Third*(Half.R*Half.R+Half.U*Half.U));
    }

    private static LogicalScalar DampingFactor(LogicalScalar Damping,LogicalScalar DeltaSeconds)=>Max(LogicalScalar.Zero,LogicalScalar.One-Damping*DeltaSeconds);

    private static Logical.Vector3 PointVelocity(Body Body,Logical.Vector3 Point)=>
        Body.Velocity.Linear+Logical.Vector3.Cross(Body.Velocity.Angular,Point-Body.Position);

    private static LogicalScalar InverseMass(Body Body)=>
        Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic,Mass:var Mass }?LogicalScalar.One/Mass:LogicalScalar.Zero;

    private static LogicalQuaternion IntegrateRotation(LogicalQuaternion Rotation,Logical.Vector3 AngularVelocity,LogicalScalar DeltaSeconds){
        if(AngularVelocity.LengthSquared.IsZero){ return Rotation; }
        if(!LogicalScalar.TrySquareRoot(AngularVelocity.LengthSquared,out LogicalScalar Speed)
            ||!AngularVelocity.TryNormalize(out Logical.Vector3 Axis)
            ||!LogicalQuaternion.TryCreateAxisAngle(Axis,Speed*DeltaSeconds,out LogicalQuaternion Delta)
            ||!LogicalQuaternion.TryMultiply(Delta,Rotation,out LogicalQuaternion Candidate)
            ||!Candidate.TryNormalize(out LogicalQuaternion Result)){ throw new OverflowException(); }
        return Result;
    }

    private const int RestTicksToSleep=60;

    private static void CountRest(Body Body){
        if(Body.IsSleeping){ return; }
        var (Linear,Angular)=(SleepLinearSquared,SleepAngularSquared);
        if(Body.InWater){ (Linear,Angular)=(FloatingLinearSquared,FloatingAngularSquared); }
        Body.InWater=false;
        var Rested=Body.RigidBody is { AllowSleep:true }&&Body.Velocity.Linear.LengthSquared<=Linear&&Body.Velocity.Angular.LengthSquared<=Angular;
        if(!Rested){ Body.SleepTicks=0; }
        else if(Body.SleepTicks<RestTicksToSleep){ Body.SleepTicks++; }
    }

    /// <summary>
    /// 触れ合っている動的ボディは、全部が静まったときに一緒に眠る。1 つずつ眠らせると、眠った物だけ重力も力積も受けずに次のティックで隣に
    /// 起こされ、支える力が途切れて積んだ物が揺れ、いつまでも静まらない。
    /// </summary>
    private void SleepRestedGroups(ulong Tick){
        var Ready=false;
        for(int Index=0;Index<this.Bodies.Count;Index++){
            Body Body=this.Bodies.Values[Index];
            Body.CanSleep=IsAwakeDynamic(Body)&&Body.SleepTicks>=RestTicksToSleep;
            Ready|=Body.CanSleep;
        }
        if(!Ready){ return; }
        for(var Changed=true;Changed;){
            Changed=false;
            foreach(var Contact in this.ContactCache.Values){
                if(!Contact.Active||Contact.IsTrigger){ continue; }
                var First=Contact.FirstResponse;
                var Second=Contact.SecondResponse;
                if(!IsAwakeDynamic(First)||!IsAwakeDynamic(Second)||First.CanSleep==Second.CanSleep){ continue; }
                First.CanSleep=Second.CanSleep=false;
                Changed=true;
            }
        }
        for(var Changed=true;Changed;){
            Changed=false;
            foreach(var Joint in this.Joints.Values){
                if(Joint.Broken||!IsAwakeDynamic(Joint.First)||!IsAwakeDynamic(Joint.Second)||Joint.First.CanSleep==Joint.Second.CanSleep){ continue; }
                Joint.First.CanSleep=Joint.Second.CanSleep=false;
                Changed=true;
            }
            foreach(var Contact in this.ContactCache.Values){
                if(!Changed||!Contact.Active||Contact.IsTrigger){ continue; }
                var First=Contact.FirstResponse;
                var Second=Contact.SecondResponse;
                if(IsAwakeDynamic(First)&&IsAwakeDynamic(Second)&&First.CanSleep!=Second.CanSleep){ First.CanSleep=Second.CanSleep=false; }
            }
        }
        for(int Index=0;Index<this.Bodies.Count;Index++){
            Body Body=this.Bodies.Values[Index];
            if(!Body.CanSleep){ continue; }
            Body.IsSleeping=true;
            Body.Velocity=PhysicsVelocity.Zero;
            this.RecordRestingGravity(Body);
            this.MutableEvents.Add(new PhysicsEvent(Tick,BuildPairId(Body.StableId,Body.StableId),PhysicsEventType.Sleep,Body.Entity,default,default,default));
        }
    }

}
