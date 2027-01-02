using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.ApplicationModel.DataTransfer;
using static AIGameEngine.Contracts.UiText;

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
        this.Status.Text=T($"「{this.NodeDisplayName(Id)}」の役を出しました。時間割は、同じファイルを使うほかの演出と共通です。",$"Showing the roles of “{this.NodeDisplayName(Id)}”. The schedule is shared with other sequences that use the same file.",$"Mostrando los papeles de «{this.NodeDisplayName(Id)}». La programación se comparte con las demás secuencias que usan el mismo archivo.",$"已显示“{this.NodeDisplayName(Id)}”的角色。时间表与使用同一文件的其他演出共用。",$"‘{this.NodeDisplayName(Id)}’의 역할을 표시했습니다. 시간표는 같은 파일을 쓰는 다른 연출과 공유합니다.");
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
            Args.DragUIOverride.Caption=T($"「{Role}」の役にする",$"Cast as “{Role}”",$"Asignar al papel «{Role}»",$"设为“{Role}”角色",$"‘{Role}’ 역할로 정하기");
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

    private string RequirePlayer(Document Scene)=>this.TimelinePlayerIn(Scene.Text)??throw new InvalidOperationException(T("この演出は、まだシーンに置いていません。先に「保存して置く」を押してください。","This sequence is not in the scene yet. Press \"Save and place\" first.","Esta secuencia aún no está en la escena. Pulse primero «Guardar y colocar».","该演出尚未放入场景。请先按“保存并放置”。","이 연출은 아직 씬에 놓지 않았습니다. 먼저 ‘저장하고 놓기’를 누르세요."));

    private void RecastRole(string Role,string NodeId){
        var Scene=this.SceneForEdit();
        var (Before,Title)=(this.Timeline.ToJson(),this.NodeDisplayName(NodeId));
        var Found=DccTimelineCast.Recast(Scene,this.Timeline,this.RequirePlayer(Scene),Role,NodeId);
        if(Found.Text==Scene.Text){
            this.SelectNode(NodeId);
            this.Status.Text=T($"「{Title}」は、もう「{Role}」の役です。",$"“{Title}” already plays “{Role}”.",$"«{Title}» ya interpreta «{Role}».",$"“{Title}”已经是“{Role}”角色。",$"‘{Title}’은(는) 이미 ‘{Role}’ 역할입니다.");
            return;
        }
        this.ShowCast(Scene,Found.Text,NodeId,T($"「{Role}」を {Title} にする",$"Cast {Title} as “{Role}”",$"Asignar {Title} a «{Role}»",$"将 {Title} 设为“{Role}”",$"‘{Role}’을(를) {Title}(으)로"),Before);
        this.Status.Text=T($"「{Role}」の役を「{Title}」にしました。",$"“{Title}” now plays “{Role}”. ",$"«{Title}» ahora interpreta «{Role}». ",$"已将“{Title}”设为“{Role}”角色。",$"‘{Role}’ 역할을 ‘{Title}’(으)로 정했습니다. ")+Found.Note;
    }

    private void ReleaseRole(string Role){
        var Scene=this.SceneForEdit();
        var Player=this.RequirePlayer(Scene);
        this.ShowCast(Scene,DccTimelineCast.Release(Scene,Player,Role),this.ActiveNodeId??Player,T($"「{Role}」の相手を外す",$"Clear the actor of “{Role}”",$"Quitar el actor de «{Role}»",$"移除“{Role}”的对象",$"‘{Role}’의 상대 빼기"),this.Timeline.ToJson());
        this.Status.Text=T($"「{Role}」の相手を外しました。キーは残っています。この演出では、だれも動きません。",$"Cleared the actor of “{Role}”. The keys remain. Nothing moves for it in this sequence.",$"Se quitó el actor de «{Role}». Las claves se conservan. En esta secuencia nadie se mueve.",$"已移除“{Role}”的对象。关键帧保留。本演出中无人移动。",$"‘{Role}’의 상대를 뺐습니다. 키는 남아 있습니다. 이 연출에서는 아무도 움직이지 않습니다.");
    }

    private void ChangeRoleStart(string Role,bool FromStart){
        var Scene=this.SceneForEdit();
        var (Before,Player)=(this.Timeline.ToJson(),this.RequirePlayer(Scene));
        this.ShowCast(Scene,DccTimelineCast.SetStart(Scene,this.Timeline,Player,Role,FromStart),this.ActiveNodeId??Player,T($"「{Role}」の位置の基準",$"Position basis of “{Role}”",$"Base de posición de «{Role}»",$"“{Role}”的位置基准",$"‘{Role}’의 위치 기준"),Before);
        var How=T("時間割に書いた場所へ、そのまま動きます。","it moves to the places written in the schedule.","se mueve a los lugares escritos en la programación.","直接移动到时间表所写的位置。","시간표에 적힌 위치로 그대로 움직입니다.");
        if(FromStart){How=T("演出が始まった時の姿から動きます。","it moves from its pose at the start of the sequence.","se mueve desde su pose al inicio de la secuencia.","从演出开始时的姿态移动。","연출이 시작할 때의 자세에서 움직입니다.");}
        this.Status.Text=T($"「{Role}」は、",$"“{Role}”: ",$"«{Role}»: ",$"“{Role}”：",$"‘{Role}’: ")+How;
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
        Panel.Children.Add(Ui.Text(T($"「{Row.Role}」の相手。アウトライナーの物を、この行に落としても替えられます。",$"Actor of “{Row.Role}”. You can also drop an Outliner object on this row.",$"Actor de «{Row.Role}». También puede soltar un objeto del Esquema en esta fila.",$"“{Row.Role}”的对象。也可以把大纲中的对象拖到此行。",$"‘{Row.Role}’의 상대. 아웃라이너의 오브젝트를 이 줄에 놓아도 바꿀 수 있습니다."),Quiet:true));
        if(this.ActiveNodeId is {} Chosen&&this.FindNode(Chosen)?.Entry.Parent!=null){
            Choice("person",T($"「{this.NodeDisplayName(Chosen)}」にする",$"Use “{this.NodeDisplayName(Chosen)}”",$"Usar «{this.NodeDisplayName(Chosen)}»",$"设为“{this.NodeDisplayName(Chosen)}”",$"‘{this.NodeDisplayName(Chosen)}’(으)로"),()=>this.RecastRole(Row.Role,Chosen));
        }
        Choice("close",T("だれもやらない","No one","Nadie","无人扮演","맡지 않음"),()=>this.ReleaseRole(Row.Role));
        var Start=new CheckBox{Content=T("始まった時の姿から動かす","Move from start pose","Mover desde la pose inicial","从开始姿态移动","시작 자세에서 움직이기"),IsChecked=Row.FromStart};
        ToolTipService.SetToolTip(Start,T("位置、回転、大きさを、0 秒からの変化として動かします。場所や向きの違う物にも、同じ動きを使えます。","Applies position, rotation and scale as changes from 0 s, so the same motion works on objects placed or facing differently.","Aplica posición, rotación y escala como cambios desde 0 s; el mismo movimiento sirve para objetos en otro lugar u orientación.","把位置、旋转、缩放作为相对 0 秒的变化来移动。位置或朝向不同的对象也能用同一动作。","위치·회전·크기를 0초부터의 변화로 움직입니다. 위치나 방향이 다른 오브젝트에도 같은 움직임을 쓸 수 있습니다."));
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
