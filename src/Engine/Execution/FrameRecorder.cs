using System.Buffers;
using System.Diagnostics;
using System.Text.Json;

namespace AIGameEngine.Execution;

/// <summary>記録 1 件の種類。書き出した JSON では、この番号を使う。</summary>
internal enum FrameRecordKind:byte{
    /// <summary>システムや処理の区間。ゲームのスレッドの時間。</summary>
    Section=0,
    /// <summary>仕事を分けて、全部終わるまで待った範囲。</summary>
    Split=1,
    /// <summary>1 本のスレッドが、分けた仕事をしていた範囲。</summary>
    Work=2,
    /// <summary>組の中のループ 1 つ。長さは、全部のスレッドが使った時間の合計。</summary>
    Loop=3,
    /// <summary>固定ティック 1 回。行の数の欄にティックの番号の下位が入る。</summary>
    Tick=4,
}

/// <summary>
/// 直近のフレームの細かい時間の記録（診断用）。決まった大きさの置き場を輪のように上書きするので、場所の名前が出そろった後は確保をしない。
/// スレッドごとに置き場を分け、自分の置き場にだけ書く。入っていないときの手間は、null かどうかを見るだけ。
/// </summary>
/// <name ja="フレーム記録器" en="Frame recorder" es="Grabador de fotogramas" zh="帧记录器" ko="프레임 기록기"/>
/// <name of="FrameCapacity" ja="残すフレーム数" en="Frame capacity" es="Capacidad de fotogramas" zh="帧容量" ko="프레임 용량"/>
/// <name of="RecordCapacity" ja="残す記録の件数" en="Record capacity" es="Capacidad de registros" zh="记录容量" ko="기록 용량"/>
public sealed class FrameRecorder{
    public const string Schema="cge-profile/1";
    /// <summary>これより短い隙間しかない同じ仕事は、1 件にまとめる。</summary>
    private static readonly long MergedGap=Stopwatch.Frequency/500_000;
    private const int MaximumDepth=16;

    private struct Record{
        internal long Start;
        internal long End;
        internal int Frame;
        internal int Section;
        internal int Rows;
        internal int Workers;
        internal int Jobs;
        internal FrameRecordKind Kind;
    }

    private struct Frame{
        internal int Index;
        internal int Ticks;
        internal long Start;
        internal long End;
        /// <summary>始めたときは、それまでの確保の合計。終えた後は、このフレームで確保した量。</summary>
        internal long Allocated;
    }

    private sealed class Lane(string Name,int Capacity){
        internal readonly string Name=Name;
        internal readonly Record[]Records=new Record[Capacity];
        internal long Count;

        internal void Add(in Record Value)=>this.Records[(int)(this.Count++&(this.Records.Length-1))]=Value;
        internal ref Record Last=>ref this.Records[(int)((this.Count-1)&(this.Records.Length-1))];
    }

    private sealed class Section(int Index,Section?Parent,string Group,string Name,bool Waits){
        internal readonly int Index=Index;
        internal readonly Section?Parent=Parent;
        internal readonly string Group=Group;
        internal readonly string Name=Name;
        internal readonly bool Waits=Waits;
        /// <summary>前に見つけた子と、その次に来た区間。毎回同じ順に来るので、名前を探さずに済む。</summary>
        internal Section?Cursor;
        internal Section?After;
    }

    private struct Open{
        internal Section Section;
        internal long Start;
        internal int Rows;
        internal int Workers;
        internal int Jobs;
    }

    [ThreadStatic]private static FrameRecorder?ActiveRecorder;
    [ThreadStatic]private static FrameRecorder?LaneOwner;
    [ThreadStatic]private static Lane?OwnLane;

    private readonly Frame[]Frames;
    private readonly int WorkerCapacity;
    private readonly Lock LaneGate=new();
    private readonly List<Lane>Lanes=[];
    private readonly Section Root=new(-1,null,string.Empty,string.Empty,Waits:false);
    private readonly List<Section>Sections=[];
    private readonly Dictionary<(int Parent,string Group,string Name),Section>SectionByName=[];
    private readonly Open[]Stack=new Open[MaximumDepth];
    private int Depth;
    private int FrameCount;
    private bool InFrame;
    private long TickStart;
    /// <summary>ゲームのスレッドの置き場。フレームを始めたスレッドのもの。</summary>
    private Lane Game;

    /// <param name="FrameCapacity">残すフレームの数。</param>
    /// <param name="RecordCapacity">ゲームのスレッドに残す件数。2 の累乗に切り上げる。ほかのスレッドはその 4 分の 1。</param>
    public FrameRecorder(int FrameCapacity=600,int RecordCapacity=1<<17){
        ArgumentOutOfRangeException.ThrowIfLessThan(FrameCapacity,1);
        ArgumentOutOfRangeException.ThrowIfLessThan(RecordCapacity,16);
        this.Frames=new Frame[FrameCapacity];
        var Rounded=(int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)RecordCapacity);
        this.WorkerCapacity=Math.Max(16,Rounded/4);
        this.Game=new Lane("Game",Rounded);
        this.Lanes.Add(this.Game);
    }

    /// <summary>今のスレッドで測っている記録。測っていなければ null。</summary>
    public static FrameRecorder?Active=>ActiveRecorder;

    /// <summary>始めてからのフレームの数。上書きした分も含む。</summary>
    public int RecordedFrames=>this.FrameCount;

    public void BeginFrame(){
        this.EndFrame();
        ActiveRecorder=this;
        LaneOwner=this;
        OwnLane=this.Game;
        this.InFrame=true;
        ref var Frame=ref this.Frames[this.FrameCount%this.Frames.Length];
        Frame=new Frame{Index=this.FrameCount,Allocated=GC.GetTotalAllocatedBytes(),Start=Stopwatch.GetTimestamp()};
    }

    /// <summary>フレームを終える。途中で抜けて開いたままの区間も閉じる。</summary>
    public void EndFrame(){
        if(!this.InFrame){return;}
        var Now=Stopwatch.GetTimestamp();
        while(this.Depth>0){this.Close(Now);}
        ref var Frame=ref this.Frames[this.FrameCount%this.Frames.Length];
        Frame.End=Now;
        Frame.Allocated=GC.GetTotalAllocatedBytes()-Frame.Allocated;
        this.FrameCount++;
        this.InFrame=false;
        ActiveRecorder=null;
    }

    public void BeginTick()=>this.TickStart=Stopwatch.GetTimestamp();

    public void EndTick(ulong Tick){
        if(!this.InFrame){return;}
        this.Frames[this.FrameCount%this.Frames.Length].Ticks++;
        this.Game.Add(new Record{Kind=FrameRecordKind.Tick,Frame=this.FrameCount,Section=-1,Rows=(int)(Tick&int.MaxValue),Start=this.TickStart,End=Stopwatch.GetTimestamp()});
    }

    /// <summary>ループの区間を始める。前の区間は同じ時刻で終える。</summary>
    public void Begin(string Group,string Name){
        if(!this.InFrame){return;}
        var Now=Stopwatch.GetTimestamp();
        while(this.Depth>0){this.Close(Now);}
        this.Push(this.Root,Group,Name,Waits:false,Now);
    }

    /// <summary>ループの区間を終える。</summary>
    public void End(){
        if(this.Depth==0){return;}
        var Now=Stopwatch.GetTimestamp();
        while(this.Depth>0){this.Close(Now);}
    }

    /// <summary>今の区間が扱った件数を足す。</summary>
    public void AddRows(int Rows){
        if(this.Depth>0){this.Stack[this.Depth-1].Rows+=Rows;}
    }

    /// <summary>今の区間の中の処理を測り始める。測っていなければ何もしない。返した値を <see cref="Leave"/> に渡す。</summary>
    /// <param name="Waits">計算ではなく、GPU や画面の更新を待つ時間か。</param>
    public static int Enter(string Name,bool Waits=false){
        if(ActiveRecorder is not {InFrame:true}Recorder||Recorder.Depth==MaximumDepth){return -1;}
        var Parent=Recorder.Depth==0?Recorder.Root:Recorder.Stack[Recorder.Depth-1].Section;
        Recorder.Push(Parent,string.Empty,Name,Waits,Stopwatch.GetTimestamp());
        return Recorder.Depth;
    }

    /// <summary>処理の区間を終える。例外で中の区間が開いたままなら、それも終える。</summary>
    public static void Leave(int Token,int Rows=0){
        if(Token<0||ActiveRecorder is not {}Recorder||Recorder.Depth<Token){return;}
        var Now=Stopwatch.GetTimestamp();
        while(Recorder.Depth>Token){Recorder.Close(Now);}
        Recorder.Stack[Token-1].Rows+=Rows;
        Recorder.Close(Now);
    }

    /// <summary>今の区間の番号。分けた仕事を <see cref="AddWork"/> で書くときに使う。</summary>
    public int CurrentSection=>this.Depth==0?-1:this.Stack[this.Depth-1].Section.Index;
    public int CurrentFrame=>this.FrameCount;

    /// <summary>仕事を分けて、全部終わるまで待った範囲を書く。ゲームのスレッドから呼ぶ。</summary>
    public void AddSplit(long Start,int Rows,int Workers,int Jobs){
        if(this.Depth==0){return;}
        ref var Open=ref this.Stack[this.Depth-1];
        Open.Rows+=Rows;
        Open.Jobs+=Jobs;
        Open.Workers=Math.Max(Open.Workers,Workers);
        this.Game.Add(new Record{Kind=FrameRecordKind.Split,Frame=this.FrameCount,Section=Open.Section.Index,Rows=Rows,Workers=Workers,Jobs=Jobs,Start=Start,End=Stopwatch.GetTimestamp()});
    }

    /// <summary>今のスレッドが、分けた仕事をしていた範囲を書く。どのスレッドから呼んでもよい。</summary>
    public void AddWork(int Frame,int Section,long Start,int Jobs){
        var End=Stopwatch.GetTimestamp();
        var Lane=LaneOwner==this?OwnLane!:this.CreateLane();
        if(Lane.Count>0){
            ref var Last=ref Lane.Last;
            if(Last.Kind==FrameRecordKind.Work&&Last.Section==Section&&Last.Frame==Frame&&Start-Last.End<MergedGap){
                Last.End=End;
                Last.Jobs+=Jobs;
                return;
            }
        }
        Lane.Add(new Record{Kind=FrameRecordKind.Work,Frame=Frame,Section=Section,Jobs=Jobs,Workers=1,Start=Start,End=End});
    }

    /// <summary>組の中のループ 1 つを、組の区間の子として書く。</summary>
    internal void AddLoop(string Name,long Start,long Busy,int Rows,int Jobs){
        if(this.Depth==0){return;}
        var Section=this.Find(this.Stack[this.Depth-1].Section,string.Empty,Name,Waits:false);
        this.Game.Add(new Record{Kind=FrameRecordKind.Loop,Frame=this.FrameCount,Section=Section.Index,Rows=Rows,Jobs=Jobs,Start=Start,End=Start+Busy});
    }

    private void Push(Section Parent,string Group,string Name,bool Waits,long Now){
        var Section=this.Find(Parent,Group,Name,Waits);
        this.Stack[this.Depth++]=new Open{Section=Section,Start=Now};
    }

    private void Close(long End){
        ref var Open=ref this.Stack[--this.Depth];
        this.Game.Add(new Record{
            Kind=FrameRecordKind.Section,Frame=this.FrameCount,Section=Open.Section.Index,Rows=Open.Rows,Workers=Math.Max(1,Open.Workers),Jobs=Open.Jobs,Start=Open.Start,End=End,
        });
    }

    private Section Find(Section Parent,string Group,string Name,bool Waits){
        if(Parent.Cursor?.After is {}Expected&&ReferenceEquals(Expected.Name,Name)&&ReferenceEquals(Expected.Group,Group)){
            Parent.Cursor=Expected;
            return Expected;
        }
        if(!this.SectionByName.TryGetValue((Parent.Index,Group,Name),out var Found)){
            Found=new Section(this.Sections.Count,Parent,Group,Name,Waits);
            this.Sections.Add(Found);
            this.SectionByName.Add((Parent.Index,Group,Name),Found);
        }
        if(Parent.Cursor is {}Previous){Previous.After=Found;}
        Parent.Cursor=Found;
        return Found;
    }

    private Lane CreateLane(){
        Lane Created=new(Thread.CurrentThread.Name??"Thread "+Environment.CurrentManagedThreadId,this.WorkerCapacity);
        lock(this.LaneGate){this.Lanes.Add(Created);}
        LaneOwner=this;
        OwnLane=Created;
        return Created;
    }

    /// <summary>
    /// 残っているフレームを JSON で書く。時刻は最初のフレームからのナノ秒。上書きで一部が欠けたフレームは書かない。
    /// 記録は <c>[フレーム,種類,区間,開始,長さ,行の数,本数,仕事の数]</c>、フレームは <c>[番号,開始,長さ,ティックの数,確保したバイト数]</c>。
    /// 確保は全部のスレッドの合計。.NET はスレッドごとに約 8 KB ずつまとめて数えるので、1 フレームの値は粗い。多くのフレームの平均で見る。
    /// </summary>
    /// <param name="SerialReasons">区間の名前から、1 本で動く理由。</param>
    public void Write(IBufferWriter<byte>Output,int Workers,IReadOnlyDictionary<string,string>?SerialReasons=null){
        this.EndFrame();
        var First=Math.Max(0,this.FrameCount-this.Frames.Length);
        Lane[]Lanes;
        lock(this.LaneGate){Lanes=[..this.Lanes];}
        foreach(var Lane in Lanes){
            // 輪が一周していれば、残っている最初の 1 件のフレームは前半が消えている。
            if(Lane.Count>Lane.Records.Length){First=Math.Max(First,Lane.Records[(int)(Lane.Count&(Lane.Records.Length-1))].Frame+1);}
        }
        var Origin=First<this.FrameCount?this.Frames[First%this.Frames.Length].Start:0;
        using Utf8JsonWriter Json=new(Output);
        Json.WriteStartObject();
        Json.WriteString("schema",Schema);
        Json.WriteNumber("workers",Workers);
        Json.WriteNumber("logicalProcessors",Environment.ProcessorCount);
        Json.WriteNumber("physicalCores",ProcessorCores.CountUsable());
        Json.WriteNumber("recordedFrames",this.FrameCount);
        Json.WriteStartArray("sections");
        foreach(var Section in this.Sections){
            Json.WriteStartObject();
            Json.WriteNumber("id",Section.Index);
            Json.WriteNumber("parent",Section.Parent!.Index);
            Json.WriteString("group",Section.Group);
            Json.WriteString("name",Section.Name);
            if(Section.Waits){Json.WriteBoolean("waits",true);}
            if(SerialReasons is not null&&SerialReasons.TryGetValue(Section.Name,out var Reason)){Json.WriteString("serialReason",Reason);}
            Json.WriteEndObject();
        }
        Json.WriteEndArray();
        Json.WriteStartArray("frames");
        for(var Index=First;Index<this.FrameCount;Index++){
            ref readonly var Frame=ref this.Frames[Index%this.Frames.Length];
            Json.WriteStartArray();
            Json.WriteNumberValue(Frame.Index);
            Json.WriteNumberValue(Nanoseconds(Frame.Start-Origin));
            Json.WriteNumberValue(Nanoseconds(Frame.End-Frame.Start));
            Json.WriteNumberValue(Frame.Ticks);
            Json.WriteNumberValue(Frame.Allocated);
            Json.WriteEndArray();
        }
        Json.WriteEndArray();
        Json.WriteStartArray("lanes");
        foreach(var Lane in Lanes){
            Json.WriteStartObject();
            Json.WriteString("name",Lane.Name);
            Json.WriteStartArray("records");
            for(var Number=Math.Max(0,Lane.Count-Lane.Records.Length);Number<Lane.Count;Number++){
                ref readonly var Record=ref Lane.Records[(int)(Number&(Lane.Records.Length-1))];
                if(Record.Frame<First){continue;}
                Json.WriteStartArray();
                Json.WriteNumberValue(Record.Frame);
                Json.WriteNumberValue((int)Record.Kind);
                Json.WriteNumberValue(Record.Section);
                Json.WriteNumberValue(Nanoseconds(Record.Start-Origin));
                Json.WriteNumberValue(Nanoseconds(Record.End-Record.Start));
                Json.WriteNumberValue(Record.Rows);
                Json.WriteNumberValue(Record.Workers);
                Json.WriteNumberValue(Record.Jobs);
                Json.WriteEndArray();
            }
            Json.WriteEndArray();
            Json.WriteEndObject();
        }
        Json.WriteEndArray();
        Json.WriteEndObject();
    }

    public void Write(string Path,int Workers,IReadOnlyDictionary<string,string>?SerialReasons=null){
        ArrayBufferWriter<byte>Output=new();
        this.Write(Output,Workers,SerialReasons);
        File.WriteAllBytes(Path,Output.WrittenSpan);
    }

    private static long Nanoseconds(long Elapsed)=>(long)((Int128)Elapsed*1_000_000_000/Stopwatch.Frequency);
}
