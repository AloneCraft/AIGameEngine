using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace AIGameEngine.Studio;
internal static class DistanceJointPicker{
    internal static async Task<string?>Choose(XamlRoot?Root,Style RowStyle,double FontSize,Document Draft,string OwnerId){
        var Choices=SceneEditing.DistanceJointTargets(Draft,OwnerId);
        var Current=SceneEditing.DistanceJointTarget(SceneEditing.Inspect(Draft,OwnerId));
        return await Choose(Root,RowStyle,FontSize,"距離ジョイントの接続先",Choices,Current);
    }
    internal static async Task<string?>Choose(XamlRoot?Root,Style RowStyle,double FontSize,string Title,
        SceneEntry[]Choices,string?Current){
        if(Root==null){return null;}
        if(Choices.Length==0){throw new InvalidOperationException("シーンに選択できる接続先がありません。");}
        var Search=new TextBox{PlaceholderText="ノード名を検索",FontSize=FontSize};
        var List=new ListView{MaxHeight=340,SelectionMode=ListViewSelectionMode.Single,DisplayMemberPath=nameof(SceneEntry.Name),
            ItemsSource=Choices,ItemContainerStyle=RowStyle,FontSize=FontSize,SelectedItem=Choices.FirstOrDefault(Node=>Node.Id==Current)};
        var Dialog=new ContentDialog{Title=Title,Content=new StackPanel{Spacing=2,Children={Search,List}},
            XamlRoot=Root,PrimaryButtonText="適用",CloseButtonText="閉じる",IsPrimaryButtonEnabled=List.SelectedItem!=null};
        Search.TextChanged+=(_,_)=>{
            var Selected=List.SelectedItem as SceneEntry;
            var Filtered=Choices.Where(Node=>Node.Name.Contains(Search.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
            List.ItemsSource=Filtered;
            List.SelectedItem=Filtered.FirstOrDefault(Node=>Node==Selected);
        };
        List.SelectionChanged+=(_,_)=>Dialog.IsPrimaryButtonEnabled=List.SelectedItem!=null;
        if(await Dialog.ShowAsync()==ContentDialogResult.Primary&&List.SelectedItem is SceneEntry Item){
            return Item.Id;
        }else{
            return null;
        }
    }
}
