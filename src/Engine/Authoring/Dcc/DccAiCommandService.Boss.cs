namespace AIGameEngine.Authoring.Dcc;

public sealed record DccAiBossPatternResult(
    string RelativePath,
    string AssetName,
    int PhaseCount,
    int ActionCount,
    bool IsFair,
    string Summary);

public static partial class DccAiCommandService{
    /// <param name="Preset">dragon_knight か bullet_witch。</param>
    /// <param name="AutoMakeFair">走って避けられない技があれば、避けられる値に直す。</param>
    public static DccAiBossPatternResult GenerateBossPattern(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="DragonKnightBoss",
        string Preset="dragon_knight",
        bool AutoMakeFair=true,
        bool PlaceInScene=false,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Name=DccRecipeFiles.FreeName(GameDir,DccBossPatternRecipe.Folder,DccBossPatternRecipe.Suffix,DccAssetBridge.SanitizeFileStem(AssetName,"boss_pattern"));
        var Recipe=DccBossPatternRecipe.CreatePreset(Preset,Name);
        var Changed=0;
        if(AutoMakeFair){Changed=DccBossPatternEngine.AutoMakeFair(Recipe);}
        var Audit=DccBossPatternEngine.AuditFairness(Recipe);
        var Saved=DccAssetBridge.SaveBossPatternAsset(GameDir,Recipe);
        var Note="";
        string? PlacedScene=null;
        if(PlaceInScene){PlacedScene=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccBossScene.Place(Doc,Recipe,GameDir,out Note),OpenScene);}
        var Summary=Audit.Summary;
        if(Changed>0){Summary+=$" · 避けられるように {Changed} か所の値を直しました";}
        return new(Saved.RelativePath,Name,Audit.PhaseCount,Audit.ActionCount,Audit.IsFair,Summary+PlacedText(PlaceInScene,PlacedScene)+DccAssetBridge.NoteText(Note));
    }
}
