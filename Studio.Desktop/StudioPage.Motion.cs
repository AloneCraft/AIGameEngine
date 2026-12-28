using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Rectangle=Microsoft.UI.Xaml.Shapes.Rectangle;

namespace AIGameEngine.Studio;

/// <summary>
/// 今どこにいるかを示す動き。選択は紫、フォーカスは水色、動作中は琥珀色で、それぞれ 1 か所だけを動かす。
/// 動きを切っても、色と線で同じ状態が分かる。
/// </summary>
public sealed partial class StudioPage {
    private const double SlideMs=240,FocusMs=180,MenuMs=180;
    /// <summary>これより広い場所では、枠の光を 1 周で止める。</summary>
    private const double WideArea=90000;

    private readonly LinearGradientBrush RingBrush=Gradient((0,"#5CE1FF"),(.3,"#FFFFFF"),(.45,"#B9A0FF"),(.7,"#7C3AED"),(1,"#5CE1FF"));
    private readonly LinearGradientBrush RowBrush=Gradient((0,"#00FFFFFF"),(.5,"#59FFFFFF"),(1,"#00FFFFFF"));
    private readonly LinearGradientBrush BusyBrush=Gradient((0,"#00F0B35A"),(.5,"#F0B35A"),(1,"#00F0B35A"));
    private readonly Dictionary<ToggleButton,ToggleButton[]> TabGroups=[];
    private FrameworkElement? FocusItem,FocusFrame;
    private UiIcon? FocusIcon,ShownRowIcon,ShownTool,PointedIcon;
    private object? PointedAt;
    /// <summary>種類ごとの動きをしているアイコンと、始めた時刻。</summary>
    private readonly Dictionary<UiIcon,double> MovingIcons=[];
    private object? FocusIconColor;
    private double FocusFrom,CueFrom;
    private Rect RingFrom,RingAt;
    private bool RingShown;

    private static LinearGradientBrush Gradient(params (double At,string Color)[] Stops){
        var Made=new LinearGradientBrush{StartPoint=new(0,.5),EndPoint=new(1,.5)};
        foreach(var (At,Value) in Stops){
            Made.GradientStops.Add(new GradientStop{Offset=At,Color=(Color)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Color),Value)});
        }
        return Made;
    }

    private void InitializeMotion(){
        UiMotion.Enabled=StudioSettings.Motion;
        this.Motion.IsChecked=StudioSettings.Motion;
        this.Motion.Click+=(_,_)=>{
            var On=this.Motion.IsChecked==true;
            UiMotion.Enabled=On;
            // Windows の設定で止まっていても、利用者が選んだほうを保存する。
            try{StudioSettings.Motion=On;}
            catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){this.ShowError(Error);}
        };
        this.RowLight.Fill=this.RowBrush;
        this.BusyLight.Fill=this.BusyBrush;
        foreach(var Group in new ToggleButton[][]{[this.ViewportTab,this.TimelineTab,this.SourceTab],[this.CodeTextTab,this.GraphTab],
            [this.AssetLibraryToggle,this.FilesTab],[this.DetailTab,this.ChatTab],[this.MoveTool,this.RotateTool,this.ScaleTool]}){
            var Last=Group.First(Tab=>Tab.IsChecked==true);
            foreach(var Tab in Group){
                this.TabGroups[Tab]=Group;
                Tab.Checked+=(_,_)=>{
                    if(Last==Tab){return;}
                    this.SlideTo(this.Place(Last),()=>this.Place(Tab),"UiViolet");
                    Last=Tab;
                };
            }
        }
        foreach(var List in new[]{this.Files,this.Nodes,this.FindResults,this.GamesBox,this.DemosBox,this.TemplatesBox}){this.SlideRows(List);}
        this.Root.AddHandler(UIElement.PointerMovedEvent,new PointerEventHandler((_,Args)=>this.PointIcon(Args.OriginalSource)),true);
        this.Root.AddHandler(UIElement.PointerExitedEvent,new PointerEventHandler((_,Args)=>{
            if(Args.OriginalSource==this.Root){this.PointIcon(null);}
        }),true);
        this.Loaded+=(_,_)=>{
            UiMotion.Tick-=this.Animate;
            UiMotion.Tick+=this.Animate;
            UiMotion.Changed-=this.ShowMotionState;
            UiMotion.Changed+=this.ShowMotionState;
            this.ShowMotionState();
            FocusManager.GettingFocus-=this.ChooseFocusFrame;
            FocusManager.GettingFocus+=this.ChooseFocusFrame;
            UiMotion.Start();
        };
        this.Unloaded+=(_,_)=>{
            UiMotion.Tick-=this.Animate;
            UiMotion.Changed-=this.ShowMotionState;
            FocusManager.GettingFocus-=this.ChooseFocusFrame;
        };
    }

    /// <summary>画面の中は滑る枠で示す。別の層に出る一覧や確認の画面には届かないので、そこだけ標準の枠を使う。</summary>
    private void ChooseFocusFrame(object? Sender,GettingFocusEventArgs Args){
        if(Args.NewFocusedElement is Control Next&&Next is not TextBox){Next.UseSystemFocusVisuals=!Contains(this,Next);}
    }

    /// <summary>「動き」がオンなのに止まっているときは、理由を項目の下に出す。</summary>
    private void ShowMotionState(){
        this.RestartCue();
        this.MotionReason.Visibility=UiMotion.StoppedBySystem?Visibility.Visible:Visibility.Collapsed;
    }

    /// <summary>道具の動きを、R または中心から始め直す。</summary>
    private void RestartCue(){
        this.CueFrom=UiMotion.Now;
        this.NavigationPreview.RestartCue();
    }

    // ---- 位置 ----

    /// <summary>画面の中の場所。見えていなければ null。送れる一覧の中では、見えている部分だけを返す。</summary>
    private Rect? Place(FrameworkElement? Item){
        if(Item is not { IsLoaded:true }||Item.ActualWidth<=0||Item.ActualHeight<=0||!Contains(this,Item)){return null;}
        var Found=Item.TransformToVisual(this.Root).TransformBounds(new Rect(0,0,Item.ActualWidth,Item.ActualHeight));
        for(var Up=VisualTreeHelper.GetParent(Item);Up!=null&&Up!=this.Root;Up=VisualTreeHelper.GetParent(Up)){
            if(Up is UIElement{Visibility:Visibility.Collapsed}){return null;}
            if(Up is not ScrollViewer Scroller){continue;}
            Found.Intersect(Scroller.TransformToVisual(this.Root).TransformBounds(new Rect(0,0,Scroller.ActualWidth,Scroller.ActualHeight)));
            if(Found.IsEmpty||Found.Height<1){return null;}
        }
        return Found;
    }
    private static void Put(FrameworkElement Item,Rect At){
        Canvas.SetLeft(Item,At.X);
        Canvas.SetTop(Item,At.Y);
        Item.Width=Math.Max(0,At.Width);
        Item.Height=Math.Max(0,At.Height);
    }
    private static Rect Between(Rect From,Rect To,double Part)=>new(
        From.X+(To.X-From.X)*Part,From.Y+(To.Y-From.Y)*Part,From.Width+(To.Width-From.Width)*Part,From.Height+(To.Height-From.Height)*Part);

    /// <summary>選んだ場所へ、紫の面を滑らせる。移り終わったら消し、行やボタン自身の色に引き継ぐ。</summary>
    private void SlideTo(Rect? From,Func<Rect?> To,string Color){
        if(From is not { } Start||!UiMotion.Enabled||!this.IsLoaded){return;}
        var Ghost=new Rectangle{Fill=Ui.Brush(Color),IsHitTestVisible=false};
        Put(Ghost,Start);
        this.MotionLayer.Children.Insert(0,Ghost);
        UiMotion.Play(SlideMs,Part=>{
            if(Part>=1||To() is not { } End){
                this.MotionLayer.Children.Remove(Ghost);
                return;
            }
            Put(Ghost,Between(Start,End,Part));
            Ghost.Opacity=.7*(1-Part*Part);
        });
    }
    private void SlideRows(ListView List){
        Rect? Last=null;
        object? LastItem=null;
        FrameworkElement? RowOf(object? Item)=>Item==null?null:List.ContainerFromItem(Item) as FrameworkElement;
        List.SelectionChanged+=(_,_)=>{
            if(List.SelectedItem==LastItem){return;}
            // 前の行が残っていれば今の位置から、一覧を作り直したときは控えた位置から滑らせる。
            var From=this.Place(RowOf(LastItem))??Last;
            LastItem=List.SelectedItem;
            var Next=LastItem;
            this.SlideTo(From,()=>{
                var At=this.Place(RowOf(Next));
                if(At!=null){Last=At;}
                return At;
            },"UiViolet");
        };
    }

    // ---- 1 秒に 30 回の処理 ----

    private void Animate(double Now){
        if(this.XamlRoot is not { IsHostVisible:true }){return;}
        this.AnimateFocus(Now);
        this.AnimateSelection(Now);
        this.NavigationPreview.Adjusting=this.EditingByDrag;
        this.AnimateTool(Now);
        this.AnimateIcons(Now);
        this.AnimateSun();
        this.AnimateBusy(Now);
    }

    /// <summary>枠を付ける部品。検索欄はアイコンを含む行、数値の欄は軸の色の面まで含める。</summary>
    private FrameworkElement FrameOf(FrameworkElement Item){
        if(Item==this.Code){return this.SourceDock;}
        if(Item==this.NavigationPreview.InputHost){return this.ViewportDock;}
        if(Item.Parent is Grid Row&&(Row is EditCell||Row.Children[0] is UiIcon{Kind:"search"})){return Row;}
        return Item;
    }
    private static UiIcon? IconIn(DependencyObject? Root){
        if(Root is UiIcon Found){
            if(Found.Kind is "down" or "right"){return null;}
            return Found;
        }
        for(var Index=0;Root!=null&&Index<VisualTreeHelper.GetChildrenCount(Root);Index++){
            if(IconIn(VisualTreeHelper.GetChild(Root,Index)) is { } Deeper){return Deeper;}
        }
        return null;
    }

    private void AnimateFocus(double Now){
        var Item=this.FocusedElement() as FrameworkElement;
        if(Item!=null&&(Item==this||!Contains(this,Item)||Item is Control{FocusState:FocusState.Unfocused}||(this.SheetOpen&&Contains(this.WorkspaceGrid,Item)))){Item=null;}
        if(Item!=this.FocusItem){
            this.FocusItem=Item;
            this.FocusFrom=Now;
            this.RingFrom=this.RingAt;
            if(this.FocusIcon!=null){
                if(this.FocusIconColor==DependencyProperty.UnsetValue){this.FocusIcon.ClearValue(Control.ForegroundProperty);}
                else{this.FocusIcon.SetValue(Control.ForegroundProperty,this.FocusIconColor);}
            }
            this.FocusIcon=null;
            this.FocusFrame=null;
            if(Item!=null){
                this.FocusFrame=this.FrameOf(Item);
                if(Item!=this.Code&&Item!=this.NavigationPreview.InputHost){this.FocusIcon=IconIn(this.FocusFrame);}
                // 選んだ行の紫の上では、水色より白のままの方が読みやすい。
                if(Item is ListViewItem{IsSelected:true}){this.FocusIcon=null;}
                if(this.FocusIcon!=null){
                    this.FocusIconColor=this.FocusIcon.ReadLocalValue(Control.ForegroundProperty);
                    this.FocusIcon.Foreground=Ui.Brush("UiFocus");
                }
            }
        }
        if(this.Place(this.FocusFrame) is not { } At){
            this.FocusRing.Visibility=Visibility.Collapsed;
            this.RingShown=false;
            return;
        }
        // 2px の隙間に枠を置き、部品の中身を隠さない。画面の端では内側へ寄せる。
        const double Out=UiScale.Gap;
        var Left=Math.Max(0,At.X-Out);
        var Top=Math.Max(0,At.Y-Out);
        var Target=new Rect(Left,Top,Math.Min(this.Root.ActualWidth,At.Right+Out)-Left,Math.Min(this.Root.ActualHeight,At.Bottom+Out)-Top);
        var Age=Now-this.FocusFrom;
        if(!UiMotion.Enabled){
            this.FocusRing.Stroke=Ui.Brush("UiFocus");
            this.FocusRing.Opacity=1;
            this.ShowRing(Target);
            return;
        }
        this.FocusRing.Stroke=this.RingBrush;
        var Wide=At.Width*At.Height>WideArea;
        var Turn=Age/1.8;
        if(Wide){Turn=Math.Min(1,Age/1.2);}
        this.FocusRing.Opacity=Wide?1-.6*Math.Clamp((Age-1.2)/.4,0,1):1;
        if(!Wide||Age<1.7){
            var (Sin,Cos)=Math.SinCos(Turn*Math.Tau);
            this.RingBrush.StartPoint=new(.5+Cos*.5,.5+Sin*.5);
            this.RingBrush.EndPoint=new(.5-Cos*.5,.5-Sin*.5);
        }
        var Slide=UiMotion.Ease(Age*1000/FocusMs);
        if(!this.RingShown){Slide=1;}
        this.ShowRing(Between(this.RingFrom,Target,Slide));
    }
    private void ShowRing(Rect At){
        this.FocusRing.Visibility=Visibility.Visible;
        if(this.RingShown&&At==this.RingAt){return;}
        this.RingShown=true;
        this.RingAt=At;
        Put(this.FocusRing,At);
    }

    /// <summary>選んでいる物の行に光を通す。物を選んでいなければ、開いているファイルの行に通す。</summary>
    private void AnimateSelection(double Now){
        FrameworkElement? Row=null;
        if(this.MenuLayer.Visibility==Visibility.Collapsed&&!this.SheetOpen&&UiMotion.Enabled){
            var List=this.Nodes;
            if(this.ActiveNodeId==null||this.Nodes.SelectedItem==null){List=this.Files;}
            if(List.SelectedItem is { } Chosen){Row=List.ContainerFromItem(Chosen) as FrameworkElement;}
        }
        this.ShownRowIcon=IconIn(Row);
        if(this.Place(Row) is not { } At){
            this.RowLight.Visibility=Visibility.Collapsed;
            return;
        }
        this.RowLight.Visibility=Visibility.Visible;
        Put(this.RowLight,At);
        // 2.2 秒ごとに、はじめの 7 割で左から右へ抜ける。
        var Head=-.4+1.8*UiMotion.Ease(Now%2.2/2.2/.7);
        this.RowBrush.StartPoint=new(Head-.2,.35);
        this.RowBrush.EndPoint=new(Head+.2,.65);
    }

    /// <summary>ポインターの下のボタンまたは行の、先頭のアイコンを覚える。</summary>
    private void PointIcon(object? Source){
        if(Source==this.PointedAt){return;}
        this.PointedAt=Source;
        var Item=Source as DependencyObject;
        while(Item is not (null or ButtonBase or SelectorItem)){Item=VisualTreeHelper.GetParent(Item);}
        this.PointedIcon=Item is Control{IsEnabled:true}?IconIn(Item):null;
    }
    /// <summary>選んだ行と詳細の見出し、フォーカスのある部品、ポインターの下の部品のアイコンを、種類に合わせて動かす。</summary>
    private void AnimateIcons(double Now){
        var Wanted=new List<UiIcon>(4);
        if(UiMotion.Enabled){
            void Add(UiIcon? Icon){
                // 選んでいる道具と動作中の印は、それぞれ別の動きをしている。
                if(Icon is { IsLoaded:true }&&Icon!=this.ShownTool&&!(this.Working&&Icon==this.StatusIcon)&&!Wanted.Contains(Icon)){Wanted.Add(Icon);}
            }
            Add(this.ShownRowIcon);
            if(this.ActiveNodeId!=null){Add(this.EntityIcon);}
            Add(this.FocusIcon);
            Add(this.PointedIcon);
        }
        foreach(var Icon in this.MovingIcons.Keys.Except(Wanted).ToArray()){
            this.MovingIcons.Remove(Icon);
            Icon.Rest();
        }
        foreach(var Icon in Wanted){
            this.MovingIcons.TryAdd(Icon,Now);
            Icon.Play(Now-this.MovingIcons[Icon]);
        }
    }

    /// <summary>道具のアイコンに、面を通る光と同じ意味の動きをさせる。</summary>
    private void AnimateTool(double Now){
        UiIcon? Picture=null;
        if(UiMotion.Enabled&&!this.EditingByDrag&&this.ActiveNodeId!=null&&this.ViewportDock.Visibility==Visibility.Visible){
            Picture=IconIn(new[]{this.MoveTool,this.RotateTool,this.ScaleTool}.First(Tool=>(string)Tool.Tag==this.GizmoMode));
        }
        if(Picture!=this.ShownTool){
            this.ShownTool?.Pose();
            this.ShownTool=Picture;
        }
        if(Picture==null){return;}
        var Turn=(Now-this.CueFrom)/UiMotion.CueSeconds%1;
        var Axis=(int)(Turn*3);
        var Part=Turn*3-Axis;
        var Reach=Math.Sin(Part*Math.PI)*UiScale.Icon/6;
        switch(this.GizmoMode){
            case "Position":
                if(Axis==0){Picture.Pose(X:Reach);}
                else if(Axis==1){Picture.Pose(Y:-Reach);}
                else{Picture.Pose(X:-Reach*.7,Y:Reach*.7);}
                break;
            case "Rotation":
                // R と U の軸のまわりの回転は、横または縦に縮めて見せる。
                var Squash=Math.Cos(Part*Math.Tau);
                if(Axis==0){Picture.Pose(ScaleY:Squash);}
                else if(Axis==1){Picture.Pose(ScaleX:Squash);}
                else{Picture.Pose(Angle:Part*360);}
                break;
            default:
                Picture.Pose(Scale:.75+.5*UiMotion.Wave(Now-this.CueFrom,UiMotion.CueSeconds));
                break;
        }
    }

    private void AnimateBusy(double Now){
        var Show=this.Working&&UiMotion.Enabled;
        if(!Show){
            if(this.BusyLight.Visibility==Visibility.Visible){
                this.BusyLight.Visibility=Visibility.Collapsed;
                this.StatusIcon.Pose();
            }
            return;
        }
        this.StatusIcon.Pose(Angle:Now%.9/.9*360);
        if(this.Place(this.StatusArea) is not { } At){return;}
        this.BusyLight.Visibility=Visibility.Visible;
        Put(this.BusyLight,new Rect(At.X,At.Y-UiScale.Gap,At.Width,UiScale.Gap));
        var Head=-.15+1.3*(Now%1.4/1.4);
        this.BusyBrush.StartPoint=new(Head-.15,.5);
        this.BusyBrush.EndPoint=new(Head+.15,.5);
    }
}
