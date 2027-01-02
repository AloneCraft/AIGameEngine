using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Input;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Runtime.Character;
/// <summary>
/// プレイヤーの制御回転（Unrealコントローラーの回転）を、キャラクタールート上の度数で表す。
/// Yaw 0は+F方向を向き、+R側へ増加する。Pitchが正なら上を向く。プレゼンテーションデータであり、視点入力でフレームごとに変化する。
/// 移動処理はカメラ相対の方向を作るため、このYawを読む。
/// </summary>
/// <name ja="視点の角度" en="View angles" es="Ángulos de vista" zh="视角" ko="시점 각도"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,13)]
public struct ViewAngles(){
    /// <name ja="左右の向き" en="Yaw" es="Guiñada" zh="偏航角" ko="요"/>
    [Angle(AngleUnit.Degrees)]
    public float YawDegrees=0f;
    /// <name ja="上下の向き" en="Pitch" es="Cabeceo" zh="俯仰角" ko="피치"/>
    [Angle(AngleUnit.Degrees)]
    public float PitchDegrees=0f;
    /// <name ja="下向きの限界" en="Min pitch" es="Cabeceo mínimo" zh="最小俯仰角" ko="최소 피치"/>
    [Angle(AngleUnit.Degrees)]
    public float MinPitchDegrees=-89f;
    /// <name ja="上向きの限界" en="Max pitch" es="Cabeceo máximo" zh="最大俯仰角" ko="최대 피치"/>
    [Angle(AngleUnit.Degrees)]
    public float MaxPitchDegrees=89f;
    /// <summary>この視点の「上」。ワールドの+Uを、キャラクターの今の「上」へ移す回転で、移動の処理が毎tick書く。キャラクターでなければ、まっすぐのまま。</summary>
    /// <summary xml:lang="en">The 'up' of this view. A rotation taking world +U to the character's current up, written by movement every tick. Stays upright for non-characters.</summary>
    /// <summary xml:lang="es">El 'arriba' de esta vista. Rotación que lleva el +U del mundo al arriba actual del personaje; el movimiento la escribe en cada tick. Sin personaje, queda recta.</summary>
    /// <summary xml:lang="zh">此视角的“上方”。将世界 +U 旋转到角色当前上方的旋转，由移动处理每 tick 写入。非角色时保持竖直。</summary>
    /// <summary xml:lang="ko">이 시점의 '위'. 월드의 +U를 캐릭터의 현재 위로 옮기는 회전이며 이동 처리가 매 틱 씁니다. 캐릭터가 아니면 똑바로 유지됩니다.</summary>
    /// <name ja="上方向の傾き" en="Up tilt" es="Inclinación del eje vertical" zh="上方向倾斜" ko="위 방향 기울기"/>
    public LogicalQuaternion Tilt=LogicalQuaternion.Identity;
    /// <summary>この視点へ、今フレームの視点入力(turns)を足す。Xは右へ、Yは上へ。上下の制限は<see cref="MinPitchDegrees"/>と<see cref="MaxPitchDegrees"/>(ADR-0077)。</summary>
    public void Turn(Look Look)=>PlayerControl.AddLook(ref this,Look.X*360f,Look.Y*360f);
    /// <summary>移動入力(Xは右、Yは前)を、この視点の向きを基準にした、今の「上」に直角なワールドの方向にする。長さは1に丸められる(ADR-0077)。</summary>
    public readonly Logical.Vector3 Planar(Stick Move)=>PlayerControl.MoveDirection(this,Move.X,Move.Y);
}
/// <summary>
/// キャラクタールートの直接の子であるカメラを、親の<see cref="ViewAngles"/>回転の後方へ配置する。
/// UnrealのbUsePawnControlRotationを有効にしたSpringArmComponentと同様、ピボットからスイープするプローブ球で障害物に応じてアームを短くする。
/// </summary>
/// <name ja="軌道カメラ" en="Orbit camera" es="Cámara orbital" zh="环绕摄像机" ko="오빗 카메라"/>
[SceneComponentOrder(SceneComponentCategory.Camera,1)]
public struct OrbitCamera(){
    /// <summary>親のローカル座標系でのピボット位置（Unrealのスプリングアーム相対位置）。</summary>
    /// <summary xml:lang="en">Pivot position in the parent's local space (the relative location of Unreal's spring arm).</summary>
    /// <summary xml:lang="es">Posición del pivote en el espacio local del padre (posición relativa del brazo de resorte de Unreal).</summary>
    /// <summary xml:lang="zh">父级局部坐标系中的枢轴位置（Unreal 弹簧臂的相对位置）。</summary>
    /// <summary xml:lang="ko">부모의 로컬 좌표계에서의 피벗 위치(Unreal 스프링 암의 상대 위치).</summary>
    /// <name ja="ピボット" en="Pivot" es="Pivote" zh="枢轴点" ko="피벗"/>
    public Logical.Vector3 Pivot=Logical.Vector3.Zero;
    /// <name ja="アームの長さ" en="Arm length" es="Longitud del brazo" zh="臂长" ko="암 길이"/>
    public LogicalScalar Distance=LogicalScalar.FromSingle(3f);
    /// <name ja="プローブ半径" en="Probe size" es="Tamaño de sonda" zh="探针大小" ko="프로브 크기"/>
    public LogicalScalar Radius=LogicalScalar.ParseInvariant("0.12");
    /// <name ja="衝突を調べる" en="Collision test" es="Prueba de colisión" zh="碰撞测试" ko="충돌 테스트"/>
    public bool Collide=true;
    /// <name ja="衝突する層" en="Collides with" es="Colisiona con" zh="碰撞层" ko="충돌 대상 레이어"/>
    public PhysicsLayerMask CollidesWith=PhysicsLayerMask.All;
    /// <summary>
    /// アーム先端からカメラ自身の座標系（R、U、F）で表したカメラのオフセット（UEのSocketOffset）。
    /// 障害物に応じてアームを短くした後に加えるため、プローブはアーム本体に沿って移動する。
    /// </summary>
    /// <summary xml:lang="en">Camera offset from the arm tip, expressed in the camera's own space (R, U, F) (UE SocketOffset). It is added after the arm is shortened by obstacles, so the probe travels along the arm itself.</summary>
    /// <summary xml:lang="es">Desplazamiento de la cámara desde la punta del brazo, en el espacio propio de la cámara (R, U, F) (SocketOffset de UE). Se suma después de acortar el brazo por obstáculos, así que la sonda recorre el brazo.</summary>
    /// <summary xml:lang="zh">以摄像机自身坐标系（R、U、F）表示的、相对臂末端的偏移（UE 的 SocketOffset）。在因障碍物缩短臂之后才叠加，因此探针沿臂本体移动。</summary>
    /// <summary xml:lang="ko">카메라 자체 좌표계(R, U, F)로 나타낸 암 끝에서의 카메라 오프셋(UE의 SocketOffset). 장애물에 따라 암을 줄인 뒤 더하므로 프로브는 암 본체를 따라 이동합니다.</summary>
    /// <name ja="ソケットオフセット" en="Socket offset" es="Desplazamiento del socket" zh="插槽偏移" ko="소켓 오프셋"/>
    public Logical.Vector3 SocketOffset=Logical.Vector3.Zero;
    /// <summary>UEのCameraLagSpeed（毎秒、ADR-0078/M0107）。残り距離に対して毎秒この割合だけ、アームのピボットを目標へ近づける。0なら即座に追従。</summary>
    /// <summary xml:lang="en">UE CameraLagSpeed (per second, ADR-0078/M0107). The arm pivot moves toward the target by this rate of the remaining distance each second. 0 follows immediately.</summary>
    /// <summary xml:lang="es">CameraLagSpeed de UE (por segundo, ADR-0078/M0107). El pivote del brazo se acerca al objetivo en esta proporción de la distancia restante cada segundo. 0 sigue al instante.</summary>
    /// <summary xml:lang="zh">UE 的 CameraLagSpeed（每秒，ADR-0078/M0107）。臂的枢轴每秒按剩余距离的此比例靠近目标。0 为立即跟随。</summary>
    /// <summary xml:lang="ko">UE의 CameraLagSpeed(초당, ADR-0078/M0107). 암의 피벗이 매초 남은 거리의 이 비율만큼 목표에 다가갑니다. 0이면 즉시 따라갑니다.</summary>
    /// <name ja="位置の遅れ速度" en="Camera lag speed" es="Velocidad de retardo" zh="摄像机延迟速度" ko="카메라 랙 속도"/>
    public LogicalScalar Lag=LogicalScalar.Zero;
    /// <summary>UEのCameraLagMaxTimeStep（秒）。これより長いフレームをこの長さのステップに分割して遅延させ、フレームレートへの依存を防ぐ。</summary>
    /// <summary xml:lang="en">UE CameraLagMaxTimeStep (seconds). Longer frames are split into steps of this length for the lag, preventing frame-rate dependence.</summary>
    /// <summary xml:lang="es">CameraLagMaxTimeStep de UE (segundos). Los fotogramas más largos se dividen en pasos de esta duración para evitar depender de la frecuencia de fotogramas.</summary>
    /// <summary xml:lang="zh">UE 的 CameraLagMaxTimeStep（秒）。更长的帧按此长度分步做延迟，避免依赖帧率。</summary>
    /// <summary xml:lang="ko">UE의 CameraLagMaxTimeStep(초). 이보다 긴 프레임은 이 길이의 단계로 나눠 지연시켜 프레임 속도 의존을 막습니다.</summary>
    /// <name ja="遅れの最大時間刻み" en="Camera lag max time step" es="Paso máximo del retardo" zh="延迟最大时间步长" ko="랙 최대 타임 스텝"/>
    public LogicalScalar LagMaxTimeStep=LogicalScalar.FromSingle(1f/60f);
    /// <summary>UEのCameraLagMaxDistance（m）。ピボットが遅れてよい最大距離。0は制限なし。</summary>
    /// <summary xml:lang="en">UE CameraLagMaxDistance (m). Maximum distance the pivot may lag behind. 0 means no limit.</summary>
    /// <summary xml:lang="es">CameraLagMaxDistance de UE (m). Distancia máxima que el pivote puede quedarse atrás. 0 = sin límite.</summary>
    /// <summary xml:lang="zh">UE 的 CameraLagMaxDistance（米）。枢轴允许落后的最大距离。0 表示无限制。</summary>
    /// <summary xml:lang="ko">UE의 CameraLagMaxDistance(m). 피벗이 뒤처질 수 있는 최대 거리. 0은 제한 없음.</summary>
    /// <name ja="遅れの最大距離" en="Camera lag max distance" es="Distancia máxima de retardo" zh="延迟最大距离" ko="랙 최대 거리"/>
    public LogicalScalar LagMaxDistance=LogicalScalar.Zero;
    /// <summary>UEのCameraRotationLagSpeed（毎秒）。ビュー回転を制御回転へ近づける速度（slerp）。0なら即座に追従。</summary>
    /// <summary xml:lang="en">UE CameraRotationLagSpeed (per second). Speed at which the view rotation approaches the control rotation (slerp). 0 follows immediately.</summary>
    /// <summary xml:lang="es">CameraRotationLagSpeed de UE (por segundo). Velocidad con la que la rotación de vista se acerca a la de control (slerp). 0 sigue al instante.</summary>
    /// <summary xml:lang="zh">UE 的 CameraRotationLagSpeed（每秒）。视图旋转靠近控制旋转的速度（slerp）。0 为立即跟随。</summary>
    /// <summary xml:lang="ko">UE의 CameraRotationLagSpeed(초당). 뷰 회전이 컨트롤 회전에 다가가는 속도(slerp). 0이면 즉시 따라갑니다.</summary>
    /// <name ja="回転の遅れ速度" en="Camera rotation lag speed" es="Velocidad de retardo de rotación" zh="摄像机旋转延迟速度" ko="카메라 회전 랙 속도"/>
    public LogicalScalar RotationLag=LogicalScalar.Zero;
}
/// <summary>前フレームからラグのあるスプリングアームが保持する値（<see cref="OrbitCamera.Lag"/>、<see cref="OrbitCamera.RotationLag"/>）。スナップショットには含めない。</summary>
public struct OrbitCameraRuntime:IRuntimeComponent<OrbitCamera>{
    public Logical.Vector3 Pivot;
    public System.Numerics.Quaternion Rotation;
    public bool HasPrevious;
}
