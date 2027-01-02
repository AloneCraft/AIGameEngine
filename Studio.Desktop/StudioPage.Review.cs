using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private TaskCompletionSource<bool>? ReviewDecision;

    private void ApplyReview(object Sender,RoutedEventArgs Args)=>this.ReviewDecision?.TrySetResult(true);
    private void RejectReview(object Sender,RoutedEventArgs Args)=>this.ReviewDecision?.TrySetResult(false);
    private void ReviewKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(Args.Key==VirtualKey.Escape){Args.Handled=true;this.ReviewDecision?.TrySetResult(false);}
    }

    /// <summary>AI が変えた文書と素材を並べ、取り込む物を選んでもらう。</summary>
    private async Task<((Document Before,string After)[] Documents,AssetChange[] Assets)> ReviewChanges((Document Before,string After)[] Changes,AssetChange[] Assets){
        var Files=new ListView{SelectionMode=ListViewSelectionMode.Single,MaxHeight=150};
        var Diff=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=245,Style=(Style)this.Theme["UiArea"]};
        var Rows=Changes.Select(static Change=>Change.Before.Path).Concat(Assets.Select(static Change=>Change.Path)).Select(static PathName=>new CheckBox{Content=PathName,IsChecked=true}).ToArray();
        foreach(var Row in Rows){Files.Items.Add(Row);}
        Files.SelectionChanged+=(_,Args)=>{
            var Index=Files.SelectedIndex;
            if(Index>=Changes.Length){
                var Asset=Assets[Index-Changes.Length];
                Diff.Text=(Asset.IsNew?T("新しい素材","New asset","Recurso nuevo","新素材","새 에셋"):T("中身が変わった素材","Changed asset","Recurso modificado","内容已更改的素材","내용이 바뀐 에셋"))+T($"（{Math.Max(1,Asset.Bytes/1024):N0} KB）。文書がこの素材を使っているときは、一緒に選んでください。",$" ({Math.Max(1,Asset.Bytes/1024):N0} KB). If the document uses this asset, select them together.",$" ({Math.Max(1,Asset.Bytes/1024):N0} KB). Si el documento usa este recurso, elígelos juntos.",$"（{Math.Max(1,Asset.Bytes/1024):N0} KB）。若文档使用此素材，请一并选择。",$"({Math.Max(1,Asset.Bytes/1024):N0} KB). 문서가 이 에셋을 쓰면 함께 선택하세요.");
            }else if(Index>=0){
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
                ?([..Changes.Where((_,Index)=>Rows[Index].IsChecked==true)],[..Assets.Where((_,Index)=>Rows[Changes.Length+Index].IsChecked==true)])
                :([],[]);
        }finally{
            this.ReviewDecision=null;
            this.ReviewLayer.Visibility=Visibility.Collapsed;
            this.ReviewContent.Child=null;
        }
    }
}
