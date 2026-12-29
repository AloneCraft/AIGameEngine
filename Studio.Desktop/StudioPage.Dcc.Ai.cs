using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Studio;

/// <summary>
/// Studio 右パネル AI チャットからの DCC 自然言語／<c>/dcc</c> コマンド実行ブリッジ。
/// <see cref="DccAiCommandService"/> を MCP と共有し、生成・検証・保存・シーン配置まで即座に反映する。
/// </summary>
public sealed partial class StudioPage{
    private bool TryHandleDccAiPrompt(string Request){
        var Parsed=DccAiCommandService.TryParseNaturalCommand(Request);
        if(Parsed==null){return false;}
        if(this.Game is not { } GameName){
            this.Status.Text="DCC AI 操作を行うには先にゲームを開いてください";
            return true;
        }

        string Reply;
        try{
            switch(Parsed.Kind){
                case DccAiCommandKind.Geometry:{
                    var ScenePath=this.OpenScenePath??this.LibraryFiles.FirstOrDefault(IsScenePath);
                    var Result=DccAiCommandService.GenerateGeometry(
                        this.Workspace,GameName,Parsed.AssetName,Parsed.Variant,
                        Scale:1.0f,Blend:0.22f,PlaceInScene:Parsed.PlaceInScene,ScenePath:ScenePath);
                    this.RefreshFilesIfOpen();
                    if(Result.ScenePath!=null&&Result.PlacedNodeId!=null){
                        var UpdatedDoc=this.Workspace.Read(GameName,Result.ScenePath);
                        if(this.Current?.Path==Result.ScenePath){
                            this.Display(UpdatedDoc);
                        }
                        this.RefreshSceneViewport(UpdatedDoc,Reload:true);
                    }
                    Reply=Result.Summary;
                    break;
                }
                case DccAiCommandKind.Material:{
                    var (R,G,B)=DccAiCommandService.ParseHexColor(Parsed.ColorHex);
                    var IsMetal=string.Equals(Parsed.Variant,"Metal",StringComparison.OrdinalIgnoreCase);
                    var Result=DccAiCommandService.GenerateMaterial(
                        this.Workspace,GameName,Parsed.AssetName,
                        Red:R/255f,Green:G/255f,Blue:B/255f,
                        Roughness:IsMetal?0.25f:0.68f,Metallic:IsMetal?0.90f:0.05f,
                        PhysicsTag:IsMetal?"Metal":"Stone",AudioTag:IsMetal?"Metal":"Stone");
                    this.RefreshFilesIfOpen();
                    Reply=Result.Summary;
                    break;
                }
                case DccAiCommandKind.Sprite:{
                    var Result=DccAiCommandService.GenerateSprite(
                        this.Workspace,GameName,Parsed.AssetName,Parsed.Variant,Parsed.ColorHex??"#9A6CFF",Size:16);
                    this.RefreshFilesIfOpen();
                    Reply=Result.Summary;
                    break;
                }
                case DccAiCommandKind.Music:{
                    var Bpm=Parsed.NumberValue>0?Parsed.NumberValue:120;
                    var Result=DccAiCommandService.GenerateMusic(
                        this.Workspace,GameName,Parsed.AssetName,Bpm,Parsed.Variant,Seconds:2.0f);
                    this.RefreshFilesIfOpen();
                    Reply=Result.Summary;
                    break;
                }
                case DccAiCommandKind.TimelineExport:{
                    var Result=DccAiCommandService.ExportTimelineSequence(
                        this.Workspace,GameName,Parsed.AssetName,LengthTicks:90,Fps:15,RenderMode:Parsed.Variant);
                    this.RefreshFilesIfOpen();
                    this.SetCenter(Center.Timeline);
                    this.TimelineSummary.Text=Result.Summary;
                    Reply=Result.Summary;
                    break;
                }
                case DccAiCommandKind.StyleAudit:{
                    var Result=DccAiCommandService.AuditStyle(Parsed.AssetName,Parsed.Variant);
                    Reply=Result.Summary;
                    break;
                }
                case DccAiCommandKind.OptimizeReport:{
                    var Result=DccAiCommandService.OptimizeGeometryReport(Parsed.Variant);
                    Reply=Result.Summary;
                    break;
                }
                default:
                    return false;
            }
            var PromptId=this.NextAiPromptHistoryId();
            this.RecordDccHistory("AI",$"AI: {Parsed.Kind} ({Parsed.AssetName})","AI",
                new Dictionary<string,string>{["Kind"]=Parsed.Kind.ToString(),["AssetName"]=Parsed.AssetName,["Prompt"]=Request},
                AiPromptId:PromptId);
            this.History.Text+=$"あなた　{Request}\n\nAI（DCC）　{Reply}\n\n";
            this.Prompt.Text="";
            this.Status.Text=Reply;
            this.Feedback("saved",this.StatusPanel);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.History.Text+=$"あなた　{Request}\n\nAI（DCC エラー）　{Error.Message}\n\n";
            this.ShowError(Error);
        }
        return true;
    }
}
