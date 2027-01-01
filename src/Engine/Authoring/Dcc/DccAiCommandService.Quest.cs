namespace AIGameEngine.Authoring.Dcc;

public sealed record DccAiQuestGraphResult(
    string RelativePath,
    string AssetName,
    int NodeCount,
    int ReachableEndingCount,
    bool Passed,
    string Summary);

public static partial class DccAiCommandService{
    /// <param name="Preset">main_quest か branch_mystery。</param>
    public static DccAiQuestGraphResult GenerateQuestGraph(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="AncientTempleQuest",
        string Preset="main_quest",
        bool PlaceInScene=false,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Name=DccRecipeFiles.FreeName(GameDir,DccQuestGraphRecipe.Folder,DccQuestGraphRecipe.Suffix,DccAssetBridge.SanitizeFileStem(AssetName,"main_quest"));
        var Recipe=DccQuestGraphRecipe.CreatePreset(Preset,Name);
        var Audit=DccQuestGraphAnalyzer.Audit(Recipe);
        var Saved=DccAssetBridge.SaveQuestGraphAsset(GameDir,Recipe);
        var Note="";
        string? PlacedScene=null;
        if(PlaceInScene){PlacedScene=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccQuestScene.Place(Doc,Recipe,GameDir,out Note,Workspace.EngineRoot),OpenScene);}
        return new(Saved.RelativePath,Name,Audit.NodeCount,Audit.ReachableEndingCount,Audit.Passed,Audit.Summary+PlacedText(PlaceInScene,PlacedScene)+DccAssetBridge.NoteText(Note));
    }
}
