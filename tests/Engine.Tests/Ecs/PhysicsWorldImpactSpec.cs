using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Runtime.Simulation;

namespace AIGameEngine.Entities.Tests;

public sealed class PhysicsWorldImpactSpec{
    [Theory]
    [InlineData(0,1)]
    [InlineData(16,1)]
    [InlineData(17,2)]
    [InlineData(64,4)]
    [InlineData(256,8)]
    public void AdaptiveStepChoosesTheSmallestAllowedPowerOfTwoFromMotion(int Speed,int ExpectedSteps){
        var World=new DeterministicPhysicsWorld();
        var Body=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Body,LogicalScalar.FromRatio(1,2),1,
            default,new(Speed,0,0))));

        Assert.Equal(ExpectedSteps,World.StepAdaptive(1,64,1,8));
        Assert.True(World.TryGetBodyState(Body,out var State));
        Assert.Equal(new Logical.Vector3(LogicalScalar.FromRatio(Speed,64),0,0),State.Position);
    }

    [Fact]
    public void AdaptiveStepUsesTheUpperLimitForAnImpulseScheduledForThisTick(){
        var World=new DeterministicPhysicsWorld();
        var Body=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Body,1,1,default,default)));
        World.Commands.Impulse(2,1,0,Body,new(64,0,0));

        Assert.Equal(2,World.StepAdaptive(1,64,2,8));
        Assert.Equal(8,World.StepAdaptive(2,64,2,8));
        Assert.True(World.TryGetBodyState(Body,out var State));
        Assert.Equal(new Logical.Vector3(64,0,0),State.Velocity.Linear);
        Assert.Equal(new Logical.Vector3(1,0,0),State.Position);
    }

    [Fact]
    public void AdaptiveStepIncludesFreeFallAndRotation(){
        var World=new DeterministicPhysicsWorld();
        var Falling=Sphere(new Entity(1,1),LogicalScalar.FromRatio(1,10),1,default,default)
            with{RigidBody=new RigidBody{Mass=1,GravityFactor=1,AllowSleep=false}};
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Falling));
        Assert.Equal(4,World.StepAdaptive(1,8,1,8));

        var SpinningWorld=new DeterministicPhysicsWorld();
        var Spinning=Sphere(new Entity(1,1),1,1,default,default) with{
            Collider=new Collider{Shape=ColliderShape.Box,HalfExtents=new(
                LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2))},
            Velocity=new PhysicsVelocity{Angular=new(0,64,0)},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,SpinningWorld.Upsert(Spinning));
        Assert.Equal(4,SpinningWorld.StepAdaptive(1,64,1,8));
    }

    [Fact]
    public void AdaptiveStepCountsTheFirstFallAfterRemovingASleepingBodysSupport(){
        var World=new DeterministicPhysicsWorld();
        var Support=new Entity(1,1);
        var Body=new Entity(2,1);
        var Radius=LogicalScalar.FromRatio(1,10);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Support,1,1,new(0,-1,0),default) with{RigidBody=null}));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Body,Radius,1,new(0,Radius,0),default) with{
            RigidBody=new RigidBody{Mass=1,GravityFactor=1,AllowSleep=true},
        }));
        World.Step(1,64);
        Assert.Contains(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin);
        World.Commands.Sleep(2,1,0,Body);
        Assert.Equal(1,World.StepAdaptive(2,64,1,8));
        Assert.True(World.TryGetBodyState(Body,out var Resting)&&Resting.IsSleeping);

        Assert.True(World.Remove(Support));
        Assert.Equal(4,World.StepAdaptive(3,8,1,8));
        Assert.Contains(World.Events,Event=>Event.Type==PhysicsEventType.Wake);
        Assert.True(World.TryGetBodyState(Body,out var Falling)&&!Falling.IsSleeping);
        Assert.True(Falling.Position.U<Resting.Position.U);
    }

    [Fact]
    public void AdaptiveStepPreservesContinuousCollisionAtTheSelectedInterval(){
        var World=new DeterministicPhysicsWorld();
        var Wall=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Size=LogicalScalar.FromRatio(1,200);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Wall,1,1,default,default) with{RigidBody=null}));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Ball,Size,1,new(2+Size,0,0),new(-512,0,0)) with{
            RigidBody=new RigidBody{Ccd=PhysicsCcdMode.ContinuousStatic,GravityFactor=0,AllowSleep=false},
        }));

        Assert.Equal(8,World.StepAdaptive(1,256,1,8));
        Assert.True(World.TryGetBodyState(Ball,out var State));
        Assert.True(State.Position.R>=1+Size);
        Assert.Equal(new Logical.Vector3(512,0,0),State.Velocity.Linear);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
    }

    [Theory]
    [InlineData(false,true)]
    [InlineData(true,true)]
    [InlineData(true,false)]
    public void SphereTerrainSweepFindsTheFaceAndEdgeWithoutHittingOutsideTheTriangle(bool OutsideFace,bool ExpectHit){
        Assert.True(LogicalScalar.TrySquareRoot(LogicalScalar.MaxValue,out var Root));
        var Edge=Root/2;
        var Interior=Edge/4;
        var Mesh=PhysicsShapeAsset.CreateStaticTriangleMesh("fast-sweep",[default,new(0,0,Edge),new(Edge,0,0)],[0,1,2]);
        var Center=ExpectHit?new Logical.Vector3(OutsideFace?-3:Interior,OutsideFace?132:133,Interior)
            :new Logical.Vector3(Edge-Interior,133,Edge-Interior);

        var Hit=new PhysicsNarrowPhase().TrySweepLinearTerrain(Mesh,Center,new(0,-256,0),5,out var Time,out var Point,out var Normal);

        Assert.Equal(ExpectHit,Hit);
        if(!Hit){return;}
        Assert.Equal(new Logical.Vector3(OutsideFace?0:Interior,0,Interior),Point);
        var Margin=LogicalScalar.FromRatio(1,1_000_000);
        var Half=LogicalScalar.FromRatio(1,2);
        Assert.True(Time>=Half-Margin&&Time<=Half+Margin);
        var ExpectedUp=OutsideFace?LogicalScalar.FromRatio(4,5):LogicalScalar.One;
        Assert.True(Normal.U>=ExpectedUp-Margin&&Normal.U<=ExpectedUp+Margin);
        if(OutsideFace){Assert.True(Normal.R<0);}
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SphereTerrainSweepUsesTheTriangleInTheWorld(bool ExpectHit){
        const string AssetId="fast-world-sweep";
        var World=new DeterministicPhysicsWorld();
        Assert.True(LogicalScalar.TrySquareRoot(LogicalScalar.MaxValue,out var Root));
        var Edge=Root/2;
        var Interior=Edge/4;
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[default,new(0,0,Edge),new(Edge,0,0)],[0,1,2]));
        var Origin=new Logical.Vector3(200,40,-100);
        var Floor=new PhysicsBodyDescription(new Entity(1,1),1,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},
            null,Origin,LogicalQuaternion.Identity,default);
        var Offset=ExpectHit?Interior:Edge-Interior;
        var Ball=Sphere(new Entity(2,1),1,1,Origin+new Logical.Vector3(Offset,129,Offset),new(0,-16_384,0))
            with{RigidBody=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousStatic}};
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Floor));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Ball));

        World.Step(1,64);

        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(Ball.Entity,out var Resolved));
        if(ExpectHit){
            Assert.True(Resolved.Position.U>=Origin.U+1);
            Assert.True(Resolved.Velocity.Linear.U>=0);
            Assert.Contains(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin);
        }
        else{
            Assert.Equal(Ball.Position+new Logical.Vector3(0,-256,0),Resolved.Position);
            Assert.Equal(Ball.Velocity.Linear,Resolved.Velocity.Linear);
            Assert.Empty(World.Events);
        }
    }

    [Theory]
    [InlineData(false,1)]
    [InlineData(true,1)]
    [InlineData(false,5)]
    public void CapsuleTerrainContactProjectsOntoALargeTriangle(bool OutsideEdge,int HeightQuarters){
        const string AssetId="large-triangle-capsule-support";
        Assert.True(LogicalScalar.TrySquareRoot(LogicalScalar.MaxValue,out var Root));
        var Edge=Root/2;
        var Quarter=LogicalScalar.FromRatio(1,4);
        var Interior=Edge/4;
        var Center=new Logical.Vector3(OutsideEdge?-Quarter:Interior,HeightQuarters*Quarter,Interior);
        var Support=PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[default,new(0,0,Edge),new(Edge,0,0)],[0,1,2]);
        var Terrain=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},
            default,LogicalQuaternion.Identity,Support);
        var Shape=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Capsule,Radius=2*Quarter,HalfHeight=1},
            Center,LogicalQuaternion.Identity,null);
        var Narrow=new PhysicsNarrowPhase();
        var Point=new Logical.Vector3(OutsideEdge?0:Interior,0,Interior);
        var Depth=(OutsideEdge||HeightQuarters>4?Quarter:5*Quarter)+PhysicsNarrowPhase.TriangleHalfThickness;

        Assert.True(Narrow.TryCreateContact(Shape,Terrain,out var Contact));
        Assert.Equal(Point,Contact.GetPosition(0));
        Assert.Equal(Logical.Vector3.UnitU,Contact.SurfaceNormal);
        Assert.Equal(OutsideEdge?Logical.Vector3.UnitR:-Logical.Vector3.UnitU,Contact.Normal);
        Assert.Equal(Depth,Contact.Penetration);
        List<PhysicsContactCandidate> Queried=[];
        Assert.Equal(1,Narrow.CollectMeshContacts(Shape,Terrain,Queried));
        Assert.Equal(Point,Assert.Single(Queried).Position);
    }

    [Theory]
    [InlineData(1,1,1)]
    [InlineData(-1,1,1)]
    [InlineData(-1,-1,1)]
    [InlineData(1,1,0)]
    public void SphereTerrainContactProjectsOntoALargeTriangle(int Right,int Forward,int Height){
        const string AssetId="large-triangle-support";
        Assert.True(LogicalScalar.TrySquareRoot(LogicalScalar.MaxValue,out var Root));
        var Edge=Root/2;
        var Quarter=LogicalScalar.FromRatio(1,4);
        var Interior=Edge/4;
        var Center=new Logical.Vector3(Right>0?Interior:-Quarter,Height*Quarter,Forward>0?Interior:-Quarter);
        var Support=PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[default,new(0,0,Edge),new(Edge,0,0)],[0,1,2]);
        var Terrain=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},
            default,LogicalQuaternion.Identity,Support);
        var Ball=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Sphere,Radius=1},Center,LogicalQuaternion.Identity,null);
        var Narrow=new PhysicsNarrowPhase();

        Assert.True(Narrow.TryCreateContact(Ball,Terrain,out var Contact));
        Assert.Equal(new Logical.Vector3(Right>0?Interior:0,0,Forward>0?Interior:0),Contact.GetPosition(0));
        Assert.Equal(Logical.Vector3.UnitU,Contact.SurfaceNormal);
        Assert.True(Height==0?Contact.Normal.U>0:Contact.Normal.U<0);
        List<PhysicsContactCandidate> Queried=[];
        Assert.Equal(1,Narrow.CollectMeshContacts(Ball,Terrain,Queried));
        Assert.Equal(Contact.GetPosition(0),Assert.Single(Queried).Position);
    }

    [Fact]
    public void SphereTerrainContactResolvesInTheWorldWhenTheRadiusSquaredOverflows(){
        const string AssetId="giant-sphere-support";
        var World=new DeterministicPhysicsWorld();
        var Radius=LogicalScalar.MaxValue/8;
        var Origin=Radius/2;
        var FloorId=new Entity(1,1);
        var BallId=new Entity(2,1);
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[new(-2,0,-2),new(-2,0,2),new(2,0,-2)],[0,1,2]));
        var Floor=new PhysicsBodyDescription(FloorId,1,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},
            null,new(Origin,0,0),LogicalQuaternion.Identity,default);
        var Ball=Sphere(BallId,Radius,1,new(Origin-1,Radius-1,-1),default);
        Assert.False(LogicalScalar.TryMultiply(Radius,Radius,out _));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Floor));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Ball));

        World.Step(1,64);

        Assert.Single(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(BallId,out var Resolved));
        Assert.True(Resolved.Position.U>Ball.Position.U);
    }

    [Fact]
    public void SphereTerrainContactKeepsTheDistanceWhenItsSquareRoundsToZero(){
        const string AssetId="microscopic-sphere-support";
        Assert.True(ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.One,out var Quantum));
        var Support=PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[new(-2,0,-2),new(-2,0,2),new(2,0,-2)],[0,1,2]);
        var Terrain=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},
            default,LogicalQuaternion.Identity,Support);
        var Ball=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Sphere,Radius=8*Quantum},
            new(-1,Quantum,-1),LogicalQuaternion.Identity,null);
        var Narrow=new PhysicsNarrowPhase();
        List<PhysicsContactCandidate> Queried=[];

        Assert.True(Narrow.TryCreateContact(Ball,Terrain,out var Contact));
        Assert.Equal(new Logical.Vector3(-1,0,-1),Contact.GetPosition(0));
        Assert.Equal(7*Quantum+PhysicsNarrowPhase.TriangleHalfThickness,Contact.Penetration);
        Assert.Equal(-Logical.Vector3.UnitU,Contact.Normal);
        Assert.Equal(Logical.Vector3.UnitU,Contact.SurfaceNormal);
        Assert.Equal(1,Narrow.CollectMeshContacts(Ball,Terrain,Queried));
        Assert.Equal(Contact.Penetration,Assert.Single(Queried).Penetration);
    }

    [Fact]
    public void SphereBoxContactWorksWhenTheRadiusSquaredExceedsLogicalRange(){
        var Radius=LogicalScalar.MaxValue/8;
        var Origin=Radius/2;
        var Box=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Box,HalfExtents=Logical.Vector3.One},
            new(Origin,0,0),LogicalQuaternion.Identity,null);
        var Sphere=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Sphere,Radius=Radius},
            new(Origin+Radius,0,0),LogicalQuaternion.Identity,null);
        var Narrow=new PhysicsNarrowPhase();

        Assert.False(LogicalScalar.TryMultiply(Radius,Radius,out _));
        Assert.True(Narrow.TryCreateContact(Sphere,Box,out var Contact));
        Assert.Equal(LogicalScalar.One,Contact.Penetration);
        Assert.Equal(new Logical.Vector3(Origin+1,0,0),Contact.GetPosition(0));
        Assert.Equal(-Logical.Vector3.UnitR,Contact.Normal);
        Assert.True(Narrow.TryCreateContact(Box,Sphere,out var Reversed));
        Assert.Equal(Contact.Penetration,Reversed.Penetration);
        Assert.Equal(-Contact.Normal,Reversed.Normal);
        Assert.False(Narrow.TryCreateContact(Sphere with{Position=new(Origin+Radius+2,0,0)},Box,out _));
    }

    [Fact]
    public void SphereBoxContactDistinguishesMicroscopicOverlapFromAGrazingCorner(){
        Assert.True(ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.One,out var Quantum));
        var Radius=Quantum*8;
        var Box=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Box,HalfExtents=Logical.Vector3.One},
            default,LogicalQuaternion.Identity,null);
        var Sphere=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Sphere,Radius=Radius},
            new(1+6*Quantum,0,0),LogicalQuaternion.Identity,null);
        var Narrow=new PhysicsNarrowPhase();

        Assert.True(Narrow.TryCreateContact(Sphere,Box,out var Contact));
        Assert.Equal(2*Quantum,Contact.Penetration);
        Assert.Equal(-Logical.Vector3.UnitR,Contact.Normal);
        Assert.False(Narrow.TryCreateContact(Sphere with{Position=new(1+Radius,1+Quantum,0)},Box,out _));
    }

    [Fact]
    public void SphereBoxContactPushesADynamicBoxOffAGiantStaticSphere(){
        var World=new DeterministicPhysicsWorld();
        var Radius=LogicalScalar.MaxValue/8;
        var SphereId=new Entity(1,1);
        var BoxId=new Entity(2,1);
        var Ground=Sphere(SphereId,Radius,1,default,default) with{RigidBody=null};
        var Box=PhysicsBodyDescription.CreateDynamicBox(BoxId,new(Radius,0,0),Logical.Vector3.One,1) with{
            RigidBody=new RigidBody{GravityFactor=0,AllowSleep=false},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Ground));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Box));

        World.Step(1,64);

        Assert.Single(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(BoxId,out var Resolved));
        Assert.True(Resolved.Position.R>Box.Position.R);
    }

    [Fact]
    public void SynchronizationReplacesOnlyOlderGenerationsInTheSameSlot(){
        var World=new DeterministicPhysicsWorld();
        var Old=new Entity(4,1);
        var Replacement=new Entity(4,2);
        var Description=PhysicsBodyDescription.CreateDynamicBox(Old,default,Logical.Vector3.One,1) with{
            RigidBody=new RigidBody{GravityFactor=0,AllowSleep=false}
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Synchronize(Description));
        World.Commands.SetVelocity(1,1,0,Old,new(18,0,0),default);

        var NewBody=Description with{Entity=Replacement,Position=new(2,0,0)};
        Assert.Equal(PhysicsUpdateStatus.Success,World.Synchronize(NewBody));
        Assert.Equal(PhysicsUpdateStatus.InvalidInput,World.Synchronize(Description));
        Assert.Equal(PhysicsUpdateStatus.InvalidInput,World.Synchronize(NewBody with{Entity=new Entity(5,3)}));
        Assert.False(World.TryGetBodyState(Old,out _));
        Assert.Equal(1,World.BodyCount);
        World.Commands.SetVelocity(1,1,1,Replacement,new(3,0,0),default);
        World.Step(1,64);
        Assert.True(World.TryGetBodyState(Replacement,out var Moved));
        Assert.Equal(new Logical.Vector3(3,0,0),Moved.Velocity.Linear);
        Assert.Equal(2+LogicalScalar.FromRatio(3,64),Moved.Position.R);
    }

    [Fact]
    public void StaticMeshContactQueriesTrackPoseAndLayerChanges(){
        const string AssetId="mesh-floor";
        var Floor=PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[new(-2,0,-2),new(2,0,-2),new(0,0,2)],[0,1,2]);
        var World=new DeterministicPhysicsWorld();
        World.Shapes.Add(Floor);
        var Body=new PhysicsBodyDescription(new Entity(1,1),1,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},
            null,default,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Body));
        var Half=LogicalScalar.FromRatio(1,2);
        var Query=new Collider{Shape=ColliderShape.Capsule,Radius=Half,HalfHeight=Half*Half};
        var Center=new Logical.Vector3(0,Half,0);
        List<PhysicsShapeContact> Contacts=[];

        PhysicsShapeContact[] Read(PhysicsLayerMask Mask){
            Contacts.Clear();
            Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(Query,Center,LogicalQuaternion.Identity,Mask,Contacts).Status);
            return Contacts.ToArray();
        }

        var First=Assert.Single(Read(PhysicsLayerMask.All));
        Assert.Equal(First,Assert.Single(Read(PhysicsLayerMask.All)));
        Body=Body with{Position=new Logical.Vector3(0,LogicalScalar.FromRatio(1,8),0)};
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Body));
        var Moved=Assert.Single(Read(PhysicsLayerMask.All));
        Assert.True(Moved.Penetration>First.Penetration);
        Assert.Equal(Body.Position.U,Moved.Point.U);
        Assert.Equal(Moved,Assert.Single(Read(PhysicsLayerMask.All)));
        Assert.Empty(Read(PhysicsLayerMask.FromLayer(1)));
        Assert.Equal(Moved,Assert.Single(Read(PhysicsLayerMask.All)));
    }

    [Fact]
    public void RepeatedSubstepContactEventsReencodeToTheSameCacheBytes(){
        var First=new Entity(1,1);
        var Second=new Entity(2,1);
        const ulong Tick=1;
        var Events=Enumerable.Range(1,32).Select(Impulse=>new PhysicsEvent(Tick,1,PhysicsEventType.ContactPersist,
            First,Second,LogicalScalar.FromInt64(Impulse),default)).ToArray();
        var Identity=new SimulationCacheIdentity("physics-substeps-32",LogicalScalar.TotalBits.ToString(),60,"repeated-contacts",
            PhysicsCacheSerializer.SchemaVersion);
        using var Baked=new MemoryStream();
        PhysicsCacheSerializer.Write(Baked,Identity,[new PhysicsCacheFrame(Tick,[],Events)]);
        Baked.Position=0;
        List<PhysicsCacheFrame> Frames=[];
        Assert.True(PhysicsCacheSerializer.TryRead(Baked,Identity,Frames,out var Error),Error);
        Assert.Equal(Events.Length,Assert.Single(Frames).Events.Count);
        using var Replayed=new MemoryStream();
        PhysicsCacheSerializer.Write(Replayed,Identity,Frames);

        Assert.Equal(Baked.ToArray(),Replayed.ToArray());
    }

    [Fact]
    public void SubstepsIntegrateContinuousForceAndApplyTheImpulseOnce(){
        var One=LogicalScalar.One;
        var Moving=Sphere(new Entity(1,1),One,One,default,default);
        var Resting=Sphere(new Entity(2,1),One,One,new(8,0,0),default) with{
            RigidBody=new RigidBody{Mass=One,GravityFactor=LogicalScalar.Zero,AllowSleep=true},
        };
        var World=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Moving));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Resting));
        World.Commands.Impulse(1,1,0,Moving.Entity,new(0,2,0));
        World.Commands.Force(1,1,1,Moving.Entity,new(0,256,0));

        World.Step(1,64,4);

        Assert.True(World.TryGetBodyState(Moving.Entity,out var State));
        Assert.Equal(new Logical.Vector3(0,6,0),State.Velocity.Linear);
        Assert.Equal(new Logical.Vector3(0,LogicalScalar.FromRatio(18,256),0),State.Position);
        Assert.True(World.TryGetBodyState(Resting.Entity,out var RestingState));
        Assert.Equal((ushort)1,RestingState.SleepTicks);
    }

    [Fact]
    public void TriggerCrossingDuringSubstepsKeepsBothEventsOnTheOuterTick(){
        var One=LogicalScalar.One;
        var Trigger=Sphere(new Entity(1,1),One,One,default,default) with{
            Collider=new Collider{Shape=ColliderShape.Sphere,Radius=One,IsTrigger=true},RigidBody=null,
        };
        var Radius=LogicalScalar.FromRatio(1,4);
        var Moving=Sphere(new Entity(2,1),Radius,One,new(-3,Radius,0),new(384,0,0));
        var World=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Trigger));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Moving));

        World.Step(1,64,4);

        Assert.Collection(World.Events,
            Event=>{Assert.Equal(1UL,Event.Tick);Assert.Equal(PhysicsEventType.TriggerBegin,Event.Type);},
            Event=>{Assert.Equal(1UL,Event.Tick);Assert.Equal(PhysicsEventType.TriggerEnd,Event.Type);});
        Assert.True(World.TryGetBodyState(Moving.Entity,out var State));
        Assert.Equal(new Logical.Vector3(3,Radius,0),State.Position);
    }

    [Fact]
    public void PhysicsStepUsesTheConfiguredTickRateForForcesAndDisplacement(){
        const int TickRate=120;
        var Delta=LogicalScalar.FromRatio(1,TickRate);
        var One=LogicalScalar.One;
        var Moving=Sphere(new Entity(1,1),One,One,default,new(12,0,0));
        var World=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Moving));
        World.Commands.Force(1,1,0,Moving.Entity,new(0,120,0));

        World.Step(1,TickRate);

        Assert.True(World.TryGetBodyState(Moving.Entity,out var State));
        var ExpectedVelocity=Moving.Velocity.Linear+new Logical.Vector3(0,120,0)*Delta;
        Assert.Equal(ExpectedVelocity,State.Velocity.Linear);
        Assert.Equal(ExpectedVelocity*Delta,State.Position);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentStacksOnTheSameSupportMatchSerialResolution(bool KinematicSupport){
        var Serial=new DeterministicPhysicsWorld(1);
        var Scheduled=new DeterministicPhysicsWorld(4);
        var FloorId=new Entity(1,1);
        var One=LogicalScalar.One;
        var Floor=Sphere(FloorId,One,One,new(0,-1,0),default) with{
            Collider=new Collider{Shape=ColliderShape.Box,HalfExtents=new(200,1,4)},
            RigidBody=KinematicSupport?new RigidBody{Mass=One,MotionType=PhysicsMotionType.Kinematic}:null,
            Velocity=new PhysicsVelocity{Linear=KinematicSupport?Logical.Vector3.UnitF:default},
        };
        List<PhysicsBodyDescription> Bodies=[Floor];
        const int StackCount=40;
        for(int Index=0;Index<StackCount;Index++){
            int X=Index*4;
            Bodies.Add(Sphere(new Entity(Index*2+2,1),One,One,new(X,LogicalScalar.FromRatio(9,10),0),default));
            Bodies.Add(Sphere(new Entity(Index*2+3,1),One,One,new(X,LogicalScalar.FromRatio(27,10),0),default));
        }
        foreach(var Body in Bodies){Assert.Equal(PhysicsUpdateStatus.Success,Serial.Upsert(Body));}
        for(int Index=Bodies.Count-1;Index>=0;Index--){Assert.Equal(PhysicsUpdateStatus.Success,Scheduled.Upsert(Bodies[Index]));}

        for(ulong Tick=1;Tick<=5;Tick++){
            Serial.Step(Tick);
            Scheduled.Step(Tick);
            if(Tick==1){Assert.Equal(StackCount*2,Serial.Events.Count(Event=>Event.Type==PhysicsEventType.ContactBegin));}
            Assert.Equal(Serial.Events.ToArray(),Scheduled.Events.ToArray());
            foreach(var Body in Bodies){
                Assert.True(Serial.TryGetBodyState(Body.Entity,out var Expected));
                Assert.True(Scheduled.TryGetBodyState(Body.Entity,out var Actual));
                Assert.Equal(Expected,Actual);
            }
        }
    }

    [Theory]
    [InlineData(false,false,60)]
    [InlineData(true,false,60)]
    [InlineData(false,true,60)]
    [InlineData(false,false,90)]
    public void OpposingSpheresExchangeMomentumWithoutCrossingBetweenTicks(bool ReverseIds,bool AddLaterObstacle,int TickRate){
        var World=new DeterministicPhysicsWorld();
        var LeftId=new Entity(ReverseIds?2:1,1);
        var RightId=new Entity(ReverseIds?1:2,1);
        var WallId=new Entity(3,1);
        var One=LogicalScalar.One;
        var Left=Sphere(LeftId,One,One,new(-4,0,0),new(360,0,0));
        Left=Left with{RigidBody=new RigidBody{Mass=One,GravityFactor=LogicalScalar.Zero,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic}};
        var Right=Sphere(RightId,One,One,new(4,0,0),new(-360,0,0));
        Right=Right with{Collider=Right.Collider with{Layer=new PhysicsLayer(1)}};
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Left));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Right));
        if(AddLaterObstacle){
            var Wall=Sphere(WallId,LogicalScalar.FromRatio(1,10),One,new(LogicalScalar.FromRatio(28,10),0,0),default) with{RigidBody=null};
            Wall=Wall with{Collider=Wall.Collider with{CollidesWith=PhysicsLayerMask.FromLayer(0)}};
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Wall));
        }

        World.Step(1,TickRate);

        Assert.True(World.TryGetBodyState(LeftId,out var LeftState));
        Assert.True(World.TryGetBodyState(RightId,out var RightState));
        Assert.True(LeftState.Position.R<RightState.Position.R);
        Assert.Equal(Right.Velocity.Linear,LeftState.Velocity.Linear);
        Assert.Equal(Left.Velocity.Linear,RightState.Velocity.Linear);
        var Delta=TickRate==60?LogicalScalar.FromSingle(1f/60f):LogicalScalar.FromRatio(1,TickRate);
        var HalfTickTravel=LogicalScalar.FromInt64(360)*Delta-LogicalScalar.FromInt64(3);
        var Expected=One+HalfTickTravel;
        var PositionTolerance=LogicalScalar.FromRatio(1,10000);
        AssertNear(LeftState.Position.R,-Expected,PositionTolerance);
        AssertNear(RightState.Position.R,Expected,PositionTolerance);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.DoesNotContain(World.Events,Event=>Event.First==WallId||Event.Second==WallId);
    }

    [Fact]
    public void ASecondImpactCanBeFoundOutsideTheOriginalSweptBounds(){
        var World=new DeterministicPhysicsWorld();
        var One=LogicalScalar.One;
        var Zero=LogicalScalar.Zero;
        var First=Sphere(new Entity(1,1),One,One,new(-4,0,0),new(480,0,0)) with{
            RigidBody=new RigidBody{Mass=One,GravityFactor=Zero,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic},
        };
        var Second=Sphere(new Entity(2,1),One,One,default,default);
        var Third=Sphere(new Entity(3,1),One,One,new(5,0,0),default);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(First));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Second));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Third));

        World.Step(1);

        Assert.True(World.TryGetBodyState(First.Entity,out var A));
        Assert.True(World.TryGetBodyState(Second.Entity,out var B));
        Assert.True(World.TryGetBodyState(Third.Entity,out var C));
        var Tolerance=LogicalScalar.FromRatio(1,10000);
        var Expected=First.Velocity.Linear.R*LogicalScalar.FromSingle(1f/60f);
        AssertNear(A.Position.R,LogicalScalar.FromInt64(-2),Tolerance);
        AssertNear(B.Position.R,LogicalScalar.FromInt64(3),Tolerance);
        AssertNear(C.Position.R,Expected,Tolerance);
        Assert.Equal(Logical.Vector3.Zero,A.Velocity.Linear);
        Assert.Equal(Logical.Vector3.Zero,B.Velocity.Linear);
        Assert.Equal(First.Velocity.Linear,C.Velocity.Linear);
        Assert.Equal(2,World.Events.Count(Event=>Event.Type==PhysicsEventType.ContactBegin&&Event.Impulse>Zero));
    }

    [Fact]
    public void SphereCcdUsesTheCurvedSurfaceInsteadOfTheBoundsFace(){
        var Radius=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?10_000:6_371_000);
        var Zero=LogicalScalar.Zero;
        var One=LogicalScalar.One;
        var Small=LogicalScalar.FromRatio(5,1000);
        var Planet=new Entity(1,1);
        var Projectile=new Entity(2,1);
        var World=new DeterministicPhysicsWorld();
        var Fixed=Sphere(Planet,Radius,One,default,default) with{RigidBody=null};
        var Start=new Logical.Vector3(Radius*LogicalScalar.FromRatio(4,5),Radius*LogicalScalar.FromRatio(3,5)+One,Zero);
        var Moving=Sphere(Projectile,Small,One,Start,-Logical.Vector3.UnitU*LogicalScalar.FromInt64(120)) with{
            RigidBody=new RigidBody{Mass=One,GravityFactor=Zero,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousStatic},
            Collider=new Collider{Shape=ColliderShape.Sphere,Radius=Small,Material=new PhysicsMaterial{Restitution=One,Friction=Zero}},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Fixed));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Moving));

        World.Step(1);

        Assert.True(World.TryGetBodyState(Projectile,out var State));
        Assert.True(State.Position.U<Start.U-LogicalScalar.FromRatio(9,10));
        Assert.True(State.Position.U>Start.U-One);
        Assert.True(State.Velocity.Linear.R>LogicalScalar.FromInt64(100));
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
    }

    [Theory]
    [InlineData(6_371_000,100)]
    [InlineData(6_371_000,1_000)]
    [InlineData(6_371_000,1_000_000)]
    [InlineData(6_371_000,1_000_000_000)]
    [InlineData(695_700_000,100)]
    public void LargeSphereSweepStopsOnTheScaleOfTheProjectile(long TargetRadiusMeters,long DiameterDenominator){
        var World=new DeterministicPhysicsWorld();
        var Planet=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Radius=LogicalScalar.FromInt64(TargetRadiusMeters);
        var Origin=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?100_000_000:149_597_870_700);
        var Small=LogicalScalar.FromRatio(1,DiameterDenominator*2);
        var Target=Sphere(Planet,Radius,1,new(Origin,0,0),default) with{RigidBody=null};
        var Moving=Sphere(Ball,Small,1,new(Origin+Radius+Small+1,0,0),new(-512,0,0)) with{
            RigidBody=new RigidBody{Ccd=PhysicsCcdMode.ContinuousStatic,GravityFactor=0,AllowSleep=false},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Target));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Moving));
        World.Step(1,256);
        Assert.DoesNotContain(World.Events,E=>E.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(Ball,out var After));
        Assert.Equal(new Logical.Vector3(512,0,0),After.Velocity.Linear);
        AssertNear(After.Position.R-Origin-Radius,Small,Small/16);
        List<PhysicsContactManifold> Contacts=[];
        Assert.Equal(1,World.CollectContactManifolds(Contacts));
        var Point=Assert.Single(Assert.Single(Contacts).Points);
        Assert.Equal(Origin+Radius,Point.Position.R);
        Assert.Equal(Logical.Vector3.UnitR,Point.Normal);
    }

    [Theory]
    [InlineData(6_371_000)]
    [InlineData(695_700_000)]
    public void LargeSphereCcdConservesTheLinearRecoilAtItsStorageResolution(long TargetRadiusMeters){
        var World=new DeterministicPhysicsWorld();
        var Planet=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Radius=LogicalScalar.FromInt64(TargetRadiusMeters);
        var Origin=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?100_000_000:149_597_870_700);
        var BallMass=LogicalScalar.FromRatio(41,10_000);
        var Mass=GiantMass();
        var Small=LogicalScalar.FromRatio(1,200);
        var Target=Sphere(Planet,Radius,Mass,new(Origin,0,0),default);
        var Moving=Sphere(Ball,Small,BallMass,new(Origin+Radius+Small+LogicalScalar.FromRatio(1,32),0,0),new(-12,0,0)) with{
            RigidBody=new RigidBody{Mass=BallMass,Ccd=PhysicsCcdMode.ContinuousDynamic,GravityFactor=0,AllowSleep=false},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Target));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Moving));
        World.Step(1,256);
        Assert.DoesNotContain(World.Events,E=>E.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(Ball,out var BallAfter));
        Assert.True(World.TryGetBodyState(Planet,out var TargetAfter));
        Assert.True(BallAfter.Velocity.Linear.R>11);
        var Event=Assert.Single(World.Events,E=>E.Type==PhysicsEventType.ContactBegin);
        var Error=TargetAfter.Velocity.Linear.R*Mass+TargetAfter.DeferredLinearImpulse.R+Event.Impulse;
        AssertNear(Error,0,LogicalScalar.Zero);
        Assert.Equal(default,TargetAfter.Velocity.Angular);
    }

    [Fact]
    public void SphereCcdDoesNotStopAtAnEmptyCornerOfTheBounds(){
        var World=new DeterministicPhysicsWorld();
        var Radius=LogicalScalar.FromInt64(100);
        var One=LogicalScalar.One;
        var Start=new Logical.Vector3(99,101,0);
        var Projectile=new Entity(2,1);
        var Target=Sphere(new Entity(1,1),Radius,One,default,default) with{RigidBody=null};
        var Moving=Sphere(Projectile,LogicalScalar.FromRatio(5,1000),One,Start,new(0,-120,0)) with{
            RigidBody=new RigidBody{Mass=One,GravityFactor=LogicalScalar.Zero,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousStatic},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Target));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Moving));
        World.Step(1);
        Assert.True(World.TryGetBodyState(Projectile,out var State));
        Assert.Equal(Start+Moving.Velocity.Linear*LogicalScalar.FromSingle(1f/60f),State.Position);
        Assert.Equal(Moving.Velocity,State.Velocity);
    }

    [Theory]
    [InlineData(false,false,false)]
    [InlineData(true,false,false)]
    [InlineData(true,true,false)]
    [InlineData(false,false,true)]
    [InlineData(true,true,true)]
    public void EarthSphereSweepKeepsMotionOnAGrazingMissOrATrueTangent(bool DynamicTarget,bool MovingTarget,bool Tangent){
        var World=new DeterministicPhysicsWorld();
        var Planet=new Entity(1,1);
        var Ball=new Entity(2,1);
        var EarthRadius=LogicalScalar.FromInt64(6_371_000);
        var BallRadius=LogicalScalar.FromRatio(1,200);
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits));
        var Origin=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?100_000_000:149_597_870_700);
        var Start=new Logical.Vector3(Origin-2,EarthRadius+BallRadius,Tangent?LogicalScalar.Zero:Quantum);
        var TargetSpeed=MovingTarget?256:0;
        var Target=Sphere(Planet,EarthRadius,GiantMass(),new(Origin,0,0),new(TargetSpeed,0,0));
        if(!DynamicTarget){Target=Target with{RigidBody=null};}
        var Projectile=Sphere(Ball,BallRadius,1,Start,new(1024+TargetSpeed,0,0)) with{
            RigidBody=new RigidBody{Ccd=DynamicTarget?PhysicsCcdMode.ContinuousDynamic:PhysicsCcdMode.ContinuousStatic,GravityFactor=0,AllowSleep=false},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Target));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Projectile));
        World.Step(1,256);
        Assert.True(World.TryGetBodyState(Ball,out var After));
        Assert.Equal(Start+new Logical.Vector3(MovingTarget?5:4,0,0),After.Position);
        Assert.Equal(Projectile.Velocity.Linear,After.Velocity.Linear);
        Assert.Empty(World.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EarthSphereSweepDetectsATangentAndANearbyHit(bool Tangent){
        var Earth=LogicalScalar.FromInt64(6_371_000);
        var Ball=LogicalScalar.FromRatio(1,200);
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits));
        var Height=Earth+Ball-(Tangent?LogicalScalar.Zero:Quantum);
        var Ray=new PhysicsRay(new(-2,Height,0),Logical.Vector3.UnitR,4);
        Assert.True(PhysicsNarrowPhase.TrySweepSphere(Ray,new(4,0,0),Ball,default,Earth,out var Distance,out var Normal,out var ExactTangent));
        Assert.Equal(Tangent,ExactTangent);
        if(Tangent){
            Assert.Equal(LogicalScalar.FromInt64(2),Distance);
            Assert.Equal(Logical.Vector3.UnitU,Normal);
        }else{
            Assert.True(Distance>1&&Distance<2);
            Assert.True(Normal.R<LogicalScalar.Zero);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EarthSphereSweepTestsTheExactSegmentEndpoint(bool TouchesAtTheEnd){
        var Earth=LogicalScalar.FromInt64(6_371_000);
        var Ball=LogicalScalar.FromRatio(1,200);
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits));
        var Ray=new PhysicsRay(new(-Earth-Ball-2,TouchesAtTheEnd?LogicalScalar.Zero:Quantum,0),Logical.Vector3.UnitR,2);
        Assert.Equal(TouchesAtTheEnd,PhysicsNarrowPhase.TrySweepSphere(Ray,new(2,0,0),Ball,default,Earth,out var Distance,out var Normal,out var Tangent));
        Assert.False(Tangent);
        if(TouchesAtTheEnd){
            Assert.Equal(LogicalScalar.FromInt64(2),Distance);
            Assert.Equal(-Logical.Vector3.UnitR,Normal);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    public void ObliqueSphereSweepFindsTheSameContactAtMeterAndMillimeterScales(int Divisor){
        var Scale=LogicalScalar.FromRatio(1,Divisor);
        var Delta=new Logical.Vector3(4*Scale,0,0);
        var Ray=new PhysicsRay(new(-2*Scale,Scale*LogicalScalar.FromRatio(3,5),0),Logical.Vector3.UnitR,Delta.R);
        Assert.True(PhysicsNarrowPhase.TrySweepSphere(Ray,Delta,Scale/4,default,Scale-Scale/4,
            out var Distance,out var Normal,out var Tangent));
        Assert.False(Tangent);
        AssertNear(Distance,Scale*LogicalScalar.FromRatio(6,5),LogicalScalar.FromRatio(1,10_000_000));
        AssertNear(Normal.R,LogicalScalar.FromRatio(-4,5),LogicalScalar.FromRatio(1,100_000));
        AssertNear(Normal.U,LogicalScalar.FromRatio(3,5),LogicalScalar.FromRatio(1,100_000));
    }

    [Theory]
    [InlineData(4,480)]
    [InlineData(50_000,6_000_000)]
    public void SphereCcdDetectsAContactEvenWhenBothTickEndpointsAreOutside(int StartDistance,int Speed){
        var World=new DeterministicPhysicsWorld();
        var One=LogicalScalar.One;
        var Zero=LogicalScalar.Zero;
        var Projectile=new Entity(2,1);
        var Target=Sphere(new Entity(1,1),One,One,default,default) with{RigidBody=null};
        var Moving=Sphere(Projectile,LogicalScalar.FromRatio(5,1000),One,
            new(LogicalScalar.FromInt64(-StartDistance),Zero,Zero),new(LogicalScalar.FromInt64(Speed),Zero,Zero)) with{
            RigidBody=new RigidBody{Mass=One,GravityFactor=Zero,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousStatic},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Target));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Moving));
        World.Step(1);
        Assert.True(World.TryGetBodyState(Projectile,out var State));
        Assert.True(State.Position.R<-One);
        Assert.True(State.Position.R>LogicalScalar.FromRatio(-11,10));
        Assert.True(State.Velocity.Linear.R<Zero);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
    }

    [Fact]
    public void CapsuleAccumulatesTransverseTorqueWhileItsLongAxisAlreadyResponds(){
        var BodyId=new Entity(1,1);
        var Zero=LogicalScalar.Zero;
        var Two=LogicalScalar.FromInt64(2);
        var Description=Sphere(BodyId,Two,GiantMass(),default,default) with{
            Collider=new Collider{Shape=ColliderShape.Capsule,Radius=Two,HalfHeight=LogicalScalar.FromInt64(8)},
        };
        var Strength=LogicalScalar.ParseInvariant(LogicalScalar.TotalBits switch{64=>"0.06",128=>"0.00132",_=>"0.018"});
        var Torque=new Logical.Vector3(Strength,Strength,Zero);
        var World=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Description));
        World.Commands.Torque(1,1,0,BodyId,Torque);
        World.Step(1);
        Assert.True(World.TryGetBodyState(BodyId,out var State));
        Assert.Equal(Zero,State.Velocity.Angular.R);
        Assert.True(State.Velocity.Angular.U>Zero);
        Assert.Equal(Strength*LogicalScalar.FromSingle(1f/60f),State.DeferredAngularImpulse.R);
        Assert.Equal(Zero,State.DeferredAngularImpulse.U);

        using var Cache=new MemoryStream();
        var Identity=new SimulationCacheIdentity("physics",LogicalScalar.TotalBits.ToString(),60,"capsule",PhysicsCacheSerializer.SchemaVersion);
        PhysicsCacheSerializer.Write(Cache,Identity,[new PhysicsCacheFrame(1,[State],[])]);
        Cache.Position=0;
        List<PhysicsCacheFrame> Frames=[];
        Assert.True(PhysicsCacheSerializer.TryRead(Cache,Identity,Frames,out var Error),Error);
        var Restored=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,Restored.Upsert(Description));
        Assert.True(Restored.TryApplyCacheFrame(Assert.Single(Frames),out Error),Error);

        for(ulong Tick=2;Tick<=4;Tick++){
            World.Commands.Torque(Tick,1,0,BodyId,Torque);
            Restored.Commands.Torque(Tick,1,0,BodyId,Torque);
            World.Step(Tick);
            Restored.Step(Tick);
            Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
            Assert.True(World.TryGetBodyState(BodyId,out var Expected));
            Assert.True(Restored.TryGetBodyState(BodyId,out var Actual));
            Assert.Equal(Expected,Actual);
            Assert.Equal(Tick==4,Actual.Velocity.Angular.R>Zero);
        }
    }

    [Fact]
    public void RotatedBoxKeepsTheAxisThatRoundsToZeroWhileAnotherAxisMoves(){
        var BodyId=new Entity(1,1);
        var Zero=LogicalScalar.Zero;
        Assert.True(LogicalScalar.TrySquareRoot(LogicalScalar.FromRatio(1,2),out var HalfRoot));
        var Box=Sphere(BodyId,LogicalScalar.One,GiantMass(),default,default) with{
            Collider=new Collider{Shape=ColliderShape.Box,HalfExtents=new(2,4,8)},
            Rotation=new LogicalQuaternion(Zero,Zero,HalfRoot,HalfRoot),
        };
        var Weak=LogicalScalar.ParseInvariant(LogicalScalar.TotalBits switch{64=>"0.06",128=>"0.00132",_=>"0.018"});
        var Torque=new Logical.Vector3(Weak*LogicalScalar.FromInt64(20),Weak,Zero);
        var World=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Box));
        for(ulong Tick=1;Tick<=4;Tick++){
            World.Commands.Torque(Tick,1,0,BodyId,Torque);
            World.Step(Tick);
            Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
            Assert.True(World.TryGetBodyState(BodyId,out var State));
            Assert.True(State.Velocity.Angular.R>Zero);
            if(Tick<4){
                Assert.Equal(Zero,State.Velocity.Angular.U);
                Assert.True(State.DeferredAngularImpulse.U>Zero);
                if(Tick==1){Assert.Equal(Zero,State.DeferredAngularImpulse.R);}
            }else{
                Assert.True(State.Velocity.Angular.U>Zero);
            }
        }
    }

    [Fact]
    public void RotatedBoxAccumulatesWorldTorqueAgainstItsLocalMomentOfInertia(){
        var BodyId=new Entity(1,1);
        var Zero=LogicalScalar.Zero;
        var One=LogicalScalar.One;
        Assert.True(LogicalScalar.TrySquareRoot(LogicalScalar.FromRatio(1,2),out var HalfRoot));
        var Box=Sphere(BodyId,One,GiantMass(),default,default) with{
            Collider=new Collider{Shape=ColliderShape.Box,HalfExtents=new(2,4,8)},
        };
        var RotatedBox=Box with{Rotation=new LogicalQuaternion(Zero,Zero,HalfRoot,HalfRoot)};
        var Torque=Logical.Vector3.UnitU*LogicalScalar.ParseInvariant(LogicalScalar.TotalBits switch{
            64=>"0.06",128=>"0.00132",_=>"0.018",
        });
        var Aligned=new DeterministicPhysicsWorld();
        var Rotated=new DeterministicPhysicsWorld();
        var Restored=new DeterministicPhysicsWorld();
        var Turned=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,Aligned.Upsert(Box));
        Assert.Equal(PhysicsUpdateStatus.Success,Rotated.Upsert(RotatedBox));
        Assert.Equal(PhysicsUpdateStatus.Success,Restored.Upsert(RotatedBox));
        Assert.Equal(PhysicsUpdateStatus.Success,Turned.Upsert(RotatedBox));
        Aligned.Commands.Torque(1,1,0,BodyId,Torque);
        Rotated.Commands.Torque(1,1,0,BodyId,Torque);
        Aligned.Step(1);
        Rotated.Step(1);
        Assert.True(Rotated.TryGetBodyState(BodyId,out var State));
        Assert.Equal(Logical.Vector3.Zero,State.Velocity.Angular);
        Assert.Equal(Torque*LogicalScalar.FromSingle(1f/60f),State.DeferredAngularImpulse);
        using var Cache=new MemoryStream();
        var Identity=new SimulationCacheIdentity("physics",LogicalScalar.TotalBits.ToString(),60,"box",PhysicsCacheSerializer.SchemaVersion);
        PhysicsCacheSerializer.Write(Cache,Identity,[new PhysicsCacheFrame(1,[State],[])]);
        Cache.Position=0;
        List<PhysicsCacheFrame> Frames=[];
        Assert.True(PhysicsCacheSerializer.TryRead(Cache,Identity,Frames,out var Error),Error);
        Assert.True(Restored.TryApplyCacheFrame(Assert.Single(Frames),out Error),Error);
        Assert.True(Turned.TryApplyCacheFrame(Assert.Single(Frames),out Error),Error);
        Turned.Commands.Teleport(2,1,0,BodyId,default,LogicalQuaternion.Identity);

        for(ulong Tick=2;Tick<=4;Tick++){
            foreach(var World in new[]{Aligned,Rotated,Restored,Turned}){
                World.Commands.Torque(Tick,1,1,BodyId,Torque);
                World.Step(Tick);
                Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
            }
            Assert.True(Rotated.TryGetBodyState(BodyId,out var RotatedState));
            Assert.True(Restored.TryGetBodyState(BodyId,out var RestoredState));
            Assert.Equal(RotatedState,RestoredState);
            if(Tick==3){
                Assert.True(Aligned.TryGetBodyState(BodyId,out var AlignedState));
                Assert.True(Turned.TryGetBodyState(BodyId,out var TurnedState));
                Assert.True(AlignedState.Velocity.Angular.U>Zero);
                Assert.Equal(Zero,RotatedState.Velocity.Angular.U);
                Assert.Equal(AlignedState,TurnedState);
            }
        }
        Assert.True(Rotated.TryGetBodyState(BodyId,out var Later));
        Assert.True(Later.Velocity.Angular.U>Zero);
    }

    [Fact]
    public void SubQuantumRecoilFromAContactRemainsInTheWorld(){
        var Radius=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?10_000:6_371_000);
        var ProjectileMass=LogicalScalar.FromRatio(1,LogicalScalar.TotalBits==128?10_000_000:1_000_000);
        var Speed=LogicalScalar.FromInt64(10);
        var Start=Radius+LogicalScalar.FromRatio(3,1000)+Speed*LogicalScalar.FromSingle(1f/60f);
        var Planet=new Entity(1,1);
        var Projectile=new Entity(2,1);
        var World=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Planet,Radius,GiantMass(),default,default)));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(
            Projectile,LogicalScalar.FromRatio(5,1000),ProjectileMass,Logical.Vector3.UnitR*Start,-Logical.Vector3.UnitR*Speed)));

        World.Step(1);

        Assert.True(World.TryGetBodyState(Planet,out var PlanetState));
        Assert.True(World.TryGetBodyState(Projectile,out var ProjectileState));
        Assert.Equal(Logical.Vector3.Zero,PlanetState.Velocity.Linear);
        Assert.True(PlanetState.DeferredLinearImpulse.R<LogicalScalar.Zero);
        Assert.True(ProjectileState.Velocity.Linear.R>LogicalScalar.FromInt64(9));
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
    }

    [Fact]
    public void ComputeStateHash(){
        static ulong Hash(PhysicsBodyDescription Body){
            var World=new DeterministicPhysicsWorld();
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Body));
            return World.ComputeStateHash();
        }
        var Body=Sphere(new Entity(1,1),LogicalScalar.One,LogicalScalar.One,default,default);
        {
            //同じ状態なら同じ値
            Assert.Equal(Hash(Body),Hash(Body));
        }
        {
            //位置、速度、角速度、向きのどれか1つの成分が違えば、違う値
            var Half=LogicalScalar.FromRatio(1,2);
            Logical.Vector3[]Axes=[Logical.Vector3.UnitR,Logical.Vector3.UnitU,Logical.Vector3.UnitF];
            List<ulong>Hashes=[Hash(Body)];
            foreach(var Axis in Axes){
                Hashes.Add(Hash(Body with{Position=Axis}));
                Hashes.Add(Hash(Body with{Velocity=new PhysicsVelocity{Linear=Axis}}));
                Hashes.Add(Hash(Body with{Velocity=new PhysicsVelocity{Angular=Axis}}));
                Hashes.Add(Hash(Body with{Rotation=new LogicalQuaternion(Axis*Half)}));
            }
            Assert.Equal(Hashes.Count,Hashes.Distinct().Count());
        }
        {
            //虚部が同じで実部の符号だけが違う向きも、違う値
            var Half=LogicalScalar.FromRatio(1,2);
            Assert.NotEqual(Hash(Body with{Rotation=new(Half,Half,Half,Half)}),Hash(Body with{Rotation=new(Half,Half,Half,-Half)}));
        }
    }

    [Fact]
    public void CachedSubQuantumImpulseResumesAccumulatingAndExplicitVelocityClearsIt(){
        var Mass=GiantMass();
        var BodyId=new Entity(1,1);
        var Description=Sphere(BodyId,LogicalScalar.One,Mass,default,default);
        var Impulse=LogicalScalar.FromRatio(1,LogicalScalar.TotalBits==128?1_000_000:100_000);
        var World=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Description));
        var InitialHash=World.ComputeStateHash();
        World.Commands.Impulse(1,1,0,BodyId,Logical.Vector3.UnitR*Impulse);
        World.Step(1);
        Assert.True(World.TryGetBodyState(BodyId,out var State));
        Assert.Equal(LogicalScalar.Zero,State.Velocity.Linear.R);
        Assert.Equal(Impulse,State.DeferredLinearImpulse.R);
        Assert.NotEqual(InitialHash,World.ComputeStateHash());

        using var Cache=new MemoryStream();
        var Identity=new SimulationCacheIdentity("physics",LogicalScalar.TotalBits.ToString(),60,"test",PhysicsCacheSerializer.SchemaVersion);
        PhysicsCacheSerializer.Write(Cache,Identity,[new PhysicsCacheFrame(1,[State],[])]);
        Cache.Position=0;
        List<PhysicsCacheFrame> Frames=[];
        Assert.True(PhysicsCacheSerializer.TryRead(Cache,Identity,Frames,out var Error),Error);
        using var PreviousSchema=new MemoryStream();
        SimulationCacheHeader.Write(PreviousSchema,Identity with{SchemaVersion=5});
        PreviousSchema.Position=0;
        Assert.False(PhysicsCacheSerializer.TryRead(PreviousSchema,Identity,Frames,out _));
        Assert.Single(Frames);
        var Restored=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,Restored.Upsert(Description));
        Assert.True(Restored.TryApplyCacheFrame(Assert.Single(Frames),out Error),Error);
        Assert.Equal(World.ComputeStateHash(),Restored.ComputeStateHash());

        for(ulong Tick=2;Tick<=16;Tick++){
            World.Commands.Impulse(Tick,1,0,BodyId,Logical.Vector3.UnitR*Impulse);
            Restored.Commands.Impulse(Tick,1,0,BodyId,Logical.Vector3.UnitR*Impulse);
            World.Step(Tick);
            Restored.Step(Tick);
            Assert.Equal(World.ComputeStateHash(),Restored.ComputeStateHash());
        }
        Assert.True(Restored.TryGetBodyState(BodyId,out var Later));
        Assert.True(Later.Velocity.Linear.R>LogicalScalar.Zero);
        Assert.Equal(Impulse*LogicalScalar.FromInt64(16),Later.Velocity.Linear.R*Mass+Later.DeferredLinearImpulse.R);

        Restored.Commands.SetVelocity(17,1,0,BodyId,default,default);
        Restored.Step(17);
        Assert.True(Restored.TryGetBodyState(BodyId,out var Cleared));
        Assert.Equal(Logical.Vector3.Zero,Cleared.DeferredLinearImpulse);
    }

    [Fact]
    public void CachedAngularImpulseFromTorqueEventuallyChangesAngularVelocity(){
        var Radius=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?10_000:6_371_000);
        var Torque=LogicalScalar.FromInt64(LogicalScalar.TotalBits switch{
            192=>12_000_000_000L,
            128=>1_000_000_000L,
            _=>60_000L,
        });
        var BodyId=new Entity(1,1);
        var Description=Sphere(BodyId,Radius,GiantMass(),default,default);
        var World=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Description));
        World.Commands.Torque(1,1,0,BodyId,Logical.Vector3.UnitU*Torque);
        World.Step(1);
        Assert.True(World.TryGetBodyState(BodyId,out var State));
        Assert.Equal(LogicalScalar.Zero,State.Velocity.Angular.U);
        Assert.Equal(Torque*LogicalScalar.FromSingle(1f/60f),State.DeferredAngularImpulse.U);
        Assert.Equal(Logical.Vector3.Zero,State.DeferredLinearImpulse);

        using var Cache=new MemoryStream();
        var Identity=new SimulationCacheIdentity("physics",LogicalScalar.TotalBits.ToString(),60,"test",PhysicsCacheSerializer.SchemaVersion);
        PhysicsCacheSerializer.Write(Cache,Identity,[new PhysicsCacheFrame(1,[State],[])]);
        Cache.Position=0;
        List<PhysicsCacheFrame> Frames=[];
        Assert.True(PhysicsCacheSerializer.TryRead(Cache,Identity,Frames,out var Error),Error);
        var Restored=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,Restored.Upsert(Description));
        Assert.True(Restored.TryApplyCacheFrame(Assert.Single(Frames),out Error),Error);
        Assert.Equal(World.ComputeStateHash(),Restored.ComputeStateHash());

        for(ulong Tick=2;Tick<=16;Tick++){
            World.Commands.Torque(Tick,1,0,BodyId,Logical.Vector3.UnitU*Torque);
            Restored.Commands.Torque(Tick,1,0,BodyId,Logical.Vector3.UnitU*Torque);
            World.Step(Tick);
            Restored.Step(Tick);
            Assert.True(World.TryGetBodyState(BodyId,out var Expected));
            Assert.True(Restored.TryGetBodyState(BodyId,out var Actual));
            Assert.Equal(Expected,Actual);
            Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        }
        Assert.True(Restored.TryGetBodyState(BodyId,out var Later));
        Assert.True(Later.Velocity.Angular.U>LogicalScalar.Zero);

        Restored.Commands.SetVelocity(17,1,0,BodyId,default,default);
        Restored.Step(17);
        Assert.True(Restored.TryGetBodyState(BodyId,out var Cleared));
        Assert.Equal(Logical.Vector3.Zero,Cleared.DeferredAngularImpulse);
    }

    [Fact]
    public void GiantDynamicSphereKeepsItsReactionAfterAHeadOnCollision(){
        var Radius=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?10_000:6_371_000);
        var Mass=GiantMass();
        var SmallMass=LogicalScalar.FromRatio(41,10_000);
        var Speed=LogicalScalar.FromInt64(10);
        var Start=Radius+LogicalScalar.FromRatio(3,1000)+Speed*LogicalScalar.FromSingle(1f/60f);
        var Planet=new Entity(1,1);
        var Projectile=new Entity(2,1);
        var World=new DeterministicPhysicsWorld();

        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Planet,Radius,Mass,default,default)));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(
            Projectile,LogicalScalar.FromRatio(5,1000),SmallMass,Logical.Vector3.UnitR*Start,-Logical.Vector3.UnitR*Speed)));

        World.Step(1);

        Assert.True(World.TryGetBodyState(Planet,out var PlanetState));
        Assert.True(World.TryGetBodyState(Projectile,out var ProjectileState));
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(PlanetState.Velocity.Linear.R<LogicalScalar.Zero);
        Assert.True(ProjectileState.Velocity.Linear.R>LogicalScalar.FromInt64(9));
        Assert.Equal(Logical.Vector3.Zero,PlanetState.Velocity.Angular);
        var Incoming=-SmallMass*Speed;
        var Outgoing=Mass*PlanetState.Velocity.Linear.R+SmallMass*ProjectileState.Velocity.Linear.R;
        var Error=Outgoing-Incoming;
        var Tolerance=LogicalScalar.FromRatio(1,1000);
        Assert.True(Error>=-Tolerance&&Error<=Tolerance,$"Momentum error: {Error}");

        World.Step(2);

        Assert.True(World.TryGetBodyState(Planet,out var LaterPlanetState));
        Assert.Equal(PlanetState.Velocity.Linear.R,LaterPlanetState.Velocity.Linear.R);
        Assert.True(LaterPlanetState.Position.R<PlanetState.Position.R);
    }

    [Fact]
    public void TorqueTurnsAGiantSphereWhenItsMomentOfInertiaDoesNotFit(){
        var Radius=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?10_000:6_371_000);
        var Mass=GiantMass();
        var Planet=new Entity(1,1);
        var World=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Planet,Radius,Mass,default,default)));

        World.Commands.Torque(1,1,0,Planet,Logical.Vector3.UnitU*Mass);
        World.Step(1);

        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(Planet,out var State));
        Assert.True(State.Velocity.Angular.U>LogicalScalar.Zero);
        Assert.Equal(LogicalScalar.Zero,State.Velocity.Angular.R);
        Assert.Equal(LogicalScalar.Zero,State.Velocity.Angular.F);
        var Expected=LogicalScalar.FromSingle(1f/60f)/(LogicalScalar.FromSingle(.4f)*Radius*Radius);
        var RelativeError=(State.Velocity.Angular.U-Expected)/Expected;
        Assert.True(RelativeError>=-LogicalScalar.FromRatio(1,10)&&RelativeError<=LogicalScalar.FromRatio(1,10),
            $"Angular velocity: {State.Velocity.Angular.U}; expected: {Expected}");
    }

    [Fact]
    public void OpposingGlancingContactsPreserveTheSharedSpheresAngularReaction(){
        var Radius=LogicalScalar.FromInt64(4);
        var Mass=LogicalScalar.FromInt64(100_000_000);
        var Speed=LogicalScalar.FromInt64(10);
        var Tangent=LogicalScalar.FromInt64(3);
        var Step=LogicalScalar.FromSingle(1f/60f);
        var SmallRadius=LogicalScalar.FromRatio(1,4);
        var Start=Radius+SmallRadius-LogicalScalar.FromRatio(1,100)+Speed*Step;
        var One=LogicalScalar.One;
        var Planet=Sphere(new Entity(1,1),Radius,Mass,default,default);
        var First=Sphere(new Entity(2,1),SmallRadius,One,new(Start,-Tangent*Step,0),new(-Speed,Tangent,0));
        var Second=Sphere(new Entity(3,1),SmallRadius,One,-First.Position,-First.Velocity.Linear);
        var World=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Planet));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(First));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Second));

        World.Step(1);

        Assert.Equal(2,World.Events.Count(Event=>Event.Type==PhysicsEventType.ContactBegin));
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(Planet.Entity,out var State));
        Assert.True(State.Velocity.Angular.F>LogicalScalar.Zero||State.DeferredAngularImpulse.F>LogicalScalar.Zero,
            $"Angular velocity: {State.Velocity.Angular.F}; deferred angular impulse: {State.DeferredAngularImpulse.F}");
    }

    [Fact]
    public void GlancingCollisionTransfersTangentialMomentumAndSpinsTheSmallSphere(){
        var Radius=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?10_000:6_371_000);
        var Mass=GiantMass();
        var SmallMass=LogicalScalar.FromRatio(41,10_000);
        var Speed=LogicalScalar.FromInt64(10);
        var TangentSpeed=LogicalScalar.FromInt64(3);
        var Step=LogicalScalar.FromSingle(1f/60f);
        var Start=Radius+LogicalScalar.FromRatio(3,1000)+Speed*Step;
        var Planet=new Entity(1,1);
        var Projectile=new Entity(2,1);
        var World=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Planet,Radius,Mass,default,default)));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(
            Projectile,LogicalScalar.FromRatio(5,1000),SmallMass,
            new(Start,-TangentSpeed*Step,LogicalScalar.Zero),new(-Speed,TangentSpeed,LogicalScalar.Zero))));

        World.Step(1);

        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(Planet,out var PlanetState));
        Assert.True(World.TryGetBodyState(Projectile,out var ProjectileState));
        Assert.True(PlanetState.Velocity.Linear.U>LogicalScalar.Zero);
        Assert.True(ProjectileState.Velocity.Linear.U<TangentSpeed);
        Assert.True(ProjectileState.Velocity.Angular.F>LogicalScalar.Zero);
        Assert.True(PlanetState.DeferredAngularImpulse.F>LogicalScalar.Zero);
    }

    [Fact]
    public void LightMassDoesNotEraseTorqueOnAnExtremelyLargeSphere(){
        var (RadiusText,TorqueText,ExpectedText)=LogicalScalar.TotalBits switch{
            64=>("2000000000","1000000000","0.00001041667"),
            128=>("6000000000000000000","100000000000000000","0.0000000000000001157407"),
            _=>("1000000000000000000000000000","1000000000000000000000000000","0.00000000000000000000004166667"),
        };
        var SphereId=new Entity(1,1);
        var World=new DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(SphereId,LogicalScalar.ParseInvariant(RadiusText),
            LogicalScalar.FromRatio(1,1_000_000),default,default)));
        World.Commands.Torque(1,1,0,SphereId,Logical.Vector3.UnitU*LogicalScalar.ParseInvariant(TorqueText));

        World.Step(1);

        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(SphereId,out var State));
        var Expected=LogicalScalar.ParseInvariant(ExpectedText);
        var RelativeError=(State.Velocity.Angular.U-Expected)/Expected;
        var Tolerance=LogicalScalar.FromRatio(2,100);
        Assert.True(RelativeError>=-Tolerance&&RelativeError<=Tolerance,
            $"Angular velocity: {State.Velocity.Angular.U}; expected: {Expected}");
    }

    private static LogicalScalar GiantMass()=>LogicalScalar.TotalBits switch{
        192=>LogicalScalar.ParseInvariant("5970000000000000000000000"),
        128=>LogicalScalar.FromInt64(100_000_000_000_000),
        _=>LogicalScalar.FromInt64(1_000_000),
    };

    private static void AssertNear(LogicalScalar Actual,LogicalScalar Expected,LogicalScalar Tolerance)=>
        Assert.True(Actual>=Expected-Tolerance&&Actual<=Expected+Tolerance,$"Expected {Expected} ± {Tolerance}, actual {Actual}");

    private static PhysicsBodyDescription Sphere(Entity Entity,LogicalScalar Radius,LogicalScalar Mass,
        Logical.Vector3 Position,Logical.Vector3 Velocity)=>new(
        Entity,(ulong)Entity.Id,new Collider{
            Shape=ColliderShape.Sphere,Radius=Radius,Material=new PhysicsMaterial{Restitution=LogicalScalar.One},
        },new RigidBody{
            Mass=Mass,GravityFactor=LogicalScalar.Zero,AllowSleep=false,
        },Position,LogicalQuaternion.Identity,new PhysicsVelocity{Linear=Velocity});
}
