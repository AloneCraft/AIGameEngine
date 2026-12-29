using System.Globalization;
using CSharpGameEngine.Ui;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace AIGameEngine.Studio;

/// <summary>
/// 多角形の点を、絵の上でつかんで直す。点は、選んでいる部品の幅と高さを 1 とした場所。
/// 揺れと傾きと状態の動きは含まないので、絵の形とずれることがある。
/// </summary>
internal sealed partial class UiLookPane{
    private readonly ComboBox Shapes=new(){MinWidth=200,PlaceholderText="点を直す形"};
    private readonly Polygon Outline=new(){StrokeThickness=2,IsHitTestVisible=false};
    private readonly List<FrameworkElement> Handles=[];
    private readonly Dictionary<string,object[]> ShapePaths=new(StringComparer.Ordinal);

    private void InitializePoints(){
        AutomationProperties.SetName(this.Shapes,"点を直す形");
        this.Outline.Stroke=Ui.Brush("UiViolet");
        this.Overlay.Children.Add(this.Outline);
        this.Shapes.SelectionChanged+=(_,_)=>{
            if(this.Filling){return;}
            if(this.Shapes.SelectedItem is not null&&this.ChosenPart() is null){this.Say("点を直すには、先に左の絵で部品を押してください。");}
            this.ShowHandles();
        };
    }
    /// <summary>直す所が持つ多角形を並べる。土台（<c>base</c>）から来た形は、このファイルに無いので出ない。</summary>
    private void ListShapes(string Target){
        var Before=this.Shapes.SelectedItem as string;
        var Was=this.Filling;
        this.Filling=true;
        this.Shapes.Items.Clear();
        this.ShapePaths.Clear();
        if(Target!=Named&&this.Editing?.Document.Find("rules",Target) is { } Rule){
            if(Rule.Find("points") is not null){this.ShapePaths["この部品の形"]=["rules",Target,"points"];}
            if(Rule.Find("decor") is { } Decors){
                foreach(var Decor in Decors.Members){
                    if(Decor.Value.Find("points") is not null){this.ShapePaths["飾り "+Decor.Name]=["rules",Target,"decor",Decor.Name,"points"];}
                }
            }
        }
        foreach(var Name in this.ShapePaths.Keys){this.Shapes.Items.Add(Name);}
        if(Before is not null&&this.ShapePaths.ContainsKey(Before)){this.Shapes.SelectedItem=Before;}
        this.Filling=Was;
        var Visible=Visibility.Collapsed;
        if(this.ShapePaths.Count>0){Visible=Visibility.Visible;}
        this.Shapes.Visibility=Visible;
        this.ShowHandles();
    }
    private UiPreviewPart? ChosenPart()=>this.Parts.FirstOrDefault(Item=>Item.Name==this.Chosen);
    private object[]? ShapePath(){
        if(this.Shapes.SelectedItem is not string Name){return null;}
        return this.ShapePaths.GetValueOrDefault(Name);
    }
    private IReadOnlyList<Point> ReadPoints(object[] Path){
        if(this.Editing?.Document.Find(Path) is not { } Node){return [];}
        return Node.Items.Where(static Item=>Item.Items.Count==2).Select(static Item=>new Point(Item.Items[0].Number,Item.Items[1].Number)).ToArray();
    }
    private static string PointText(Point At)=>string.Create(CultureInfo.InvariantCulture,$"[{Math.Round(At.X,3):0.###}, {Math.Round(At.Y,3):0.###}]");

    /// <summary>点を移す。1 回の「元に戻す」で戻る。</summary>
    internal bool MovePoint(int Index,double X,double Y){
        if(this.ShapePath() is not { } Path||this.Editing is not { } Editing||this.Targets.SelectedItem is not string Target){return false;}
        return this.Apply(Target,Editing.TrySet(PointText(new(X,Y)),[..Path,Index]));
    }
    /// <summary>番号 <paramref name="Index"/> の点の手前に、点を足す。</summary>
    internal bool InsertPoint(int Index,double X,double Y){
        if(this.ShapePath() is not { } Path||this.Editing is not { } Editing||this.Targets.SelectedItem is not string Target){return false;}
        return this.Apply(Target,Editing.TryInsert(PointText(new(X,Y)),[..Path,Index]));
    }
    internal bool RemovePoint(int Index){
        if(this.ShapePath() is not { } Path||this.Editing is not { } Editing||this.Targets.SelectedItem is not string Target){return false;}
        return this.Apply(Target,Editing.TryRemove([..Path,Index]));
    }

    /// <summary>点のつまみと線を置き直す。点の上は「移す」と右押しで「消す」、辺の中ほどは「足す」。</summary>
    private void ShowHandles(){
        foreach(var Handle in this.Handles){this.Overlay.Children.Remove(Handle);}
        this.Handles.Clear();
        this.PointKnobs.Clear();
        this.Outline.Points=[];
        if(this.ShapePath() is not { } Path||this.ChosenPart() is not { } Part||this.Fit() is not { } Fit){return;}
        var Points=this.ReadPoints(Path);
        Point Screen(Point At)=>new(Fit.X+(Part.Bounds.X+At.X*Part.Bounds.Width)*Fit.Scale,Fit.Y+(Part.Bounds.Y+At.Y*Part.Bounds.Height)*Fit.Scale);
        var Line=new PointCollection();
        foreach(var At in Points){Line.Add(Screen(At));}
        this.Outline.Points=Line;
        for(var Index=0;Index<Points.Count;Index++){
            var Next=Points[(Index+1)%Points.Count];
            var Middle=new Point((Points[Index].X+Next.X)/2,(Points[Index].Y+Next.Y)/2);
            var Insert=Index+1;
            var Add=this.Knob(Screen(Middle),8,"UiSub","辺 "+Index+" に点を足す");
            Add.PointerPressed+=(_,Args)=>{
                Args.Handled=true;
                this.InsertPoint(Insert,Middle.X,Middle.Y);
            };
        }
        for(var Index=0;Index<Points.Count;Index++){
            var Number=Index;
            var Handle=this.Knob(Screen(Points[Index]),14,"UiViolet","点 "+Index);
            this.PointKnobs.Add(Handle);
            var Dragging=false;
            Point Moved=default;
            Handle.PointerPressed+=(_,Args)=>{
                Args.Handled=true;
                if(Args.GetCurrentPoint(Handle).Properties.IsRightButtonPressed){
                    this.RemovePoint(Number);
                    return;
                }
                Dragging=Handle.CapturePointer(Args.Pointer);
                Moved=Points[Number];
            };
            Handle.PointerMoved+=(_,Args)=>{
                if(!Dragging){return;}
                Moved=this.DragPoint(Number,Args.GetCurrentPoint(this.Overlay).Position)??Moved;
            };
            Handle.PointerReleased+=(_,Args)=>{
                if(!Dragging){return;}
                Dragging=false;
                Handle.ReleasePointerCapture(Args.Pointer);
                if(Moved!=Points[Number]&&!this.MovePoint(Number,Moved.X,Moved.Y)){this.ShowHandles();}
            };
        }
    }
    private readonly List<Border>PointKnobs=[];
    /// <summary>引いている間は、つまみと線だけを動かす。戻り値は、部品の幅と高さを 1 とした点の場所。</summary>
    internal Point? DragPoint(int Number,Point At){
        if(Number>=this.PointKnobs.Count||this.ChosenPart() is not { } Part||this.Fit() is not { } Fit){return null;}
        Place(this.PointKnobs[Number],At,14);
        this.Outline.Points[Number]=At;
        return new(((At.X-Fit.X)/Fit.Scale-Part.Bounds.X)/Part.Bounds.Width,((At.Y-Fit.Y)/Fit.Scale-Part.Bounds.Y)/Part.Bounds.Height);
    }
    private Border Knob(Point At,double Size,string Color,string Name){
        var Handle=new Border{Width=Size,Height=Size,CornerRadius=new CornerRadius(Size/2),Background=Ui.Brush(Color),BorderBrush=Ui.Brush("UiVoid"),BorderThickness=new Thickness(1)};
        AutomationProperties.SetName(Handle,Name);
        ToolTipService.SetToolTip(Handle,Name);
        Place(Handle,At,Size);
        this.Handles.Add(Handle);
        this.Overlay.Children.Add(Handle);
        return Handle;
    }
    private static void Place(FrameworkElement Handle,Point At,double Size){
        Canvas.SetLeft(Handle,At.X-Size/2);
        Canvas.SetTop(Handle,At.Y-Size/2);
    }
}
