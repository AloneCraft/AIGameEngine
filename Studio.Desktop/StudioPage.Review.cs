using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage {
    private TaskCompletionSource<bool>? ReviewDecision;

    private void ApplyReview(object Sender,RoutedEventArgs Args)=>this.ReviewDecision?.TrySetResult(true);
    private void RejectReview(object Sender,RoutedEventArgs Args)=>this.ReviewDecision?.TrySetResult(false);
    private void ReviewKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(Args.Key==VirtualKey.Escape){Args.Handled=true;this.ReviewDecision?.TrySetResult(false);}
    }

    private async Task<(Document Before,string After)[]> ReviewChanges((Document Before,string After)[] Changes){
        var Files=new ListView{SelectionMode=ListViewSelectionMode.Single,MaxHeight=150};
        var Diff=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=245,Style=(Style)this.Theme["UiArea"]};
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
        var Decision=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        this.ReviewDecision=Decision;
        this.ReviewContent.Child=new StackPanel{Spacing=UiScale.Gap,Children={Files,Diff}};
        this.ApplyReviewButton.IsEnabled=true;
        this.ReviewLayer.Visibility=Visibility.Visible;
        try{
            // 閉じる前の確認が上に出ているときは、入力先を奪わない。
            if(this.WaitingAsk is null){this.RejectReviewButton.Focus(FocusState.Programmatic);}
            return await Decision.Task.WaitAsync(this.Lifetime.Token)
                ?Changes.Where((_,Index)=>Rows[Index].IsChecked==true).ToArray()
                :[];
        }finally{
            this.ReviewDecision=null;
            this.ReviewLayer.Visibility=Visibility.Collapsed;
            this.ReviewContent.Child=null;
        }
    }
}
