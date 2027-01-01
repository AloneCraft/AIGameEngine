using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>道具で作った地形とダンジョンを、保存し、開き直し、シーンに置く。</summary>
public sealed class DccWorldSceneTests:IDisposable{
    private readonly string GameDir=Path.Combine(Path.GetTempPath(),"aige_dcc_scene_"+Guid.NewGuid().ToString("N"));
    private static readonly Document Scene=new("Scenes/Test.json","""{"schemaVersion":3,"root":{"id":"11111111-1111-4111-8111-111111111111","name":"根","components":[],"children":[]}}""","r1");

    public DccWorldSceneTests()=>Directory.CreateDirectory(this.GameDir);
    public void Dispose()=>Directory.Delete(this.GameDir,recursive:true);

    private static JsonObject Child(JsonNode Parent,string Name)=>Parent["children"]!.AsArray().OfType<JsonObject>().Single(Node=>(string?)Node["name"]==Name);
    private static JsonObject Root(string Text)=>JsonNode.Parse(Text)!["root"]!.AsObject();
    private static JsonObject Members(JsonNode Node,string Type)=>Node["components"]!.AsArray().OfType<JsonObject>().Single(Part=>((string?)Part["type"])!.EndsWith("."+Type,StringComparison.Ordinal))["members"]!.AsObject();
    private static bool Has(JsonNode Node,string Type)=>Node["components"]!.AsArray().OfType<JsonObject>().Any(Part=>((string?)Part["type"])!.EndsWith("."+Type,StringComparison.Ordinal));

    [Fact]public void SavedTerrainReopensAsTheSameShape(){
        var Recipe=DccWorldSculptRecipe.CreateDefault("谷");
        DccWorldSculptEngine.ApplyBrush(Recipe,3f,-4f,3f,1f,DccTerrainBrushKind.Raise);
        var Scatter=DccWorldSculptEngine.EvaluateAndScatter(Recipe);
        var Saved=DccAssetBridge.SaveWorldTerrainAsset(this.GameDir,Recipe,Scatter);
        var Opened=DccWorldSculptRecipe.ReadJson(File.ReadAllText(Saved.FullPath));
        Assert.Equal(Scatter.Surface.Heights,DccWorldSculptEngine.EvaluateSurface(Opened).Heights);
        // 道と川を刻むのは計算のときだけで、何度保存しても編集データは掘れない。
        Assert.Equal(Recipe.Heights,Opened.Heights);
        Assert.Equal(Scatter.Instances,DccWorldSculptEngine.EvaluateAndScatter(Opened).Instances);
        Assert.Throws<InvalidDataException>(()=>DccWorldSculptRecipe.ReadJson("{\"name\":\"壊れ\",\"gridSize\":8,\"heights\":[1,2]}"));
    }

    [Fact]public void PlacedTerrainHasCollisionAndScatterAndIsNotDuplicated(){
        var Recipe=DccWorldSculptRecipe.CreateDefault("谷");
        var Scatter=DccWorldSculptEngine.EvaluateAndScatter(Recipe);
        Assert.NotEmpty(Scatter.Instances);
        var (Text,Id)=DccWorldScene.Place(Scene,Recipe,Scatter,"Assets/Models/谷_terrain.glb");
        var Terrain=Child(Root(Text),"谷");
        Assert.True(Has(Terrain,"StaticMeshCollider"));
        var Items=Child(Terrain,DccWorldScene.ScatterName)["children"]!.AsArray();
        Assert.Equal(Scatter.Instances.Count,Items.Count);
        Assert.All(Items,static Item=>Assert.True(Has(Item!,"StaticMeshCollider")));
        // GLB の Z は、読み込むと符号が逆の F になる。
        var Position=Members(Items[0]!,"Transform")["Position"]!;
        Assert.Equal(Scatter.Instances[0].PositionMm.X/1000m,(decimal)Position["R"]!);
        Assert.Equal(-Scatter.Instances[0].PositionMm.Z/1000m,(decimal)Position["F"]!);

        // 利用者が動かした場所、足した物、参照に使う ID は、置き直しても残る。
        var Edited=JsonNode.Parse(Text)!;
        Members(Child(Edited["root"]!,"谷"),"Transform")["Position"]!["R"]=12;
        Child(Edited["root"]!,"谷")["children"]!.AsArray().Add((JsonNode)new JsonObject{["id"]="22222222-2222-4222-8222-222222222222",["name"]="自分の小屋",["components"]=new JsonArray(),["children"]=new JsonArray()});
        Recipe.ScatterRules.RemoveRange(1,Recipe.ScatterRules.Count-1);
        Recipe.HasWater=false;
        var Fewer=DccWorldSculptEngine.EvaluateAndScatter(Recipe);
        var (Again,SameId)=DccWorldScene.Place(Scene with{Text=Edited.ToJsonString()},Recipe,Fewer,"Assets/Models/谷_terrain.glb");
        Assert.Equal(Id,SameId);
        Assert.Single(Root(Again)["children"]!.AsArray());
        var Replaced=Child(Root(Again),"谷");
        Assert.Equal(12m,(decimal)Members(Replaced,"Transform")["Position"]!["R"]!);
        Child(Replaced,"自分の小屋");
        Assert.DoesNotContain(Replaced["children"]!.AsArray(),static Node=>(string?)Node!["name"]==DccWorldScene.WaterName);
        var Left=Child(Replaced,DccWorldScene.ScatterName)["children"]!.AsArray();
        Assert.Equal(Fewer.Instances.Count,Left.Count);
        Assert.Equal((string?)Items.First(Item=>(string?)Item!["name"]==(string?)Left[0]!["name"])!["id"],(string?)Left[0]!["id"]);
    }

    [Fact]public void ScatterModelsAreWrittenOnceSoReplacementsSurvive(){
        var Recipe=DccWorldSculptRecipe.CreateDefault("谷");
        var Scatter=DccWorldSculptEngine.EvaluateAndScatter(Recipe);
        DccAssetBridge.SaveWorldTerrainAsset(this.GameDir,Recipe,Scatter);
        foreach(var Name in Scatter.Instances.Select(static Inst=>Inst.AssetName).Distinct()){
            Assert.True(File.Exists(Path.Combine(this.GameDir,DccScatterModels.ModelPath(Name))));
            Assert.Equal(DccScatterModels.IsTree(Name),File.Exists(Path.Combine(this.GameDir,DccScatterModels.CollisionPath(Name))));
        }
        var Mine=Path.Combine(this.GameDir,DccScatterModels.ModelPath(Scatter.Instances[0].AssetName));
        File.WriteAllText(Mine,"自分のモデル");
        DccAssetBridge.SaveWorldTerrainAsset(this.GameDir,Recipe,Scatter);
        Assert.Equal("自分のモデル",File.ReadAllText(Mine));
    }

    [Fact]public void MapClickIgnoresTheEmptySidesOfAWideView(){
        var Recipe=DccWorldSculptRecipe.CreateDefault("谷");
        var Half=(Recipe.GridSize-1)*Recipe.CellSizeMeters*0.5f;
        Assert.False(DccWorldSculptEngine.TryMapToWorld(Recipe,50,200,800,400,out _,out _));
        Assert.True(DccWorldSculptEngine.TryMapToWorld(Recipe,400,200,800,400,out var X,out var Z));
        Assert.Equal(0f,X,3);
        Assert.Equal(0f,Z,3);
        Assert.True(DccWorldSculptEngine.TryMapToWorld(Recipe,600,0,800,400,out X,out Z));
        Assert.Equal(Half,X,3);
        Assert.Equal(-Half,Z,3);
    }

    [Fact]public void AnotherRecipeWithTheSameNameIsNotOverwritten(){
        var Target=DccRecipeFiles.Target(this.GameDir,"Assets/Worlds",".terrain.json","谷");
        DccRecipeFiles.RequireNotTaken(Target,null);
        Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllText(Target,"{}");
        Assert.Throws<InvalidOperationException>(()=>DccRecipeFiles.RequireNotTaken(Target,null));
        DccRecipeFiles.RequireNotTaken(Target,Target);
        Assert.Equal("谷",Assert.Single(DccRecipeFiles.List(this.GameDir,"Assets/Worlds",".terrain.json")).Name);
        Assert.Empty(DccRecipeFiles.List(this.GameDir,"Assets/Worlds",".dungeon.json"));
        Assert.Throws<InvalidOperationException>(()=>DccRecipeFiles.Target(this.GameDir,"Assets/Worlds",".terrain.json"," "));
        Assert.Equal("谷2",DccRecipeFiles.FreeName(this.GameDir,"Assets/Worlds",".terrain.json","谷"));
        Assert.Equal("山",DccRecipeFiles.FreeName(this.GameDir,"Assets/Worlds",".terrain.json","山"));
    }

    [Theory]
    [InlineData(DccArchitectureTheme.StoneDungeon)]
    [InlineData(DccArchitectureTheme.CastleHall)]
    [InlineData(DccArchitectureTheme.VillageHouse)]
    [InlineData(DccArchitectureTheme.RuinedTemple)]
    public void DungeonWallsBlockAndDoorsStandBetweenWalls(DccArchitectureTheme Theme){
        var Built=DccDungeonGenerator.Build(DccDungeonRecipe.CreatePreset(Theme));
        var Walls=Built.Parts.Single(static Part=>Part.Name=="Wall").Mesh;
        Assert.Contains(Walls.Normals,static Normal=>Normal==Vector3.UnitX);
        Assert.Contains(Walls.Normals,static Normal=>Normal==-Vector3.UnitZ);
        // 面の向きが法線と合わなければ、壁が裏から見える。
        foreach(var Mesh in Built.Parts.Select(static Part=>Part.Mesh)){
            for(var Index=0;Index<Mesh.Indices.Length;Index+=3){
                var (A,B,C)=(Mesh.Positions[Mesh.Indices[Index]],Mesh.Positions[Mesh.Indices[Index+1]],Mesh.Positions[Mesh.Indices[Index+2]]);
                Assert.True(Vector3.Dot(Vector3.Cross(B-A,C-A),Mesh.Normals[Mesh.Indices[Index]])>0f);
            }
        }
        Assert.Equal(Built.DoorCount,Built.Doors.Count);
        foreach(var Door in Built.Doors){
            var Side=Door.AlongX?Built.Width:1;
            Assert.Equal(DccDungeonCellKind.Wall,Built.Cells[Door.Y*Built.Width+Door.X+Side]);
            Assert.Equal(DccDungeonCellKind.Wall,Built.Cells[Door.Y*Built.Width+Door.X-Side]);
        }
    }

    [Fact]public void PlacedDungeonHasDoorsAndLightsAndIsNotDuplicated(){
        var Recipe=Enumerable.Range(0,64).Select(static Seed=>{
            var Made=DccDungeonRecipe.CreatePreset(DccArchitectureTheme.StoneDungeon,"迷宮");
            Made.Seed=(uint)Seed;
            return Made;
        }).First(static Made=>DccDungeonGenerator.Build(Made).Doors.Select(static Door=>Door.AlongX).Distinct().Count()==2);
        var Built=DccDungeonGenerator.Build(Recipe);
        var Saved=DccAssetBridge.SaveDungeonAsset(this.GameDir,Recipe,Built);
        Assert.Equal(3,Saved.SidecarRelativePaths.Count(static Path_=>Path_.EndsWith(".glb",StringComparison.Ordinal)));
        Assert.All(Saved.SidecarRelativePaths,Path_=>Assert.True(File.Exists(Path.Combine(this.GameDir,Path_))));
        var (Text,Id)=DccDungeonScene.Place(Scene,Recipe,Built,Saved.SidecarRelativePaths[0]);
        var (Again,SameId)=DccDungeonScene.Place(Scene with{Text=Text},Recipe,Built,Saved.SidecarRelativePaths[0]);
        Assert.Equal(Id,SameId);
        Assert.Equal(Text,Again);
        var Dungeon=Child(Root(Text),"迷宮");
        Assert.True(Has(Dungeon,"StaticMeshCollider"));
        var Doors=Child(Dungeon,DccDungeonScene.DoorsName)["children"]!.AsArray();
        Assert.Equal(Built.DoorCount,Doors.Count);
        Assert.All(Doors,Door=>{
            Assert.True(Has(Door!,"Collider")&&Has(Door!,"DungeonDoor"));
            Assert.Contains((string)Members(Door!,"StaticMesh")["AssetPath"]!,Saved.SidecarRelativePaths);
        });
        Assert.Equal(Built.TorchCount,Child(Dungeon,DccDungeonScene.TorchesName)["children"]!.AsArray().Count);
    }

    [Fact]public void HandEditedSourceIsKept(){
        DccGeneratedSource.Write(this.GameDir,"Source/Effects/炎.cs","class 炎{}\n");
        DccGeneratedSource.Write(this.GameDir,"Source/Effects/炎.cs","class 炎{int A;}\n");
        var Full=Path.Combine(this.GameDir,"Source/Effects/炎.cs");
        Assert.Contains("int A;",File.ReadAllText(Full));
        // 改行の書き方だけが変わっても、手直しとは見なさない。
        File.WriteAllText(Full,File.ReadAllText(Full).Replace("\n","\r\n"));
        DccGeneratedSource.Write(this.GameDir,"Source/Effects/炎.cs","class 炎{int B;}\n");
        File.AppendAllText(Full,"// 手直し\n");
        Assert.Throws<InvalidOperationException>(()=>DccGeneratedSource.Write(this.GameDir,"Source/Effects/炎.cs","class 炎{}\n"));
        Assert.Contains("手直し",File.ReadAllText(Full));
        // 印の無いファイルは、利用者が書いた物として扱う。
        File.WriteAllText(Full,"class 炎{}\n");
        Assert.Throws<InvalidOperationException>(()=>DccGeneratedSource.Write(this.GameDir,"Source/Effects/炎.cs","class 炎{}\n"));
    }

    [Fact]public void PlacedNodeKeepsItsPlaceAndOtherComponents(){
        SceneGeneratedNode Node(int Value)=>new("曲",[SceneEditing.TransformComponent(0,0,0),SceneEditing.GeneratedComponent("Test.Sound",new(){["Value"]=Value})],[]);
        var (Text,Id)=SceneEditing.PlaceNode(Scene,Node(1));
        var Edited=JsonNode.Parse(Text)!;
        var Placed=Child(Edited["root"]!,"曲");
        Members(Placed,"Transform")["Position"]!["R"]=5;
        Placed["components"]!.AsArray().Add((JsonNode)SceneEditing.GeneratedComponent("Test.Mine",new()));
        var (Again,SameId)=SceneEditing.PlaceNode(Scene with{Text=Edited.ToJsonString()},Node(2));
        Assert.Equal(Id,SameId);
        var Result=Child(Root(Again),"曲");
        Assert.Equal(5,(int)Members(Result,"Transform")["Position"]!["R"]!);
        Assert.Equal(2,(int)Members(Result,"Sound")["Value"]!);
        Assert.True(Has(Result,"Mine"));
    }

    [Fact]public void ToolsPlaceIntoTheLevelRatherThanACharacter(){
        Assert.Equal("Scenes/Lvl_FirstPerson.json",GameWorkspace.MainScene(["Scenes/FirstPersonCharacter.json","Scenes/Lvl_FirstPerson.json"]));
        Assert.Equal("Scenes/場面/町.json",GameWorkspace.MainScene(["Scenes/主人公.json","Scenes/場面/町.json"]));
        Assert.Equal("Scenes/主人公.json",GameWorkspace.MainScene(["Assets/a.json","Scenes/主人公.json"]));
        Assert.Null(GameWorkspace.MainScene(["Assets/a.json"]));
    }
}
