using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using System.Globalization;
using Windows.ApplicationModel.DataTransfer;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>タイムラインの行。アウトライナーから物を受け取り、役と項目を並べ、行の ◇ でキーにする。</summary>
public sealed partial class StudioPage{
    private const string DragNodeFormat="application/x-aigameengine-node";
    private SceneEntry? DraggedNode;
    /// <summary>キーのない項目も出している役。</summary>
    private readonly HashSet<string> OpenRoles=new(StringComparer.Ordinal);
    private IReadOnlyList<DccTimelineRow> TimelineRows=[];
    /// <summary>時刻だけが変わったときに書き換える、行の値と ◇。</summary>
    private readonly List<(DccTimelineRow Row,Grid Line,TextBlock Value,Button? Key,string Still)> TimelineValues=[];

    private static float TimelineLabelWidth=>(float)UiScale.Size(236);
    private static float TimelineRowHeight=>(float)UiScale.Size(20);

    // ---- アウトライナーから落とす ----

    private void InitializeTimelineDrop(){
        this.Nodes.CanDragItems=true;
        this.Nodes.DragItemsStarting+=(_,Args)=>{
            this.DraggedNode=null;
            if(this.EndRename!=null||Args.Items.Count==0||Args.Items[0] is not Grid{Tag:SceneEntry Entry}){
                Args.Cancel=true;
                return;
            }
            this.DraggedNode=Entry;
            Args.Data.SetData(DragNodeFormat,Entry.Id);
            Args.Data.RequestedOperation=DataPackageOperation.Link;
        };
        this.Nodes.DragItemsCompleted+=(_,_)=>{
            this.DraggedNode=null;
            this.MarkTimelineDrop(false);
        };
        this.TimelineDock.AllowDrop=true;
        // 入った直後に離しても落とせるように、入ったときと動いたときの両方で受ける。
        this.TimelineDock.DragEnter+=this.NodeOverTimeline;
        this.TimelineDock.DragOver+=this.NodeOverTimeline;
        this.TimelineDock.DragLeave+=(_,_)=>this.MarkTimelineDrop(false);
        this.TimelineDock.Drop+=(Sender,Args)=>{
            this.MarkTimelineDrop(false);
            if(this.DraggedNode is not {} Entry||!Args.DataView.Contains(DragNodeFormat)){return;}
            Args.Handled=true;
            this.DraggedNode=null;
            this.Command(Sender,()=>this.PutInTimeline(Entry.Id));
        };
    }

    private void NodeOverTimeline(object Sender,DragEventArgs Args){
        if(this.DraggedNode==null||!Args.DataView.Contains(DragNodeFormat)){return;}
        Args.AcceptedOperation=DataPackageOperation.Link;
        Args.DragUIOverride.Caption=T("演出に入れる","Add to sequence","Añadir a la secuencia","加入演出","연출에 넣기");
        Args.Handled=true;
        this.MarkTimelineDrop(true);
    }

    private void MarkTimelineDrop(bool Over){
        var Color="UiHover";
        if(Over){Color="UiFocus";}
        this.TimelineVisualHost.BorderBrush=Ui.Brush(Color);
    }

    /// <summary>シーンの物を演出の役にする。キーは作らず、値も親子も変えない。</summary>
    private void PutInTimeline(string Id){
        // まだ何も作っていなければ、置いた演出から始める。
        if(this.OpenTimelineAsset==null&&this.Timeline.IsEmpty&&this.Timeline.Roles.Count==0){
            DccTimelineRoles.Assign(this.SceneForEdit(),this.Timeline,Id);
            this.CreateSequence();
        }
        var Scene=this.SceneForEdit();
        var Found=DccTimelineRoles.Assign(Scene,this.Timeline,Id,this.TimelinePlayerIn(Scene.Text));
        var Added=DccTimelineRoles.Add(this.Timeline,Found.Name);
        this.OpenRoles.Add(Found.Name);
        if(Found.Text!=Scene.Text){this.ShowSceneEdit(Scene,Found.Text,Id,"timeline",T($"{this.NodeDisplayName(Id)} を演出に入れる",$"Add {this.NodeDisplayName(Id)} to sequence",$"Añadir {this.NodeDisplayName(Id)} a la secuencia",$"将 {this.NodeDisplayName(Id)} 加入演出",$"{this.NodeDisplayName(Id)}을(를) 연출에 넣기"),Found.Name);}
        else{this.SelectNode(Id);}
        this.ShowTimelineBeside();
        if(!Added){
            this.RefreshTimelineView();
            this.Status.Text=T($"「{Found.Name}」は、もう演出に入っています。",$"“{Found.Name}” is already in the sequence.",$"«{Found.Name}» ya está en la secuencia.",$"“{Found.Name}”已在演出中。",$"‘{Found.Name}’은(는) 이미 연출에 있습니다.")+Found.Note;
            return;
        }
        this.TimelineEdited(T("役を追加: ","Add role: ","Añadir papel: ","添加角色：","역할 추가: ")+Found.Name);
        this.Status.Text=T($"「{Found.Name}」を演出に入れました。時刻を選んで動かし、行の ◇ を押すとキーになります。",$"Added “{Found.Name}” to the sequence. Pick a time, move it, and press ◇ on the row to set a key.",$"«{Found.Name}» añadido a la secuencia. Elija un instante, muévalo y pulse ◇ en la fila para crear una clave.",$"已将“{Found.Name}”加入演出。选择时刻并移动，按行上的 ◇ 即成为关键帧。",$"‘{Found.Name}’을(를) 연출에 넣었습니다. 시각을 골라 움직이고 행의 ◇를 누르면 키가 됩니다.")+Found.Note;
    }

    // ---- キーにする ----

    /// <summary>行の ◇。今見えている値を、今の時刻のキーにする。</summary>
    /// <param name="Item">項目。null なら、役の行としてまとめてキーにする。</param>
    private void KeyTimelineRow(string Role,string? Item)=>DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
        var Text=this.RequireOpenScene();
        var Scene=this.PeekScene()??throw new InvalidOperationException(T("シーンを読めません。コードの間違いを直してください。","Can't read the scene. Fix the code errors.","No se puede leer la escena. Corrija los errores de código.","无法读取场景。请修正代码错误。","씬을 읽을 수 없습니다. 코드 오류를 고치세요."));
        var Player=this.TimelinePlayerIn(Text);
        var Shown=DccTimelineScene.ApplyAt(Text,this.TimelineWith(this.GatherDrafts(Scene),Text),this.TimelineTick,Player).Text;
        string[] Items;
        if(Item!=null){Items=[Item];}
        else{Items=[..DccTimelineRoles.PoseItems(this.Timeline,Shown,Role,Player).Where(Each=>DccTimelineRoles.ReadValue(Shown,Role,Each,Player)!=null)];}
        if(Items.Length==0){throw new InvalidOperationException(T($"「{Role}」には、キーにできる値がありません。シーンに物があるかを確かめてください。",$"“{Role}” has no value that can be keyed. Check that the object is in the scene.",$"«{Role}» no tiene valores para claves. Compruebe que el objeto esté en la escena.",$"“{Role}”没有可设关键帧的值。请确认场景中有该物体。",$"‘{Role}’에는 키로 만들 값이 없습니다. 씬에 물체가 있는지 확인하세요."));}
        foreach(var Each in Items){
            if(Each==DccTimelineRoles.ClipItem){
                this.TimelineSelection=new(TimelineItemKind.Notify,DccTimelineRoles.ClipNow(this.Timeline,Text,Role,this.TimelineTick,Player));
                continue;
            }
            var (Track,Key)=DccTimelineRoles.KeyNow(this.Timeline,Shown,Role,Each,this.TimelineTick,Player,Text);
            this.TimelineSelection=new(TimelineItemKind.Key,Track,Key);
            this.TimelineDrafts.Remove((Role,Each));
            this.TimelineSettled[(Role,Each)]=DccTimelineRoles.ReadValue(Text,Role,Each,Player);
        }
        this.GatherDrafts(Scene);
        var What=string.Join(T("、",", ",", ","、",", "),Items.Select(DccTimelineRoles.LabelOf));
        this.TimelineEdited(T($"キー登録: {Role} {What}",$"Add key: {Role} {What}",$"Añadir clave: {Role} {What}",$"添加关键帧：{Role} {What}",$"키 등록: {Role} {What}"));
        this.Status.Text=T($"キーにしました · {Role} {What} · {SecondsText(this.TimelineTick)}",$"Keyed · {Role} {What} · {SecondsText(this.TimelineTick)}",$"Clave creada · {Role} {What} · {SecondsText(this.TimelineTick)}",$"已设关键帧 · {Role} {What} · {SecondsText(this.TimelineTick)}",$"키 등록 · {Role} {What} · {SecondsText(this.TimelineTick)}");
    });

    // ---- 並べる ----

    private void RefreshTimelineRows(){
        var Scene=this.PeekScene()?.Text;
        string? Player=null;
        try{
            Player=this.TimelinePlayerIn(Scene);
            this.TimelineRows=DccTimelineRoles.Rows(this.Timeline,Scene,this.OpenRoles.Contains,Player);
        }catch(Exception Error)when(Error is InvalidDataException or InvalidOperationException){
            // 書きかけのシーンでは、キーのある行だけを出す。
            Scene=null;
            this.TimelineRows=DccTimelineRoles.Rows(this.Timeline,null,this.OpenRoles.Contains);
        }
        this.TimelineTracks.Children.Clear();
        this.TimelineValues.Clear();
        this.TimelineTracks.Width=TimelineLabelWidth;
        this.TimelineTracks.Margin=new Thickness(1,1+TimelineRulerHeight+TimelineCutHeight,0,0);
        foreach(var Row in this.TimelineRows){
            if(Row.Item.Length==0){this.TimelineTracks.Children.Add(this.RoleLine(Row,Scene,Player));}
            else{this.TimelineTracks.Children.Add(this.ItemLine(Row,Scene,Player));}
        }
        this.TimelineEmptyHint.Visibility=Visibility.Collapsed;
        if(this.TimelineRows.Count==0){this.TimelineEmptyHint.Visibility=Visibility.Visible;}
    }

    /// <summary>右の端は塗らず、0 秒のキーの左半分が見えるようにする。</summary>
    private static Grid TimelineLine(string Name,string Color,double Indent){
        var Line=new Grid{Height=TimelineRowHeight,ColumnSpacing=UiScale.Gap,Padding=new Thickness(Indent,1,UiScale.Size(8),1)};
        foreach(var Width in new[]{GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto,GridLength.Auto}){Line.ColumnDefinitions.Add(new(){Width=Width});}
        var Back=new Border{Background=Ui.Brush(Color),Margin=new Thickness(-Indent,-1,0,-1)};
        Grid.SetColumnSpan(Back,5);
        Line.Children.Add(Back);
        AutomationProperties.SetName(Line,Name);
        return Line;
    }

    private static void Put(Grid Line,FrameworkElement Part,int Column){
        Grid.SetColumn(Part,Column);
        Line.Children.Add(Part);
    }

    private static TextBlock Label(string Text,string Color)=>new(){Text=Text,Foreground=Ui.Brush(Color),VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};

    /// <summary>役の行。開く印、名前、相手、まとめてキーにする ◇、外すボタン。名前を押すと、シーンの物を選ぶ。</summary>
    private Grid RoleLine(DccTimelineRow Row,string? Scene,string? Player){
        var Line=TimelineLine(T("役 ","Role ","Papel ","角色 ","역할 ")+Row.Role,"UiCell",0);
        var (Icon,Open)=("right",this.OpenRoles.Contains(Row.Role));
        if(Open){Icon="down";}
        var Fold=T("項目を全部出す","Show all items","Mostrar todo","显示全部项目","모든 항목 표시");
        if(Open){Fold=T("キーのある項目だけを出す","Show only keyed items","Solo con claves","仅显示有关键帧的项目","키 있는 항목만 표시");}
        Put(Line,Ui.IconButton(Icon,T(Row.Role+" の"+Fold,Fold+": "+Row.Role,Fold+": "+Row.Role,Row.Role+" 的"+Fold,Row.Role+" - "+Fold),()=>{
            if(!this.OpenRoles.Remove(Row.Role)){this.OpenRoles.Add(Row.Role);}
            this.RefreshTimelineView();
        }),0);
        var Name=Label(Row.Role,"UiInk");
        Name.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        ToolTipService.SetToolTip(Name,Row.Role+T("（押すと、シーンの物を選ぶ）"," (click to select the scene object)"," (pulse para seleccionar el objeto)","（点击选择场景物体）","(누르면 씬 물체 선택)"));
        Name.Tapped+=(_,_)=>{
            if(Scene!=null&&DccTimelineRoles.NodeIdOf(Scene,Row.Role,Player) is {} Id){this.SelectNode(Id);}
        };
        Put(Line,Name,1);
        var Note=Label(Row.Note,"UiSub");
        if(DccTimelineRoles.IsWarning(Row.Note)){Note.Foreground=Ui.Brush("UiWarn");}
        var Hint=Row.Note;
        if(Row.FromStart){Hint+=T("（始まった時の姿から動く）"," (moves from its starting pose)"," (parte de su pose inicial)","（从开始时的姿态移动）"," (시작할 때의 자세에서 움직임)");}
        ToolTipService.SetToolTip(Note,Hint);
        Note.MaxWidth=UiScale.Size(84);
        var Actor=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Actor.Children.Add(Note);
        if(Player!=null){
            var Choose=Ui.IconButton("person",T(Row.Role+" の相手を決める","Choose actor for "+Row.Role,"Elegir actor para "+Row.Role,"指定 "+Row.Role+" 的对象",Row.Role+" 상대 정하기"));
            Choose.Click+=(_,_)=>this.AskActor(Choose,Row);
            Actor.Children.Add(Choose);
            this.AcceptActor(Line,Row.Role);
        }
        Put(Line,Actor,2);
        var Key=Ui.IconButton("key",Row.Role+T(" をまとめてキーにする"," : key all"," : claves en todo"," 全部设关键帧"," 전체 키 등록"),()=>this.KeyTimelineRow(Row.Role,null));
        Put(Line,Key,3);
        var Remove=Ui.IconButton("close",Row.Role+T(" を演出から外す"," : remove from sequence"," : quitar de la secuencia"," 从演出中移除"," 연출에서 빼기"));
        Remove.Click+=(_,_)=>this.AskRemoveRole(Remove,Row.Role);
        Put(Line,Remove,4);
        this.TimelineValues.Add((Row,Line,Note,Key,Row.Note));
        return Line;
    }

    private void AskRemoveRole(Button From,string Role){
        void Work(){
            var Count=DccTimelineRoles.Remove(this.Timeline,Role);
            this.TimelineSelection=null;
            this.TimelineEdited(T("役を外す: ","Remove role: ","Quitar papel: ","移除角色：","역할 빼기: ")+Role);
            this.Status.Text=T($"「{Role}」を演出から外しました（キー {Count} 個）。シーンの物は残っています。",$"Removed “{Role}” from the sequence ({Count} keys). The scene object remains.",$"«{Role}» quitado de la secuencia ({Count} claves). El objeto sigue en la escena.",$"已将“{Role}”移出演出（关键帧 {Count} 个）。场景物体保留。",$"‘{Role}’을(를) 연출에서 뺐습니다(키 {Count}개). 씬 물체는 남습니다.");
        }
        if(this.TimelineRows.Any(Row=>Row.Role==Role&&this.TicksOf(Row).Count>0)){
            DccAsk.Show(From,T($"「{Role}」と、そのキーを演出から消します。シーンの物は残ります。",$"Removes “{Role}” and its keys from the sequence. The scene object remains.",$"Quita «{Role}» y sus claves de la secuencia. El objeto sigue en la escena.",$"将从演出中删除“{Role}”及其关键帧。场景物体保留。",$"‘{Role}’과(와) 키를 연출에서 지웁니다. 씬 물체는 남습니다."),T("外す","Remove","Quitar","移除","빼기"),Text=>this.Status.Text=Text,Work);
        }else{Work();}
    }

    /// <summary>項目の行。名前、今の値、◇、キーを全部消すボタン。</summary>
    private Grid ItemLine(DccTimelineRow Row,string? Scene,string? Player){
        var Known=Row.Role.Length>0;
        var Name=Row.Item;
        if(Known){Name=Row.Role+" "+Row.Label;}
        var Line=TimelineLine(Name,"UiPanel",UiScale.Size(20));
        var Title=Label(Row.Label,"UiInk");
        ToolTipService.SetToolTip(Title,Name);
        if(Row.Note.Length>0){
            Title.Foreground=Ui.Brush("UiWarn");
            ToolTipService.SetToolTip(Title,Name+T("：",": ",": ","：",": ")+Row.Note);
        }
        Put(Line,Title,1);
        var Value=Label("","UiVioletSoft");
        Value.FontSize=UiScale.Small;
        Value.MaxWidth=UiScale.Size(118);
        Put(Line,Value,2);
        Button? Key=null;
        if(Known){
            Key=Ui.IconButton("key",Name+T(" をキーにする"," : add key"," : crear clave"," 设关键帧"," 키 등록"),()=>this.KeyTimelineRow(Row.Role,Row.Item));
            Put(Line,Key,3);
        }
        if(this.TicksOf(Row).Count>0){
            var Delete=Ui.IconButton("trash",Name+T(" のキーを全部消す"," : delete all keys"," : borrar claves"," 删除全部关键帧"," 키 모두 삭제"));
            Delete.Click+=(_,_)=>DccAsk.Show(Delete,T($"「{Name}」の {this.TicksOf(Row).Count} 個のキーを消します。",$"Deletes {this.TicksOf(Row).Count} keys of “{Name}”.",$"Borra {this.TicksOf(Row).Count} claves de «{Name}».",$"将删除“{Name}”的 {this.TicksOf(Row).Count} 个关键帧。",$"‘{Name}’의 키 {this.TicksOf(Row).Count}개를 지웁니다."),T("消す","Delete","Borrar","删除","삭제"),Text=>this.Status.Text=Text,()=>{
                if(Known){DccTimelineRoles.Clear(this.Timeline,Row.Role,Row.Item);}
                else{this.TimelineSequence.ScalarTracks.RemoveAll(Track=>Track.TargetPath==Row.Item);}
                this.TimelineSelection=null;
                this.TimelineEdited(T("キーを全部消す: ","Delete all keys: ","Borrar todas las claves: ","删除全部关键帧：","키 모두 삭제: ")+Name);
            });
            Put(Line,Delete,4);
        }else{
            // ◇ の場所を、ほかの行とそろえる。
            Put(Line,new Border{Width=UiScale.Row},4);
        }
        var Still="";
        if(Known&&Scene!=null){
            if(Row.Item==DccTimelineRoles.ClipItem){Still=Path.GetFileNameWithoutExtension(DccTimelineScene.ReadClip(Scene,Row.Role,Player)??"");}
            else if(DccTimelineRoles.ReadValue(Scene,Row.Role,Row.Item,Player) is {} Now){Still=Numbers(Now);}
        }
        this.TimelineValues.Add((Row,Line,Value,Key,Still));
        return Line;
    }

    private static string Numbers(IEnumerable<double> Value)=>string.Join(" / ",Value.Select(static Number=>Number.ToString("0.###",CultureInfo.InvariantCulture)));

    /// <summary>行にあるキーの時刻。軸ごとのキーは、同じ時刻なら 1 つと数える。役の行は、中の項目をまとめる。</summary>
    private IReadOnlyList<long> TicksOf(DccTimelineRow Row){
        IEnumerable<DccTimelineRow> Rows=[Row];
        if(Row.Item.Length==0){Rows=this.TimelineRows.Where(Each=>Each.Role==Row.Role&&Each.Item.Length>0);}
        return [..Rows.SelectMany(this.ItemTicks).Distinct().Order()];
    }

    private IEnumerable<long> ItemTicks(DccTimelineRow Row){
        if(Row.Item==DccTimelineRoles.ClipItem&&Row.Role.Length>0){
            return this.TimelineSequence.Notifies.Where(Notify=>Notify.Name==DccTimelineRuntime.ClipPrefix+Row.Role).Select(static Notify=>Notify.Tick);
        }
        return Row.Tracks.SelectMany(Track=>this.TimelineSequence.ScalarTracks[Track].Keys.Select(static Key=>Key.Tick));
    }

    /// <summary>行の値と ◇ の色を、今の時刻に合わせる。今の時刻にキーがあれば ◇ を明るくし、仮の値は色を変える。</summary>
    private void ShowTimelineValues(){
        var Sample=DccUnifiedSequencer.EvaluateAtTick(this.TimelineSequence,this.TimelineTick).ScalarValues;
        foreach(var (Row,Line,Value,Key,Still) in this.TimelineValues){
            if(Key!=null){
                var Color="UiSub";
                if(this.TicksOf(Row).Contains(this.TimelineTick)){Color="UiWarn";}
                Key.Foreground=Ui.Brush(Color);
            }
            if(Row.Item.Length==0){continue;}
            var (Text,Brush)=(Still,"UiSub");
            if(this.ShownDrafts.TryGetValue((Row.Role,Row.Item),out var Draft)){(Text,Brush)=(Numbers(Draft),"UiWarn");}
            else if(Row.Tracks.Count>0){(Text,Brush)=(Numbers(Row.Tracks.Select(Track=>Sample.GetValueOrDefault(this.TimelineSequence.ScalarTracks[Track].TargetPath))),"UiVioletSoft");}
            else if(Row.Item==DccTimelineRoles.ClipItem&&this.TimelineSequence.Notifies.LastOrDefault(Notify=>Notify.Name==DccTimelineRuntime.ClipPrefix+Row.Role&&Notify.Tick<=this.TimelineTick) is {} Clip){
                (Text,Brush)=(Path.GetFileNameWithoutExtension(Clip.Payload),"UiVioletSoft");
            }
            Value.Text=Text;
            Value.Foreground=Ui.Brush(Brush);
            AutomationProperties.SetItemStatus(Line,Text);
            ToolTipService.SetToolTip(Value,Text);
        }
    }
}
