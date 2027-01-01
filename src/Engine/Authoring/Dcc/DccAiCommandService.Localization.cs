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
            catch(FormatException Error){throw new InvalidOperationException("入れる文の形が違います。"+Error.Message,Error);}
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
        var Summary=$"言葉の表を作りました: {Saved.RelativePath}（{Audit.Summary}）";
        if(Shortened>0){Summary+=$" · {Shortened} 件を短くしました。元の文は残してあるので、多言語の画面で確かめてください";}
        return new DccAiLocalizationResult(Saved.RelativePath,Saved.SidecarRelativePaths[1],Audit.TotalEntries,Audit.OverflowIssues.Count,Audit.Passed,Summary+PlacedText(PlaceInScene,PlacedScene));
    }
}
