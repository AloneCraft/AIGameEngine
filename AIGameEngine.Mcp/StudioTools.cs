using System.ComponentModel;
using System.Diagnostics;
using AIGameEngine.Authoring;
using ModelContextProtocol.Server;
namespace AIGameEngine.Mcp;
[McpServerToolType]
internal sealed class StudioTools(GameWorkspace Workspace,WorkspaceOptions Options,StudioLauncher Launcher){
    [McpServerTool(Name="studio_open"),Description("Connect to Studio for this game, or launch Studio and open the game. Returns the open scene and its live revision.")]
    public Task<StudioScene>Open(string name,CancellationToken cancellationToken)=>
        Launcher.OpenAsync(Workspace,Options,name,cancellationToken);
    [McpServerTool(Name="studio_inspect_scene"),Description("Read the currently open scene, hierarchy, selection and live revision from Studio, including unsaved edits.")]
    public Task<StudioScene>Inspect(string name,CancellationToken cancellationToken)=>
        this.Send(name,new("inspect"),cancellationToken);
    [McpServerTool(Name="studio_propose_scene"),Description("Show a scene batch edit for human review in Studio. Returns the unchanged live scene immediately. After review, inspect Studio again; approval creates a draft that the human can save or undo.")]
    public Task<StudioScene>Propose(string name,string revision,SceneEditOperation[]edits,CancellationToken cancellationToken)=>
        this.Send(name,new("propose",revision,edits),cancellationToken);
    [McpServerTool(Name="studio_edit_scene"),Description("Atomically edit the open scene without saving it. Each edit kind is create, duplicate, delete, reparent, add_component, remove_component or set_member. Supply the latest live revision.")]
    public Task<StudioScene>Edit(string name,string revision,SceneEditOperation[]edits,CancellationToken cancellationToken)=>
        this.Send(name,new("apply",revision,edits),cancellationToken);
    [McpServerTool(Name="studio_undo_scene"),Description("Undo the latest batch edit in the open Studio scene. Supply the latest live revision.")]
    public Task<StudioScene>Undo(string name,string revision,CancellationToken cancellationToken)=>
        this.Send(name,new("undo",revision),cancellationToken);
    [McpServerTool(Name="studio_save_scene"),Description("Explicitly save the open Studio scene, including pending edits. Supply the latest live revision.")]
    public Task<StudioScene>Save(string name,string revision,CancellationToken cancellationToken)=>
        this.Send(name,new("save",revision),cancellationToken);
    private Task<StudioScene>Send(string Name,StudioRequest Request,CancellationToken Token)=>
        StudioLauncher.SendAsync(Workspace.GameDirectory(Name),Request,3000,Token);
}
internal sealed record StudioLauncher(string?AssemblyPath){
    internal static StudioLauncher Parse(string[]Arguments){
        var Index=Array.IndexOf(Arguments,"--studio");
        if(Index<0){return new((string?)null);}
        return new(Path.GetFullPath(Arguments.ElementAtOrDefault(Index+1)??throw new ArgumentException("--studio")));
    }
    internal async Task<StudioScene>OpenAsync(GameWorkspace Workspace,WorkspaceOptions Options,string Name,CancellationToken Token){
        _=Workspace.GameDirectory(Name);
        StringComparison Comparison;
        if(OperatingSystem.IsWindows()){
            Comparison=StringComparison.OrdinalIgnoreCase;
        }else{
            Comparison=StringComparison.Ordinal;
        }
        Name=Workspace.Games().FirstOrDefault(Game=>Game.Equals(Name,Comparison))
            ??throw new DirectoryNotFoundException($"ゲーム {Name} が見つかりません。");
        var Directory=Workspace.GameDirectory(Name);
        try{
            return await SendAsync(Directory,new("inspect"),750,Token);
        }catch(TimeoutException){
            // Hold a launch lock across simultaneous MCP server processes for this game.
        }
        var StateDirectory=System.IO.Directory.CreateDirectory(Path.Combine(Directory,".cge")).FullName;
        using var LaunchLock=new FileStream(Path.Combine(StateDirectory,"studio-launch.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
        try{
            return await SendAsync(Directory,new("inspect"),750,Token);
        }catch(TimeoutException){
        }
        var Assembly=this.AssemblyPath??FindStudio(Options.Engine);
        var Start=new ProcessStartInfo("dotnet"){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(Assembly)!,
            CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var Argument in new[]{Assembly,"--engine",Options.Engine,"--games",Options.Games,"--game",Name}){
            Start.ArgumentList.Add(Argument);
        }
        if(Options.Assets is{}Assets){
            Start.ArgumentList.Add("--assets");
            Start.ArgumentList.Add(Assets);
        }
        var Process=System.Diagnostics.Process.Start(Start)??throw new IOException("Studio を起動できません。");
        _=DrainStudioStreams(Process);
        return await SendAsync(Directory,new("inspect"),15000,Token);
    }
    private static async Task DrainStudioStreams(Process Studio){
        // Keep these streams open for Studio's lifetime and reserve MCP stdout for protocol traffic.
        using(Studio){
            try{
                await Task.WhenAll(Studio.StandardOutput.BaseStream.CopyToAsync(Stream.Null),
                    Studio.StandardError.BaseStream.CopyToAsync(Stream.Null));
            }catch(IOException){
                // An exiting Studio may close either stream before the last read.
            }
        }
    }
    internal static async Task<StudioScene>SendAsync(string Directory,StudioRequest Request,int ConnectMilliseconds,CancellationToken Token){
        using var Timeout=CancellationTokenSource.CreateLinkedTokenSource(Token);
        Timeout.CancelAfter(TimeSpan.FromMilliseconds(ConnectMilliseconds)+TimeSpan.FromSeconds(20));
        var Response=await StudioConnection.SendAsync(Directory,Request,ConnectMilliseconds,Timeout.Token);
        return Response.Scene??throw new InvalidOperationException(Response.Error??"Studio がシーンを返しませんでした。");
    }
    private static string FindStudio(string Engine){
        foreach(var Configuration in new[]{"Release","Debug"}){
            var Candidate=Path.Combine(Engine,"AIGameEngine.Studio","bin",Configuration,"net10.0-desktop","AIGameEngine.Studio.dll");
            if(File.Exists(Candidate)){return Candidate;}
        }
        throw new FileNotFoundException("Studio をビルドするか、MCP サーバーの --studio に AIGameEngine.Studio.dll を指定してください。");
    }
}
