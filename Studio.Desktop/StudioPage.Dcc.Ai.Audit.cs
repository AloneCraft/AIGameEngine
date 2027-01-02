using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>文で頼まれた検査と最適化。対象は文の中の名前から探し、なければゲームにある物を答える。</summary>
public sealed partial class StudioPage{
    private string StyleNameIn(string Request)=>DccAiRequestText.RecipeName(this.CurrentGameDirectory(),DccStyleRecipe.Folder,DccStyleRecipe.Suffix,Request);

    private DccAiInspirationResult ExtractStyleByAi(string GameName,string Request)=>
        DccAiCommandService.ExtractInspirationStyle(this.Workspace,GameName,DccAiCommandService.FindAssetInText(this.CurrentGameDirectory(),Request,DccPicture.Extensions));

    private DccAiReleaseResult AuditReleaseByAi(string GameName,string Request)=>
        DccAiCommandService.GenerateReleasePackage(this.Workspace,GameName,DccAiRequestText.TargetFps(Request),this.StyleNameIn(Request));

    /// <summary>はっきり直すように頼まれたときだけ、切れた参照を直す。</summary>
    private string AuditAssetsByAi(string GameName,string Request){
        var Repair=DccAiRequestText.AsksRepair(Request);
        if(Repair){this.SavePending();}
        var Result=DccAiCommandService.AuditAssetDependencies(this.Workspace,GameName,Repair);
        if(Result.RepairedCount==0){return Result.Summary;}
        this.AfterAssetTidy(T("AI: 切れた参照をつなぎ直した","AI: relinked broken references","IA: referencias rotas reenlazadas","AI: 重新连接了断开的引用","AI: 끊어진 참조를 다시 연결함"),[..DccAssetTrash.List(this.CurrentGameDirectory())[0].Files.Select(static Item=>Item.Path)]);
        return Result.Summary;
    }

    private DccAiBalanceResult SimulateBalanceByAi(string GameName,string Request,string Difficulty){
        var WriteBack=DccAiRequestText.AsksWriteBack(Request);
        if(WriteBack){this.SavePending();}
        var Result=DccAiCommandService.SimulateGameBalance(this.Workspace,GameName,
            DccAiRequestText.RecipeName(this.CurrentGameDirectory(),DccBalanceRecipe.Folder,DccBalanceRecipe.Suffix,Request),Difficulty,AutoTune:WriteBack||DccAiRequestText.AsksTune(Request),WriteBack:WriteBack);
        if(Result.WroteBack&&this.Current is {} Shown&&Result.Changes.Any(Change=>Change.Source.StartsWith(Shown.Path+"#",StringComparison.OrdinalIgnoreCase))){this.Display(this.Workspace.Read(GameName,Shown.Path));}
        return Result;
    }

    private DccAiOptimizeResult OptimizeModelByAi(string GameName,string Request)=>
        DccAiCommandService.OptimizeModel(this.Workspace,GameName,DccAiCommandService.FindAssetInText(this.CurrentGameDirectory(),Request,".glb"),DccAiRequestText.Ratio(Request),
            ReplaceInScene:DccAiRequestText.AsksSwap(Request),OpenScene:this.OpenSceneFor(T("軽くしたモデル","Lightened model","Modelo aligerado","减面后的模型","가볍게 만든 모델")));
}
