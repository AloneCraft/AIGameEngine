namespace CSharpGameEngine.Entities.Tests;
/// <summary>点を通る曲線の、道のりと向き。</summary>
public sealed class SplineCurveSpec {
    private static LogicalScalar S(double Value)=>LogicalScalar.FromSingle((float)Value);
    private static Logical.Vector3 V(double R,double U,double F)=>new(S(R),S(U),S(F));
    private static double D(LogicalScalar Value){
        Assert.True(Value.TryToSingle(out var Result));
        return Result;
    }
    private static SplineCurve Curve(bool Closed,params Logical.Vector3[] Points){
        var Result=new SplineCurve();
        Result.Begin();
        // 足す順は問わない。番号の順につながる。
        for(var Index=Points.Length-1;Index>=0;Index--){ Result.Add(new(Index,Points[Index])); }
        Result.End(Closed);
        return Result;
    }

    [Fact]public void AStraightLineIsMeasuredExactly(){
        var Line=Curve(false,V(0,0,0),V(0,0,3),V(0,0,6));
        Assert.InRange(D(Line.Length),5.9999,6.0001);
        Assert.True(Line.TryEvaluate(S(4.5),out var Position,out var Direction));
        Assert.InRange(D(Position.F),4.499,4.501);
        Assert.InRange(D(Direction.F),0.9999,1.0001);
        Assert.True(Line.TryEvaluate(S(100),out Position,out _));
        Assert.InRange(D(Position.F),5.999,6.001);
    }

    [Fact]public void ARingIsRoundAndWalkedAtOneSpeed(){
        var Points=new Logical.Vector3[8];
        for(var Index=0;Index<8;Index++){ Points[Index]=V(5*Math.Sin(Math.PI*Index/4),0,5*Math.Cos(Math.PI*Index/4)); }
        var Ring=Curve(true,Points);
        Assert.InRange(D(Ring.Length),2*Math.PI*5*0.98,2*Math.PI*5*1.02);
        Assert.True(Ring.TryEvaluate(LogicalScalar.Zero,out var Before,out _));
        var Step=Ring.Length/LogicalScalar.FromInt64(100);
        for(var Index=1;Index<=200;Index++){
            Assert.True(Ring.TryEvaluate(Step*LogicalScalar.FromInt64(Index),out var Here,out var Direction));
            Assert.InRange(Math.Sqrt(D(Here.LengthSquared)),4.85,5.05);
            Assert.InRange(Math.Sqrt(D((Here-Before).LengthSquared))/D(Step),0.99,1.001);
            Assert.True(D(Logical.Vector3.Dot(Direction,Here-Before))>0);
            Before=Here;
        }
    }

    [Fact]public void TheCurveIsRebuiltOnlyWhenAPointMoves(){
        var Path=Curve(false,V(0,0,0),V(1,0,1),V(2,0,0));
        Assert.Equal(1,Path.Version);
        Path.Begin();
        for(var Index=0;Index<3;Index++){ Path.Add(new(Index,V(Index,0,Index%2))); }
        Path.End(false);
        Assert.Equal(1,Path.Version);
        Path.Begin();
        for(var Index=0;Index<3;Index++){ Path.Add(new(Index,V(Index,Index,Index%2))); }
        Path.End(false);
        Assert.Equal(2,Path.Version);
    }

    [Fact]public void FacingTurnsForwardToTheDirection(){
        foreach(var Direction in new[]{V(1,0,0),V(0,1,0),V(-0.5,0.3,-0.7),V(0,0,-1),V(0.2,-0.9,0.1)}){
            Assert.True(Direction.TryNormalize(out var Unit));
            Assert.True(SplineCurve.Facing(Unit).TryRotate(Logical.Vector3.UnitF,out var Forward));
            Assert.InRange(D((Forward-Unit).LengthSquared),0,1e-6);
        }
    }

    [Fact]public void TooFewPointsAreNotACurve(){
        Assert.False(Curve(false).TryEvaluate(S(1),out _,out _));
        Assert.False(Curve(true,V(1,2,3)).TryEvaluate(S(1),out var Position,out _));
        Assert.InRange(D(Position.U),1.999,2.001);
    }
}
