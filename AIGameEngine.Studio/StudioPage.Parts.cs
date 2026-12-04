using System.Text.Json;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage {
    private void RefreshSceneParts(string? Selected){
        this.ScenePartsBox.Items.Clear();
        if(this.Game is not { } Game){return;}
        foreach(var PathName in this.LibraryFiles.Where(SceneEditing.IsPartPath)){
            var Label=Path.GetFileNameWithoutExtension(PathName);
            try{Label=SceneEditing.PartName(this.Workspace.Read(Game,PathName));}
            catch(Exception Error)when(Error is IOException or JsonException or InvalidDataException){Label+=" · 読み込めません";}
            var Item=new ComboBoxItem{Content=Label,Tag=PathName};
            this.ScenePartsBox.Items.Add(Item);
            if(PathName==Selected){this.ScenePartsBox.SelectedItem=Item;}
        }
        if(this.ScenePartsBox.SelectedIndex<0&&this.ScenePartsBox.Items.Count>0){this.ScenePartsBox.SelectedIndex=0;}
    }

    private void ScenePartSelected(object Sender,SelectionChangedEventArgs Args){
        this.PlaceScenePartButton.IsEnabled=this.ScenePartsBox.SelectedItem!=null;
    }

    private void SaveScenePart(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game is not { } Game||this.ActiveNodeId is not { } Id){return;}
        var Scene=this.SceneForEdit();
        var Text=SceneEditing.CapturePart(Scene,Id);
        var PathName=$"Parts/{Guid.NewGuid():N}.part.json";
        var Part=this.Workspace.Save(Game,PathName,Text,"new");
        this.LibraryFiles=this.Workspace.Inspect(Game).Files.ToArray();
        this.ApplyFileFilter(Scene.Path);
        this.RefreshSceneParts(PathName);
        this.Status.Text=SceneEditing.PartName(Part)+" を部品として保存しました。";
    });

    private void PlaceScenePart(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.Game is not { } Game||this.ScenePartsBox.SelectedItem is not ComboBoxItem {Tag:string PathName}){return;}
        var Scene=this.SceneForEdit();
        var (Text,Id)=SceneEditing.PlacePart(Scene,this.Workspace.Read(Game,PathName));
        this.ShowSceneEdit(Scene,Text,Id);
    });
}
