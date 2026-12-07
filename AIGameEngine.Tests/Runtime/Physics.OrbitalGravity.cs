using System.Globalization;
using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Numerics.World;
using AIGameEngine.Numerics.World.Terrain;
using Xunit.Abstractions;
using Orbit=AIGameEngine.Runtime.Physics.Physics<AIGameEngine.Numerics.LogicalScalar>;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed partial class Physics(ITestOutputHelper Output){
    [Fact,Trait("Category","Unit")]public void OrbitalDiagnosticsKeepMomentumBelowThePrimaryDoubleResolution(){
        Physics<double>.OrbitalBody[]Bodies=[
            new(1,1e16,new(1,0,0),new(new(0,1e16,0),new(0,1,0))),
            new(2,1e16,new(2,0,0),new(new(0,-1e16,0),default)),
        ];
        Assert.Equal(OrbitalStepStatus.Success,
            Physics<double>.GetOrbitalConservation<FloatingPointMath<double>>(Bodies,default,out var Values));
        Assert.Equal(1d,Values.LinearMomentum.Primary.U);
    }
    [Fact,Trait("Category","Unit")]public void OrbitalDiagnosticsReportConservationInTheChosenInertialFrame(){
        Orbit.OrbitalBody[]Bodies=[Body(1,2,3,0,4),Body(2,4,7,0,-8)];
        var Initial=Bodies.ToArray();
        Assert.Equal(OrbitalStepStatus.Success,Orbit.GetOrbitalConservation<ProfileScalarMath>(Bodies,default,out var Values));
        Assert.Equal(-4,Values.LinearMomentum.Primary.U);
        Assert.Equal(default,Values.LinearMomentum.Residual);
        Assert.Equal(-44,Values.AngularMomentum.F);
        Assert.Equal(12,Values.KineticEnergy);
        Assert.Equal(-2,Values.PotentialEnergy);
        Assert.Equal(10,Values.TotalEnergy);
        Assert.Equal(OrbitalStepStatus.Success,Orbit.GetOrbitalConservation<ProfileScalarMath>(Bodies,new(10,0,0),out var Shifted));
        Assert.Equal(Values with{AngularMomentum=new(0,0,-4)},Shifted);
        Assert.Equal(Initial,Bodies);
        Bodies[1]=Bodies[1]with{Position=Bodies[0].Position};
        Assert.Equal(OrbitalStepStatus.CoincidentBodies,Orbit.GetOrbitalConservation<ProfileScalarMath>(Bodies,default,out var Invalid));
        Assert.Equal(default,Invalid);
    }
    [Theory,Trait("Category","Unit")][InlineData(1800,20,500)][InlineData(900,6,130)]public void DirectGravityKeepsEarthMoonOrbitBoundForOneYear(int Seconds,int RadialLimit,int EndpointLimit){
        // JPL DE440 の GM。積分する単位は km と s。初期条件は比較用の円軌道。
        var Earth=LogicalScalar.ParseInvariant("398600.435507");
        var Moon=LogicalScalar.ParseInvariant("4902.800118");
        var Distance=LogicalScalar.FromInt64(384_400);
        var Sum=Earth+Moon;
        Assert.True(LogicalScalar.TrySquareRoot(Sum/Distance,out var Speed));
        var EarthOffset=Distance*(Moon/Sum);
        var Momentum=(Moon/(1+Moon/Earth))*Speed;
        Orbit.OrbitalBody[]Bodies=[Body(1,Earth,-EarthOffset,0,-Momentum),Body(2,Moon,Distance-EarthOffset,0,Momentum)];
        var Scratch=new Orbit.OrbitalBody[2];
        const int Year=31_557_600;
        var Steps=Year/Seconds;
        var Mu=Number(Sum);
        var Radius=Number(Distance);
        var ReferenceEnergy=-Mu/(2*Radius);
        var ReferenceAngular=Radius*Number(Speed);
        Assert.Equal(OrbitalStepStatus.Success,Orbit.GetOrbitalConservation<ProfileScalarMath>(Bodies,default,out var Initial));
        double MaxRadiusError=0,MaxEnergyError=0,MaxAngularError=0;
        double X=Radius,Y=0;
        for(int Tick=1;Tick<=Steps;Tick++){
            Assert.Equal(OrbitalStepStatus.Success,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,Seconds,Scratch));
            if(Tick%48!=0&&Tick!=Steps){continue;}
            Assert.Equal(default,Bodies[0].ScaledMomentum.Primary.R+Bodies[1].ScaledMomentum.Primary.R);
            Assert.Equal(default,Bodies[0].ScaledMomentum.Primary.U+Bodies[1].ScaledMomentum.Primary.U);
            Assert.Equal(OrbitalStepStatus.Success,Orbit.GetOrbitalConservation<ProfileScalarMath>(Bodies,default,out var Current));
            Assert.Equal(Initial.LinearMomentum,Current.LinearMomentum);
            Assert.InRange(Math.Abs(Number((Current.TotalEnergy-Initial.TotalEnergy)/Initial.TotalEnergy)),0,2e-6);
            Assert.InRange(Math.Abs(Number((Current.AngularMomentum.F-Initial.AngularMomentum.F)/Initial.AngularMomentum.F)),0,1e-6);
            Assert.True(Orbit.TryGetOrbitalVelocity<ProfileScalarMath>(Bodies[0],out var First));
            Assert.True(Orbit.TryGetOrbitalVelocity<ProfileScalarMath>(Bodies[1],out var Second));
            X=Number(Bodies[1].Position.R-Bodies[0].Position.R);
            Y=Number(Bodies[1].Position.U-Bodies[0].Position.U);
            var VX=Number(Second.R-First.R);
            var VY=Number(Second.U-First.U);
            var Separation=Math.Sqrt(X*X+Y*Y);
            var Energy=(VX*VX+VY*VY)/2-Mu/Separation;
            MaxRadiusError=Math.Max(MaxRadiusError,Math.Abs(Separation-Radius));
            MaxEnergyError=Math.Max(MaxEnergyError,Math.Abs((Energy-ReferenceEnergy)/ReferenceEnergy));
            MaxAngularError=Math.Max(MaxAngularError,Math.Abs((X*VY-Y*VX-ReferenceAngular)/ReferenceAngular));
        }
        var Phase=Math.Sqrt(Mu/Radius)/Radius*Seconds*Steps;
        var EndpointError=Math.Sqrt(Math.Pow(X-Radius*Math.Cos(Phase),2)+Math.Pow(Y-Radius*Math.Sin(Phase),2));
        Output.WriteLine($"Logical{LogicalScalar.TotalBits}, dt {Seconds} s: radial {MaxRadiusError:F4} km, endpoint {EndpointError:F4} km, relative energy {MaxEnergyError:E4}, angular momentum {MaxAngularError:E4}.");
        Assert.InRange(MaxRadiusError,0,RadialLimit);
        Assert.InRange(EndpointError,0,EndpointLimit);
        Assert.InRange(MaxEnergyError,0,2e-6);
        Assert.InRange(MaxAngularError,0,1e-6);
    }
    [Fact,Trait("Category","Unit")]public void TerrainCoverageFollowsTheEarthMoonOrbitAfterThirtyDays(){
        const int TickRate=64;
        const int OrbitStepSeconds=900;
        const ulong Epoch=30UL*86_400*TickRate;
        var EarthMu=LogicalScalar.ParseInvariant("398600.435507");
        var MoonMu=LogicalScalar.ParseInvariant("4902.800118");
        var DistanceKm=LogicalScalar.FromInt64(384_400);
        var Sum=EarthMu+MoonMu;
        Assert.True(LogicalScalar.TrySquareRoot(Sum/DistanceKm,out var Speed));
        var EarthOffset=DistanceKm*(MoonMu/Sum);
        var Momentum=(MoonMu/(1+MoonMu/EarthMu))*Speed;
        Orbit.OrbitalBody[]Bodies=[
            Body(1,EarthMu,-EarthOffset,0,-Momentum),
            Body(2,MoonMu,DistanceKm-EarthOffset,0,Momentum)
        ];
        Assert.Equal(OrbitalStepStatus.Success,Runtime.Physics.OrbitalTimeline.Create(Bodies,0,TickRate,OrbitStepSeconds*TickRate,1000,out var Timeline));
        Assert.NotNull(Timeline);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(0,0,out var Origin));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(Epoch,0,out var EarthStart));
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(Epoch,1,out var MoonStart));
        var Separation=MoonStart.Position-EarthStart.Position;
        var DistanceR=Number(Separation.R/1000);
        var DistanceU=Number(Separation.U/1000);
        var SeparationKm=Math.Sqrt(DistanceR*DistanceR+DistanceU*DistanceU);
        Assert.InRange(SeparationKm,384_390,384_410);
        Assert.NotEqual(Origin.Velocity,EarthStart.Velocity);
        Assert.NotEqual(default,EarthStart.Acceleration);
        var Root=ReferenceFrameId.Root;
        var Earth=ReferenceFrameId.Parse("00000000-0000-5000-8000-0000000000a1");
        var Moon=ReferenceFrameId.Parse("00000000-0000-5000-8000-0000000000a2");
        var Graph=new ReferenceFrameGraph(Root);
        AddFrame(Earth,EarthStart);
        AddFrame(Moon,MoonStart);
        Assert.True(Graph.TryCommit(Epoch,out _,out var Error),Error.Message);
        using var Registry=new Runtime.Physics.PhysicsDomainRegistry(Frame=>Graph.Current.Contains(Frame));
        var EarthBody=new Entity(1,1);
        var MoonBody=new Entity(2,1);
        var Ball=new Entity(3,1);
        Registry.ConfigureOrbitalTimeline(Graph,Timeline,[new(Root,EarthBody,new(Earth,0)),new(Root,MoonBody,new(Moon,1))]);
        Registry.ConfigureFrameSubsteps(Earth,1);
        Registry.ConfigureCrossFrameContacts(()=>Graph.Current,1);
        Registry.BeginSynchronization();
        var Radius=LogicalScalar.FromInt64(6_371_000);
        var InertBody=new RigidBody{Mass=1,GravityFactor=0,AllowSleep=false};
        var RootDomain=Registry.Get(Root);
        RootDomain.ApplyBody(new(EarthBody,1,new Collider{Shape=ColliderShape.Sphere,Radius=Radius,CollidesWith=PhysicsLayerMask.None},
            InertBody,EarthStart.Position,LogicalQuaternion.Identity,default));
        RootDomain.ApplyBody(new(MoonBody,2,new Collider{Shape=ColliderShape.Sphere,Radius=1_737_400,CollidesWith=PhysicsLayerMask.None},
            InertBody,MoonStart.Position,LogicalQuaternion.Identity,default));
        var Surface=Registry.Get(Earth);
        var World=Surface.MutableWorld;
        var StartingVelocity=new Logical.Vector3(1024,0,0);
        Surface.ApplyBody(new(Ball,3,new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,200),Layer=new(2)},
            new RigidBody{Mass=LogicalScalar.FromRatio(41,10_000),GravityFactor=0,AllowSleep=false,Ccd=PhysicsCcdMode.ContinuousDynamic},
            new(1,Radius+1,-2),LogicalQuaternion.Identity,new(){Linear=StartingVelocity}));
        var Settings=new TerrainSettings(TerrainShape.Sphere,default,Radius,8,20,HeightRangeMeters:0);
        var Entities=new Dictionary<TerrainCellKey,Entity>();
        using var Region=new PhysicsTerrainRegion(Registry,Earth,Settings,FlatTerrainHeightField.Instance,"lunar/earth",
            Key=>{
                if(!Entities.TryGetValue(Key,out var Entity)){Entities.Add(Key,Entity=new Entity(100+Entities.Count,1));}
                return Entity;
            },32,new PhysicsMaterial());
        var Delta=LogicalScalar.FromRatio(1,TickRate);
        var Expected=StartingVelocity;
        HashSet<ulong>HitCells=[];
        List<PhysicsRayHit>Hits=[];
        for(var Tick=Epoch+1;Tick<=Epoch+TickRate;Tick++){
            var Frames=Graph.Current;
            Assert.True(Frames.TryGetFrameDynamics(Earth,out var Dynamics));
            Expected-=Dynamics.Acceleration.Linear*Delta;
            Assert.Equal(PhysicsUpdateStatus.Success,Region.SynchronizeForBody(Frames,Ball,Delta));
            Registry.Step(Tick,TickRate,true);
            Assert.Equal(Tick,Graph.Current.Tick);
            Assert.True(World.TryGetBodyState(Ball,out var State));
            Assert.Equal(Expected,State.Velocity.Linear);
            Hits.Clear();
            Assert.Equal(PhysicsQueryStatus.Success,World.Raycast(new(State.Position,-Logical.Vector3.UnitU,2),
                PhysicsLayerMask.FromLayer(0),Hits).Status);
            HitCells.Add(Assert.Single(Hits).StableId);
            Assert.Equal(Region.ActiveCellCount,World.Shapes.Count);
            Assert.Equal(Region.ActiveCellCount+1,World.BodyCount);
        }
        Assert.NotEqual(StartingVelocity,Expected);
        Assert.True(HitCells.Count>50);
        Assert.Equal(OrbitalStepStatus.Success,Timeline.Sample(Epoch+TickRate,0,out var EarthEnd));
        Assert.NotEqual(EarthStart.Velocity,EarthEnd.Velocity);
        Assert.Equal(EarthEnd.Position,Graph.Current.GetPose(Earth).Position);
        Output.WriteLine($"Logical{LogicalScalar.TotalBits}: day-30 separation {SeparationKm:F3} km, "+
            $"Earth starting acceleration {EarthStart.Acceleration}, contact candidates verified under {HitCells.Count} cells.");
        void AddFrame(ReferenceFrameId Frame,OrbitalFrameSample Sample){
            var Pose=FramePose.Identity with{Position=Sample.Position};
            Graph.Add(Frame,Root,Pose);
            Graph.SetPose(Frame,Pose,new(Sample.Velocity,default),new(Sample.Acceleration,default));
        }
    }
    [Fact,Trait("Category","Unit")]public void ThreeBodyKicksAreReversibleAndAccelerationIncludesBothNeighbours(){
        Orbit.OrbitalBody[]Bodies=[Body(1,4,-2,0,1),Body(2,2,0,0,0),Body(3,12,2,0,-1)];
        var Initial=Bodies.ToArray();
        var Scratch=new Orbit.OrbitalBody[3];
        Assert.Equal(OrbitalStepStatus.Success,Orbit.GetOrbitalAcceleration<ProfileScalarMath>(Bodies,1,out var Acceleration));
        Assert.Equal(LogicalScalar.FromInt64(2),Acceleration.R);
        var Step=LogicalScalar.FromRatio(1,32);
        for(int I=0;I<8;I++){Assert.Equal(OrbitalStepStatus.Success,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,Step,Scratch));}
        for(int I=0;I<8;I++){Assert.Equal(OrbitalStepStatus.Success,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,-Step,Scratch));}
        Assert.Equal(Initial,Bodies);
    }
    [Fact,Trait("Category","Unit")]public void FailedSecondKickLeavesOriginalStateAvailableForARetry(){
        Orbit.OrbitalBody[]Bodies=[Body(1,1,0,0,0),Body(2,1,1,0,0)];
        var Initial=Bodies.ToArray();
        var Scratch=new Orbit.OrbitalBody[2];
        Assert.Equal(OrbitalStepStatus.CoincidentBodies,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,1,Scratch));
        Assert.Equal(Initial,Bodies);
        Assert.Equal(OrbitalStepStatus.InvalidInput,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,1,Bodies));
        Assert.Equal(Initial,Bodies);
        Assert.Equal(OrbitalStepStatus.Success,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,LogicalScalar.FromRatio(1,2),Scratch));
    }
    [Fact,Trait("Category","Unit")]public void PublishesIntegratedTranslationVelocityAndAccelerationInMetres(){
        var Root=ReferenceFrameId.Root;
        var Frame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000081");
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Frame,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out _,out var Error),Error.Message);
        Orbit.OrbitalBody[]Bodies=[Body(1,1,2,0,0),Body(2,4,4,0,0)];
        var Scratch=new Orbit.OrbitalBody[2];
        Assert.Equal(OrbitalStepStatus.Success,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,LogicalScalar.FromRatio(1,4),Scratch));
        Assert.Equal(OrbitalStepStatus.Success,OrbitalReferenceFrames.Enqueue(Graph,Frame,Root,Bodies,0,1000));
        Assert.True(Graph.TryCommit(2,out var Snapshot,out Error),Error.Message);
        Assert.True(Snapshot.TryGetFrameDynamics(Frame,out var Dynamics));
        Assert.True(Snapshot.TryTransformRigidMotion(default,default,Frame,Root,out var Position,out _,out var Motion));
        Assert.Equal(Bodies[0].Position.R*1000,Position.R);
        Assert.True(Orbit.TryGetOrbitalVelocity<ProfileScalarMath>(Bodies[0],out var Velocity));
        Assert.Equal(Velocity.R*1000,Motion.Linear.R);
        Assert.Equal(OrbitalStepStatus.Success,Orbit.GetOrbitalAcceleration<ProfileScalarMath>(Bodies,0,out var Gravity));
        Assert.Equal(Gravity.R*1000,Dynamics.Acceleration.Linear.R);
    }
    private static Orbit.OrbitalBody Body(ulong Id,LogicalScalar Mu,LogicalScalar R,LogicalScalar U,LogicalScalar MomentumU)=>
        new(Id,Mu,new(R,U,0),new(new(0,MomentumU,0),default));
    private static double Number(LogicalScalar Value)=>double.Parse(Value.ToStringInvariant(),CultureInfo.InvariantCulture);
}
