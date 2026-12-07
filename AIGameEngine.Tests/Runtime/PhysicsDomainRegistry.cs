using AIGameEngine.Contracts;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Runtime.Simulation;
using AIGameEngine.Numerics.World;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class PhysicsDomainRegistry{
    private static readonly ReferenceFrameId Parent=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000002");
    private static readonly ReferenceFrameId Source=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000003");
    private static readonly ReferenceFrameId Target=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000004");
    private static readonly LogicalQuaternion HalfTurn=new(0,1,0,0);
    [Theory,Trait("Category","Unit")][InlineData(10)][InlineData(11)]public void CachePlaybackDoesNotDisableCcdBetweenLiveFramesWithDifferentSubsteps(int TwiceInitialPosition){
        const int TickRate=256;
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Source,Root,FramePose.Identity);
        Graph.Add(Target,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        Registry.ConfigureFrameSubsteps(Source,2);
        Registry.ConfigureFrameSubsteps(Target,4);
        Registry.ConfigureCrossFrameContacts(()=>Frames,1);
        Registry.EnableCrossFrameImpactCapture();
        var CacheDomain=Registry.Get(Root);
        var CachedEntity=new Entity(3,1);
        var CachedBody=PhysicsBodyDescription.CreateStaticBox(CachedEntity,new(20,0,0),new(1,1,1));
        Assert.Equal(PhysicsUpdateStatus.Success,CacheDomain.MutableWorld.Upsert(CachedBody));
        Assert.True(CacheDomain.World.TryGetBodyState(CachedEntity,out var CachedState));
        var Recorded=CachedState with{Position=new(21,0,0)};
        using var Stream=new MemoryStream();
        var Identity=new SimulationCacheIdentity("mixed-clock",LogicalScalar.TotalBits.ToString(),TickRate,"cached-region",
            PhysicsCacheSerializer.SchemaVersion);
        PhysicsCacheSerializer.Write(Stream,Identity,[new PhysicsCacheFrame(1,[Recorded],[])]);
        Stream.Position=0;
        Assert.True(CacheDomain.TryLoadCache(Stream,Identity,false,out var CacheError),CacheError);
        var First=new Entity(1,1);
        var Second=new Entity(2,1);
        var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,2),
            Material=new PhysicsMaterial{Restitution=1,Friction=0}};
        var Body=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic};
        Registry.BeginSynchronization();
        CacheDomain.ApplyBody(CachedBody);
        Registry.Get(Source).ApplyBody(new(First,1,Sphere,Body,new(LogicalScalar.FromRatio(TwiceInitialPosition,2),0,0),
            LogicalQuaternion.Identity,new PhysicsVelocity{Linear=new(-2048,0,0)}));
        Registry.Get(Target).ApplyBody(new(Second,2,Sphere,Body,default,LogicalQuaternion.Identity,default));
        Registry.Step(1,TickRate,true);
        Assert.True(CacheDomain.World.TryGetBodyState(CachedEntity,out var Applied));
        Assert.Equal(Recorded.Position,Applied.Position);
        Assert.Equal(PhysicsCachePlaybackState.Playing,CacheDomain.CacheState);
        var Hit=Assert.Single(Registry.RecordedCrossFrameSphereImpacts!);
        var ExpectedTime=LogicalScalar.FromRatio(TwiceInitialPosition-2,4096);
        var TimeTolerance=LogicalScalar.FromRatio(1,1_000_000);
        Assert.True(Hit.Seconds>=ExpectedTime-TimeTolerance&&Hit.Seconds<=ExpectedTime+TimeTolerance,
            $"Expected impact at {ExpectedTime}, actual {Hit.Seconds}.");
        Assert.True(Registry.World(Source).TryGetBodyState(First,out var FirstAfter));
        Assert.True(Registry.World(Target).TryGetBodyState(Second,out var SecondAfter));
        Assert.Equal(default,FirstAfter.Velocity.Linear);
        Assert.Equal(new Logical.Vector3(-2048,0,0),SecondAfter.Velocity.Linear);
        Assert.Equal(2,Registry.Get(Source).MutableWorld.LastCompletedStep!.Value.Substeps);
        Assert.Equal(4,Registry.Get(Target).MutableWorld.LastCompletedStep!.Value.Substeps);
    }
    [Fact,Trait("Category","Unit")]public void DomainUsesTheStableIdFromTheGeneratedEcsComponent(){
        Entities.World World=new();
        var Explicit=World.Create(new PhysicsStableId{Value=201});
        var Fallback=World.Create(new PhysicsStableId{Value=0});
        Assert.Equal(201UL,Runtime.Physics.PhysicsDomainRuntime.ResolveStableId(Explicit,World));
        Assert.Equal((ulong)Fallback.Id+1,Runtime.Physics.PhysicsDomainRuntime.ResolveStableId(Fallback,World));
    }
    [Fact,Trait("Category","Unit")]public void FrictionOnAMicroscopicSphereUsesRepresentableContactInverseMass(){
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Target,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        Registry.ConfigureFrameSubsteps(Target,1);
        Registry.ConfigureCrossFrameContacts(()=>Frames,1);
        Registry.BeginSynchronization();
        var Quantum=LogicalScalar.FromSingle(MathF.ScaleB(1,-LogicalScalar.FractionalBits));
        var Radius=4*Quantum;
        var Material=new PhysicsMaterial{Restitution=1,Friction=1};
        var Ball=new Entity(1,1);
        Registry.Get(Root).ApplyBody(new(Ball,1,new Collider{Shape=ColliderShape.Sphere,Radius=Radius,Material=Material},
            new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousStatic},
            new(1+Radius+LogicalScalar.FromRatio(1,256),LogicalScalar.FromRatio(-1,512),0),LogicalQuaternion.Identity,
            new PhysicsVelocity{Linear=new(-2,1,0)}));
        Registry.Get(Target).ApplyBody(new(new Entity(2,1),2,new Collider{Shape=ColliderShape.Sphere,Radius=1,Material=Material},
            null,default,LogicalQuaternion.Identity,default));
        Registry.Step(1,256,true);
        Assert.True(Registry.World(Root).TryGetBodyState(Ball,out var State));
        Assert.True(State.Velocity.Linear.R>LogicalScalar.FromRatio(199,100));
        Assert.True(State.Velocity.Linear.U>LogicalScalar.FromRatio(7,10)&&State.Velocity.Linear.U<LogicalScalar.FromRatio(73,100),
            $"Tangential speed: {State.Velocity.Linear.U}");
        Assert.True(State.Velocity.Angular.F>0);
    }
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void CrossFrameFrictionRetainsAngularMomentumBelowTheSpinQuantum(bool LargeBodyFirst){
        var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
        ReferenceFrameId ShotFrame;
        if(LargeBodyFirst){
            ShotFrame=Target;
        }else{
            ShotFrame=Source;
        }
        ReferenceFrameId LargeFrame;
        if(LargeBodyFirst){
            LargeFrame=Source;
        }else{
            LargeFrame=Target;
        }
        Graph.Add(ShotFrame,ReferenceFrameId.Root,FramePose.Identity);
        Graph.Add(LargeFrame,ReferenceFrameId.Root,FramePose.Identity with{Rotation=HalfTurn});
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        Registry.SetFrame(ShotFrame);
        Registry.ConfigureFrameSubsteps(LargeFrame,1);
        Registry.ConfigureCrossFrameContacts(()=>Frames,1);
        Registry.BeginSynchronization();
        var Mass=LogicalScalar.TotalBits switch{
            64=>LogicalScalar.FromInt64(10_000_000),
            128=>LogicalScalar.FromInt64(50_000_000_000_000_000),
            _=>LogicalScalar.ParseInvariant("200000000000000000000000000")
        };
        const int Radius=10_000;
        var Shot=new Entity(1,1);
        var Large=new Entity(2,1);
        var Material=new PhysicsMaterial{Restitution=1,Friction=1};
        var Normal=new Logical.Vector3(LogicalScalar.FromRatio(4,5),LogicalScalar.FromRatio(3,5),0);
        var Incoming=new Logical.Vector3(-512,0,0);
        var Start=Normal*(Radius+1)+Logical.Vector3.UnitR;
        Registry.Get(ShotFrame).ApplyBody(new(Shot,1,new Collider{Shape=ColliderShape.Sphere,Radius=1,Material=Material},
            new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic},
            Start,LogicalQuaternion.Identity,new PhysicsVelocity{Linear=Incoming}));
        Registry.Get(LargeFrame).ApplyBody(new(Large,2,new Collider{Shape=ColliderShape.Sphere,Radius=Radius,Material=Material},
            new RigidBody{Mass=Mass,GravityFactor=0,AllowSleep=false},default,LogicalQuaternion.Identity,default));
        Registry.Step(1,256,true);
        Assert.True(Registry.World(ShotFrame).TryGetBodyState(Shot,out var ShotAfter));
        Assert.True(Registry.World(LargeFrame).TryGetBodyState(Large,out var LargeAfter));
        var ShotImpulse=ShotAfter.Velocity.Linear-Incoming+ShotAfter.DeferredLinearImpulse;
        var LargeTorque=Logical.Vector3.Cross(Normal,ShotImpulse).F*Radius;
        var MassFactor=LogicalScalar.FromSingle(0.4f);
        var StoredSpin=LargeAfter.Velocity.Angular.F*(MassFactor*Mass)*Radius*Radius;
        Assert.True(LargeTorque<-100_000&&StoredSpin!=0);
        var ComputedTorque=StoredSpin+LargeAfter.DeferredAngularImpulse.F;
        Assert.True(ComputedTorque>=LargeTorque-1&&ComputedTorque<=LargeTorque+1,
            $"Expected torque impulse {LargeTorque}, reflected {StoredSpin}, remainder {LargeAfter.DeferredAngularImpulse.F}");
        Assert.True(LargeAfter.DeferredAngularImpulse.F!=0);
        var ShotTorque=-Logical.Vector3.Cross(Normal,ShotImpulse).F;
        var ShotSpin=ShotAfter.Velocity.Angular.F*MassFactor+ShotAfter.DeferredAngularImpulse.F;
        var Tolerance=LogicalScalar.FromRatio(1,1000);
        Assert.True(ShotSpin>=ShotTorque-Tolerance&&ShotSpin<=ShotTorque+Tolerance);
    }
    [Theory,Trait("Category","Unit")][InlineData(false,true,false)][InlineData(true,true,false)][InlineData(false,false,false)][InlineData(false,true,true)][InlineData(true,true,true)][InlineData(false,false,true)]public void CrossFrameSphereCcdUsesTheOffsetColliderArc(bool BallSecond,bool ExpectHit,bool FrameTurns){
        var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
        Graph.Add(Parent,ReferenceFrameId.Root,FramePose.Identity with{Position=new(1_000_000_000,0,0)});
        ReferenceFrameId BallFrame;
        if(BallSecond){
            BallFrame=Target;
        }else{
            BallFrame=Source;
        }
        ReferenceFrameId OtherFrame;
        if(BallSecond){
            OtherFrame=Source;
        }else{
            OtherFrame=Target;
        }
        Graph.Add(BallFrame,Parent,FramePose.Identity);
        Graph.Add(OtherFrame,Parent,FramePose.Identity with{Rotation=HalfTurn});
        LogicalScalar 選んだ値;
        if(ExpectHit){
            選んだ値=2;
        }else{
            選んだ値=-2;
        }
        var TargetPosition=new Logical.Vector3(0,選んだ値,0);
        if(FrameTurns){
            Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,LogicalScalar.FromRatio(1_570_796,1_000_000),out var End));
            Graph.SetPose(BallFrame,FramePose.Identity with{Rotation=End},new Numerics.World.FrameMotion(default,new(0,0,402)));
            var Diagonal=LogicalScalar.FromRatio(1414,1000);
            LogicalScalar 選んだ値2;
            if(ExpectHit){
                選んだ値2=0;
            }else{
                選んだ値2=4;
            }
            TargetPosition=new(Diagonal,Diagonal,選んだ値2);
        }
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        Registry.SetFrame(BallFrame);
        Registry.ConfigureFrameSubsteps(OtherFrame,1);
        Registry.ConfigureCrossFrameContacts(()=>Frames,1);
        Registry.EnableCrossFrameImpactCapture();
        Registry.BeginSynchronization();
        var Ball=new Entity(1,1);
        var Other=new Entity(2,1);
        var Radius=LogicalScalar.FromRatio(1,4);
        var Spin=new Logical.Vector3(0,0,LogicalScalar.ParseInvariant("804.2477193189871"));
        var Shape=new Collider{Shape=ColliderShape.Sphere,Radius=Radius,Material=new PhysicsMaterial{Friction=0,Restitution=1}};
        var Dynamic=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false};
        Registry.Get(BallFrame).ApplyBody(new(Ball,1,Shape with{Center=new(2,0,0)},Dynamic with{Ccd=PhysicsCcdMode.ContinuousDynamic},
            default,LogicalQuaternion.Identity,new PhysicsVelocity{Angular=Spin}));
        Registry.Get(OtherFrame).ApplyBody(new(Other,2,Shape,Dynamic,TargetPosition,LogicalQuaternion.Identity,default));
        Registry.Step(1,256,true);
        Assert.True(Registry.World(BallFrame).TryGetBodyState(Ball,out var After));
        Assert.True(Registry.World(OtherFrame).TryGetBodyState(Other,out var OtherAfter));
        if(!ExpectHit){
            Assert.Empty(Registry.RecordedCrossFrameSphereImpacts!);
            Assert.Equal(Spin,After.Velocity.Angular);
            Assert.Equal(default,OtherAfter.Velocity.Linear);
            return;
        }
        var Hit=Assert.Single(Registry.RecordedCrossFrameSphereImpacts!);
        Assert.True(Hit.Seconds>=LogicalScalar.FromRatio(1,1024)&&Hit.Seconds<=LogicalScalar.FromRatio(1,512));
        Assert.True(Hit.NormalImpulse>0);
        Assert.NotEqual(Spin,After.Velocity.Angular);
        Assert.NotEqual(default,OtherAfter.Velocity.Linear);
        Assert.True(Hit.Penetration is{}Depth&&Depth<=LogicalScalar.FromRatio(1,100_000));
        if(!FrameTurns){
            Assert.True(HalfTurn.TryRotate(OtherAfter.Velocity.Linear,out var OtherVelocity));
            Assert.True((After.Velocity.Linear+OtherVelocity).LengthSquared<LogicalScalar.FromRatio(1,100_000));
        }
    }
    [Theory,Trait("Category","Unit")][InlineData(ColliderShape.Sphere,false)][InlineData(ColliderShape.Box,false)][InlineData(ColliderShape.StaticTriangleMesh,false)][InlineData(ColliderShape.Sphere,true)][InlineData(ColliderShape.Box,true)][InlineData(ColliderShape.StaticTriangleMesh,true)]public void OffsetSphereCcdHitsStaticShapesInAnotherFrame(ColliderShape Shape,bool FrameTurns){
        var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
        Graph.Add(Source,ReferenceFrameId.Root,FramePose.Identity);
        Graph.Add(Target,ReferenceFrameId.Root,FramePose.Identity);
        if(FrameTurns){
            var Angle=LogicalScalar.FromRatio(1_570_796,1_000_000);
            Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,Angle,out var End));
            Graph.SetPose(Source,FramePose.Identity with{Rotation=End},new Numerics.World.FrameMotion(default,new(0,0,402)));
        }
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        Registry.SetFrame(Source);
        Registry.ConfigureFrameSubsteps(Target,1);
        Registry.ConfigureCrossFrameContacts(()=>Frames,1);
        Registry.BeginSynchronization();
        const string MeshId="offset-sphere-ccd";
        if(Shape==ColliderShape.StaticTriangleMesh){
            Registry.Get(Target).MutableWorld.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(MeshId,
                [new(0,-1,-2),new(0,2,-2),new(0,-1,2)],[0,1,2]));
        }
        var Radius=LogicalScalar.FromRatio(1,4);
        var Spin=new Logical.Vector3(0,0,LogicalScalar.ParseInvariant("804.2477193189871"));
        var Material=new PhysicsMaterial{Friction=0,Restitution=1};
        var Ball=new Entity(1,1);
        var Diagonal=LogicalScalar.FromRatio(1414,1000);
        Registry.Get(Source).ApplyBody(new(Ball,1,new Collider{Shape=ColliderShape.Sphere,Center=new(2,0,0),Radius=Radius,Material=Material},
            new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousStatic},default,
            LogicalQuaternion.Identity,new PhysicsVelocity{Angular=Spin}));
        string?選んだ値;
        if(Shape==ColliderShape.StaticTriangleMesh){
            選んだ値=MeshId;
        }else{
            選んだ値=null;
        }
        Registry.Get(Target).ApplyBody(new(new Entity(2,1),2,new Collider{Shape=Shape,Radius=Radius,HalfExtents=new(Radius,Radius,Radius),
            Asset=選んだ値,Material=Material},null,new(-Diagonal,Diagonal,0),
            LogicalQuaternion.Identity,default));
        Registry.Step(1,256,true);
        Assert.True(Registry.World(Source).TryGetBodyState(Ball,out var After));
        Assert.True(After.Velocity.Linear.R>0);
        Assert.NotEqual(Spin,After.Velocity.Angular);
    }
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void GlancingCrossFrameCcdPreservesGiantBodyRecoilAndNormal(bool PlanetFirst){
        var AtOrigin=GlancingImpact(PlanetFirst,0,Overflow:false);
        Assert.Equal(AtOrigin,GlancingImpact(PlanetFirst,1_000_000_000,Overflow:false));
        if(LogicalScalar.TryParseInvariant("9460730472580800",out var LightYear)){
            Assert.Equal(AtOrigin,GlancingImpact(PlanetFirst,LightYear,Overflow:false));
        }
        Assert.Equal(AtOrigin,GlancingImpact(PlanetFirst,LogicalScalar.MaxValue-1,Overflow:true));
    }
    private static(PhysicsBodyState Ball,PhysicsBodyState Planet,LogicalScalar Seconds,LogicalScalar Impulse)GlancingImpact(
        bool PlanetFirst,LogicalScalar Origin,bool Overflow){
        var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
        var Outer=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000005");
        Graph.Add(Outer,ReferenceFrameId.Root,FramePose.Identity with{Position=new(Origin,0,0)});
        LogicalScalar 選んだ値3;
        if(Overflow){
            選んだ値3=2;
        }else{
            選んだ値3=0;
        }
        Graph.Add(Parent,Outer,FramePose.Identity with{Position=new(選んだ値3,0,0)});
        ReferenceFrameId BallFrame;
        if(PlanetFirst){
            BallFrame=Target;
        }else{
            BallFrame=Source;
        }
        ReferenceFrameId PlanetFrame;
        if(PlanetFirst){
            PlanetFrame=Source;
        }else{
            PlanetFrame=Target;
        }
        Graph.Add(BallFrame,Parent,FramePose.Identity);
        Graph.Add(PlanetFrame,Parent,FramePose.Identity with{Rotation=HalfTurn});
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        Assert.Equal(!Overflow,Frames.TryTransformRigidPoint(default,BallFrame,ReferenceFrameId.Root,out _,out _));
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        Registry.SetFrame(BallFrame);
        Assert.Null(Registry.RecordedCrossFrameSphereImpacts);
        Registry.EnableCrossFrameImpactCapture();
        Registry.ConfigureFrameSubsteps(PlanetFrame,1);
        Registry.ConfigureCrossFrameContacts(()=>Frames,1);
        Registry.BeginSynchronization();
        LogicalScalar Radius=695_700_000;
        var PlanetMass=LogicalScalar.TotalBits switch{
            64=>LogicalScalar.FromInt64(1_000_000_000),
            128=>LogicalScalar.FromInt64(8_000_000_000_000_000_000),
            _=>LogicalScalar.ParseInvariant("5970000000000000000000000")
        };
        var BallRadius=LogicalScalar.FromRatio(1,200);
        var BallMass=LogicalScalar.FromRatio(41,10_000);
        var ContactRadius=(Radius+BallRadius)/5;
        var Material=new PhysicsMaterial{Friction=0,Restitution=1};
        var Ball=new Entity(1,1);
        var Planet=new Entity(2,1);
        var ShotVelocity=new Logical.Vector3(-512,0,0);
        Registry.Get(BallFrame).ApplyBody(new(Ball,1,new Collider{Shape=ColliderShape.Sphere,Radius=BallRadius,Material=Material},
            new RigidBody{Mass=BallMass,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic},
            new(4*ContactRadius+1,3*ContactRadius,0),LogicalQuaternion.Identity,new PhysicsVelocity{Linear=ShotVelocity}));
        Registry.Get(PlanetFrame).ApplyBody(new(Planet,2,new Collider{Shape=ColliderShape.Sphere,Radius=Radius,Material=Material},
            new RigidBody{Mass=PlanetMass,GravityFactor=0,AllowSleep=false},default,LogicalQuaternion.Identity,default));
        Registry.Step(1,256,true);
        Assert.True(Registry.World(BallFrame).TryGetBodyState(Ball,out var BallAfter));
        Assert.True(Registry.World(PlanetFrame).TryGetBodyState(Planet,out var PlanetAfter));
        var Normal=new Logical.Vector3(LogicalScalar.FromRatio(4,5),LogicalScalar.FromRatio(3,5),0);
        var Reflection=ShotVelocity-2*Logical.Vector3.Dot(ShotVelocity,Normal)*Normal;
        Assert.True((BallAfter.Velocity.Linear-Reflection).LengthSquared<LogicalScalar.FromRatio(1,100),
            $"Expected {Reflection}, actual {BallAfter.Velocity.Linear}");
        var PlanetMomentum=PlanetAfter.Velocity.Linear*PlanetMass+PlanetAfter.DeferredLinearImpulse;
        Assert.True(HalfTurn.TryRotate(PlanetMomentum,out var InBallFrame));
        var Change=(BallAfter.Velocity.Linear-ShotVelocity)*BallMass+BallAfter.DeferredLinearImpulse+InBallFrame;
        var Epsilon=LogicalScalar.FromRatio(1,100_000);
        Assert.True(Change.R>=-Epsilon&&Change.R<=Epsilon&&Change.U>=-Epsilon&&Change.U<=Epsilon&&Change.F==0,
            $"Momentum error: {Change}");
        Assert.True(InBallFrame.R<0&&InBallFrame.U<0);
        Assert.True(PlanetAfter.DeferredLinearImpulse!=default);
        var Sample=Assert.Single(Registry.RecordedCrossFrameSphereImpacts!);
        Assert.Equal(1UL,Sample.Tick);
        Assert.True(Sample.Seconds>LogicalScalar.Zero&&Sample.Seconds<LogicalScalar.FromRatio(1,256));
        ReferenceFrameId 選んだ値4;
        if(PlanetFirst){
            選んだ値4=PlanetFrame;
        }else{
            選んだ値4=BallFrame;
        }
        Assert.Equal(選んだ値4,Sample.FirstFrame);
        ReferenceFrameId 選んだ値5;
        if(PlanetFirst){
            選んだ値5=BallFrame;
        }else{
            選んだ値5=PlanetFrame;
        }
        Assert.Equal(選んだ値5,Sample.SecondFrame);
        Entity 選んだ値6;
        if(PlanetFirst){
            選んだ値6=Planet;
        }else{
            選んだ値6=Ball;
        }
        Assert.Equal(選んだ値6,Sample.Contact.Pair.First.Entity);
        Entity 選んだ値7;
        if(PlanetFirst){
            選んだ値7=Ball;
        }else{
            選んだ値7=Planet;
        }
        Assert.Equal(選んだ値7,Sample.Contact.Pair.Second.Entity);
        Assert.True(Sample.Penetration is{}Depth&&Depth>=LogicalScalar.Zero&&Depth<=LogicalScalar.FromRatio(1,1000));
        Assert.True(Sample.NormalImpulse>LogicalScalar.Zero);
        return(BallAfter,PlanetAfter,Sample.Seconds,Sample.NormalImpulse);
    }
    [Theory,Trait("Category","Unit")][InlineData(6_371_000,100)][InlineData(695_700_000,100)][InlineData(6_371_000,1_000_000_000)]public void AStaticPlanetInAnotherFrameReflectsASmallSphere(long PlanetRadius,int DiameterDenominator){
        var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
        Graph.Add(Parent,ReferenceFrameId.Root,FramePose.Identity with{Position=new(1_000_000_000,0,0)});
        Graph.Add(Source,Parent,FramePose.Identity);
        Graph.Add(Target,Parent,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        Registry.SetFrame(Source);
        Registry.ConfigureFrameSubsteps(Target,4);
        Registry.ConfigureCrossFrameContacts(()=>Frames,1);
        Registry.BeginSynchronization();
        var Material=new PhysicsMaterial{Friction=0,Restitution=1};
        var Radius=LogicalScalar.FromInt64(PlanetRadius);
        var Small=LogicalScalar.FromRatio(1,2L*DiameterDenominator);
        var Start=Radius+Small+1;
        var Ball=new Entity(1,1);
        Registry.Get(Source).ApplyBody(new(Ball,1,new Collider{Shape=ColliderShape.Sphere,Radius=Small,Material=Material},
            new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousStatic},
            new(Start,0,0),LogicalQuaternion.Identity,new PhysicsVelocity{Linear=new(-512,0,0)}));
        Registry.Get(Target).ApplyBody(new(new Entity(2,1),2,new Collider{Shape=ColliderShape.Sphere,Radius=Radius,Material=Material},
            null,default,LogicalQuaternion.Identity,default));
        Registry.Step(1,256,true);
        Assert.True(Registry.World(Source).TryGetBodyState(Ball,out var State));
        Assert.Equal(new Logical.Vector3(512,0,0),State.Velocity.Linear);
        Assert.Equal(new Logical.Vector3(Start,0,0),State.Position);
    }
    [Theory,Trait("Category","Unit")][InlineData(0,false,false)][InlineData(1,false,false)][InlineData(2,false,false)][InlineData(3,false,false)][InlineData(2,true,false)][InlineData(3,true,false)][InlineData(0,false,true)][InlineData(2,true,true)][InlineData(3,false,true)][InlineData(3,true,true)]public void SphereSweepsASurfaceInAnotherFrame(int Motion,bool Round,bool Kinematic){
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        var Height=LogicalScalar.FromRatio(9,5);
        var EndPose=FramePose.Identity;
        Numerics.World.FrameMotion FrameVelocity=default;
        FrameAcceleration FrameAcceleration=default;
        if(Motion==2){
            EndPose=EndPose with{Position=new(LogicalScalar.FromRatio(-49,8),0,0)};
            FrameVelocity=new(new(-4096,0,0),default);
            FrameAcceleration=new(new(65536,0,0),default);
        }else if(Motion==3){
            Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,LogicalScalar.FromRatio(1_570_796,1_000_000),out var Rotation));
            EndPose=EndPose with{Rotation=Rotation};
            FrameVelocity=new(default,new(0,0,402));
        }
        Graph.Add(Target,Root,EndPose);
        Graph.SetPose(Target,EndPose,FrameVelocity,FrameAcceleration);
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        Registry.ConfigureFrameSubsteps(Target,4);
        Registry.ConfigureCrossFrameContacts(()=>Frames,1);
        Registry.BeginSynchronization();
        var Material=new PhysicsMaterial{Restitution=1,Friction=0};
        ColliderShape 選んだ値8;
        if(Round){
            選んだ値8=ColliderShape.Sphere;
        }else{
            選んだ値8=ColliderShape.Box;
        }
        var Shape=new Collider{Shape=選んだ値8,Radius=1,HalfExtents=new(1,1,1),Material=Material};
        if(Motion==3){Shape.Center=new(4,0,0);}
        var Surface=new Entity(2,1);
        Logical.Vector3 SurfacePosition;
        if(Motion==0){
            SurfacePosition=new(5,0,0);
        }else{
            SurfacePosition=default;
        }
        Logical.Vector3 選んだ値9;
        if(Kinematic&&Motion==0){
            選んだ値9=new(3,0,0);
        }else{
            選んだ値9=default;
        }
        var SurfaceVelocity=new PhysicsVelocity{Linear=選んだ値9};
        RigidBody?SurfaceBody;
        if(Kinematic){
            SurfaceBody=new RigidBody{Mass=1,MotionType=PhysicsMotionType.Kinematic};
        }else{
            SurfaceBody=null;
        }
        Registry.Get(Target).ApplyBody(new(Surface,2,Shape,SurfaceBody,SurfacePosition,LogicalQuaternion.Identity,SurfaceVelocity));
        var Start=Motion switch{0=>new Logical.Vector3(2,0,0),1=>new(-4,Height,Height),3=>new(3,3,0),_=>default};
        var Ball=new Entity(1,1);
        LogicalScalar 選んだ値2;
        if(Motion==0){
            選んだ値2=1024;
        }else if(Motion==1){
            選んだ値2=2048;
        }else{
            選んだ値2=0;
        }
        Registry.Get(Root).ApplyBody(new(Ball,1,new Collider{Shape=ColliderShape.Sphere,Radius=1,Material=Material},
            new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousStatic},Start,LogicalQuaternion.Identity,
            new PhysicsVelocity{Linear=new(選んだ値2,0,0)}));
        Registry.Step(1,256,true);
        Assert.True(Registry.World(Root).TryGetBodyState(Ball,out var State));
        Assert.True(Registry.World(Target).TryGetBodyState(Surface,out var SurfaceState));
        Assert.Equal(SurfacePosition,SurfaceState.Position);
        Assert.Equal(SurfaceVelocity,SurfaceState.Velocity);
        if(Motion==3&&Round){
            // 球中心 (3,3) と、半径 4 の円を描く相手中心の距離が 2 になるとき、cos(theta)-sin(theta)=sqrt(7)/4。
            Assert.True(LogicalScalar.TrySquareRoot(7,out var Root7));
            var Speed=3*FrameVelocity.Angular.F*Root7;
            var Epsilon=LogicalScalar.FromRatio(1,10);
            AssertNear(Speed*(1-Root7)/4,State.Velocity.Linear.R,Epsilon);
            AssertNear(Speed*(1+Root7)/4,State.Velocity.Linear.U,Epsilon);
            AssertNear(0,State.Velocity.Linear.F,Epsilon);
            return;
        }
        if(Motion==3){
            // 球中心 (3,3) の箱ローカル U が 2 になった時点で、R は sqrt(14) になる。
            Assert.True(LogicalScalar.TrySquareRoot(14,out var ContactR));
            var Sin=(ContactR-2)/6;
            var Cos=(ContactR+2)/6;
            var Speed=2*FrameVelocity.Angular.F*ContactR;
            var Epsilon=LogicalScalar.FromRatio(1,10);
            AssertNear(-Speed*Sin,State.Velocity.Linear.R,Epsilon);
            AssertNear(Speed*Cos,State.Velocity.Linear.U,Epsilon);
            AssertNear(0,State.Velocity.Linear.F,Epsilon);
            return;
        }
        LogicalScalar 選んだ値10;
        if(Motion==0){
            選んだ値10=-1024+2*SurfaceVelocity.Linear.R;
        }else if(Motion==1){
            選んだ値10=2048;
        }else{
            選んだ値10=-8448;
        }
        AssertNear(選んだ値10,State.Velocity.Linear.R,LogicalScalar.FromRatio(1,10));
        LogicalScalar 選んだ値11;
        if(Motion==0){
            選んだ値11=SurfaceVelocity.Linear.R*LogicalScalar.FromRatio(3,512);
        }else if(Motion==1){
            選んだ値11=4;
        }else{
            選んだ値11=LogicalScalar.FromRatio(-33,2);
        }
        AssertNear(選んだ値11,
            State.Position.R,LogicalScalar.FromRatio(1,1000));
        static void AssertNear(LogicalScalar Expected,LogicalScalar Actual,LogicalScalar Epsilon)=>
            Assert.True(Actual>=Expected-Epsilon&&Actual<=Expected+Epsilon,$"Expected {Expected}, actual {Actual}");
    }
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void AcceleratingKinematicMeshSweepsAcrossASphere(bool Trigger){
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        var EndPose=FramePose.Identity with{Position=new(LogicalScalar.FromRatio(-49,8),0,0)};
        Graph.Add(Target,Root,EndPose);
        Graph.SetPose(Target,EndPose,new(new(-4096,0,0),default),new(new(65536,0,0),default));
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        Registry.ConfigureFrameSubsteps(Target,4);
        Registry.ConfigureCrossFrameContacts(()=>Frames,1);
        Registry.BeginSynchronization();
        var Material=new PhysicsMaterial{Restitution=1,Friction=0};
        var Surface=new Entity(2,1);
        var Domain=Registry.Get(Target);
        const string MeshId="accelerating-kinematic-surface";
        Domain.MutableWorld.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(MeshId,
            [new(-1,-4,-4),new(-1,4,-4),new(-1,4,4),new(-1,-4,4)],[0,1,2,0,2,3]));
        Domain.ApplyBody(new(Surface,2,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=MeshId,
            IsTrigger=Trigger,Material=Material},new RigidBody{Mass=1,MotionType=PhysicsMotionType.Kinematic},
            default,LogicalQuaternion.Identity,default));
        var Ball=new Entity(1,1);
        Registry.Get(Root).ApplyBody(new(Ball,1,new Collider{Shape=ColliderShape.Sphere,Radius=1,Material=Material},
            new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousStatic},
            default,LogicalQuaternion.Identity,default));
        Registry.Step(1,256,true);
        Assert.True(Registry.World(Target).TryGetBodyState(Surface,out var SurfaceState));
        Assert.Equal(default,SurfaceState.Position);
        Assert.Equal(default,SurfaceState.Velocity);
        Assert.True(Registry.World(Root).TryGetBodyState(Ball,out var State));
        if(Trigger){
            Assert.Equal(default,State.Position);
            Assert.Equal(default,State.Velocity);
        }else{
            // 半径 1 の球は、領域原点が R=2 を通る付近で表面に当たる。
            // その時点の面速度は約 -4224 m/s。反発係数 1 で球は約 -8448 m/s になる。
            Assert.True(State.Velocity.Linear.R>=-8449&&State.Velocity.Linear.R<=-8447,$"R speed: {State.Velocity.Linear.R}");
            Assert.True(State.Position.R>=LogicalScalar.FromRatio(-1651,100)&&State.Position.R<=LogicalScalar.FromRatio(-1649,100),
                $"R position: {State.Position.R}");
            Assert.Equal(LogicalScalar.Zero,State.Velocity.Linear.U);
            Assert.Equal(LogicalScalar.Zero,State.Velocity.Linear.F);
        }
    }
    [Theory,Trait("Category","Unit")][InlineData(false,1,false)][InlineData(false,4,false)][InlineData(true,1,false)][InlineData(true,4,false)][InlineData(false,1,true)][InlineData(true,1,true)]public void KinematicTargetPushesASphereAlongItsSweptPath(bool SeparateFrames,int Substeps,bool Turn){
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Target,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        ReferenceFrameId SurfaceFrame;
        if(SeparateFrames){
            SurfaceFrame=Target;
        }else{
            SurfaceFrame=Root;
        }
        Registry.ConfigureFrameSubsteps(SurfaceFrame,Substeps);
        Registry.ConfigureCrossFrameContacts(()=>Frames,1);
        Registry.BeginSynchronization();
        var Material=new PhysicsMaterial{Restitution=1,Friction=0};
        var Surface=new Entity(2,1);
        Logical.Vector3 選んだ値3;
        if(Turn){
            選んだ値3=new(1,1,1);
        }else{
            選んだ値3=new(1,2,2);
        }
        Logical.Vector3 選んだ値;
        if(Turn){
            選んだ値=new(4,0,0);
        }else{
            選んだ値=default;
        }
        Logical.Vector3 選んだ値2;
        if(Turn){
            選んだ値2=default;
        }else{
            選んだ値2=new(-5,0,0);
        }
        Registry.Get(SurfaceFrame).ApplyBody(new(Surface,2,new Collider{Shape=ColliderShape.Box,
            HalfExtents=選んだ値3,Center=選んだ値,Material=Material},
            new RigidBody{Mass=1,MotionType=PhysicsMotionType.Kinematic},選んだ値2,LogicalQuaternion.Identity,default));
        var Ball=new Entity(1,1);
        Logical.Vector3 選んだ値6;
        if(Turn){
            選んだ値6=new(3,3,0);
        }else{
            選んだ値6=default;
        }
        Registry.Get(Root).ApplyBody(new(Ball,1,new Collider{Shape=ColliderShape.Sphere,Radius=1,Material=Material},
            new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousStatic},
            選んだ値6,LogicalQuaternion.Identity,default));
        Logical.Vector3 Destination;
        if(Turn){
            Destination=default;
        }else{
            Destination=new(5,0,0);
        }
        var Rotation=LogicalQuaternion.Identity;
        var Angle=LogicalScalar.FromRatio(1_570_796,1_000_000);
        if(Turn){Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,Angle,out Rotation));}
        Registry.Commands(SurfaceFrame).SetKinematicTarget(1,2,0,Surface,Destination,Rotation);
        Registry.Step(1,256,true);
        Assert.True(Registry.World(Root).TryGetBodyState(Ball,out var State));
        if(Turn){
            // 球中心の箱ローカル U が 2 になる時点で、R は sqrt(14) になる。
            Assert.True(LogicalScalar.TrySquareRoot(14,out var ContactR));
            var Speed=2*Angle*256*ContactR;
            var Epsilon=LogicalScalar.One;
            AssertNear(-Speed*(ContactR-2)/6,State.Velocity.Linear.R,Epsilon);
            AssertNear(Speed*(ContactR+2)/6,State.Velocity.Linear.U,Epsilon);
        }else{
            var Epsilon=LogicalScalar.FromRatio(1,1000);
            AssertNear(5120,State.Velocity.Linear.R,Epsilon);
            AssertNear(14,State.Position.R,Epsilon);
        }
        Assert.True(Registry.World(SurfaceFrame).TryGetBodyState(Surface,out var SurfaceState));
        Assert.Equal(Destination,SurfaceState.Position);
        Assert.Equal(default,SurfaceState.Velocity);
        AssertNear(Rotation.F,SurfaceState.Rotation.F,LogicalScalar.FromRatio(1,1000000));
        static void AssertNear(LogicalScalar Expected,LogicalScalar Actual,LogicalScalar Epsilon)=>
            Assert.True(Actual>=Expected-Epsilon&&Actual<=Expected+Epsilon,$"Expected {Expected}, actual {Actual}");
    }
    [Theory,Trait("Category","Unit")][InlineData(true)][InlineData(false)]public void LocalKinematicTargetDetectsTheOffsetSphereArc(bool Hit){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Ball=new Entity(1,1);
        var Box=new Entity(2,1);
        var Radius=LogicalScalar.FromRatio(1,4);
        int Height;
        if(Hit){
            Height=2;
        }else{
            Height=-2;
        }
        var Material=new PhysicsMaterial{Restitution=1,Friction=0};
        var Spin=new Logical.Vector3(0,0,LogicalScalar.ParseInvariant("804.2477193189871"));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Ball,1,
            new Collider{Shape=ColliderShape.Sphere,Radius=Radius,Center=new(2,0,0),Material=Material},
            new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousStatic},
            default,LogicalQuaternion.Identity,new PhysicsVelocity{Angular=Spin})));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Box,2,
            new Collider{Shape=ColliderShape.Box,HalfExtents=new(Radius,Radius,1),Material=Material},
            new RigidBody{Mass=1,MotionType=PhysicsMotionType.Kinematic},new(0,Height,-Radius),LogicalQuaternion.Identity,default)));
        var Destination=new Logical.Vector3(0,Height,Radius);
        World.Commands.SetKinematicTarget(1,2,0,Box,Destination,LogicalQuaternion.Identity);
        World.Step(1,256);
        Assert.True(World.TryGetBodyState(Ball,out var State));
        if(Hit){
            // +R 側から箱に近づき、接触で +R の力積を受ける。
            Assert.True(State.Velocity.Linear.R>0,$"R speed: {State.Velocity.Linear.R}");
            Assert.True(State.Velocity.Angular.F<Spin.F,$"F spin: {State.Velocity.Angular.F}");
        }else{
            Assert.Equal(default,State.Velocity.Linear);
            Assert.Equal(Spin,State.Velocity.Angular);
        }
        Assert.True(World.TryGetBodyState(Box,out var BoxState));
        Assert.Equal(Destination,BoxState.Position);
        Assert.Equal(default,BoxState.Velocity);
    }
    [Theory,Trait("Category","Unit")][InlineData(1,false)][InlineData(4,false)][InlineData(1,true)][InlineData(4,true)]public void BallCanReturnToAPlaneAfterAnotherImpact(int Substeps,bool LocalSphere){
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Source,Root,FramePose.Identity);
        Graph.Add(Target,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        if(!LocalSphere){Registry.ConfigureFrameSubsteps(Source,Substeps);}
        Registry.ConfigureFrameSubsteps(Target,Substeps);
        Registry.ConfigureCrossFrameContacts(()=>Frames,1);
        Registry.BeginSynchronization();
        var Material=new PhysicsMaterial{Restitution=1,Friction=0};
        AddWall(Target,3,4);
        var BallShape=new Collider{Shape=ColliderShape.Sphere,Radius=1,Material=Material};
        PhysicsCcdMode 選んだ値7;
        if(LocalSphere){
            選んだ値7=PhysicsCcdMode.ContinuousDynamic;
        }else{
            選んだ値7=PhysicsCcdMode.ContinuousStatic;
        }
        var BallBody=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,
            Ccd=選んだ値7};
        if(LocalSphere){
            Registry.Get(Root).ApplyBody(new(new Entity(2,1),2,BallShape,BallBody with{Mass=3,Ccd=PhysicsCcdMode.Discrete},
                new(-1,0,0),LogicalQuaternion.Identity,default));
        }else{AddWall(Source,2,0);}
        var Ball=new Entity(1,1);
        LogicalScalar 選んだ値8;
        if(LocalSphere){
            選んだ値8=2048;
        }else{
            選んだ値8=1408;
        }
        Registry.Get(Root).ApplyBody(new(Ball,1,BallShape,BallBody,
            new(2,0,0),LogicalQuaternion.Identity,new PhysicsVelocity{Linear=new(選んだ値8,0,0)}));
        Registry.Step(1,256,true);
        Assert.True(Registry.World(Root).TryGetBodyState(Ball,out var Shot));
        var Epsilon=LogicalScalar.FromRatio(1,100_000);
        LogicalScalar 選んだ値12;
        if(LocalSphere){
            選んだ値12=-1024;
        }else{
            選んだ値12=-1408;
        }
        AssertNear(選んだ値12,Shot.Velocity.Linear.R);
        LogicalScalar 前の値=LogicalScalar.FromRatio(5,2);
        LogicalScalar 選んだ値;
        if(LocalSphere){
            選んだ値=3;
        }else{
            選んだ値=6;
        }
        AssertNear(前の値-選んだ値*Runtime.Physics.PhysicsNarrowPhase.TriangleHalfThickness,Shot.Position.R);
        if(LocalSphere){
            Assert.True(Registry.World(Root).TryGetBodyState(new Entity(2,1),out var Other));
            AssertNear(-1024,Other.Velocity.Linear.R);
        }
        void AssertNear(LogicalScalar Expected,LogicalScalar Actual)=>
            Assert.True(Actual>=Expected-Epsilon&&Actual<=Expected+Epsilon,$"Expected {Expected}, actual {Actual}");
        void AddWall(ReferenceFrameId Frame,int Id,int X){
            const string Asset="return-wall";
            var Domain=Registry.Get(Frame);
            Domain.MutableWorld.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(Asset,
                [new(0,-8,-8),new(0,8,-8),new(0,-8,8),new(0,8,8)],[0,1,2,1,3,2]));
            Domain.ApplyBody(new(new Entity(Id,1),(ulong)Id,new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=Asset,Material=Material},
                null,new(X,0,0),LogicalQuaternion.Identity,default));
        }
    }
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void SharedAcceleratingAncestorsDoNotHideAnImpact(bool Wide){
        var Root=ReferenceFrameId.Root;
        var Outer=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000101");
        var Shared=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000102");
        var Moving=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000103");
        var Graph=new ReferenceFrameGraph(Root);
        LogicalScalar Common;
        if(Wide){
            Common=LogicalScalar.MaxValue-LogicalScalar.MaxValue/4;
        }else{
            Common=0;
        }
        Graph.Add(Outer,Root,FramePose.Identity);
        Graph.Add(Shared,Outer,FramePose.Identity);
        Graph.SetPose(Outer,FramePose.Identity,new(new(Common,0,0),default),new(new(0,Common,0),default));
        Graph.SetPose(Shared,FramePose.Identity,new(new(Common,0,0),default),new(new(0,Common,0),default));
        var EndPose=FramePose.Identity with{Position=new(-9,0,0),Rotation=new(0,1,0,0)};
        Graph.Add(Moving,Shared,EndPose);
        Graph.SetPose(Moving,EndPose,new(new(-4096,0,0),default),new(new(65536,0,0),default));
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        Assert.Equal(!Wide,Frames.TryGetFrameDynamics(Moving,out _));
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        Registry.SetFrame(Shared);
        Registry.ConfigureFrameSubsteps(Shared,1);
        Registry.ConfigureFrameSubsteps(Moving,4);
        Registry.ConfigureCrossFrameContacts(()=>Frames,1);
        Registry.BeginSynchronization();
        var Material=new PhysicsMaterial{Restitution=1,Friction=0};
        var Body=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false};
        var A=CreateSphere(1);
        var B=CreateSphere(2);
        Registry.Get(Shared).ApplyBody(A with{Collider=A.Collider with{Material=Material},
            RigidBody=Body with{Ccd=PhysicsCcdMode.ContinuousDynamic}});
        Registry.Get(Moving).ApplyBody(B with{Collider=B.Collider with{Material=Material},RigidBody=Body});
        Registry.Step(1,256,true);
        Assert.True(Registry.World(Shared).TryGetBodyState(A.Entity,out var First));
        Assert.True(Registry.World(Moving).TryGetBodyState(B.Entity,out var Second));
        Assert.True(First.Velocity.Linear.R<-4096,$"Impact velocity: {First.Velocity.Linear.R}");
        Assert.Equal(First.Velocity.Linear,Second.Velocity.Linear);
        static PhysicsBodyDescription CreateSphere(int Id)=>
            new(new Entity(Id,1),(ulong)Id,new Collider{Shape=ColliderShape.Sphere,Radius=1},null,
                default,LogicalQuaternion.Identity,default);
    }
    [Fact,Trait("Category","Unit")]public void RelativeAccelerationRetainsTheDifferenceBetweenTwoWideBranches(){
        var Root=ReferenceFrameId.Root;
        var TargetParent=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000005");
        var Graph=new ReferenceFrameGraph(Root);
        var Large=LogicalScalar.MaxValue-LogicalScalar.MaxValue/4;
        Add(Parent,Root,LogicalQuaternion.Identity,Large);
        Add(TargetParent,Root,LogicalQuaternion.Identity,Large);
        Add(Source,Parent,LogicalQuaternion.Identity,Large);
        Add(Target,TargetParent,HalfTurn,Large-1);
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        Assert.False(Frames.TryGetRelativeFixedAxisAcceleration(Source,Root,out _));
        Assert.False(Frames.TryGetRelativeFixedAxisAcceleration(Target,Root,out _));
        Assert.True(Frames.TryGetRelativeFixedAxisAcceleration(Source,Target,out var Acceleration));
        Assert.Equal(new Logical.Vector3(-1,0,0),Acceleration);
        Assert.True(Frames.TryGetRelativeFixedAxisAcceleration(Target,Source,out var Reverse));
        Assert.Equal(new Logical.Vector3(-1,0,0),Reverse);
        void Add(ReferenceFrameId Frame,ReferenceFrameId ParentFrame,LogicalQuaternion Rotation,LogicalScalar Value){
            var Pose=FramePose.Identity with{Rotation=Rotation};
            Graph.Add(Frame,ParentFrame,Pose);
            Graph.SetPose(Frame,Pose,default,new(new(Value,0,0),default));
        }
    }
    [Fact,Trait("Category","Unit")]public void DistantSiblingFrames_PreservePositionAndMomentumInTheSameTick(){
        var Frames=CreateFrames(Logical.Vector3.One);
        var Fraction=LogicalScalar.FromRatio(1,1024);
        var Original=new PhysicsBodyState(new Entity(1,1),42,PhysicsMotionType.Dynamic,new(Fraction,2,3),
            LogicalQuaternion.Identity,new PhysicsVelocity{Linear=new(4,5,6),Angular=new(7,8,9)},true,11){
            DeferredLinearImpulse=new(10,11,12),
            DeferredAngularImpulse=new(13,14,15)
        };
        Assert.True(Original.TryExpressInFrame(Frames,Source,Target,out var Converted));
        Assert.Equal(new Logical.Vector3(4-Fraction,2,-3),Converted.Position);
        Assert.Equal(HalfTurn.Conjugate(),Converted.Rotation);
        Assert.Equal(new Logical.Vector3(-4,5,-6),Converted.Velocity.Linear);
        Assert.Equal(new Logical.Vector3(-7,8,-9),Converted.Velocity.Angular);
        Assert.Equal(new Logical.Vector3(-10,11,-12),Converted.DeferredLinearImpulse);
        Assert.Equal(new Logical.Vector3(-13,14,-15),Converted.DeferredAngularImpulse);
        Assert.True(Converted.TryExpressInFrame(Frames,Target,Source,out var Returned));
        Assert.Equal(Original,Returned);
    }
    [Fact,Trait("Category","Unit")]public void SiblingTransferPreservesLocalPositionWhenParentPositionOverflows(){
        var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
        var Quarter=LogicalScalar.FromRatio(1,4);
        var NearLimit=LogicalScalar.MaxValue;
        Graph.Add(Source,ReferenceFrameId.Root,FramePose.Identity with{Position=new(NearLimit-3*Quarter,0,0)});
        Graph.Add(Target,ReferenceFrameId.Root,FramePose.Identity with{Position=new(NearLimit-Quarter,0,0)});
        Assert.True(Graph.TryCommit(1,out var Frames,out var FrameError),FrameError.Message);
        var Center=new Logical.Vector3(LogicalScalar.FromRatio(7,8),2,3);
        var Expected=Center-new Logical.Vector3(2*Quarter,0,0);
        Assert.False(Frames.TryTransformPoint(Center,Source,ReferenceFrameId.Root,out _));
        Assert.True(Frames.TryTransformPoint(Center,Source,Target,out var Point));
        Assert.Equal(Expected,Point);
        var SourceWorld=new Runtime.Physics.DeterministicPhysicsWorld();
        var TargetWorld=new Runtime.Physics.DeterministicPhysicsWorld();
        var Body=PhysicsBodyDescription.CreateDynamicBox(new Entity(1,1),Center,Logical.Vector3.One,1);
        Assert.Equal(PhysicsUpdateStatus.Success,SourceWorld.Upsert(Body));
        Assert.True(SourceWorld.TryTransferRigidBody(Body.Entity,TargetWorld,Frames,Source,Target,out var Moved,out var Error),Error);
        Assert.Equal(Expected,Moved.Position);
        Assert.False(SourceWorld.TryGetBodyState(Body.Entity,out _));
        Assert.True(TargetWorld.TryGetBodyState(Body.Entity,out var Stored));
        Assert.Equal(Moved,Stored);
    }
    [Fact,Trait("Category","Unit")]public void ScaledAndMissingFrames_CannotExpressRigidBodyState(){
        var Frames=CreateFrames(new(2,1,1));
        var Body=new PhysicsBodyState(new Entity(1,1),42,PhysicsMotionType.Dynamic,default,
            new LogicalQuaternion(0,0,0,1-LogicalScalar.FromRatio(1,1L<<Math.Min(40,LogicalScalar.FractionalBits))),PhysicsVelocity.Zero,false,0);
        Assert.False(Body.TryExpressInFrame(Frames,Source,Target,out _));
        Assert.False(Body.TryExpressInFrame(Frames,Source,default,out _));
        Assert.True(Body.TryExpressInFrame(Frames,Source,Source,out var Same));
        Assert.Equal(Body,Same);
    }
    [Theory,Trait("Category","Unit")][InlineData(true)][InlineData(false)]public void MovingSiblingFramesPreserveRepresentablePositionAndVelocity(bool PositionOverflows){
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Source,Root,FramePose.Identity);
        Graph.Add(Target,Root,FramePose.Identity);
        var Quarter=LogicalScalar.FromRatio(1,4);
        var SourceOffset=LogicalScalar.MaxValue-3*Quarter;
        var TargetOffset=LogicalScalar.MaxValue-Quarter;
        LogicalScalar 選んだ値13;
        if(PositionOverflows){
            選んだ値13=SourceOffset;
        }else{
            選んだ値13=0;
        }
        LogicalScalar 選んだ値9;
        if(PositionOverflows){
            選んだ値9=3;
        }else{
            選んだ値9=SourceOffset;
        }
        Graph.SetPose(Source,FramePose.Identity with{Position=new(選んだ値13,0,0)},
            new Numerics.World.FrameMotion(new(選んだ値9,0,0),default));
        LogicalScalar 選んだ値14;
        if(PositionOverflows){
            選んだ値14=TargetOffset;
        }else{
            選んだ値14=0;
        }
        LogicalScalar 選んだ値10;
        if(PositionOverflows){
            選んだ値10=5;
        }else{
            選んだ値10=TargetOffset;
        }
        Graph.SetPose(Target,FramePose.Identity with{Position=new(選んだ値14,0,0)},
            new Numerics.World.FrameMotion(new(選んだ値10,0,0),default));
        Assert.True(Graph.TryCommit(1,out var Frames,out var FrameError),FrameError.Message);
        var Fraction=LogicalScalar.FromRatio(7,8);
        var Body=new PhysicsBodyState(new Entity(1,1),42,PhysicsMotionType.Dynamic,new(Fraction,2,-3),LogicalQuaternion.Identity,
            new PhysicsVelocity{Linear=new(Fraction,-1,2),Angular=new(0,1,0)},false,0);
        Assert.False(Body.TryExpressInMovingFrame(Frames,Source,Root,out _));
        Assert.True(Body.TryExpressInMovingFrame(Frames,Source,Target,out var Converted));
        LogicalScalar 選んだ値15;
        if(PositionOverflows){
            選んだ値15=Fraction-2*Quarter;
        }else{
            選んだ値15=Fraction;
        }
        Assert.Equal(new Logical.Vector3(選んだ値15,2,-3),Converted.Position);
        LogicalScalar 選んだ値16;
        if(PositionOverflows){
            選んだ値16=2;
        }else{
            選んだ値16=2*Quarter;
        }
        Assert.Equal(new Logical.Vector3(Fraction-選んだ値16,-1,2),Converted.Velocity.Linear);
        Assert.Equal(Body.Velocity.Angular,Converted.Velocity.Angular);
        Assert.True(Converted.TryExpressInMovingFrame(Frames,Target,Source,out var RoundTrip));
        Assert.Equal(Body,RoundTrip);
        var SourceWorld=new Runtime.Physics.DeterministicPhysicsWorld();
        var TargetWorld=new Runtime.Physics.DeterministicPhysicsWorld();
        SourceWorld.ConfigureFrameDynamics(new FrameDynamics());
        TargetWorld.ConfigureFrameDynamics(new FrameDynamics());
        var Description=PhysicsBodyDescription.CreateDynamicBox(Body.Entity,Body.Position,Logical.Vector3.One,1)
            with{Velocity=Body.Velocity};
        Assert.Equal(PhysicsUpdateStatus.Success,SourceWorld.Upsert(Description));
        Assert.True(SourceWorld.TryTransferRigidBody(Body.Entity,TargetWorld,Frames,Source,Target,out var Moved,out var Error),Error);
        Assert.Equal(Converted.Position,Moved.Position);
        Assert.Equal(Converted.Velocity,Moved.Velocity);
        Assert.False(SourceWorld.TryGetBodyState(Body.Entity,out _));
        Assert.True(TargetWorld.TryGetBodyState(Body.Entity,out var Stored));
        Assert.Equal(Moved,Stored);
    }
    [Theory,Trait("Category","Unit")][InlineData(false)][InlineData(true)]public void RotatingSiblingFramesPreserveRepresentableRigidMotionBeyondParentBounds(bool RotateAllAxes){
        var Quarter=LogicalScalar.FromRatio(1,4);
        var Half=2*Quarter;
        LogicalQuaternion Orientation;
        if(RotateAllAxes){
            Orientation=new LogicalQuaternion(Half,Half,Half,Half);
        }else{
            Orientation=HalfTurn;
        }
        var Local=new Logical.Vector3(-LogicalScalar.FromRatio(7,8),2,3);
        var Motion=new Numerics.World.FrameMotion(new(Local.R,-1,2),new(0,1,0));
        var Near=FramesAt(default);
        var Wide=FramesAt(LogicalScalar.MaxValue-3*Quarter);
        Assert.True(Near.TryTransformRigidMotion(Local,Motion,Source,Target,out var ExpectedPosition,out var ExpectedRotation,out var ExpectedMotion));
        Assert.False(Wide.TryTransformRigidMotion(Local,Motion,Source,Wide.Root,out _,out _,out _));
        Assert.True(Wide.TryTransformPoint(Local,Source,Target,out var Point));
        Assert.Equal(ExpectedPosition,Point);
        Assert.True(Wide.TryTransformRigidPoint(Local,Source,Target,out var RigidPoint,out var RigidRotation));
        Assert.Equal((ExpectedPosition,ExpectedRotation),(RigidPoint,RigidRotation));
        Assert.True(Wide.TryTransformRigidMotion(Local,Motion,Source,Target,out var Position,out var Rotation,out var Velocity));
        Assert.Equal((ExpectedPosition,ExpectedRotation,ExpectedMotion),(Position,Rotation,Velocity));
        Assert.True(Wide.TryTransformRigidMotion(Position,Velocity,Target,Source,out var ReturnedPoint,out _,out var ReturnedMotion));
        Assert.Equal((Local,Motion),(ReturnedPoint,ReturnedMotion));
        var SourceWorld=new Runtime.Physics.DeterministicPhysicsWorld();
        var TargetWorld=new Runtime.Physics.DeterministicPhysicsWorld();
        SourceWorld.ConfigureFrameDynamics(new FrameDynamics());
        TargetWorld.ConfigureFrameDynamics(new FrameDynamics());
        var Body=PhysicsBodyDescription.CreateDynamicBox(new Entity(1,1),Local,Logical.Vector3.One,1)
            with{Velocity=new PhysicsVelocity{Linear=Motion.Linear,Angular=Motion.Angular}};
        Assert.Equal(PhysicsUpdateStatus.Success,SourceWorld.Upsert(Body));
        Assert.True(SourceWorld.TryTransferRigidBody(Body.Entity,TargetWorld,Wide,Source,Target,out var Transferred,out var TransferError),TransferError);
        Assert.False(SourceWorld.TryGetBodyState(Body.Entity,out _));
        Assert.True(TargetWorld.TryGetBodyState(Body.Entity,out var Stored));
        Assert.Equal(Transferred,Stored);
        Assert.Equal((Position,Velocity.Linear,Velocity.Angular),(Stored.Position,Stored.Velocity.Linear,Stored.Velocity.Angular));
        ReferenceFrameSnapshot FramesAt(LogicalScalar Origin){
            var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
            Graph.Add(Source,Graph.Current.Root,FramePose.Identity);
            Graph.Add(Target,Graph.Current.Root,FramePose.Identity);
            var Spin=Logical.Vector3.UnitU;
            Graph.SetPose(Source,FramePose.Identity with{Position=new(Origin,0,0),Rotation=Orientation},new(new(Origin,0,0),Spin));
            Graph.SetPose(Target,FramePose.Identity with{Position=new(Origin+Half,0,0),Rotation=Orientation},new(new(Origin+Half,0,0),Spin));
            Assert.True(Graph.TryCommit(1,out var Snapshot,out var Error),Error.Message);
            return Snapshot;
        }
    }
    [Fact,Trait("Category","Unit")]public void Transfer_LeavesSourceIntactUntilCommandsAreApplied_AndContinuesInDestination(){
        var Frames=CreateFrames(Logical.Vector3.One);
        var SourceWorld=new Runtime.Physics.DeterministicPhysicsWorld();
        var TargetWorld=new Runtime.Physics.DeterministicPhysicsWorld();
        var Entity=new Entity(1,1);
        var Body=PhysicsBodyDescription.CreateDynamicBox(Entity,new(0,2,3),Logical.Vector3.One,1)with{
            RigidBody=new RigidBody{GravityFactor=0,AllowSleep=false},
            Velocity=new PhysicsVelocity{Linear=new(4,0,0),Angular=new(0,1,0)}
        };
        Assert.Equal(PhysicsUpdateStatus.Success,SourceWorld.Upsert(Body));
        SourceWorld.Step(1,64);
        TargetWorld.Step(1,64);
        SourceWorld.Commands.Impulse(2,Body.StableId,0,Entity,new(2,0,0));
        Assert.True(SourceWorld.TryGetBodyState(Entity,out var BeforeCommand));
        Assert.False(SourceWorld.TryTransferRigidBody(Entity,TargetWorld,Frames,Source,Target,out _,out _));
        Assert.True(SourceWorld.TryGetBodyState(Entity,out var StillInSource));
        Assert.Equal(BeforeCommand,StillInSource);
        Assert.False(TargetWorld.TryGetBodyState(Entity,out _));
        SourceWorld.Step(2,64);
        TargetWorld.Step(2,64);
        Assert.True(SourceWorld.TryGetBodyState(Entity,out var BeforeTransfer));
        Assert.True(BeforeTransfer.TryExpressInFrame(Frames,Source,Target,out var Expected));
        Assert.True(SourceWorld.TryTransferRigidBody(Entity,TargetWorld,Frames,Source,Target,out var Transferred,out var Error),Error);
        Assert.False(SourceWorld.TryGetBodyState(Entity,out _));
        Assert.True(TargetWorld.TryGetBodyState(Entity,out var InTarget));
        Assert.Equal(Expected,Transferred);
        Assert.Equal(Transferred,InTarget);
        TargetWorld.Step(3,64);
        Assert.True(TargetWorld.TryGetBodyState(Entity,out var Next));
        Assert.Equal(new Logical.Vector3(-6,0,0),Next.Velocity.Linear);
        Assert.Equal(Transferred.Position+Transferred.Velocity.Linear*LogicalScalar.FromRatio(1,64),Next.Position);
        TargetWorld.Reset(4);
        Assert.True(TargetWorld.TryGetBodyState(Entity,out var Reset));
        Assert.Equal(new Logical.Vector3(4,2,-3),Reset.Position);
        Assert.Equal(new Logical.Vector3(-4,0,0),Reset.Velocity.Linear);
    }
    [Fact,Trait("Category","Unit")]public void Transfer_CanInsertRepresentableBoundsWhenTheTreeAreaOverflows(){
        var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
        Graph.Add(Source,ReferenceFrameId.Root,FramePose.Identity);
        // 64 ビットでも位置は表現でき、木の面積だけが範囲を超える距離を選ぶ。
        int 選んだ値17;
        var 定数の条件2=LogicalScalar.TotalBits==64;
        if(定数の条件2){
            選んだ値17=28;
        }else{
            選んだ値17=50;
        }
        var Distance=1L<<選んだ値17;
        Graph.Add(Target,ReferenceFrameId.Root,FramePose.Identity with{Position=new(Distance,Distance,0)});
        Assert.True(Graph.TryCommit(1,out var Frames,out var FrameError),FrameError.Message);
        var SourceWorld=new Runtime.Physics.DeterministicPhysicsWorld();
        var TargetWorld=new Runtime.Physics.DeterministicPhysicsWorld();
        var Entity=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,SourceWorld.Upsert(
            PhysicsBodyDescription.CreateDynamicBox(Entity,default,Logical.Vector3.One,1)));
        Assert.Equal(PhysicsUpdateStatus.Success,TargetWorld.Upsert(
            PhysicsBodyDescription.CreateStaticBox(new Entity(2,1),default,Logical.Vector3.One)));
        Assert.Equal(PhysicsUpdateStatus.Success,TargetWorld.Upsert(
            PhysicsBodyDescription.CreateStaticBox(new Entity(3,1),new(5,0,0),Logical.Vector3.One)));
        Assert.True(SourceWorld.TryTransferRigidBody(Entity,TargetWorld,Frames,Source,Target,out var Moved,out var Error),Error);
        Assert.False(SourceWorld.TryGetBodyState(Entity,out _));
        Assert.Equal(3,TargetWorld.BodyCount);
        var Hits=new List<PhysicsOverlapHit>();
        var Query=new PhysicsAabb(Moved.Position-Logical.Vector3.One,Moved.Position+Logical.Vector3.One);
        Assert.Equal(PhysicsQueryStatus.Success,TargetWorld.Overlap(Query,PhysicsLayerMask.All,Hits).Status);
        Assert.Equal(Entity,Assert.Single(Hits).Entity);
    }
    [Fact,Trait("Category","Unit")]public void AffineProjectionCanSubtractTheCameraBeforeNarrowingTheFrameTranslation(){
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        var Eighth=LogicalScalar.FromRatio(1,8);
        Graph.Add(Source,Root,FramePose.Identity with{Position=new(LogicalScalar.MaxValue-6*Eighth,0,0)});
        Graph.Add(Target,Root,FramePose.Identity with{Position=new(LogicalScalar.MaxValue-2*Eighth,0,0)});
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        var Object=LogicalAffineTransform.Identity with{Translation=new(7*Eighth,2,3),UAxis=new(1,2,0)};
        Assert.False(Frames.TryTransformAffine(Object,Source,Root,out _));
        Assert.True(Frames.TryTransformAffine(Object,Source,Target,out var InSibling));
        Assert.Equal(Object with{Translation=new(3*Eighth,2,3)},InSibling);
        Assert.True(Frames.TryTransformTranslatedAffineRelativeTo(Object,Source,Root,new(LogicalScalar.MaxValue-Eighth,0,0),out var Relative));
        Assert.Equal(Object with{Translation=new(2*Eighth,2,3)},Relative);
        Assert.False(CreateFrames(Logical.Vector3.One).TryTransformTranslatedAffineRelativeTo(Object,Source,Target,default,out _));
        var OppositeOrigin=new Logical.Vector3(LogicalScalar.MinValue,0,0);
        Assert.False(Frames.TryTransformTranslatedAffineRelativeTo(Object,Source,Root,OppositeOrigin,out _));
        Assert.True(Frames.TryProjectTranslatedAffineRelativeToSingle(Object,Source,Root,OppositeOrigin,out var Matrix));
        Assert.Equal(MathF.ScaleB(1f,LogicalScalar.TotalBits-LogicalScalar.FractionalBits),Matrix.M41);
        Assert.Equal(2f,Matrix.M42);
        Assert.Equal(3f,Matrix.M43);
        Assert.Equal(1f,Matrix.M21);
        Assert.Equal(2f,Matrix.M22);
        Assert.False(CreateFrames(Logical.Vector3.One).TryProjectTranslatedAffineRelativeToSingle(
            Object,Source,Target,default,out var Rejected));
        Assert.Equal(default,Rejected);
    }
    [Fact,Trait("Category","Unit")]public void RaycastReturnsSourceSpaceHitsFromARotatedSibling(){
        var Frames=CreateFrames(Logical.Vector3.One);
        var TargetWorld=new Runtime.Physics.DeterministicPhysicsWorld();
        var Box=PhysicsBodyDescription.CreateStaticBox(new Entity(1,1),default,Logical.Vector3.One);
        Assert.Equal(PhysicsUpdateStatus.Success,TargetWorld.Upsert(Box));
        var Ray=new PhysicsRay(default,Logical.Vector3.UnitR,8);
        List<PhysicsRayHit>Hits=[default];
        Assert.Equal(new(PhysicsQueryStatus.Success,1),Ray.RaycastInFrame(Frames,Source,Target,TargetWorld,PhysicsLayerMask.All,Hits));
        Assert.Equal(default,Hits[0]);
        Assert.Equal(new PhysicsRayHit(Box.Entity,Box.StableId,3,new(3,0,0),-Logical.Vector3.UnitR),Hits[1]);
        Assert.Equal(new(PhysicsQueryStatus.Success,0),Ray.RaycastInFrame(Frames,Source,Target,TargetWorld,PhysicsLayerMask.FromLayer(1),Hits));
        var ScaledFrames=CreateFrames(new(2,1,1));
        Assert.Equal(new(PhysicsQueryStatus.ReferenceFrameTransformFailed,0),
            Ray.RaycastInFrame(ScaledFrames,Source,Target,TargetWorld,PhysicsLayerMask.All,Hits));
        Assert.Equal(2,Hits.Count);
    }
    [Fact,Trait("Category","Unit")]public void RaycastAcrossFramesReturnsNearestFirstWithoutDuplicateOrPartialHits(){
        var Frames=CreateFrames(Logical.Vector3.One);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        var Near=PhysicsBodyDescription.CreateStaticBox(new Entity(1,1),new(2,0,0),Logical.Vector3.One);
        var Far=PhysicsBodyDescription.CreateStaticBox(new Entity(2,1),default,Logical.Vector3.One);
        Assert.Equal(PhysicsUpdateStatus.Success,Registry.Get(Source).MutableWorld.Upsert(Near));
        Assert.Equal(PhysicsUpdateStatus.Success,Registry.Get(Target).MutableWorld.Upsert(Far));
        var Ray=new PhysicsRay(default,Logical.Vector3.UnitR,8);
        List<FramedPhysicsRayHit>Hits=[default];
        Assert.Equal(new(PhysicsQueryStatus.Success,2),
            Registry.RaycastAcrossFrames(Frames,Source,[Target,Source,Target],Ray,PhysicsLayerMask.All,Hits));
        Assert.Equal(default,Hits[0]);
        Assert.Equal(new(Source,new(Near.Entity,Near.StableId,1,new(1,0,0),-Logical.Vector3.UnitR)),Hits[1]);
        Assert.Equal(new(Target,new(Far.Entity,Far.StableId,3,new(3,0,0),-Logical.Vector3.UnitR)),Hits[2]);
        var Existing=Hits.ToArray();
        var Missing=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000006");
        Assert.Equal(new(PhysicsQueryStatus.InvalidInput,0),
            Registry.RaycastAcrossFrames(Frames,Source,[Target,Missing],Ray,PhysicsLayerMask.All,Hits));
        Assert.Equal(Existing,Hits);
    }
    [Fact,Trait("Category","Unit")]public void RaycastFindsASiblingColliderBeyondTheParentCoordinateLimit(){
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        var Quarter=LogicalScalar.FromRatio(1,4);
        Graph.Add(Source,Root,FramePose.Identity with{Position=new(LogicalScalar.MaxValue-3*Quarter,0,0)});
        Graph.Add(Target,Root,FramePose.Identity with{Position=new(LogicalScalar.MaxValue-Quarter,0,0)});
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        var TargetWorld=new Runtime.Physics.DeterministicPhysicsWorld();
        var Box=PhysicsBodyDescription.CreateStaticBox(new Entity(1,1),new(3,0,0),Logical.Vector3.One);
        Assert.Equal(PhysicsUpdateStatus.Success,TargetWorld.Upsert(Box));
        var Ray=new PhysicsRay(new(LogicalScalar.FromRatio(7,8),0,0),Logical.Vector3.UnitR,4);
        List<PhysicsRayHit>Hits=[];
        Assert.False(Frames.TryTransformPoint(Ray.Origin,Source,Root,out _));
        Assert.Equal(new(PhysicsQueryStatus.Success,1),Ray.RaycastInFrame(Frames,Source,Target,TargetWorld,PhysicsLayerMask.All,Hits));
        var Hit=Assert.Single(Hits);
        Assert.Equal(LogicalScalar.FromRatio(13,8),Hit.Distance);
        Assert.Equal(new(LogicalScalar.FromRatio(5,2),0,0),Hit.Point);
        Assert.Equal(-Logical.Vector3.UnitR,Hit.Normal);
    }
    private static ReferenceFrameSnapshot CreateFrames(Logical.Vector3 TargetScale){
        var Graph=new ReferenceFrameGraph(ReferenceFrameId.Root);
        int 選んだ値18;
        var 定数の条件1=LogicalScalar.TotalBits==64;
        if(定数の条件1){
            選んだ値18=29;
        }else{
            選んだ値18=60;
        }
        var Distance=1L<<選んだ値18;
        Graph.Add(Parent,ReferenceFrameId.Root,FramePose.Identity with{Position=new(Distance,0,0)});
        Graph.Add(Source,Parent,FramePose.Identity with{Position=new(3,0,0)});
        Graph.Add(Target,Parent,new FramePose(new(7,0,0),HalfTurn,TargetScale));
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        return Frames;
    }
    [Theory,Trait("Category","Unit")][InlineData(ColliderShape.Box,false,false)][InlineData(ColliderShape.Box,true,false)][InlineData(ColliderShape.Sphere,false,false)][InlineData(ColliderShape.Sphere,true,false)][InlineData(ColliderShape.StaticTriangleMesh,false,false)][InlineData(ColliderShape.StaticTriangleMesh,true,false)][InlineData(ColliderShape.Box,false,true)][InlineData(ColliderShape.Box,true,true)]public void SharedFloorInAnotherFrameSupportsIndependentIslands(ColliderShape Shape,bool FloorInRoot,bool Kinematic){
        Assert.Equal(Run(1),Run(2));
        (PhysicsBodyState First,PhysicsBodyState Second)Run(int Workers){
            var Root=ReferenceFrameId.Root;
            var Graph=new ReferenceFrameGraph(Root);
            Graph.Add(Target,Root,FramePose.Identity with{Position=new(2,0,0)});
            Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
            using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
            Registry.ConfigureFrameSubsteps(Target,1);
            Registry.ConfigureContactWorkers(Workers);
            Registry.ConfigureCrossFrameContacts(()=>Frames);
            Registry.BeginSynchronization();
            ReferenceFrameId FloorFrame;
            if(FloorInRoot){
                FloorFrame=Root;
            }else{
                FloorFrame=Target;
            }
            ReferenceFrameId BallFrame;
            if(FloorInRoot){
                BallFrame=Target;
            }else{
                BallFrame=Root;
            }
            var Floor=new Entity(1,1);
            var First=new Entity(2,1);
            var Second=new Entity(3,1);
            var FloorDomain=Registry.Get(FloorFrame);
            const string MeshId="cross-frame-discrete-floor";
            if(Shape==ColliderShape.StaticTriangleMesh){
                FloorDomain.MutableWorld.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh(MeshId,
                    [new(-8,0,-4),new(-8,0,4),new(8,0,4),new(8,0,-4)],[0,1,2,0,2,3]));
            }
            Logical.Vector3 FloorPosition;
            if(Shape==ColliderShape.Box){
                FloorPosition=new Logical.Vector3(0,LogicalScalar.FromRatio(-1,2),0);
            }else{
                FloorPosition=default;
            }
            Logical.Vector3 選んだ値19;
            if(Kinematic){
                選んだ値19=Logical.Vector3.UnitU;
            }else{
                選んだ値19=default;
            }
            var FloorVelocity=new PhysicsVelocity{Linear=選んだ値19};
            RigidBody?FloorBody;
            if(Kinematic){
                FloorBody=new RigidBody{Mass=1,MotionType=PhysicsMotionType.Kinematic};
            }else{
                FloorBody=null;
            }
            string?選んだ値11;
            if(Shape==ColliderShape.StaticTriangleMesh){
                選んだ値11=MeshId;
            }else{
                選んだ値11=null;
            }
            FloorDomain.ApplyBody(new(Floor,1,new Collider{
                Shape=Shape,HalfExtents=new(8,LogicalScalar.FromRatio(1,2),4),Radius=4,
                Asset=選んだ値11
            },FloorBody,FloorPosition,LogicalQuaternion.Identity,FloorVelocity));
            var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=1};
            var Moving=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.Discrete};
            int CenterInBallFrame;
            if(FloorInRoot){
                CenterInBallFrame=-2;
            }else{
                CenterInBallFrame=2;
            }
            int Height;
            if(Shape==ColliderShape.Sphere){
                Height=4;
            }else{
                Height=1;
            }
            Logical.Vector3 FirstVelocity;
            if(Shape==ColliderShape.Sphere){
                FirstVelocity=new(3,-4,0);
            }else{
                FirstVelocity=new(0,-1,0);
            }
            Logical.Vector3 SecondVelocity;
            if(Shape==ColliderShape.Sphere){
                SecondVelocity=new(-6,-8,0);
            }else{
                SecondVelocity=new(0,-2,0);
            }
            var BallDomain=Registry.Get(BallFrame);
            Assert.Equal(Workers,BallDomain.MutableWorld.ContactWorkerLimit);
            Assert.Equal(Workers,FloorDomain.MutableWorld.ContactWorkerLimit);
            BallDomain.ApplyBody(new(First,2,Sphere,Moving,new(CenterInBallFrame-3,Height,0),
                LogicalQuaternion.Identity,new(){Linear=FirstVelocity}));
            BallDomain.ApplyBody(new(Second,3,Sphere,Moving,new(CenterInBallFrame+3,Height,0),
                LogicalQuaternion.Identity,new(){Linear=SecondVelocity}));
            Registry.Step(1,64,true);
            Assert.True(Registry.World(BallFrame).TryGetBodyState(First,out var A));
            Assert.True(Registry.World(BallFrame).TryGetBodyState(Second,out var B));
            var Tolerance=LogicalScalar.FromRatio(1,1000);
            var ExpectedSpeed=FloorVelocity.Linear.U;
            Assert.True(A.Velocity.Linear.U>=ExpectedSpeed-Tolerance&&A.Velocity.Linear.U<=ExpectedSpeed+Tolerance,$"First vertical speed: {A.Velocity.Linear.U}");
            Assert.True(B.Velocity.Linear.U>=ExpectedSpeed-Tolerance&&B.Velocity.Linear.U<=ExpectedSpeed+Tolerance,$"Second vertical speed: {B.Velocity.Linear.U}");
            Assert.True(A.Position.U>Height+FirstVelocity.U/64);
            Assert.True(B.Position.U>Height+SecondVelocity.U/64);
            Assert.Equal(2,Registry.LastCrossFrameIslandCount);
            Assert.Equal(new CrossFrameContactSolveExecution(1,new(2,2,Workers),0),Registry.LastCrossFrameContactSolve);
            Assert.True(Registry.World(FloorFrame).TryGetBodyState(Floor,out var FloorState));
            Assert.Equal(FloorPosition,FloorState.Position);
            Assert.Equal(FloorVelocity,FloorState.Velocity);
            return(A,B);
        }
    }
    [Fact,Trait("Category","Unit")]public void CrossFrameSolverReportCountsOnlyLocalConstraintsJoinedToItsIslands(){
        var Root=ReferenceFrameId.Root;
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Target,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out var Frames,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frames.Contains);
        Registry.ConfigureFrameSubsteps(Target,1);
        Registry.ConfigureContactWorkers(4);
        Registry.ConfigureCrossFrameContacts(()=>Frames);
        Registry.BeginSynchronization();
        Registry.Get(Root).ApplyBody(PhysicsBodyDescription.CreateStaticBox(new(1,1),new(0,-1,0),new(5,1,5)));
        var Child=Registry.Get(Target);
        Child.ApplyBody(PhysicsBodyDescription.CreateStaticBox(new(2,1),new(20,-1,0),new(5,1,5)));
        var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=1};
        var Dynamic=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false};
        var Height=LogicalScalar.FromRatio(3,4);
        Child.ApplyBody(new(new(3,1),3,Sphere,Dynamic,new(0,Height,0),LogicalQuaternion.Identity,default));
        Child.ApplyBody(new(new(4,1),4,Sphere,Dynamic,new(0,Height+LogicalScalar.FromRatio(7,4),0),LogicalQuaternion.Identity,default));
        Child.ApplyBody(new(new(5,1),5,Sphere,Dynamic,new(20,Height,0),LogicalQuaternion.Identity,default));
        Registry.Step(1,64,true);
        Assert.Equal(2,Child.MutableWorld.LastContactSolve!.Value.ConstraintCount);
        Assert.Equal(new CrossFrameContactSolveExecution(1,new(1,1,4),1),Registry.LastCrossFrameContactSolve);
        Assert.False(Registry.LastCrossFrameContactSolve!.Value.Solve.UsedParallelDispatch);
        Registry.BeginSynchronization();
        Registry.Step(2,64,false);
        Assert.Null(Registry.LastCrossFrameContactSolve);
    }
}
[RunsAfter(typeof(SnapshotSpaceSpawn))]
internal struct PhysicsStableIdSpawn:ISystem{
    public void Spawn(ref PhysicsStableId StableId){}
}
