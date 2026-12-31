using AIGameEngine.Authoring;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using ModelContextProtocol.Protocol;
using System.ComponentModel;
using System.Text.Json;

namespace AIGameEngine.Mcp;

internal static class McpEntry{
    internal static async Task RunMain(string[] args){
        // 既定の作り方は、設定ファイルのために起動した場所の配下を全部見張る。起動した場所はエンジンの根元なので、
        // ほかの作業でフォルダーの名前が変わるたびに中を開いて回り、その移動や削除を失敗させる。
        var Builder=Host.CreateEmptyApplicationBuilder(null);
        Builder.Logging.AddConsole(Options=>Options.LogToStandardErrorThreshold=LogLevel.Trace);
        Builder.Services.AddSingleton(WorkspaceOptions.Parse(args).Open());
        Builder.Services.AddMcpServer().WithStdioServerTransport().WithTools<GameTools>();
        await Builder.Build().RunAsync();
    }
}

[McpServerToolType]
internal sealed class GameTools(GameWorkspace Workspace){
    [McpServerTool(Name="list_templates"),Description("List playable ECS game templates.")]
    public string[] ListTemplates()=>Workspace.Templates.ToArray();
    [McpServerTool(Name="list_games"),Description("List the games in this workspace.")]
    public string[] ListGames()=>Workspace.Games();
    [McpServerTool(Name="create_game"),Description("Create a new editable game from ThirdPerson, FirstPerson, TopDown or Vehicle.")]
    public GameInfo CreateGame(string name,string template)=>Workspace.Create(name,template);
    [McpServerTool(Name="inspect_game"),Description("List the game's C#, scene and planning documents (企画/**/*.md) and report template asset availability.")]
    public GameInfo InspectGame(string name)=>Workspace.Inspect(name);
    [McpServerTool(Name="game_context"),Description("Read file revisions and all scene outlines with stable entity IDs. Validates scene IDs. Planning documents (story, rules, decisions) are 企画/**/*.md; read the relevant ones with read_document before planning or writing story.")]
    public object GameContext(string name)=>GameDevelopment.Inspect(Workspace,name);
    [McpServerTool(Name="review_game_changes"),Description("Preview a batch without saving. plan = {game, changes:[{path,revision,text} or {path,revision,members:[{id,component,member,before,after}]}]}. Use text for C#, scenes and planning documents (企画/**/*.md). Use revision 'new' only for new files.")]
    public object ReviewGameChanges(string name,JsonElement plan)=>GameDevelopment.Edit(Workspace,name,plan);
    [McpServerTool(Name="apply_game_changes"),Description("Save the same plan as review_game_changes after checking all revisions. A conflict rejects the batch.")]
    public object ApplyGameChanges(string name,JsonElement plan)=>GameDevelopment.Edit(Workspace,name,plan,true);
    [McpServerTool(Name="trace_game"),Description("Find planning documents (企画/**/*.md) that no longer match the upper documents or implementation they were written against. Read-only. Front matter lists 上位: and 実装: as '- path @ version', and 本文: version for the body the implementation was matched to. Mismatches come upper documents first; fix or confirm each one, record its current version, then run again for the next level. Use the 12-digit versions returned here, not game_context revisions.")]
    public TraceResult TraceGame(string name)=>GameDevelopment.Trace(Workspace,name);
    [McpServerTool(Name="lint_game"),Description("Check the game's C# against the standard rules: space, trailing-space, blank-line, final-newline, tab, this, syntax. Read-only. violations lists the first 200 and omitted counts the rest. With fix=true, plan holds the mechanical fixes with full file texts; pass it unchanged to review_game_changes and apply_game_changes. Violations with fixable=false need a hand-written change. Generated code and Plugins are skipped.")]
    public AIGameEngine.Mcp.LintToolResponse LintGame(string name,bool fix=false){
        var (Result,Plan)=GameDevelopment.Lint(Workspace,name);
        if(!fix){return new AIGameEngine.Mcp.LintToolResponse(Result);}
        return new AIGameEngine.Mcp.LintToolResponse(Result,Plan);
    }
    [McpServerTool(Name="start_refactor"),Description("Record the game's current behavior before a refactoring that must not change it: compiler warnings, the results of the game's own dotnet test projects, and playtest reports and screenshots. Call it before editing. request = {} or {build:'auto',scenarios:[...]}; build is auto (Windows on a Windows host, otherwise none), none, Windows, Android or Browser, and each scenario has the play_game_scenario form and is played twice to find values that change on every run. ready=false lists problems, such as tests that already fail, and records nothing. unverified lists what will not be compared.")]
    public Task<RefactorStart> StartRefactor(string name,JsonElement request,CancellationToken token)=>GameDevelopment.StartRefactor(Workspace,name,request,token);
    [McpServerTool(Name="check_refactor"),Description("Run the same build, tests and playtests as start_refactor and list every difference. same=true only means that what was compared is the same: also report unverified and unstable. coverage.untested lists changed lines that no game test executed (side after = new line, before = removed line), so their behavior is unchecked even when same=true: restore the old code, add a test that runs them, and start again. coverage.measured=false means this is unknown. Editing, adding or removing test files after start_refactor is itself a difference. Do not change tests to make this pass, and do not call start_refactor again to hide a difference.")]
    public Task<RefactorResult> CheckRefactor(string name,CancellationToken token)=>GameDevelopment.CheckRefactor(Workspace,name,token);
    [McpServerTool(Name="play_game_scenario"),Description("Build and play on the Windows GPU (D3D12). Add adapter:'warp' to the scenario only for software rendering. scenario = {frames:8,input:'MouseLeft@1-2',cursorX:0.65,cursorY:0.55,expect:[{path:'focusHorizontalDistance',op:'ge',value:0.1}]}. Compare dotted report paths with eq/ge/le. Check passed and sourcesUnchanged.")]
    public Task<ScenarioResult> PlayGameScenario(string name,JsonElement scenario,CancellationToken token)=>
        GameDevelopment.Play(Workspace,name,scenario,token);
    [McpServerTool(Name="profile_game"),Description("Measure where a game spends its time. Builds an optimized Windows version, runs the same input on one thread and on the configured threads, and returns the time, rows, threads, measured parallel fraction (Amdahl), upper limit and the reason each slow system runs on one thread. request = {} or {frames:240,input:'W@1-60',cursorX:0.5,cursorY:0.5,repeats:2,workers:8,ticksPerFrame:1,compare:true,adapter:'hardware'}. Without compare the fractions are estimates and marked so. ticksPerFrame (1-8) is the number of fixed ticks per frame: 1 is normal play at 60 Hz, 8 is the catch-up limit. The full numbers are in the evidence file.")]
    public async Task<object> ProfileGame(string name,JsonElement request,CancellationToken token)=>
        ProfileText.Digest(await Profiling.Run(Workspace,name,request,token));
    [McpServerTool(Name="bind_assets"),Description("Bind the configured local template asset set to this game.")]
    public GameInfo BindAssets(string name){Workspace.BindAssets(name);return Workspace.Inspect(name);}
    [McpServerTool(Name="read_document"),Description("Read an editable C#, scene or planning (企画/**/*.md) document with its revision for optimistic concurrency.")]
    public Document ReadDocument(string name,string path)=>Workspace.Read(name,path);
    [McpServerTool(Name="save_document"),Description("Save a C#, scene or planning (企画/**/*.md) document. Supply the revision from read_document or 'new' for a new document.")]
    public Document SaveDocument(string name,string path,string text,string revision)=>Workspace.Save(name,path,text,revision);
    [McpServerTool(Name="build_game"),Description("Compile the game with the .NET SDK. Inspect ExitCode and Output for compiler and ECS generator diagnostics.")]
    public Task<BuildResult> BuildGame(string name,CancellationToken token,[Description("Windows, Android (native APK), or Browser (WebGPU site).")]string target="Windows")=>Workspace.Build(name,token,target);
    [McpServerTool(Name="playtest_game"),Description("Run a playtest on the Windows GPU (D3D12). Set adapter to warp only for software rendering. Return a PNG and a report with the game's physics storage profile, active reference frame, sampled contact positions and float32 conversion error. Input format: W@1-8;Space@4-5.")]
    public async Task<CallToolResult> PlaytestGame(string name,int frames=12,string input="",string adapter=Playtest.Hardware,CancellationToken token=default){
        var Result=await Playtest.Run(Workspace,name,frames,input,0.5f,0.5f,adapter,token);
        return new CallToolResult{Content=[
            new TextContentBlock{Text=JsonSerializer.Serialize(Result)},
            ImageContentBlock.FromBytes(await File.ReadAllBytesAsync(Result.Screenshot,token),"image/png")
        ]};
    }
    [McpServerTool(Name="scene_outline"),Description("Get stable node IDs, names, parent IDs and the scene revision without loading the entire scene into context.")]
    public AIGameEngine.Mcp.SceneOutlineResponse SceneOutline(string name,string path){
        var Doc=Workspace.Read(name,path);
        return new AIGameEngine.Mcp.SceneOutlineResponse(Doc.Revision,SceneEditing.Outline(Doc));
    }
    [McpServerTool(Name="inspect_node"),Description("Read one scene node and its components using its stable ID.")]
    public AIGameEngine.Mcp.InspectNodeResponse InspectNode(string name,string path,string id){
        var Doc=Workspace.Read(name,path);
        var Node=SceneEditing.Inspect(Doc,id);
        return new AIGameEngine.Mcp.InspectNodeResponse(Doc.Revision,id,(string?)Node["name"],Node["components"]);
    }
    [McpServerTool(Name="add_floor"),Description("Add a box-shaped floor at the scene root. Return the new node ID and scene revision.")]
    public AIGameEngine.Mcp.AddFloorResponse AddFloor(string name,string path,string revision){
        var (Text,Id)=SceneEditing.AddFloor(Workspace.Read(name,path));
        var Saved=Workspace.Save(name,path,Text,revision);
        return new AIGameEngine.Mcp.AddFloorResponse(Saved.Revision,Id);
    }
    [McpServerTool(Name="add_box_collider"),Description("Add a box Collider to a scene node. Supply its stable ID and the current scene revision.")]
    public string AddBoxCollider(string name,string path,string revision,string id){
        var Text=SceneEditing.AddBoxCollider(Workspace.Read(name,path),id);
        return Workspace.Save(name,path,Text,revision).Revision;
    }
    [McpServerTool(Name="set_component_member"),Description("Change one ECS component member by stable scene node ID. Supply the latest scene revision and a typed JSON value.")]
    public string SetMember(string name,string path,string revision,string id,string component,string member,JsonElement value)
        =>SceneEditing.SetMember(Workspace,name,path,revision,id,component,member,value).Revision;

    [McpServerTool(Name="dcc_generate_geometry"),Description("Generate a watertight SDF 3D model (sphere, box, pillar, arch, hollow_box, smooth_union), run auto-UV/VirtualGeometry/fixed-point collider optimization, save as Assets/Models/<assetName>.glb, and optionally place it into a scene.")]
    public AIGameEngine.Authoring.Dcc.DccAiGeometryResult DccGenerateGeometry(string name,string assetName,string shapeKind="smooth_union",float scale=1.0f,float blend=0.22f,bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateGeometry(Workspace,name,assetName,shapeKind,scale,blend,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_material"),Description("Generate a layered material recipe and compile WGSL/HLSL/GLSL shaders into Assets/Materials/.")]
    public AIGameEngine.Authoring.Dcc.DccAiMaterialResult DccGenerateMaterial(string name,string assetName,float red=0.45f,float green=0.40f,float blue=0.68f,float roughness=0.55f,float metallic=0.10f,string physicsTag="Stone",string audioTag="Stone",int toonSteps=0,bool addWeatheringLayer=true)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateMaterial(Workspace,name,assetName,red,green,blue,roughness,metallic,physicsTag,audioTag,toonSteps,addWeatheringLayer);

    [McpServerTool(Name="dcc_generate_sprite"),Description("Generate a symmetric pixel-art sprite (gem, heart, sword, shield, potion) and save it as Assets/Sprites/<assetName>.png.")]
    public AIGameEngine.Authoring.Dcc.DccAiSpriteResult DccGenerateSprite(string name,string assetName,string motif="gem",string colorHex="#9A6CFF",int size=16)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateSprite(Workspace,name,assetName,motif,colorHex,size);

    [McpServerTool(Name="dcc_generate_music"),Description("Compose a music map and synth WAV (bright, calm, tense, battle) with AI-ear quality inspection into Assets/Audio/.")]
    public AIGameEngine.Authoring.Dcc.DccAiMusicResult DccGenerateMusic(string name,string title,int bpm=120,string mood="bright",float seconds=2.0f)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateMusic(Workspace,name,title,bpm,mood,seconds);

    [McpServerTool(Name="dcc_export_timeline"),Description("Save a cutscene sequence to Assets/Sequences/ and export rendered PNG frames, stereo multi-track WAV (with voice ducking & AI-ear check), manifest JSON, and MP4 if ffmpeg is available.")]
    public AIGameEngine.Authoring.Dcc.DccAiTimelineExportResult DccExportTimeline(string name,string sequenceId="ai_cutscene",int lengthTicks=90,int fps=15,string renderMode="PathTracingHighQuality")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.ExportTimelineSequence(Workspace,name,sequenceId,lengthTicks,fps,renderMode);

    [McpServerTool(Name="dcc_audit_style"),Description("Audit asset metrics against a style guide and return violations plus harmonized values.")]
    public AIGameEngine.Authoring.Dcc.DccAiStyleAuditResult DccAuditStyle(string assetId="scene_asset",string guideName="ToonFantasy",double saturation=0.58,double luminance=0.52,double outlineWidthMm=2.4,double loudnessLufs=-16.0)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.AuditStyle(assetId,guideName,saturation,luminance,outlineWidthMm,loudnessLufs);

    [McpServerTool(Name="dcc_optimize_geometry"),Description("Run the automatic geometry optimization pipeline (auto-UV, VirtualGeometry clusters, SDF field, fixed-point colliders) and return a report.")]
    public AIGameEngine.Authoring.Dcc.DccAiOptimizeResult DccOptimizeGeometry(string shapeKind="smooth_union",float scale=1.0f)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.OptimizeGeometryReport(shapeKind,scale);

    [McpServerTool(Name="dcc_generate_vfx"),Description("Generate a unified VFX/Destruction/Fluid recipe (fire, blue_magic, slash, stone_shatter, metal_crash, water_splash) with synthesized impact WAV, AI-ear check, and editable [Effect] C# source.")]
    public AIGameEngine.Authoring.Dcc.DccAiVfxResult DccGenerateVfx(string name,string assetName,string preset="fire",string? colorHex=null,float intensity=2.0f)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateVfx(Workspace,name,assetName,preset,colorHex,intensity);

    [McpServerTool(Name="dcc_generate_world_terrain"),Description("Generate a sculpted world terrain with road/river curves, deterministic asset scattering with fixed-point colliders, style audit, and GLB export into Assets/Worlds/ and Assets/Models/.")]
    public AIGameEngine.Authoring.Dcc.DccAiWorldResult DccGenerateWorldTerrain(string name,string assetName="EmeraldValley",int gridSize=20,bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateWorldTerrain(Workspace,name,assetName,gridSize,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_dialogue_cutscene"),Description("Generate a dialogue cutscene sequence from a script with 60Hz lipsync, shot/reverse-shot camera cuts, multilingual subtitles, and voice tracks ready for BGM ducking.")]
    public AIGameEngine.Authoring.Dcc.DccAiDialogueResult DccGenerateDialogueCutscene(string name,string title="HeroAndSage",string preset="hero_sage",string? rawLines=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateDialogueCutscene(Workspace,name,title,preset,rawLines);

    [McpServerTool(Name="dcc_generate_locomotion_graph"),Description("Generate a gameplay locomotion transition graph (Idle/Walk/Run/Attack) with foot grounding IK and material-linked footstep SE (Stone, Metal, Grass) with AI-ear verification.")]
    public AIGameEngine.Authoring.Dcc.DccAiLocomotionResult DccGenerateLocomotionGraph(string name,string assetName="HeroLocomotion",string groundMaterialTag="Stone")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateLocomotionGraph(Workspace,name,assetName,groundMaterialTag);

    [McpServerTool(Name="dcc_generate_lookdev_preset"),Description("Generate a linear-HDR time-of-day and weather lookdev preset (morning, noon, sunset, rainy) into Assets/Lookdev/.")]
    public AIGameEngine.Authoring.Dcc.DccAiLookdevResult DccGenerateLookdevPreset(string name,string assetName="GoldenSunset",string preset="sunset")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateLookdevPreset(Workspace,name,assetName,preset);

    [McpServerTool(Name="dcc_extract_inspiration_style"),Description("Extract a 5-color palette, style guide, layered material, pixel palette, and BGM mood from concept artwork (FantasyForest, CyberNeon, WarmDesert, MoonlitRuins) into Assets/Styles/ and Assets/Materials/.")]
    public AIGameEngine.Authoring.Dcc.DccAiInspirationResult DccExtractInspirationStyle(string name,string theme="FantasyForest")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.ExtractInspirationStyle(Workspace,name,theme);

    [McpServerTool(Name="dcc_generate_ui_hud"),Description("Generate a game UI/HUD (.cgeui + .cgeuitheme + confirm/cancel WAV with AI-ear check) for TitleScreen, ActionHud, DialogueWindow, or InventoryMenu with safe-area audit.")]
    public AIGameEngine.Authoring.Dcc.DccAiUiHudResult DccGenerateUiHud(string name,string assetName="ActionHud",string preset="action_hud")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateUiHud(Workspace,name,assetName,preset);

    [McpServerTool(Name="dcc_generate_character_look"),Description("Generate a character expression morph, outfit preset, and spring-bone physics (hair/cape/skirt) recipe into Assets/Characters/.")]
    public AIGameEngine.Authoring.Dcc.DccAiCharacterLookResult DccGenerateCharacterLook(string name,string assetName="HeroLook",string outfit="Knight")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateCharacterLook(Workspace,name,assetName,outfit);

    [McpServerTool(Name="dcc_generate_game_feel"),Description("Generate a game-feel preset (heavy_slash, light_combo, boss_impact, explosion) with hitstop, camera shake, slow-motion, hit flash, and impact WAV into Assets/Feel/.")]
    public AIGameEngine.Authoring.Dcc.DccAiGameFeelResult DccGenerateGameFeel(string name,string assetName="HeavySlash",string preset="heavy_slash")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateGameFeel(Workspace,name,assetName,preset);

    [McpServerTool(Name="dcc_generate_dungeon_layout"),Description("Generate a procedural architecture/dungeon layout (StoneDungeon, CastleHall, VillageHouse, RuinedTemple) with BFS path reachability check, fixed-point colliders, door hinges, and GLB export.")]
    public AIGameEngine.Authoring.Dcc.DccAiDungeonResult DccGenerateDungeonLayout(string name,string assetName="StoneDungeon",string theme="stone_dungeon",int roomCount=4,bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateDungeonLayout(Workspace,name,assetName,theme,roomCount,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_adaptive_audio"),Description("Generate an adaptive multi-layer BGM & spatial reverb recipe (Explore/Combat/BossPinch + OpenField/Forest/Cave/Cathedral) with AI-ear check into Assets/Audio/.")]
    public AIGameEngine.Authoring.Dcc.DccAiAdaptiveAudioResult DccGenerateAdaptiveAudio(string name,string assetName="DynamicTheme",string state="combat",string reverbSpace="cave")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateAdaptiveAudio(Workspace,name,assetName,state,reverbSpace);

    [McpServerTool(Name="dcc_generate_release_package"),Description("Generate a complete release/promo package including trailer PNG sequence + stereo WAV + manifest, 16:9 key visual & store thumbnail PNGs, and performance/balance/style audit JSON.")]
    public AIGameEngine.Authoring.Dcc.DccAiReleaseResult DccGenerateReleasePackage(string name,string gameTitle="AIGameEngineTitle",string styleTheme="FantasyForest")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateReleasePackage(Workspace,name,gameTitle,styleTheme);

    [McpServerTool(Name="dcc_generate_shader_graph"),Description("Generate a visual shader node-graph (hologram, lava, water, toon) in Linear HDR and compile to WGSL/HLSL/GLSL into Assets/Materials/.")]
    public AIGameEngine.Authoring.Dcc.DccAiShaderGraphResult DccGenerateShaderGraph(string name,string assetName="HologramEnergy",string preset="hologram")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateShaderGraph(Workspace,name,assetName,preset);

    [McpServerTool(Name="dcc_generate_post_process"),Description("Generate a linear-HDR post-process recipe (cinematic, cyber, retro, warm) with bloom, vignette, chromatic aberration, scanlines, ACES filmic tonemap, and WGSL/HLSL/GLSL into Assets/Materials/.")]
    public AIGameEngine.Authoring.Dcc.DccAiPostProcessResult DccGeneratePostProcess(string name,string assetName="CinematicHdrPost",string preset="cinematic")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GeneratePostProcess(Workspace,name,assetName,preset);

    [McpServerTool(Name="dcc_generate_localization"),Description("Generate a multilingual localization dictionary (ja/en/zh/ko JSON + CSV), audit PC/mobile UI text overflow, recalculate subtitle durations, and optionally auto-fix overflows.")]
    public AIGameEngine.Authoring.Dcc.DccAiLocalizationResult DccGenerateLocalization(string name,string assetName="GameStrings",bool autoFixOverflow=true)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateLocalization(Workspace,name,assetName,autoFixOverflow);

    [McpServerTool(Name="dcc_generate_seamless_texture"),Description("Generate a seamless tiling texture (stone, wood, grass, nineslice) with tangent-space normal map, roughness map, seam error check, and optional 9-slice .cgeuitheme into Assets/Textures/.")]
    public AIGameEngine.Authoring.Dcc.DccAiTextureStudioResult DccGenerateSeamlessTexture(string name,string assetName="StoneBrickTile",string preset="stone",int resolution=64)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateSeamlessTexture(Workspace,name,assetName,preset,resolution);

    [McpServerTool(Name="dcc_audit_asset_dependencies"),Description("Scan Scenes and Assets to build an asset dependency graph, detect broken references and unused assets, and optionally auto-repair moved paths.")]
    public AIGameEngine.Authoring.Dcc.DccAiDependencyAuditResult DccAuditAssetDependencies(string name,bool repairBroken=true)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.AuditAssetDependencies(Workspace,name,repairBroken);

    [McpServerTool(Name="dcc_simulate_game_balance"),Description("Generate level growth curves (Lv1-20), run a 100-battle deterministic simulation (casual/standard/hardcore), auto-tune if unbalanced, and save into Assets/Data/.")]
    public AIGameEngine.Authoring.Dcc.DccAiBalanceResult DccSimulateGameBalance(string name,string assetName="StandardBalance",string difficulty="standard",int testLevel=5,bool autoTune=true)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.SimulateGameBalance(Workspace,name,assetName,difficulty,testLevel,autoTune);

    [McpServerTool(Name="dcc_generate_quest_graph"),Description("Generate a branching quest & narrative graph (main_quest, branch_mystery), audit ending reachability / deadlocks / undefined flags, and save into Assets/Quests/.")]
    public AIGameEngine.Authoring.Dcc.DccAiQuestGraphResult DccGenerateQuestGraph(string name,string assetName="AncientTempleQuest",string preset="main_quest")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateQuestGraph(Workspace,name,assetName,preset);

    [McpServerTool(Name="dcc_generate_boss_pattern"),Description("Generate a multi-phase boss AI & barrage pattern (dragon_knight, bullet_witch), audit dodge fairness (telegraph/recovery/density), auto-make fair, and save into Assets/Ai/.")]
    public AIGameEngine.Authoring.Dcc.DccAiBossPatternResult DccGenerateBossPattern(string name,string assetName="DragonKnightBoss",string preset="dragon_knight",bool autoMakeFair=true)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateBossPattern(Workspace,name,assetName,preset,autoMakeFair);

    [McpServerTool(Name="dcc_analyze_level_flow"),Description("Analyze stage NavMesh walkability, shortest path, bottleneck cells, traffic heatmap, and fixed-point mm waypoints/respawn points into Assets/Worlds/.")]
    public AIGameEngine.Authoring.Dcc.DccAiLevelFlowResult DccAnalyzeLevelFlow(string name,string assetName="EmeraldStageFlow",int gridSize=16)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.AnalyzeLevelFlow(Workspace,name,assetName,gridSize);

    [McpServerTool(Name="dcc_generate_cinematic_camera"),Description("Generate a cinematic camera rail (orbit, crane, dialogue, dolly) with focal length, aperture bokeh, rule-of-thirds score, and wall collision guard into Assets/Cameras/.")]
    public AIGameEngine.Authoring.Dcc.DccAiCinematicCameraResult DccGenerateCinematicCamera(string name,string assetName="HeroRevealOrbit",string preset="orbit")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateCinematicCamera(Workspace,name,assetName,preset);

    [McpServerTool(Name="dcc_generate_foliage"),Description("Generate procedural foliage (oak, pine, sakura, bush) with seasonal colors, wind sway parameters, and GLB mesh export into Assets/Foliage/ and Assets/Models/.")]
    public AIGameEngine.Authoring.Dcc.DccAiFoliageResult DccGenerateFoliage(string name,string assetName="AncientOak",string preset="oak",bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateFoliage(Workspace,name,assetName,preset,placeInScene,scenePath);

    [McpServerTool(Name="dcc_audit_accessibility"),Description("Audit WCAG text contrast, P/D/T color-blindness distinguishability, photosensitivity flash frequency (<=3Hz), and auto-remediate into Assets/Styles/.")]
    public AIGameEngine.Authoring.Dcc.DccAiAccessibilityResult DccAuditAccessibility(string name,string assetName="GameAccessibilityAudit",bool autoRemediate=true)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.AuditAccessibility(Workspace,name,assetName,autoRemediate);
}
