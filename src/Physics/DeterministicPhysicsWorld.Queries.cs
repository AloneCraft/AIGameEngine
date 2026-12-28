using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.World;
using SimulationCommand=AIGameEngine.Runtime.Simulation.SimulationCommand<AIGameEngine.Runtime.Physics.PhysicsCommand>;

namespace AIGameEngine.Runtime.Physics;

public sealed partial class DeterministicPhysicsWorld {
    /// <summary>線に当たる物を、近い順に返す。箱・球・カプセル・凸の形・三角形メッシュは、形そのもので判定する。トリガーも含む。</summary>
    public PhysicsQueryResult Raycast(in PhysicsRay Ray,PhysicsLayerMask Layers,List<PhysicsRayHit> Results)=>this.Raycast(Ray,Layers,Results,true);

    /// <param name="Exact">false なら、メッシュ以外は囲む箱で判定する。</param>
    private PhysicsQueryResult Raycast(in PhysicsRay Ray,PhysicsLayerMask Layers,List<PhysicsRayHit> Results,bool Exact){
        ArgumentNullException.ThrowIfNull(Results);
        if(Ray.MaxDistance<LogicalScalar.Zero||Ray.Direction.LengthSquared.IsZero){
            return new PhysicsQueryResult(PhysicsQueryStatus.InvalidInput,0);
        }
        int Start=Results.Count;
        try {
            Logical.Vector3 End=Ray.Origin+Ray.Direction*Ray.MaxDistance;
            PhysicsAabb RayBounds=new(
                new Logical.Vector3(Min(Ray.Origin.R,End.R),Min(Ray.Origin.U,End.U),Min(Ray.Origin.F,End.F)),
                new Logical.Vector3(Max(Ray.Origin.R,End.R),Max(Ray.Origin.U,End.U),Max(Ray.Origin.F,End.F)));
            this.QueryCandidates.Clear();
            this.Broadphase.Query(RayBounds,this.QueryCandidates);
            foreach(ulong StableId in this.QueryCandidates){
                Body Body=this.Bodies[StableId];
                if(!Layers.Contains(Body.Collider.Layer)){ continue; }
                if(Body.Collider.Shape==ColliderShape.StaticTriangleMesh){
                    // 三角形メッシュは外接ボックスではなく、三角形そのものに当てる(坂や穴のある形でも正確)。
                    if(!Body.Faulted&&this.NarrowPhase.TryRaycastMesh(Ray,this.CreateShape(Body),out LogicalScalar MeshDistance,out Logical.Vector3 MeshNormal)){
                        Results.Add(new PhysicsRayHit(Body.Entity,StableId,MeshDistance,Ray.Origin+Ray.Direction*MeshDistance,MeshNormal));
                    }
                    continue;
                }
                if(TryRayAabb(Ray,CalculateBounds(Body),out LogicalScalar Distance,out Logical.Vector3 Normal)){
                    if(Exact&&PhysicsRayShapes.TryCast(Ray,this.CreateShape(Body),out bool Hit,out LogicalScalar ShapeDistance,out Logical.Vector3 ShapeNormal)){
                        if(!Hit){ continue; }
                        (Distance,Normal)=(ShapeDistance,ShapeNormal);
                    }
                    Results.Add(new PhysicsRayHit(Body.Entity,StableId,Distance,Ray.Origin+Ray.Direction*Distance,Normal));
                }
            }
            Results.Sort(Start,Results.Count-Start,PhysicsRayHitComparer.Instance);
            return new PhysicsQueryResult(PhysicsQueryStatus.Success,Results.Count-Start);
        }
        catch(OverflowException){
            Results.RemoveRange(Start,Results.Count-Start);
            return new PhysicsQueryResult(PhysicsQueryStatus.NumericOverflow,0);
        }
    }

    /// <summary>
    /// 形を回さずに <paramref name="Origin"/> から動かし、当たる物を近い順に返す。位置は <c>Origin+Direction*距離</c> で、距離は <paramref name="Distance"/> まで。
    /// 形そのもので判定し、トリガーも含む。<see cref="PhysicsSweepHit.Point"/> は相手の表面で触れる点、法線は相手から動かした形へ向く。
    /// 始めから重なる物は距離 0 で返し、深く重なって向きが決まらないときの法線はゼロ。
    /// </summary>
    public PhysicsQueryResult Sweep(in Collider Shape,in Logical.Vector3 Origin,in Logical.Vector3 Direction,LogicalScalar Distance,PhysicsLayerMask Layers,List<PhysicsSweepHit> Results){
        ArgumentNullException.ThrowIfNull(Results);
        if(Distance<LogicalScalar.Zero||Direction.LengthSquared.IsZero||Shape.Shape==ColliderShape.StaticTriangleMesh){
            return new PhysicsQueryResult(PhysicsQueryStatus.InvalidInput,0);
        }
        PhysicsShapeAsset? Asset=null;
        if(Shape.Shape is ColliderShape.ConvexAsset or ColliderShape.Compound){
            var Kind=Shape.Shape==ColliderShape.Compound?PhysicsShapeAssetKind.Compound:PhysicsShapeAssetKind.Convex;
            if(Shape.Asset is null||!this.Shapes.TryGet(Shape.Asset,out Asset)||Asset.Kind!=Kind){ return new PhysicsQueryResult(PhysicsQueryStatus.InvalidInput,0); }
        }else if(Shape.Radius<LogicalScalar.Zero||Shape.HalfHeight<LogicalScalar.Zero){
            return new PhysicsQueryResult(PhysicsQueryStatus.InvalidInput,0);
        }
        int Start=Results.Count;
        try {
            PhysicsCollisionShape Query=new(Shape,Origin,LogicalQuaternion.Identity,Asset);
            var AtStart=this.NarrowPhase.CalculateBounds(Query);
            var Travel=Direction*Distance;
            var Swept=Combine(AtStart,new(AtStart.Min+Travel,AtStart.Max+Travel)).ExpandClamped(ContactSlop);
            PhysicsRay Ray=new(Origin,Direction,Distance);
            this.QueryCandidates.Clear();
            this.Broadphase.Query(Swept,this.QueryCandidates);
            foreach(ulong StableId in this.QueryCandidates){
                Body Body=this.Bodies[StableId];
                if(Body.Faulted||!Layers.Contains(Body.Collider.Layer)){ continue; }
                // 相手の範囲を動かす形の分だけ広げ、基準の点の線が通らなければ調べない。
                var Bounds=this.CalculateBounds(Body);
                PhysicsAabb Reach=new(Bounds.Min-(AtStart.Max-Origin),Bounds.Max+(Origin-AtStart.Min));
                if(!TryRayAabb(Ray,Reach.ExpandClamped(ContactSlop),out _,out _)){ continue; }
                if(PhysicsShapeCast.TryCast(Query,Direction,Distance,this.CreateShape(Body),false,this.CastTriangles,out var Hit)){
                    Results.Add(new PhysicsSweepHit(Body.Entity,StableId,Hit.Time,Hit.Point,Hit.Normal));
                }
            }
            Results.Sort(Start,Results.Count-Start,PhysicsSweepHitComparer.Instance);
            return new PhysicsQueryResult(PhysicsQueryStatus.Success,Results.Count-Start);
        }
        catch(OverflowException){
            Results.RemoveRange(Start,Results.Count-Start);
            return new PhysicsQueryResult(PhysicsQueryStatus.NumericOverflow,0);
        }
    }

    /// <summary>
    /// <paramref name="Position"/> に配置した球またはカプセルが貫入している箇所をすべて返す。静的三角形メッシュでは、貫入した三角形ごとに1つ、他のボディではボディごとに1つの
    /// 接触点を返す。安定 ID、続いて形状要素で順序付ける。法線は問い合わせ形状からボディへ向ける。トリガーは対象外。
    /// </summary>
    public PhysicsQueryResult CollectContacts(in Collider Shape,in Logical.Vector3 Position,in LogicalQuaternion Rotation,PhysicsLayerMask Layers,List<PhysicsShapeContact> Results)=>
        this.CollectContacts(Shape,Position,Rotation,Layers,Results,null,Logical.Vector3.Zero);

    /// <remarks>
    /// 箱の辺や角では、触れている面が 2 つか 3 つあるが、接触点は 1 つしか返さない。<paramref name="Up"/> を渡すと、そのうちいちばん <paramref name="Up"/> を向いた面を
    /// <see cref="PhysicsShapeContact.SurfaceNormal"/> に入れる。ゼロなら接触の向きのままにする。
    /// </remarks>
    public PhysicsQueryResult CollectContacts(in Collider Shape,in Logical.Vector3 Position,in LogicalQuaternion Rotation,PhysicsLayerMask Layers,
        List<PhysicsShapeContact> Results,LogicalScalar? WalkableCos,Logical.Vector3 Up){
        ArgumentNullException.ThrowIfNull(Results);
        if(Shape.Shape is not (ColliderShape.Sphere or ColliderShape.Capsule)||Shape.Radius<=LogicalScalar.Zero||Shape.HalfHeight<LogicalScalar.Zero){
            return new PhysicsQueryResult(PhysicsQueryStatus.InvalidInput,0);
        }
        int Start=Results.Count;
        try {
            PhysicsCollisionShape Query=new(Shape,Position,Rotation,null);
            PhysicsAabb Bounds=this.NarrowPhase.CalculateBounds(Query);
            this.QueryCandidates.Clear();
            this.Broadphase.Query(Bounds,this.QueryCandidates);
            this.QueryCandidates.Sort();
            foreach(ulong StableId in this.QueryCandidates){
                Body Body=this.Bodies[StableId];
                if(Body.Faulted||!Layers.Contains(Body.Collider.Layer)||Body.Collider.IsTrigger){ continue; }
                PhysicsCollisionShape Target=this.CreateShape(Body);
                if(Body.Collider.Shape==ColliderShape.StaticTriangleMesh){
                    foreach(PhysicsContactCandidate Contact in this.GetMeshQueryContacts(Query,Target,WalkableCos)){
                        Results.Add(new PhysicsShapeContact(Body.Entity,StableId,Contact.Position,Contact.Normal,Contact.Penetration,
                            Contact.SurfaceNormal.LengthSquared.IsZero?-Contact.Normal:Contact.SurfaceNormal));
                    }
                }
                else if(this.NarrowPhase.TryCreateContact(Query,Target,out PhysicsContactCandidate Contact)){
                    Results.Add(new PhysicsShapeContact(Body.Entity,StableId,Contact.Position,Contact.Normal,Contact.Penetration,
                        PhysicsNarrowPhase.UpwardFace(Target,-Contact.Normal,Up)));
                }
            }
            return new PhysicsQueryResult(PhysicsQueryStatus.Success,Results.Count-Start);
        }
        catch(OverflowException){
            Results.RemoveRange(Start,Results.Count-Start);
            return new PhysicsQueryResult(PhysicsQueryStatus.NumericOverflow,0);
        }
    }

    private List<PhysicsContactCandidate> GetMeshQueryContacts(in PhysicsCollisionShape Query,in PhysicsCollisionShape Mesh,LogicalScalar? WalkableCos){
        this.ContactScratch.Clear();
        if(Mesh.Asset is not { Kind:PhysicsShapeAssetKind.StaticTriangleMesh } Asset){ return this.ContactScratch; }

        var Collider=Query.Collider;
        var Key=new MeshContactKey(Query.Position,Query.Rotation,Collider.Shape,Collider.Center,Collider.Radius,Collider.HalfHeight,
            WalkableCos,Asset,Mesh.Position,Mesh.Rotation);
        // 再利用は不変の三角形と完全一致する入力に限定する。候補ボディとそのフィルターは毎回ワールドから選ぶ。
        var Index=HashCode.Combine(Query.Position,Asset,Mesh.Position,WalkableCos)&(MeshContactCacheSlots-1);
        var Cache=this.MeshContactCache??=new MeshContactCacheEntry?[MeshContactCacheSlots];
        var Entry=Cache[Index];
        if(Entry is not null&&Entry.Key==Key){ return Entry.Contacts; }

        this.NarrowPhase.CollectMeshContacts(Query,Mesh,this.ContactScratch,true,WalkableCos);
        if(this.ContactScratch.Count>MaximumCachedMeshContacts){ return this.ContactScratch; }
        Entry??=Cache[Index]=new MeshContactCacheEntry();
        Entry.Contacts.Clear();
        Entry.Contacts.AddRange(this.ContactScratch);
        Entry.Key=Key;
        return Entry.Contacts;
    }

    public bool HasOnlyHorizontalFloor(in Collider Capsule,in Logical.Vector3 Position,LogicalScalar Free,LogicalScalar Touching,
        LogicalScalar HighestPlane,LogicalScalar WalkableCos,PhysicsLayerMask Layers){
        try {
            var High=this.NarrowPhase.CalculateBounds(new(Capsule,Position with { U=Free },LogicalQuaternion.Identity,null));
            var Low=this.NarrowPhase.CalculateBounds(new(Capsule,Position with { U=Touching },LogicalQuaternion.Identity,null));
            var Swept=new PhysicsAabb(Low.Min,High.Max);
            this.QueryCandidates.Clear();
            this.Broadphase.Query(Swept,this.QueryCandidates);
            bool Found=false;
            foreach(var StableId in this.QueryCandidates){
                var Body=this.Bodies[StableId];
                if(Body.Faulted||Body.Collider.IsTrigger||!Layers.Contains(Body.Collider.Layer)){ continue; }
                if(!this.NarrowPhase.HasOnlyHorizontalSupport(this.CreateShape(Body),Swept,HighestPlane,WalkableCos)){ return false; }
                Found=true;
            }
            return Found;
        }
        catch(OverflowException){ return false; }
    }

    public PhysicsQueryResult Overlap(in PhysicsAabb Bounds,PhysicsLayerMask Layers,List<PhysicsOverlapHit> Results){
        ArgumentNullException.ThrowIfNull(Results);
        int Start=Results.Count;
        this.QueryCandidates.Clear();
        this.Broadphase.Query(Bounds,this.QueryCandidates);
        foreach(ulong StableId in this.QueryCandidates){
            Body Body=this.Bodies[StableId];
            if(Layers.Contains(Body.Collider.Layer)&&CalculateBounds(Body).Intersects(Bounds)){
                Results.Add(new PhysicsOverlapHit(Body.Entity,StableId));
            }
        }
        return new PhysicsQueryResult(PhysicsQueryStatus.Success,Results.Count-Start);
    }

    public bool TryGetBodyState(Entity Entity,out PhysicsBodyState State){
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong StableId)||!this.Bodies.TryGetValue(StableId,out Body? Body)){
            State=default;
            return false;
        }
        State=CaptureBodyState(Body);
        return true;
    }

    /// <summary>当たりの形と、今の置き方。壊れた計算で止めたボディでは false。</summary>
    public bool TryGetSurface(ulong StableId,out Collider Collider,out PhysicsShapeAsset?Asset,out PhysicsBodyState State){
        if(!this.Bodies.TryGetValue(StableId,out var Body)||Body.Faulted){
            (Collider,Asset,State)=(default,null,default);
            return false;
        }
        (Collider,Asset,State)=(Body.Collider,Body.Asset,CaptureBodyState(Body));
        return true;
    }

    public bool TryGetReactionReceiver(Entity Entity,out PhysicsBodyState State){
        State=default;
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong Id)||!this.Bodies.TryGetValue(Id,out var Body)
            ||Body.Faulted||!IsDynamic(Body)||!CanAccumulateAngularImpulse(Body.Collider.Shape)){return false;}
        State=CaptureBodyState(Body);
        return true;
    }

    public bool TryCaptureTerrainReaction(Entity Entity,Logical.Vector3 Origin){
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong Id)||!this.Bodies.TryGetValue(Id,out var Cell)
            ||Cell.Faulted||Cell.TerrainOwner!=null||Cell.Collider.Shape!=ColliderShape.StaticTriangleMesh
            ||Cell.RigidBody is not {MotionType:PhysicsMotionType.Kinematic}){return false;}
        if(!Cell.TerrainReactionOrigin.HasValue){this.TerrainReactionCaptureCount++;}
        Cell.TerrainReactionOrigin=Origin;
        Cell.TerrainReaction=default;
        return true;
    }

    public TerrainReactionImpulse EndTerrainReactionCapture(Entity Entity){
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong Id)||!this.Bodies.TryGetValue(Id,out var Cell)){return default;}
        if(!Cell.TerrainReactionOrigin.HasValue){return default;}
        this.TerrainReactionCaptureCount--;
        var Result=Cell.TerrainReaction;
        Cell.TerrainReactionOrigin=null;
        Cell.TerrainReaction=default;
        return Result;
    }

    public LogicalScalar ApplyTerrainReaction(Entity Entity,ulong Tick,in TerrainReactionImpulse Reaction){
        var Body=this.Bodies[this.StableIdByEntity[Entity]];
        var Mass=Body.RigidBody!.Value.Mass;
        if(Reaction==default){return Mass;}
        var Linear=Body.DeferredLinearImpulse;
        var Angular=Body.DeferredAngularImpulse;
        var Velocity=Body.Velocity;
        Velocity.Linear+=ResolveLinearImpulseKeepingRemainder(Reaction.Linear,Mass,ref Linear);
        Velocity.Angular+=ResolveAngularImpulse(Body,Reaction.Angular,ApplyInverseInertia(Body,Reaction.Angular),ref Angular);
        Body.Velocity=Velocity;
        Body.DeferredLinearImpulse=Linear;
        Body.DeferredAngularImpulse=Angular;
        if(Body.IsSleeping){Wake(Body,Tick,this.MutableEvents);this.MutableEvents.Sort(static(Left,Right)=>PhysicsEvent.Compare(Left,Right));}
        return Mass;
    }

    /// <summary>ボディの表面材質（ADR-0078/M0109）。車両のタイヤは、レイが当たった面の摩擦を読み取る。UE ではヒットした面の物理マテリアルを読む。</summary>
    public bool TryGetMaterial(Entity Entity,out PhysicsMaterial Material){
        if(!this.StableIdByEntity.TryGetValue(Entity,out ulong StableId)||!this.Bodies.TryGetValue(StableId,out Body? Body)){
            Material=default;
            return false;
        }
        Material=Body.Collider.Material;
        return true;
    }

    public int CollectDebugBodies(List<PhysicsDebugBody> Results,int MaximumCount=8192){
        ArgumentNullException.ThrowIfNull(Results);
        if(MaximumCount<0){ throw new ArgumentOutOfRangeException(nameof(MaximumCount)); }
        int Start=Results.Count;
        foreach(KeyValuePair<ulong,Body> Pair in this.Bodies){
            if(Results.Count-Start>=MaximumCount){ break; }
            Body Body=Pair.Value;
            Results.Add(new PhysicsDebugBody(Body.Entity.Id,Body.StableId,CalculateBounds(Body),Body.Position,Body.Velocity.Linear,Body.IsSleeping,Body.RigidBody?.MotionType));
        }
        return Results.Count-Start;
    }

    public int CollectContactManifolds(List<PhysicsContactManifold> Results,int MaximumCount=int.MaxValue){
        ArgumentNullException.ThrowIfNull(Results);
        if(MaximumCount<0){ throw new ArgumentOutOfRangeException(nameof(MaximumCount)); }
        int Start=Results.Count;
        foreach(KeyValuePair<(ulong First,ulong Second),CachedContact> Pair in this.ContactCache){
            if(Results.Count-Start>=MaximumCount){ break; }
            CachedContact Contact=Pair.Value;
            if(!Contact.Active||Contact.IsTrigger){ continue; }
            List<PhysicsContactPoint> Points=new(Contact.PointCount);
            for(int Index=0;Index<Contact.PointCount;Index++){
                CachedPoint Point=Contact.Points[Index];
                Points.Add(new PhysicsContactPoint(Point.Position,Point.Normal,Point.Penetration,Point.NormalImpulse));
            }
            Results.Add(new PhysicsContactManifold(
                BuildPairId(Pair.Key.First,Pair.Key.Second),Contact.First.Entity,Contact.Second.Entity,Points){
                    SphereArithmetic=Contact.SphereArithmetic,
                });
        }
        return Results.Count-Start;
    }

    public int CollectBroadphaseDebugNodes(List<PhysicsDebugTreeNode>Results,int MaximumCount)=>
        this.Broadphase.CollectDebugNodes(Results,MaximumCount);

    public int CollectBodyStates(List<PhysicsBodyState> Results){
        int Start=Results.Count;
        foreach(KeyValuePair<ulong,Body> Pair in this.Bodies){
            Body Body=Pair.Value;
            Results.Add(CaptureBodyState(Body));
        }
        return Results.Count-Start;
    }

    private static PhysicsBodyState CaptureBodyState(Body Body)=>new(
        Body.Entity,Body.StableId,Body.RigidBody?.MotionType,Body.Position,Body.Rotation,Body.Velocity,Body.IsSleeping,Body.SleepTicks) {
        DeferredLinearImpulse=Body.DeferredLinearImpulse,
        DeferredAngularImpulse=Body.DeferredAngularImpulse,
    };

    public void CollectBodyContinuations(List<(Entity Entity,PhysicsBodyContinuation State)> Results){
        foreach(var Body in this.Bodies.Values){
            if(!IsDynamic(Body)){continue;}
            var State=new PhysicsBodyContinuation(new(Body.DeferredLinearImpulse,Body.DeferredAngularImpulse),
                Body.SleepTicks,Body.IsSleeping,Body.WakeRequested,ChangedRestingGravity(Body));
            if(State!=default){Results.Add((Body.Entity,State));}
        }
    }

    public bool CanRestoreBodyContinuation(Entity Entity,in PhysicsBodyContinuation State)=>
        this.StableIdByEntity.TryGetValue(Entity,out var Id)&&this.Bodies.TryGetValue(Id,out var Body)&&IsDynamic(Body)
        &&(State.Impulse.Angular==default||CanAccumulateAngularImpulse(Body.Collider.Shape));

    public void RestoreBodyContinuation(Entity Entity,in PhysicsBodyContinuation State){
        var Body=this.Bodies[this.StableIdByEntity[Entity]];
        Body.DeferredLinearImpulse=State.Impulse.Linear;
        Body.DeferredAngularImpulse=State.Impulse.Angular;
        Body.SleepTicks=State.SleepTicks;
        Body.IsSleeping=State.IsSleeping;
        Body.WakeRequested=State.WakeRequested;
        Body.RestingGravity=State.RestingGravity??GravityQuery.Everywhere;
    }

}
