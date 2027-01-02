using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>物を動かしたが、まだキーにしていない値。◇ を押すとキーになり、時刻を動かすと消える。シーンの初期値には混ぜない。</summary>
public sealed partial class StudioPage{
    /// <summary>3D 画面で動かした、仮の値。</summary>
    private readonly Dictionary<(string Role,string Item),double[]> TimelineDrafts=[];
    /// <summary>今の時刻に来たときのシーン。この後に詳細の欄で直した値は、次の ◇ でキーにできる。</summary>
    private (string Path,string Text)? TimelineBase;
    /// <summary>キーにし終えた項目の、そのときのシーンの値。続けて直したときだけ、次の変更として扱う。</summary>
    private readonly Dictionary<(string Role,string Item),double[]?> TimelineSettled=[];
    /// <summary>行に出している仮の値。</summary>
    private Dictionary<(string Role,string Item),double[]> ShownDrafts=[];

    /// <summary>入力中の欄を確定せずに、開いているシーンの文を読む。読めなければ null。</summary>
    private Document? PeekScene(){
        if(this.Game==null){return null;}
        try{
            Document? Scene=null;
            if(this.Current is {} Doc&&IsScenePath(Doc.Path)){Scene=Doc with{Text=this.Code.Text};}
            else if(this.OpenScenePath is {} ScenePath){Scene=this.Workspace.Read(this.Game,ScenePath);}
            if(Scene==null){return null;}
            JsonDocument.Parse(Scene.Text).Dispose();
            return Scene;
        }catch(Exception Error)when(Error is JsonException or IOException or UnauthorizedAccessException){return null;}
    }

    private static bool IsReadable(string Text){
        try{
            JsonDocument.Parse(Text).Dispose();
            return true;
        }catch(JsonException){return false;}
    }

    /// <summary>3D 画面で動かした値を、仮の値として持つ。</summary>
    /// <returns>仮の値にしたら真。タイムラインを見せていないか、その項目にキーがなければ偽で、シーンの値を変えてよい。</returns>
    private bool KeepAsDraft(string Id,string Member,JsonElement Value){
        if(this.PlayModeActive||this.TimelineSyncToggle.IsChecked!=true||!this.Docks.IsShown(TimelinePane)&&this.TimelineInScene==null||this.PeekScene() is not {} Scene){return false;}
        var Player=this.TimelinePlayerIn(Scene.Text);
        if(DccTimelineRoles.RoleAt(Scene.Text,this.Timeline,Id,Player) is not {} Role||!DccTimelineRoles.HasKeys(this.Timeline,Role,Member)){return false;}
        // 始まった時の姿から動く役の 0 秒の姿は、物そのものの姿。キーではなく、シーンの値を変える。
        if(this.TimelineTick==0&&DccTimelineRoles.IsFromStart(Scene.Text,Role,Member,Player)){return false;}
        var Moved=SceneEditing.SetTransform(Scene,Id,Member,Value);
        this.TimelineDrafts[(Role,Member)]=DccTimelineRoles.ToTimeline(this.Timeline,Scene.Text,Role,Member,DccTimelineRoles.ReadValue(Moved,Role,Member,Player)!,Player);
        this.GatherDrafts(Scene);
        this.ShowTimelineTime();
        this.ShowTimelineInScene();
        this.Status.Text=T($"「{Role}」の{DccTimelineRoles.LabelOf(Member)}を仮に変えました。行の ◇ を押すと、{SecondsText(this.TimelineTick)} のキーになります。",$"Tentatively changed {DccTimelineRoles.LabelOf(Member)} of “{Role}”. Press ◇ on the row to key it at {SecondsText(this.TimelineTick)}.",$"Se cambió provisionalmente {DccTimelineRoles.LabelOf(Member)} de “{Role}”. Pulsa ◇ en la fila para crear la clave en {SecondsText(this.TimelineTick)}.",$"已暂时修改“{Role}”的{DccTimelineRoles.LabelOf(Member)}。点击该行的 ◇ 即记录为 {SecondsText(this.TimelineTick)} 的关键帧。",$"‘{Role}’의 {DccTimelineRoles.LabelOf(Member)}을(를) 임시로 바꿨습니다. 행의 ◇를 누르면 {SecondsText(this.TimelineTick)}의 키가 됩니다.");
        return true;
    }

    /// <summary>仮の値を捨て、今のシーンを比べる元にする。</summary>
    /// <returns>捨てた仮の値があったか。</returns>
    private bool DropDrafts(){
        var Had=this.TimelineDrafts.Count>0;
        this.TimelineDrafts.Clear();
        this.TimelineSettled.Clear();
        this.ShownDrafts=[];
        this.TimelineBase=null;
        // 再生中は時刻ごとに通るので、シーンの文は読み解かずに控えるだけにする。
        if(this.Current is {} Doc&&IsScenePath(Doc.Path)){this.TimelineBase=(Doc.Path,this.Code.Text);}
        return Had;
    }

    /// <summary>キーのある項目のうち、まだキーにしていない値。3D 画面で動かした値と、この時刻に来てから詳細の欄で直した値。</summary>
    private Dictionary<(string Role,string Item),double[]> GatherDrafts(Document Scene){
        if(this.TimelineBase is not {} Base||Base.Path!=Scene.Path||Base.Text!=Scene.Text&&!IsReadable(Base.Text)){
            this.TimelineBase=Base=(Scene.Path,Scene.Text);
            this.TimelineSettled.Clear();
        }
        var Edited=Base.Text!=Scene.Text;
        string? Player=null;
        if(Edited){Player=this.TimelinePlayerIn(Scene.Text);}
        var Found=new Dictionary<(string Role,string Item),double[]>();
        foreach(var Row in DccTimelineRoles.Rows(this.Timeline,null,static _=>false)){
            if(Row.Role.Length==0||Row.Tracks.Count==0){continue;}
            var Place=(Row.Role,Row.Item);
            if(this.TimelineDrafts.TryGetValue(Place,out var Moved)){
                Found[Place]=Moved;
                continue;
            }
            // 始まった時の姿から動く役では、欄の値は始まりの姿なので、キーの値にしない。
            if(!Edited||DccTimelineRoles.IsFromStart(Scene.Text,Row.Role,Row.Item,Player)){continue;}
            if(!this.TimelineSettled.TryGetValue(Place,out var Before)){Before=DccTimelineRoles.ReadValue(Base.Text,Row.Role,Row.Item,Player);}
            if(Before!=null&&DccTimelineRoles.ReadValue(Scene.Text,Row.Role,Row.Item,Player) is {} Now&&!Now.SequenceEqual(Before)){Found[Place]=Now;}
        }
        this.ShownDrafts=Found;
        return Found;
    }

    /// <summary>仮の値を今の時刻に重ねた演出。仮の値がなければ、編集中の演出をそのまま返す。</summary>
    private DccTimelineDocument TimelineWith(Dictionary<(string Role,string Item),double[]> Drafts,string Scene){
        if(Drafts.Count==0){return this.Timeline;}
        var Copy=DccTimelineDocument.ReadJson(this.Timeline.ToJson());
        var Player=this.TimelinePlayerIn(Scene);
        foreach(var ((Role,Item),Value) in Drafts){DccTimelineRoles.PutKey(Copy,Role,Item,this.TimelineTick,Value,Player,Scene);}
        return Copy;
    }
}
