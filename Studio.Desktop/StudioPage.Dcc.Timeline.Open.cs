using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using System.Text.Json;
using System.Text.Json.Nodes;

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
        var Name=DccAiCommandService.FreeTimelineName(this.CurrentGameDirectory(),"演出",DccTimelineDocument.Suffix);
        this.ReplaceTimeline(new(){Sequence=new(){SequenceId=Name,LengthTicks=180}});
        this.Dcc.TimelineBar!.StartAs(Name);
        if(!this.SaveTimeline()){return;}
        this.ShowTimelineBeside();
        this.Status.Text=$"「{Name}」をシーンに足しました。アウトライナーから、動かす物をタイムラインへ落としてください。";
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
            this.Status.Text="この演出には、時間割（Sequence の Asset）が入っていません。";
            return;
        }
        var Name=Path.GetFileName(Asset)[..^DccTimelineDocument.RuntimeSuffix.Length];
        var Edited=DccRecipeFiles.Target(this.CurrentGameDirectory(),DccTimelineDocument.Folder,DccTimelineDocument.Suffix,Name);
        if(!string.Equals(Asset,TimelineAssetOf(Name),StringComparison.OrdinalIgnoreCase)||!File.Exists(Edited)){
            this.Status.Text=$"「{Path.GetFileName(Asset)}」は手で書いた時間割なので、タイムラインでは開けません。コードで直してください。";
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
            this.Status.Text=$"「{Name}」を開きました。";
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
        Panel.Children.Add(Ui.Text($"「{Name}」に、保存していない変更があります。"));
        void Choice(string Icon,string Label,Action Work)=>Panel.Children.Add(Ui.Button(Icon,Label,()=>{
            Popup.Hide();
            DccRecipeBar.Attempt(Text=>this.Status.Text=Text,Work);
        }));
        Choice("save","保存して続ける",()=>{
            if(this.SaveTimeline(KeepsChoice:true)){Next();}
        });
        Choice("trash","捨てて続ける",Next);
        Choice("close","やめる",()=>this.Status.Text=$"「{Name}」の編集を続けます。");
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
            this.ShowSceneEdit(Scene,Text,this.ActiveNodeId??Id,"timeline",Title+" を配置",AssetPath);
        }
        return true;
    }
}
