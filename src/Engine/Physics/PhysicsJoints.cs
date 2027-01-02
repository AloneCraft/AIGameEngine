using AIGameEngine.Contracts;
using AIGameEngine.Entities;

namespace AIGameEngine.Runtime.Physics;

public enum JointType:byte{
    /// <summary>軸のまわりにだけ回る（扉、車輪）。</summary>
    /// <name ja="ヒンジ" en="Hinge" es="Bisagra" zh="铰链" ko="힌지"/>
    Hinge,
    /// <summary>1 点でつながり、どの向きにも回る（鎖、肩）。</summary>
    /// <name ja="ボールジョイント" en="Ball" es="Rótula" zh="球窝" ko="볼"/>
    Ball,
    /// <summary>まったく動かない。力で外れるようにもできる。</summary>
    /// <name ja="固定" en="Fixed" es="Fija" zh="固定" ko="고정"/>
    Fixed,
    /// <summary>軸に沿ってだけ動く（引き出し、昇降機）。</summary>
    /// <name ja="スライダー" en="Slider" es="Deslizador" zh="滑动" ko="슬라이더"/>
    Slider,
    /// <summary>2 点の間の距離だけを決める（縄、棒、ばね）。</summary>
    /// <name ja="距離" en="Distance" es="Distancia" zh="距离" ko="거리"/>
    Distance,
}

/// <summary>
/// 2 つの剛体をつなぐ関節。関節の Entity を置いた場所がつなぐ点になり、その +U が軸になる。つなぐ位置は、両方の剛体がそろった最初の
/// ティックに決まる。距離の関節では、2 つ目の点は相手の剛体の <see cref="JointSocket"/> の場所になる（<see cref="SharedPoint"/> なら関節の場所）。
/// </summary>
/// <name ja="関節" en="Joint" es="Articulación" zh="关节" ko="조인트"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,26)]
public struct Joint(){
    /// <name ja="種類" en="Type" es="Tipo" zh="类型" ko="유형"/>
    public JointType Type=JointType.Hinge;
    /// <summary>1 つ目の剛体の <see cref="JointSocket"/> の名前。空なら、この Entity 自身か、いちばん近い親の剛体。</summary>
    /// <summary xml:lang="en">Name of the <see cref="JointSocket"/> of the first body. Empty means this Entity itself or the nearest parent body.</summary>
    /// <summary xml:lang="es">Nombre del <see cref="JointSocket"/> del primer cuerpo. Vacío = esta Entity o el cuerpo padre más cercano.</summary>
    /// <summary xml:lang="zh">第一个刚体的 <see cref="JointSocket"/> 名称。为空则为此 Entity 自身或最近的父级刚体。</summary>
    /// <summary xml:lang="ko">첫 번째 바디의 <see cref="JointSocket"/> 이름. 비우면 이 Entity 자신 또는 가장 가까운 부모 바디.</summary>
    /// <name ja="1 つ目の剛体" en="First body" es="Primer cuerpo" zh="第一刚体" ko="첫 번째 바디"/>
    public string First="";
    /// <summary>2 つ目の剛体の名前。同じ名前が複数あるときは、関節にいちばん近い物を選ぶ。空なら世界に固定する。</summary>
    /// <summary xml:lang="en">Name of the second body. With duplicate names, the one nearest the joint is chosen. Empty fixes to the world.</summary>
    /// <summary xml:lang="es">Nombre del segundo cuerpo. Si hay nombres repetidos, se elige el más cercano a la articulación. Vacío fija al mundo.</summary>
    /// <summary xml:lang="zh">第二个刚体的名称。同名多个时选离关节最近的。为空则固定到世界。</summary>
    /// <summary xml:lang="ko">두 번째 바디의 이름. 같은 이름이 여럿이면 조인트에 가장 가까운 것을 고릅니다. 비우면 월드에 고정합니다.</summary>
    /// <name ja="2 つ目の剛体" en="Second body" es="Segundo cuerpo" zh="第二刚体" ko="두 번째 바디"/>
    public string Second="";
    /// <summary>距離の関節で、2 つ目の点も、相手の <see cref="JointSocket"/> の場所でなく関節の場所にするか。伸び縮みする 1 点のつなぎになる。</summary>
    /// <summary xml:lang="en">For distance joints, whether the second point is also the joint location instead of the other <see cref="JointSocket"/>. Gives a stretchy single-point connection.</summary>
    /// <summary xml:lang="es">En articulaciones de distancia, si el segundo punto también es el lugar de la articulación y no el del <see cref="JointSocket"/> opuesto. Resulta una unión elástica de un punto.</summary>
    /// <summary xml:lang="zh">距离关节中，第二个点是否也用关节位置，而非对方 <see cref="JointSocket"/> 的位置。成为可伸缩的单点连接。</summary>
    /// <summary xml:lang="ko">거리 조인트에서 두 번째 점도 상대 <see cref="JointSocket"/> 위치가 아닌 조인트 위치로 할지 여부. 늘어나는 한 점 연결이 됩니다.</summary>
    /// <name ja="点を共有" en="Shared point" es="Punto compartido" zh="共享连接点" ko="연결점 공유"/>
    public bool SharedPoint;
    /// <summary>つないだ 2 つの剛体どうしもぶつかるか。</summary>
    /// <summary xml:lang="en">Whether the two connected bodies also collide with each other.</summary>
    /// <summary xml:lang="es">Si los dos cuerpos unidos también chocan entre sí.</summary>
    /// <summary xml:lang="zh">连接的两个刚体之间是否也发生碰撞。</summary>
    /// <summary xml:lang="ko">연결한 두 바디끼리도 충돌할지 여부.</summary>
    /// <name ja="つないだ物同士の衝突" en="Collide connected" es="Colisión entre unidos" zh="连接体间碰撞" ko="연결된 바디 충돌"/>
    public bool CollideConnected;
    /// <summary>動ける範囲を区切るか。角度は蝶番と球のひねり、長さは直動と距離で使う。</summary>
    /// <summary xml:lang="en">Whether to limit the range of motion. Angles are used by hinge and ball twist, lengths by slider and distance.</summary>
    /// <summary xml:lang="es">Si se limita el rango de movimiento. Los ángulos se usan en bisagra y torsión de rótula; las longitudes en corredera y distancia.</summary>
    /// <summary xml:lang="zh">是否限制可动范围。角度用于铰链和球关节扭转，长度用于滑动和距离关节。</summary>
    /// <summary xml:lang="ko">움직임 범위를 제한할지 여부. 각도는 힌지와 볼의 비틀림, 길이는 슬라이더와 거리에 씁니다.</summary>
    /// <name ja="範囲を制限" en="Limited" es="Limitado" zh="启用限制" ko="제한 사용"/>
    public bool Limited;
    /// <name ja="最小の角度" en="Minimum angle" es="Ángulo mínimo" zh="最小角度" ko="최소 각도"/>
    [Angle(AngleUnit.Radians)]public LogicalScalar MinimumAngle;
    /// <name ja="最大の角度" en="Maximum angle" es="Ángulo máximo" zh="最大角度" ko="최대 각도"/>
    [Angle(AngleUnit.Radians)]public LogicalScalar MaximumAngle;
    /// <name ja="最小の長さ" en="Minimum distance" es="Distancia mínima" zh="最小距离" ko="최소 거리"/>
    public LogicalScalar MinimumDistance;
    /// <name ja="最大の長さ" en="Maximum distance" es="Distancia máxima" zh="最大距离" ko="최대 거리"/>
    public LogicalScalar MaximumDistance;
    /// <summary>球の関節で、軸どうしが開ける角度。0 なら区切らない。</summary>
    /// <summary xml:lang="en">For ball joints, the angle the axes may open. 0 means no limit.</summary>
    /// <summary xml:lang="es">En rótulas, el ángulo que pueden abrirse los ejes. 0 = sin límite.</summary>
    /// <summary xml:lang="zh">球关节中两轴可张开的角度。0 表示不限制。</summary>
    /// <summary xml:lang="ko">볼 조인트에서 축끼리 벌어질 수 있는 각도. 0이면 제한 없음.</summary>
    /// <name ja="振れ角の上限" en="Swing limit" es="Límite de oscilación" zh="摆动限制" ko="스윙 제한"/>
    [Angle(AngleUnit.Radians)]public LogicalScalar SwingLimit;
    /// <summary>モーターが出せる力の上限（蝶番は N·m、直動は N）。0 ならモーターは無い。</summary>
    /// <summary xml:lang="en">Upper limit of motor force (hinge: N·m, slider: N). 0 means no motor.</summary>
    /// <summary xml:lang="es">Fuerza máxima del motor (bisagra: N·m, corredera: N). 0 = sin motor.</summary>
    /// <summary xml:lang="zh">电机可输出力的上限（铰链 N·m，滑动 N）。0 表示没有电机。</summary>
    /// <summary xml:lang="ko">모터가 낼 수 있는 힘의 상한(힌지 N·m, 슬라이더 N). 0이면 모터 없음.</summary>
    /// <name ja="モーターの最大の力" en="Motor max force" es="Fuerza máxima del motor" zh="电机最大力" ko="모터 최대 힘"/>
    public LogicalScalar MotorForce;
    /// <summary>蝶番のモーターが目指す速さ（毎秒の角度）。</summary>
    /// <summary xml:lang="en">Target speed of the hinge motor (angle per second).</summary>
    /// <summary xml:lang="es">Velocidad objetivo del motor de bisagra (ángulo por segundo).</summary>
    /// <summary xml:lang="zh">铰链电机的目标速度（每秒角度）。</summary>
    /// <summary xml:lang="ko">힌지 모터의 목표 속도(초당 각도).</summary>
    /// <name ja="モーターの回る速さ" en="Motor turn rate" es="Velocidad de giro del motor" zh="电机转速" ko="모터 회전 속도"/>
    [Angle(AngleUnit.Radians)]public LogicalScalar MotorTurnRate;
    /// <summary>直動のモーターが目指す速さ（m/s）。</summary>
    /// <summary xml:lang="en">Target speed of the slider motor (m/s).</summary>
    /// <summary xml:lang="es">Velocidad objetivo del motor de corredera (m/s).</summary>
    /// <summary xml:lang="zh">滑动电机的目标速度（m/s）。</summary>
    /// <summary xml:lang="ko">슬라이더 모터의 목표 속도(m/s).</summary>
    /// <name ja="モーターの速さ" en="Motor speed" es="Velocidad del motor" zh="电机速度" ko="모터 속도"/>
    public LogicalScalar MotorSpeed;
    /// <summary>ばねの強さ（蝶番と球は N·m/rad、直動と距離は N/m）。0 ならばねは無い。</summary>
    /// <summary xml:lang="en">Spring strength (hinge and ball: N·m/rad, slider and distance: N/m). 0 means no spring.</summary>
    /// <summary xml:lang="es">Rigidez del muelle (bisagra y rótula: N·m/rad; corredera y distancia: N/m). 0 = sin muelle.</summary>
    /// <summary xml:lang="zh">弹簧强度（铰链和球 N·m/rad，滑动和距离 N/m）。0 表示没有弹簧。</summary>
    /// <summary xml:lang="ko">스프링 세기(힌지와 볼 N·m/rad, 슬라이더와 거리 N/m). 0이면 스프링 없음.</summary>
    /// <name ja="ばねの強さ" en="Stiffness" es="Rigidez" zh="刚度" ko="강성"/>
    public LogicalScalar Stiffness;
    /// <summary>ばねの揺れを止める強さ。</summary>
    /// <summary xml:lang="en">Strength that stops the spring oscillation.</summary>
    /// <summary xml:lang="es">Fuerza que frena la oscilación del muelle.</summary>
    /// <summary xml:lang="zh">抑制弹簧振动的强度。</summary>
    /// <summary xml:lang="ko">스프링의 진동을 멈추는 세기.</summary>
    /// <name ja="ばねの減衰" en="Damping" es="Amortiguación" zh="阻尼" ko="감쇠"/>
    public LogicalScalar Damping;
    /// <name ja="自然な角度" en="Rest angle" es="Ángulo de reposo" zh="静止角度" ko="휴지 각도"/>
    [Angle(AngleUnit.Radians)]public LogicalScalar RestAngle;
    /// <name ja="自然な長さ" en="Rest distance" es="Distancia de reposo" zh="静止长度" ko="휴지 길이"/>
    public LogicalScalar RestDistance;
    /// <summary>この力（N）を超えると外れる。0 なら外れない。</summary>
    /// <summary xml:lang="en">Breaks when this force (N) is exceeded. 0 never breaks.</summary>
    /// <summary xml:lang="es">Se rompe al superar esta fuerza (N). 0 no se rompe.</summary>
    /// <summary xml:lang="zh">超过此力（N）时脱开。0 则不脱开。</summary>
    /// <summary xml:lang="ko">이 힘(N)을 넘으면 분리됩니다. 0이면 분리되지 않습니다.</summary>
    /// <name ja="外れる力" en="Break force" es="Fuerza de rotura" zh="断裂力" ko="파괴 힘"/>
    public LogicalScalar BreakForce;
    /// <summary>この回す力（N·m）を超えると外れる。0 なら外れない。</summary>
    /// <summary xml:lang="en">Breaks when this torque (N·m) is exceeded. 0 never breaks.</summary>
    /// <summary xml:lang="es">Se rompe al superar este par (N·m). 0 no se rompe.</summary>
    /// <summary xml:lang="zh">超过此扭矩（N·m）时脱开。0 则不脱开。</summary>
    /// <summary xml:lang="ko">이 토크(N·m)를 넘으면 분리됩니다. 0이면 분리되지 않습니다.</summary>
    /// <name ja="外れる回す力" en="Break torque" es="Par de rotura" zh="断裂扭矩" ko="파괴 토크"/>
    public LogicalScalar BreakTorque;
}

/// <summary>関節のつなぎ先。剛体か、その子の Entity に付ける。距離の関節は、この Entity の場所につながる。</summary>
/// <name ja="関節のつなぎ先" en="Joint socket" es="Punto de unión de articulación" zh="关节插槽" ko="조인트 소켓"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,27)]
public struct JointSocket(){
    /// <name ja="名前" en="Name" es="Nombre" zh="名称" ko="이름"/>
    public string Name="";
}

/// <summary>関節の実行中の状態。つなぐ位置とためた力を持つので、保存した場面は同じ動きで続く。</summary>
[EcsSnapshotOutsideCells]
public struct JointState:IRuntimeComponent<Joint>{
    public bool Bound;
    /// <summary>力で外れたか、つないだ剛体が消えたか。</summary>
    public bool Broken;
    public Entity First;
    /// <summary>既定値なら世界に固定している。</summary>
    public Entity Second;
    public JointPlacement Placement;
    public Logical.Vector3 PointImpulse;
    public Logical.Vector3 TurnImpulse;
    /// <summary>今の開き。蝶番と球のひねりは角度（ラジアン）、直動と距離は m。</summary>
    public LogicalScalar Position;
    /// <summary>直前のティックに関節が支えた力（N）と回す力（N·m）。</summary>
    public LogicalScalar Force;
    public LogicalScalar Torque;
}

/// <summary>それぞれの剛体から見た、つなぐ点と軸の向き。</summary>
public struct JointPlacement{
    public Logical.Vector3 FirstPoint;
    public LogicalQuaternion FirstFrame;
    public Logical.Vector3 SecondPoint;
    public LogicalQuaternion SecondFrame;
}

public readonly record struct PhysicsJointDescription(Entity Entity,ulong StableId,Joint Settings,Entity First,Entity Second,JointPlacement Placement,
    Logical.Vector3 PointImpulse=default,Logical.Vector3 TurnImpulse=default);

public readonly record struct PhysicsJointState(bool Broken,Logical.Vector3 PointImpulse,Logical.Vector3 TurnImpulse,
    LogicalScalar Position,LogicalScalar Force,LogicalScalar Torque);
