using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
using static AIGameEngine.Runtime.Physics.Fixed64Math;
using Fixed64=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q32_32>;
namespace AIGameEngine.Runtime.Windows;
/// <summary>範囲の辺で、水をせき止めるか、外へ流すか。</summary>
public enum WaterFlowEdge:byte{
    /// <name ja="壁" en="Wall" es="Pared" zh="墙" ko="벽"/>
    Wall,
    /// <name ja="開放" en="Open" es="Abierto" zh="开放" ko="개방"/>
    Open,
}
/// <summary>
/// 水が流れる四角い範囲。Entity の場所が範囲の中心で、+U が上。底は、真下か真上にある地形の高さになる。地形が無い所の底は、Entity の高さになる。
/// </summary>
/// <name ja="流れる水" en="Water flow" es="Agua corriente" zh="流动水体" ko="흐르는 물"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,20)]
public struct WaterFlow(){
    /// <summary>範囲の、R 方向と F 方向の大きさ（m）。</summary>
    /// <summary xml:lang="en">Size of the area in the R and F directions (m).</summary>
    /// <summary xml:lang="es">Tamaño de la zona en las direcciones R y F (m).</summary>
    /// <summary xml:lang="zh">区域在 R 方向和 F 方向的大小（米）。</summary>
    /// <summary xml:lang="ko">범위의 R 방향과 F 방향 크기(m).</summary>
    /// <name ja="幅（m）" en="Width (m)" es="Anchura (m)" zh="宽度（米）" ko="너비(m)"/>
    public LogicalScalar Width=LogicalScalar.FromInt64(16);
    /// <name ja="奥行き（m）" en="Length (m)" es="Longitud (m)" zh="长度（米）" ko="길이(m)"/>
    public LogicalScalar Length=LogicalScalar.FromInt64(16);
    /// <summary>マスの大きさ（m）。小さいほど細かく、重い。</summary>
    /// <summary xml:lang="en">Cell size (m). Smaller is finer and heavier.</summary>
    /// <summary xml:lang="es">Tamaño de celda (m). Cuanto menor, más detalle y más coste.</summary>
    /// <summary xml:lang="zh">网格大小（米）。越小越精细，开销越大。</summary>
    /// <summary xml:lang="ko">셀 크기(m). 작을수록 세밀하고 무겁다.</summary>
    /// <name ja="マスの大きさ（m）" en="Cell size (m)" es="Tamaño de celda (m)" zh="网格大小（米）" ko="셀 크기(m)"/>
    public LogicalScalar CellSize=LogicalScalar.FromRatio(1,4);
    /// <summary>想定する一番深い水（m）。これより深くても動くが、流れの速さが頭打ちになる。</summary>
    /// <summary xml:lang="en">Deepest water expected (m). It still works deeper, but the flow speed levels off.</summary>
    /// <summary xml:lang="es">Profundidad máxima prevista (m). Funciona con más, pero la velocidad del flujo se estanca.</summary>
    /// <summary xml:lang="zh">预期的最大水深（米）。更深也能运行，但流速会达到上限。</summary>
    /// <summary xml:lang="ko">예상하는 가장 깊은 수심(m). 더 깊어도 동작하지만 흐름 속도가 한계에 달한다.</summary>
    /// <name ja="想定の最大水深（m）" en="Maximum depth (m)" es="Profundidad máxima (m)" zh="最大水深（米）" ko="최대 수심(m)"/>
    public LogicalScalar MaximumDepth=LogicalScalar.FromInt64(2);
    /// <summary>true なら、始めに <see cref="StartLevel"/> の高さまで水を張る。</summary>
    /// <summary xml:lang="en">If true, water is filled up to the height of <see cref="StartLevel"/> at the start.</summary>
    /// <summary xml:lang="es">Si es true, al inicio se llena de agua hasta la altura de <see cref="StartLevel"/>.</summary>
    /// <summary xml:lang="zh">为 true 时，开始时注水到 <see cref="StartLevel"/> 的高度。</summary>
    /// <summary xml:lang="ko">true이면 시작할 때 <see cref="StartLevel"/> 높이까지 물을 채운다.</summary>
    /// <name ja="始めから水を張る" en="Starts with water" es="Empieza con agua" zh="初始有水" ko="시작 시 물 채움"/>
    public bool StartsWithWater=false;
    /// <summary>始めの水面の高さ（m）。Entity の高さが 0。</summary>
    /// <summary xml:lang="en">Initial water surface height (m). The Entity height is 0.</summary>
    /// <summary xml:lang="es">Altura inicial de la superficie (m). La altura de la Entity es 0.</summary>
    /// <summary xml:lang="zh">初始水面高度（米）。Entity 的高度为 0。</summary>
    /// <summary xml:lang="ko">시작 수면 높이(m). Entity의 높이가 0.</summary>
    /// <name ja="始めの水位（m）" en="Start water level (m)" es="Nivel inicial (m)" zh="初始水位（米）" ko="초기 수위(m)"/>
    public LogicalScalar StartLevel=LogicalScalar.Zero;
    /// <summary>底のざらつき。大きいほど遅く、深く流れる。浅い所ほど強く効く。</summary>
    /// <summary xml:lang="en">Roughness of the bed. Larger flows slower and deeper. Stronger effect in shallow places.</summary>
    /// <summary xml:lang="es">Rugosidad del fondo. Cuanto mayor, fluye más lento y profundo. Afecta más en zonas poco profundas.</summary>
    /// <summary xml:lang="zh">底部粗糙度。越大流动越慢、越深。浅处影响更强。</summary>
    /// <summary xml:lang="ko">바닥의 거칠기. 클수록 느리고 깊게 흐른다. 얕은 곳일수록 강하게 작용한다.</summary>
    /// <name ja="底の摩擦" en="Bed friction" es="Fricción del fondo" zh="底部摩擦" ko="바닥 마찰"/>
    public LogicalScalar Friction=LogicalScalar.FromRatio(1,100);
    /// <summary>水の重さ（kg/m³ を 1000 で割った値）。大きいほど物が浮きやすい。流れ方は変わらない。</summary>
    /// <summary xml:lang="en">Weight of water (kg/m³ divided by 1000). Larger makes objects float more easily. The flow does not change.</summary>
    /// <summary xml:lang="es">Peso del agua (kg/m³ dividido por 1000). Cuanto mayor, más flotan los objetos. El flujo no cambia.</summary>
    /// <summary xml:lang="zh">水的重量（kg/m³ 除以 1000）。越大物体越容易浮起。流动方式不变。</summary>
    /// <summary xml:lang="ko">물의 무게(kg/m³를 1000으로 나눈 값). 클수록 물체가 뜨기 쉽다. 흐름은 달라지지 않는다.</summary>
    /// <name ja="水の密度" en="Density" es="Densidad" zh="密度" ko="밀도"/>
    public LogicalScalar Density=LogicalScalar.One;
    /// <summary>物が水から受ける抵抗（1 秒あたり）。大きいほど、物が早く流れの速さに近づく。</summary>
    /// <summary xml:lang="en">Resistance objects receive from water (per second). Larger makes objects approach the flow speed sooner.</summary>
    /// <summary xml:lang="es">Resistencia que el agua ejerce sobre los objetos (por segundo). Cuanto mayor, antes alcanzan la velocidad del flujo.</summary>
    /// <summary xml:lang="zh">物体受到的水阻力（每秒）。越大物体越快接近流速。</summary>
    /// <summary xml:lang="ko">물체가 물에서 받는 저항(초당). 클수록 빨리 흐름 속도에 가까워진다.</summary>
    /// <name ja="水の抵抗" en="Drag" es="Resistencia" zh="阻力" ko="항력"/>
    public LogicalScalar Drag=LogicalScalar.FromInt64(2);
    /// <summary>この層の物を、底や壁として扱う。床に着いた物の上には水が乗り、床から浮いた物の下には水が通る。選んだ物は、この水には浮かない。</summary>
    /// <summary xml:lang="en">Treats objects in these layers as bed or walls. Water rides on objects resting on the floor and passes under floating ones. Selected objects do not float on this water.</summary>
    /// <summary xml:lang="es">Trata los objetos de estas capas como fondo o paredes. El agua pasa por encima de los apoyados en el suelo y por debajo de los separados de él. Los elegidos no flotan en esta agua.</summary>
    /// <summary xml:lang="zh">将这些层的物体视为底部或墙。水漫过着地的物体上方，从悬空物体下方流过。所选物体不会在此水中漂浮。</summary>
    /// <summary xml:lang="ko">이 레이어의 물체를 바닥이나 벽으로 다룬다. 바닥에 닿은 물체 위로 물이 올라타고, 뜬 물체 아래로는 물이 지난다. 선택한 물체는 이 물에 뜨지 않는다.</summary>
    /// <name ja="せき止めるレイヤー" en="Blocking layers" es="Capas que bloquean" zh="阻挡层" ko="막는 레이어"/>
    public PhysicsLayerMask Blocks;
    /// <summary>この層の物を、浮かせて流す。</summary>
    /// <summary xml:lang="en">Floats and carries objects in these layers.</summary>
    /// <summary xml:lang="es">Hace flotar y arrastra los objetos de estas capas.</summary>
    /// <summary xml:lang="zh">使这些层的物体漂浮并随水流动。</summary>
    /// <summary xml:lang="ko">이 레이어의 물체를 띄워 흘려보낸다.</summary>
    /// <name ja="流す対象レイヤー" en="Affected layers" es="Capas afectadas" zh="作用层" ko="영향 레이어"/>
    public PhysicsLayerMask Affects=PhysicsLayerMask.All;
    /// <summary>-R、+R、-F、+F の辺。</summary>
    /// <summary xml:lang="en">Edges at -R, +R, -F, +F.</summary>
    /// <summary xml:lang="es">Bordes en -R, +R, -F y +F.</summary>
    /// <summary xml:lang="zh">-R、+R、-F、+F 的边。</summary>
    /// <summary xml:lang="ko">-R, +R, -F, +F의 가장자리.</summary>
    /// <name ja="左の辺（-R）" en="Left edge (-R)" es="Borde izquierdo (-R)" zh="左侧边（-R）" ko="왼쪽 가장자리(-R)"/>
    public WaterFlowEdge LeftEdge=WaterFlowEdge.Wall;
    /// <name ja="右の辺（+R）" en="Right edge (+R)" es="Borde derecho (+R)" zh="右侧边（+R）" ko="오른쪽 가장자리(+R)"/>
    public WaterFlowEdge RightEdge=WaterFlowEdge.Wall;
    /// <name ja="後ろの辺（-F）" en="Back edge (-F)" es="Borde trasero (-F)" zh="后侧边（-F）" ko="뒤쪽 가장자리(-F)"/>
    public WaterFlowEdge BackEdge=WaterFlowEdge.Wall;
    /// <name ja="前の辺（+F）" en="Front edge (+F)" es="Borde delantero (+F)" zh="前侧边（+F）" ko="앞쪽 가장자리(+F)"/>
    public WaterFlowEdge FrontEdge=WaterFlowEdge.Wall;
}
/// <summary><see cref="WaterFlow"/> の水の正本。並べ方は計算の都合で決まる。読むときは <see cref="WaterFlows.TryRead"/> を使う。</summary>
[EcsSnapshotSaved]
public struct WaterFlowState:IRuntimeComponent<WaterFlow>{
    public Fixed64[]?Depth;
    public Fixed64[]?SpeedR;
    public Fixed64[]?SpeedF;
}
/// <summary>水を足す所。<see cref="WaterFlow"/> の範囲の中に置く。範囲が上下に重なる所では、高さが一番近い範囲へ入る。</summary>
/// <name ja="水源" en="Water source" es="Fuente de agua" zh="水源" ko="수원"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,21)]
public struct WaterSource(){
    /// <summary>1 秒に足す量（m³）。負なら吸い込む。</summary>
    /// <summary xml:lang="en">Amount added per second (m³). Negative sucks water in.</summary>
    /// <summary xml:lang="es">Cantidad añadida por segundo (m³). Si es negativa, absorbe.</summary>
    /// <summary xml:lang="zh">每秒增加的量（m³）。负值则吸走。</summary>
    /// <summary xml:lang="ko">1초에 더하는 양(m³). 음수면 빨아들인다.</summary>
    /// <name ja="流量（m³/秒）" en="Flow rate (m³/s)" es="Caudal (m³/s)" zh="流量（m³/秒）" ko="유량(m³/초)"/>
    public LogicalScalar Rate=LogicalScalar.FromRatio(1,10);
    /// <summary>水が出る丸い所の半径（m）。</summary>
    /// <summary xml:lang="en">Radius of the circle where water comes out (m).</summary>
    /// <summary xml:lang="es">Radio del círculo por el que sale el agua (m).</summary>
    /// <summary xml:lang="zh">出水圆形区域的半径（米）。</summary>
    /// <summary xml:lang="ko">물이 나오는 둥근 곳의 반지름(m).</summary>
    /// <name ja="半径（m）" en="Radius (m)" es="Radio (m)" zh="半径（米）" ko="반지름(m)"/>
    public LogicalScalar Radius=LogicalScalar.FromRatio(1,2);
}
/// <summary>
/// 1 つの範囲の水を、描画や音のために読む形。マスは R、F の順に並び、番号は <c>行 × <see cref="Columns"/> + 列</c>。
/// 計算の結果を float に直した写しなので、ゲームの判断には使わない。
/// </summary>
public sealed class WaterFlowPicture{
    public int Columns{get;internal set;}
    public int Rows{get;internal set;}
    /// <summary>マスの大きさ（m）。</summary>
    public float CellSize{get;internal set;}
    /// <summary>範囲の中心。底の高さは、ここを 0 とする。</summary>
    public Logical.Vector3 Centre{get;internal set;}
    /// <summary>この値になったティック。</summary>
    public ulong Tick{get;internal set;}
    internal float[]BedValues=[];
    internal float[]DepthValues=[];
    internal float[]PreviousValues=[];
    internal float[]SpeedRValues=[];
    internal float[]SpeedFValues=[];
    /// <summary>せき止める物を真上から見た輪郭。出っ張った形ごとに 1 つ。X は列、Y は行で、上から見て +R から +F へ回る順に並ぶ。</summary>
    internal Vector2[][]Outlines=[];
    /// <summary><see cref="Outlines"/> を作り直した回数。</summary>
    internal int OutlinesVersion;
    /// <summary>水か底が、最後に変わったティック。</summary>
    internal ulong ChangedTick;
    /// <summary>このティックに、水か底が変わった。</summary>
    internal bool Changing=>this.Tick==this.ChangedTick;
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
internal readonly struct WaterFlowReader{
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
        if(AwayR>Reach||AwayR<-Reach||AwayF>Reach||AwayF<-Reach){return false;}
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
        if((ulong)Column>=(ulong)Grid.Columns||(ulong)Row>=(ulong)Grid.Rows){return false;}
        var Here=this.Solver.Index((int)Column,(int)Row);
        var Base=this.Solver.Bed((int)Column,(int)Row).Raw.Value;
        Bed=Level=Of(Base);
        if(this.Solver.Depth[Here].Raw.Value<=WaterFlows.Shallow){return true;}
        var Top=Base+this.Solver.Height(Here).Raw.Value;
        // 流れは、マスの両側の境目の速さの間を補う。
        var (InColumn,InRow)=(Of((uint)Across),Of((uint)Along));
        var SpeedR=Between(this.Solver.SpeedR[Here],this.Solver.SpeedR[Here+1],InColumn);
        var SpeedF=Between(this.Solver.SpeedF[Here],this.Solver.SpeedF[Here+this.Solver.Stride],InRow);
        if(SpeedR.Raw.Value!=0||SpeedF.Raw.Value!=0){(FlowR,FlowF)=(SpeedR*this.AxisR.R+SpeedF*this.AxisF.R,SpeedR*this.AxisR.F+SpeedF*this.AxisF.F);}
        // 水面は、描く面（WaterFlowSheet）と同じ三角形でできている。三角形の頂点は、マスの中心と、となり合う 2 つの角。
        // 自分のマスとの差だけを足すので、静かな水面は補っても変わらない。
        var (AwayR,AwayF)=(InColumn-OneHalf,InRow-OneHalf);
        var (SideR,SideF)=(SignOf(AwayR),SignOf(AwayF));
        var Rise=default(Fixed64);
        if(Abs(AwayR)>=Abs(AwayF)){
            // 中心から、-R か +R の辺までの三角形。
            var Reach=Abs(AwayR);
            Rise=this.CornerRise((int)Column,(int)Row,SideR,1,Base,Top)*(Reach+AwayF)+this.CornerRise((int)Column,(int)Row,SideR,-1,Base,Top)*(Reach-AwayF);
        }else{
            var Reach=Abs(AwayF);
            Rise=this.CornerRise((int)Column,(int)Row,1,SideF,Base,Top)*(Reach+AwayR)+this.CornerRise((int)Column,(int)Row,-1,SideF,Base,Top)*(Reach-AwayR);
        }
        Level=Max(Of(Top)+Rise,Bed);
        return true;
    }
    /// <summary>マスの角の水面が、マスの中心の水面よりどれだけ高いか。角は、まわりの 4 マスのうち、つながっている水面の平均。</summary>
    private Fixed64 CornerRise(int Column,int Row,int SideR,int SideF,long Base,long Top){
        var (Sum,Count)=(0L,1);
        this.Join(Column+SideR,Row,Base,Top,ref Sum,ref Count);
        this.Join(Column,Row+SideF,Base,Top,ref Sum,ref Count);
        this.Join(Column+SideR,Row+SideF,Base,Top,ref Sum,ref Count);
        return Of(Sum/Count);
    }
    /// <summary>まわりのマスの水面との差を足す。乾いたマスと、段差で分かれた水面とは混ぜない。</summary>
    private void Join(int Column,int Row,long Base,long Top,ref long Sum,ref int Count){
        if((uint)Column>=(uint)this.Solver.Grid.Columns||(uint)Row>=(uint)this.Solver.Grid.Rows){return;}
        var Near=this.Solver.Index(Column,Row);
        if(this.Solver.Depth[Near].Raw.Value<=WaterFlows.Shallow){return;}
        var NearBase=this.Solver.Bed(Column,Row).Raw.Value;
        var NearTop=NearBase+this.Solver.Height(Near).Raw.Value;
        if(Math.Max(NearBase,Base)>=Math.Min(NearTop,Top)){return;}
        Sum+=NearTop-Top;
        Count++;
    }
    private static int SignOf(Fixed64 Value){
        if(Value.Raw.Value<0){return -1;}
        return 1;
    }
    private static Fixed64 Between(Fixed64 First,Fixed64 Second,Fixed64 Share)=>First+(Second-First)*Share;
}
/// <summary>流れる水を読む入口。System の引数に <c>WaterFlows Flows</c> と書く。</summary>
[EngineService]
public sealed class WaterFlows{
    /// <summary>1 つの範囲の計算。<see cref="WaterFlowState"/> と置き方から、いつでも作り直せる。</summary>
    internal sealed class Flow{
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
        internal LogicalScalar Density{get;private set;}
        internal LogicalScalar Drag{get;private set;}
        internal Fixed64 LocalDensity{get;private set;}
        internal Fixed64 LocalDrag{get;private set;}
        /// <returns>どちらかが変わったら true。</returns>
        internal bool SetForces(LogicalScalar Density,LogicalScalar Drag){
            if(this.Density==Density&&this.Drag==Drag){return false;}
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
        internal LogicalScalar CellSize{get;private set;}
        internal void SetCellSize()=>this.CellSize=Cells(this.Solver);
        /// <summary>水がある所を囲む箱。水が無ければ false。</summary>
        internal bool TryBounds(out PhysicsAabb Bounds){
            Bounds=default;
            if(this.Highest<this.Lowest){return false;}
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
                if(Value<LogicalScalar.Zero){return -Value;}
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
            if(Away.R>Reach||Away.R<-Reach||Away.F>Reach||Away.F<-Reach){return false;}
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
            if(!Flow.Seen){(Gone??=[]).Add(Flow.Entity);}
            Flow.Seen=false;
            Flow.Changed=false;
            Flow.Sources.Clear();
        }
        if(Gone is null){return;}
        foreach(var Entity in Gone){this.Flows.Remove(Entity);}
    }
    internal void Place(Entity Entity,in WaterFlow Water,ref WaterFlowState State,in FixedAffineTransform Place,TerrainGround Ground,PhysicsDomainRuntime Domain,ulong StableId){
        PhysicsFaultType?Failure;
        try{Failure=this.TryPlace(Entity,in Water,ref State,in Place,Ground,Domain,StableId);}catch(OverflowException){Failure=PhysicsFaultType.NumericOverflow;}
        if(Failure is{} Found){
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
        if(Check(in Water,in Place) is{} Wrong){return Wrong;}
        var Known=this.Flows.TryGetValue(Entity,out var Flow);
        Flow??=new(){Entity=Entity};
        if(!TryGrid(in Water,Flow.Solver?.Grid.TickRate??this.TickRate,out var Grid)){return PhysicsFaultType.InvalidShape;}
        var Renewed=!Known||Flow.Solver!.Grid!=Grid;
        if(Renewed){
            Flow.Solver=new(in Grid);
            if(Flow.Solver.Steps>MaximumSteps){return PhysicsFaultType.InvalidShape;}
            Flow.SetCellSize();
        }
        var Solver=Flow.Solver!;
        if(Renewed||Flow.GroundVersion!=Ground.Version||!Same(in Flow.Place,in Place)){
            Flow.Place=Place;
            Flow.GroundVersion=Ground.Version;
            Flow.Changed=true;
            if(!ReadBeds(Flow,Ground)){return PhysicsFaultType.NumericOverflow;}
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
            if(Water.StartsWithWater&&!Fill(Solver,Water.StartLevel)){return PhysicsFaultType.NumericOverflow;}
        }else if(!ReferenceEquals(State.Depth,Solver.Depth)||!ReferenceEquals(State.SpeedR,Solver.SpeedR)||!ReferenceEquals(State.SpeedF,Solver.SpeedF)){
            // 復元したか、ゲームが書き換えた。
            if(!Valid(Solver,in State)){return PhysicsFaultType.NumericOverflow;}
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
    internal int TickRate{private get;set;}
    private static PhysicsFaultType?Check(in WaterFlow Water,in FixedAffineTransform Place){
        // 傾いた範囲と、拡大した範囲では計算しない。
        var Small=LogicalScalar.FromRatio(1,1000);
        bool Near(LogicalScalar Value,LogicalScalar Target)=>Value-Target<Small&&Target-Value<Small;
        if(!Near(Place.M11*Place.M11+Place.M12*Place.M12+Place.M13*Place.M13,LogicalScalar.One)||!Near(Place.M21*Place.M21+Place.M22*Place.M22+Place.M23*Place.M23,LogicalScalar.One)
            ||!Near(Place.M31*Place.M31+Place.M32*Place.M32+Place.M33*Place.M33,LogicalScalar.One)){return PhysicsFaultType.InvalidScale;}
        if(!Near(Place.M22,LogicalScalar.One)){return PhysicsFaultType.InvalidQuaternion;}
        if(Water.Width<=LogicalScalar.Zero||Water.Length<=LogicalScalar.Zero||Water.CellSize<LogicalScalar.FromRatio(1,100)||Water.CellSize>LogicalScalar.FromInt64(100)
            ||Water.MaximumDepth<LogicalScalar.FromRatio(1,100)||Water.MaximumDepth>LogicalScalar.FromInt64(100)||Water.Density<LogicalScalar.Zero||Water.Friction<LogicalScalar.Zero||Water.Friction>LogicalScalar.FromInt64(100)){return PhysicsFaultType.InvalidShape;}
        return null;
    }
    private static bool TryGrid(in WaterFlow Water,int TickRate,out WaterFlowGrid Grid){
        Grid=default;
        if(!TryNarrow(Water.CellSize,out var Cell)||!TryNarrow(Water.MaximumDepth,out var Depth)||!TryNarrow(Water.Friction,out var Friction)
            ||!TryCount(Water.Width/Water.CellSize,out var Columns)||!TryCount(Water.Length/Water.CellSize,out var Rows)||(long)Columns*Rows>MaximumCells){return false;}
        Grid=new(Columns,Rows,Cell,Depth,Friction,TickRate,Water.LeftEdge==WaterFlowEdge.Open,Water.RightEdge==WaterFlowEdge.Open,Water.BackEdge==WaterFlowEdge.Open,Water.FrontEdge==WaterFlowEdge.Open);
        return true;
    }
    /// <summary>一番近いマスの数。2 つより少なければ流れない。</summary>
    private static bool TryCount(LogicalScalar Value,out int Count){
        Count=0;
        if(Value>LogicalScalar.FromInt64(MaximumCells)||!Value.TryToScaledInt64(0,out var Whole)||Whole<2){return false;}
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
                if(Ground.TryFind(Point,out var Height,out _)){Level=Height-Place.M42;}
                if(Level>Highest||Level<-Highest||!TryNarrow(Level,out var Bed)){return false;}
                Flow.Blocks.SetGround(Column,Row,Bed);
            }
        }
        return true;
    }
    /// <summary>範囲の上と下にある、せき止める物を集める。</summary>
    private void ReadBlocks(Flow Flow,PhysicsLayerMask Layers,PhysicsDomainRuntime Domain){
        if(Layers==PhysicsLayerMask.None){return;}
        this.Hits.Clear();
        Domain.World.Overlap(Flow.Bounds(-Tallest,Tallest),Layers,this.Hits);
        foreach(var Hit in this.Hits){
            // 地形の当たりは、動く物の近くにだけ作られる。底は、地形の高さから読んである。
            if(Domain.IsManagedTerrain(Hit.Entity)||!Domain.MutableWorld.TryGetBlocking(Hit.Entity,out var Body)){continue;}
            Flow.Blocks.Add(in Body,Flow.Place.Logical,Flow.Solver.Grid);
        }
    }
    /// <summary>範囲の上と下にある、水を押しのける物を集める。</summary>
    private void ReadLoads(Flow Flow,PhysicsLayerMask Layers,PhysicsDomainRuntime Domain){
        if(Layers==PhysicsLayerMask.None){return;}
        this.Hits.Clear();
        Domain.World.Overlap(Flow.Bounds(-Tallest,Tallest),Layers,this.Hits);
        foreach(var Hit in this.Hits){
            if(Domain.MutableWorld.TryGetWading(Hit.Entity,out var Body)){Flow.Loads.Add(in Body,Flow.Place.Logical,Flow.Solver.Grid);}
        }
    }
    private readonly List<PhysicsOverlapHit>Hits=[];
    /// <summary>範囲の中心から、これより高い所と低い所の物は、水に触れない（m）。</summary>
    private static readonly LogicalScalar Tallest=LogicalScalar.FromInt64(4096);
    private static bool Fill(WaterFlowSolver Solver,LogicalScalar StartLevel){
        if(!TryNarrow(StartLevel,out var Level)){return false;}
        for(var Row=0;Row<Solver.Grid.Rows;Row++){
            for(var Column=0;Column<Solver.Grid.Columns;Column++){
                var Bed=Solver.Bed(Column,Row);
                if(Level.Raw.Value>Bed.Raw.Value){Solver.Add(Column,Row,Level-Bed);}
            }
        }
        return !Solver.Overflowed;
    }
    /// <summary>外から来た値が、計算できる範囲にあるか。</summary>
    private static bool Valid(WaterFlowSolver Solver,in WaterFlowState State){
        foreach(var Depth in State.Depth!){
            if(!Solver.Accepts(Depth)){return false;}
        }
        foreach(var Speed in State.SpeedR!){
            if(!Solver.AcceptsSpeed(Speed)){return false;}
        }
        foreach(var Speed in State.SpeedF!){
            if(!Solver.AcceptsSpeed(Speed)){return false;}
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
            if(!Flow.Seen||!Flow.TryLocate(Place,out var Across,out var Along,out var Rise)){continue;}
            if(Rise<LogicalScalar.Zero){Rise=-Rise;}
            if(Nearest is not null&&(Rise>Distance||Rise==Distance&&Flow.StableId>Nearest.StableId)){continue;}
            (Nearest,Column,Row,Distance)=(Flow,Across,Along,Rise);
        }
        if(Nearest is null||Source.Rate==LogicalScalar.Zero){return;}
        var Grid=Nearest.Solver.Grid;
        var Cell=Cells(Nearest.Solver);
        var Largest=LogicalScalar.FromInt64(Grid.Columns+Grid.Rows);
        var Radius=Source.Radius/Cell;
        if(Radius>Largest){Radius=Largest;}
        var Half=LogicalScalar.FromRatio(1,2);
        var First=Nearest.Sources.Count;
        if(Radius>LogicalScalar.Zero){
            var (Left,Right)=Reach(Column,Grid.Columns);
            var (Back,Front)=Reach(Row,Grid.Rows);
            for(var Along=Back;Along<=Front;Along++){
                for(var Across=Left;Across<=Right;Across++){
                    var R=LogicalScalar.FromInt64(Across)+Half-Column;
                    var F=LogicalScalar.FromInt64(Along)+Half-Row;
                    if(R*R+F*F<=Radius*Radius){Nearest.Sources.Add((Across,Along,default));}
                }
            }
        }
        // 中心が入るマスが無いほど小さければ、真下の 1 マスに入れる。
        if(Nearest.Sources.Count==First){Nearest.Sources.Add((Whole(Column),Whole(Row),default));}
        var Count=Nearest.Sources.Count-First;
        if(!TryNarrow(Source.Rate/(Cell*Cell*LogicalScalar.FromInt64((long)Grid.TickRate*Count)),out var Amount)){return;}
        for(var Index=First;Index<Nearest.Sources.Count;Index++){Nearest.Sources[Index]=Nearest.Sources[Index] with{Amount=Amount};}
        (int From,int To)Reach(LogicalScalar Middle,int Size){
            var From=0;
            if(Middle>Radius){From=Whole(Middle-Radius);}
            return (From,Math.Min(Whole(Middle+Radius),Size-1));
        }
    }
    /// <summary>0 以上の値の、小数を切り捨てた数。</summary>
    private static int Whole(LogicalScalar Value){
        Value.TryToScaledInt64(32,out var Bits);
        return (int)(Bits>>32);
    }
    internal void Step(Entity Entity,ref WaterFlowState State,PhysicsDomainRuntime Domain,Waters Waters,ulong Tick){
        if(!this.Flows.TryGetValue(Entity,out var Flow)||!Flow.Seen){return;}
        var Solver=Flow.Solver;
        // 先に全部を足してから吸う。どの順番に集めても、同じ水が残る。
        foreach(var (Column,Row,Amount) in Flow.Sources){
            if(Amount.Raw.Value>0){Solver.Add(Column,Row,Amount);}
        }
        foreach(var (Column,Row,Amount) in Flow.Sources){
            if(Amount.Raw.Value<0){Solver.Add(Column,Row,Amount);}
        }
        Solver.Tick();
        Store(Solver,ref State);
        (Flow.Picture.PreviousValues,Flow.Picture.DepthValues)=(Flow.Picture.DepthValues,Flow.Picture.PreviousValues);
        Copy(Flow,Tick);
        Flow.Changed|=Solver.ActiveBlocks>0;
        if(Flow.Changed){Flow.Picture.ChangedTick=Tick;}
        Waters.Add(Flow);
        if(Solver.Overflowed){this.Report(Entity,PhysicsFaultType.NumericOverflow,Domain);}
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
        if(Picture.OutlinesVersion!=Flow.Blocks.Version){
            Picture.OutlinesVersion=Flow.Blocks.Version;
            Picture.Outlines=[..Flow.Blocks.Corners.Select(static Corners=>WaterOutline.Around([..Corners.Select(static Corner=>new Vector2(Single(Corner.R.Raw.Value),Single(Corner.F.Raw.Value)))]))];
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
                if(Depth[From+Column].Raw.Value>Shallow){(Lowest,Highest)=(Math.Min(Lowest,Bed),Math.Max(Highest,Bed+Deep));}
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
public struct WaterFlowBegin:IWorldSystem{
    public void Update(WaterFlows Flows,Waters Waters,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime){return;}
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
public struct WaterFlowPlace:ISystem{
    public void Update(Entity Entity,in Transform Transform,in WaterFlow Water,ref WaterFlowState Saved,WaterFlows Flows,TerrainGround Ground,IPhysicsHost Host,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime||Transform.Frame!=Host.Physics.Frame||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var Placed)!=FixedTransformResolveStatus.Success){return;}
        Flows.Place(Entity,in Water,ref Saved,in Placed,Ground,Host.Physics.Active,PhysicsDomainRuntime.ResolveStableId(Entity,State.World));
    }
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(WaterFlowPlace))]
[RunsBefore(typeof(PhysicsStep))]
public struct WaterSourceCollect:ISystem{
    public void Update(Entity Entity,in Transform Transform,in WaterSource Source,WaterFlows Flows,IPhysicsHost Host,ref State State){
        if(State.ExecutionMode!=EngineExecutionMode.Runtime||Transform.Frame!=Host.Physics.Frame||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var Placed)!=FixedTransformResolveStatus.Success){return;}
        Flows.AddSource(new(Placed.M41,Placed.M42,Placed.M43),in Source);
    }
}
[SystemPhase(SystemPhase.PhysicsSimulation)]
[RunsAfter(typeof(WaterSourceCollect))]
[RunsBefore(typeof(PhysicsStep))]
public struct WaterFlowStep:ISystem{
    public void Update(Entity Entity,in WaterFlow Water,ref WaterFlowState Saved,WaterFlows Flows,Waters Waters,IPhysicsHost Host,ref State State){
        if(State.ExecutionMode==EngineExecutionMode.Runtime){Flows.Step(Entity,ref Saved,Host.Physics.Active,Waters,State.FixedTick);}
    }
}
