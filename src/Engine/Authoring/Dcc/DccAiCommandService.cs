using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccAiGeometryResult(
    string RelativePath,
    string AssetName,
    string ShapeKind,
    int VertexCount,
    int TriangleCount,
    int ClusterCount,
    int ColliderCount,
    string? ScenePath,
    string? PlacedNodeId,
    string? SceneRevision,
    string Summary);

public sealed record DccAiMaterialResult(
    string RelativePath,
    IReadOnlyList<string> ShaderRelativePaths,
    string MaterialName,
    string StructureHash,
    string PhysicsMaterialTag,
    string AudioMaterialTag,
    string Summary);

public sealed record DccAiSpriteResult(
    string RelativePath,
    string AssetName,
    string Motif,
    int Width,
    int Height,
    string Summary);

public sealed record DccAiMusicResult(
    string RelativePath,
    string WavRelativePath,
    string Title,
    int Bpm,
    int NoteCount,
    bool AiEarPassed,
    double LoudnessLufs,
    string Summary);

public sealed record DccAiTimelineExportResult(
    string SequenceRelativePath,
    string OutputDirectory,
    string ManifestPath,
    string AudioWavPath,
    int FrameCount,
    int AudioTrackCount,
    bool DuckingApplied,
    bool AiEarPassed,
    string RenderSource,
    string RenderMode,
    string? Mp4Path,
    string DeterministicHash,
    string Summary);

public sealed record DccAiStyleAuditResult(
    string AssetId,
    string GuideName,
    bool Passed,
    IReadOnlyList<string> Violations,
    DccAssetStyleMetrics Harmonized,
    string Summary);

public sealed record DccAiOptimizeResult(
    string ShapeKind,
    int VertexCount,
    int TriangleCount,
    int ClusterCount,
    int ColliderCount,
    int DistanceFieldResolution,
    string Summary);

public sealed record DccAiVfxResult(
    string RelativePath,
    string AudioWavRelativePath,
    string EffectCSharpRelativePath,
    string AssetName,
    string Kind,
    string Preset,
    string AudioMaterialTag,
    bool AiEarPassed,
    double LoudnessLufs,
    string Summary);

public sealed record DccAiWorldResult(
    string RelativePath,
    string GlbRelativePath,
    string AssetName,
    int ScatterCount,
    int RiverCellCount,
    int RoadCellCount,
    bool StylePassed,
    string Summary);

public sealed record DccAiDialogueResult(
    string ScriptRelativePath,
    string SequenceRelativePath,
    string Title,
    int LineCount,
    int CameraCutCount,
    int AudioTrackCount,
    string Summary);

public sealed record DccAiLocomotionResult(
    string RelativePath,
    string AssetName,
    string GroundMaterialTag,
    int TransitionCount,
    bool FootstepAiEarPassed,
    string Summary);

public sealed record DccAiLookdevResult(
    string RelativePath,
    string AssetName,
    string Preset,
    float HourOfDay,
    float SunIntensity,
    string Summary);

public sealed record DccAiInspirationResult(
    string StyleRelativePath,
    string MaterialRelativePath,
    string SourceName,
    IReadOnlyList<string> PaletteHexes,
    string SuggestedBgmMood,
    int SuggestedBgmBpm,
    string Summary);

public sealed record DccAiUiHudResult(
    string UiRelativePath,
    string ThemeRelativePath,
    string AssetName,
    string Preset,
    bool SafeAreaPassed,
    bool AudioAiEarPassed,
    string Summary);

public sealed record DccAiCharacterLookResult(
    string RelativePath,
    string AssetName,
    string ActiveOutfit,
    int SpringChainCount,
    string Summary);

public sealed record DccAiGameFeelResult(
    string RelativePath,
    string AudioWavRelativePath,
    string AssetName,
    int HitstopFrames,
    bool AudioAiEarPassed,
    string Summary);

public sealed record DccAiDungeonResult(
    string RelativePath,
    string GlbRelativePath,
    string AssetName,
    int RoomCount,
    int DoorCount,
    bool PathReachable,
    int ColliderCount,
    string Summary);

public sealed record DccAiAdaptiveAudioResult(
    string RelativePath,
    string AudioWavRelativePath,
    string AssetName,
    int ActiveLayerCount,
    bool AiEarPassed,
    string Summary);

public sealed record DccAiReleaseResult(
    string OutputDirectory,
    string TrailerManifestPath,
    string KeyVisualPngPath,
    string AuditReportJsonPath,
    bool OverallReady,
    string Summary);

public sealed record DccAiShaderGraphResult(
    string RelativePath,
    IReadOnlyList<string> ShaderRelativePaths,
    string AssetName,
    string Preset,
    int NodeCount,
    string StructureHash,
    string Summary);

public sealed record DccAiPostProcessResult(
    string RelativePath,
    IReadOnlyList<string> ShaderRelativePaths,
    string AssetName,
    string Preset,
    string TonemapMode,
    string StructureHash,
    string Summary);

public sealed record DccAiLocalizationResult(
    string RelativePath,
    string CsvRelativePath,
    int EntryCount,
    int OverflowCount,
    bool Passed,
    string Summary);

public sealed record DccAiTextureStudioResult(
    string RelativePath,
    IReadOnlyList<string> OutputRelativePaths,
    string AssetName,
    string Kind,
    float SeamError,
    bool IsSeamless,
    string Summary);

public sealed record DccAiDependencyAuditResult(
    int TotalAssets,
    int TotalEdges,
    int BrokenCount,
    int UnusedCount,
    int RepairedCount,
    string Summary);

public sealed record DccAiBalanceResult(
    string RelativePath,
    string AssetName,
    string Difficulty,
    int TestLevel,
    float WinRate,
    float AverageKillSeconds,
    bool IsBalanced,
    string Summary);

public sealed record DccAiQuestGraphResult(
    string RelativePath,
    string AssetName,
    int NodeCount,
    int ReachableEndingCount,
    bool Passed,
    string Summary);

public sealed record DccAiBossPatternResult(
    string RelativePath,
    string AssetName,
    int PhaseCount,
    int ActionCount,
    bool IsFair,
    string Summary);

public sealed record DccAiLevelFlowResult(
    string RelativePath,
    string AssetName,
    bool GoalReachable,
    int WaypointCount,
    int BottleneckCount,
    string Summary);

public sealed record DccAiCinematicCameraResult(
    string RelativePath,
    string AssetName,
    string RailKind,
    float VerticalFovDegrees,
    float RuleOfThirdsScore,
    bool FramingPassed,
    string Summary);

public sealed record DccAiFoliageResult(
    string RelativePath,
    string GlbRelativePath,
    string AssetName,
    string Kind,
    string Season,
    int TriangleCount,
    string Summary);

public sealed record DccAiAccessibilityResult(
    string RelativePath,
    float TextContrastRatio,
    bool PhotosensitivitySafe,
    bool OverallPassed,
    string Summary);

public enum DccAiCommandKind{
    Geometry,
    Material,
    ShaderGraph,
    PostProcess,
    Localization,
    SeamlessTexture,
    AssetDependencies,
    GameBalance,
    QuestGraph,
    BossPattern,
    LevelFlow,
    CinematicCamera,
    FoliageStudio,
    AccessibilityAudit,
    Sprite,
    Music,
    Vfx,
    WorldTerrain,
    DialogueCutscene,
    LocomotionGraph,
    LookdevPreset,
    InspirationStyle,
    UiHud,
    CharacterLook,
    GameFeel,
    DungeonLayout,
    AdaptiveAudio,
    ReleasePackage,
    TimelineExport,
    StyleAudit,
    OptimizeReport,
    Undo,
    Redo,
    UndoAi
}

public sealed record DccAiParsedCommand(
    DccAiCommandKind Kind,
    string AssetName,
    string Variant,
    bool PlaceInScene=true,
    string? ColorHex=null,
    int NumberValue=0);

/// <summary>
/// MCP サーバーと Studio 右パネル AI チャットの双方から共通に呼び出す、AI ファースト DCC コマンドサービス。
/// すべての生成結果は決定論的に構築し、ゲームの <c>Assets/</c> または <c>Exports/</c> へ標準形式で保存する。
/// </summary>
public static partial class DccAiCommandService{
    public static DccAiGeometryResult GenerateGeometry(
        GameWorkspace Workspace,
        string GameName,
        string AssetName,
        string ShapeKind="smooth_union",
        float Scale=1.0f,
        float Blend=0.22f,
        bool PlaceInScene=true,
        string? ScenePath=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);

        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_model");
        var NormalizedShape=NormalizeShapeKind(ShapeKind);
        var Sdf=BuildSdf(NormalizedShape,Math.Clamp(Scale,0.25f,4.0f),Math.Clamp(Blend,0.02f,0.6f));
        var Half=Math.Clamp(Scale,0.25f,4.0f)*1.3f;
        var Min=new Vector3(-Half,-Half,-Half);
        var Max=new Vector3(Half,Half,Half);

        var Optimized=DccAutoOptimizePipeline.Run(Sdf,Min,Max,MeshResolution:14,FieldResolution:10);
        var Saved=DccAssetBridge.SaveGeometryAsGlb(GameDir,SafeName,Optimized.MeshWithAutoUv);

        string? TargetScene=null;
        string? PlacedNodeId=null;
        string? SceneRevision=null;
        if(PlaceInScene){
            var Files=Workspace.Inspect(GameName).Files;
            TargetScene=!string.IsNullOrWhiteSpace(ScenePath)&&Files.Contains(ScenePath)
                ?ScenePath
                :Files.FirstOrDefault(static F=>F.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&F.EndsWith(".json",StringComparison.OrdinalIgnoreCase));
            if(TargetScene!=null){
                var Doc=Workspace.Read(GameName,TargetScene);
                var (Text,Id)=SceneEditing.AddImportedMesh(Doc,SafeName,Saved.RelativePath,HasSkin:false,0,0,0);
                var SavedDoc=Workspace.Save(GameName,TargetScene,Text,Doc.Revision);
                PlacedNodeId=Id;
                SceneRevision=SavedDoc.Revision;
            }
        }

        var PlaceNote=PlacedNodeId!=null?$" · シーン配置済 ({TargetScene} / ID {PlacedNodeId})":"";
        var Summary=$"3D モデル生成完了: {Saved.RelativePath}（{NormalizedShape}, {Optimized.MeshWithAutoUv.Positions.Length} 頂点 / {Optimized.MeshWithAutoUv.TriangleCount} 三角形 / クラスタ {Optimized.VirtualGeometry.Clusters.Count} / 固定コライダー {Optimized.Colliders.Count}）{PlaceNote}";
        return new DccAiGeometryResult(
            Saved.RelativePath,
            SafeName,
            NormalizedShape,
            Optimized.MeshWithAutoUv.Positions.Length,
            Optimized.MeshWithAutoUv.TriangleCount,
            Optimized.VirtualGeometry.Clusters.Count,
            Optimized.Colliders.Count,
            TargetScene,
            PlacedNodeId,
            SceneRevision,
            Summary);
    }

    public static DccAiMaterialResult GenerateMaterial(
        GameWorkspace Workspace,
        string GameName,
        string AssetName,
        float Red=0.45f,
        float Green=0.40f,
        float Blue=0.68f,
        float Roughness=0.55f,
        float Metallic=0.10f,
        string PhysicsTag="Stone",
        string AudioTag="Stone",
        int ToonSteps=0,
        bool AddWeatheringLayer=true){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);

        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_material");
        var BaseColor=new Vector3(Math.Clamp(Red,0f,1f),Math.Clamp(Green,0f,1f),Math.Clamp(Blue,0f,1f));
        var Layers=new List<DccMaterialLayer>{
            new("Base",BaseColor,Math.Clamp(Roughness,0f,1f),Math.Clamp(Metallic,0f,1f),Vector3.Zero,DccMaskSource.Uniform,1.0f)
        };
        if(AddWeatheringLayer){
            var TopTint=Vector3.Lerp(BaseColor,new Vector3(0.22f,0.42f,0.20f),0.55f);
            Layers.Add(new("TopWear",TopTint,0.82f,0.0f,Vector3.Zero,DccMaskSource.UpNormal,0.45f));
        }
        var Recipe=new DccMaterialRecipe{
            Name=SafeName,
            PhysicsMaterialTag=string.IsNullOrWhiteSpace(PhysicsTag)?"Default":PhysicsTag.Trim(),
            AudioMaterialTag=string.IsNullOrWhiteSpace(AudioTag)?"Default":AudioTag.Trim(),
            ToonSteps=Math.Clamp(ToonSteps,0,8),
            Layers=Layers
        };
        var Compiled=DccMaterialCompiler.Compile(Recipe);
        var Saved=DccAssetBridge.SaveMaterialRecipe(GameDir,Recipe);
        var Summary=$"材質生成完了: {Saved.RelativePath}（WGSL/HLSL/GLSL 出力済 · 物理 {Recipe.PhysicsMaterialTag} / 音 {Recipe.AudioMaterialTag} / Hash {Compiled.StructureHash[..12]}）";
        return new DccAiMaterialResult(
            Saved.RelativePath,
            Saved.SidecarRelativePaths,
            SafeName,
            Compiled.StructureHash,
            Recipe.PhysicsMaterialTag,
            Recipe.AudioMaterialTag,
            Summary);
    }

    public static DccAiSpriteResult GenerateSprite(
        GameWorkspace Workspace,
        string GameName,
        string AssetName,
        string Motif="gem",
        string ColorHex="#9A6CFF",
        int Size=16){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);

        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_sprite");
        var Dim=Math.Clamp(Size,8,64);
        var NormalizedMotif=string.IsNullOrWhiteSpace(Motif)?"gem":Motif.Trim().ToLowerInvariant();
        var (R,G,B)=ParseHexColor(ColorHex);
        var Highlight=new DccRgba8((byte)Math.Min(255,R+55),(byte)Math.Min(255,G+55),(byte)Math.Min(255,B+55),255);
        var Shadow=new DccRgba8((byte)Math.Max(0,R-55),(byte)Math.Max(0,G-55),(byte)Math.Max(0,B-55),255);
        var Outline=new DccRgba8(24,20,34,255);

        var Layer=new DccPixelLayer{
            Name="Base",
            Width=Dim,
            Height=Dim,
            Indices=new byte[Dim*Dim]
        };
        PaintMotif(Layer,NormalizedMotif);
        var Canvas=new DccPixelCanvas{
            Width=Dim,
            Height=Dim,
            Palette=new DccPixelPalette{
                Colors=[
                    new DccRgba8(0,0,0,0),
                    Outline,
                    new DccRgba8(R,G,B,255),
                    Highlight,
                    Shadow
                ]
            },
            Layers=[Layer]
        };
        var Saved=DccAssetBridge.SaveSpriteAsPng(GameDir,SafeName,Canvas);
        var Summary=$"ドット絵生成完了: {Saved.RelativePath}（{NormalizedMotif}, {Dim}x{Dim}, 色 {ColorHex}）";
        return new DccAiSpriteResult(Saved.RelativePath,SafeName,NormalizedMotif,Dim,Dim,Summary);
    }

    public static DccAiMusicResult GenerateMusic(
        GameWorkspace Workspace,
        string GameName,
        string Title,
        int Bpm=120,
        string Mood="bright",
        float Seconds=2.0f){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);

        var GameDir=Workspace.GameDirectory(GameName);
        var SafeTitle=DccAssetBridge.SanitizeFileStem(Title,"dcc_music");
        var SafeBpm=Math.Clamp(Bpm,50,220);
        var NormalizedMood=string.IsNullOrWhiteSpace(Mood)?"bright":Mood.Trim().ToLowerInvariant();
        var Duration=Math.Clamp(Seconds,0.5f,12.0f);

        (int[] Scale,DccWaveKind Wave,float BaseFreq,float Cutoff)=NormalizedMood switch{
            "calm"=>(new[]{60,62,64,67,69,72},DccWaveKind.Sine,261.63f,2400f),
            "tense"=>(new[]{57,60,62,63,64,69},DccWaveKind.Saw,220.00f,1800f),
            "battle"=>(new[]{55,58,62,65,67,70},DccWaveKind.Square,196.00f,3600f),
            _=>(new[]{60,64,67,71,72,76},DccWaveKind.Triangle,261.63f,4200f),
        };
        var Notes=new List<DccMusicNote>();
        for(var Step=0;Step<16;Step+=2){
            var Midi=Scale[(Step/2)%Scale.Length];
            Notes.Add(new DccMusicNote(Midi,Step,2,0.75f+(Step%4==0?0.15f:0f)));
        }
        var Map=new DccMusicMap{
            Title=SafeTitle,
            Bpm=SafeBpm,
            BeatsPerBar=4,
            Sections=[new DccMusicSection(NormalizedMood,0,4,["Lead","Pad"])],
            Notes=Notes
        };
        var Patch=new DccAudioPatch(Wave,BaseFreq,0.01f,0.08f,0.55f,0.12f,Cutoff,Loop:true,Seed:(uint)Math.Abs(SafeTitle.GetHashCode(StringComparison.Ordinal)));
        var Pcm=DccAudioSynthEngine.Render(Patch,Duration,DccAudioSynthEngine.DefaultSampleRate);
        var Report=DccAiEarInspector.Inspect(Pcm,DccAudioSynthEngine.DefaultSampleRate,ExpectLoop:true);
        var Saved=DccAssetBridge.SaveMusicAsset(GameDir,Map,Pcm,DccAudioSynthEngine.DefaultSampleRate);
        var WavRel=Saved.SidecarRelativePaths.FirstOrDefault()??$"Assets/Audio/{SafeTitle}.wav";
        var Summary=$"音楽生成完了: {Saved.RelativePath} + {WavRel}（{NormalizedMood}, {SafeBpm} BPM, {Notes.Count} ノート, AI耳:{(Report.Passed?"合格":"要調整")}, {Report.EstimatedLoudnessLufs:0.0} LUFS）";
        return new DccAiMusicResult(Saved.RelativePath,WavRel,SafeTitle,SafeBpm,Notes.Count,Report.Passed,Report.EstimatedLoudnessLufs,Summary);
    }

    public static DccAiTimelineExportResult ExportTimelineSequence(
        GameWorkspace Workspace,
        string GameName,
        string SequenceId="ai_cutscene",
        int LengthTicks=90,
        int Fps=15,
        string RenderMode="PathTracingHighQuality"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);

        var GameDir=Workspace.GameDirectory(GameName);
        var SafeId=DccAssetBridge.SanitizeFileStem(SequenceId,"ai_cutscene");
        var Ticks=Math.Clamp(LengthTicks,15,360);
        var SafeFps=Math.Clamp(Fps,5,60);
        var Mode=string.Equals(RenderMode,"RealtimeGame",StringComparison.OrdinalIgnoreCase)
            ?DccVideoRenderMode.RealtimeGame
            :DccVideoRenderMode.PathTracingHighQuality;

        var Sequence=new DccSequenceAsset{
            SequenceId=SafeId,
            LengthTicks=Ticks,
            ScalarTracks=[
                new DccScalarTrack{
                    TargetPath="Camera.Fov",
                    Keys=[new(0,55.0),new(Ticks/2,40.0),new(Ticks,52.0)]
                },
                new DccScalarTrack{
                    TargetPath="Sun.Intensity",
                    Keys=[new(0,1.0),new(Ticks,1.35)]
                }
            ],
            Notifies=[
                new(0,"CutsceneStart",""),
                new(Ticks/2,"PeakBeat","")
            ]
        };
        var Cuts=new List<DccCameraCut>{
            new(0,Math.Max(1,Ticks/2),"WideCam",55f),
            new(Math.Max(1,Ticks/2),Ticks,"HeroCloseCam",40f)
        };
        var SavedSeq=DccAssetBridge.SaveSequenceAsset(GameDir,Sequence,Cuts);

        var TotalSeconds=Math.Max(0.5,Ticks/60.0);
        const int Rate=DccAudioSynthEngine.DefaultSampleRate;
        var Bgm=DccAudioSynthEngine.Render(new DccAudioPatch(DccWaveKind.Sine,220f,0.01f,0.05f,0.6f,0.05f,4000f,Loop:true,Seed:1u),(float)TotalSeconds,Rate);
        var Sfx=DccAudioSynthEngine.RenderImpact("Metal",7.0f,Seed:5u,SampleRate:Rate);
        var Voice=DccAudioSynthEngine.Render(new DccAudioPatch(DccWaveKind.Triangle,330f,0.005f,0.04f,0.75f,0.05f,3200f,Loop:false,Seed:9u),0.3f,Rate);
        var Project=new DccLiveVideoProject{
            ProjectId=GameName,
            Sequence=Sequence,
            CameraCuts=Cuts,
            AudioTracks=[
                new("BGM",DccAudioTrackKind.Bgm,0,Bgm,Rate,Gain:0.75f,Pan:0f),
                new("SFX_Peak",DccAudioTrackKind.Sfx,Ticks/2,Sfx,Rate,Gain:0.65f,Pan:-0.25f),
                new("Voice_Cue",DccAudioTrackKind.Voice,Math.Max(0,Ticks/6),Voice,Rate,Gain:0.85f,Pan:0.1f)
            ]
        };

        var Rendered=DccVideoExporter.ExportWithRenderer(Project,SafeFps,Width:64,Height:36,Language:"ja",Mode:Mode);
        var OutDir=Path.Combine(GameDir,"Exports",SafeId);
        var Written=DccVideoFileWriter.WriteRenderedPackageToDirectory(Rendered,OutDir,TryMuxMp4:true);
        var Summary=$"タイムライン書き出し完了: {SavedSeq.RelativePath} → {OutDir}（{Rendered.RendererName} / {Mode}, {Written.FramePngPaths.Count} PNG, ステレオ {Rendered.AudioTrackCount} トラック, ダッキング:{(Rendered.DuckingApplied?"ON":"OFF")}, AI耳:{(Rendered.AiEarReport.Passed?"合格":"注意")}）";
        return new DccAiTimelineExportResult(
            SavedSeq.RelativePath,
            OutDir,
            Written.ManifestPath,
            Written.AudioWavPath,
            Written.FramePngPaths.Count,
            Rendered.AudioTrackCount,
            Rendered.DuckingApplied,
            Rendered.AiEarReport.Passed,
            Rendered.RendererName,
            Mode.ToString(),
            Written.Mp4Path,
            Written.DeterministicHash,
            Summary);
    }

    public static DccAiStyleAuditResult AuditStyle(
        string AssetId="scene_asset",
        string GuideName="ToonFantasy",
        double Saturation=0.58,
        double Luminance=0.52,
        double OutlineWidthMm=2.4,
        double LoudnessLufs=-16.0){
        var Guide=new DccStyleGuide(
            GuideName,
            MinSaturation:0.15,MaxSaturation:0.78,
            MinLuminance:0.15,MaxLuminance:0.85,
            MinOutlineWidthMm:1.0,MaxOutlineWidthMm:4.0,
            MaxDetailDensityPerMeter:250.0,
            MinLoudnessLufs:-24.0,MaxLoudnessLufs:-12.0,
            MinReverbWet:0.0,MaxReverbWet:0.45);
        var Metrics=new DccAssetStyleMetrics(
            string.IsNullOrWhiteSpace(AssetId)?"scene_asset":AssetId.Trim(),
            DccDomain.Geometry3D,
            Saturation:Saturation,
            Luminance:Luminance,
            OutlineWidthMm:OutlineWidthMm,
            LoudnessLufs:LoudnessLufs);
        var Report=DccStyleDirector.Audit(Guide,Metrics);
        var Harmonized=DccStyleDirector.Harmonize(Guide,Metrics);
        var Messages=Report.Violations.Select(static V=>V.Message).ToArray();
        var Summary=Report.Passed
            ?$"世界観チェック合格 ({GuideName}): {Metrics.AssetId} はすべての許容範囲内です。"
            :$"世界観チェックで {Report.Violations.Count} 件の逸脱を検出 ({GuideName}): 補正候補 彩度={Harmonized.Saturation:0.##}, 輝度={Harmonized.Luminance:0.##}, 輪郭={Harmonized.OutlineWidthMm:0.##}mm, 音量={Harmonized.LoudnessLufs:0.#}LUFS";
        return new DccAiStyleAuditResult(Metrics.AssetId,GuideName,Report.Passed,Messages,Harmonized,Summary);
    }

    public static DccAiOptimizeResult OptimizeGeometryReport(string ShapeKind="smooth_union",float Scale=1.0f){
        var Normalized=NormalizeShapeKind(ShapeKind);
        var Half=Math.Clamp(Scale,0.25f,4.0f)*1.3f;
        var Min=new Vector3(-Half,-Half,-Half);
        var Max=new Vector3(Half,Half,Half);
        var Output=DccAutoOptimizePipeline.Run(BuildSdf(Normalized,Scale,0.22f),Min,Max,MeshResolution:14,FieldResolution:10);
        var Summary=$"自動最適化レポート ({Normalized}): {Output.MeshWithAutoUv.Positions.Length} 頂点 / {Output.MeshWithAutoUv.TriangleCount} 三角形 / VirtualGeo {Output.VirtualGeometry.Clusters.Count} クラスタ / 固定コライダー {Output.Colliders.Count} 個 / SDF 解像度 {Output.DistanceField.Resolution}";
        return new DccAiOptimizeResult(
            Normalized,
            Output.MeshWithAutoUv.Positions.Length,
            Output.MeshWithAutoUv.TriangleCount,
            Output.VirtualGeometry.Clusters.Count,
            Output.Colliders.Count,
            Output.DistanceField.Resolution,
            Summary);
    }

    public static DccAiVfxResult GenerateVfx(
        GameWorkspace Workspace,
        string GameName,
        string AssetName,
        string Preset="fire",
        string? ColorHex=null,
        float Intensity=2.0f){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);

        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_vfx");
        var ParsedPreset=ResolveVfxPreset(Preset);
        var Recipe=DccVfxRecipe.CreatePreset(ParsedPreset,SafeName);
        Recipe.EmissiveIntensity=Math.Clamp(Intensity,0.2f,8.0f);
        if(!string.IsNullOrWhiteSpace(ColorHex)){
            var (R,G,B)=ParseHexColor(ColorHex);
            var Scale=Math.Max(0.4f,Recipe.EmissiveIntensity*0.85f);
            Recipe.LinearColorR=R/255f*Scale;
            Recipe.LinearColorG=G/255f*Scale;
            Recipe.LinearColorB=B/255f*Scale;
        }

        var Audio=DccVfxSimulation.SynthesizeImpactAudio(Recipe);
        var Saved=DccAssetBridge.SaveVfxAsset(GameDir,Recipe,Audio.MonoPcm,Audio.SampleRate);
        var WavRel=Saved.SidecarRelativePaths.FirstOrDefault(static P=>P.EndsWith(".wav",StringComparison.OrdinalIgnoreCase))??$"Assets/Effects/{SafeName}.wav";
        var CsRel=Saved.SidecarRelativePaths.FirstOrDefault(static P=>P.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))??$"Source/Effects/{SafeName}Effect.cs";
        var Summary=$"VFX・物理・音生成完了: {Saved.RelativePath} + {WavRel} + {CsRel}（{Recipe.Kind}/{Recipe.Preset}, 音:{Recipe.AudioMaterialTag}, AI耳:{(Audio.AiEarReport.Passed?"合格":"注意")}, {Audio.AiEarReport.EstimatedLoudnessLufs:0.0} LUFS）";
        return new DccAiVfxResult(
            Saved.RelativePath,
            WavRel,
            CsRel,
            SafeName,
            Recipe.Kind.ToString(),
            Recipe.Preset.ToString(),
            Recipe.AudioMaterialTag,
            Audio.AiEarReport.Passed,
            Audio.AiEarReport.EstimatedLoudnessLufs,
            Summary);
    }

    private static DccVfxPreset ResolveVfxPreset(string? Raw)=>Raw?.Trim().ToLowerInvariant() switch{
        "blue_magic" or "magic" or "blue_flame" or "blue"=>DccVfxPreset.BlueMagicFlame,
        "slash" or "sword_slash" or "sword"=>DccVfxPreset.SwordSlash,
        "stone_shatter" or "shatter" or "destruction" or "stone"=>DccVfxPreset.StoneShatter,
        "metal_crash" or "metal" or "crash"=>DccVfxPreset.MetalCrash,
        "water_splash" or "water" or "fluid" or "splash"=>DccVfxPreset.WaterSplash,
        _=>DccVfxPreset.FireExplosion
    };

    public static DccAiWorldResult GenerateWorldTerrain(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="EmeraldValley",
        int GridSize=20,
        bool PlaceInScene=true,
        string? ScenePath=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_world");
        var Recipe=DccWorldSculptRecipe.CreateDefault(SafeName,GridSize);
        var Scatter=DccWorldSculptEngine.EvaluateAndScatter(Recipe);
        var Mesh=DccWorldSculptEngine.BuildTerrainMesh(Recipe);
        var Saved=DccAssetBridge.SaveWorldTerrainAsset(GameDir,Recipe,Mesh);
        var GlbRel=Saved.SidecarRelativePaths.FirstOrDefault()??$"Assets/Models/{SafeName}_terrain.glb";
        if(PlaceInScene){
            var Files=Workspace.Inspect(GameName).Files;
            var TargetScene=!string.IsNullOrWhiteSpace(ScenePath)&&Files.Contains(ScenePath)
                ?ScenePath
                :Files.FirstOrDefault(static F=>F.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&F.EndsWith(".json",StringComparison.OrdinalIgnoreCase));
            if(TargetScene!=null){
                var Doc=Workspace.Read(GameName,TargetScene);
                var (NextText,_)=SceneEditing.AddImportedMesh(Doc,SafeName,GlbRel,HasSkin:false,0,0,0);
                Workspace.Save(GameName,TargetScene,NextText,Doc.Revision);
            }
        }
        var Summary=$"ワールド・スカルプト生成完了: {Saved.RelativePath} + {GlbRel}（道 {Scatter.RoadCellCount} / 川 {Scatter.RiverCellCount} セル / 散布 {Scatter.Instances.Count} 個 / 世界観:{(Scatter.StyleAudit.Passed?"合格":"注意")}）";
        return new DccAiWorldResult(Saved.RelativePath,GlbRel,SafeName,Scatter.Instances.Count,Scatter.RiverCellCount,Scatter.RoadCellCount,Scatter.StyleAudit.Passed,Summary);
    }

    public static DccAiDialogueResult GenerateDialogueCutscene(
        GameWorkspace Workspace,
        string GameName,
        string Title="HeroAndSage",
        string Preset="hero_sage",
        string? RawLines=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Script=string.IsNullOrWhiteSpace(RawLines)
            ?DccDialogueScript.CreateSample(Preset)
            :DccDialogueCutsceneBuilder.ParseSimpleScript(Title,RawLines);
        if(!string.IsNullOrWhiteSpace(Title)){Script.Title=DccAssetBridge.SanitizeFileStem(Title,Script.Title);}
        var Cutscene=DccDialogueCutsceneBuilder.Build(Script);
        var Saved=DccAssetBridge.SaveDialogueCutsceneAsset(GameDir,Script,Cutscene);
        var SeqRel=Saved.SidecarRelativePaths.FirstOrDefault()??$"Assets/Sequences/{Script.Title}.sequence.json";
        return new DccAiDialogueResult(Saved.RelativePath,SeqRel,Script.Title,Script.Lines.Count,Cutscene.CameraCuts.Count,Cutscene.AudioTracks.Count,Cutscene.Summary);
    }

    public static DccAiLocomotionResult GenerateLocomotionGraph(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="HeroLocomotion",
        string GroundMaterialTag="Stone"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_locomotion");
        var Graph=DccLocomotionGraph.CreateDefault(SafeName);
        Graph.GroundMaterialTag=string.IsNullOrWhiteSpace(GroundMaterialTag)?"Stone":GroundMaterialTag.Trim();
        var Footstep=DccLocomotionPreviewSession.SynthesizeFootstep(Graph.GroundMaterialTag,6.5f);
        var Ear=DccAiEarInspector.Inspect(Footstep,DccAudioSynthEngine.DefaultSampleRate,ExpectLoop:false);
        var Saved=DccAssetBridge.SaveLocomotionAsset(GameDir,Graph);
        var Summary=$"モーション遷移グラフ生成完了: {Saved.RelativePath}（{Graph.Transitions.Count} 遷移 / 地面材質 {Graph.GroundMaterialTag} / 足音AI耳:{(Ear.Passed?"合格":"注意")}）";
        return new DccAiLocomotionResult(Saved.RelativePath,SafeName,Graph.GroundMaterialTag,Graph.Transitions.Count,Ear.Passed,Summary);
    }

    public static DccAiLookdevResult GenerateLookdevPreset(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="GoldenSunset",
        string Preset="sunset"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_lookdev");
        var ParsedPreset=Preset.Trim().ToLowerInvariant() switch{
            "morning" or "朝"=>DccTimeOfDayPreset.Morning,
            "noon" or "day" or "昼"=>DccTimeOfDayPreset.Noon,
            "rainy" or "night" or "rainynight" or "雨夜" or "夜"=>DccTimeOfDayPreset.RainyNight,
            _=>DccTimeOfDayPreset.Sunset
        };
        var Settings=DccLookdevSettings.CreatePreset(ParsedPreset,SafeName);
        var Eval=DccLookdevDirector.EvaluateAtmosphere(Settings);
        var Saved=DccAssetBridge.SaveLookdevAsset(GameDir,Settings);
        var Summary=$"ルックデブ設定生成完了: {Saved.RelativePath}（{Settings.Preset} / {Settings.HourOfDay:0.0}h / 線形太陽強度 {Eval.SunIntensity:0.00} / 霧 {Settings.FogDensity:0.00}）";
        return new DccAiLookdevResult(Saved.RelativePath,SafeName,Settings.Preset.ToString(),Settings.HourOfDay,Eval.SunIntensity,Summary);
    }

    public static DccAiInspirationResult ExtractInspirationStyle(
        GameWorkspace Workspace,
        string GameName,
        string Theme="FantasyForest"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeTheme=string.IsNullOrWhiteSpace(Theme)?"FantasyForest":Theme.Trim();
        var (Rgba,W,H)=DccInspirationExtractor.CreateSampleArtworkRgba8(SafeTheme);
        var Extracted=DccInspirationExtractor.ExtractFromRgba8(SafeTheme,Rgba,W,H);
        var Saved=DccAssetBridge.SaveInspirationSet(GameDir,Extracted);
        var MatRel=Saved.SidecarRelativePaths.FirstOrDefault()??$"Assets/Materials/{Extracted.SuggestedMaterial.Name}.material.json";
        return new DccAiInspirationResult(
            Saved.RelativePath,
            MatRel,
            Extracted.SourceName,
            Extracted.Palette.Select(static P=>P.Hex).ToArray(),
            Extracted.SuggestedBgmMood,
            Extracted.SuggestedBgmBpm,
            Extracted.Summary);
    }

    public static DccAiUiHudResult GenerateUiHud(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="ActionHud",
        string Preset="action_hud"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_ui");
        var Parsed=Preset.Trim().ToLowerInvariant() switch{
            "title" or "titlescreen" or "タイトル"=>DccUiPreset.TitleScreen,
            "dialogue" or "dialoguewindow" or "会話"=>DccUiPreset.DialogueWindow,
            "inventory" or "inventorymenu" or "インベントリ"=>DccUiPreset.InventoryMenu,
            _=>DccUiPreset.ActionHud
        };
        var Recipe=DccUiHudRecipe.CreatePreset(Parsed,SafeName);
        var Safe=DccUiHudEngine.AuditSafeArea(Recipe,IsPortrait:false);
        var Sounds=DccUiHudEngine.SynthesizeUiSounds(Recipe);
        var Saved=DccAssetBridge.SaveUiHudAsset(GameDir,Recipe,Sounds);
        var ThemeRel=Saved.SidecarRelativePaths.FirstOrDefault()??$"Assets/Ui/{SafeName}.cgeuitheme";
        var AudioOk=Sounds.ConfirmEar.Passed&&Sounds.CancelEar.Passed;
        var Summary=$"UI/HUD 生成完了: {Saved.RelativePath} + {ThemeRel}（セーフエリア:{(Safe.Passed?"合格":"注意")} / 操作音AI耳:{(AudioOk?"合格":"注意")}）";
        return new DccAiUiHudResult(Saved.RelativePath,ThemeRel,SafeName,Parsed.ToString(),Safe.Passed,AudioOk,Summary);
    }

    public static DccAiCharacterLookResult GenerateCharacterLook(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="HeroLook",
        string Outfit="Knight"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_look");
        var Recipe=DccCharacterLookRecipe.CreateDefault(SafeName);
        if(!string.IsNullOrWhiteSpace(Outfit)){Recipe.ActiveOutfit=Outfit.Trim();}
        var Saved=DccAssetBridge.SaveCharacterLookAsset(GameDir,Recipe);
        var Summary=$"キャラ見た目・揺れ物生成完了: {Saved.RelativePath}（衣装 {Recipe.ActiveOutfit} / 揺れ物チェーン {Recipe.SpringChains.Count} 本）";
        return new DccAiCharacterLookResult(Saved.RelativePath,SafeName,Recipe.ActiveOutfit,Recipe.SpringChains.Count,Summary);
    }

    public static DccAiGameFeelResult GenerateGameFeel(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="HeavySlash",
        string Preset="heavy_slash"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_feel");
        var Parsed=Preset.Trim().ToLowerInvariant() switch{
            "light" or "light_combo" or "連撃"=>DccGameFeelPreset.LightCombo,
            "boss" or "boss_impact" or "ボス"=>DccGameFeelPreset.BossImpact,
            "explosion" or "explosion_shock" or "爆発"=>DccGameFeelPreset.ExplosionShock,
            _=>DccGameFeelPreset.HeavySlash
        };
        var Recipe=DccGameFeelRecipe.CreatePreset(Parsed,SafeName);
        var Audio=DccGameFeelSimulator.SynthesizeHitAudio(Recipe);
        var Saved=DccAssetBridge.SaveGameFeelAsset(GameDir,Recipe,Audio.MonoPcm,Audio.SampleRate);
        var WavRel=Saved.SidecarRelativePaths.FirstOrDefault()??$"Assets/Feel/{SafeName}.wav";
        var Summary=$"ゲームフィール生成完了: {Saved.RelativePath} + {WavRel}（ヒットストップ {Recipe.HitstopFrames}f / シェイク {Recipe.ShakeAmplitudeMeters:0.00}m / AI耳:{(Audio.AiEarReport.Passed?"合格":"注意")}）";
        return new DccAiGameFeelResult(Saved.RelativePath,WavRel,SafeName,Recipe.HitstopFrames,Audio.AiEarReport.Passed,Summary);
    }

    public static DccAiDungeonResult GenerateDungeonLayout(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="StoneDungeon",
        string Theme="stone_dungeon",
        int RoomCount=4,
        bool PlaceInScene=true,
        string? ScenePath=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_dungeon");
        var ParsedTheme=Theme.Trim().ToLowerInvariant() switch{
            "castle" or "castle_hall" or "城"=>DccArchitectureTheme.CastleHall,
            "village" or "village_house" or "民家" or "村"=>DccArchitectureTheme.VillageHouse,
            "temple" or "ruined_temple" or "神殿"=>DccArchitectureTheme.RuinedTemple,
            _=>DccArchitectureTheme.StoneDungeon
        };
        var Recipe=DccDungeonRecipe.CreatePreset(ParsedTheme,SafeName);
        Recipe.RoomCount=Math.Clamp(RoomCount,2,8);
        var Built=DccDungeonGenerator.Build(Recipe);
        var Saved=DccAssetBridge.SaveDungeonAsset(GameDir,Recipe,Built);
        var GlbRel=Saved.SidecarRelativePaths.FirstOrDefault()??$"Assets/Models/{SafeName}_dungeon.glb";
        if(PlaceInScene){
            var Files=Workspace.Inspect(GameName).Files;
            var TargetScene=!string.IsNullOrWhiteSpace(ScenePath)&&Files.Contains(ScenePath)
                ?ScenePath
                :Files.FirstOrDefault(static F=>F.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&F.EndsWith(".json",StringComparison.OrdinalIgnoreCase));
            if(TargetScene!=null){
                var Doc=Workspace.Read(GameName,TargetScene);
                var (NextText,_)=SceneEditing.AddImportedMesh(Doc,SafeName,GlbRel,HasSkin:false,0,0,0);
                Workspace.Save(GameName,TargetScene,NextText,Doc.Revision);
            }
        }
        var Summary=$"建築・ダンジョン生成完了: {Saved.RelativePath} + {GlbRel}（{Built.RoomCount} 部屋 / 扉ヒンジ {Built.DoorCount} / コライダー {Built.Colliders.Count} / BFS到達:{(Built.IsPathReachable?"OK":"NG")}）";
        return new DccAiDungeonResult(Saved.RelativePath,GlbRel,SafeName,Built.RoomCount,Built.DoorCount,Built.IsPathReachable,Built.Colliders.Count,Summary);
    }

    public static DccAiAdaptiveAudioResult GenerateAdaptiveAudio(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="DynamicTheme",
        string State="combat",
        string ReverbSpace="cave"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_adaptive");
        var Recipe=DccAdaptiveAudioRecipe.CreateDefault(SafeName);
        Recipe.State=State.Trim().ToLowerInvariant() switch{
            "explore" or "探索"=>DccMusicCombatState.Explore,
            "pinch" or "bosspinch" or "ピンチ"=>DccMusicCombatState.BossPinch,
            _=>DccMusicCombatState.Combat
        };
        Recipe.ReverbSpace=ReverbSpace.Trim().ToLowerInvariant() switch{
            "field" or "open" or "屋外"=>DccReverbSpaceKind.OpenField,
            "forest" or "森"=>DccReverbSpaceKind.Forest,
            "cathedral" or "大聖堂"=>DccReverbSpaceKind.Cathedral,
            _=>DccReverbSpaceKind.Cave
        };
        var Rendered=DccAdaptiveAudioEngine.RenderAdaptiveMix(Recipe,Seconds:1.8f);
        var Saved=DccAssetBridge.SaveAdaptiveAudioAsset(GameDir,Recipe,Rendered.MonoPcm,Rendered.SampleRate);
        var WavRel=Saved.SidecarRelativePaths.FirstOrDefault()??$"Assets/Audio/{SafeName}.wav";
        return new DccAiAdaptiveAudioResult(Saved.RelativePath,WavRel,SafeName,Rendered.ActiveLayerCount,Rendered.AiEarReport.Passed,Rendered.Summary);
    }

    public static DccAiReleaseResult GenerateReleasePackage(
        GameWorkspace Workspace,
        string GameName,
        string GameTitle="AIGameEngineTitle",
        string StyleTheme="FantasyForest"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Recipe=DccReleasePackageRecipe.CreateDefault(string.IsNullOrWhiteSpace(GameTitle)?GameName:GameTitle.Trim());
        Recipe.StyleTheme=string.IsNullOrWhiteSpace(StyleTheme)?"FantasyForest":StyleTheme.Trim();
        var Result=DccReleasePackager.GeneratePackage(GameDir,Recipe);
        return new DccAiReleaseResult(Result.OutputDirectory,Result.TrailerManifestPath,Result.KeyVisualPngPath,Result.AuditReportJsonPath,Result.OverallReady,Result.Summary);
    }

    public static DccAiShaderGraphResult GenerateShaderGraph(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="HologramEnergy",
        string Preset="hologram"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_shader");
        var Recipe=DccShaderGraphRecipe.CreatePreset(Preset,SafeName);
        var Compiled=DccShaderGraphCompiler.Compile(Recipe);
        var Saved=DccAssetBridge.SaveShaderGraphAsset(GameDir,Recipe);
        var Summary=$"シェーダーノードグラフ「{Recipe.Name}」({Recipe.Preset} / {Recipe.Nodes.Count}ノード / WGSL·HLSL·GLSL) を生成しました";
        return new DccAiShaderGraphResult(Saved.RelativePath,Saved.SidecarRelativePaths,SafeName,Recipe.Preset,Recipe.Nodes.Count,Compiled.StructureHash,Summary);
    }

    public static DccAiPostProcessResult GeneratePostProcess(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="CinematicHdrPost",
        string Preset="cinematic"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_post");
        var Recipe=DccPostProcessRecipe.CreatePreset(Preset,SafeName);
        var Compiled=DccPostProcessCompiler.Compile(Recipe);
        var Saved=DccAssetBridge.SavePostProcessAsset(GameDir,Recipe);
        var Summary=$"ポストプロセス「{Recipe.Name}」({Recipe.Preset} / {Recipe.TonemapMode} / WGSL·HLSL·GLSL) を生成しました";
        return new DccAiPostProcessResult(Saved.RelativePath,Saved.SidecarRelativePaths,SafeName,Recipe.Preset,Recipe.TonemapMode.ToString(),Compiled.StructureHash,Summary);
    }

    public static DccAiLocalizationResult GenerateLocalization(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="GameStrings",
        bool AutoFixOverflow=true){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"game_strings");
        var Recipe=DccLocalizationRecipe.CreateDefault(SafeName);
        if(AutoFixOverflow){DccLocalizationEngine.AutoFixOverflows(Recipe);}
        var Audit=DccLocalizationEngine.Audit(Recipe);
        var Saved=DccAssetBridge.SaveLocalizationAsset(GameDir,Recipe);
        var CsvRel=Saved.SidecarRelativePaths.FirstOrDefault()??$"Assets/Localization/{SafeName}.csv";
        return new DccAiLocalizationResult(Saved.RelativePath,CsvRel,Audit.TotalEntries,Audit.OverflowIssues.Count,Audit.Passed,Audit.Summary);
    }

    public static DccAiTextureStudioResult GenerateSeamlessTexture(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="StoneBrickTile",
        string Preset="stone",
        int Resolution=64){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_texture");
        var Recipe=DccTextureStudioRecipe.CreatePreset(Preset,SafeName);
        Recipe.Resolution=Math.Clamp(Resolution,32,256);
        var Set=DccTextureStudioEngine.Generate(Recipe);
        var Saved=DccAssetBridge.SaveTextureStudioAsset(GameDir,Recipe,Set);
        return new DccAiTextureStudioResult(Saved.RelativePath,Saved.SidecarRelativePaths,SafeName,Recipe.Kind.ToString(),Set.SeamError,Set.IsSeamless,Set.Summary);
    }

    public static DccAiDependencyAuditResult AuditAssetDependencies(
        GameWorkspace Workspace,
        string GameName,
        bool RepairBroken=true){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Report=DccAssetDependencyAnalyzer.Scan(GameDir);
        var Repaired=0;
        if(RepairBroken&&Report.BrokenReferences.Any(static B=>!string.IsNullOrWhiteSpace(B.SuggestedRepairPath))){
            var Cleaned=DccAssetDependencyAnalyzer.RepairAndClean(GameDir,Report,RepairBroken:true,QuarantineUnused:false);
            Repaired=Cleaned.RepairedReferenceCount;
            Report=DccAssetDependencyAnalyzer.Scan(GameDir);
        }
        return new DccAiDependencyAuditResult(Report.TotalAssets,Report.TotalEdges,Report.BrokenReferences.Count,Report.UnusedAssets.Count,Repaired,Report.Summary);
    }

    public static DccAiBalanceResult SimulateGameBalance(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="StandardBalance",
        string Difficulty="standard",
        int TestLevel=5,
        bool AutoTune=true){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"game_balance");
        var Recipe=DccBalanceRecipe.CreatePreset(Difficulty,SafeName);
        var Report=AutoTune
            ?DccBalanceSimulator.AutoTune(Recipe,TestLevel)
            :DccBalanceSimulator.SimulateBattles(Recipe,TestLevel,100,42);
        var Saved=DccAssetBridge.SaveBalanceAsset(GameDir,Recipe,Report);
        return new DccAiBalanceResult(Saved.RelativePath,SafeName,Recipe.Difficulty.ToString(),Report.TestLevel,Report.WinRate,Report.AverageKillSeconds,Report.IsBalanced,Report.Summary);
    }

    public static DccAiQuestGraphResult GenerateQuestGraph(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="AncientTempleQuest",
        string Preset="main_quest"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"main_quest");
        var Recipe=DccQuestGraphRecipe.CreatePreset(Preset,SafeName);
        var Audit=DccQuestGraphAnalyzer.Audit(Recipe);
        var Saved=DccAssetBridge.SaveQuestGraphAsset(GameDir,Recipe);
        return new DccAiQuestGraphResult(Saved.RelativePath,SafeName,Audit.NodeCount,Audit.ReachableEndingCount,Audit.Passed,Audit.Summary);
    }

    public static DccAiBossPatternResult GenerateBossPattern(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="DragonKnightBoss",
        string Preset="dragon_knight",
        bool AutoMakeFair=true){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"boss_ai");
        var Recipe=DccBossPatternRecipe.CreatePreset(Preset,SafeName);
        if(AutoMakeFair){DccBossPatternEngine.AutoMakeFair(Recipe);}
        var Audit=DccBossPatternEngine.AuditFairness(Recipe);
        var Saved=DccAssetBridge.SaveBossPatternAsset(GameDir,Recipe);
        return new DccAiBossPatternResult(Saved.RelativePath,SafeName,Audit.PhaseCount,Audit.ActionCount,Audit.IsFair,Audit.Summary);
    }

    public static DccAiLevelFlowResult AnalyzeLevelFlow(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="EmeraldStageFlow",
        int GridSize=16){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"stage_flow");
        var Recipe=DccLevelFlowRecipe.CreateDefault(SafeName);
        Recipe.GridSize=Math.Clamp(GridSize,8,32);
        var Report=DccLevelFlowAnalyzer.Analyze(Recipe);
        var Saved=DccAssetBridge.SaveLevelFlowAsset(GameDir,Recipe,Report);
        return new DccAiLevelFlowResult(Saved.RelativePath,SafeName,Report.GoalReachable,Report.WaypointsMm.Count,Report.BottleneckCellCount,Report.Summary);
    }

    public static DccAiCinematicCameraResult GenerateCinematicCamera(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="HeroRevealOrbit",
        string Preset="orbit"){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"cinema_cam");
        var Recipe=DccCinematicCameraRecipe.CreatePreset(Preset,SafeName);
        var Eval=DccCinematicCameraEngine.Evaluate(Recipe);
        var Saved=DccAssetBridge.SaveCinematicCameraAsset(GameDir,Recipe);
        return new DccAiCinematicCameraResult(Saved.RelativePath,SafeName,Recipe.RailKind.ToString(),Eval.VerticalFovDegrees,Eval.RuleOfThirdsScore,Eval.FramingPassed,Eval.Summary);
    }

    public static DccAiFoliageResult GenerateFoliage(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="AncientOak",
        string Preset="oak",
        bool PlaceInScene=true,
        string? ScenePath=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"dcc_foliage");
        var Recipe=DccFoliageRecipe.CreatePreset(Preset,SafeName);
        var Built=DccFoliageGenerator.Generate(Recipe);
        var Saved=DccAssetBridge.SaveFoliageAsset(GameDir,Recipe,Built);
        var GlbRel=Saved.SidecarRelativePaths.FirstOrDefault()??$"Assets/Models/{SafeName}.glb";
        if(PlaceInScene){
            var TargetScene=ScenePath??Workspace.Inspect(GameName).Files
                .FirstOrDefault(static F=>F.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&F.EndsWith(".json",StringComparison.OrdinalIgnoreCase));
            if(TargetScene!=null){
                var Doc=Workspace.Read(GameName,TargetScene);
                var (Text,_)=SceneEditing.AddImportedMesh(Doc,SafeName,GlbRel,HasSkin:false,0,0,0);
                Workspace.Save(GameName,TargetScene,Text,Doc.Revision);
            }
        }
        return new DccAiFoliageResult(Saved.RelativePath,GlbRel,SafeName,Recipe.Kind.ToString(),Recipe.Season.ToString(),Built.Mesh.TriangleCount,Built.Summary);
    }

    public static DccAiAccessibilityResult AuditAccessibility(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="GameAccessibilityAudit",
        bool AutoRemediate=true){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccAssetBridge.SanitizeFileStem(AssetName,"accessibility_audit");
        var Recipe=DccAccessibilityRecipe.CreateDefault(SafeName);
        if(AutoRemediate){DccAccessibilityAuditor.AutoRemediate(Recipe);}
        var Report=DccAccessibilityAuditor.Audit(Recipe);
        var Saved=DccAssetBridge.SaveAccessibilityAsset(GameDir,Recipe,Report);
        return new DccAiAccessibilityResult(Saved.RelativePath,Report.TextContrastRatio,Report.PhotosensitivitySafe,Report.OverallPassed,Report.Summary);
    }

    /// <summary>
    /// 右パネル AI チャット入力から DCC ローカル実行コマンド（単発または複数アセット一括）を判定する。
    /// 通常の C# / ゲームルール依頼には誤爆せず空一覧を返す。
    /// </summary>
    public static DccAiParsedCommand? TryParseNaturalCommand(string Prompt){
        var List=TryParseNaturalCommands(Prompt);
        return List.Count>0?List[0]:null;
    }

    public static IReadOnlyList<DccAiParsedCommand> TryParseNaturalCommands(string Prompt){
        if(string.IsNullOrWhiteSpace(Prompt)){return [];}
        var Text=Prompt.Trim();

        // 明示的な /dcc サブコマンド（例: /dcc model pillar_01 pillar, /dcc vfx blue_flame blue_magic #3399FF）
        if(Text.StartsWith("/dcc ",StringComparison.OrdinalIgnoreCase)){
            var Parts=Text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            if(Parts.Length>=2){
                var Action=Parts[1].ToLowerInvariant();
                var Name=Parts.Length>=3?Parts[2]:"ai_asset";
                var Variant=Parts.Length>=4?Parts[3]:"";
                DccAiParsedCommand? Cmd=Action switch{
                    "model" or "geo" or "mesh" or "geometry"=>new(DccAiCommandKind.Geometry,Name,Variant.Length>0?Variant:"smooth_union",PlaceInScene:true),
                    "mat" or "material" or "shader"=>new(DccAiCommandKind.Material,Name,Variant.Length>0?Variant:"stone",ColorHex:ExtractHex(Text)),
                    "shadergraph" or "nodegraph" or "sgraph"=>new(DccAiCommandKind.ShaderGraph,Name,Variant.Length>0?Variant:"hologram"),
                    "post" or "postprocess" or "lut"=>new(DccAiCommandKind.PostProcess,Name,Variant.Length>0?Variant:"cinematic"),
                    "locale" or "l10n" or "i18n"=>new(DccAiCommandKind.Localization,Name,Variant.Length>0?Variant:"autofix"),
                    "texture" or "tile" or "normal" or "9slice"=>new(DccAiCommandKind.SeamlessTexture,Name,Variant.Length>0?Variant:(Action=="9slice"?"nineslice":"stone")),
                    "deps" or "dependency" or "cleanup"=>new(DccAiCommandKind.AssetDependencies,Name,"repair"),
                    "balance" or "sim" or "battle"=>new(DccAiCommandKind.GameBalance,Name,Variant.Length>0?Variant:"standard"),
                    "quest" or "narrative" or "story"=>new(DccAiCommandKind.QuestGraph,Name,Variant.Length>0?Variant:"main_quest"),
                    "boss" or "barrage" or "enemyai"=>new(DccAiCommandKind.BossPattern,Name,Variant.Length>0?Variant:"dragon_knight"),
                    "navmesh" or "flow" or "heatmap"=>new(DccAiCommandKind.LevelFlow,Name,Variant.Length>0?Variant:"16"),
                    "camera" or "camrail" or "framing"=>new(DccAiCommandKind.CinematicCamera,Name,Variant.Length>0?Variant:"orbit"),
                    "foliage" or "tree" or "plant"=>new(DccAiCommandKind.FoliageStudio,Name,Variant.Length>0?Variant:"oak",PlaceInScene:true),
                    "a11y" or "accessibility" or "colorblind"=>new(DccAiCommandKind.AccessibilityAudit,Name,"autofix"),
                    "sprite" or "pixel"=>new(DccAiCommandKind.Sprite,Name,Variant.Length>0?Variant:"gem",ColorHex:ExtractHex(Text)??"#9A6CFF"),
                    "music" or "audio" or "bgm"=>new(DccAiCommandKind.Music,Name,Variant.Length>0?Variant:"bright",NumberValue:ExtractBpm(Text,120)),
                    "vfx" or "effect" or "destruction" or "fluid"=>new(DccAiCommandKind.Vfx,Name,Variant.Length>0?Variant:(Action=="destruction"?"stone_shatter":Action=="fluid"?"water_splash":"fire"),ColorHex:ExtractHex(Text)),
                    "terrain" or "world"=>new(DccAiCommandKind.WorldTerrain,Name,Variant.Length>0?Variant:"valley",PlaceInScene:true),
                    "dialogue" or "script"=>new(DccAiCommandKind.DialogueCutscene,Name,Variant.Length>0?Variant:"hero_sage"),
                    "motion" or "locomotion"=>new(DccAiCommandKind.LocomotionGraph,Name,Variant.Length>0?Variant:"Stone"),
                    "lookdev" or "sky" or "weather"=>new(DccAiCommandKind.LookdevPreset,Name,Variant.Length>0?Variant:"sunset"),
                    "inspire" or "concept"=>new(DccAiCommandKind.InspirationStyle,Name,Variant.Length>0?Variant:"FantasyForest"),
                    "ui" or "hud"=>new(DccAiCommandKind.UiHud,Name,Variant.Length>0?Variant:"action_hud"),
                    "look" or "outfit" or "spring"=>new(DccAiCommandKind.CharacterLook,Name,Variant.Length>0?Variant:"Knight"),
                    "feel" or "hitstop" or "shake"=>new(DccAiCommandKind.GameFeel,Name,Variant.Length>0?Variant:"heavy_slash"),
                    "dungeon" or "arch" or "building"=>new(DccAiCommandKind.DungeonLayout,Name,Variant.Length>0?Variant:"stone_dungeon",PlaceInScene:true),
                    "adaptive" or "reverb"=>new(DccAiCommandKind.AdaptiveAudio,Name,Variant.Length>0?Variant:"combat"),
                    "release" or "trailer" or "promo"=>new(DccAiCommandKind.ReleasePackage,Name,Variant.Length>0?Variant:"FantasyForest"),
                    "timeline" or "export" or "video"=>new(DccAiCommandKind.TimelineExport,Name,Variant.Length>0?Variant:"PathTracingHighQuality"),
                    "style" or "audit"=>new(DccAiCommandKind.StyleAudit,Name,Variant.Length>0?Variant:"ToonFantasy"),
                    "optimize" or "opt"=>new(DccAiCommandKind.OptimizeReport,Name,Variant.Length>0?Variant:"smooth_union"),
                    "undo"=>new(DccAiCommandKind.Undo,"history","undo"),
                    "redo"=>new(DccAiCommandKind.Redo,"history","redo"),
                    "undo-ai" or "undoai"=>new(DccAiCommandKind.UndoAi,"history","undo-ai"),
                    _=>null
                };
                return Cmd!=null?[Cmd]:[];
            }
        }

        var Lower=Text.ToLowerInvariant();

        // Undo / Redo / AI 案取消の自然言語（通常コード依頼への誤爆を防ぐため明確表現のみ）
        if(ContainsAny(Text,"AI案を取り消","AI 案を取り消","AIの変更を戻","AI の変更を戻","AI案を取消","AI 案を取消")
            ||Lower is "undo ai" or "undo-ai"){
            return [new(DccAiCommandKind.UndoAi,"history","undo-ai")];
        }
        if(ContainsAny(Text,"元に戻して","ひとつ戻して","1つ戻して","アンドゥ","直前を取り消して")
            ||Lower is "undo" or "undo last"){
            return [new(DccAiCommandKind.Undo,"history","undo")];
        }
        if(ContainsAny(Text,"やり直して","リドゥ")
            ||Lower is "redo" or "redo last"){
            return [new(DccAiCommandKind.Redo,"history","redo")];
        }

        var Results=new List<DccAiParsedCommand>();
        var QuotedBase=ExtractQuotedOrNull(Text);
        var IsCreateVerb=ContainsAny(Text,"作って","作成","生成","追加して","配置して","出力して","書き出して","抽出して","検査して","調整して","シミュレート","解析して","セットで","まとめて","一括")
            ||ContainsAny(Lower,"generate","create","export","render","extract","audit","simulate","analyze");
        if(IsCreateVerb){
            if(ContainsAny(Text,"クエスト","分岐シナリオ","フラグ検査","エンディング分岐")||ContainsAny(Lower,"quest graph","narrative graph","branching story")){
                var Preset=ContainsAny(Text,"推理","謎")||Lower.Contains("mystery")?"branch_mystery":"main_quest";
                Results.Add(new(DccAiCommandKind.QuestGraph,QuotedBase??"ai_quest",Preset));
            }
            if(ContainsAny(Text,"ボス行動","ボスAI","敵AI","弾幕パターン","フェーズ遷移")||ContainsAny(Lower,"boss pattern","boss ai","barrage")){
                var Preset=ContainsAny(Text,"弾幕","魔女")||Lower.Contains("witch")?"bullet_witch":"dragon_knight";
                Results.Add(new(DccAiCommandKind.BossPattern,QuotedBase??"ai_boss_ai",Preset));
            }
            if(ContainsAny(Text,"動線解析","ナビメッシュ","ヒートマップ","ウェイポイント")||ContainsAny(Lower,"navmesh","level flow","heatmap")){
                Results.Add(new(DccAiCommandKind.LevelFlow,QuotedBase??"ai_stage_flow","16"));
            }
            if(ContainsAny(Text,"カメラワーク","カメラレール","三分割構図","被写界深度")||ContainsAny(Lower,"camera rail","cinematic camera","framing")){
                var Preset=ContainsAny(Text,"クレーン","仰角")||Lower.Contains("crane")?"crane"
                    :ContainsAny(Text,"肩越し","会話カメラ")||Lower.Contains("dialogue")?"dialogue"
                    :ContainsAny(Text,"ドリー","パノラマ")||Lower.Contains("dolly")?"dolly"
                    :"orbit";
                Results.Add(new(DccAiCommandKind.CinematicCamera,QuotedBase??$"ai_{Preset}_cam",Preset));
            }
            if(ContainsAny(Text,"植生","桜の木","松の木","樹木","風揺れ")||ContainsAny(Lower,"foliage","sakura tree","oak tree","pine tree")){
                var Preset=ContainsAny(Text,"桜")||Lower.Contains("sakura")?"sakura"
                    :ContainsAny(Text,"松","針葉")||Lower.Contains("pine")?"pine"
                    :ContainsAny(Text,"低木","茂み")||Lower.Contains("bush")?"bush"
                    :"oak";
                Results.Add(new(DccAiCommandKind.FoliageStudio,QuotedBase??$"ai_{Preset}_tree",Preset,PlaceInScene:true));
            }
            if(ContainsAny(Text,"アクセシビリティ","色覚","光過敏","WCAG","コントラスト監査")||ContainsAny(Lower,"accessibility","colorblind","wcag","photosensitivity")){
                Results.Add(new(DccAiCommandKind.AccessibilityAudit,QuotedBase??"GameAccessibilityAudit","autofix"));
            }
            if(ContainsAny(Text,"ローカライズ","多言語","翻訳辞書","文字あふれ")||ContainsAny(Lower,"localization","i18n","overflow")){
                Results.Add(new(DccAiCommandKind.Localization,QuotedBase??"GameStrings","autofix"));
            }
            if(ContainsAny(Text,"シームレス","法線マップ","9-Slice","9スライス","タイルテクスチャ","石畳テクスチャ")||ContainsAny(Lower,"seamless","normal map","9-slice","nineslice")){
                var Preset=ContainsAny(Text,"木目","木材")||Lower.Contains("wood")?"wood"
                    :ContainsAny(Text,"草原","芝")||Lower.Contains("grass")?"grass"
                    :ContainsAny(Text,"9-Slice","9スライス","UI枠")||Lower.Contains("slice")?"nineslice"
                    :"stone";
                Results.Add(new(DccAiCommandKind.SeamlessTexture,QuotedBase??$"ai_{Preset}_tile",Preset));
            }
            if(ContainsAny(Text,"依存グラフ","参照切れ","未使用素材","アセット整理")||ContainsAny(Lower,"dependency graph","broken ref","unused asset")){
                Results.Add(new(DccAiCommandKind.AssetDependencies,"project","repair"));
            }
            if(ContainsAny(Text,"ゲームバランス","難易度カーブ","模擬バトル","勝率シミュ")||ContainsAny(Lower,"game balance","battle sim","difficulty curve")){
                var Diff=ContainsAny(Text,"ハード","高難度")||Lower.Contains("hard")?"hardcore"
                    :ContainsAny(Text,"カジュアル","易し")||Lower.Contains("casual")?"casual"
                    :"standard";
                Results.Add(new(DccAiCommandKind.GameBalance,QuotedBase??$"ai_{Diff}_balance",Diff));
            }
            if(ContainsAny(Text,"シェーダーノード","ホログラム","溶岩シェーダー","水面シェーダー","フレネル")||ContainsAny(Lower,"shader graph","shader node","hologram","lava shader")){
                var Preset=ContainsAny(Text,"溶岩","マグマ")||Lower.Contains("lava")?"lava"
                    :ContainsAny(Text,"水面","波紋")||Lower.Contains("water")?"water"
                    :ContainsAny(Text,"石","トゥーン")||Lower.Contains("stone")?"toon"
                    :"hologram";
                Results.Add(new(DccAiCommandKind.ShaderGraph,QuotedBase??$"ai_{Preset}_shader",Preset));
            }
            if(ContainsAny(Text,"ポストプロセス","ポスト処理","色収差","スキャンライン","ビネット","レトロCRT")||ContainsAny(Lower,"post process","postprocess","chromatic aberration","scanline","vignette")){
                var Preset=ContainsAny(Text,"サイバー","ネオン")||Lower.Contains("cyber")?"cyber"
                    :ContainsAny(Text,"レトロ","CRT","スキャンライン")||Lower.Contains("retro")?"retro"
                    :ContainsAny(Text,"暖色","ファンタジー")||Lower.Contains("warm")?"warm"
                    :"cinematic";
                Results.Add(new(DccAiCommandKind.PostProcess,QuotedBase??$"ai_{Preset}_post",Preset));
            }
            if(ContainsAny(Text,"タイトル画面","HUD","インベントリ","会話ウィンドウ","ゲームUI")||ContainsAny(Lower,"action hud","title screen","cgeui")){
                var Preset=ContainsAny(Text,"タイトル")?"title":ContainsAny(Text,"インベントリ")?"inventory":ContainsAny(Text,"会話ウィンドウ")?"dialogue":"action_hud";
                Results.Add(new(DccAiCommandKind.UiHud,QuotedBase??$"ai_{Preset}",Preset));
            }
            if(ContainsAny(Text,"揺れ物","着せ替え","表情モーフ","マント物理")||ContainsAny(Lower,"spring bone","character look")){
                var Outfit=ContainsAny(Text,"魔法使い","メイジ")?"Mage":ContainsAny(Text,"レンジャー","弓")?"Ranger":"Knight";
                Results.Add(new(DccAiCommandKind.CharacterLook,QuotedBase??"ai_char_look",Outfit));
            }
            if(ContainsAny(Text,"ヒットストップ","画面シェイク","ゲームフィール","手触り演出")||ContainsAny(Lower,"game feel","hitstop","camera shake")){
                var Preset=ContainsAny(Text,"ボス")?"boss_impact":ContainsAny(Text,"連撃")?"light_combo":ContainsAny(Text,"爆発")?"explosion":"heavy_slash";
                Results.Add(new(DccAiCommandKind.GameFeel,QuotedBase??$"ai_{Preset}",Preset));
            }
            if(ContainsAny(Text,"ダンジョン","城の大広間","室内レイアウト","プロシージャル建築")||ContainsAny(Lower,"dungeon","castle hall")){
                var Theme=ContainsAny(Text,"城")?"castle":ContainsAny(Text,"民家","村")?"village":ContainsAny(Text,"神殿")?"temple":"stone_dungeon";
                Results.Add(new(DccAiCommandKind.DungeonLayout,QuotedBase??$"ai_{Theme}",Theme,PlaceInScene:true));
            }
            if(ContainsAny(Text,"動的BGM","動的 BGM","空間音響","立体リバーブ","洞窟リバーブ")||ContainsAny(Lower,"adaptive audio","adaptive bgm","spatial reverb")){
                var State=ContainsAny(Text,"探索")?"explore":ContainsAny(Text,"ピンチ","ボス")?"pinch":"combat";
                Results.Add(new(DccAiCommandKind.AdaptiveAudio,QuotedBase??"ai_adaptive_bgm",State));
            }
            if(ContainsAny(Text,"トレイラー","広報パッケージ","リリース監査","ストアサムネ")||ContainsAny(Lower,"release package","promo trailer")){
                Results.Add(new(DccAiCommandKind.ReleasePackage,QuotedBase??"GameRelease","FantasyForest"));
            }
            if(ContainsAny(Text,"地形","ワールド","ステージ","草原","道と川")||ContainsAny(Lower,"terrain","world sculpt")){
                Results.Add(new(DccAiCommandKind.WorldTerrain,QuotedBase??"ai_valley","valley",PlaceInScene:true));
            }
            if(ContainsAny(Text,"会話カットシーン","会話シーン","対話シーン","台本から")||ContainsAny(Lower,"dialogue cutscene")){
                var Preset=ContainsAny(Text,"ボス","魔王")?"boss_confront":"hero_sage";
                Results.Add(new(DccAiCommandKind.DialogueCutscene,QuotedBase??"ai_dialogue",Preset));
            }
            if(ContainsAny(Text,"モーション遷移","待機と歩き","足音設定","ロコモーション")||ContainsAny(Lower,"locomotion")){
                var Ground=ContainsAny(Text,"金属","鉄")?"Metal":ContainsAny(Text,"草","芝")?"Grass":"Stone";
                Results.Add(new(DccAiCommandKind.LocomotionGraph,QuotedBase??"ai_locomotion",Ground));
            }
            if(ContainsAny(Text,"ルックデブ","夕景","雨夜","時間帯","天候")||ContainsAny(Lower,"lookdev","sunset","rainy night")){
                var Preset=ContainsAny(Text,"雨夜","夜")?"rainy":ContainsAny(Text,"朝")?"morning":ContainsAny(Text,"昼")?"noon":"sunset";
                Results.Add(new(DccAiCommandKind.LookdevPreset,QuotedBase??$"ai_{Preset}",Preset));
            }
            if(ContainsAny(Text,"コンセプト画像","画像から世界観","インスピレーション")||ContainsAny(Lower,"concept art","inspiration")){
                var Theme=ContainsAny(Text,"サイバー","ネオン")?"CyberNeon":ContainsAny(Text,"砂漠")?"WarmDesert":ContainsAny(Text,"月夜","遺跡")?"MoonlitRuins":"FantasyForest";
                Results.Add(new(DccAiCommandKind.InspirationStyle,QuotedBase??Theme,Theme));
            }
            if(ContainsAny(Text,"3dモデル","3d モデル","立体モデル","柱","アーチ","彫像","石柱")||ContainsAny(Lower,"glb","3d model","pillar","arch")){
                var Shape=ContainsAny(Text,"柱","石柱")||Lower.Contains("pillar")?"pillar"
                    :ContainsAny(Text,"アーチ")||Lower.Contains("arch")?"arch"
                    :ContainsAny(Text,"箱","ブロック")||Lower.Contains("box")?"box"
                    :ContainsAny(Text,"球","ボール")||Lower.Contains("sphere")?"sphere"
                    :"smooth_union";
                Results.Add(new(DccAiCommandKind.Geometry,QuotedBase??$"ai_{Shape}",Shape,PlaceInScene:true));
            }
            if(!Results.Any(static R=>R.Kind==DccAiCommandKind.ShaderGraph)&&(ContainsAny(Text,"材質","マテリアル","シェーダー")||ContainsAny(Lower,"material","wgsl","shader"))){
                var Tag=ContainsAny(Text,"金属","メタル","鉄")||Lower.Contains("metal")?"Metal":"Stone";
                var MatName=QuotedBase!=null?(Results.Count>0?$"{QuotedBase}_mat":QuotedBase):$"ai_{Tag.ToLowerInvariant()}";
                Results.Add(new(DccAiCommandKind.Material,MatName,Tag,ColorHex:ExtractHex(Text)));
            }
            if(ContainsAny(Text,"ドット絵","スプライト","アイコン画像")||ContainsAny(Lower,"sprite","pixel art")){
                var Motif=ContainsAny(Text,"ハート")||Lower.Contains("heart")?"heart"
                    :ContainsAny(Text,"剣")||Lower.Contains("sword")?"sword"
                    :ContainsAny(Text,"盾")||Lower.Contains("shield")?"shield"
                    :ContainsAny(Text,"薬","ポーション")||Lower.Contains("potion")?"potion"
                    :"gem";
                var SpriteName=QuotedBase!=null?(Results.Count>0?$"{QuotedBase}_sprite":QuotedBase):$"ai_{Motif}";
                Results.Add(new(DccAiCommandKind.Sprite,SpriteName,Motif,ColorHex:ExtractHex(Text)??"#9A6CFF"));
            }
            if(ContainsAny(Text,"エフェクト","パーティクル","魔法","炎","爆発","斬撃","破壊","破片","水しぶき","流体","水流")||ContainsAny(Lower,"vfx","particle","explosion","shatter","water splash","fluid")){
                var Preset=ContainsAny(Text,"青い炎","魔法")||Lower.Contains("magic")?"blue_magic"
                    :ContainsAny(Text,"斬撃")||Lower.Contains("slash")?"slash"
                    :ContainsAny(Text,"金属","鉄")&&ContainsAny(Text,"破壊","破片")?"metal_crash"
                    :ContainsAny(Text,"破壊","破片","砕け")||Lower.Contains("shatter")?"stone_shatter"
                    :ContainsAny(Text,"水しぶき","流体","水流")||ContainsAny(Lower,"water","fluid")?"water_splash"
                    :"fire";
                var VfxName=QuotedBase!=null?(Results.Count>0?$"{QuotedBase}_vfx":QuotedBase):$"ai_{Preset}";
                Results.Add(new(DccAiCommandKind.Vfx,VfxName,Preset,ColorHex:ExtractHex(Text)));
            }
            if(ContainsAny(Text,"bgm","音楽","作曲","メロディ")||ContainsAny(Lower,"music","bgm")){
                var Mood=ContainsAny(Text,"戦闘","バトル")||Lower.Contains("battle")?"battle"
                    :ContainsAny(Text,"静か","穏やか","夜")||Lower.Contains("calm")?"calm"
                    :ContainsAny(Text,"緊張","不穏","ボス")||Lower.Contains("tense")?"tense"
                    :"bright";
                var MusicName=QuotedBase!=null?(Results.Count>0?$"{QuotedBase}_bgm":QuotedBase):$"ai_{Mood}_bgm";
                Results.Add(new(DccAiCommandKind.Music,MusicName,Mood,NumberValue:ExtractBpm(Text,120)));
            }
            if(!Results.Any(static R=>R.Kind==DccAiCommandKind.DialogueCutscene)&&((ContainsAny(Text,"カットシーン","動画","タイムライン")&&ContainsAny(Text,"書き出","出力","作って","生成"))||ContainsAny(Lower,"export video","export timeline"))){
                var Mode=ContainsAny(Text,"リアルタイム","高速")||Lower.Contains("realtime")?"RealtimeGame":"PathTracingHighQuality";
                var SeqName=QuotedBase!=null?(Results.Count>0?$"{QuotedBase}_cutscene":QuotedBase):"ai_cutscene";
                Results.Add(new(DccAiCommandKind.TimelineExport,SeqName,Mode));
            }
        }
        if(ContainsAny(Text,"世界観チェック","スタイルチェック","世界観監査")||Lower.Contains("style audit")){
            Results.Add(new(DccAiCommandKind.StyleAudit,"active_scene","ToonFantasy"));
        }
        if(ContainsAny(Text,"自動最適化レポート","最適化レポート")||Lower.Contains("optimize report")){
            Results.Add(new(DccAiCommandKind.OptimizeReport,"active_mesh","smooth_union"));
        }
        return Results;
    }

    private static string? ExtractQuotedOrNull(string Text){
        var Match=QuotedNameRegex().Match(Text);
        return Match.Success?DccAssetBridge.SanitizeFileStem(Match.Groups[1].Value,"ai_asset"):null;
    }

    public static string NormalizeShapeKind(string? ShapeKind)=>ShapeKind?.Trim().ToLowerInvariant() switch{
        "sphere"=>"sphere",
        "box" or "cube"=>"box",
        "pillar" or "column"=>"pillar",
        "arch"=>"arch",
        "hollow_box" or "hollow"=>"hollow_box",
        _=>"smooth_union"
    };

    private static DccSdfNode BuildSdf(string ShapeKind,float Scale,float Blend)=>ShapeKind switch{
        "sphere"=>DccSdfNode.Sphere(Vector3.Zero,0.65f*Scale),
        "box"=>DccSdfNode.Box(Vector3.Zero,new Vector3(0.55f,0.55f,0.55f)*Scale),
        "pillar"=>DccSdfNode.SmoothUnion(
            DccSdfNode.Box(Vector3.Zero,new Vector3(0.28f,0.92f,0.28f)*Scale),
            DccSdfNode.Union(
                DccSdfNode.Box(new Vector3(0f,-0.88f,0f)*Scale,new Vector3(0.46f,0.14f,0.46f)*Scale),
                DccSdfNode.Box(new Vector3(0f,0.88f,0f)*Scale,new Vector3(0.46f,0.14f,0.46f)*Scale)),
            0.08f),
        "arch"=>DccSdfNode.Subtract(
            DccSdfNode.Box(Vector3.Zero,new Vector3(0.85f,0.85f,0.32f)*Scale),
            DccSdfNode.Sphere(new Vector3(0f,-0.25f,0f)*Scale,0.52f*Scale)),
        "hollow_box"=>DccSdfNode.Subtract(
            DccSdfNode.Box(Vector3.Zero,new Vector3(0.65f,0.65f,0.65f)*Scale),
            DccSdfNode.Sphere(Vector3.Zero,0.52f*Scale)),
        _=>DccSdfNode.SmoothUnion(
            DccSdfNode.Box(new Vector3(-0.20f,0f,0f)*Scale,new Vector3(0.46f,0.46f,0.46f)*Scale),
            DccSdfNode.Sphere(new Vector3(0.32f,0.08f,0f)*Scale,0.44f*Scale),
            Blend)
    };

    private static void PaintMotif(DccPixelLayer Layer,string Motif){
        var W=Layer.Width;
        var H=Layer.Height;
        var HalfW=W/2;
        for(var Y=1;Y<H-1;Y++){
            var Ny=(float)Y/(H-1)*2f-1f;
            for(var X=1;X<HalfW;X++){
                var Nx=(float)X/(W-1)*2f-1f;
                var Dist=MathF.Sqrt(Nx*Nx+Ny*Ny);
                byte PaletteIdx=0;
                if(Motif=="heart"){
                    var Eq=MathF.Pow(Nx*Nx+Ny*Ny-0.42f,3f)-Nx*Nx*MathF.Pow(-Ny,3f)*2.8f;
                    if(Eq<=0.02f){PaletteIdx=(byte)(Eq>-0.04f?1:(Ny<0f?3:2));}
                }else if(Motif=="sword"){
                    if(MathF.Abs(Nx)<0.14f&&Ny>-0.75f&&Ny<0.4f){PaletteIdx=(byte)(Nx<-0.04f?3:2);}
                    else if(MathF.Abs(Ny-0.38f)<0.10f&&MathF.Abs(Nx)<0.48f){PaletteIdx=4;}
                    else if(MathF.Abs(Nx)<0.10f&&Ny>=0.4f&&Ny<0.82f){PaletteIdx=1;}
                }else if(Motif=="shield"){
                    if(MathF.Abs(Nx)<0.68f*(1f-MathF.Max(0f,Ny)*0.7f)&&Ny>-0.72f&&Ny<0.78f){
                        PaletteIdx=(byte)(MathF.Abs(Nx)>0.52f*(1f-MathF.Max(0f,Ny)*0.7f)?1:(Ny<0f?3:2));
                    }
                }else if(Motif=="potion"){
                    if(MathF.Abs(Nx)<0.18f&&Ny>-0.75f&&Ny<-0.32f){PaletteIdx=4;}
                    else if(MathF.Sqrt(Nx*Nx+(Ny-0.18f)*(Ny-0.18f))<0.55f){
                        PaletteIdx=(byte)(MathF.Sqrt(Nx*Nx+(Ny-0.18f)*(Ny-0.18f))>0.44f?1:(Ny<0.1f?3:2));
                    }
                }else{
                    var Manhattan=MathF.Abs(Nx)+MathF.Abs(Ny);
                    if(Manhattan<0.82f){PaletteIdx=(byte)(Manhattan>0.68f?1:(Ny<0f?3:2));}
                }
                if(PaletteIdx!=0){
                    Layer.SetPixel(X,Y,PaletteIdx,MirrorX:true);
                }
            }
        }
    }

    public static (byte R,byte G,byte B) ParseHexColor(string? Hex){
        if(string.IsNullOrWhiteSpace(Hex)){return (154,108,255);}
        var Clean=Hex.Trim().TrimStart('#');
        if(Clean.Length==6&&byte.TryParse(Clean[..2],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var R)
            &&byte.TryParse(Clean[2..4],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var G)
            &&byte.TryParse(Clean[4..6],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var B)){
            return (R,G,B);
        }
        return (154,108,255);
    }

    private static bool ContainsAny(string Text,params string[] Terms){
        foreach(var Term in Terms){
            if(Text.Contains(Term,StringComparison.OrdinalIgnoreCase)){return true;}
        }
        return false;
    }

    private static string? ExtractHex(string Text){
        var Match=HexColorRegex().Match(Text);
        return Match.Success?Match.Value:null;
    }

    private static int ExtractBpm(string Text,int Fallback){
        var Match=BpmRegex().Match(Text);
        if(Match.Success&&int.TryParse(Match.Groups[1].Value,out var Parsed)){
            return Math.Clamp(Parsed,50,220);
        }
        return Fallback;
    }

    private static string ExtractQuotedOrDefault(string Text,string Fallback){
        var Match=QuotedNameRegex().Match(Text);
        if(Match.Success){
            return DccAssetBridge.SanitizeFileStem(Match.Groups[1].Value,Fallback);
        }
        return Fallback;
    }

    [GeneratedRegex("#[0-9a-fA-F]{6}")]
    private static partial Regex HexColorRegex();

    [GeneratedRegex(@"(\d{2,3})\s*bpm",RegexOptions.IgnoreCase)]
    private static partial Regex BpmRegex();

    [GeneratedRegex("[\"'「『]([A-Za-z0-9_\\-]{2,40})[\"'」』]")]
    private static partial Regex QuotedNameRegex();
}
