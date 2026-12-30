using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccSavedAssetResult(string RelativePath,string FullPath,IReadOnlyList<string> SidecarRelativePaths);

/// <summary>
/// DCC ワークスペースで編集した 3D メッシュ・材質・ドット絵・音楽・シーケンスを
/// ゲームの <c>Assets/</c> 配下へ標準形式（GLB / PNG / WAV / JSON / WGSL）で保存するブリッジ。
/// </summary>
public static class DccAssetBridge {
    private static readonly JsonSerializerOptions JsonOptions=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        WriteIndented=true,
        Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string SanitizeFileStem(string Raw,string Fallback="dcc_asset"){
        if(string.IsNullOrWhiteSpace(Raw)){return Fallback;}
        var Invalid=Path.GetInvalidFileNameChars();
        var Sb=new StringBuilder(Raw.Length);
        foreach(var Ch in Raw.Trim()){
            if(Ch==' '||Ch=='/'||Ch=='\\'||Array.IndexOf(Invalid,Ch)>=0){
                Sb.Append('_');
            }else{
                Sb.Append(Ch);
            }
        }
        var Result=Sb.ToString().Trim('_','.');
        return Result.Length==0?Fallback:Result;
    }

    public static DccSavedAssetResult SaveGeometryAsGlb(string GameDirectory,string BaseName,DccMeshData Mesh){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Mesh);
        var Stem=SanitizeFileStem(BaseName,"dcc_mesh");
        var RelPath=$"Assets/Models/{Stem}.glb";
        var FullPath=Path.Combine(GameDirectory,"Assets","Models",$"{Stem}.glb");
        WriteGlb(Mesh,FullPath);
        return new DccSavedAssetResult(RelPath,FullPath,[]);
    }

    public static DccSavedAssetResult SaveSpriteAsPng(string GameDirectory,string BaseName,DccPixelCanvas Canvas){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Canvas);
        var Stem=SanitizeFileStem(BaseName,"dcc_sprite");
        var RelPath=$"Assets/Sprites/{Stem}.png";
        var FullPath=Path.Combine(GameDirectory,"Assets","Sprites",$"{Stem}.png");
        var Flat=Canvas.FlattenRgba8();
        var Rgba=new byte[Flat.Length*4];
        for(var I=0;I<Flat.Length;I++){
            Rgba[I*4]=Flat[I].R;
            Rgba[I*4+1]=Flat[I].G;
            Rgba[I*4+2]=Flat[I].B;
            Rgba[I*4+3]=Flat[I].A;
        }
        DccVideoFileWriter.WritePngRgba8(FullPath,Canvas.Width,Canvas.Height,Rgba);
        return new DccSavedAssetResult(RelPath,FullPath,[]);
    }

    public static DccSavedAssetResult SaveMaterialRecipe(string GameDirectory,DccMaterialRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_material");
        var Dir=Path.Combine(GameDirectory,"Assets","Materials");
        Directory.CreateDirectory(Dir);

        var Compiled=DccMaterialCompiler.Compile(Recipe);
        var RelJson=$"Assets/Materials/{Stem}.material.json";
        var RelWgsl=$"Assets/Materials/{Stem}.wgsl";
        var RelHlsl=$"Assets/Materials/{Stem}.hlsl";
        var RelGlsl=$"Assets/Materials/{Stem}.glsl";

        var Json=JsonSerializer.Serialize(new{
            name=Recipe.Name,
            physicsMaterialTag=Recipe.PhysicsMaterialTag,
            audioMaterialTag=Recipe.AudioMaterialTag,
            toonSteps=Recipe.ToonSteps,
            structureHash=Compiled.StructureHash,
            layers=Recipe.Layers.Select(static L=>new{
                name=L.Name,
                baseLinearColor=new[]{L.BaseLinearColor.X,L.BaseLinearColor.Y,L.BaseLinearColor.Z},
                roughness=L.Roughness,
                metallic=L.Metallic,
                emissiveLinear=new[]{L.EmissiveLinear.X,L.EmissiveLinear.Y,L.EmissiveLinear.Z},
                maskSource=L.MaskSource.ToString(),
                opacity=L.Opacity
            }).ToArray(),
            shaders=new{wgsl=$"{Stem}.wgsl",hlsl=$"{Stem}.hlsl",glsl=$"{Stem}.glsl"}
        },JsonOptions);

        var FullJson=Path.Combine(Dir,$"{Stem}.material.json");
        File.WriteAllText(FullJson,Json+"\n",new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.wgsl"),Compiled.Wgsl,new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.hlsl"),Compiled.Hlsl,new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.glsl"),Compiled.Glsl,new UTF8Encoding(false));

        return new DccSavedAssetResult(RelJson,FullJson,[RelWgsl,RelHlsl,RelGlsl]);
    }

    public static DccSavedAssetResult SaveMusicAsset(string GameDirectory,DccMusicMap Map,ReadOnlySpan<float> MonoPcm,int SampleRate){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Map);
        var Stem=SanitizeFileStem(Map.Title,"dcc_music");
        var Dir=Path.Combine(GameDirectory,"Assets","Audio");
        Directory.CreateDirectory(Dir);

        var RelJson=$"Assets/Audio/{Stem}.music.json";
        var RelWav=$"Assets/Audio/{Stem}.wav";
        var FullJson=Path.Combine(Dir,$"{Stem}.music.json");
        File.WriteAllText(FullJson,Map.ToJson()+"\n",new UTF8Encoding(false));
        DccVideoFileWriter.WriteWavMono16(Path.Combine(Dir,$"{Stem}.wav"),MonoPcm,SampleRate);

        return new DccSavedAssetResult(RelJson,FullJson,[RelWav]);
    }

    public static DccSavedAssetResult SaveVfxAsset(string GameDirectory,DccVfxRecipe Recipe,ReadOnlySpan<float> AudioPcm,int SampleRate){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_vfx");
        var EffectsDir=Path.Combine(GameDirectory,"Assets","Effects");
        var SourceDir=Path.Combine(GameDirectory,"Source","Effects");
        Directory.CreateDirectory(EffectsDir);
        Directory.CreateDirectory(SourceDir);

        var RelJson=$"Assets/Effects/{Stem}.vfx.json";
        var RelWav=$"Assets/Effects/{Stem}.wav";
        var RelCs=$"Source/Effects/{Stem}Effect.cs";

        var FullJson=Path.Combine(EffectsDir,$"{Stem}.vfx.json");
        File.WriteAllText(FullJson,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        DccVideoFileWriter.WriteWavMono16(Path.Combine(EffectsDir,$"{Stem}.wav"),AudioPcm,SampleRate);
        var EffectCode=DccVfxSimulation.GenerateEffectCSharp(Recipe);
        File.WriteAllText(Path.Combine(SourceDir,$"{Stem}Effect.cs"),EffectCode,new UTF8Encoding(false));

        return new DccSavedAssetResult(RelJson,FullJson,[RelWav,RelCs]);
    }

    public static DccSavedAssetResult SaveSequenceAsset(string GameDirectory,DccSequenceAsset Sequence,IReadOnlyList<DccCameraCut> CameraCuts){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Sequence);
        var Stem=SanitizeFileStem(Sequence.SequenceId,"dcc_sequence");
        var Dir=Path.Combine(GameDirectory,"Assets","Sequences");
        Directory.CreateDirectory(Dir);

        var RelJson=$"Assets/Sequences/{Stem}.sequence.json";
        var FullJson=Path.Combine(Dir,$"{Stem}.sequence.json");
        var Json=JsonSerializer.Serialize(new{
            sequenceId=Sequence.SequenceId,
            lengthTicks=Sequence.LengthTicks,
            scalarTracks=Sequence.ScalarTracks.Select(static T=>new{
                targetPath=T.TargetPath,
                keys=T.Keys.Select(static K=>new{tick=K.Tick,value=K.Value}).ToArray()
            }).ToArray(),
            notifies=Sequence.Notifies.Select(static N=>new{tick=N.Tick,name=N.Name,payload=N.Payload}).ToArray(),
            cameraCuts=CameraCuts.Select(static C=>new{startTick=C.StartTick,endTick=C.EndTick,cameraName=C.CameraName,fovDegrees=C.FovDegrees}).ToArray()
        },JsonOptions);
        File.WriteAllText(FullJson,Json+"\n",new UTF8Encoding(false));
        return new DccSavedAssetResult(RelJson,FullJson,[]);
    }

    public static DccSavedAssetResult SaveWorldTerrainAsset(string GameDirectory,DccWorldSculptRecipe Recipe,DccMeshData TerrainMesh){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(TerrainMesh);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_terrain");
        var WorldsDir=Path.Combine(GameDirectory,"Assets","Worlds");
        Directory.CreateDirectory(WorldsDir);

        var RelJson=$"Assets/Worlds/{Stem}.terrain.json";
        var FullJson=Path.Combine(WorldsDir,$"{Stem}.terrain.json");
        File.WriteAllText(FullJson,Recipe.ToJson()+"\n",new UTF8Encoding(false));

        var GlbSaved=SaveGeometryAsGlb(GameDirectory,$"{Stem}_terrain",TerrainMesh);
        return new DccSavedAssetResult(RelJson,FullJson,[GlbSaved.RelativePath]);
    }

    public static DccSavedAssetResult SaveDialogueCutsceneAsset(string GameDirectory,DccDialogueScript Script,DccDialogueCutsceneResult Cutscene){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Script);
        ArgumentNullException.ThrowIfNull(Cutscene);
        var Stem=SanitizeFileStem(Script.Title,"dcc_dialogue");
        var Dir=Path.Combine(GameDirectory,"Assets","Sequences");
        Directory.CreateDirectory(Dir);

        var RelScript=$"Assets/Sequences/{Stem}.dialogue.json";
        var FullScript=Path.Combine(Dir,$"{Stem}.dialogue.json");
        File.WriteAllText(FullScript,Script.ToJson()+"\n",new UTF8Encoding(false));

        var SeqSaved=SaveSequenceAsset(GameDirectory,Cutscene.Sequence,Cutscene.CameraCuts);
        return new DccSavedAssetResult(RelScript,FullScript,[SeqSaved.RelativePath]);
    }

    public static DccSavedAssetResult SaveLocomotionAsset(string GameDirectory,DccLocomotionGraph Graph){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Graph);
        var Stem=SanitizeFileStem(Graph.Name,"dcc_locomotion");
        var Dir=Path.Combine(GameDirectory,"Assets","Motions");
        Directory.CreateDirectory(Dir);

        var RelJson=$"Assets/Motions/{Stem}.locomotion.json";
        var FullJson=Path.Combine(Dir,$"{Stem}.locomotion.json");
        File.WriteAllText(FullJson,Graph.ToJson()+"\n",new UTF8Encoding(false));
        return new DccSavedAssetResult(RelJson,FullJson,[]);
    }

    public static DccSavedAssetResult SaveLookdevAsset(string GameDirectory,DccLookdevSettings Settings){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Settings);
        var Stem=SanitizeFileStem(Settings.Name,"dcc_lookdev");
        var Dir=Path.Combine(GameDirectory,"Assets","Lookdev");
        Directory.CreateDirectory(Dir);

        var RelJson=$"Assets/Lookdev/{Stem}.lookdev.json";
        var FullJson=Path.Combine(Dir,$"{Stem}.lookdev.json");
        File.WriteAllText(FullJson,Settings.ToJson()+"\n",new UTF8Encoding(false));
        return new DccSavedAssetResult(RelJson,FullJson,[]);
    }

    public static DccSavedAssetResult SaveInspirationSet(string GameDirectory,DccInspirationExtractionResult Extracted){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Extracted);
        var Stem=SanitizeFileStem(Extracted.SourceName,"dcc_style");
        var StylesDir=Path.Combine(GameDirectory,"Assets","Styles");
        Directory.CreateDirectory(StylesDir);

        var RelStyle=$"Assets/Styles/{Stem}.style.json";
        var FullStyle=Path.Combine(StylesDir,$"{Stem}.style.json");
        var StyleJson=JsonSerializer.Serialize(new{
            name=Extracted.GeneratedStyleGuide.Name,
            averageSaturation=Extracted.AverageSaturation,
            averageLuminance=Extracted.AverageLuminance,
            palette=Extracted.Palette.Select(static P=>new{role=P.Role,hex=P.Hex,ratio=P.Ratio}).ToArray(),
            guide=Extracted.GeneratedStyleGuide,
            suggestedBgmMood=Extracted.SuggestedBgmMood,
            suggestedBgmBpm=Extracted.SuggestedBgmBpm
        },JsonOptions);
        File.WriteAllText(FullStyle,StyleJson+"\n",new UTF8Encoding(false));

        var MatSaved=SaveMaterialRecipe(GameDirectory,Extracted.SuggestedMaterial);
        var Sidecars=new List<string>{MatSaved.RelativePath};
        Sidecars.AddRange(MatSaved.SidecarRelativePaths);
        return new DccSavedAssetResult(RelStyle,FullStyle,Sidecars);
    }

    public static DccSavedAssetResult SaveUiHudAsset(string GameDirectory,DccUiHudRecipe Recipe,DccUiAudioResult Sounds){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Sounds);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_ui");
        var UiDir=Path.Combine(GameDirectory,"Assets","Ui");
        Directory.CreateDirectory(UiDir);

        var RelUi=$"Assets/Ui/{Stem}.cgeui";
        var RelTheme=$"Assets/Ui/{Stem}.cgeuitheme";
        var RelConfirm=$"Assets/Ui/{Stem}_confirm.wav";
        var RelCancel=$"Assets/Ui/{Stem}_cancel.wav";

        var FullUi=Path.Combine(UiDir,$"{Stem}.cgeui");
        File.WriteAllText(FullUi,DccUiHudEngine.ExportCgeUiJson(Recipe),new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(UiDir,$"{Stem}.cgeuitheme"),DccUiHudEngine.ExportCgeUiThemeJson(Recipe),new UTF8Encoding(false));
        DccVideoFileWriter.WriteWavMono16(Path.Combine(UiDir,$"{Stem}_confirm.wav"),Sounds.ConfirmPcm,Sounds.SampleRate);
        DccVideoFileWriter.WriteWavMono16(Path.Combine(UiDir,$"{Stem}_cancel.wav"),Sounds.CancelPcm,Sounds.SampleRate);
        return new DccSavedAssetResult(RelUi,FullUi,[RelTheme,RelConfirm,RelCancel]);
    }

    public static DccSavedAssetResult SaveCharacterLookAsset(string GameDirectory,DccCharacterLookRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_look");
        var Dir=Path.Combine(GameDirectory,"Assets","Characters");
        Directory.CreateDirectory(Dir);
        var Rel=$"Assets/Characters/{Stem}.look.json";
        var Full=Path.Combine(Dir,$"{Stem}.look.json");
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        return new DccSavedAssetResult(Rel,Full,[]);
    }

    public static DccSavedAssetResult SaveGameFeelAsset(string GameDirectory,DccGameFeelRecipe Recipe,ReadOnlySpan<float> HitPcm,int SampleRate){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_feel");
        var Dir=Path.Combine(GameDirectory,"Assets","Feel");
        Directory.CreateDirectory(Dir);
        var Rel=$"Assets/Feel/{Stem}.gamefeel.json";
        var RelWav=$"Assets/Feel/{Stem}.wav";
        var Full=Path.Combine(Dir,$"{Stem}.gamefeel.json");
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        DccVideoFileWriter.WriteWavMono16(Path.Combine(Dir,$"{Stem}.wav"),HitPcm,SampleRate);
        return new DccSavedAssetResult(Rel,Full,[RelWav]);
    }

    public static DccSavedAssetResult SaveDungeonAsset(string GameDirectory,DccDungeonRecipe Recipe,DccDungeonBuildResult Built){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Built);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_dungeon");
        var Dir=Path.Combine(GameDirectory,"Assets","Worlds");
        Directory.CreateDirectory(Dir);
        var Rel=$"Assets/Worlds/{Stem}.dungeon.json";
        var Full=Path.Combine(Dir,$"{Stem}.dungeon.json");
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        var Glb=SaveGeometryAsGlb(GameDirectory,$"{Stem}_dungeon",Built.Mesh);
        return new DccSavedAssetResult(Rel,Full,[Glb.RelativePath]);
    }

    public static DccSavedAssetResult SaveAdaptiveAudioAsset(string GameDirectory,DccAdaptiveAudioRecipe Recipe,ReadOnlySpan<float> Pcm,int SampleRate){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_adaptive");
        var Dir=Path.Combine(GameDirectory,"Assets","Audio");
        Directory.CreateDirectory(Dir);
        var Rel=$"Assets/Audio/{Stem}.adaptive.json";
        var RelWav=$"Assets/Audio/{Stem}.wav";
        var Full=Path.Combine(Dir,$"{Stem}.adaptive.json");
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        DccVideoFileWriter.WriteWavMono16(Path.Combine(Dir,$"{Stem}.wav"),Pcm,SampleRate);
        return new DccSavedAssetResult(Rel,Full,[RelWav]);
    }

    public static DccSavedAssetResult SaveShaderGraphAsset(string GameDirectory,DccShaderGraphRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_shader");
        var Dir=Path.Combine(GameDirectory,"Assets","Materials");
        Directory.CreateDirectory(Dir);
        var Rel=$"Assets/Materials/{Stem}.shadergraph.json";
        var Full=Path.Combine(Dir,$"{Stem}.shadergraph.json");
        var Utf8=new UTF8Encoding(false);
        File.WriteAllText(Full,Recipe.ToJson()+"\n",Utf8);
        var Compiled=DccShaderGraphCompiler.Compile(Recipe);
        var RelWgsl=$"Assets/Materials/{Stem}.graph.wgsl";
        var RelHlsl=$"Assets/Materials/{Stem}.graph.hlsl";
        var RelGlsl=$"Assets/Materials/{Stem}.graph.glsl";
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.graph.wgsl"),Compiled.Wgsl+"\n",Utf8);
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.graph.hlsl"),Compiled.Hlsl+"\n",Utf8);
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.graph.glsl"),Compiled.Glsl+"\n",Utf8);
        return new DccSavedAssetResult(Rel,Full,[RelWgsl,RelHlsl,RelGlsl]);
    }

    public static DccSavedAssetResult SavePostProcessAsset(string GameDirectory,DccPostProcessRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_post");
        var Dir=Path.Combine(GameDirectory,"Assets","Materials");
        Directory.CreateDirectory(Dir);
        var Rel=$"Assets/Materials/{Stem}.postprocess.json";
        var Full=Path.Combine(Dir,$"{Stem}.postprocess.json");
        var Utf8=new UTF8Encoding(false);
        File.WriteAllText(Full,Recipe.ToJson()+"\n",Utf8);
        var Compiled=DccPostProcessCompiler.Compile(Recipe);
        var RelWgsl=$"Assets/Materials/{Stem}.post.wgsl";
        var RelHlsl=$"Assets/Materials/{Stem}.post.hlsl";
        var RelGlsl=$"Assets/Materials/{Stem}.post.glsl";
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.post.wgsl"),Compiled.Wgsl+"\n",Utf8);
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.post.hlsl"),Compiled.Hlsl+"\n",Utf8);
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.post.glsl"),Compiled.Glsl+"\n",Utf8);
        return new DccSavedAssetResult(Rel,Full,[RelWgsl,RelHlsl,RelGlsl]);
    }

    public static DccSavedAssetResult SaveLocalizationAsset(string GameDirectory,DccLocalizationRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"game_strings");
        var Dir=Path.Combine(GameDirectory,"Assets","Localization");
        Directory.CreateDirectory(Dir);
        var Utf8=new UTF8Encoding(false);
        var RelJson=$"Assets/Localization/{Stem}.locale.json";
        var RelCsv=$"Assets/Localization/{Stem}.csv";
        var Full=Path.Combine(Dir,$"{Stem}.locale.json");
        File.WriteAllText(Full,Recipe.ToJson()+"\n",Utf8);
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.csv"),DccLocalizationEngine.ExportCsv(Recipe),Utf8);
        return new DccSavedAssetResult(RelJson,Full,[RelCsv]);
    }

    public static DccSavedAssetResult SaveTextureStudioAsset(string GameDirectory,DccTextureStudioRecipe Recipe,DccGeneratedTextureSet Set){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Set);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_texture");
        var Dir=Path.Combine(GameDirectory,"Assets","Textures");
        Directory.CreateDirectory(Dir);
        var Utf8=new UTF8Encoding(false);
        var RelJson=$"Assets/Textures/{Stem}.texstudio.json";
        var Full=Path.Combine(Dir,$"{Stem}.texstudio.json");
        File.WriteAllText(Full,Recipe.ToJson()+"\n",Utf8);

        var RelAlbedo=$"Assets/Textures/{Stem}_albedo.png";
        var RelNormal=$"Assets/Textures/{Stem}_normal.png";
        var RelRough=$"Assets/Textures/{Stem}_roughness.png";
        DccVideoFileWriter.WritePngRgba8(Path.Combine(Dir,$"{Stem}_albedo.png"),Set.Width,Set.Height,Set.AlbedoRgba);
        DccVideoFileWriter.WritePngRgba8(Path.Combine(Dir,$"{Stem}_normal.png"),Set.Width,Set.Height,Set.NormalRgba);
        DccVideoFileWriter.WritePngRgba8(Path.Combine(Dir,$"{Stem}_roughness.png"),Set.Width,Set.Height,Set.RoughnessRgba);
        var Sidecars=new List<string>{RelAlbedo,RelNormal,RelRough};
        if(Recipe.Kind==DccTextureKind.OrnateUiNineSlice){
            var ThemeRel=$"Assets/Ui/{Stem}_9slice.cgeuitheme";
            var UiDir=Path.Combine(GameDirectory,"Assets","Ui");
            Directory.CreateDirectory(UiDir);
            var ThemeJson=$$"""
            {
              "schema": "cge-ui-theme/2",
              "name": "{{Stem}}_9slice",
              "nineSliceTexture": "{{RelAlbedo}}",
              "slice": { "left": {{Recipe.SliceLeft}}, "right": {{Recipe.SliceRight}}, "top": {{Recipe.SliceTop}}, "bottom": {{Recipe.SliceBottom}} },
              "colors": { "accent": "{{Recipe.PrimaryHex}}", "surface": "{{Recipe.SecondaryHex}}" }
            }
            """;
            File.WriteAllText(Path.Combine(UiDir,$"{Stem}_9slice.cgeuitheme"),ThemeJson+"\n",Utf8);
            Sidecars.Add(ThemeRel);
        }
        return new DccSavedAssetResult(RelJson,Full,Sidecars);
    }

    public static DccSavedAssetResult SaveBalanceAsset(string GameDirectory,DccBalanceRecipe Recipe,DccBattleSimulationReport Report){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Report);
        var Stem=SanitizeFileStem(Recipe.Name,"game_balance");
        var Dir=Path.Combine(GameDirectory,"Assets","Data");
        Directory.CreateDirectory(Dir);
        var Utf8=new UTF8Encoding(false);
        var Rel=$"Assets/Data/{Stem}.balance.json";
        var Full=Path.Combine(Dir,$"{Stem}.balance.json");
        File.WriteAllText(Full,Recipe.ToJson()+"\n",Utf8);
        var RelReport=$"Assets/Data/{Stem}.simreport.txt";
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.simreport.txt"),Report.Summary+"\n",Utf8);
        return new DccSavedAssetResult(Rel,Full,[RelReport]);
    }

    public static DccSavedAssetResult SaveQuestGraphAsset(string GameDirectory,DccQuestGraphRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"main_quest");
        var Dir=Path.Combine(GameDirectory,"Assets","Quests");
        Directory.CreateDirectory(Dir);
        var Rel=$"Assets/Quests/{Stem}.quest.json";
        var Full=Path.Combine(Dir,$"{Stem}.quest.json");
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        return new DccSavedAssetResult(Rel,Full,[]);
    }

    public static DccSavedAssetResult SaveBossPatternAsset(string GameDirectory,DccBossPatternRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"boss_ai");
        var Dir=Path.Combine(GameDirectory,"Assets","Ai");
        Directory.CreateDirectory(Dir);
        var Utf8=new UTF8Encoding(false);
        var Rel=$"Assets/Ai/{Stem}.boss.json";
        var Full=Path.Combine(Dir,$"{Stem}.boss.json");
        File.WriteAllText(Full,Recipe.ToJson()+"\n",Utf8);
        var RelSummary=$"Assets/Ai/{Stem}.behavior.txt";
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.behavior.txt"),DccBossPatternEngine.GenerateBehaviorSummaryCode(Recipe),Utf8);
        return new DccSavedAssetResult(Rel,Full,[RelSummary]);
    }

    public static DccSavedAssetResult SaveLevelFlowAsset(string GameDirectory,DccLevelFlowRecipe Recipe,DccLevelFlowReport Report){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Report);
        var Stem=SanitizeFileStem(Recipe.Name,"stage_flow");
        var Dir=Path.Combine(GameDirectory,"Assets","Worlds");
        Directory.CreateDirectory(Dir);
        var Utf8=new UTF8Encoding(false);
        var Rel=$"Assets/Worlds/{Stem}.navflow.json";
        var Full=Path.Combine(Dir,$"{Stem}.navflow.json");
        File.WriteAllText(Full,Recipe.ToJson()+"\n",Utf8);
        var RelRep=$"Assets/Worlds/{Stem}.navflow.txt";
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.navflow.txt"),Report.Summary+"\n",Utf8);
        return new DccSavedAssetResult(Rel,Full,[RelRep]);
    }

    public static DccSavedAssetResult SaveCinematicCameraAsset(string GameDirectory,DccCinematicCameraRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Stem=SanitizeFileStem(Recipe.Name,"cinema_cam");
        var Dir=Path.Combine(GameDirectory,"Assets","Cameras");
        Directory.CreateDirectory(Dir);
        var Rel=$"Assets/Cameras/{Stem}.camrail.json";
        var Full=Path.Combine(Dir,$"{Stem}.camrail.json");
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        return new DccSavedAssetResult(Rel,Full,[]);
    }

    public static DccSavedAssetResult SaveFoliageAsset(string GameDirectory,DccFoliageRecipe Recipe,DccFoliageBuildResult Built){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Built);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_foliage");
        var Dir=Path.Combine(GameDirectory,"Assets","Foliage");
        var ModelDir=Path.Combine(GameDirectory,"Assets","Models");
        Directory.CreateDirectory(Dir);
        Directory.CreateDirectory(ModelDir);
        var Rel=$"Assets/Foliage/{Stem}.foliage.json";
        var Full=Path.Combine(Dir,$"{Stem}.foliage.json");
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        var GlbRel=$"Assets/Models/{Stem}.glb";
        WriteGlb(Built.Mesh,Path.Combine(ModelDir,$"{Stem}.glb"));
        return new DccSavedAssetResult(Rel,Full,[GlbRel]);
    }

    public static DccSavedAssetResult SaveAccessibilityAsset(string GameDirectory,DccAccessibilityRecipe Recipe,DccAccessibilityReport Report){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Report);
        var Stem=SanitizeFileStem(Recipe.Name,"accessibility_audit");
        var Dir=Path.Combine(GameDirectory,"Assets","Styles");
        Directory.CreateDirectory(Dir);
        var Utf8=new UTF8Encoding(false);
        var Rel=$"Assets/Styles/{Stem}.a11y.json";
        var Full=Path.Combine(Dir,$"{Stem}.a11y.json");
        File.WriteAllText(Full,Recipe.ToJson()+"\n",Utf8);
        var RelRep=$"Assets/Styles/{Stem}.a11y.txt";
        File.WriteAllText(Path.Combine(Dir,$"{Stem}.a11y.txt"),Report.Summary+"\n",Utf8);
        return new DccSavedAssetResult(Rel,Full,[RelRep]);
    }

    /// <summary>
    /// 外部依存なしの最小 glTF 2.0 バイナリ（.glb）書き出し。
    /// POSITION / NORMAL / TEXCOORD_0 / SCALAR uint32 indices を格納する。
    /// </summary>
    public static void WriteGlb(DccMeshData Mesh,string FilePath){
        ArgumentNullException.ThrowIfNull(Mesh);
        if(Mesh.Positions.Length==0||Mesh.Indices.Length==0){
            throw new ArgumentException("Empty mesh cannot be exported to GLB.",nameof(Mesh));
        }
        var Dir=Path.GetDirectoryName(FilePath);
        if(!string.IsNullOrEmpty(Dir)){Directory.CreateDirectory(Dir);}

        var PosBytes=Mesh.Positions.Length*12;
        var NormBytes=Mesh.Normals.Length*12;
        var UvBytes=Mesh.Uvs.Length*8;
        var IdxBytes=Mesh.Indices.Length*4;

        var MinPos=new Vector3(float.PositiveInfinity);
        var MaxPos=new Vector3(float.NegativeInfinity);
        foreach(var P in Mesh.Positions){
            MinPos=Vector3.Min(MinPos,P);
            MaxPos=Vector3.Max(MaxPos,P);
        }

        var BinOffsetNorm=PosBytes;
        var BinOffsetUv=BinOffsetNorm+NormBytes;
        var BinOffsetIdx=BinOffsetUv+UvBytes;
        var BinRawLength=BinOffsetIdx+IdxBytes;
        var BinPad=(4-(BinRawLength&3))&3;
        var BinLength=BinRawLength+BinPad;

        var Bin=new byte[BinLength];
        var Span=Bin.AsSpan();
        for(var I=0;I<Mesh.Positions.Length;I++){
            var P=Mesh.Positions[I];
            var Off=I*12;
            BinaryPrimitives.WriteSingleLittleEndian(Span.Slice(Off,4),P.X);
            BinaryPrimitives.WriteSingleLittleEndian(Span.Slice(Off+4,4),P.Y);
            BinaryPrimitives.WriteSingleLittleEndian(Span.Slice(Off+8,4),P.Z);
        }
        for(var I=0;I<Mesh.Normals.Length;I++){
            var N=Mesh.Normals[I];
            var Off=BinOffsetNorm+I*12;
            BinaryPrimitives.WriteSingleLittleEndian(Span.Slice(Off,4),N.X);
            BinaryPrimitives.WriteSingleLittleEndian(Span.Slice(Off+4,4),N.Y);
            BinaryPrimitives.WriteSingleLittleEndian(Span.Slice(Off+8,4),N.Z);
        }
        for(var I=0;I<Mesh.Uvs.Length;I++){
            var U=Mesh.Uvs[I];
            var Off=BinOffsetUv+I*8;
            BinaryPrimitives.WriteSingleLittleEndian(Span.Slice(Off,4),U.X);
            BinaryPrimitives.WriteSingleLittleEndian(Span.Slice(Off+4,4),U.Y);
        }
        for(var I=0;I<Mesh.Indices.Length;I++){
            BinaryPrimitives.WriteUInt32LittleEndian(Span.Slice(BinOffsetIdx+I*4,4),(uint)Mesh.Indices[I]);
        }

        var Gltf=new{
            asset=new{version="2.0",generator="AIGameEngine DCC"},
            scene=0,
            scenes=new[]{new{nodes=new[]{0}}},
            nodes=new[]{new{mesh=0,name="DccMesh"}},
            meshes=new[]{new{
                name="DccMesh",
                primitives=new[]{new{
                    attributes=new{POSITION=0,NORMAL=1,TEXCOORD_0=2},
                    indices=3
                }}
            }},
            buffers=new[]{new{byteLength=BinRawLength}},
            bufferViews=new[]{
                new{buffer=0,byteOffset=0,byteLength=PosBytes,target=34962},
                new{buffer=0,byteOffset=BinOffsetNorm,byteLength=NormBytes,target=34962},
                new{buffer=0,byteOffset=BinOffsetUv,byteLength=UvBytes,target=34962},
                new{buffer=0,byteOffset=BinOffsetIdx,byteLength=IdxBytes,target=34963}
            },
            accessors=new object[]{
                new{bufferView=0,componentType=5126,count=Mesh.Positions.Length,type="VEC3",min=new[]{MinPos.X,MinPos.Y,MinPos.Z},max=new[]{MaxPos.X,MaxPos.Y,MaxPos.Z}},
                new{bufferView=1,componentType=5126,count=Mesh.Normals.Length,type="VEC3"},
                new{bufferView=2,componentType=5126,count=Mesh.Uvs.Length,type="VEC2"},
                new{bufferView=3,componentType=5125,count=Mesh.Indices.Length,type="SCALAR"}
            }
        };

        var JsonRaw=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Gltf));
        var JsonPad=(4-(JsonRaw.Length&3))&3;
        var JsonLength=JsonRaw.Length+JsonPad;

        var TotalLength=12+8+JsonLength+8+BinLength;
        using var Stream=File.Create(FilePath);
        using var Writer=new BinaryWriter(Stream);
        // GLB Header
        Writer.Write(0x46546C67u); // "glTF"
        Writer.Write(2u);          // version 2
        Writer.Write((uint)TotalLength);
        // JSON Chunk
        Writer.Write((uint)JsonLength);
        Writer.Write(0x4E4F534Au); // "JSON"
        Writer.Write(JsonRaw);
        for(var I=0;I<JsonPad;I++){Writer.Write((byte)0x20);} // space padding
        // BIN Chunk
        Writer.Write((uint)BinLength);
        Writer.Write(0x004E4942u); // "BIN\0"
        Writer.Write(Bin);
    }
}
