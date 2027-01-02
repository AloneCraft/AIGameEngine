using AIGameEngine.Authoring;
using AIGameEngine.Contracts;
namespace AIGameEngine.Vehicles;
/// <summary>
/// 車のエンジン・変速・操舵・車輪・サスペンションの設定一式(ADR-0078/M0109、ADR-0079 のデータアセット)。UE の ChaosWheeledVehicleMovementComponent と
/// ChaosVehicleWheel のクラスの値に当たる。値は <c>Assets/**/*.cgeasset</c> に書き、コードが <see cref="Vehicle.Setup"/> へ入れる(シーンからデータアセットを
/// 参照する仕組みはまだ無い。Plugins-And-Assets.md §7)。単位はエンジンの単位(m、kg、N、N·m、m/s、rpm)で、UE の cm の値は 100 で割った値を書く。
/// 既定値は UE のクラスの既定値。
/// </summary>
/// <name ja="車両設定" en="Vehicle setup" es="Configuración del vehículo" zh="载具设置" ko="차량 설정"/>
[DataAsset]
public sealed class VehicleSetup{
    /// <summary>車の質量(kg)。物理の剛体の質量もこの値にする(UE の UpdateMassProperties)。</summary>
    /// <summary xml:lang="en">Car mass (kg). The physics rigid body mass is set to this too (UpdateMassProperties in UE).</summary>
    /// <summary xml:lang="es">Masa del coche (kg). También se usa como masa del cuerpo rígido (UpdateMassProperties de UE).</summary>
    /// <summary xml:lang="zh">车辆质量（kg）。物理刚体的质量也设为该值（UE 的 UpdateMassProperties）。</summary>
    /// <summary xml:lang="ko">차의 질량(kg). 물리 강체의 질량도 이 값으로 한다(UE의 UpdateMassProperties).</summary>
    /// <name ja="車の質量（kg）" en="Mass (kg)" es="Masa (kg)" zh="质量（kg）" ko="질량(kg)"/>
    public LogicalScalar Mass=LogicalScalar.FromInt64(1500);
    /// <summary>空気抵抗の係数(UE の DragCoefficient)。</summary>
    /// <summary xml:lang="en">Air drag coefficient (DragCoefficient in UE).</summary>
    /// <summary xml:lang="es">Coeficiente de resistencia del aire (DragCoefficient de UE).</summary>
    /// <summary xml:lang="zh">空气阻力系数（UE 的 DragCoefficient）。</summary>
    /// <summary xml:lang="ko">공기 저항 계수(UE의 DragCoefficient).</summary>
    /// <name ja="空気抵抗係数" en="Drag coefficient" es="Coeficiente de arrastre" zh="阻力系数" ko="항력 계수"/>
    public LogicalScalar DragCoefficient=LogicalScalar.ParseInvariant("0.3");
    /// <summary>ダウンフォースの係数(UE の DownforceCoefficient)。前進では車を地面へ押し、後退では持ち上げる(UE の式のまま)。</summary>
    /// <summary xml:lang="en">Downforce coefficient (DownforceCoefficient in UE). Pushes the car to the ground going forward and lifts it in reverse (as in the UE formula).</summary>
    /// <summary xml:lang="es">Coeficiente de carga aerodinámica (DownforceCoefficient de UE). Empuja el coche al suelo hacia delante y lo levanta en marcha atrás (como la fórmula de UE).</summary>
    /// <summary xml:lang="zh">下压力系数（UE 的 DownforceCoefficient）。前进时把车压向地面，倒车时抬起（沿用 UE 公式）。</summary>
    /// <summary xml:lang="ko">다운포스 계수(UE의 DownforceCoefficient). 전진에서는 차를 지면으로 누르고 후진에서는 들어 올린다(UE의 식 그대로).</summary>
    /// <name ja="ダウンフォース係数" en="Downforce coefficient" es="Coeficiente de carga aerodinámica" zh="下压力系数" ko="다운포스 계수"/>
    public LogicalScalar DownforceCoefficient=LogicalScalar.ParseInvariant("0.3");
    /// <summary>空気抵抗の面積を決める車体の幅(m。UE の ChassisWidth の cm を 100 で割る)。</summary>
    /// <summary xml:lang="en">Body width that determines the drag area (m; ChassisWidth in UE cm divided by 100).</summary>
    /// <summary xml:lang="es">Anchura de la carrocería que define el área de arrastre (m; ChassisWidth en cm de UE dividido por 100).</summary>
    /// <summary xml:lang="zh">决定阻力面积的车身宽度（米；UE 的 ChassisWidth 厘米值除以 100）。</summary>
    /// <summary xml:lang="ko">공기 저항 면적을 정하는 차체 너비(m, UE의 ChassisWidth cm를 100으로 나눔).</summary>
    /// <name ja="車体の幅（m）" en="Chassis width (m)" es="Anchura del chasis (m)" zh="车身宽度（米）" ko="차체 너비(m)"/>
    public LogicalScalar ChassisWidth=LogicalScalar.ParseInvariant("1.8");
    /// <summary>空気抵抗の面積を決める車体の高さ(m)。面積は幅 × 高さ。</summary>
    /// <summary xml:lang="en">Body height that determines the drag area (m). Area is width × height.</summary>
    /// <summary xml:lang="es">Altura de la carrocería que define el área de arrastre (m). El área es anchura × altura.</summary>
    /// <summary xml:lang="zh">决定阻力面积的车身高度（米）。面积为宽 × 高。</summary>
    /// <summary xml:lang="ko">공기 저항 면적을 정하는 차체 높이(m). 면적은 너비 × 높이.</summary>
    /// <name ja="車体の高さ（m）" en="Chassis height (m)" es="Altura del chasis (m)" zh="车身高度（米）" ko="차체 높이(m)"/>
    public LogicalScalar ChassisHeight=LogicalScalar.ParseInvariant("1.4");
    /// <name ja="エンジン" en="Engine" es="Motor" zh="发动机" ko="엔진"/>
    public VehicleEngineSetup Engine=new();
    /// <name ja="変速機" en="Transmission" es="Transmisión" zh="变速箱" ko="변속기"/>
    public VehicleTransmissionSetup Transmission=new();
    /// <name ja="操舵" en="Steering" es="Dirección" zh="转向" ko="스티어링"/>
    public VehicleSteeringSetup Steering=new();
    /// <summary>駆動輪の決め方(UE の DifferentialSetup)。</summary>
    /// <summary xml:lang="en">How the driven wheels are chosen (DifferentialSetup in UE).</summary>
    /// <summary xml:lang="es">Cómo se eligen las ruedas motrices (DifferentialSetup de UE).</summary>
    /// <summary xml:lang="zh">驱动轮的决定方式（UE 的 DifferentialSetup）。</summary>
    /// <summary xml:lang="ko">구동 바퀴를 정하는 방법(UE의 DifferentialSetup).</summary>
    /// <name ja="駆動方式" en="Differential" es="Diferencial" zh="差速器" ko="디퍼렌셜"/>
    public VehicleDifferential Differential=VehicleDifferential.RearWheelDrive;
    /// <summary>四輪駆動のときの後輪の取り分(UE の FrontRearSplit。前輪は 1 から引いた残り)。</summary>
    /// <summary xml:lang="en">Rear wheel share in four-wheel drive (FrontRearSplit in UE; front gets 1 minus this).</summary>
    /// <summary xml:lang="es">Parte de las ruedas traseras en tracción total (FrontRearSplit de UE; las delanteras reciben 1 menos este valor).</summary>
    /// <summary xml:lang="zh">四驱时后轮的分配比例（UE 的 FrontRearSplit；前轮为 1 减去该值）。</summary>
    /// <summary xml:lang="ko">사륜구동일 때 뒷바퀴의 몫(UE의 FrontRearSplit, 앞바퀴는 1에서 뺀 나머지).</summary>
    /// <name ja="後輪の駆動配分" en="Front/rear split" es="Reparto delantero/trasero" zh="前后扭矩分配" ko="전후 구동 배분"/>
    public LogicalScalar FrontRearSplit=LogicalScalar.ParseInvariant("0.5");
    /// <summary><see cref="VehicleAxle.Front"/> の車輪の設定(UE の前輪の ChaosVehicleWheel のクラス)。</summary>
    /// <summary xml:lang="en">Settings of the <see cref="VehicleAxle.Front"/> wheels (UE front ChaosVehicleWheel class).</summary>
    /// <summary xml:lang="es">Ajustes de las ruedas <see cref="VehicleAxle.Front"/> (clase ChaosVehicleWheel delantera de UE).</summary>
    /// <summary xml:lang="zh"><see cref="VehicleAxle.Front"/> 车轮的设置（UE 前轮的 ChaosVehicleWheel 类）。</summary>
    /// <summary xml:lang="ko"><see cref="VehicleAxle.Front"/> 바퀴의 설정(UE 앞바퀴의 ChaosVehicleWheel 클래스).</summary>
    /// <name ja="前輪の設定" en="Front wheel" es="Rueda delantera" zh="前轮设置" ko="앞바퀴 설정"/>
    public VehicleWheelSetup FrontWheel=new();
    /// <summary><see cref="VehicleAxle.Rear"/> の車輪の設定。</summary>
    /// <summary xml:lang="en">Settings of the <see cref="VehicleAxle.Rear"/> wheels.</summary>
    /// <summary xml:lang="es">Ajustes de las ruedas <see cref="VehicleAxle.Rear"/>.</summary>
    /// <summary xml:lang="zh"><see cref="VehicleAxle.Rear"/> 车轮的设置。</summary>
    /// <summary xml:lang="ko"><see cref="VehicleAxle.Rear"/> 바퀴의 설정.</summary>
    /// <name ja="後輪の設定" en="Rear wheel" es="Rueda trasera" zh="后轮设置" ko="뒷바퀴 설정"/>
    public VehicleWheelSetup RearWheel=new();
    /// <summary>アクセルの値が変わる速さ(UE の ThrottleInputRate)。</summary>
    /// <summary xml:lang="en">Rate at which the throttle value changes (ThrottleInputRate in UE).</summary>
    /// <summary xml:lang="es">Velocidad a la que cambia el valor del acelerador (ThrottleInputRate de UE).</summary>
    /// <summary xml:lang="zh">油门值变化的速率（UE 的 ThrottleInputRate）。</summary>
    /// <summary xml:lang="ko">액셀 값이 변하는 속도(UE의 ThrottleInputRate).</summary>
    /// <name ja="アクセルの入力速度" en="Throttle input rate" es="Velocidad de entrada del acelerador" zh="油门输入速率" ko="스로틀 입력 속도"/>
    public VehicleInputRate ThrottleInputRate=new(6,10,VehicleInputCurve.Linear);
    /// <name ja="ブレーキの入力速度" en="Brake input rate" es="Velocidad de entrada del freno" zh="刹车输入速率" ko="브레이크 입력 속도"/>
    public VehicleInputRate BrakeInputRate=new(6,10,VehicleInputCurve.Linear);
    /// <summary>ハンドルの値が変わる速さ(UE の既定は二乗の曲線)。</summary>
    /// <summary xml:lang="en">Rate at which the steering value changes (UE default is a squared curve).</summary>
    /// <summary xml:lang="es">Velocidad a la que cambia la dirección (por defecto en UE, curva cuadrática).</summary>
    /// <summary xml:lang="zh">转向值变化的速率（UE 默认为平方曲线）。</summary>
    /// <summary xml:lang="ko">핸들 값이 변하는 속도(UE 기본값은 제곱 곡선).</summary>
    /// <name ja="ハンドルの入力速度" en="Steering input rate" es="Velocidad de entrada de dirección" zh="转向输入速率" ko="스티어링 입력 속도"/>
    public VehicleInputRate SteeringInputRate=new(LogicalScalar.ParseInvariant("2.5"),5,VehicleInputCurve.Squared);
    /// <name ja="ハンドブレーキの入力速度" en="Handbrake input rate" es="Velocidad de entrada del freno de mano" zh="手刹输入速率" ko="핸드브레이크 입력 속도"/>
    public VehicleInputRate HandbrakeInputRate=new(12,12,VehicleInputCurve.Linear);
    /// <summary>ブレーキを踏み続けると止まったあとに後退する(UE の bReverseAsBrake)。</summary>
    /// <summary xml:lang="en">Holding the brake stops and then reverses (bReverseAsBrake in UE).</summary>
    /// <summary xml:lang="es">Mantener el freno detiene y luego da marcha atrás (bReverseAsBrake de UE).</summary>
    /// <summary xml:lang="zh">持续踩刹车，停车后倒车（UE 的 bReverseAsBrake）。</summary>
    /// <summary xml:lang="ko">브레이크를 계속 밟으면 멈춘 뒤 후진한다(UE의 bReverseAsBrake).</summary>
    /// <name ja="ブレーキで後退する" en="Reverse as brake" es="Marcha atrás con freno" zh="刹车兼倒车" ko="브레이크로 후진"/>
    public bool ReverseAsBrake=true;
    /// <summary>後退中にアクセルを踏むとブレーキになる(UE の bThrottleAsBrake。既定は偽)。</summary>
    /// <summary xml:lang="en">Pressing the throttle while reversing brakes (bThrottleAsBrake in UE; default false).</summary>
    /// <summary xml:lang="es">Pisar el acelerador en marcha atrás frena (bThrottleAsBrake de UE; por defecto false).</summary>
    /// <summary xml:lang="zh">倒车时踩油门变为刹车（UE 的 bThrottleAsBrake；默认 false）。</summary>
    /// <summary xml:lang="ko">후진 중 액셀을 밟으면 브레이크가 된다(UE의 bThrottleAsBrake, 기본 false).</summary>
    /// <name ja="アクセルで制動" en="Throttle as brake" es="Acelerador como freno" zh="油门兼刹车" ko="스로틀로 제동"/>
    public bool ThrottleAsBrake;
    /// <summary>止まっているとみなす前後の速さ(m/s。UE の StopThreshold 10 cm/s)。</summary>
    /// <summary xml:lang="en">Longitudinal speed regarded as stopped (m/s; StopThreshold 10 cm/s in UE).</summary>
    /// <summary xml:lang="es">Velocidad longitudinal considerada parada (m/s; StopThreshold 10 cm/s de UE).</summary>
    /// <summary xml:lang="zh">视为停止的前后速度（米/秒；UE 的 StopThreshold 10 cm/s）。</summary>
    /// <summary xml:lang="ko">멈춘 것으로 보는 전후 속도(m/s, UE의 StopThreshold 10 cm/s).</summary>
    /// <name ja="停止とみなす速さ（m/s）" en="Stop threshold (m/s)" es="Umbral de parada (m/s)" zh="停止阈值（米/秒）" ko="정지 임계값(m/s)"/>
    public LogicalScalar StopThreshold=LogicalScalar.ParseInvariant("0.1");
    /// <summary>進む向きと逆に踏んだとき、これより速ければブレーキにする(m/s。UE の WrongDirectionThreshold 100 cm/s)。</summary>
    /// <summary xml:lang="en">When pressing opposite to the travel direction, brakes if faster than this (m/s; WrongDirectionThreshold 100 cm/s in UE).</summary>
    /// <summary xml:lang="es">Al pisar en sentido contrario a la marcha, frena si va más rápido que esto (m/s; WrongDirectionThreshold 100 cm/s de UE).</summary>
    /// <summary xml:lang="zh">踩与行进方向相反的踏板时，快于该值则刹车（米/秒；UE 的 WrongDirectionThreshold 100 cm/s）。</summary>
    /// <summary xml:lang="ko">진행 방향과 반대로 밟았을 때 이보다 빠르면 브레이크로 한다(m/s, UE의 WrongDirectionThreshold 100 cm/s).</summary>
    /// <name ja="逆走制動の速さ（m/s）" en="Wrong direction threshold (m/s)" es="Umbral de sentido contrario (m/s)" zh="反向阈值（米/秒）" ko="역방향 임계값(m/s)"/>
    public LogicalScalar WrongDirectionThreshold=LogicalScalar.One;
    /// <summary>何も踏んでいないときのブレーキ(UE の IdleBrakeInput)。</summary>
    /// <summary xml:lang="en">Brake applied when nothing is pressed (IdleBrakeInput in UE).</summary>
    /// <summary xml:lang="es">Freno aplicado cuando no se pisa nada (IdleBrakeInput de UE).</summary>
    /// <summary xml:lang="zh">未踩任何踏板时的刹车（UE 的 IdleBrakeInput）。</summary>
    /// <summary xml:lang="ko">아무것도 밟지 않을 때의 브레이크(UE의 IdleBrakeInput).</summary>
    /// <name ja="無操作時のブレーキ" en="Idle brake input" es="Freno en reposo" zh="怠速刹车" ko="무입력 브레이크"/>
    public LogicalScalar IdleBrakeInput;
    /// <summary>この速さ(m/s)より遅く、全輪が接地し、傾きが <see cref="SleepSlopeLimit"/> 以内で、操作が無い状態が続くと眠る(UE の SleepThreshold 10 cm/s)。</summary>
    /// <summary xml:lang="en">Sleeps when slower than this (m/s), all wheels grounded, tilt within <see cref="SleepSlopeLimit"/> and no input for a while (SleepThreshold 10 cm/s in UE).</summary>
    /// <summary xml:lang="es">Entra en reposo si va más lento que esto (m/s), con todas las ruedas apoyadas, inclinación dentro de <see cref="SleepSlopeLimit"/> y sin entradas (SleepThreshold 10 cm/s de UE).</summary>
    /// <summary xml:lang="zh">速度低于该值（米/秒）、全部车轮接地、倾斜在 <see cref="SleepSlopeLimit"/> 以内且持续无操作时休眠（UE 的 SleepThreshold 10 cm/s）。</summary>
    /// <summary xml:lang="ko">이 속도(m/s)보다 느리고 모든 바퀴가 접지하며 기울기가 <see cref="SleepSlopeLimit"/> 이내이고 조작이 없는 상태가 이어지면 잠든다(UE의 SleepThreshold 10 cm/s).</summary>
    /// <name ja="スリープする速さ（m/s）" en="Sleep threshold (m/s)" es="Umbral de reposo (m/s)" zh="休眠阈值（米/秒）" ko="슬립 임계값(m/s)"/>
    public LogicalScalar SleepThreshold=LogicalScalar.ParseInvariant("0.1");
    /// <summary>眠れる傾き: 車体の上の向きの鉛直成分がこれより大きい(UE の SleepSlopeLimit。cos 30°)。</summary>
    /// <summary xml:lang="en">Tilt allowing sleep: the vertical component of the chassis up direction is larger than this (SleepSlopeLimit in UE; cos 30°).</summary>
    /// <summary xml:lang="es">Inclinación que permite el reposo: la componente vertical del eje superior del chasis es mayor (SleepSlopeLimit de UE; cos 30°).</summary>
    /// <summary xml:lang="zh">可休眠的倾斜：车身上方向的垂直分量大于该值（UE 的 SleepSlopeLimit；cos 30°）。</summary>
    /// <summary xml:lang="ko">잠들 수 있는 기울기: 차체 위 방향의 수직 성분이 이보다 크다(UE의 SleepSlopeLimit, cos 30°).</summary>
    /// <name ja="スリープできる傾き" en="Sleep slope limit" es="Límite de pendiente de reposo" zh="休眠坡度限制" ko="슬립 경사 한계"/>
    public LogicalScalar SleepSlopeLimit=LogicalScalar.ParseInvariant("0.866");
}
/// <summary>UE の FVehicleEngineConfig。</summary>
/// <name ja="エンジン設定" en="Engine setup" es="Configuración del motor" zh="发动机设置" ko="엔진 설정"/>
public struct VehicleEngineSetup(){
    /// <summary>
    /// トルク曲線(回転数 rpm → 値)。値は最大値で割って使う(UE の FillEngineSetup)。UE と同じく、0 から <see cref="MaxRpm"/> を 20 等分した 21 点で標本を取り、
    /// その間を直線で補う。最初の点より前と最後の点より後は端の値。
    /// </summary>
    /// <summary xml:lang="en">Torque curve (rpm to value). Values are divided by the maximum (FillEngineSetup in UE). As in UE, 21 samples dividing 0 to <see cref="MaxRpm"/> into 20 are taken and linearly interpolated. Before the first and after the last point, the end values are used.</summary>
    /// <summary xml:lang="es">Curva de par (rpm a valor). Los valores se dividen por el máximo (FillEngineSetup de UE). Como en UE, se toman 21 muestras de 0 a <see cref="MaxRpm"/> en 20 tramos y se interpola linealmente. Fuera de los extremos se usa el valor del extremo.</summary>
    /// <summary xml:lang="zh">扭矩曲线（转速 rpm → 值）。值除以最大值后使用（UE 的 FillEngineSetup）。与 UE 相同，将 0 到 <see cref="MaxRpm"/> 20 等分取 21 个采样点，其间线性插值。首点之前与末点之后取端点值。</summary>
    /// <summary xml:lang="ko">토크 곡선(rpm → 값). 값은 최댓값으로 나눠 쓴다(UE의 FillEngineSetup). UE처럼 0부터 <see cref="MaxRpm"/>을 20등분한 21개 점을 표본으로 하고 사이는 직선 보간한다. 첫 점 앞과 마지막 점 뒤는 끝값.</summary>
    /// <name ja="トルクカーブ" en="Torque curve" es="Curva de par" zh="扭矩曲线" ko="토크 커브"/>
    public VehicleCurveKey[] TorqueCurve=[new(0,1)];
    /// <summary>トルク曲線の最大値に当たるトルク(N·m)。</summary>
    /// <summary xml:lang="en">Torque corresponding to the maximum of the torque curve (N·m).</summary>
    /// <summary xml:lang="es">Par correspondiente al máximo de la curva (N·m).</summary>
    /// <summary xml:lang="zh">扭矩曲线最大值对应的扭矩（N·m）。</summary>
    /// <summary xml:lang="ko">토크 곡선의 최댓값에 해당하는 토크(N·m).</summary>
    /// <name ja="最大トルク（N·m）" en="Max torque (N·m)" es="Par máximo (N·m)" zh="最大扭矩（N·m）" ko="최대 토크(N·m)"/>
    public LogicalScalar MaxTorque=LogicalScalar.FromInt64(300);
    /// <name ja="最大回転数（rpm）" en="Max RPM" es="RPM máximas" zh="最大转速（rpm）" ko="최대 RPM"/>
    public LogicalScalar MaxRpm=LogicalScalar.FromInt64(4500);
    /// <summary>アイドル回転数(rpm)。エンジンはこれより下がらない。</summary>
    /// <summary xml:lang="en">Idle revolutions (rpm). The engine does not go below this.</summary>
    /// <summary xml:lang="es">Revoluciones al ralentí (rpm). El motor no baja de ahí.</summary>
    /// <summary xml:lang="zh">怠速转速（rpm）。发动机不会低于该值。</summary>
    /// <summary xml:lang="ko">공회전 회전수(rpm). 엔진은 이 아래로 내려가지 않는다.</summary>
    /// <name ja="アイドル回転数（rpm）" en="Idle RPM" es="RPM al ralentí" zh="怠速转速（rpm）" ko="공회전 RPM"/>
    public LogicalScalar IdleRpm=LogicalScalar.FromInt64(1200);
    /// <summary>アクセルを離したとき駆動輪にかかるブレーキ(N·m)の、エンジン回転数(rpm)に対する比(UE の EngineBrakeEffect)。</summary>
    /// <summary xml:lang="en">Ratio of the brake applied to driven wheels when off throttle (N·m) to engine revolutions (rpm) (EngineBrakeEffect in UE).</summary>
    /// <summary xml:lang="es">Proporción entre el freno aplicado a las ruedas motrices al soltar el acelerador (N·m) y las revoluciones (rpm) (EngineBrakeEffect de UE).</summary>
    /// <summary xml:lang="zh">松开油门时施加在驱动轮上的制动（N·m）与发动机转速（rpm）之比（UE 的 EngineBrakeEffect）。</summary>
    /// <summary xml:lang="ko">액셀을 뗐을 때 구동 바퀴에 걸리는 브레이크(N·m)의 엔진 회전수(rpm)에 대한 비(UE의 EngineBrakeEffect).</summary>
    /// <name ja="エンジンブレーキ効果" en="Engine brake effect" es="Efecto de freno motor" zh="发动机制动效果" ko="엔진 브레이크 효과"/>
    public LogicalScalar EngineBrakeEffect=LogicalScalar.ParseInvariant("0.05");
    /// <summary>ギアが入っていないときに回転が上がる慣性(UE の EngineRevUpMOI)。</summary>
    /// <summary xml:lang="en">Inertia for rising revolutions when out of gear (EngineRevUpMOI in UE).</summary>
    /// <summary xml:lang="es">Inercia con la que suben las revoluciones sin marcha (EngineRevUpMOI de UE).</summary>
    /// <summary xml:lang="zh">空挡时转速上升的惯量（UE 的 EngineRevUpMOI）。</summary>
    /// <summary xml:lang="ko">기어가 들어가지 않았을 때 회전이 오르는 관성(UE의 EngineRevUpMOI).</summary>
    /// <name ja="回転上昇の慣性" en="Rev up MOI" es="Inercia al subir revoluciones" zh="升转转动惯量" ko="회전 상승 관성"/>
    public LogicalScalar RevUpMoi=LogicalScalar.FromInt64(5);
    /// <summary>ギアが入っていないときに回転が下がる速さ(UE の EngineRevDownRate)。</summary>
    /// <summary xml:lang="en">Rate at which revolutions fall when out of gear (EngineRevDownRate in UE).</summary>
    /// <summary xml:lang="es">Velocidad a la que bajan las revoluciones sin marcha (EngineRevDownRate de UE).</summary>
    /// <summary xml:lang="zh">空挡时转速下降的速率（UE 的 EngineRevDownRate）。</summary>
    /// <summary xml:lang="ko">기어가 들어가지 않았을 때 회전이 내려가는 속도(UE의 EngineRevDownRate).</summary>
    /// <name ja="回転下降の速さ" en="Rev down rate" es="Tasa de caída de revoluciones" zh="降转速率" ko="회전 하강 속도"/>
    public LogicalScalar RevDownRate=LogicalScalar.FromInt64(600);
}
/// <summary>UE の FVehicleTransmissionConfig。</summary>
/// <name ja="変速機設定" en="Transmission setup" es="Configuración de transmisión" zh="变速箱设置" ko="변속기 설정"/>
public struct VehicleTransmissionSetup(){
    /// <summary>自動変速(UE の bUseAutomaticGears)。</summary>
    /// <summary xml:lang="en">Automatic shifting (bUseAutomaticGears in UE).</summary>
    /// <summary xml:lang="es">Cambio automático (bUseAutomaticGears de UE).</summary>
    /// <summary xml:lang="zh">自动换挡（UE 的 bUseAutomaticGears）。</summary>
    /// <summary xml:lang="ko">자동 변속(UE의 bUseAutomaticGears).</summary>
    /// <name ja="自動変速" en="Automatic gears" es="Cambio automático" zh="自动换挡" ko="자동 변속"/>
    public bool Automatic=true;
    /// <summary>ブレーキで後退へ入れる(UE の bUseAutoReverse。今の実装では <see cref="VehicleSetup.ReverseAsBrake"/> が後退を選ぶ)。</summary>
    /// <summary xml:lang="en">Engages reverse with the brake (bUseAutoReverse in UE; in the current implementation <see cref="VehicleSetup.ReverseAsBrake"/> selects reverse).</summary>
    /// <summary xml:lang="es">Engrana la marcha atrás con el freno (bUseAutoReverse de UE; en la implementación actual la elige <see cref="VehicleSetup.ReverseAsBrake"/>).</summary>
    /// <summary xml:lang="zh">用刹车挂倒挡（UE 的 bUseAutoReverse；当前实现由 <see cref="VehicleSetup.ReverseAsBrake"/> 选择倒挡）。</summary>
    /// <summary xml:lang="ko">브레이크로 후진에 넣는다(UE의 bUseAutoReverse, 현재 구현에서는 <see cref="VehicleSetup.ReverseAsBrake"/>가 후진을 고른다).</summary>
    /// <name ja="自動後退" en="Auto reverse" es="Marcha atrás automática" zh="自动倒挡" ko="자동 후진"/>
    public bool AutoReverse=true;
    /// <summary>最終減速比(UE の FinalRatio)。</summary>
    /// <summary xml:lang="en">Final reduction ratio (FinalRatio in UE).</summary>
    /// <summary xml:lang="es">Relación de reducción final (FinalRatio de UE).</summary>
    /// <summary xml:lang="zh">主减速比（UE 的 FinalRatio）。</summary>
    /// <summary xml:lang="ko">최종 감속비(UE의 FinalRatio).</summary>
    /// <name ja="最終減速比" en="Final drive ratio" es="Relación final" zh="主减速比" ko="최종 감속비"/>
    public LogicalScalar FinalRatio=LogicalScalar.ParseInvariant("3.08");
    /// <summary>前進のギア比(1 速から)。</summary>
    /// <summary xml:lang="en">Forward gear ratios (from 1st).</summary>
    /// <summary xml:lang="es">Relaciones de las marchas adelante (desde la 1.ª).</summary>
    /// <summary xml:lang="zh">前进挡齿比（从 1 挡起）。</summary>
    /// <summary xml:lang="ko">전진 기어비(1단부터).</summary>
    /// <name ja="前進ギア比" en="Forward gear ratios" es="Relaciones de marchas adelante" zh="前进挡齿比" ko="전진 기어비"/>
    public LogicalScalar[]ForwardGearRatios=[LogicalScalar.ParseInvariant("2.85"),LogicalScalar.ParseInvariant("2.02"),LogicalScalar.ParseInvariant("1.35"),LogicalScalar.One];
    /// <summary>後退のギア比。</summary>
    /// <summary xml:lang="en">Reverse gear ratios.</summary>
    /// <summary xml:lang="es">Relaciones de marcha atrás.</summary>
    /// <summary xml:lang="zh">倒挡齿比。</summary>
    /// <summary xml:lang="ko">후진 기어비.</summary>
    /// <name ja="後退ギア比" en="Reverse gear ratios" es="Relaciones de marcha atrás" zh="倒挡齿比" ko="후진 기어비"/>
    public LogicalScalar[]ReverseGearRatios=[LogicalScalar.ParseInvariant("2.86")];
    /// <summary>この回転数(rpm)以上で 1 段上げる。</summary>
    /// <summary xml:lang="en">Shifts up one gear at or above this (rpm).</summary>
    /// <summary xml:lang="es">Sube una marcha a partir de estas revoluciones (rpm).</summary>
    /// <summary xml:lang="zh">达到该转速（rpm）以上时升一挡。</summary>
    /// <summary xml:lang="ko">이 회전수(rpm) 이상이면 한 단 올린다.</summary>
    /// <name ja="シフトアップ回転数" en="Change up RPM" es="RPM para subir marcha" zh="升挡转速" ko="업시프트 RPM"/>
    public LogicalScalar ChangeUpRpm=LogicalScalar.FromInt64(4500);
    /// <summary>この回転数(rpm)以下で 1 段下げる(1 速より下へは下げない)。</summary>
    /// <summary xml:lang="en">Shifts down one gear at or below this (rpm) (not below 1st).</summary>
    /// <summary xml:lang="es">Baja una marcha por debajo de estas revoluciones (rpm; no baja de la 1.ª).</summary>
    /// <summary xml:lang="zh">达到该转速（rpm）以下时降一挡（不低于 1 挡）。</summary>
    /// <summary xml:lang="ko">이 회전수(rpm) 이하이면 한 단 내린다(1단 아래로는 내리지 않는다).</summary>
    /// <name ja="シフトダウン回転数" en="Change down RPM" es="RPM para bajar marcha" zh="降挡转速" ko="다운시프트 RPM"/>
    public LogicalScalar ChangeDownRpm=LogicalScalar.FromInt64(2000);
    /// <summary>変速の間ニュートラルになる時間(秒)。</summary>
    /// <summary xml:lang="en">Time in neutral while shifting (s).</summary>
    /// <summary xml:lang="es">Tiempo en punto muerto durante el cambio (s).</summary>
    /// <summary xml:lang="zh">换挡期间处于空挡的时间（秒）。</summary>
    /// <summary xml:lang="ko">변속하는 동안 중립인 시간(초).</summary>
    /// <name ja="変速時間（秒）" en="Gear change time (s)" es="Tiempo de cambio (s)" zh="换挡时间（秒）" ko="변속 시간(초)"/>
    public LogicalScalar GearChangeTime=LogicalScalar.ParseInvariant("0.4");
    /// <summary>伝達の効率(0 から 1)。</summary>
    /// <summary xml:lang="en">Transmission efficiency (0 to 1).</summary>
    /// <summary xml:lang="es">Eficiencia de transmisión (0 a 1).</summary>
    /// <summary xml:lang="zh">传动效率（0 到 1）。</summary>
    /// <summary xml:lang="ko">전달 효율(0～1).</summary>
    /// <name ja="伝達効率" en="Efficiency" es="Eficiencia" zh="传动效率" ko="전달 효율"/>
    public LogicalScalar Efficiency=LogicalScalar.ParseInvariant("0.9");
}
/// <summary>UE の FVehicleSteeringConfig。</summary>
/// <name ja="操舵設定" en="Steering setup" es="Configuración de dirección" zh="转向设置" ko="스티어링 설정"/>
public struct VehicleSteeringSetup(){
    /// <name ja="操舵方式" en="Steering type" es="Tipo de dirección" zh="转向类型" ko="조향 방식"/>
    public VehicleSteeringType Type=VehicleSteeringType.AngleRatio;
    /// <summary><see cref="VehicleSteeringType.AngleRatio"/> で内側の車輪の角度に掛ける比。</summary>
    /// <summary xml:lang="en">Ratio applied to the inner wheel angle with <see cref="VehicleSteeringType.AngleRatio"/>.</summary>
    /// <summary xml:lang="es">Proporción aplicada al ángulo de la rueda interior con <see cref="VehicleSteeringType.AngleRatio"/>.</summary>
    /// <summary xml:lang="zh"><see cref="VehicleSteeringType.AngleRatio"/> 时乘到内侧车轮角度上的比例。</summary>
    /// <summary xml:lang="ko"><see cref="VehicleSteeringType.AngleRatio"/>에서 안쪽 바퀴 각도에 곱하는 비.</summary>
    /// <name ja="舵角の比率" en="Angle ratio" es="Relación de ángulo" zh="角度比" ko="각도 비율"/>
    public LogicalScalar AngleRatio=LogicalScalar.ParseInvariant("0.7");
    /// <summary>
    /// 速さ → ハンドルの効き(0 から 1)。横軸は UE のコードのとおりマイル毎時(UE の ProcessSteering が CmSToMPH で変換する。エディタの表示は km/h ではない)。
    /// 0 から最後の点までを 20 等分した 21 点で標本を取る。
    /// </summary>
    /// <summary xml:lang="en">Speed to steering effect (0 to 1). The horizontal axis is miles per hour as in the UE code (UE ProcessSteering converts with CmSToMPH; the editor label km/h is not it). 21 samples dividing 0 to the last point into 20.</summary>
    /// <summary xml:lang="es">Velocidad a efecto de dirección (0 a 1). El eje horizontal va en millas por hora como en el código de UE (ProcessSteering convierte con CmSToMPH; no es km/h como muestra el editor). 21 muestras dividiendo de 0 al último punto en 20.</summary>
    /// <summary xml:lang="zh">速度 → 转向效果（0 到 1）。横轴与 UE 代码一致为英里每小时（UE 的 ProcessSteering 用 CmSToMPH 换算；并非编辑器显示的 km/h）。将 0 到末点 20 等分取 21 个采样点。</summary>
    /// <summary xml:lang="ko">속도 → 핸들 효과(0～1). 가로축은 UE 코드대로 mph(UE의 ProcessSteering이 CmSToMPH로 변환, 에디터의 km/h 표시가 아님). 0부터 마지막 점까지 20등분한 21개 점을 표본으로 한다.</summary>
    /// <name ja="操舵カーブ" en="Steering curve" es="Curva de dirección" zh="转向曲线" ko="조향 커브"/>
    public VehicleCurveKey[] SteeringCurve=[new(0,1),new(20,LogicalScalar.ParseInvariant("0.8")),new(60,LogicalScalar.ParseInvariant("0.4")),new(120,LogicalScalar.ParseInvariant("0.3"))];
}
/// <summary>UE の ChaosVehicleWheel(1 種類の車輪とそのサスペンション)。</summary>
/// <name ja="車輪設定" en="Wheel setup" es="Configuración de rueda" zh="车轮设置" ko="휠 설정"/>
public struct VehicleWheelSetup(){
    /// <summary>車輪の半径(m)。</summary>
    /// <summary xml:lang="en">Wheel radius (m).</summary>
    /// <summary xml:lang="es">Radio de la rueda (m).</summary>
    /// <summary xml:lang="zh">车轮半径（米）。</summary>
    /// <summary xml:lang="ko">바퀴 반지름(m).</summary>
    /// <name ja="半径（m）" en="Radius (m)" es="Radio (m)" zh="半径（米）" ko="반지름(m)"/>
    public LogicalScalar Radius=LogicalScalar.ParseInvariant("0.32");
    /// <name ja="幅（m）" en="Width (m)" es="Anchura (m)" zh="宽度（米）" ko="너비(m)"/>
    public LogicalScalar Width=LogicalScalar.ParseInvariant("0.2");
    /// <summary>車輪の質量(kg)。回転の慣性 0.5 × 質量 × 半径² を決める。</summary>
    /// <summary xml:lang="en">Wheel mass (kg). Determines rotational inertia 0.5 × mass × radius².</summary>
    /// <summary xml:lang="es">Masa de la rueda (kg). Define la inercia de giro 0.5 × masa × radio².</summary>
    /// <summary xml:lang="zh">车轮质量（kg）。决定转动惯量 0.5 × 质量 × 半径²。</summary>
    /// <summary xml:lang="ko">바퀴 질량(kg). 회전 관성 0.5 × 질량 × 반지름²를 정한다.</summary>
    /// <name ja="質量（kg）" en="Mass (kg)" es="Masa (kg)" zh="质量（kg）" ko="질량(kg)"/>
    public LogicalScalar Mass=LogicalScalar.FromInt64(20);
    /// <summary>
    /// 横滑りの角(rad)に掛けて横の力(N)にする係数(N/rad)。UE のエディタの値 1000 は、内部で 10000 倍され cm の単位なので、ここでは 100 倍した 100000。
    /// </summary>
    /// <summary xml:lang="en">Coefficient multiplied by the slip angle (rad) to get lateral force (N/rad). The UE editor value 1000 is multiplied by 10000 internally in cm units, so here it is 100 times, 100000.</summary>
    /// <summary xml:lang="es">Coeficiente que multiplica el ángulo de deriva (rad) para obtener la fuerza lateral (N/rad). El valor 1000 del editor de UE se multiplica por 10000 en cm, así que aquí es 100 veces mayor: 100000.</summary>
    /// <summary xml:lang="zh">乘以侧偏角（rad）得到侧向力（N）的系数（N/rad）。UE 编辑器值 1000 在内部乘以 10000 且单位为 cm，因此这里为 100 倍的 100000。</summary>
    /// <summary xml:lang="ko">횡활각(rad)에 곱해 옆 힘(N)을 얻는 계수(N/rad). UE 에디터 값 1000은 내부에서 10000배되고 cm 단위이므로 여기서는 100배인 100000.</summary>
    /// <name ja="コーナリング剛性（N/rad）" en="Cornering stiffness (N/rad)" es="Rigidez en curva (N/rad)" zh="侧偏刚度（N/rad）" ko="코너링 강성(N/rad)"/>
    public LogicalScalar CorneringStiffness=LogicalScalar.FromInt64(100000);
    /// <summary>地面の摩擦 × 荷重に掛けて、出せる力の上限にする(UE の FrictionForceMultiplier)。</summary>
    /// <summary xml:lang="en">Multiplied by ground friction × load to set the force limit (FrictionForceMultiplier in UE).</summary>
    /// <summary xml:lang="es">Multiplicado por fricción × carga fija el límite de fuerza (FrictionForceMultiplier de UE).</summary>
    /// <summary xml:lang="zh">乘以地面摩擦 × 载荷，作为可输出力的上限（UE 的 FrictionForceMultiplier）。</summary>
    /// <summary xml:lang="ko">지면 마찰 × 하중에 곱해 낼 수 있는 힘의 상한으로 한다(UE의 FrictionForceMultiplier).</summary>
    /// <name ja="摩擦力の倍率" en="Friction force multiplier" es="Multiplicador de fricción" zh="摩擦力倍率" ko="마찰력 배율"/>
    public LogicalScalar FrictionForceMultiplier=LogicalScalar.FromInt64(2);
    /// <summary>摩擦の円で切られたときに掛ける比(UE の SideSlipModifier)。</summary>
    /// <summary xml:lang="en">Ratio applied when clipped by the friction circle (SideSlipModifier in UE).</summary>
    /// <summary xml:lang="es">Proporción aplicada cuando se recorta por el círculo de fricción (SideSlipModifier de UE).</summary>
    /// <summary xml:lang="zh">被摩擦圆限制时乘的比例（UE 的 SideSlipModifier）。</summary>
    /// <summary xml:lang="ko">마찰원에 잘렸을 때 곱하는 비(UE의 SideSlipModifier).</summary>
    /// <name ja="横滑り補正" en="Side slip modifier" es="Modificador de deslizamiento lateral" zh="侧滑系数" ko="횡슬립 보정"/>
    public LogicalScalar SideSlipModifier=LogicalScalar.One;
    /// <summary>車輪の周速と地面の速さの差がこれ(m/s)を超えると空転とみなし、自動変速を止める(UE の SlipThreshold 20 cm/s)。</summary>
    /// <summary xml:lang="en">If wheel surface speed differs from ground speed by more than this (m/s), it counts as wheelspin and stops automatic shifting (SlipThreshold 20 cm/s in UE).</summary>
    /// <summary xml:lang="es">Si la velocidad periférica difiere de la del suelo más que esto (m/s), se considera patinaje y se detiene el cambio automático (SlipThreshold 20 cm/s de UE).</summary>
    /// <summary xml:lang="zh">车轮圆周速度与地面速度之差超过该值（米/秒）时视为打滑，停止自动换挡（UE 的 SlipThreshold 20 cm/s）。</summary>
    /// <summary xml:lang="ko">바퀴 원주 속도와 지면 속도의 차가 이 값(m/s)을 넘으면 공회전으로 보고 자동 변속을 멈춘다(UE의 SlipThreshold 20 cm/s).</summary>
    /// <name ja="空転の判定速度（m/s）" en="Slip threshold (m/s)" es="Umbral de patinaje (m/s)" zh="打滑阈值（米/秒）" ko="슬립 임계값(m/s)"/>
    public LogicalScalar SlipThreshold=LogicalScalar.ParseInvariant("0.2");
    /// <summary>横の速さがこれ(m/s)を超えると横滑り(UE の SkidThreshold)。</summary>
    /// <summary xml:lang="en">Skidding when lateral speed exceeds this (m/s) (SkidThreshold in UE).</summary>
    /// <summary xml:lang="es">Hay derrape si la velocidad lateral supera esto (m/s) (SkidThreshold de UE).</summary>
    /// <summary xml:lang="zh">横向速度超过该值（米/秒）即为侧滑（UE 的 SkidThreshold）。</summary>
    /// <summary xml:lang="ko">옆 속도가 이 값(m/s)을 넘으면 횡슬립(UE의 SkidThreshold).</summary>
    /// <name ja="横滑りの判定速度（m/s）" en="Skid threshold (m/s)" es="Umbral de derrape (m/s)" zh="侧滑阈值（米/秒）" ko="스키드 임계값(m/s)"/>
    public LogicalScalar SkidThreshold=LogicalScalar.ParseInvariant("0.2");
    /// <summary>空転で増やせる角速度の上限(rad/s。UE の MaxWheelspinRotation)。</summary>
    /// <summary xml:lang="en">Upper limit of angular velocity gain from wheelspin (rad/s; MaxWheelspinRotation in UE).</summary>
    /// <summary xml:lang="es">Límite del aumento de velocidad angular por patinaje (rad/s; MaxWheelspinRotation de UE).</summary>
    /// <summary xml:lang="zh">打滑可增加的角速度上限（rad/s；UE 的 MaxWheelspinRotation）。</summary>
    /// <summary xml:lang="ko">공회전으로 늘릴 수 있는 각속도 상한(rad/s, UE의 MaxWheelspinRotation).</summary>
    /// <name ja="空転の角速度上限（rad/s）" en="Max wheelspin rotation (rad/s)" es="Giro máximo por patinaje (rad/s)" zh="打滑最大角速度（rad/s）" ko="최대 휠스핀 회전(rad/s)"/>
    public LogicalScalar MaxWheelspinRotation=LogicalScalar.FromInt64(30);
    /// <summary>最大の舵角(度。UE の MaxSteerAngle)。</summary>
    /// <summary xml:lang="en">Maximum steering angle (degrees; MaxSteerAngle in UE).</summary>
    /// <summary xml:lang="es">Ángulo de dirección máximo (grados; MaxSteerAngle de UE).</summary>
    /// <summary xml:lang="zh">最大转向角（度；UE 的 MaxSteerAngle）。</summary>
    /// <summary xml:lang="ko">최대 조향각(도, UE의 MaxSteerAngle).</summary>
    /// <name ja="最大舵角（度）" en="Max steer angle (deg)" es="Ángulo máximo de dirección (°)" zh="最大转向角（度）" ko="최대 조향각(도)"/>
    [Angle(AngleUnit.Degrees)]
    public LogicalScalar MaxSteerAngleDegrees=LogicalScalar.FromInt64(50);
    /// <summary>ブレーキの最大トルク(N·m)。</summary>
    /// <summary xml:lang="en">Maximum brake torque (N·m).</summary>
    /// <summary xml:lang="es">Par máximo de frenado (N·m).</summary>
    /// <summary xml:lang="zh">刹车最大扭矩（N·m）。</summary>
    /// <summary xml:lang="ko">브레이크 최대 토크(N·m).</summary>
    /// <name ja="最大ブレーキトルク（N·m）" en="Max brake torque (N·m)" es="Par de frenado máximo (N·m)" zh="最大制动扭矩（N·m）" ko="최대 브레이크 토크(N·m)"/>
    public LogicalScalar MaxBrakeTorque=LogicalScalar.FromInt64(1500);
    /// <summary>ハンドブレーキの最大トルク(N·m)。</summary>
    /// <summary xml:lang="en">Maximum handbrake torque (N·m).</summary>
    /// <summary xml:lang="es">Par máximo del freno de mano (N·m).</summary>
    /// <summary xml:lang="zh">手刹最大扭矩（N·m）。</summary>
    /// <summary xml:lang="ko">핸드브레이크 최대 토크(N·m).</summary>
    /// <name ja="最大手ブレーキトルク（N·m）" en="Max handbrake torque (N·m)" es="Par máximo del freno de mano (N·m)" zh="最大手刹扭矩（N·m）" ko="최대 핸드브레이크 토크(N·m)"/>
    public LogicalScalar MaxHandbrakeTorque=LogicalScalar.FromInt64(3000);
    /// <name ja="ブレーキが効く" en="Affected by brake" es="Afectada por el freno" zh="受刹车影响" ko="브레이크 적용"/>
    public bool AffectedByBrake=true;
    /// <name ja="ハンドブレーキが効く" en="Affected by handbrake" es="Afectada por el freno de mano" zh="受手刹影响" ko="핸드브레이크 적용"/>
    public bool AffectedByHandbrake;
    /// <name ja="操舵する" en="Affected by steering" es="Afectada por la dirección" zh="受转向影响" ko="조향 적용"/>
    public bool AffectedBySteering=true;
    /// <summary>駆動輪か。<see cref="VehicleSetup.Differential"/> が前輪・後輪・四輪のときはそれが優先する(UE の IsWheelPowered)。</summary>
    /// <summary xml:lang="en">Whether it is a driven wheel. When <see cref="VehicleSetup.Differential"/> is front, rear or all wheel drive, that takes precedence (IsWheelPowered in UE).</summary>
    /// <summary xml:lang="es">Si es rueda motriz. Cuando <see cref="VehicleSetup.Differential"/> es delantera, trasera o total, tiene prioridad (IsWheelPowered de UE).</summary>
    /// <summary xml:lang="zh">是否为驱动轮。当 <see cref="VehicleSetup.Differential"/> 为前驱、后驱或四驱时以其为准（UE 的 IsWheelPowered）。</summary>
    /// <summary xml:lang="ko">구동 바퀴인지. <see cref="VehicleSetup.Differential"/>가 전륜, 후륜, 사륜일 때는 그것이 우선한다(UE의 IsWheelPowered).</summary>
    /// <name ja="駆動する" en="Affected by engine" es="Afectada por el motor" zh="受发动机驱动" ko="엔진 구동"/>
    public bool AffectedByEngine;
    /// <summary>サスペンションが縮める長さ(m。UE の SuspensionMaxRaise)。光線は休みの位置のこれだけ上から飛ばす。</summary>
    /// <summary xml:lang="en">Length the suspension compresses (m; SuspensionMaxRaise in UE). The ray starts this far above the rest position.</summary>
    /// <summary xml:lang="es">Longitud que se comprime la suspensión (m; SuspensionMaxRaise de UE). El rayo sale desde esta altura sobre el reposo.</summary>
    /// <summary xml:lang="zh">悬架压缩的长度（米；UE 的 SuspensionMaxRaise）。射线从静止位置上方该距离处发射。</summary>
    /// <summary xml:lang="ko">서스펜션이 압축되는 길이(m, UE의 SuspensionMaxRaise). 광선은 정지 위치에서 이만큼 위에서 쏜다.</summary>
    /// <name ja="最大の縮み（m）" en="Suspension max raise (m)" es="Recorrido máximo de compresión (m)" zh="悬架最大上抬（米）" ko="서스펜션 최대 상승(m)"/>
    public LogicalScalar SuspensionMaxRaise=LogicalScalar.ParseInvariant("0.1");
    /// <summary>サスペンションが伸びる長さ(m。UE の SuspensionMaxDrop)。</summary>
    /// <summary xml:lang="en">Length the suspension extends (m; SuspensionMaxDrop in UE).</summary>
    /// <summary xml:lang="es">Longitud que se extiende la suspensión (m; SuspensionMaxDrop de UE).</summary>
    /// <summary xml:lang="zh">悬架伸展的长度（米；UE 的 SuspensionMaxDrop）。</summary>
    /// <summary xml:lang="ko">서스펜션이 늘어나는 길이(m, UE의 SuspensionMaxDrop).</summary>
    /// <name ja="最大の伸び（m）" en="Suspension max drop (m)" es="Recorrido máximo de extensión (m)" zh="悬架最大下垂（米）" ko="서스펜션 최대 하강(m)"/>
    public LogicalScalar SuspensionMaxDrop=LogicalScalar.ParseInvariant("0.1");
    /// <summary>ばね定数(N/m)。UE のエディタの値(250)は N/cm なので 100 倍する。</summary>
    /// <summary xml:lang="en">Spring constant (N/m). The UE editor value (250) is N/cm, so multiply by 100.</summary>
    /// <summary xml:lang="es">Constante del muelle (N/m). El valor del editor de UE (250) está en N/cm, así que se multiplica por 100.</summary>
    /// <summary xml:lang="zh">弹簧常数（N/m）。UE 编辑器值（250）单位为 N/cm，需乘以 100。</summary>
    /// <summary xml:lang="ko">스프링 상수(N/m). UE 에디터 값(250)은 N/cm이므로 100배한다.</summary>
    /// <name ja="ばね定数（N/m）" en="Spring rate (N/m)" es="Constante del muelle (N/m)" zh="弹簧刚度（N/m）" ko="스프링 상수(N/m)"/>
    public LogicalScalar SpringRate=LogicalScalar.FromInt64(25000);
    /// <summary>ばねの予圧(N)。UE の力で押すサスペンションでは使われない値で、ここでも使わない(UE の制約のサスペンションの値)。</summary>
    /// <summary xml:lang="en">Spring preload (N). Not used by the force-based suspension in UE, and not used here either (a value for the UE constraint suspension).</summary>
    /// <summary xml:lang="es">Precarga del muelle (N). No la usa la suspensión por fuerzas de UE ni esta (es un valor de la suspensión por restricciones de UE).</summary>
    /// <summary xml:lang="zh">弹簧预载（N）。UE 的施力式悬架不使用该值，这里也不使用（属于 UE 约束式悬架的值）。</summary>
    /// <summary xml:lang="ko">스프링 예압(N). UE의 힘 방식 서스펜션에서는 쓰지 않으며 여기서도 쓰지 않는다(UE 구속 서스펜션의 값).</summary>
    /// <name ja="ばねの予圧（N）" en="Spring preload (N)" es="Precarga del muelle (N)" zh="弹簧预载（N）" ko="스프링 프리로드(N)"/>
    public LogicalScalar SpringPreload=LogicalScalar.FromInt64(5000);
    /// <summary>減衰比(0 で減衰なし、1 で臨界減衰)。減衰係数は 比 × 2 × √(ばね定数 × ばね上の質量)。</summary>
    /// <summary xml:lang="en">Damping ratio (0 none, 1 critical). The damping coefficient is ratio × 2 × √(spring constant × sprung mass).</summary>
    /// <summary xml:lang="es">Relación de amortiguamiento (0 sin, 1 crítico). El coeficiente es relación × 2 × √(constante × masa suspendida).</summary>
    /// <summary xml:lang="zh">阻尼比（0 无阻尼，1 临界阻尼）。阻尼系数为 比 × 2 × √(弹簧常数 × 簧上质量)。</summary>
    /// <summary xml:lang="ko">감쇠비(0은 감쇠 없음, 1은 임계 감쇠). 감쇠 계수는 비 × 2 × √(스프링 상수 × 스프링 위 질량).</summary>
    /// <name ja="減衰比" en="Suspension damping ratio" es="Amortiguación relativa" zh="悬架阻尼比" ko="서스펜션 감쇠비"/>
    public LogicalScalar SuspensionDampingRatio=LogicalScalar.ParseInvariant("0.5");
    /// <summary>車輪の荷重を、ばねの力と静止の荷重のどちらに寄せるか(1 でばねの力だけ。UE の WheelLoadRatio)。</summary>
    /// <summary xml:lang="en">Whether the wheel load leans toward spring force or static load (1 is spring force only; WheelLoadRatio in UE).</summary>
    /// <summary xml:lang="es">Si la carga de la rueda se inclina a la fuerza del muelle o a la carga estática (1 solo muelle; WheelLoadRatio de UE).</summary>
    /// <summary xml:lang="zh">车轮载荷偏向弹簧力还是静止载荷（1 为仅弹簧力；UE 的 WheelLoadRatio）。</summary>
    /// <summary xml:lang="ko">바퀴 하중을 스프링 힘과 정지 하중 중 어느 쪽에 맞출지(1이면 스프링 힘만, UE의 WheelLoadRatio).</summary>
    /// <name ja="荷重の配分比" en="Wheel load ratio" es="Proporción de carga de rueda" zh="车轮载荷比" ko="휠 하중 비율"/>
    public LogicalScalar WheelLoadRatio=LogicalScalar.ParseInvariant("0.5");
    /// <summary>同じ車軸の左右の荷重の差に掛けて戻す力にする(UE の RollbarScaling)。</summary>
    /// <summary xml:lang="en">Multiplied by the load difference between left and right of an axle to make a restoring force (RollbarScaling in UE).</summary>
    /// <summary xml:lang="es">Multiplica la diferencia de carga entre los lados de un eje para generar la fuerza de retorno (RollbarScaling de UE).</summary>
    /// <summary xml:lang="zh">乘以同一车轴左右载荷差得到回正力（UE 的 RollbarScaling）。</summary>
    /// <summary xml:lang="ko">같은 차축 좌우 하중 차에 곱해 되돌리는 힘으로 한다(UE의 RollbarScaling).</summary>
    /// <name ja="ロールバーの効き" en="Rollbar scaling" es="Escala de barra estabilizadora" zh="防倾杆系数" ko="롤바 배율"/>
    public LogicalScalar RollbarScaling=LogicalScalar.ParseInvariant("0.15");
}
/// <summary>UE の FVehicleInputRateConfig。入力の値は 1 秒にこれだけしか変わらない。</summary>
/// <name ja="入力の変化速度" en="Input rate" es="Velocidad de entrada" zh="输入速率" ko="입력 속도"/>
public struct VehicleInputRate{
    /// <summary>絶対値が増えるときの速さ(1/s)。</summary>
    /// <summary xml:lang="en">Rate when the absolute value increases (1/s).</summary>
    /// <summary xml:lang="es">Velocidad cuando aumenta el valor absoluto (1/s).</summary>
    /// <summary xml:lang="zh">绝对值增大时的速率（1/s）。</summary>
    /// <summary xml:lang="ko">절댓값이 늘 때의 속도(1/s).</summary>
    /// <name ja="増える速さ（1/s）" en="Rise rate (1/s)" es="Velocidad de subida (1/s)" zh="上升速率（1/s）" ko="증가 속도(1/s)"/>
    public LogicalScalar RiseRate;
    /// <summary>絶対値が減るときの速さ(1/s)。</summary>
    /// <summary xml:lang="en">Rate when the absolute value decreases (1/s).</summary>
    /// <summary xml:lang="es">Velocidad cuando disminuye el valor absoluto (1/s).</summary>
    /// <summary xml:lang="zh">绝对值减小时的速率（1/s）。</summary>
    /// <summary xml:lang="ko">절댓값이 줄 때의 속도(1/s).</summary>
    /// <name ja="減る速さ（1/s）" en="Fall rate (1/s)" es="Velocidad de bajada (1/s)" zh="下降速率（1/s）" ko="감소 속도(1/s)"/>
    public LogicalScalar FallRate;
    /// <name ja="入力カーブ" en="Input curve" es="Curva de entrada" zh="输入曲线" ko="입력 커브"/>
    public VehicleInputCurve Curve;
    public VehicleInputRate(LogicalScalar RiseRate,LogicalScalar FallRate,VehicleInputCurve Curve){
        this.RiseRate=RiseRate;
        this.FallRate=FallRate;
        this.Curve=Curve;
    }
}
/// <summary>UE の FRichCurve の 1 点(線形の補間)。</summary>
/// <name ja="カーブの点" en="Curve key" es="Clave de curva" zh="曲线关键点" ko="커브 키"/>
public struct VehicleCurveKey{
    /// <name ja="横軸の値" en="Time" es="Tiempo" zh="时间" ko="시간"/>
    public LogicalScalar Time;
    /// <name ja="値" en="Value" es="Valor" zh="值" ko="값"/>
    public LogicalScalar Value;
    public VehicleCurveKey(LogicalScalar Time,LogicalScalar Value){
        this.Time=Time;
        this.Value=Value;
    }
}
/// <summary>UE の EInputFunctionType(ユーザー定義の曲線は無い)。</summary>
public enum VehicleInputCurve{
    /// <name ja="線形" en="Linear" es="Lineal" zh="线性" ko="선형"/>
    Linear,
    /// <name ja="2乗" en="Squared" es="Cuadrática" zh="平方" ko="제곱"/>
    Squared,
}
/// <summary>UE の ESteeringType。</summary>
public enum VehicleSteeringType{
    /// <name ja="単一角度" en="Single angle" es="Ángulo único" zh="单一角度" ko="단일 각도"/>
    SingleAngle,
    /// <name ja="角度比" en="Angle ratio" es="Relación de ángulo" zh="角度比" ko="각도 비율"/>
    AngleRatio,
    /// <name ja="アッカーマン" en="Ackermann" es="Ackermann" zh="阿克曼" ko="아커만"/>
    Ackermann,
}
/// <summary>UE の EVehicleDifferential。</summary>
public enum VehicleDifferential{
    /// <name ja="未定義" en="Undefined" es="Sin definir" zh="未定义" ko="미정의"/>
    Undefined,
    /// <name ja="全輪駆動" en="All wheel drive" es="Tracción total" zh="全轮驱动" ko="사륜구동(AWD)"/>
    AllWheelDrive,
    /// <name ja="前輪駆動" en="Front wheel drive" es="Tracción delantera" zh="前轮驱动" ko="앞바퀴 굴림"/>
    FrontWheelDrive,
    /// <name ja="後輪駆動" en="Rear wheel drive" es="Tracción trasera" zh="后轮驱动" ko="뒷바퀴 굴림"/>
    RearWheelDrive,
}
