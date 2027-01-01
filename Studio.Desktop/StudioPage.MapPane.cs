using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private MapPane? MapEditor;

    private void OpenMapEditor(object Sender,RoutedEventArgs Args){
        if(this.Game==null){this.Status.Text="ゲームを開いてください。";return;}
        this.OpenPane(MapTabPane);
    }
    private void LoadMap(){
        if(this.Game is not {} Name){return;}
        this.MapEditor??=new MapPane{UnsavedChanged=this.ShowUnsaved,FilesAdded=this.RefreshContent};
        this.MapDock.Content=this.MapEditor;
        try{
            this.MapEditor.Open(this.Workspace.GameDirectory(Name));
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException){
            this.Status.Text="地図を開けませんでした。"+Error.Message;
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

    private bool AskBeforeSwitch(string Name)=>this.AskUnsaved(new($"「{Name}」へ切り替える","切り替える","ゲームを切り替えませんでした。",()=>this.SwitchGame(Name)));
    /// <summary>実行、ビルド、測定は、保存した地図を読む。地図が未保存なら、先にどうするかを選ばせる。</summary>
    private void AfterMapCheck(string Before,string Verb,string Cancelled,Action Go){
        if(this.MapEditor is {HasUnsaved:true}&&this.AskUnsaved(new(Before,Verb,Cancelled,()=>{Go();return true;},KeepsChanges:true))){return;}
        Go();
    }
    /// <summary>窓を閉じてよいときは真。保存していない変更があれば、閉じずに、どうするかを選ばせる。</summary>
    internal bool ConfirmClose()=>!this.AskUnsaved(new("Studio を閉じる","閉じる","Studio を閉じませんでした。",this.CloseNow))&&this.TrySaveOnClose();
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
        this.MapAskTitle.Text="保存していない"+Work.Kind;
        this.MapAskText.Text=Ask.KeepsChanges
            ?$"「{this.Game}」の{Work.What}に、保存していない変更があります。{Ask.Before}のは、最後に保存した内容です。どうするかを選んでください。"
            :$"「{this.Game}」の{Work.What}に、保存していない変更があります。{Ask.Before}前に、どうするかを選んでください。";
        Ui.SetLabel(this.MapAskDiscard,(Ask.KeepsChanges?"保存せずに":"破棄して")+Ask.Verb);
        Ui.SetLabel(this.MapAskSave,"保存して"+Ask.Verb);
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
        this.Status.Text=Ask.Cancelled+"保存していない変更は残っています。";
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
