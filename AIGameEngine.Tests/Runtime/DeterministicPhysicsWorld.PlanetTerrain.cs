using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Numerics.World;
using AIGameEngine.Numerics.World.Terrain;
using Xunit.Abstractions;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed partial class DeterministicPhysicsWorld(ITestOutputHelper Output){
    private sealed class Relief:ITerrainHeightField{
        public float Height(System.Numerics.Vector3 Direction)=>3f+250_000f*Direction.X;
    }
    private static void InRange(LogicalScalar Value,LogicalScalar Minimum,LogicalScalar Maximum)=>Assert.True(Value>=Minimum&&Value<=Maximum,$"{Value} expected within [{Minimum}, {Maximum}]");
    private static LogicalScalar Abs(LogicalScalar Value){
        if(Value<0){
            return-Value;
        }else{
            return Value;
        }
    }
    private static LogicalScalar Max(LogicalScalar First,LogicalScalar Second){
        if(First>Second){
            return First;
        }else{
            return Second;
        }
    }
    private static LogicalScalar MaxComponent(Logical.Vector3 V)=>Max(Abs(V.R),Max(Abs(V.U),Abs(V.F)));
    [Theory,Trait("Category","Unit")][InlineData(false,false)][InlineData(false,true)][InlineData(true,false)][InlineData(true,true)]public void LinearTerrainSweepSeparatesCloseMissesFromEdgeAndVertexImpacts(bool Vertex,bool Hit){
        var Root=ReferenceFrameId.Root;
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Cell=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Material=new PhysicsMaterial{Restitution=1,Friction=0};
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("feature-tile",
            [new(0,0,-1),new(0,0,1),new(4,0,0)],[0,1,2]));
        var Tile=new PhysicsBodyDescription(Cell,1,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="feature-tile",Material=Material},
            null,default,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeTerrainCell(Tile,new ReferenceFrameGraph(Root).Current,Root,Root));
        var Radius=LogicalScalar.FromRatio(1,100);
        LogicalScalar 前の値=LogicalScalar.FromRatio(1,20_000);
        LogicalScalar 選んだ値;
        if(Hit){
            選んだ値=-1;
        }else{
            選んだ値=1;
        }
        var Margin=前の値*選んだ値;
        var Height=Radius+Runtime.Physics.PhysicsNarrowPhase.TriangleHalfThickness+Margin;
        Logical.Vector3 Start;
        if(Vertex){
            Start=new Logical.Vector3(-1,0,1+Height);
        }else{
            Start=new Logical.Vector3(-1,Height,0);
        }
        var Velocity=new Logical.Vector3(512,0,0);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,2,new Collider{Shape=ColliderShape.Sphere,Radius=Radius,Material=Material},
            new RigidBody{Ccd=PhysicsCcdMode.ContinuousDynamic,GravityFactor=0,AllowSleep=false},Start,
            LogicalQuaternion.Identity,new PhysicsVelocity{Linear=Velocity})));
        World.Step(1,256);
        Assert.True(World.TryGetBodyState(Ball,out var End));
        if(Hit){
            Assert.Contains(World.Events,E=>E.Type==PhysicsEventType.ContactBegin&&E.Impulse>0);
            bool 選んだ真偽値か;
            if(Vertex){
                選んだ真偽値か=End.Velocity.Linear.F>0;
            }else{
                選んだ真偽値か=End.Velocity.Linear.U>0;
            }
            Assert.True(選んだ真偽値か);
        }else{
            Assert.Empty(World.Events);
            Assert.Equal(Start+new Logical.Vector3(2,0,0),End.Position);
            Assert.Equal(Velocity,End.Velocity.Linear);
        }
    }
    [Fact,Trait("Category","Unit")]public void TerrainReactionRetainsTheFractionLeftAfterANonzeroVelocityChange(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
    [Theory,Trait("Category","Unit")][InlineData(false,false)][InlineData(true,false)][InlineData(false,true)]public void ContinuousSphereDoesNotTunnelThroughATerrainCellAtRestInItsDomain(bool UseFrameMotion,bool SleepingOwner){
        var Root=ReferenceFrameId.Root;
        var Frames=new ReferenceFrameGraph(Root).Current;
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
        PhysicsUpdateStatus Status;
        if(SleepingOwner){
            Status=World.SynchronizeTerrainCell(Tile,Frames,Root,Root,Owner);
        }else if(UseFrameMotion){
            Status=World.SynchronizeMovingTerrainCell(Tile,Frames,Root,Root);
        }else{
            Status=World.SynchronizeTerrainCell(Tile,Frames,Root,Root);
        }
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
    [Fact,Trait("Category","Unit")]public void TerrainReactionCollectsSharesFromParallelIslandsInTheSameOrder(){
        Assert.Equal(Run(1),Run(4));
        static TerrainReactionImpulse Run(int Workers){
            var Root=ReferenceFrameId.Root;
            var Frames=new ReferenceFrameGraph(Root).Current;
            var World=new Runtime.Physics.DeterministicPhysicsWorld(Workers);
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
    [Theory,Trait("Category","Unit")][InlineData(false,1,false)][InlineData(false,4,false)][InlineData(true,1,false)][InlineData(true,4,false)][InlineData(true,1,true)]public void PrescribedFrameSweepsTheTileOverOneTickAndThenWaitsForSynchronization(bool Rotating,int Substeps,bool Cancel){
        var Root=ReferenceFrameId.Root;
        var Frame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000052");
        var Graph=new ReferenceFrameGraph(Root);
        long 選んだ値2;
        var 定数の条件8=LogicalScalar.TotalBits==64;
        if(定数の条件8){
            選んだ値2=100_000_000;
        }else{
            選んだ値2=149_597_870_700;
        }
        var Far=new Logical.Vector3(LogicalScalar.FromInt64(選んだ値2),0,0);
        long 選んだ値3;
        var 定数の条件7=LogicalScalar.TotalBits==64;
        if(定数の条件7){
            選んだ値3=10_000;
        }else{
            選んだ値3=6_371_000;
        }
        var Radius=LogicalScalar.FromInt64(選んだ値3);
        var Pose=FramePose.Identity with{Position=Far-new Logical.Vector3(0,1,0)};
        Numerics.World.FrameMotion Motion;
        if(Rotating){
            Motion=new Numerics.World.FrameMotion(default,new(0,0,512/Radius));
        }else{
            Motion=new Numerics.World.FrameMotion(new(0,512,0),default);
        }
        Graph.Add(Frame,Root,Pose);
        Graph.SetPose(Frame,Pose,Motion);
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Cell=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Material=new PhysicsMaterial{Restitution=1,Friction=0};
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("prescribed-tile",
            [new(-4,0,-4),new(-4,0,4),new(4,0,0)],[0,1,2]));
        Logical.Vector3 Offset;
        if(Rotating){
            Offset=new Logical.Vector3(Radius,0,0);
        }else{
            Offset=default;
        }
        var Tile=new PhysicsBodyDescription(Cell,1,new Collider{
            Shape=ColliderShape.StaticTriangleMesh,Asset="prescribed-tile",Material=Material
        },null,Offset,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeMovingTerrainCell(Tile,Frames,Frame,Root));
        if(Cancel){Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeTerrainCell(Tile,Frames,Frame,Root));}
        var Center=Far+Offset+Logical.Vector3.UnitR;
        var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,100),Material=Material};
        List<PhysicsShapeContact>Contacts=[];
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
    [Theory,Trait("Category","Unit")][InlineData(false,false,true)][InlineData(false,true,true)][InlineData(true,false,true)][InlineData(true,true,true)][InlineData(false,false,false)][InlineData(true,false,false)]public void ContinuousSphereFindsTerrainThatPassesBetweenEndpointPoses(bool Rotating,bool MissesTriangle,bool Continuous){
        var Root=ReferenceFrameId.Root;
        var Frames=new ReferenceFrameGraph(Root).Current;
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Owner=new Entity(3,1);
        var Cell=new Entity(1,1);
        var Ball=new Entity(2,1);
        LogicalScalar 選んだ値4;
        var 定数の条件6=LogicalScalar.TotalBits==64;
        if(定数の条件6){
            選んだ値4=100_000_000;
        }else{
            選んだ値4=149_597_870_700;
        }
        var Origin=new Logical.Vector3(0,選んだ値4,0);
        var Material=new PhysicsMaterial{Restitution=1,Friction=0};
        Logical.Vector3 InitialVelocity;
        if(Rotating){
            InitialVelocity=Logical.Vector3.Zero;
        }else{
            InitialVelocity=new Logical.Vector3(0,512,0);
        }
        Logical.Vector3 選んだ値5;
        if(Rotating){
            選んだ値5=Logical.Vector3.Zero;
        }else{
            選んだ値5=new Logical.Vector3(0,-1,0);
        }
        var OwnerPosition=Origin+選んだ値5;
        Logical.Vector3 選んだ値;
        if(Rotating){
            選んだ値=new(0,0,512);
        }else{
            選んだ値=default;
        }
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Owner,3,new Collider{
            Shape=ColliderShape.Sphere,Radius=1,CollidesWith=PhysicsLayerMask.None
        },new RigidBody{Mass=100,GravityFactor=0,AllowSleep=false},OwnerPosition,LogicalQuaternion.Identity,
            new PhysicsVelocity{Linear=InitialVelocity,Angular=選んだ値})));
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("swept-tile",
            [new(-4,0,-4),new(-4,0,4),new(4,0,0)],[0,1,2]));
        var Mesh=new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="swept-tile",Material=Material};
        var Tile=new PhysicsBodyDescription(Cell,1,Mesh,null,OwnerPosition,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeTerrainCell(Tile,Frames,Root,Root,Owner));
        LogicalScalar 選んだ値6;
        if(Rotating){
            選んだ値6=1;
        }else{
            選んだ値6=0;
        }
        LogicalScalar 選んだ値2;
        if(MissesTriangle){
            選んだ値2=3;
        }else{
            選んだ値2=0;
        }
        var Center=Origin+new Logical.Vector3(1,選んだ値6,選んだ値2);
        var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,100),Material=Material};
        List<PhysicsShapeContact>InitialContacts=[];
        Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(Sphere,Center,LogicalQuaternion.Identity,PhysicsLayerMask.All,InitialContacts).Status);
        Assert.Empty(InitialContacts);
        PhysicsCcdMode 選んだ値7;
        if(Continuous){
            選んだ値7=PhysicsCcdMode.ContinuousDynamic;
        }else{
            選んだ値7=PhysicsCcdMode.Discrete;
        }
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,2,Sphere,
            new RigidBody{Ccd=選んだ値7,GravityFactor=0,AllowSleep=false},Center,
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
        List<PhysicsContactManifold>Contacts=[];
        Assert.Equal(1,World.CollectContactManifolds(Contacts));
        var Point=Assert.Single(Assert.Single(Contacts).Points);
        Assert.Contains(World.Events,Event=>Event.First==Cell&&Event.Second==Ball&&Event.Impulse>0);
        InRange(Abs(Point.Position.U-Center.U),0,LogicalScalar.FromRatio(2,100));
    }
    [Fact,Trait("Category","Unit")]public void TerrainImpactConservesReactionBelowTheVelocityResolutionOfThePlanet(){
        var Root=ReferenceFrameId.Root;
        var Frames=new ReferenceFrameGraph(Root).Current;
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Planet=new Entity(100,1);
        var Cell=new Entity(1,1);
        var Ball=new Entity(2,1);
        long 選んだ値8;
        var 定数の条件5=LogicalScalar.TotalBits==64;
        if(定数の条件5){
            選んだ値8=10_000;
        }else{
            選んだ値8=6_371_000;
        }
        var Radius=LogicalScalar.FromInt64(選んだ値8);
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
        List<PhysicsContactManifold>Contacts=[];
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
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void DiscreteContactsAcrossFramesPreserveRoutedTerrainReactions(bool RotateBallFrame){
        Assert.Equal(Simulate(1),Simulate(2));
        (PhysicsBodyState Planet,PhysicsBodyState First,PhysicsBodyState Second,TerrainReactionReport Reaction)Simulate(int Workers){
            var Root=ReferenceFrameId.Root;
            var Ground=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000032");
            var Graph=new ReferenceFrameGraph(Root);
            Graph.Add(Ground,Root,FramePose.Identity with{Position=new(2,0,0)});
            var BallFrame=Root;
            if(RotateBallFrame){
                BallFrame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000033");
                Graph.Add(BallFrame,Root,FramePose.Identity with{Position=new(3,0,0),Rotation=new(0,1,0,0)});
            }
            Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
            using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
            Registry.ConfigureFrameSubsteps(Ground,1);
            if(RotateBallFrame){Registry.ConfigureFrameSubsteps(BallFrame,1);}
            Registry.ConfigureCrossFrameContacts(()=>Frames,Workers);
            Registry.BeginSynchronization();
            var Planet=new Entity(100,1);
            var First=new Entity(2,1);
            var Second=new Entity(3,1);
            var RootDomain=Registry.Get(Root);
            var PlanetMass=LogicalScalar.TotalBits switch{
                192=>LogicalScalar.ParseInvariant("5970000000000000000000000"),
                128=>LogicalScalar.FromInt64(1L<<60),
                _=>LogicalScalar.FromInt64(1_000_000)
            };
            RootDomain.ApplyBody(new(Planet,100,new Collider{
                Shape=ColliderShape.Sphere,Radius=1000,CollidesWith=PhysicsLayerMask.None
            },new RigidBody{Mass=PlanetMass,GravityFactor=0,AllowSleep=false},
                new(0,-1000,0),LogicalQuaternion.Identity,default));
            const string TileId="cross-frame-reaction-tile";
            Registry.Get(Ground).MutableWorld.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(TileId,
                [new(-8,0,-4),new(-8,0,4),new(8,0,4),new(8,0,-4)],[0,1,2,0,2,3]));
            Assert.Equal(PhysicsUpdateStatus.Success,Registry.SynchronizeMovingTerrainCell(Ground,
                new(new Entity(1,1),1,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=TileId},
                    null,default,LogicalQuaternion.Identity,default),Frames,Ground,Root,Planet));
            var BallMass=LogicalScalar.FromRatio(1,65_536);
            var Ball=new Collider{Shape=ColliderShape.Sphere};
            var Body=new RigidBody{Mass=BallMass,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.Discrete};
            var Height=LogicalScalar.FromRatio(1,2);
            var BallDomain=Registry.Get(BallFrame);
            Assert.True(Frames.TryTransformRigidPoint(new(-1,Height,0),Root,BallFrame,out var FirstPosition,out _));
            Assert.True(Frames.TryTransformRigidPoint(new(2,Height,0),Root,BallFrame,out var SecondPosition,out _));
            BallDomain.ApplyBody(new(First,2,Ball,Body,FirstPosition,
                LogicalQuaternion.Identity,new(){Linear=new(0,-1,0)}));
            BallDomain.ApplyBody(new(Second,3,Ball,Body,SecondPosition,
                LogicalQuaternion.Identity,new(){Linear=new(0,-2,0)}));
            Registry.Step(1,64,true);
            Assert.True(Registry.World(Root).TryGetBodyState(Planet,out var Owner));
            Assert.True(Registry.World(BallFrame).TryGetBodyState(First,out var A));
            Assert.True(Registry.World(BallFrame).TryGetBodyState(Second,out var B));
            Assert.Equal(default,A.Velocity.Linear);
            Assert.Equal(default,B.Velocity.Linear);
            Assert.Equal(2,Registry.LastCrossFrameIslandCount);
            var Reaction=Assert.Single(Registry.LastTerrainReactions.ToArray());
            Assert.Equal(Planet,Reaction.Receiver);
            Assert.Equal(new Logical.Vector3(0,-3*BallMass,0),Reaction.LinearImpulse);
            Assert.Equal(new Logical.Vector3(0,0,-3*BallMass),Reaction.AngularImpulse);
            Assert.NotEqual(default,Owner.DeferredLinearImpulse);
            Assert.Equal(Reaction.LinearImpulse,Owner.Velocity.Linear*PlanetMass+Owner.DeferredLinearImpulse);
            Assert.Equal(Reaction.AngularImpulse,Owner.DeferredAngularImpulse);
            return(Owner,A,B,Reaction);
        }
    }
    [Fact,Trait("Category","Unit")]public void CellsSharingOneReactionBodyProduceTheSameResultWithMultipleWorkers(){
        var Serial=Simulate(1);
        var Parallel=Simulate(4);
        Assert.Equal(Serial.Hash,Parallel.Hash);
        Assert.Equal(Serial.Owner,Parallel.Owner);
        Assert.Equal(Serial.Balls,Parallel.Balls);
        static(ulong Hash,PhysicsBodyState Owner,PhysicsBodyState[]Balls)Simulate(int Workers){
            var Root=ReferenceFrameId.Root;
            var Frames=new ReferenceFrameGraph(Root).Current;
            var World=new Runtime.Physics.DeterministicPhysicsWorld(Workers);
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
            return(World.ComputeStateHash(),Owner,Array.ConvertAll(Balls,Ball=>{
                Assert.True(World.TryGetBodyState(Ball,out var Body));
                return Body;
            }));
        }
    }
    [Fact,Trait("Category","Unit")]public void BoundTerrainFollowsTheIntegratedPlanetPoseAndUpdatesItsQueryBounds(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
        List<PhysicsRayHit>Hits=[];
        Assert.Equal(PhysicsQueryStatus.Success,World.Raycast(new(Expected+Logical.Vector3.UnitU,-Logical.Vector3.UnitU,2),
            PhysicsLayerMask.FromLayer(3),Hits).Status);
        Assert.Equal(Cell,Assert.Single(Hits).Entity);
        Hits.Clear();
        Assert.Equal(PhysicsQueryStatus.Success,World.Raycast(new(Terrain.Position+Logical.Vector3.UnitU,-Logical.Vector3.UnitU,2),
            PhysicsLayerMask.FromLayer(3),Hits).Status);
        Assert.Empty(Hits);
    }
    [Fact,Trait("Category","Unit")]public void MovingTerrainUsesSurfacePointVelocityInTheContactSolver(){
        var Parent=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000031");
        var GroundFrame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000032");
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        long 選んだ値9;
        var 定数の条件4=LogicalScalar.TotalBits==64;
        if(定数の条件4){
            選んだ値9=100_000_000;
        }else{
            選んだ値9=149_597_870_700;
        }
        var Far=new Logical.Vector3(LogicalScalar.FromInt64(選んだ値9),0,0);
        Graph.Add(Parent,Root,FramePose.Identity with{Position=Far});
        Graph.Add(GroundFrame,Parent,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out _,out var Error),Error.Message);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Local=new Runtime.Physics.DeterministicPhysicsWorld();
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
    [Fact,Trait("Category","Unit")]public void LargeTriangleContactsPreservePinballDepthInsideAndOnSharedEdges(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Origin=new Logical.Vector3(-73,-4,-79);
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("tile",
            [default,new(49,0,0),new(49,0,49),new(0,0,49)],[0,2,1,0,3,2]));
        var Ground=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ground,1,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset="tile"},
            null,Origin,LogicalQuaternion.Identity,PhysicsVelocity.Zero)));
        var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(135,10000)};
        foreach(var(Offset,Count)in new(Logical.Vector3,int)[]{(new(32,0,16),1),(new(16,0,16),2),(new(16,0,32),1)}){
            var Surface=Origin+Offset;
            List<PhysicsShapeContact>Contacts=[];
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
    [Fact,Trait("Category","Unit")]public void MovingEarthCollisionRegionReusesCellsAndKeepsTheLastGoodCoverage(){
        var Root=ReferenceFrameId.Root;
        var Earth=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000043");
        var Graph=new ReferenceFrameGraph(Root);
        long 選んだ値10;
        var 定数の条件3=LogicalScalar.TotalBits==64;
        if(定数の条件3){
            選んだ値10=100_000_000;
        }else{
            選んだ値10=149_597_870_700;
        }
        var Distance=LogicalScalar.FromInt64(選んだ値10);
        var Pose=new FramePose(new(Distance,0,0),new(0,1,0,0),Logical.Vector3.One);
        Graph.Add(Earth,Root,Pose);
        Assert.True(Graph.TryCommit(1,out var Initial,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frame=>Graph.Current.Contains(Frame));
        Registry.ConfigureFrameSubsteps(Earth,1);
        Registry.ConfigureCrossFrameContacts(()=>Graph.Current,1);
        Registry.BeginSynchronization();
        var Radius=LogicalScalar.FromInt64(6_371_000);
        var Settings=new TerrainSettings(TerrainShape.Sphere,default,Radius,8,20,HeightRangeMeters:0);
        var Owner=new Entity(1,1);
        Registry.Get(Root).ApplyBody(new(Owner,1,new Collider{
            Shape=ColliderShape.Sphere,Radius=Radius,CollidesWith=PhysicsLayerMask.None
        },new RigidBody{Mass=1_000_000,GravityFactor=0,AllowSleep=false},Pose.Position,LogicalQuaternion.Identity,default));
        var World=Registry.Get(Earth).MutableWorld;
        var Heights=new CountingFlatHeight();
        var Ids=new Dictionary<TerrainCellKey,Entity>();
        var RejectSecondCell=false;
        var Attempts=0;
        using var Region=new PhysicsTerrainRegion(Registry,Earth,Settings,Heights,"moving-earth",
            Key=>{
                if(RejectSecondCell&&++Attempts==2){return default;}
                if(!Ids.TryGetValue(Key,out var Entity)){Ids.Add(Key,Entity=new Entity(100+Ids.Count,1));}
                return Entity;
            },16,new PhysicsMaterial{Friction=0,Restitution=1},(Root,Owner));
        var First=new Logical.Vector3(1,Radius,-2);
        var Second=new Logical.Vector3(240,Radius,-2);
        var Padding=new Logical.Vector3(LogicalScalar.FromRatio(1,100),2,LogicalScalar.FromRatio(1,100));
        Assert.Equal(PhysicsUpdateStatus.Success,Region.Synchronize(Initial,First-Padding,First+Padding));
        var ActiveBefore=Region.ActiveCellCount;
        var FirstHit=Assert.Single(RayAt(Initial,First));
        var Samples=Heights.Calls;
        Assert.Equal(PhysicsUpdateStatus.Success,Region.Synchronize(Initial,First-Padding,First+Padding));
        Assert.Equal(Samples,Heights.Calls);
        Assert.Equal(FirstHit,Assert.Single(RayAt(Initial,First)));
        Assert.Equal(PhysicsUpdateStatus.CapacityExceeded,Region.Synchronize(Initial,new(-Radius,-Radius,-Radius),new(Radius,Radius,Radius)));
        RejectSecondCell=true;
        var PaddingAcrossSeam=new Logical.Vector3(Padding.R,Padding.U,3);
        Assert.Equal(PhysicsUpdateStatus.InvalidInput,Region.Synchronize(Initial,Second-PaddingAcrossSeam,Second+PaddingAcrossSeam));
        Assert.Equal(2,Attempts);
        Assert.Equal(ActiveBefore,Region.ActiveCellCount);
        Assert.Equal(ActiveBefore,World.BodyCount);
        Assert.Equal(ActiveBefore,World.Shapes.Count);
        Assert.Equal(FirstHit,Assert.Single(RayAt(Initial,First)));
        Assert.Empty(RayAt(Initial,Second));
        RejectSecondCell=false;
        Graph.SetPose(Earth,Pose with{Position=Pose.Position+new Logical.Vector3(0,0,24)});
        Assert.True(Graph.TryCommit(2,out var Moved,out Error),Error.Message);
        var Pinball=new Entity(500,1);
        Registry.Get(Earth).ApplyBody(new(Pinball,500,new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,200),Layer=new(2),
            Material=new PhysicsMaterial{Friction=0,Restitution=1}},
            new RigidBody{Mass=LogicalScalar.FromRatio(41,10_000),GravityFactor=0,Ccd=PhysicsCcdMode.ContinuousDynamic,AllowSleep=false},
            Second+Logical.Vector3.UnitU,LogicalQuaternion.Identity,new(){Linear=new(0,-512,0)}));
        var StepSeconds=LogicalScalar.FromRatio(1,256);
        Assert.Equal(PhysicsUpdateStatus.InvalidInput,Region.SynchronizeForBody(Moved,new Entity(501,1),StepSeconds));
        Assert.Equal(FirstHit.StableId,Assert.Single(RayAt(Moved,First)).StableId);
        Assert.Equal(PhysicsUpdateStatus.Success,Region.SynchronizeForBody(Moved,Pinball,StepSeconds));
        Assert.Empty(RayAt(Moved,First));
        Assert.Single(RayAt(Moved,Second));
        Assert.Equal(Region.ActiveCellCount,World.Shapes.Count);
        Assert.Equal(Region.ActiveCellCount+1,World.BodyCount);
        Registry.Step(2,256,true);
        Assert.True(World.TryGetBodyState(Pinball,out var Reflected));
        Assert.True(Reflected.Velocity.Linear.U>511);
        Assert.True(Assert.Single(Registry.LastTerrainReactions.ToArray()).LinearImpulse.U<0);
        for(ulong Tick=3;Tick<=6;Tick++){
            var ReturnToFirst=Tick%2==1;
            Logical.Vector3 Point;
            if(ReturnToFirst){
                Point=First;
            }else{
                Point=Second;
            }
            Graph.SetPose(Earth,Pose with{Position=Pose.Position+new Logical.Vector3(0,0,(long)Tick*12)});
            Assert.True(Graph.TryCommit(Tick,out Moved,out Error),Error.Message);
            Assert.Equal(PhysicsUpdateStatus.Success,Region.Synchronize(Moved,Point-Padding,Point+Padding));
            Assert.Equal(Region.ActiveCellCount+1,World.BodyCount);
            Assert.Equal(Region.ActiveCellCount,World.Shapes.Count);
            var Hit=Assert.Single(RayAt(Moved,Point));
            if(ReturnToFirst){Assert.Equal(FirstHit.StableId,Hit.StableId);}
        }
        Region.Dispose();
        Assert.Equal(1,World.BodyCount);
        Assert.Equal(0,World.Shapes.Count);
        Assert.Empty(RayAt(Moved,Second));
        List<PhysicsRayHit>RayAt(ReferenceFrameSnapshot Frames,Logical.Vector3 Point){
            Assert.True(Frames.TryTransformRigidPoint(Point+Logical.Vector3.UnitU,Earth,Root,out var RayOrigin,out var Rotation));
            Assert.True(Rotation.TryRotate(-Logical.Vector3.UnitU,out var RayDirection));
            List<PhysicsRayHit>Hits=[];
            Assert.Equal(PhysicsQueryStatus.Success,Registry.RaycastInFrame(Frames,Root,Earth,
                new(RayOrigin,RayDirection,2),PhysicsLayerMask.FromLayer(0),Hits).Status);
            return Hits;
        }
    }
    private sealed class CountingFlatHeight:ITerrainHeightField{
        internal int Calls{get;private set;}
        public float Height(System.Numerics.Vector3 Direction){
            this.Calls++;
            return 0;
        }
    }
    [Fact,Trait("Category","Unit")]public void PredictedTerrainSweepContainsTheIntegratedOffsetSphere(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Ball=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,1,new Collider{
            Shape=ColliderShape.Sphere,Center=new(2,0,0),Radius=LogicalScalar.FromRatio(1,2)
        },new RigidBody{Mass=1,AllowSleep=false},new(0,5,0),LogicalQuaternion.Identity,
            new(){Linear=new(4,0,0),Angular=new(0,0,16)})));
        var Duration=LogicalScalar.FromRatio(1,4);
        Assert.Equal(PhysicsUpdateStatus.InvalidInput,World.PredictTerrainSweep(Ball,default,default,out _));
        Assert.Equal(PhysicsUpdateStatus.InvalidInput,World.PredictTerrainSweep(Ball,Duration,-1,out _));
        Assert.Equal(PhysicsUpdateStatus.Success,World.PredictTerrainSweep(Ball,Duration,default,out var Sweep));
        Assert.Equal(PhysicsUpdateStatus.Success,World.PredictTerrainSweep(Ball,Duration,1,out var Padded));
        Assert.True(Padded.Contains(Sweep));
        World.Step(1,4);
        List<PhysicsDebugBody>Bodies=[];
        Assert.Equal(1,World.CollectDebugBodies(Bodies));
        var Actual=Assert.Single(Bodies);
        Assert.True(Actual.Position.U<5);
        Assert.True(Actual.Bounds.Min.R<0);
        Assert.True(Sweep.Contains(Actual.Bounds));
    }
    [Fact,Trait("Category","Unit")]public void PredictedTerrainSweepIncludesTranslationFromFrameAcceleration(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Ball=new Entity(1,1);
        var Acceleration=new Logical.Vector3(32,0,0);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,1,new Collider{Shape=ColliderShape.Sphere},
            new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false},default,LogicalQuaternion.Identity,default)));
        var Duration=LogicalScalar.FromRatio(1,4);
        var Frame=new FrameDynamics(default,new(Acceleration,default));
        Assert.Equal(PhysicsUpdateStatus.Success,World.PredictTerrainSweep(Ball,Duration,default,out var BeforeStep,Frame));
        World.ConfigureFrameDynamics(Frame);
        Assert.Equal(PhysicsUpdateStatus.Success,World.PredictTerrainSweep(Ball,Duration,default,out var Sweep));
        Assert.Equal(BeforeStep,Sweep);
        World.Step(1,4);
        List<PhysicsDebugBody>Bodies=[];
        World.CollectDebugBodies(Bodies);
        var Integrated=Assert.Single(Bodies);
        Assert.Equal(-2,Integrated.Position.R);
        Assert.True(Sweep.Contains(Integrated.Bounds),$"Expected {Sweep} to contain {Integrated.Bounds}.");
    }
    [Theory,Trait("Category","Unit")][InlineData(0)][InlineData(1)][InlineData(2)][InlineData(3)][InlineData(4)]public void PredictedTerrainSweepContainsMotionFromARotatingFrame(int Term){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Ball=new Entity(1,1);
        Logical.Vector3 Position;
        if(Term==1){
            Position=Logical.Vector3.Zero;
        }else{
            LogicalScalar 選んだ値3;
            if(Term==4){
                選んだ値3=1_000_000_000;
            }else{
                選んだ値3=128;
            }
            Position=new(選んだ値3,0,0);
        }
        Logical.Vector3 Velocity;
        if(Term==1){
            Velocity=new Logical.Vector3(0,0,16);
        }else{
            Velocity=default;
        }
        var Spin=Term switch{
            2=>Logical.Vector3.Zero,
            3=>new(0,5,0),
            4=>new(0,LogicalScalar.FromRatio(73,1_000_000),0),
            _=>Logical.Vector3.UnitU
        };
        Logical.Vector3 AngularAcceleration;
        if(Term==2){
            AngularAcceleration=Logical.Vector3.UnitU;
        }else{
            AngularAcceleration=Logical.Vector3.Zero;
        }
        var Frame=new FrameDynamics(Spin,new(default,AngularAcceleration));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,1,new Collider{Shape=ColliderShape.Sphere},
            new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false},Position,LogicalQuaternion.Identity,new(){Linear=Velocity})));
        int TickRate;
        if(Term==4){
            TickRate=64;
        }else{
            TickRate=8;
        }
        var Dt=LogicalScalar.FromRatio(1,TickRate);
        Assert.Equal(PhysicsUpdateStatus.Success,World.PredictTerrainSweep(Ball,Dt,default,out var FromSnapshot,Frame));
        World.ConfigureFrameDynamics(Frame);
        Assert.Equal(PhysicsUpdateStatus.Success,World.PredictTerrainSweep(Ball,Dt,default,out var Sweep));
        Assert.Equal(FromSnapshot,Sweep);
        if(Term==3){Assert.Equal(LogicalScalar.MaxValue,Sweep.Max.R);}
        if(Term==4){Assert.True(Sweep.Max.R-Position.R<LogicalScalar.FromRatio(51,100));}
        World.Step(1,TickRate,4);
        List<PhysicsDebugBody>Bodies=[];
        World.CollectDebugBodies(Bodies);
        var Integrated=Assert.Single(Bodies);
        Assert.NotEqual(Position+Velocity*Dt,Integrated.Position);
        Assert.True(Sweep.Contains(Integrated.Bounds),$"The integrated bounds exceeded the prediction for term {Term}.");
    }
    [Fact,Trait("Category","Unit")]public void RotatingFrameSnapshotLoadsTerrainForDeflectedCcdAndRetainsItWhenOverBudget(){
        var Root=ReferenceFrameId.Root;
        var Frame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000049");
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Frame,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out var Quiet,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Id=>Graph.Current.Contains(Id));
        Registry.BeginSynchronization();
        var World=Registry.Get(Frame).MutableWorld;
        var Ball=new Entity(1,1);
        var Bounce=new PhysicsMaterial{Friction=0,Restitution=1};
        var Start=new Logical.Vector3(65,2,0);
        var Radius=LogicalScalar.FromRatio(1,2);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,1,new Collider{
            Shape=ColliderShape.Sphere,Radius=Radius,Layer=new(2),Material=Bounce
        },new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic},
            Start,LogicalQuaternion.Identity,new(){Linear=new(0,-16,0)})));
        var Settings=new TerrainSettings(TerrainShape.Planar,default,256,2,6,HeightRangeMeters:0);
        Dictionary<TerrainCellKey,Entity>CellIds=[];
        using var Region=new PhysicsTerrainRegion(Registry,Frame,Settings,new CountingFlatHeight(),"rotating-floor",
            Key=>{
                if(!CellIds.TryGetValue(Key,out var Cell)){CellIds.Add(Key,Cell=new Entity(100+CellIds.Count,1));}
                return Cell;
            },128,Bounce);
        var Rate=8;
        var Duration=LogicalScalar.FromRatio(1,Rate);
        var Landing=new Logical.Vector3(65,0,6);
        Assert.Equal(PhysicsUpdateStatus.Success,Region.SynchronizeForBody(Quiet,Ball,Duration));
        Assert.Empty(RayAtLanding());
        Graph.SetPose(Frame,FramePose.Identity,default,new(default,new(0,8,0)));
        Assert.True(Graph.TryCommit(2,out var Accelerating,out Error),Error.Message);
        Assert.Equal(PhysicsUpdateStatus.Success,Region.SynchronizeForBody(Accelerating,Ball,Duration));
        var Loaded=Assert.Single(RayAtLanding()).StableId;
        var CellCount=Region.ActiveCellCount;
        Assert.True(Registry.TryConfigureFrameDynamics(Frame,Accelerating));
        World.Step(2,Rate);
        Assert.True(World.TryGetBodyState(Ball,out var State));
        Assert.True(State.Velocity.Linear.U>0);
        Assert.True(State.Position.F>6);
        Graph.SetPose(Frame,FramePose.Identity,new(default,new(0,5,0)));
        Assert.True(Graph.TryCommit(3,out var TooFast,out Error),Error.Message);
        Assert.Equal(PhysicsUpdateStatus.CapacityExceeded,Region.SynchronizeForBody(TooFast,Ball,Duration));
        Assert.Equal(CellCount,Region.ActiveCellCount);
        Assert.Equal(CellCount,World.Shapes.Count);
        Assert.Equal(Loaded,Assert.Single(RayAtLanding()).StableId);
        List<PhysicsRayHit>RayAtLanding(){
            List<PhysicsRayHit>Hits=[];
            Assert.Equal(PhysicsQueryStatus.Success,World.Raycast(new(Landing+Logical.Vector3.UnitU,-Logical.Vector3.UnitU,2),
                PhysicsLayerMask.FromLayer(0),Hits).Status);
            return Hits;
        }
    }
    [Fact,Trait("Category","Unit")]public void TerrainRegionKeepsIndependentSweepsUnderASharedCellBudget(){
        var Frame=ReferenceFrameId.Root;
        var Frames=new ReferenceFrameGraph(Frame).Current;
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Id=>Frames.Contains(Id));
        Registry.BeginSynchronization();
        var World=Registry.Get(Frame).MutableWorld;
        var Settings=new TerrainSettings(TerrainShape.Planar,default,256,2,6,HeightRangeMeters:0);
        var Bounce=new PhysicsMaterial{Friction=0,Restitution=1};
        var Heights=new CountingFlatHeight();
        var Ids=new Dictionary<TerrainCellKey,Entity>();
        List<TerrainCellKey>RegistrationOrder=[];
        using var Region=new PhysicsTerrainRegion(Registry,Frame,Settings,Heights,"separate-sweeps",
            Key=>{
                RegistrationOrder.Add(Key);
                if(!Ids.TryGetValue(Key,out var Cell)){Ids.Add(Key,Cell=new Entity(100+Ids.Count,1));}
                return Cell;
            },8,Bounce);
        var First=AddBall(1,-63);
        var Second=AddBall(2,65);
        var Third=AddBall(3,1);
        const int Rate=8;
        var Duration=LogicalScalar.FromRatio(1,Rate);
        Assert.Equal(PhysicsUpdateStatus.Success,Region.SynchronizeForBodies(Frames,[Second,First,First],Duration));
        Assert.Equal(8,Region.ActiveCellCount);
        Assert.Equal(8,World.Shapes.Count);
        var Left=Assert.Single(RayAt(-63));
        var Right=Assert.Single(RayAt(65));
        Assert.Empty(RayAt(1));
        var OriginalOrder=RegistrationOrder.ToArray();
        var Samples=Heights.Calls;
        Assert.Equal(PhysicsUpdateStatus.CapacityExceeded,Region.SynchronizeForBodies(Frames,[First,Third,Second],Duration));
        Assert.Equal(PhysicsUpdateStatus.InvalidInput,Region.SynchronizeForBodies(Frames,[Third,new Entity(90,1)],Duration));
        Assert.Equal(Samples,Heights.Calls);
        Assert.Equal(Left,Assert.Single(RayAt(-63)));
        Assert.Equal(Right,Assert.Single(RayAt(65)));
        Assert.Empty(RayAt(1));
        Assert.Equal(PhysicsUpdateStatus.Success,Region.SynchronizeForBodies(Frames,[],Duration));
        Assert.Equal(0,World.Shapes.Count);
        RegistrationOrder.Clear();
        Assert.Equal(PhysicsUpdateStatus.Success,Region.SynchronizeForBodies(Frames,[First,Second],Duration));
        Assert.Equal(OriginalOrder,RegistrationOrder);
        Assert.Equal(Left,Assert.Single(RayAt(-63)));
        Assert.Equal(Right,Assert.Single(RayAt(65)));
        World.Step(1,Rate);
        Assert.True(World.TryGetBodyState(First,out var LeftBall));
        Assert.True(World.TryGetBodyState(Second,out var RightBall));
        Assert.True(World.TryGetBodyState(Third,out var MiddleBall));
        Assert.True(LeftBall.Velocity.Linear.U>0);
        Assert.True(RightBall.Velocity.Linear.U>0);
        Assert.True(MiddleBall.Velocity.Linear.U<0);
        Assert.Equal(PhysicsUpdateStatus.Success,Region.SynchronizeForBody(Frames,First,Duration));
        Assert.Equal(Left,Assert.Single(RayAt(-63)));
        Assert.Empty(RayAt(65));
        Assert.Equal(Region.ActiveCellCount,World.Shapes.Count);
        Entity AddBall(int Id,int R){
            var Entity=new Entity(Id,1);
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Entity,(ulong)Id,new Collider{
                Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,2),Layer=new(2),Material=Bounce
            },new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic},
                new(R,2,1),LogicalQuaternion.Identity,new(){Linear=new(0,-16,0)})));
            return Entity;
        }
        List<PhysicsRayHit>RayAt(int R){
            List<PhysicsRayHit>Hits=[];
            Assert.Equal(PhysicsQueryStatus.Success,World.Raycast(new(new(R,1,1),-Logical.Vector3.UnitU,2),
                PhysicsLayerMask.FromLayer(0),Hits).Status);
            return Hits;
        }
    }
    [Theory,Trait("Category","Unit")][InlineData(PhysicsCommandType.Impulse,-1)][InlineData(PhysicsCommandType.SetVelocity,1)][InlineData(PhysicsCommandType.Force,1)][InlineData(PhysicsCommandType.ForceAtPoint,-1)]public void TerrainRegionPredictsQueuedMotionForTheRequestedTick(PhysicsCommandType Kind,int Sign){
        var Frame=ReferenceFrameId.Root;
        var Frames=new ReferenceFrameGraph(Frame).Current;
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Id=>Frames.Contains(Id));
        Registry.BeginSynchronization();
        var World=Registry.Get(Frame).MutableWorld;
        var Ball=new Entity(1,1);
        var Bounce=new PhysicsMaterial{Friction=0,Restitution=1};
        var Start=new Logical.Vector3(-63,2,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,1,new Collider{
            Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,2),Layer=new(2),Material=Bounce
        },new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic},
            Start,LogicalQuaternion.Identity,new(){Linear=new(0,-16,0)})));
        const int Rate=8;
        const ulong Tick=1;
        var Settings=new TerrainSettings(TerrainShape.Planar,default,256,2,6,HeightRangeMeters:0);
        var NextCellId=100;
        using var Region=new PhysicsTerrainRegion(Registry,Frame,Settings,new CountingFlatHeight(),"scheduled-motion",
            _=>new Entity(NextCellId++,1),32,Bounce);
        switch(Kind){
            case PhysicsCommandType.Impulse:World.Commands.Impulse(Tick,1,0,Ball,new(Sign*256,0,0));break;
            case PhysicsCommandType.SetVelocity:World.Commands.SetVelocity(Tick,1,0,Ball,new(Sign*256,-16,0),default);break;
            case PhysicsCommandType.Force:World.Commands.Force(Tick,1,0,Ball,new(Sign*2048,0,0));break;
            case PhysicsCommandType.ForceAtPoint:
                World.Commands.ForceAtPoint(Tick,1,0,Ball,new(Sign*2048,0,0),Start+Logical.Vector3.UnitF);break;
        }
        World.Commands.SetVelocity(Tick+1,1,0,Ball,new(4096,-16,0),default);
        World.Commands.Impulse(Tick,2,0,new Entity(2,1),new(4096,0,0));
        var Duration=LogicalScalar.FromRatio(1,Rate);
        int 選んだ値11;
        if(Kind is PhysicsCommandType.Force or PhysicsCommandType.ForceAtPoint){
            選んだ値11=12;
        }else{
            選んだ値11=24;
        }
        var LandingR=-63+Sign*選んだ値11;
        Assert.Equal(PhysicsUpdateStatus.Success,Region.SynchronizeForBody(Frames,Ball,Duration));
        Assert.Equal(0,CountGroundHits(LandingR));
        Assert.Equal(PhysicsUpdateStatus.Success,Region.SynchronizeForBodyAtTick(Frames,Ball,Tick,Duration));
        Assert.Equal(1,CountGroundHits(LandingR));
        Assert.Equal(3,World.Commands.Pending.Count);
        Assert.Equal(PhysicsUpdateStatus.CapacityExceeded,Region.SynchronizeForBodyAtTick(Frames,Ball,Tick+1,Duration));
        Assert.Equal(1,CountGroundHits(LandingR));
        World.Step(Tick,Rate,4);
        Assert.True(World.TryGetBodyState(Ball,out var Result));
        Assert.True(Result.Velocity.Linear.U>0);
        Assert.True((Result.Position.R-Start.R)*Sign>8);
        Assert.Equal(Tick+1,Assert.Single(World.Commands.Pending).TargetTick);
        int CountGroundHits(int R){
            List<PhysicsRayHit>Hits=[];
            Assert.Equal(PhysicsQueryStatus.Success,World.Raycast(new(new(R,1,1),-Logical.Vector3.UnitU,2),
                PhysicsLayerMask.FromLayer(0),Hits).Status);
            return Hits.Count;
        }
    }
    [Fact,Trait("Category","Unit")]public void TerrainRegionLoadsOnlyTheFinalTeleportAndItsPostTeleportSweep(){
        var Frame=ReferenceFrameId.Root;
        var Frames=new ReferenceFrameGraph(Frame).Current;
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        Registry.BeginSynchronization();
        var World=Registry.Get(Frame).MutableWorld;
        var Ball=new Entity(1,1);
        var Bounce=new PhysicsMaterial{Restitution=1,Friction=0};
        var Source=new Logical.Vector3(-701,2,1);
        var Destination=new Logical.Vector3(701,2,1);
        var Turned=new LogicalQuaternion(0,1,0,0);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,1,new Collider{
            Shape=ColliderShape.Sphere,Center=new(0,LogicalScalar.FromRatio(-1,4),0),
            Radius=LogicalScalar.FromRatio(1,2),Layer=new(2),Material=Bounce
        },new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic},
            Source,LogicalQuaternion.Identity,new(){Linear=new(0,-16,0)})));
        var Settings=new TerrainSettings(TerrainShape.Planar,default,2048,2,9,HeightRangeMeters:0);
        var NextCell=100;
        using var Region=new PhysicsTerrainRegion(Registry,Frame,Settings,new CountingFlatHeight(),"teleport-sweep",
            _=>new Entity(NextCell++,1),64,Bounce);
        const int Rate=8;
        const ulong Tick=1;
        var Duration=LogicalScalar.FromRatio(1,Rate);
        Assert.Equal(PhysicsUpdateStatus.Success,Region.SynchronizeForBody(Frames,Ball,Duration));
        Assert.True(HasFloor(-701,1));
        Assert.False(HasFloor(713,1));
        // 予約順と、固定ステップで適用される順序を意図的に違える。
        World.Commands.Teleport(Tick,2,1,Ball,Destination,Turned);
        World.Commands.Teleport(Tick,1,9,Ball,new(-301,2,1),LogicalQuaternion.Identity);
        World.Commands.Teleport(Tick,2,0,Ball,new(-101,2,1),LogicalQuaternion.Identity);
        World.Commands.Impulse(Tick,3,0,Ball,new(128,0,0));
        World.Commands.Teleport(Tick+1,1,0,Ball,new(1,2,1),LogicalQuaternion.Identity);
        Assert.Equal(PhysicsUpdateStatus.Success,Region.SynchronizeForBodyAtTick(Frames,Ball,Tick,Duration));
        Assert.False(HasFloor(-701,1));
        Assert.False(HasFloor(-301,1));
        Assert.False(HasFloor(-101,1));
        Assert.False(HasFloor(1,1));
        Assert.True(HasFloor(713,1));
        Assert.Equal(5,World.Commands.Pending.Count);
        Assert.True(World.TryGetBodyState(Ball,out var Before));
        Assert.Equal(Source,Before.Position);
        World.Step(Tick,Rate,4);
        Assert.True(World.TryGetBodyState(Ball,out var After));
        Assert.Equal(Turned,After.Rotation);
        Assert.True(After.Position.R>713);
        Assert.True(After.Velocity.Linear.U>0);
        var Active=Region.ActiveCellCount;
        World.Commands.Teleport(Tick+1,1,0,Ball,new(301,2,1),LogicalQuaternion.Identity);
        Assert.Equal(PhysicsUpdateStatus.InvalidInput,Region.SynchronizeForBodyAtTick(Frames,Ball,Tick+1,Duration));
        World.Commands.Teleport(Tick+2,1,0,Ball,new(401,2,1),default);
        Assert.Equal(PhysicsUpdateStatus.InvalidInput,Region.SynchronizeForBodyAtTick(Frames,Ball,Tick+2,Duration));
        Assert.Equal(Active,Region.ActiveCellCount);
        Assert.Equal(Active,World.Shapes.Count);
        Assert.True(HasFloor(713,1));
        bool HasFloor(int R,int F){
            List<PhysicsRayHit>Hits=[];
            Assert.Equal(PhysicsQueryStatus.Success,World.Raycast(new(new(R,1,F),-Logical.Vector3.UnitU,2),
                PhysicsLayerMask.FromLayer(0),Hits).Status);
            return Hits.Count!=0;
        }
    }
    [Fact,Trait("Category","Unit")]public void FixedStepLoadsQueuedTeleportTerrainBeforeIntegratingAndReportsFailures(){
        var Frame=ReferenceFrameId.Root;
        var Frames=new ReferenceFrameGraph(Frame).Current;
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        Registry.BeginSynchronization();
        var Domain=Registry.Active;
        var World=Domain.MutableWorld;
        var Ball=new Entity(1,1);
        var Bounce=new PhysicsMaterial{Restitution=1,Friction=0};
        Domain.ApplyBody(new(Ball,1,new Collider{
            Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,2),Layer=new(2),Material=Bounce
        },new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic},
            new(-701,2,1),LogicalQuaternion.Identity,new(){Linear=new(0,-16,0)}));
        var Settings=new TerrainSettings(TerrainShape.Planar,default,2048,2,9,HeightRangeMeters:0);
        var NextCell=100;
        using var Region=new PhysicsTerrainRegion(Registry,Frame,Settings,new CountingFlatHeight(),"fixed-step-ground",
            _=>new Entity(NextCell++,1),32,Bounce);
        Entity[]Focus=[Ball];
        var Reads=0;
        Region.AttachToFixedStep(()=>Frames,ReadFocus);
        Region.AttachToFixedStep(()=>Frames,ReadFocus);
        const int Rate=8;
        World.Commands.Teleport(1,1,0,Ball,new(701,2,1),LogicalQuaternion.Identity);
        World.Commands.Impulse(1,1,1,Ball,new(128,0,0));
        Registry.Step(1,Rate,false);
        Assert.Equal(0,Reads);
        Assert.Null(Region.LastFixedStepSynchronization);
        Assert.Equal(0,Region.ActiveCellCount);
        Assert.Equal(2,World.Commands.Pending.Count);
        Registry.Step(1,Rate,true);
        Assert.Equal(1,Reads);
        Assert.Equal((1UL,PhysicsUpdateStatus.Success),Region.LastFixedStepSynchronization!.Value);
        Assert.True(World.TryGetBodyState(Ball,out var Landed));
        Assert.True(Landed.Position.R>713);
        Assert.True(Landed.Velocity.Linear.U>0);
        Assert.Empty(World.Commands.Pending);
        var CellCount=Region.ActiveCellCount;
        Assert.True(CellCount>0);
        Focus[0]=new Entity(2,1);
        Registry.Step(2,Rate,true);
        Assert.Equal(2,Reads);
        Assert.Equal((2UL,PhysicsUpdateStatus.InvalidInput),Region.LastFixedStepSynchronization!.Value);
        Assert.Equal(CellCount,Region.ActiveCellCount);
        Assert.Equal(CellCount,World.Shapes.Count);
        Region.DetachFromFixedStep();
        Registry.Step(3,Rate,true);
        Assert.Equal(2,Reads);
        Assert.Equal(CellCount,Region.ActiveCellCount);
        Region.AttachToFixedStep(()=>Frames,ReadFocus);
        Region.Dispose();
        Registry.Step(4,Rate,true);
        Assert.Equal(2,Reads);
        Assert.Equal(0,World.Shapes.Count);
        ReadOnlyMemory<Entity>ReadFocus(){
            Reads++;
            return Focus;
        }
    }
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void ReusedTerrainCellsRouteReactionInTheCurrentFrameEvenAtCapacity(bool ExceedCapacity){
        var Root=ReferenceFrameId.Root;
        var FloorFrame=ReferenceFrameId.Parse("00000000-0000-5000-8000-00000000004a");
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(FloorFrame,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out var Initial,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frame=>Graph.Current.Contains(Frame));
        Registry.ConfigureFrameSubsteps(FloorFrame,1);
        Registry.BeginSynchronization();
        var Receiver=new Entity(1,1);
        var ParentWorld=Registry.Active;
        ParentWorld.ApplyBody(new(Receiver,1,new Collider{Shape=ColliderShape.Sphere,Radius=8,CollidesWith=PhysicsLayerMask.None},
            new RigidBody{Mass=100,GravityFactor=0,AllowSleep=false},default,LogicalQuaternion.Identity,default));
        var Floor=Registry.Get(FloorFrame);
        var Material=new PhysicsMaterial{Friction=0,Restitution=1};
        var Ball=AddBall(2,1);
        var Other=AddBall(3,65);
        var Heights=new CountingFlatHeight();
        var Settings=new TerrainSettings(TerrainShape.Planar,default,256,2,6,HeightRangeMeters:0);
        var NextCell=100;
        using var Region=new PhysicsTerrainRegion(Registry,FloorFrame,Settings,Heights,"retained-reaction",
            _=>new Entity(NextCell++,1),4,Material,(Root,Receiver));
        const int Rate=8;
        Assert.Equal(PhysicsUpdateStatus.Success,Region.SynchronizeForBody(Initial,Ball,LogicalScalar.FromRatio(1,Rate)));
        Assert.Equal(4,Region.ActiveCellCount);
        var Samples=Heights.Calls;
        Entity[]Focus;
        if(ExceedCapacity){
            Focus=[Ball,Other];
        }else{
            Focus=[Ball];
        }
        Region.AttachToFixedStep(()=>Graph.Current,()=>Focus);
        Graph.SetPose(FloorFrame,FramePose.Identity with{Rotation=new(1,0,0,0)});
        Assert.True(Graph.TryCommit(2,out _,out Error),Error.Message);
        Registry.Step(2,Rate,true);
        PhysicsUpdateStatus Expected;
        if(ExceedCapacity){
            Expected=PhysicsUpdateStatus.CapacityExceeded;
        }else{
            Expected=PhysicsUpdateStatus.Success;
        }
        Assert.Equal((2UL,Expected),Region.LastFixedStepSynchronization!.Value);
        Assert.Equal(4,Region.ActiveCellCount);
        Assert.Equal(Samples,Heights.Calls);
        Assert.True(Floor.World.TryGetBodyState(Ball,out var Reflected));
        Assert.True(Reflected.Velocity.Linear.U>0);
        var Reaction=Assert.Single(Registry.LastTerrainReactions.ToArray());
        Assert.True(Reaction.LinearImpulse.U>0,$"Expected the receiver to get positive U impulse. Got {Reaction.LinearImpulse.U}.");
        Assert.True(Reaction.AngularImpulse.R>0);
        Assert.True(Reaction.AngularImpulse.F>0);
        Assert.True(ParentWorld.World.TryGetBodyState(Receiver,out var Updated));
        Assert.True(Updated.Velocity.Linear.U>0);
        Entity AddBall(int Id,int R){
            var Entity=new Entity(Id,1);
            Floor.ApplyBody(new(Entity,(ulong)Id,new Collider{
                Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,2),Layer=new(2),Material=Material
            },new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic},
                new(R,2,1),LogicalQuaternion.Identity,new(){Linear=new(0,-16,0)}));
            return Entity;
        }
    }
    [Fact,Trait("Category","Unit")]public void SphereCollisionProjectionRejectsUnreachableFacesButKeepsSharedBoundaries(){
        var Origin=new Logical.Vector3(100_000_000,-100_000_000,20_000_000);
        var Settings=new TerrainSettings(TerrainShape.Sphere,Origin,6_371_000,6,0,HeightRangeMeters:108);
        var Cells=new TerrainCell[6];
        for(var Face=0;Face<6;Face++){
            foreach(var(I,J,Height,Expected)in new(int,int,int,int)[]{
                (3,3,107,1),(1,4,-107,1),(0,3,107,2),(0,0,-107,3)
            }){
                var Point=TerrainCells.SurfacePoint(Settings,Face,I,J,Height);
                Assert.True(TerrainCells.TrySelectCollisionCells(Settings,Point,Point,Cells,out var Count));
                Assert.True(Count==Expected,$"Face {Face} ({I}, {J}) expected {Expected} candidates, got {Count}.");
                Assert.Contains(Cells[..Count],Cell=>Cell.Key.Face==Face);
            }
        }
    }
    [Fact,Trait("Category","Unit")]public void SphereCollisionProjectionKeepsVerticesAndEdgesAcrossAllFaces(){
        const int Depth=20;
        const int Quads=6;
        const int Width=1<<Depth;
        var Origin=new Logical.Vector3(100_000_000,-100_000_000,20_000_000);
        var Settings=new TerrainSettings(TerrainShape.Sphere,Origin,6_371_000,Quads,Depth,HeightRangeMeters:108);
        var Cells=new TerrainCell[64];
        var CachedCells=new TerrainCell[64];
        TerrainCells.CollisionBoundsCache[]Caches=[new(Settings,1),new(Settings,128)];
        for(var Face=0;Face<6;Face++){
            foreach(var(X,Y)in new(int,int)[]{(0,0),(Width/2-1,Width/2),(Width-1,Width-1)}){
                var Key=new TerrainCellKey(Face,Depth,X,Y);
                var Left=TerrainCells.SurfacePoint(Settings,Face,X*Quads,Y*Quads,-107);
                var Right=TerrainCells.SurfacePoint(Settings,Face,(X+1)*Quads,Y*Quads,107);
                var Opposite=TerrainCells.SurfacePoint(Settings,Face,(X+1)*Quads,(Y+1)*Quads,0);
                Check(Left,Key);
                Check(Right,Key);
                Check(Opposite,Key);
                Check(Left+(Right-Left)/2,Key);
                Check(Left+(Opposite-Left)/2,Key);
            }
        }
        void Check(Logical.Vector3 Point,TerrainCellKey Key){
            Assert.True(TerrainCells.TrySelectCollisionCells(Settings,Point,Point,Cells,out var Count));
            var Selected=Cells[..Count];
            Assert.Contains(Selected,Cell=>Cell.Key==Key);
            foreach(var Cache in Caches){
                Assert.True(Cache.TrySelect(Point,Point,CachedCells,out var CachedCount));
                Assert.Equal(Selected,CachedCells[..CachedCount]);
                var Insufficient=CachedCells.AsSpan(0,Count-1);
                Assert.False(Cache.TrySelect(Point,Point,Insufficient,out var Partial));
                Assert.Equal(0,Partial);
                Assert.True(Cache.TrySelect(Point,Point,CachedCells,out CachedCount));
                Assert.Equal(Selected,CachedCells[..CachedCount]);
            }
        }
    }
    [Fact,Trait("Category","Unit")]public void EarthHierarchySelectsAdjacentCellsForASweptPinball(){
        const int Depth=20;
        var EarthRadius=LogicalScalar.FromInt64(6_371_000);
        var Settings=new TerrainSettings(TerrainShape.Sphere,default,EarthRadius,8,Depth,HeightRangeMeters:0);
        var Radius=LogicalScalar.FromRatio(1,200);
        var Mass=LogicalScalar.FromRatio(41,10_000);
        var Start=new Logical.Vector3(0,EarthRadius+1,-2);
        var End=Start-new Logical.Vector3(0,2,0);
        var Padding=new Logical.Vector3(2*Radius,2*Radius,2*Radius);
        var Minimum=End-Padding;
        var Maximum=Start+Padding;
        Span<TerrainCell>Cells=stackalloc TerrainCell[2];
        Assert.True(TerrainCells.TrySelectCollisionCells(Settings,Minimum,Maximum,Cells,out var Count));
        Assert.Equal(2,Count);
        var Selected=Cells[..Count].ToArray();
        Assert.All(Selected,Cell=>Assert.Equal(Depth,Cell.Key.Depth));
        Assert.Contains(Selected,Cell=>Cell.Key.Face==2&&Cell.Key.X==(1<<(Depth-1))-1);
        Assert.Contains(Selected,Cell=>Cell.Key.Face==2&&Cell.Key.X==1<<(Depth-1));
        Span<TerrainCell>TooSmall=stackalloc TerrainCell[1];
        Assert.False(TerrainCells.TrySelectCollisionCells(Settings,Minimum,Maximum,TooSmall,out var Partial));
        Assert.Equal(0,Partial);
        var Above=new Logical.Vector3(0,1000,0);
        Assert.True(TerrainCells.TrySelectCollisionCells(Settings,Minimum+Above,Maximum+Above,Cells,out var Miss));
        Assert.Equal(0,Miss);
        var Meshes=Selected.Select(Cell=>TerrainCellMesh.Build(Settings,Cell,FlatTerrainHeightField.Instance)).ToArray();
        var SeamLeft=Array.Find(Meshes,Mesh=>Mesh.Key.Face==2&&Mesh.Key.X==(1<<(Depth-1))-1&&Mesh.Key.Y==1<<(Depth-1));
        var SeamRight=Array.Find(Meshes,Mesh=>Mesh.Key.Face==2&&Mesh.Key.X==1<<(Depth-1)&&Mesh.Key.Y==1<<(Depth-1));
        Assert.NotNull(SeamLeft);
        Assert.NotNull(SeamRight);
        Assert.Equal(9,SeamLeft.WorldPositions.Intersect(SeamRight.WorldPositions).Count());
        long 選んだ値12;
        var 定数の条件2=LogicalScalar.TotalBits==64;
        if(定数の条件2){
            選んだ値12=100_000_000;
        }else{
            選んだ値12=149_597_870_700;
        }
        var Far=LogicalScalar.FromInt64(選んだ値12);
        Assert.Equal(Simulate(0),Simulate(Far));
        (PhysicsBodyState Pinball,PhysicsBodyState Planet,Logical.Vector3 InertialVelocity)Simulate(LogicalScalar Distance){
            var Root=ReferenceFrameId.Root;
            var Orbit=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000041");
            var Earth=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000042");
            var Graph=new ReferenceFrameGraph(Root);
            var OrbitPosition=new Logical.Vector3(Distance,0,0);
            var OrbitPose=FramePose.Identity with{Position=OrbitPosition};
            var OrbitVelocity=new Logical.Vector3(24,0,0);
            Graph.Add(Orbit,Root,OrbitPose);
            Graph.SetPose(Orbit,OrbitPose,new(OrbitVelocity,default));
            var EarthPose=FramePose.Identity with{Rotation=new(0,1,0,0)};
            Graph.Add(Earth,Orbit,EarthPose);
            Graph.SetPose(Earth,EarthPose,new(default,new(0,LogicalScalar.FromRatio(1,1000),0)));
            Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
            Assert.True(Frames.TryGetFrameDynamics(Earth,out var Dynamics));
            Assert.NotEqual(default,Dynamics.AngularVelocity);
            var World=new Runtime.Physics.DeterministicPhysicsWorld();
            World.ConfigureFrameDynamics(Dynamics);
            var Planet=new Entity(100,1);
            var Pinball=new Entity(101,1);
            var PlanetMass=LogicalScalar.TotalBits switch{
                192=>LogicalScalar.ParseInvariant("5970000000000000000000000"),
                128=>LogicalScalar.FromInt64(100_000_000_000_000),
                _=>LogicalScalar.FromInt64(1_000_000)
            };
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Planet,100,new Collider{
                Shape=ColliderShape.Sphere,Radius=EarthRadius,Layer=new(31),CollidesWith=PhysicsLayerMask.None
            },new RigidBody{Mass=PlanetMass,GravityFactor=0,AllowSleep=false},default,LogicalQuaternion.Identity,default)));
            var Material=new PhysicsMaterial{Restitution=1,Friction=0};
            for(var Index=0;Index<Meshes.Length;Index++){
                var Mesh=Meshes[Index];
                var Tile=PhysicsBodyDescription.CreateStaticTerrainCell(new Entity(Index+1,1),$"earth/collision/{Index}",Mesh,World.Shapes);
                var TileCollider=Tile.Collider;
                TileCollider.Material=Material;
                Assert.Equal(PhysicsUpdateStatus.Success,World.SynchronizeTerrainCell(Tile with{Collider=TileCollider},Frames,Earth,Earth,Planet));
            }
            var BallShape=new Collider{Shape=ColliderShape.Sphere,Radius=Radius,Material=Material};
            List<PhysicsShapeContact>Contacts=[];
            var OverlapCenter=new Logical.Vector3(0,EarthRadius+LogicalScalar.FromRatio(3,1000),-2);
            Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(BallShape,OverlapCenter,LogicalQuaternion.Identity,
                PhysicsLayerMask.FromLayer(0),Contacts).Status);
            Assert.NotEmpty(Contacts);
            foreach(var Contact in Contacts){
                InRange(Abs(Contact.Point.R),0,LogicalScalar.FromRatio(1,100));
                InRange(Abs(Contact.Point.U-EarthRadius),0,LogicalScalar.FromRatio(1,100));
                InRange(Abs(Contact.Point.F+2),0,LogicalScalar.FromRatio(1,100));
                InRange(Contact.SurfaceNormal.U,LogicalScalar.FromRatio(999,1000),LogicalScalar.One);
                InRange(Contact.Penetration,LogicalScalar.FromRatio(1,1000),LogicalScalar.FromRatio(4,1000));
            }
            var InitialVelocity=new Logical.Vector3(0,-512,0);
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Pinball,101,BallShape,
                new RigidBody{Mass=Mass,Ccd=PhysicsCcdMode.ContinuousDynamic,GravityFactor=0,AllowSleep=false},
                Start,LogicalQuaternion.Identity,new(){Linear=InitialVelocity})));
            World.Step(1,256);
            Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
            Assert.Contains(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin&&Event.Second==Pinball&&Event.Impulse>0);
            Assert.True(World.TryGetBodyState(Pinball,out var Ball));
            Assert.True(World.TryGetBodyState(Planet,out var Owner));
            InRange(Ball.Velocity.Linear.U,511,513);
            Assert.True(Ball.Position.U>EarthRadius);
            var Recoil=Owner.Velocity.Linear.U*PlanetMass+Owner.DeferredLinearImpulse.U;
            Assert.True(Recoil<0);
            InRange(Abs(Recoil+Mass*(Ball.Velocity.Linear.U-InitialVelocity.U)),0,LogicalScalar.FromRatio(1,1000));
            var EnergyDifference=Mass*(Ball.Velocity.Linear.LengthSquared-InitialVelocity.LengthSquared)/2;
            InRange(Abs(EnergyDifference),0,1);
            Output.WriteLine($"Logical{LogicalScalar.TotalBits}: cells={Meshes.Length}, contacts={Contacts.Count}, "+
                $"rebound={Ball.Velocity.Linear.U} m/s, recoil={Recoil} N s, pinball energy difference={EnergyDifference} J.");
            Assert.True(Frames.TryTransformRigidMotionRelativeTo(Ball.Position,new(Ball.Velocity.Linear,Ball.Velocity.Angular),
                Earth,Root,OrbitPosition,out _,out _,out var Motion));
            return(Ball,Owner,Motion.Linear);
        }
    }
    [Fact,Trait("Category","Unit")]public void DetailedEarthSurfaceSupportsRaySphereAndImpulseAcrossRigidFrames(){
        const int Depth=14;
        const int Grid=16;
        var Settings=new TerrainSettings(TerrainShape.Sphere,default,6_371_000,Grid,Depth);
        var Cell=TerrainCellMesh.Build(Settings,new(new(2,Depth,8192,8192),0),new Relief());
        var Local=new Runtime.Physics.DeterministicPhysicsWorld();
        var OrbitWorld=new Runtime.Physics.DeterministicPhysicsWorld();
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
        var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(135,10000)};
        var Point=Center+Up*LogicalScalar.FromRatio(1,100);
        var Orbit=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000021");
        var Earth=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000022");
        var Tile=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000023");
        var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
        Graph.Add(Orbit,ReferenceFrameId.Root,FramePose.Identity);
        Graph.Add(Earth,Orbit,FramePose.Identity);
        Graph.Add(Tile,Earth,FramePose.Identity with{Position=Body.Position});
        Assert.True(Graph.TryCommit(1,out _,out var Error),Error.Message);
        // 1 tick = 1 時間。Q32.32 のみ親原点を圧縮し、地球半径と地形寸法は全形式共通にする。
        long 選んだ値13;
        var 定数の条件1=LogicalScalar.TotalBits==64;
        if(定数の条件1){
            選んだ値13=100_000_000;
        }else{
            選んだ値13=149_597_870_700;
        }
        var Axis=LogicalScalar.FromInt64(選んだ値13);
        var Provider=new KeplerFramePoseProvider(Orbit,new(Axis,LogicalScalar.ParseInvariant("0.0167"),
            0,0,0,0,LogicalScalar.ParseInvariant("0.000716784"),2));
        var Limit=LogicalScalar.FromRatio(1,10000);
        LogicalScalar MaxPointDelta=0,MaxDepthDelta=0,MaxNormalDelta=0,MaxVelocityDelta=0;
        PhysicsRay?PreviousRay=null;
        foreach(ulong Tick in new ulong[]{2,8,21}){
            Assert.True(Provider.TryEnqueue(Graph,ReferenceFrameTime.Fixed(Tick),out _,out var OrbitError),OrbitError.Message);
            var SpinAngle=LogicalMath.Pi*LogicalScalar.FromRatio((long)Tick-2,12);
            Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,SpinAngle,out var Spin));
            Graph.SetPose(Earth,FramePose.Identity with{Rotation=Spin});
            Assert.True(Graph.TryCommit(Tick,out var Frames,out Error),Error.Message);
            Assert.True(Frames.TryTransformRigidPoint(default,Tile,ReferenceFrameId.Root,out var FarAnchor,out var Rotation));
            var FarPose=new FramePose(FarAnchor,Rotation,Logical.Vector3.One);
            Assert.Equal(PhysicsUpdateStatus.Success,Local.Upsert(Body with{Position=default}));
            Assert.Equal(PhysicsUpdateStatus.Success,OrbitWorld.Upsert(Body with{Position=FarAnchor,Rotation=Rotation}));
            if(PreviousRay is{}OldRay){
                List<PhysicsRayHit>OldHits=[];
                Assert.Equal(PhysicsQueryStatus.Success,OrbitWorld.Raycast(OldRay,PhysicsLayerMask.All,OldHits).Status);
                Assert.Empty(OldHits);
            }
            Assert.True(FarPose.TryTransformPoint(Center+Up,out var FarRayStart));
            Assert.True(FarPose.TryTransformVector(-Up,out var FarRayDirection));
            PreviousRay=new(FarRayStart,FarRayDirection,2);
            (PhysicsShapeContact Contact,PhysicsRayHit Ray,Logical.Vector3 Velocity)Observe(Runtime.Physics.DeterministicPhysicsWorld World,FramePose Pose){
                Assert.True(Pose.TryTransformPoint(Center+Up,out var Start));
                Assert.True(Pose.TryTransformVector(-Up,out var Down));
                List<PhysicsRayHit>Rays=[];
                Assert.Equal(PhysicsQueryStatus.Success,World.Raycast(new(Start,Down,2),PhysicsLayerMask.All,Rays).Status);
                var Ray=Assert.Single(Rays);
                Assert.Equal(Ground,Ray.Entity);
                InRange(Ray.Distance,LogicalScalar.One-Limit,LogicalScalar.One+Limit);
                Assert.True(Pose.TryTransformPoint(Point,out var BallCenter));
                List<PhysicsShapeContact>Contacts=[];
                Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(Sphere,BallCenter,LogicalQuaternion.Identity,PhysicsLayerMask.All,Contacts).Status);
                var Contact=Assert.Single(Contacts);
                Assert.Equal(Ground,Contact.Entity);
                InRange(Contact.Penetration,LogicalScalar.FromRatio(39,10000),LogicalScalar.FromRatio(41,10000));
                Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,2,Sphere,
                    new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false},BallCenter,LogicalQuaternion.Identity,new PhysicsVelocity{Linear=Down})));
                World.Step(Tick,256);
                Assert.DoesNotContain(World.Events,E=>E.Type==PhysicsEventType.Fault);
                List<PhysicsContactManifold>Manifolds=[];
                Assert.Equal(1,World.CollectContactManifolds(Manifolds));
                Assert.Contains(Assert.Single(Manifolds).Points,P=>P.AccumulatedNormalImpulse>LogicalScalar.Zero);
                Assert.True(World.TryGetBodyState(Ball,out var After));
                Assert.True(World.Remove(Ball));
                return(Contact,Ray,After.Velocity.Linear);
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
