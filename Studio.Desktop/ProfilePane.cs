using System.Globalization;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;

namespace AIGameEngine.Studio;

/// <summary>
/// 測った速さを見せる。フレームごとの時間、選んだフレームのスレッド別の帯、処理の表を縦に並べる。
/// 画面と GPU を待つ時間は CPU の時間に混ぜず、いつも別に書く。
/// </summary>
internal sealed class ProfilePane:UserControl{
    private const double ChartHeight=96,LaneLabel=88;
    /// <summary>表に出す下限。CPU の時間に対する割合。</summary>
    private const double SmallestShare=0.001;
    private readonly StackPanel Root=new(){Spacing=UiScale.Gap};
    private readonly TextBlock Summary=Ui.Text("");
    private readonly TextBlock FrameDetail=Ui.Text("",Quiet:true),LaneDetail=Ui.Text("",Quiet:true);
    private readonly Canvas Frames=new(){Background=Ui.Brush("UiPanel")},Lanes=new(){Background=Ui.Brush("UiPanel")};
    private readonly ContentControl FrameChart=new(){IsTabStop=true,HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private readonly Grid Table=new(){ColumnSpacing=UiScale.Gap,RowSpacing=UiScale.Gap,Background=Ui.Brush("UiPanel"),Padding=new Thickness(1)};
    private readonly List<(Rect Area,string Text)> LaneAreas=[];
    private ProfileRecording? Recording;
    private ProfileFrameTime[] Times=[];
    private int Selected;

    internal ProfilePane(){
        this.FrameChart.Content=this.Frames;
        AutomationProperties.SetName(this.Lanes,"スレッド別の動き");
        AutomationProperties.SetName(this.FrameChart,"フレームごとの時間。左右の矢印キーと Home、End で選ぶ");
        this.Root.Children.Add(this.Summary);
        this.Root.Children.Add(Title("フレームごとの CPU の時間"));
        this.Root.Children.Add(Legend(("ProfileSerial","1 本で動いた時間"),("ProfileSplit","分けて動いた時間")));
        this.Root.Children.Add(this.FrameChart);
        this.Root.Children.Add(this.FrameDetail);
        this.Root.Children.Add(Title("選んだフレームのスレッド別の動き"));
        this.Root.Children.Add(Legend(("ProfileSerial","1 本で動いた処理"),("ProfileSplit","分けて動いた処理"),("UiHover","画面と GPU を待つ")));
        this.Root.Children.Add(this.Lanes);
        this.Root.Children.Add(this.LaneDetail);
        this.Root.Children.Add(Title("処理ごとの時間（長い順、1 フレームの平均）"));
        this.Root.Children.Add(this.Table);
        this.Content=this.Root;
        this.Visibility=Visibility.Collapsed;
        this.Frames.SizeChanged+=(_,Args)=>{if(Args.NewSize.Width!=Args.PreviousSize.Width){this.DrawFrames();}};
        this.Lanes.SizeChanged+=(_,Args)=>{if(Args.NewSize.Width!=Args.PreviousSize.Width){this.DrawLanes();}};
        this.Frames.PointerMoved+=(_,Args)=>this.DescribeFrame(this.FrameAt(Args.GetCurrentPoint(this.Frames).Position.X));
        this.Frames.PointerExited+=(_,_)=>this.DescribeFrame(this.Selected);
        this.Frames.PointerPressed+=(_,Args)=>{
            this.FrameChart.Focus(FocusState.Pointer);
            this.Select(this.FrameAt(Args.GetCurrentPoint(this.Frames).Position.X));
        };
        this.FrameChart.KeyDown+=(_,Args)=>{
            int? Next=Args.Key switch{VirtualKey.Left=>this.Selected-1,VirtualKey.Right=>this.Selected+1,VirtualKey.Home=>0,VirtualKey.End=>int.MaxValue,_=>null};
            if(Next is not {} Index){return;}
            Args.Handled=true;
            this.Select(Index);
        };
        this.Lanes.PointerMoved+=(_,Args)=>{
            var Point=Args.GetCurrentPoint(this.Lanes).Position;
            // 中の処理を後から重ねて描くので、後ろから探す。
            var Found=this.LaneAreas.FindLastIndex(Item=>Point.X>=Item.Area.X-2&&Point.X<=Item.Area.Right+2&&Point.Y>=Item.Area.Y&&Point.Y<=Item.Area.Bottom);
            this.LaneDetail.Text=Found<0?LaneHint:this.LaneAreas[Found].Text;
        };
        this.Lanes.PointerExited+=(_,_)=>this.LaneDetail.Text=LaneHint;
    }

    private const string LaneHint="帯にポインターを重ねると、処理の名前と時間が出ます。";

    internal void Show(ProfileResult Result,ProfileRecording Recording){
        this.Recording=Recording;
        this.Times=[..ProfileFrameTime.Measure(Recording).Where(Frame=>Frame.Index>=Result.SkipFrames)];
        this.Summary.Text=ProfileText.Conditions(Result)+Environment.NewLine+ProfileText.Summary(Result.Report);
        this.FillTable(Result.Report);
        this.Visibility=Visibility.Visible;
        // いちばん重いフレームから見せる。
        this.Selected=0;
        for(var Index=1;Index<this.Times.Length;Index++){if(this.Times[Index].Work>this.Times[this.Selected].Work){this.Selected=Index;}}
        this.Select(this.Selected);
    }

    private void Select(int Index){
        if(this.Times.Length==0){return;}
        this.Selected=Math.Clamp(Index,0,this.Times.Length-1);
        this.DescribeFrame(this.Selected);
        this.DrawFrames();
        this.DrawLanes();
    }

    private int FrameAt(double X)=>(int)(X/Math.Max(1,this.Frames.ActualWidth)*this.Times.Length);

    private void DescribeFrame(int Index){
        if(this.Times.Length==0){return;}
        var Frame=this.Times[Math.Clamp(Index,0,this.Times.Length-1)];
        this.FrameDetail.Text=$"フレーム {Frame.Index}　CPU {ProfileText.Milliseconds(Frame.Work)} ms（1 本 {ProfileText.Milliseconds(Frame.Serial)}、分けた処理 {ProfileText.Milliseconds(Frame.Split)}）　画面と GPU を待つ {ProfileText.Milliseconds(Frame.Wait)} ms　固定ティック {Frame.Ticks} 回";
    }

    private void DrawFrames(){
        var Width=this.Frames.ActualWidth;
        var Height=UiScale.Size(ChartHeight);
        this.Frames.Height=Height;
        this.Frames.Children.Clear();
        if(Width<=0||this.Times.Length==0){return;}
        var Top=RoundUp(this.Times.Max(static Frame=>Frame.Work));
        var Slot=Width/this.Times.Length;
        var Gap=Slot>=6?2:Slot>=3?1:0;
        Add(this.Frames,new Rectangle{Width=Math.Max(3,Slot),Height=Height,Fill=Ui.Brush("UiHover")},this.Selected*Slot,0);
        foreach(var Share in new[]{0.5,1.0}){
            Add(this.Frames,new Rectangle{Width=Width,Height=1,Fill=Ui.Brush("UiCell")},0,Height*(1-Share));
        }
        GeometryGroup Serial=new(),Split=new();
        for(var Index=0;Index<this.Times.Length;Index++){
            var Frame=this.Times[Index];
            var Low=Frame.Serial/Top*Height;
            var High=Frame.Split/Top*Height;
            var Bar=Math.Min(24,Slot-Gap);
            if(Low>0){Serial.Children.Add(new RectangleGeometry{Rect=new Rect(Index*Slot,Height-Low,Bar,Low)});}
            if(High>0){Split.Children.Add(new RectangleGeometry{Rect=new Rect(Index*Slot,Height-Low-High,Bar,Math.Max(0.5,High-(High>4?2:0)))});}
        }
        Add(this.Frames,new Microsoft.UI.Xaml.Shapes.Path{Data=Serial,Fill=Ui.Brush("ProfileSerial")},0,0);
        Add(this.Frames,new Microsoft.UI.Xaml.Shapes.Path{Data=Split,Fill=Ui.Brush("ProfileSplit")},0,0);
        // 目盛りの文字は棒に重なるので、下地を敷く。
        foreach(var Share in new[]{0.5,1.0}){
            Add(this.Frames,new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1,0,3,0),
                Child=Ui.Text((Top*Share).ToString("0.###",CultureInfo.InvariantCulture)+" ms",Quiet:true)},0,Height*(1-Share)+1);
        }
    }

    private void DrawLanes(){
        this.Lanes.Children.Clear();
        this.LaneAreas.Clear();
        this.LaneDetail.Text=LaneHint;
        var Label=UiScale.Size(LaneLabel);
        var Width=this.Lanes.ActualWidth-Label;
        if(Width<=0||this.Recording is not {} Data||this.Times.Length==0){return;}
        var Frame=this.Times[this.Selected];
        var Row=UiScale.Row;
        var Y=0.0;
        var Sections=Data.Sections.ToDictionary(static S=>S.Id);
        for(var Lane=0;Lane<Data.Lanes.Length;Lane++){
            var Records=Data.Lanes[Lane].Records.Where(R=>R.Frame==Frame.Index&&R.Section>=0&&(R.Kind==ProfileKind.Work||R.Kind==ProfileKind.Section)).ToArray();
            if(Records.Length==0){continue;}
            var Name=Ui.Text(Lane==0?"主のスレッド":$"スレッド {Lane+1}",Quiet:true);
            Name.TextWrapping=TextWrapping.NoWrap;
            Add(this.Lanes,Name,1,Y);
            // 含んでいる側を先に描き、中の処理を上に重ねる。
            foreach(var Record in Records.OrderBy(static R=>R.Start).ThenByDescending(static R=>R.Milliseconds)){
                var Section=Sections[Record.Section];
                var X=Label+Math.Clamp((Record.Start-Frame.Start)/Frame.Milliseconds,0,1)*Width;
                var Long=Math.Clamp(Record.Milliseconds/Frame.Milliseconds*Width,1,Math.Max(1,Label+Width-X));
                var Area=new Rect(X,Y+1,Long>4?Long-1:Long,Row-2);
                var Color=Section.Waits?"UiHover":Record.Kind==ProfileKind.Work||Frame.SplitSections.Contains(Record.Section)?"ProfileSplit":"ProfileSerial";
                Add(this.Lanes,new Rectangle{Width=Area.Width,Height=Area.Height,Fill=Ui.Brush(Color)},Area.X,Area.Y);
                this.LaneAreas.Add((Area,$"{ProfileText.Phase(Section.Group)} / {ProfileText.ShortName(Section.Name)}　{ProfileText.Milliseconds(Record.Milliseconds)} ms"
                    +(Record.Kind==ProfileKind.Work?$"　仕事 {Record.Jobs} 個":Record.Rows>0?$"　{Record.Rows} 件":"")));
            }
            Y+=Row+UiScale.Gap;
        }
        this.Lanes.Height=Y;
    }

    private void FillTable(ProfileReport Report){
        this.Table.Children.Clear();
        this.Table.ColumnDefinitions.Clear();
        this.Table.RowDefinitions.Clear();
        string[] Heads=["処理","時間 ms","1 本 ms","件数","本数","並列化率","上限","分けたときの全体","なくしたときの全体","1 本で動く理由"];
        string[] Hints=["","","1 本の設定で動かした実測","1 フレームに回した行の数","","1 本の実測と比べた、並列にできた割合","本数をいくら増やしても超えない、この処理の倍率",
            "この処理を今の並列の処理と同じ効率で分けたときの、全体の倍率の見込み","この処理の時間が 0 になったときの、全体の倍率。これより速くはならない",""];
        for(var Column=0;Column<Heads.Length;Column++){
            this.Table.ColumnDefinitions.Add(new(){Width=Column==Heads.Length-1?new GridLength(1,GridUnitType.Star):GridLength.Auto});
            var Head=this.Cell(Heads[Column],0,Column,Quiet:true);
            if(Hints[Column].Length>0){ToolTipService.SetToolTip(Head,Hints[Column]);}
        }
        this.Table.RowDefinitions.Add(new(){Height=GridLength.Auto});
        foreach(var Row in Report.Rows.Where(R=>!R.IsLoop&&!R.Waits&&R.Own>=Report.Milliseconds*SmallestShare).OrderByDescending(static R=>R.Own)){
            var At=this.Table.RowDefinitions.Count;
            this.Table.RowDefinitions.Add(new(){Height=GridLength.Auto});
            string[] Values=[ProfileText.Phase(Row.Group)+" / "+ProfileText.ShortName(Row.Name),ProfileText.Milliseconds(Row.Own),Row.Own==Row.Milliseconds&&Row.Single is {} One?ProfileText.Milliseconds(One):"—",
                Row.Rows.ToString("#,0",CultureInfo.InvariantCulture),Row.Workers.ToString(CultureInfo.InvariantCulture),ProfileText.Fraction(Row),ProfileText.Limit(Row.Scaling??Row.EstimatedScaling),
                ProfileText.Times(Row.WholeEstimate),ProfileText.Times(Row.WholeLimit),Row.Note??""];
            for(var Column=0;Column<Values.Length;Column++){this.Cell(Values[Column],At,Column,Quiet:false);}
        }
    }

    private TextBlock Cell(string Value,int Row,int Column,bool Quiet){
        var Text=Ui.Text(Value,Quiet);
        var IsNumber=Column is >0 and <9;
        Text.TextAlignment=IsNumber?TextAlignment.Right:TextAlignment.Left;
        if(Column<9){Text.TextWrapping=TextWrapping.NoWrap;}
        if(Column==0){Text.MaxWidth=UiScale.Size(280);Text.TextTrimming=TextTrimming.CharacterEllipsis;ToolTipService.SetToolTip(Text,Value);}
        Text.Margin=new Thickness(0,0,Column==9?0:10,0);
        Grid.SetRow(Text,Row);
        Grid.SetColumn(Text,Column);
        this.Table.Children.Add(Text);
        return Text;
    }

    private static TextBlock Title(string Value)=>new(){Text=Value,Margin=new Thickness(1,8,0,0)};

    private static StackPanel Legend(params (string Color,string Text)[] Items){
        var Row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=12,Margin=new Thickness(1,0,0,0)};
        foreach(var (Color,Text) in Items){
            Row.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Spacing=2,Children={
                new Rectangle{Width=10,Height=10,Fill=Ui.Brush(Color),VerticalAlignment=VerticalAlignment.Center},Ui.Text(Text,Quiet:true)}});
        }
        return Row;
    }

    /// <summary>目盛りの上の端。1、2、5 の並びに切り上げる。</summary>
    private static double RoundUp(double Value){
        if(!(Value>0)){return 1;}
        var Unit=Math.Pow(10,Math.Floor(Math.Log10(Value)));
        foreach(var Step in new[]{1,2,5}){if(Value<=Step*Unit){return Step*Unit;}}
        return 10*Unit;
    }

    private static void Add(Canvas Target,FrameworkElement Item,double X,double Y){
        Canvas.SetLeft(Item,X);
        Canvas.SetTop(Item,Y);
        Target.Children.Add(Item);
    }
}
