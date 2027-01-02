using Microsoft.UI.Xaml.Input;
using Windows.System;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private MapPane? MapEditor;

    private void OpenMapEditor(object Sender,RoutedEventArgs Args){
        if(this.Game==null){this.Status.Text=T("ゲームを開いてください。","Open a game.","Abre un juego.","请打开游戏。","게임을 여세요.");return;}
        this.OpenPane(MapTabPane);
    }
    private void LoadMap(){
        if(this.Game is not {} Name){return;}
        this.MapEditor??=new MapPane{UnsavedChanged=this.ShowUnsaved,FilesAdded=this.RefreshContent};
        this.MapDock.Content=this.MapEditor;
        try{
            this.MapEditor.Open(this.Workspace.GameDirectory(Name));
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException){
            this.Status.Text=T("地図を開けませんでした。","Could not open the map. ","No se pudo abrir el mapa. ","无法打开地图。","지도를 열지 못했습니다. ")+Error.Message;
        }
    }

    // ---- 保存していない物があるときの、ゲームの切り替えと、窓を閉じる操作 ----

    /// <summary>
    /// 選び終わるまで待たせている操作。<c>Go</c> は、できたときに真を返す。
    /// <c>KeepsChanges</c> の操作（実行、ビルド、測定）は、保存しない方を選んでも変更を捨てない。
    /// </summary>
    private sealed record MapAsk(string Before,string Verb,string Cancelled,Func<bool> Go,bool KeepsChanges=false);
    private MapAsk? WaitingAsk;
    /// <summary>「破棄して」を選んだ物。待たせた操作ができた後に捨てる。</summary>
    private readonly List<UnsavedWork> Dropped=[];

    private bool AskBeforeSwitch(string Name)=>this.AskUnsaved(new(T($"「{Name}」へ切り替える",$"Switch to \"{Name}\"",$"Cambiar a \"{Name}\"",$"切换到“{Name}”",$"\"{Name}\"(으)로 전환"),T("切り替える","Switch","Cambiar","切换","전환"),T("ゲームを切り替えませんでした。","The game was not switched.","No se cambió de juego.","未切换游戏。","게임을 전환하지 않았습니다."),()=>this.SwitchGame(Name)));
    /// <summary>実行、ビルド、測定は、保存した地図を読む。地図が未保存なら、先にどうするかを選ばせる。</summary>
    private void AfterMapCheck(string Before,string Verb,string Cancelled,Action Go){
        if(this.MapEditor is {HasUnsaved:true}&&this.AskUnsaved(new(Before,Verb,Cancelled,()=>{Go();return true;},KeepsChanges:true))){return;}
        Go();
    }
    /// <summary>窓を閉じてよいときは真。保存していない変更があれば、閉じずに、どうするかを選ばせる。</summary>
    internal bool ConfirmClose()=>!this.AskUnsaved(new(T("Studio を閉じる","Close Studio","Cerrar Studio","关闭 Studio","Studio 닫기"),T("閉じる","Close","Cerrar","关闭","닫기"),T("Studio を閉じませんでした。","Studio was not closed.","No se cerró Studio.","未关闭 Studio。","Studio를 닫지 않았습니다."),this.CloseNow))&&this.TrySaveOnClose();
    /// <summary>確認を済ませた後に閉じる。地図の保存していない変更は捨てる。</summary>
    private bool CloseNow(){
        if(!this.TrySaveOnClose()){return false;}
        //閉じる途中で「閉じる前」の知らせがもう一度来ても、同じことを尋ねない。
        this.MapEditor?.Close();
        this.LookPane.DiscardUnsaved();
        this.CloseHost();
        return true;
    }
    private bool AskUnsaved(MapAsk Ask){
        if(this.PendingWork() is not {} Work){return false;}
        this.WaitingAsk=Ask;
        this.MapAskTitle.Text=T("保存していない","Unsaved: ","Sin guardar: ","未保存的","저장하지 않은 ")+Work.Kind;
        this.MapAskText.Text=Ask.KeepsChanges
            ?T($"「{this.Game}」の{Work.What}に、保存していない変更があります。{Ask.Before}のは、最後に保存した内容です。どうするかを選んでください。",$"\"{this.Game}\" has unsaved changes in {Work.What}. {Ask.Before}: the last saved version is used. Choose what to do.",$"\"{this.Game}\" tiene cambios sin guardar en {Work.What}. {Ask.Before}: se usa lo último guardado. Elige qué hacer.",$"“{this.Game}”的{Work.What}有未保存的更改。{Ask.Before}：使用的是最后保存的内容。请选择处理方式。",$"\"{this.Game}\"의 {Work.What}에 저장하지 않은 변경이 있습니다. {Ask.Before}: 마지막으로 저장한 내용이 사용됩니다. 어떻게 할지 선택하세요.")
            :T($"「{this.Game}」の{Work.What}に、保存していない変更があります。{Ask.Before}前に、どうするかを選んでください。",$"\"{this.Game}\" has unsaved changes in {Work.What}. Choose what to do before: {Ask.Before}.",$"\"{this.Game}\" tiene cambios sin guardar en {Work.What}. Elige qué hacer antes de: {Ask.Before}.",$"“{this.Game}”的{Work.What}有未保存的更改。请在{Ask.Before}之前选择处理方式。",$"\"{this.Game}\"의 {Work.What}에 저장하지 않은 변경이 있습니다. {Ask.Before} 전에 어떻게 할지 선택하세요.");
        var Discard=T($"破棄して{Ask.Verb}",$"Discard and {Ask.Verb}",$"Descartar y {Ask.Verb}",$"丢弃并{Ask.Verb}",$"버리고 {Ask.Verb}");
        if(Ask.KeepsChanges){Discard=T($"保存せずに{Ask.Verb}",$"{Ask.Verb} without saving",$"{Ask.Verb} sin guardar",$"不保存并{Ask.Verb}",$"저장하지 않고 {Ask.Verb}");}
        Ui.SetLabel(this.MapAskDiscard,Discard);
        Ui.SetLabel(this.MapAskSave,T($"保存して{Ask.Verb}",$"Save and {Ask.Verb}",$"Guardar y {Ask.Verb}",$"保存并{Ask.Verb}",$"저장하고 {Ask.Verb}"));
        this.CloseMenus();
        this.MapAskLayer.Visibility=Visibility.Visible;
        this.MapAskCancel.Focus(FocusState.Programmatic);
        return true;
    }
    private void SaveMapAndGo(object Sender,RoutedEventArgs Args){
        if(this.WaitingAsk is not {} Ask||this.PendingWork() is not {} Work){return;}
        if(Work.Save() is {} Reason){
            //保存できない理由を見せたまま、破棄するか、やめるかを選べるようにする。
            this.MapAskText.Text=Reason;
            return;
        }
        this.CloseMapAsk();
        this.GoAfterAsk(Ask);
    }
    private void DiscardMapAndGo(object Sender,RoutedEventArgs Args){
        if(this.WaitingAsk is not {} Ask||this.PendingWork() is not {} Work){return;}
        this.CloseMapAsk();
        if(!Ask.KeepsChanges){this.Dropped.Add(Work);}
        this.GoAfterAsk(Ask);
    }
    /// <summary>まだ尋ねていない物があれば続けて尋ね、なければ待たせた操作をする。</summary>
    private void GoAfterAsk(MapAsk Ask){
        if(!Ask.KeepsChanges&&this.AskUnsaved(Ask)){return;}
        //できなかったときは元のゲームに残るので、変更も残す。
        var Before=this.Game;
        if(Ask.Go()){
            foreach(var Work in this.Dropped){Work.Discard();}
            //地図の窓を開いたままゲームを替えると、捨てる処理が新しいゲームの地図も閉じるので、開き直す。
            if(this.Dropped.Count>0&&this.Game!=Before){this.ReloadGamePanes();}
        }
        this.Dropped.Clear();
        this.FocusAfterMapAsk();
    }
    private void CancelMapAsk(object Sender,RoutedEventArgs Args)=>this.CancelMapAsk();
    private void CancelMapAsk(){
        if(this.WaitingAsk is not {} Ask){return;}
        this.CloseMapAsk();
        this.Dropped.Clear();
        this.Status.Text=Ask.Cancelled+T("保存していない変更は残っています。"," Unsaved changes are kept."," Los cambios sin guardar se conservan.","未保存的更改仍然保留。"," 저장하지 않은 변경은 남아 있습니다.");
        this.FocusAfterMapAsk();
    }
    private void MapAskKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(Args.Key==VirtualKey.Escape){Args.Handled=true;this.CancelMapAsk();}
    }
    private void CloseMapAsk(){
        this.WaitingAsk=null;
        this.MapAskLayer.Visibility=Visibility.Collapsed;
    }
    private void FocusAfterMapAsk(){
        if(this.ReviewLayer.Visibility==Visibility.Visible){this.RejectReviewButton.Focus(FocusState.Programmatic);}
        else if(this.OpenSheet is {} Sheet){(FocusManager.FindFirstFocusableElement(Sheet) as Control)?.Focus(FocusState.Programmatic);}
        else if(this.AtHome){this.Home.FocusFirst();}
        else{this.FocusNodes();}
    }
}
