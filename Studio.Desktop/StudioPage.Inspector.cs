using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>選んだ物を詳細に出し、欄の変更をシーンの JSON へ反映する。</summary>
public sealed partial class StudioPage{
    /// <summary>詳細の 1 つの値。<see cref="Edit"/> は、シーンに書く変更がなければ null を返す。</summary>
    /// <param name="Accept">変更をシーンへ書いた後に、比べ元を今の値へ進める。</param>
    private sealed record MemberField(Func<SceneMemberEdit?> Edit,Action Accept);
    private readonly List<MemberField> Fields=[];
    private string? ActiveNodeId;
    /// <summary>詳細の欄に、まだコードへ書いていない変更があるか。通知の順序に左右されないよう、毎回中身を比べる。</summary>
    private bool InspectorDirty{
        get{
            try{return this.Fields.Any(Field=>Field.Edit()!=null);}
            // 読めない値が入っている。保存のときに理由を示せるよう、変更として扱う。
            catch(Exception Error)when(Error is InvalidDataException or JsonException or InvalidOperationException or FormatException or ArgumentException){return true;}
        }
    }
    /// <summary>描画に、まだ保存していない欄の値が出ているか。</summary>
    private bool InspectorPreviewed;
    private bool ChangingNode;
    private int InspectorPreviewVersion;

    private void ClearInspector(){
        this.InspectorPreviewVersion++;
        this.StopParticlePreview();
        this.EndRename=null;
        this.ActiveNodeId=null;
        this.ShowNodeCount();
        this.InspectorPreviewed=false;
        this.Fields.Clear();
        this.ShowUnsaved();
        this.Lines.Clear();
        this.ComponentCards.Children.Clear();
        this.EntityTitle.Text="";
        this.EntityHead.Visibility=Visibility.Collapsed;
        this.CatalogNotice.Text=T("シーンか一覧から、編集するものを選んでください。","Select something in the scene or the list to edit.","Selecciona en la escena o en la lista lo que quieras editar.","请从场景或列表中选择要编辑的内容。","씬이나 목록에서 편집할 것을 선택하세요.");
        this.CatalogNotice.Visibility=Visibility.Visible;
        this.AllowBoxCollider(false);
        this.InspectEntityBlenderObject(null);
        this.UpdateNodeTools(null,[]);
        this.UpdateDccContext(AIGameEngine.Authoring.Dcc.DccSelectionKind.SceneObject);
        this.HighlightSceneNode();
    }
    private void AllowBoxCollider(bool Allow){
        this.AddBoxColliderButton.IsEnabled=Allow;
        this.AddBoxColliderButton.Visibility=Allow?Visibility.Visible:Visibility.Collapsed;
    }
    private Document SceneForEdit(){
        if(this.Current is {} Current&&IsScenePath(Current.Path)){
            this.FlushInspector();
            return Current with{Text=this.Code.Text};
        }
        if(this.Game==null||this.OpenScenePath==null){throw new InvalidOperationException(T("シーンを開いてください。","Open a scene.","Abre una escena.","请打开场景。","씬을 여세요."));}
        this.SavePending();
        return this.Workspace.Read(this.Game,this.OpenScenePath);
    }
    private void ShowSceneEdit(Document Scene,string Text,string Id,string Icon="edit",string? Title=null,string? Detail=null){
        var BeforeText=Scene.Text;
        this.RecordPrePlayScene(Scene.Path,BeforeText);
        var BeforeNodeId=this.ActiveNodeId;
        var Saved=this.Current is {} Current&&Current.Path==Scene.Path?Current:Scene;
        // 編集後の文字から一覧を作り直す。保存済みの版と、未保存の印は残す。
        this.Display(Scene with{Text=Text});
        this.Current=Saved;
        this.DisplayedText=Saved.Text;
        this.ShowUnsaved();
        this.ShowEditedScene();
        this.SelectNode(Id);
        var EntryTitle=Title??(this.NodeDisplayName(Id)+T(" を編集"," (edit)"," (edición)"," 编辑"," 편집"));
        var EntryDetail=Detail??Scene.Path;
        this.RecordSceneHistory(Scene.Path,Icon,EntryTitle,EntryDetail,BeforeText,Text,Id,BeforeNodeId);
        this.SyncSceneDiffToGame(BeforeText,Text);
        this.Status.Text=T("シーンを編集しました · ","Scene edited · ","Escena editada · ","已编辑场景 · ","씬을 편집했습니다 · ")+Scene.Path;
    }
    private void AddFloor(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Scene=this.SceneForEdit();
        var (Text,Id)=SceneEditing.AddFloor(Scene);
        this.ShowSceneEdit(Scene,Text,Id,"floor",T("床を追加","Add floor","Añadir suelo","添加地面","바닥 추가"),"Floor");
    });
    private void AddBoxCollider(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.ActiveNodeId is not {} Id){throw new InvalidOperationException(T("対象ノードを選択してください。","Select a target node.","Selecciona el nodo de destino.","请选择目标节点。","대상 노드를 선택하세요."));}
        var Scene=this.SceneForEdit();
        this.ShowSceneEdit(Scene,SceneEditing.AddBoxCollider(Scene,Id),Id,"cube",this.NodeDisplayName(Id)+T(" に当たりを追加"," (add collider)"," (añadir colisión)"," 添加碰撞"," 충돌체 추가"),"BoxCollider");
    });
    private void NodeSelected(object Sender,SelectionChangedEventArgs Args){
        if(this.ChangingNode||this.Nodes.SelectedItem is not Grid Row||Row.Tag is not SceneEntry Node||this.Current==null){return;}
        try{
            if(!IsScenePath(this.Current.Path)&&this.OpenScenePath is {} ScenePath){
                this.SavePending();
                var Scene=this.Workspace.Read(this.Game!,ScenePath);
                this.Display(Scene);
                this.ShowEditedScene();
                this.SelectNode(Node.Id);
                return;
            }
            this.FlushInspector();
            this.ShowNode(Node.Id);
            if(this.SelectedOutline!=null){this.Feedback("select",this.SelectedOutline);}
            this.OpenChosenSequence(Node.Id);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.ChangingNode=true;
            try{this.Nodes.SelectedItem=this.FindNode(this.ActiveNodeId)?.Row;}
            finally{this.ChangingNode=false;}
            this.ShowError(Error);
        }
    }

    /// <summary>選んだ物の部品と値を、詳細に並べる。</summary>
    private void ShowNode(string Id){
        if(this.Current is not {} Doc||this.FindNode(Id) is not {} Node){return;}
        var Data=SceneEditing.Inspect(Doc with{Text=this.Code.Text},Id);
        var Components=(Data["components"] as JsonArray??[]).OfType<JsonObject>().ToArray();
        if(this.SelectedOutline!=null){this.SelectedOutline.Visibility=Visibility.Collapsed;}
        this.ClearInspector();
        this.ActiveNodeId=Id;
        this.ShowNodeCount();
        this.SelectedOutline=(Border)Node.Row.Children[0];
        this.SelectedOutline.Visibility=Visibility.Visible;
        this.SelectedOutline.Opacity=1;
        this.EntityTitle.Text=Node.Entry.Name;
        this.EntityIcon.Kind=Node.Icon;
        this.EntityHead.Visibility=Visibility.Visible;
        this.CatalogNotice.Text=T("まだビルドしていないため、シーンに書かれた値だけを出しています。ビルドすると、C# にあるすべての値が出ます。","Not built yet, so only values written in the scene are shown. After building, all values in C# appear.","Aún sin compilar: solo se muestran los valores escritos en la escena. Tras compilar salen todos los de C#.","尚未构建，仅显示场景中写明的值。构建后会显示 C# 中的全部值。","아직 빌드하지 않아 씬에 적힌 값만 표시합니다. 빌드하면 C#의 모든 값이 나옵니다.");
        if(this.CatalogStale){this.CatalogNotice.Text=T("ビルドに失敗しています。最後に成功したときの C# の値を出しています。","The build failed. Showing C# values from the last successful build.","La compilación falló. Se muestran los valores de C# del último éxito.","构建失败。显示最后一次成功时的 C# 值。","빌드에 실패했습니다. 마지막으로 성공했을 때의 C# 값을 표시합니다.");}
        this.CatalogNotice.Visibility=this.Catalog==null||this.CatalogStale?Visibility.Visible:Visibility.Collapsed;
        var ComponentTypeList=Components.Select(static C=>(string?)C["type"]).OfType<string>().ToArray();
        this.UpdateNodeTools(Node.Entry,ComponentTypeList);
        this.UpdateDccContextFromTypes(ComponentTypeList);
        this.HighlightSceneNode();
        this.AllowBoxCollider(Components.All(Component=>
            (string?)Component["type"] is not ("AIGameEngine.Runtime.Physics.Collider" or "AIGameEngine.Runtime.Physics.StaticMeshCollider")));
        var Mesh=Components.FirstOrDefault(Component=>
            (string?)Component["type"] is "AIGameEngine.Runtime.Windows.StaticMesh" or "AIGameEngine.Runtime.Animation.SkeletalMesh");
        this.InspectEntityBlenderObject((string?)Mesh?["members"]?["AssetPath"]);
        // 前に開いた部品がこの物に 1 つもなければ、最初の部品を開く。
        var Known=Components.Any(Component=>this.OpenParts.Contains(((string)Component["type"]!).Split('.')[^1]));
        foreach(var Component in Components){this.AddPart(Component,Data,!Known&&Component==Components[0]);}
    }

    /// <summary>C# の型の一覧が変わったとき、入力した値を保ったまま欄を作り直す。</summary>
    private void RefreshDetail(){
        if(this.ActiveNodeId is not {} Id){
            this.DetailWaiting=false;
            return;
        }
        // 入力中の文字は、読めた分しか値に入っていない。作り直すと、残りが消える。
        this.DetailWaiting=this.TypingDetail;
        if(this.DetailWaiting){
            this.RefreshDetailLater();
            return;
        }
        try{
            this.FlushInspector();
            // コードの欄でシーンを書いている途中なら、読めるようになるまで待つ。
            JsonDocument.Parse(this.Code.Text).Dispose();
        }catch(Exception Error)when(Error is IOException or InvalidDataException or JsonException or InvalidOperationException or FormatException or ArgumentException){
            // まだ値として読めない所がある。直してから作り直す。
            this.DetailWaiting=true;
            this.RefreshDetailLater();
            return;
        }
        this.ShowNode(Id);
    }
    /// <summary>型の一覧は新しいが、入力の途中なので、欄をまだ作り直していない。</summary>
    private bool DetailWaiting;

    private async void InspectorChanged(){
        this.ShowUnsaved();
        // 欄を作った直後にも通知が来る。中身が同じで描画も元のままなら、描き直さない。
        if(!this.InspectorDirty&&!this.InspectorPreviewed){return;}
        this.InspectorPreviewed=true;
        var Version=++this.InspectorPreviewVersion;
        if(!this.ViewportVisible){return;}
        try{
            await Task.Delay(220,this.Lifetime.Token);
            if(Version==this.InspectorPreviewVersion&&this.Current is {} Doc&&this.ActiveNodeId is {} Id){
                this.RefreshSceneViewport(Doc with{Text=this.InspectorText(Doc,Id)});
            }
        }catch(OperationCanceledException)when(this.Lifetime.IsCancellationRequested){}
        catch(Exception Error)when(Error is IOException or InvalidDataException or JsonException or InvalidOperationException){
            // 入力の途中か、コード側と食い違っている間は、前の表示を残す。
        }
    }
    private bool RefreshingDetail;
    /// <summary>入力かドラッグが終わるのを待って、欄を作り直す。</summary>
    private async void RefreshDetailLater(){
        if(this.RefreshingDetail){return;}
        this.RefreshingDetail=true;
        try{
            while(this.DetailWaiting){
                await Task.Delay(400,this.Lifetime.Token);
                if(this.DetailWaiting&&!this.TypingDetail){this.RefreshDetailInPlace();}
            }
        }catch(OperationCanceledException)when(this.Lifetime.IsCancellationRequested){}
        finally{this.RefreshingDetail=false;}
    }
    /// <summary>詳細の欄か名前に文字を入れているか、数値をドラッグしているか、色などを選ぶ小窓が開いている。マウスの下に出る説明の吹き出しは、入力ではないので数えない。</summary>
    private bool TypingDetail=>NumberCell.AnyDragging||this.EndRename!=null||Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(this.DialogRoot).Any(static Popup=>Popup.Child is not ToolTip)||(this.FocusedElement() is TextBox{IsReadOnly:false} Box&&Contains(this.ComponentView,Box));
    private string InspectorText(Document Doc,string Id){
        var Edits=this.Fields.Select(Field=>Field.Edit()).OfType<SceneMemberEdit>().ToArray();
        return Edits.Length>0?SceneEditing.EditMembers(Doc with{Text=this.Code.Text},Id,Edits):this.Code.Text;
    }
    private void FlushInspector(){
        if(!this.InspectorDirty||this.Current is not {} Doc||this.ActiveNodeId is not {} Id){return;}
        var BeforeText=this.Code.Text;
        var Edits=this.Fields.Select(Field=>Field.Edit()).OfType<SceneMemberEdit>().ToArray();
        var AfterText=Edits.Length>0?SceneEditing.EditMembers(Doc with{Text=BeforeText},Id,Edits):BeforeText;
        this.Code.Text=AfterText;
        foreach(var Field in this.Fields){Field.Accept();}
        if(IsScenePath(Doc.Path)&&AfterText!=BeforeText){
            this.RecordPrePlayScene(Doc.Path,BeforeText);
            var Detail=string.Join(" / ",Edits.Take(3).Select(E=>$"{E.Member}: {E.Before} → {E.After}"));
            if(Edits.Length>3){Detail+=T($" 他 {Edits.Length-3} 件",$" +{Edits.Length-3} more",$" y {Edits.Length-3} más",$" 等另外 {Edits.Length-3} 项",$" 외 {Edits.Length-3}건");}
            this.RecordSceneHistory(Doc.Path,"edit",this.NodeDisplayName(Id)+T(" を編集"," (edit)"," (edición)"," 编辑"," 편집"),Detail,BeforeText,AfterText,Id,Id);
            this.SyncSceneDiffToGame(BeforeText,AfterText);
        }
        // 待っていた描き直しは、欄を作り直すと取り消される。書いた値を、ここで 3D 画面に出す。
        if(this.ViewportVisible){this.RefreshSceneViewport(Doc with{Text=this.Code.Text});}
    }
}
