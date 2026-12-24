using CSharpGameEngine.Authoring;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>ある場所の水。</summary>
/// <param name="Water">水を持つ Entity（<see cref="WaterFlow"/> か <see cref="WaterSurface"/>）。</param>
/// <param name="Level">水面の高さ（m）。世界の座標。</param>
/// <param name="Depth">水の深さ（m）。</param>
/// <param name="Flow">流れの速さ（m/s）。世界の向き。<see cref="WaterSurface"/> では 0。</param>
/// <param name="Density">水の重さ（kg/m³ を 1000 で割った値）。</param>
/// <param name="Drag">物が受ける抵抗（1 秒あたり）。</param>
public readonly record struct WaterSample(Entity Water,LogicalScalar Level,LogicalScalar Depth,Logical.Vector3 Flow,LogicalScalar Density,LogicalScalar Drag);
/// <summary>
/// 世界の水を調べる入口。System の引数に <c>Waters Waters</c> と書く。<see cref="WaterFlow"/> と <see cref="WaterSurface"/> の両方が答え、重なる所では <see cref="WaterFlow"/> だけが答える。
/// 値は、直前の物理のティックで決まった水を表す。
/// </summary>
[EngineService]
public sealed class Waters:IWaterColumns {
    /// <summary>平らな水面 1 つ。</summary>
    private sealed record Surface(Entity Entity,ulong StableId,Logical.Vector3 Centre,Logical.Vector3 AxisR,Logical.Vector3 AxisF,LogicalScalar HalfWidth,LogicalScalar HalfLength,
        LogicalScalar Depth,LogicalScalar Density,LogicalScalar Drag) {
        internal LogicalScalar Bottom=>this.Centre.U-this.Depth;
        internal bool Covers(LogicalScalar R,LogicalScalar F){
            var (AwayR,AwayF)=(R-this.Centre.R,F-this.Centre.F);
            return Within(AwayR*this.AxisR.R+AwayF*this.AxisR.F,this.HalfWidth)&&Within(AwayR*this.AxisF.R+AwayF*this.AxisF.F,this.HalfLength);
        }
        private static bool Within(LogicalScalar Value,LogicalScalar Limit)=>Value<=Limit&&-Value<=Limit;
        internal PhysicsAabb Bounds { get {
            // 向きの長さは 1 とは限らない（拡大した水面）。端の点は、向きを長さの 2 乗で割って戻す。
            var Across=this.AxisR*(this.HalfWidth/this.AxisR.LengthSquared);
            var Along=this.AxisF*(this.HalfLength/this.AxisF.LengthSquared);
            var Reach=new Logical.Vector3(Size(Across.R)+Size(Along.R),LogicalScalar.Zero,Size(Across.F)+Size(Along.F));
            return new(new Logical.Vector3(this.Centre.R,this.Bottom,this.Centre.F)-Reach,this.Centre+Reach);
        } }
    }
    /// <summary>剛体が前に受けた力。眠っている間にこれが変わったら、水が動いたとみなして起こす。</summary>
    private sealed class Floating {
        internal WaterPush Push;
        internal ulong Tick;
    }
    private readonly List<WaterFlows.Flow>Flows=[];
    private readonly List<Surface>Surfaces=[];
    private List<Surface>SurfacesBefore=[];
    private readonly Dictionary<Entity,Floating>Afloat=[];
    private readonly SortedDictionary<ulong,(Entity Entity,LogicalScalar CellSize,bool Changed)>Touching=[];
    private readonly List<PhysicsOverlapHit>Hits=[];
    private readonly List<Entity>Gone=[];
    private bool SurfacesChanged;
    /// <summary>
    /// その場所の真下にある床の水。水面が <paramref name="Place"/> より低くても答えるので、沈んでいる深さは <c>Water.Level-Place.U</c> になる（負なら水面より上）。
    /// 乾いている所と、水の範囲の外では false。
    /// </summary>
    public bool TrySample(Logical.Vector3 Place,out WaterSample Water){
        Water=default;
        var Found=false;
        LogicalScalar Floor=default;
        foreach(var Flow in this.Flows){
            if(!Flow.TryRead(Place.R,Place.F,out var Level,out var Bed,out var Speed)||Bed-Flow.CellSize>Place.U||Found&&Bed<=Floor){ continue; }
            (Found,Floor)=(true,Bed);
            Water=default;
            if(Level>Bed){ Water=new(Flow.Entity,Level,Level-Bed,Speed,Flow.Density,Flow.Drag); }
        }
        foreach(var Surface in this.Surfaces){
            if(!Surface.Covers(Place.R,Place.F)||Surface.Bottom>Place.U||Found&&Surface.Bottom<=Floor||this.Replaces(Place.R,Place.F,Surface)){ continue; }
            (Found,Floor)=(true,Surface.Bottom);
            Water=new(Surface.Entity,Surface.Centre.U,Surface.Depth,Logical.Vector3.Zero,Surface.Density,Surface.Drag);
        }
        return Water.Depth>LogicalScalar.Zero;
    }
    bool IWaterColumns.TryRead(LogicalScalar R,LogicalScalar F,LogicalScalar Bottom,LogicalScalar Top,out WaterColumn Water){
        Water=default;
        var Found=false;
        foreach(var Flow in this.Flows){
            if(!Flow.TryRead(R,F,out var Level,out var Bed,out var Speed)||Level<=Bed||Level<=Bottom||Bed>=Top||Found&&Level<=Water.Level){ continue; }
            (Found,Water)=(true,new(Level,Bed,Speed,Flow.Density,Flow.Drag));
        }
        if(Found){ return true; }
        foreach(var Surface in this.Surfaces){
            if(Surface.Centre.U<=Bottom||Surface.Bottom>=Top||Found&&Surface.Centre.U<=Water.Level||!Surface.Covers(R,F)||this.Replaces(R,F,Surface)){ continue; }
            (Found,Water)=(true,new(Surface.Centre.U,Surface.Bottom,Logical.Vector3.Zero,Surface.Density,Surface.Drag));
        }
        return Found;
    }
    /// <summary>流れる水が、平らな水面と同じ高さにあるか。底が乾いていても、そこは流れる水の受け持ちになる。</summary>
    private bool Replaces(LogicalScalar R,LogicalScalar F,Surface Surface){
        foreach(var Flow in this.Flows){
            if(Flow.TryRead(R,F,out var Level,out var Bed,out _)&&Bed<=Surface.Centre.U&&Level>=Surface.Bottom){ return true; }
        }
        return false;
    }
    internal void Begin(){
        this.Flows.Clear();
        this.SurfacesBefore.Clear();
        this.SurfacesBefore.AddRange(this.Surfaces);
        this.Surfaces.Clear();
    }
    internal void Add(WaterFlows.Flow Flow){
        // 同じ高さの水が重なっても、答えが集めた順番で変わらないようにする。
        var Index=this.Flows.Count;
        while(Index>0&&this.Flows[Index-1].StableId>Flow.StableId){ Index--; }
        this.Flows.Insert(Index,Flow);
    }
    internal void Add(Entity Entity,ulong StableId,in WaterSurface Water,in FixedAffineTransform Placed){
        var AxisR=new Logical.Vector3(Placed.M11,LogicalScalar.Zero,Placed.M13);
        var AxisF=new Logical.Vector3(Placed.M31,LogicalScalar.Zero,Placed.M33);
        if(Water.Density<=LogicalScalar.Zero||Water.Depth<=LogicalScalar.Zero||AxisR.LengthSquared.IsZero||AxisF.LengthSquared.IsZero){ return; }
        var Half=LogicalScalar.FromRatio(1,2);
        var Index=this.Surfaces.Count;
        while(Index>0&&this.Surfaces[Index-1].StableId>StableId){ Index--; }
        this.Surfaces.Insert(Index,new(Entity,StableId,new(Placed.M41,Placed.M42,Placed.M43),AxisR/AxisR.LengthSquared,AxisF/AxisF.LengthSquared,Water.Width*Half,Water.Length*Half,Water.Depth,Water.Density,Water.Drag));
    }
    /// <summary>水に触れている剛体へ、水が押す力を渡す。</summary>
    internal void Push(PhysicsDomainRuntime Domain,ulong Tick,int TickRate){
        this.SurfacesChanged=!this.Surfaces.SequenceEqual(this.SurfacesBefore);
        // 記録から再生している間は、剛体は記録のとおりに動く。水だけを計算し直す。
        if(Domain.CacheState is PhysicsCachePlaybackState.Playing or PhysicsCachePlaybackState.Faulted){ return; }
        this.Touching.Clear();
        foreach(var Flow in this.Flows){
            if(Flow.TryBounds(out var Bounds)){ this.Collect(Domain,in Bounds,Flow.CellSize,Flow.Changed); }
        }
        foreach(var Surface in this.Surfaces){ this.Collect(Domain,Surface.Bounds,LogicalScalar.Zero,this.SurfacesChanged); }
        var DeltaSeconds=LogicalScalar.One/LogicalScalar.FromInt64(TickRate);
        var Sequence=0u;
        foreach(var (Entity,CellSize,Changed) in this.Touching.Values){
            if(!Domain.MutableWorld.TryGetFloating(Entity,out var Body)){ continue; }
            var Known=this.Afloat.TryGetValue(Entity,out var Floating);
            if(Known&&Body.IsSleeping&&!Changed){
                Floating!.Tick=Tick;
                continue;
            }
            WaterPush Push;
            try{ Push=WaterFloat.Measure(in Body,this,CellSize,DeterministicPhysicsWorld.GravityStrength,DeltaSeconds); }catch(OverflowException){ continue; }
            if(Push.Under.IsZero){ continue; }
            if(Body.IsSleeping){
                if(Known&&!Differs(in Push,in Floating!.Push,in Body)){
                    Floating.Tick=Tick;
                    continue;
                }
                Domain.Commands.Impulse(Tick,Source,Sequence++,Entity,Logical.Vector3.Zero);
            }
            if(!Known){ this.Afloat.Add(Entity,Floating=new()); }
            Floating!.Push=Push;
            Floating.Tick=Tick;
            Domain.Commands.Water(Tick,Source,Sequence++,Entity,Push.Force,Push.Torque);
        }
        // 水が引いた。浮いたまま眠っている物は、起きて落ちる。
        this.Gone.Clear();
        foreach(var (Entity,Floating) in this.Afloat){
            if(Floating.Tick!=Tick){ this.Gone.Add(Entity); }
        }
        this.Gone.Sort(static(Left,Right)=>Left.Id.CompareTo(Right.Id));
        foreach(var Entity in this.Gone){
            this.Afloat.Remove(Entity);
            if(Domain.MutableWorld.TryGetFloating(Entity,out var Body)&&Body.IsSleeping){ Domain.Commands.Impulse(Tick,Source,Sequence++,Entity,Logical.Vector3.Zero); }
        }
    }
    /// <summary>水が出す命令の送り主。</summary>
    private const ulong Source=1UL<<61;
    private void Collect(PhysicsDomainRuntime Domain,in PhysicsAabb Bounds,LogicalScalar CellSize,bool Changed){
        this.Hits.Clear();
        Domain.World.Overlap(Bounds,PhysicsLayerMask.All,this.Hits);
        foreach(var Hit in this.Hits){
            if(this.Touching.TryGetValue(Hit.StableId,out var Known)){
                // 細かいほうの水に合わせて区切る。
                if(!Known.CellSize.IsZero&&(CellSize.IsZero||Known.CellSize<CellSize)){ this.Touching[Hit.StableId]=Known with{ Changed=Known.Changed||Changed }; }
                else{ this.Touching[Hit.StableId]=(Hit.Entity,CellSize,Known.Changed||Changed); }
            }else{ this.Touching.Add(Hit.StableId,(Hit.Entity,CellSize,Changed)); }
        }
    }
    /// <summary>眠っている物を起こすほど、力が変わったか。重さの 0.5 % か、毎秒 2.5 cm の流れで起きる。</summary>
    private static bool Differs(in WaterPush Push,in WaterPush Before,in FloatingBody Body){
        var Limit=Body.Mass*LogicalScalar.FromRatio(1,20);
        var Force=Push.Force-Before.Force;
        var Torque=Push.Torque-Before.Torque;
        return Size(Force.R)>Limit||Size(Force.U)>Limit||Size(Force.F)>Limit||Size(Torque.R)>Limit||Size(Torque.U)>Limit||Size(Torque.F)>Limit;
    }
    private static LogicalScalar Size(LogicalScalar Value){
        if(Value<LogicalScalar.Zero){ return -Value; }
        return Value;
    }
}
/// <summary>水の中の剛体を浮かせ、流す。力は、水と剛体の同じティックの始めの様子から決め、すぐ後の物理に加わる。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(WaterFlowStep))]
[RunsAfter(typeof(PhysicsBodySync))]
[RunsBefore(typeof(PhysicsStep))]
internal struct WaterFloatStep:IWorldSystem {
    public void Update(Waters Waters,IPhysicsHost Host,ref State State){
        if(State.ExecutionMode==EngineExecutionMode.Runtime){ Waters.Push(Host.Physics.Active,State.FixedTick,State.FixedTickRate); }
    }
}
