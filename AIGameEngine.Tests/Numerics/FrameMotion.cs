using System.Globalization;
using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
using AIGameEngine.Numerics.World;
using Xunit.Abstractions;
namespace AIGameEngine.Tests;
using AIGameEngine.Numerics;
public sealed class FrameMotion(ITestOutputHelper Output){
    [Fact,Trait("Category","Unit")]public void EnqueuedOrbitalMotionUsesMetresPerSecondAndDoesNotLeakIntoOrbitLocalSpace(){
        var Root=ReferenceFrameId.Root;
        var Orbit=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000041");
        var Tile=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000042");
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Orbit,Root,FramePose.Identity);
        Graph.Add(Tile,Orbit,FramePose.Identity with{Position=new(6_371_000,0,0)});
        Assert.True(Graph.TryCommit(1,out _,out var Error),Error.Message);
        long 選んだ値;
        var 定数の条件1=LogicalScalar.TotalBits==64;
        if(定数の条件1){
            選んだ値=100_000_000;
        }else{
            選んだ値=149_597_870_700;
        }
        var Axis=LogicalScalar.FromInt64(選んだ値);
        var Provider=new KeplerFramePoseProvider(Orbit,new(Axis,0,0,0,0,0,
            LogicalScalar.ParseInvariant("0.00000000332"),2));
        const int Rate=60;
        Assert.True(Provider.TryEnqueueMotion(Graph,ReferenceFrameTime.Fixed(2),Rate,out var State,out var OrbitError),OrbitError.Message);
        Assert.True(Graph.TryCommit(2,out var Frames,out Error),Error.Message);
        Assert.True(Frames.TryTransformRigidMotion(default,default,Tile,Root,out var Position,out _,out var Motion));
        Assert.Equal(State.Pose.Position+new Logical.Vector3(6_371_000,0,0),Position);
        Assert.Equal(State.Velocity*Rate,Motion.Linear);
        Assert.Equal(default,Motion.Angular);
        Assert.True(Frames.TryTransformRigidMotion(default,default,Tile,Orbit,out _,out _,out var LocalMotion));
        Assert.Equal(default,LocalMotion);
        Assert.True(Frames.TryTransformRigidMotion(Position,Motion,Root,Tile,out var Back,out _,out var Relative));
        Assert.Equal(default,Back);
        Assert.Equal(default,Relative);
    }
    [Fact,Trait("Category","Unit")]public void RigidMotionRotatesLocalVelocityAndAddsParentAngularVelocityAtThePoint(){
        var Root=ReferenceFrameId.Root;
        var Frame=ReferenceFrameId.Parse("00000000-0000-5000-8000-000000000043");
        var Graph=new ReferenceFrameGraph(Root);
        Graph.Add(Frame,Root,FramePose.Identity);
        Assert.True(Graph.TryCommit(1,out _,out var Error),Error.Message);
        Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,LogicalMath.Pi/2,out var QuarterTurn));
        Graph.SetPose(Frame,new FramePose(new(100,20,30),QuarterTurn,Logical.Vector3.One),new(new(10,0,0),new(0,1,0)));
        Assert.True(Graph.TryCommit(2,out var Frames,out Error),Error.Message);
        var LocalPoint=new Logical.Vector3(3,0,0);
        var LocalMotion=new Numerics.World.FrameMotion(new(0,0,2),new(2,0,0));
        Assert.True(Frames.TryTransformRigidMotion(LocalPoint,LocalMotion,Frame,Root,out var Point,out _,out var Motion));
        Close(Point,new(100,20,27));
        Close(Motion.Linear,new(9,0,0));
        Close(Motion.Angular,new(0,1,-2));
        Assert.True(Frames.TryTransformRigidMotion(Point,Motion,Root,Frame,out var Back,out _,out var Restored));
        Close(Back,LocalPoint);
        Close(Restored.Linear,LocalMotion.Linear);
        Close(Restored.Angular,LocalMotion.Angular);
        static void Close(Logical.Vector3 Value,Logical.Vector3 Expected){
            var Limit=LogicalScalar.FromRatio(1,1_000_000);
            var Difference=Value-Expected;
            Assert.True(Difference.R>=-Limit&&Difference.R<=Limit&&Difference.U>=-Limit&&Difference.U<=Limit&&
                Difference.F>=-Limit&&Difference.F<=Limit,$"Expected {Expected}, got {Value}.");
        }
    }
    [Theory,Trait("Category","Unit")][InlineData(1,false)][InlineData(1,true)][InlineData(-1,false)][InlineData(0,false)]public void LunarFrameVelocityFollowsItsPositionAcrossTheEpoch(int TimeScale,bool Retrograde){
        // 地月系の代表値。1 tick = 1 時間、位置は m、速度は m/tick。
        const double Axis=384_400_000;
        const long Century=876_600;
        const ulong Epoch=Century+8;
        LogicalScalar 前の値=LogicalScalar.FromInt64((long)Axis);
        LogicalScalar 前の値2=LogicalScalar.ParseInvariant("0.0549");
        LogicalScalar 選んだ値;
        if(Retrograde){
            選んだ値=LogicalMath.Pi;
        }else{
            選んだ値=default;
        }
        var Orbit=new KeplerOrbit(前の値,前の値2,
            選んだ値,default,default,LogicalScalar.ParseInvariant("0.23"),LogicalScalar.ParseInvariant("0.009582"),Epoch);
        var Provider=new KeplerFramePoseProvider(ReferenceFrameId.Root,Orbit);
        KeplerFrameState At(ulong Tick){
            Assert.True(Provider.TryEvaluate(new(Tick,LogicalScalar.FromInt64(TimeScale)),out var State,out var Error),Error.Message);
            return State;
        }
        static double Value(LogicalScalar Scalar)=>double.Parse(Scalar.ToStringInvariant(),CultureInfo.InvariantCulture);
        var Eccentricity=Value(Orbit.Eccentricity);
        var Rate=Value(Orbit.MeanMotionPerTick)*TimeScale;
        var Mu=Rate*Rate*Axis*Axis*Axis;
        var ExpectedEnergy=-Mu/(2*Axis);
        double 前の値3=Axis*Axis*Rate*Math.Sqrt(1-Eccentricity*Eccentricity);
        double 選んだ値2;
        if(Retrograde){
            選んだ値2=-1;
        }else{
            選んだ値2=1;
        }
        var ExpectedMomentum=前の値3*選んだ値2;
        double PositionError=0,VelocityError=0,EnergyError=0,MomentumError=0;
        foreach(long Offset in new[]{-Century,-27381L,-24,-1,0,1,24,27381L,Century}){
            var Tick=(ulong)((long)Epoch+Offset);
            var State=At(Tick);
            var Previous=At(Tick-1).Pose.Position;
            var Next=At(Tick+1).Pose.Position;
            var X=Value(State.Pose.Position.R);
            var Z=Value(State.Pose.Position.F);
            // 独立な二分法で保存済みの軌道要素を伝播する（製品は固定小数点のニュートン法）。
            var Mean=Math.IEEERemainder(Value(Orbit.MeanAnomalyAtEpoch)+Rate*Offset,Math.Tau);
            var Low=-Math.PI;
            var High=Math.PI;
            for(int I=0;I<56;I++){
                var Mid=(Low+High)*.5;
                if(Mid-Eccentricity*Math.Sin(Mid)<Mean){Low=Mid;}else{High=Mid;}
            }
            var Anomaly=(Low+High)*.5;
            var ReferenceX=Axis*(Math.Cos(Anomaly)-Eccentricity);
            double 前の値4=Axis*Math.Sqrt(1-Eccentricity*Eccentricity)*Math.Sin(Anomaly);
            double 選んだ値3;
            if(Retrograde){
                選んだ値3=-1;
            }else{
                選んだ値3=1;
            }
            var ReferenceZ=前の値4*選んだ値3;
            PositionError=Math.Max(PositionError,Math.Sqrt(Math.Pow(X-ReferenceX,2)+Math.Pow(Z-ReferenceZ,2)));
            if(TimeScale==0){
                Assert.Equal(Previous,Next);
                Assert.Equal(Previous,At(Epoch).Pose.Position);
                Assert.Equal(Logical.Vector3.Zero,State.Velocity);
                continue;
            }
            var Vx=Value(State.Velocity.R);
            var Vz=Value(State.Velocity.F);
            var Dx=(Value(Next.R)-Value(Previous.R))*.5-Vx;
            var Dz=(Value(Next.F)-Value(Previous.F))*.5-Vz;
            VelocityError=Math.Max(VelocityError,Math.Sqrt((Dx*Dx+Dz*Dz)/(Vx*Vx+Vz*Vz)));
            var Radius=Math.Sqrt(X*X+Z*Z);
            var Energy=(Vx*Vx+Vz*Vz)*.5-Mu/Radius;
            EnergyError=Math.Max(EnergyError,Math.Abs(Energy/ExpectedEnergy-1));
            var Momentum=X*Vz-Z*Vx;
            MomentumError=Math.Max(MomentumError,Math.Abs(Momentum/ExpectedMomentum-1));
        }
        Output.WriteLine($"Logical{LogicalScalar.TotalBits}, time scale {TimeScale}, retrograde {Retrograde}, position error (m)={PositionError:E7}, relative errors: velocity={VelocityError:E7}, orbital energy={EnergyError:E7}, signed angular momentum={MomentumError:E7}");
        // 各周回で 2π の固定小数点端数が蓄積し得る。倍精度照合の位相の丸めも見込む。
        var Turns=Math.Ceiling(Century*Math.Abs(Rate)/Math.Tau);
        var PositionTolerance=.01+2*Axis*(1+Turns)*Math.ScaleB(1,-LogicalScalar.FractionalBits);
        Assert.InRange(PositionError,0,PositionTolerance);
        // 中心差分は二次精度。解析的な保存量の照合には差分誤差を含まない。
        Assert.InRange(VelocityError,0,3e-5);
        Assert.InRange(EnergyError,0,1e-6);
        Assert.InRange(MomentumError,0,1e-6);
    }
}
