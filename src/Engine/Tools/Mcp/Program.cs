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
}
