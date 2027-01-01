using System.ComponentModel;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AIGameEngine.Mcp;

/// <summary>この MCP サーバーを起動した Studio への受け口。</summary>
internal sealed class StudioLink(string Pipe){
    private const string Key="--studio-pipe";
    private readonly SemaphoreSlim Turn=new(1);
    private bool Prepared;

    internal static StudioLink? Parse(string[] Args){
        var Index=Array.IndexOf(Args,Key);
        return Index<0?null:new(Args.ElementAtOrDefault(Index+1)??throw new ArgumentException(Key));
    }

    /// <summary>Studio に 1 つ頼み、返事を待つ。Studio が断ったときは、その理由を投げる。</summary>
    internal async Task<string> Ask(CancellationToken Token,params string[] Args){
        await this.Turn.WaitAsync(Token);
        try{return await this.Exchange(Args,Token);}
        finally{this.Turn.Release();}
    }

    private async Task<string> Exchange(string[] Args,CancellationToken Token){
        await using var Stream=new NamedPipeClientStream(".",Pipe,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        await Stream.ConnectAsync(TimeSpan.FromSeconds(10),Token);
        await Stream.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Args)+"\n"),Token);
        using var Reader=new StreamReader(Stream,Encoding.UTF8);
        using var Reply=JsonDocument.Parse(await Reader.ReadLineAsync(Token)??throw new IOException("Studio から返事がありません。"));
        var Text=Reply.RootElement.GetProperty("text").GetString()??"";
        return Reply.RootElement.GetProperty("ok").GetBoolean()?Text:throw new InvalidOperationException(Text);
    }

    /// <summary>
    /// ゲームの道具を初めて使うときに、作業コピーを作ってもらう。素材を写すのに時間がかかるので、視点を動かすだけの依頼では作らない。
    /// </summary>
    internal static McpRequestHandler<CallToolRequestParams,CallToolResult> PrepareCopy(McpRequestHandler<CallToolRequestParams,CallToolResult> Next)=>async (Request,Token)=>{
        if(Request.Params?.Name.StartsWith(StudioTools.Prefix,StringComparison.Ordinal)==true){return await Next(Request,Token);}
        var Note=await Request.Services!.GetRequiredService<StudioLink>().Prepare(Token);
        var Result=await Next(Request,Token);
        if(Note.Length>0){Result.Content=[..Result.Content,new TextContentBlock{Text=Note}];}
        return Result;
    };

    private async Task<string> Prepare(CancellationToken Token){
        await this.Turn.WaitAsync(Token);
        try{
            if(this.Prepared){return "";}
            var Note=await this.Exchange([StudioTools.PrepareCommand],Token);
            this.Prepared=true;
            return Note;
        }finally{this.Turn.Release();}
    }
}

/// <summary>作者が見ている Studio の画面を動かす道具。ゲームのファイルは変えない。</summary>
[McpServerToolType]
internal sealed class StudioTools(StudioLink Studio){
    internal const string Prefix="studio_",PrepareCommand="prepare",ViewCommand="view",MoveCommand="move",PlaceCommand="place",SelectCommand="select";

    private static string Number(float Value)=>Value.ToString("R",System.Globalization.CultureInfo.InvariantCulture);

    [McpServerTool(Name="studio_get_view",ReadOnly=true),Description("Read the Studio editor camera the author is looking through now: position in meters (R right, U up, F forward in world axes), yaw and pitch in degrees, the open scene and the selected node.")]
    public Task<string> GetView(CancellationToken token)=>Studio.Ask(token,ViewCommand);

    [McpServerTool(Name="studio_move_view"),Description("Move or turn the Studio editor camera relative to where it is now, and return the new view. Takes effect on the author's screen at once. Changes no file and not the game's own camera. Example: move the view 1 m up = {up:1}.")]
    public Task<string> MoveView(CancellationToken token,
        [Description("Meters to the camera's right; negative is left.")]float right=0,
        [Description("Meters straight up in the world; negative is down.")]float up=0,
        [Description("Meters ahead along the ground; negative is back.")]float forward=0,
        [Description("Degrees to turn right; negative is left.")]float turnRight=0,
        [Description("Degrees to look up; negative is down.")]float turnUp=0)
        =>Studio.Ask(token,MoveCommand,Number(right),Number(up),Number(forward),Number(turnRight),Number(turnUp));

    [McpServerTool(Name="studio_place_view"),Description("Put the Studio editor camera at a world position and point it at a world target (meters, R right, U up, F forward). Changes no file and not the game's own camera.")]
    public Task<string> PlaceView(float r,float u,float f,float targetR,float targetU,float targetF,CancellationToken token)
        =>Studio.Ask(token,PlaceCommand,Number(r),Number(u),Number(f),Number(targetR),Number(targetU),Number(targetF));

    [McpServerTool(Name="studio_select_node"),Description("Select a node of the open scene in Studio by its stable ID (see scene_outline), and optionally move the editor camera so that it fills the view.")]
    public Task<string> SelectNode(string id,CancellationToken token,bool focus=true)=>Studio.Ask(token,SelectCommand,id,focus?"true":"false");
}
