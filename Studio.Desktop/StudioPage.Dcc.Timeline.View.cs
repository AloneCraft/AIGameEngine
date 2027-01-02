using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

internal enum TimelineItemKind{
    Key,
    Cut,
    Notify,
    Sound
}

/// <summary>選んでいる物。キーだけは、何番目のトラックの何番目かを持つ。</summary>
internal sealed record TimelineItem(TimelineItemKind Kind,int Index,int Key=0);

/// <summary>タイムラインの絵と、ポインターの操作。</summary>
public sealed partial class StudioPage{
    private Image? TimelineVisualImage;
    private bool TimelineScrubbing;
    private TimelineItem? TimelineSelection;
    private bool DraggingTimelineItem,TimelineItemMoved;
    /// <summary>ドラッグしているキーを、今どの時刻に見せているか。離すまでキーは動かさない。</summary>
    private long? TimelineDragTick;
    private const float TimelineRulerHeight=24f;
    private const float TimelineCutHeight=22f;

    private void InitializeVisualTimeline(){
        this.TimelineVisualImage=new Image{Stretch=Stretch.Fill,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
        AutomationProperties.SetName(this.TimelineVisualImage,T("視覚タイムライン","Visual timeline","Línea de tiempo visual","可视时间轴","비주얼 타임라인"));
        this.TimelineVisualHost.Child=this.TimelineVisualImage;
        this.TimelineVisualHost.SizeChanged+=(_,_)=>this.RedrawVisualTimeline();
        this.TimelineVisualHost.PointerPressed+=this.TimelinePointerPressed;
        // 窓を切り替えるなどで離した合図が来なくても、動かした所で決めて履歴に残す。
        this.TimelineVisualHost.PointerCaptureLost+=(_,_)=>this.FinishTimelineDrag();
        this.TimelineVisualHost.PointerMoved+=this.TimelinePointerMoved;
        this.TimelineVisualHost.PointerReleased+=this.TimelinePointerReleased;
        this.InitializeTimelineDrop();
        foreach(var (Label,_,_) in VideoSizes){this.TimelineSizeBox.Items.Add(Label);}
    }

    /// <summary>絵の座標の幅。枠線の内側に合わせる。</summary>
    private int TimelineDrawWidth=>Math.Max(320,(int)Math.Round(this.TimelineVisualHost.ActualWidth-2));

    /// <summary>押した場所を、絵の座標で返す。</summary>
    private (float X,float Y) TimelinePoint(PointerRoutedEventArgs Args){
        var Point=Args.GetCurrentPoint(this.TimelineVisualImage).Position;
        return ((float)(Point.X*this.TimelineDrawWidth/Math.Max(1,this.TimelineVisualImage!.ActualWidth)),(float)Point.Y);
    }

    private void TimelinePointerPressed(object Sender,PointerRoutedEventArgs Args){
        var Point=this.TimelinePoint(Args);
        var Width=this.TimelineDrawWidth;
        if(Point.X<TimelineLabelWidth){return;}
        this.TimelineVisualHost.CapturePointer(Args.Pointer);
        if(this.HitTimelineItem(Point.X,Point.Y,Width) is {} Found){
            this.SelectInTimeline(Found);
            this.DraggingTimelineItem=Found.Kind!=TimelineItemKind.Cut;
            this.TimelineItemMoved=false;
            this.TimelineDragTick=null;
            return;
        }
        this.TimelineScrubbing=true;
        this.SetTimelineTick(this.PositionXToTick(Point.X,Width));
    }

    private void TimelinePointerMoved(object Sender,PointerRoutedEventArgs Args){
        if(!this.TimelineScrubbing&&!this.DraggingTimelineItem){return;}
        var Tick=this.PositionXToTick(this.TimelinePoint(Args).X,this.TimelineDrawWidth);
        if(this.TimelineScrubbing){
            this.SetTimelineTick(Tick);
            return;
        }
        // 動かす間は絵だけを替える。離した所で、並べ直して決める。
        if(this.TimelineSelection is {Kind:TimelineItemKind.Key} Key){
            if((this.TimelineDragTick??this.TickOf(Key))==Tick){return;}
            this.TimelineDragTick=Tick;
            this.TimelineItemMoved=Tick!=this.TickOf(Key);
            this.RedrawVisualTimeline();
            return;
        }
        if(this.TimelineSelection is {} Item&&this.TickOf(Item)!=Tick){
            this.PutTick(Item,Tick);
            this.TimelineItemMoved=true;
            this.RedrawVisualTimeline();
        }
    }

    private void TimelinePointerReleased(object Sender,PointerRoutedEventArgs Args){
        this.FinishTimelineDrag();
        this.TimelineVisualHost.ReleasePointerCapture(Args.Pointer);
    }

    private void FinishTimelineDrag(){
        this.TimelineScrubbing=false;
        if(!this.DraggingTimelineItem){return;}
        this.DraggingTimelineItem=false;
        var Tick=this.TimelineDragTick;
        this.TimelineDragTick=null;
        if(!this.TimelineItemMoved||this.TimelineSelection is not {} Item){return;}
        if(Item.Kind==TimelineItemKind.Key){this.MoveKeys(Item,Tick!.Value);}
        else{this.SettleTick(Item);}
    }

    private long TickOf(TimelineItem Item){
        switch(Item.Kind){
            case TimelineItemKind.Key:return this.TimelineSequence.ScalarTracks[Item.Index].Keys[Item.Key].Tick;
            case TimelineItemKind.Cut:return this.Timeline.CameraCuts[Item.Index].StartTick;
            case TimelineItemKind.Notify:return this.TimelineSequence.Notifies[Item.Index].Tick;
            default:return this.Timeline.Sounds[Item.Index].StartTick;
        }
    }

    private void PutTick(TimelineItem Item,long Tick){
        switch(Item.Kind){
            case TimelineItemKind.Notify:
                this.TimelineSequence.Notifies[Item.Index]=this.TimelineSequence.Notifies[Item.Index] with{Tick=Tick};
                break;
            case TimelineItemKind.Sound:
                this.Timeline.Sounds[Item.Index].StartTick=Tick;
                break;
            default:break;
        }
    }

    /// <summary>動かした物を時刻の順に並べ直す。同じ時刻にあった同じ物は、動かした方に置き換える。</summary>
    private void SettleTick(TimelineItem Item){
        if(Item.Kind==TimelineItemKind.Notify){
            var Moved=this.TimelineSequence.Notifies[Item.Index];
            this.TimelineSequence.Notifies.RemoveAt(Item.Index);
            this.TimelineSelection=new(TimelineItemKind.Notify,DccTimelineEdits.AddNotify(this.TimelineSequence,Moved));
        }
        this.TimelineEdited(T("時刻を移動","Move time","Mover tiempo","移动时间","시각 이동"));
    }

    /// <summary>軸のある項目は、3 つの軸のキーを一緒に動かす。</summary>
    private void MoveKeys(TimelineItem Item,long Tick){
        var (Track,Key)=DccTimelineRoles.Move(this.Timeline,DccTimelineRoles.Together(this.Timeline,Item.Index,Item.Key),Tick);
        this.TimelineSelection=new(TimelineItemKind.Key,Track,Key);
        this.TimelineEdited(T("キーの時刻を移動","Move key time","Mover tiempo de clave","移动关键帧时间","키 시각 이동"));
        this.SetTimelineTick(Tick);
    }

    private long PositionXToTick(float X,float TotalWidth){
        var TrackWidth=Math.Max(40f,TotalWidth-TimelineLabelWidth-36f);
        var Ratio=Math.Clamp((X-TimelineLabelWidth)/TrackWidth,0f,1f);
        return (long)Math.Round(Ratio*this.TimelineSequence.LengthTicks);
    }

    private float TickToPositionX(long Tick,float TotalWidth){
        var TrackWidth=Math.Max(40f,TotalWidth-TimelineLabelWidth-36f);
        var MaxTick=Math.Max(1L,this.TimelineSequence.LengthTicks);
        return TimelineLabelWidth+(float)Math.Clamp((double)Tick/MaxTick,0.0,1.0)*TrackWidth;
    }

    private TimelineItem? HitTimelineItem(float X,float Y,float Width){
        if(Y<TimelineRulerHeight){return null;}
        if(Y<TimelineRulerHeight+TimelineCutHeight){
            var Cut=this.Timeline.CameraCuts.FindIndex(Entry=>X>=this.TickToPositionX(Entry.StartTick,Width)&&X<this.TickToPositionX(Entry.EndTick,Width));
            if(Cut<0){return null;}
            return new(TimelineItemKind.Cut,Cut);
        }
        var Row=(int)((Y-TimelineRulerHeight-TimelineCutHeight)/TimelineRowHeight);
        if(Row<this.TimelineRows.Count){return this.HitRow(this.TimelineRows[Row],Nearest);}
        if(Row==this.TimelineRows.Count){
            var Flags=this.PlainNotifies();
            var Notify=Nearest(Flags.Select(static Entry=>Entry.Tick));
            if(Notify<0){return null;}
            return new(TimelineItemKind.Notify,Flags[Notify].Index);
        }
        var Sound=Nearest(this.Timeline.Sounds.Select(static Entry=>Entry.StartTick));
        if(Sound<0){return null;}
        return new(TimelineItemKind.Sound,Sound);

        int Nearest(IEnumerable<long> Ticks){
            var (Best,Far,Index)=(-1,10f,0);
            foreach(var Tick in Ticks){
                var Gap=MathF.Abs(X-this.TickToPositionX(Tick,Width));
                if(Gap<=Far){(Best,Far)=(Index,Gap);}
                Index++;
            }
            return Best;
        }
    }

    /// <summary>行の中で押したキー。役の行では、その時刻にある最初の項目のキーを選ぶ。</summary>
    private TimelineItem? HitRow(DccTimelineRow Row,Func<IEnumerable<long>,int> Nearest){
        var Ticks=this.TicksOf(Row);
        var Found=Nearest(Ticks);
        if(Found<0){return null;}
        var Tick=Ticks[Found];
        IEnumerable<DccTimelineRow> Rows=[Row];
        if(Row.Item.Length==0){Rows=this.TimelineRows.Where(Each=>Each.Role==Row.Role&&Each.Item.Length>0);}
        foreach(var Each in Rows){
            foreach(var Track in Each.Tracks){
                var Key=this.TimelineSequence.ScalarTracks[Track].Keys.FindIndex(Entry=>Entry.Tick==Tick);
                if(Key>=0){return new(TimelineItemKind.Key,Track,Key);}
            }
            if(Each.Item==DccTimelineRoles.ClipItem&&Each.Role.Length>0){
                var Clip=this.TimelineSequence.Notifies.FindIndex(Entry=>Entry.Tick==Tick&&Entry.Name==DccTimelineRuntime.ClipPrefix+Each.Role);
                if(Clip>=0){return new(TimelineItemKind.Notify,Clip);}
            }
        }
        return null;
    }

    /// <summary>「合図」の行に出す合図。動きのファイルは、役の下の行に出す。</summary>
    private List<(long Tick,string Name,int Index)> PlainNotifies()=>[..this.TimelineSequence.Notifies.Select(static (Entry,Index)=>(Entry.Tick,Name:NotifyLabel(Entry),Index))
        .Where(Entry=>!this.TimelineSequence.Notifies[Entry.Index].Name.StartsWith(DccTimelineRuntime.ClipPrefix,StringComparison.Ordinal))];

    private void RedrawVisualTimeline(){
        if(this.TimelineVisualImage==null){return;}
        var Rows=this.TimelineRows.Count;
        // 何もないときは、落とす場所の案内が入る高さにする。
        var Blank=0f;
        if(Rows==0){Blank=TimelineRowHeight*2;}
        var Width=this.TimelineDrawWidth;
        var Height=(int)Math.Ceiling(TimelineRulerHeight+TimelineCutHeight+(Rows+2)*TimelineRowHeight+Blank);
        this.TimelineVisualHost.Height=Height+2;
        using var Bitmap=DccPreview.Bitmap(this.TimelineVisualImage,Width,Height);
        using var Canvas=DccPreview.Canvas(Bitmap,Width);
        using var Pen=new TimelinePen(Canvas);
        Canvas.Clear(new SKColor(15,14,20));
        Canvas.DrawRect(0,0,TimelineLabelWidth,Height,Pen.Label);
        Canvas.DrawLine(TimelineLabelWidth,0,TimelineLabelWidth,Height,Pen.Grid);
        this.DrawRuler(Pen,Width,Height);
        this.DrawCuts(Pen,Width);
        var Top=TimelineRulerHeight+TimelineCutHeight;
        for(var Index=0;Index<Rows;Index++){
            this.DrawKeys(Pen,this.TimelineRows[Index],Top+Index*TimelineRowHeight,Width);
        }
        Top+=Rows*TimelineRowHeight+Blank;
        Pen.Text(T("合図","Cue","Señal","信号","신호"),8,Top+TimelineRowHeight*.5f+4,Quiet:true);
        this.DrawFlags(Pen,TimelineItemKind.Notify,this.PlainNotifies(),Top,Width);
        Canvas.DrawLine(0,Top+TimelineRowHeight,Width,Top+TimelineRowHeight,Pen.Grid);
        Pen.Text(T("音","Sound","Sonido","声音","소리"),8,Top+TimelineRowHeight*1.5f+4,Quiet:true);
        this.DrawFlags(Pen,TimelineItemKind.Sound,[..this.Timeline.Sounds.Select(static (Entry,Index)=>(Entry.StartTick,Entry.Name,Index))],Top+TimelineRowHeight,Width);
        var Head=this.TickToPositionX(this.TimelineTick,Width);
        Canvas.DrawLine(Head,0,Head,Height,Pen.Head);
        Pen.Shape(Pen.Head,null,(Head-6,0),(Head+6,0),(Head,9));
        this.TimelineVisualImage.Source=ToBitmap(Bitmap);
    }

    /// <summary>目盛り。数が詰まらない間隔を、長さから選ぶ。</summary>
    private void DrawRuler(TimelinePen Pen,int Width,int Height){
        Pen.Canvas.DrawLine(0,TimelineRulerHeight,Width,TimelineRulerHeight,Pen.Grid);
        var Length=this.TimelineSequence.LengthTicks;
        long[] Steps=[6,15,30,60,120,300,600,1800,3600];
        var Step=Steps.FirstOrDefault(Entry=>this.TickToPositionX(Entry,Width)-TimelineLabelWidth>=44f);
        if(Step==0){Step=Math.Max(7200,Length/8);}
        for(var Tick=0L;Tick<=Length;Tick+=Step){
            var X=this.TickToPositionX(Tick,Width);
            Pen.Canvas.DrawLine(X,0,X,Height,Pen.Grid);
            Pen.Text($"{Tick/(double)DccTimelineDocument.TickRate:0.##}s",X+3,16,Quiet:true);
        }
        Pen.Text(T("時刻","Time","Tiempo","时间","시각"),8,16,Quiet:true);
    }

    private void DrawCuts(TimelinePen Pen,int Width){
        Pen.Canvas.DrawLine(0,TimelineRulerHeight+TimelineCutHeight,Width,TimelineRulerHeight+TimelineCutHeight,Pen.Grid);
        Pen.Text(T("カット","Cut","Corte","镜头","컷"),8,TimelineRulerHeight+15,Quiet:true);
        SKColor[] Colors=[new(72,54,126),new(52,86,118),new(88,62,98),new(56,92,84)];
        for(var Index=0;Index<this.Timeline.CameraCuts.Count;Index++){
            var Cut=this.Timeline.CameraCuts[Index];
            var (From,To)=(this.TickToPositionX(Cut.StartTick,Width),this.TickToPositionX(Cut.EndTick,Width));
            using var Fill=new SKPaint{Color=Colors[Index%Colors.Length]};
            var Area=new SKRect(From+1,TimelineRulerHeight+3,Math.Max(From+5,To-1),TimelineRulerHeight+TimelineCutHeight-3);
            Pen.Canvas.DrawRect(Area,Fill);
            if(this.TimelineSelection==new TimelineItem(TimelineItemKind.Cut,Index)){Pen.Canvas.DrawRect(Area,Pen.ChosenEdge);}
            Pen.Canvas.Save();
            Pen.Canvas.ClipRect(Area);
            Pen.Text(Cut.CameraName,From+5,TimelineRulerHeight+15);
            Pen.Canvas.Restore();
        }
    }

    private void DrawKeys(TimelinePen Pen,DccTimelineRow Row,float Top,int Width){
        var Middle=Top+TimelineRowHeight*0.5f;
        var IsRole=Row.Item.Length==0;
        Pen.Canvas.DrawLine(0,Top+TimelineRowHeight,Width,Top+TimelineRowHeight,Pen.Grid);
        var Ticks=this.TicksOf(Row);
        if(Ticks.Count>=2){Pen.Canvas.DrawLine(this.TickToPositionX(Ticks[0],Width),Middle,this.TickToPositionX(Ticks[^1],Width),Middle,Pen.Curve);}
        long? Chosen=null;
        if(!IsRole&&this.TimelineSelection is {} Item&&this.IsInTimeline(Item)&&this.IsInRow(Item,Row)){Chosen=this.TickOf(Item);}
        foreach(var Tick in Ticks){
            var (Shown,Size,Paint)=(Tick,TimelineRowHeight*.26f,Pen.Key);
            // 役の行は、中の項目のキーがある時刻を小さく示す。
            if(IsRole){(Size,Paint)=(TimelineRowHeight*.17f,Pen.Curve);}
            if(Tick==Chosen){(Shown,Size,Paint)=(this.TimelineDragTick??Tick,TimelineRowHeight*.34f,Pen.Chosen);}
            var X=this.TickToPositionX(Shown,Width);
            Pen.Shape(Paint,Pen.KeyEdge,(X,Middle-Size),(X+Size,Middle),(X,Middle+Size),(X-Size,Middle));
        }
    }

    private bool IsInRow(TimelineItem Item,DccTimelineRow Row){
        if(Item.Kind==TimelineItemKind.Key){return Row.Tracks.Contains(Item.Index);}
        return Item.Kind==TimelineItemKind.Notify&&Row.Item==DccTimelineRoles.ClipItem&&this.TimelineSequence.Notifies[Item.Index].Name==DccTimelineRuntime.ClipPrefix+Row.Role;
    }

    /// <summary>字幕は、名前の代わりに文を見せる。</summary>
    private static string NotifyLabel(DccMotionNotify Notify){
        if(!Notify.Name.StartsWith(DccTimelineSubtitles.Prefix,StringComparison.Ordinal)){return Notify.Name;}
        return T("「","“","“","“","‘")+Notify.Payload.Split('|')[0].Trim()+T("」","”","”","”","’");
    }

    /// <summary>旗と名前。次の旗までに入らない名前は切る。</summary>
    private void DrawFlags(TimelinePen Pen,TimelineItemKind Kind,IReadOnlyList<(long Tick,string Name,int Index)> Entries,float Top,int Width){
        for(var Index=0;Index<Entries.Count;Index++){
            var X=this.TickToPositionX(Entries[Index].Tick,Width);
            var Paint=Pen.Flag;
            if(this.TimelineSelection==new TimelineItem(Kind,Entries[Index].Index)){Paint=Pen.Chosen;}
            Pen.Canvas.DrawRect(X-2,Top+3,4,TimelineRowHeight-6,Paint);
            var Together=Entries.Where(Entry=>Entry.Tick==Entries[Index].Tick).ToList();
            if(Together[0]!=Entries[Index]){continue;}
            var Right=(float)Width;
            foreach(var Next in Entries){if(Next.Tick>Entries[Index].Tick){Right=Math.Min(Right,this.TickToPositionX(Next.Tick,Width)-3);}}
            Pen.Canvas.Save();
            Pen.Canvas.ClipRect(new(X+4,Top,Math.Max(X+4,Right),Top+TimelineRowHeight));
            Pen.Text(string.Join(" / ",Together.Select(static Entry=>Entry.Name).Distinct()),X+5,Top+TimelineRowHeight*.5f+4,Paint:Paint);
            Pen.Canvas.Restore();
        }
    }

    /// <summary>タイムラインの絵に使う色と線。</summary>
    private sealed class TimelinePen(SKCanvas Canvas):IDisposable{
        internal readonly SKCanvas Canvas=Canvas;
        internal readonly SKPaint Label=new(){Color=new SKColor(23,21,29)};
        internal readonly SKPaint Grid=new(){Color=new SKColor(43,40,56),StrokeWidth=1};
        internal readonly SKPaint Curve=new(){Color=new SKColor(124,104,210,160),StrokeWidth=1.5f,IsAntialias=true};
        internal readonly SKPaint Key=new(){Color=new SKColor(186,162,255),IsAntialias=true};
        internal readonly SKPaint KeyEdge=new(){Color=new SKColor(20,18,28),StrokeWidth=1.5f,Style=SKPaintStyle.Stroke,IsAntialias=true};
        internal readonly SKPaint Chosen=new(){Color=new SKColor(255,212,96),IsAntialias=true};
        internal readonly SKPaint ChosenEdge=new(){Color=new SKColor(255,212,96),StrokeWidth=1.5f,Style=SKPaintStyle.Stroke};
        internal readonly SKPaint Flag=new(){Color=new SKColor(112,214,162),IsAntialias=true};
        internal readonly SKPaint Head=new(){Color=new SKColor(154,108,255),StrokeWidth=2f};
        private readonly SKPaint Plain=new(){Color=new SKColor(236,232,248),IsAntialias=true};
        private readonly SKPaint Weak=new(){Color=new SKColor(168,162,188),IsAntialias=true};
        private readonly SKFont Font=MakeUiFont(12f);

        internal void Text(string Value,float X,float Y,bool Quiet=false,SKPaint? Paint=null){
            Paint??=this.Plain;
            if(Quiet){Paint=this.Weak;}
            this.Canvas.DrawText(Value,X,Y,SKTextAlign.Left,this.Font,Paint);
        }

        internal void Shape(SKPaint Fill,SKPaint? Edge,params (float X,float Y)[] Points){
            using var Builder=new SKPathBuilder();
            Builder.MoveTo(Points[0].X,Points[0].Y);
            foreach(var Point in Points.AsSpan(1)){Builder.LineTo(Point.X,Point.Y);}
            Builder.Close();
            using var Path=Builder.Detach();
            this.Canvas.DrawPath(Path,Fill);
            if(Edge!=null){this.Canvas.DrawPath(Path,Edge);}
        }

        public void Dispose(){
            foreach(var Paint in new[]{this.Label,this.Grid,this.Curve,this.Key,this.KeyEdge,this.Chosen,this.ChosenEdge,this.Flag,this.Head,this.Plain,this.Weak}){Paint.Dispose();}
            this.Font.Dispose();
        }
    }
}
