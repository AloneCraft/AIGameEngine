using System.Numerics;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
using static CSharpGameEngine.Runtime.Physics.Fixed64Math;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>範囲の辺で、水をせき止めるか、外へ流すか。</summary>
public enum WaterFlowEdge:byte {
    Wall,
    Open,
}
/// <summary>
/// 水が流れる四角い範囲。Entity の場所が範囲の中心で、+U が上。底は、真下か真上にある地形の高さになる。地形が無い所の底は、Entity の高さになる。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,20)]
public struct WaterFlow() {
    /// <summary>範囲の、R 方向と F 方向の大きさ（m）。</summary>
    public LogicalScalar Width=LogicalScalar.FromInt64(16);
    public LogicalScalar Length=LogicalScalar.FromInt64(16);
    /// <summary>マスの大きさ（m）。小さいほど細かく、重い。</summary>
    public LogicalScalar CellSize=LogicalScalar.FromRatio(1,4);
    /// <summary>想定する一番深い水（m）。これより深くても動くが、流れの速さが頭打ちになる。</summary>
    public LogicalScalar MaximumDepth=LogicalScalar.FromInt64(2);
    /// <summary>true なら、始めに <see cref="StartLevel"/> の高さまで水を張る。</summary>
    public bool StartsWithWater=false;
    /// <summary>始めの水面の高さ（m）。Entity の高さが 0。</summary>
    public LogicalScalar StartLevel=LogicalScalar.Zero;
    /// <summary>底のざらつき。大きいほど遅く、深く流れる。浅い所ほど強く効く。</summary>
    public LogicalScalar Friction=LogicalScalar.FromRatio(1,100);
    /// <summary>水の重さ（kg/m³ を 1000 で割った値）。大きいほど物が浮きやすい。流れ方は変わらない。</summary>
    public LogicalScalar Density=LogicalScalar.One;
    /// <summary>物が水から受ける抵抗（1 秒あたり）。大きいほど、物が早く流れの速さに近づく。</summary>
    public LogicalScalar Drag=LogicalScalar.FromInt64(2);
    /// <summary>この層の物を、底や壁として扱う。床に着いた物の上には水が乗り、床から浮いた物の下には水が通る。選んだ物は、この水には浮かない。</summary>
    public PhysicsLayerMask Blocks;
    /// <summary>この層の物を、浮かせて流す。</summary>
    public PhysicsLayerMask Affects=PhysicsLayerMask.All;
    /// <summary>-R、+R、-F、+F の辺。</summary>
    public WaterFlowEdge LeftEdge=WaterFlowEdge.Wall;
    public WaterFlowEdge RightEdge=WaterFlowEdge.Wall;
    public WaterFlowEdge BackEdge=WaterFlowEdge.Wall;
    public WaterFlowEdge FrontEdge=WaterFlowEdge.Wall;
}
/// <summary><see cref="WaterFlow"/> の水の正本。並べ方は計算の都合で決まる。読むときは <see cref="WaterFlows.TryRead"/> を使う。</summary>
[EcsSnapshotSaved]
public struct WaterFlowState:IRuntimeComponent<WaterFlow> {
    public Fixed64[]?Depth;
    public Fixed64[]?SpeedR;
    public Fixed64[]?SpeedF;
}
/// <summary>水を足す所。<see cref="WaterFlow"/> の範囲の中に置く。範囲が上下に重なる所では、高さが一番近い範囲へ入る。</summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,21)]
public struct WaterSource() {
    /// <summary>1 秒に足す量（m³）。負なら吸い込む。</summary>
    public LogicalScalar Rate=LogicalScalar.FromRatio(1,10);
    /// <summary>水が出る丸い所の半径（m）。</summary>
    public LogicalScalar Radius=LogicalScalar.FromRatio(1,2);
}
/// <summary>
/// 1 つの範囲の水を、描画や音のために読む形。マスは R、F の順に並び、番号は <c>行 × <see cref="Columns"/> + 列</c>。
/// 計算の結果を float に直した写しなので、ゲームの判断には使わない。
/// </summary>
public sealed class WaterFlowPicture {
    public int Columns { get;internal set; }
    public int Rows { get;internal set; }
    /// <summary>マスの大きさ（m）。</summary>
    public float CellSize { get;internal set; }
    /// <summary>範囲の中心。底の高さは、ここを 0 とする。</summary>
    public Logical.Vector3 Centre { get;internal set; }
    /// <summary>この値になったティック。</summary>
    public ulong Tick { get;internal set; }
    internal float[]BedValues=[];
    internal float[]DepthValues=[];
    internal float[]PreviousValues=[];
    internal float[]SpeedRValues=[];
    internal float[]SpeedFValues=[];
    /// <summary>底の高さ（m）。</summary>
    public ReadOnlySpan<float>Bed=>this.BedValues;
    /// <summary>底から水面までの高さ（m）。物が押しのけた水の分も入る。乾いていれば 0。</summary>
    public ReadOnlySpan<float>Depth=>this.DepthValues;
    /// <summary>1 つ前のティックの深さ（m）。間を補って描くために使う。</summary>
    public ReadOnlySpan<float>PreviousDepth=>this.PreviousValues;
    /// <summary>マスの中心での流れの速さ（m/s）。範囲の R、F の向き。</summary>
    public ReadOnlySpan<float>SpeedR=>this.SpeedRValues;
    public ReadOnlySpan<float>SpeedF=>this.SpeedFValues;
}
/// <summary>1 つの範囲の水を、<c>Origin</c> の近くで読む。R と F は <c>Origin</c> から、高さは範囲の中心から見た値。</summary>
internal readonly struct WaterFlowReader {
    private readonly WaterFlowSolver Solver;
    /// <summary><c>Origin</c> が、マスの大きさを 1 として、格子のどこにあるか。</summary>
    private readonly Fixed64 Column;
    private readonly Fixed64 Row;
    /// <summary>世界で R、F へ 1 m 進むと、格子の上で進むマスの数。</summary>
    private readonly Fixed64 ColumnPerR;
    private readonly Fixed64 ColumnPerF;
    private readonly Fixed64 RowPerR;
    private readonly Fixed64 RowPerF;
    /// <summary>範囲の +R と +F が、世界で向く先。</summary>
    private readonly (Fixed64 R,Fixed64 F)AxisR;
    private readonly (Fixed64 R,Fixed64 F)AxisF;
    private WaterFlowReader(WaterFlows.Flow Flow,Fixed64 AwayR,Fixed64 AwayF){
        this.Solver=Flow.Solver;
        var Grid=this.Solver.Grid;
        this.AxisR=(Narrow(Flow.Place.M11),Narrow(Flow.Place.M13));
        this.AxisF=(Narrow(Flow.Place.M31),Narrow(Flow.Place.M33));
        (this.ColumnPerR,this.ColumnPerF)=(this.AxisR.R/Grid.CellSize,this.AxisR.F/Grid.CellSize);
        (this.RowPerR,this.RowPerF)=(this.AxisF.R/Grid.CellSize,this.AxisF.F/Grid.CellSize);
        this.Column=(AwayR*this.AxisR.R+AwayF*this.AxisR.F)/Grid.CellSize+Of((long)Grid.Columns<<31);
        this.Row=(AwayR*this.AxisF.R+AwayF*this.AxisF.F)/Grid.CellSize+Of((long)Grid.Rows<<31);
    }
    /// <returns>範囲から遠すぎて、水に届くはずが無ければ false。</returns>
    internal static bool TryCreate(WaterFlows.Flow Flow,Logical.Vector3 Origin,out WaterFlowReader View){
        View=default;
        var Reach=Flow.CellSize*LogicalScalar.FromInt64(Flow.Solver.Grid.Columns+Flow.Solver.Grid.Rows+Near);
        var (AwayR,AwayF)=(Origin.R-Flow.Place.M41,Origin.F-Flow.Place.M43);
        if(AwayR>Reach||AwayR<-Reach||AwayF>Reach||AwayF<-Reach){ return false; }
        View=new(Flow,Narrow(AwayR),Narrow(AwayF));
        return true;
    }
    /// <summary>剛体の重心が、範囲の外へこれだけ（マスの数）離れていても読む。</summary>
    private const int Near=4096;
    /// <summary>地点の水面と底の高さ、世界の向きの流れの速さ。乾いている所では、水面が底と同じ高さになる。範囲の外では false。</summary>
    internal bool TryRead(Fixed64 R,Fixed64 F,out Fixed64 Level,out Fixed64 Bed,out Fixed64 FlowR,out Fixed64 FlowF){
        Level=Bed=FlowR=FlowF=default;
        var Across=(this.Column+R*this.ColumnPerR+F*this.ColumnPerF).Raw.Value;
        var Along=(this.Row+R*this.RowPerR+F*this.RowPerF).Raw.Value;
        var (Column,Row)=(Across>>32,Along>>32);
        var Grid=this.Solver.Grid;
        if((ulong)Column>=(ulong)Grid.Columns||(ulong)Row>=(ulong)Grid.Rows){ return false; }
        var Here=this.Solver.Index((int)Column,(int)Row);
        var Base=this.Solver.Bed((int)Column,(int)Row).Raw.Value;
        Bed=Level=Of(Base);
        if(this.Solver.Depth[Here].Raw.Value<=WaterFlows.Shallow){ return true; }
        var Top=Base+this.Solver.Height(Here).Raw.Value;
        // 流れは、マスの両側の境目の速さの間を補う。
        var (InColumn,InRow)=(Of((uint)Across),Of((uint)Along));
        var SpeedR=Between(this.Solver.SpeedR[Here],this.Solver.SpeedR[Here+1],InColumn);
        var SpeedF=Between(this.Solver.SpeedF[Here],this.Solver.SpeedF[Here+this.Solver.Stride],InRow);
        if(SpeedR.Raw.Value!=0||SpeedF.Raw.Value!=0){ (FlowR,FlowF)=(SpeedR*this.AxisR.R+SpeedF*this.AxisF.R,SpeedR*this.AxisR.F+SpeedF*this.AxisF.F); }
        // 水面は、まわりの 4 マスの中心の間を補う。自分のマスとの差だけを足すので、静かな水面は補っても変わらない。
        var (SideR,WeightR)=Beside(InColumn);
        var (SideF,WeightF)=Beside(InRow);
        var Weight=Unit;
        var Rise=default(Fixed64);
        this.Blend((int)Column+SideR,(int)Row,WeightR*(Unit-WeightF),Base,Top,ref Rise,ref Weight);
        this.Blend((int)Column,(int)Row+SideF,(Unit-WeightR)*WeightF,Base,Top,ref Rise,ref Weight);
        this.Blend((int)Column+SideR,(int)Row+SideF,WeightR*WeightF,Base,Top,ref Rise,ref Weight);
        if(Rise.Raw.Value!=0){ Level=Max(Of(Top)+Rise/Weight,Bed); }
        else{ Level=Of(Top); }
        return true;
    }
    /// <summary>隣のマスの水面との差を足す。乾いたマスと、段差で分かれた水面とは混ぜず、その重みを除く。</summary>
    private void Blend(int Column,int Row,Fixed64 Share,long Base,long Top,ref Fixed64 Rise,ref Fixed64 Weight){
        if((uint)Column<(uint)this.Solver.Grid.Columns&&(uint)Row<(uint)this.Solver.Grid.Rows){
            var NearBase=this.Solver.Bed(Column,Row).Raw.Value;
            var Near=this.Solver.Index(Column,Row);
            var NearDepth=this.Solver.Height(Near).Raw.Value;
            if(this.Solver.Depth[Near].Raw.Value>WaterFlows.Shallow&&Math.Max(NearBase,Base)<Math.Min(NearBase+NearDepth,Top)){
                Rise+=Of(NearBase+NearDepth-Top)*Share;
                return;
            }
        }
        Weight-=Share;
    }
    /// <summary>隣のマスの向きと、隣の重み（マスの真ん中で 0、境目で半分）。</summary>
    private static (int Side,Fixed64 Weight)Beside(Fixed64 Within){
        if(Within<OneHalf){ return (-1,OneHalf-Within); }
        return (1,Within-OneHalf);
    }
    private static Fixed64 Between(Fixed64 First,Fixed64 Second,Fixed64 Share)=>First+(Second-First)*Share;
}
/// <summary>流れる水を読む入口。System の引数に <c>WaterFlows Flows</c> と書く。</summary>
[EngineService]
public sealed class WaterFlows {
    /// <summary>1 つの範囲の計算。<see cref="WaterFlowState"/> と置き方から、いつでも作り直せる。</summary>
    internal sealed class Flow {
        internal Entity Entity;
        internal ulong StableId;
        internal WaterFlowSolver Solver=null!;
        internal FixedAffineTransform Place;
        internal int GroundVersion;
        internal bool Seen;
        internal readonly WaterFlowPicture Picture=new();
        internal readonly WaterBlocks Blocks=new();
        internal readonly WaterLoads Loads=new();
        /// <summary>この水が浮かせる層。</summary>
        internal PhysicsLayerMask Affects;
        internal LogicalScalar Density { get;private set; }
        internal LogicalScalar Drag { get;private set; }
        internal Fixed64 LocalDensity { get;private set; }
        internal Fixed64 LocalDrag { get;private set; }
        /// <returns>どちらかが変わったら true。</returns>
        internal bool SetForces(LogicalScalar Density,LogicalScalar Drag){
            if(this.Density==Density&&this.Drag==Drag){ return false; }
            (this.LocalDensity,this.LocalDrag)=(Narrow(Density),Narrow(Drag));
            (this.Density,this.Drag)=(Density,Drag);
            return true;
        }
        /// <summary>水があるマスの、一番低い底と、一番高い水面。範囲の中心の高さが 0。水が無ければ <see cref="Highest"/> のほうが低い。</summary>
        internal Fixed64 Lowest;
        internal Fixed64 Highest;
        /// <summary>このティックに、水、底、置き方のどれかが変わった。</summary>
        internal bool Changed;
        internal readonly List<(int Column,int Row,Fixed64 Amount)>Sources=[];
        internal LogicalScalar CellSize { get;private set; }
        internal void SetCellSize()=>this.CellSize=Cells(this.Solver);
        /// <summary>水がある所を囲む箱。水が無ければ false。</summary>
        internal bool TryBounds(out PhysicsAabb Bounds){
            Bounds=default;
            if(this.Highest<this.Lowest){ return false; }
            Bounds=this.Bounds(Widen(this.Lowest),Widen(this.Highest));
            return true;
        }
        /// <summary>範囲を囲む箱。高さは、範囲の中心から見た値で渡す。</summary>
        internal PhysicsAabb Bounds(LogicalScalar Lowest,LogicalScalar Highest){
            var Half=LogicalScalar.FromRatio(1,2);
            var Across=this.CellSize*LogicalScalar.FromInt64(this.Solver.Grid.Columns)*Half;
            var Along=this.CellSize*LogicalScalar.FromInt64(this.Solver.Grid.Rows)*Half;
            var ReachR=Size(this.Place.M11)*Across+Size(this.Place.M31)*Along;
            var ReachF=Size(this.Place.M13)*Across+Size(this.Place.M33)*Along;
            return new(new(this.Place.M41-ReachR,this.Place.M42+Lowest,this.Place.M43-ReachF),new(this.Place.M41+ReachR,this.Place.M42+Highest,this.Place.M43+ReachF));
            static LogicalScalar Size(LogicalScalar Value){
                if(Value<LogicalScalar.Zero){ return -Value; }
                return Value;
            }
        }
        /// <summary>範囲の中心から見た場所を、マスの大きさを 1 とする数にする。範囲の外なら false。</summary>
        internal bool TryLocate(Logical.Vector3 Place,out LogicalScalar Column,out LogicalScalar Row,out LogicalScalar Rise){
            Column=Row=Rise=default;
            var Cell=Cells(this.Solver);
            var Away=Place-new Logical.Vector3(this.Place.M41,this.Place.M42,this.Place.M43);
            // 遠い物は、掛け算があふれる前に除く。
            var Reach=Cell*LogicalScalar.FromInt64(this.Solver.Grid.Columns+this.Solver.Grid.Rows);
            if(Away.R>Reach||Away.R<-Reach||Away.F>Reach||Away.F<-Reach){ return false; }
            Column=(Away.R*this.Place.M11+Away.F*this.Place.M13)/Cell+LogicalScalar.FromRatio(this.Solver.Grid.Columns,2);
            Row=(Away.R*this.Place.M31+Away.F*this.Place.M33)/Cell+LogicalScalar.FromRatio(this.Solver.Grid.Rows,2);
            Rise=Away.U;
            return Column>=LogicalScalar.Zero&&Row>=LogicalScalar.Zero&&Column<LogicalScalar.FromInt64(this.Solver.Grid.Columns)&&Row<LogicalScalar.FromInt64(this.Solver.Grid.Rows);
        }
    }
    /// <summary>これより浅い水（1 mm）は、物に触れない。</summary>
    internal const long Shallow=(1L<<32)/1000;
    /// <summary>1 つの範囲のマスの数の上限。</summary>
    private const int MaximumCells=1<<20;
    /// <summary>1 ティックを分ける回数の上限。</summary>
    private const int MaximumSteps=16;
    private readonly Dictionary<Entity,Flow>Flows=[];
    private readonly HashSet<Entity>Reported=[];
    public bool TryRead(Entity Entity,out WaterFlowPicture Picture){
        if(this.Flows.TryGetValue(Entity,out var Flow)){
            Picture=Flow.Picture;
            return true;
        }
        Picture=null!;
        return false;
    }
    /// <summary>前のティックに現れなかった範囲を捨てる。</summary>
    internal void Begin(){
        List<Entity>?Gone=null;
        foreach(var Flow in this.Flows.Values){
            if(!Flow.Seen){ (Gone??=[]).Add(Flow.Entity); }
            Flow.Seen=false;
            Flow.Changed=false;
            Flow.Sources.Clear();
        }
        if(Gone is null){ return; }
        foreach(var Entity in Gone){ this.Flows.Remove(Entity); }
    }
    internal void Place(Entity Entity,in WaterFlow Water,ref WaterFlowState State,in FixedAffineTransform Place,TerrainGround Ground,PhysicsDomainRuntime Domain,ulong StableId){
        PhysicsFaultType?Failure;
        try{ Failure=this.TryPlace(Entity,in Water,ref State,in Place,Ground,Domain,StableId); }catch(OverflowException){ Failure=PhysicsFaultType.NumericOverflow; }
        if(Failure is{ } Found){
            this.Flows.Remove(Entity);
            this.Report(Entity,Found,Domain);
        }else if(this.Reported.Remove(Entity)){
            Domain.ClearSyncFailure(Entity);
        }
    }
    private void Report(Entity Entity,PhysicsFaultType Failure,PhysicsDomainRuntime Domain){
        this.Reported.Add(Entity);
        Domain.ReportSyncFailure(Entity,Failure);
    }
    private PhysicsFaultType?TryPlace(Entity Entity,in WaterFlow Water,ref WaterFlowState State,in FixedAffineTransform Place,TerrainGround Ground,PhysicsDomainRuntime Domain,ulong StableId){
        if(Check(in Water,in Place) is{ } Wrong){ return Wrong; }
        var Known=this.Flows.TryGetValue(Entity,out var Flow);
        Flow??=new(){ Entity=Entity };
        if(!TryGrid(in Water,Flow.Solver?.Grid.TickRate??this.TickRate,out var Grid)){ return PhysicsFaultType.InvalidShape; }
        var Renewed=!Known||Flow.Solver!.Grid!=Grid;
        if(Renewed){
            Flow.Solver=new(in Grid);
            if(Flow.Solver.Steps>MaximumSteps){ return PhysicsFaultType.InvalidShape; }
            Flow.SetCellSize();
        }
        var Solver=Flow.Solver!;
        if(Renewed||Flow.GroundVersion!=Ground.Version||!Same(in Flow.Place,in Place)){
            Flow.Place=Place;
            Flow.GroundVersion=Ground.Version;
            Flow.Changed=true;
            if(!ReadBeds(Flow,Ground)){ return PhysicsFaultType.NumericOverflow; }
        }
        this.ReadBlocks(Flow,Water.Blocks,Domain);
        Flow.Changed|=Flow.Blocks.Apply(Solver,Renewed);
        var Length=Solver.Depth.Length;
        if(State.Depth?.Length!=Length||State.SpeedR?.Length!=Length||State.SpeedF?.Length!=Length){
            // 始めて置いたか、マスの数が変わった。
            if(!Renewed){
                Solver=Flow.Solver=new(in Grid);
                Flow.Blocks.Apply(Solver,true);
            }
            if(Water.StartsWithWater&&!Fill(Solver,Water.StartLevel)){ return PhysicsFaultType.NumericOverflow; }
        }else if(!ReferenceEquals(State.Depth,Solver.Depth)||!ReferenceEquals(State.SpeedR,Solver.SpeedR)||!ReferenceEquals(State.SpeedF,Solver.SpeedF)){
            // 復元したか、ゲームが書き換えた。
            if(!Valid(Solver,in State)){ return PhysicsFaultType.NumericOverflow; }
            Solver.Load(State.Depth,State.SpeedR,State.SpeedF);
            Renewed=true;
        }
        Store(Solver,ref State);
        // せき止める物は、浮かせない。
        PhysicsLayerMask Affects=new(Water.Affects.Value&~Water.Blocks.Value);
        this.ReadLoads(Flow,Affects,Domain);
        Flow.Changed|=Flow.Loads.Apply(Solver,Renewed);
        Flow.Changed|=Flow.SetForces(Water.Density,Water.Drag)||Renewed||Flow.Affects!=Affects;
        Flow.Affects=Affects;
        Flow.StableId=StableId;
        Flow.Seen=true;
        this.Flows[Entity]=Flow;
        if(Renewed){
            Copy(Flow,0);
            Flow.Picture.PreviousValues=[..Flow.Picture.DepthValues];
        }
        return null;
    }
    internal int TickRate { private get;set; }
    private static PhysicsFaultType?Check(in WaterFlow Water,in FixedAffineTransform Place){
        // 傾いた範囲と、拡大した範囲では計算しない。
        var Small=LogicalScalar.FromRatio(1,1000);
        bool Near(LogicalScalar Value,LogicalScalar Target)=>Value-Target<Small&&Target-Value<Small;
        if(!Near(Place.M11*Place.M11+Place.M12*Place.M12+Place.M13*Place.M13,LogicalScalar.One)||!Near(Place.M21*Place.M21+Place.M22*Place.M22+Place.M23*Place.M23,LogicalScalar.One)
            ||!Near(Place.M31*Place.M31+Place.M32*Place.M32+Place.M33*Place.M33,LogicalScalar.One)){ return PhysicsFaultType.InvalidScale; }
        if(!Near(Place.M22,LogicalScalar.One)){ return PhysicsFaultType.InvalidQuaternion; }
        if(Water.Width<=LogicalScalar.Zero||Water.Length<=LogicalScalar.Zero||Water.CellSize<LogicalScalar.FromRatio(1,100)||Water.CellSize>LogicalScalar.FromInt64(100)
            ||Water.MaximumDepth<LogicalScalar.FromRatio(1,100)||Water.MaximumDepth>LogicalScalar.FromInt64(100)||Water.Density<LogicalScalar.Zero||Water.Friction<LogicalScalar.Zero||Water.Friction>LogicalScalar.FromInt64(100)){ return PhysicsFaultType.InvalidShape; }
        return null;
    }
    private static bool TryGrid(in WaterFlow Water,int TickRate,out WaterFlowGrid Grid){
        Grid=default;
        if(!TryNarrow(Water.CellSize,out var Cell)||!TryNarrow(Water.MaximumDepth,out var Depth)||!TryNarrow(Water.Friction,out var Friction)
            ||!TryCount(Water.Width/Water.CellSize,out var Columns)||!TryCount(Water.Length/Water.CellSize,out var Rows)||(long)Columns*Rows>MaximumCells){ return false; }
        Grid=new(Columns,Rows,Cell,Depth,Friction,TickRate,Water.LeftEdge==WaterFlowEdge.Open,Water.RightEdge==WaterFlowEdge.Open,Water.BackEdge==WaterFlowEdge.Open,Water.FrontEdge==WaterFlowEdge.Open);
        return true;
    }
    /// <summary>一番近いマスの数。2 つより少なければ流れない。</summary>
    private static bool TryCount(LogicalScalar Value,out int Count){
        Count=0;
        if(Value>LogicalScalar.FromInt64(MaximumCells)||!Value.TryToScaledInt64(0,out var Whole)||Whole<2){ return false; }
        Count=(int)Whole;
        return true;
    }
    private static LogicalScalar Cells(WaterFlowSolver Solver)=>Widen(Solver.Grid.CellSize);
    private static bool Same(in FixedAffineTransform Left,in FixedAffineTransform Right)=>
        Left.M41==Right.M41&&Left.M42==Right.M42&&Left.M43==Right.M43&&Left.M11==Right.M11&&Left.M13==Right.M13&&Left.M31==Right.M31&&Left.M33==Right.M33;
    /// <summary>マスの中心の地面の高さを、範囲の高さからの差で読む。64 ビットへ直すのは差だけなので、原点から遠くても細かさは変わらない。</summary>
    private static bool ReadBeds(Flow Flow,TerrainGround Ground){
        var Solver=Flow.Solver;
        var Place=Flow.Place;
        var Cell=Cells(Solver);
        var Half=LogicalScalar.FromRatio(1,2);
        var Highest=LogicalScalar.FromInt64(1<<20);
        Flow.Blocks.Reset(Solver.Grid.Columns,Solver.Grid.Rows);
        Flow.Loads.Clear();
        for(var Row=0;Row<Solver.Grid.Rows;Row++){
            var Along=(LogicalScalar.FromInt64(Row)+Half-LogicalScalar.FromRatio(Solver.Grid.Rows,2))*Cell;
            for(var Column=0;Column<Solver.Grid.Columns;Column++){
                var Across=(LogicalScalar.FromInt64(Column)+Half-LogicalScalar.FromRatio(Solver.Grid.Columns,2))*Cell;
                var Point=new Logical.Vector3(Place.M41+Across*Place.M11+Along*Place.M31,Place.M42,Place.M43+Across*Place.M13+Along*Place.M33);
                var Level=LogicalScalar.Zero;
                if(Ground.TryFind(Point,out var Height,out _)){ Level=Height-Place.M42; }
                if(Level>Highest||Level<-Highest||!TryNarrow(Level,out var Bed)){ return false; }
                Flow.Blocks.SetGround(Column,Row,Bed);
            }
        }
        return true;
    }
    /// <summary>範囲の上と下にある、せき止める物を集める。</summary>
    private void ReadBlocks(Flow Flow,PhysicsLayerMask Layers,PhysicsDomainRuntime Domain){
        if(Layers==PhysicsLayerMask.None){ return; }
        this.Hits.Clear();
        Domain.World.Overlap(Flow.Bounds(-Tallest,Tallest),Layers,this.Hits);
        foreach(var Hit in this.Hits){
            // 地形の当たりは、動く物の近くにだけ作られる。底は、地形の高さから読んである。
            if(Domain.IsManagedTerrain(Hit.Entity)||!Domain.MutableWorld.TryGetBlocking(Hit.Entity,out var Body)){ continue; }
            Flow.Blocks.Add(in Body,Flow.Place.Logical,Flow.Solver.Grid);
        }
    }
    /// <summary>範囲の上と下にある、水を押しのける物を集める。</summary>
    private void ReadLoads(Flow Flow,PhysicsLayerMask Layers,PhysicsDomainRuntime Domain){
        if(Layers==PhysicsLayerMask.None){ return; }
        this.Hits.Clear();
        Domain.World.Overlap(Flow.Bounds(-Tallest,Tallest),Layers,this.Hits);
        foreach(var Hit in this.Hits){
            if(Domain.MutableWorld.TryGetWading(Hit.Entity,out var Body)){ Flow.Loads.Add(in Body,Flow.Place.Logical,Flow.Solver.Grid); }
        }
    }
    private readonly List<PhysicsOverlapHit>Hits=[];
    /// <summary>範囲の中心から、これより高い所と低い所の物は、水に触れない（m）。</summary>
    private static readonly LogicalScalar Tallest=LogicalScalar.FromInt64(4096);
    private static bool Fill(WaterFlowSolver Solver,LogicalScalar StartLevel){
        if(!TryNarrow(StartLevel,out var Level)){ return false; }
        for(var Row=0;Row<Solver.Grid.Rows;Row++){
            for(var Column=0;Column<Solver.Grid.Columns;Column++){
                var Bed=Solver.Bed(Column,Row);
                if(Level.Raw.Value>Bed.Raw.Value){ Solver.Add(Column,Row,Level-Bed); }
            }
        }
        return !Solver.Overflowed;
    }
    /// <summary>外から来た値が、計算できる範囲にあるか。</summary>
    private static bool Valid(WaterFlowSolver Solver,in WaterFlowState State){
        foreach(var Depth in State.Depth!){
            if(!Solver.Accepts(Depth)){ return false; }
        }
        foreach(var Speed in State.SpeedR!){
            if(!Solver.AcceptsSpeed(Speed)){ return false; }
        }
        foreach(var Speed in State.SpeedF!){
            if(!Solver.AcceptsSpeed(Speed)){ return false; }
        }
        return true;
    }
    private static void Store(WaterFlowSolver Solver,ref WaterFlowState State){
        State.Depth=Solver.Depth;
        State.SpeedR=Solver.SpeedR;
        State.SpeedF=Solver.SpeedF;
    }
    /// <summary>水源を、高さが一番近い範囲のマスへ割り当てる。</summary>
    internal void AddSource(Logical.Vector3 Place,in WaterSource Source){
        Flow?Nearest=null;
        LogicalScalar Column=default,Row=default,Distance=default;
        foreach(var Flow in this.Flows.Values){
            if(!Flow.Seen||!Flow.TryLocate(Place,out var Across,out var Along,out var Rise)){ continue; }
            if(Rise<LogicalScalar.Zero){ Rise=-Rise; }
            if(Nearest is not null&&(Rise>Distance||Rise==Distance&&Flow.StableId>Nearest.StableId)){ continue; }
            (Nearest,Column,Row,Distance)=(Flow,Across,Along,Rise);
        }
        if(Nearest is null||Source.Rate==LogicalScalar.Zero){ return; }
        var Grid=Nearest.Solver.Grid;
        var Cell=Cells(Nearest.Solver);
        var Largest=LogicalScalar.FromInt64(Grid.Columns+Grid.Rows);
        var Radius=Source.Radius/Cell;
        if(Radius>Largest){ Radius=Largest; }
        var Half=LogicalScalar.FromRatio(1,2);
        var First=Nearest.Sources.Count;
        if(Radius>LogicalScalar.Zero){
            var (Left,Right)=Reach(Column,Grid.Columns);
            var (Back,Front)=Reach(Row,Grid.Rows);
            for(var Along=Back;Along<=Front;Along++){
                for(var Across=Left;Across<=Right;Across++){
                    var R=LogicalScalar.FromInt64(Across)+Half-Column;
                    var F=LogicalScalar.FromInt64(Along)+Half-Row;
                    if(R*R+F*F<=Radius*Radius){ Nearest.Sources.Add((Across,Along,default)); }
                }
            }
        }
        // 中心が入るマスが無いほど小さければ、真下の 1 マスに入れる。
        if(Nearest.Sources.Count==First){ Nearest.Sources.Add((Whole(Column),Whole(Row),default)); }
        var Count=Nearest.Sources.Count-First;
        if(!TryNarrow(Source.Rate/(Cell*Cell*LogicalScalar.FromInt64((long)Grid.TickRate*Count)),out var Amount)){ return; }
        for(var Index=First;Index<Nearest.Sources.Count;Index++){ Nearest.Sources[Index]=Nearest.Sources[Index] with{ Amount=Amount }; }
        (int From,int To)Reach(LogicalScalar Middle,int Size){
            var From=0;
            if(Middle>Radius){ From=Whole(Middle-Radius); }
            return (From,Math.Min(Whole(Middle+Radius),Size-1));
        }
    }
    /// <summary>0 以上の値の、小数を切り捨てた数。</summary>
    private static int Whole(LogicalScalar Value){
        Value.TryToScaledInt64(32,out var Bits);
        return (int)(Bits>>32);
    }
    internal void Step(Entity Entity,ref WaterFlowState State,PhysicsDomainRuntime Domain,Waters Waters,ulong Tick){
        if(!this.Flows.TryGetValue(Entity,out var Flow)||!Flow.Seen){ return; }
        var Solver=Flow.Solver;
        // 先に全部を足してから吸う。どの順番に集めても、同じ水が残る。
        foreach(var (Column,Row,Amount) in Flow.Sources){
            if(Amount.Raw.Value>0){ Solver.Add(Column,Row,Amount); }
        }
        foreach(var (Column,Row,Amount) in Flow.Sources){
            if(Amount.Raw.Value<0){ Solver.Add(Column,Row,Amount); }
        }
        Solver.Tick();
        Store(Solver,ref State);
        (Flow.Picture.PreviousValues,Flow.Picture.DepthValues)=(Flow.Picture.DepthValues,Flow.Picture.PreviousValues);
        Copy(Flow,Tick);
        Flow.Changed|=Solver.ActiveBlocks>0;
        Waters.Add(Flow);
        if(Solver.Overflowed){ this.Report(Entity,PhysicsFaultType.NumericOverflow,Domain); }
    }
    /// <summary>正本を、読むための float の写しに直す。</summary>
    private static void Copy(Flow Flow,ulong Tick){
        var Solver=Flow.Solver;
        var Grid=Solver.Grid;
        var Picture=Flow.Picture;
        var Count=Grid.Columns*Grid.Rows;
        if(Picture.DepthValues.Length!=Count||Picture.PreviousValues.Length!=Count){
            Picture.BedValues=new float[Count];
            Picture.DepthValues=new float[Count];
            Picture.PreviousValues=new float[Count];
            Picture.SpeedRValues=new float[Count];
            Picture.SpeedFValues=new float[Count];
        }
        Picture.Columns=Grid.Columns;
        Picture.Rows=Grid.Rows;
        Picture.CellSize=Single(Grid.CellSize.Raw.Value);
        Picture.Centre=new(Flow.Place.M41,Flow.Place.M42,Flow.Place.M43);
        Picture.Tick=Tick;
        var (Depth,SpeedR,SpeedF)=(Solver.Depth,Solver.SpeedR,Solver.SpeedF);
        var (Lowest,Highest)=(long.MaxValue,long.MinValue);
        for(var Row=0;Row<Grid.Rows;Row++){
            var From=Solver.Index(0,Row);
            var To=Row*Grid.Columns;
            for(var Column=0;Column<Grid.Columns;Column++){
                var Bed=Solver.Bed(Column,Row).Raw.Value;
                var Deep=Solver.Height(From+Column).Raw.Value;
                if(Depth[From+Column].Raw.Value>Shallow){ (Lowest,Highest)=(Math.Min(Lowest,Bed),Math.Max(Highest,Bed+Deep)); }
                Picture.BedValues[To+Column]=Single(Bed);
                Picture.DepthValues[To+Column]=Single(Deep);
                Picture.SpeedRValues[To+Column]=Single((SpeedR[From+Column].Raw.Value+SpeedR[From+Column+1].Raw.Value)/2);
                Picture.SpeedFValues[To+Column]=Single((SpeedF[From+Column].Raw.Value+SpeedF[From+Column+Solver.Stride].Raw.Value)/2);
            }
        }
        (Flow.Lowest,Flow.Highest)=(Of(Lowest),Of(Highest));
        static float Single(long Value)=>Value/4294967296f;
    }
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(PhysicsSyncBegin))]
[RunsBefore(typeof(PhysicsStep))]
internal struct WaterFlowBegin:IWorldSystem {
    public void Update(WaterFlows Flows,Waters Waters,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime){ return; }
        Waters.Begin();
        Flows.TickRate=State.FixedTickRate;
        Flows.Begin();
    }
}
/// <summary>置き方、地形の底、保存した水を、計算へ渡す。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(WaterFlowBegin))]
[RunsAfter(typeof(PhysicsBodySync))]
[RunsAfter(typeof(StaticMeshColliderSync))]
[RunsBefore(typeof(PhysicsStep))]
internal struct WaterFlowPlace:ISystem {
    public void Update(Entity Entity,in Transform Transform,in WaterFlow Water,ref WaterFlowState Saved,WaterFlows Flows,TerrainGround Ground,IPhysicsHost Host,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime||Transform.Frame!=Host.Physics.Frame||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var Placed)!=FixedTransformResolveStatus.Success){ return; }
        Flows.Place(Entity,in Water,ref Saved,in Placed,Ground,Host.Physics.Active,PhysicsDomainRuntime.ResolveStableId(Entity,State.World));
    }
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(WaterFlowPlace))]
[RunsBefore(typeof(PhysicsStep))]
internal struct WaterSourceCollect:ISystem {
    public void Update(Entity Entity,in Transform Transform,in WaterSource Source,WaterFlows Flows,IPhysicsHost Host,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime||Transform.Frame!=Host.Physics.Frame||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var Placed)!=FixedTransformResolveStatus.Success){ return; }
        Flows.AddSource(new(Placed.M41,Placed.M42,Placed.M43),in Source);
    }
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(WaterSourceCollect))]
[RunsBefore(typeof(PhysicsStep))]
internal struct WaterFlowStep:ISystem {
    public void Update(Entity Entity,in WaterFlow Water,ref WaterFlowState Saved,WaterFlows Flows,Waters Waters,IPhysicsHost Host,ref State State){
        if(State.ExecutionMode==EngineExecutionMode.Runtime){ Flows.Step(Entity,ref Saved,Host.Physics.Active,Waters,State.FixedTick); }
    }
}
/// <summary>水面の形。点はマスの角に置く。乾いた所の点は地面の下へ沈め、水際は地面との交わりで決まる。</summary>
internal sealed class WaterFlowSheet {
    /// <summary>これより浅い水（m）は描かない。</summary>
    private const float Thin=0.0015f;
    /// <summary>乾いた所の点を、地面からこれだけ下げる（m）。</summary>
    private const float Sink=0.05f;
    private readonly Vector3[]Points;
    internal readonly int Columns;
    internal readonly int Rows;
    internal readonly DynamicSheet Sheet;
    internal WaterFlowSheet(WaterFlowPicture Picture,float Alpha){
        this.Columns=Picture.Columns;
        this.Rows=Picture.Rows;
        this.Points=new Vector3[(this.Columns+1)*(this.Rows+1)];
        Place(Picture,Alpha,this.Points);
        this.Sheet=new(this.Columns+1,this.Rows+1,this.Points);
    }
    internal void Update(WaterFlowPicture Picture,float Alpha){
        Place(Picture,Alpha,this.Points);
        this.Sheet.Write(this.Points);
    }
    /// <param name="Alpha">前のティック（0）と今のティック（1）の間のどこを描くか。</param>
    internal static void Place(WaterFlowPicture Picture,float Alpha,Span<Vector3>Points){
        for(var Row=0;Row<=Picture.Rows;Row++){
            for(var Column=0;Column<=Picture.Columns;Column++){
                var Surface=0f;
                var Wet=0;
                var Lowest=float.MaxValue;
                for(var Back=Math.Max(Row-1,0);Back<=Math.Min(Row,Picture.Rows-1);Back++){
                    for(var Left=Math.Max(Column-1,0);Left<=Math.Min(Column,Picture.Columns-1);Left++){
                        var Index=Back*Picture.Columns+Left;
                        var Bed=Picture.BedValues[Index];
                        var Depth=Picture.PreviousValues[Index]+(Picture.DepthValues[Index]-Picture.PreviousValues[Index])*Alpha;
                        Lowest=MathF.Min(Lowest,Bed);
                        if(Depth<=Thin){ continue; }
                        Surface+=Bed+Depth;
                        Wet++;
                    }
                }
                var Height=Lowest-Sink;
                if(Wet>0){ Height=Surface/Wet; }
                Points[Row*(Picture.Columns+1)+Column]=new((Column-Picture.Columns*0.5f)*Picture.CellSize,Height,(Row-Picture.Rows*0.5f)*Picture.CellSize);
            }
        }
    }
}
/// <summary>描いている水面。</summary>
[EngineService]
public sealed class WaterFlowSheets {
    internal readonly Dictionary<Entity,WaterFlowSheet>Sheets=[];
}
[SystemPhase(SystemPhase.Presentation)]
[RunsBefore(typeof(TransformSync))]
internal struct WaterFlowView:ISystem {
    public void Update(Entity Entity,in Transform Transform,in WaterFlow Water,WaterFlows Flows,WaterFlowSheets Views,EngineHost Host,ref State State){
        if(Host.Roster is not{ } Roster||Host.Renderer is not{ } Renderer){ return; }
        if(!Flows.TryRead(Entity,out var Picture)){
            Views.Sheets.Remove(Entity);
            return;
        }
        if(!Views.Sheets.TryGetValue(Entity,out var View)||View.Columns!=Picture.Columns||View.Rows!=Picture.Rows){
            View=new(Picture,State.InterpolationAlpha);
            if(!Roster.SetGeneratedMesh(Entity,in Transform,View.Sheet.Mesh,Host,ref State)){ return; }
            Views.Sheets[Entity]=View;
        }
        View.Update(Picture,State.InterpolationAlpha);
        Roster.SetGeneratedVertices(Entity,View.Sheet.Vertices,Renderer);
    }
}
