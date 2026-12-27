using System.Numerics;
using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccMaterialCSharpSpec {
    private static DccMaterialRecipe CreateAgedWoodDoorMaterial(Vector3 WoodColor,float MossOpacity=0.5f){
        return new DccMaterialRecipe{
            Name="AgedCedarDoor",
            PhysicsMaterialTag="Wood",
            AudioMaterialTag="Wood",
            ToonSteps=0,
            Layers=[
                new DccMaterialLayer("CedarBase",WoodColor,0.75f,0.0f,Vector3.Zero,DccMaskSource.Uniform,1.0f),
                new DccMaterialLayer("EdgeWear",new Vector3(0.6f,0.5f,0.4f),0.45f,0.0f,Vector3.Zero,DccMaskSource.Curvature,0.5f),
                new DccMaterialLayer("TopMoss",new Vector3(0.1f,0.35f,0.08f),0.90f,0.0f,Vector3.Zero,DccMaskSource.UpNormal,MossOpacity)
            ]
        };
    }

    [Fact,Trait("Category","Unit")]public void EvaluateCpu_BlendsLayersLinearlyWithAutomaticMasks(){
        var Recipe=CreateAgedWoodDoorMaterial(new Vector3(0.2f,0.1f,0.05f),MossOpacity:0.5f);
        {
            //上向き法線・曲率0ではTopMossが50%線形合成される
            var Top=DccMaterialCompiler.EvaluateCpu(Recipe,new DccSurfaceSample(Curvature:0f,AmbientOcclusion:1f,WorldNormal:Vector3.UnitY));
            Assert.Equal(0.15f,Top.LinearColor.X,4);
            Assert.Equal(0.225f,Top.LinearColor.Y,4);
            Assert.Equal(0.065f,Top.LinearColor.Z,4);
            Assert.Equal(0.825f,Top.Roughness,4);
        }
        {
            //横向き法線・曲率1ではTopMossは効かずEdgeWearが50%効く
            var Edge=DccMaterialCompiler.EvaluateCpu(Recipe,new DccSurfaceSample(Curvature:1f,AmbientOcclusion:1f,WorldNormal:Vector3.UnitX));
            Assert.Equal(0.4f,Edge.LinearColor.X,4);
            Assert.Equal(0.3f,Edge.LinearColor.Y,4);
            Assert.Equal(0.225f,Edge.LinearColor.Z,4);
            Assert.Equal(0.60f,Edge.Roughness,4);
        }
    }

    [Fact,Trait("Category","Unit")]public void Compile_EmitsHlslWgslGlslFromSingleRecipe(){
        var Recipe=CreateAgedWoodDoorMaterial(new Vector3(0.2f,0.1f,0.05f));
        var Compiled=DccMaterialCompiler.Compile(Recipe);
        Assert.Equal(64,Compiled.StructureHash.Length);
        Assert.Contains("EvaluateSurface",Compiled.Hlsl);
        Assert.Contains("cbuffer MaterialParams",Compiled.Hlsl);
        Assert.Contains("fn evaluate_surface",Compiled.Wgsl);
        Assert.Contains("var<uniform>",Compiled.Wgsl);
        Assert.Contains("vec3 evaluate_surface",Compiled.Glsl);
        Assert.Contains("uniform",Compiled.Glsl);
        Assert.Equal("Wood",Recipe.PhysicsMaterialTag);
        Assert.Equal("Wood",Recipe.AudioMaterialTag);
    }

    [Fact,Trait("Category","Unit")]public void Compile_ZeroRecompileWhenOnlyLayerValuesChange(){
        var First=DccMaterialCompiler.Compile(CreateAgedWoodDoorMaterial(new Vector3(0.2f,0.1f,0.05f),MossOpacity:0.5f));
        var Second=DccMaterialCompiler.Compile(CreateAgedWoodDoorMaterial(new Vector3(0.8f,0.3f,0.12f),MossOpacity:0.1f));
        {
            //色や濃さの値変更だけでは構造ハッシュも生成シェーダーも1文字も変わらない（再コンパイル0回）
            Assert.Equal(First.StructureHash,Second.StructureHash);
            Assert.Equal(First.Hlsl,Second.Hlsl);
            Assert.Equal(First.Wgsl,Second.Wgsl);
            Assert.Equal(First.Glsl,Second.Glsl);
        }
        {
            //レイヤー追加やマスク種別変更などの構造変更ではハッシュが変わる
            var Structural=CreateAgedWoodDoorMaterial(new Vector3(0.2f,0.1f,0.05f));
            Structural.Layers.Add(new DccMaterialLayer("GlowRune",Vector3.Zero,0.2f,0.0f,new Vector3(1f,2f,4f),DccMaskSource.AmbientOcclusion,1.0f));
            var Third=DccMaterialCompiler.Compile(Structural);
            Assert.NotEqual(First.StructureHash,Third.StructureHash);
        }
    }
}
