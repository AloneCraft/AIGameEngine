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
        if(Out.Length>0){Summary+="外れ: "+string.Join("、",Out.Take(5).Select(static Item=>$"{Item.RelativePath}（{Item.Notes[0]}）"))+(Out.Length>5?" ほか":"");}
        var Missing=Report.Count(DccStyleState.NotMeasured);
        return new(Guide.Name,Report.Items.Count-Missing,Missing,Out,Summary);
    }

    private static (DccStyleGuide Guide,string Note) ChooseGuide(string GameDirectory,string GuideName){
        var Saved=DccRecipeFiles.List(GameDirectory,DccStyleRecipe.Folder,DccStyleRecipe.Suffix);
        if(!string.IsNullOrWhiteSpace(GuideName)){
            var Chosen=Saved.FirstOrDefault(Entry=>Entry.Name.Equals(GuideName.Trim(),StringComparison.OrdinalIgnoreCase))
                ??throw new InvalidOperationException($"世界観の基準「{GuideName}」がありません。保存してある基準: {Listed(Saved)}。");
            return (DccStyleRecipe.ReadJson(File.ReadAllText(Chosen.FullPath)).Guide,"");
        }
        if(Saved.Count==1){return (DccStyleRecipe.ReadJson(File.ReadAllText(Saved[0].FullPath)).Guide,"");}
        if(Saved.Count==0){return (DccStyleGuide.Common,"このゲームの基準がまだないので、よくある範囲と比べました。");}
        throw new InvalidOperationException($"世界観の基準が {Saved.Count} 個あります。どれと比べるか、名前を指定してください: {Listed(Saved)}。");
    }

    private static string Listed(IReadOnlyList<DccRecipeFile> Files){
        if(Files.Count==0){return "なし";}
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
        Name=DccRecipeFiles.FreeName(GameDirectory,DccStyleRecipe.Folder,DccStyleRecipe.Suffix,DccAssetBridge.SanitizeFileStem(Name,"世界観"));
        var Style=DccInspirationExtractor.Extract(Name,Path.GetFileName(Full),DccPicture.Load(Full));
        var Saved=DccAssetBridge.SaveStyle(GameDirectory,Style);
        string[] Colors=[..Style.Palette.Select(static Color=>Color.Hex)];
        return new(Saved.RelativePath,Saved.SidecarRelativePaths[0],Name,Style.SourceImage,Colors,Style.SuggestedBgmMood,Style.SuggestedBgmBpm,
            $"絵「{Style.SourceImage}」から {Colors.Length} 色（{string.Join(" ",Colors)}）を取り出し、基準 {Saved.RelativePath} と材質 {Saved.SidecarRelativePaths[0]} を保存しました。輪郭線と音の範囲は絵から分からないので、よくある範囲のままです。");
    }

    private static string FindPicture(string GameDirectory,string ImagePath){
        if(!string.IsNullOrWhiteSpace(ImagePath)){
            if(Path.IsPathFullyQualified(ImagePath)&&File.Exists(ImagePath)){return ImagePath;}
            if(FindAsset(GameDirectory,ImagePath,DccPicture.Extensions) is {} Found){return Path.Combine(GameDirectory,Found);}
        }
        var Pictures=AssetsOf(GameDirectory,DccPicture.Extensions);
        var Problem=string.IsNullOrWhiteSpace(ImagePath)?"色を取り出す絵を指定してください。":$"絵「{ImagePath}」が見つかりません。";
        if(Pictures.Length==0){throw new InvalidOperationException(Problem+"ゲームに絵がないので、先に絵を入れてください。");}
        throw new InvalidOperationException($"{Problem}ゲームにある絵: {string.Join("、",Pictures.Take(8))}{(Pictures.Length>8?" ほか":"")}。");
    }
}
