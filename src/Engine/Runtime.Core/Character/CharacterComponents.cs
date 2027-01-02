using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Runtime.Character;
public enum CharacterMotionMode:byte{
    /// <name ja="歩行" en="Walking" es="Caminando" zh="行走" ko="걷기"/>
    Walking,
    /// <name ja="落下" en="Falling" es="Cayendo" zh="下落" ko="낙하"/>
    Falling,
}
/// <summary>
/// UnrealのCharacterMovementComponentに相当するキネマティックなキャラクター移動（ADR-0067）。単位はメートル、秒、度で、Yが上。
/// 既定値はUnrealのThirdPerson Blueprintと同じ。EntityのTransform位置はカプセルの中心を表す。
/// <see cref="CapsuleHalfHeight"/>はUnrealと同じく半球部分を含む。
/// </summary>
/// <name ja="キャラクター移動" en="Character movement" es="Movimiento de personaje" zh="角色移动" ko="캐릭터 이동"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,10)]
public struct CharacterMotion(){
    /// <name ja="カプセル半径" en="Capsule radius" es="Radio de la cápsula" zh="胶囊体半径" ko="캡슐 반경"/>
    public LogicalScalar CapsuleRadius=LogicalScalar.ParseInvariant("0.35");
    /// <name ja="カプセルの半分の高さ" en="Capsule half height" es="Semialtura de la cápsula" zh="胶囊体半高" ko="캡슐 절반 높이"/>
    public LogicalScalar CapsuleHalfHeight=LogicalScalar.ParseInvariant("0.9");
    /// <name ja="最大歩行速度" en="Max walk speed" es="Velocidad máxima al caminar" zh="最大行走速度" ko="최대 걷기 속도"/>
    public LogicalScalar WalkSpeed=LogicalScalar.FromSingle(6f);
    /// <name ja="入力が弱いときの最低速度" en="Min analog walk speed" es="Velocidad analógica mínima" zh="最小模拟行走速度" ko="최소 아날로그 걷기 속도"/>
    public LogicalScalar MinAnalogWalkSpeed=LogicalScalar.ParseInvariant("0.2");
    /// <name ja="最大加速度" en="Max acceleration" es="Aceleración máxima" zh="最大加速度" ko="최대 가속"/>
    public LogicalScalar Acceleration=LogicalScalar.FromSingle(15f);
    /// <name ja="制動減速度" en="Braking deceleration" es="Desaceleración de frenado" zh="制动减速度" ko="제동 감속"/>
    public LogicalScalar Braking=LogicalScalar.FromSingle(20f);
    /// <name ja="空中の制動減速度" en="Air braking deceleration" es="Frenado en el aire" zh="空中制动减速度" ko="공중 제동 감속"/>
    public LogicalScalar AirBraking=LogicalScalar.FromSingle(15f);
    /// <summary>UE の <c>FixedPathBrakingDistance</c>(<c>bUseFixedBrakingDistanceForPaths</c>。m)。経路の最後の点へ近づくとき、この距離の手前から減速する。0 ならキャラクターの制動(速さの 2 乗 ÷ 2 × 制動)から計算する(ADR-0078/M0112。TopDown は 2 m)。</summary>
    /// <name ja="経路の固定制動距離" en="Fixed path braking distance" es="Distancia de frenado fija de ruta" zh="路径固定制动距离" ko="경로 고정 제동 거리"/>
    /// <summary xml:lang="en">UE <c>FixedPathBrakingDistance</c> (<c>bUseFixedBrakingDistanceForPaths</c>; m). When nearing the last point of a path, slows down from this distance. 0 computes it from the braking of the character (speed squared ÷ 2 × braking); TopDown uses 2 m.</summary>
    /// <summary xml:lang="es"><c>FixedPathBrakingDistance</c> de UE (<c>bUseFixedBrakingDistanceForPaths</c>; m). Al acercarse al último punto de la ruta, frena desde esta distancia. Con 0 se calcula a partir del frenado del personaje (velocidad al cuadrado ÷ 2 × frenado); TopDown usa 2 m.</summary>
    /// <summary xml:lang="zh">UE 的 <c>FixedPathBrakingDistance</c>（<c>bUseFixedBrakingDistanceForPaths</c>，单位 m）。接近路径最后一点时，从该距离处开始减速。为 0 时根据角色的制动计算（速度的平方 ÷ 2 × 制动），TopDown 为 2 m。</summary>
    /// <summary xml:lang="ko">UE의 <c>FixedPathBrakingDistance</c>(<c>bUseFixedBrakingDistanceForPaths</c>, m). 경로의 마지막 점에 다가갈 때 이 거리 앞에서부터 감속합니다. 0이면 캐릭터의 제동(속도의 제곱 ÷ 2 × 제동)으로 계산합니다(TopDown은 2 m).</summary>
    public LogicalScalar FixedPathBrakingDistance=LogicalScalar.Zero;
    /// <name ja="地面の摩擦" en="Ground friction" es="Fricción del suelo" zh="地面摩擦力" ko="지면 마찰"/>
    public LogicalScalar GroundFriction=LogicalScalar.FromSingle(8f);
    /// <summary>入力がないブレーキ中の摩擦（Unreal独自のブレーキ摩擦に係数を掛けた値）。</summary>
    /// <name ja="制動摩擦" en="Braking friction" es="Fricción de frenado" zh="制动摩擦力" ko="제동 마찰"/>
    /// <summary xml:lang="en">Friction while braking with no input (the UE-specific braking friction with its factor applied).</summary>
    /// <summary xml:lang="es">Fricción al frenar sin entrada (la fricción de frenado propia de Unreal multiplicada por su factor).</summary>
    /// <summary xml:lang="zh">无输入制动时的摩擦（Unreal 特有的制动摩擦乘以系数后的值）。</summary>
    /// <summary xml:lang="ko">입력 없이 제동할 때의 마찰(Unreal 고유의 제동 마찰에 계수를 곱한 값).</summary>
    public LogicalScalar BrakingFriction=LogicalScalar.Zero;
    /// <name ja="ジャンプ初速" en="Jump velocity" es="Velocidad de salto" zh="跳跃初速度" ko="점프 속도"/>
    public LogicalScalar JumpSpeed=LogicalScalar.FromSingle(5f);
    /// <name ja="空中制御" en="Air control" es="Control en el aire" zh="空中控制" ko="공중 제어"/>
    public LogicalScalar AirControl=LogicalScalar.ParseInvariant("0.35");
    /// <name ja="空中制御の増幅倍率" en="Air control boost" es="Multiplicador de control aéreo" zh="空中控制增益倍率" ko="공중 제어 부스트 배율"/>
    public LogicalScalar AirControlBoostMultiplier=LogicalScalar.FromSingle(2f);
    /// <name ja="空中制御を増幅する速度" en="Air control boost threshold" es="Umbral de refuerzo aéreo" zh="空中控制增益速度阈值" ko="공중 제어 부스트 속도 한계"/>
    public LogicalScalar AirControlBoostVelocityThreshold=LogicalScalar.FromSingle(0.25f);
    /// <name ja="重力の倍率" en="Gravity scale" es="Escala de gravedad" zh="重力缩放" ko="중력 스케일"/>
    public LogicalScalar GravityScale=LogicalScalar.One;
    /// <name ja="段差の高さ" en="Max step height" es="Altura máxima de escalón" zh="最大台阶高度" ko="최대 계단 높이"/>
    public LogicalScalar StepHeight=LogicalScalar.ParseInvariant("0.45");
    /// <name ja="歩ける最大傾斜" en="Walkable floor angle" es="Ángulo de suelo transitable" zh="可行走地面角度" ko="보행 가능 바닥 각도"/>
    [Angle(AngleUnit.Degrees)]
    public LogicalScalar MaxSlopeDegrees=LogicalScalar.ParseInvariant("44.765083");
    /// <name ja="旋回速度" en="Rotation rate" es="Velocidad de rotación" zh="旋转速率" ko="회전 속도"/>
    [Angle(AngleUnit.Degrees)]
    public LogicalScalar TurnRateDegrees=LogicalScalar.FromSingle(500f);
    /// <name ja="移動方向を向く" en="Orient to movement" es="Orientar al movimiento" zh="朝向移动方向" ko="이동 방향으로 회전"/>
    public bool FaceMovement=true;
    /// <summary>地面を歩いて、この距離(m)進むごとに <see cref="Footstep"/> を1回送る。0以下なら送らない。</summary>
    /// <name ja="足音の歩幅" en="Footstep distance" es="Distancia entre pasos" zh="脚步间距" ko="발소리 간격"/>
    /// <summary xml:lang="en">Sends one <see cref="Footstep"/> every time the character walks this distance (m) on the ground. Not sent at 0 or less.</summary>
    /// <summary xml:lang="es">Envía un <see cref="Footstep"/> cada vez que recorre esta distancia (m) caminando por el suelo. Con 0 o menos no se envía.</summary>
    /// <summary xml:lang="zh">在地面行走每经过此距离（m）发送一次 <see cref="Footstep"/>。0 以下则不发送。</summary>
    /// <summary xml:lang="ko">지면을 걸어 이 거리(m)를 갈 때마다 <see cref="Footstep"/>을 한 번 보냅니다. 0 이하이면 보내지 않습니다.</summary>
    public LogicalScalar StepLength=LogicalScalar.ParseInvariant("1.2");
    /// <name ja="衝突する相手" en="Collides with" es="Colisiona con" zh="碰撞对象" ko="충돌 대상"/>
    public PhysicsLayerMask CollidesWith=PhysicsLayerMask.All;
    /// <summary>
    /// UEのbConstrainToPlane（ADR-0078/M0107）。入力、速度、すべての移動を、<see cref="PlaneNormal"/>を法線とする
    /// <see cref="PlaneOrigin"/>を通る平面へ投影するため、キャラクターは平面から出られない。法線は使用時に正規化する。
    /// 法線がゼロの場合（UE TopDownキャラクターの設定。bConstrainToPlaneは有効でPlaneConstraintNormalは未設定）は制約しない。
    /// </summary>
    /// <name ja="平面に拘束" en="Constrain to plane" es="Restringir al plano" zh="约束到平面" ko="평면에 제한"/>
    /// <summary xml:lang="en">UE bConstrainToPlane. Projects input, velocity and all movement onto the plane through <see cref="PlaneOrigin"/> with normal <see cref="PlaneNormal"/>, so the character cannot leave it. The normal is normalized when used. A zero normal (the UE TopDown character setting, with bConstrainToPlane on and PlaneConstraintNormal unset) does not constrain.</summary>
    /// <summary xml:lang="es">bConstrainToPlane de UE. Proyecta la entrada, la velocidad y todo el movimiento sobre el plano que pasa por <see cref="PlaneOrigin"/> con normal <see cref="PlaneNormal"/>, así que el personaje no puede salir de él. La normal se normaliza al usarla. Con una normal cero (ajuste del personaje TopDown de UE, con bConstrainToPlane activo y PlaneConstraintNormal sin definir) no restringe.</summary>
    /// <summary xml:lang="zh">UE 的 bConstrainToPlane。将输入、速度和全部移动投影到经过 <see cref="PlaneOrigin"/>、以 <see cref="PlaneNormal"/> 为法线的平面上，使角色无法离开该平面。法线在使用时归一化。法线为零时（UE TopDown 角色的设置：启用 bConstrainToPlane 但未设置 PlaneConstraintNormal）不做约束。</summary>
    /// <summary xml:lang="ko">UE의 bConstrainToPlane. 입력, 속도, 모든 이동을 <see cref="PlaneNormal"/>을 법선으로 하고 <see cref="PlaneOrigin"/>을 지나는 평면에 투영하므로 캐릭터는 평면을 벗어날 수 없습니다. 법선은 사용할 때 정규화합니다. 법선이 0이면(UE TopDown 캐릭터 설정. bConstrainToPlane은 켜지고 PlaneConstraintNormal은 미설정) 제한하지 않습니다.</summary>
    public bool ConstrainToPlane=false;
    /// <name ja="平面の法線" en="Plane normal" es="Normal del plano" zh="平面法线" ko="평면 법선"/>
    public Logical.Vector3 PlaneNormal=Logical.Vector3.Zero;
    /// <name ja="平面の原点" en="Plane origin" es="Origen del plano" zh="平面原点" ko="평면 원점"/>
    public Logical.Vector3 PlaneOrigin=Logical.Vector3.Zero;
    /// <summary>UEのbSnapToPlaneAtStart。<see cref="ConstrainToPlane"/>が有効なら、最初のティックでキャラクターを平面上へ移動する。</summary>
    /// <name ja="開始時に平面へ移す" en="Snap to plane at start" es="Ajustar al plano al inicio" zh="开始时吸附到平面" ko="시작 시 평면에 스냅"/>
    /// <summary xml:lang="en">UE bSnapToPlaneAtStart. If <see cref="ConstrainToPlane"/> is on, moves the character onto the plane on the first tick.</summary>
    /// <summary xml:lang="es">bSnapToPlaneAtStart de UE. Si <see cref="ConstrainToPlane"/> está activo, mueve el personaje al plano en el primer tick.</summary>
    /// <summary xml:lang="zh">UE 的 bSnapToPlaneAtStart。启用 <see cref="ConstrainToPlane"/> 时，在第一个 Tick 将角色移到平面上。</summary>
    /// <summary xml:lang="ko">UE의 bSnapToPlaneAtStart. <see cref="ConstrainToPlane"/>이 켜져 있으면 첫 틱에 캐릭터를 평면 위로 옮깁니다.</summary>
    public bool SnapToPlaneAtStart=false;
    /// <summary>場所で変わる重力に合わせるか。<see cref="GravitySettings"/> より、この値を優先する。実行中に変えると次のティックから効く。</summary>
    /// <name ja="重力への追従" en="Gravity response" es="Respuesta a la gravedad" zh="重力响应" ko="중력 반응"/>
    /// <summary xml:lang="en">Whether to follow gravity that varies by place. Takes priority over <see cref="GravitySettings"/>. Changes at run time apply from the next tick.</summary>
    /// <summary xml:lang="es">Si se adapta a la gravedad que cambia según el lugar. Tiene prioridad sobre <see cref="GravitySettings"/>. Los cambios en ejecución se aplican desde el tick siguiente.</summary>
    /// <summary xml:lang="zh">是否适应随地点变化的重力。优先于 <see cref="GravitySettings"/>。运行中更改从下一个 Tick 生效。</summary>
    /// <summary xml:lang="ko">장소에 따라 달라지는 중력에 맞출지 여부. <see cref="GravitySettings"/>보다 이 값을 우선합니다. 실행 중에 바꾸면 다음 틱부터 적용됩니다.</summary>
    public GravityResponse GravityResponse=GravityResponse.Local;
    /// <summary>重力の向きが変わったとき、体と視点の「上」が1秒に回る角度。丸い地面を歩くときの小さな変化には遅れない。0以下ならすぐに向く。</summary>
    /// <name ja="上向きの追従速度" en="Up alignment rate" es="Velocidad de alineación vertical" zh="上方向对齐速率" ko="위 방향 정렬 속도"/>
    /// <summary xml:lang="en">Angle per second that the up direction of body and view turns when the gravity direction changes. It does not lag on the small changes of walking on round ground. 0 or less turns immediately.</summary>
    /// <summary xml:lang="es">Ángulo por segundo que gira el «arriba» del cuerpo y de la vista cuando cambia la dirección de la gravedad. No se retrasa con los pequeños cambios al caminar por suelo redondo. Con 0 o menos gira al instante.</summary>
    /// <summary xml:lang="zh">重力方向改变时，身体和视角的“上方”每秒转动的角度。在球形地面行走时的细小变化不会滞后。0 以下则立即转向。</summary>
    /// <summary xml:lang="ko">중력 방향이 바뀌었을 때 몸과 시점의 '위'가 1초에 도는 각도. 둥근 지면을 걸을 때의 작은 변화에는 늦지 않습니다. 0 이하이면 바로 향합니다.</summary>
    [Angle(AngleUnit.Degrees)]
    public LogicalScalar UpTurnRateDegrees=LogicalScalar.FromInt64(360);
}
/// <summary>権威ある移動状態。スナップショットの一部なので、リプレイも決定的に継続する。</summary>
/// <name ja="キャラクターの移動状態" en="Character movement state" es="Estado de movimiento" zh="角色移动状态" ko="캐릭터 이동 상태"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,11)]
public struct CharacterMotionState{
    /// <summary>ワールドの軸で表した速度(m/s)。</summary>
    /// <name ja="速度" en="Velocity" es="Velocidad" zh="速度" ko="속도"/>
    /// <summary xml:lang="en">Velocity along world axes (m/s).</summary>
    /// <summary xml:lang="es">Velocidad expresada en los ejes del mundo (m/s).</summary>
    /// <summary xml:lang="zh">以世界坐标轴表示的速度（m/s）。</summary>
    /// <summary xml:lang="ko">월드 축으로 나타낸 속도(m/s).</summary>
    public Logical.Vector3 Velocity;
    /// <name ja="移動モード" en="Movement mode" es="Modo de movimiento" zh="移动模式" ko="이동 모드"/>
    public CharacterMotionMode Mode;
    /// <summary>今の「上」に直角な面の中の、ワールドの軸で表した単位向き。最初のティックでTransformから初期化するまではゼロ。</summary>
    /// <name ja="向き" en="Facing" es="Orientación" zh="朝向" ko="바라보는 방향"/>
    /// <summary xml:lang="en">Unit direction along world axes, in the plane perpendicular to the current up. Zero until initialized from the Transform on the first tick.</summary>
    /// <summary xml:lang="es">Dirección unitaria en ejes del mundo, dentro del plano perpendicular al «arriba» actual. Es cero hasta que se inicializa desde el Transform en el primer tick.</summary>
    /// <summary xml:lang="zh">与当前“上方”垂直的平面内、以世界坐标轴表示的单位朝向。在第一个 Tick 用 Transform 初始化之前为零。</summary>
    /// <summary xml:lang="ko">현재의 '위'에 직각인 면 안에서 월드 축으로 나타낸 단위 방향. 첫 틱에 Transform으로 초기화하기 전까지는 0.</summary>
    public Logical.Vector3 Facing;
    /// <summary>前回の <see cref="Footstep"/> からの歩行距離(m)。</summary>
    /// <name ja="歩行距離" en="Stride distance" es="Distancia recorrida" zh="步行距离" ko="보행 거리"/>
    /// <summary xml:lang="en">Distance walked since the last <see cref="Footstep"/> (m).</summary>
    /// <summary xml:lang="es">Distancia caminada desde el último <see cref="Footstep"/> (m).</summary>
    /// <summary xml:lang="zh">自上次 <see cref="Footstep"/> 起的步行距离（m）。</summary>
    /// <summary xml:lang="ko">지난 <see cref="Footstep"/> 이후 걸은 거리(m).</summary>
    public LogicalScalar StrideDistance;
    /// <summary>最初のティックが実行済みで、<see cref="CharacterMotion.SnapToPlaneAtStart"/>の処理も完了している。</summary>
    /// <name ja="平面への移動済み" en="Plane snapped" es="Ajustado al plano" zh="已吸附到平面" ko="평면 스냅 완료"/>
    /// <summary xml:lang="en">The first tick has run and <see cref="CharacterMotion.SnapToPlaneAtStart"/> has been processed.</summary>
    /// <summary xml:lang="es">El primer tick ya se ejecutó y <see cref="CharacterMotion.SnapToPlaneAtStart"/> está procesado.</summary>
    /// <summary xml:lang="zh">第一个 Tick 已执行，<see cref="CharacterMotion.SnapToPlaneAtStart"/> 的处理也已完成。</summary>
    /// <summary xml:lang="ko">첫 틱이 실행되었고 <see cref="CharacterMotion.SnapToPlaneAtStart"/>의 처리도 끝났습니다.</summary>
    public bool PlaneSnapped;
    /// <summary>ワールドの+Uを今の「上」へ移す回転。<see cref="CharacterMotion"/> の処理が重力から決める。最初のティックまでは、すべての成分がゼロ。</summary>
    /// <name ja="傾き" en="Tilt" es="Inclinación" zh="倾斜" ko="기울기"/>
    /// <summary xml:lang="en">Rotation that maps world +U to the current up. The <see cref="CharacterMotion"/> processing sets it from gravity. All components are zero until the first tick.</summary>
    /// <summary xml:lang="es">Rotación que lleva el +U del mundo al «arriba» actual. La determina el proceso de <see cref="CharacterMotion"/> a partir de la gravedad. Hasta el primer tick todos los componentes son cero.</summary>
    /// <summary xml:lang="zh">将世界 +U 转到当前“上方”的旋转。由 <see cref="CharacterMotion"/> 的处理根据重力决定。第一个 Tick 之前所有分量均为零。</summary>
    /// <summary xml:lang="ko">월드의 +U를 현재의 '위'로 옮기는 회전. <see cref="CharacterMotion"/> 처리가 중력으로부터 정합니다. 첫 틱까지는 모든 성분이 0.</summary>
    public LogicalQuaternion Tilt;
    /// <summary>今の「上」。重力の反対の、ワールドの軸で表した単位ベクトル。</summary>
    public readonly Logical.Vector3 Up=>CharacterTilt.ToWorld(this.Tilt,Logical.Vector3.UnitU);
    /// <summary>今の「上」から見た速度(m/s)。Uが上る速さ、RとFが地面に沿う速さになる。</summary>
    public readonly Logical.Vector3 LocalVelocity=>CharacterTilt.ToLocal(this.Tilt,this.Velocity);
    /// <summary>歩行可能な床に立っている間true（ADR-0077）。<see cref="Mode"/>から導出するため保存しない。</summary>
    public readonly bool OnGround=>this.Mode==CharacterMotionMode.Walking;
    public readonly bool Falling=>this.Mode==CharacterMotionMode.Falling;
}
/// <summary>
/// プレイヤーがこの固定ティックで望む動作（ADR-0077）。ワールドの軸で表した向きで、今の「上」に沿う成分は使わない。長さを最大1とし、加速度と速度の倍率となる。
/// 次のティックで消費するジャンプ要求も含む。
/// </summary>
/// <name ja="移動の指示" en="Move intent" es="Intención de movimiento" zh="移动意图" ko="이동 의도"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,12)]
public struct MoveIntent{
    /// <name ja="移動方向" en="Direction" es="Dirección" zh="方向" ko="방향"/>
    public Logical.Vector3 Direction;
    /// <name ja="ジャンプ要求" en="Jump requested" es="Salto solicitado" zh="跳跃请求" ko="점프 요청"/>
    public bool JumpRequested;
    /// <summary>歩いて向かう地点(ADR-0077)。<see cref="HasDestination"/>のあいだ、毎tick<see cref="Direction"/>をこの地点へ向けて書き換える。</summary>
    /// <name ja="目的地" en="Destination" es="Destino" zh="目的地" ko="목적지"/>
    /// <summary xml:lang="en">Point to walk to. While <see cref="HasDestination"/>, <see cref="Direction"/> is rewritten every tick toward this point.</summary>
    /// <summary xml:lang="es">Punto al que caminar. Mientras <see cref="HasDestination"/>, en cada tick <see cref="Direction"/> se reescribe hacia este punto.</summary>
    /// <summary xml:lang="zh">步行前往的地点。在 <see cref="HasDestination"/> 期间，每个 tick 把 <see cref="Direction"/> 改写为指向该地点。</summary>
    /// <summary xml:lang="ko">걸어가는 지점. <see cref="HasDestination"/>인 동안 매 tick <see cref="Direction"/>을 이 지점 쪽으로 다시 씁니다.</summary>
    public Logical.Vector3 Destination;
    /// <name ja="目的地あり" en="Has destination" es="Tiene destino" zh="有目的地" ko="목적지 있음"/>
    public bool HasDestination;
    /// <summary>
    /// 目的地の手前の経由点(ADR-0079/M0106)。経路探索のプラグイン(Navigation)が置く。<see cref="HasWaypoint"/>のあいだ、<see cref="Steer"/>は
    /// <see cref="Destination"/>ではなくここへ向ける。<see cref="WaypointIsEnd"/>が false なら通過点(最高速度のまま、着いたかどうかは置いた側が決める)、
    /// true なら最後の点(<see cref="Destination"/>と同じく減速して止まり、着いたら<see cref="Stop"/>)。置くプラグインが無ければ使われない。
    /// </summary>
    /// <name ja="経由点" en="Waypoint" es="Punto de paso" zh="路径点" ko="경유점"/>
    /// <summary xml:lang="en">Intermediate point before the destination. The pathfinding plugin (Navigation) places it. While <see cref="HasWaypoint"/>, <see cref="Steer"/> heads here instead of <see cref="Destination"/>. If <see cref="WaypointIsEnd"/> is false it is a passing point (full speed; whoever placed it decides arrival); if true it is the last point (slows and stops like <see cref="Destination"/>, then <see cref="Stop"/> on arrival). Unused if no plugin places it.</summary>
    /// <summary xml:lang="es">Punto intermedio antes del destino. Lo coloca el plugin de búsqueda de rutas (Navigation). Mientras <see cref="HasWaypoint"/>, <see cref="Steer"/> apunta aquí en lugar de a <see cref="Destination"/>. Si <see cref="WaypointIsEnd"/> es false es un punto de paso (a máxima velocidad; quien lo puso decide si se llegó); si es true es el último punto (frena y se detiene como en <see cref="Destination"/> y al llegar, <see cref="Stop"/>). Si ningún plugin lo coloca, no se usa.</summary>
    /// <summary xml:lang="zh">目的地之前的途经点(由寻路插件 Navigation 放置)。在 <see cref="HasWaypoint"/> 期间，<see cref="Steer"/> 朝向这里而不是 <see cref="Destination"/>。<see cref="WaypointIsEnd"/> 为 false 时是通过点（保持最高速度，是否到达由放置方决定），为 true 时是最后一点（与 <see cref="Destination"/> 一样减速停下，到达后 <see cref="Stop"/>）。没有放置它的插件时不使用。</summary>
    /// <summary xml:lang="ko">목적지 앞의 경유점. 경로 탐색 플러그인(Navigation)이 놓습니다. <see cref="HasWaypoint"/>인 동안 <see cref="Steer"/>는 <see cref="Destination"/>이 아니라 여기로 향합니다. <see cref="WaypointIsEnd"/>가 false면 통과점(최고 속도 유지, 도착 여부는 놓은 쪽이 결정), true면 마지막 점(<see cref="Destination"/>처럼 감속해 멈추고 도착하면 <see cref="Stop"/>). 놓는 플러그인이 없으면 쓰지 않습니다.</summary>
    public Logical.Vector3 Waypoint;
    /// <name ja="経由点あり" en="Has waypoint" es="Tiene punto de paso" zh="有路径点" ko="경유점 있음"/>
    public bool HasWaypoint;
    /// <name ja="経由点が終点" en="Waypoint is end" es="El punto es el final" zh="路径点为终点" ko="경유점이 종점"/>
    public bool WaypointIsEnd;
    /// <summary>ジャンプを要求する。次のティックで、キャラクターが接地中なら要求を消費する。</summary>
    public void Jump()=>this.JumpRequested=true;
    /// <summary>
    /// 地点を指して、そこまで歩かせる。高さを無視して向かう。経路探索のプラグイン(Navigation)があれば、その経路(経由点)に沿って歩き、無ければ直線で歩く(障害物はコリジョンで止まる)。
    /// 着いたら<see cref="HasDestination"/>は false に戻る。
    /// </summary>
    public void MoveTo(Logical.Vector3 Point){
        this.Destination=Point;
        this.HasDestination=true;
    }
    /// <summary>目的地を取り消して、その場に止まる。</summary>
    public void Stop(){
        this.HasDestination=false;
        this.HasWaypoint=false;
        this.Direction=default;
    }
    private static readonly LogicalScalar ArrivalRadius=LogicalScalar.FromSingle(0.15f);
    private static readonly LogicalScalar SlowestApproach=LogicalScalar.FromSingle(0.25f);
    /// <summary>
    /// 目的地(<see cref="MoveTo"/>)、または経由点(<see cref="Waypoint"/>)へ向けて<see cref="Direction"/>を書く。毎tick、キャラクターの現在位置から呼ぶ。
    /// 向きは、<paramref name="Tilt"/> の「上」(<see cref="CharacterMotionState.Tilt"/>)に直角な面の中で決める。丸い地面では、大円に沿って進む。
    /// 通過点でない地点には、制動距離の手前から長さを縮めて減速するので、行き過ぎずに止まる。着いたら目的地を取り消す。
    /// </summary>
    public void Steer(in CharacterMotion Settings,Logical.Vector3 Position,in LogicalQuaternion Tilt=default){
        if(!this.HasDestination){
            this.HasWaypoint=false;
            return;
        }
        var Target=this.HasWaypoint?this.Waypoint:this.Destination;
        var Passing=this.HasWaypoint&&!this.WaypointIsEnd;
        var Offset=CharacterTilt.ToLocal(Tilt,Target-Position);
        var Planar=new Logical.Vector3(Offset.R,LogicalScalar.Zero,Offset.F);
        var HasDistance=LogicalScalar.TrySquareRoot(Planar.LengthSquared,out var Distance);
        if(Passing){
            // 通過点: 最高速度のまま向ける。重なったときは向きを持たない(次の tick に置く側が次の点へ進める)。
            this.Direction=HasDistance&&!Distance.IsZero?CharacterTilt.ToWorld(Tilt,Planar/Distance):default;
            return;
        }
        if(!HasDistance||Distance<=ArrivalRadius){
            this.Stop();
            return;
        }
        // 経路の最後の点(Navigation の経路追従)には UE の固定の制動距離を使う。目的地へ直線で歩くときと、経路の通過点には使わない。
        var FixedRamp=this.HasWaypoint&&this.WaypointIsEnd&&Settings.FixedPathBrakingDistance>LogicalScalar.Zero;
        var Ramp=FixedRamp?Settings.FixedPathBrakingDistance:Settings.Braking>LogicalScalar.Zero?Settings.WalkSpeed*Settings.WalkSpeed/(Settings.Braking*LogicalScalar.FromInt64(2)):LogicalScalar.One;
        var Scale=Ramp>LogicalScalar.Zero?Distance/Ramp:LogicalScalar.One;
        Scale=Scale<SlowestApproach?SlowestApproach:Scale>LogicalScalar.One?LogicalScalar.One:Scale;
        this.Direction=CharacterTilt.ToWorld(Tilt,Planar/Distance*Scale);
    }
}
