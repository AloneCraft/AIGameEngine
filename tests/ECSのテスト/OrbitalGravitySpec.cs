using System.Globalization;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.World;
using Xunit.Abstractions;
using Orbit=CSharpGameEngine.Runtime.Physics.Physics<CSharpGameEngine.Numerics.LogicalScalar>;

namespace CSharpGameEngine.Entities.Tests;

public sealed class OrbitalGravitySpec(ITestOutputHelper Output) {
    [Theory]
    [InlineData(1800,20,500)]
    [InlineData(900,6,130)]
    public void DirectGravityKeepsEarthMoonOrbitBoundForOneYear(int Seconds,int RadialLimit,int EndpointLimit){
        // JPL DE440 の GM。積分する単位は km と s。初期条件は比較用の円軌道。
        var Earth=LogicalScalar.ParseInvariant("398600.435507");
        var Moon=LogicalScalar.ParseInvariant("4902.800118");
        var Distance=LogicalScalar.FromInt64(384_400);
        var Sum=Earth+Moon;
        Assert.True(LogicalScalar.TrySquareRoot(Sum/Distance,out var Speed));
        var EarthOffset=Distance*(Moon/Sum);
        var Momentum=(Moon/(1+Moon/Earth))*Speed;
        Orbit.OrbitalBody[] Bodies=[Body(1,Earth,-EarthOffset,0,-Momentum),Body(2,Moon,Distance-EarthOffset,0,Momentum)];
        var Scratch=new Orbit.OrbitalBody[2];
        const int Year=31_557_600;
        var Steps=Year/Seconds;
        var Mu=Number(Sum);
        var Radius=Number(Distance);
        var ReferenceEnergy=-Mu/(2*Radius);
        var ReferenceAngular=Radius*Number(Speed);
        double MaxRadiusError=0,MaxEnergyError=0,MaxAngularError=0;
        double X=Radius,Y=0;
        for(int Tick=1;Tick<=Steps;Tick++){
            Assert.Equal(OrbitalStepStatus.Success,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,Seconds,Scratch));
            if(Tick%48!=0&&Tick!=Steps){continue;}
            Assert.Equal(default,Bodies[0].ScaledMomentum.Primary.R+Bodies[1].ScaledMomentum.Primary.R);
            Assert.Equal(default,Bodies[0].ScaledMomentum.Primary.U+Bodies[1].ScaledMomentum.Primary.U);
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

    [Fact]
    public void ThreeBodyKicksAreReversibleAndAccelerationIncludesBothNeighbours(){
        Orbit.OrbitalBody[] Bodies=[Body(1,4,-2,0,1),Body(2,2,0,0,0),Body(3,12,2,0,-1)];
        var Initial=Bodies.ToArray();
        var Scratch=new Orbit.OrbitalBody[3];
        Assert.Equal(OrbitalStepStatus.Success,Orbit.GetOrbitalAcceleration<ProfileScalarMath>(Bodies,1,out var Acceleration));
        Assert.Equal(LogicalScalar.FromInt64(2),Acceleration.R);
        var Step=LogicalScalar.FromRatio(1,32);
        for(int I=0;I<8;I++){Assert.Equal(OrbitalStepStatus.Success,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,Step,Scratch));}
        for(int I=0;I<8;I++){Assert.Equal(OrbitalStepStatus.Success,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,-Step,Scratch));}
        Assert.Equal(Initial,Bodies);
    }

    [Fact]
    public void FailedSecondKickLeavesOriginalStateAvailableForARetry(){
        Orbit.OrbitalBody[] Bodies=[Body(1,1,0,0,0),Body(2,1,1,0,0)];
        var Initial=Bodies.ToArray();
        var Scratch=new Orbit.OrbitalBody[2];
        Assert.Equal(OrbitalStepStatus.CoincidentBodies,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,1,Scratch));
        Assert.Equal(Initial,Bodies);
        Assert.Equal(OrbitalStepStatus.InvalidInput,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,1,Bodies));
        Assert.Equal(Initial,Bodies);
        Assert.Equal(OrbitalStepStatus.Success,Orbit.StepOrbitalGravity<ProfileScalarMath>(Bodies,LogicalScalar.FromRatio(1,2),Scratch));
    }

    [Fact]
    public void PublishesIntegratedTranslationVelocityAndAccelerationInMetres(){
        var Root=ReferenceFrameId.Root;
        var Frame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000081");
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Frame,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out _,out var Error),Error.Message);
        Orbit.OrbitalBody[] Bodies=[Body(1,1,2,0,0),Body(2,4,4,0,0)];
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
