using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.World;
using SimulationCommand=AIGameEngine.Runtime.Simulation.SimulationCommand<AIGameEngine.Runtime.Physics.PhysicsCommand>;

namespace AIGameEngine.Runtime.Physics;

public sealed partial class DeterministicPhysicsWorld {
    private Logical.Vector3 IntegratePositionWithCcd(Body Body,Logical.Vector3 Previous,Logical.Vector3 Predicted,out LogicalScalar Stop,
        bool ContinueSphereSweep=false){
        Stop=LogicalScalar.One;
        if(Predicted==Previous||!ContinueSphereSweep&&Body.RigidBody is not { Ccd:PhysicsCcdMode.ContinuousStatic or PhysicsCcdMode.ContinuousDynamic }){return Predicted;}
        Logical.Vector3 Displacement=Predicted-Previous;
        if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(
            new(Displacement.R,Displacement.U,Displacement.F),out var Distance,out var Unit)){throw new OverflowException();}
        if(Distance.IsZero){return Predicted;}
        Logical.Vector3 Direction=new(Unit.R,Unit.U,Unit.F);
        PhysicsAabb StartBounds=this.CalculateBounds(Body,Previous);
        PhysicsAabb EndBounds=this.CalculateBounds(Body,Predicted);
        PhysicsAabb Swept=Combine(StartBounds,EndBounds);
        var IsSphere=Body.Collider.Shape==ColliderShape.Sphere;
        if(IsSphere){Swept=Swept.ExpandClamped(PhysicsNarrowPhase.TriangleHalfThickness);}
        Logical.Vector3 StartCenter=IsSphere
            &&PhysicsNarrowPhase.TryColliderCenter(this.CreateShape(Body,Previous),out var SphereCenter)
                ?SphereCenter:StartBounds.Min+(StartBounds.Max-StartBounds.Min)/2;
        Logical.Vector3 HalfExtents=(StartBounds.Max-StartBounds.Min)/LogicalScalar.FromInt64(2);
        PhysicsRay Ray=new(StartCenter,Direction,Distance);
        this.QueryCandidates.Clear();
        this.Broadphase.Query(Swept,this.QueryCandidates);
        bool Found=false;
        LogicalScalar Earliest=Distance;
        Logical.Vector3 HitNormal=default;
        Body? HitBody=null;
        bool HitSpherePair=false;
        Logical.Vector3? HitSurfacePoint=null;
        foreach(ulong StableId in this.QueryCandidates){
            if(StableId==Body.StableId){ continue; }
            Body Other=this.Bodies[StableId];
            if(Other.RigidBody is not null||Other.Faulted||Other.Collider.IsTrigger||Body.Collider.IsTrigger
                ||!CanCollide(Body,Other)||this.AreJoined(Body,Other)){ continue; }
            var SpherePair=IsSphere&&Other.Collider.Shape==ColliderShape.Sphere;
            LogicalScalar HitDistance;
            Logical.Vector3 RayNormal;
            Logical.Vector3? SurfacePoint=null;
            if(SpherePair){
                if(!PhysicsNarrowPhase.TrySweepSphere(Ray,Displacement,Body.Collider.Radius,this.CreateShape(Other),out HitDistance,out RayNormal,out var Tangent)
                    ||Tangent){continue;}
            }else if(Body.Collider.Shape!=ColliderShape.StaticTriangleMesh){
                var Mover=this.CreateShape(Body,Previous);
                var Target=this.CreateShape(Other);
                if(!PhysicsShapeCast.TryCast(Mover,Displacement,LogicalScalar.One,Target,true,this.CastTriangles,out var Cast)){continue;}
                HitDistance=Distance*Cast.Time;
                RayNormal=Cast.Normal;
                SurfacePoint=PhysicsShapeCast.ImpactPoint(Mover with { Position=Previous+Displacement*Cast.Time },Target,Cast);
            }else{
                PhysicsAabb Bounds=this.CalculateBounds(Other);
                PhysicsAabb Expanded=new(Bounds.Min-HalfExtents,Bounds.Max+HalfExtents);
                if(!TryRayAabb(Ray,Expanded,out HitDistance,out RayNormal)){continue;}
            }
            if(!Found||HitDistance<Earliest||HitDistance==Earliest&&StableId<HitBody!.StableId){
                Found=true;
                Earliest=HitDistance;
                HitNormal=RayNormal;
                HitBody=Other;
                HitSpherePair=SpherePair;
                HitSurfacePoint=SurfacePoint;
            }
        }
        if(!Found||HitBody is null){ return Predicted; }
        var Skin=HitSpherePair?Min(ContactSlop,Min(Body.Collider.Radius,HitBody.Collider.Radius)/16):ContactSlop;
        LogicalScalar Travel=Max(LogicalScalar.Zero,Earliest-Skin);
        Stop=Travel/Distance;
        Logical.Vector3 Result=Previous+Direction*Travel;
        Body First=Body.StableId<HitBody.StableId?Body:HitBody;
        Body Second=ReferenceEquals(First,Body)?HitBody:Body;
        Logical.Vector3 Normal=ReferenceEquals(First,Body)?-HitNormal:HitNormal;
        var Point=HitSurfacePoint??(StartCenter+Direction*Earliest);
        if(HitSpherePair){Point-=HitNormal*Body.Collider.Radius;}
        PhysicsContactCandidate Contact=new(Point,Normal,Skin,uint.MaxValue);
        this.CcdContacts.Add(new CcdContact(First.StableId,Second.StableId,Contact,Body.StableId));
        return Result;
    }

    private void RecordMotion(Body Body,Logical.Vector3 Start,LogicalQuaternion Rotation,
        Logical.Vector3 Displacement,LogicalScalar Stop){
        if(!PhysicsNarrowPhase.TryColliderCenter(this.CreateShape(Body,Start,Rotation),out var Center)){return;}
        this.SweptMotions.Add(this.CreateMotion(Body,Start,Center,Rotation,Displacement,LogicalScalar.Zero,Stop,
            Body.RigidBody?.Ccd==PhysicsCcdMode.ContinuousDynamic));
    }

    private SweptMotion CreateMotion(Body Body,Logical.Vector3 Start,Logical.Vector3 Center,LogicalQuaternion Rotation,
        Logical.Vector3 Displacement,LogicalScalar StartTime,LogicalScalar Stop,bool CanSweep){
        PhysicsAabb AtStart;
        if(Body.Collider.Shape==ColliderShape.Sphere){
            var Radius=Body.Collider.Radius;
            AtStart=PhysicsAabb.FromCenterHalfExtents(Center,new(Radius,Radius,Radius));
        }else{
            AtStart=this.CalculateBounds(Body,Start,Rotation);
        }
        var Travel=Displacement*(Stop-StartTime);
        var Swept=Combine(AtStart,new(AtStart.Min+Travel,AtStart.Max+Travel));
        return new(Body,Start,Center,Rotation,Displacement,StartTime,Stop,Swept,CanSweep);
    }

    private void FindSweptPairs(){
        this.SweptPairs.Clear();
        this.SweptMotions.Sort(static(Left,Right)=>{
            int Order=Left.Bounds.Min.R.CompareTo(Right.Bounds.Min.R);
            return Order!=0?Order:Left.Body.StableId.CompareTo(Right.Body.StableId);
        });
        for(int I=0;I<this.SweptMotions.Count;I++){
            var Left=this.SweptMotions[I];
            for(int J=I+1;J<this.SweptMotions.Count;J++){
                var Right=this.SweptMotions[J];
                if(Right.Bounds.Min.R>Left.Bounds.Max.R){break;}
                if(!Left.CanSweep&&!Right.CanSweep||!Left.Bounds.Intersects(Right.Bounds)||!CanCollide(Left.Body,Right.Body)||this.AreJoined(Left.Body,Right.Body)){continue;}
                var LeftId=Left.Body.StableId;
                var RightId=Right.Body.StableId;
                var Key=(Math.Min(LeftId,RightId),Math.Max(LeftId,RightId));
                if(this.SolvedSweptPairs.Contains(Key)){continue;}
                this.SweptPairs.Add(LeftId<RightId?(I,J):(J,I));
            }
        }

    }

    private void ResolveSweeps(ulong Tick,LogicalScalar DeltaSeconds){
        this.SolvedSweptPairs.Clear();
        this.FindSweptPairs();
        var CurrentTime=LogicalScalar.Zero;
        while(this.SweptPairs.Count>0||this.TerrainMotions.Count>0){
            int Selected=-1;
            var Earliest=LogicalScalar.One;
            var Normal=Logical.Vector3.Zero;
            var BestKey=(ulong.MaxValue,ulong.MaxValue);
            for(int Index=0;Index<this.SweptPairs.Count;Index++){
                var (FirstIndex,SecondIndex)=this.SweptPairs[Index];
                var First=this.SweptMotions[FirstIndex];
                var Second=this.SweptMotions[SecondIndex];
                if(!this.TrySweepMotions(First,Second,CurrentTime,out var Time,out var HitNormal)){continue;}
                var Key=(First.Body.StableId,Second.Body.StableId);
                if(Time>Earliest||Time==Earliest&&PairKeyComparer.Instance.Compare(Key,BestKey)>=0){continue;}
                Selected=Index;
                Earliest=Time;
                Normal=HitNormal;
                BestKey=Key;
            }

            int TerrainSphere=-1;
            TerrainMotion HitTerrain=default;
            Logical.Vector3 TerrainPoint=default;
            for(int Index=0;Index<this.SweptMotions.Count;Index++){
                var Sphere=this.SweptMotions[Index];
                if(!Sphere.CanSweep||!Sphere.IsSphere||Sphere.Body.Faulted){continue;}
                foreach(var Terrain in this.TerrainMotions){
                    var Cell=Terrain.Cell;
                    if(Cell.Faulted||Cell.TerrainOwner?.Faulted==true||!CanCollide(Sphere.Body,Cell)||!Sphere.Bounds.Intersects(Terrain.Bounds)){continue;}
                    var Key=(Math.Min(Sphere.Body.StableId,Cell.StableId),Math.Max(Sphere.Body.StableId,Cell.StableId));
                    if(this.SolvedSweptPairs.Contains(Key)
                        ||!this.TrySweepTerrain(Sphere,Terrain,CurrentTime,DeltaSeconds,out var Time,out var HitPoint,out var Outward)
                        ||Time>Earliest||Time==Earliest&&PairKeyComparer.Instance.Compare(Key,BestKey)>=0){continue;}
                    TerrainSphere=Index;
                    HitTerrain=Terrain;
                    TerrainPoint=HitPoint;
                    Earliest=Time;
                    Normal=Key.Item1==Cell.StableId?Outward:-Outward;
                    BestKey=Key;
                }
            }
            if(TerrainSphere>=0){
                this.ResolveTerrainImpact(TerrainSphere,HitTerrain,BestKey,TerrainPoint,Normal,Earliest,Tick,DeltaSeconds);
                this.FindSweptPairs();
                CurrentTime=Earliest;
                continue;
            }
            if(Selected<0){break;}

            var (HitFirst,HitSecond)=this.SweptPairs[Selected];
            var A=this.SweptMotions[HitFirst];
            var B=this.SweptMotions[HitSecond];
            var Point=A.IsSphere&&B.IsSphere?A.CenterAt(Earliest)+Normal*A.Body.Collider.Radius:this.MotionImpactPoint(A,B,Earliest,Normal);
            this.ClipMotion(HitFirst,Earliest);
            this.ClipMotion(HitSecond,Earliest);
            this.SolvedSweptPairs.Add(BestKey);
            var Candidate=new PhysicsContactCandidate(Point,Normal,ContactSlop,uint.MaxValue);
            // 先行する静的接触の力積はティック末尾に処理する。その軌道を先に反発させない。
            if((A.Stop==LogicalScalar.One||Earliest<A.Stop)&&(B.Stop==LogicalScalar.One||Earliest<B.Stop)){
                var Applied=SolveCcdImpact(A.Body,B.Body,Point,Normal,Tick,this.MutableEvents,DeltaSeconds);
                this.CcdContacts.Add(new(A.Body.StableId,B.Body.StableId,Candidate,AppliedImpulse:Applied));
                this.ContinueMotion(HitFirst,Earliest,DeltaSeconds);
                this.ContinueMotion(HitSecond,Earliest,DeltaSeconds);
                // 反発後に初期の掃引範囲から外れた軌道も、新しい候補を作る。
                this.FindSweptPairs();
            }else{
                this.CcdContacts.Add(new(A.Body.StableId,B.Body.StableId,Candidate));
                this.SweptPairs.RemoveAt(Selected);
            }
            CurrentTime=Earliest;
        }
        this.SweptPairs.Clear();
        this.SweptMotions.Clear();
        this.TerrainMotions.Clear();
    }

    private bool TrySweepTerrain(in SweptMotion Sphere,in TerrainMotion Terrain,LogicalScalar Start,LogicalScalar DeltaSeconds,
        out LogicalScalar Time,out Logical.Vector3 Point,out Logical.Vector3 Outward){
        Time=default;
        Point=Outward=default;
        var Mesh=this.CreateShape(Terrain.Cell).Asset!;
        var Radius=Sphere.Body.Collider.Radius+PhysicsNarrowPhase.TriangleHalfThickness;
        while(Start<LogicalScalar.One){
            var End=LogicalScalar.One;
            if(Sphere.Stop>Start){End=Min(End,Sphere.Stop);}
            if(Terrain.Stop>Start){End=Min(End,Terrain.Stop);}
            var Interval=End-Start;
            var Relative=Sphere.OffsetAt(End)-Sphere.OffsetAt(Start)-(Terrain.PositionAt(End)-Terrain.PositionAt(Start));
            if(Terrain.Spin==Logical.Vector3.Zero){
                var FramePosition=Terrain.PositionAt(Start);
                if(TryTerrainPose(Terrain.Rotation,Terrain.Offset,out var Origin,out var Rotation)
                    &&Rotation.Conjugate().TryRotate(Sphere.CenterAt(Start)-FramePosition-Origin,out var Local)
                    &&Rotation.Conjugate().TryRotate(Relative,out var Sweep)
                    &&this.NarrowPhase.TrySweepLinearTerrain(Mesh,Local,Sweep,Radius,out var Fraction,out var LocalPoint,out var LocalNormal)
                    &&Rotation.TryRotate(LocalPoint,out var Surface)&&Rotation.TryRotate(LocalNormal,out var WorldNormal)){
                    Time=Start+Interval*Fraction;
                    Point=Terrain.PositionAt(Time)+Origin+Surface;
                    Outward=WorldNormal;
                    return true;
                }
                Start=End;
                continue;
            }
            var Travel=Length(Relative)+Terrain.Turn*Interval;
            if(Travel.IsZero){Start=End;continue;}
            var At=Start;
            List<int>? Triangles=null;
            // 相対移動距離と、回転で頂点が動ける最大距離から安全な前進幅を求める。
            for(int Iteration=0;Iteration<128;Iteration++){
                var OwnerRotation=Terrain.RotationAt(At,DeltaSeconds);
                if(!TryTerrainPose(OwnerRotation,Terrain.Offset,out var Origin,out var Rotation)
                    ||!Rotation.Conjugate().TryRotate(Sphere.CenterAt(At)-Terrain.PositionAt(At)-Origin,out var Local)){break;}
                Triangles??=this.NarrowPhase.FindTerrainSweepTriangles(Mesh,Local,Travel+Radius+ContactSlop);
                if(!PhysicsNarrowPhase.TryTerrainDistance(Mesh,Triangles,Local,out var Distance,out var Nearest,out var Normal)){break;}
                var Gap=Distance-Radius;
                if(Gap<=ContactSlop){
                    if(!Rotation.TryRotate(Normal,out var WorldNormal)||!Rotation.TryRotate(Nearest,out var WorldNearest)){break;}
                    var OwnerPosition=Terrain.PositionAt(At);
                    var Lever=Origin+WorldNearest;
                    // すでに支持されている球や離れる球は通常の接触処理に任せる。
                    var Approach=Relative-Logical.Vector3.Cross(Terrain.Spin*(DeltaSeconds*Interval),Lever);
                    if(At==Start&&Logical.Vector3.Dot(Approach,WorldNormal)>=LogicalScalar.Zero){break;}
                    Time=At;
                    Outward=WorldNormal;
                    Point=OwnerPosition+Lever;
                    return true;
                }
                if(At==End||Gap-ContactSlop>Travel){break;}
                // 半分の幅を使い、固定小数点の丸めで衝突の手前を飛び越えないようにする。
                var Step=(Min(Gap,Travel)/Travel)*Interval/2;
                if(Step.IsZero){break;}
                At+=Min(Step,End-At);
            }
            Start=End;
        }
        return false;
    }

    private void ResolveTerrainImpact(int Index,in TerrainMotion Terrain,(ulong,ulong) Key,
        Logical.Vector3 Point,Logical.Vector3 Normal,LogicalScalar Time,ulong Tick,LogicalScalar DeltaSeconds){
        this.ClipMotion(Index,Time);
        var Owner=Terrain.Cell.TerrainOwner??Terrain.Cell;
        var EndPosition=Owner.Position;
        var EndRotation=Owner.Rotation;
        var EndVelocity=Owner.Velocity;
        Owner.Position=Terrain.PositionAt(Time);
        Owner.Rotation=Terrain.RotationAt(Time,DeltaSeconds);
        if(Terrain.PrescribedVelocity is { } Velocity){Owner.Velocity=Velocity;}
        LogicalScalar Applied;
        try{
            Applied=SolveCcdImpact(this.Bodies[Key.Item1],this.Bodies[Key.Item2],Point,Normal,Tick,this.MutableEvents,DeltaSeconds);
        }finally{
            Owner.Position=EndPosition;
            Owner.Rotation=EndRotation;
            if(Terrain.PrescribedVelocity.HasValue){Owner.Velocity=EndVelocity;}
        }
        this.SolvedSweptPairs.Add(Key);
        this.CcdContacts.Add(new(Key.Item1,Key.Item2,new(Point,Normal,ContactSlop,uint.MaxValue),AppliedImpulse:Applied));
        this.ContinueMotion(Index,Time,DeltaSeconds);
    }

    private PhysicsCollisionShape MotionShape(in SweptMotion Motion,LogicalScalar Time)=>
        this.CreateShape(Motion.Body,Motion.PositionAt(Time),Motion.Rotation);

    private Logical.Vector3 MotionImpactPoint(in SweptMotion First,in SweptMotion Second,LogicalScalar Time,Logical.Vector3 Normal){
        var Mover=this.MotionShape(First,Time);
        var Target=this.MotionShape(Second,Time);
        PhysicsNarrowPhase.TryColliderCenter(Mover,out var Center);
        // 法線は First から Second へ向く。掃引の結果は逆向き。
        return PhysicsShapeCast.ImpactPoint(Mover,Target,new(LogicalScalar.Zero,Center,-Normal));
    }

    private bool TrySweepMotions(in SweptMotion First,in SweptMotion Second,LogicalScalar Start,
        out LogicalScalar Time,out Logical.Vector3 Normal){
        if(First.IsSphere&&Second.IsSphere){ return TrySweepSphereMotions(First,Second,Start,out Time,out Normal); }
        while(Start<LogicalScalar.One){
            var End=LogicalScalar.One;
            if(First.Stop>Start){End=Min(End,First.Stop);}
            if(Second.Stop>Start){End=Min(End,Second.Stop);}
            var Relative=First.OffsetAt(End)-First.OffsetAt(Start)-(Second.OffsetAt(End)-Second.OffsetAt(Start));
            if(Relative!=Logical.Vector3.Zero
                &&PhysicsShapeCast.TryCast(this.MotionShape(First,Start),Relative,LogicalScalar.One,this.MotionShape(Second,Start),true,this.CastTriangles,out var Hit)){
                Time=Start+(End-Start)*Hit.Time;
                Normal=-Hit.Normal;
                return true;
            }
            Start=End;
        }
        Time=default;
        Normal=default;
        return false;
    }

    private static bool TrySweepSphereMotions(in SweptMotion First,in SweptMotion Second,LogicalScalar Start,
        out LogicalScalar Time,out Logical.Vector3 Normal){
        // 静的接触などで一方が先に止まると、そこから先は相対速度が変わる。
        while(Start<LogicalScalar.One){
            var End=LogicalScalar.One;
            if(First.Stop>Start){End=Min(End,First.Stop);}
            if(Second.Stop>Start){End=Min(End,Second.Stop);}
            var FirstCenter=First.CenterAt(Start);
            var SecondCenter=Second.CenterAt(Start);
            var FirstDelta=First.OffsetAt(End)-First.OffsetAt(Start);
            var SecondDelta=Second.OffsetAt(End)-Second.OffsetAt(Start);
            var Relative=FirstDelta-SecondDelta;
            if(Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Relative.R,Relative.U,Relative.F),out var Length,out var Direction)
                &&!Length.IsZero&&PhysicsNarrowPhase.TrySweepSphere(new(FirstCenter,new(Direction.R,Direction.U,Direction.F),Length),
                    Relative,First.Body.Collider.Radius,SecondCenter,Second.Body.Collider.Radius,out var Entry,out var Outward,out var Tangent)
                &&!Tangent){
                Time=Start+(End-Start)*(Entry/Length);
                Normal=-Outward;
                return true;
            }
            Start=End;
        }
        Time=default;
        Normal=default;
        return false;
    }

    private void ClipMotion(int Index,LogicalScalar Time){
        var Motion=this.SweptMotions[Index];
        if(Time>=Motion.Stop){return;}
        Motion.Body.Position=Motion.Start+Motion.OffsetAt(Time);
        this.Broadphase.Upsert(Motion.Body.StableId,this.CalculateBounds(Motion.Body));
        this.SweptMotions[Index]=Motion with {Stop=Time};
        this.CcdContacts.RemoveAll(Contact=>Contact.StaticSweepMover==Motion.Body.StableId);
    }

    private static LogicalScalar SolveCcdImpact(Body First,Body Second,Logical.Vector3 Point,Logical.Vector3 Normal,
        ulong Tick,List<PhysicsEvent> Events,LogicalScalar DeltaSeconds){
        var Contact=new CachedContact(First,Second) {
            PointCount=1,KeepLinearRemainder=First.Collider.Shape==ColliderShape.Sphere&&Second.Collider.Shape==ColliderShape.Sphere,
        };
        if(Contact.FirstResponse.IsSleeping){Wake(Contact.FirstResponse,Tick,Events);}
        if(Contact.SecondResponse.IsSleeping){Wake(Contact.SecondResponse,Tick,Events);}
        Contact.Points[0]=new CachedPoint {Position=Point,Normal=Normal,Penetration=ContactSlop};
        PrepareBounce(Contact,0,DeltaSeconds);
        for(int Iteration=0;Iteration<8;Iteration++){SolveVelocity(Contact,0,DeltaSeconds);}
        AccumulateTerrainReactions(Contact);
        return Contact.Points[0].NormalImpulse;
    }

    private static void AccumulateTerrainReactions(CachedContact Contact){
        if(Contact.FirstReaction!=default){Contact.First.TerrainReaction=Contact.First.TerrainReaction.Add(Contact.FirstReaction);}
        if(Contact.SecondReaction!=default){Contact.Second.TerrainReaction=Contact.Second.TerrainReaction.Add(Contact.SecondReaction);}
    }

    private void ContinueMotion(int Index,LogicalScalar Time,LogicalScalar DeltaSeconds){
        var Motion=this.SweptMotions[Index];
        var Body=Motion.Body;
        var Start=Body.Position;
        var Center=Motion.CenterAt(Time);
        var Remaining=LogicalScalar.One-Time;
        var Delta=Body.Velocity.Linear*DeltaSeconds;
        Body.Position=this.IntegratePositionWithCcd(Body,Start,Start+Delta*Remaining,out var Limit,ContinueSphereSweep:true);
        this.Broadphase.Upsert(Body.StableId,this.CalculateBounds(Body));
        this.SweptMotions[Index]=this.CreateMotion(Body,Start,Center,Body.Rotation,Delta,Time,Time+Remaining*Limit,CanSweep:true);
    }

}
