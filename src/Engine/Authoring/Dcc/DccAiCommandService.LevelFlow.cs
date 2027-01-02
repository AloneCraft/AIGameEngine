using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring.Dcc;

/// <param name="Answer">Reached（着ける）、NotReached（着けない）、NoGoal（終点が決まっていない）。</param>
public sealed record DccAiLevelFlowResult(
    string RelativePath,
    string AssetName,
    DccFlowAnswer Answer,
    float? LengthMeters,
    int NarrowCount,
    int UnreachedCount,
    string Summary);

public static partial class DccAiCommandService{
    /// <summary>シーンの当たりから歩ける面を作り、始点から終点へ歩けるかを調べる。</summary>
    /// <param name="StartName">歩き始める物の名前。空なら、初めに見つかったキャラクター。</param>
    /// <param name="GoalName">終点の物の名前。空なら、名前にゴールや出口と付く物。なければ、行けない場所だけを調べる。</param>
    /// <param name="ScenePath">調べるシーン。空なら、主になるシーン。</param>
    /// <param name="SceneText">画面で開いている、まだ保存していないシーン。あれば、こちらを調べる。</param>
    public static DccAiLevelFlowResult AnalyzeLevelFlow(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="StageFlow",
        string StartName="",
        string GoalName="",
        string? ScenePath=null,
        string? SceneText=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        if(SceneText==null){
            var Files=Workspace.Inspect(GameName).Files;
            if(!string.IsNullOrWhiteSpace(ScenePath)&&!Files.Contains(ScenePath)){throw new InvalidOperationException(T($"シーン「{ScenePath}」が見つかりません。",$"Scene “{ScenePath}” was not found.",$"No se encuentra la escena «{ScenePath}».",$"找不到场景“{ScenePath}”。",$"씬 ‘{ScenePath}’을(를) 찾을 수 없습니다."));}
            if(string.IsNullOrWhiteSpace(ScenePath)){ScenePath=GameWorkspace.MainScene(Files);}
            if(ScenePath==null){throw new InvalidOperationException(T("調べるシーンがありません。","There is no scene to check.","No hay ninguna escena que revisar.","没有可检查的场景。","확인할 씬이 없습니다."));}
            SceneText=Workspace.Read(GameName,ScenePath).Text;
        }
        var Scene=DccSceneSolids.Read(SceneText,GameDir);
        var Recipe=DccLevelFlowRecipe.CreateDefault(DccRecipeFiles.FreeName(GameDir,DccLevelFlowRecipe.Folder,DccLevelFlowRecipe.Suffix,DccAssetBridge.SanitizeFileStem(AssetName,"stage_flow")));
        (Recipe.StartName,Recipe.GoalName)=(StartName,GoalName);
        Recipe.Guess(Scene);
        var Report=DccLevelFlowAnalyzer.Analyze(Recipe,Scene);
        var Saved=DccAssetBridge.SaveLevelFlowAsset(GameDir,Recipe,Report);
        return new(Saved.RelativePath,Recipe.Name,Report.Answer,Report.LengthMeters,Report.Narrows.Count,Report.Islands.Count(static Island=>!Island.IsRaised),string.Join(" · ",Report.Notes.Prepend(Report.Summary)));
    }
}
