using System.Runtime.InteropServices;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
using static CSharpGameEngine.Runtime.Physics.Fixed64Math;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;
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
public sealed class Waters {
    /// <summary>平らな水面 1 つ。</summary>
    private sealed record Surface(Entity Entity,ulong StableId,Logical.Vector3 Centre,Logical.Vector3 AxisR,Logical.Vector3 AxisF,LogicalScalar HalfWidth,LogicalScalar HalfLength,
        LogicalScalar Depth,LogicalScalar Density,LogicalScalar Drag) {
        internal LogicalScalar Bottom=>this.Centre.U-this.Depth;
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
    private readonly Neighbourhood Near;
    public Waters()=>this.Near=new(this);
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
        this.Near.Move(Place,PhysicsLayerMask.None);
        foreach(var (Flow,View,_) in this.Near.Flows){
            if(!View.TryRead(default,default,out var Level,out var Bed,out var FlowR,out var FlowF)){ continue; }
            var Bottom=Flow.Place.M42+Widen(Bed);
            if(Bottom-Flow.CellSize>Place.U||Found&&Bottom<=Floor){ continue; }
            (Found,Floor)=(true,Bottom);
            Water=default;
            if(Level>Bed){ Water=new(Flow.Entity,Flow.Place.M42+Widen(Level),Widen(Level-Bed),new(Widen(FlowR),LogicalScalar.Zero,Widen(FlowF)),Flow.Density,Flow.Drag); }
        }
        foreach(var Pond in this.Near.Surfaces){
            var Surface=Pond.Surface;
            if(Surface.Bottom>Place.U||Found&&Surface.Bottom<=Floor||!Pond.Covers(default,default)||this.Near.Replaces(default,default,in Pond)){ continue; }
            (Found,Floor)=(true,Surface.Bottom);
            Water=new(Surface.Entity,Surface.Centre.U,Surface.Depth,Logical.Vector3.Zero,Surface.Density,Surface.Drag);
        }
        return Water.Depth>LogicalScalar.Zero;
    }
    /// <summary>1 つの場所のまわりの水。場所を移すと、その場所から見た値で答える。</summary>
    private sealed class Neighbourhood(Waters Waters):IWaterColumns {
        /// <summary>範囲と、範囲の中心が、今の場所よりどれだけ高いか。</summary>
        internal readonly List<(WaterFlows.Flow Flow,WaterFlowReader View,Fixed64 Rise)>Flows=[];
        internal readonly List<Pond>Surfaces=[];
        /// <param name="Layer">浮かせる物の層。この層を浮かせない範囲は、無いとみなす。空なら、全部の範囲を読む。</param>
        internal void Move(Logical.Vector3 Place,PhysicsLayerMask Layer){
            this.Flows.Clear();
            this.Surfaces.Clear();
            foreach(var Flow in Waters.Flows){
                if(Layer!=PhysicsLayerMask.None&&(Flow.Affects.Value&Layer.Value)==0){ continue; }
                if(WaterFlowReader.TryCreate(Flow,Place,out var View)&&TryNarrow(Flow.Place.M42-Place.U,out var Rise)){ this.Flows.Add((Flow,View,Rise)); }
            }
            foreach(var Surface in Waters.Surfaces){
                if(Pond.TryCreate(Surface,Place,out var Here)){ this.Surfaces.Add(Here); }
            }
        }
        public bool TryRead(Fixed64 R,Fixed64 F,Fixed64 Bottom,Fixed64 Top,out WaterColumn Water){
            Water=default;
            var Found=false;
            foreach(ref readonly var Near in CollectionsMarshal.AsSpan(this.Flows)){
                if(!Near.View.TryRead(R,F,out var Level,out var Bed,out var FlowR,out var FlowF)||Bed+Near.Rise>=Top){ continue; }
                // 物より低い水面も答える。水面をまたぐ面の、どこまでが水の中かは、両側の水面から決まる。
                if(Level>Bed){ Level+=Near.Rise; }
                else{ Level=Min(Bed+Near.Rise,Bottom); }
                if(Found&&Level<=Water.Level){ continue; }
                (Found,Water)=(true,new(Level,FlowR,FlowF,Near.Flow.LocalDensity,Near.Flow.LocalDrag));
            }
            if(Found&&Water.Level>Bottom){ return true; }
            foreach(ref readonly var Pond in CollectionsMarshal.AsSpan(this.Surfaces)){
                if(Pond.Bottom>=Top||Found&&Pond.Level<=Water.Level||!Pond.Covers(R,F)||this.Replaces(R,F,in Pond)){ continue; }
                (Found,Water)=(true,new(Pond.Level,default,default,Pond.Density,Pond.Drag));
            }
            return Found;
        }
        /// <summary>流れる水が、平らな水面と同じ高さにあるか。底が乾いていても、そこは流れる水の受け持ちになる。</summary>
        internal bool Replaces(Fixed64 R,Fixed64 F,in Pond Pond){
            foreach(ref readonly var Near in CollectionsMarshal.AsSpan(this.Flows)){
                if(Near.View.TryRead(R,F,out var Level,out var Bed,out _,out _)&&Bed+Near.Rise<=Pond.Level&&Level+Near.Rise>=Pond.Bottom){ return true; }
            }
            return false;
        }
    }
    /// <summary>ある場所から見た、平らな水面。</summary>
    private readonly record struct Pond(Surface Surface,Fixed64 Level,Fixed64 Bottom,Fixed64 AwayR,Fixed64 AwayF,Fixed64 HalfWidth,Fixed64 HalfLength,
        (Fixed64 R,Fixed64 F)AxisR,(Fixed64 R,Fixed64 F)AxisF,Fixed64 Density,Fixed64 Drag) {
        internal static bool TryCreate(Surface Surface,Logical.Vector3 Place,out Pond Pond){
            Pond=default;
            var Away=Place-Surface.Centre;
            // 場所を、水面の向きに沿って測る。水面の外へ 4 km より離れていれば、触れない。
            var (Across,Along)=(Away.R*Surface.AxisR.R+Away.F*Surface.AxisR.F,Away.R*Surface.AxisF.R+Away.F*Surface.AxisF.F);
            var Far=LogicalScalar.FromInt64(4096);
            if(Size(Across)>Surface.HalfWidth+Far||Size(Along)>Surface.HalfLength+Far||!TryNarrow(Across,out var AwayR)||!TryNarrow(Along,out var AwayF)
                ||!TryNarrow(-Away.U,out var Level)||!TryNarrow(-Away.U-Surface.Depth,out var Bottom)||!TryNarrow(Surface.HalfWidth,out var HalfWidth)||!TryNarrow(Surface.HalfLength,out var HalfLength)
                ||!TryNarrow(Surface.AxisR.R,out var RR)||!TryNarrow(Surface.AxisR.F,out var RF)||!TryNarrow(Surface.AxisF.R,out var FR)||!TryNarrow(Surface.AxisF.F,out var FF)
                ||!TryNarrow(Surface.Density,out var Density)||!TryNarrow(Surface.Drag,out var Drag)){ return false; }
            Pond=new(Surface,Level,Bottom,AwayR,AwayF,HalfWidth,HalfLength,(RR,RF),(FR,FF),Density,Drag);
            return true;
        }
        internal bool Covers(Fixed64 R,Fixed64 F)=>
            Abs(this.AwayR+R*this.AxisR.R+F*this.AxisR.F)<=this.HalfWidth&&Abs(this.AwayF+R*this.AxisF.R+F*this.AxisF.F)<=this.HalfLength;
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
        if(Domain.CacheState==PhysicsCachePlaybackState.Faulted){ return; }
        // 記録から再生している間は、剛体は記録のとおりに動く。剛体が水を押す力だけを、同じように計算し直す。
        var Recorded=Domain.CacheState==PhysicsCachePlaybackState.Playing;
        this.Touching.Clear();
        foreach(var Flow in this.Flows){
            if(Flow.TryBounds(out var Bounds)){ this.Collect(Domain,in Bounds,Flow.Affects,Flow.CellSize,Flow.Changed); }
        }
        foreach(var Surface in this.Surfaces){ this.Collect(Domain,Surface.Bounds,PhysicsLayerMask.All,LogicalScalar.Zero,this.SurfacesChanged); }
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
            try{
                this.Near.Move(Body.Position,PhysicsLayerMask.FromLayer(Body.Collider.Layer.Value));
                Push=WaterFloat.Measure(in Body,this.Near,Narrow(CellSize),DeterministicPhysicsWorld.GravityStrength,DeltaSeconds);
            }catch(OverflowException){ continue; }
            if(Push.Under.IsZero){ continue; }
            if(Body.IsSleeping){
                if(Known&&!Differs(in Push,in Floating!.Push,in Body)){
                    Floating.Tick=Tick;
                    continue;
                }
                if(!Recorded){ Domain.Commands.Impulse(Tick,Source,Sequence++,Entity,Logical.Vector3.Zero); }
            }
            if(!Known){ this.Afloat.Add(Entity,Floating=new()); }
            Floating!.Push=Push;
            Floating.Tick=Tick;
            if(!Recorded){ Domain.Commands.Water(Tick,Source,Sequence++,Entity,Push.Force,Push.Torque); }
            this.Drive(in Body,in Push,DeltaSeconds);
        }
        // 水が引いた。浮いたまま眠っている物は、起きて落ちる。
        this.Gone.Clear();
        foreach(var (Entity,Floating) in this.Afloat){
            if(Floating.Tick!=Tick){ this.Gone.Add(Entity); }
        }
        this.Gone.Sort(static(Left,Right)=>Left.Id.CompareTo(Right.Id));
        foreach(var Entity in this.Gone){
            this.Afloat.Remove(Entity);
            if(!Recorded&&Domain.MutableWorld.TryGetFloating(Entity,out var Body)&&Body.IsSleeping){ Domain.Commands.Impulse(Tick,Source,Sequence++,Entity,Logical.Vector3.Zero); }
        }
    }
    /// <summary>剛体が水から受けた抵抗を、水へ返す。上下の力は、押しのけた水の高さで返してある。</summary>
    private void Drive(in FloatingBody Body,in WaterPush Push,LogicalScalar DeltaSeconds){
        if(Push.Force.R.IsZero&&Push.Force.F.IsZero||!TryNarrow(Body.Velocity.Linear.R,out var SpeedR)||!TryNarrow(Body.Velocity.Linear.F,out var SpeedF)){ return; }
        var Under=default(Fixed64);
        foreach(var (Flow,_,_) in this.Near.Flows){ Under+=Flow.Loads.Under(Body.StableId,Flow.Solver); }
        if(Under<=Of(WaterFlows.Shallow>>10)){ return; }
        foreach(var (Flow,_,_) in this.Near.Flows){
            if(Flow.Density<=LogicalScalar.Zero){ continue; }
            var Share=-DeltaSeconds/(Flow.Density*LogicalScalar.FromInt64(1000)*Widen(Under));
            if(!TryNarrow(Push.Force.R*Share,out var PushR)||!TryNarrow(Push.Force.F*Share,out var PushF)){ continue; }
            // 世界の向きを、範囲の向きへ直す。
            var (RR,RF,FR,FF)=(Narrow(Flow.Place.M11),Narrow(Flow.Place.M13),Narrow(Flow.Place.M31),Narrow(Flow.Place.M33));
            Flow.Loads.Drive(Body.StableId,Flow.Solver,PushR*RR+PushF*RF,PushR*FR+PushF*FF,SpeedR*RR+SpeedF*RF,SpeedR*FR+SpeedF*FF);
        }
    }
    /// <summary>水が出す命令の送り主。</summary>
    private const ulong Source=1UL<<61;
    private void Collect(PhysicsDomainRuntime Domain,in PhysicsAabb Bounds,PhysicsLayerMask Layers,LogicalScalar CellSize,bool Changed){
        this.Hits.Clear();
        Domain.World.Overlap(Bounds,Layers,this.Hits);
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
