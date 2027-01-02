using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>シーンに置いた演出と、タイムラインのつなぎ。足す、選んだら開く、シーンと一緒に保存する。</summary>
public sealed partial class StudioPage{
    /// <summary>演出をシーンに置いている途中。置いた物が選ばれても、開き直さない。</summary>
    private bool PlacingTimeline;
    /// <summary>前に選んだ物。保存の後などの選び直しでは、窓を前に出さない。</summary>
    private string? LastChosenNode;

    private static string TimelineAssetOf(string Name)=>$"{DccTimelineDocument.Folder}/{Name}{DccTimelineDocument.RuntimeSuffix}";

    /// <summary>開いている演出の、ゲームが読む時間割。まだ保存していなければ null。</summary>
    private string? OpenTimelineAsset{
        get{
            if(this.Dcc.TimelineBar?.OpenedName is {} Name){return TimelineAssetOf(Name);}
            return null;
        }
    }

    private void AddSequence(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        this.CloseMenus();
        this.RequireOpenScene();
        this.LeaveTimeline(this.AddSequenceButton,this.CreateSequence);
    });

    /// <summary>空の演出を保存し、シーンに置いて開く。</summary>
    private void CreateSequence(){
        this.RequireOpenScene();
        var Name=DccAiCommandService.FreeTimelineName(this.CurrentGameDirectory(),T("演出","Sequence","Secuencia","演出","연출"),DccTimelineDocument.Suffix);
        this.ReplaceTimeline(new(){Sequence=new(){SequenceId=Name,LengthTicks=180}});
        this.Dcc.TimelineBar!.StartAs(Name);
        if(!this.SaveTimeline()){return;}
        this.ShowTimelineBeside();
        this.Status.Text=T($"「{Name}」をシーンに足しました。アウトライナーから、動かす物をタイムラインへ落としてください。",$"Added \"{Name}\" to the scene. Drag objects to animate from the Outliner onto the timeline.",$"«{Name}» añadida a la escena. Arrastra desde el Esquema los objetos a la línea de tiempo.",$"已将“{Name}”添加到场景。请从大纲把要驱动的对象拖到时间轴。",$"\"{Name}\"을(를) 씬에 추가했습니다. 아웃라이너에서 움직일 대상을 타임라인에 놓으세요.");
    }

    /// <summary>演出を置いた物を選んだら、その時間割を開く。ほかの物を選んだときは、編集中の演出を替えない。</summary>
    private void OpenChosenSequence(string Id){
        var Again=this.LastChosenNode==Id;
        this.LastChosenNode=Id;
        if(this.PlacingTimeline||Again||SceneEditing.SequenceAssetOf(this.Code.Text,Id) is not {} Asset){return;}
        if(string.Equals(Asset,this.OpenTimelineAsset,StringComparison.OrdinalIgnoreCase)){
            this.ShowTimelineBeside();
            this.SwitchTimelinePlayer(Id);
            return;
        }
        if(!Asset.EndsWith(DccTimelineDocument.RuntimeSuffix,StringComparison.OrdinalIgnoreCase)){
            this.Status.Text=T("この演出には、時間割（Sequence の Asset）が入っていません。","This sequence has no schedule (Sequence asset).","Esta secuencia no contiene programación (recurso Sequence).","此演出不包含时间表（Sequence 资源）。","이 연출에는 시간표(Sequence Asset)가 없습니다.");
            return;
        }
        var Name=Path.GetFileName(Asset)[..^DccTimelineDocument.RuntimeSuffix.Length];
        var Edited=DccRecipeFiles.Target(this.CurrentGameDirectory(),DccTimelineDocument.Folder,DccTimelineDocument.Suffix,Name);
        if(!string.Equals(Asset,TimelineAssetOf(Name),StringComparison.OrdinalIgnoreCase)||!File.Exists(Edited)){
            this.Status.Text=T($"「{Path.GetFileName(Asset)}」は手で書いた時間割なので、タイムラインでは開けません。コードで直してください。",$"\"{Path.GetFileName(Asset)}\" is a hand-written schedule and cannot be opened in the timeline. Edit it in code.",$"«{Path.GetFileName(Asset)}» es una programación escrita a mano y no se abre en la línea de tiempo. Edítala en el código.",$"“{Path.GetFileName(Asset)}”是手写的时间表，无法在时间轴中打开。请在代码中修改。",$"\"{Path.GetFileName(Asset)}\"은(는) 직접 작성한 시간표라 타임라인에서 열 수 없습니다. 코드에서 고치세요.");
            return;
        }
        FrameworkElement Anchor=this.Nodes;
        if(this.FindNode(Id) is {} Node){Anchor=Node.Row;}
        this.LeaveTimeline(Anchor,()=>{
            this.OpenTimeline(File.ReadAllText(Edited));
            this.Dcc.TimelineBar!.ShowOpened(Name);
            this.ChosenPlayer=Id;
            this.RefreshTimelineView();
            this.ShowTimelineInScene();
            this.ShowUnsaved();
            this.ShowTimelineBeside();
            this.Status.Text=T($"「{Name}」を開きました。",$"Opened \"{Name}\".",$"«{Name}» abierta.",$"已打开“{Name}”。",$"\"{Name}\"을(를) 열었습니다.");
        });
    }

    /// <summary>今の演出を閉じてよければ、続きを行う。保存していない変更があれば、どうするかを先に選ばせる。</summary>
    private void LeaveTimeline(FrameworkElement Anchor,Action Next){
        if(this.Dcc.TimelineBar is not {IsChanged:true}||this.Timeline.ToJson()==this.Dcc.TimelineKept){
            Next();
            return;
        }
        var Name=this.Timeline.Sequence.SequenceId;
        var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(360)};
        var Popup=Ui.Flyout(Panel);
        Panel.Children.Add(Ui.Text(T($"「{Name}」に、保存していない変更があります。",$"\"{Name}\" has unsaved changes.",$"«{Name}» tiene cambios sin guardar.",$"“{Name}”有未保存的更改。",$"\"{Name}\"에 저장하지 않은 변경이 있습니다.")));
        void Choice(string Icon,string Label,Action Work)=>Panel.Children.Add(Ui.Button(Icon,Label,()=>{
            Popup.Hide();
            DccRecipeBar.Attempt(Text=>this.Status.Text=Text,Work);
        }));
        Choice("save",T("保存して続ける","Save & continue","Guardar y seguir","保存并继续","저장하고 계속"),()=>{
            if(this.SaveTimeline(KeepsChoice:true)){Next();}
        });
        Choice("trash",T("捨てて続ける","Discard & continue","Descartar y seguir","放弃并继续","버리고 계속"),Next);
        Choice("close",T("やめる","Cancel","Cancelar","取消","취소"),()=>this.Status.Text=T($"「{Name}」の編集を続けます。",$"Still editing \"{Name}\".",$"Sigues editando «{Name}».",$"继续编辑“{Name}”。",$"\"{Name}\" 편집을 계속합니다."));
        Popup.ShowAt(Anchor);
    }

    /// <summary>タイムラインを、3D 画面を隠さない所に出す。同じ場所のタブになっていたら、下の広い窓の組か、3D 画面の下へ移す。</summary>
    private void ShowTimelineBeside(){
        this.SetCenter(Center.Timeline);
        if(!ReferenceEquals(this.Docks.Layout.GroupOf(TimelinePane),this.Docks.Layout.GroupOf(ViewportPane))){return;}
        var (Beside,Side)=(ViewportPane,DockSide.Bottom);
        foreach(var Low in new[]{ContentPane,LogPane}){
            if(this.Docks.WidthOf(Low)>=this.Docks.WidthOf(ViewportPane)*.75){
                (Beside,Side)=(Low,DockSide.Center);
                break;
            }
        }
        this.Docks.Place(TimelinePane,Beside,Side);
        this.Docks.Show(ViewportPane);
    }

    /// <summary>開いているシーンに置いてある演出を、変更があれば保存する。選んでいる物は変えない。</summary>
    /// <returns>保存できなかったら偽。保存する物がなければ真。</returns>
    private bool SavePlacedTimeline(){
        if(this.Dcc.TimelineBar is not {IsChanged:true}||this.OpenTimelineAsset is not {} Asset||this.Current is not {} Doc||!IsScenePath(Doc.Path)){return true;}
        this.FlushInspector();
        try{
            if(SceneEditing.SequencePlayerOf(this.Code.Text,Asset)==null){return true;}
        }catch(JsonException){
            // 書きかけのシーンは、シーンの保存の方で理由を知らせる。
            return true;
        }
        return this.SaveTimeline(KeepsChoice:true);
    }

    /// <summary>シーンに演出を置く。置き方が変わらなければ、シーンも履歴も変えない。</summary>
    private bool PlaceTimelineQuietly(Func<Document,(string Text,string Id)> Place,string Title,string AssetPath){
        if(this.Current is not {} Doc||!IsScenePath(Doc.Path)){return false;}
        this.RefreshFilesIfOpen();
        var Scene=this.SceneForEdit();
        var (Text,Id)=Place(Scene);
        if(!JsonNode.DeepEquals(JsonNode.Parse(Scene.Text),JsonNode.Parse(Text))){
            this.OpenDccHistory().TextEdited(Scene.Path,Scene.Text,Text);
            this.ShowSceneEdit(Scene,Text,this.ActiveNodeId??Id,"timeline",Title+T(" を配置"," placed"," colocado"," 已放置"," 배치"),AssetPath);
        }
        return true;
    }
}
