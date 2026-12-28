using System.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.ShaderArtifacts;

namespace AIGameEngine.ECSのテスト;

public sealed class LogEncodingSpec {
    [Theory]
    [InlineData(0f)]
    [InlineData(0.0001f)]
    [InlineData(0.18f)]
    [InlineData(1f)]
    [InlineData(10f)]
    [InlineData(256f)]
    [InlineData(4096f)]
    public void SceneColorRoundTripPreservesLinearHdr(float Value){
        var Linear=new Vector3(Value,Value*0.5f,Value*2f);
        var Encoded=LogEncoding.EncodeSceneColor(Linear);
        var Decoded=LogEncoding.DecodeSceneColor(Encoded);
        Assert.True(MathF.Abs(Decoded.X-Linear.X)<=MathF.Max(1e-5f,Linear.X*1e-5f));
        Assert.True(MathF.Abs(Decoded.Y-Linear.Y)<=MathF.Max(1e-5f,Linear.Y*1e-5f));
        Assert.True(MathF.Abs(Decoded.Z-Linear.Z)<=MathF.Max(1e-5f,Linear.Z*1e-5f));
    }

    [Fact]
    public void SceneColorClampsNegativeAndPreservesAlpha(){
        var Encoded=LogEncoding.EncodeSceneColor(new Vector4(-5f,0f,1f,0.35f));
        Assert.Equal(0f,Encoded.X);
        Assert.Equal(0f,Encoded.Y);
        Assert.True(Encoded.Z>8f);
        Assert.Equal(0.35f,Encoded.W);
    }

    [Fact]
    public void NormalizedSceneChannelMatchesScaleAndMax(){
        Assert.Equal(0f,LogEncoding.DecodeNormalizedSceneChannel(0f));
        var MaxLinear=(MathF.Pow(2f,LogEncoding.NormalizedSceneColorLogMax)-1f)/LogEncoding.SceneColorLogScale;
        Assert.Equal(MaxLinear,LogEncoding.DecodeNormalizedSceneChannel(1f),precision:3);
        var Sample=12.5f;
        var Normalized=LogEncoding.EncodeNormalizedSceneChannel(Sample);
        Assert.InRange(Normalized,0f,1f);
        Assert.Equal(Sample,LogEncoding.DecodeNormalizedSceneChannel(Normalized),precision:4);
    }

    [Fact]
    public void ShadowAndComparisonDepthAreMonotonicAndConsistent(){
        var Previous=-1f;
        for(var I=0;I<=100;I++){
            var Z=I/100f;
            var Shadow=LogEncoding.EncodeShadowDepth(Z);
            var Comparison=LogEncoding.EncodeComparisonDepth(Z);
            Assert.Equal(Shadow,Comparison,precision:6);
            Assert.Equal(Z,LogEncoding.DecodeShadowDepth(Shadow),precision:5);
            Assert.True(Shadow>Previous);
            Previous=Shadow;
        }
    }

    [Fact]
    public void StagePresentationShaderSourceUsesSharedLogEncodingHeader(){
        Assert.Contains("AIGE_SCENE_COLOR_LOG_SCALE",StagePresentationShaderSource.SceneEncoding,StringComparison.Ordinal);
        Assert.Contains("EncodeSceneColor3",StagePresentationShaderSource.SceneEncoding,StringComparison.Ordinal);
        Assert.Contains("DecodeSceneColor",StagePresentationShaderSource.SceneEncoding,StringComparison.Ordinal);
        Assert.Contains("EncodeComparisonDepth",StagePresentationShaderSource.SceneEncoding,StringComparison.Ordinal);
        Assert.Contains("EncodeShadowDepth",StagePresentationShaderSource.SceneEncoding,StringComparison.Ordinal);
    }

    [Fact]
    public void RadialDepthIsMonotonicAndConservative(){
        Assert.True(RadialDepthProjection.TryCreate(RadialDepthCurve.Default,0.1f,10000f,MathF.PI/3f,16f/9f,out var Projection));
        var Previous=-1f;
        float[] Distances=[0.1f,0.5f,1f,10f,100f,1000f,10000f];
        foreach(var Distance in Distances){
            var Depth=Projection.EncodeDepth(Distance);
            Assert.True(Depth>Previous);
            Assert.True(Depth<=RadialDepthProjection.MaximumDepth);
            Previous=Depth;
        }
        var Conservative=Projection.ConservativeDepthAt(50f);
        foreach(var Distance in Distances){
            Assert.True(Conservative.At(Distance)<=Projection.EncodeDepth(Distance)+1e-5f);
        }
    }
}
