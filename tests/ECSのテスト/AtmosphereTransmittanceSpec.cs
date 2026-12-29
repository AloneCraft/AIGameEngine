using System.Numerics;
using CSharpGameEngine.Rendering;
namespace ECSのテスト;
public sealed class AtmosphereTransmittanceSpec {
    private static Vector3 Toward(float ElevationDegrees){
        var Angle=ElevationDegrees*MathF.PI/180f;
        return new Vector3(MathF.Cos(Angle),MathF.Sin(Angle),0f);
    }
    private static void Near(Vector3 Expected,Vector3 Actual){
        Assert.InRange(Actual.X,Expected.X-0.002f,Expected.X+0.002f);
        Assert.InRange(Actual.Y,Expected.Y-0.002f,Expected.Y+0.002f);
        Assert.InRange(Actual.Z,Expected.Z-0.002f,Expected.Z+0.002f);
    }
    [Fact,Trait("Category","Unit")]public void Evaluate(){
        var Earth=SkyAtmosphereSettings.Earth;
        {
            //別に書いた計算と同じ値になる
            Near(new Vector3(0.847f,0.681f,0.478f),AtmosphereTransmittance.Evaluate(Earth,2f,Toward(21.36f)));
        }
        {
            //太陽が低いほど、青が先に弱まる
            var Low=AtmosphereTransmittance.Evaluate(Earth,2f,Toward(10f));
            Assert.True(Low.Z<Low.Y&&Low.Y<Low.X);
        }
        {
            //地平線の下の太陽は届かない
            Assert.Equal(Vector3.Zero,AtmosphereTransmittance.Evaluate(Earth,2f,Toward(-10f)));
        }
    }
}
