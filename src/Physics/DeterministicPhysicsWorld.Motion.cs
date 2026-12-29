using System.Runtime.ExceptionServices;
using AIGameEngine.Contracts;
using AIGameEngine.Execution;
namespace AIGameEngine.Runtime.Physics;
/// <summary>剛体の移動と、探索木の箱の更新。</summary>
/// <remarks>
/// 剛体 1 つの計算は、その剛体と、書き換えないものしか使わない。探索木の葉は、形を変えずに済むときだけ分けたまま書き換える。
/// 木の入れ直し、出来事の追加、例外の送り直しは、ゲームのスレッドで剛体の順に行うので、結果は本数によらない。
/// </remarks>
public sealed partial class DeterministicPhysicsWorld {
    private readonly RowBatch MotionBatch=new();
    private BodyMotion?Motion;

    private enum MotionState:byte {
        /// <summary>分けて処理する対象ではない。</summary>
        None,
        /// <summary>全部済んだ。</summary>
        Done,
        /// <summary>木の入れ直しが残っている。</summary>
        Insert,
        /// <summary>桁あふれした。剛体は元に戻してある。</summary>
        Overflow,
        Failed,
    }

    private struct MotionResult {
        internal MotionState State;
        internal PhysicsAabb Bounds;
        internal ExceptionDispatchInfo?Failure;
    }

    private sealed class BodyMotion(DeterministicPhysicsWorld World):RowLoop {
        private readonly List<PhysicsNarrowPhase>NarrowPhases=[World.NarrowPhase];
        internal MotionResult[]Results=[];
        internal LogicalScalar DeltaSeconds;
        internal bool Settling;
        internal bool Last;

        public override string Name=>this.Settling?"(範囲の更新)":"(位置の更新)";
        public override int Unit=>16;

        public override void Prepare(int Workers,int Jobs){
            while(this.NarrowPhases.Count<Workers){ this.NarrowPhases.Add(new()); }
        }

        public override void Execute(int Worker,int Job,int Start,int End){
            var NarrowPhase=this.NarrowPhases[Worker];
            for(var Index=End-1;Index>=Start;Index--){
                ref var Result=ref this.Results[Index];
                Result=default;
                var Body=World.Bodies.Values[Index];
                try {
                    if(this.Settling){ World.Settle(Body,this.Last,NarrowPhase,ref Result); }
                    else { World.Move(Body,this.DeltaSeconds,NarrowPhase,ref Result); }
                }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
                    Result.State=MotionState.Failed;
                    Result.Failure=ExceptionDispatchInfo.Capture(Error);
                }
            }
        }

        internal void ClearQueryCaches(){
            foreach(var NarrowPhase in this.NarrowPhases){ NarrowPhase.ClearQueryCaches(); }
        }
    }

    /// <summary>剛体 1 つを進める。連続の当たり判定や、付いている地形を持つ剛体は、ほかの剛体との順番があるので対象にしない。</summary>
    private void Move(Body Body,LogicalScalar DeltaSeconds,PhysicsNarrowPhase NarrowPhase,ref MotionResult Result){
        if(Body.Faulted||Body.IsSleeping||Body.PrescribedTerrain is not null||Body.AttachedTerrain is not null
            ||Body.RigidBody is not { MotionType:PhysicsMotionType.Dynamic,Ccd:not (PhysicsCcdMode.ContinuousStatic or PhysicsCcdMode.ContinuousDynamic) } RigidBody){ return; }
        var PreviousPosition=Body.Position;
        var PreviousRotation=Body.Rotation;
        var PreviousVelocity=Body.Velocity;
        try {
            this.IntegrateVelocity(Body,RigidBody,DeltaSeconds);
            Body.Position+=Body.Velocity.Linear*DeltaSeconds;
            Body.Rotation=IntegrateRotation(Body.Rotation,Body.Velocity.Angular,DeltaSeconds);
            Result.Bounds=NarrowPhase.CalculateBounds(this.CreateShape(Body));
            Result.State=this.Broadphase.TryMove(Body.StableId,Result.Bounds)?MotionState.Done:MotionState.Insert;
        }
        catch(OverflowException){
            Body.Position=PreviousPosition;
            Body.Rotation=PreviousRotation;
            Body.Velocity=PreviousVelocity;
            Result.State=MotionState.Overflow;
        }
    }

    /// <summary>接触を解いた後の、静止の数え上げと箱の更新。</summary>
    private void Settle(Body Body,bool Last,PhysicsNarrowPhase NarrowPhase,ref MotionResult Result){
        if(Last&&!Body.Faulted&&Body.RigidBody is { MotionType:PhysicsMotionType.Dynamic }){ CountRest(Body); }
        if(Body.TerrainOwner!=null){ return; }
        Result.Bounds=NarrowPhase.CalculateBounds(this.CreateShape(Body));
        Result.State=this.Broadphase.TryMove(Body.StableId,Result.Bounds)?MotionState.Done:MotionState.Insert;
    }

    private void MoveBodies(LogicalScalar DeltaSeconds){
        this.Motion??=new(this);
        this.Motion.DeltaSeconds=DeltaSeconds;
        this.Motion.Settling=false;
        this.RunMotion();
    }

    /// <summary><see cref="MoveBodies"/> が進めた剛体なら、残りを済ませて true。</summary>
    private bool TryFinishMove(int Index,Body Body,ulong Tick){
        ref var Result=ref this.Motion!.Results[Index];
        switch(Result.State){
            case MotionState.None: return false;
            case MotionState.Insert: this.Broadphase.Upsert(Body.StableId,Result.Bounds); break;
            case MotionState.Overflow: this.FaultBody(Body,Tick,PhysicsFaultType.NumericOverflow); break;
            case MotionState.Failed: Result.Failure!.Throw(); break;
        }
        return true;
    }

    private void SettleBodies(bool Last){
        this.Motion??=new(this);
        this.Motion.Settling=true;
        this.Motion.Last=Last;
        this.RunMotion();
        var Results=this.Motion.Results;
        for(var Index=0;Index<this.Bodies.Count;Index++){
            ref var Result=ref Results[Index];
            if(Result.State==MotionState.Insert){ this.Broadphase.Upsert(this.Bodies.Values[Index].StableId,Result.Bounds); }
            else if(Result.State==MotionState.Failed){ Result.Failure!.Throw(); }
        }
    }

    private void RunMotion(){
        var Count=this.Bodies.Count;
        if(Count==0){ return; }
        if(this.Motion!.Results.Length<Count){ this.Motion.Results=new MotionResult[Math.Max(Count,this.Motion.Results.Length*2)]; }
        this.Scheduler??=new(this.MaximumContactWorkers);
        this.MotionBatch.Begin().Add(this.Motion,Count);
        var Measured=FrameRecorder.Enter(this.Motion.Name);
        this.Scheduler.Run(this.MotionBatch,FrameRecorder.Active);
        FrameRecorder.Leave(Measured);
    }
}
