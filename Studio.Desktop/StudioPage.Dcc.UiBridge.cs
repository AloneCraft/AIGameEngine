using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>画面、言葉、見やすさの道具と、開いているシーンとの橋渡し。</summary>
public sealed partial class StudioPage{
    private DccUiHudPane MakeUiHudPane()=>new(new DccUiHudHost(
        Msg=>this.Status.Text=Msg,
        this.CurrentGameDirectory,
        this.Workspace.EngineRoot,
        this.SaveUiHudToScene,
        this.SaveLocalizationToScene,
        this.OpenLookOf));

    private (DccSavedAssetResult Saved,bool Placed) SaveUiHudToScene(DccUiHudRecipe Recipe,DccUiAudioResult Sounds,bool DiscardOutsideEdits){
        var Game=this.CurrentGameDirectory();
        var Saved=DccAssetBridge.SaveUiHudAsset(Game,Recipe,Sounds,this.Workspace.EngineRoot,DiscardOutsideEdits);
        this.InvalidateGameScreens();
        var Placed=this.PlaceInOpenScene(Recipe.Name,Saved.RelativePath,Scene=>DccUiHudScene.Place(Scene,Game,Recipe,Saved.RelativePath));
        this.RecordDccHistory("UiHud",T($"画面を保存: {Recipe.Name}",$"Save screen: {Recipe.Name}",$"Guardar pantalla: {Recipe.Name}",$"保存界面：{Recipe.Name}",$"화면 저장: {Recipe.Name}"),"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return (Saved,Placed);
    }

    private (DccSavedAssetResult Saved,bool Placed) SaveLocalizationToScene(DccLocalizationRecipe Recipe){
        var Saved=DccAssetBridge.SaveLocalizationAsset(this.CurrentGameDirectory(),Recipe);
        var Placed=this.PlaceInOpenScene(T("遊ぶ言語","Play language","Idioma del juego","游戏语言","플레이 언어"),Saved.RelativePath,Scene=>DccLocalizationEngine.PlaceLanguage(Scene,Recipe.DefaultLocale));
        this.RecordDccHistory("Localization",T($"言葉の表を保存: {Recipe.Name}",$"Save word table: {Recipe.Name}",$"Guardar tabla de textos: {Recipe.Name}",$"保存文字表：{Recipe.Name}",$"문구 표 저장: {Recipe.Name}"),"Author",new Dictionary<string,string>{["LastAsset"]=Saved.RelativePath});
        return (Saved,Placed);
    }

    private void OpenLookOf(string Screen,string Look){
        this.CloseSheets();
        this.ShowLook(this,new RoutedEventArgs());
        this.LookPane.Choose(Screen,Look);
    }

    private DccAccessibilityPane MakeAccessibilityPane()=>new(Msg=>this.Status.Text=Msg,this.CurrentGameDirectory,this.Workspace.EngineRoot,Fixes=>{
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("A11y",T($"見やすさを直した: {Fixes.Changes.Count} か所",$"Fixed readability: {Fixes.Changes.Count} places",$"Legibilidad corregida: {Fixes.Changes.Count} puntos",$"已修正易读性：{Fixes.Changes.Count} 处",$"가독성 수정: {Fixes.Changes.Count}곳"),"Author",new Dictionary<string,string>{["LastAsset"]=Fixes.Files.FirstOrDefault()??""});
        if(this.UiHudWorkspace is not {} Open){return;}
        if(Open.HasUnsaved){
            this.Status.Text=T("直しました。編集中の画面が保存されていないので、続ける前に「画面を開く」で開き直してください。","Fixed. The screen being edited isn't saved; reopen it with “Open screen” before continuing.","Corregido. La pantalla en edición no está guardada; vuelva a abrirla con «Abrir pantalla».","已修正。正在编辑的界面未保存，继续前请用“打开界面”重新打开。","고쳤습니다. 편집 중인 화면이 저장되지 않았으니 계속하기 전에 ‘화면 열기’로 다시 여세요.");
            return;
        }
        // 古い中身のまま保存して、直しを消さないように、次に開くときに読み直す。
        this.UiHudWorkspace=null;
    });
}
