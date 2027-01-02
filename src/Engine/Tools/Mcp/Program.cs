using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using ModelContextProtocol.Protocol;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using File=System.IO.File;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Mcp;

internal static class McpEntry{
    internal static async Task RunMain(string[] args){
        // 既定の作り方は、設定ファイルのために起動した場所の配下を全部見張る。起動した場所はエンジンの根元なので、
        // ほかの作業でフォルダーの名前が変わるたびに中を開いて回り、その移動や削除を失敗させる。
        var Builder=Host.CreateEmptyApplicationBuilder(null);
        Builder.Logging.AddConsole(Options=>Options.LogToStandardErrorThreshold=LogLevel.Trace);
        Builder.Services.AddSingleton(WorkspaceOptions.Parse(args).Open());
        var Server=Builder.Services.AddMcpServer().WithStdioServerTransport().WithTools<GameTools>()
            .WithRequestFilters(static Filters=>Filters.AddCallToolFilter(TellReason).AddCallToolFilter(KeepHistory));
        Builder.Services.PostConfigure<McpServerOptions>(static Options=>{
            foreach(var Tool in Options.ToolCollection??[]){Tool.ProtocolTool.InputSchema=TellKinds(Tool.ProtocolTool.InputSchema);}
        });
        // Studio の中から頼まれたときだけ、開いている画面を動かす道具を足す。
        if(StudioLink.Parse(args) is {} Link){
            Builder.Services.AddSingleton(Link);
            Server.WithTools<StudioTools>().WithRequestFilters(static Filters=>Filters.AddCallToolFilter(StudioLink.PrepareCopy));
        }
        await Builder.Build().RunAsync();
    }

    /// <summary>
    /// 型の決まっていない引数（<see cref="JsonElement"/>）に、渡せる種類を書き足す。
    /// 何も書かないと、AI は数や組を文字にして渡す。説明もない引数は、道具の一覧ごと読めない AI がある。
    /// </summary>
    internal static JsonElement TellKinds(JsonElement Schema){
        var Made=JsonNode.Parse(Schema.GetRawText())!.AsObject();
        if(Made["properties"] is not JsonObject Given){return Schema;}
        foreach(var (Name,Value) in Given.ToArray()){
            var Shape=Value as JsonObject??[];
            if(Shape.ContainsKey("type")||Shape.ContainsKey("$ref")||Shape.ContainsKey("anyOf")||Shape.ContainsKey("enum")){continue;}
            // value は部品の値なので、どの種類もある。ほかは、名前の付いた値の組。
            if(Name=="value"){Shape["type"]=new JsonArray("number","boolean","string","object","array","null");}
            else{Shape["type"]="object";}
            Given[Name]=Shape;
        }
        return JsonSerializer.SerializeToElement(Made);
    }

    /// <summary>断った理由を、呼んだ側へ伝える。何もしなければ、失敗したことしか届かない。</summary>
    private static McpRequestHandler<CallToolRequestParams,CallToolResult> TellReason(McpRequestHandler<CallToolRequestParams,CallToolResult> Next)=>async (Request,Token)=>{
        try{
            return await Next(Request,Token);
        }catch(Exception Error)when(Error is not (OperationCanceledException or McpException)&&!AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            throw new McpException(Error.Message,Error);
        }
    };

    /// <summary>dcc_ で始まる道具が変えたファイルの前後を控え、Studio の道具の履歴から戻せるようにする。</summary>
    private static McpRequestHandler<CallToolRequestParams,CallToolResult> KeepHistory(McpRequestHandler<CallToolRequestParams,CallToolResult> Next)=>async (Request,Token)=>{
        if(FindHistoryTarget(Request) is not {} GameDirectory){return await Next(Request,Token);}
        DccHistory.WatchOutside(GameDirectory);
        try{return await Next(Request,Token);}
        finally{
            try{DccHistory.LeaveForStudio(GameDirectory,"MCP: "+Request.Params!.Name);}
            catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
                // 履歴を残せなくても、作った物はできている。結果は失敗にしない。
                await Console.Error.WriteLineAsync(T("履歴を残せませんでした: ","Could not save the history: ","No se pudo guardar el historial: ","无法保存历史记录：","기록을 남기지 못했습니다: ")+Error.Message);
            }
        }
    };

    private static string? FindHistoryTarget(RequestContext<CallToolRequestParams> Request){
        if(Request.Params?.Name.StartsWith("dcc_",StringComparison.Ordinal)!=true||Request.Params.Arguments?.TryGetValue("name",out var Name)!=true||Name.ValueKind!=JsonValueKind.String){return null;}
        var Workspace=Request.Services!.GetRequiredService<GameWorkspace>();
        // Studio の AI が働く写しでは、利用者が選んで取り込むときに、Studio が記録する。
        if(GameChangeReview.IsStage(Workspace.GamesRoot)||!Workspace.Games().Contains(Name.GetString()!)){return null;}
        return Workspace.GameDirectory(Name.GetString()!);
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
    public object ReviewGameChanges(string name,[Description("The plan object described above.")]JsonElement plan)=>GameDevelopment.Edit(Workspace,name,plan);
    [McpServerTool(Name="apply_game_changes"),Description("Save the same plan as review_game_changes after checking all revisions. A conflict rejects the batch.")]
    public object ApplyGameChanges(string name,[Description("The same plan object as review_game_changes.")]JsonElement plan)=>GameDevelopment.Edit(Workspace,name,plan,true);
    [McpServerTool(Name="trace_game"),Description("Find planning documents (企画/**/*.md) that no longer match the upper documents or implementation they were written against. Read-only. Front matter lists 上位: and 実装: as '- path @ version', and 本文: version for the body the implementation was matched to. Mismatches come upper documents first; fix or confirm each one, record its current version, then run again for the next level. Use the 12-digit versions returned here, not game_context revisions.")]
    public TraceResult TraceGame(string name)=>GameDevelopment.Trace(Workspace,name);
    [McpServerTool(Name="lint_game"),Description("Check the game's C# against the standard rules: space, trailing-space, blank-line, final-newline, tab, this, syntax. Read-only. violations lists the first 200 and omitted counts the rest. With fix=true, plan holds the mechanical fixes with full file texts; pass it unchanged to review_game_changes and apply_game_changes. Violations with fixable=false need a hand-written change. Generated code and Plugins are skipped.")]
    public AIGameEngine.Mcp.LintToolResponse LintGame(string name,bool fix=false){
        var (Result,Plan)=GameDevelopment.Lint(Workspace,name);
        if(!fix){return new AIGameEngine.Mcp.LintToolResponse(Result);}
        return new AIGameEngine.Mcp.LintToolResponse(Result,Plan);
    }
    [McpServerTool(Name="start_refactor"),Description("Record the game's current behavior before a refactoring that must not change it: compiler warnings, the results of the game's own dotnet test projects, and playtest reports and screenshots. Call it before editing. request = {} or {build:'auto',scenarios:[...]}; build is auto (Windows on a Windows host, otherwise none), none, Windows, Android or Browser, and each scenario has the play_game_scenario form and is played twice to find values that change on every run. ready=false lists problems, such as tests that already fail, and records nothing. unverified lists what will not be compared.")]
    public Task<RefactorStart> StartRefactor(string name,[Description("The request object described above.")]JsonElement request,CancellationToken token)=>GameDevelopment.StartRefactor(Workspace,name,request,token);
    [McpServerTool(Name="check_refactor"),Description("Run the same build, tests and playtests as start_refactor and list every difference. same=true only means that what was compared is the same: also report unverified and unstable. coverage.untested lists changed lines that no game test executed (side after = new line, before = removed line), so their behavior is unchecked even when same=true: restore the old code, add a test that runs them, and start again. coverage.measured=false means this is unknown. Editing, adding or removing test files after start_refactor is itself a difference. Do not change tests to make this pass, and do not call start_refactor again to hide a difference.")]
    public Task<RefactorResult> CheckRefactor(string name,CancellationToken token)=>GameDevelopment.CheckRefactor(Workspace,name,token);
    [McpServerTool(Name="play_game_scenario"),Description("Build and play on the Windows GPU (D3D12). Add adapter:'warp' to the scenario only for software rendering. scenario = {frames:8,input:'MouseLeft@1-2',cursorX:0.65,cursorY:0.55,expect:[{path:'focusHorizontalDistance',op:'ge',value:0.1}]}. Compare dotted report paths with eq/ge/le. Check passed and sourcesUnchanged.")]
    public Task<ScenarioResult> PlayGameScenario(string name,[Description("The scenario object described above.")]JsonElement scenario,CancellationToken token)=>
        GameDevelopment.Play(Workspace,name,scenario,token);
    [McpServerTool(Name="profile_game"),Description("Measure where a game spends its time. Builds an optimized Windows version, runs the same input on one thread and on the configured threads, and returns the time, rows, threads, measured parallel fraction (Amdahl), upper limit and the reason each slow system runs on one thread. request = {} or {level:'Lvl_Name' (a scene file name or Scenes/...json; omitted = the startup level),frames:240,input:'W@1-60',cursorX:0.5,cursorY:0.5,repeats:2,workers:8,ticksPerFrame:1,compare:true,adapter:'hardware'}. Without compare the fractions are estimates and marked so. ticksPerFrame (1-8) is the number of fixed ticks per frame: 1 is normal play at 60 Hz, 8 is the catch-up limit. The full numbers are in the evidence file.")]
    public async Task<object> ProfileGame(string name,[Description("The request object described above.")]JsonElement request,CancellationToken token)=>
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
    public string SetMember(string name,string path,string revision,string id,string component,string member,[Description("The new value as JSON of the member type.")]JsonElement value)
        =>SceneEditing.SetMember(Workspace,name,path,revision,id,component,member,value).Revision;

    [McpServerTool(Name="dcc_generate_geometry"),Description("Generate a 3D model (sphere, box, pillar, arch, hollow_box, smooth_union), save Assets/Models/<assetName>.glb plus the editable <assetName>.shape.json, and optionally place it with a collider into a scene. scale is 0.25 to 4 and blend 0.02 to 0.6. Never overwrites: a taken name gets a number.")]
    public AIGameEngine.Authoring.Dcc.DccAiGeometryResult DccGenerateGeometry(string name,string assetName,string shapeKind="smooth_union",float scale=1.0f,float blend=0.22f,bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateGeometry(Workspace,name,assetName,shapeKind,scale,blend,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_material"),Description("Generate a material the game reads (Assets/Materials/<assetName>.material.json for MeshMaterials.Paths, plus a .cgesurface when it has 2 or more layers) and its editable .matlayers.json. red/green/blue are linear. toonSteps is 0, 2 or 3. physicsTag and audioTag are notes the game does not read. Never overwrites: a taken name gets a number.")]
    public AIGameEngine.Authoring.Dcc.DccAiMaterialResult DccGenerateMaterial(string name,string assetName,float red=0.45f,float green=0.40f,float blue=0.68f,float roughness=0.55f,float metallic=0.10f,string physicsTag="Stone",string audioTag="Stone",int toonSteps=0,bool addWeatheringLayer=true)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateMaterial(Workspace,name,assetName,red,green,blue,roughness,metallic,physicsTag,audioTag,toonSteps,addWeatheringLayer);

    [McpServerTool(Name="dcc_generate_sprite"),Description("Generate a symmetric pixel-art sprite (gem, heart, sword, shield, potion; 8 to 64 dots), save Assets/Sprites/<assetName>.png plus the editable .pixel.json, and optionally place it into a scene as Sprite + SurfaceMaterial. Never overwrites: a taken name gets a number.")]
    public AIGameEngine.Authoring.Dcc.DccAiSpriteResult DccGenerateSprite(string name,string assetName,string motif="gem",string colorHex="#9A6CFF",int size=16,bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateSprite(Workspace,name,assetName,motif,colorHex,size,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_music"),Description("Compose a song (melody + bass notes over the given length in seconds) as an editable music map and a looping WAV into Assets/Audio/. bpm is 40 to 220 and seconds up to 180. mood: bright, calm, tense, dark, battle, epic. Never overwrites: a taken title gets a number. With placeInScene, a looping AudioSource that plays at the same loudness everywhere is added to the scene.")]
    public AIGameEngine.Authoring.Dcc.DccAiMusicResult DccGenerateMusic(string name,string title,int bpm=120,string mood="bright",float seconds=16f,bool placeInScene=false,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateMusic(Workspace,name,title,bpm,mood,seconds,placeInScene,scenePath);

    [McpServerTool(Name="dcc_export_timeline"),Description("Re-export a saved cutscene (Assets/Sequences/<sequenceId>.timeline.json) as the runtime .sequence.json with mixed WAV and subtitles, and place its player in a scene. Rendered video is made in Studio. lengthTicks is in 1/60 s; 0 keeps the saved length.")]
    public AIGameEngine.Authoring.Dcc.DccAiTimelineExportResult DccExportTimeline(string name,string sequenceId,int lengthTicks=0,bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.ExportTimelineSequence(Workspace,name,sequenceId,lengthTicks,placeInScene,scenePath);

    [McpServerTool(Name="dcc_audit_style"),Description("Measure the game's real pictures, materials, GLB models and WAV files and compare them with a saved style guide (Assets/Styles/<guideName>.style.json). Nothing is changed. Items that cannot be measured are counted as not measured. guideName may be empty when the game has one guide or none (then common ranges are used and the summary says so).")]
    public AIGameEngine.Authoring.Dcc.DccAiStyleAuditResult DccAuditStyle(string name,string guideName="")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.AuditStyle(Workspace,name,guideName);

    [McpServerTool(Name="dcc_optimize_geometry"),Description("Simplify one of the game's GLB models and save the lighter GLB plus a collision GLB under new names in Assets/Models; the source is never overwritten. Returns triangle counts measured from the written files. An empty modelPath only lists the heaviest models. ratio (0.02-1) is the share of triangles to keep; collisionTriangles 0 skips the collision model. replaceInScene swaps the model in the scene.")]
    public AIGameEngine.Authoring.Dcc.DccAiOptimizeResult DccOptimizeGeometry(string name,string modelPath="",float ratio=0.5f,int collisionTriangles=200,string assetName="",bool replaceInScene=false,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.OptimizeModel(Workspace,name,modelPath,ratio,collisionTriangles,assetName,replaceInScene,scenePath);

    [McpServerTool(Name="dcc_generate_vfx"),Description("Generate a unified VFX/Destruction/Fluid recipe (fire, blue_magic, slash, stone_shatter, metal_crash, water_splash) with a synthesized impact WAV and editable C# ([Effect] particles, a destructible object, or shallow water) that the game can play with one line, and place it in the scene. Unknown presets are rejected. intensity (0.2-8) applies only to the particle presets; omit it for shatter/crash/water.")]
    public AIGameEngine.Authoring.Dcc.DccAiVfxResult DccGenerateVfx(string name,string assetName,string preset="fire",string? colorHex=null,float? intensity=null,bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateVfx(Workspace,name,assetName,preset,colorHex,intensity,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_world_terrain"),Description("Generate a gentle valley terrain with one road, one river and scattered trees and rocks: an editable Assets/Worlds/<assetName>.terrain.json, its GLB, and colliders, and place it in the scene. gridSize is 8 to 64 cells of 1 m. Other landforms are made in Studio. Never overwrites: a taken name gets a number.")]
    public AIGameEngine.Authoring.Dcc.DccAiWorldResult DccGenerateWorldTerrain(string name,string assetName="EmeraldValley",int gridSize=20,bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateWorldTerrain(Workspace,name,assetName,gridSize,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_dialogue_cutscene"),Description("Generate a dialogue cutscene that plays in the game: lipsync, shot/reverse-shot camera cuts, subtitles and voices. rawLines has one line per speech: 'speaker: text | english [joy|anger|sad|surprise] [声:Assets/Voices/x.wav]'. Without rawLines a sample (hero_sage, boss_confront) is used. Existing cutscenes are never overwritten.")]
    public AIGameEngine.Authoring.Dcc.DccAiDialogueResult DccGenerateDialogueCutscene(string name,string title="HeroAndSage",string preset="hero_sage",string? rawLines=null,bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateDialogueCutscene(Workspace,name,title,preset,rawLines,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_locomotion_graph"),Description("Bake Idle/Walk/Run/Attack motions for a rigged character into Assets/Motions/, with footstep WAVs and the generated C# (GameCharacters.CharacterActions) that picks the motion from movement speed. groundMaterialTag: Stone, Metal, Grass. model: a GLB rigged by dcc_generate_character_rig; empty uses a sample body. placeInScene adds it to the character in the scene.")]
    public AIGameEngine.Authoring.Dcc.DccAiLocomotionResult DccGenerateLocomotionGraph(string name,string assetName="HeroLocomotion",string groundMaterialTag="Stone",string model="",bool placeInScene=false,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateLocomotionGraph(Workspace,name,assetName,groundMaterialTag,model,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_lookdev_preset"),Description("Generate a linear-HDR time-of-day and weather lookdev preset (morning, noon, sunset, rainy) into Assets/Lookdev/ (never overwrites: a taken name gets a number) and apply it to the scene as standard components (sun, sky, fog, clouds, exposure, bloom) plus generated rain. Unknown presets are rejected.")]
    public AIGameEngine.Authoring.Dcc.DccAiLookdevResult DccGenerateLookdevPreset(string name,string assetName="GoldenSunset",string preset="sunset",bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateLookdevPreset(Workspace,name,assetName,preset,placeInScene,scenePath);

    [McpServerTool(Name="dcc_extract_inspiration_style"),Description("Extract the color list and style guide from a picture (a path or name inside the game, or a full path) and save Assets/Styles/<assetName>.style.json plus a game-ready .material.json. Outline and sound ranges cannot be read from a picture and keep common values. Without a picture the call is rejected and lists the game's pictures.")]
    public AIGameEngine.Authoring.Dcc.DccAiInspirationResult DccExtractInspirationStyle(string name,string imagePath="",string assetName="")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.ExtractInspirationStyle(Workspace,name,imagePath,assetName);

    [McpServerTool(Name="dcc_generate_ui_hud"),Description("ゲームの画面を見本から作り、シーンに置く。preset は title、action_hud、dialogue、inventory。画面（.cgeui）、見た目（.cgeuitheme）、操作音、字体、押したときの処理を書く C# を保存する。同じ名前があれば、番号を付けた別の名前にする。")]
    public AIGameEngine.Authoring.Dcc.DccAiUiHudResult DccGenerateUiHud(string name,string assetName="ActionHud",string preset="action_hud",bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateUiHud(Workspace,name,assetName,preset,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_character_look"),Description("Dress a rigged character: headgear and weapon GLBs, simulated cape and skirt (.cgecloth), hair, clothes color, and facial expressions (GameCharacters.CharacterExpression) into Assets/Characters/. outfit: Knight, Mage, Ranger. model: a GLB rigged by dcc_generate_character_rig; empty uses a sample body. placeInScene adds it to the character in the scene.")]
    public AIGameEngine.Authoring.Dcc.DccAiCharacterLookResult DccGenerateCharacterLook(string name,string assetName="HeroLook",string outfit="Knight",string model="",bool placeInScene=false,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateCharacterLook(Workspace,name,assetName,outfit,model,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_character_rig"),Description("Fit a 17-bone humanoid skeleton to an unrigged GLB (arms in A or T pose), write skin weights, save the rigged GLB into Assets/Characters/, and verify it by reading it back. sourceModel: Assets/.../name.glb; empty uses a sample body. heightMeters 0 keeps the size. facesBack: the model faces -Z in the GLB.")]
    public AIGameEngine.Authoring.Dcc.DccAiRigResult DccGenerateCharacterRig(string name,string assetName="Hero",string sourceModel="",float heightMeters=0f,bool facesBack=false,bool placeInScene=false,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateCharacterRig(Workspace,name,assetName,sourceModel,heightMeters,facesBack,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_game_feel"),Description("Generate a game-feel preset (heavy_slash, light_combo, boss_impact, explosion) with hitstop, camera shake, slow-motion, hit flash, camera lag, and impact WAV into Assets/Feel/, plus C# in Source/Feel/ so game code triggers it with one line: Feel.Send(NameFeel.Hit). Unknown presets are rejected.")]
    public AIGameEngine.Authoring.Dcc.DccAiGameFeelResult DccGenerateGameFeel(string name,string assetName="HeavySlash",string preset="heavy_slash")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateGameFeel(Workspace,name,assetName,preset);

    [McpServerTool(Name="dcc_generate_dungeon_layout"),Description("Generate connected rooms with walls, doors and colliders (theme: stone_dungeon, castle, village, temple; roomCount 2 to 8), check that the goal can be reached from the entrance, save an editable Assets/Worlds/<assetName>.dungeon.json and its GLB, and place it in the scene. Unknown themes and room counts are rejected. Never overwrites: a taken name gets a number.")]
    public AIGameEngine.Authoring.Dcc.DccAiDungeonResult DccGenerateDungeonLayout(string name,string assetName="StoneDungeon",string theme="stone_dungeon",int roomCount=4,bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateDungeonLayout(Workspace,name,assetName,theme,roomCount,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_adaptive_audio"),Description("Generate music that changes with the situation: three equally long looping WAV layers (base, battle, pinch) into Assets/Audio/, and Source/Audio/GameMusic.cs so the game switches them with Music.Mood=MusicMood.Battle. state: explore, combat, pinch. reverbSpace: field, forest, cave, cathedral. sourceMusic: optional Assets/Audio/<song>.music.json to build on. With placeInScene, the AudioSources and a ReverbZone are added to the scene.")]
    public AIGameEngine.Authoring.Dcc.DccAiAdaptiveAudioResult DccGenerateAdaptiveAudio(string name,string assetName="DynamicTheme",string state="combat",string reverbSpace="cave",int bpm=124,string sourceMusic="",bool placeInScene=false,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateAdaptiveAudio(Workspace,name,assetName,state,reverbSpace,bpm,sourceMusic,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_release_package"),Description("Run the pre-release audit from real measurements (latest profile and playtest records, asset references, style, WAV files, UI text sizes) and save it under Exports/Release, with a copy of the latest playtest screenshot if there is one. Anything without a measurement is reported as NotMeasured, never as passed. Titled key art and trailers are rendered in Studio.")]
    public AIGameEngine.Authoring.Dcc.DccAiReleaseResult DccGenerateReleasePackage(string name,int targetFps=60,string guideName="")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateReleasePackage(Workspace,name,targetFps,guideName);

    [McpServerTool(Name="dcc_generate_shader_graph"),Description("Generate a shader node graph (hologram, lava, water, toon): an editable .shadergraph.json, the .cgesurface it compiles to, and the .material.json the game reads, all in Assets/Materials/. Never overwrites: a taken name gets a number.")]
    public AIGameEngine.Authoring.Dcc.DccAiShaderGraphResult DccGenerateShaderGraph(string name,string assetName="HologramEnergy",string preset="hologram")
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateShaderGraph(Workspace,name,assetName,preset);

    [McpServerTool(Name="dcc_generate_post_process"),Description("Generate a screen look (cinematic, cyber, retro, warm), save its editable .postprocess.json, and optionally write it into the PostProcessVolume of a scene (added if the scene has none). Scanlines and color steps become a screen material.")]
    public AIGameEngine.Authoring.Dcc.DccAiPostProcessResult DccGeneratePostProcess(string name,string assetName="CinematicHdrPost",string preset="cinematic",bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GeneratePostProcess(Workspace,name,assetName,preset,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_localization"),Description("言葉の表（Assets/Text/名前.json）を作り、枠からはみ出す文を調べる。textsJson に {\"ja\":{\"start\":\"始める\"},\"en\":{\"start\":\"Start\"}} の形で文を渡す。渡さなければ見本を入れる。autoFixOverflow を true にすると、はみ出す文を短くし、元の文も残す。")]
    public AIGameEngine.Authoring.Dcc.DccAiLocalizationResult DccGenerateLocalization(string name,string assetName="GameStrings",bool autoFixOverflow=false,string? textsJson=null,bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateLocalization(Workspace,name,assetName,autoFixOverflow,textsJson,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_seamless_texture"),Description("Generate a seamless tiling texture (stone, wood, grass; 32 to 1024 pixels) with color, normal and roughness images and the .material.json that uses them in Assets/Textures/, or a UI frame (nineslice) with its .cgeuitheme in Assets/Ui/. Never overwrites: a taken name gets a number.")]
    public AIGameEngine.Authoring.Dcc.DccAiTextureStudioResult DccGenerateSeamlessTexture(string name,string assetName="StoneBrickTile",string preset="stone",int resolution=64)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateSeamlessTexture(Workspace,name,assetName,preset,resolution);

    [McpServerTool(Name="dcc_audit_asset_dependencies"),Description("Find which assets the game uses. Reads Scenes, Assets, the game's C# (paths and Assets.* members) and scripts, and sorts every asset into used, editing source, unknown or unused, with broken references. Read-only by default; repairBroken=true relinks references whose file name exists in exactly one other place (never C#) and keeps the old files in .aige-trash.")]
    public AIGameEngine.Authoring.Dcc.DccAiDependencyAuditResult DccAuditAssetDependencies(string name,bool repairBroken=false)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.AuditAssetDependencies(Workspace,name,repairBroken);

    [McpServerTool(Name="dcc_simulate_game_balance"),Description("Simulate 100 one-on-one fights with values read from the game's .cgeasset data (linked by name the first time, then kept in Assets/Data/<assetName>.balance.json). The result states its assumptions, and says so when only sample numbers were used. autoTune proposes enemy values; writeBack (needs autoTune) writes them into the linked .cgeasset files. difficulty (casual/standard/hardcore) fills values that are not linked.")]
    public AIGameEngine.Authoring.Dcc.DccAiBalanceResult DccSimulateGameBalance(string name,string assetName="",string difficulty="standard",int testLevel=5,bool autoTune=false,bool writeBack=false)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.SimulateGameBalance(Workspace,name,assetName,difficulty,testLevel,autoTune,writeBack);

    [McpServerTool(Name="dcc_generate_quest_graph"),Description("Generate a branching quest (preset: main_quest or branch_mystery) as an editable graph in Assets/Quests plus C# in Source that runs it in the game, and report unreachable nodes, dead ends, endless loops, and flags that nothing raises. placeInScene adds the quest object to a scene.")]
    public AIGameEngine.Authoring.Dcc.DccAiQuestGraphResult DccGenerateQuestGraph(string name,string assetName="AncientTempleQuest",string preset="main_quest",bool placeInScene=false,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateQuestGraph(Workspace,name,assetName,preset,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_boss_pattern"),Description("Generate a multi-phase boss (preset: dragon_knight or bullet_witch) as editable data in Assets/Ai plus C# in Source that runs it in the game, and check whether a running player can avoid each attack. autoMakeFair lengthens warnings or shrinks attacks that cannot be avoided. placeInScene adds the boss to a scene.")]
    public AIGameEngine.Authoring.Dcc.DccAiBossPatternResult DccGenerateBossPattern(string name,string assetName="DragonKnightBoss",string preset="dragon_knight",bool autoMakeFair=true,bool placeInScene=false,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateBossPattern(Workspace,name,assetName,preset,autoMakeFair,placeInScene,scenePath);

    [McpServerTool(Name="dcc_analyze_level_flow"),Description("Build the walkable surface from the static collision of a scene and check whether a character can walk from startName to goalName: route length, narrow spots, and places that cannot be reached. Empty startName means the first character; empty goalName means an object named like goal or exit. Jumps, drops, doors and moving platforms are not included.")]
    public AIGameEngine.Authoring.Dcc.DccAiLevelFlowResult DccAnalyzeLevelFlow(string name,string assetName="StageFlow",string startName="",string goalName="",string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.AnalyzeLevelFlow(Workspace,name,assetName,startName,goalName,scenePath);

    [McpServerTool(Name="dcc_generate_cinematic_camera"),Description("Generate a cinematic camera move (orbit, crane, dialogue, dolly) around subjectName as a playable sequence, and place the camera and its depth of field in a scene. Reports the measured framing and focus; occlusion and walls are not measured.")]
    public AIGameEngine.Authoring.Dcc.DccAiCinematicCameraResult DccGenerateCinematicCamera(string name,string assetName="HeroRevealOrbit",string preset="orbit",string subjectName="",bool placeInScene=true,string? scenePath=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateCinematicCamera(Workspace,name,assetName,preset,subjectName,placeInScene,scenePath);

    [McpServerTool(Name="dcc_generate_foliage"),Description("Generate a plant (preset: oak, pine, sakura, bush) as a colored GLB with a wind-sway material, and scatter it over the ground of a scene. season: Spring, Summer, Autumn, Winter, or empty for the preset. areaMeters is the side of the square to fill; 0 places a single plant.")]
    public AIGameEngine.Authoring.Dcc.DccAiFoliageResult DccGenerateFoliage(string name,string assetName="AncientOak",string preset="oak",bool placeInScene=true,string? scenePath=null,string season="",float? areaMeters=null)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.GenerateFoliage(Workspace,name,assetName,preset,placeInScene,scenePath,null,season,areaMeters);

    [McpServerTool(Name="dcc_audit_accessibility"),Description("ゲームの画面、見た目、操作の割り当てを読み、字の読みやすさ、字と押す場所の大きさ、色の見分け、点滅、キーボード・ゲームパッド・片手での操作を調べる。測れない物は「未測定」と返す。autoRemediate を true にすると、直せる物をゲームのファイルに書く。")]
    public AIGameEngine.Authoring.Dcc.DccAiAccessibilityResult DccAuditAccessibility(string name,bool autoRemediate=false)
        =>AIGameEngine.Authoring.Dcc.DccAiCommandService.AuditAccessibility(Workspace,name,autoRemediate);
}
