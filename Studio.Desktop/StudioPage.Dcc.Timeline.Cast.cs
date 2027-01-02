using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.ApplicationModel.DataTransfer;

namespace AIGameEngine.Studio;

/// <summary>役の相手。同じ時間割を何か所に置いても、選んだ演出の相手だけを替える。</summary>
public sealed partial class StudioPage{
    /// <summary>同じ時間割の演出がいくつもあるときに、最後に選んだ物。</summary>
    private string? ChosenPlayer;

    /// <summary>開いている時間割の役を決める、置いた演出。このシーンに置いていなければ null。</summary>
    private string? TimelinePlayerIn(string? Scene){
        if(Scene==null||this.OpenTimelineAsset is not {} Asset){return null;}
        return SceneEditing.SequencePlayerOf(Scene,Asset,this.ChosenPlayer);
    }

    /// <summary>同じ時間割の、選んだ方の演出に切り替える。時間割の編集中の変更は、そのまま残る。</summary>
    private void SwitchTimelinePlayer(string Id){
        if(this.TimelinePlayerIn(this.PeekScene()?.Text)==Id){
            this.ChosenPlayer=Id;
            return;
        }
        this.ChosenPlayer=Id;
        this.DropDrafts();
        this.RefreshTimelineView();
        this.ShowTimelineInScene();
        this.Status.Text=$"「{this.NodeDisplayName(Id)}」の役を出しました。時間割は、同じファイルを使うほかの演出と共通です。";
    }

    // ---- 役の行に落とす ----

    /// <summary>役の名前の行に落とした物は、新しい役にせず、その役の相手にする。</summary>
    private void AcceptActor(Grid Line,string Role){
        void Mark(bool Over){
            var Color="UiCell";
            if(Over){Color="UiFocus";}
            ((Border)Line.Children[0]).Background=Ui.Brush(Color);
        }
        void Over(object Sender,DragEventArgs Args){
            if(this.DraggedNode==null||!Args.DataView.Contains(DragNodeFormat)){return;}
            Args.AcceptedOperation=DataPackageOperation.Link;
            Args.DragUIOverride.Caption=$"「{Role}」の役にする";
            Args.Handled=true;
            this.MarkTimelineDrop(false);
            Mark(true);
        }
        Line.AllowDrop=true;
        Line.DragEnter+=Over;
        Line.DragOver+=Over;
        Line.DragLeave+=(_,_)=>Mark(false);
        Line.Drop+=(Sender,Args)=>{
            Mark(false);
            if(this.DraggedNode is not {} Entry||!Args.DataView.Contains(DragNodeFormat)){return;}
            Args.Handled=true;
            this.DraggedNode=null;
            this.Command(Sender,()=>this.RecastRole(Role,Entry.Id));
        };
    }

    // ---- 相手を決める ----

    private string RequirePlayer(Document Scene)=>this.TimelinePlayerIn(Scene.Text)??throw new InvalidOperationException("この演出は、まだシーンに置いていません。先に「保存して置く」を押してください。");

    private void RecastRole(string Role,string NodeId){
        var Scene=this.SceneForEdit();
        var (Before,Title)=(this.Timeline.ToJson(),this.NodeDisplayName(NodeId));
        var Found=DccTimelineCast.Recast(Scene,this.Timeline,this.RequirePlayer(Scene),Role,NodeId);
        if(Found.Text==Scene.Text){
            this.SelectNode(NodeId);
            this.Status.Text=$"「{Title}」は、もう「{Role}」の役です。";
            return;
        }
        this.ShowCast(Scene,Found.Text,NodeId,$"「{Role}」を {Title} にする",Before);
        this.Status.Text=$"「{Role}」の役を「{Title}」にしました。"+Found.Note;
    }

    private void ReleaseRole(string Role){
        var Scene=this.SceneForEdit();
        var Player=this.RequirePlayer(Scene);
        this.ShowCast(Scene,DccTimelineCast.Release(Scene,Player,Role),this.ActiveNodeId??Player,$"「{Role}」の相手を外す",this.Timeline.ToJson());
        this.Status.Text=$"「{Role}」の相手を外しました。キーは残っています。この演出では、だれも動きません。";
    }

    private void ChangeRoleStart(string Role,bool FromStart){
        var Scene=this.SceneForEdit();
        var (Before,Player)=(this.Timeline.ToJson(),this.RequirePlayer(Scene));
        this.ShowCast(Scene,DccTimelineCast.SetStart(Scene,this.Timeline,Player,Role,FromStart),this.ActiveNodeId??Player,$"「{Role}」の位置の基準",Before);
        var How="時間割に書いた場所へ、そのまま動きます。";
        if(FromStart){How="演出が始まった時の姿から動きます。";}
        this.Status.Text=$"「{Role}」は、"+How;
    }

    /// <param name="Before">相手を替える前の時間割。手本の向きを覚えて変わっていれば、履歴と未保存の印を付ける。</param>
    private void ShowCast(Document Scene,string Text,string Id,string Title,string Before){
        this.DropDrafts();
        this.ShowSceneEdit(Scene,Text,Id,"timeline",Title,this.TimelineSequence.SequenceId);
        this.DropDrafts();
        if(this.Timeline.ToJson()!=Before){
            this.TimelineEdited(Title);
            return;
        }
        this.RefreshTimelineView();
        this.ShowTimelineInScene();
    }

    /// <summary>行の人の印。選んでいる物にする、外す、位置の基準を選ぶ。</summary>
    private void AskActor(Button From,DccTimelineRow Row){
        var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(280)};
        var Popup=Ui.Flyout(Panel);
        void Choice(string Icon,string Label,Action Work)=>Panel.Children.Add(Ui.Button(Icon,Label,()=>{
            Popup.Hide();
            DccRecipeBar.Attempt(Text=>this.Status.Text=Text,Work);
        }));
        Panel.Children.Add(Ui.Text($"「{Row.Role}」の相手。アウトライナーの物を、この行に落としても替えられます。",Quiet:true));
        if(this.ActiveNodeId is {} Chosen&&this.FindNode(Chosen)?.Entry.Parent!=null){
            Choice("person",$"「{this.NodeDisplayName(Chosen)}」にする",()=>this.RecastRole(Row.Role,Chosen));
        }
        Choice("close","だれもやらない",()=>this.ReleaseRole(Row.Role));
        var Start=new CheckBox{Content="始まった時の姿から動かす",IsChecked=Row.FromStart};
        ToolTipService.SetToolTip(Start,"位置、回転、大きさを、0 秒からの変化として動かします。場所や向きの違う物にも、同じ動きを使えます。");
        Start.Click+=(_,_)=>DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>this.ChangeRoleStart(Row.Role,Start.IsChecked==true));
        Panel.Children.Add(Start);
        // 基準を替えると行を作り直すので、行のボタンではなく、消えない板に付ける。
        var Place=From.TransformToVisual(this.TimelineTracks).TransformPoint(new(0,From.ActualHeight));
        Popup.ShowAt(this.TimelineTracks,new FlyoutShowOptions{Position=Place});
    }

    // ---- アウトライナー ----

    /// <summary>演出の下の役は、「扉 → 正面の扉」のように、相手の名前も出す。</summary>
    private void ShowRoleActors(string Scene){
        var Labels=SceneEditing.SequenceRoleLabels(Scene);
        foreach(var Node in this.NodeRows){
            if(!Labels.TryGetValue(Node.Entry.Id,out var Text)){continue;}
            Node.Label.Text=Text;
            ToolTipService.SetToolTip(Node.Label,Text);
        }
    }
}
