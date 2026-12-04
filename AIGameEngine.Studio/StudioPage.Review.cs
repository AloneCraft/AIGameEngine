using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Input;
using Windows.System;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private TaskCompletionSource<bool>?ReviewDecision;
    private readonly Dictionary<string,(Document Before,string After)[]>AiUndo=new();
    private void UpdateAiUndo(){
        this.UndoAiButton.IsEnabled=this.Game is{}Game&&this.AiUndo.ContainsKey(this.Workspace.GameDirectory(Game));
    }
    private void UndoReviewedAiEdit(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game is not{}Game){return;}
        var Project=this.Workspace.GameDirectory(Game);
        if(!this.AiUndo.TryGetValue(Project,out var Changes)){return;}
        if(this.HasChanges||this.ExternalSceneDrafts.Keys.Any(Key=>Key.Game==Game)){
            throw new IOException("未保存の編集を保存または破棄してから AI の変更を元に戻してください。");
        }
        this.Workspace.SaveChanges(Game,Changes);
        this.AiUndo.Remove(Project);
        this.UpdateAiUndo();
        this.RefreshAiDocuments(Game,Changes.Select(Change=>this.Workspace.Read(Game,Change.Before.Path)).ToArray());
        this.Status.Text="承認した AI の変更を元に戻しました";
    });
    private void ApplyReview(object Sender,RoutedEventArgs Args)=>this.ReviewDecision?.TrySetResult(true);
    private void RejectReview(object Sender,RoutedEventArgs Args)=>this.ReviewDecision?.TrySetResult(false);
    private void ReviewKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(Args.Key==VirtualKey.Escape){Args.Handled=true;this.ReviewDecision?.TrySetResult(false);}
    }
    private async Task<(Document Before,string After)[]>ReviewChanges((Document Before,string After)[]Changes){
        var Files=new ListView{SelectionMode=ListViewSelectionMode.Single,MaxHeight=150};
        var Diff=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=245};
        var Rows=Changes.Select(Change=>new CheckBox{Content=Change.Before.Path,IsChecked=true}).ToArray();
        foreach(var Row in Rows){Files.Items.Add(Row);}
        Files.SelectionChanged+=(_,Args)=>{
            var Index=Files.SelectedIndex;
            if(Index>=0){
                var Change=Changes[Index];
                Diff.Text=ChangeDescription.Describe(Change.Before,Change.After);
            }
        };
        Files.SelectedIndex=0;
        foreach(var Row in Rows){
            void UpdateSelection(object Sender,RoutedEventArgs Args){
                Files.SelectedItem=Row;
                this.ApplyReviewButton.IsEnabled=Rows.Any(Item=>Item.IsChecked==true);
            }
            Row.Checked+=UpdateSelection;
            Row.Unchecked+=UpdateSelection;
        }
        if(await this.ConfirmReview(new StackPanel{Spacing=8,Children={Files,Diff}},"選択したファイルに適用")){
            return Changes.Where((_,Index)=>Rows[Index].IsChecked==true).ToArray();
        }else{
            return[];
        }
    }
    private async Task<bool>ConfirmReview(FrameworkElement Body,string ApplyLabel){
        if(this.ReviewDecision!=null){throw new InvalidOperationException("Studio で別の変更を確認中です。");}
        var Decision=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        this.ReviewDecision=Decision;
        this.ReviewContent.Child=Body;
        this.ApplyReviewButton.Content=ApplyLabel;
        this.ApplyReviewButton.IsEnabled=true;
        this.ReviewLayer.Visibility=Visibility.Visible;
        try{
            this.RejectReviewButton.Focus(FocusState.Programmatic);
            return await Decision.Task.WaitAsync(this.Lifetime.Token);
        }finally{
            this.ReviewDecision=null;
            this.ReviewLayer.Visibility=Visibility.Collapsed;
            this.ReviewContent.Child=null;
        }
    }
}
