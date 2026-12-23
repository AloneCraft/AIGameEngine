using System.Diagnostics;

namespace CSharpGameEngine.Execution;

/// <summary>試験のために動かし方を固定する。製品の設定では使わない。</summary>
/// <param name="JobRows">0 なら時間から選ぶ。0 でなければ、必ずこの行数で分ける。</param>
/// <param name="Scrambled">仕事を配る順番を乱す。</param>
internal readonly record struct RowSchedulerOverride(int JobRows=0,bool Scrambled=false);

/// <summary>
/// 生成されたループが行の処理を渡す先。作業スレッドは、プロセスの中のすべての <see cref="RowScheduler"/> で共有し、最後の 1 つを捨てたときに終わらせる。
/// 1 つのスケジューラーは、同時に 1 つのスレッドからだけ使う。
/// </summary>
public sealed class RowScheduler:IDisposable {
    private readonly RowSchedulerOverride Override;
    private WorkerPool?Pool;

    /// <summary>プロジェクトの設定と環境変数の数で作る。</summary>
    public RowScheduler():this(WorkerThreads.Count){}

    public RowScheduler(int MaximumWorkers):this(MaximumWorkers,default){}

    internal RowScheduler(int MaximumWorkers,RowSchedulerOverride Override){
        ArgumentOutOfRangeException.ThrowIfLessThan(MaximumWorkers,1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaximumWorkers,WorkerThreads.Maximum);
        if(Override.JobRows<0||Override.JobRows%RowLoop.UnitRows!=0){ throw new ArgumentOutOfRangeException(nameof(Override)); }
        this.MaximumWorkers=MaximumWorkers;
        this.Override=Override;
        if(MaximumWorkers==1){ GC.SuppressFinalize(this); }
    }

    /// <summary>呼び忘れの備え。スレッドを残さない。</summary>
    ~RowScheduler()=>WorkerPool.Release(this.Pool,Wait:false);

    /// <summary>ゲームのスレッドを含む、使ってよいスレッドの数。</summary>
    public int MaximumWorkers{get;}

    /// <summary>組の全部の行を処理し、すべて終わってから戻る。仕事の例外は、1 本で動かしたときに最初に起きるものを投げる。</summary>
    /// <param name="Recorder">時間を記録するときの書き先。</param>
    public void Run(RowBatch Batch,FrameRecorder?Recorder=null){
        if(Batch.Count==0){ return; }
        int Workers;
        if(this.Override.JobRows==0){
            Workers=Batch.Timing.Choose(Batch,this.MaximumWorkers);
        }else{
            for(var Index=0;Index<Batch.Count;Index++){ Batch.Number(Index,this.Override.JobRows); }
            Workers=Math.Min(this.MaximumWorkers,Batch.Jobs);
        }
        if(Workers>1){
            this.Pool??=WorkerPool.Rent(this.MaximumWorkers);
            // ほかの World が使っている間は、待たずに 1 本で動かす。
            if(this.Pool.TryEnter()){
                try{
                    this.RunSplit(this.Pool,Batch,Workers,Recorder);
                }finally{ this.Pool.Exit(); }
                return;
            }
        }
        var Entries=Batch.Entries.AsSpan(0,Batch.Count);
        var Samples=this.MaximumWorkers!=1&&Batch.Timing.ShouldSample();
        // ループが 1 つなら、記録の時間は組の区間と同じなので、分けて測らない。
        if(Recorder is not null&&Entries.Length==1){
            Recorder.AddRows(Entries[0].Rows);
            Recorder=null;
        }
        if(!Samples&&Recorder is null){
            foreach(ref readonly var Entry in Entries){ Entry.Loop.Execute(0,0,0,Entry.Rows); }
            return;
        }
        var Started=Stopwatch.GetTimestamp();
        foreach(ref readonly var Entry in Entries){
            Entry.Loop.Execute(0,0,0,Entry.Rows);
            var Now=Stopwatch.GetTimestamp();
            if(Samples){ Entry.Loop.Timing.RecordSerial(Entry.Rows,Now-Started); }
            if(Recorder is not null){
                Recorder.AddRows(Entry.Rows);
                Recorder.AddLoop(Entry.Loop.Name,Started,Now-Started,Entry.Rows,1);
            }
            Started=Now;
        }
    }

    private void RunSplit(WorkerPool Pool,RowBatch Batch,int Workers,FrameRecorder?Recorder){
        var Started=Stopwatch.GetTimestamp();
        var Entries=Batch.Entries.AsSpan(0,Batch.Count);
        foreach(ref readonly var Entry in Entries){ Entry.Loop.Prepare(Workers,Entry.Jobs); }
        try{
            Pool.Run(Batch,Workers,this.Override.Scrambled,Recorder);
        }catch{
            // 途中までの結果を捨て、次に 1 本でも動かせる状態へ戻す。
            foreach(ref readonly var Entry in Entries){ Entry.Loop.Complete(0); }
            throw;
        }
        foreach(ref readonly var Entry in Entries){ Entry.Loop.Complete(Entry.Jobs); }
        if(Recorder is not null){
            var Rows=0;
            foreach(ref readonly var Entry in Entries){
                Rows+=Entry.Rows;
                if(Entries.Length>1){ Recorder.AddLoop(Entry.Loop.Name,Started,Entry.Busy,Entry.Rows,Entry.Jobs); }
            }
            Recorder.AddSplit(Started,Rows,Workers,Batch.Jobs);
        }
        if(this.Override.JobRows!=0){ return; }
        Batch.Timing.RecordSplit(Stopwatch.GetTimestamp()-Started);
        foreach(ref readonly var Entry in Entries){ Entry.Loop.Timing.RecordSplit(Entry.Rows,Entry.Busy); }
    }

    public void Dispose(){
        GC.SuppressFinalize(this);
        WorkerPool.Release(Interlocked.Exchange(ref this.Pool,null),Wait:true);
    }
}
