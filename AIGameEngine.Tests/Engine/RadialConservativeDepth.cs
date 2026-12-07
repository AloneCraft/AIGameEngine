using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
namespace AIGameEngine.Tests;
using AIGameEngine.Engine;
public sealed class RadialConservativeDepth{
    [Theory,Trait("Category","Unit")][InlineData(10f)][InlineData(1e20f)][InlineData(1e28f)]public void ConservativeRasterDepthRemainsFiniteAndBelowLogarithmicDepth(float Tangent){
        Assert.True(RadialDepthProjection.TryCreate(RadialDepthCurve.Default,.01f,Tangent*2,1f,16f/9f,out var Projection));
        var Raster=Projection.ConservativeDepthAt(Tangent);
        Assert.True(float.IsFinite(Raster.Limit));
        Assert.True(float.IsFinite(Raster.Slope)&&Raster.Slope>0f);
        foreach(float ViewDepth in new[]{Projection.NearZ,Tangent*.5f,Tangent,Tangent*2}){
            var Depth=Raster.At(ViewDepth);
            Assert.InRange(Depth,0f,Projection.EncodeDepth(ViewDepth));
        }
        var DepthAtTangent=Projection.EncodeDepth(Tangent);
        Assert.InRange(Raster.At(Tangent),DepthAtTangent-.001f,DepthAtTangent);
    }
}
