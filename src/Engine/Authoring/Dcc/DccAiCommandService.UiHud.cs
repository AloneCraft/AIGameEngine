using static AIGameEngine.Contracts.UiText;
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
        var Checked=T("配置の問題なし","No layout problems","Sin problemas de disposición","布局无问题","배치 문제 없음");
        if(Issues.Count>0){Checked=string.Join(" ",Issues);}
        if(!AudioOk){Checked+=T(" 操作音に注意あり"," Warning on UI sounds"," Aviso en los sonidos de interfaz"," 操作音有需注意处"," 조작음에 주의 사항 있음");}
        var Summary=T($"画面を作りました: {Saved.RelativePath}（{Checked}）。押したときの処理は {DccUiHudSource.ActionsPath(Recipe)} に書きます",$"Created a screen: {Saved.RelativePath} ({Checked}). Write press handlers in {DccUiHudSource.ActionsPath(Recipe)}",$"Pantalla creada: {Saved.RelativePath} ({Checked}). Escribe las acciones al pulsar en {DccUiHudSource.ActionsPath(Recipe)}",$"已生成画面: {Saved.RelativePath}（{Checked}）。按下时的处理写在 {DccUiHudSource.ActionsPath(Recipe)}",$"화면을 만들었습니다: {Saved.RelativePath} ({Checked}). 눌렀을 때의 처리는 {DccUiHudSource.ActionsPath(Recipe)}에 작성합니다")+PlacedText(PlaceInScene,PlacedScene);
        return new DccAiUiHudResult(Saved.RelativePath,Saved.SidecarRelativePaths[0],SafeName,Parsed.ToString(),Issues.Count==0,AudioOk,Summary);
    }
}
