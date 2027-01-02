using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Vehicles;
/// <summary>
/// Chaos 相当の車(ADR-0078/M0109。UE の ChaosWheeledVehicleMovementComponent に当たる)。車は根のノードで、同じ Entity の <c>Collider</c> と
/// <c>RigidBody</c>(動的)が車体の剛体になる。Transform の位置は剛体の重心。車輪は剛体に付いた光線のサスペンションで、毎 tick、車輪ごとの
/// ばね・ダンパーの力とタイヤの摩擦の力を、その車輪の位置に加える(<c>PhysicsCommands.ForceAtPoint</c>)。エンジン・変速・操舵・タイヤは
/// <see cref="Setup"/> の値で UE と同じ式で解く。値はメートル・秒・kg。
/// スナップショットには入らない: <see cref="Setup"/>(コードが入れるデータアセットの参照)と <see cref="Wheels"/>(配列)はスナップショットの
/// 値の型の規則に合わず、どちらも実行中に変わらない設定なので、復元は読み直したシーン(とコード)の値を保つ。変わる状態は <see cref="VehicleState"/>。
/// </summary>
/// <name ja="車両" en="Vehicle" es="Vehículo" zh="载具" ko="차량"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,14)]
[EcsSnapshotTransient]
public struct Vehicle(){
    /// <summary>エンジン・変速・車輪の設定(データアセット)。コードが入れる。無い車は動かない。</summary>
    /// <summary xml:lang="en">Engine, transmission and wheel settings (data asset). Set by code. A car without it does not move.</summary>
    /// <summary xml:lang="es">Ajustes de motor, transmisión y ruedas (data asset). Los pone el código. Sin ellos el coche no se mueve.</summary>
    /// <summary xml:lang="zh">发动机、变速箱和车轮设置（数据资产）。由代码填入。没有它的车不会动。</summary>
    /// <summary xml:lang="ko">엔진, 변속기, 휠 설정(데이터 에셋). 코드가 넣는다. 없는 차는 움직이지 않는다.</summary>
    /// <name ja="車両の設定" en="Vehicle setup" es="Configuración del vehículo" zh="载具设置" ko="차량 설정"/>
    public VehicleSetup?Setup;
    /// <summary>車輪の休みの位置(車体の剛体の座標。UE の車輪の骨の位置)と車軸。4 つまで。</summary>
    /// <summary xml:lang="en">Rest positions of the wheels (in the chassis rigid body coordinates; the wheel bone positions in UE) and axles. Up to 4.</summary>
    /// <summary xml:lang="es">Posiciones de reposo de las ruedas (coordenadas del cuerpo rígido del chasis; los huesos de rueda en UE) y ejes. Hasta 4.</summary>
    /// <summary xml:lang="zh">车轮静止位置（车身刚体坐标；即 UE 中车轮骨骼位置）和车轴。最多 4 个。</summary>
    /// <summary xml:lang="ko">바퀴의 정지 위치(차체 강체 좌표, UE의 휠 본 위치)와 차축. 최대 4개.</summary>
    /// <name ja="車輪の取り付け" en="Wheels" es="Ruedas" zh="车轮" ko="휠"/>
    public VehicleWheelMount[]Wheels=[];
    /// <summary>車輪の光線が当たる層。車体自身には当たらない。</summary>
    /// <summary xml:lang="en">Layers hit by the wheel rays. They do not hit the car body itself.</summary>
    /// <summary xml:lang="es">Capas que alcanzan los rayos de las ruedas. No golpean la propia carrocería.</summary>
    /// <summary xml:lang="zh">车轮射线命中的层。不会命中车身本身。</summary>
    /// <summary xml:lang="ko">바퀴 광선이 닿는 레이어. 차체 자신에는 닿지 않는다.</summary>
    /// <name ja="衝突対象レイヤー" en="Collides with" es="Colisiona con" zh="碰撞层" ko="충돌 레이어"/>
    public PhysicsLayerMask CollidesWith=PhysicsLayerMask.All;
    /// <summary>リセットで車を持ち上げる高さ(m。UE の BP_VehicleAdvPawnBase の Manual Reset の 50 cm)。</summary>
    /// <summary xml:lang="en">Height the car is lifted on reset (m; the 50 cm of Manual Reset in UE BP_VehicleAdvPawnBase).</summary>
    /// <summary xml:lang="es">Altura a la que se levanta el coche al restablecer (m; los 50 cm de Manual Reset en BP_VehicleAdvPawnBase de UE).</summary>
    /// <summary xml:lang="zh">重置时抬起车辆的高度（米；UE 的 BP_VehicleAdvPawnBase 中 Manual Reset 的 50 cm）。</summary>
    /// <summary xml:lang="ko">리셋할 때 차를 들어 올리는 높이(m, UE의 BP_VehicleAdvPawnBase의 Manual Reset 50 cm).</summary>
    /// <name ja="リセット時の持ち上げ（m）" en="Reset lift (m)" es="Elevación al restablecer (m)" zh="重置抬升高度（米）" ko="리셋 상승 높이(m)"/>
    public LogicalScalar ResetLift=LogicalScalar.ParseInvariant("0.5");
    /// <summary>
    /// UE の Actor の原点(車のメッシュの原点)の、剛体の重心からの位置(車体の座標、m)。リセットは UE と同じくこの点を持ち上げ、この点のまわりに
    /// 向きを直す。0 なら重心のまわり。
    /// </summary>
    /// <summary xml:lang="en">Position of the UE Actor origin (the car mesh origin) from the rigid body center of mass (chassis coordinates, m). As in UE, reset lifts this point and corrects orientation around it. 0 means around the center of mass.</summary>
    /// <summary xml:lang="es">Posición del origen del Actor de UE (origen de la malla) desde el centro de masas del cuerpo rígido (coordenadas del chasis, m). Como en UE, al restablecer se levanta este punto y se corrige la orientación alrededor de él. Con 0, alrededor del centro de masas.</summary>
    /// <summary xml:lang="zh">UE 的 Actor 原点（车辆网格原点）相对刚体质心的位置（车身坐标，米）。与 UE 相同，重置时抬起该点并围绕它校正朝向。为 0 则围绕质心。</summary>
    /// <summary xml:lang="ko">UE의 Actor 원점(차 메시 원점)의 강체 무게중심 기준 위치(차체 좌표, m). 리셋은 UE처럼 이 점을 들어 올리고 이 점 주위로 방향을 바로잡는다. 0이면 무게중심 주위.</summary>
    /// <name ja="リセットの基準点" en="Reset pivot" es="Pivote de restablecimiento" zh="重置基准点" ko="리셋 기준점"/>
    public Logical.Vector3 ResetPivot;
    /// <summary>転倒を調べる間隔(秒。UE の Flipped Check のタイマー 3 秒)。0 なら調べない。</summary>
    /// <summary xml:lang="en">Interval for checking rollover (s; the 3 second Flipped Check timer in UE). 0 disables the check.</summary>
    /// <summary xml:lang="es">Intervalo para comprobar el vuelco (s; el temporizador Flipped Check de 3 s en UE). Con 0 no se comprueba.</summary>
    /// <summary xml:lang="zh">检查翻车的间隔（秒；UE 中 Flipped Check 的 3 秒计时器）。为 0 则不检查。</summary>
    /// <summary xml:lang="ko">전복을 확인하는 간격(초, UE의 Flipped Check 타이머 3초). 0이면 확인하지 않는다.</summary>
    /// <name ja="転倒の確認間隔（秒）" en="Flip check interval (s)" es="Intervalo de vuelco (s)" zh="翻车检查间隔（秒）" ko="전복 확인 간격(초)"/>
    public LogicalScalar FlipCheckSeconds=LogicalScalar.FromInt64(3);
    /// <summary>車体の上の向きの鉛直成分がこれより小さいと転倒とみなす(UE の -0.2)。2 回続けて転倒ならリセットする。</summary>
    /// <summary xml:lang="en">Considered rolled over when the vertical component of the chassis up direction is below this (-0.2 in UE). Two in a row resets.</summary>
    /// <summary xml:lang="es">Se considera volcado si la componente vertical del eje superior del chasis es menor que este valor (-0.2 en UE). Dos veces seguidas restablece.</summary>
    /// <summary xml:lang="zh">车身上方向的垂直分量小于该值时视为翻车（UE 的 -0.2）。连续两次则重置。</summary>
    /// <summary xml:lang="ko">차체 위 방향의 수직 성분이 이보다 작으면 전복으로 본다(UE의 -0.2). 두 번 연속이면 리셋한다.</summary>
    /// <name ja="転倒とみなす傾き" en="Flipped up dot" es="Umbral de vuelco" zh="翻车判定阈值" ko="전복 판정 값"/>
    public LogicalScalar FlippedUpDot=LogicalScalar.ParseInvariant("-0.2");
}
/// <summary>車輪 1 つの取り付け(UE の FChaosWheelSetup)。</summary>
/// <name ja="車輪の取り付け" en="Wheel mount" es="Montaje de rueda" zh="车轮安装" ko="휠 장착"/>
public struct VehicleWheelMount{
    /// <summary>休みの位置(車体の剛体の座標、m)。光線は ここ + 上 × <see cref="VehicleWheelSetup.SuspensionMaxRaise"/> から下へ飛ぶ。</summary>
    /// <summary xml:lang="en">Rest position (chassis rigid body coordinates, m). The ray is cast downward from here + up × <see cref="VehicleWheelSetup.SuspensionMaxRaise"/>.</summary>
    /// <summary xml:lang="es">Posición de reposo (coordenadas del cuerpo rígido del chasis, m). El rayo se lanza hacia abajo desde aquí + arriba × <see cref="VehicleWheelSetup.SuspensionMaxRaise"/>.</summary>
    /// <summary xml:lang="zh">静止位置（车身刚体坐标，米）。射线从该点 + 上方向 × <see cref="VehicleWheelSetup.SuspensionMaxRaise"/> 处向下发射。</summary>
    /// <summary xml:lang="ko">정지 위치(차체 강체 좌표, m). 광선은 여기 + 위 × <see cref="VehicleWheelSetup.SuspensionMaxRaise"/>에서 아래로 쏜다.</summary>
    /// <name ja="休みの位置" en="Rest position" es="Posición de reposo" zh="静止位置" ko="정지 위치"/>
    public Logical.Vector3 Position;
    /// <summary>前輪か後輪か。<see cref="VehicleSetup.FrontWheel"/> と <see cref="VehicleSetup.RearWheel"/> のどちらを使うかと、左右のロールバーの組を決める。</summary>
    /// <summary xml:lang="en">Front or rear wheel. Decides which of <see cref="VehicleSetup.FrontWheel"/> and <see cref="VehicleSetup.RearWheel"/> is used and the left-right anti-roll bar pair.</summary>
    /// <summary xml:lang="es">Rueda delantera o trasera. Decide si se usa <see cref="VehicleSetup.FrontWheel"/> o <see cref="VehicleSetup.RearWheel"/> y el par de la barra estabilizadora.</summary>
    /// <summary xml:lang="zh">前轮还是后轮。决定使用 <see cref="VehicleSetup.FrontWheel"/> 还是 <see cref="VehicleSetup.RearWheel"/>，以及左右防倾杆的配对。</summary>
    /// <summary xml:lang="ko">앞바퀴인지 뒷바퀴인지. <see cref="VehicleSetup.FrontWheel"/>과 <see cref="VehicleSetup.RearWheel"/> 중 무엇을 쓸지와 좌우 롤바 짝을 정한다.</summary>
    /// <name ja="車軸" en="Axle" es="Eje" zh="车轴" ko="차축"/>
    public VehicleAxle Axle;
}
public enum VehicleAxle{
    /// <name ja="前輪" en="Front" es="Delantero" zh="前轴" ko="앞바퀴"/>
    Front,
    /// <name ja="後輪" en="Rear" es="Trasero" zh="后轴" ko="뒷바퀴"/>
    Rear,
}
/// <summary>
/// 車の状態(ADR-0078/M0109)。再生が決定的に続くよう、スナップショットに入る。値は UE の車両の出力(GetForwardSpeed、GetCurrentGear、GetEngineRotationSpeed、
/// 車輪ごとの FWheelsOutput)に当たる。
/// </summary>
/// <name ja="車両の状態" en="Vehicle state" es="Estado del vehículo" zh="载具状态" ko="차량 상태"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,15)]
public struct VehicleState{
    /// <summary>最初の tick の準備(剛体の向きと質量)を済ませた。</summary>
    /// <summary xml:lang="en">The preparation on the first tick (rigid body orientation and mass) is done.</summary>
    /// <summary xml:lang="es">Se hizo la preparación del primer tick (orientación y masa del cuerpo rígido).</summary>
    /// <summary xml:lang="zh">首个 tick 的准备（刚体朝向和质量）已完成。</summary>
    /// <summary xml:lang="ko">첫 tick의 준비(강체 방향과 질량)를 마쳤다.</summary>
    /// <name ja="初期化済み" en="Initialized" es="Inicializado" zh="已初始化" ko="초기화됨"/>
    public bool Initialized;
    /// <summary>車の前向きの速さ(m/s)。後退は負。</summary>
    /// <summary xml:lang="en">Forward speed of the car (m/s). Negative when reversing.</summary>
    /// <summary xml:lang="es">Velocidad de avance del coche (m/s). Negativa al retroceder.</summary>
    /// <summary xml:lang="zh">车辆的前向速度（米/秒）。倒车为负。</summary>
    /// <summary xml:lang="ko">차의 전진 속도(m/s). 후진은 음수.</summary>
    /// <name ja="前向きの速さ（m/s）" en="Forward speed (m/s)" es="Velocidad de avance (m/s)" zh="前进速度（米/秒）" ko="전진 속도(m/s)"/>
    public LogicalScalar ForwardSpeed;
    /// <summary>今のギア(後退は -1、ニュートラルと変速中は 0、前進は 1 から)。UE の GetCurrentGear。</summary>
    /// <summary xml:lang="en">Current gear (reverse -1, neutral and while shifting 0, forward from 1). GetCurrentGear in UE.</summary>
    /// <summary xml:lang="es">Marcha actual (marcha atrás -1, punto muerto y durante el cambio 0, adelante desde 1). GetCurrentGear de UE.</summary>
    /// <summary xml:lang="zh">当前挡位（倒挡 -1，空挡及换挡中 0，前进挡从 1 开始）。UE 的 GetCurrentGear。</summary>
    /// <summary xml:lang="ko">현재 기어(후진 -1, 중립과 변속 중 0, 전진은 1부터). UE의 GetCurrentGear.</summary>
    /// <name ja="現在のギア" en="Current gear" es="Marcha actual" zh="当前挡位" ko="현재 기어"/>
    public int Gear;
    /// <summary>変速の行き先のギア(UE の GetTargetGear)。</summary>
    /// <summary xml:lang="en">Gear being shifted to (GetTargetGear in UE).</summary>
    /// <summary xml:lang="es">Marcha a la que se está cambiando (GetTargetGear de UE).</summary>
    /// <summary xml:lang="zh">换挡的目标挡位（UE 的 GetTargetGear）。</summary>
    /// <summary xml:lang="ko">변속할 목표 기어(UE의 GetTargetGear).</summary>
    /// <name ja="目標のギア" en="Target gear" es="Marcha objetivo" zh="目标挡位" ko="목표 기어"/>
    public int TargetGear;
    /// <summary>変速の残り時間(秒)。</summary>
    /// <summary xml:lang="en">Remaining shift time (s).</summary>
    /// <summary xml:lang="es">Tiempo restante del cambio (s).</summary>
    /// <summary xml:lang="zh">换挡剩余时间（秒）。</summary>
    /// <summary xml:lang="ko">변속 남은 시간(초).</summary>
    /// <name ja="変速の残り時間（秒）" en="Gear change time left (s)" es="Tiempo de cambio restante (s)" zh="换挡剩余时间（秒）" ko="변속 남은 시간(초)"/>
    public LogicalScalar GearChangeTime;
    /// <summary>エンジンの角速度(rad/s)。</summary>
    /// <summary xml:lang="en">Engine angular velocity (rad/s).</summary>
    /// <summary xml:lang="es">Velocidad angular del motor (rad/s).</summary>
    /// <summary xml:lang="zh">发动机角速度（rad/s）。</summary>
    /// <summary xml:lang="ko">엔진의 각속도(rad/s).</summary>
    /// <name ja="エンジン角速度（rad/s）" en="Engine angular speed (rad/s)" es="Velocidad angular del motor (rad/s)" zh="发动机角速度（rad/s）" ko="엔진 각속도(rad/s)"/>
    public LogicalScalar EngineOmega;
    /// <summary>エンジンの回転数(rpm。UE の GetEngineRotationSpeed)。</summary>
    /// <summary xml:lang="en">Engine revolutions (rpm; GetEngineRotationSpeed in UE).</summary>
    /// <summary xml:lang="es">Revoluciones del motor (rpm; GetEngineRotationSpeed de UE).</summary>
    /// <summary xml:lang="zh">发动机转速（rpm；UE 的 GetEngineRotationSpeed）。</summary>
    /// <summary xml:lang="ko">엔진 회전수(rpm, UE의 GetEngineRotationSpeed).</summary>
    /// <name ja="エンジン回転数（rpm）" en="Engine RPM" es="RPM del motor" zh="发动机转速（rpm）" ko="엔진 RPM"/>
    public LogicalScalar EngineRpm;
    /// <summary>エンジンに渡ったアクセル(0 から 1。入力の速さで均したアクセルの二乗)。</summary>
    /// <summary xml:lang="en">Throttle passed to the engine (0 to 1; the square of the throttle smoothed by the input rate).</summary>
    /// <summary xml:lang="es">Acelerador que llega al motor (0 a 1; el cuadrado del acelerador suavizado por la velocidad de entrada).</summary>
    /// <summary xml:lang="zh">传给发动机的油门（0 到 1；经输入速率平滑后的油门的平方）。</summary>
    /// <summary xml:lang="ko">엔진에 전달된 액셀(0～1, 입력 속도로 고른 액셀의 제곱).</summary>
    /// <name ja="エンジンのアクセル" en="Engine throttle" es="Acelerador del motor" zh="发动机油门" ko="엔진 스로틀"/>
    public LogicalScalar EngineThrottle;
    /// <summary>入力の速さで均したアクセル・ブレーキ・ハンドル・ハンドブレーキ(UE の ThrottleInput など)。</summary>
    /// <summary xml:lang="en">Throttle, brake, steering and handbrake smoothed by the input rate (ThrottleInput etc. in UE).</summary>
    /// <summary xml:lang="es">Acelerador, freno, dirección y freno de mano suavizados por la velocidad de entrada (ThrottleInput y similares de UE).</summary>
    /// <summary xml:lang="zh">经输入速率平滑后的油门、刹车、转向和手刹（UE 的 ThrottleInput 等）。</summary>
    /// <summary xml:lang="ko">입력 속도로 고른 액셀, 브레이크, 핸들, 핸드브레이크(UE의 ThrottleInput 등).</summary>
    /// <name ja="アクセル" en="Throttle" es="Acelerador" zh="油门" ko="스로틀"/>
    public LogicalScalar Throttle;
    /// <name ja="ブレーキ" en="Brake" es="Freno" zh="刹车" ko="브레이크"/>
    public LogicalScalar Brake;
    /// <name ja="ハンドル" en="Steering" es="Dirección" zh="转向" ko="스티어링"/>
    public LogicalScalar Steering;
    /// <name ja="ハンドブレーキ" en="Handbrake" es="Freno de mano" zh="手刹" ko="핸드브레이크"/>
    public LogicalScalar Handbrake;
    /// <summary>前の tick にエンジンへ渡したハンドルの値(眠りから覚めるかの判定)。</summary>
    /// <summary xml:lang="en">Steering value passed to the engine on the previous tick (used to decide waking from sleep).</summary>
    /// <summary xml:lang="es">Valor de dirección del tick anterior (para decidir si despertar del reposo).</summary>
    /// <summary xml:lang="zh">上一 tick 传入的转向值（用于判断是否从休眠唤醒）。</summary>
    /// <summary xml:lang="ko">이전 tick에 넘긴 핸들 값(잠에서 깰지 판정).</summary>
    /// <name ja="前回のハンドル" en="Previous steering" es="Dirección anterior" zh="上次转向" ko="이전 스티어링"/>
    public LogicalScalar PreviousSteering;
    /// <summary>車輪のどれかが地面に触れている(UE の !bVehicleInAir)。</summary>
    /// <summary xml:lang="en">Some wheel is touching the ground (!bVehicleInAir in UE).</summary>
    /// <summary xml:lang="es">Alguna rueda toca el suelo (!bVehicleInAir de UE).</summary>
    /// <summary xml:lang="zh">有车轮接触地面（UE 的 !bVehicleInAir）。</summary>
    /// <summary xml:lang="ko">바퀴 중 하나가 지면에 닿아 있다(UE의 !bVehicleInAir).</summary>
    /// <name ja="接地中" en="On ground" es="En el suelo" zh="接地" ko="접지 중"/>
    public bool OnGround;
    /// <summary>地面に触れている車輪の数。</summary>
    /// <summary xml:lang="en">Number of wheels touching the ground.</summary>
    /// <summary xml:lang="es">Número de ruedas que tocan el suelo.</summary>
    /// <summary xml:lang="zh">接触地面的车轮数。</summary>
    /// <summary xml:lang="ko">지면에 닿은 바퀴 수.</summary>
    /// <name ja="接地している車輪数" en="Wheels on ground" es="Ruedas en el suelo" zh="接地车轮数" ko="접지 바퀴 수"/>
    public int WheelsOnGround;
    /// <summary>眠っている(UE の bSleeping)。眠っている間は力を加えない。</summary>
    /// <summary xml:lang="en">Asleep (bSleeping in UE). No forces are applied while asleep.</summary>
    /// <summary xml:lang="es">En reposo (bSleeping de UE). No se aplican fuerzas mientras tanto.</summary>
    /// <summary xml:lang="zh">处于休眠（UE 的 bSleeping）。休眠时不施加力。</summary>
    /// <summary xml:lang="ko">잠든 상태(UE의 bSleeping). 잠든 동안에는 힘을 가하지 않는다.</summary>
    /// <name ja="スリープ中" en="Sleeping" es="En reposo" zh="休眠中" ko="슬립 중"/>
    public bool Sleeping;
    /// <name ja="スリープの計数" en="Sleep counter" es="Contador de reposo" zh="休眠计数" ko="슬립 카운터"/>
    public int SleepCounter;
    /// <summary>転倒の判定から経った tick 数。</summary>
    /// <summary xml:lang="en">Ticks since the rollover check.</summary>
    /// <summary xml:lang="es">Ticks transcurridos desde la comprobación de vuelco.</summary>
    /// <summary xml:lang="zh">自翻车判定起经过的 tick 数。</summary>
    /// <summary xml:lang="ko">전복 판정 후 지난 tick 수.</summary>
    /// <name ja="転倒確認の経過 tick" en="Flip check ticks" es="Ticks desde comprobación" zh="翻车检查已过 tick" ko="전복 확인 경과 tick"/>
    public int FlipCheckTicks;
    /// <summary>前の転倒の判定で転倒していた(UE の Previous Flip Check)。</summary>
    /// <summary xml:lang="en">Was rolled over at the previous check (Previous Flip Check in UE).</summary>
    /// <summary xml:lang="es">En la comprobación anterior estaba volcado (Previous Flip Check de UE).</summary>
    /// <summary xml:lang="zh">上次判定时处于翻车状态（UE 的 Previous Flip Check）。</summary>
    /// <summary xml:lang="ko">이전 전복 판정에서 전복 상태였다(UE의 Previous Flip Check).</summary>
    /// <name ja="前回の転倒判定" en="Previous flip check" es="Comprobación de vuelco anterior" zh="上次翻车判定" ko="이전 전복 판정"/>
    public bool PreviousFlipCheck;
    /// <summary>この tick にリセットした(力を加えない)。</summary>
    /// <summary xml:lang="en">Reset on this tick (no forces applied).</summary>
    /// <summary xml:lang="es">Restablecido en este tick (no se aplican fuerzas).</summary>
    /// <summary xml:lang="zh">本 tick 已重置（不施加力）。</summary>
    /// <summary xml:lang="ko">이 tick에 리셋했다(힘을 가하지 않는다).</summary>
    /// <name ja="この tick でリセット" en="Reset this tick" es="Restablecido en este tick" zh="本 tick 重置" ko="이번 tick 리셋"/>
    public bool ResetThisTick;
    public const int MaximumWheels=8;
    /// <name ja="車輪 0" en="Wheel 0" es="Rueda 0" zh="车轮 0" ko="휠 0"/>
    public VehicleWheelState Wheel0;
    /// <name ja="車輪 1" en="Wheel 1" es="Rueda 1" zh="车轮 1" ko="휠 1"/>
    public VehicleWheelState Wheel1;
    /// <name ja="車輪 2" en="Wheel 2" es="Rueda 2" zh="车轮 2" ko="휠 2"/>
    public VehicleWheelState Wheel2;
    /// <name ja="車輪 3" en="Wheel 3" es="Rueda 3" zh="车轮 3" ko="휠 3"/>
    public VehicleWheelState Wheel3;
    /// <name ja="車輪 4" en="Wheel 4" es="Rueda 4" zh="车轮 4" ko="휠 4"/>
    public VehicleWheelState Wheel4;
    /// <name ja="車輪 5" en="Wheel 5" es="Rueda 5" zh="车轮 5" ko="휠 5"/>
    public VehicleWheelState Wheel5;
    /// <name ja="車輪 6" en="Wheel 6" es="Rueda 6" zh="车轮 6" ko="휠 6"/>
    public VehicleWheelState Wheel6;
    /// <name ja="車輪 7" en="Wheel 7" es="Rueda 7" zh="车轮 7" ko="휠 7"/>
    public VehicleWheelState Wheel7;
    /// <summary><paramref name="Index"/> 番目の車輪の状態（0 から <see cref="MaximumWheels"/> - 1）。</summary>
    public readonly VehicleWheelState WheelAt(int Index)=>Index switch{
        0=>this.Wheel0,
        1=>this.Wheel1,
        2=>this.Wheel2,
        3=>this.Wheel3,
        4=>this.Wheel4,
        5=>this.Wheel5,
        6=>this.Wheel6,
        7=>this.Wheel7,
        _=>throw new ArgumentOutOfRangeException(nameof(Index)),
    };
    /// <summary><paramref name="Index"/> 番目の車輪の状態を更新する。</summary>
    public void SetWheelAt(int Index,in VehicleWheelState Value){
        switch(Index){
            case 0:this.Wheel0=Value;break;
            case 1:this.Wheel1=Value;break;
            case 2:this.Wheel2=Value;break;
            case 3:this.Wheel3=Value;break;
            case 4:this.Wheel4=Value;break;
            case 5:this.Wheel5=Value;break;
            case 6:this.Wheel6=Value;break;
            case 7:this.Wheel7=Value;break;
            default:throw new ArgumentOutOfRangeException(nameof(Index));
        }
    }
}
/// <summary>車輪 1 つの状態(UE の FSimpleWheelSim・FSimpleSuspensionSim と FWheelsOutput)。</summary>
/// <name ja="車輪の状態" en="Wheel state" es="Estado de la rueda" zh="车轮状态" ko="휠 상태"/>
public struct VehicleWheelState{
    /// <summary>光線が地面に当たった。</summary>
    /// <summary xml:lang="en">The ray hit the ground.</summary>
    /// <summary xml:lang="es">El rayo alcanzó el suelo.</summary>
    /// <summary xml:lang="zh">射线命中了地面。</summary>
    /// <summary xml:lang="ko">광선이 지면에 닿았다.</summary>
    /// <name ja="接地中" en="In contact" es="En contacto" zh="已接触" ko="접촉 중"/>
    public bool InContact;
    /// <summary>車輪の角速度(rad/s。前進で正)。</summary>
    /// <summary xml:lang="en">Wheel angular velocity (rad/s; positive when moving forward).</summary>
    /// <summary xml:lang="es">Velocidad angular de la rueda (rad/s; positiva al avanzar).</summary>
    /// <summary xml:lang="zh">车轮角速度（rad/s；前进为正）。</summary>
    /// <summary xml:lang="ko">바퀴의 각속도(rad/s, 전진이 양수).</summary>
    /// <name ja="角速度（rad/s）" en="Angular speed (rad/s)" es="Velocidad angular (rad/s)" zh="角速度（rad/s）" ko="각속도(rad/s)"/>
    public LogicalScalar Omega;
    /// <summary>車輪の回転の角度(rad。-2π から 2π)。</summary>
    /// <summary xml:lang="en">Wheel rotation angle (rad; -2π to 2π).</summary>
    /// <summary xml:lang="es">Ángulo de giro de la rueda (rad; -2π a 2π).</summary>
    /// <summary xml:lang="zh">车轮旋转角度（rad；-2π 到 2π）。</summary>
    /// <summary xml:lang="ko">바퀴의 회전 각도(rad, -2π～2π).</summary>
    /// <name ja="回転角（rad）" en="Rotation angle (rad)" es="Ángulo de giro (rad)" zh="旋转角（rad）" ko="회전각(rad)"/>
    public LogicalScalar AngularPosition;
    /// <summary>舵角(度。右へ切ると正)。</summary>
    /// <summary xml:lang="en">Steering angle (degrees; positive to the right).</summary>
    /// <summary xml:lang="es">Ángulo de dirección (grados; positivo a la derecha).</summary>
    /// <summary xml:lang="zh">转向角（度；向右为正）。</summary>
    /// <summary xml:lang="ko">조향각(도, 오른쪽이 양수).</summary>
    /// <name ja="舵角（度）" en="Steering angle (deg)" es="Ángulo de dirección (°)" zh="转向角（度）" ko="조향각(도)"/>
    public LogicalScalar SteeringAngleDegrees;
    /// <summary>ばねの縮み(m。0 で伸びきり、Raise + Drop で縮みきり)。</summary>
    /// <summary xml:lang="en">Spring compression (m; 0 is fully extended, Raise + Drop is fully compressed).</summary>
    /// <summary xml:lang="es">Compresión del muelle (m; 0 es totalmente extendido, Raise + Drop totalmente comprimido).</summary>
    /// <summary xml:lang="zh">弹簧压缩量（米；0 为完全伸展，Raise + Drop 为完全压缩）。</summary>
    /// <summary xml:lang="ko">스프링의 압축(m, 0이면 완전히 늘어남, Raise + Drop이면 완전히 압축).</summary>
    /// <name ja="ばねの縮み（m）" en="Spring compression (m)" es="Compresión del muelle (m)" zh="弹簧压缩量（米）" ko="스프링 압축(m)"/>
    public LogicalScalar SpringDisplacement;
    /// <summary>前の tick のばねの縮み(ダンパーの速さを決める)。</summary>
    /// <summary xml:lang="en">Spring compression of the previous tick (determines damper speed).</summary>
    /// <summary xml:lang="es">Compresión del muelle del tick anterior (fija la velocidad del amortiguador).</summary>
    /// <summary xml:lang="zh">上一 tick 的弹簧压缩量（决定阻尼速度）。</summary>
    /// <summary xml:lang="ko">이전 tick의 스프링 압축(댐퍼 속도를 정한다).</summary>
    /// <name ja="前回のばねの縮み（m）" en="Last compression (m)" es="Compresión anterior (m)" zh="上次压缩量（米）" ko="이전 압축(m)"/>
    public LogicalScalar LastDisplacement;
    /// <summary>ばねの力(N。上向きが正)。</summary>
    /// <summary xml:lang="en">Spring force (N; upward is positive).</summary>
    /// <summary xml:lang="es">Fuerza del muelle (N; hacia arriba es positiva).</summary>
    /// <summary xml:lang="zh">弹簧力（N；向上为正）。</summary>
    /// <summary xml:lang="ko">스프링의 힘(N, 위쪽이 양수).</summary>
    /// <name ja="ばねの力（N）" en="Spring force (N)" es="Fuerza del muelle (N)" zh="弹簧力（N）" ko="스프링 힘(N)"/>
    public LogicalScalar SpringForce;
    /// <summary>タイヤの荷重(N)。</summary>
    /// <summary xml:lang="en">Tire load (N).</summary>
    /// <summary xml:lang="es">Carga del neumático (N).</summary>
    /// <summary xml:lang="zh">轮胎载荷（N）。</summary>
    /// <summary xml:lang="ko">타이어의 하중(N).</summary>
    /// <name ja="タイヤ荷重（N）" en="Tire load (N)" es="Carga del neumático (N)" zh="轮胎载荷（N）" ko="타이어 하중(N)"/>
    public LogicalScalar Load;
    /// <summary>表示の車輪の上下(m。休みの位置から上が正。-MaxDrop から MaxRaise。UE の GetSuspensionOffset)。</summary>
    /// <summary xml:lang="en">Vertical offset of the displayed wheel (m; positive upward from the rest position; -MaxDrop to MaxRaise; GetSuspensionOffset in UE).</summary>
    /// <summary xml:lang="es">Desplazamiento vertical de la rueda mostrada (m; positivo hacia arriba desde el reposo; de -MaxDrop a MaxRaise; GetSuspensionOffset de UE).</summary>
    /// <summary xml:lang="zh">显示车轮的上下偏移（米；从静止位置向上为正；-MaxDrop 到 MaxRaise；UE 的 GetSuspensionOffset）。</summary>
    /// <summary xml:lang="ko">표시 바퀴의 상하 이동(m, 정지 위치에서 위가 양수, -MaxDrop～MaxRaise, UE의 GetSuspensionOffset).</summary>
    /// <name ja="サスペンションの上下（m）" en="Suspension offset (m)" es="Desplazamiento de suspensión (m)" zh="悬架偏移（米）" ko="서스펜션 오프셋(m)"/>
    public LogicalScalar SuspensionOffset;
    /// <summary>車輪の周速 - 地面の速さ(m/s。UE の GetSlipMagnitude)。</summary>
    /// <summary xml:lang="en">Wheel surface speed minus ground speed (m/s; GetSlipMagnitude in UE).</summary>
    /// <summary xml:lang="es">Velocidad periférica de la rueda menos la del suelo (m/s; GetSlipMagnitude de UE).</summary>
    /// <summary xml:lang="zh">车轮圆周速度减地面速度（米/秒；UE 的 GetSlipMagnitude）。</summary>
    /// <summary xml:lang="ko">바퀴 원주 속도 - 지면 속도(m/s, UE의 GetSlipMagnitude).</summary>
    /// <name ja="空転の大きさ（m/s）" en="Slip magnitude (m/s)" es="Magnitud de deslizamiento (m/s)" zh="打滑量（米/秒）" ko="슬립 크기(m/s)"/>
    public LogicalScalar SlipMagnitude;
    /// <summary>車輪の横の速さ(m/s。UE の GetSkidMagnitude)。</summary>
    /// <summary xml:lang="en">Lateral speed of the wheel (m/s; GetSkidMagnitude in UE).</summary>
    /// <summary xml:lang="es">Velocidad lateral de la rueda (m/s; GetSkidMagnitude de UE).</summary>
    /// <summary xml:lang="zh">车轮的横向速度（米/秒；UE 的 GetSkidMagnitude）。</summary>
    /// <summary xml:lang="ko">바퀴의 옆 속도(m/s, UE의 GetSkidMagnitude).</summary>
    /// <name ja="横滑りの大きさ（m/s）" en="Skid magnitude (m/s)" es="Magnitud de derrape (m/s)" zh="侧滑量（米/秒）" ko="스키드 크기(m/s)"/>
    public LogicalScalar SkidMagnitude;
    /// <summary>車輪の下の地面の摩擦。</summary>
    /// <summary xml:lang="en">Friction of the ground under the wheel.</summary>
    /// <summary xml:lang="es">Fricción del suelo bajo la rueda.</summary>
    /// <summary xml:lang="zh">车轮下地面的摩擦。</summary>
    /// <summary xml:lang="ko">바퀴 아래 지면의 마찰.</summary>
    /// <name ja="地面の摩擦" en="Surface friction" es="Fricción del suelo" zh="地面摩擦" ko="지면 마찰"/>
    public LogicalScalar SurfaceFriction;
    /// <summary>この tick の駆動トルクとブレーキトルク(N·m)。</summary>
    /// <summary xml:lang="en">Drive torque and brake torque of this tick (N·m).</summary>
    /// <summary xml:lang="es">Par motor y par de frenado de este tick (N·m).</summary>
    /// <summary xml:lang="zh">本 tick 的驱动扭矩和制动扭矩（N·m）。</summary>
    /// <summary xml:lang="ko">이 tick의 구동 토크와 브레이크 토크(N·m).</summary>
    /// <name ja="駆動トルク（N·m）" en="Drive torque (N·m)" es="Par motor (N·m)" zh="驱动扭矩（N·m）" ko="구동 토크(N·m)"/>
    public LogicalScalar DriveTorque;
    /// <name ja="ブレーキトルク（N·m）" en="Brake torque (N·m)" es="Par de frenado (N·m)" zh="制动扭矩（N·m）" ko="브레이크 토크(N·m)"/>
    public LogicalScalar BrakeTorque;
}
/// <summary>
/// 運転者の望み(ADR-0077)。ゲームのコードが毎フレーム書き、車が毎 tick 読む。UE の SetThrottleInput・SetBrakeInput・SetSteeringInput・SetHandbrakeInput に当たる。
/// </summary>
/// <name ja="車両の操作入力" en="Vehicle input" es="Entrada del vehículo" zh="载具输入" ko="차량 입력"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,16)]
public struct VehicleIntent{
    /// <summary>アクセル(0 から 1)。</summary>
    /// <summary xml:lang="en">Throttle (0 to 1).</summary>
    /// <summary xml:lang="es">Acelerador (0 a 1).</summary>
    /// <summary xml:lang="zh">油门（0 到 1）。</summary>
    /// <summary xml:lang="ko">액셀(0～1).</summary>
    /// <name ja="アクセル" en="Throttle" es="Acelerador" zh="油门" ko="스로틀"/>
    public float Throttle;
    /// <summary>ブレーキ(0 から 1)。止まっていればそのまま後退する(<see cref="VehicleSetup.ReverseAsBrake"/>)。</summary>
    /// <summary xml:lang="en">Brake (0 to 1). If stopped, reverses (<see cref="VehicleSetup.ReverseAsBrake"/>).</summary>
    /// <summary xml:lang="es">Freno (0 a 1). Si está parado, da marcha atrás (<see cref="VehicleSetup.ReverseAsBrake"/>).</summary>
    /// <summary xml:lang="zh">刹车（0 到 1）。停车时直接倒车（<see cref="VehicleSetup.ReverseAsBrake"/>）。</summary>
    /// <summary xml:lang="ko">브레이크(0～1). 멈춰 있으면 그대로 후진한다(<see cref="VehicleSetup.ReverseAsBrake"/>).</summary>
    /// <name ja="ブレーキ" en="Brake" es="Freno" zh="刹车" ko="브레이크"/>
    public float Brake;
    /// <summary>ハンドル(-1 から 1)。右が正。</summary>
    /// <summary xml:lang="en">Steering (-1 to 1). Right is positive.</summary>
    /// <summary xml:lang="es">Dirección (-1 a 1). Derecha es positiva.</summary>
    /// <summary xml:lang="zh">转向（-1 到 1）。向右为正。</summary>
    /// <summary xml:lang="ko">핸들(-1～1). 오른쪽이 양수.</summary>
    /// <name ja="ハンドル" en="Steering" es="Dirección" zh="转向" ko="스티어링"/>
    public float Steering;
    /// <name ja="ハンドブレーキ" en="Handbrake" es="Freno de mano" zh="手刹" ko="핸드브레이크"/>
    public bool Handbrake;
    /// <summary>次の tick にリセットする(<see cref="Reset"/>)。車が読んだら消す。</summary>
    /// <summary xml:lang="en">Reset on the next tick (<see cref="Reset"/>). Cleared once the car reads it.</summary>
    /// <summary xml:lang="es">Restablecer en el siguiente tick (<see cref="Reset"/>). El coche lo borra al leerlo.</summary>
    /// <summary xml:lang="zh">在下一 tick 重置（<see cref="Reset"/>）。车辆读取后清除。</summary>
    /// <summary xml:lang="ko">다음 tick에 리셋한다(<see cref="Reset"/>). 차가 읽으면 지운다.</summary>
    /// <name ja="リセット要求" en="Reset requested" es="Restablecimiento solicitado" zh="请求重置" ko="리셋 요청"/>
    public bool ResetRequested;
    /// <summary>
    /// UE の BP_VehicleAdvPawnBase の IA_Reset: 車をその場で <see cref="Vehicle.ResetLift"/> だけ持ち上げ、Roll と Pitch を 0 に、Yaw はそのままにして、
    /// 速度と角速度を 0 にする。
    /// </summary>
    public void Reset()=>this.ResetRequested=true;
}
/// <summary>
/// 車の子の車輪の見た目(ADR-0078/M0109。UE の ABP の WheelController)。<see cref="VehicleWheelPose"/> が親の <see cref="VehicleState"/> の
/// <see cref="Wheel"/> 番目の車輪の回転・舵角・サスペンションの上下を、この Entity の Transform に書く。最初に見た Transform を休みの姿勢として覚える。
/// </summary>
/// <name ja="車輪の見た目" en="Wheel visual" es="Visual de rueda" zh="车轮外观" ko="휠 비주얼"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,17)]
public struct VehicleWheelVisual{
    /// <summary><see cref="Vehicle.Wheels"/> の何番目の車輪か。</summary>
    /// <summary xml:lang="en">Which wheel of <see cref="Vehicle.Wheels"/> this is.</summary>
    /// <summary xml:lang="es">Qué rueda de <see cref="Vehicle.Wheels"/> es.</summary>
    /// <summary xml:lang="zh"><see cref="Vehicle.Wheels"/> 中的第几个车轮。</summary>
    /// <summary xml:lang="ko"><see cref="Vehicle.Wheels"/>의 몇 번째 바퀴인지.</summary>
    /// <name ja="車輪の番号" en="Wheel index" es="Índice de rueda" zh="车轮序号" ko="휠 번호"/>
    public int Wheel;
    /// <name ja="休みの位置" en="Rest position" es="Posición de reposo" zh="静止位置" ko="정지 위치"/>
    public Logical.Vector3 RestPosition;
    /// <name ja="休みの向き" en="Rest rotation" es="Rotación de reposo" zh="静止朝向" ko="정지 회전"/>
    public LogicalQuaternion RestRotation;
    /// <name ja="記録済み" en="Captured" es="Capturado" zh="已记录" ko="기록됨"/>
    public bool Captured;
    /// <summary>
    /// 車輪の見た目の姿勢(車体の座標): 休みの位置から上へサスペンションの上下だけ動かし、休みの向きに、右の軸のまわりの回転の角と、上の軸のまわりの舵角
    /// (右へ切ると右へ向く)を重ねる(UE の WheelController の RotOffset と LocOffset)。
    /// </summary>
    public static bool TryPose(in VehicleWheelVisual Visual,in VehicleWheelState Wheel,out Logical.Vector3 Position,out LogicalQuaternion Rotation){
        Position=Visual.RestPosition+Logical.Vector3.UnitU*Wheel.SuspensionOffset;
        Rotation=Visual.RestRotation;
        return LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,Wheel.SteeringAngleDegrees*VehicleChaos.RadiansPerDegree,out var Steer)
            &&LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitR,Wheel.AngularPosition,out var Spin)
            &&LogicalQuaternion.TryMultiply(Steer,Spin,out var SteerSpin)
            &&LogicalQuaternion.TryMultiply(SteerSpin,Visual.RestRotation,out Rotation)
            &&Rotation.TryNormalize(out Rotation);
    }
}
/// <summary>
/// 追従カメラの見回し(ADR-0078/M0109。UE の BP_VehicleAdvPawnBase の BackSpringArm の Yaw)。根の <c>ViewAngles</c> の Yaw を、車の向きに
/// <see cref="YawDegrees"/> を足した値にする(腕は Yaw だけを継ぎ、Pitch と Roll は継がない)。<see cref="YawDegrees"/> は毎フレーム
/// FInterpTo(現在, 0, Δt, <see cref="ReturnSpeed"/>)で 0 へ戻る。
/// </summary>
/// <name ja="車両カメラの見回し" en="Vehicle camera look" es="Mirada de cámara del vehículo" zh="载具镜头环视" ko="차량 카메라 둘러보기"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,18)]
public struct VehicleCameraLook(){
    /// <summary>見回しの角度(度。右が正)。ゲームのコードが足す(UE の IA_LookAround の AddLocalRotation)。</summary>
    /// <summary xml:lang="en">Look-around angle (degrees; positive to the right). Added by game code (AddLocalRotation of IA_LookAround in UE).</summary>
    /// <summary xml:lang="es">Ángulo de mirada (grados; positivo a la derecha). Lo suma el código del juego (AddLocalRotation de IA_LookAround en UE).</summary>
    /// <summary xml:lang="zh">环视角度（度；向右为正）。由游戏代码累加（UE 中 IA_LookAround 的 AddLocalRotation）。</summary>
    /// <summary xml:lang="ko">둘러보기 각도(도, 오른쪽이 양수). 게임 코드가 더한다(UE의 IA_LookAround의 AddLocalRotation).</summary>
    /// <name ja="見回し角度（度）" en="Look yaw (deg)" es="Guiñada de la mirada (°)" zh="环视偏航角（度）" ko="둘러보기 요(도)"/>
    [Angle(AngleUnit.Degrees)]
    public float YawDegrees=0f;
    /// <summary>元の角度へ戻る速さ(1/s。UE の InterpsToOriginalRotation の InterpSpeed 1)。</summary>
    /// <summary xml:lang="en">Speed of returning to the original angle (1/s; InterpSpeed 1 of InterpsToOriginalRotation in UE).</summary>
    /// <summary xml:lang="es">Velocidad de vuelta al ángulo original (1/s; InterpSpeed 1 de InterpsToOriginalRotation en UE).</summary>
    /// <summary xml:lang="zh">回到原角度的速度（1/s；UE 中 InterpsToOriginalRotation 的 InterpSpeed 1）。</summary>
    /// <summary xml:lang="ko">원래 각도로 돌아가는 속도(1/s, UE의 InterpsToOriginalRotation의 InterpSpeed 1).</summary>
    /// <name ja="戻る速さ（1/s）" en="Return speed (1/s)" es="Velocidad de retorno (1/s)" zh="回正速度（1/s）" ko="복귀 속도(1/s)"/>
    public float ReturnSpeed=1f;
    /// <summary>腕の上下の角度(度。UE の腕の Pitch は継がず相対の 0)。</summary>
    /// <summary xml:lang="en">Vertical angle of the arm (degrees; UE arm pitch is not inherited, relative 0).</summary>
    /// <summary xml:lang="es">Ángulo vertical del brazo (grados; en UE el pitch del brazo no se hereda, 0 relativo).</summary>
    /// <summary xml:lang="zh">摇臂的俯仰角度（度；UE 的摇臂 Pitch 不继承，相对值为 0）。</summary>
    /// <summary xml:lang="ko">암의 상하 각도(도, UE의 암 Pitch는 상속하지 않는 상대 0).</summary>
    /// <name ja="上下の角度（度）" en="Arm pitch (deg)" es="Cabeceo del brazo (°)" zh="俯仰角（度）" ko="암 피치(도)"/>
    [Angle(AngleUnit.Degrees)]
    public float PitchDegrees=0f;
}
