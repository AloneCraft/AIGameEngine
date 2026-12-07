using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Target=AIGameEngine.Authoring.SceneEditing;
namespace AIGameEngine.Tests;
using AIGameEngine.Authoring;
public sealed partial class SceneEditing{
    [Fact,Trait("Category","Unit")]public void AddsTheComponentToTheExistingWallWithoutChangingItsSize(){
        var Scene=new Document("Scenes/Impact.json","""{"root":{"id":"root","name":"Root","children":[]}}""","fixture");
        var(Added,Id)=Target.AddWall(Scene,Right:8,Forward:-4);
        Scene=Scene with{Text=Added};
        var Before=Target.Inspect(Scene,Id);
        Assert.True(Target.CanAddImpactFracture(Before,Target.Inspect(Scene,"root")));
        var After=Scene with{Text=Target.AddImpactFracture(Scene,Id)};
        var Node=Target.Inspect(After,Id);
        var Components=Node["components"]!.AsArray();
        var Impact=Components.OfType<JsonObject>().Single(C=>(string?)C["type"]==Target.ImpactFractureType);
        Assert.True(JsonNode.DeepEquals(Target.ImpactFractureDefaults(),Impact["members"]));
        Assert.Equal(Target.Outline(Scene),Target.Outline(After));
        Components.Remove(Impact);
        Assert.True(JsonNode.DeepEquals(Before,Node));
        Assert.Throws<InvalidOperationException>(()=>Target.AddImpactFracture(After,Id));
        var Misaligned=Scene with{Text=Target.SetTransform(Scene,Id,"Scale",JsonSerializer.SerializeToElement(new{R=3,U=2,F=.25}))};
        Assert.Throws<InvalidOperationException>(()=>Target.AddImpactFracture(Misaligned,Id));
        var Depth=Target.EditMembers(After,Id,[new(Target.ImpactFractureType,"BreakDepth",null,JsonValue.Create(2))]);
        var Changed=Target.Inspect(After with{Text=Depth},Id)["components"]!.AsArray().OfType<JsonObject>()
            .Single(Part=>(string?)Part["type"]==Target.ImpactFractureType);
        Assert.Equal(2,(int?)Changed["members"]?["BreakDepth"]);
        Assert.Equal(500,(int?)Changed["members"]?["MinimumImpulse"]);
        Assert.Throws<InvalidDataException>(()=>Target.EditMembers(After,Id,[
            new(Target.ImpactFractureType,"BreakDepth",null,JsonValue.Create(4))]));
        Assert.Throws<InvalidDataException>(()=>Target.EditMembers(After,Id,[
            new(Target.ImpactFractureType,"BreakDepth",null,JsonValue.Create(1.5))]));
    }
    [Fact,Trait("Category","Unit")]public void ImportedMeshGetsTheMatchingColliderWithoutChangingItsTransformOrMaterialReference(){
        var Base=new Document("Scenes/Impact.json","""{"root":{"id":"root","children":[]}}""","fixture");
        var(Text,Id)=Target.AddImportedMesh(Base,"Solid","Assets/Imported/Solid.glb",false,10,2,-4);
        var Before=Base with{Text=Text};
        var Model=Target.Inspect(Before,Id);
        Assert.True(Target.CanAddImpactFracture(Model,Target.Inspect(Before,"root")));
        var After=Before with{Text=Target.AddImpactFracture(Before,Id)};
        var Configured=Target.Inspect(After,Id);
        Assert.Equal("",(string?)Target.StaticMeshColliderMembers(Configured)?["CollisionMeshPath"]);
        var Components=Configured["components"]!.AsArray();
        Assert.Single(Components,Component=>(string?)Component?["type"]==Target.ImpactFractureType);
        Assert.True(JsonNode.DeepEquals(Model["components"]![0],Components[0]));
        Assert.True(JsonNode.DeepEquals(Model["components"]![1],Components[1]));
        Assert.Throws<InvalidOperationException>(()=>Target.SetCollisionMesh(After,Id,"Assets/Box.glb"));
        var WithMatching=Before with{Text=Target.SetCollisionMesh(Before,Id,"Assets/Imported/Solid.glb")};
        var Matching=Target.Inspect(WithMatching with{Text=Target.AddImpactFracture(WithMatching,Id)},Id);
        Assert.Equal("Assets/Imported/Solid.glb",(string?)Target.StaticMeshColliderMembers(Matching)?["CollisionMeshPath"]);
        var Different=Before with{Text=Target.SetCollisionMesh(Before,Id,"Assets/Box.glb")};
        Assert.Throws<InvalidOperationException>(()=>Target.AddImpactFracture(Different,Id));
    }
    [Fact,Trait("Category","Integration")]public void EnablesTheProjectPluginOnceAndRetainsExistingPlugins(){
        var DirectoryName=Directory.CreateTempSubdirectory("aige-impact-project-").FullName;
        try{
            var PathName=Path.Combine(DirectoryName,"Fixture.csproj");
            File.WriteAllText(PathName,"""
                <Project>
                  <PropertyGroup><CgePlugins>Navigation;Vehicles</CgePlugins></PropertyGroup>
                  <Import Project="Sdk.targets" />
                </Project>
                """);
            Assert.True(GameProjectUpgrade.EnableDestruction(PathName));
            Assert.Equal("Navigation;Vehicles;Destruction",XDocument.Load(PathName).Descendants("CgePlugins").Single().Value);
            var Before=File.ReadAllBytes(PathName);
            Assert.False(GameProjectUpgrade.EnableDestruction(PathName));
            Assert.Equal(Before,File.ReadAllBytes(PathName));
        }finally{Directory.Delete(DirectoryName,true);}
    }
}
