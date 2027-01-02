using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>シーン階層の一覧。開閉、検索、名前の変更、一覧の中のキー操作。</summary>
public sealed partial class StudioPage{
    /// <summary>一覧の 1 行。<see cref="Row"/> の先頭の子は、選択中を示す左端の線。</summary>
    private sealed class NodeRow{
        internal required SceneEntry Entry{get;set;}
        internal required string Icon{get;init;}
        internal required bool HasChildren{get;init;}
        internal required Grid Row{get;init;}
        internal required TextBlock Label{get;init;}
        internal UiIcon? Fold{get;init;}
        internal required UiIcon Eye{get;init;}
    }
    private readonly List<NodeRow> NodeRows=[];
    /// <summary>閉じている物の ID。シーンを開き直しても、開閉を保つ。</summary>
    private readonly HashSet<string> FoldedNodes=new(StringComparer.Ordinal);
    private Action<bool>? EndRename;

    private NodeRow? FindNode(string? Id)=>this.NodeRows.FirstOrDefault(Node=>Node.Entry.Id==Id);

    private void BuildNodeRows(Document Doc){
        this.EndRename=null;
        this.NodeRows.Clear();
        var Types=SceneEditing.ComponentTypes(Doc);
        var Entries=SceneEditing.Outline(Doc);
        var Parents=Entries.Select(Entry=>Entry.Parent).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var Depths=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var Entry in Entries){
            var Depth=0;
            if(Entry.Parent!=null){Depth=Depths[Entry.Parent]+1;}
            Depths[Entry.Id]=Depth;
            this.NodeRows.Add(this.BuildNodeRow(Entry,Depth,UiNameRow.NodeIcon(Types[Entry.Id],Parents.Contains(Entry.Id)),UiNameRow.NodeType(Types[Entry.Id],Parents.Contains(Entry.Id)),Parents.Contains(Entry.Id)));
        }
        this.ShowRoleActors(Doc.Text);
        this.HiddenIds.RemoveWhere(Id=>!Depths.ContainsKey(Id));
        this.SizeNodeHead();
        this.ShowHiddenNodes();
        this.ShowNodeRows();
        // 前のシーンで下まで送った位置が残ると、短いシーンでは 1 行も見えなくなる。
        if((this.Nodes.SelectedItem??this.Nodes.Items.FirstOrDefault()) is {} First){
            this.Nodes.UpdateLayout();
            this.Nodes.ScrollIntoView(First);
        }
        if(this.Docks.IsShown(TimelinePane)){this.RefreshTimelineView();}
    }

    private NodeRow BuildNodeRow(SceneEntry Entry,int Depth,string Icon,string Type,bool HasChildren){
        var Row=new Grid{Tag=Entry};
        foreach(var Width in new[]{new GridLength(EyeWidth),new GridLength(1,GridUnitType.Star),new GridLength(this.NodeTypeWidth)}){
            Row.ColumnDefinitions.Add(new(){Width=Width});
        }
        var Mark=new Border{BorderBrush=Ui.Brush("UiVioletSoft"),BorderThickness=new Thickness(2,0,0,0),
            HorizontalAlignment=HorizontalAlignment.Left,Visibility=Visibility.Collapsed,Opacity=0,IsHitTestVisible=false};
        var Line=new Grid{ColumnSpacing=UiScale.Gap,Margin=new Thickness(2+Math.Min(Depth,7)*UiScale.Size(9),0,0,0)};
        foreach(var Width in new[]{new GridLength(UiScale.Icon),GridLength.Auto,new GridLength(1,GridUnitType.Star)}){
            Line.ColumnDefinitions.Add(new(){Width=Width});
        }
        UiIcon? Fold=null;
        if(HasChildren){
            Fold=new UiIcon("down"){Foreground=Ui.Brush("UiSub")};
            var Press=new Border{Child=Fold,Background=Ui.Brush("UiClear")};
            Press.PointerPressed+=(_,Args)=>{
                Args.Handled=true;
                this.FoldNode(Entry.Id,!this.FoldedNodes.Contains(Entry.Id));
            };
            Line.Children.Add(Press);
        }
        var Picture=new UiIcon(Icon);
        Grid.SetColumn(Picture,1);
        var Label=new TextBlock{Text=Entry.Name,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(Label,2);
        Line.Children.Add(Picture);
        Line.Children.Add(Label);
        var Eye=new UiIcon("eye"){Foreground=Ui.Brush("UiSub")};
        var Look=new Border{Child=Eye,Background=Ui.Brush("UiClear")};
        AutomationProperties.SetName(Look,Entry.Name+T("の表示"," visibility"," visibilidad"," 的显示"," 표시"));
        ToolTipService.SetToolTip(Look,T("3D 画面での表示を切り替える（ゲームには影響しません）","Toggle visibility in the 3D view (does not affect the game)","Mostrar u ocultar en la vista 3D (no afecta al juego)","切换 3D 画面中的显示（不影响游戏）","3D 화면 표시 전환(게임에는 영향 없음)"));
        Look.PointerPressed+=(_,Args)=>{
            Args.Handled=true;
            this.ToggleNodeView(Entry.Id);
        };
        var Kind=new TextBlock{Text=Type,Foreground=Ui.Brush("UiSub"),TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumnSpan(Mark,3);
        Grid.SetColumn(Line,1);
        Grid.SetColumn(Kind,2);
        Row.Children.Add(Mark);
        Row.Children.Add(Line);
        Row.Children.Add(Look);
        Row.Children.Add(Kind);
        AutomationProperties.SetName(Row,Entry.Name);
        return new(){Entry=Entry,Icon=Icon,HasChildren=HasChildren,Row=Row,Label=Label,Fold=Fold,Eye=Eye};
    }

    /// <summary>列の幅を、見出しとすべての行でそろえる。狭いときは、名前が読めるように種類の列を隠す。</summary>
    private void SizeNodeHead(){
        this.NodeTypeWidth=this.NodeHead.ActualWidth>0&&this.NodeHead.ActualWidth<UiScale.Size(230)?0:UiScale.Size(92);
        foreach(var Row in this.NodeRows.Select(static Node=>Node.Row).Prepend(this.NodeHead)){
            Row.ColumnDefinitions[0].Width=new GridLength(EyeWidth);
            Row.ColumnDefinitions[2].Width=new GridLength(this.NodeTypeWidth);
        }
    }
    /// <summary>開閉と検索に合う行だけを一覧に出す。検索中は、見つけた物の親も出す。</summary>
    private void ShowNodeRows(){
        var Words=this.NodeSearch.Text.Split([' ','　'],StringSplitOptions.RemoveEmptyEntries);
        var Shown=new HashSet<string>(StringComparer.Ordinal);
        if(Words.Length==0){
            foreach(var Node in this.NodeRows){
                if(Node.Entry.Parent is not {} Parent||Shown.Contains(Parent)&&!this.FoldedNodes.Contains(Parent)){Shown.Add(Node.Entry.Id);}
            }
        }else{
            foreach(var Node in this.NodeRows.Where(Node=>Words.All(Word=>Node.Entry.Name.Contains(Word,StringComparison.OrdinalIgnoreCase)))){
                for(var Up=Node;Up!=null&&Shown.Add(Up.Entry.Id);Up=this.FindNode(Up.Entry.Parent)){}
            }
        }
        var WasChanging=this.ChangingNode;
        this.ChangingNode=true;
        try{
            this.Nodes.Items.Clear();
            foreach(var Node in this.NodeRows.Where(Node=>Shown.Contains(Node.Entry.Id))){
                if(Node.Fold!=null){
                    Node.Fold.Kind="down";
                    if(Words.Length==0&&this.FoldedNodes.Contains(Node.Entry.Id)){Node.Fold.Kind="right";}
                }
                this.Nodes.Items.Add(Node.Row);
            }
            if(this.FindNode(this.ActiveNodeId)?.Row is {} Selected&&this.Nodes.Items.Contains(Selected)){this.Nodes.SelectedItem=Selected;}
        }finally{this.ChangingNode=WasChanging;}
        this.ShowNodeCount();
    }
    private void ShowNodeCount(){
        var Text=T($"{this.NodeRows.Count} アクター",$"{this.NodeRows.Count} actors",$"{this.NodeRows.Count} actores",$"{this.NodeRows.Count} 个 Actor",$"액터 {this.NodeRows.Count}개");
        if(this.FindNode(this.ActiveNodeId)!=null){Text+=T("（1 選択）"," (1 selected)"," (1 seleccionado)","（已选 1）"," (1개 선택)");}
        if(this.HiddenIds.Count>0){Text+=T($"・{this.HiddenIds.Count} 非表示",$" · {this.HiddenIds.Count} hidden",$" · {this.HiddenIds.Count} ocultos",$"・{this.HiddenIds.Count} 个隐藏",$" · {this.HiddenIds.Count}개 숨김");}
        this.NodeCount.Text=Text;
    }

    // ---- 3D 画面だけの表示と非表示 ----

    private static double EyeWidth=>UiScale.Icon+UiScale.Gap*2;
    private double NodeTypeWidth;
    /// <summary>目の印で隠した物。子も一緒に隠す。シーンには保存しない。</summary>
    private readonly HashSet<string> HiddenIds=new(StringComparer.Ordinal);
    private void ToggleNodeView(string Id){
        if(!this.HiddenIds.Remove(Id)){this.HiddenIds.Add(Id);}
        this.HideInViews();
        this.ViewChosen();
    }
    private void ShowAllNodes(){
        this.HiddenIds.Clear();
        this.HideInViews();
    }
    private void HideInViews(){
        this.NavigationPreview.HideNodes(this.HiddenIndexes());
        this.ShowHiddenNodes();
        this.ShowNodeCount();
    }
    private HashSet<int> HiddenIndexes(){
        var Found=new HashSet<int>();
        if(this.SceneGeometry is not {} Scene){return Found;}
        foreach(var Id in this.HiddenIds){
            var First=Array.IndexOf(Scene.Nodes,Id);
            for(var Index=First;First>=0&&Index<=Scene.Spans[First].LastNode;Index++){Found.Add(Index);}
        }
        return Found;
    }
    /// <summary>隠した物は目を閉じ、親が隠れている物は薄くする。</summary>
    private void ShowHiddenNodes(){
        var Gone=new HashSet<string>(StringComparer.Ordinal);
        foreach(var Node in this.NodeRows){
            var Mine=this.HiddenIds.Contains(Node.Entry.Id);
            if(Mine||Node.Entry.Parent is {} Parent&&Gone.Contains(Parent)){Gone.Add(Node.Entry.Id);}
            Node.Eye.Kind=Mine?"eyeoff":"eye";
            Node.Row.Opacity=Gone.Contains(Node.Entry.Id)?.5:1;
        }
    }

    private void FilterNodes(object Sender,TextChangedEventArgs Args)=>this.ShowNodeRows();

    private void FoldNode(string Id,bool Fold){
        if(Fold){this.FoldedNodes.Add(Id);}else{this.FoldedNodes.Remove(Id);}
        // 選んでいる物が隠れるときは、閉じた親を選ぶ。
        var Hidden=false;
        for(var Up=this.FindNode(this.ActiveNodeId);Fold&&Up!=null;Up=this.FindNode(Up.Entry.Parent)){Hidden|=Up.Entry.Parent==Id;}
        this.ShowNodeRows();
        if(Hidden){this.SelectNode(Id);}
    }

    /// <summary>物を選ぶ。検索や開閉で隠れていれば、見えるようにする。</summary>
    private void SelectNode(string Id){
        if(this.FindNode(Id) is not {} Node){return;}
        if(!this.Nodes.Items.Contains(Node.Row)){
            for(var Up=this.FindNode(Node.Entry.Parent);Up!=null;Up=this.FindNode(Up.Entry.Parent)){this.FoldedNodes.Remove(Up.Entry.Id);}
            this.NodeSearch.Text="";
            this.ShowNodeRows();
        }
        this.Nodes.SelectedItem=Node.Row;
        this.Nodes.ScrollIntoView(Node.Row);
    }

    /// <summary>何もない所を押したときに、選択を外す。欄に入力中の値は、先に反映する。</summary>
    private void ClearSelection(){
        if(this.ActiveNodeId==null){return;}
        try{this.FlushInspector();}catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.ShowError(Error);
            return;
        }
        if(this.SelectedOutline!=null){this.SelectedOutline.Visibility=Visibility.Collapsed;}
        this.SelectedOutline=null;
        this.ChangingNode=true;
        try{this.Nodes.SelectedItem=null;}
        finally{this.ChangingNode=false;}
        this.ClearInspector();
    }

    /// <summary>アウトライナーの、行もスクロールバーもない所を押したら、選択を外す。</summary>
    private void NodesTapped(object Sender,TappedRoutedEventArgs Args){
        for(var Part=Args.OriginalSource as DependencyObject;Part!=null&&Part!=this.Nodes;Part=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(Part)){
            if(Part is ListViewItem or Microsoft.UI.Xaml.Controls.Primitives.ScrollBar){return;}
        }
        this.ClearSelection();
    }

    private bool FocusNodes(){
        this.UpdateLayout();
        if(this.Nodes.SelectedItem is {} Selected){
            this.Nodes.ScrollIntoView(Selected);
            if((this.Nodes.ContainerFromItem(Selected) as Control)?.Focus(FocusState.Keyboard)==true){return true;}
        }
        return this.Nodes.Focus(FocusState.Keyboard)||this.NodeSearch.Focus(FocusState.Keyboard);
    }

    private void NodesKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(this.EndRename!=null||KeyHeld(VirtualKey.Control)||KeyHeld(VirtualKey.Menu)||this.FindNode(this.ActiveNodeId) is not {} Node){return;}
        var Folded=this.FoldedNodes.Contains(Node.Entry.Id);
        switch(Args.Typed()){
            case VirtualKey.F:if(!this.FocusSelectedNode()){return;}break;
            case VirtualKey.F2:this.RenameNode(InDetail:false);break;
            case VirtualKey.Enter:
            case VirtualKey.Tab when!KeyHeld(VirtualKey.Shift):
                if(!this.FocusDetail()){return;}
                break;
            case VirtualKey.Right:
                if(!Node.HasChildren||!Folded){return;}
                this.FoldNode(Node.Entry.Id,false);
                this.FocusNodes();
                break;
            case VirtualKey.Left:
                if(Node.HasChildren&&!Folded){this.FoldNode(Node.Entry.Id,true);}
                else if(Node.Entry.Parent is {} Parent){this.SelectNode(Parent);}
                else{return;}
                this.FocusNodes();
                break;
            default:return;
        }
        Args.Handled=true;
    }
    /// <summary>行をダブルクリックしたら、その物へ視点を寄せる。折りたたみや目のボタンの上では何もしない。</summary>
    private void NodesDoubleTapped(object Sender,DoubleTappedRoutedEventArgs Args){
        if(this.EndRename!=null){return;}
        for(var Element=Args.OriginalSource as DependencyObject;Element!=null&&Element!=this.Nodes;Element=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(Element)){
            if(Element is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase or TextBox){return;}
        }
        if(this.FocusSelectedNode()){Args.Handled=true;}
    }
    private void NodeSearchKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(Args.Key is not (VirtualKey.Down or VirtualKey.Enter)||this.Nodes.Items.Count==0){return;}
        Args.Handled=true;
        if(this.Nodes.SelectedItem==null){this.Nodes.SelectedIndex=0;}
        this.FocusNodes();
    }

    // ---- 名前の変更 ----

    private void RenameFromDetail(object Sender,RoutedEventArgs Args)=>this.RenameNode(InDetail:true);

    /// <summary>一覧の行か、詳細の先頭の上に入力欄を重ねる。</summary>
    private void RenameNode(bool InDetail){
        if(this.EndRename!=null||this.FindNode(this.ActiveNodeId) is not {} Node){return;}
        if(!InDetail&&!this.Nodes.Items.Contains(Node.Row)){this.SelectNode(Node.Entry.Id);}
        var Input=new TextBox{Text=Node.Entry.Name,Background=Ui.Brush("UiVioletDim")};
        AutomationProperties.SetName(Input,T("名前","Name","Nombre","名称","이름"));
        var Label=Node.Label;
        if(InDetail){Label=this.EntityTitle;}
        var Owner=(Grid)Label.Parent;
        Grid.SetColumn(Input,Grid.GetColumn(Label));
        Label.Visibility=Visibility.Collapsed;
        Owner.Children.Add(Input);
        this.EndRename=Keep=>{
            this.EndRename=null;
            Owner.Children.Remove(Input);
            Label.Visibility=Visibility.Visible;
            var Name=Input.Text.Trim();
            if(!Keep||Name.Length==0||Name==Node.Entry.Name||this.Current is not {} Doc||!IsScenePath(Doc.Path)){return;}
            try{
                this.FlushInspector();
                var BeforeText=this.Code.Text;
                var AfterText=SceneEditing.RenameNode(Doc with{Text=BeforeText},Node.Entry.Id,Name);
                this.Code.Text=AfterText;
                this.RecordSceneHistory(Doc.Path,"rename",Name+T(" へ名前変更",": renamed",": renombrado","：重命名","(으)로 이름 변경"),$"{Node.Entry.Name} → {Name}",BeforeText,AfterText,Node.Entry.Id,Node.Entry.Id);
            }catch(Exception Error)when(Error is IOException or InvalidDataException or System.Text.Json.JsonException){
                this.ShowError(Error);
                return;
            }
            Node.Entry=Node.Entry with{Name=Name};
            Node.Row.Tag=Node.Entry;
            Node.Label.Text=Name;
            this.ShowRoleActors(this.Code.Text);
            AutomationProperties.SetName(Node.Row,Name);
            this.EntityTitle.Text=Name;
            this.ShowUnsaved();
            if(this.Docks.IsShown(TimelinePane)){this.RefreshTimelineView();}
            this.Status.Text=T("名前を ","Renamed to ","Renombrado a ","名称已改为 ","이름을 ")+Name+T(" に変えました","","","。","(으)로 바꿨습니다");
        };
        void Finish(bool Keep,bool Back){
            this.EndRename?.Invoke(Keep);
            if(Back&&InDetail){this.EntityHead.Focus(FocusState.Keyboard);}
            else if(Back){this.FocusNodes();}
            else{this.FocusDetail();}
        }
        Input.PreviewKeyDown+=(_,Args)=>{
            switch(Args.Key){
                case VirtualKey.Enter or VirtualKey.F2:Finish(Keep:true,Back:true);break;
                case VirtualKey.Escape:Finish(Keep:false,Back:true);break;
                case VirtualKey.Tab:Finish(Keep:true,Back:KeyHeld(VirtualKey.Shift));break;
                default:return;
            }
            Args.Handled=true;
        };
        Input.LostFocus+=(_,_)=>{
            if(Input.Parent!=null){this.EndRename?.Invoke(true);}
        };
        Input.Loaded+=(_,_)=>{
            Input.Focus(FocusState.Programmatic);
            Input.SelectAll();
        };
    }
}
