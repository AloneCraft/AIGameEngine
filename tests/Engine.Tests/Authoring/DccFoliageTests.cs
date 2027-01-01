using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Import.Gltf;
using Xunit;

namespace AIGameEngine.AuthoringTests;

public sealed class DccFoliageTests{
    [Fact]
    public void Generate(){
        foreach(var Preset in new[]{"oak","pine","sakura","bush"}){
            foreach(var Season in Enum.GetValues<DccSeasonKind>()){
                var Recipe=DccFoliageRecipe.CreatePreset(Preset);
                Recipe.Season=Season;
                var Model=DccFoliageGenerator.Generate(Recipe);
                //高さは指定のとおりで、根元は地面の下まである
                Assert.Equal(Recipe.HeightMeters,Model.Parts.SelectMany(static Part=>Part.Mesh.Positions).Max(static Point=>Point.Y),3);
                Assert.True(Model.Parts.SelectMany(static Part=>Part.Mesh.Positions).Min(static Point=>Point.Y)<0);
                Assert.Equal(Preset is "oak" or "sakura"&&Season==DccSeasonKind.Winter,Model.LeafColorHex==null);
                foreach(var Part in Model.Parts){
                    Assert.True(IsClosed(Part.Mesh),Preset+Season+Part.Name);
                    Assert.All(Part.Mesh.Normals,static Normal=>Assert.Equal(1f,Normal.Length(),3));
                }
            }
        }
        {
            //風がなければ揺れない
            var Still=DccFoliageRecipe.CreatePreset();
            Still.WindSpeedMps=0;
            Assert.Equal(0f,DccFoliageGenerator.Generate(Still).MaxWindSwayMeters);
            Assert.Throws<ArgumentException>(()=>DccFoliageRecipe.CreatePreset("cactus"));
        }
    }

    [Fact]
    public void Save(){
        using var Folder=new TemporaryFolder();
        var Recipe=DccFoliageRecipe.CreatePreset("sakura","並木");
        var Spring=DccAssetBridge.SaveFoliageAsset(Folder.Path,Recipe);
        var SpringModel=Path.Combine(Folder.Path,Spring.SidecarRelativePaths[0]);
        var Before=File.ReadAllBytes(SpringModel);
        //色と高さが、下見に使う形と同じ
        var Model=DccFoliageGenerator.Generate(Recipe);
        var Read=GltfImporter.ImportScene(SpringModel).Scene!;
        Assert.Equal(2,Read.Materials.Count);
        Assert.Equal(Model.Parts[1].LinearColor.X,Read.Materials[1].BaseColorFactor.X,3);
        Assert.Equal(Recipe.HeightMeters,Read.Meshes.SelectMany(static Mesh=>Mesh.Positions).Max(static Point=>Point.Y),3);
        //別の季節を保存しても、前の季節は変わらない
        Recipe.Season=DccSeasonKind.Autumn;
        var Autumn=DccAssetBridge.SaveFoliageAsset(Folder.Path,Recipe);
        Assert.NotEqual(Spring.SidecarRelativePaths[0],Autumn.SidecarRelativePaths[0]);
        Assert.Equal(Before,File.ReadAllBytes(SpringModel));
    }

    [Fact]
    public void Place(){
        using var Folder=new TemporaryFolder();
        var Recipe=DccFoliageRecipe.CreatePreset("oak","林");
        Recipe.Density=1f;
        Recipe.SizeVariation=0f;
        DccAssetBridge.SaveFoliageAsset(Folder.Path,Recipe);
        //床の高さに合わせ、床の外と、箱の上と、人のそばには植えない
        var Doc=TestScenes.Empty(TestScenes.Box("床",0,1,0,12,2,30),TestScenes.Box("箱",3,2.5f,3,3,1,3),TestScenes.Character("主人公",-2,2.9f,-2));
        var First=DccFoliageScene.Place(Doc,Recipe,Folder.Path,out var Scattered);
        Assert.NotEmpty(Scattered.Spots);
        Assert.Contains(Scattered.Skipped,static Text=>Text.Contains("地面のない"));
        Assert.All(Scattered.Spots,static Spot=>{
            Assert.Equal(2f,Spot.Place.Y,3);
            Assert.InRange(Spot.Place.X,-6f,6f);
            Assert.False(Spot.Place.X is >1.5f and <4.5f&&Spot.Place.Z is >1.5f and <4.5f);
            Assert.True(Vector2.Distance(new(Spot.Place.X,Spot.Place.Z),new(-2,-2))>=1.5f);
        });
        //置き直しても増えず、自分の木を地面と間違えない
        var Second=DccFoliageScene.Place(TestScenes.Of(First.Text),Recipe,Folder.Path,out var Again);
        Assert.Equal(First.Text,Second.Text);
        Assert.Equal(Scattered.Spots,Again.Spots);
        //別の季節に替えたことが分かる
        Recipe.Season=DccSeasonKind.Winter;
        Assert.NotEqual(DccFoliageFiles.Of(Recipe).Model,DccFoliageScene.PlacedModel(First.Text,Recipe));
        //動かした森は、その場所の地面に合わせ直す
        var Moved=JsonNode.Parse(First.Text)!;
        var Forest=Moved["root"]!["children"]!.AsArray().Single(static Node=>((string)Node!["name"]!).StartsWith("植物"))!;
        Forest["components"]![0]!["members"]!["Position"]=new JsonObject{["R"]=0,["U"]=7,["F"]=4};
        DccFoliageScene.Place(TestScenes.Of(Moved.ToJsonString()),Recipe,Folder.Path,out var Shifted);
        Assert.All(Shifted.Spots,static Spot=>Assert.Equal(-5f,Spot.Place.Y,3));
    }

    [Fact]
    public void Scatter(){
        var Recipe=DccFoliageRecipe.CreatePreset();
        {
            //密度と広さで数が変わり、同じ条件なら同じ並びになる
            Recipe.Density=1f;
            Assert.Equal(16,DccFoliageScatter.Scatter(Recipe,Matrix4x4.Identity,null).Spots.Count);
            Recipe.Density=0.5f;
            var Half=DccFoliageScatter.Scatter(Recipe,Matrix4x4.Identity,null).Spots;
            Assert.InRange(Half.Count,3,13);
            Assert.Equal(Half,DccFoliageScatter.Scatter(Recipe,Matrix4x4.Identity,null).Spots);
            Recipe.AreaMeters=0f;
            Assert.Equal(Vector3.Zero,Assert.Single(DccFoliageScatter.Scatter(Recipe,Matrix4x4.Identity,null).Spots).Place);
        }
        {
            //多すぎる数は断る
            Recipe.AreaMeters=2000f;
            Recipe.Density=1f;
            Assert.Throws<InvalidOperationException>(()=>DccFoliageScatter.Scatter(Recipe,Matrix4x4.Identity,null));
        }
    }

    /// <summary>どの辺も、場所で見て、向きの違う面が同じ数だけ使っているか。</summary>
    private static bool IsClosed(DccMeshData Mesh){
        static (long,long,long) Key(Vector3 Point)=>((long)MathF.Round(Point.X*20000),(long)MathF.Round(Point.Y*20000),(long)MathF.Round(Point.Z*20000));
        var Balance=new Dictionary<((long,long,long),(long,long,long)),int>();
        for(var At=0;At<Mesh.Indices.Length;At+=3){
            for(var Edge=0;Edge<3;Edge++){
                var A=Key(Mesh.Positions[Mesh.Indices[At+Edge]]);
                var B=Key(Mesh.Positions[Mesh.Indices[At+(Edge+1)%3]]);
                if(A==B){continue;}
                if(A.CompareTo(B)<0){Balance[(A,B)]=Balance.GetValueOrDefault((A,B))+1;}
                else{Balance[(B,A)]=Balance.GetValueOrDefault((B,A))-1;}
            }
        }
        return Balance.Values.All(static Count=>Count==0);
    }
}
