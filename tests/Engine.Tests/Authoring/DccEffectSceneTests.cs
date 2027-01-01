using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Studio;
using Xunit;

namespace AIGameEngine.AuthoringTests;

/// <summary>道具で作った効果・天候・手触りを、保存し、開き直し、ゲームで使う形にする。</summary>
public sealed class DccEffectSceneTests:IDisposable{
    private readonly string GameDir=Path.Combine(Path.GetTempPath(),"aige_dcc_effect_"+Guid.NewGuid().ToString("N"));
    private static readonly Document Scene=new("Scenes/Test.json","""{"schemaVersion":3,"root":{"id":"11111111-1111-4111-8111-111111111111","name":"根","components":[],"children":[]}}""","r1");

    public DccEffectSceneTests()=>Directory.CreateDirectory(this.GameDir);
    public void Dispose()=>Directory.Delete(this.GameDir,recursive:true);

    private static JsonObject Root(string Text)=>JsonNode.Parse(Text)!["root"]!.AsObject();
    private static IEnumerable<JsonObject> Parts(JsonObject Node,string Type)=>
        Node["components"]!.AsArray().OfType<JsonObject>().Where(Part=>((string)Part["type"]!).Split('.')[^1]==Type)
            .Concat(Node["children"]!.AsArray().OfType<JsonObject>().SelectMany(Child=>Parts(Child,Type)));
    private static JsonObject Members(string Text,string Type)=>Assert.Single(Parts(Root(Text),Type))["members"]!.AsObject();
    private string Read(string RelativePath)=>File.ReadAllText(Path.Combine(this.GameDir,RelativePath));
    private DccSavedAssetResult SaveVfx(DccVfxRecipe Recipe)=>DccAssetBridge.SaveVfxAsset(this.GameDir,Recipe,new float[2000],44100);
    private DccSavedAssetResult SaveFeel(DccGameFeelRecipe Recipe)=>DccAssetBridge.SaveGameFeelAsset(this.GameDir,Recipe,new float[2000],44100);

    [Theory]
    [InlineData(DccVfxPreset.FireExplosion)]
    [InlineData(DccVfxPreset.BlueMagicFlame)]
    [InlineData(DccVfxPreset.SwordSlash)]
    [InlineData(DccVfxPreset.StoneShatter)]
    [InlineData(DccVfxPreset.MetalCrash)]
    [InlineData(DccVfxPreset.WaterSplash)]
    public void SavedEffectReopensAndHasSizeAndSpeedInTheGame(DccVfxPreset Preset){
        var Recipe=DccVfxRecipe.CreatePreset(Preset,"見本");
        Recipe.Count=77;
        var Saved=this.SaveVfx(Recipe);
        Assert.Equal(Recipe.ToJson(),DccVfxRecipe.ReadJson(this.Read(Saved.RelativePath)).ToJson());
        var Code=this.Read(Saved.SidecarRelativePaths[1]);
        Assert.Contains(Saved.SidecarRelativePaths[0],Code,StringComparison.Ordinal);
        var Effect=Assert.Single(EffectDocument.Read(Code));
        Assert.False(Effect.HasMistakes,Code);
        Assert.Contains("Velocity",Code,StringComparison.Ordinal);
        Assert.Contains("Size",Code,StringComparison.Ordinal);
    }

    [Fact]public void HandEditedEffectCodeAndForeignTypesAreNotOverwritten(){
        var Recipe=DccVfxRecipe.CreatePreset(DccVfxPreset.FireExplosion,"Boom");
        var Code=Path.Combine(this.GameDir,this.SaveVfx(Recipe).SidecarRelativePaths[1]);
        // 道具が書いたままなら、設定を変えて書き直せる。
        Recipe.Count++;
        this.SaveVfx(Recipe);
        File.AppendAllText(Code,"// 自分で足した行\n");
        var (Mine,Before)=(File.ReadAllText(Code),this.Read("Assets/Effects/Boom.vfx.json"));
        Recipe.Count++;
        Assert.ThrowsAny<Exception>(()=>this.SaveVfx(Recipe));
        Assert.Equal(Mine,File.ReadAllText(Code));
        Assert.Equal(Before,this.Read("Assets/Effects/Boom.vfx.json"));

        File.WriteAllText(Path.Combine(this.GameDir,"Source","Mine.cs"),"public struct FlareBurst{}");
        Assert.ThrowsAny<Exception>(()=>this.SaveVfx(DccVfxRecipe.CreatePreset(DccVfxPreset.FireExplosion,"Flare")));
    }

    [Theory]
    [InlineData(DccVfxPreset.FireExplosion)]
    [InlineData(DccVfxPreset.StoneShatter)]
    [InlineData(DccVfxPreset.WaterSplash)]
    public void PlacedEffectIsNotDuplicated(DccVfxPreset Preset){
        var Recipe=DccVfxRecipe.CreatePreset(Preset,"Item");
        var (Once,Id)=DccVfxScene.Place(Scene,Recipe);
        var (Twice,Same)=DccVfxScene.Place(Scene with{Text=Once},Recipe);
        Assert.Equal(Id,Same);
        Assert.True(JsonNode.DeepEquals(Root(Once),Root(Twice)));
        Assert.Single(Root(Twice)["children"]!.AsArray());
    }

    [Fact]public void EffectFileOfAnotherKindIsRejected(){
        Assert.Throws<InvalidDataException>(()=>DccVfxRecipe.ReadJson("""{"name":"X","kind":"FluidSplash","preset":"FireExplosion"}"""));
        Assert.ThrowsAny<Exception>(()=>DccVfxRecipe.ReadJson("{}"));
    }

    [Fact]public void LookdevBecomesStandardComponentsOnce(){
        var Settings=DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.RainyNight);
        var (Once,_)=DccLookdevScene.Place(Scene,Settings);
        var (Twice,_)=DccLookdevScene.Place(Scene with{Text=Once},Settings);
        Assert.True(JsonNode.DeepEquals(Root(Once),Root(Twice)));
        foreach(var Type in new[]{"DirectionalLight","SkyAtmosphere","SkyLight","ExponentialHeightFog","PostProcessVolume","LookdevRain"}){Members(Twice,Type);}
        // 晴れに替えると、雨の物は消える。
        var (Dry,_)=DccLookdevScene.Place(Scene with{Text=Twice},DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Noon));
        Assert.Empty(Parts(Root(Dry),"LookdevRain"));
        Assert.True((float)Members(Dry,"ExponentialHeightFog")["FogDensity"]!<(float)Members(Twice,"ExponentialHeightFog")["FogDensity"]!);
    }

    [Fact]public void LookdevKeepsOtherValuesAndTurnsTheSunTowardItsAzimuth(){
        var Settings=DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Noon);
        Settings.SunAzimuthDegrees=90;
        var Placed=JsonNode.Parse(DccLookdevScene.Place(Scene,Settings).Text)!;
        Assert.Single(Parts(Placed["root"]!.AsObject(),"ExponentialHeightFog"))["members"]!["FogHeightFalloff"]=0.7;
        Settings.FogDensity=1;
        var (Text,_)=DccLookdevScene.Place(Scene with{Text=Placed.ToJsonString()},Settings);
        Assert.Equal(0.7f,(float)Members(Text,"ExponentialHeightFog")["FogHeightFalloff"]!);
        Assert.Equal(0.25f,(float)Members(Text,"ExponentialHeightFog")["FogDensity"]!,4);
        // 編集画面の読み手で、光の来る向きを確かめる。F を 0 度、R を 90 度とする。
        var Lights=ScenePreviewGeometry.Read(Text,static _=>null,CancellationToken.None);
        var Rise=DccLookdevDirector.EvaluateAtmosphere(Settings).SunElevationDegrees*MathF.PI/180;
        Assert.True(Vector3.Distance(new(MathF.Cos(Rise),MathF.Sin(Rise),0),Lights.TowardLight)<0.01f,Lights.TowardLight.ToString());
        Assert.Equal(0.025f,Lights.Fog.X,4);
    }

    [Fact]public void LookdevViewChangesWithEveryKnobItCanShow(){
        ScenePreviewGeometry View(Action<DccLookdevSettings> Change){
            var Settings=DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Noon);
            Change(Settings);
            return DccLookdevScene.Lights(SceneEditing.SetEnvironment(Scene,DccLookdevScene.Environment(Settings)).Text,true,CancellationToken.None);
        }
        var Noon=View(static _=>{});
        Assert.InRange(Noon.AtmosphereRadiance!.Value.Z/ScenePreviewGeometry.Read(SceneEditing.SetEnvironment(Scene,DccLookdevScene.Environment(DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Noon))).Text,static _=>null,CancellationToken.None).AtmosphereRadiance!.Value.Z,0.7f,1.3f);
        Assert.True(View(static S=>S.FogDensity=0.8f).Fog.X>Noon.Fog.X*10);
        Assert.NotEqual(Noon.TowardLight,View(static S=>S.SunAzimuthDegrees=20).TowardLight);
        Assert.True(View(static S=>S.HourOfDay=23).AtmosphereRadiance!.Value.Length()<Noon.AtmosphereRadiance!.Value.Length()*0.3f);
        Assert.True(View(static S=>S.ExposureEv=1).SunRadiance.Length()>Noon.SunRadiance.Length()*1.5f);
    }

    [Fact]public void LookdevSettingsSurviveHistoryAndFiles(){
        var Settings=DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Sunset,"夕方");
        Settings.RainIntensity=0.3f;
        Assert.Equal(Settings.ToJson(),DccLookdevSettings.ReadJson(DccLookdevDirector.ToHistoryParameters(Settings)["SettingsJson"]).ToJson());
        var Saved=DccAssetBridge.SaveLookdevAsset(this.GameDir,Settings);
        Assert.Equal(Settings.ToJson(),DccLookdevSettings.ReadJson(this.Read(Saved.RelativePath)).ToJson());
        Assert.False(Assert.Single(EffectDocument.Read(this.Read(DccLookdevRain.FileName))).HasMistakes);
    }

    [Fact]public void SavedFeelReopensAndSharesOneSetOfCode(){
        var Recipe=DccGameFeelRecipe.CreatePreset(DccGameFeelPreset.HeavySlash,"重い一撃");
        Recipe.SlowMotionSeconds=0.5f;
        var Saved=this.SaveFeel(Recipe);
        Assert.Equal(Recipe.ToJson(),DccGameFeelRecipe.ReadJson(this.Read(Saved.RelativePath)).ToJson());
        var Code=this.Read(DccGameFeelSource.FileName("重い一撃"));
        Assert.Contains("SlowSeconds=0.5f",Code,StringComparison.Ordinal);
        Assert.Contains(Saved.SidecarRelativePaths[0],Code,StringComparison.Ordinal);
        // 共通の仕組みは 1 つだけで、人が直した物は残す。
        var Shared=Path.Combine(this.GameDir,DccGameFeelSource.SharedFile);
        File.AppendAllText(Shared,"// 自分で足した行\n");
        var Mine=File.ReadAllText(Shared);
        this.SaveFeel(DccGameFeelRecipe.CreatePreset(DccGameFeelPreset.LightCombo,"Light"));
        Assert.Equal(Mine,File.ReadAllText(Shared));
        // 設定のファイルを手で直していれば、上書きせずに断る。
        File.AppendAllText(Path.Combine(this.GameDir,DccGameFeelSource.FileName("重い一撃")),"// 自分で足した行\n");
        Assert.ThrowsAny<Exception>(()=>this.SaveFeel(Recipe));
    }

    [Fact]public void FeelCueHoldsShakesAndFlashesThenCatchesUp(){
        var Recipe=DccGameFeelRecipe.CreatePreset(DccGameFeelPreset.HeavySlash);
        DccGameFeelCue[] Cues=[new(20,Recipe)];
        Assert.Equal(new(19,0,0,0),DccGameFeelTimeline.Evaluate(Cues,19));
        {
            // 止めている間は、当たった時点の絵のまま。
            for(var Tick=20;Tick<=20+Recipe.HitstopFrames;Tick++){Assert.Equal(20,DccGameFeelTimeline.Evaluate(Cues,Tick).Tick);}
            Assert.True(DccGameFeelTimeline.Evaluate(Cues,20).Flash>0.5f);
            Assert.NotEqual(0,DccGameFeelTimeline.Evaluate(Cues,22).ShakeX);
        }
        {
            // 時点は戻らず、最後は元のタイムラインに追い付く。
            var Before=0L;
            for(var Tick=0;Tick<120;Tick++){
                var Now=DccGameFeelTimeline.Evaluate(Cues,Tick).Tick;
                Assert.InRange(Now,Before,Before+3);
                Before=Now;
            }
            Assert.Equal(new(200,0,0,0),DccGameFeelTimeline.Evaluate(Cues,200));
        }
        {
            // 長い間が空いた後の合図も、重なった合図も計算できる。
            Assert.Equal(900,DccGameFeelTimeline.Evaluate([new(20,Recipe),new(900,Recipe)],900).Tick);
            Assert.True(DccGameFeelTimeline.Evaluate([new(20,Recipe),new(22,Recipe)],40).Tick<40);
        }
        {
            // 動画の絵にも出る。
            var Pixels=new byte[16*9*4];
            DccGameFeelTimeline.Apply(Pixels,16,9,55,new(0,0,0,0.5f));
            Assert.Equal(128,Pixels[0]);
            var Row=Enumerable.Range(0,64*36*4).Select(static Index=>(byte)(Index/4%64)).ToArray();
            DccGameFeelTimeline.Apply(Row,64,36,55,new(0,0.5f,0,0));
            Assert.True(Row[0]>0);
        }
    }

    [Fact]public void AiRejectsUnknownValuesAndPlacesWhatItMakes(){
        var Games=Path.Combine(this.GameDir,"Games");
        Directory.CreateDirectory(Games);
        var Engine=new DirectoryInfo(AppContext.BaseDirectory);
        while(Engine!=null&&!File.Exists(Path.Combine(Engine.FullName,"AIGameEngine.slnx"))){Engine=Engine.Parent;}
        var Workspace=new GameWorkspace(Engine!.FullName,Games,null);
        Workspace.Create("G","ThirdPerson");
        Assert.Contains("blue_magic",Assert.Throws<ArgumentException>(()=>DccAiCommandService.GenerateVfx(Workspace,"G","A","花火")).Message,StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(()=>DccAiCommandService.GenerateVfx(Workspace,"G","A","water",Intensity:3));
        Assert.Throws<ArgumentException>(()=>DccAiCommandService.GenerateVfx(Workspace,"G","A","fire","みどり"));
        Assert.Throws<ArgumentException>(()=>DccAiCommandService.GenerateLookdevPreset(Workspace,"G","A","吹雪"));
        Assert.Throws<ArgumentException>(()=>DccAiCommandService.GenerateGameFeel(Workspace,"G","A","ふわふわ"));

        var First=DccAiCommandService.GenerateVfx(Workspace,"G","Boom","fire","#00FF00",3);
        var Second=DccAiCommandService.GenerateVfx(Workspace,"G","Boom","blue_magic");
        Assert.NotEqual(First.RelativePath,Second.RelativePath);
        var Recipe=DccVfxRecipe.ReadJson(File.ReadAllText(Path.Combine(Workspace.GameDirectory("G"),First.RelativePath)));
        Assert.Equal(3,Recipe.EmissiveIntensity);
        Assert.True(Recipe.LinearColorG>1&&Recipe.LinearColorR==0);
        DccAiCommandService.GenerateLookdevPreset(Workspace,"G","Evening","sunset");
        var Path_=Workspace.Inspect("G").Files.First(static File=>File.StartsWith("Scenes/",StringComparison.Ordinal));
        var Text=Workspace.Read("G",Path_).Text;
        Assert.Contains("\"Boom\"",Text,StringComparison.Ordinal);
        Assert.Equal(DccLookdevScene.Environment(DccLookdevSettings.CreatePreset(DccTimeOfDayPreset.Sunset)).FogDensity!.Value,(float)Members(Text,"ExponentialHeightFog")["FogDensity"]!,4);
    }
}
