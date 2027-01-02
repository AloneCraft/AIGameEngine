using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using System.Globalization;
using Windows.ApplicationModel.DataTransfer;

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
        Args.DragUIOverride.Caption="演出に入れる";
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
        if(Found.Text!=Scene.Text){this.ShowSceneEdit(Scene,Found.Text,Id,"timeline",$"{this.NodeDisplayName(Id)} を演出に入れる",Found.Name);}
        else{this.SelectNode(Id);}
        this.ShowTimelineBeside();
        if(!Added){
            this.RefreshTimelineView();
            this.Status.Text=$"「{Found.Name}」は、もう演出に入っています。"+Found.Note;
            return;
        }
        this.TimelineEdited("役を追加: "+Found.Name);
        this.Status.Text=$"「{Found.Name}」を演出に入れました。時刻を選んで動かし、行の ◇ を押すとキーになります。"+Found.Note;
    }

    // ---- キーにする ----

    /// <summary>行の ◇。今見えている値を、今の時刻のキーにする。</summary>
    /// <param name="Item">項目。null なら、役の行としてまとめてキーにする。</param>
    private void KeyTimelineRow(string Role,string? Item)=>DccRecipeBar.Attempt(Text=>this.Status.Text=Text,()=>{
        var Text=this.RequireOpenScene();
        var Scene=this.PeekScene()??throw new InvalidOperationException("シーンを読めません。コードの間違いを直してください。");
        var Player=this.TimelinePlayerIn(Text);
        var Shown=DccTimelineScene.ApplyAt(Text,this.TimelineWith(this.GatherDrafts(Scene),Text),this.TimelineTick,Player).Text;
        string[] Items;
        if(Item!=null){Items=[Item];}
        else{Items=[..DccTimelineRoles.PoseItems(this.Timeline,Shown,Role,Player).Where(Each=>DccTimelineRoles.ReadValue(Shown,Role,Each,Player)!=null)];}
        if(Items.Length==0){throw new InvalidOperationException($"「{Role}」には、キーにできる値がありません。シーンに物があるかを確かめてください。");}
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
        var What=string.Join("、",Items.Select(DccTimelineRoles.LabelOf));
        this.TimelineEdited($"キー登録: {Role} {What}");
        this.Status.Text=$"キーにしました · {Role} {What} · {SecondsText(this.TimelineTick)}";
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
        var Line=TimelineLine("役 "+Row.Role,"UiCell",0);
        var (Icon,Open)=("right",this.OpenRoles.Contains(Row.Role));
        if(Open){Icon="down";}
        var Fold="項目を全部出す";
        if(Open){Fold="キーのある項目だけを出す";}
        Put(Line,Ui.IconButton(Icon,Row.Role+" の"+Fold,()=>{
            if(!this.OpenRoles.Remove(Row.Role)){this.OpenRoles.Add(Row.Role);}
            this.RefreshTimelineView();
        }),0);
        var Name=Label(Row.Role,"UiInk");
        Name.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        ToolTipService.SetToolTip(Name,Row.Role+"（押すと、シーンの物を選ぶ）");
        Name.Tapped+=(_,_)=>{
            if(Scene!=null&&DccTimelineRoles.NodeIdOf(Scene,Row.Role,Player) is {} Id){this.SelectNode(Id);}
        };
        Put(Line,Name,1);
        var Note=Label(Row.Note,"UiSub");
        if(Row.Note is "シーンにありません" or "相手が決まっていません"){Note.Foreground=Ui.Brush("UiWarn");}
        var Hint=Row.Note;
        if(Row.FromStart){Hint+="（始まった時の姿から動く）";}
        ToolTipService.SetToolTip(Note,Hint);
        Note.MaxWidth=UiScale.Size(84);
        var Actor=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Actor.Children.Add(Note);
        if(Player!=null){
            var Choose=Ui.IconButton("person",Row.Role+" の相手を決める");
            Choose.Click+=(_,_)=>this.AskActor(Choose,Row);
            Actor.Children.Add(Choose);
            this.AcceptActor(Line,Row.Role);
        }
        Put(Line,Actor,2);
        var Key=Ui.IconButton("key",Row.Role+" をまとめてキーにする",()=>this.KeyTimelineRow(Row.Role,null));
        Put(Line,Key,3);
        var Remove=Ui.IconButton("close",Row.Role+" を演出から外す");
        Remove.Click+=(_,_)=>this.AskRemoveRole(Remove,Row.Role);
        Put(Line,Remove,4);
        this.TimelineValues.Add((Row,Line,Note,Key,Row.Note));
        return Line;
    }

    private void AskRemoveRole(Button From,string Role){
        void Work(){
            var Count=DccTimelineRoles.Remove(this.Timeline,Role);
            this.TimelineSelection=null;
            this.TimelineEdited("役を外す: "+Role);
            this.Status.Text=$"「{Role}」を演出から外しました（キー {Count} 個）。シーンの物は残っています。";
        }
        if(this.TimelineRows.Any(Row=>Row.Role==Role&&this.TicksOf(Row).Count>0)){
            DccAsk.Show(From,$"「{Role}」と、そのキーを演出から消します。シーンの物は残ります。","外す",Text=>this.Status.Text=Text,Work);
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
            ToolTipService.SetToolTip(Title,Name+"："+Row.Note);
        }
        Put(Line,Title,1);
        var Value=Label("","UiVioletSoft");
        Value.FontSize=UiScale.Small;
        Value.MaxWidth=UiScale.Size(118);
        Put(Line,Value,2);
        Button? Key=null;
        if(Known){
            Key=Ui.IconButton("key",Name+" をキーにする",()=>this.KeyTimelineRow(Row.Role,Row.Item));
            Put(Line,Key,3);
        }
        if(this.TicksOf(Row).Count>0){
            var Delete=Ui.IconButton("trash",Name+" のキーを全部消す");
            Delete.Click+=(_,_)=>DccAsk.Show(Delete,$"「{Name}」の {this.TicksOf(Row).Count} 個のキーを消します。","消す",Text=>this.Status.Text=Text,()=>{
                if(Known){DccTimelineRoles.Clear(this.Timeline,Row.Role,Row.Item);}
                else{this.TimelineSequence.ScalarTracks.RemoveAll(Track=>Track.TargetPath==Row.Item);}
                this.TimelineSelection=null;
                this.TimelineEdited("キーを全部消す: "+Name);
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
