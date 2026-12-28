using System.Numerics;
using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccSculptUniverseSpec {
    [Fact,Trait("Category","Unit")]public void UniverseWorkFrame_PreservesMillimeterPrecisionAtOneMillionKm(){
        var NearOrigin=new DccFixedMicroMeters3(0,0,0);
        var FarPlanet=DccFixedMicroMeters3.FromKilometers(1_000_000.0,-250_000.0,500_000.0);
        var NearFrame=new DccUniverseWorkFrame(NearOrigin);
        var FarFrame=new DccUniverseWorkFrame(FarPlanet);
        var ScrewOffset=new Vector3(0.015f,-0.003f,0.008f);
        {
            //100万km先の惑星上の机のネジ（15mm移動）でも原点付近と同じ1μm精度で往復できる
            var FarWorld=FarFrame.ToWorldPosition(ScrewOffset);
            var FarLocalBack=FarFrame.ToLocalMeters(FarWorld);
            var NearWorld=NearFrame.ToWorldPosition(ScrewOffset);
            var NearLocalBack=NearFrame.ToLocalMeters(NearWorld);
            Assert.Equal(NearLocalBack.X,FarLocalBack.X,5);
            Assert.Equal(NearLocalBack.Y,FarLocalBack.Y,5);
            Assert.Equal(NearLocalBack.Z,FarLocalBack.Z,5);
            Assert.Equal(15_000L,FarWorld.X-FarPlanet.X);
            Assert.Equal(-3_000L,FarWorld.Y-FarPlanet.Y);
            Assert.Equal(8_000L,FarWorld.Z-FarPlanet.Z);
        }
    }

    [Fact,Trait("Category","Unit")]public void ScaleGuidance_ScalesLogarithmicallyFromScrewToPlanet(){
        var Screw=DccUniverseWorkFrame.ComputeScaleGuidance(0.05);
        var Room=DccUniverseWorkFrame.ComputeScaleGuidance(5.0);
        var Planet=DccUniverseWorkFrame.ComputeScaleGuidance(5_000_000.0);
        Assert.True(Screw.CameraSpeedMetersPerSec<Room.CameraSpeedMetersPerSec);
        Assert.True(Room.CameraSpeedMetersPerSec<Planet.CameraSpeedMetersPerSec);
        Assert.True(Screw.GridStepMeters<Room.GridStepMeters);
        Assert.True(Room.GridStepMeters<Planet.GridStepMeters);
        Assert.True(Screw.BrushRadiusMeters<Room.BrushRadiusMeters);
    }

    [Fact,Trait("Category","Unit")]public void SculptLayer_FollowsNormalizedBoundsAfterRecipeResizeAndJsonRoundtrip(){
        var Layer=new DccSculptLayer{
            Strokes=[
                new DccSculptStroke(DccElementId.FromName("Door","Panel"),new Vector3(0.5f,0.5f,1.0f),NormalizedRadius:0.2f,Strength:1.0f,Subtract:true)
            ]
        };
        var Restored=DccSculptLayer.ReadJson(Layer.ToJson());
        Assert.Single(Restored.Strokes);
        {
            //幅1mの箱の正面中央を彫った差分が、幅2mへ変更しても正面中央に正しく追従する
            var SmallBox=DccSdfNode.Box(Vector3.Zero,new Vector3(0.5f,1.0f,0.1f));
            var SmallCarved=Restored.ApplyToSdf(SmallBox,new Vector3(-0.5f,-1.0f,-0.1f),new Vector3(0.5f,1.0f,0.1f));
            Assert.True(SmallCarved.Sample(new Vector3(0f,0f,0.09f))>0f);

            var WideBox=DccSdfNode.Box(Vector3.Zero,new Vector3(1.0f,1.0f,0.1f));
            var WideCarved=Restored.ApplyToSdf(WideBox,new Vector3(-1.0f,-1.0f,-0.1f),new Vector3(1.0f,1.0f,0.1f));
            Assert.True(WideCarved.Sample(new Vector3(0f,0f,0.09f))>0f);
            Assert.True(WideCarved.Sample(new Vector3(0.8f,0f,0.09f))<0f);
        }
    }
}
