using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AIGameEngine.Studio;

public sealed partial class BrowserFilesPane {
    private void UpdateScenePartControls(bool Ready){
        this.SaveScenePartButton.IsEnabled=Ready&&this.IsScene&&this.SelectedNode?.Parent!=null&&
            this.NodeComponents is { } Node&&Node["children"] is not JsonArray {Count:>0};
        this.ScenePartsBox.IsEnabled=Ready&&this.IsScene;
        this.PlaceScenePartButton.IsEnabled=Ready&&this.IsScene&&this.ScenePartsBox.SelectedItem!=null;
    }

    private void ScenePartSelected(object Sender,SelectionChangedEventArgs Args){
        if(this.Initialized){this.UpdateScenePartControls(!this.Busy);}
    }

    private async Task RefreshSceneParts(string? Select=null){
        if(Select==null){Select=(this.ScenePartsBox.SelectedItem as ComboBoxItem)?.Tag as string;}
        this.ScenePartsBox.Items.Clear();
        if(!this.IsScene){return;}
        var Prefix=SceneProjectPrefix(this.Current!.Path);
        foreach(var Path in this.Paths.Where(Path=>Path.StartsWith(Prefix,StringComparison.Ordinal)&&SceneEditing.IsPartPath(Path[Prefix.Length..]))){
            var Label=System.IO.Path.GetFileNameWithoutExtension(Path);
            try{Label=SceneEditing.PartName(await BrowserProjectStorage.Read(Path));}
            catch(Exception Error)when(Error is IOException or JsonException or InvalidDataException){Label+=" · 読み込めません";}
            var Item=new ComboBoxItem{Content=Label,Tag=Path};
            this.ScenePartsBox.Items.Add(Item);
            if(Path==Select){this.ScenePartsBox.SelectedItem=Item;}
        }
        if(this.ScenePartsBox.SelectedIndex<0&&this.ScenePartsBox.Items.Count>0){this.ScenePartsBox.SelectedIndex=0;}
    }

    private async void SaveScenePart(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(!this.IsScene||this.SelectedNode is not { } Selected){return;}
        var Draft=this.SceneDraft();
        var Text=SceneEditing.CapturePart(Draft,Selected.Id);
        var Path=$"{SceneProjectPrefix(Draft.Path)}Parts/{Guid.NewGuid():N}.part.json";
        var Part=await BrowserProjectStorage.Save(Path,Text,null);
        this.Paths=(await BrowserProjectStorage.List()).ToArray();
        this.UpdateFileList();
        await this.RefreshSceneParts(Path);
        this.Status.Text=SceneEditing.PartName(Part)+" を部品として保存しました。";
    });

    private async void PlaceScenePart(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(!this.IsScene||this.ScenePartsBox.SelectedItem is not ComboBoxItem {Tag:string Path}){return;}
        var Draft=this.SceneDraft();
        var (Text,Id)=SceneEditing.PlacePart(Draft,await BrowserProjectStorage.Read(Path));
        this.SetSceneDraft(Draft,Text,Id);
        this.LoadHierarchy(Id);
        if(Draft.Path==this.PreviewedScenePath){await this.UpdateScenePreview(this.SceneDraft(),Id,OpenViewport:false);}
        this.Status.Text="部品を配置しました。";
    });
}
