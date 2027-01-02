using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring.Dcc;

public sealed record DccAiFoliageResult(
    string RelativePath,
    string ModelPath,
    string AssetName,
    int TriangleCount,
    int PlacedCount,
    float MaxWindSwayMeters,
    string Summary);

public static partial class DccAiCommandService{
    /// <param name="Preset">oak、pine、sakura、bush のどれか。</param>
    /// <param name="Season">Spring、Summer、Autumn、Winter のどれか。空なら見本の季節。</param>
    /// <param name="AreaMeters">並べる広さの 1 辺。0 なら 1 本。空なら見本の広さ。</param>
    public static DccAiFoliageResult GenerateFoliage(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="AncientOak",
        string Preset="oak",
        bool PlaceInScene=true,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null,
        string Season="",
        float? AreaMeters=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Name=DccRecipeFiles.FreeName(GameDir,DccFoliageRecipe.Folder,DccFoliageRecipe.Suffix,DccAssetBridge.SanitizeFileStem(AssetName,"foliage"));
        var Recipe=DccFoliageRecipe.CreatePreset(Preset,Name);
        if(!string.IsNullOrWhiteSpace(Season)){
            if(!Enum.TryParse<DccSeasonKind>(Season,true,out var Chosen)||!Enum.IsDefined(Chosen)){throw new ArgumentException(T($"季節「{Season}」はありません。Spring、Summer、Autumn、Winter のどれかを指定してください。",$"There is no season “{Season}”. Specify Spring, Summer, Autumn or Winter.",$"No existe la estación «{Season}». Indica Spring, Summer, Autumn o Winter.",$"没有季节“{Season}”。请指定 Spring、Summer、Autumn、Winter 之一。",$"‘{Season}’ 계절은 없습니다. Spring, Summer, Autumn, Winter 중 하나를 지정하세요."),nameof(Season));}
            Recipe.Season=Chosen;
        }
        if(AreaMeters is {} Area){
            if(!float.IsFinite(Area)||Area<0f){throw new ArgumentOutOfRangeException(nameof(AreaMeters),T("広さは 0 以上にしてください。","Area must be 0 or more.","La superficie debe ser 0 o más.","面积请设为 0 以上。","넓이는 0 이상으로 하세요."));}
            Recipe.AreaMeters=Area;
        }
        var Model=DccFoliageGenerator.Generate(Recipe);
        var Saved=DccAssetBridge.SaveFoliageAsset(GameDir,Recipe);
        var Summary=Model.Summary;
        var Count=0;
        string? PlacedScene=null;
        if(PlaceInScene){
            DccFoliageScatterResult? Scattered=null;
            PlacedScene=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccFoliageScene.Place(Doc,Recipe,GameDir,out Scattered),OpenScene);
            if(PlacedScene!=null&&Scattered!=null){
                Count=Scattered.Spots.Count;
                Summary+=" · "+DccFoliageScene.Describe(Scattered);
            }
        }
        return new(Saved.RelativePath,DccFoliageFiles.Of(Recipe).Model,Name,Model.TriangleCount,Count,Model.MaxWindSwayMeters,Summary+PlacedText(PlaceInScene,PlacedScene));
    }
}
