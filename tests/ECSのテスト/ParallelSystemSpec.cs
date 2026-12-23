using CSharpGameEngine.Contracts;
using CSharpGameEngine.Execution;
using CSharpGameEngine.Generated;

namespace CSharpGameEngine.Entities.Tests;

/// <summary>生成された並列のループが、1 本で動かしたときと同じ状態とイベントの順番になるか。</summary>
[Collection(nameof(RowSchedulerSpec))]
public sealed class ParallelSystemSpec {
    [Fact,Trait("Category","Unit")]
    public void EveryWayOfSplittingGivesTheSameState(){
        var Expected=Play(new RowScheduler(1));
        Assert.NotEmpty(Expected.Received);
        foreach(var Workers in new[] { 2,3,8 }){
            foreach(var JobRows in new[] { 0,64,512 }){
                foreach(var Scrambled in new[] { false,true }){
                    var Actual=Play(new RowScheduler(Workers,new RowSchedulerOverride(JobRows,Scrambled)));
                    Assert.Equal(Expected.Received,Actual.Received);
                    Assert.Equal(Expected.Hashes,Actual.Hashes);
                    Assert.Equal(Expected.Created,Actual.Created);
                }
            }
        }
    }

    [Fact,Trait("Category","Unit")]
    public void DeclaredOrderIsKeptInsideOneBatchOfSystems(){
        foreach(var Workers in new[] { 1,8 }){
            using ParallelLoop Loop=new(new RowScheduler(Workers,new RowSchedulerOverride(Workers==1?0:64,true)));
            List<Entity>Entities=[];
            for(var Index=0;Index<3000;Index++){ Entities.Add(Loop.World.Create(new WaveTide(),new WaveFoam(),new WaveDepth())); }
            for(var Tick=0;Tick<10;Tick++){ Loop.Tick(); }
            //WaveFoam は、同じティックに進んだ後の WaveTide を足す。名前順なら 1 つ前の値を足して 45 になる
            Assert.All(Entities,Entity=>{
                Assert.True(Loop.World.TryGetComponent(Entity,out WaveFoam WaveFoam));
                Assert.Equal(55,WaveFoam.Value);
            });
            Loop.Shutdown();
        }
    }

    [Fact,Trait("Category","Unit")]
    public void ShutdownReturnsTheThreads(){
        using ParallelLoop Loop=new(new RowScheduler(4,new RowSchedulerOverride(64)));
        for(var Index=0;Index<1000;Index++){ Loop.World.Create(new Pulse { Value=Index }); }
        Loop.Tick();
        Assert.Equal(3,WorkerPool.ThreadCount);
        Loop.Shutdown();
        Assert.Equal(0,WorkerPool.ThreadCount);
    }

    private static (List<int>Received,List<string>Hashes,List<int>Created) Play(RowScheduler Scheduler){
        using ParallelLoop Loop=new(Scheduler);
        PulseLog.Current=new();
        var Parent=Loop.World.Create(new Pulse { Value=5 });
        for(var Index=0;Index<3000;Index++){
            var Entity=Loop.World.Create(new Pulse { Value=Index });
            if(Index%7==0){ Loop.World.SetEntityEnabled(Entity,false); }
            Loop.World.Create(new WaveTide { Value=Index },new WaveFoam(),new WaveDepth { Value=Index });
            if(Index%2==0){ Loop.World.Create(new WaveFoam(),new WaveTide { Value=-Index }); }
            if(Index%5==0){ Loop.World.Create(new WaveGlance { Target=Entity }); }
            if(Index%3==0){ Loop.World.Create(new Echo(),new Parent { Value=Entity }); }
        }
        Assert.NotEqual(default,Parent);
        var Watched=Loop.World.Create(new Pulse { Value=9 });
        var Watcher=Loop.World.Create(new WaveGlance { Target=Watched });
        List<string>Hashes=[];
        List<int>Created=[];
        for(var Tick=0;Tick<40;Tick++){
            Loop.Tick();
            Hashes.Add(Loop.World.ComputeStateHash().ToString()!);
            //送った順に作るので、番号は送り手の順番で決まる
            Created.Add(Loop.World.Create(new Pulse()).Index);
        }
        Assert.True(Loop.World.TryGetComponent(Watched,out Pulse Seen));
        Assert.True(Loop.World.TryGetComponent(Watcher,out WaveGlance Glance));
        //同じティックで Pulse が進んだ後の値を、時刻と一緒に読む
        Assert.Equal(Seen.Value+Glance.Tick,Glance.Value);
        Assert.Equal(39,Glance.Tick);
        Loop.Shutdown();
        return (PulseLog.Current,Hashes,Created);
    }

    private sealed class ParallelLoop:IDisposable {
        private readonly WorldOwner Owner=new();
        private GeneratedSystemSet Systems;
        private State State;
        internal ref World World=>ref this.State.World;

        internal ParallelLoop(RowScheduler Scheduler){
            this.State=this.Owner.CreateState();
            this.State.Enabled=true;
            this.Systems.ParallelRows=Scheduler;
        }

        internal void Tick()=>GeneratedGameLoop.RunBakeTick(ref this.State,ref this.Systems);
        internal void Shutdown()=>GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems);

        public void Dispose(){
            this.Systems.ParallelRows?.Dispose();
            this.Owner.Dispose();
        }
    }
}

internal static class PulseLog {
    [ThreadStatic]
    internal static List<int>?Current;
}

public struct Pulse {
    public int Value;
}

/// <summary>親の値を写す部品。</summary>
public struct Echo {
    public int Value;
}

public struct WaveTide {
    public int Value;
}

public struct WaveFoam {
    public int Value;
}

public struct WaveDepth {
    public int Value;
}

[SystemPhase(SystemPhase.FixedSimulation)]
internal struct WaveTideSystem:ISystem {
    public void Update(Entity Entity,ref WaveTide WaveTide,in EventWriter<PulseSent>Sent){
        WaveTide.Value++;
        if(WaveTide.Value%97==0){ Sent.Send(new(Entity,WaveTide.Value)); }
    }
}

/// <summary>名前順では <see cref="WaveTideSystem"/> より前。指定した順番が優先される。</summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(WaveTideSystem))]
internal struct WaveFoamSystem:ISystem {
    public void Update(ref WaveFoam WaveFoam,in WaveTide WaveTide)=>WaveFoam.Value+=WaveTide.Value;
}

/// <summary>ほかと部品が重ならない。イベントだけは同じ列へ送る。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct WaveDepthSystem:ISystem {
    public void Spawn(ref WaveTide Tide,ref WaveFoam Foam,ref WaveDepth Depth){}
    public void Update(Entity Entity,ref WaveDepth WaveDepth,in EventWriter<PulseSent>Sent){
        WaveDepth.Value+=3;
        if(WaveDepth.Value%89==0){ Sent.Send(new(Entity,WaveDepth.Value)); }
    }
}

internal readonly record struct PulseSent(Entity Entity,int Value):IEvent;

/// <summary>並列で動くシステム。行によってかかる時間を変え、終わる順番を乱す。</summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(TrackedSystem))]
internal struct PulseSystem:ISystem {
    public void Update(Entity Entity,ref Pulse Pulse,in EventWriter<PulseSent>Sent){
        for(var Step=0;Step<Pulse.Value%50;Step++){ Pulse.Value=unchecked(Pulse.Value*31+Step); }
        Pulse.Value=(Pulse.Value&0xFFFF)+1;
        if(Pulse.Value%5==0){ Sent.Send(new(Entity,Pulse.Value)); }
    }
}

[SystemPhase(SystemPhase.PhysicsSimulation)]
internal struct EchoSystem:ISystem {
    public void Update(ref Echo Echo,in Parent<Pulse>Parent)=>Echo.Value+=Parent.Value.Value;
}

/// <summary>ほかの Entity の値と時刻を読む部品。</summary>
public struct WaveGlance {
    public Entity Target;
    public int Value;
    public int Tick;
}

/// <summary>State を読むだけなので、並列で動く。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
internal struct WaveGlanceSystem:ISystem {
    public void Update(ref WaveGlance Glance,in State State){
        if(!State.World.TryGetComponent(Glance.Target,out Pulse Seen)){ return; }
        Glance.Tick=(int)State.FixedTick;
        Glance.Value=Seen.Value+Glance.Tick;
    }
}

[SystemPhase(SystemPhase.FixedSimulation)]
internal struct PulseReceiver:ISystem {
    public void Update(in PulseSent Sent,ref State State){
        PulseLog.Current?.Add(Sent.Entity.Index*100_003+Sent.Value);
        if(Sent.Value%64==0){ State.World.CreateDeferred(new Pulse { Value=Sent.Value }); }
    }
}
