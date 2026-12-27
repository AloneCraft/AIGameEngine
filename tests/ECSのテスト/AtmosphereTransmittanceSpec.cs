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
        var Fine=SkyAtmosphereSettings.Earth;
        var Coarse=Fine with{ HighPrecision=false };
        {
            //細かい計算は、別に書いた計算と同じ値になる
            Near(new Vector3(0.847f,0.681f,0.478f),AtmosphereTransmittance.Evaluate(Fine,2f,Toward(21.36f)));
        }
        {
            //粗い計算は、少ない点で濃い側を読むので、青いほど多く弱まる
            Near(new Vector3(0.812f,0.633f,0.411f),AtmosphereTransmittance.Evaluate(Coarse,2f,Toward(21.36f)));
            Near(new Vector3(0.661f,0.402f,0.168f),AtmosphereTransmittance.Evaluate(Coarse,2f,Toward(10f)));
        }
        {
            //粗い計算は、カメラの高さで変わらない
            Assert.Equal(AtmosphereTransmittance.Evaluate(Coarse,0f,Toward(30f)),AtmosphereTransmittance.Evaluate(Coarse,4000f,Toward(30f)));
        }
        {
            //地平線の下の太陽は、どちらの計算でも届かない
            Assert.Equal(Vector3.Zero,AtmosphereTransmittance.Evaluate(Fine,2f,Toward(-10f)));
            Assert.Equal(Vector3.Zero,AtmosphereTransmittance.Evaluate(Coarse,2f,Toward(-10f)));
        }
    }
}
