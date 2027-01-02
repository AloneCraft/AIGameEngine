using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
namespace AIGameEngine.Navigation;
/// <summary>
/// ナビメッシュを作る領域(UE の NavMeshBoundsVolume に当たる)。シーンのノードに付け、ノードの Transform の位置と拡縮で置く(回転は、領域を含む軸に平行の箱にして使う)。
/// ビルドの Cook(<c>Navigation.Cook</c>)がこのシーンを読み、領域の中の静的な衝突形状から<c>Assets/Navigation/&lt;Id&gt;.cgenav</c>を作る。
/// 同じ<see cref="Id"/>の領域は 1 つのナビメッシュにまとまり、その値(歩く者と格子の大きさ)は同じでなければならない。実行時は、この Component のある Entity が現れると
/// その<see cref="Id"/>のナビメッシュを読む(<see cref="Navigator"/>)。既定値は UE5.8 の TopDown テンプレートの RecastNavMesh の値(<see cref="NavigationDefaults"/>)。
/// </summary>
/// <name ja="ナビメッシュの範囲" en="Nav mesh bounds" es="Límites de malla de navegación" zh="导航网格边界" ko="내비 메시 바운드"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,30)]
public struct NavMeshBounds(){
    /// <summary>ナビメッシュの名前。ファイル名(英数字と <c>-_.</c>)になる。</summary>
    /// <name ja="名前" en="Name" es="Nombre" zh="名称" ko="이름"/>
    /// <summary xml:lang="en">Name of the nav mesh. It becomes the file name (letters, digits and <c>-_.</c>).</summary>
    /// <summary xml:lang="es">Nombre de la malla de navegación. Es el nombre del archivo (letras, dígitos y <c>-_.</c>).</summary>
    /// <summary xml:lang="zh">导航网格的名称。将作为文件名（英文字母、数字和 <c>-_.</c>）。</summary>
    /// <summary xml:lang="ko">내비 메시의 이름. 파일 이름(영문자, 숫자, <c>-_.</c>)이 됩니다.</summary>
    public string Id=NavigationDefaults.Id;
    /// <summary>領域の半分の大きさ(m、拡縮の前)。</summary>
    /// <name ja="半分の大きさ" en="Half extents" es="Semiextensiones" zh="半尺寸" ko="절반 크기"/>
    /// <summary xml:lang="en">Half size of the area (m, before scaling).</summary>
    /// <summary xml:lang="es">Mitad del tamaño de la zona (m, antes de escalar).</summary>
    /// <summary xml:lang="zh">区域的半尺寸（m，缩放前）。</summary>
    /// <summary xml:lang="ko">영역의 절반 크기(m, 스케일 적용 전).</summary>
    public Logical.Vector3 HalfExtents=new(LogicalScalar.FromInt64(10),LogicalScalar.FromInt64(5),LogicalScalar.FromInt64(10));
    /// <summary>歩く者の半径(m)。壁からこれだけ離れた所だけが歩ける。</summary>
    /// <name ja="エージェント半径" en="Agent radius" es="Radio del agente" zh="代理半径" ko="에이전트 반경"/>
    /// <summary xml:lang="en">Radius of the walker (m). Only places at least this far from walls are walkable.</summary>
    /// <summary xml:lang="es">Radio del caminante (m). Solo se puede caminar donde haya al menos esta distancia a las paredes.</summary>
    /// <summary xml:lang="zh">行走者的半径（m）。只有离墙达到此距离的地方才能行走。</summary>
    /// <summary xml:lang="ko">걷는 자의 반경(m). 벽에서 이만큼 떨어진 곳만 걸을 수 있습니다.</summary>
    public LogicalScalar AgentRadius=NavigationDefaults.AgentRadius;
    /// <summary>歩く者の背丈(m)。これより低い所は歩けない。</summary>
    /// <name ja="エージェントの高さ" en="Agent height" es="Altura del agente" zh="代理高度" ko="에이전트 높이"/>
    /// <summary xml:lang="en">Height of the walker (m). Places lower than this are not walkable.</summary>
    /// <summary xml:lang="es">Estatura del caminante (m). No se puede caminar por lugares más bajos.</summary>
    /// <summary xml:lang="zh">行走者的身高（m）。低于此高度的地方无法行走。</summary>
    /// <summary xml:lang="ko">걷는 자의 키(m). 이보다 낮은 곳은 걸을 수 없습니다.</summary>
    public LogicalScalar AgentHeight=NavigationDefaults.AgentHeight;
    /// <summary>登れる段差(m)。</summary>
    /// <name ja="登れる段差" en="Max step height" es="Altura máxima de escalón" zh="最大攀爬高度" ko="최대 오르기 높이"/>
    /// <summary xml:lang="en">Step height that can be climbed (m).</summary>
    /// <summary xml:lang="es">Escalón que se puede subir (m).</summary>
    /// <summary xml:lang="zh">可攀上的台阶高度（m）。</summary>
    /// <summary xml:lang="ko">오를 수 있는 단차(m).</summary>
    public LogicalScalar AgentMaxClimb=NavigationDefaults.AgentMaxClimb;
    /// <summary>歩ける坂の最大の角度。</summary>
    /// <name ja="歩ける最大傾斜" en="Max walkable slope" es="Pendiente máxima" zh="最大可行走坡度" ko="최대 보행 경사"/>
    /// <summary xml:lang="en">Maximum angle of a walkable slope.</summary>
    /// <summary xml:lang="es">Ángulo máximo de una pendiente transitable.</summary>
    /// <summary xml:lang="zh">可行走斜坡的最大角度。</summary>
    /// <summary xml:lang="ko">걸을 수 있는 경사의 최대 각도.</summary>
    [Angle(AngleUnit.Degrees)]
    public LogicalScalar AgentMaxSlopeDegrees=NavigationDefaults.AgentMaxSlopeDegrees;
    /// <summary>格子の目の水平の大きさ(m)。小さいほど細かく、ベイクが重い。</summary>
    /// <name ja="セルの大きさ" en="Cell size" es="Tamaño de celda" zh="单元格尺寸" ko="셀 크기"/>
    /// <summary xml:lang="en">Horizontal size of a grid cell (m). Smaller is finer and slower to bake.</summary>
    /// <summary xml:lang="es">Tamaño horizontal de una celda (m). Cuanto menor, más detalle y más lento el horneado.</summary>
    /// <summary xml:lang="zh">格子单元的水平尺寸（m）。越小越精细，烘焙越慢。</summary>
    /// <summary xml:lang="ko">격자 칸의 수평 크기(m). 작을수록 세밀하고 베이크가 무겁습니다.</summary>
    public LogicalScalar CellSize=NavigationDefaults.CellSize;
    /// <summary>格子の目の高さ(m)。</summary>
    /// <name ja="セルの高さ" en="Cell height" es="Altura de celda" zh="单元格高度" ko="셀 높이"/>
    /// <summary xml:lang="en">Height of a grid cell (m).</summary>
    /// <summary xml:lang="es">Altura de una celda (m).</summary>
    /// <summary xml:lang="zh">格子单元的高度（m）。</summary>
    /// <summary xml:lang="ko">격자 칸의 높이(m).</summary>
    public LogicalScalar CellHeight=NavigationDefaults.CellHeight;
}
/// <summary>領域を読み込んだ結果。<see cref="NavMeshBounds"/>に随伴する。</summary>
public struct NavMeshBoundsRuntime:IRuntimeComponent<NavMeshBounds>{
    /// <summary>読み込みを試みた(成功でも失敗でも)。</summary>
    public bool Attempted;
    /// <summary>ナビメッシュが読まれて、経路探索に使える。</summary>
    public bool Loaded;
    /// <summary>読めなかった理由。ファイルが無い、壊れている、など。成功なら null。</summary>
    public string?Problem;
}
/// <summary>
/// 離れた床どうしをつなぐ近道(UE の NavLinkProxy に当たる)。歩く者は、経路の途中でこの両端をまっすぐ結んで進む。段差から飛び降りる所や、狭い隙間を越える所に置く。
/// 動かす・消す・<see cref="Enabled"/>を変えると、次の tick から経路に効く。すでに歩いている経路は変えない。
/// </summary>
/// <name ja="ナビリンク" en="Nav link" es="Enlace de navegación" zh="导航链接" ko="내비 링크"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,32)]
public struct NavLink(){
    /// <summary>入口と出口。この Entity から見た足の位置(m)。</summary>
    /// <name ja="入口" en="Start point" es="Punto inicial" zh="起点" ko="시작점"/>
    /// <summary xml:lang="en">Entrance and exit. Foot positions seen from this Entity (m).</summary>
    /// <summary xml:lang="es">Entrada y salida. Posiciones de los pies vistas desde esta Entity (m).</summary>
    /// <summary xml:lang="zh">入口和出口。从该 Entity 看的脚部位置（m）。</summary>
    /// <summary xml:lang="ko">입구와 출구. 이 Entity에서 본 발의 위치(m).</summary>
    public Logical.Vector3 From=new(LogicalScalar.FromInt64(-1),LogicalScalar.Zero,LogicalScalar.Zero);
    /// <name ja="出口" en="End point" es="Punto final" zh="终点" ko="끝점"/>
    public Logical.Vector3 To=new(LogicalScalar.FromInt64(1),LogicalScalar.Zero,LogicalScalar.Zero);
    /// <summary>出口から入口へも通れるか。</summary>
    /// <name ja="双方向" en="Both ways" es="Ambos sentidos" zh="双向" ko="양방향"/>
    /// <summary xml:lang="en">Whether it can also be used from the exit to the entrance.</summary>
    /// <summary xml:lang="es">Si también se puede pasar de la salida a la entrada.</summary>
    /// <summary xml:lang="zh">是否也能从出口走向入口。</summary>
    /// <summary xml:lang="ko">출구에서 입구로도 지날 수 있는지 여부.</summary>
    public bool BothWays=true;
    /// <name ja="有効" en="Enabled" es="Activado" zh="启用" ko="활성화"/>
    public bool Enabled=true;
}
/// <summary>
/// ナビメッシュの上を歩く者(ADR-0079/M0106)。<see cref="CharacterMotion"/>と<see cref="MoveIntent"/>を持つ Entity に付ける。
/// <c>MoveIntent.MoveTo</c>の目的地への経路をナビメッシュで探し、経由点を一つずつ<see cref="MoveIntent.Waypoint"/>へ置いて歩かせる。
/// ナビメッシュが読まれていない、または出発点がナビメッシュの外なら、従来どおり目的地へ直線で歩く。
/// </summary>
/// <name ja="ナビエージェント" en="Nav agent" es="Agente de navegación" zh="导航代理" ko="내비 에이전트"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,31)]
public struct NavAgent(){
    /// <summary>途中の経由点に、水平にこの距離(m)まで近づいたら、着いたとみなして次へ進む。</summary>
    /// <name ja="経由点の到達距離" en="Waypoint radius" es="Radio de punto de paso" zh="路径点到达半径" ko="경유점 도달 반경"/>
    /// <summary xml:lang="en">When within this horizontal distance (m) of an intermediate waypoint, it counts as reached and the walker goes on.</summary>
    /// <summary xml:lang="es">Al acercarse en horizontal a esta distancia (m) de un punto intermedio, se da por alcanzado y se pasa al siguiente.</summary>
    /// <summary xml:lang="zh">水平接近中途路径点到此距离（m）时，视为到达并继续前进。</summary>
    /// <summary xml:lang="ko">중간 경유점에 수평으로 이 거리(m)까지 다가가면 도착한 것으로 보고 다음으로 갑니다.</summary>
    public LogicalScalar WaypointRadius=LogicalScalar.FromRatio(3,10);
    /// <summary>経路の線(出発点から次の経由点まで)から水平にこの距離(m)以上離れたら、経路を探し直す。</summary>
    /// <name ja="再探索する離れ幅" en="Replan distance" es="Distancia de replanificación" zh="重新规划距离" ko="경로 재탐색 거리"/>
    /// <summary xml:lang="en">If the walker strays horizontally this far (m) or more from the path line (from the start to the next waypoint), the path is searched again.</summary>
    /// <summary xml:lang="es">Si se aleja en horizontal esta distancia (m) o más de la línea de la ruta (del origen al siguiente punto), se vuelve a buscar la ruta.</summary>
    /// <summary xml:lang="zh">与路径线（从出发点到下一个路径点）的水平距离达到此值（m）以上时，重新查找路径。</summary>
    /// <summary xml:lang="ko">경로 선(출발점에서 다음 경유점까지)에서 수평으로 이 거리(m) 이상 벗어나면 경로를 다시 찾습니다.</summary>
    public LogicalScalar ReplanDistance=LogicalScalar.FromRatio(3,2);
    /// <summary>目的地がこの距離(m)以上動いたら、経路を探し直す。押し続けてカーソルを動かすと目的地が毎 tick わずかに動くので、細かい動きでは探し直さない。</summary>
    /// <name ja="目的地の許容移動" en="Goal move tolerance" es="Tolerancia de destino" zh="目标移动容差" ko="목적지 이동 허용치"/>
    /// <summary xml:lang="en">If the destination moves this far (m) or more, the path is searched again. Holding and moving the cursor shifts the destination slightly every tick, so small moves do not trigger a new search.</summary>
    /// <summary xml:lang="es">Si el destino se mueve esta distancia (m) o más, se vuelve a buscar la ruta. Al mantener pulsado y mover el cursor, el destino cambia un poco en cada tick, así que los movimientos pequeños no la recalculan.</summary>
    /// <summary xml:lang="zh">目的地移动超过此距离（m）时重新查找路径。按住并移动光标时目的地每个 tick 都会略有变化，因此细小移动不会重新查找。</summary>
    /// <summary xml:lang="ko">목적지가 이 거리(m) 이상 움직이면 경로를 다시 찾습니다. 누른 채 커서를 움직이면 목적지가 매 tick 조금씩 바뀌므로, 작은 움직임에는 다시 찾지 않습니다.</summary>
    public LogicalScalar GoalTolerance=LogicalScalar.FromRatio(1,4);
}
/// <summary>歩いている経路。実行時の状態で、スナップショットには入らない(巻き戻したあとは、目的地が残っていれば探し直す)。</summary>
public struct NavAgentState:IRuntimeComponent<NavAgent>{
    /// <summary>今の経路。ナビメッシュが無いか、出発点が外のときは null(直線で歩く)。</summary>
    public NavRoute?Route;
    /// <summary>次に向かう<see cref="NavRoute.Points"/>の番号。</summary>
    public int Next;
    /// <summary>経路を探したときの目的地と出発点。目的地が動いたか、経路から離れたかを判定する。</summary>
    public Logical.Vector3 Goal;
    public Logical.Vector3 Origin;
    /// <summary>目的地に対して経路を探し終えている(結果が null でも)。</summary>
    public bool Planned;
}
