using System.Text.Json;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage {
    private readonly Dictionary<(string Game,string Path),Stack<ExternalSceneUndo>> ExternalSceneHistory=new();
    private readonly Dictionary<(string Game,string Path),ExternalSceneDraft> ExternalSceneDrafts=new();
    private CancellationTokenSource? StudioConnectionLifetime;
    private Task StudioConnectionTask=Task.CompletedTask;
    private string StudioSession="";

    private void StartStudioConnection(string Game){
        this.StopStudioConnection();
        this.StudioConnectionLifetime=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.StudioSession=Guid.NewGuid().ToString("N");
        this.StudioConnectionTask=this.ListenForStudioRequests(
            this.StudioConnectionTask,this.Workspace.GameDirectory(Game),this.StudioConnectionLifetime.Token);
    }

    private void StopStudioConnection(){
        var Connection=this.StudioConnectionLifetime;
        this.StudioConnectionLifetime=null;
        Connection?.Cancel();
        Connection?.Dispose();
    }

    private async Task ListenForStudioRequests(Task Previous,string Directory,CancellationToken Token){
        try{
            await Previous;
            if(Token.IsCancellationRequested){return;}
            await StudioConnection.ListenAsync(Directory,this.DispatchStudioRequest,Token);
        }catch(Exception Error){
            if(!Token.IsCancellationRequested){this.DispatcherQueue.TryEnqueue(()=>this.ShowError(Error));}
        }
    }

    private Task<StudioResponse> DispatchStudioRequest(StudioRequest Request,CancellationToken Token){
        var Completion=new TaskCompletionSource<StudioResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        if(!this.DispatcherQueue.TryEnqueue(()=>{
            if(Token.IsCancellationRequested){Completion.TrySetCanceled(Token);return;}
            try{
                Completion.TrySetResult(this.ExecuteStudioRequest(Request));
            }catch(Exception Error){
                Completion.TrySetResult(new(null,Error.Message));
            }
        })){
            return Task.FromResult(new StudioResponse(null,"Studio は終了中です。"));
        }
        return Completion.Task.WaitAsync(Token);
    }

    private StudioResponse ExecuteStudioRequest(StudioRequest Request){
        if(this.Reviewing&&Request.Operation!="inspect"){throw new InvalidOperationException("Studio で変更を確認中です。");}
        var Scene=this.ReadLiveScene();
        var Revision=this.LiveSceneRevision(Scene);
        if(Request.Operation!="inspect"&&!string.Equals(Revision,Request.Revision,StringComparison.Ordinal)){
            throw new IOException("Studio のシーンが変更されました。最新の状態を取得してください。");
        }

        switch(Request.Operation){
            case "inspect":
                break;
            case "propose":
                if(Request.Edits is not {Length:>0} Proposed){throw new ArgumentException("編集操作を指定してください。");}
                this.BeginExternalReview(Scene,Proposed);
                break;
            case "apply":
                if(Request.Edits is not {Length:>0} Edits){throw new ArgumentException("編集操作を指定してください。");}
                this.ApplyExternalSceneEdit(Scene,Edits);
                break;
            case "undo":
                this.UndoLiveSceneEdit(Scene);
                break;
            case "save":
                this.Save();
                break;
            default:
                throw new InvalidOperationException("不明な Studio 操作です。");
        }
        Scene=this.ReadLiveScene();
        var Selection=this.ActiveNodeId;
        JsonElement? SelectedNode=null;
        if(Selection is not null){SelectedNode=JsonSerializer.SerializeToElement(SceneEditing.Inspect(Scene,Selection));}
        return new(new(Scene.Path,this.LiveSceneRevision(Scene),Selection,SceneEditing.Outline(Scene),SelectedNode),null);
    }

    private void BeginExternalReview(Document Scene,SceneEditOperation[] Edits){
        if(!this.IsEnabled){throw new InvalidOperationException("Studio が別の処理を実行しています。");}
        var Text=SceneEditing.ApplyBatch(Scene,Edits);
        if(Text==Scene.Text){return;}
        var Revision=this.LiveSceneRevision(Scene);
        var Game=this.Game;
        this.Reviewing=true;
        _=Review();

        async Task Review(){
            try{
                if((await this.ReviewChanges([(Scene,Text)])).Length==0){
                    this.Status.Text="MCP の提案を却下しました";
                    return;
                }
                if(this.Game!=Game||this.LiveSceneRevision(this.ReadLiveScene())!=Revision){
                    throw new IOException($"{Scene.Path} の編集中の状態が変更されました。現在のシーンを確認して再提案してください。");
                }
                if(this.Workspace.Read(Game!,Scene.Path).Revision!=Scene.Revision){
                    throw new IOException($"{Scene.Path} の保存内容が変更されました。編集中の内容を確認し、「設定とプロジェクト操作」の「再読込」で最新のシーンを開いてから再提案してください。");
                }
                this.ApplyExternalSceneEdit(Scene,Edits);
                this.Status.Text="MCP の提案を下書きに適用しました。保存して確定してください。";
            }catch(OperationCanceledException)when(this.Lifetime.IsCancellationRequested){}
            catch(Exception Error){this.ShowError(Error);}
            finally{this.Reviewing=false;}
        }
    }


    private Document ReadLiveScene(){
        if(this.Game is null||this.Current is not { } Scene||!IsScenePath(Scene.Path)){
            throw new InvalidOperationException("Studio で編集するシーンを開いてください。");
        }
        var Text=this.Code.Text;
        if(this.InspectorDirty&&this.ActiveNodeId is { } Selected){Text=this.InspectorText(Scene,Selected);}
        return Scene with{Text=Text};
    }

    private string LiveSceneRevision(Document Scene)=>this.StudioSession+"-"+StudioConnection.Revision(Scene);

    private void ApplyExternalSceneEdit(Document Scene,SceneEditOperation[] Edits){
        var Text=SceneEditing.ApplyBatch(Scene,Edits);
        var OriginalSelection=this.ActiveNodeId;
        this.DisplayExternalSceneEdit(Scene,Text,OriginalSelection);
        var Key=(this.Game!,Scene.Path);
        if(!this.ExternalSceneHistory.TryGetValue(Key,out var History)){
            History=new();
            this.ExternalSceneHistory.Add(Key,History);
        }
        History.Push(new(Scene.Text,Text,OriginalSelection));
        this.ExternalSceneDrafts[Key]=new(this.Current!,Text);
        this.UpdateExternalUndo();
    }

    private void UndoExternalSceneEdit(object Sender,RoutedEventArgs Args)=>
        this.Command(Sender,()=>this.UndoLiveSceneEdit(this.ReadLiveScene()));

    private void UndoLiveSceneEdit(Document Scene){
        if(!this.ExternalSceneHistory.TryGetValue((this.Game!,Scene.Path),out var History)||!History.TryPeek(out var Edit)){
            throw new InvalidOperationException("元に戻せる MCP 編集がありません。");
        }
        if(Scene.Text.ReplaceLineEndings("\n")!=Edit.After.ReplaceLineEndings("\n")){
            throw new IOException("MCP 編集の後にシーンが変更されています。");
        }
        this.DisplayExternalSceneEdit(Scene,Edit.Before,Edit.Selection);
        History.Pop();
        var Key=(this.Game!,Scene.Path);
        var Saved=this.Current!;
        if(Saved.Text.ReplaceLineEndings("\n")==Edit.Before.ReplaceLineEndings("\n")){this.ExternalSceneDrafts.Remove(Key);}
        else{this.ExternalSceneDrafts[Key]=new(Saved,Edit.Before);}
        this.UpdateExternalUndo();
    }

    private void DisplayExternalSceneEdit(Document Scene,string Text,string? Selection){
        var Entities=SceneEditing.Outline(Scene with{Text=Text});
        if(!Entities.Any(Node=>Node.Id==Selection)){Selection=Entities[0].Id;}
        this.ShowSceneEdit(Scene,Text,Selection!);
    }

    private void UpdateExternalUndo(){
        this.UndoMcpButton.IsEnabled=this.Game is { } Game&&this.Current is { } Scene&&
            this.ExternalSceneHistory.TryGetValue((Game,Scene.Path),out var Edits)&&Edits.Count!=0;
    }

    private bool RememberExternalDraft(){
        if(this.Game is not { } Game||this.Current is not { } Scene||
            !this.ExternalSceneDrafts.ContainsKey((Game,Scene.Path))){return false;}
        var Text=this.ReadLiveScene().Text;
        if(Text==Scene.Text){this.ExternalSceneDrafts.Remove((Game,Scene.Path));}
        else{this.ExternalSceneDrafts[(Game,Scene.Path)]=new(Scene,Text);}
        return true;
    }

    private sealed record ExternalSceneUndo(string Before,string After,string? Selection);
    private sealed record ExternalSceneDraft(Document Original,string Text);
}
