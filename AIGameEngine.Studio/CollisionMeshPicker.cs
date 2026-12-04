using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace AIGameEngine.Studio;
internal static class CollisionMeshPicker{
    private sealed record Choice(string Path,string Label){
        public override string ToString()=>this.Label;
    }
    internal static async Task<string?>Choose(XamlRoot?Root,Style RowStyle,double FontSize,JsonObject Node,IEnumerable<string>Assets){
        if(Root==null){return null;}
        var Collider=SceneEditing.StaticMeshColliderMembers(Node);
        var Current=(string?)Collider?["CollisionMeshPath"]??"";
        var Choices=Assets.Where(SceneEditing.IsCollisionMeshAssetPath).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.OrdinalIgnoreCase).Select(PathName=>new Choice(PathName,PathName)).ToList();
        if(Collider!=null){Choices.Insert(0,new("","描画メッシュを使う"));}
        if(Choices.Count==0){throw new InvalidOperationException("Assets に GLB または glTF のメッシュを取り込んでください。");}
        var Search=new TextBox{PlaceholderText="アセットのパスを検索",FontSize=FontSize};
        var List=new ListView{MaxHeight=340,SelectionMode=ListViewSelectionMode.Single,
            ItemsSource=Choices,ItemContainerStyle=RowStyle,FontSize=FontSize,
            SelectedItem=Choices.FirstOrDefault(Item=>Item.Path==Current)};
        var Panel=new StackPanel{Spacing=2,Children={Search,List}};
        var Dialog=new ContentDialog{Title="衝突メッシュを選択",Content=Panel,XamlRoot=Root,
            PrimaryButtonText="適用",CloseButtonText="閉じる",IsPrimaryButtonEnabled=List.SelectedItem!=null};
        Search.TextChanged+=(_,_)=>{
            var Selected=List.SelectedItem as Choice;
            var Filtered=Choices.Where(Item=>Item.Label.Contains(Search.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
            List.ItemsSource=Filtered;
            List.SelectedItem=Filtered.FirstOrDefault(Item=>Item==Selected);
        };
        List.SelectionChanged+=(_,_)=>Dialog.IsPrimaryButtonEnabled=List.SelectedItem!=null;
        if(await Dialog.ShowAsync()==ContentDialogResult.Primary&&List.SelectedItem is Choice Item){
            return Item.Path;
        }else{
            return null;
        }
    }
}
