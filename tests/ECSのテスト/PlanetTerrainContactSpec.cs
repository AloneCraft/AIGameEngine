using CSharpGameEngine.Contracts;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.World;
using CSharpGameEngine.World.Terrain;
using Xunit.Abstractions;

namespace CSharpGameEngine.Entities.Tests;

public sealed class PlanetTerrainContactSpec(ITestOutputHelper Output) {
    private sealed class Relief:ITerrainHeightField {
        public float Height(System.Numerics.Vector3 Direction)=>3f+250_000f*Direction.X;
    }

    private static void InRange(LogicalScalar Value,LogicalScalar Minimum,LogicalScalar Maximum)=>Assert.True(Value>=Minimum&&Value<=Maximum,$"{Value} expected within [{Minimum}, {Maximum}]");

    private static LogicalScalar Abs(LogicalScalar Value)=>Value<0?-Value:Value;
    private static LogicalScalar Max(LogicalScalar First,LogicalScalar Second)=>First>Second?First:Second;
    private static LogicalScalar MaxComponent(Logical.Vector3 V)=>Max(Abs(V.R),Max(Abs(V.U),Abs(V.F)));

    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void LinearTerrainSweepSeparatesCloseMissesFromEdgeAndVertexImpacts(bool Vertex,bool Hit){
        var Root=ReferenceFrameId.Root;
        var World=new DeterministicPhysicsWorld();
        var Cell=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Material=new PhysicsMaterial{Restitution=1,Friction=0};
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("feature-tile",
            [new(0,0,-1),new(0,0,1),new(4,0,0)],[0,1,2]));
        var Tile=new PhysicsBodyDescription(Cell,1,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="feature-tile",Material=Material},
            null,default,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeTerrainCell(Tile,new ReferenceFrameGraph(Root).Current,Root,Root));
        var Radius=LogicalScalar.FromRatio(1,100);
        var Margin=LogicalScalar.FromRatio(1,20_000)*(Hit?-1:1);
        var Height=Radius+PhysicsNarrowPhase.TriangleHalfThickness+Margin;
        var Start=Vertex?new Logical.Vector3(-1,0,1+Height):new Logical.Vector3(-1,Height,0);
        var Velocity=new Logical.Vector3(512,0,0);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,2,new Collider{Shape=ColliderShape.Sphere,Radius=Radius,Material=Material},
            new RigidBody{Ccd=PhysicsCcdMode.ContinuousDynamic,GravityFactor=0,AllowSleep=false},Start,
            LogicalQuaternion.Identity,new PhysicsVelocity{Linear=Velocity})));
        World.Step(1,256);
        Assert.True(World.TryGetBodyState(Ball,out var End));
        if(Hit){
            Assert.Contains(World.Events,E=>E.Type==PhysicsEventType.ContactBegin&&E.Impulse>0);
            Assert.True(Vertex?End.Velocity.Linear.F>0:End.Velocity.Linear.U>0);
        }else{
            Assert.Empty(World.Events);
            Assert.Equal(Start+new Logical.Vector3(2,0,0),End.Position);
            Assert.Equal(Velocity,End.Velocity.Linear);
        }
    }

    [Fact]
    public void TerrainReactionRetainsTheFractionLeftAfterANonzeroVelocityChange(){
        var World=new DeterministicPhysicsWorld();
        var Owner=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Owner,1,new Collider{Shape=ColliderShape.Sphere,Radius=1},
            new RigidBody{Mass=3,GravityFactor=0},default,LogicalQuaternion.Identity,PhysicsVelocity.Zero)));
        var Impulse=new Logical.Vector3(1,-1,0);
        World.ApplyTerrainReaction(Owner,1,new(Impulse,default));
        Assert.True(World.TryGetBodyState(Owner,out var First));
        Assert.NotEqual(default,First.Velocity.Linear);
        Assert.NotEqual(default,First.DeferredLinearImpulse);
        Assert.Equal(Impulse,First.Velocity.Linear*3+First.DeferredLinearImpulse);
        World.ApplyTerrainReaction(Owner,2,new(Impulse,default));
        World.ApplyTerrainReaction(Owner,3,new(Impulse,default));
        Assert.True(World.TryGetBodyState(Owner,out var Third));
        Assert.Equal(Impulse,Third.Velocity.Linear);
        Assert.Equal(default,Third.DeferredLinearImpulse);
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    public void ContinuousSphereDoesNotTunnelThroughATerrainCellAtRestInItsDomain(bool UseFrameMotion,bool SleepingOwner){
        var Root=ReferenceFrameId.Root;
        var Frames=new ReferenceFrameGraph(Root).Current;
        var World=new DeterministicPhysicsWorld();
        var Terrain=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Owner=new Entity(3,1);
        var Material=new PhysicsMaterial{Restitution=1,Friction=0};
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("still-tile",
            [new(-4,0,-4),new(-4,0,4),new(4,0,0)],[0,1,2]));
        var Tile=new PhysicsBodyDescription(Terrain,1,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="still-tile",Material=Material},
            null,default,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        if(SleepingOwner){
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Owner,3,new Collider{
                Shape=ColliderShape.Sphere,Radius=1,CollidesWith=PhysicsLayerMask.None
            },new RigidBody{Mass=1000,GravityFactor=0,AllowSleep=true},default,LogicalQuaternion.Identity,PhysicsVelocity.Zero)));
        }
        var Status=SleepingOwner?World.SynchronizeTerrainCell(Tile,Frames,Root,Root,Owner)
            :UseFrameMotion?World.SynchronizeMovingTerrainCell(Tile,Frames,Root,Root):World.SynchronizeTerrainCell(Tile,Frames,Root,Root);
        Assert.Equal(PhysicsUpdateStatus.Success,Status);
        if(SleepingOwner){
            for(ulong Tick=1;Tick<=64;Tick++){World.Step(Tick,256);}
            Assert.True(World.TryGetBodyState(Owner,out var Before)&&Before.IsSleeping);
        }
        var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,200),Material=Material};
        var Start=new Logical.Vector3(0,LogicalScalar.FromRatio(1,32),0);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,2,Sphere,
            new RigidBody{Ccd=PhysicsCcdMode.ContinuousDynamic,GravityFactor=0,AllowSleep=false},Start,
            LogicalQuaternion.Identity,new PhysicsVelocity{Linear=new(0,-16,0)})));
        World.Step(65,256);
        Assert.True(World.TryGetBodyState(Ball,out var End));
        Assert.True(End.Velocity.Linear.U>15);
        Assert.True(End.Position.U>Start.U);
        Assert.Contains(World.Events,E=>E.First==Terrain&&E.Second==Ball&&E.Impulse>0);
        if(SleepingOwner){
            Assert.True(World.TryGetBodyState(Owner,out var After)&&!After.IsSleeping);
            Assert.True(After.Velocity.Linear.U<0);
        }
    }

    [Fact]
    public void TerrainReactionCollectsSharesFromParallelIslandsInTheSameOrder(){
        Assert.Equal(Run(1),Run(4));

        static TerrainReactionImpulse Run(int Workers){
            var Root=ReferenceFrameId.Root;
            var Frames=new ReferenceFrameGraph(Root).Current;
            var World=new DeterministicPhysicsWorld(Workers);
            var Tile=new Entity(100,1);
            var Material=new PhysicsMaterial{Restitution=1,Friction=0};
            World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("shared-tile",
                [new(-50,0,-50),new(-50,0,50),new(50,0,0)],[0,1,2]));
            Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeTerrainCell(new(Tile,100,
                new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="shared-tile",Material=Material},null,default,
                LogicalQuaternion.Identity,PhysicsVelocity.Zero),Frames,Root,Root));
            var Radius=LogicalScalar.FromRatio(1,2);
            var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=Radius,Material=Material};
            for(var Index=0;Index<40;Index++){
                Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(new Entity(Index+1,1),(ulong)(Index+1),Sphere,
                    new RigidBody{GravityFactor=0,AllowSleep=false},new(Index*2-39,Radius+LogicalScalar.FromRatio(1,512),0),
                    LogicalQuaternion.Identity,new PhysicsVelocity{Linear=new(0,-1,0)})));
            }
            Assert.True(World.TryCaptureTerrainReaction(Tile,default));
            World.Step(1,256);
            var Reaction=World.EndTerrainReactionCapture(Tile);
            InRange(Reaction.Linear.U,LogicalScalar.FromRatio(-801,10),LogicalScalar.FromRatio(-799,10));
            InRange(MaxComponent(Reaction.Angular),0,LogicalScalar.FromRatio(1,1000));
            Assert.Equal(default,World.EndTerrainReactionCapture(Tile));
            return Reaction;
        }
    }

    [Theory]
    [InlineData(false,1,false)]
    [InlineData(false,4,false)]
    [InlineData(true,1,false)]
    [InlineData(true,4,false)]
    [InlineData(true,1,true)]
    public void PrescribedFrameSweepsTheTileOverOneTickAndThenWaitsForSynchronization(bool Rotating,int Substeps,bool Cancel){
        var Root=ReferenceFrameId.Root;
        var Frame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000052");
        var Graph=new ReferenceFrameGraph(Root);
        var Far=new Logical.Vector3(LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?100_000_000:149_597_870_700),0,0);
        var Radius=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?10_000:6_371_000);
        var Pose=FramePose.Identity with {Position=Far-new Logical.Vector3(0,1,0)};
        var Motion=Rotating?new FrameMotion(default,new(0,0,512/Radius)):new FrameMotion(new(0,512,0),default);
        Graph.Add(Frame,Root,Pose);
        Graph.SetPose(Frame,Pose,Motion);
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        var World=new DeterministicPhysicsWorld();
        var Cell=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Material=new PhysicsMaterial{Restitution=1,Friction=0};
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("prescribed-tile",
            [new(-4,0,-4),new(-4,0,4),new(4,0,0)],[0,1,2]));
        var Offset=Rotating?new Logical.Vector3(Radius,0,0):default;
        var Tile=new PhysicsBodyDescription(Cell,1,new Collider{
            Shape=ColliderShape.StaticTriangleMesh,Asset="prescribed-tile",Material=Material
        },null,Offset,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeMovingTerrainCell(Tile,Frames,Frame,Root));
        if(Cancel){Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeTerrainCell(Tile,Frames,Frame,Root));}
        var Center=Far+Offset+Logical.Vector3.UnitR;
        var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,100),Material=Material};
        List<PhysicsShapeContact> Contacts=[];
        Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(Sphere,Center,LogicalQuaternion.Identity,PhysicsLayerMask.All,Contacts).Status);
        Assert.Empty(Contacts);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,2,Sphere,
            new RigidBody{Ccd=PhysicsCcdMode.ContinuousDynamic,GravityFactor=0,AllowSleep=false},Center,
            LogicalQuaternion.Identity,PhysicsVelocity.Zero)));
        World.Step(1,256,Substeps);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(Cell,out var TileEnd));
        Assert.True(World.TryGetBodyState(Ball,out var BallEnd));
        Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(Sphere,Center,LogicalQuaternion.Identity,PhysicsLayerMask.All,Contacts).Status);
        Assert.DoesNotContain(Contacts,Contact=>Contact.Entity==Cell);
        if(Cancel){
            Assert.Equal(Center,BallEnd.Position);
            Assert.Equal(Pose.Position+Offset,TileEnd.Position);
        }else{
            InRange(TileEnd.Position.U,LogicalScalar.FromRatio(9,10),LogicalScalar.FromRatio(11,10));
            InRange(TileEnd.Velocity.Linear.U,511,513);
            InRange(BallEnd.Velocity.Linear.U,1010,1030);
            Assert.True(BallEnd.Position.U>0);
            if(Substeps==1){Assert.Contains(World.Events,Event=>Event.First==Cell&&Event.Second==Ball&&Event.Impulse>0);}
        }
        World.Step(2,256,Substeps);
        Assert.True(World.TryGetBodyState(Cell,out var TileNext));
        Assert.Equal(TileEnd.Position,TileNext.Position);
        Assert.Equal(TileEnd.Rotation,TileNext.Rotation);
    }

    [Theory]
    [InlineData(false,false,true)]
    [InlineData(false,true,true)]
    [InlineData(true,false,true)]
    [InlineData(true,true,true)]
    [InlineData(false,false,false)]
    [InlineData(true,false,false)]
    public void ContinuousSphereFindsTerrainThatPassesBetweenEndpointPoses(bool Rotating,bool MissesTriangle,bool Continuous){
        var Root=ReferenceFrameId.Root;
        var Frames=new ReferenceFrameGraph(Root).Current;
        var World=new DeterministicPhysicsWorld();
        var Owner=new Entity(3,1);
        var Cell=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Origin=new Logical.Vector3(0,LogicalScalar.TotalBits==64?100_000_000:149_597_870_700,0);
        var Material=new PhysicsMaterial{Restitution=1,Friction=0};
        var InitialVelocity=Rotating?Logical.Vector3.Zero:new Logical.Vector3(0,512,0);
        var OwnerPosition=Origin+(Rotating?Logical.Vector3.Zero:new Logical.Vector3(0,-1,0));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Owner,3,new Collider{
            Shape=ColliderShape.Sphere,Radius=1,CollidesWith=PhysicsLayerMask.None
        },new RigidBody{Mass=100,GravityFactor=0,AllowSleep=false},OwnerPosition,LogicalQuaternion.Identity,
            new PhysicsVelocity{Linear=InitialVelocity,Angular=Rotating?new(0,0,512):default})));
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("swept-tile",
            [new(-4,0,-4),new(-4,0,4),new(4,0,0)],[0,1,2]));
        var Mesh=new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="swept-tile",Material=Material};
        var Tile=new PhysicsBodyDescription(Cell,1,Mesh,null,OwnerPosition,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeTerrainCell(Tile,Frames,Root,Root,Owner));
        var Center=Origin+new Logical.Vector3(1,Rotating?1:0,MissesTriangle?3:0);
        var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,100),Material=Material};
        List<PhysicsShapeContact> InitialContacts=[];
        Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(Sphere,Center,LogicalQuaternion.Identity,PhysicsLayerMask.All,InitialContacts).Status);
        Assert.Empty(InitialContacts);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,2,Sphere,
            new RigidBody{Ccd=Continuous?PhysicsCcdMode.ContinuousDynamic:PhysicsCcdMode.Discrete,GravityFactor=0,AllowSleep=false},Center,
            LogicalQuaternion.Identity,PhysicsVelocity.Zero)));
        World.Step(1,256);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(Sphere,Center,LogicalQuaternion.Identity,PhysicsLayerMask.All,InitialContacts).Status);
        Assert.DoesNotContain(InitialContacts,Contact=>Contact.Entity==Cell);
        Assert.True(World.TryGetBodyState(Ball,out var BallAfter));
        Assert.True(World.TryGetBodyState(Owner,out var OwnerAfter));
        if(MissesTriangle||!Continuous){
            Assert.Equal(Center,BallAfter.Position);
            Assert.Equal(InitialVelocity,OwnerAfter.Velocity.Linear);
            return;
        }
        Assert.True(BallAfter.Velocity.Linear.U>0);
        Assert.True(BallAfter.Position.U>Center.U);
        Assert.True(OwnerAfter.Velocity.Linear.U<InitialVelocity.U);
        InRange(MaxComponent((OwnerAfter.Velocity.Linear-InitialVelocity)*100+BallAfter.Velocity.Linear),0,
            LogicalScalar.FromRatio(1,1000));
        List<PhysicsContactManifold> Contacts=[];
        Assert.Equal(1,World.CollectContactManifolds(Contacts));
        var Point=Assert.Single(Assert.Single(Contacts).Points);
        Assert.Contains(World.Events,Event=>Event.First==Cell&&Event.Second==Ball&&Event.Impulse>0);
        InRange(Abs(Point.Position.U-Center.U),0,LogicalScalar.FromRatio(2,100));
    }

    [Fact]
    public void TerrainImpactConservesReactionBelowTheVelocityResolutionOfThePlanet(){
        var Root=ReferenceFrameId.Root;
        var Frames=new ReferenceFrameGraph(Root).Current;
        var World=new DeterministicPhysicsWorld();
        var Planet=new Entity(100,1);
        var Cell=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Radius=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?10_000:6_371_000);
        var Mass=LogicalScalar.TotalBits switch{
            192=>LogicalScalar.ParseInvariant("5970000000000000000000000"),
            128=>LogicalScalar.FromInt64(100_000_000_000_000),
            _=>LogicalScalar.FromInt64(1_000_000)
        };
        var PlanetDescription=new PhysicsBodyDescription(Planet,100,new Collider{
            Shape=ColliderShape.Sphere,Radius=Radius,CollidesWith=PhysicsLayerMask.None
        },new RigidBody{Mass=Mass,GravityFactor=0,AllowSleep=false},default,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(PlanetDescription));
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("planet-tile",
            [new(-4,0,-4),new(-4,0,4),new(4,0,0)],[0,1,2]));
        var Tile=new PhysicsBodyDescription(Cell,1,new Collider{
            Shape=ColliderShape.StaticTriangleMesh,Asset="planet-tile",Material=new PhysicsMaterial{Restitution=1,Friction=0}
        },null,new(0,Radius,0),LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeTerrainCell(Tile,Frames,Root,Root,Planet));
        Assert.Equal(PhysicsUpdateStatus.InvalidInput,World.SynchronizeTerrainCell(Tile,Frames,Root,Root,new Entity(101,1)));
        var BallMass=LogicalScalar.FromRatio(1,10_000_000);
        var Before=new Logical.Vector3(0,-1,0);
        var Start=new Logical.Vector3(-1,Radius+LogicalScalar.FromRatio(1,100)+LogicalScalar.FromRatio(1,256),2);
        var Projectile=new PhysicsBodyDescription(Ball,2,new Collider{
            Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(135,10_000),Material=new PhysicsMaterial{Restitution=1,Friction=0}
        },new RigidBody{Mass=BallMass,GravityFactor=0,AllowSleep=false},Start,LogicalQuaternion.Identity,new PhysicsVelocity{Linear=Before});
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Projectile));
        World.Step(1,256);
        Assert.True(World.TryGetBodyState(Planet,out var After));
        Assert.True(World.TryGetBodyState(Ball,out var ProjectileAfter));
        Assert.Equal(default,After.Velocity.Linear);
        Assert.Equal(default,After.Velocity.Angular);
        List<PhysicsContactManifold> Contacts=[];
        Assert.Equal(1,World.CollectContactManifolds(Contacts));
        var Contact=Assert.Single(Assert.Single(Contacts).Points);
        var BallImpulse=Logical.Vector3.UnitU*Contact.AccumulatedNormalImpulse;
        Assert.True(BallImpulse.U>0);
        Assert.Equal(-BallImpulse,After.DeferredLinearImpulse);
        Assert.Equal(Logical.Vector3.Cross(Contact.Position,-BallImpulse),After.DeferredAngularImpulse);
        var Limit=LogicalScalar.FromRatio(1,1_000_000_000);
        var ProjectileMomentumChange=(ProjectileAfter.Velocity.Linear-Before)*BallMass;
        InRange(MaxComponent(ProjectileMomentumChange+After.DeferredLinearImpulse),0,Limit);
        Assert.Equal(default,ProjectileAfter.Velocity.Angular);
        InRange(MaxComponent(Logical.Vector3.Cross(new(Start.R,0,Start.F),ProjectileMomentumChange)
            +After.DeferredAngularImpulse),0,3*Limit);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Output.WriteLine($"Logical{LogicalScalar.TotalBits}, linear recoil {After.DeferredLinearImpulse}, angular recoil {After.DeferredAngularImpulse}.");

        Assert.True(World.Remove(Planet));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(PlanetDescription));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Projectile));
        World.Step(2,256);
        Assert.True(World.TryGetBodyState(Planet,out var Detached));
        Assert.Equal(default,Detached.DeferredLinearImpulse);
        Assert.Equal(default,Detached.DeferredAngularImpulse);
    }

    [Fact]
    public void CellsSharingOneReactionBodyProduceTheSameResultWithMultipleWorkers(){
        var Serial=Simulate(1);
        var Parallel=Simulate(4);
        Assert.Equal(Serial.Hash,Parallel.Hash);
        Assert.Equal(Serial.Owner,Parallel.Owner);
        Assert.Equal(Serial.Balls,Parallel.Balls);

        static (ulong Hash,PhysicsBodyState Owner,PhysicsBodyState[] Balls) Simulate(int Workers){
            var Root=ReferenceFrameId.Root;
            var Frames=new ReferenceFrameGraph(Root).Current;
            var World=new DeterministicPhysicsWorld(Workers);
            var Planet=new Entity(1000,1);
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Planet,1000,new Collider{
                Shape=ColliderShape.Sphere,Radius=500,CollidesWith=PhysicsLayerMask.None
            },new RigidBody{Mass=1000,GravityFactor=0,AllowSleep=false},new(0,-500,0),LogicalQuaternion.Identity,PhysicsVelocity.Zero)));
            World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("tile",
                [new(-3,0,-3),new(-3,0,3),new(3,0,0)],[0,1,2]));
            var PositionY=LogicalScalar.FromRatio(49,100);
            var Balls=new Entity[40];
            for(var I=0;I<Balls.Length;I++){
                var Tile=new PhysicsBodyDescription(new Entity(1+I,1),(ulong)(1+I),new Collider{
                    Shape=ColliderShape.StaticTriangleMesh,Asset="tile"
                },null,new(8*I,0,0),LogicalQuaternion.Identity,PhysicsVelocity.Zero);
                Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeTerrainCell(Tile,Frames,Root,Root,Planet));
                var Ball=Balls[I]=new Entity(100+I,1);
                Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,(ulong)(100+I),new Collider{Shape=ColliderShape.Sphere},
                    new RigidBody{GravityFactor=0,AllowSleep=false},new(8*I-1,PositionY,1),LogicalQuaternion.Identity,
                    new PhysicsVelocity{Linear=new(0,-1,0)})));
            }
            World.Step(1,256);
            Assert.Equal(40,World.Events.Count(Event=>Event.Type==PhysicsEventType.ContactBegin));
            Assert.True(World.TryGetBodyState(Planet,out var Owner));
            Assert.True(Owner.Velocity.Linear.U<0);
            return (World.ComputeStateHash(),Owner,Array.ConvertAll(Balls,Ball=>{
                Assert.True(World.TryGetBodyState(Ball,out var Body));
                return Body;
            }));
        }
    }

    [Fact]
    public void BoundTerrainFollowsTheIntegratedPlanetPoseAndUpdatesItsQueryBounds(){
        var World=new DeterministicPhysicsWorld();
        var Planet=new Entity(100,1);
        var Cell=new Entity(1,1);
        var Root=ReferenceFrameId.Root;
        var Frames=new ReferenceFrameGraph(Root).Current;
        var Origin=new Logical.Vector3(0,-10,0);
        var Offset=new Logical.Vector3(0,10,8);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Planet,100,new Collider{
            Shape=ColliderShape.Sphere,Radius=10,CollidesWith=PhysicsLayerMask.None
        },new RigidBody{Mass=100,GravityFactor=0,AllowSleep=false},Origin,LogicalQuaternion.Identity,
            new PhysicsVelocity{Linear=new(120,0,0),Angular=new(0,1,0)})));
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("orbiting",
            [new(-1,0,-1),new(-1,0,1),new(1,0,0)],[0,1,2]));
        var Terrain=new PhysicsBodyDescription(Cell,1,new Collider{
            Shape=ColliderShape.StaticTriangleMesh,Asset="orbiting",Layer=new PhysicsLayer(3)
        },null,Origin+Offset,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeTerrainCell(Terrain,Frames,Root,Root,Planet));
        World.Step(1,60,2);
        Assert.True(World.TryGetBodyState(Planet,out var PlanetState));
        Assert.True(World.TryGetBodyState(Cell,out var TerrainState));
        var Pose=new FramePose(PlanetState.Position,PlanetState.Rotation,Logical.Vector3.One);
        Assert.True(Pose.TryTransformPoint(Offset,out var Expected));
        Assert.Equal(Expected,TerrainState.Position);
        Assert.True(PlanetState.Rotation.TryRotate(Logical.Vector3.UnitF,out var ExpectedFacing));
        Assert.True(TerrainState.Rotation.TryRotate(Logical.Vector3.UnitF,out var Facing));
        InRange(MaxComponent(Facing-ExpectedFacing),0,LogicalScalar.FromRatio(1,10_000_000));
        List<PhysicsRayHit> Hits=[];
        Assert.Equal(PhysicsQueryStatus.Success,World.Raycast(new(Expected+Logical.Vector3.UnitU,-Logical.Vector3.UnitU,2),
            PhysicsLayerMask.FromLayer(3),Hits).Status);
        Assert.Equal(Cell,Assert.Single(Hits).Entity);
        Hits.Clear();
        Assert.Equal(PhysicsQueryStatus.Success,World.Raycast(new(Terrain.Position+Logical.Vector3.UnitU,-Logical.Vector3.UnitU,2),
            PhysicsLayerMask.FromLayer(3),Hits).Status);
        Assert.Empty(Hits);
    }

    [Fact]
    public void MovingTerrainUsesSurfacePointVelocityInTheContactSolver(){
        var Parent=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000031");
        var GroundFrame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000032");
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        var Far=new Logical.Vector3(LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?100_000_000:149_597_870_700),0,0);
        Graph.Add(Parent,Root,FramePose.Identity with{Position=Far});
        Graph.Add(GroundFrame,Parent,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out _,out var Error),Error.Message);
        var World=new DeterministicPhysicsWorld();
        var Local=new DeterministicPhysicsWorld();
        var Ground=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Mesh=PhysicsShapeAsset.CreateStaticTriangleMesh("moving-tile",
            [new(-4,0,-4),new(-4,0,4),new(4,0,0)],[0,1,2]);
        World.Shapes.Add(Mesh);
        Local.Shapes.Add(Mesh);
        var Material=new PhysicsMaterial{Friction=1,Restitution=LogicalScalar.FromRatio(1,2)};
        var Tile=new PhysicsBodyDescription(Ground,1,new Collider{
            Shape=ColliderShape.StaticTriangleMesh,Asset="moving-tile",Material=Material
        },null,default,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.InvalidShape,World.Upsert(Tile with{RigidBody=new RigidBody()}));
        Assert.Equal(PhysicsUpdateStatus.Success,Local.Upsert(Tile));
        var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,2),Material=Material};
        var BallVelocity=new Logical.Vector3(0,-1,0);
        var LocalCenter=new Logical.Vector3(-1,LogicalScalar.FromRatio(49,100)+LogicalScalar.FromRatio(1,256),2);
        Schedule(2,0,3,-1);
        Observe(2,5,8);
        Schedule(3,1,4,-2);
        Observe(3,8,LogicalScalar.FromRatio(25,2));
        Assert.Contains(World.Events,Event=>Event.Type==PhysicsEventType.ContactPersist);
        Schedule(4,2,4,-2,3);
        Observe(4,8,LogicalScalar.FromRatio(25,2));
        Assert.True(World.TryGetBodyState(Ball,out var Sliding));
        Assert.True(Sliding.Velocity.Linear.R>0&&Sliding.Velocity.Linear.R<=3,"Friction should carry the ball along the moving surface.");

        void Schedule(ulong Tick,LogicalScalar Height,LogicalScalar Lift,LogicalScalar Spin,int Side=0){
            Graph.SetPose(Parent,FramePose.Identity with{Position=Far+new Logical.Vector3(0,Height,0)},new(new(Side,Lift,0),default));
            Graph.SetPose(GroundFrame,FramePose.Identity,new(default,new(Spin,0,0)));
            Assert.True(Graph.TryCommit(Tick,out var Frames,out Error),Error.Message);
            Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeTerrainCell(Tile,Frames,GroundFrame,Root));
            Assert.True(World.TryGetBodyState(Ground,out var GroundState));
            Assert.Equal(PhysicsMotionType.Kinematic,GroundState.MotionType);
            Assert.Equal(new Logical.Vector3(Side,Lift,0),GroundState.Velocity.Linear);
            Assert.Equal(new Logical.Vector3(Spin,0,0),GroundState.Velocity.Angular);
            Assert.Equal(Height,GroundState.Position.U);
            var Surface=new Logical.Vector3(-1,0,2);
            Assert.True(Frames.TryTransformRigidMotion(Surface,default,GroundFrame,Root,out var SurfacePosition,out _,out var SurfaceMotion));
            Assert.True(Frames.TryTransformRigidMotion(SurfacePosition,SurfaceMotion,Root,GroundFrame,
                out var Back,out _,out var BackMotion));
            Assert.Equal(Surface,Back);
            Assert.Equal(default,BackMotion);
        }
        void Observe(ulong Tick,LogicalScalar SurfaceSpeed,LogicalScalar ExpectedBounce){
            Assert.True(Graph.Current.TryTransformRigidMotion(new(-1,0,2),default,GroundFrame,Root,
                out _,out _,out var Motion));
            Assert.Equal(SurfaceSpeed,Motion.Linear.U);
            Assert.True(Graph.Current.TryTransformPoint(LocalCenter,GroundFrame,Root,out var Start));
            if(Tick==2){
                Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,2,Sphere,
                    new RigidBody{GravityFactor=0,AllowSleep=false},Start,LogicalQuaternion.Identity,new PhysicsVelocity{Linear=BallVelocity})));
            }else{
                World.Commands.Teleport(Tick,2,0,Ball,Start,LogicalQuaternion.Identity);
                World.Commands.SetVelocity(Tick,2,1,Ball,BallVelocity,default);
            }
            World.Step(Tick,256);
            Assert.True(World.TryGetBodyState(Ball,out var State));
            InRange(Abs(State.Velocity.Linear.U-ExpectedBounce),0,LogicalScalar.FromRatio(1,10000));
            Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
            // 接触時点で同じ高さ・法線方向の接近速度になるよう、局所側の積分始点を補正する。
            var SurfaceVelocity=Logical.Vector3.UnitU*SurfaceSpeed;
            Assert.Equal(PhysicsUpdateStatus.Success,Local.Upsert(new(Ball,2,Sphere,
                new RigidBody{GravityFactor=0,AllowSleep=false},LocalCenter+SurfaceVelocity/256,LogicalQuaternion.Identity,
                new PhysicsVelocity{Linear=BallVelocity-SurfaceVelocity})));
            Local.Step(Tick,256);
            Assert.True(Local.TryGetBodyState(Ball,out var LocalState));
            Assert.True(Graph.Current.TryTransformRigidMotion(State.Position,new(State.Velocity.Linear,State.Velocity.Angular),
                Root,GroundFrame,out _,out _,out var Relative));
            InRange(Abs(Relative.Linear.U-LocalState.Velocity.Linear.U),0,LogicalScalar.FromRatio(1,10000));
        }
    }

    [Fact]
    public void LargeTriangleContactsPreservePinballDepthInsideAndOnSharedEdges(){
        var World=new DeterministicPhysicsWorld();
        var Origin=new Logical.Vector3(-73,-4,-79);
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("tile",
            [default,new(49,0,0),new(49,0,49),new(0,0,49)],[0,2,1,0,3,2]));
        var Ground=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ground,1,new Collider { Shape=ColliderShape.StaticTriangleMesh,Asset="tile" },
            null,Origin,LogicalQuaternion.Identity,PhysicsVelocity.Zero)));
        var Sphere=new Collider { Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(135,10000) };
        foreach(var (Offset,Count) in new (Logical.Vector3,int)[]{(new(32,0,16),1),(new(16,0,16),2),(new(16,0,32),1)}){
            var Surface=Origin+Offset;
            List<PhysicsShapeContact> Contacts=[];
            var Center=Surface+Logical.Vector3.UnitU*LogicalScalar.FromRatio(1,100);
            Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(Sphere,Center,LogicalQuaternion.Identity,PhysicsLayerMask.All,Contacts).Status);
            Assert.Equal(Count,Contacts.Count);
            foreach(var Hit in Contacts){
                InRange(MaxComponent(Hit.Point-Surface),0,LogicalScalar.FromRatio(1,100000));
                InRange(MaxComponent(Hit.Normal+Logical.Vector3.UnitU),0,LogicalScalar.FromRatio(1,10000));
                InRange(Hit.Penetration,LogicalScalar.FromRatio(399,100000),LogicalScalar.FromRatio(401,100000));
            }
            Contacts.Clear();
            Center=Surface+Logical.Vector3.UnitU*LogicalScalar.FromRatio(15,1000);
            Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(Sphere,Center,LogicalQuaternion.Identity,PhysicsLayerMask.All,Contacts).Status);
            Assert.Empty(Contacts);
        }
    }

    [Fact]
    public void DetailedEarthSurfaceSupportsRaySphereAndImpulseAcrossRigidFrames(){
        const int Depth=14;
        const int Grid=16;
        var Settings=new TerrainSettings(TerrainShape.Sphere,default,6_371_000,Grid,Depth);
        var Cell=TerrainCellMesh.Build(Settings,new(new(2,Depth,8192,8192),0),new Relief());
        var Local=new DeterministicPhysicsWorld();
        var OrbitWorld=new DeterministicPhysicsWorld();
        var Ground=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Body=PhysicsBodyDescription.CreateStaticTerrainCell(Ground,"earth/north",Cell,Local.Shapes);
        Assert.Equal(Cell.Anchor,Body.Position);
        Assert.True(Local.Shapes.TryGet(Body.Collider.Asset!,out var Shape));
        OrbitWorld.Shapes.Add(Shape);
        Assert.Equal(Cell.WorldPositions.Select(P=>P-Cell.Anchor),Shape.Vertices);
        Assert.Equal(Cell.Indices.Select(I=>checked((int)I)),Shape.Indices);
        // 対角方向の両端の中点と中央の頂点には、地球の曲率による高さの差がある。
        var Middle=Grid/2*(Grid+1)+Grid/2;
        var Sag=Shape.Vertices[Middle].U-(Shape.Vertices[0].U+Shape.Vertices[^1].U)/2;
        InRange(Sag,LogicalScalar.FromRatio(1,100),LogicalScalar.FromRatio(5,100));
        var Triangle=6*(Grid*6+9);
        var A=Shape.Vertices[Shape.Indices[Triangle]];
        var B=Shape.Vertices[Shape.Indices[Triangle+1]];
        var C=Shape.Vertices[Shape.Indices[Triangle+2]];
        var Center=(A+B+C)/3;
        var Up=Logical.Vector3.Cross(B-A,C-A).Normalize();
        InRange(Up.R,LogicalScalar.FromRatio(-5,100),LogicalScalar.FromRatio(-3,100));
        var Sphere=new Collider { Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(135,10000) };
        var Point=Center+Up*LogicalScalar.FromRatio(1,100);
        var Orbit=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000021");
        var Earth=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000022");
        var Tile=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000023");
        var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
        Graph.Add(Orbit,ReferenceFrameId.Root,FramePose.Identity);
        Graph.Add(Earth,Orbit,FramePose.Identity);
        Graph.Add(Tile,Earth,FramePose.Identity with { Position=Body.Position });
        Assert.True(Graph.TryCommit(1,out _,out var Error),Error.Message);
        // 1 tick = 1 時間。Q32.32 のみ親原点を圧縮し、地球半径と地形寸法は全形式共通にする。
        var Axis=LogicalScalar.FromInt64(LogicalScalar.TotalBits==64?100_000_000:149_597_870_700);
        var Provider=new KeplerFramePoseProvider(Orbit,new(Axis,LogicalScalar.ParseInvariant("0.0167"),
            0,0,0,0,LogicalScalar.ParseInvariant("0.000716784"),2));
        var Limit=LogicalScalar.FromRatio(1,10000);
        LogicalScalar MaxPointDelta=0,MaxDepthDelta=0,MaxNormalDelta=0,MaxVelocityDelta=0;
        PhysicsRay? PreviousRay=null;
        foreach(ulong Tick in new ulong[]{2,8,21}){
            Assert.True(Provider.TryEnqueue(Graph,ReferenceFrameTime.Fixed(Tick),out _,out var OrbitError),OrbitError.Message);
            var SpinAngle=LogicalMath.Pi*LogicalScalar.FromRatio((long)Tick-2,12);
            Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,SpinAngle,out var Spin));
            Graph.SetPose(Earth,FramePose.Identity with { Rotation=Spin });
            Assert.True(Graph.TryCommit(Tick,out var Frames,out Error),Error.Message);
            Assert.True(Frames.TryTransformRigidPoint(default,Tile,ReferenceFrameId.Root,out var FarAnchor,out var Rotation));
            var FarPose=new FramePose(FarAnchor,Rotation,Logical.Vector3.One);
            Assert.Equal(PhysicsUpdateStatus.Success,Local.Upsert(Body with { Position=default }));
            Assert.Equal(PhysicsUpdateStatus.Success,OrbitWorld.Upsert(Body with { Position=FarAnchor,Rotation=Rotation }));
            if(PreviousRay is { } OldRay){
                List<PhysicsRayHit> OldHits=[];
                Assert.Equal(PhysicsQueryStatus.Success,OrbitWorld.Raycast(OldRay,PhysicsLayerMask.All,OldHits).Status);
                Assert.Empty(OldHits);
            }
            Assert.True(FarPose.TryTransformPoint(Center+Up,out var FarRayStart));
            Assert.True(FarPose.TryTransformVector(-Up,out var FarRayDirection));
            PreviousRay=new(FarRayStart,FarRayDirection,2);

            (PhysicsShapeContact Contact,PhysicsRayHit Ray,Logical.Vector3 Velocity) Observe(DeterministicPhysicsWorld World,FramePose Pose){
                Assert.True(Pose.TryTransformPoint(Center+Up,out var Start));
                Assert.True(Pose.TryTransformVector(-Up,out var Down));
                List<PhysicsRayHit> Rays=[];
                Assert.Equal(PhysicsQueryStatus.Success,World.Raycast(new(Start,Down,2),PhysicsLayerMask.All,Rays).Status);
                var Ray=Assert.Single(Rays);
                Assert.Equal(Ground,Ray.Entity);
                InRange(Ray.Distance,LogicalScalar.One-Limit,LogicalScalar.One+Limit);
                Assert.True(Pose.TryTransformPoint(Point,out var BallCenter));
                List<PhysicsShapeContact> Contacts=[];
                Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(Sphere,BallCenter,LogicalQuaternion.Identity,PhysicsLayerMask.All,Contacts).Status);
                var Contact=Assert.Single(Contacts);
                Assert.Equal(Ground,Contact.Entity);
                InRange(Contact.Penetration,LogicalScalar.FromRatio(39,10000),LogicalScalar.FromRatio(41,10000));
                Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,2,Sphere,
                    new RigidBody { Mass=1,GravityFactor=0,AllowSleep=false },BallCenter,LogicalQuaternion.Identity,new PhysicsVelocity { Linear=Down })));
                World.Step(Tick,256);
                Assert.DoesNotContain(World.Events,E=>E.Type==PhysicsEventType.Fault);
                List<PhysicsContactManifold> Manifolds=[];
                Assert.Equal(1,World.CollectContactManifolds(Manifolds));
                Assert.Contains(Assert.Single(Manifolds).Points,P=>P.AccumulatedNormalImpulse>LogicalScalar.Zero);
                Assert.True(World.TryGetBodyState(Ball,out var After));
                Assert.True(World.Remove(Ball));
                return (Contact,Ray,After.Velocity.Linear);
            }
            var Near=Observe(Local,FramePose.Identity);
            var Far=Observe(OrbitWorld,FarPose);
            Assert.True(FarPose.TryInverseTransformPoint(Far.Contact.Point,out var ContactPoint));
            Assert.True(FarPose.TryInverseTransformPoint(Far.Ray.Point,out var RayPoint));
            Assert.True(FarPose.TryInverseTransformVector(Far.Contact.SurfaceNormal,out var FaceNormal));
            Assert.True(FarPose.TryInverseTransformVector(Far.Contact.Normal,out var Normal));
            Assert.True(FarPose.TryInverseTransformVector(Far.Velocity,out var Velocity));
            InRange(MaxComponent(Near.Contact.Point-Center),0,Limit);
            MaxVelocityDelta=Max(MaxVelocityDelta,MaxComponent(Velocity-Near.Velocity));
            MaxPointDelta=Max(MaxPointDelta,Max(MaxComponent(ContactPoint-Near.Contact.Point),MaxComponent(RayPoint-Near.Ray.Point)));
            MaxDepthDelta=Max(MaxDepthDelta,Abs(Far.Contact.Penetration-Near.Contact.Penetration));
            MaxNormalDelta=Max(MaxNormalDelta,Max(MaxComponent(FaceNormal-Near.Contact.SurfaceNormal),MaxComponent(Normal-Near.Contact.Normal)));
        }
        Output.WriteLine($"Logical{LogicalScalar.TotalBits}, curvature sag {Sag} m, max differences: position {MaxPointDelta} m, penetration {MaxDepthDelta} m, unit normal {MaxNormalDelta}, solved velocity {MaxVelocityDelta} m/s.");
        InRange(MaxPointDelta,LogicalScalar.Zero,Limit);
        InRange(MaxDepthDelta,LogicalScalar.Zero,Limit);
        InRange(MaxNormalDelta,LogicalScalar.Zero,Limit);
        InRange(MaxVelocityDelta,LogicalScalar.Zero,Limit);
    }
}
