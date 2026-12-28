using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.World;
using Fixed64=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q32_32>;

namespace AIGameEngine.ECSのテスト;

public sealed class NumericsAndPhysicsPhase5Spec {
    [Fact]
    public void Vector3TryOperationsSucceedAndDetectOverflowWithoutThrowing(){
        var A=new Logical.Vector3(LogicalScalar.FromInt64(3),LogicalScalar.FromInt64(4),LogicalScalar.FromInt64(0));
        var B=new Logical.Vector3(LogicalScalar.FromInt64(1),LogicalScalar.FromInt64(-2),LogicalScalar.FromInt64(5));
        Assert.True(Logical.Vector3.TryAdd(A,B,out var Sum));
        Assert.Equal(new Logical.Vector3(LogicalScalar.FromInt64(4),LogicalScalar.FromInt64(2),LogicalScalar.FromInt64(5)),Sum);
        Assert.True(Logical.Vector3.TrySubtract(A,B,out var Diff));
        Assert.Equal(new Logical.Vector3(LogicalScalar.FromInt64(2),LogicalScalar.FromInt64(6),LogicalScalar.FromInt64(-5)),Diff);
        Assert.True(Logical.Vector3.TryMultiply(A,LogicalScalar.FromInt64(2),out var Scaled));
        Assert.Equal(new Logical.Vector3(LogicalScalar.FromInt64(6),LogicalScalar.FromInt64(8),LogicalScalar.Zero),Scaled);
        Assert.True(Logical.Vector3.TryDot(A,B,out var Dot));
        Assert.Equal(LogicalScalar.FromInt64(-5),Dot);
        Assert.True(Logical.Vector3.TryCross(Logical.Vector3.UnitR,Logical.Vector3.UnitU,out var Cross));
        Assert.Equal(Logical.Vector3.UnitF,Cross);
        Assert.True(A.TryLengthSquared(out var LenSq));
        Assert.Equal(LogicalScalar.FromInt64(25),LenSq);

        var Huge=new Logical.Vector3(LogicalScalar.MaxValue,LogicalScalar.Zero,LogicalScalar.Zero);
        Assert.False(Logical.Vector3.TryAdd(Huge,Huge,out _));
        Assert.False(Logical.Vector3.TryMultiply(Huge,LogicalScalar.FromInt64(2),out _));
        Assert.False(Logical.Vector3.TryDot(Huge,Huge,out _));
        Assert.False(Huge.TryLengthSquared(out _));
        Assert.False(Huge.TryNormalize(out _));
    }

    [Fact]
    public void FramePoseDetectsOverflowWithoutThrowing(){
        var Pose=new FramePose(
            new Logical.Vector3(LogicalScalar.MaxValue,LogicalScalar.Zero,LogicalScalar.Zero),
            LogicalQuaternion.Identity,
            Logical.Vector3.One);
        Assert.False(Pose.TryTransformPoint(new Logical.Vector3(LogicalScalar.One,LogicalScalar.Zero,LogicalScalar.Zero),out _));
        Assert.False(Pose.TryInverseTransformPoint(new Logical.Vector3(LogicalScalar.MinValue,LogicalScalar.Zero,LogicalScalar.Zero),out _));
    }

    [Fact]
    public void WaterFlowSolverUsesInjectedGravity(){
        static Fixed64 F(string Text)=>Fixed64Math.Narrow(LogicalScalar.ParseInvariant(Text));
        var Cell=F("0.5");
        var MaxDepth=F("2");
        var Friction=F("0.01");
        var MoonGravity=F("1.62");
        var HighGravity=F("19.62");

        var MoonSolver=new WaterFlowSolver(new WaterFlowGrid(8,1,Cell,MaxDepth,Friction,60,Gravity:MoonGravity));
        var HighSolver=new WaterFlowSolver(new WaterFlowGrid(8,1,Cell,MaxDepth,Friction,60,Gravity:HighGravity));
        Assert.True(HighSolver.Steps>=MoonSolver.Steps);

        MoonSolver.Add(0,0,F("1"));
        HighSolver.Add(0,0,F("1"));
        for(var Tick=0;Tick<10;Tick++){
            MoonSolver.Tick();
            HighSolver.Tick();
        }
        // 高重力の方が水柱の崩壊・水平拡散が速い。
        Assert.True(HighSolver.Depth[HighSolver.Index(0,0)].Raw.Value<MoonSolver.Depth[MoonSolver.Index(0,0)].Raw.Value);

        Assert.Throws<ArgumentOutOfRangeException>(()=>{ _=new WaterFlowSolver(new WaterFlowGrid(4,4,Cell,MaxDepth,Friction,60,Gravity:Fixed64.Zero)); });
    }

    [Fact]
    public void PrefractureArtifactRejectsMismatchedNumericProfileId(){
        using var Stream=new MemoryStream();
        using(var Writer=new BinaryWriter(Stream,System.Text.Encoding.UTF8,leaveOpen:true)){
            Writer.Write("CGEFRAC4"u8);
            Writer.Write(PrefractureArtifact.Version);
            Writer.Write("OtherNumericProfile");
            Writer.Write("source-hash");
        }
        Stream.Position=0;
        var Ok=PrefractureArtifact.TryRead(Stream,out var Asset,out var Error);
        Assert.False(Ok);
        Assert.Null(Asset);
        Assert.Contains("numeric profile mismatch",Error,StringComparison.OrdinalIgnoreCase);
    }
}
