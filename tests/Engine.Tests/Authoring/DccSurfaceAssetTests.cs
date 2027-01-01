using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Runtime.Windows;
using AIGameEngine.ShaderArtifacts;

namespace AIGameEngine.AuthoringTests;

/// <summary>材質、ノード、画像、画面の仕上げを保存し、ゲームの読み手で読み、シーンにつなぐ。</summary>
public sealed class DccSurfaceAssetTests:IDisposable{
    private const string RootId="11111111-1111-4111-8111-111111111111";
    private readonly string GameDir=Path.Combine(Path.GetTempPath(),"aige_dcc_surface_"+Guid.NewGuid().ToString("N"));
    private static readonly Document Scene=new("Scenes/Test.json","{\"schemaVersion\":3,\"root\":{\"id\":\""+RootId+"\",\"name\":\"根\",\"components\":[],\"children\":[]}}","r1");

    public DccSurfaceAssetTests()=>Directory.CreateDirectory(this.GameDir);
    public void Dispose()=>Directory.Delete(this.GameDir,recursive:true);

    private string Full(string? Relative)=>Path.Combine(this.GameDir,Relative!);
    private SurfaceMaterial Read(string Relative)=>MeshMaterials.Read(File.ReadAllBytes(this.Full(Relative)));
    private static DccMaterialRecipe Layered(string Name,int ToonSteps=0)=>new(){Name=Name,ToonSteps=ToonSteps,Layers=[
        new("石",new(0.4f,0.3f,0.2f),0.7f,0.1f,Vector3.Zero,DccMaskSource.Uniform,1f),
        new("苔",new(0.1f,0.4f,0.1f),0.9f,0f,new(0f,2f,0f),DccMaskSource.UpNormal,0.5f)
    ]};

    /// <summary>計算が読む名前と、材質が渡す値の名前が、過不足なくそろっている。</summary>
    private static void AssertValuesMatch(string Code,string? Values)=>
        Assert.Equal(MaterialProgramDocument.Parse(Code).Values.Select(static Value=>Value.Id).Order(),Values!.Split(';',StringSplitOptions.RemoveEmptyEntries).Select(static Value=>Value.Split('=')[0]).Order());

    [Fact,Trait("Category","Unit")]public void SaveMaterialRecipe(){
        {
            //1 枚だけの材質は、ゲームの材質の項目だけで表せる
            var Recipe=new DccMaterialRecipe{Name="鉄",Layers=[new("鉄",new(0.5f,0.4f,0.3f),0.2f,0.9f,Vector3.Zero,DccMaskSource.Uniform,1f)]};
            var Saved=DccAssetBridge.SaveMaterialRecipe(this.GameDir,Recipe);
            var Look=this.Read(Saved.RelativePath);
            Assert.Equal((0.5f,0.4f,0.3f,0.2f,0.9f),(Look.ColorR,Look.ColorG,Look.ColorB,Look.Roughness,Look.Metallic));
            Assert.False(Look.Toon);
            Assert.True(string.IsNullOrEmpty(Look.Program));
        }
        {
            //トゥーンの段は、2 段なら影 1 つ、3 段ならもっと濃い影も付く
            var Two=this.Read(DccAssetBridge.SaveMaterialRecipe(this.GameDir,Layered("二段",2)).RelativePath);
            var Three=this.Read(DccAssetBridge.SaveMaterialRecipe(this.GameDir,Layered("三段",3)).RelativePath);
            Assert.True(Two.Toon&&Three.Toon);
            Assert.NotEqual(Two.ToonShadowEdge,Three.ToonShadowEdge);
            Assert.NotEqual(Two.ToonDeepEdge,Three.ToonDeepEdge);
        }
        {
            //層の色だけを変えても、計算は同じ物を使う。開き直すと、同じ層になる
            var Recipe=Layered("苔石");
            var Saved=DccAssetBridge.SaveMaterialRecipe(this.GameDir,Recipe);
            var Look=this.Read(Saved.RelativePath);
            var Code=File.ReadAllText(this.Full(Look.Program));
            AssertValuesMatch(Code,Look.ProgramValues);
            var Opened=DccMaterialRecipe.ReadJson(File.ReadAllText(this.Full(Saved.SidecarRelativePaths[0])));
            Assert.Equal(Recipe.Layers,Opened.Layers);
            Opened.Layers[1]=Opened.Layers[1] with{BaseLinearColor=new(0.9f,0.1f,0.1f)};
            DccAssetBridge.SaveMaterialRecipe(this.GameDir,Opened);
            var Changed=this.Read(Saved.RelativePath);
            Assert.NotEqual(Look.ProgramValues,Changed.ProgramValues);
            Assert.Equal(MaterialProgramDocument.Parse(Code).Values.Select(static Value=>Value.Id),MaterialProgramDocument.Parse(File.ReadAllText(this.Full(Changed.Program))).Values.Select(static Value=>Value.Id));
            //1 枚に減らすと、要らなくなった計算は消える
            Opened.Layers.RemoveAt(1);
            DccAssetBridge.SaveMaterialRecipe(this.GameDir,Opened);
            Assert.False(File.Exists(this.Full(Look.Program)));
            Assert.True(string.IsNullOrEmpty(this.Read(Saved.RelativePath).Program));
        }
        {
            //人が直した材質と計算は、上書きしない
            var Saved=DccAssetBridge.SaveMaterialRecipe(this.GameDir,Layered("直す"));
            var Code=this.Full(this.Read(Saved.RelativePath).Program);
            File.AppendAllText(Code,"\n//直した");
            Assert.ThrowsAny<InvalidOperationException>(()=>DccAssetBridge.SaveMaterialRecipe(this.GameDir,Layered("直す")));
            Assert.EndsWith("//直した",File.ReadAllText(Code));
            var Other=DccAssetBridge.SaveMaterialRecipe(this.GameDir,Layered("直す2"));
            File.AppendAllText(Other.FullPath,"\n");
            Assert.ThrowsAny<InvalidOperationException>(()=>DccAssetBridge.SaveMaterialRecipe(this.GameDir,Layered("直す2")));
        }
        {
            //この道具が前に書いた、ゲームが読めない材質は、読める物に書き直す
            var Old=this.Full("Assets/Materials/古い.material.json");
            File.WriteAllText(Old,"""{"name":"古い","structureHash":"ab","shaders":{"wgsl":"a.wgsl"}}""");
            DccAssetBridge.SaveMaterialRecipe(this.GameDir,Layered("古い"));
            Assert.False(string.IsNullOrEmpty(this.Read("Assets/Materials/古い.material.json").Program));
        }
        Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveMaterialRecipe(this.GameDir,new DccMaterialRecipe{Name="空"}));
    }

    [Fact,Trait("Category","Unit")]public void SaveSuggestedMaterial(){
        //道具が出した材質を直した後で、もう一度道具を使っても、直した材質は残る
        var First=DccAssetBridge.SaveSuggestedMaterial(this.GameDir,Layered("森"));
        Assert.Equal(First.RelativePath,DccAssetBridge.SaveSuggestedMaterial(this.GameDir,Layered("森")).RelativePath);
        DccAssetBridge.SaveMaterialRecipe(this.GameDir,Layered("森",ToonSteps:3));
        Assert.NotEqual(First.RelativePath,DccAssetBridge.SaveSuggestedMaterial(this.GameDir,Layered("森")).RelativePath);
        Assert.True(this.Read(First.RelativePath).Toon);
    }

    [Fact,Trait("Category","Unit")]public void SaveShaderGraphAsset(){
        foreach(var Preset in new[]{"hologram","lava","water","toon"}){
            var Recipe=DccShaderGraphRecipe.CreatePreset(Preset,"図_"+Preset);
            var Saved=DccAssetBridge.SaveShaderGraphAsset(this.GameDir,Recipe);
            var Look=this.Read(Saved.SidecarRelativePaths[0]);
            AssertValuesMatch(File.ReadAllText(this.Full(Look.Program)),Look.ProgramValues);
            Assert.Equal(Recipe.ToJson(),DccShaderGraphRecipe.ReadJson(File.ReadAllText(Saved.FullPath)).ToJson());
        }
        //層の材質と名前が重なったら、どちらも消さずに断る
        DccAssetBridge.SaveMaterialRecipe(this.GameDir,Layered("重なる"));
        Assert.ThrowsAny<InvalidOperationException>(()=>DccAssetBridge.SaveShaderGraphAsset(this.GameDir,DccShaderGraphRecipe.CreatePreset("toon","重なる")));
    }

    [Fact,Trait("Category","Unit")]public void ShaderGraphConnect(){
        var Recipe=new DccShaderGraphRecipe{Name="図",Nodes=[new(){Id="out",Title="出力",Kind=DccShaderNodeKind.MasterOutput}]};
        var Master=Recipe.Nodes[0];
        var Red=Recipe.AddNode(DccShaderNodeKind.ColorConstant);
        var Blue=Recipe.AddNode(DccShaderNodeKind.ColorConstant);
        (Red.R,Red.G,Red.B)=(1f,0f,0f);
        (Blue.R,Blue.G,Blue.B)=(0f,0f,1f);
        var Sample=new DccShaderSample(new Vector2(0.5f),Vector3.UnitZ,Vector3.UnitZ,0f);
        //つなぎ替えると、絵の色も、ゲームへ出す値も変わる
        Recipe.Connect(Master.Id,"BaseColor",Red.Id);
        Assert.Equal(Vector3.UnitX,DccShaderGraphCompiler.EvaluateCpu(Recipe,Sample).LinearColor);
        var Before=DccShaderGraphCompiler.BuildSurface(Recipe);
        Recipe.Connect(Master.Id,"BaseColor",Blue.Id);
        Assert.Equal(Vector3.UnitZ,DccShaderGraphCompiler.EvaluateCpu(Recipe,Sample).LinearColor);
        var After=DccShaderGraphCompiler.BuildSurface(Recipe);
        Assert.NotEqual((Before.Code,Before.Values),(After.Code,After.Values));
        //輪になるつなぎ方は断る
        var Mix=Recipe.AddNode(DccShaderNodeKind.Lerp);
        var Next=Recipe.AddNode(DccShaderNodeKind.Lerp);
        var Input=DccShaderGraphRecipe.InputsOf(DccShaderNodeKind.Lerp)[0];
        Recipe.Connect(Mix.Id,Input,Next.Id);
        Assert.Throws<InvalidOperationException>(()=>Recipe.Connect(Next.Id,Input,Mix.Id));
        //ノードを消すと、つなぎも消える
        Recipe.RemoveNode(Blue.Id);
        Assert.Null(Recipe.SourceOf(Master.Id,"BaseColor"));
    }

    [Fact,Trait("Category","Unit")]public void SaveTextureStudioAsset(){
        var Recipe=DccTextureStudioRecipe.CreatePreset("stone","石畳");
        Recipe.Resolution=128;
        var Set=DccTextureStudioEngine.Generate(Recipe);
        var Saved=DccAssetBridge.SaveTextureStudioAsset(this.GameDir,Recipe,Set);
        var Look=this.Read(Saved.SidecarRelativePaths[^1]);
        foreach(var Map in new[]{Look.ColorMap,Look.NormalMap,Look.RoughnessMetallicMap}){
            Assert.Equal(128,StbImageSharp.ImageResult.FromMemory(File.ReadAllBytes(this.Full(Map)),StbImageSharp.ColorComponents.RedGreenBlueAlpha).Width);
        }
        //ゲームは粗さの画像の青を金属らしさとして読む。石は金属ではない
        Assert.All(Enumerable.Range(0,128*128),Dot=>Assert.Equal(0,Set.RoughnessRgba[Dot*4+2]));
        Assert.Equal(Recipe.ToJson(),DccTextureStudioRecipe.ReadJson(File.ReadAllText(Saved.FullPath)).ToJson());
        Recipe.Resolution=2048;
        Assert.Throws<InvalidOperationException>(()=>DccTextureStudioEngine.Generate(Recipe));
        Assert.Throws<ArgumentException>(()=>DccTextureStudioRecipe.CreatePreset("知らない柄"));
    }

    [Fact,Trait("Category","Unit")]public void GenerateTexture(){
        static double Upright(DccTextureStudioRecipe Recipe){
            var Normal=DccTextureStudioEngine.Generate(Recipe).NormalRgba;
            return Enumerable.Range(0,Normal.Length/4).Average(Index=>Normal[Index*4+2]/127.5-1);
        }
        {
            //凹凸の見え方は、絵の大きさで変わらない。面が横を向くほど強くもならない
            foreach(var Preset in new[]{"wood","grass"}){
                var Small=DccTextureStudioRecipe.CreatePreset(Preset);
                var Large=DccTextureStudioRecipe.CreatePreset(Preset);
                Large.Resolution=512;
                Assert.InRange(Upright(Small),0.7,0.99);
                Assert.Equal(Upright(Small),Upright(Large),0.06);
            }
        }
        {
            //強さ 0 は平ら
            var Flat=DccTextureStudioRecipe.CreatePreset("stone");
            Flat.NormalStrength=0f;
            Assert.Equal(1,Upright(Flat),0.01);
        }
    }

    [Fact,Trait("Category","Unit")]public void ApplyPostProcess(){
        static JsonNode Volume(string Text)=>JsonNode.Parse(Text)!["root"]!["children"]![0]!["components"]![1]!["members"]!;
        var Retro=DccPostProcessRecipe.CreatePreset("retro","昔");
        var Saved=DccAssetBridge.SavePostProcessAsset(this.GameDir,Retro);
        Assert.Equal(Retro.ToJson(),DccPostProcessRecipe.ReadJson(File.ReadAllText(Saved.FullPath)).ToJson());
        var Screen=Saved.SidecarRelativePaths[0];
        Assert.False(string.IsNullOrEmpty(this.Read(Screen).Program));
        var (Text,Id)=DccSurfaceScene.ApplyPostProcess(Scene,Retro,Screen);
        Assert.Equal(Screen,(string?)Volume(Text)["Materials"]);
        //人が足した材質と、この道具が決めない項目は残す
        var Edited=JsonNode.Parse(Text)!;
        var Members=Edited["root"]!["children"]![0]!["components"]![1]!["members"]!;
        Members["Materials"]="Assets/雨.material.json|"+Screen;
        Members["AutoExposure"]=true;
        var Warm=DccPostProcessRecipe.CreatePreset("warm","昔");
        var Next=DccAssetBridge.SavePostProcessAsset(this.GameDir,Warm);
        Assert.Empty(Next.SidecarRelativePaths);
        Assert.False(File.Exists(this.Full(Screen)));
        var (Again,Same)=DccSurfaceScene.ApplyPostProcess(Scene with{Text=Edited.ToJsonString()},Warm,null);
        Assert.Equal(Id,Same);
        Assert.Single(JsonNode.Parse(Again)!["root"]!["children"]!.AsArray());
        Assert.Equal("Assets/雨.material.json",(string?)Volume(Again)["Materials"]);
        Assert.True((bool)Volume(Again)["AutoExposure"]!);
        Assert.NotEqual((decimal)Volume(Text)["VignetteIntensity"]!,(decimal)Volume(Again)["VignetteIntensity"]!);
    }

    [Fact,Trait("Category","Unit")]public void ApplyMaterial(){
        const string Mesh="AIGameEngine.Runtime.Windows.StaticMesh";
        var Material=DccAssetBridge.SaveMaterialRecipe(this.GameDir,Layered("苔石")).RelativePath;
        var Model=DccAssetBridge.SaveShapeAsset(this.GameDir,new DccShapeRecipe{Name="岩"}).SidecarRelativePaths[0];
        var (Text,Id)=SceneEditing.PlaceGenerated(Scene,"岩",Model);
        static JsonObject? Part(string Text,string Type)=>JsonNode.Parse(Text)!["root"]!["children"]![0]!["components"]!.AsArray().OfType<JsonObject>().SingleOrDefault(Each=>(string?)Each["type"]==Type);
        Assert.NotNull(Part(Text,Mesh));
        {
            //モデルには、材質のファイルをつなぐ。親を選んでも、下の形に当たる。2 回当てても 1 つのまま
            var (Applied,Names)=DccSurfaceScene.ApplyMaterial(Scene with{Text=Text},this.GameDir,RootId,Material);
            Assert.Equal(["岩"],Names);
            Assert.Equal(Material,(string?)Part(Applied,"AIGameEngine.Runtime.Windows.MeshMaterials")!["members"]!["Paths"]);
            Assert.Equal(Applied,DccSurfaceScene.ApplyMaterial(Scene with{Text=Applied},this.GameDir,Id,Material).Text);
        }
        {
            //箱や球には、材質の中身をそのまま書く。前の材質の項目は残らない
            var Box=Scene with{Text=Scene.Text.Replace("\"children\":[]","\"children\":[{\"id\":\"22222222-2222-4222-8222-222222222222\",\"name\":\"箱\",\"components\":[{\"type\":\"AIGameEngine.Runtime.Windows.PrimitiveMesh\",\"members\":{}},{\"type\":\"AIGameEngine.Runtime.Windows.SurfaceMaterial\",\"members\":{\"ColorMap\":\"Assets/古い.png\"}}],\"children\":[]}]")};
            var Members=Part(DccSurfaceScene.ApplyMaterial(Box,this.GameDir,"22222222-2222-4222-8222-222222222222",Material).Text,"AIGameEngine.Runtime.Windows.SurfaceMaterial")!["members"]!;
            Assert.Null(Members["ColorMap"]);
            Assert.Equal(this.Read(Material).Program,(string?)Members["Program"]);
        }
        //形のない物には当てない
        Assert.Throws<InvalidOperationException>(()=>DccSurfaceScene.ApplyMaterial(Scene,this.GameDir,RootId,Material));
    }
}
