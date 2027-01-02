using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Character;
namespace AIGameEngine.Navigation;
/// <summary>
/// 歩く者どうしが、ぶつかる前によけ合う（群衆の回避）。<see cref="NavAgent"/> と同じ Entity に付ける。付けた者だけが、よけて、よけられる。
/// 近くの者の速さから、ぶつかるまでの時間を見積もり、行きたい向きにいちばん近くて安全な向きへ歩く。相手も半分よけるとみなす。
/// </summary>
/// <name ja="群衆の回避" en="Crowd avoidance" es="Evitación de multitudes" zh="人群规避" ko="군중 회피"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,32)]
public struct CrowdAvoidance(){
    /// <summary>体の半径（m）。少し大きくすると、間を空けて歩く。</summary>
    /// <name ja="体の半径" en="Body radius" es="Radio del cuerpo" zh="身体半径" ko="몸 반경"/>
    /// <summary xml:lang="en">Body radius (m). A slightly larger value keeps some space while walking.</summary>
    /// <summary xml:lang="es">Radio del cuerpo (m). Con un valor algo mayor se camina dejando espacio.</summary>
    /// <summary xml:lang="zh">身体半径（m）。设得稍大一些，行走时会留出间距。</summary>
    /// <summary xml:lang="ko">몸의 반경(m). 조금 크게 하면 간격을 두고 걷습니다.</summary>
    public LogicalScalar Radius=LogicalScalar.FromRatio(45,100);
    /// <summary>何秒先までのぶつかりを気にするか。</summary>
    /// <name ja="予測する秒数" en="Time horizon" es="Horizonte temporal" zh="预测时间" ko="예측 시간"/>
    /// <summary xml:lang="en">How many seconds ahead to watch for collisions.</summary>
    /// <summary xml:lang="es">Con cuántos segundos de antelación se tienen en cuenta los choques.</summary>
    /// <summary xml:lang="zh">考虑多少秒以内的碰撞。</summary>
    /// <summary xml:lang="ko">몇 초 앞의 충돌까지 신경 쓸지 정합니다.</summary>
    public LogicalScalar Horizon=LogicalScalar.FromInt64(2);
    /// <summary>大きいほど、相手がよけてくれるのを待つ（0～1）。</summary>
    /// <name ja="優先度" en="Priority" es="Prioridad" zh="优先级" ko="우선순위"/>
    /// <summary xml:lang="en">The larger it is, the more it waits for others to move aside (0 to 1).</summary>
    /// <summary xml:lang="es">Cuanto mayor, más espera a que los demás se aparten (de 0 a 1).</summary>
    /// <summary xml:lang="zh">值越大，越等待对方避让（0～1）。</summary>
    /// <summary xml:lang="ko">클수록 상대가 비켜 주기를 기다립니다(0~1).</summary>
    public LogicalScalar Priority=LogicalScalar.FromRatio(1,2);
}
public struct CrowdAvoidanceRuntime:IRuntimeComponent<CrowdAvoidance>{
    /// <summary>このティックで、行きたい向きを変えたか。</summary>
    public bool Steering;
    internal Logical.Vector3 Placed;
}
/// <summary>このティックの、歩く者の置き方。実行のたびに同じ結果になるよう、固定小数点演算と Entity の番号順で調べる。</summary>
[AIGameEngine.Authoring.EngineService]
public sealed class Crowd{
    private static readonly LogicalScalar CellSize=LogicalScalar.FromInt64(4);
    private static readonly LogicalScalar CellSizeDouble=LogicalScalar.FromInt64(8);
    private static readonly LogicalScalar MinSpeed=LogicalScalar.FromRatio(1,1_000_000);
    private static readonly LogicalScalar MinSquare=LogicalScalar.FromRatio(1,1_000_000_000);
    private static readonly LogicalScalar CostTieMargin=LogicalScalar.FromRatio(1,1_000_000);
    private static readonly LogicalScalar ChangeWeight=LogicalScalar.FromRatio(1,4);
    private static readonly LogicalScalar OverlapBase=LogicalScalar.FromInt64(4);
    private static readonly LogicalScalar DangerScale=LogicalScalar.FromRatio(3,2);
    private static readonly LogicalScalar MinTime=LogicalScalar.FromRatio(1,20);
    private static readonly LogicalScalar MinShare=LogicalScalar.FromRatio(1,4);
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);
    private static readonly LogicalScalar Two=LogicalScalar.FromInt64(2);
    private const int Directions=24;
    internal readonly record struct Walker(Entity Entity,ReferenceFrameId Frame,Logical.Vector3 Position,LogicalScalar R,LogicalScalar F,LogicalScalar SpeedR,LogicalScalar SpeedF,LogicalScalar Radius,LogicalScalar Priority);
    // どの環境でも同じ値になるよう、固定小数点の 15 度回転を掛け続けて作る。
    private static readonly (LogicalScalar Cos,LogicalScalar Sin)[]Turns=MakeTurns();
    private static (LogicalScalar,LogicalScalar)[]MakeTurns(){
        var StepCos=LogicalScalar.FromRatio(9_659_258,10_000_000);
        var StepSin=LogicalScalar.FromRatio(2_588_190,10_000_000);
        var Result=new(LogicalScalar Cos,LogicalScalar Sin)[Directions/2+1];
        Result[0]=(LogicalScalar.One,LogicalScalar.Zero);
        for(var Index=1;Index<Result.Length;Index++){
            var (Cos,Sin)=Result[Index-1];
            Result[Index]=(Cos*StepCos-Sin*StepSin,Sin*StepCos+Cos*StepSin);
        }
        return Result;
    }
    private readonly List<Walker>Walkers=[];
    private readonly Dictionary<Entity,int>WalkerIndexByEntity=[];
    private readonly Dictionary<(ReferenceFrameId Frame,long CellR,long CellF),List<int>>Cells=[];
    private readonly Stack<List<int>>CellPool=[];
    private readonly Dictionary<ReferenceFrameId,Logical.Vector3>Origins=[];
    private readonly List<int>NearScratch=[];
    private ulong Tick=ulong.MaxValue;
    internal void Add(ulong Now,Entity Entity,in Transform Transform,Logical.Vector3 Velocity,in CrowdAvoidance Settings){
        if(this.Tick!=Now){
            this.Tick=Now;
            this.Walkers.Clear();
            this.WalkerIndexByEntity.Clear();
            this.Origins.Clear();
            foreach(var Cell in this.Cells.Values){
                Cell.Clear();
                this.CellPool.Push(Cell);
            }
            this.Cells.Clear();
        }
        if(!this.Origins.TryGetValue(Transform.Frame,out var Origin)){
            Origin=Transform.Position;
            this.Origins.Add(Transform.Frame,Origin);
        }
        // 同一参照系内の最初の 1 人からの差を取る。
        var Off=Transform.Position-Origin;
        var Walker=new Walker(Entity,Transform.Frame,Transform.Position,Off.R,Off.F,Velocity.R,Velocity.F,Settings.Radius,Settings.Priority);
        var (CellR,CellF)=KeyOf(Walker.R,Walker.F);
        var Key=(Transform.Frame,CellR,CellF);
        if(!this.Cells.TryGetValue(Key,out var List)){
            if(this.CellPool.Count>0){
                List=this.CellPool.Pop();
            }else{
                List=[];
            }
            this.Cells.Add(Key,List);
        }
        var Index=this.Walkers.Count;
        List.Add(Index);
        this.Walkers.Add(Walker);
        this.WalkerIndexByEntity[Entity]=Index;
    }
    private static long FloorCell(LogicalScalar Value){
        var Scaled=Value/CellSize;
        if(!Scaled.TryToScaledInt64(0,out var Whole)){
            return 0;
        }
        var Floor=LogicalScalar.FromInt64(Whole);
        if(Scaled<Floor){
            return Whole-1;
        }
        return Whole;
    }
    private static (long CellR,long CellF)KeyOf(LogicalScalar R,LogicalScalar F)=>(FloorCell(R),FloorCell(F));
    /// <summary>行きたい速さ（<paramref name="WishR"/>、<paramref name="WishF"/>）に近い、安全な速さ。</summary>
    internal bool TryAvoid(Entity Entity,LogicalScalar WishR,LogicalScalar WishF,LogicalScalar Horizon,out LogicalScalar R,out LogicalScalar F){
        R=WishR;F=WishF;
        if(!this.WalkerIndexByEntity.TryGetValue(Entity,out var SelfIndex)){return false;}
        var Self=this.Walkers[SelfIndex];
        if(!LogicalScalar.TrySquareRoot(WishR*WishR+WishF*WishF,out var Speed)||Speed<MinSpeed){return false;}
        this.NearScratch.Clear();
        var Span=Horizon*Speed*Two;
        if(Span>CellSizeDouble){Span=CellSizeDouble;}
        var ReachCells=FloorCell(Span)+1;
        if(ReachCells<1){ReachCells=1;}
        var (CellR,CellF)=KeyOf(Self.R,Self.F);
        for(var Dr=-ReachCells;Dr<=ReachCells;Dr++){
            for(var Df=-ReachCells;Df<=ReachCells;Df++){
                if(this.Cells.TryGetValue((Self.Frame,CellR+Dr,CellF+Df),out var List)){
                    for(var I=0;I<List.Count;I++){
                        var CandidateIndex=List[I];
                        if(CandidateIndex!=SelfIndex){
                            this.NearScratch.Add(CandidateIndex);
                        }
                    }
                }
            }
        }
        if(this.NearScratch.Count==0){return false;}
        var Best=this.Danger(Self,this.NearScratch,WishR,WishF,Horizon);
        if(Best<=LogicalScalar.Zero){return false;}
        for(var Scale=2;Scale>=0;Scale--){
            var Pace=Speed*LogicalScalar.FromRatio(Scale,2);
            for(var Index=0;Index<Directions;Index++){
                // 正面から左右へ交互に広げる。同じ点数なら、先に調べた右側（みんなが同じ側へよける）になる。
                var (Cos,Sin)=Turns[(Index+1)/2];
                if((Index&1)==0){Sin=-Sin;}
                var TryR=(WishR*Cos+WishF*Sin)/Speed*Pace;
                var TryF=(WishF*Cos-WishR*Sin)/Speed*Pace;
                var DrWish=TryR-WishR;
                var DfWish=TryF-WishF;
                var Away=LogicalScalar.Zero;
                if(LogicalScalar.TrySquareRoot(DrWish*DrWish+DfWish*DfWish,out var AwayLength)){
                    Away=AwayLength/Speed;
                }
                // 急に向きを変えるより、今の速さに近い方を選ぶ。
                var DrVel=TryR-Self.SpeedR;
                var DfVel=TryF-Self.SpeedF;
                var Change=LogicalScalar.Zero;
                if(LogicalScalar.TrySquareRoot(DrVel*DrVel+DfVel*DfVel,out var ChangeLength)){
                    Change=ChangeLength/Speed;
                }
                var Cost=this.Danger(Self,this.NearScratch,TryR,TryF,Horizon)+Away+Change*ChangeWeight;
                if(Cost<Best-CostTieMargin){Best=Cost;R=TryR;F=TryF;}
                if(Scale==0){break;}
            }
        }
        return true;
    }
    private LogicalScalar Danger(in Walker Self,List<int>Near,LogicalScalar SpeedR,LogicalScalar SpeedF,LogicalScalar Horizon){
        var Total=LogicalScalar.Zero;
        var Share=LogicalScalar.One-Self.Priority*Half;
        if(Share<MinShare){Share=MinShare;}
        else if(Share>LogicalScalar.One){Share=LogicalScalar.One;}
        for(var I=0;I<Near.Count;I++){
            var Other=this.Walkers[Near[I]];
            var OffR=Other.R-Self.R;var OffF=Other.F-Self.F;
            // 相手も自分の分だけよけるとみなして、速さの差を減らす（相互の回避）。
            var RelativeR=Self.SpeedR+(SpeedR-Self.SpeedR)/Share-Other.SpeedR;
            var RelativeF=Self.SpeedF+(SpeedF-Self.SpeedF)/Share-Other.SpeedF;
            var Reach=Self.Radius+Other.Radius;
            var Distance=OffR*OffR+OffF*OffF-Reach*Reach;
            var Closing=OffR*RelativeR+OffF*RelativeF;
            if(Distance<=LogicalScalar.Zero){
                // もう重なっている。離れる向きほど良い。
                if(Closing>LogicalScalar.Zero){Total+=OverlapBase+Closing;}
                continue;
            }
            var Square=RelativeR*RelativeR+RelativeF*RelativeF;
            var Root=Closing*Closing-Square*Distance;
            if(Closing<=LogicalScalar.Zero||Root<=LogicalScalar.Zero||Square<MinSquare){continue;}
            if(!LogicalScalar.TrySquareRoot(Root,out var RootLength)){continue;}
            var Time=(Closing-RootLength)/Square;
            if(Time<Horizon){
                var ClampedTime=Time;
                if(ClampedTime<MinTime){ClampedTime=MinTime;}
                Total+=DangerScale*(Horizon/ClampedTime-LogicalScalar.One)/Horizon;
            }
        }
        return Total;
    }
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(NavigationSteering))]
[RunsBefore(typeof(CharacterMotionUpdate))]
public struct CrowdCollect:ISystem{
    public void Update(Entity Entity,in Transform Transform,in CharacterMotionState Motion,in CrowdAvoidance Settings,Crowd Crowd,in State State)=>
        Crowd.Add(State.FixedTick,Entity,in Transform,Motion.Velocity,in Settings);
}
/// <summary>経由点を、よける向きの少し先に置き換える。経路そのものは変えないので、よけ終われば元の道へ戻る。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(CrowdCollect))]
[RunsBefore(typeof(CharacterMotionUpdate))]
public struct CrowdSteering:ISystem{
    public void Update(Entity Entity,in Transform Transform,in CharacterMotion Motion,in CrowdAvoidance Settings,ref CrowdAvoidanceRuntime Runtime,ref MoveIntent Intent,Crowd Crowd){
        // 道探しの無い者では、前のティックに自分で置いた経由点が残っている。
        if(Runtime.Steering&&Intent.HasWaypoint&&Intent.Waypoint==Runtime.Placed){Intent.HasWaypoint=false;}
        Runtime.Steering=false;
        if(!Intent.HasDestination){return;}
        Logical.Vector3 Target;
        if(Intent.HasWaypoint){
            Target=Intent.Waypoint;
        }else{
            Target=Intent.Destination;
        }
        var Off=new Logical.Vector3(Target.R-Transform.Position.R,LogicalScalar.Zero,Target.F-Transform.Position.F);
        if(!LogicalScalar.TrySquareRoot(Off.LengthSquared,out var Distance)||Distance<LogicalScalar.FromRatio(3,10)){return;}
        var Wish=Off/Distance*Motion.WalkSpeed;
        if(!Crowd.TryAvoid(Entity,Wish.R,Wish.F,Settings.Horizon,out var R,out var F)){return;}
        Runtime.Steering=true;
        var Step=new Logical.Vector3(R,LogicalScalar.Zero,F);
        Intent.HasWaypoint=true;
        Intent.WaypointIsEnd=false;
        // 立ち止まる方がよいときは、その場を経由点にする（Steer は重なった経由点では向きを持たない）。
        if(Step.LengthSquared.IsZero){
            Intent.Waypoint=new(Transform.Position.R,Target.U,Transform.Position.F);
        }else{
            Intent.Waypoint=Transform.Position+Step;
        }
        Runtime.Placed=Intent.Waypoint;
    }
}
