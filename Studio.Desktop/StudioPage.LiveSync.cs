using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Contracts;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Studio;

/// <summary>
/// 実行中のゲームウィンドウ（<see cref="PreparedGame"/>）とシーンビューの間で、
/// <see cref="Transform"/> を双方向にリアルタイム同期する。
/// ゲーム側からの動きは <see cref="GameView"/> の一時上書きとして描画し、
/// シーンの JSON ファイルは勝手に汚さない。
/// </summary>
public sealed partial class StudioPage{
    private LiveSyncServer? PreparedLiveSync;
    private LiveSyncServer? ActiveLiveSync;
    private readonly Dictionary<string,Dictionary<int,LiveSyncTransform>> LiveTransformsByScene=new(StringComparer.Ordinal);
    private string? CachedLiveExpandedText;
    private string? CachedLiveSceneName;
    private string[] CachedLivePaths=[];
    private Dictionary<string,int> CachedLivePathIndex=new(StringComparer.Ordinal);
    private RenderPreviewTransformOverride[] CachedLiveOverrides=[];
    private bool LiveOverridesDirty=true;
    private sealed record PlayModeSceneSnapshot(string MemoryText,string? DiskText,string? SelectedNodeId,(SceneEditEntry[] Entries,int Cursor)? History);
    private readonly Dictionary<string,PlayModeSceneSnapshot> PlayModeOriginalScenes=new(StringComparer.OrdinalIgnoreCase);
    private bool PlayModeActive;

    private void BeginPlayModeRevert(){
        if(this.PlayModeActive){return;}
        this.PlayModeActive=true;
        this.PlayModeOriginalScenes.Clear();
        if(this.Current is {} Doc&&IsScenePath(Doc.Path)){
            this.RecordPrePlayScene(Doc.Path,this.Code.Text);
        }
    }

    private void RecordPrePlayScene(string PathName,string BeforeText){
        if(!this.PlayModeActive||!IsScenePath(PathName)||this.PlayModeOriginalScenes.ContainsKey(PathName)){return;}
        string? DiskText=null;
        if(this.Game is {} Name){
            try{DiskText=this.Workspace.Read(Name,PathName).Text;}
            catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){Trace.WriteLine(Error.Message);}
        }
        var History=this.SceneHistories.TryGetValue(PathName,out var Found)?Found.Capture():((SceneEditEntry[],int)?)null;
        this.PlayModeOriginalScenes[PathName]=new(BeforeText,DiskText,this.ActiveNodeId,History);
    }

    /// <summary>ゲーム停止時に、実行中に行ったシーン編集（メモリ・ディスク保存分・履歴）を開始前へ戻す。</summary>
    private bool EndPlayModeAndRevert(){
        if(!this.PlayModeActive){return false;}
        this.PlayModeActive=false;
        var RevertedAny=false;
        foreach(var (PathName,Snapshot) in this.PlayModeOriginalScenes){
            if(this.Game is {} Name&&Snapshot.DiskText is {} DiskBefore){
                try{
                    var DiskNow=this.Workspace.Read(Name,PathName).Text;
                    if(!string.Equals(DiskNow,DiskBefore,StringComparison.Ordinal)){
                        this.Workspace.Save(Name,PathName,DiskBefore,"play-revert");
                        RevertedAny=true;
                    }
                }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){Trace.WriteLine(Error.Message);}
            }
            if(this.Current is {} Open&&string.Equals(Open.Path,PathName,StringComparison.OrdinalIgnoreCase)){
                var Changed=!string.Equals(this.Code.Text,Snapshot.MemoryText,StringComparison.Ordinal);
                if(Changed){
                    var Base=Snapshot.DiskText??Open.Text;
                    var Restored=Open with{Text=Snapshot.MemoryText};
                    this.Display(Restored);
                    this.Current=Open with{Text=Base};
                    this.DisplayedText=Base;
                    this.ShowUnsaved();
                    this.RefreshSceneViewport(Restored,Reload:true);
                    if(Snapshot.SelectedNodeId is {} Id&&this.FindNode(Id)!=null){this.SelectNode(Id);}
                    RevertedAny=true;
                }
            }
            if(Snapshot.History is {} SavedHistory){
                this.SceneHistoryFor(PathName).Restore(SavedHistory);
            }
        }
        this.PlayModeOriginalScenes.Clear();
        this.UpdateHistoryButton();
        return RevertedAny;
    }

    private LiveSyncServer CreatePreparedLiveSync(){
        this.PreparedLiveSync?.Dispose();
        var Server=new LiveSyncServer();
        this.PreparedLiveSync=Server;
        return Server;
    }

    private void DropPreparedLiveSync(){
        this.PreparedLiveSync?.Dispose();
        this.PreparedLiveSync=null;
    }

    private void AttachLiveSync(LiveSyncServer? Server){
        this.DetachLiveSync();
        if(Server is null){return;}
        this.ActiveLiveSync=Server;
        Server.SnapshotReceived+=this.OnLiveSyncSnapshot;
    }

    private void DetachLiveSync(){
        if(this.ActiveLiveSync is {} Old){
            Old.SnapshotReceived-=this.OnLiveSyncSnapshot;
            Old.Dispose();
            this.ActiveLiveSync=null;
        }
        if(this.LiveTransformsByScene.Count>0||this.CachedLiveOverrides.Length>0){
            this.LiveTransformsByScene.Clear();
            this.CachedLiveOverrides=[];
            this.LiveOverridesDirty=true;
            this.PushLiveOverridesToGameView();
        }
    }

    private void OnLiveSyncSnapshot(LiveSyncSnapshot Snapshot){
        this.DispatcherQueue.TryEnqueue(()=>{
            if(this.ActiveLiveSync is null){return;}
            var ChangedCurrent=false;
            var CurrentScene=this.CurrentLiveSceneName();
            foreach(var (Scene,Nodes) in Snapshot.Changed){
                if(!this.LiveTransformsByScene.TryGetValue(Scene,out var Map)){
                    this.LiveTransformsByScene[Scene]=Map=new();
                }
                foreach(var Node in Nodes){
                    Map[Node.Index]=Node.Transform;
                }
                if(string.Equals(Scene,CurrentScene,StringComparison.Ordinal)){ChangedCurrent=true;}
            }
            foreach(var Gone in Snapshot.Unloaded){
                if(this.LiveTransformsByScene.Remove(Gone)&&string.Equals(Gone,CurrentScene,StringComparison.Ordinal)){
                    ChangedCurrent=true;
                }
            }
            if(ChangedCurrent){
                this.LiveOverridesDirty=true;
                this.PushLiveOverridesToGameView();
            }
        });
    }

    private string? CurrentLiveSceneName(){
        if(this.ViewportDocument is not {} Doc){return null;}
        this.EnsureLiveNodeMap(this.ExpandScene(Doc.Text));
        return this.CachedLiveSceneName;
    }

    private void EnsureLiveNodeMap(string ExpandedScene){
        if(string.Equals(this.CachedLiveExpandedText,ExpandedScene,StringComparison.Ordinal)){return;}
        this.CachedLiveExpandedText=ExpandedScene;
        this.CachedLiveSceneName=null;
        this.CachedLivePaths=[];
        this.CachedLivePathIndex=new(StringComparer.Ordinal);
        this.LiveOverridesDirty=true;
        try{
            using var Doc=JsonDocument.Parse(ExpandedScene);
            var Root=Doc.RootElement;
            if(Root.TryGetProperty("namespace",out var NsEl)&&Root.TryGetProperty("className",out var ClsEl)){
                this.CachedLiveSceneName=NsEl.GetString()+"."+ClsEl.GetString();
            }
            if(!Root.TryGetProperty("root",out var RootNode)){return;}
            List<string> Paths=[];
            Dictionary<string,int> ByPath=new(StringComparer.Ordinal);
            void Visit(JsonElement Node,string Path){
                var Key=Path.Length==0?"(root)":Path;
                ByPath[Key]=Paths.Count;
                Paths.Add(Key);
                if(Node.TryGetProperty("children",out var Children)&&Children.ValueKind==JsonValueKind.Array){
                    var Index=0;
                    foreach(var Child in Children.EnumerateArray()){
                        Visit(Child,Path.Length==0?Index.ToString(CultureInfo.InvariantCulture):$"{Path}/{Index}");
                        Index++;
                    }
                }
            }
            Visit(RootNode,string.Empty);
            this.CachedLivePaths=[..Paths];
            this.CachedLivePathIndex=ByPath;
        }catch(Exception Error)when(Error is JsonException or InvalidOperationException){
            Trace.WriteLine(Error.Message);
        }
    }

    private RenderPreviewTransformOverride[] CurrentLiveOverrides(string ExpandedScene){
        if(this.ActiveLiveSync is null||this.LiveTransformsByScene.Count==0){return [];}
        this.EnsureLiveNodeMap(ExpandedScene);
        if(!this.LiveOverridesDirty){return this.CachedLiveOverrides;}
        this.LiveOverridesDirty=false;
        if(this.CachedLiveSceneName is not {} Name||!this.LiveTransformsByScene.TryGetValue(Name,out var Map)||Map.Count==0){
            this.CachedLiveOverrides=[];
            return [];
        }
        List<RenderPreviewTransformOverride> Result=new(Map.Count);
        foreach(var (Index,T) in Map){
            if((uint)Index>=(uint)this.CachedLivePaths.Length){continue;}
            Result.Add(new RenderPreviewTransformOverride{
                ObjectId=this.CachedLivePaths[Index],
                Position=[T.PosR,T.PosU,T.PosF],
                Rotation=[T.RotR,T.RotU,T.RotF,T.RotW],
                Scale=[T.ScaleR,T.ScaleU,T.ScaleF],
            });
        }
        this.CachedLiveOverrides=[..Result];
        return this.CachedLiveOverrides;
    }

    private void PushLiveOverridesToGameView(){
        if(this.RunningView is not {} View||this.ViewportDocument is not {} Doc){return;}
        var (Eye,_)=this.NavigationPreview.ViewPose;
        var (Yaw,Pitch)=this.NavigationPreview.ViewAngles;
        var Moment=new ViewportMoment(Eye,Yaw,Pitch,null,null,null,this.NavigationPreview.Lens);
        var Width=Math.Max(1,(int)this.NavigationPreview.ActualWidth);
        var Height=Math.Max(1,(int)this.NavigationPreview.ActualHeight);
        View.Ask(this.WantView(Moment,Doc.Text,Width,Height));
        this.NavigationPreview.Invalidate();
    }

    /// <summary>ギズモのドラッグ中の値を実行中ゲームへ即座に送る。</summary>
    private void SyncDragTransformToGame(RenderPreviewTransformOverride? Dragged){
        if(Dragged is null||this.ActiveLiveSync is not {} Server||this.ViewportDocument is not {} Doc){return;}
        this.EnsureLiveNodeMap(this.ExpandScene(Doc.Text));
        if(this.CachedLiveSceneName is not {} Scene||!this.CachedLivePathIndex.TryGetValue(Dragged.ObjectId,out var Index)){return;}
        var T=new LiveSyncTransform(
            Dragged.Position[0],Dragged.Position[1],Dragged.Position[2],
            Dragged.Rotation[0],Dragged.Rotation[1],Dragged.Rotation[2],Dragged.Rotation[3],
            Dragged.Scale[0],Dragged.Scale[1],Dragged.Scale[2]);
        if(!T.IsFinite){return;}
        Server.SendTransform(Scene,Index,T);
        if(this.LiveTransformsByScene.TryGetValue(Scene,out var Map)){
            Map[Index]=T;
            this.LiveOverridesDirty=true;
        }
    }

    /// <summary>シーン編集・詳細欄・元に戻す/やり直すで変わった Transform を実行中ゲームへ送る。</summary>
    private void SyncSceneDiffToGame(string BeforeText,string AfterText){
        if(this.ActiveLiveSync is not {} Server||string.Equals(BeforeText,AfterText,StringComparison.Ordinal)){return;}
        var BeforeExpanded=this.ExpandScene(BeforeText);
        var AfterExpanded=this.ExpandScene(AfterText);
        var Before=ReadSceneTransforms(BeforeExpanded);
        var After=ReadSceneTransforms(AfterExpanded);
        if(After.Scene is not {} Scene||Before.Transforms.Count!=After.Transforms.Count){return;}
        for(var Index=0;Index<After.Transforms.Count;Index++){
            var Prev=Before.Transforms[Index];
            var Next=After.Transforms[Index];
            if(Next is not {} Updated){continue;}
            if(Prev is {} Old&&Old.NearlyEquals(in Updated)){continue;}
            Server.SendTransform(Scene,Index,Updated);
            if(this.LiveTransformsByScene.TryGetValue(Scene,out var Map)){
                Map[Index]=Updated;
                this.LiveOverridesDirty=true;
            }
        }
    }

    private static (string? Scene,List<LiveSyncTransform?> Transforms) ReadSceneTransforms(string ExpandedScene){
        List<LiveSyncTransform?> List=[];
        try{
            using var Doc=JsonDocument.Parse(ExpandedScene);
            var Root=Doc.RootElement;
            string? Scene=null;
            if(Root.TryGetProperty("namespace",out var NsEl)&&Root.TryGetProperty("className",out var ClsEl)){
                Scene=NsEl.GetString()+"."+ClsEl.GetString();
            }
            if(!Root.TryGetProperty("root",out var RootNode)){return (Scene,List);}
            void Visit(JsonElement Node){
                LiveSyncTransform? Found=null;
                if(Node.TryGetProperty("components",out var Comps)&&Comps.ValueKind==JsonValueKind.Array){
                    foreach(var Comp in Comps.EnumerateArray()){
                        if(Comp.TryGetProperty("type",out var TypeEl)&&TypeEl.GetString()=="AIGameEngine.Entities.Transform"){
                            Found=ReadTransformMembers(Comp.TryGetProperty("members",out var Members)?Members:default);
                            break;
                        }
                    }
                }
                List.Add(Found);
                if(Node.TryGetProperty("children",out var Children)&&Children.ValueKind==JsonValueKind.Array){
                    foreach(var Child in Children.EnumerateArray()){Visit(Child);}
                }
            }
            Visit(RootNode);
            return (Scene,List);
        }catch(Exception Error)when(Error is JsonException or InvalidOperationException){
            return (null,[]);
        }
    }

    private static LiveSyncTransform? ReadTransformMembers(JsonElement Members){
        if(Members.ValueKind!=JsonValueKind.Object){
            return new LiveSyncTransform(0,0,0,0,0,0,1,1,1,1);
        }
        var (Pr,Pu,Pf)=ReadVec3(Members,"Position",0,0,0);
        var (Rr,Ru,Rf,Rw)=ReadQuat(Members,"Rotation");
        var (Sr,Su,Sf)=ReadVec3(Members,"Scale",1,1,1);
        var T=new LiveSyncTransform(Pr,Pu,Pf,Rr,Ru,Rf,Rw,Sr,Su,Sf);
        return T.IsFinite?T:null;
    }

    private static (float,float,float) ReadVec3(JsonElement Members,string Name,float DefR,float DefU,float DefF){
        if(!Members.TryGetProperty(Name,out var El)||El.ValueKind!=JsonValueKind.Object){return (DefR,DefU,DefF);}
        return (ReadScalar(El,"R",DefR),ReadScalar(El,"U",DefU),ReadScalar(El,"F",DefF));
    }

    private static (float,float,float,float) ReadQuat(JsonElement Members,string Name){
        if(!Members.TryGetProperty(Name,out var El)||El.ValueKind!=JsonValueKind.Object){return (0,0,0,1);}
        return (ReadScalar(El,"R",0),ReadScalar(El,"U",0),ReadScalar(El,"F",0),ReadScalar(El,"W",1));
    }

    private static float ReadScalar(JsonElement Obj,string Name,float Fallback){
        if(!Obj.TryGetProperty(Name,out var El)){return Fallback;}
        if(El.ValueKind==JsonValueKind.Number&&El.TryGetSingle(out var Num)){return Num;}
        if(El.ValueKind==JsonValueKind.String&&float.TryParse(El.GetString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var Parsed)){return Parsed;}
        return Fallback;
    }
}
