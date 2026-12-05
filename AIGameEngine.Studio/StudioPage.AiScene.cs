using AIGameEngine.Authoring;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private CancellationTokenSource?AiSceneRequest;
    private async void ProposeAiScene(object Sender,RoutedEventArgs Args){
        var Request=this.Prompt.Text.Trim();
        if(Request.Length==0||this.AiSceneRequest!=null||this.Reviewing){return;}
        if(this.Game is not{}Game||this.Current is not{}Current||!IsScenePath(Current.Path)){
            this.Status.Text="編集するシーンを開いてください。";
            return;
        }
        using var Lifetime=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.AiSceneRequest=Lifetime;
        this.SetAiRequestButtons(true);
        var OwnReview=false;
        AppendAiSceneHistory("あなた　"+Request);
        try{
            this.FlushInspector();
            var Scene=Current with{Text=this.Code.Text};
            var Selected=this.ActiveNodeId;
            var Assets=this.ReadAiSceneAssets(Game);
            var Instructions=SceneEditing.DescribeAiRequest(Scene,Selected,Assets,Request);
            IAiScenePlanner Planner=CodexScenePlanner.FromEnvironment();
            this.Status.Text="Codex CLI を起動中…";
            var Response=await Planner.ProposeAsync(Instructions,new Progress<string>(Message=>{
                if(this.AiSceneRequest==Lifetime&&this.CancelAiSceneButton.IsEnabled){this.Status.Text=Message;}
            }),Lifetime.Token);
            Lifetime.Token.ThrowIfCancellationRequested();
            this.CancelAiSceneButton.IsEnabled=false;
            var Preview=SceneEditing.PreviewAiPlan(Scene,Selected,Assets,Response,
                PathName=>this.Workspace.Read(Game,PathName),PathName=>this.Workspace.IsAiSceneAssetAvailable(Game,PathName));
            AppendAiSceneHistory("AI　"+Preview.Message);
            if(Preview.Text==Scene.Text){
                this.Status.Text="シーンへの変更はありません。";
                return;
            }
            AppendAiSceneHistory("Studio が検証した操作\n"+Preview.Summary);
            RequireCurrentScene();
            if(this.Reviewing){throw new InvalidOperationException("Studio で別の変更を確認中です。");}
            this.Reviewing=true;
            OwnReview=true;
            this.Status.Text="AI のシーンプランを確認中…";
            var Review=new TextBox{
                IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=245,
                Text=Scene.Path+"\n\n"+Preview.Summary
            };
            if(!await this.ConfirmReview(Review,"一括適用")){
                AppendAiSceneHistory("プランを破棄しました。");
                this.Status.Text="AI プランを破棄しました。";
                return;
            }
            Lifetime.Token.ThrowIfCancellationRequested();
            RequireCurrentScene();
            if(!Assets.SequenceEqual(this.ReadAiSceneAssets(Game))||
                Preview.Parts.Any(Part=>this.Workspace.Read(Game,Part.Path).Revision!=Part.Revision)||
                Preview.PartAssets.Any(PathName=>!this.Workspace.IsAiSceneAssetAvailable(Game,PathName))){
                throw new IOException("アセット一覧が変わりました。プランを作り直してください。");
            }
            var BeforeSelection=this.ActiveNodeId;
            try{
                this.ShowSceneDraft(Scene,Preview.Text,Preview.Selection);
            }catch{
                this.ShowSceneDraft(Scene,Scene.Text,BeforeSelection);
                throw;
            }
            this.SceneHistory.Record(Scene.Text,this.Code.Text,BeforeSelection,Preview.Selection);
            this.UpdateDocumentState();
            if(this.Prompt.Text.Trim()==Request){this.Prompt.Text="";}
            AppendAiSceneHistory("適用済み　"+Scene.Path+" · 通常のシーン履歴から元に戻せます。");
            this.Status.Text="AI の変更をシーンの下書きに適用しました。";
            void RequireCurrentScene(){
                if(this.Game!=Game||this.Current is not{}Now||Now.Path!=Scene.Path||Now.Revision!=Scene.Revision||
                    this.Code.Text!=Scene.Text||this.InspectorDirty||
                    this.Workspace.Read(Game,Scene.Path).Revision!=Scene.Revision){
                    throw new IOException("プランの作成中にシーンが変わりました。プランを作り直してください。");
                }
            }
        }catch(OperationCanceledException)when(Lifetime.IsCancellationRequested){
            this.Status.Text="AI のプラン作成を取り消しました。";
            AppendAiSceneHistory(this.Status.Text);
        }catch(Exception Error){
            this.ShowError(Error);
            AppendAiSceneHistory("プランは適用されませんでした。 "+Error.Message);
        }finally{
            if(OwnReview){this.Reviewing=false;}
            this.AiSceneRequest=null;
            this.SetAiRequestButtons(false);
        }
    }
    private void CancelAiScene(object Sender,RoutedEventArgs Args)=>this.AiSceneRequest?.Cancel();
    private AiSceneAsset[]ReadAiSceneAssets(string Game){
        var Sources=this.Workspace.ImportedAssets(Game);
        var Files=Sources.SelectMany(Source=>Source.Children)
            .Where(Asset=>Asset.AssetPath!=null)
            .Select(Asset=>{
                string 種類;
                if(Asset.Kind==ImportedAsset.AudioKind){
                    種類="audio";
                }else if(SceneEditing.IsCollisionMeshAssetPath(Asset.AssetPath!)&&Asset.AnimationModelPath==null){
                    種類="mesh";
                }else{
                    種類="other";
                }
                return new AiSceneAsset(Asset.AssetPath!,Asset.Name,種類,Asset.HasSkin);
            })
            .Where(Asset=>this.Workspace.IsAiSceneAssetAvailable(Game,Asset.Path));
        var Materials=Sources.SelectMany(Source=>Source.Children.Where(Asset=>Asset.Kind=="マテリアル")
            .Select(Asset=>new AiSceneAsset(Source.Id+"/"+Asset.Id,Asset.Name,"material")));
        var Parts=this.ScenePartsBox.Items.OfType<ComboBoxItem>().Where(Item=>Item.Tag is string&&Item.Content is string)
            .Select(Item=>new AiSceneAsset((string)Item.Tag,(string)Item.Content,"scene_part"));
        return Files.Concat(Materials).Concat(Parts).Distinct()
            .OrderBy(Asset=>{
                if(Asset.Kind is"mesh"or"audio"){
                    return 0;
                }else{
                    return 1;
                }
            })
            .ThenBy(Asset=>Asset.Path,StringComparer.Ordinal).ToArray();
    }
    private void AppendAiSceneHistory(string Message){
        const int Limit=64_000;
        var Text=this.History.Text+"\n\n"+Message;
        if(Text.Length<=Limit){
            this.History.Text=Text;
        }else{
            this.History.Text=Text[^Limit..];
        }
    }
}
