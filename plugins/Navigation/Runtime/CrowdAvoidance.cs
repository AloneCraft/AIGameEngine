using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Character;
namespace CSharpGameEngine.Navigation;
/// <summary>
/// 歩く者どうしが、ぶつかる前によけ合う（群衆の回避）。<see cref="NavAgent"/> と同じ Entity に付ける。付けた者だけが、よけて、よけられる。
/// 近くの者の速さから、ぶつかるまでの時間を見積もり、行きたい向きにいちばん近くて安全な向きへ歩く。相手も半分よけるとみなす。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Gameplay,32)]
public struct CrowdAvoidance() {
    /// <summary>体の半径（m）。少し大きくすると、間を空けて歩く。</summary>
    public LogicalScalar Radius=LogicalScalar.FromRatio(45,100);
    /// <summary>何秒先までのぶつかりを気にするか。</summary>
    public LogicalScalar Horizon=LogicalScalar.FromInt64(2);
    /// <summary>大きいほど、相手がよけてくれるのを待つ（0～1）。</summary>
    public LogicalScalar Priority=LogicalScalar.FromRatio(1,2);
}
public struct CrowdAvoidanceRuntime:IRuntimeComponent<CrowdAvoidance> {
    /// <summary>このティックで、行きたい向きを変えたか。</summary>
    public bool Steering;
    internal Logical.Vector3 Placed;
}
/// <summary>このティックの、歩く者の置き方。実行のたびに同じ結果になるよう、Entity の番号順に調べる。</summary>
[CSharpGameEngine.Authoring.EngineService]
public sealed class Crowd {
    private const float CellSize=4;
    private const int Directions=24;
    internal readonly record struct Walker(Entity Entity,ReferenceFrameId Frame,Logical.Vector3 Position,float R,float F,float SpeedR,float SpeedF,float Radius,float Priority);
    // どの環境でも同じ値になるよう、三角関数を呼ばず、15 度の回転を掛け続けて作る。
    private static readonly (float Cos,float Sin)[]Turns=MakeTurns();
    private static (float,float)[]MakeTurns(){
        var Result=new (float Cos,float Sin)[Directions/2+1];
        Result[0]=(1f,0f);
        for(var Index=1;Index<Result.Length;Index++){
            var (Cos,Sin)=Result[Index-1];
            Result[Index]=(Cos*0.9659258f-Sin*0.2588190f,Sin*0.9659258f+Cos*0.2588190f);
        }
        return Result;
    }
    private readonly List<Walker>Walkers=[];
    private readonly Dictionary<(long,long),List<int>>Cells=[];
    private Logical.Vector3 Origin;
    private ulong Tick=ulong.MaxValue;
    internal void Add(ulong Now,Entity Entity,in Transform Transform,Logical.Vector3 Velocity,in CrowdAvoidance Settings){
        if(this.Tick!=Now){
            this.Tick=Now;
            this.Walkers.Clear();
            foreach(var Cell in this.Cells.Values){ Cell.Clear(); }
            this.Origin=Transform.Position;
        }
        // 最初の 1 人からの差を取ってからfloatにするので、原点から遠くても崩れない。
        var Off=Transform.Position-this.Origin;
        var Walker=new Walker(Entity,Transform.Frame,Transform.Position,Wide(Off.R),Wide(Off.F),Wide(Velocity.R),Wide(Velocity.F),Wide(Settings.Radius),Wide(Settings.Priority));
        var Key=KeyOf(Walker.R,Walker.F);
        if(!this.Cells.TryGetValue(Key,out var List)){ this.Cells.Add(Key,List=[]); }
        List.Add(this.Walkers.Count);
        this.Walkers.Add(Walker);
    }
    internal static float Wide(LogicalScalar Value)=>Value.TryToSingle(out var Result)?Result:0f;
    private static (long,long)KeyOf(float R,float F)=>((long)MathF.Floor(R/CellSize),(long)MathF.Floor(F/CellSize));
    /// <summary>行きたい速さ（<paramref name="WishR"/>、<paramref name="WishF"/>）に近い、安全な速さ。</summary>
    internal bool TryAvoid(Entity Entity,float WishR,float WishF,float Horizon,out float R,out float F){
        R=WishR;F=WishF;
        var Self=this.Walkers.Find(Walker=>Walker.Entity==Entity);
        var Speed=MathF.Sqrt(WishR*WishR+WishF*WishF);
        if(Self.Entity!=Entity||Speed<1e-6f){ return false; }
        List<int>Near=[];
        var Reach=MathF.Ceiling(Math.Min(Horizon*Speed*2,CellSize*2)/CellSize);
        var (CellR,CellF)=KeyOf(Self.R,Self.F);
        for(var Dr=-(long)Reach;Dr<=(long)Reach;Dr++){
            for(var Df=-(long)Reach;Df<=(long)Reach;Df++){
                if(this.Cells.TryGetValue((CellR+Dr,CellF+Df),out var List)){ Near.AddRange(List); }
            }
        }
        Near.RemoveAll(Index=>this.Walkers[Index].Entity==Entity||this.Walkers[Index].Frame!=Self.Frame);
        if(Near.Count==0){ return false; }
        var Best=this.Danger(Self,Near,WishR,WishF,Horizon);
        if(Best<=0){ return false; }
        for(var Scale=2;Scale>=0;Scale--){
            var Pace=Speed*Scale/2;
            for(var Index=0;Index<Directions;Index++){
                // 正面から左右へ交互に広げる。同じ点数なら、先に調べた右側（みんなが同じ側へよける）になる。
                var (Cos,Sin)=Turns[(Index+1)/2];
                if((Index&1)==0){ Sin=-Sin; }
                var TryR=(WishR*Cos+WishF*Sin)/Speed*Pace;
                var TryF=(WishF*Cos-WishR*Sin)/Speed*Pace;
                var Away=MathF.Sqrt((TryR-WishR)*(TryR-WishR)+(TryF-WishF)*(TryF-WishF))/Speed;
                // 急に向きを変えるより、今の速さに近い方を選ぶ。
                var Change=MathF.Sqrt((TryR-Self.SpeedR)*(TryR-Self.SpeedR)+(TryF-Self.SpeedF)*(TryF-Self.SpeedF))/Speed;
                var Cost=this.Danger(Self,Near,TryR,TryF,Horizon)+Away+Change*0.25f;
                if(Cost<Best-1e-9f){ Best=Cost;R=TryR;F=TryF; }
                if(Scale==0){ break; }
            }
        }
        return true;
    }
    private float Danger(in Walker Self,List<int>Near,float SpeedR,float SpeedF,float Horizon){
        var Total=0f;
        foreach(var Index in Near){
            var Other=this.Walkers[Index];
            var OffR=Other.R-Self.R;var OffF=Other.F-Self.F;
            // 相手も自分の分だけよけるとみなして、速さの差を減らす（相互の回避）。
            var Share=Math.Clamp(1-Self.Priority*0.5f,0.25f,1);
            var RelativeR=Self.SpeedR+(SpeedR-Self.SpeedR)/Share-Other.SpeedR;
            var RelativeF=Self.SpeedF+(SpeedF-Self.SpeedF)/Share-Other.SpeedF;
            var Reach=Self.Radius+Other.Radius;
            var Distance=OffR*OffR+OffF*OffF-Reach*Reach;
            var Closing=OffR*RelativeR+OffF*RelativeF;
            if(Distance<=0){
                // もう重なっている。離れる向きほど良い。
                if(Closing>0){ Total+=4+Closing; }
                continue;
            }
            var Square=RelativeR*RelativeR+RelativeF*RelativeF;
            var Root=Closing*Closing-Square*Distance;
            if(Closing<=0||Root<=0||Square<1e-9f){ continue; }
            var Time=(Closing-MathF.Sqrt(Root))/Square;
            if(Time<Horizon){ Total+=1.5f*(Horizon/Math.Max(Time,0.05f)-1)/Horizon; }
        }
        return Total;
    }
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(NavigationSteering))]
[RunsBefore(typeof(CharacterMotionUpdate))]
internal struct CrowdCollect:ISystem {
    public void Update(Entity Entity,in Transform Transform,in CharacterMotionState Motion,in CrowdAvoidance Settings,Crowd Crowd,in State State)=>
        Crowd.Add(State.FixedTick,Entity,in Transform,Motion.Velocity,in Settings);
}
/// <summary>経由点を、よける向きの少し先に置き換える。経路そのものは変えないので、よけ終われば元の道へ戻る。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(CrowdCollect))]
[RunsBefore(typeof(CharacterMotionUpdate))]
internal struct CrowdSteering:ISystem {
    public void Update(Entity Entity,in Transform Transform,in CharacterMotion Motion,in CrowdAvoidance Settings,ref CrowdAvoidanceRuntime Runtime,ref MoveIntent Intent,Crowd Crowd){
        // 道探しの無い者では、前のティックに自分で置いた経由点が残っている。
        if(Runtime.Steering&&Intent.HasWaypoint&&Intent.Waypoint==Runtime.Placed){ Intent.HasWaypoint=false; }
        Runtime.Steering=false;
        if(!Intent.HasDestination){ return; }
        var Target=Intent.HasWaypoint?Intent.Waypoint:Intent.Destination;
        var Off=new Logical.Vector3(Target.R-Transform.Position.R,LogicalScalar.Zero,Target.F-Transform.Position.F);
        if(!LogicalScalar.TrySquareRoot(Off.LengthSquared,out var Distance)||Distance<LogicalScalar.FromRatio(3,10)){ return; }
        var Wish=Off/Distance*Motion.WalkSpeed;
        if(!Crowd.TryAvoid(Entity,Crowd.Wide(Wish.R),Crowd.Wide(Wish.F),Crowd.Wide(Settings.Horizon),out var R,out var F)){ return; }
        Runtime.Steering=true;
        var Step=new Logical.Vector3(LogicalScalar.FromSingle(R),LogicalScalar.Zero,LogicalScalar.FromSingle(F));
        Intent.HasWaypoint=true;
        Intent.WaypointIsEnd=false;
        // 立ち止まる方がよいときは、その場を経由点にする（Steer は重なった経由点では向きを持たない）。
        Intent.Waypoint=Step.LengthSquared.IsZero?new(Transform.Position.R,Target.U,Transform.Position.F):Transform.Position+Step;
        Runtime.Placed=Intent.Waypoint;
    }
}
