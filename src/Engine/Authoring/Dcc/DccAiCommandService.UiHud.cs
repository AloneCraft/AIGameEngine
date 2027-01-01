namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAiCommandService{
    /// <summary>見本から画面を作り、シーンに置く。同じ名前の画面があれば、番号を付けた別の名前にする。</summary>
    public static DccAiUiHudResult GenerateUiHud(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="ActionHud",
        string Preset="action_hud",
        bool PlaceInScene=true,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var Parsed=DccUiHudRecipe.ParsePreset(Preset);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=DccRecipeFiles.FreeName(GameDir,DccUiHudRecipe.Folder,".cgeui",DccAssetBridge.SanitizeFileStem(AssetName,"dcc_ui"));
        var Recipe=DccUiHudRecipe.CreatePreset(Parsed,SafeName).FitTo(DccUiHudScene.CanvasOf(GameDir));
        var Sounds=DccUiHudEngine.SynthesizeUiSounds(Recipe);
        var Saved=DccAssetBridge.SaveUiHudAsset(GameDir,Recipe,Sounds,Workspace.EngineRoot);
        var Issues=DccUiHudEngine.View(Recipe,new(GameDir,Workspace.EngineRoot),IsPortrait:false).Issues;
        string? PlacedScene=null;
        if(PlaceInScene){PlacedScene=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccUiHudScene.Place(Doc,GameDir,Recipe,Saved.RelativePath),OpenScene);}
        var AudioOk=Sounds.ConfirmEar.Passed&&Sounds.CancelEar.Passed;
        var Checked="配置の問題なし";
        if(Issues.Count>0){Checked=string.Join(" ",Issues);}
        if(!AudioOk){Checked+=" 操作音に注意あり";}
        var Summary=$"画面を作りました: {Saved.RelativePath}（{Checked}）。押したときの処理は {DccUiHudSource.ActionsPath(Recipe)} に書きます"+PlacedText(PlaceInScene,PlacedScene);
        return new DccAiUiHudResult(Saved.RelativePath,Saved.SidecarRelativePaths[0],SafeName,Parsed.ToString(),Issues.Count==0,AudioOk,Summary);
    }
}
