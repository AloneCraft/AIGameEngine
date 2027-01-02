using System.ComponentModel;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static AIGameEngine.Contracts.UiText;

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
        using var Reply=JsonDocument.Parse(await Reader.ReadLineAsync(Token)??throw new IOException(T("Studio から返事がありません。","No reply from Studio.","Studio no responde.","Studio 没有回应。","Studio에서 응답이 없습니다.")));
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
    internal const string Prefix="studio_",PrepareCommand="prepare",ViewCommand="view",MoveCommand="move",PlaceCommand="place",SelectCommand="select",
        ListCommand="list",LookCommand="look",DoCommand="do",ClickCommand="click",SetCommand="set",DrawCommand="draw",GuideCommand="guide",MissingCommand="missing";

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

    [McpServerTool(Name="studio_list_actions",ReadOnly=true),Description("List what can be operated in Studio now: every named action (menus, tools, panes) and every button, field, choice and row on the screen with its value. Filter with words to keep it short. Call again after opening a pane or menu, because the screen changes.")]
    public Task<string> ListActions(CancellationToken token,[Description("Words that must appear in the name, separated by spaces. Empty lists everything.")]string words="")=>Studio.Ask(token,ListCommand,words);

    [McpServerTool(Name="studio_look",ReadOnly=true),Description("Take a picture of the Studio window to see what the author sees. Costs many tokens; use it only when names and values are not enough.")]
    public async Task<ImageContentBlock> Look(CancellationToken token){
        var Name=await Studio.Ask(token,LookCommand);
        try{return ImageContentBlock.FromBytes(await File.ReadAllBytesAsync(Name,token),"image/png");}
        finally{File.Delete(Name);}
    }

    [McpServerTool(Name="studio_run_action"),Description("Run a named action from studio_list_actions on the author's Studio, for example undo, save, run the game, open a pane or a tool. Waits for it and returns the status line. Studio asks the author first when it may not be undoable. This works on the real game, not the work copy.")]
    public Task<string> RunAction([Description("The exact action name.")]string action,CancellationToken token)=>Studio.Ask(token,DoCommand,action);

    [McpServerTool(Name="studio_click"),Description("Press a button or select a row on the author's Studio screen. Studio asks the author first when it may not be undoable. This works on the real game, not the work copy.")]
    public Task<string> Click([Description("The exact control name, or #number from the latest studio_list_actions.")]string control,CancellationToken token)=>Studio.Ask(token,ClickCommand,control);

    [McpServerTool(Name="studio_set_value"),Description("Put a value into a field, number, choice or toggle on the author's Studio screen. This works on the real game, not the work copy.")]
    public Task<string> SetValue([Description("The exact control name, or #number from the latest studio_list_actions.")]string control,[Description("The new value as text; true or false for a toggle.")]string value,CancellationToken token)=>Studio.Ask(token,SetCommand,control,value);

    [McpServerTool(Name="studio_draw_map"),Description("Drag the current tool of the open map editor from one cell to another (the same cell twice is a click). Open it first with the action 地図を編集.")]
    public Task<string> DrawMap(int x,int y,int toX,int toY,CancellationToken token)
        =>Studio.Ask(token,[DrawCommand,..new[]{x,y,toX,toY}.Select(static At=>At.ToString(System.Globalization.CultureInfo.InvariantCulture))]);

    internal sealed record GuideStep(
        [property:Description("The exact action or control name to point at, from studio_list_actions. Empty only when the step is not a press, such as dragging in the 3D view. Never name a menu or button that the list did not show.")]string action,
        [property:Description("What to do, in the author's words, one short sentence.")]string say);

    [McpServerTool(Name="studio_guide"),Description("Teach the author how to do it with their own mouse. After your reply ends, Studio points at each control in turn and goes on when the author uses it; it finds the menu that holds an action by itself, so do not add steps for opening menus. Use this when the author asks how to do something. Look up the names with studio_list_actions first. Give all steps in one call; a new call replaces the earlier one.")]
    public Task<string> Guide([Description("Short title of what the author will learn.")]string title,GuideStep[] steps,CancellationToken token)
        =>Studio.Ask(token,[GuideCommand,title,..steps.SelectMany(static Step=>new[]{Step.action??"",Step.say??""})]);

    [McpServerTool(Name="studio_report_missing"),Description("Record a request that no tool could do, so that the missing operation can be added later. Call it whenever you have to answer that something cannot be done.")]
    public Task<string> ReportMissing([Description("What the author asked for.")]string request,[Description("Which operation is missing or why it failed.")]string reason,CancellationToken token)=>Studio.Ask(token,MissingCommand,request,reason);
}
