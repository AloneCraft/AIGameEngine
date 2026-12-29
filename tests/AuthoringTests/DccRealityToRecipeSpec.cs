using System.Globalization;
using System.Numerics;
using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccRealityToRecipeSpec {
    private static DccPhotoObservation CreateDoorPhoto()=>new(
        SourceMediaPath:"/home/user/.dcc-local-media/private_livingroom_door.jpg",
        CategoryHint:"Door",
        WidthMeters:0.95f,
        HeightMeters:2.05f,
        DepthMeters:0.06f,
        AverageLinearColor:new Vector3(0.22f,0.13f,0.07f),
        RoughnessEstimate:0.78f,
        MetallicEstimate:0.05f,
        SymmetricX:false);

    [Fact,Trait("Category","Unit")]public void Reconstruct_ProducesEditableRecipeAndExcludesRawPhotoPath(){
        var Photo=CreateDoorPhoto();
        var Reconstructed=DccRealityReconstructor.Reconstruct(Photo,Seed:17u);
        var Json=Reconstructed.Recipe.ToJson();
        {
            //元の生写真ファイルパスは正本レシピに一切含まれない
            Assert.DoesNotContain("private_livingroom_door",Json,StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".dcc-local-media",Json,StringComparison.OrdinalIgnoreCase);
        }
        {
            //観測寸法と材質（木）が編集可能なレシピパラメータとして復元される
            Assert.Equal(DccDomain.Geometry3D,Reconstructed.Recipe.Domain);
            Assert.Equal("0.95",Reconstructed.Recipe.Settings["Width"]);
            Assert.Equal("2.05",Reconstructed.Recipe.Settings["Height"]);
            Assert.Equal("Wood",Reconstructed.Material.PhysicsMaterialTag);
            Assert.Equal("Wood",Reconstructed.Material.AudioMaterialTag);
        }
    }

    [Fact,Trait("Category","Unit")]public void ReconstructedRecipe_AllowsPostImportResizeAndRemeshing(){
        var Asset=DccRealityReconstructor.Reconstruct(CreateDoorPhoto(),Seed:17u);
        var OriginalSdf=DccRealityReconstructor.BuildSdfFromRecipe(Asset.Recipe);
        Assert.True(OriginalSdf.Sample(new Vector3(0.45f,1.0f,0f))<0f);
        Assert.True(OriginalSdf.Sample(new Vector3(0.80f,1.0f,0f))>0f);
        {
            //取り込み後に幅を2倍に改造できる
            Asset.Recipe.Settings["Width"]=(0.95f*2f).ToString("0.###",CultureInfo.InvariantCulture);
            var WidenedSdf=DccRealityReconstructor.BuildSdfFromRecipe(Asset.Recipe);
            Assert.True(WidenedSdf.Sample(new Vector3(0.80f,1.0f,0f))<0f);
        }
    }

    [Fact,Trait("Category","Unit")]public void OldWoodenDoorShowcase_CompletesEndToEndWithoutBlender(){
        var Showcase=DccRealityReconstructor.BuildOldWoodenDoorShowcase(CreateDoorPhoto(),Seed:7u);
        Assert.True(Showcase.Optimized.MeshWithAutoUv.TriangleCount>50);
        Assert.NotEmpty(Showcase.Optimized.VirtualGeometry.Clusters);
        Assert.NotEmpty(Showcase.Optimized.Colliders);
        var Hinge=Assert.Single(Showcase.Optimized.Joints);
        Assert.Equal(0,Hinge.MinMilliDegrees);
        Assert.Equal(90000,Hinge.MaxMilliDegrees);
        Assert.Contains("EvaluateSurface",Showcase.Shaders.Hlsl);
        Assert.False(string.IsNullOrWhiteSpace(Showcase.MergedBranchNodeId));
    }
}
