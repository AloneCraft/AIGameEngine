using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Execution;
namespace AIGameEngine.Runtime.Physics;
/// <summary>触れている組を探す。</summary>
/// <remarks>
/// 剛体ごとの判定は、位置と前のティックの接触を読むだけなので、どの剛体から調べても同じ答えになる。判定だけを複数のスレッドに分け、
/// 接触への書き込みは、1 本で動かすときと同じ剛体の順に、ゲームのスレッドで行う。
/// </remarks>
public sealed partial class DeterministicPhysicsWorld {
    private readonly RowBatch ContactBatch=new();
    private readonly List<Body> SearchingBodies=[];
    private ContactSearch? Search;
    private RowScheduler? Scheduler;

    /// <summary>触れている組 1 つ。眠ったまま触れ続けている組では、接触点を求めない。</summary>
    private readonly record struct TouchingPair(Body First,Body Second,CachedContact? Known,int Start,int Count);

    /// <summary>スレッド 1 つが使う作業用の置き場。形の判定は中に計算の控えを持つので、スレッドごとに分ける。</summary>
    private sealed class SearchScratch(PhysicsNarrowPhase NarrowPhase) {
        internal readonly PhysicsNarrowPhase NarrowPhase=NarrowPhase;
        internal readonly DeterministicAabbTree.QueryScratch Query=new();
        internal readonly List<ulong> Candidates=[];
        internal readonly List<TouchingPair> Pairs=[];
        internal readonly List<PhysicsContactCandidate> Patches=[];
        internal void Clear(){
            this.Pairs.Clear();
            this.Patches.Clear();
        }
    }

    private sealed class ContactSearch(DeterministicPhysicsWorld World):RowLoop {
        /// <summary>仕事 1 つの結果が、どのスレッドの置き場のどこにあるか。</summary>
        private struct Job {
            internal SearchScratch Scratch;
            internal int Start;
            internal int End;
            internal ExceptionDispatchInfo? Failure;
        }

        private readonly List<SearchScratch> Scratches=[new(World.NarrowPhase)];
        private Job[] Jobs=[];
        private bool IsSplit;

        public override string Name=>"(接触を探す)";
        // 1 つの剛体の判定は、行の計算よりずっと長い。書き先もスレッドごとに分かれているので、1 つずつ分けてよい。
        public override int Unit=>1;

        public override void Prepare(int Workers,int Jobs){
            while(this.Scratches.Count<Workers){ this.Scratches.Add(new(new PhysicsNarrowPhase())); }
            if(this.Jobs.Length<Jobs){ this.Jobs=new Job[Math.Max(Jobs,this.Jobs.Length*2)]; }
            foreach(var Scratch in this.Scratches){ Scratch.Clear(); }
            this.IsSplit=true;
        }

        public override void Execute(int Worker,int Job,int Start,int End){
            var Bodies=World.SearchingBodies;
            var Scratch=this.Scratches[Worker];
            if(!this.IsSplit){
                for(var Index=Start;Index<End;Index++){
                    Scratch.Clear();
                    try { World.FindTouching(Bodies[Index],Scratch); }
                    finally { World.ApplyTouching(Scratch,0,Scratch.Pairs.Count); }
                }
                return;
            }
            ref var Target=ref this.Jobs[Job];
            Target.Scratch=Scratch;
            Target.Start=Scratch.Pairs.Count;
            Target.Failure=null;
            try {
                for(var Index=Start;Index<End;Index++){ World.FindTouching(Bodies[Index],Scratch); }
            }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
                // ほかの仕事は続ける。失敗より前の剛体の結果は、1 本で動かしたときと同じように残す。
                Target.Failure=ExceptionDispatchInfo.Capture(Error);
            }
            Target.End=Scratch.Pairs.Count;
        }

        public override void Complete(int Jobs){
            this.IsSplit=false;
            try {
                // 仕事 0 が最も後ろの剛体を持つ。
                for(var Index=Jobs-1;Index>=0;Index--){
                    ref readonly var Job=ref this.Jobs[Index];
                    World.ApplyTouching(Job.Scratch,Job.Start,Job.End);
                    Job.Failure?.Throw();
                }
            } finally {
                this.Release();
                Array.Clear(this.Jobs);
            }
        }

        /// <summary>剛体への参照を残さない。</summary>
        internal void Release(){
            foreach(var Scratch in this.Scratches){ Scratch.Clear(); }
        }

        internal void ClearQueryCaches(){
            foreach(var Scratch in this.Scratches){ Scratch.NarrowPhase.ClearQueryCaches(); }
        }
    }

    private void BuildContacts(){
        foreach(CcdContact Contact in this.CcdContacts){
            if(this.Bodies.TryGetValue(Contact.First,out Body? First)&&this.Bodies.TryGetValue(Contact.Second,out Body? Second)){
                this.PatchScratch.Clear();
                this.PatchScratch.Add(Contact.Contact);
                this.AddContact(First,Second,this.PatchScratch);
                if(Contact.AppliedImpulse is { } Applied&&this.TryGetContact((Contact.First,Contact.Second),out var Hit)){
                    Hit.SolvedAtImpact=true;
                    Hit.ImpactImpulse+=Applied;
                    Hit.Points[0].Impacted=true;
                    Hit.Points[0].NormalImpulse=LogicalScalar.Zero;
                    Hit.Points[0].TangentImpulse=LogicalScalar.Zero;
                }
            }
        }
        this.SearchingBodies.Clear();
        for(int BodyIndex=0;BodyIndex<this.Bodies.Count;BodyIndex++){
            Body Dynamic=this.Bodies.Values[BodyIndex];
            if(Dynamic.RigidBody is { MotionType:PhysicsMotionType.Dynamic }&&!Dynamic.Faulted){ this.SearchingBodies.Add(Dynamic); }
        }
        if(this.SearchingBodies.Count==0){ return; }
        this.Search??=new(this);
        this.Scheduler??=new(this.MaximumContactWorkers);
        this.ContactBatch.Begin().Add(this.Search,this.SearchingBodies.Count);
        try { this.Scheduler.Run(this.ContactBatch,FrameRecorder.Active); }
        finally {
            this.Search.Release();
            this.SearchingBodies.Clear();
        }
    }

    /// <summary>剛体 1 つに触れている組を書き出す。世界の状態は変えない。</summary>
    private void FindTouching(Body Dynamic,SearchScratch Scratch){
        PhysicsAabb DynamicBounds=Scratch.NarrowPhase.CalculateBounds(this.CreateShape(Dynamic));
        Scratch.Candidates.Clear();
        this.Broadphase.Query(DynamicBounds,Scratch.Candidates,Scratch.Query);
        foreach(ulong OtherId in Scratch.Candidates){
            if(OtherId==Dynamic.StableId){ continue; }
            Body Other=this.Bodies[OtherId];
            if(Other.Faulted||Other.RigidBody is { MotionType:PhysicsMotionType.Dynamic }&&Other.StableId<Dynamic.StableId
                ||!CanCollide(Dynamic,Other)||this.AreJoined(Dynamic,Other)){ continue; }
            Body First=Dynamic.StableId<Other.StableId?Dynamic:Other;
            Body Second=ReferenceEquals(First,Dynamic)?Other:Dynamic;
            // ADR-0078/M0113：静的またはスリープ中のボディに接しているスリープ中のボディは、スリープに入ってから動いていないため、接触状態をそのまま保持する。
            // （狭域判定は行わず、ソルバーも処理しない）。静止した破片の山には、ティックごとの処理コストがかからない。
            if(Dynamic.IsSleeping&&(Other.RigidBody is null||Other.RigidBody is { MotionType:PhysicsMotionType.Dynamic }&&Other.IsSleeping)){
                if(this.TryGetContact((First.StableId,Second.StableId),out CachedContact? Held)){ Scratch.Pairs.Add(new(First,Second,Held,0,0)); }
                continue;
            }
            var Start=Scratch.Patches.Count;
            if(Scratch.NarrowPhase.TryCreateContacts(this.CreateShape(First),this.CreateShape(Second),Scratch.Patches)){
                this.TryGetContact((First.StableId,Second.StableId),out CachedContact? Known);
                Scratch.Pairs.Add(new(First,Second,Known,Start,Scratch.Patches.Count-Start));
            }
        }
    }

    private void ApplyTouching(SearchScratch Scratch,int Start,int End){
        var Pairs=CollectionsMarshal.AsSpan(Scratch.Pairs);
        var Patches=CollectionsMarshal.AsSpan(Scratch.Patches);
        for(var Index=Start;Index<End;Index++){
            ref readonly var Pair=ref Pairs[Index];
            if(Pair.Count==0){ Pair.Known!.Active=true; }
            else { this.AddContact(Pair.First,Pair.Second,Pair.Known,Patches.Slice(Pair.Start,Pair.Count)); }
        }
    }

    /// <summary>作業スレッドを返す。この後にまた進めると、借り直す。</summary>
    internal void ReleaseWorkers(){
        this.Scheduler?.Dispose();
        this.Scheduler=null;
    }
}
