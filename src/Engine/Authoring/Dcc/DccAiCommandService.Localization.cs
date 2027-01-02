using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAiCommandService{
    /// <summary>言葉の表を作る。同じ名前の表があれば、番号を付けた別の名前にする。</summary>
    /// <param name="AutoFixOverflow">枠からはみ出す文を、短くした候補に替える。元の文は編集データに残り、画面から戻せる。</param>
    /// <param name="TextsJson">入れる文。<c>{"ja":{"start":"始める"},"en":{"start":"Start"}}</c>。無ければ見本の 4 つを入れる。</param>
    public static DccAiLocalizationResult GenerateLocalization(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="GameStrings",
        bool AutoFixOverflow=false,
        string? TextsJson=null,
        bool PlaceInScene=true,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Wanted=DccAssetBridge.SanitizeFileStem(AssetName,"game_strings");
        var SafeName=DccRecipeFiles.FreeName(GameDir,DccLocalizationRecipe.Folder,".json",Wanted);
        var Recipe=DccLocalizationRecipe.CreateDefault(SafeName);
        if(!string.IsNullOrWhiteSpace(TextsJson)){
            try{Recipe=DccLocalizationEngine.FromTable(SafeName,TextsJson);}
            catch(FormatException Error){throw new InvalidOperationException(T("入れる文の形が違います。","The input text is in the wrong format. ","El formato del texto no es correcto. ","要填入的文本格式不对。","넣을 글의 형식이 다릅니다. ")+Error.Message,Error);}
        }
        var Width=DccLocalizationEngine.MeasureWith(Recipe,new(GameDir,Workspace.EngineRoot),out _);
        var Audit=DccLocalizationEngine.Audit(Recipe,Width);
        var Shortened=0;
        if(AutoFixOverflow){
            foreach(var Issue in Audit.OverflowIssues.GroupBy(static Issue=>(Issue.Key,Issue.Locale)).Select(static Same=>Same.MinBy(static Issue=>Issue.MaxWidthPx)!)){
                DccLocalizationEngine.Shorten(Recipe,Issue.Key,Issue.Locale,Issue.SuggestedShortText);
                Shortened++;
            }
            Audit=DccLocalizationEngine.Audit(Recipe,Width);
        }
        var Saved=DccAssetBridge.SaveLocalizationAsset(GameDir,Recipe);
        string? PlacedScene=null;
        if(PlaceInScene){PlacedScene=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccLocalizationEngine.PlaceLanguage(Doc,Recipe.DefaultLocale),OpenScene);}
        var Summary=T($"言葉の表を作りました: {Saved.RelativePath}（{Audit.Summary}）",$"Created a string table: {Saved.RelativePath} ({Audit.Summary})",$"Tabla de textos creada: {Saved.RelativePath} ({Audit.Summary})",$"已生成文本表: {Saved.RelativePath}（{Audit.Summary}）",$"문구 표를 만들었습니다: {Saved.RelativePath} ({Audit.Summary})");
        if(Shortened>0){Summary+=T($" · {Shortened} 件を短くしました。元の文は残してあるので、多言語の画面で確かめてください",$" · shortened {Shortened} entries. The originals are kept; check them in the localization screen",$" · se acortaron {Shortened} textos. Se conservan los originales; revísalos en la pantalla de idiomas",$" · 缩短了 {Shortened} 条。原文已保留，请在多语言画面确认",$" · {Shortened}건을 줄였습니다. 원래 문장은 남아 있으니 다국어 화면에서 확인하세요");}
        return new DccAiLocalizationResult(Saved.RelativePath,Saved.SidecarRelativePaths[1],Audit.TotalEntries,Audit.OverflowIssues.Count,Audit.Passed,Summary+PlacedText(PlaceInScene,PlacedScene));
    }
}
