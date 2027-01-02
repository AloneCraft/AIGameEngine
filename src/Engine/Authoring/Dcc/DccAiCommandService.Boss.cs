using static AIGameEngine.Contracts.UiText;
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
        if(Changed>0){Summary+=T($" · 避けられるように {Changed} か所の値を直しました",$" · fixed {Changed} values so attacks can be dodged",$" · se ajustaron {Changed} valores para poder esquivar",$" · 为了可以躲避，修改了 {Changed} 处数值",$" · 피할 수 있도록 값 {Changed}곳을 고쳤습니다");}
        return new(Saved.RelativePath,Name,Audit.PhaseCount,Audit.ActionCount,Audit.IsFair,Summary+PlacedText(PlaceInScene,PlacedScene)+DccAssetBridge.NoteText(Note));
    }
}
