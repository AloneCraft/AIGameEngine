using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Runtime.Simulation;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed partial class DeterministicPhysicsWorld{
    [Fact,Trait("Category","Unit")]public void AContinuousSphereContactKeepsPromotedPrecisionThroughContactRestore(){
        if(!ProfileScalarMath.UsesQ96_96){return;}
        var A=new Entity(1,1);
        var B=new Entity(2,1);
        var Tiny=LogicalScalar.One/LogicalScalar.FromInt64(1L<<40)/LogicalScalar.FromInt64(1L<<40);
        var Trigger=Sphere(A,1,1,default,default)with{
            RigidBody=null,Collider=new Collider{Shape=ColliderShape.Sphere,Radius=1,IsTrigger=true},
        };
        var Half=LogicalScalar.FromRatio(1,2);
        var Radius=LogicalScalar.FromRatio(3,4);
        var Mover=Sphere(B,Radius,1,new(1+Tiny,Half,Half),default);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Restored=new Runtime.Physics.DeterministicPhysicsWorld();
        foreach(var Instance in new[]{World,Restored}){
            Assert.Equal(PhysicsUpdateStatus.Success,Instance.Upsert(Trigger));
            Assert.Equal(PhysicsUpdateStatus.Success,Instance.Upsert(Mover));
        }
        World.Step(1,64);
        List<Runtime.Physics.DeterministicPhysicsWorld.CheckpointContact>Saved=[];
        World.CollectCheckpointContacts(Saved,_=>true);
        var SavedContact=Assert.Single(Saved);
        Assert.True(SavedContact.RetainHighSpherePrecision);
        Assert.True(Restored.CanRestoreCheckpointContact(SavedContact));
        Restored.RestoreCheckpointContact(SavedContact);
        Assert.Equal(SphereContactStatus.Overlapping,Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(
            default,new(1),new(1,Half,Half),new(Radius),out var ExpectedWide));
        foreach(var Instance in new[]{World,Restored}){
            Instance.Commands.SetVelocity(2,1,0,B,new(-Tiny*64,0,0),default);
            Instance.Step(2,64);
            Saved.Clear();
            Instance.CollectCheckpointContacts(Saved,_=>true);
            var Continuous=Assert.Single(Saved);
            Assert.True(Continuous.RetainHighSpherePrecision);
            Assert.Equal(new Logical.Vector3(ExpectedWide.Point.R,ExpectedWide.Point.U,ExpectedWide.Point.F),
                Assert.Single(Assert.Single(Continuous.Patches).Points).Position);
            Instance.Commands.SetVelocity(3,1,0,B,default,default);
            for(ulong Tick=3;Tick<=16;Tick++){Instance.Step(Tick,64);}
            Saved.Clear();
            Instance.CollectCheckpointContacts(Saved,_=>true);
            Assert.True(Assert.Single(Saved).RetainHighSpherePrecision);
            Instance.Commands.SetVelocity(17,1,0,B,new(128,0,0),default);
            Instance.Step(17,64);
            Assert.Contains(Instance.Events,Event=>Event.Type==PhysicsEventType.TriggerEnd);
            Instance.Commands.SetVelocity(18,1,0,B,new(-128,0,0),default);
            Instance.Step(18,64);
            Saved.Clear();
            Instance.CollectCheckpointContacts(Saved,_=>true);
            var Recontact=Assert.Single(Saved);
            Assert.False(Recontact.RetainHighSpherePrecision);
            Assert.NotEqual(new Logical.Vector3(ExpectedWide.Point.R,ExpectedWide.Point.U,ExpectedWide.Point.F),
                Assert.Single(Assert.Single(Recontact.Patches).Points).Position);
        }
    }
    [Fact,Trait("Category","Unit")]public void ContinuousExactSphereContactReturnsToLocalPrecisionAtTheSameTickAfterRestore(){
        if(!ProfileScalarMath.UsesQ96_96){return;}
        var A=new Entity(1,1);
        var B=new Entity(2,1);
        var Tiny=LogicalScalar.One/LogicalScalar.FromInt64(1L<<40)/LogicalScalar.FromInt64(1L<<40);
        var Trigger=Sphere(A,1,1,default,default)with{
            RigidBody=null,Collider=new Collider{Shape=ColliderShape.Sphere,Radius=1,IsTrigger=true},
        };
        var Mover=Sphere(B,1,1,new(1+Tiny,0,0),default);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Restored=new Runtime.Physics.DeterministicPhysicsWorld();
        foreach(var Instance in new[]{World,Restored}){
            Assert.Equal(PhysicsUpdateStatus.Success,Instance.Upsert(Trigger));
            Assert.Equal(PhysicsUpdateStatus.Success,Instance.Upsert(Mover));
        }
        World.Step(1,64);
        List<Runtime.Physics.DeterministicPhysicsWorld.CheckpointContact>Saved=[];
        World.CollectCheckpointContacts(Saved,_=>true);
        var Promoted=Assert.Single(Saved);
        Assert.True(Promoted.RetainHighSpherePrecision);
        Assert.True(Restored.CanRestoreCheckpointContact(Promoted));
        Restored.RestoreCheckpointContact(Promoted);
        ulong?ExpectedDemotionTick=null;
        foreach(var Instance in new[]{World,Restored}){
            Instance.Commands.SetVelocity(2,1,0,B,new(-Tiny*64,0,0),default);
            Instance.Step(2,64);
            Instance.Commands.SetVelocity(3,1,0,B,default,default);
            ulong?DemotionTick=null;
            for(ulong Tick=2;Tick<=17;Tick++){
                if(Tick>2){Instance.Step(Tick,64);}
                Saved.Clear();
                Instance.CollectCheckpointContacts(Saved,_=>true);
                var Contact=Assert.Single(Saved);
                if(Contact.RetainHighSpherePrecision){Assert.Null(DemotionTick);}else{DemotionTick??=Tick;}
                var Point=Assert.Single(Assert.Single(Contact.Patches).Points);
                Assert.Equal(new Logical.Vector3(LogicalScalar.FromRatio(1,2),0,0),Point.Position);
                Assert.Equal(Logical.Vector3.UnitR,Point.Normal);
                Assert.Equal(LogicalScalar.One,Point.Penetration);
                Assert.DoesNotContain(Instance.Events,Event=>Event.Type is PhysicsEventType.TriggerBegin or PhysicsEventType.TriggerEnd);
            }
            Assert.NotNull(DemotionTick);
            ExpectedDemotionTick??=DemotionTick;
            Assert.Equal(ExpectedDemotionTick,DemotionTick);
            Instance.Commands.SetVelocity(18,1,0,B,new(Tiny*64,0,0),default);
            Instance.Step(18,64);
            Saved.Clear();
            Instance.CollectCheckpointContacts(Saved,_=>true);
            Assert.True(Assert.Single(Saved).RetainHighSpherePrecision);
        }
    }
    [Fact,Trait("Category","Unit")]public void DiscreteSphereContactUsesLocalArithmeticOnlyInTheQ96Profile(){
        var UsesQ96=LogicalScalar.TotalBits==192&&LogicalScalar.FractionalBits==96;
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var A=new Entity(1,1);
        var B=new Entity(2,1);
        LogicalScalar Origin;
        if(UsesQ96){
            Origin=LogicalScalar.FromInt64(1L<<60)*1024;
        }else{
            Origin=LogicalScalar.Zero;
        }
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(A,1,1,new(Origin,0,0),default)with{RigidBody=null}));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(B,1,1,new(Origin+1,0,0),default)));
        World.Step(1,64);
        List<PhysicsContactManifold>Contacts=[];
        Assert.Equal(1,World.CollectContactManifolds(Contacts));
        var Contact=Assert.Single(Contacts);
        SphereContactArithmetic?選んだ値;
        if(UsesQ96){
            選んだ値=SphereContactArithmetic.LocalQ64_64;
        }else{
            選んだ値=SphereContactArithmetic.Storage;
        }
        Assert.Equal(選んだ値,Contact.SphereArithmetic);
        Assert.Equal(Logical.Vector3.UnitR,Assert.Single(Contact.Points).Normal);
        Assert.Contains(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
    }
    [Fact,Trait("Category","Unit")]public void MixedPrecisionSpherePairsKeepContactOrderAcrossBatches(){
        if(!ProfileScalarMath.UsesQ96_96){return;}
        const int Groups=44;
        var Far=LogicalScalar.FromInt64(1L<<60)*1024;
        var Tiny=LogicalScalar.One/LogicalScalar.FromInt64(1L<<40)/LogicalScalar.FromInt64(1L<<40);
        var Half=LogicalScalar.FromRatio(1,2);
        var Descriptions=new List<PhysicsBodyDescription>();
        for(int Index=0;Index<Groups*3;Index++){
            var First=new Entity(Index*2+1,1);
            var Second=new Entity(Index*2+2,1);
            var Origin=new Logical.Vector3(Index*8,0,Far);
            Descriptions.Add(Sphere(First,1,1,Origin,default)with{
                RigidBody=null,Collider=new Collider{Shape=ColliderShape.Sphere,Radius=1,IsTrigger=true},
            });
            var Offset=(Index%3)switch{
                0=>Logical.Vector3.UnitR,
                1=>new Logical.Vector3(1+Tiny,Half,Half),
                _=>new Logical.Vector3(2,0,0),
            };
            Descriptions.Add(Sphere(Second,1,1,Origin+Offset,default));
        }
        var Forward=new Runtime.Physics.DeterministicPhysicsWorld();
        var Reverse=new Runtime.Physics.DeterministicPhysicsWorld();
        for(int Index=0;Index<Descriptions.Count;Index++){
            Assert.Equal(PhysicsUpdateStatus.Success,Forward.Upsert(Descriptions[Index]));
            Assert.Equal(PhysicsUpdateStatus.Success,Reverse.Upsert(Descriptions[^(Index+1)]));
        }
        Forward.Step(1,64);
        Reverse.Step(1,64);
        Assert.Equal(Groups*2,Forward.Events.Count);
        Assert.All(Forward.Events,Event=>Assert.Equal(PhysicsEventType.TriggerBegin,Event.Type));
        Assert.Equal(Forward.Events.ToArray(),Reverse.Events.ToArray());
        Assert.Equal(Forward.ComputeStateHash(),Reverse.ComputeStateHash());
        List<Runtime.Physics.DeterministicPhysicsWorld.CheckpointContact>Contacts=[];
        Forward.CollectCheckpointContacts(Contacts,_=>true);
        Assert.Equal(Groups*2,Contacts.Count);
        for(int Index=0;Index<Contacts.Count;Index++){
            var Group=Index/2;
            var Wide=Index%2==1;
            int 前の値=Group*6;
            int 選んだ値;
            if(Wide){
                選んだ値=3;
            }else{
                選んだ値=1;
            }
            Assert.Equal((ulong)(前の値+選んだ値),Contacts[Index].First);
            Assert.Equal(Wide,Contacts[Index].RetainHighSpherePrecision);
        }
        Forward.Step(2,64);
        Reverse.Step(2,64);
        Assert.Empty(Forward.Events);
        Assert.Empty(Reverse.Events);
        Assert.Equal(Forward.ComputeStateHash(),Reverse.ComputeStateHash());
    }
    [Theory,Trait("Category","Unit")][InlineData(0,1)][InlineData(16,1)][InlineData(17,2)][InlineData(64,4)][InlineData(256,8)]public void AdaptiveStepChoosesTheSmallestAllowedPowerOfTwoFromMotion(int Speed,int ExpectedSteps){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Body=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Body,LogicalScalar.FromRatio(1,2),1,
            default,new(Speed,0,0))));
        Assert.Equal(ExpectedSteps,World.StepAdaptive(1,64,1,8));
        Assert.True(World.TryGetBodyState(Body,out var State));
        Assert.Equal(new Logical.Vector3(LogicalScalar.FromRatio(Speed,64),0,0),State.Position);
    }
    [Fact,Trait("Category","Unit")]public void AdaptiveStepUsesTheUpperLimitForAnImpulseScheduledForThisTick(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Body=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Body,1,1,default,default)));
        World.Commands.Impulse(2,1,0,Body,new(64,0,0));
        Assert.Equal(2,World.StepAdaptive(1,64,2,8));
        Assert.Equal(8,World.StepAdaptive(2,64,2,8));
        Assert.True(World.TryGetBodyState(Body,out var State));
        Assert.Equal(new Logical.Vector3(64,0,0),State.Velocity.Linear);
        Assert.Equal(new Logical.Vector3(1,0,0),State.Position);
    }
    [Fact,Trait("Category","Unit")]public void AdaptiveStepIncludesOnlyContinuousForcesScheduledForTheCurrentTick(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Body=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Body,1,1,default,default)));
        World.Commands.Force(2,1,0,Body,new(2048,0,0));
        World.Commands.Force(2,1,1,Body,new(2048,0,0));
        World.Commands.Force(3,1,0,Body,new(8192,0,0));
        Assert.Equal(1,World.StepAdaptive(1,64,1,8));
        Assert.Equal(2,World.StepAdaptive(2,64,1,8));
        Assert.True(World.TryGetBodyState(Body,out var State));
        Assert.Equal(new Logical.Vector3(64,0,0),State.Velocity.Linear);
        Assert.Equal(new Logical.Vector3(LogicalScalar.FromRatio(3,4),0,0),State.Position);
        Assert.Equal(8,World.StepAdaptive(3,64,1,8));
    }
    [Theory,Trait("Category","Unit")][InlineData(64,1)][InlineData(2048,1)][InlineData(2049,2)][InlineData(8192,4)]public void AdaptiveStepEstimatesTheTravelFromACenterOfMassForce(int Force,int Expected){
        var Body=new Entity(1,1);
        var Adaptive=new Runtime.Physics.DeterministicPhysicsWorld();
        var Fixed=new Runtime.Physics.DeterministicPhysicsWorld();
        foreach(var World in new[]{Adaptive,Fixed}){
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Body,1,1,default,default)));
            World.Commands.Force(1,1,0,Body,new(Force,0,0));
        }
        Assert.Equal(Expected,Adaptive.StepAdaptive(1,64,1,8));
        Fixed.Step(1,64,Expected);
        Assert.Equal(Fixed.ComputeStateHash(),Adaptive.ComputeStateHash());
    }
    [Fact,Trait("Category","Unit")]public void AdaptiveStepAccountsForGravityWhenAForceWakesASleepingBody(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Id=new Entity(1,1);
        var Falling=Sphere(Id,LogicalScalar.FromRatio(1,10),1,default,default)with{
            RigidBody=new RigidBody{Mass=1,GravityFactor=1,AllowSleep=true},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Falling));
        World.Commands.Sleep(1,1,0,Id);
        World.Step(1,8);
        Assert.True(World.TryGetBodyState(Id,out var Before));
        Assert.True(Before.IsSleeping);
        World.Commands.Force(2,1,0,Id,default);
        Assert.Equal(4,World.StepAdaptive(2,8,1,8));
        Assert.True(World.TryGetBodyState(Id,out var After));
        Assert.False(After.IsSleeping);
        Assert.True(After.Position.U<Before.Position.U);
    }
    [Theory,Trait("Category","Unit")][InlineData(64,1)][InlineData(2048,2)][InlineData(4096,4)][InlineData(8192,8)]public void AdaptiveStepBoundsTorqueUsingTheSmallestPrincipalInertia(int Torque,int Expected){
        var Id=new Entity(1,1);
        var Description=PhysicsBodyDescription.CreateDynamicBox(Id,default,new(2,1,1),3)with{
            RigidBody=new RigidBody{Mass=3,GravityFactor=0,AllowSleep=false},
        };
        var Adaptive=new Runtime.Physics.DeterministicPhysicsWorld();
        var Fixed=new Runtime.Physics.DeterministicPhysicsWorld();
        foreach(var World in new[]{Adaptive,Fixed}){
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Description));
            World.Commands.Torque(1,1,0,Id,new(0,Torque,0));
        }
        Assert.Equal(Expected,Adaptive.StepAdaptive(1,64,1,8));
        Fixed.Step(1,64,Expected);
        Assert.Equal(Fixed.ComputeStateHash(),Adaptive.ComputeStateHash());
        Assert.True(Adaptive.TryGetBodyState(Id,out var State));
        Assert.True(State.Velocity.Angular.U>0);
    }
    [Fact,Trait("Category","Unit")]public void AdaptiveStepRetainsTheUpperLimitForAForceWithAWorldApplicationPoint(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Id=new Entity(1,1);
        var Description=PhysicsBodyDescription.CreateDynamicBox(Id,default,Logical.Vector3.One,3)with{
            RigidBody=new RigidBody{Mass=3,GravityFactor=0,AllowSleep=false},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Description));
        World.Commands.ForceAtPoint(1,1,0,Id,new(0,1,0),new(1,0,0));
        Assert.Equal(8,World.StepAdaptive(1,64,1,8));
    }
    [Fact,Trait("Category","Unit")]public void AdaptiveStepIncludesFreeFallAndRotation(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Falling=Sphere(new Entity(1,1),LogicalScalar.FromRatio(1,10),1,default,default)
            with{RigidBody=new RigidBody{Mass=1,GravityFactor=1,AllowSleep=false}};
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Falling));
        Assert.Equal(4,World.StepAdaptive(1,8,1,8));
        var SpinningWorld=new Runtime.Physics.DeterministicPhysicsWorld();
        var Spinning=Sphere(new Entity(1,1),1,1,default,default)with{
            Collider=new Collider{Shape=ColliderShape.Box,HalfExtents=new(
                LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2))},
            Velocity=new PhysicsVelocity{Angular=new(0,64,0)},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,SpinningWorld.Upsert(Spinning));
        Assert.Equal(4,SpinningWorld.StepAdaptive(1,64,1,8));
    }
    [Theory,Trait("Category","Unit")][InlineData(false,64,0,8)][InlineData(false,-65,0,8)][InlineData(true,64,0,8)][InlineData(true,64,-64,1)]public void AdaptiveStepUsesTheAssetsDistanceFromTheRotationPivot(bool Compound,int AssetRight,
        int ColliderRight,int ExpectedSteps){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        PhysicsShapeAsset Hull(string Id,int Up)=>PhysicsShapeAsset.CreateConvex(Id,[
            new(AssetRight,Up,0),new(AssetRight+1,Up,0),new(AssetRight,Up+1,0),new(AssetRight,Up,1),
        ]);
        var Primary=Hull("offset-hull",0);
        PhysicsShapeAsset Asset;
        if(Compound){
            Asset=PhysicsShapeAsset.CreateCompound("offset-compound",[Primary,Hull("offset-child",1)]);
        }else{
            Asset=Primary;
        }
        World.Shapes.Add(Asset);
        ColliderShape 選んだ値;
        if(Compound){
            選んだ値=ColliderShape.Compound;
        }else{
            選んだ値=ColliderShape.ConvexAsset;
        }
        var Body=Sphere(new Entity(1,1),1,1,default,default)with{
            Collider=new Collider{
                Shape=選んだ値,
                Asset=Asset.Id,Center=new(ColliderRight,0,0),
            },
            Velocity=new PhysicsVelocity{Angular=new(0,1,0)},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Body));
        Assert.Equal(ExpectedSteps,World.StepAdaptive(1,64,1,8));
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
    }
    [Fact,Trait("Category","Unit")]public void AdaptiveStepCountsTheFirstFallAfterRemovingASleepingBodysSupport(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Support=new Entity(1,1);
        var Body=new Entity(2,1);
        var Radius=LogicalScalar.FromRatio(1,10);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Support,1,1,new(0,-1,0),default)with{RigidBody=null}));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Body,Radius,1,new(0,Radius,0),default)with{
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
    [Fact,Trait("Category","Unit")]public void AdaptiveStepPreservesContinuousCollisionAtTheSelectedInterval(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Wall=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Size=LogicalScalar.FromRatio(1,200);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Wall,1,1,default,default)with{RigidBody=null}));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Ball,Size,1,new(2+Size,0,0),new(-512,0,0))with{
            RigidBody=new RigidBody{Ccd=PhysicsCcdMode.ContinuousStatic,GravityFactor=0,AllowSleep=false},
        }));
        Assert.Equal(8,World.StepAdaptive(1,256,1,8));
        Assert.True(World.TryGetBodyState(Ball,out var State));
        Assert.True(State.Position.R>=1+Size);
        Assert.Equal(new Logical.Vector3(512,0,0),State.Velocity.Linear);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
    }
    [Theory,Trait("Category","Unit")][InlineData(false,true)][InlineData(true,true)][InlineData(true,false)]public void SphereTerrainSweepFindsTheFaceAndEdgeWithoutHittingOutsideTheTriangle(bool OutsideFace,bool ExpectHit){
        Assert.True(LogicalScalar.TrySquareRoot(LogicalScalar.MaxValue,out var Root));
        var Edge=Root/2;
        var Interior=Edge/4;
        var Mesh=PhysicsShapeAsset.CreateStaticTriangleMesh("fast-sweep",[default,new(0,0,Edge),new(Edge,0,0)],[0,1,2]);
        Logical.Vector3 Center;
        if(ExpectHit){
            LogicalScalar 選んだ値3;
            if(OutsideFace){
                選んだ値3=-3;
            }else{
                選んだ値3=Interior;
            }
            LogicalScalar 選んだ値;
            if(OutsideFace){
                選んだ値=132;
            }else{
                選んだ値=133;
            }
            Center=new Logical.Vector3(選んだ値3,選んだ値,Interior);
        }else{
            Center=new Logical.Vector3(Edge-Interior,133,Edge-Interior);
        }
        var Hit=new Runtime.Physics.PhysicsNarrowPhase().TrySweepLinearTerrain(Mesh,Center,new(0,-256,0),5,out var Time,out var Point,out var Normal);
        Assert.Equal(ExpectHit,Hit);
        if(!Hit){return;}
        LogicalScalar 選んだ値2;
        if(OutsideFace){
            選んだ値2=0;
        }else{
            選んだ値2=Interior;
        }
        Assert.Equal(new Logical.Vector3(選んだ値2,0,Interior),Point);
        var Margin=LogicalScalar.FromRatio(1,1_000_000);
        var Half=LogicalScalar.FromRatio(1,2);
        Assert.True(Time>=Half-Margin&&Time<=Half+Margin);
        LogicalScalar ExpectedUp;
        if(OutsideFace){
            ExpectedUp=LogicalScalar.FromRatio(4,5);
        }else{
            ExpectedUp=LogicalScalar.One;
        }
        Assert.True(Normal.U>=ExpectedUp-Margin&&Normal.U<=ExpectedUp+Margin);
        if(OutsideFace){Assert.True(Normal.R<0);}
    }
    [Theory,Trait("Category","Unit")][InlineData(true)][InlineData(false)]public void SphereTerrainSweepUsesTheTriangleInTheWorld(bool ExpectHit){
        const string AssetId="fast-world-sweep";
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        Assert.True(LogicalScalar.TrySquareRoot(LogicalScalar.MaxValue,out var Root));
        var Edge=Root/2;
        var Interior=Edge/4;
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[default,new(0,0,Edge),new(Edge,0,0)],[0,1,2]));
        var Origin=new Logical.Vector3(200,40,-100);
        var Floor=new PhysicsBodyDescription(new Entity(1,1),1,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},
            null,Origin,LogicalQuaternion.Identity,default);
        LogicalScalar Offset;
        if(ExpectHit){
            Offset=Interior;
        }else{
            Offset=Edge-Interior;
        }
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
        }else{
            Assert.Equal(Ball.Position+new Logical.Vector3(0,-256,0),Resolved.Position);
            Assert.Equal(Ball.Velocity.Linear,Resolved.Velocity.Linear);
            Assert.Empty(World.Events);
        }
    }
    [Theory,Trait("Category","Unit")][InlineData(false,1)][InlineData(true,1)][InlineData(false,5)]public void CapsuleTerrainContactProjectsOntoALargeTriangle(bool OutsideEdge,int HeightQuarters){
        const string AssetId="large-triangle-capsule-support";
        Assert.True(LogicalScalar.TrySquareRoot(LogicalScalar.MaxValue,out var Root));
        var Edge=Root/2;
        var Quarter=LogicalScalar.FromRatio(1,4);
        var Interior=Edge/4;
        LogicalScalar 選んだ値3;
        if(OutsideEdge){
            選んだ値3=-Quarter;
        }else{
            選んだ値3=Interior;
        }
        var Center=new Logical.Vector3(選んだ値3,HeightQuarters*Quarter,Interior);
        var Support=PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[default,new(0,0,Edge),new(Edge,0,0)],[0,1,2]);
        var Terrain=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},
            default,LogicalQuaternion.Identity,Support);
        var Shape=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Capsule,Radius=2*Quarter,HalfHeight=1},
            Center,LogicalQuaternion.Identity,null);
        var Narrow=new Runtime.Physics.PhysicsNarrowPhase();
        LogicalScalar 選んだ値4;
        if(OutsideEdge){
            選んだ値4=0;
        }else{
            選んだ値4=Interior;
        }
        var Point=new Logical.Vector3(選んだ値4,0,Interior);
        LogicalScalar 選んだ値5;
        if(OutsideEdge||HeightQuarters>4){
            選んだ値5=Quarter;
        }else{
            選んだ値5=5*Quarter;
        }
        var Depth=選んだ値5+Runtime.Physics.PhysicsNarrowPhase.TriangleHalfThickness;
        Assert.True(Narrow.TryCreateContact(Shape,Terrain,out var Contact));
        Assert.Equal(Point,Contact.GetPosition(0));
        Assert.Equal(Logical.Vector3.UnitU,Contact.SurfaceNormal);
        Logical.Vector3 選んだ値6;
        if(OutsideEdge){
            選んだ値6=Logical.Vector3.UnitR;
        }else{
            選んだ値6=-Logical.Vector3.UnitU;
        }
        Assert.Equal(選んだ値6,Contact.Normal);
        Assert.Equal(Depth,Contact.Penetration);
        List<PhysicsContactCandidate>Queried=[];
        Assert.Equal(1,Narrow.CollectMeshContacts(Shape,Terrain,Queried));
        Assert.Equal(Point,Assert.Single(Queried).Position);
    }
    [Theory,Trait("Category","Unit")][InlineData(1,1,1)][InlineData(-1,1,1)][InlineData(-1,-1,1)][InlineData(1,1,0)]public void SphereTerrainContactProjectsOntoALargeTriangle(int Right,int Forward,int Height){
        const string AssetId="large-triangle-support";
        Assert.True(LogicalScalar.TrySquareRoot(LogicalScalar.MaxValue,out var Root));
        var Edge=Root/2;
        var Quarter=LogicalScalar.FromRatio(1,4);
        var Interior=Edge/4;
        LogicalScalar 選んだ値7;
        if(Right>0){
            選んだ値7=Interior;
        }else{
            選んだ値7=-Quarter;
        }
        LogicalScalar 前の値2=Height*Quarter;
        LogicalScalar 選んだ値2;
        if(Forward>0){
            選んだ値2=Interior;
        }else{
            選んだ値2=-Quarter;
        }
        var Center=new Logical.Vector3(選んだ値7,前の値2,選んだ値2);
        var Support=PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[default,new(0,0,Edge),new(Edge,0,0)],[0,1,2]);
        var Terrain=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},
            default,LogicalQuaternion.Identity,Support);
        var Ball=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Sphere,Radius=1},Center,LogicalQuaternion.Identity,null);
        var Narrow=new Runtime.Physics.PhysicsNarrowPhase();
        Assert.True(Narrow.TryCreateContact(Ball,Terrain,out var Contact));
        LogicalScalar 選んだ値8;
        if(Right>0){
            選んだ値8=Interior;
        }else{
            選んだ値8=0;
        }
        LogicalScalar 選んだ値4;
        if(Forward>0){
            選んだ値4=Interior;
        }else{
            選んだ値4=0;
        }
        Assert.Equal(new Logical.Vector3(選んだ値8,0,選んだ値4),Contact.GetPosition(0));
        Assert.Equal(Logical.Vector3.UnitU,Contact.SurfaceNormal);
        bool 選んだ真偽値9か;
        if(Height==0){
            選んだ真偽値9か=Contact.Normal.U>0;
        }else{
            選んだ真偽値9か=Contact.Normal.U<0;
        }
        Assert.True(選んだ真偽値9か);
        List<PhysicsContactCandidate>Queried=[];
        Assert.Equal(1,Narrow.CollectMeshContacts(Ball,Terrain,Queried));
        Assert.Equal(Contact.GetPosition(0),Assert.Single(Queried).Position);
    }
    [Fact,Trait("Category","Unit")]public void SphereTerrainContactResolvesInTheWorldWhenTheRadiusSquaredOverflows(){
        const string AssetId="giant-sphere-support";
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
    [Fact,Trait("Category","Unit")]public void SphereTerrainFaceUsesExactLocalPrecisionAtALargeWorldOrigin(){
        if(!ProfileScalarMath.UsesQ96_96){return;}
        const string AssetId="local-precision-sphere-terrain";
        var Origin=LogicalScalar.FromInt64(1L<<60)*1024;
        var Support=PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[default,new(0,0,4),new(4,0,0)],[0,1,2]);
        var Terrain=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},
            new(Origin,0,0),LogicalQuaternion.Identity,Support);
        var Quarter=LogicalScalar.FromRatio(1,4);
        var Ball=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Sphere,Radius=1},
            new(Origin+1,Quarter,1),LogicalQuaternion.Identity,null);
        var Narrow=new Runtime.Physics.PhysicsNarrowPhase();
        Assert.True(Narrow.TryCreateContact(Ball,Terrain,out var Contact));
        Assert.Equal(SphereContactArithmetic.LocalQ64_64,Contact.SphereArithmetic);
        Assert.Equal(new Logical.Vector3(Origin+1,0,1),Contact.Position);
        Assert.Equal(-Logical.Vector3.UnitU,Contact.Normal);
        Assert.Equal(Logical.Vector3.UnitU,Contact.SurfaceNormal);
        Assert.Equal(1+Runtime.Physics.PhysicsNarrowPhase.TriangleHalfThickness-Quarter,Contact.Penetration);
        Assert.True(Narrow.TryCreateContact(Terrain,Ball,out var Reversed));
        Assert.Equal(Contact.SphereArithmetic,Reversed.SphereArithmetic);
        Assert.Equal(Contact.Position,Reversed.Position);
        Assert.Equal(-Contact.Normal,Reversed.Normal);
        List<PhysicsContactCandidate>Queried=[];
        Assert.Equal(1,Narrow.CollectMeshContacts(Ball,Terrain,Queried));
        Assert.Equal(Contact.SphereArithmetic,Assert.Single(Queried).SphereArithmetic);
    }
    [Fact,Trait("Category","Unit")]public void SphereTerrainContactKeepsTheDistanceWhenItsSquareRoundsToZero(){
        const string AssetId="microscopic-sphere-support";
        Assert.True(ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.One,out var Quantum));
        var Support=PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[new(-2,0,-2),new(-2,0,2),new(2,0,-2)],[0,1,2]);
        var Terrain=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},
            default,LogicalQuaternion.Identity,Support);
        var Ball=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Sphere,Radius=8*Quantum},
            new(-1,Quantum,-1),LogicalQuaternion.Identity,null);
        var Narrow=new Runtime.Physics.PhysicsNarrowPhase();
        List<PhysicsContactCandidate>Queried=[];
        Assert.True(Narrow.TryCreateContact(Ball,Terrain,out var Contact));
        Assert.Equal(new Logical.Vector3(-1,0,-1),Contact.GetPosition(0));
        Assert.Equal(7*Quantum+Runtime.Physics.PhysicsNarrowPhase.TriangleHalfThickness,Contact.Penetration);
        Assert.Equal(SphereContactArithmetic.WideFixed,Contact.SphereArithmetic);
        Assert.Equal(-Logical.Vector3.UnitU,Contact.Normal);
        Assert.Equal(Logical.Vector3.UnitU,Contact.SurfaceNormal);
        Assert.Equal(1,Narrow.CollectMeshContacts(Ball,Terrain,Queried));
        Assert.Equal(Contact.Penetration,Assert.Single(Queried).Penetration);
    }
    [Fact,Trait("Category","Unit")]public void SphereBoxContactWorksWhenTheRadiusSquaredExceedsLogicalRange(){
        var Radius=LogicalScalar.MaxValue/8;
        var Origin=Radius/2;
        var Box=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Box,HalfExtents=Logical.Vector3.One},
            new(Origin,0,0),LogicalQuaternion.Identity,null);
        var Sphere=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Sphere,Radius=Radius},
            new(Origin+Radius,0,0),LogicalQuaternion.Identity,null);
        var Narrow=new Runtime.Physics.PhysicsNarrowPhase();
        Assert.False(LogicalScalar.TryMultiply(Radius,Radius,out _));
        Assert.True(Narrow.TryCreateContact(Sphere,Box,out var Contact));
        Assert.Equal(SphereContactArithmetic.WideFixed,Contact.SphereArithmetic);
        Assert.Equal(LogicalScalar.One,Contact.Penetration);
        Assert.Equal(new Logical.Vector3(Origin+1,0,0),Contact.GetPosition(0));
        Assert.Equal(-Logical.Vector3.UnitR,Contact.Normal);
        Assert.True(Narrow.TryCreateContact(Box,Sphere,out var Reversed));
        Assert.Equal(Contact.Penetration,Reversed.Penetration);
        Assert.Equal(-Contact.Normal,Reversed.Normal);
        Assert.False(Narrow.TryCreateContact(Sphere with{Position=new(Origin+Radius+2,0,0)},Box,out _));
    }
    [Fact,Trait("Category","Unit")]public void SphereBoxFaceUsesExactLocalPrecisionAtALargeWorldOrigin(){
        if(!ProfileScalarMath.UsesQ96_96){return;}
        var Origin=LogicalScalar.FromInt64(1L<<60)*1024;
        var Box=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Box,HalfExtents=Logical.Vector3.One},
            new(Origin,0,0),LogicalQuaternion.Identity,null);
        var Sphere=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Sphere,Radius=1},
            new(Origin+LogicalScalar.FromRatio(3,2),0,0),LogicalQuaternion.Identity,null);
        var Narrow=new Runtime.Physics.PhysicsNarrowPhase();
        Assert.True(Narrow.TryCreateContact(Sphere,Box,out var Contact));
        Assert.Equal(SphereContactArithmetic.LocalQ64_64,Contact.SphereArithmetic);
        Assert.Equal(new Logical.Vector3(Origin+1,0,0),Contact.Position);
        Assert.Equal(-Logical.Vector3.UnitR,Contact.Normal);
        Assert.Equal(LogicalScalar.FromRatio(1,2),Contact.Penetration);
        Assert.True(Narrow.TryCreateContact(Box,Sphere,out var Reversed));
        Assert.Equal(Contact.SphereArithmetic,Reversed.SphereArithmetic);
        Assert.Equal(Contact.Position,Reversed.Position);
        Assert.Equal(-Contact.Normal,Reversed.Normal);
        Assert.False(Narrow.TryCreateContact(Sphere with{Position=new(Origin+2,0,0)},Box,out _));
        var Quarter=LogicalScalar.FromRatio(1,4);
        Assert.True(Narrow.TryCreateContact(Sphere with{Position=new(Origin+1+Quarter,1+Quarter,0)},Box,out var Edge));
        Assert.Equal(SphereContactArithmetic.Storage,Edge.SphereArithmetic);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(
            PhysicsBodyDescription.CreateStaticBox(new(1,1),Box.Position,Box.Collider.HalfExtents)));
        var Mover=new PhysicsBodyDescription(new(2,1),2,Sphere.Collider,new RigidBody{GravityFactor=0,AllowSleep=false},
            Sphere.Position,LogicalQuaternion.Identity,default);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Mover));
        World.Step(1,64);
        List<PhysicsContactManifold>Contacts=[];
        World.CollectContactManifolds(Contacts);
        Assert.Equal(SphereContactArithmetic.LocalQ64_64,Assert.Single(Contacts).SphereArithmetic);
    }
    [Fact,Trait("Category","Unit")]public void SphereBoxKeepsTheStoragePrecisionNormalWhenAnEdgeDistanceIsExactLocally(){
        if(!ProfileScalarMath.UsesQ96_96){return;}
        var Origin=LogicalScalar.FromInt64(1L<<60)*1024;
        var Box=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Box,HalfExtents=Logical.Vector3.One},
            new(Origin,0,0),LogicalQuaternion.Identity,null);
        var Sphere=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Sphere,Radius=6},
            new(Origin+4,5,0),LogicalQuaternion.Identity,null);
        var Narrow=new Runtime.Physics.PhysicsNarrowPhase();
        Assert.True(Narrow.TryCreateContact(Sphere,Box,out var Contact));
        Assert.Equal(SphereContactArithmetic.LocalQ64_64,Contact.SphereArithmetic);
        Assert.Equal(new Logical.Vector3(-3,-4,0)/5,Contact.Normal);
        Assert.Equal(new Logical.Vector3(Origin+1,1,0),Contact.Position);
        Assert.Equal(LogicalScalar.One,Contact.Penetration);
        Assert.False(Narrow.TryCreateContact(Sphere with{Collider=Sphere.Collider with{Radius=5}},Box,out _));
    }
    [Fact,Trait("Category","Unit")]public void SphereBoxContactDistinguishesMicroscopicOverlapFromAGrazingCorner(){
        Assert.True(ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.One,out var Quantum));
        var Radius=Quantum*8;
        var Box=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Box,HalfExtents=Logical.Vector3.One},
            default,LogicalQuaternion.Identity,null);
        var Sphere=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Sphere,Radius=Radius},
            new(1+6*Quantum,0,0),LogicalQuaternion.Identity,null);
        var Narrow=new Runtime.Physics.PhysicsNarrowPhase();
        Assert.True(Narrow.TryCreateContact(Sphere,Box,out var Contact));
        Assert.Equal(SphereContactArithmetic.WideFixed,Contact.SphereArithmetic);
        Assert.Equal(2*Quantum,Contact.Penetration);
        Assert.Equal(-Logical.Vector3.UnitR,Contact.Normal);
        Assert.False(Narrow.TryCreateContact(Sphere with{Position=new(1+Radius,1+Quantum,0)},Box,out _));
    }
    [Fact,Trait("Category","Unit")]public void SphereBoxContactPushesADynamicBoxOffAGiantStaticSphere(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Radius=LogicalScalar.MaxValue/8;
        var SphereId=new Entity(1,1);
        var BoxId=new Entity(2,1);
        var Ground=Sphere(SphereId,Radius,1,default,default)with{RigidBody=null};
        var Box=PhysicsBodyDescription.CreateDynamicBox(BoxId,new(Radius,0,0),Logical.Vector3.One,1)with{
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
    [Fact,Trait("Category","Unit")]public void SynchronizationReplacesOnlyOlderGenerationsInTheSameSlot(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Old=new Entity(4,1);
        var Replacement=new Entity(4,2);
        var Description=PhysicsBodyDescription.CreateDynamicBox(Old,default,Logical.Vector3.One,1)with{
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
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
    [Fact,Trait("Category","Unit")]public void UnchangedStaticMeshSynchronizationDoesNotAllocate(){
        const string AssetId="unchanged-floor";
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[new(-2,0,-2),new(2,0,-2),new(0,0,2)],[0,1,2]));
        var Description=new PhysicsBodyDescription(new Entity(1,1),1,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},
            null,default,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Synchronize(Description));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Synchronize(Description));
        var Before=GC.GetAllocatedBytesForCurrentThread();
        var Status=PhysicsUpdateStatus.Success;
        for(var Index=0;Index<256&&Status==PhysicsUpdateStatus.Success;Index++){
            Status=World.Synchronize(Description);
        }
        var Allocated=GC.GetAllocatedBytesForCurrentThread()-Before;
        Assert.Equal(PhysicsUpdateStatus.Success,Status);
        Assert.Equal(0L,Allocated);
        var Changed=Description.Collider;
        Changed.Material.Friction=LogicalScalar.FromRatio(1,4);
        Changed.Layer=new PhysicsLayer(1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Synchronize(Description with{Collider=Changed}));
        Assert.True(World.TryGetMaterial(Description.Entity,out var Material));
        Assert.Equal(Changed.Material.Friction,Material.Friction);
        List<PhysicsShapeContact>Contacts=[];
        var Query=new Collider{Shape=ColliderShape.Sphere,Radius=1};
        var QueryPosition=new Logical.Vector3(0,LogicalScalar.FromRatio(1,2),0);
        Assert.Equal(new PhysicsQueryResult(PhysicsQueryStatus.Success,0),World.CollectContacts(Query,QueryPosition,LogicalQuaternion.Identity,PhysicsLayerMask.FromLayer(0),Contacts));
        Assert.Equal(new PhysicsQueryResult(PhysicsQueryStatus.Success,1),World.CollectContacts(Query,QueryPosition,LogicalQuaternion.Identity,PhysicsLayerMask.FromLayer(1),Contacts));
        World.Shapes.Remove(AssetId);
        Assert.Equal(PhysicsUpdateStatus.InvalidShape,World.Synchronize(Description with{Collider=Changed}));
    }
#endif
    [Fact,Trait("Category","Unit")]public void StaticMeshContactQueriesTrackPoseAndLayerChanges(){
        const string AssetId="mesh-floor";
        var Floor=PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[new(-2,0,-2),new(2,0,-2),new(0,0,2)],[0,1,2]);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        World.Shapes.Add(Floor);
        var Body=new PhysicsBodyDescription(new Entity(1,1),1,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId},
            null,default,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Body));
        var Half=LogicalScalar.FromRatio(1,2);
        var Query=new Collider{Shape=ColliderShape.Capsule,Radius=Half,HalfHeight=Half*Half};
        var Center=new Logical.Vector3(0,Half,0);
        List<PhysicsShapeContact>Contacts=[];
        PhysicsShapeContact[]Read(PhysicsLayerMask Mask){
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
    [Fact,Trait("Category","Unit")]public void RepeatedSubstepContactEventsReencodeToTheSameCacheBytes(){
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
        List<PhysicsCacheFrame>Frames=[];
        Assert.True(PhysicsCacheSerializer.TryRead(Baked,Identity,Frames,out var Error),Error);
        Assert.Equal(Events.Length,Assert.Single(Frames).Events.Count);
        using var Replayed=new MemoryStream();
        PhysicsCacheSerializer.Write(Replayed,Identity,Frames);
        Assert.Equal(Baked.ToArray(),Replayed.ToArray());
    }
    [Fact,Trait("Category","Unit")]public void SubstepsIntegrateContinuousForceAndApplyTheImpulseOnce(){
        var One=LogicalScalar.One;
        var Moving=Sphere(new Entity(1,1),One,One,default,default);
        var Resting=Sphere(new Entity(2,1),One,One,new(8,0,0),default)with{
            RigidBody=new RigidBody{Mass=One,GravityFactor=LogicalScalar.Zero,AllowSleep=true},
        };
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
    [Fact,Trait("Category","Unit")]public void TriggerCrossingDuringSubstepsKeepsBothEventsOnTheOuterTick(){
        var One=LogicalScalar.One;
        var Trigger=Sphere(new Entity(1,1),One,One,default,default)with{
            Collider=new Collider{Shape=ColliderShape.Sphere,Radius=One,IsTrigger=true},RigidBody=null,
        };
        var Radius=LogicalScalar.FromRatio(1,4);
        var Moving=Sphere(new Entity(2,1),Radius,One,new(-3,Radius,0),new(384,0,0));
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Trigger));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Moving));
        World.Step(1,64,4);
        Assert.Collection(World.Events,
            Event=>{Assert.Equal(1UL,Event.Tick);Assert.Equal(PhysicsEventType.TriggerBegin,Event.Type);},
            Event=>{Assert.Equal(1UL,Event.Tick);Assert.Equal(PhysicsEventType.TriggerEnd,Event.Type);});
        Assert.True(World.TryGetBodyState(Moving.Entity,out var State));
        Assert.Equal(new Logical.Vector3(3,Radius,0),State.Position);
    }
    [Fact,Trait("Category","Unit")]public void PhysicsStepUsesTheConfiguredTickRateForForcesAndDisplacement(){
        const int TickRate=120;
        var Delta=LogicalScalar.FromRatio(1,TickRate);
        var One=LogicalScalar.One;
        var Moving=Sphere(new Entity(1,1),One,One,default,new(12,0,0));
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Moving));
        World.Commands.Force(1,1,0,Moving.Entity,new(0,120,0));
        World.Step(1,TickRate);
        Assert.True(World.TryGetBodyState(Moving.Entity,out var State));
        var ExpectedVelocity=Moving.Velocity.Linear+new Logical.Vector3(0,120,0)*Delta;
        Assert.Equal(ExpectedVelocity,State.Velocity.Linear);
        Assert.Equal(ExpectedVelocity*Delta,State.Position);
    }
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void IndependentStacksOnTheSameSupportMatchSerialResolution(bool KinematicSupport){
        var Frame=ReferenceFrameId.Root;
        using var SerialRegistry=new Runtime.Physics.PhysicsDomainRegistry(Id=>Id==Frame);
        var Serial=SerialRegistry.Get(Frame).MutableWorld;
        SerialRegistry.ConfigureContactWorkers(1);
        using var ScheduledRegistry=new Runtime.Physics.PhysicsDomainRegistry(Id=>Id==Frame);
        ScheduledRegistry.ConfigureContactWorkers(4);
        var Scheduled=ScheduledRegistry.Get(Frame).MutableWorld;
        var FloorId=new Entity(1,1);
        var One=LogicalScalar.One;
        RigidBody?選んだ値2;
        if(KinematicSupport){
            選んだ値2=new RigidBody{Mass=One,MotionType=PhysicsMotionType.Kinematic};
        }else{
            選んだ値2=null;
        }
        Logical.Vector3 床の速度=default;
        if(KinematicSupport){
            床の速度=Logical.Vector3.UnitF;
        }
        var Floor=Sphere(FloorId,One,One,new(0,-1,0),default)with{
            Collider=new Collider{Shape=ColliderShape.Box,HalfExtents=new(200,1,4)},
            RigidBody=選んだ値2,
            Velocity=new PhysicsVelocity{Linear=床の速度},
        };
        List<PhysicsBodyDescription>Bodies=[Floor];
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
            if(Tick==1){
                Assert.Equal(StackCount*2,Serial.Events.Count(Event=>Event.Type==PhysicsEventType.ContactBegin));
                Assert.Equal(new ContactSolveExecution(StackCount*2,null,1),Serial.LastContactSolve);
                Assert.Equal(new ContactSolveExecution(StackCount*2,StackCount,4),Scheduled.LastContactSolve);
                Assert.True(Scheduled.LastContactSolve!.Value.UsedParallelDispatch);
            }
            Assert.Equal(Serial.Events.ToArray(),Scheduled.Events.ToArray());
            foreach(var Body in Bodies){
                Assert.True(Serial.TryGetBodyState(Body.Entity,out var Expected));
                Assert.True(Scheduled.TryGetBodyState(Body.Entity,out var Actual));
                Assert.Equal(Expected,Actual);
            }
        }
    }
    [Theory,Trait("Category","Unit")][InlineData(false,false,60)][InlineData(true,false,60)][InlineData(false,true,60)][InlineData(false,false,90)]public void OpposingSpheresExchangeMomentumWithoutCrossingBetweenTicks(bool ReverseIds,bool AddLaterObstacle,int TickRate){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        int 選んだ値10;
        if(ReverseIds){
            選んだ値10=2;
        }else{
            選んだ値10=1;
        }
        var LeftId=new Entity(選んだ値10,1);
        int 選んだ値11;
        if(ReverseIds){
            選んだ値11=1;
        }else{
            選んだ値11=2;
        }
        var RightId=new Entity(選んだ値11,1);
        var WallId=new Entity(3,1);
        var One=LogicalScalar.One;
        var Left=Sphere(LeftId,One,One,new(-4,0,0),new(360,0,0));
        Left=Left with{RigidBody=new RigidBody{Mass=One,GravityFactor=LogicalScalar.Zero,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic}};
        var Right=Sphere(RightId,One,One,new(4,0,0),new(-360,0,0));
        Right=Right with{Collider=Right.Collider with{Layer=new PhysicsLayer(1)}};
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Left));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Right));
        if(AddLaterObstacle){
            var Wall=Sphere(WallId,LogicalScalar.FromRatio(1,10),One,new(LogicalScalar.FromRatio(28,10),0,0),default)with{RigidBody=null};
            Wall=Wall with{Collider=Wall.Collider with{CollidesWith=PhysicsLayerMask.FromLayer(0)}};
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Wall));
        }
        World.Step(1,TickRate);
        Assert.True(World.TryGetBodyState(LeftId,out var LeftState));
        Assert.True(World.TryGetBodyState(RightId,out var RightState));
        Assert.True(LeftState.Position.R<RightState.Position.R);
        Assert.Equal(Right.Velocity.Linear,LeftState.Velocity.Linear);
        Assert.Equal(Left.Velocity.Linear,RightState.Velocity.Linear);
        LogicalScalar Delta;
        if(TickRate==60){
            Delta=LogicalScalar.FromSingle(1f/60f);
        }else{
            Delta=LogicalScalar.FromRatio(1,TickRate);
        }
        var HalfTickTravel=LogicalScalar.FromInt64(360)*Delta-LogicalScalar.FromInt64(3);
        var Expected=One+HalfTickTravel;
        var PositionTolerance=LogicalScalar.FromRatio(1,10000);
        AssertNear(LeftState.Position.R,-Expected,PositionTolerance);
        AssertNear(RightState.Position.R,Expected,PositionTolerance);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.DoesNotContain(World.Events,Event=>Event.First==WallId||Event.Second==WallId);
    }
    [Fact,Trait("Category","Unit")]public void ASecondImpactCanBeFoundOutsideTheOriginalSweptBounds(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var One=LogicalScalar.One;
        var Zero=LogicalScalar.Zero;
        var First=Sphere(new Entity(1,1),One,One,new(-4,0,0),new(480,0,0))with{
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
    [Fact,Trait("Category","Unit")]public void SphereCcdUsesTheCurvedSurfaceInsteadOfTheBoundsFace(){
        long 選んだ値12;
        var 定数の条件11=LogicalScalar.TotalBits==64;
        if(定数の条件11){
            選んだ値12=10_000;
        }else{
            選んだ値12=6_371_000;
        }
        var Radius=LogicalScalar.FromInt64(選んだ値12);
        var Zero=LogicalScalar.Zero;
        var One=LogicalScalar.One;
        var Small=LogicalScalar.FromRatio(5,1000);
        var Planet=new Entity(1,1);
        var Projectile=new Entity(2,1);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Fixed=Sphere(Planet,Radius,One,default,default)with{RigidBody=null};
        var Start=new Logical.Vector3(Radius*LogicalScalar.FromRatio(4,5),Radius*LogicalScalar.FromRatio(3,5)+One,Zero);
        var Moving=Sphere(Projectile,Small,One,Start,-Logical.Vector3.UnitU*LogicalScalar.FromInt64(120))with{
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
    [Theory,Trait("Category","Unit")][InlineData(6_371_000,100)][InlineData(6_371_000,1_000)][InlineData(6_371_000,1_000_000)][InlineData(6_371_000,1_000_000_000)][InlineData(695_700_000,100)]public void LargeSphereSweepStopsOnTheScaleOfTheProjectile(long TargetRadiusMeters,long DiameterDenominator){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Planet=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Radius=LogicalScalar.FromInt64(TargetRadiusMeters);
        long 選んだ値13;
        var 定数の条件10=LogicalScalar.TotalBits==64;
        if(定数の条件10){
            選んだ値13=100_000_000;
        }else{
            選んだ値13=149_597_870_700;
        }
        var Origin=LogicalScalar.FromInt64(選んだ値13);
        var Small=LogicalScalar.FromRatio(1,DiameterDenominator*2);
        var Target=Sphere(Planet,Radius,1,new(Origin,0,0),default)with{RigidBody=null};
        var Moving=Sphere(Ball,Small,1,new(Origin+Radius+Small+1,0,0),new(-512,0,0))with{
            RigidBody=new RigidBody{Ccd=PhysicsCcdMode.ContinuousStatic,GravityFactor=0,AllowSleep=false},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Target));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Moving));
        World.Step(1,256);
        Assert.DoesNotContain(World.Events,E=>E.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(Ball,out var After));
        Assert.Equal(new Logical.Vector3(512,0,0),After.Velocity.Linear);
        AssertNear(After.Position.R-Origin-Radius,Small,Small/16);
        List<PhysicsContactManifold>Contacts=[];
        Assert.Equal(1,World.CollectContactManifolds(Contacts));
        var Point=Assert.Single(Assert.Single(Contacts).Points);
        Assert.Equal(Origin+Radius,Point.Position.R);
        Assert.Equal(Logical.Vector3.UnitR,Point.Normal);
    }
    [Theory,Trait("Category","Unit")][InlineData(ColliderShape.Sphere)][InlineData(ColliderShape.StaticTriangleMesh)][InlineData(ColliderShape.Box)]public void StaticImpactCanRedirectASphereIntoADynamicBodyInTheSameTick(ColliderShape Shape){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Ball=new Entity(1,1);
        var Target=new Entity(2,1);
        var Wall=new Entity(3,1);
        var Static=Sphere(Wall,1,1,new(5,0,0),default)with{RigidBody=null};
        if(Shape==ColliderShape.StaticTriangleMesh){
            const string Asset="ccd-rebound-wall";
            World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(Asset,
                [new(0,-8,-8),new(0,8,-8),new(0,-8,8),new(0,8,8)],[0,1,2,1,3,2]));
            Static=Static with{Position=new(4,0,0),Collider=Static.Collider with{Shape=ColliderShape.StaticTriangleMesh,Asset=Asset}};
        }else if(Shape==ColliderShape.Box){
            var Half=LogicalScalar.FromRatio(1,2);
            Static=Static with{Rotation=new(Half,Half,Half,Half),
                Collider=Static.Collider with{Shape=ColliderShape.Box,HalfExtents=new(8,8,1)}};
        }
        var Shot=Sphere(Ball,1,1,new(2,0,0),new(1024,0,0))with{
            RigidBody=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic}
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Shot));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Target,1,3,new(-1,0,0),default)));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Static));
        World.Step(1,256);
        Assert.True(World.TryGetBodyState(Ball,out var FinalBall));
        Assert.True(World.TryGetBodyState(Target,out var FinalTarget));
        var Tolerance=LogicalScalar.FromRatio(1,1000);
        LogicalScalar Thickness;
        if(Shape==ColliderShape.StaticTriangleMesh){
            Thickness=Runtime.Physics.PhysicsNarrowPhase.TriangleHalfThickness;
        }else{
            Thickness=LogicalScalar.Zero;
        }
        AssertNear(FinalBall.Velocity.Linear.R,512,Tolerance);
        AssertNear(FinalTarget.Velocity.Linear.R,-512,Tolerance);
        AssertNear(FinalBall.Position.R,LogicalScalar.FromRatio(3,2)+Thickness,Tolerance);
    }
    [Theory,Trait("Category","Unit")][InlineData(PhysicsCcdMode.ContinuousStatic)][InlineData(PhysicsCcdMode.ContinuousDynamic)]public void SweptSpherePassesTheEmptyCornerOfAStaticBox(PhysicsCcdMode Mode){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Ball=new Entity(1,1);
        var Height=LogicalScalar.FromRatio(9,5);
        var Shot=Sphere(Ball,1,1,new(-4,Height,Height),new(2048,0,0))with{
            RigidBody=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=Mode}
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Shot));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(new Entity(2,1),2,
            new Collider{Shape=ColliderShape.Box,HalfExtents=new(1,1,1)},null,default,LogicalQuaternion.Identity,default)));
        World.Step(1,256);
        Assert.True(World.TryGetBodyState(Ball,out var State));
        Assert.Equal(new Logical.Vector3(4,Height,Height),State.Position);
        Assert.Equal(Shot.Velocity.Linear,State.Velocity.Linear);
    }
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void SweptSphereReflectsFromTheNormalOfAStaticBoxEdgeOrCorner(bool Corner){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Ball=new Entity(1,1);
        Logical.Vector3 Normal;
        if(Corner){
            Normal=new Logical.Vector3(LogicalScalar.FromRatio(-2,3),LogicalScalar.FromRatio(2,3),LogicalScalar.FromRatio(1,3));
        }else{
            Normal=new(LogicalScalar.FromRatio(-4,5),LogicalScalar.FromRatio(3,5),0);
        }
        LogicalScalar 前の値3=1+Normal.U;
        LogicalScalar 選んだ値5;
        if(Corner){
            選んだ値5=1+Normal.F;
        }else{
            選んだ値5=0;
        }
        var Start=new Logical.Vector3(-4,前の値3,選んだ値5);
        var Shot=Sphere(Ball,1,1,Start,new(1024,0,0))with{
            RigidBody=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic}
        };
        Shot=Shot with{Collider=Shot.Collider with{Material=new PhysicsMaterial{Restitution=1,Friction=0}}};
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Shot));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(new Entity(2,1),2,
            new Collider{Shape=ColliderShape.Box,HalfExtents=new(1,1,1),Material=Shot.Collider.Material},
            null,default,LogicalQuaternion.Identity,default)));
        World.Step(1,256);
        Assert.True(World.TryGetBodyState(Ball,out var State));
        var Incoming=Shot.Velocity.Linear;
        var Expected=Incoming-Normal*(2*Logical.Vector3.Dot(Incoming,Normal));
        var Tolerance=LogicalScalar.FromRatio(1,1000);
        AssertNear(State.Velocity.Linear.R,Expected.R,Tolerance);
        AssertNear(State.Velocity.Linear.U,Expected.U,Tolerance);
        AssertNear(State.Velocity.Linear.F,Expected.F,Tolerance);
    }
    [Fact,Trait("Category","Unit")]public void DynamicSphereCanHitTheSameBodyAgainAfterAnInterveningImpact(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Ball=new Entity(1,1);
        var Left=new Entity(2,1);
        var Right=new Entity(3,1);
        var Shot=Sphere(Ball,1,1,new(2,0,0),new(4096,0,0))with{
            RigidBody=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic}
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Shot));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Left,1,7,new(-1,0,0),default)));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Right,1,7,new(5,0,0),default)));
        World.Step(1,256);
        var Epsilon=LogicalScalar.FromRatio(1,1000);
        Assert.True(World.TryGetBodyState(Ball,out var FinalBall));
        Assert.True(World.TryGetBodyState(Left,out var FinalLeft));
        Assert.True(World.TryGetBodyState(Right,out var FinalRight));
        AssertNear(FinalBall.Velocity.Linear.R,64,Epsilon);
        AssertNear(FinalBall.Position.R,LogicalScalar.FromRatio(375,64),Epsilon);
        AssertNear(FinalLeft.Velocity.Linear.R,-768,Epsilon);
        AssertNear(FinalRight.Velocity.Linear.R,1344,Epsilon);
        AssertNear(FinalBall.Velocity.Linear.R+7*(FinalLeft.Velocity.Linear.R+FinalRight.Velocity.Linear.R),4096,Epsilon);
    }
    [Theory,Trait("Category","Unit")][InlineData(6_371_000,100,"0.0041",64,false)][InlineData(6_371_000,1_000,"0.0000041",64,false)][InlineData(6_371_000,1_000_000,"0.0000000000000041",128,false)][InlineData(6_371_000,1_000_000,"0.0000000000000041",128,true)][InlineData(6_371_000,1_000_000_000,"0.0000000000000000000000041",192,false)][InlineData(6_371_000,1_000_000_000,"0.0000000000000000000000041",192,true)][InlineData(695_700_000,100,"0.0041",64,false)]public void LargeSphereCcdConservesTheLinearRecoilAtItsStorageResolution(long TargetRadiusMeters,
        long DiameterDenominator,string BallMassKg,int MinimumMassBits,bool InitiallyOverlapping){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Planet=new Entity(1,1);
        var Ball=new Entity(2,1);
        var Radius=LogicalScalar.FromInt64(TargetRadiusMeters);
        long 選んだ値14;
        var 定数の条件9=LogicalScalar.TotalBits==64;
        if(定数の条件9){
            選んだ値14=100_000_000;
        }else{
            選んだ値14=149_597_870_700;
        }
        var Origin=LogicalScalar.FromInt64(選んだ値14);
        var BallMass=LogicalScalar.ParseInvariant(BallMassKg);
        Assert.Equal(LogicalScalar.TotalBits>=MinimumMassBits,BallMass>LogicalScalar.Zero);
        if(BallMass.IsZero){return;}
        var Mass=GiantMass();
        var Small=LogicalScalar.FromRatio(1,DiameterDenominator*2);
        LogicalScalar InitialGap;
        if(InitiallyOverlapping){
            InitialGap=-Small/2;
        }else{
            InitialGap=LogicalScalar.FromRatio(1,32);
        }
        var Target=Sphere(Planet,Radius,Mass,new(Origin,0,0),default);
        var Moving=Sphere(Ball,Small,BallMass,new(Origin+Radius+Small+InitialGap,0,0),new(-12,0,0))with{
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
        Assert.True(Event.Impulse>LogicalScalar.Zero);
        var Error=TargetAfter.Velocity.Linear.R*Mass+TargetAfter.DeferredLinearImpulse.R+Event.Impulse;
        AssertNear(Error,0,LogicalScalar.Zero);
        Assert.Equal(default,TargetAfter.Velocity.Angular);
        List<PhysicsContactManifold>Manifolds=[];
        Assert.Equal(1,World.CollectContactManifolds(Manifolds));
        var Contact=Assert.Single(Assert.Single(Manifolds).Points);
        Assert.Equal(new Logical.Vector3(Origin+Radius,0,0),Contact.Position);
        Assert.Equal(Logical.Vector3.UnitR,Contact.Normal);
        LogicalScalar 選んだ値15;
        if(InitiallyOverlapping){
            選んだ値15=-InitialGap;
        }else{
            選んだ値15=LogicalScalar.Zero;
        }
        Assert.Equal(選んだ値15,Contact.Penetration);
    }
    //原点、1 km、地球半径、地球・月間距離、1 AU、1 光年、10 万光年、観測可能な宇宙の半径の規模
    [Theory,Trait("Category","Unit")][InlineData("0",64)][InlineData("1000",64)][InlineData("6371000",64)][InlineData("384400000",64)][InlineData("149597870700",128)][InlineData("9460730472580800",128)][InlineData("946073047258080000000",192)][InlineData("440000000000000000000000000",192)]public void DynamicEarthCcdIsInvariantAtEveryRepresentableOrigin(string DistanceMeters,int MinimumBits){
        var Fits=LogicalScalar.TryParseInvariant(DistanceMeters,out var Distance);
        Assert.Equal(LogicalScalar.TotalBits>=MinimumBits,Fits);
        if(!Fits){return;}
        var Local=Impact(default);
        foreach(var Offset in new Logical.Vector3[]{new(Distance,0,0),new(0,-Distance,0),new(0,0,Distance)}){
            var Distant=Impact(Offset);
            Assert.Equal(Local.Ball.Position,Distant.Ball.Position-Offset);
            Assert.Equal(Local.Planet.Position,Distant.Planet.Position-Offset);
            Assert.Equal(Local.Point.Position,Distant.Point.Position-Offset);
            Assert.Equal(Local.Point.Normal,Distant.Point.Normal);
            Assert.Equal(Local.Point.Penetration,Distant.Point.Penetration);
            Assert.Equal(Local.Ball.Velocity,Distant.Ball.Velocity);
            Assert.Equal(Local.Planet.Velocity,Distant.Planet.Velocity);
            Assert.Equal(Local.Planet.DeferredLinearImpulse,Distant.Planet.DeferredLinearImpulse);
            Assert.Equal(Local.Event.Impulse,Distant.Event.Impulse);
        }
        static(PhysicsBodyState Ball,PhysicsBodyState Planet,PhysicsContactPoint Point,PhysicsEvent Event)
            Impact(Logical.Vector3 Origin){
            var World=new Runtime.Physics.DeterministicPhysicsWorld();
            var Planet=new Entity(1,1);
            var Ball=new Entity(2,1);
            var Radius=LogicalScalar.FromInt64(6_371_000);
            var Small=LogicalScalar.FromRatio(1,200);
            var Mass=GiantMass();
            var BallMass=LogicalScalar.FromRatio(41,10_000);
            var InitialVelocity=new Logical.Vector3(-12,0,0);
            var Start=Origin+new Logical.Vector3(Radius+Small+LogicalScalar.FromRatio(1,32),0,0);
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Planet,Radius,Mass,Origin,default)));
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Ball,Small,BallMass,Start,InitialVelocity)with{
                RigidBody=new RigidBody{Mass=BallMass,Ccd=PhysicsCcdMode.ContinuousDynamic,GravityFactor=0,AllowSleep=false},
            }));
            World.Step(1,256);
            Assert.DoesNotContain(World.Events,Item=>Item.Type==PhysicsEventType.Fault);
            Assert.True(World.TryGetBodyState(Ball,out var BallAfter));
            Assert.True(World.TryGetBodyState(Planet,out var PlanetAfter));
            Assert.True(BallAfter.Velocity.Linear.R>11);
            var Contact=Assert.Single(World.Events,Item=>Item.Type==PhysicsEventType.ContactBegin);
            Assert.Equal(-Contact.Impulse,PlanetAfter.Velocity.Linear.R*Mass+PlanetAfter.DeferredLinearImpulse.R);
            List<PhysicsContactManifold>Manifolds=[];
            Assert.Equal(1,World.CollectContactManifolds(Manifolds));
            var Point=Assert.Single(Assert.Single(Manifolds).Points);
            Assert.Equal(Logical.Vector3.UnitR,Point.Normal);
            return(BallAfter,PlanetAfter,Point,Contact);
        }
    }
    [Fact,Trait("Category","Unit")]public void SphereCcdDoesNotStopAtAnEmptyCornerOfTheBounds(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Radius=LogicalScalar.FromInt64(100);
        var One=LogicalScalar.One;
        var Start=new Logical.Vector3(99,101,0);
        var Projectile=new Entity(2,1);
        var Target=Sphere(new Entity(1,1),Radius,One,default,default)with{RigidBody=null};
        var Moving=Sphere(Projectile,LogicalScalar.FromRatio(5,1000),One,Start,new(0,-120,0))with{
            RigidBody=new RigidBody{Mass=One,GravityFactor=LogicalScalar.Zero,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousStatic},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Target));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Moving));
        World.Step(1);
        Assert.True(World.TryGetBodyState(Projectile,out var State));
        Assert.Equal(Start+Moving.Velocity.Linear*LogicalScalar.FromSingle(1f/60f),State.Position);
        Assert.Equal(Moving.Velocity,State.Velocity);
    }
    [Theory,Trait("Category","Unit")][InlineData(PhysicsCcdMode.ContinuousStatic,true,0,false,false,0,0,true)][InlineData(PhysicsCcdMode.ContinuousDynamic,true,0,false,false,0,0,true)][InlineData(PhysicsCcdMode.ContinuousStatic,false,0,false,false,0,0,false)][InlineData(PhysicsCcdMode.ContinuousDynamic,false,0,false,false,0,0,false)][InlineData(PhysicsCcdMode.ContinuousStatic,true,64,false,false,0,0,true)][InlineData(PhysicsCcdMode.ContinuousDynamic,false,64,false,false,0,0,false)][InlineData(PhysicsCcdMode.ContinuousStatic,true,0,true,false,0,0,false)][InlineData(PhysicsCcdMode.ContinuousStatic,true,0,false,true,0,0,true)][InlineData(PhysicsCcdMode.ContinuousDynamic,true,64,false,true,0,3,true)][InlineData(PhysicsCcdMode.ContinuousStatic,true,0,false,true,3,3,true)][InlineData(PhysicsCcdMode.ContinuousDynamic,true,0,false,true,4,4,false)][InlineData(PhysicsCcdMode.ContinuousStatic,false,0,false,true,0,0,false)][InlineData(PhysicsCcdMode.ContinuousStatic,true,0,true,true,0,0,false)]public void OffsetSphereCcdSweepsTheRotationalArc(PhysicsCcdMode Mode,bool InArc,int Speed,bool Trigger,
        bool Box,int UpEighths,int ForwardEighths,bool ExpectedImpact){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Radius=LogicalScalar.FromRatio(1,4);
        var Pivot=new Logical.Vector3(100,0,0);
        var Spin=new Logical.Vector3(0,0,LogicalScalar.ParseInvariant("804.2477193189871"));
        var Body=Sphere(new Entity(2,1),Radius,1,Pivot,default)with{
            Collider=new Collider{Shape=ColliderShape.Sphere,Radius=Radius,Center=new(2,0,0),
                Material=new PhysicsMaterial{Restitution=1,Friction=0}},
            RigidBody=new RigidBody{Mass=1,Ccd=Mode,GravityFactor=0,AllowSleep=false},
            Velocity=new PhysicsVelocity{Linear=new(Speed,0,0),Angular=Spin},
        };
        Entity 前の値4=new Entity(1,1);
        LogicalScalar 前の値5=LogicalScalar.FromRatio(Speed,512);
        LogicalScalar 選んだ値6;
        if(InArc){
            選んだ値6=2;
        }else{
            選んだ値6=-2;
        }
        var Target=Sphere(前の値4,Radius,1,Pivot+new Logical.Vector3(前の値5,
            選んだ値6+LogicalScalar.FromRatio(UpEighths,8),LogicalScalar.FromRatio(ForwardEighths,8)),default)
            with{RigidBody=null};
        if(Box){Target=Target with{Collider=Target.Collider with{Shape=ColliderShape.Box,HalfExtents=new(Radius,Radius,Radius)}};}
        if(Trigger){Target=Target with{Collider=Target.Collider with{IsTrigger=true}};}
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Target));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Body));
        World.Step(1,256);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(Body.Entity,out var After));
        if(ExpectedImpact){
            Assert.True(Assert.Single(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin).Impulse>0);
            Assert.NotEqual(Body.Velocity.Linear,After.Velocity.Linear);
            Assert.NotEqual(Spin,After.Velocity.Angular);
        }else{
            Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin);
            Assert.Equal(Pivot+new Logical.Vector3(LogicalScalar.FromRatio(Speed,256),0,0),After.Position);
            Assert.Equal(Body.Velocity,After.Velocity);
        }
    }
    [Theory,Trait("Category","Unit")][InlineData(PhysicsCcdMode.ContinuousStatic,0,false,true)][InlineData(PhysicsCcdMode.ContinuousDynamic,0,false,true)][InlineData(PhysicsCcdMode.ContinuousDynamic,4,false,false)][InlineData(PhysicsCcdMode.ContinuousStatic,0,true,false)]public void OffsetSphereCcdSweepsTheRotationalArcAgainstTriangleMesh(PhysicsCcdMode Mode,int Forward,bool Trigger,bool ExpectHit){
        const string AssetId="rotational-sweep";
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(AssetId,[new(0,0,-2),new(3,0,-2),new(3,0,2)],[0,1,2]));
        var Origin=new Logical.Vector3(100,20,-10);
        var Floor=new PhysicsBodyDescription(new Entity(1,1),1,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=AssetId,IsTrigger=Trigger},
            null,Origin+new Logical.Vector3(0,LogicalScalar.FromRatio(3,2),0),LogicalQuaternion.Identity,default);
        var Radius=LogicalScalar.FromRatio(1,4);
        var Spin=new Logical.Vector3(0,0,LogicalScalar.ParseInvariant("804.2477193189871"));
        var Ball=Sphere(new Entity(2,1),Radius,1,Origin+new Logical.Vector3(0,0,Forward),default)with{
            Collider=new Collider{Shape=ColliderShape.Sphere,Radius=Radius,Center=new(2,0,0)},
            RigidBody=new RigidBody{Mass=1,Ccd=Mode,GravityFactor=0,AllowSleep=false},
            Velocity=new PhysicsVelocity{Angular=Spin},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Floor));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Ball));
        World.Step(1,256);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(Ball.Entity,out var After));
        if(ExpectHit){
            Assert.True(Assert.Single(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin).Impulse>0);
            Assert.True(After.Velocity.Linear.U<0);
            Assert.NotEqual(Spin,After.Velocity.Angular);
        }else{
            Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin);
            Assert.Equal(Ball.Position,After.Position);
            Assert.Equal(Ball.Velocity,After.Velocity);
        }
    }
    [Fact,Trait("Category","Unit")]public void OffsetSphereCcdChecksTheRestOfAnArcAfterSeparatingFromTheSurface(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Radius=LogicalScalar.FromRatio(1,4);
        var Spin=new Logical.Vector3(0,0,LogicalScalar.ParseInvariant("1608.4954386379741"));
        var Body=Sphere(new Entity(2,1),Radius,1,default,default)with{
            Collider=new Collider{Shape=ColliderShape.Sphere,Radius=Radius,Center=new(2,0,0),
                Material=new PhysicsMaterial{Restitution=1,Friction=0}},
            RigidBody=new RigidBody{Mass=1,Ccd=PhysicsCcdMode.ContinuousStatic,GravityFactor=0,AllowSleep=false},
            Velocity=new PhysicsVelocity{Angular=Spin},
        };
        var Target=Sphere(new Entity(1,1),Radius,1,new(2,LogicalScalar.FromRatio(-1,2),0),default)with{RigidBody=null};
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Target));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Body));
        World.Step(1,256);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(Assert.Single(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin).Impulse>0);
    }
    [Theory,Trait("Category","Unit")][InlineData(false,true)][InlineData(true,true)][InlineData(true,false)]public void DynamicSphereCcdDetectsContactBetweenRotatingOffsetColliders(bool BothRotate,bool InArc){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Radius=LogicalScalar.FromRatio(1,4);
        var Spin=new Logical.Vector3(0,0,LogicalScalar.ParseInvariant("804.2477193189871"));
        var First=Sphere(new Entity(1,1),Radius,1,new(100,0,0),default);
        Entity 前の値6=new Entity(2,1);
        int 選んだ値7;
        if(InArc){
            選んだ値7=1;
        }else{
            選んだ値7=-1;
        }
        int 選んだ値2;
        if(BothRotate){
            選んだ値2=4;
        }else{
            選んだ値2=2;
        }
        var Second=Sphere(前の値6,Radius,1,new(100,選んだ値7*選んだ値2,0),default);
        First=First with{Collider=First.Collider with{Center=new(2,0,0)},
            RigidBody=First.RigidBody!.Value with{Ccd=PhysicsCcdMode.ContinuousDynamic},Velocity=new(){Angular=Spin}};
        if(BothRotate){Second=Second with{Collider=Second.Collider with{Center=new(2,0,0)},Velocity=new(){Angular=-Spin}};}
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(First));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Second));
        World.Step(1,256);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(First.Entity,out var A));
        Assert.True(World.TryGetBodyState(Second.Entity,out var B));
        if(InArc){
            Assert.True(Assert.Single(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin).Impulse>0);
            Assert.NotEqual(default,A.Velocity.Linear);
            Assert.Equal(default,A.Velocity.Linear+B.Velocity.Linear+A.DeferredLinearImpulse+B.DeferredLinearImpulse);
            Assert.NotEqual(Spin,A.Velocity.Angular);
        }else{
            Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin);
            Assert.Equal(First.Velocity,A.Velocity);
            Assert.Equal(Second.Velocity,B.Velocity);
        }
    }
    [Theory,Trait("Category","Unit")][InlineData(false,false,false)][InlineData(true,false,false)][InlineData(true,true,false)][InlineData(false,false,true)][InlineData(true,true,true)]public void EarthSphereSweepKeepsMotionOnAGrazingMissOrATrueTangent(bool DynamicTarget,bool MovingTarget,bool Tangent){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Planet=new Entity(1,1);
        var Ball=new Entity(2,1);
        var EarthRadius=LogicalScalar.FromInt64(6_371_000);
        var BallRadius=LogicalScalar.FromRatio(1,200);
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits));
        long 選んだ値16;
        var 定数の条件8=LogicalScalar.TotalBits==64;
        if(定数の条件8){
            選んだ値16=100_000_000;
        }else{
            選んだ値16=149_597_870_700;
        }
        var Origin=LogicalScalar.FromInt64(選んだ値16);
        LogicalScalar 前の値7=Origin-2;
        LogicalScalar 前の値8=EarthRadius+BallRadius;
        LogicalScalar 選んだ値8;
        if(Tangent){
            選んだ値8=LogicalScalar.Zero;
        }else{
            選んだ値8=Quantum;
        }
        var Start=new Logical.Vector3(前の値7,前の値8,選んだ値8);
        int TargetSpeed;
        if(MovingTarget){
            TargetSpeed=256;
        }else{
            TargetSpeed=0;
        }
        var Target=Sphere(Planet,EarthRadius,GiantMass(),new(Origin,0,0),new(TargetSpeed,0,0));
        if(!DynamicTarget){Target=Target with{RigidBody=null};}
        PhysicsCcdMode 選んだ値3;
        if(DynamicTarget){
            選んだ値3=PhysicsCcdMode.ContinuousDynamic;
        }else{
            選んだ値3=PhysicsCcdMode.ContinuousStatic;
        }
        var Projectile=Sphere(Ball,BallRadius,1,Start,new(1024+TargetSpeed,0,0))with{
            RigidBody=new RigidBody{Ccd=選んだ値3,GravityFactor=0,AllowSleep=false},
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Target));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Projectile));
        World.Step(1,256);
        Assert.True(World.TryGetBodyState(Ball,out var After));
        LogicalScalar 選んだ値17;
        if(MovingTarget){
            選んだ値17=5;
        }else{
            選んだ値17=4;
        }
        Assert.Equal(Start+new Logical.Vector3(選んだ値17,0,0),After.Position);
        Assert.Equal(Projectile.Velocity.Linear,After.Velocity.Linear);
        Assert.Empty(World.Events);
    }
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void EarthSphereSweepDetectsATangentAndANearbyHit(bool Tangent){
        var Earth=LogicalScalar.FromInt64(6_371_000);
        var Ball=LogicalScalar.FromRatio(1,200);
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits));
        LogicalScalar 前の値9=Earth+Ball;
        LogicalScalar 選んだ値9;
        if(Tangent){
            選んだ値9=LogicalScalar.Zero;
        }else{
            選んだ値9=Quantum;
        }
        var Height=前の値9-選んだ値9;
        var Ray=new PhysicsRay(new(-2,Height,0),Logical.Vector3.UnitR,4);
        Assert.True(Runtime.Physics.PhysicsNarrowPhase.TrySweepSphere(Ray,new(4,0,0),Ball,default,Earth,out var Distance,out var Normal,out var ExactTangent));
        Assert.Equal(Tangent,ExactTangent);
        if(Tangent){
            Assert.Equal(LogicalScalar.FromInt64(2),Distance);
            Assert.Equal(Logical.Vector3.UnitU,Normal);
        }else{
            Assert.True(Distance>1&&Distance<2);
            Assert.True(Normal.R<LogicalScalar.Zero);
        }
    }
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void EarthSphereSweepTestsTheExactSegmentEndpoint(bool TouchesAtTheEnd){
        var Earth=LogicalScalar.FromInt64(6_371_000);
        var Ball=LogicalScalar.FromRatio(1,200);
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits));
        LogicalScalar 前の値10=-Earth-Ball-2;
        LogicalScalar 選んだ値10;
        if(TouchesAtTheEnd){
            選んだ値10=LogicalScalar.Zero;
        }else{
            選んだ値10=Quantum;
        }
        var Ray=new PhysicsRay(new(前の値10,選んだ値10,0),Logical.Vector3.UnitR,2);
        Assert.Equal(TouchesAtTheEnd,Runtime.Physics.PhysicsNarrowPhase.TrySweepSphere(Ray,new(2,0,0),Ball,default,Earth,out var Distance,out var Normal,out var Tangent));
        Assert.False(Tangent);
        if(TouchesAtTheEnd){
            Assert.Equal(LogicalScalar.FromInt64(2),Distance);
            Assert.Equal(-Logical.Vector3.UnitR,Normal);
        }
    }
    [Theory,Trait("Category","Unit")][InlineData(1)][InlineData(1000)]public void ObliqueSphereSweepFindsTheSameContactAtMeterAndMillimeterScales(int Divisor){
        var Scale=LogicalScalar.FromRatio(1,Divisor);
        var Delta=new Logical.Vector3(4*Scale,0,0);
        var Ray=new PhysicsRay(new(-2*Scale,Scale*LogicalScalar.FromRatio(3,5),0),Logical.Vector3.UnitR,Delta.R);
        Assert.True(Runtime.Physics.PhysicsNarrowPhase.TrySweepSphere(Ray,Delta,Scale/4,default,Scale-Scale/4,
            out var Distance,out var Normal,out var Tangent));
        Assert.False(Tangent);
        AssertNear(Distance,Scale*LogicalScalar.FromRatio(6,5),LogicalScalar.FromRatio(1,10_000_000));
        AssertNear(Normal.R,LogicalScalar.FromRatio(-4,5),LogicalScalar.FromRatio(1,100_000));
        AssertNear(Normal.U,LogicalScalar.FromRatio(3,5),LogicalScalar.FromRatio(1,100_000));
    }
    [Theory,Trait("Category","Unit")][InlineData(4,480)][InlineData(50_000,6_000_000)]public void SphereCcdDetectsAContactEvenWhenBothTickEndpointsAreOutside(int StartDistance,int Speed){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var One=LogicalScalar.One;
        var Zero=LogicalScalar.Zero;
        var Projectile=new Entity(2,1);
        var Target=Sphere(new Entity(1,1),One,One,default,default)with{RigidBody=null};
        var Moving=Sphere(Projectile,LogicalScalar.FromRatio(5,1000),One,
            new(LogicalScalar.FromInt64(-StartDistance),Zero,Zero),new(LogicalScalar.FromInt64(Speed),Zero,Zero))with{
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
    [Fact,Trait("Category","Unit")]public void CapsuleAccumulatesTransverseTorqueWhileItsLongAxisAlreadyResponds(){
        var BodyId=new Entity(1,1);
        var Zero=LogicalScalar.Zero;
        var Two=LogicalScalar.FromInt64(2);
        var Description=Sphere(BodyId,Two,GiantMass(),default,default)with{
            Collider=new Collider{Shape=ColliderShape.Capsule,Radius=Two,HalfHeight=LogicalScalar.FromInt64(8)},
        };
        var Strength=LogicalScalar.ParseInvariant(LogicalScalar.TotalBits switch{64=>"0.06",128=>"0.00132",_=>"0.018"});
        var Torque=new Logical.Vector3(Strength,Strength,Zero);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Description));
        World.Commands.Torque(1,1,0,BodyId,Torque);
        World.Step(1);
        Assert.True(World.TryGetBodyState(BodyId,out var State));
        Assert.Equal(Zero,State.Velocity.Angular.R);
        Assert.True(State.Velocity.Angular.U>Zero);
        Assert.Equal(Strength*LogicalScalar.FromSingle(1f/60f),State.DeferredAngularImpulse.R);
        using var Cache=new MemoryStream();
        var Identity=new SimulationCacheIdentity("physics",LogicalScalar.TotalBits.ToString(),60,"capsule",PhysicsCacheSerializer.SchemaVersion);
        PhysicsCacheSerializer.Write(Cache,Identity,[new PhysicsCacheFrame(1,[State],[])]);
        Cache.Position=0;
        List<PhysicsCacheFrame>Frames=[];
        Assert.True(PhysicsCacheSerializer.TryRead(Cache,Identity,Frames,out var Error),Error);
        var Restored=new Runtime.Physics.DeterministicPhysicsWorld();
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
    [Theory,Trait("Category","Unit")][InlineData(ColliderShape.Box)][InlineData(ColliderShape.Capsule)]public void PrincipalAxisTorqueKeepsRemainderAfterChangingAngularVelocity(ColliderShape Shape){
        var BodyId=new Entity(1,1);
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits));
        var Box=Shape==ColliderShape.Box;
        LogicalScalar Mass;
        if(Box){
            Mass=3;
        }else{
            Mass=10;
        }
        Collider 選んだ値4;
        if(Box){
            選んだ値4=new Collider{Shape=Shape,HalfExtents=new(1,2,3)};
        }else{
            選んだ値4=new Collider{Shape=Shape,Radius=1,HalfHeight=1};
        }
        var Body=Sphere(BodyId,1,Mass,default,default)with{
            Collider=選んだ値4,
        };
        var CylinderMass=Mass*2/(2+LogicalScalar.FromSingle(4f/3f));
        LogicalScalar Inertia;
        if(Box){
            Inertia=Mass*LogicalScalar.FromRatio(1,3)*10;
        }else{
            Inertia=CylinderMass/2+LogicalScalar.FromSingle(0.4f)*(Mass-CylinderMass);
        }
        LogicalScalar 選んだ値18;
        if(Box){
            選んだ値18=15;
        }else{
            選んだ値18=6;
        }
        var Impulse=選んだ値18*Quantum;
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Body));
        World.Commands.Torque(1,1,0,BodyId,Logical.Vector3.UnitU*Impulse);
        World.Step(1,1);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(BodyId,out var State));
        Assert.True(State.Velocity.Angular.U>LogicalScalar.Zero);
        Assert.NotEqual(LogicalScalar.Zero,State.DeferredAngularImpulse.U);
        Assert.Equal(Impulse,State.Velocity.Angular.U*Inertia+State.DeferredAngularImpulse.U);
    }
    [Fact,Trait("Category","Unit")]public void RotatedBoxKeepsTheAxisThatRoundsToZeroWhileAnotherAxisMoves(){
        var BodyId=new Entity(1,1);
        var Zero=LogicalScalar.Zero;
        Assert.True(LogicalScalar.TrySquareRoot(LogicalScalar.FromRatio(1,2),out var HalfRoot));
        var Box=Sphere(BodyId,LogicalScalar.One,GiantMass(),default,default)with{
            Collider=new Collider{Shape=ColliderShape.Box,HalfExtents=new(2,4,8)},
            Rotation=new LogicalQuaternion(Zero,Zero,HalfRoot,HalfRoot),
        };
        var Weak=LogicalScalar.ParseInvariant(LogicalScalar.TotalBits switch{64=>"0.06",128=>"0.00132",_=>"0.018"});
        var Torque=new Logical.Vector3(Weak*LogicalScalar.FromInt64(20),Weak,Zero);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
            }else{
                Assert.True(State.Velocity.Angular.U>Zero);
            }
        }
    }
    [Fact,Trait("Category","Unit")]public void RotatedBoxAccumulatesWorldTorqueAgainstItsLocalMomentOfInertia(){
        var BodyId=new Entity(1,1);
        var Zero=LogicalScalar.Zero;
        var One=LogicalScalar.One;
        Assert.True(LogicalScalar.TrySquareRoot(LogicalScalar.FromRatio(1,2),out var HalfRoot));
        var Box=Sphere(BodyId,One,GiantMass(),default,default)with{
            Collider=new Collider{Shape=ColliderShape.Box,HalfExtents=new(2,4,8)},
        };
        var RotatedBox=Box with{Rotation=new LogicalQuaternion(Zero,Zero,HalfRoot,HalfRoot)};
        var Torque=Logical.Vector3.UnitU*LogicalScalar.ParseInvariant(LogicalScalar.TotalBits switch{
            64=>"0.06",128=>"0.00132",_=>"0.018",
        });
        var Aligned=new Runtime.Physics.DeterministicPhysicsWorld();
        var Rotated=new Runtime.Physics.DeterministicPhysicsWorld();
        var Restored=new Runtime.Physics.DeterministicPhysicsWorld();
        var Turned=new Runtime.Physics.DeterministicPhysicsWorld();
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
        List<PhysicsCacheFrame>Frames=[];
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
    [Fact,Trait("Category","Unit")]public void SubQuantumRecoilFromAContactRemainsInTheWorld(){
        long 選んだ値19;
        var 定数の条件7=LogicalScalar.TotalBits==64;
        if(定数の条件7){
            選んだ値19=10_000;
        }else{
            選んだ値19=6_371_000;
        }
        var Radius=LogicalScalar.FromInt64(選んだ値19);
        long 選んだ値20;
        var 定数の条件6=LogicalScalar.TotalBits==128;
        if(定数の条件6){
            選んだ値20=10_000_000;
        }else{
            選んだ値20=1_000_000;
        }
        var ProjectileMass=LogicalScalar.FromRatio(1,選んだ値20);
        var Speed=LogicalScalar.FromInt64(10);
        var Start=Radius+LogicalScalar.FromRatio(3,1000)+Speed*LogicalScalar.FromSingle(1f/60f);
        var Planet=new Entity(1,1);
        var Projectile=new Entity(2,1);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
    [Fact,Trait("Category","Unit")]public void DiscreteSphereContactAccountsForTheImpulseOnBothBodies(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var First=new Entity(1,1);
        var Second=new Entity(2,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(First,1,3,default,new(1,0,0))));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Second,1,7,new(2,0,0),default)));
        World.Step(1);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        var Contact=Assert.Single(World.Events,Event=>Event.Type==PhysicsEventType.ContactBegin);
        Assert.True(Contact.Impulse>LogicalScalar.Zero);
        Assert.True(World.TryGetBodyState(First,out var Left));
        Assert.True(World.TryGetBodyState(Second,out var Right));
        Assert.True(Left.Velocity.Linear.R<LogicalScalar.One);
        Assert.True(Right.Velocity.Linear.R>LogicalScalar.Zero);
        Assert.Equal(-Contact.Impulse,(Left.Velocity.Linear.R-1)*3+Left.DeferredLinearImpulse.R);
        Assert.Equal(Contact.Impulse,Right.Velocity.Linear.R*7+Right.DeferredLinearImpulse.R);
    }
    [Fact,Trait("Category","Unit")]public void ExplicitImpulseKeepsItsRemainderAfterARepresentableSpeedChange(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Ball=new Entity(1,1);
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits));
        var Impulse=5*Quantum;
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Ball,1,3,default,default)));
        World.Commands.Impulse(1,1,0,Ball,new(Impulse,0,0));
        World.Step(1);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(Ball,out var State));
        Assert.True(State.Velocity.Linear.R>LogicalScalar.Zero);
        Assert.NotEqual(LogicalScalar.Zero,State.DeferredLinearImpulse.R);
        Assert.Equal(Impulse,State.Velocity.Linear.R*3+State.DeferredLinearImpulse.R);
    }
    [Fact,Trait("Category","Unit")]public void CachedSubQuantumImpulseResumesAccumulatingAndExplicitVelocityClearsIt(){
        var Mass=GiantMass();
        var BodyId=new Entity(1,1);
        var Description=Sphere(BodyId,LogicalScalar.One,Mass,default,default);
        long 選んだ値21;
        var 定数の条件5=LogicalScalar.TotalBits==128;
        if(定数の条件5){
            選んだ値21=1_000_000;
        }else{
            選んだ値21=100_000;
        }
        var Impulse=LogicalScalar.FromRatio(1,選んだ値21);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
        List<PhysicsCacheFrame>Frames=[];
        Assert.True(PhysicsCacheSerializer.TryRead(Cache,Identity,Frames,out var Error),Error);
        using var PreviousSchema=new MemoryStream();
        SimulationCacheHeader.Write(PreviousSchema,Identity with{SchemaVersion=5});
        PreviousSchema.Position=0;
        Assert.False(PhysicsCacheSerializer.TryRead(PreviousSchema,Identity,Frames,out _));
        Assert.Single(Frames);
        var Restored=new Runtime.Physics.DeterministicPhysicsWorld();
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
    [Fact,Trait("Category","Unit")]public void CachedAngularImpulseFromTorqueEventuallyChangesAngularVelocity(){
        long 選んだ値22;
        var 定数の条件4=LogicalScalar.TotalBits==64;
        if(定数の条件4){
            選んだ値22=10_000;
        }else{
            選んだ値22=6_371_000;
        }
        var Radius=LogicalScalar.FromInt64(選んだ値22);
        var Torque=LogicalScalar.FromInt64(LogicalScalar.TotalBits switch{
            192=>12_000_000_000L,
            128=>1_000_000_000L,
            _=>60_000L,
        });
        var BodyId=new Entity(1,1);
        var Description=Sphere(BodyId,Radius,GiantMass(),default,default);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
        List<PhysicsCacheFrame>Frames=[];
        Assert.True(PhysicsCacheSerializer.TryRead(Cache,Identity,Frames,out var Error),Error);
        var Restored=new Runtime.Physics.DeterministicPhysicsWorld();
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
    [Fact,Trait("Category","Unit")]public void GiantDynamicSphereKeepsItsReactionAfterAHeadOnCollision(){
        long 選んだ値23;
        var 定数の条件3=LogicalScalar.TotalBits==64;
        if(定数の条件3){
            選んだ値23=10_000;
        }else{
            選んだ値23=6_371_000;
        }
        var Radius=LogicalScalar.FromInt64(選んだ値23);
        var Mass=GiantMass();
        var SmallMass=LogicalScalar.FromRatio(41,10_000);
        var Speed=LogicalScalar.FromInt64(10);
        var Start=Radius+LogicalScalar.FromRatio(3,1000)+Speed*LogicalScalar.FromSingle(1f/60f);
        var Planet=new Entity(1,1);
        var Projectile=new Entity(2,1);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
    [Fact,Trait("Category","Unit")]public void TorqueTurnsAGiantSphereWhenItsMomentOfInertiaDoesNotFit(){
        long 選んだ値24;
        var 定数の条件2=LogicalScalar.TotalBits==64;
        if(定数の条件2){
            選んだ値24=10_000;
        }else{
            選んだ値24=6_371_000;
        }
        var Radius=LogicalScalar.FromInt64(選んだ値24);
        var Mass=GiantMass();
        var Planet=new Entity(1,1);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
    [Fact,Trait("Category","Unit")]public void OpposingGlancingContactsPreserveTheSharedSpheresAngularReaction(){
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
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
    [Fact,Trait("Category","Unit")]public void GlancingCollisionTransfersTangentialMomentumAndSpinsTheSmallSphere(){
        long 選んだ値25;
        var 定数の条件1=LogicalScalar.TotalBits==64;
        if(定数の条件1){
            選んだ値25=10_000;
        }else{
            選んだ値25=6_371_000;
        }
        var Radius=LogicalScalar.FromInt64(選んだ値25);
        var Mass=GiantMass();
        var SmallMass=LogicalScalar.FromRatio(41,10_000);
        var Speed=LogicalScalar.FromInt64(10);
        var TangentSpeed=LogicalScalar.FromInt64(3);
        var Step=LogicalScalar.FromSingle(1f/60f);
        var Start=Radius+LogicalScalar.FromRatio(3,1000)+Speed*Step;
        var Planet=new Entity(1,1);
        var Projectile=new Entity(2,1);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
    [Fact,Trait("Category","Unit")]public void FrictionOnASphereKeepsTheAngularImpulseRemainder(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var First=new Entity(1,1);
        var Second=new Entity(2,1);
        const int Radius=2;
        // 0.4f は分母が 2^25 の値であり、この質量では慣性が整数になる。
        const int Mass=1<<25;
        var Step=LogicalScalar.FromRatio(1,64);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(First,Radius,Mass,default,default)));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Second,1,7,
            new(1+Step,-Step,0),new(-1,1,0))));
        World.Step(1,64);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(First,out var State));
        List<PhysicsContactManifold>Contacts=[];
        Assert.Equal(1,World.CollectContactManifolds(Contacts));
        Assert.Equal(Logical.Vector3.UnitR,Assert.Single(Assert.Single(Contacts).Points).Position);
        Assert.True(State.Velocity.Angular.F>LogicalScalar.Zero);
        Assert.NotEqual(LogicalScalar.Zero,State.DeferredAngularImpulse.F);
        var Inertia=LogicalScalar.FromSingle(0.4f)*Mass*Radius*Radius;
        var LinearImpulse=State.Velocity.Linear.U*Mass+State.DeferredLinearImpulse.U;
        Assert.Equal(LinearImpulse,State.Velocity.Angular.F*Inertia+State.DeferredAngularImpulse.F);
    }
    [Fact,Trait("Category","Unit")]public void LightMassDoesNotEraseTorqueOnAnExtremelyLargeSphere(){
        var(RadiusText,TorqueText,ExpectedText)=LogicalScalar.TotalBits switch{
            64=>("2000000000","1000000000","0.00001041667"),
            128=>("6000000000000000000","100000000000000000","0.0000000000000001157407"),
            _=>("1000000000000000000000000000","1000000000000000000000000000","0.00000000000000000000004166667"),
        };
        var SphereId=new Entity(1,1);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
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
    [Theory,Trait("Category","Unit")][InlineData(1)][InlineData(2)]public void SphereTorqueUsesInertiaSmallerThanOneLogicalQuantum(int RadiusShift){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Ball=new Entity(1,1);
        var FractionalBits=LogicalScalar.FractionalBits;
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-FractionalBits));
        var Radius=LogicalScalar.FromRatio(1,1L<<(FractionalBits/2+RadiusShift));
        var Factor=LogicalScalar.FromSingle(0.4f);
        Assert.Equal(LogicalScalar.Zero,Factor*Radius*Radius);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Ball,Radius,1,default,default)));
        World.Commands.Torque(1,1,0,Ball,new(0,0,256*Quantum));
        World.Step(1,256);
        Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
        Assert.True(World.TryGetBodyState(Ball,out var State));
        AssertNear(State.Velocity.Angular.F,(1<<(RadiusShift*2))/Factor,Quantum);
        Assert.Equal(default,State.DeferredAngularImpulse);
    }
    [Theory,Trait("Category","Unit")][InlineData(1)][InlineData(-1)]public void SphereTorqueKeepsTheRoundingRemainderWhenItChangesAngularVelocity(int Sign){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Ball=new Entity(1,1);
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits));
        var Impulse=Sign*6*Quantum;
        var Inertia=LogicalScalar.FromSingle(0.4f)*10;
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Sphere(Ball,1,10,default,default)));
        for(ulong Tick=1;Tick<=2;Tick++){
            World.Commands.Torque(Tick,1,0,Ball,new(Impulse,0,0));
            World.Step(Tick,1);
            Assert.DoesNotContain(World.Events,Event=>Event.Type==PhysicsEventType.Fault);
            Assert.True(World.TryGetBodyState(Ball,out var State));
            Assert.NotEqual(LogicalScalar.Zero,State.Velocity.Angular.R);
            if(Tick==1){Assert.NotEqual(LogicalScalar.Zero,State.DeferredAngularImpulse.R);}
            var AppliedMomentum=State.Velocity.Angular.R*Inertia;
            Assert.Equal(Impulse*(int)Tick,AppliedMomentum+State.DeferredAngularImpulse.R);
        }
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
