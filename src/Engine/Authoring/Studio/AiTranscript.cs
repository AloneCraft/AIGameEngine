using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace AIGameEngine.Editor;

/// <summary>会話の途中で起きたこと。</summary>
internal abstract record AiStep{
    internal sealed record Said(string Text):AiStep;
    internal sealed record Called(string Id,string Tool,string Arguments):AiStep;
    internal sealed record Answered(string Id,bool Ok,string Text):AiStep;
}

/// <summary>Codex と Claude Code が 1 行ずつ出す JSON を、同じ形の記録に直す。</summary>
internal sealed class AiTranscript(AiRunner Runner,Action<AiStep> Report){
    internal const string ServerName="aigameengine";
    private const string ClaudePrefix="mcp__"+ServerName+"__";
    private static readonly JsonSerializerOptions Plain=new(){Encoder=JavaScriptEncoder.Create(UnicodeRanges.All)};
    private readonly StringBuilder Message=new();

    internal AiUsage Usage{get;private set;}
    /// <summary>AI が最後まで進められなかった理由。</summary>
    internal string? Failure{get;private set;}
    internal string Text=>this.Message.ToString().Trim();

    internal void Read(string Line){
        if(!Line.StartsWith('{')){return;}
        using var Event=JsonDocument.Parse(Line);
        var Data=Event.RootElement;
        if(Runner==AiRunner.Codex){this.ReadCodex(Data);}else{this.ReadClaude(Data);}
    }

    private void Say(string? Text){
        if(string.IsNullOrWhiteSpace(Text)){return;}
        this.Message.AppendLine(Text.Trim());
        Report(new AiStep.Said(Text.Trim()));
    }

    private void ReadCodex(JsonElement Data){
        switch(TextOf(Data,"type")){
            case "item.started" when ItemOf(Data) is {} Item&&TextOf(Item,"type")=="mcp_tool_call":
                Report(new AiStep.Called(TextOf(Item,"id"),TextOf(Item,"tool"),Item.TryGetProperty("arguments",out var Given)?Readable(Given.GetRawText()):""));
                break;
            case "item.completed" when ItemOf(Data) is {} Item:
                if(TextOf(Item,"type")=="agent_message"){this.Say(TextOf(Item,"text"));}
                if(TextOf(Item,"type")=="mcp_tool_call"){
                    var Failed=Item.TryGetProperty("error",out var Error)&&Error.ValueKind==JsonValueKind.Object;
                    var Reply=Failed?TextOf(Error,"message"):Item.TryGetProperty("result",out var Result)&&Result.ValueKind==JsonValueKind.Object?ContentOf(Result):"";
                    Report(new AiStep.Answered(TextOf(Item,"id"),!Failed&&TextOf(Item,"status")!="failed",Reply));
                }
                break;
            case "turn.completed" when Data.TryGetProperty("usage",out var Used):
                this.Usage+=new AiUsage(NumberOf(Used,"input_tokens"),NumberOf(Used,"cached_input_tokens"),NumberOf(Used,"output_tokens"));
                break;
            case "turn.failed" when Data.TryGetProperty("error",out var Reason):
                this.Failure=TextOf(Reason,"message");
                break;
        }
    }

    private void ReadClaude(JsonElement Data){
        switch(TextOf(Data,"type")){
            case "assistant":
            case "user":
                if(!Data.TryGetProperty("message",out var Message)||!Message.TryGetProperty("content",out var Parts)||Parts.ValueKind!=JsonValueKind.Array){return;}
                foreach(var Part in Parts.EnumerateArray()){
                    switch(TextOf(Part,"type")){
                        case "text" when TextOf(Data,"type")=="assistant":
                            this.Say(TextOf(Part,"text"));
                            break;
                        case "tool_use":
                            var Tool=TextOf(Part,"name");
                            if(Tool.StartsWith(ClaudePrefix,StringComparison.Ordinal)){Tool=Tool[ClaudePrefix.Length..];}
                            Report(new AiStep.Called(TextOf(Part,"id"),Tool,Part.TryGetProperty("input",out var Input)?Readable(Input.GetRawText()):""));
                            break;
                        case "tool_result":
                            Report(new AiStep.Answered(TextOf(Part,"tool_use_id"),!(Part.TryGetProperty("is_error",out var Bad)&&Bad.ValueKind==JsonValueKind.True),ContentOf(Part)));
                            break;
                    }
                }
                break;
            case "result":
                if(Data.TryGetProperty("is_error",out var Failed)&&Failed.ValueKind==JsonValueKind.True){
                    this.Failure=TextOf(Data,"result") is {Length:>0} Reason?Reason:TextOf(Data,"subtype");
                }
                if(Data.TryGetProperty("usage",out var Used)){
                    var Reused=NumberOf(Used,"cache_read_input_tokens");
                    // Claude の入力の数は、再利用した分と、次に再利用するために残した分を含まない。
                    this.Usage+=new AiUsage(NumberOf(Used,"input_tokens")+NumberOf(Used,"cache_creation_input_tokens")+Reused,Reused,NumberOf(Used,"output_tokens"));
                }
                break;
        }
    }

    private static JsonElement? ItemOf(JsonElement Data)=>Data.TryGetProperty("item",out var Item)?Item:null;
    private static string TextOf(JsonElement Data,string Name)=>Data.ValueKind==JsonValueKind.Object&&Data.TryGetProperty(Name,out var Value)&&Value.ValueKind==JsonValueKind.String?Value.GetString()!:"";
    private static long NumberOf(JsonElement Data,string Name)=>Data.TryGetProperty(Name,out var Value)&&Value.ValueKind==JsonValueKind.Number?Value.GetInt64():0;

    /// <summary>道具の返事のうち、文字の部分。絵などは種類だけを書く。</summary>
    private static string ContentOf(JsonElement Reply){
        if(!Reply.TryGetProperty("content",out var Content)){return "";}
        if(Content.ValueKind==JsonValueKind.String){return Readable(Content.GetString()!);}
        if(Content.ValueKind!=JsonValueKind.Array){return "";}
        return string.Join('\n',Content.EnumerateArray().Select(static Part=>TextOf(Part,"type")=="text"?Readable(TextOf(Part,"text")):"（"+TextOf(Part,"type")+"）"));
    }

    /// <summary>JSON の \u3042 のような書き方を、読める文字に直す。</summary>
    internal static string Readable(string Text){
        if(!Text.Contains("\\u",StringComparison.Ordinal)){return Text;}
        try{
            using var Parsed=JsonDocument.Parse(Text);
            return JsonSerializer.Serialize(Parsed.RootElement,Plain);
        }catch(JsonException){return Text;}
    }
}
