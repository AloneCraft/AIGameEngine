using System.Diagnostics;

namespace CSharpGameEngine.Execution;

/// <summary>ループ 1 つの、1 行あたりの時間。軽い処理は 1 行 1 ナノ秒ほどなので、ピコ秒で持つ。0 は、まだ測っていない印。</summary>
internal struct LoopTiming {
    private long Serial;
    private long Busy;

    /// <summary>1 本で動かしたときの時間。知らなければ、分けて動かしたときの時間を使う。</summary>
    internal readonly long SerialRow=>this.Serial==0?this.Busy:this.Serial;
    internal readonly long BusyRow=>this.Busy==0?this.Serial:this.Busy;

    internal void RecordSerial(int Rows,long Elapsed)=>this.Serial=Blend(this.Serial,RowPicoseconds(Elapsed,Rows));
    internal void RecordSplit(int Rows,long Elapsed)=>this.Busy=Blend(this.Busy,RowPicoseconds(Elapsed,Rows));

    /// <summary>短い値はすぐ信じ、長い値は少しずつ混ぜる。ほかの処理に割り込まれた回で目安が崩れないようにする。</summary>
    internal static long Blend(long Previous,long Next)=>Previous==0||Next<Previous?Next:Previous+(Next-Previous)/8;

    private static long RowPicoseconds(long Elapsed,int Rows)=>Math.Max(1,Picoseconds(Elapsed)/Rows);
    internal static long Picoseconds(long Elapsed)=>(long)((Int128)Elapsed*1_000_000_000_000/Stopwatch.Frequency);
}

/// <summary>
/// ループの組 1 つの前回までの時間から、分けるかどうか、何行ずつ、何本で動かすかを選ぶ。
/// どう分けても結果は同じなので、測った時間で決めてよい。
/// </summary>
internal struct BatchTiming {
    /// <summary>1 つの仕事の目安。合計が短いときは、本数の 2 倍ほどに分かれるまで小さくする。</summary>
    internal const long JobNanoseconds=10_000;
    /// <summary>分け始める目安。合計がこれより短いと、待ち合わせの手間に負ける。</summary>
    internal const long StartNanoseconds=6_000;
    /// <summary>1 本に戻す目安。始める目安より低くして、行き来を防ぐ。</summary>
    internal const long StopNanoseconds=4_000;
    /// <summary>1 本に受け持たせる最小の時間。</summary>
    internal const long WorkerNanoseconds=3_000;
    /// <summary>1 本で動かしている間に、時間を測り直す間隔。</summary>
    private const int SampleInterval=16;
    /// <summary>分けた効果を確かめる間隔。</summary>
    private const int ReviewInterval=32;
    private const int FirstPause=256;
    private const int LongestPause=8192;

    /// <summary>今回、1 本で動かしたときの見込み（ピコ秒）。</summary>
    private long Expected;
    /// <summary>見込みに対する、分けたときの時間の割合（千分率）。</summary>
    private long Ratio;
    private int Runs;
    private int Pause;
    private int NextPause;
    private bool IsSplit;
    private bool IsUnknown;

    /// <summary>今回の本数を選び、分けるなら仕事に番号を付ける。1 なら分けない。</summary>
    internal int Choose(RowBatch Batch,int MaximumWorkers){
        this.Expected=0;
        this.IsUnknown=false;
        if(MaximumWorkers<=1||Batch.Count==0||Batch.Count==1&&Batch.Entries[0].Rows<=Batch.Entries[0].Loop.Unit){ return 1; }
        foreach(ref readonly var Entry in Batch.Entries.AsSpan(0,Batch.Count)){
            var Row=Entry.Loop.Timing.SerialRow;
            if(Row==0){ this.IsUnknown=true; }
            this.Expected+=Row*Entry.Rows;
        }
        if(this.IsUnknown){ return 1; }
        var Total=this.Expected/1000;
        if(this.IsSplit){
            if(Total<StopNanoseconds){ this.Return(); }
        }else if(this.Pause>0){
            this.Pause--;
        }else if(Total>=StartNanoseconds){
            this.IsSplit=true;
            this.Runs=0;
            this.Ratio=0;
        }
        if(!this.IsSplit){ return 1; }
        var Workers=(int)Math.Clamp(Total/WorkerNanoseconds,2,MaximumWorkers);
        var Job=Math.Min(JobNanoseconds,Total/(Workers*2));
        for(var Index=0;Index<Batch.Count;Index++){ Batch.Number(Index,JobRowsFor(Batch.Entries[Index].Loop.Timing.BusyRow,Job,Batch.Entries[Index].Loop.Unit)); }
        return Math.Min(Workers,Batch.Jobs);
    }

    internal static int JobRowsFor(long RowPicoseconds,long Nanoseconds,int Unit=RowLoop.UnitRows){
        var Units=Nanoseconds*1000/Math.Max(1,RowPicoseconds)/Unit;
        return Unit*(int)Math.Clamp(Units,1,RowLoop.MaximumJobRows/Unit);
    }

    /// <summary>1 本で動かす今回の時間を測るか。測ること自体の手間があるので、ときどきだけ測る。</summary>
    internal bool ShouldSample()=>this.IsUnknown||this.Expected>0&&(++this.Runs&(SampleInterval-1))==0;

    internal void RecordSplit(long Elapsed){
        this.Ratio=LoopTiming.Blend(this.Ratio,Math.Max(1,(long)((Int128)LoopTiming.Picoseconds(Elapsed)*1000/Math.Max(1,this.Expected))));
        if(++this.Runs<ReviewInterval){ return; }
        this.Runs=0;
        if(this.Ratio<900){
            this.NextPause=0;
            return;
        }
        // 分けても速くならなかった。しばらく 1 本で動かしてから、もう一度試す。
        this.Return();
        this.NextPause=this.NextPause==0?FirstPause:Math.Min(this.NextPause*2,LongestPause);
        this.Pause=this.NextPause;
    }

    private void Return(){
        this.IsSplit=false;
        this.Runs=0;
    }
}
