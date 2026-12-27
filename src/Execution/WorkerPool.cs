using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace CSharpGameEngine.Execution;

/// <summary>
/// 作業スレッドの持ち主。プロセスに 1 つだけ作り、借りている者がいなくなると、すべてのスレッドを終わらせる。
/// スレッドは 1 つのコアに固定しない。固定すると、ほかの処理とぶつかったときに動けず、遅いフレームが延びる。
/// </summary>
internal sealed class WorkerPool {
    private const int Idle=0;
    private const int Requested=1;
    private const int Running=2;
    /// <summary>仕事が来なくなってから眠るまでの時間。固定ティックの中の短い隙間では眠らない。</summary>
    private static readonly long SpinDuration=Stopwatch.Frequency/20_000;

    /// <summary>印がほかのスレッドの印と同じキャッシュ行に載らないように、前後を空ける。</summary>
    [StructLayout(LayoutKind.Explicit,Size=192)]
    private struct Flags {
        [FieldOffset(64)]internal int State;
        [FieldOffset(68)]internal int Sleeping;
    }

    [StructLayout(LayoutKind.Explicit,Size=192)]
    private struct Counter {
        [FieldOffset(64)]internal int Value;
    }

    private sealed class Worker(int Number) {
        internal readonly int Number=Number;
        internal readonly AutoResetEvent Signal=new(false);
        internal Thread?Thread;
        internal Flags Flags;
        private int SignalOwners=2;

        internal void ReleaseSignalOwner(){
            if(Interlocked.Decrement(ref this.SignalOwners)==0){
                this.Signal.Dispose();
            }
        }
    }

    private static readonly Lock Gate=new();
    private static WorkerPool?Shared;

    private int Leases;
    /// <summary>番号 0 はゲームのスレッドなので、いつも空。</summary>
    private Worker?[]Workers=[null];
    private volatile bool Quit;
    private int Entered;

    private Counter Next;
    private RowBatch?Batch;
    private int Jobs;
    private int Active;
    private int Stride;
    private FrameRecorder?Recorder;
    private int RecordedFrame;
    private int RecordedSection;
    private readonly Lock FailureGate=new();
    private int FailedJob;
    private ExceptionDispatchInfo?Failure;

    /// <summary>動いている作業スレッドの数。ゲームのスレッドは含まない。</summary>
    internal static int ThreadCount{
        get{ lock(Gate){ return Shared is null?0:Shared.Workers.Length-1; } }
    }

    internal static WorkerPool Rent(int MaximumWorkers){
        lock(Gate){
            var Pool=Shared??=new WorkerPool();
            Pool.Leases++;
            Pool.Grow(MaximumWorkers);
            return Pool;
        }
    }

    internal static void Release(WorkerPool?Pool,bool Wait){
        if(Pool is null){ return; }
        lock(Gate){
            if(--Pool.Leases>0){ return; }
            if(Shared==Pool){ Shared=null; }
        }
        Pool.Stop(Wait);
    }

    private void Grow(int Count){
        var Existing=this.Workers;
        if(Count<=Existing.Length){ return; }
        var Grown=new Worker?[Count];
        Existing.CopyTo(Grown,0);
        for(var Number=Existing.Length;Number<Count;Number++){ Grown[Number]=new Worker(Number); }
        // 先に起きたスレッドが次のスレッドを起こすので、並びを見せてから始める。
        Volatile.Write(ref this.Workers,Grown);
        for(var Number=Existing.Length;Number<Count;Number++){
            var Worker=Grown[Number]!;
            Worker.Thread=new Thread(()=>this.Work(Worker)){ IsBackground=true,Name="CGE worker "+Number };
            Worker.Thread.Start();
        }
    }

    private void Stop(bool Wait){
        this.Quit=true;
        foreach(var Worker in this.Workers){
            if(Worker is null){ continue; }
            Worker.Signal.Set();
            if(Wait){
                Worker.Thread!.Join();
            }
            Worker.ReleaseSignalOwner();
        }
    }

    internal bool TryEnter()=>Interlocked.CompareExchange(ref this.Entered,1,0)==0;
    internal void Exit()=>Volatile.Write(ref this.Entered,0);

    /// <summary>番号を付けた仕事をすべて終える。</summary>
    internal void Run(RowBatch Batch,int Workers,bool Scrambled,FrameRecorder?Recorder=null){
        this.Recorder=Recorder;
        if(Recorder is not null){
            this.RecordedFrame=Recorder.CurrentFrame;
            this.RecordedSection=Recorder.CurrentSection;
        }
        this.Batch=Batch;
        this.Jobs=Batch.Jobs;
        this.Active=Workers;
        this.Stride=Scrambled?ScrambledStride(Batch.Jobs):1;
        this.Failure=null;
        this.FailedJob=int.MaxValue;
        this.Next.Value=-1;
        this.SignalChildren(0);
        this.Take(0);
        var All=this.Workers;
        // 番号の小さいスレッドが大きいスレッドを起こすので、小さい方から締める。締めた後に起こされることはない。
        for(var Number=1;Number<Workers;Number++){
            ref var Flags=ref All[Number]!.Flags;
            // 仕事が尽きた時点でまだ始めていないスレッドは、待たずに取り消す。
            if(Interlocked.CompareExchange(ref Flags.State,Idle,Requested)!=Running){ continue; }
            WaitForIdle(ref Flags.State);
        }
        this.Batch=null;
        this.Recorder=null;
        this.Failure?.Throw();
    }

    private static void WaitForIdle(ref int State){
        for(var Spin=0;Spin<2_000;Spin++){
            if(Volatile.Read(ref State)==Idle){ return; }
            Thread.SpinWait(2);
        }
        // 相手がほかの処理に割り込まれている。コアを譲る。
        var Wait=new SpinWait();
        while(Volatile.Read(ref State)!=Idle){ Wait.SpinOnce(sleep1Threshold:-1); }
    }

    /// <summary>1 本が 2 本ずつ起こす。ゲームのスレッドが全員を起こすと、その間だけ計算が遅れる。</summary>
    private void SignalChildren(int Number){
        var All=Volatile.Read(ref this.Workers);
        for(var Child=Number*2+1;Child<=Number*2+2&&Child<this.Active;Child++){
            var Worker=All[Child]!;
            Interlocked.Exchange(ref Worker.Flags.State,Requested);
            if(Interlocked.Exchange(ref Worker.Flags.Sleeping,0)==1){ Worker.Signal.Set(); }
        }
    }

    private void Work(Worker Worker){
        try{
            ref var Flags=ref Worker.Flags;
            var Since=Stopwatch.GetTimestamp();
            while(!this.Quit){
                if(Volatile.Read(ref Flags.State)==Requested&&Interlocked.CompareExchange(ref Flags.State,Running,Requested)==Requested){
                    this.SignalChildren(Worker.Number);
                    this.Take(Worker.Number);
                    Volatile.Write(ref Flags.State,Idle);
                    Since=Stopwatch.GetTimestamp();
                    continue;
                }
                if(Stopwatch.GetTimestamp()-Since<SpinDuration){
                    Thread.SpinWait(4);
                    continue;
                }
                // 眠る印を付けてから、もう一度だけ確かめる。頼む側は、頼んでから印を見る。どちらかが必ず気付く。
                Interlocked.Exchange(ref Flags.Sleeping,1);
                if(Volatile.Read(ref Flags.State)!=Requested&&!this.Quit){ Worker.Signal.WaitOne(); }
                Interlocked.Exchange(ref Flags.Sleeping,0);
                Since=Stopwatch.GetTimestamp();
            }
        }finally{
            Worker.ReleaseSignalOwner();
        }
    }

    private void Take(int Worker){
        var Entries=this.Batch!.Entries;
        var Current=0;
        var Job=0;
        var Started=Stopwatch.GetTimestamp();
        var Entered=Started;
        var Done=0;
        try{
            while(true){
                var Order=Interlocked.Increment(ref this.Next.Value);
                if(Order>=this.Jobs){ break; }
                Job=this.Stride==1?Order:(int)((long)Order*this.Stride%this.Jobs);
                if((uint)(Job-Entries[Current].FirstJob)>=(uint)Entries[Current].Jobs){
                    var Now=Stopwatch.GetTimestamp();
                    Interlocked.Add(ref Entries[Current].Busy,Now-Started);
                    Started=Now;
                    if(Job<Entries[Current].FirstJob){ Current=0; }
                    while(Job>=Entries[Current].FirstJob+Entries[Current].Jobs){ Current++; }
                }
                ref readonly var Entry=ref Entries[Current];
                var Own=Job-Entry.FirstJob;
                var Start=(Entry.Jobs-1-Own)*Entry.JobRows;
                Entry.Loop.Execute(Worker,Own,Start,Math.Min(Entry.Rows,Start+Entry.JobRows));
                Done++;
            }
            Interlocked.Add(ref Entries[Current].Busy,Stopwatch.GetTimestamp()-Started);
        }catch(Exception Error){
            // 仕事は番号の順に配るので、これより前の仕事はもう始まっている。残りだけを止める。
            Volatile.Write(ref this.Next.Value,int.MaxValue/2);
            lock(this.FailureGate){
                if(Job<this.FailedJob){
                    this.FailedJob=Job;
                    this.Failure=ExceptionDispatchInfo.Capture(Error);
                }
            }
        }
        // 仕事が残っていなかったスレッドも、起きた時刻が分かるように書く。
        this.Recorder?.AddWork(this.RecordedFrame,this.RecordedSection,Entered,Done);
    }

    /// <summary>全部の仕事を 1 回ずつ、飛び飛びに回る歩幅。</summary>
    private static int ScrambledStride(int Jobs){
        for(var Stride=Math.Max(2,Jobs*5/8);Stride<Jobs;Stride++){
            var (Left,Right)=(Stride,Jobs);
            while(Right!=0){ (Left,Right)=(Right,Left%Right); }
            if(Left==1){ return Stride; }
        }
        return 1;
    }
}
