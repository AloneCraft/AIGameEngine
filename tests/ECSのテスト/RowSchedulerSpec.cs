using System.Buffers.Binary;
using CSharpGameEngine.Execution;

namespace CSharpGameEngine.Entities.Tests;

internal static class RowSchedulerExtensions {
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RowLoop,RowBatch>Batches=new();

    /// <summary>ループ 1 つだけの組を動かす。</summary>
    internal static void Run(this RowScheduler Scheduler,RowLoop Loop,int Rows){
        var Batch=Batches.GetValue(Loop,static _=>new RowBatch()).Begin();
        Batch.Add(Loop,Rows);
        Scheduler.Run(Batch);
    }
}

/// <summary>作業スレッドはプロセスで共有するので、本数を数える試験と同時に動かさない。</summary>
[CollectionDefinition(nameof(RowSchedulerSpec),DisableParallelization=true)]
public sealed class WorkerThreadCollection:ICollectionFixture<ReturnedThreads>;

/// <summary>ほかの試験が作った物理の世界は、捨てられるまで作業スレッドを借りている。本数を数える前に返させる。</summary>
public sealed class ReturnedThreads {
    public ReturnedThreads(){
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }
}

[Collection(nameof(RowSchedulerSpec))]
public sealed class RowSchedulerSpec {
    [Fact,Trait("Category","Unit")]
    public void Run(){
        {
            //行の数と分け方によらず、すべての行をちょうど 1 回だけ処理する
            foreach(var Workers in new[] { 1,2,3,8 }){
                foreach(var JobRows in new[] { 0,64,512 }){
                    foreach(var Scrambled in new[] { false,true }){
                        using RowScheduler Scheduler=new(Workers,new RowSchedulerOverride(JobRows,Scrambled));
                        foreach(var Rows in new[] { 0,1,63,64,65,511,512,513,4096,4097 }){
                            CountingLoop Loop=new(Rows);
                            for(var Repeat=0;Repeat<3;Repeat++){ Scheduler.Run(Loop,Rows); }
                            Assert.All(Loop.Counts,static Count=>Assert.Equal(3,Count));
                            Assert.False(Loop.Misaligned);
                        }
                    }
                }
            }
        }
        {
            //1 スレッドの設定では、ほかのスレッドを使わず、作りもしない
            using RowScheduler Scheduler=new(1);
            CountingLoop Loop=new(10_000);
            for(var Repeat=0;Repeat<100;Repeat++){ Scheduler.Run(Loop,10_000); }
            Assert.Equal([Environment.CurrentManagedThreadId],Loop.Threads.Keys);
            Assert.Equal(0,WorkerPool.ThreadCount);
        }
        {
            //例外は、1 本なら最初に起きるものを投げる。その後も使える
            foreach(var Workers in new[] { 1,2,8 }){
                using RowScheduler Scheduler=new(Workers,new RowSchedulerOverride(64));
                for(var Repeat=0;Repeat<200;Repeat++){
                    FailingLoop Failing=new();
                    Assert.Equal("4000",Assert.Throws<InvalidOperationException>(()=>Scheduler.Run(Failing,4096)).Message);
                    CountingLoop Loop=new(4096);
                    Scheduler.Run(Loop,4096);
                    Assert.All(Loop.Counts,static Count=>Assert.Equal(1,Count));
                }
            }
        }
        {
            //仕事の中から別の行の処理を始めても、待ち続けない
            using RowScheduler Outer=new(4,new RowSchedulerOverride(64));
            using RowScheduler Inner=new(4,new RowSchedulerOverride(64));
            CountingLoop Loop=new(1000);
            Outer.Run(new NestedLoop(Inner,Loop),1);
            Assert.All(Loop.Counts,static Count=>Assert.Equal(1,Count));
            var Nested=new NestedLoop(Inner,Loop);
            Outer.Run(Nested,65);
            Assert.All(Loop.Counts,static Count=>Assert.True(Count>=2));
        }
        {
            //2 つの World が同時に使っても、どちらも正しく終わる
            Parallel.For(0,4,new ParallelOptions{ MaxDegreeOfParallelism=4 },static _=>{
                using RowScheduler Scheduler=new(4,new RowSchedulerOverride(64));
                CountingLoop Loop=new(5000);
                for(var Repeat=0;Repeat<200;Repeat++){ Scheduler.Run(Loop,5000); }
                Assert.All(Loop.Counts,static Count=>Assert.Equal(200,Count));
            });
        }
        {
            //眠った後でも起きる
            using RowScheduler Scheduler=new(8,new RowSchedulerOverride(64));
            CountingLoop Loop=new(5000);
            for(var Repeat=0;Repeat<30;Repeat++){
                Scheduler.Run(Loop,5000);
                Thread.Sleep(2);
            }
            Assert.All(Loop.Counts,static Count=>Assert.Equal(30,Count));
        }
        {
            //慣れた後は、どのスレッドもメモリを確保しない
            using RowScheduler Scheduler=new(4,new RowSchedulerOverride(64));
            AllocationLoop Loop=new(4);
            for(var Repeat=0;Repeat<200;Repeat++){ Scheduler.Run(Loop,4096); }
            Array.Clear(Loop.First);
            Array.Clear(Loop.Last);
            var Before=GC.GetAllocatedBytesForCurrentThread();
            for(var Repeat=0;Repeat<200;Repeat++){ Scheduler.Run(Loop,4096); }
            Assert.Equal(0,GC.GetAllocatedBytesForCurrentThread()-Before);
            for(var Worker=0;Worker<4;Worker++){ Assert.Equal(Loop.First[Worker],Loop.Last[Worker]); }
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Dispose(){
        {
            //借りている者がいなくなると、スレッドが残らない
            RowScheduler First=new(4,new RowSchedulerOverride(64));
            RowScheduler Second=new(6,new RowSchedulerOverride(64));
            CountingLoop Loop=new(1000);
            First.Run(Loop,1000);
            Assert.Equal(3,WorkerPool.ThreadCount);
            Second.Run(Loop,1000);
            Assert.Equal(5,WorkerPool.ThreadCount);
            First.Dispose();
            First.Dispose();
            Assert.Equal(5,WorkerPool.ThreadCount);
            Second.Run(Loop,1000);
            Second.Dispose();
            Assert.Equal(0,WorkerPool.ThreadCount);
        }
        {
            //捨てた後にもう一度使うと、作り直す
            RowScheduler Scheduler=new(2,new RowSchedulerOverride(64));
            CountingLoop Loop=new(1000);
            Scheduler.Run(Loop,1000);
            Scheduler.Dispose();
            Scheduler.Run(Loop,1000);
            Assert.All(Loop.Counts,static Count=>Assert.Equal(2,Count));
            Scheduler.Dispose();
            Assert.Equal(0,WorkerPool.ThreadCount);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void RunManyLoops(){
        {
            //長さの違うループを混ぜても、それぞれの行をちょうど 1 回だけ処理する
            foreach(var Workers in new[] { 1,2,8 }){
                foreach(var JobRows in new[] { 0,64,512 }){
                    foreach(var Scrambled in new[] { false,true }){
                        using RowScheduler Scheduler=new(Workers,new RowSchedulerOverride(JobRows,Scrambled));
                        CountingLoop[]Loops=[..new[] { 1,64,65,0,4097,300,2,513 }.Select(static Rows=>new CountingLoop(Rows))];
                        RowBatch Batch=new();
                        for(var Repeat=0;Repeat<50;Repeat++){
                            Batch.Begin();
                            foreach(var Loop in Loops){ Batch.Add(Loop,Loop.Counts.Length); }
                            Scheduler.Run(Batch);
                        }
                        Assert.All(Loops,static Loop=>{
                            Assert.All(Loop.Counts,static Count=>Assert.Equal(50,Count));
                            Assert.False(Loop.Misaligned);
                        });
                    }
                }
            }
        }
        {
            //例外は、先に加えたループのものを優先する
            foreach(var Workers in new[] { 1,2,8 }){
                using RowScheduler Scheduler=new(Workers,new RowSchedulerOverride(64));
                for(var Repeat=0;Repeat<200;Repeat++){
                    RowBatch Batch=new();
                    Batch.Add(new CountingLoop(200),200);
                    Batch.Add(new FailingLoop(),4096);
                    Batch.Add(new FailingLoop(),100);
                    Assert.Equal("4000",Assert.Throws<InvalidOperationException>(()=>Scheduler.Run(Batch)).Message);
                }
            }
        }
    }

    private sealed class CountingLoop(int Rows):RowLoop {
        internal readonly int[]Counts=new int[Rows];
        internal readonly System.Collections.Concurrent.ConcurrentDictionary<int,bool>Threads=new();
        internal volatile bool Misaligned;

        public override void Execute(int Worker,int Job,int Start,int End){
            this.Threads.TryAdd(Environment.CurrentManagedThreadId,true);
            if(Start%UnitRows!=0||End%UnitRows!=0&&End!=this.Counts.Length){ this.Misaligned=true; }
            for(var Index=End-1;Index>=Start;Index--){ Interlocked.Increment(ref this.Counts[Index]); }
        }
    }

    /// <summary>1 本なら 4000 行目が最初に失敗する。それより後の行は、時間のかかる 4000 行目より先に失敗しやすい。</summary>
    private sealed class FailingLoop:RowLoop {
        public override void Execute(int Worker,int Job,int Start,int End){
            for(var Index=End-1;Index>=Start;Index--){
                if(Index==4000){ Thread.SpinWait(2000); }
                if(Index<=4000&&Index%4==0){ throw new InvalidOperationException(Index.ToString()); }
            }
        }
    }

    private sealed class NestedLoop(RowScheduler Inner,CountingLoop Loop):RowLoop {
        private readonly Lock Gate=new();

        public override void Execute(int Worker,int Job,int Start,int End){
            lock(this.Gate){ Inner.Run(Loop,Loop.Counts.Length); }
        }
    }

    private sealed class AllocationLoop(int Workers):RowLoop {
        internal readonly long[]First=new long[Workers];
        internal readonly long[]Last=new long[Workers];

        public override void Execute(int Worker,int Job,int Start,int End){
            var Allocated=GC.GetAllocatedBytesForCurrentThread();
            if(this.First[Worker]==0){ this.First[Worker]=Allocated; }
            this.Last[Worker]=Allocated;
            Thread.SpinWait(50);
        }
    }
}

public sealed class BatchTimingSpec {
    private static long Ticks(long Nanoseconds)=>Nanoseconds*System.Diagnostics.Stopwatch.Frequency/1_000_000_000;

    private sealed class EmptyLoop:RowLoop {
        public override void Execute(int Worker,int Job,int Start,int End){}
    }

    /// <summary>1 行にかかる時間を知っているループの組。</summary>
    private static RowBatch Batch(params (int Rows,long RowNanoseconds)[]Loops){
        RowBatch Batch=new();
        foreach(var (Rows,Row) in Loops){
            EmptyLoop Loop=new();
            if(Row>0){ Loop.Timing.RecordSerial(1000,Ticks(Row*1000)); }
            Batch.Add(Loop,Rows);
        }
        return Batch;
    }

    private static int[]JobRows(RowBatch Batch)=>[..Batch.Entries.Take(Batch.Count).Select(static Entry=>Entry.JobRows)];

    [Fact,Trait("Category","Unit")]
    public void Choose(){
        {
            //まだ時間を知らないループが 1 つでもあれば分けない。1 つだけで 64 行以下のときと、1 本の設定でも分けない
            Assert.Equal(1,default(BatchTiming).Choose(Batch((1000,0)),8));
            Assert.Equal(1,default(BatchTiming).Choose(Batch((1000,1000),(1000,0)),8));
            Assert.Equal(1,default(BatchTiming).Choose(Batch((64,1000)),8));
            Assert.Equal(1,default(BatchTiming).Choose(Batch((1000,1000)),1));
            Assert.Equal(1,default(BatchTiming).Choose(new(),8));
        }
        {
            //1 行 1 マイクロ秒なら、10 マイクロ秒の目安より大きくても 64 行ずつ
            var Loops=Batch((1000,1000));
            Assert.Equal(8,default(BatchTiming).Choose(Loops,8));
            Assert.Equal([64],JobRows(Loops));
        }
        {
            //軽い行は 512 行まで。合計の時間が短いほど、起こす本数も少ない
            var Loops=Batch((100_000,2));
            Assert.Equal(8,default(BatchTiming).Choose(Loops,8));
            Assert.Equal([512],JobRows(Loops));
            Assert.Equal(6,default(BatchTiming).Choose(Batch((10_000,2)),8));
        }
        {
            //1 つずつでは短い処理も、合わせて長ければ分ける。行の重さに合わせて、行数を別々に選ぶ
            Assert.Equal(1,default(BatchTiming).Choose(Batch((1000,3)),8));
            var Loops=Batch((1000,3),(1000,3),(64,100),(4096,10));
            Assert.Equal(8,default(BatchTiming).Choose(Loops,8));
            var Rows=JobRows(Loops);
            Assert.All(Rows,static Count=>Assert.Equal(0,Count%64));
            Assert.Equal(64,Rows[2]);
            Assert.True(Rows[0]>Rows[3]);
            Assert.Equal(Loops.Jobs,Loops.Entries.Take(4).Sum(static Entry=>Entry.Jobs));
        }
        {
            //分けても速くならなければ 1 本へ戻し、しばらくしてから試し直す
            BatchTiming Timing=default;
            var Loops=Batch((1000,10));
            var Splits=0;
            for(var Tick=0;Tick<200;Tick++){
                if(Timing.Choose(Loops,8)==1){ continue; }
                Splits++;
                Timing.RecordSplit(Ticks(10_000));
            }
            Assert.Equal(32,Splits);
            for(var Tick=0;Tick<400&&Splits==32;Tick++){
                if(Timing.Choose(Loops,8)>1){ Splits++; }
            }
            Assert.Equal(33,Splits);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void JobRowsFor(){
        //必ず 64 の倍数で、64 以上 512 以下
        foreach(var Row in new long[] { 0,1,1000,19_000,30_000,60_000,156_000,157_000,1_000_000,long.MaxValue }){
            var Rows=BatchTiming.JobRowsFor(Row,BatchTiming.JobNanoseconds);
            Assert.Equal(0,Rows%64);
            Assert.InRange(Rows,64,512);
        }
        Assert.Equal(512,BatchTiming.JobRowsFor(1000,BatchTiming.JobNanoseconds));
        Assert.Equal(128,BatchTiming.JobRowsFor(60_000,BatchTiming.JobNanoseconds));
        Assert.Equal(64,BatchTiming.JobRowsFor(1_000_000,BatchTiming.JobNanoseconds));
    }
}

public sealed class WorkerThreadsSpec {
    [Fact,Trait("Category","Unit")]
    public void Resolve(){
        {
            //指定がなければ物理コアの数
            Assert.Equal(6,WorkerThreads.Resolve(null,null,static ()=>6));
            Assert.Equal(6,WorkerThreads.Resolve(" ","Auto",static ()=>6));
            Assert.Equal(6,WorkerThreads.Resolve("auto","3",static ()=>6));
        }
        {
            //環境変数がプロジェクトの設定より強い。物理コアより多くてもよい
            Assert.Equal(3,WorkerThreads.Resolve(null,"3",static ()=>6));
            Assert.Equal(1,WorkerThreads.Resolve("1","3",static ()=>6));
            Assert.Equal(40,WorkerThreads.Resolve("40",null,static ()=>6));
        }
        {
            //読めない値は、起動時に理由を伝える
            foreach(var Value in new[] { "0","-1","1.5","many","1025","1,000" }){
                Assert.Contains(Value,Assert.Throws<InvalidOperationException>(()=>WorkerThreads.Resolve(Value,null,static ()=>6)).Message);
            }
        }
    }
}

public sealed class ProcessorCoresSpec {
    [Fact,Trait("Category","Unit")]
    public void Count(){
        {
            //2 つの論理 CPU を持つコアが 8 個、1 つだけのコアが 12 個
            List<byte>Records=[];
            for(var Core=0;Core<8;Core++){ Records.AddRange(Record((0,3UL<<(Core*2)))); }
            for(var Core=0;Core<12;Core++){ Records.AddRange(Record((0,1UL<<(16+Core)))); }
            Assert.Equal(20,CountIn(Records,static _=>ulong.MaxValue));
            //使ってよい論理 CPU が 1 つでもあるコアだけを数える
            Assert.Equal(3,CountIn(Records,static _=>0b1_0000_0000_0000_0110UL));
            Assert.Equal(0,CountIn(Records,static _=>0));
        }
        {
            //64 個を超える PC は、論理 CPU が組に分かれる
            List<byte>Records=[];
            for(ushort Group=0;Group<2;Group++){
                for(var Core=0;Core<48;Core++){ Records.AddRange(Record((Group,1UL<<Core))); }
            }
            Assert.Equal(96,CountIn(Records,static _=>ulong.MaxValue));
            Assert.Equal(48,CountIn(Records,static Group=>Group==1?ulong.MaxValue:0));
        }
        {
            //壊れた記録では、読めた所までで止まる
            Assert.Equal(0,ProcessorCores.Count([],static _=>ulong.MaxValue));
            var Broken=Record((0,1));
            BinaryPrimitives.WriteInt32LittleEndian(Broken.AsSpan(4),0);
            Assert.Equal(0,ProcessorCores.Count(Broken,static _=>ulong.MaxValue));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void CountUsable()=>Assert.InRange(ProcessorCores.CountUsable(),1,Environment.ProcessorCount);

    private static int CountIn(List<byte>Records,Func<int,ulong>Allowed)=>ProcessorCores.Count(Records.ToArray(),Allowed);

    private static byte[]Record((ushort Group,ulong Mask)Affinity){
        var Bytes=new byte[48];
        BinaryPrimitives.WriteInt32LittleEndian(Bytes.AsSpan(4),Bytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(Bytes.AsSpan(30),1);
        BinaryPrimitives.WriteUInt64LittleEndian(Bytes.AsSpan(32),Affinity.Mask);
        BinaryPrimitives.WriteUInt16LittleEndian(Bytes.AsSpan(40),Affinity.Group);
        return Bytes;
    }
}
