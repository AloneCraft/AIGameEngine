using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring.Dcc;

/// <param name="Measured">測れた素材の数。</param>
/// <param name="NotMeasured">測れなかった素材の数。</param>
/// <param name="OutOfRange">基準から外れた素材と、外れた所。</param>
public sealed record DccAiStyleAuditResult(
    string GuideName,
    int Measured,
    int NotMeasured,
    IReadOnlyList<DccStyleSurveyItem> OutOfRange,
    string Summary);

public sealed record DccAiInspirationResult(
    string StyleRelativePath,
    string MaterialRelativePath,
    string AssetName,
    string SourceImage,
    IReadOnlyList<string> PaletteHexes,
    string SuggestedBgmMood,
    int SuggestedBgmBpm,
    string Summary);

public static partial class DccAiCommandService{
    /// <summary>ゲームの絵、材質、モデル、音を測り、世界観の基準と比べる。素材は変えない。</summary>
    /// <param name="GuideName">保存した基準の名前。空なら、保存した基準が 1 つだけならそれを、なければよくある範囲を使う。</param>
    public static DccAiStyleAuditResult AuditStyle(GameWorkspace Workspace,string GameName,string GuideName=""){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDirectory=Workspace.GameDirectory(GameName);
        var (Guide,Note)=ChooseGuide(GameDirectory,GuideName);
        var Report=DccStyleSurvey.Scan(GameDirectory,Guide);
        DccStyleSurveyItem[] Out=[..Report.Items.Where(static Item=>Item.State==DccStyleState.OutOfRange)];
        var Summary=Note+Report.Summary;
        if(Out.Length>0){Summary+=T("外れ: ","Out of range: ","Fuera de rango: ","超出范围: ","벗어남: ")+string.Join(T("、",", ",", ","、",", "),Out.Take(5).Select(static Item=>$"{Item.RelativePath}（{Item.Notes[0]}）"))+(Out.Length>5?T(" ほか"," and more"," y más"," 等"," 외"):"");}
        var Missing=Report.Count(DccStyleState.NotMeasured);
        return new(Guide.Name,Report.Items.Count-Missing,Missing,Out,Summary);
    }

    private static (DccStyleGuide Guide,string Note) ChooseGuide(string GameDirectory,string GuideName){
        var Saved=DccRecipeFiles.List(GameDirectory,DccStyleRecipe.Folder,DccStyleRecipe.Suffix);
        if(!string.IsNullOrWhiteSpace(GuideName)){
            var Chosen=Saved.FirstOrDefault(Entry=>Entry.Name.Equals(GuideName.Trim(),StringComparison.OrdinalIgnoreCase))
                ??throw new InvalidOperationException(T($"世界観の基準「{GuideName}」がありません。保存してある基準: {Listed(Saved)}。",$"There is no style guide “{GuideName}”. Saved guides: {Listed(Saved)}.",$"No existe la guía de estilo «{GuideName}». Guías guardadas: {Listed(Saved)}.",$"没有世界观基准“{GuideName}”。已保存的基准: {Listed(Saved)}。",$"세계관 기준 ‘{GuideName}’이(가) 없습니다. 저장된 기준: {Listed(Saved)}."));
            return (DccStyleRecipe.ReadJson(File.ReadAllText(Chosen.FullPath)).Guide,"");
        }
        if(Saved.Count==1){return (DccStyleRecipe.ReadJson(File.ReadAllText(Saved[0].FullPath)).Guide,"");}
        if(Saved.Count==0){return (DccStyleGuide.Common,T("このゲームの基準がまだないので、よくある範囲と比べました。","This game has no guide yet, so it was compared with common ranges. ","Este juego aún no tiene guía; se comparó con rangos habituales. ","本游戏尚无基准，因此与常见范围进行了比较。","이 게임의 기준이 아직 없어 일반적인 범위와 비교했습니다. "));}
        throw new InvalidOperationException(T($"世界観の基準が {Saved.Count} 個あります。どれと比べるか、名前を指定してください: {Listed(Saved)}。",$"There are {Saved.Count} style guides. Specify which to compare with by name: {Listed(Saved)}.",$"Hay {Saved.Count} guías de estilo. Indica por nombre con cuál comparar: {Listed(Saved)}.",$"有 {Saved.Count} 个世界观基准。请指定用哪个比较: {Listed(Saved)}。",$"세계관 기준이 {Saved.Count}개 있습니다. 비교할 이름을 지정하세요: {Listed(Saved)}."));
    }

    private static string Listed(IReadOnlyList<DccRecipeFile> Files){
        if(Files.Count==0){return T("なし","none","ninguna","无","없음");}
        return string.Join("、",Files.Select(static Entry=>Entry.Name));
    }

    /// <summary>絵から色を取り出し、世界観の基準と材質を保存する。</summary>
    /// <param name="ImagePath">ゲームの中の絵の場所か名前。ゲームの外の絵は、フルパスで指定する。</param>
    public static DccAiInspirationResult ExtractInspirationStyle(GameWorkspace Workspace,string GameName,string ImagePath,string AssetName=""){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDirectory=Workspace.GameDirectory(GameName);
        var Full=FindPicture(GameDirectory,ImagePath);
        var Name=AssetName.Trim();
        if(Name.Length==0){Name=Path.GetFileNameWithoutExtension(Full);}
        Name=DccRecipeFiles.FreeName(GameDirectory,DccStyleRecipe.Folder,DccStyleRecipe.Suffix,DccAssetBridge.SanitizeFileStem(Name,T("世界観","world_style","estilo_del_mundo","世界观","세계관")));
        var Style=DccInspirationExtractor.Extract(Name,Path.GetFileName(Full),DccPicture.Load(Full));
        var Saved=DccAssetBridge.SaveStyle(GameDirectory,Style);
        string[] Colors=[..Style.Palette.Select(static Color=>Color.Hex)];
        return new(Saved.RelativePath,Saved.SidecarRelativePaths[0],Name,Style.SourceImage,Colors,Style.SuggestedBgmMood,Style.SuggestedBgmBpm,
            T($"絵「{Style.SourceImage}」から {Colors.Length} 色（{string.Join(" ",Colors)}）を取り出し、基準 {Saved.RelativePath} と材質 {Saved.SidecarRelativePaths[0]} を保存しました。輪郭線と音の範囲は絵から分からないので、よくある範囲のままです。",$"Extracted {Colors.Length} colors ({string.Join(" ",Colors)}) from “{Style.SourceImage}” and saved the guide {Saved.RelativePath} and material {Saved.SidecarRelativePaths[0]}. Outline and sound ranges cannot be told from a picture, so they keep the common ranges.",$"Se extrajeron {Colors.Length} colores ({string.Join(" ",Colors)}) de «{Style.SourceImage}» y se guardaron la guía {Saved.RelativePath} y el material {Saved.SidecarRelativePaths[0]}. Los rangos de contorno y sonido no se deducen de una imagen, así que quedan los habituales.",$"已从图片“{Style.SourceImage}”提取 {Colors.Length} 种颜色（{string.Join(" ",Colors)}），并保存基准 {Saved.RelativePath} 和材质 {Saved.SidecarRelativePaths[0]}。轮廓线和声音范围无法从图片得知，保持常见范围。",$"그림 ‘{Style.SourceImage}’에서 색 {Colors.Length}개({string.Join(" ",Colors)})를 추출해 기준 {Saved.RelativePath}와 재질 {Saved.SidecarRelativePaths[0]}을 저장했습니다. 외곽선과 소리 범위는 그림으로 알 수 없어 일반적인 범위 그대로입니다."));
    }

    private static string FindPicture(string GameDirectory,string ImagePath){
        if(!string.IsNullOrWhiteSpace(ImagePath)){
            if(Path.IsPathFullyQualified(ImagePath)&&File.Exists(ImagePath)){return ImagePath;}
            if(FindAsset(GameDirectory,ImagePath,DccPicture.Extensions) is {} Found){return Path.Combine(GameDirectory,Found);}
        }
        var Pictures=AssetsOf(GameDirectory,DccPicture.Extensions);
        var Problem=string.IsNullOrWhiteSpace(ImagePath)?T("色を取り出す絵を指定してください。","Specify a picture to extract colors from. ","Indica una imagen de la que extraer colores. ","请指定要提取颜色的图片。","색을 추출할 그림을 지정하세요. "):T($"絵「{ImagePath}」が見つかりません。",$"Picture “{ImagePath}” was not found. ",$"No se encuentra la imagen «{ImagePath}». ",$"找不到图片“{ImagePath}”。",$"그림 ‘{ImagePath}’을(를) 찾을 수 없습니다. ");
        if(Pictures.Length==0){throw new InvalidOperationException(Problem+T("ゲームに絵がないので、先に絵を入れてください。","The game has no pictures; add one first.","El juego no tiene imágenes; añade una primero.","游戏中没有图片，请先放入图片。","게임에 그림이 없습니다. 먼저 그림을 넣으세요."));}
        throw new InvalidOperationException(T($"{Problem}ゲームにある絵: {string.Join("、",Pictures.Take(8))}{(Pictures.Length>8?" ほか":"")}。",$"{Problem}Pictures in the game: {string.Join(", ",Pictures.Take(8))}{(Pictures.Length>8?" and more":"")}.",$"{Problem}Imágenes del juego: {string.Join(", ",Pictures.Take(8))}{(Pictures.Length>8?" y más":"")}.",$"{Problem}游戏中的图片: {string.Join("、",Pictures.Take(8))}{(Pictures.Length>8?" 等":"")}。",$"{Problem}게임에 있는 그림: {string.Join(", ",Pictures.Take(8))}{(Pictures.Length>8?" 외":"")}."));
    }
}
