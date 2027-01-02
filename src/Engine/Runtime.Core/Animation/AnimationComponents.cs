using System.Numerics;
using AIGameEngine.Entities;
namespace AIGameEngine.Runtime.Animation;
/// <summary>
/// このノードに配置する、スキニングされた glTF（ADR-0066）。ファイルにはスキンを正確に1つ含める。スキニング対象プリミティブはスケルトンの姿勢に従い、それ以外のプリミティブは glTF での
/// 配置を保つ。アニメーターがなければメッシュはバインド姿勢のまま。
/// </summary>
/// <name ja="スケルタルメッシュ" en="Skeletal mesh" es="Malla esquelética" zh="骨骼网格体" ko="스켈레탈 메시"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,2)]
public struct SkeletalMesh{
    /// <name ja="アセット" en="Asset" es="Asset" zh="资产" ko="애셋"/>
    public string AssetPath;
}
/// <summary><see cref="SkeletalMesh"/> のスケルトンと最新のスキニングパレット。</summary>
public struct SkeletalMeshRuntime:IRuntimeComponent<SkeletalMesh>{
    public Skeleton?Skeleton;
    /// <summary>関節ごとの逆バインド行列 × 関節モデル行列（行ベクトル）。アニメーターが姿勢を書き込むまでは単位行列。</summary>
    public Matrix4x4[]?Palette;
    public Matrix4x4[]?Model;
    /// <summary>この描画フレームの姿勢（親から見た値）。動きを決める部品が書き、制御リグや物理がその後で直す。動きが無ければ静止した姿勢。</summary>
    public JointPose[]?Pose;
    /// <summary>動きの部品が無いときの姿勢。毎フレーム、静止した姿勢に戻す。</summary>
    internal JointPose[]?RestPose;
    internal (int Mesh,Windows.MorphedMesh Shape)[]?Morphs;
    /// <summary>この描画フレームに集めた <see cref="RigGoal"/>。</summary>
    internal List<(RigGoal Goal,Vector3 Place,Quaternion Turn)>?Goals;
    public string?Error;
}
/// <summary>
/// <see cref="SkeletalMesh"/> ノードで使う、Unreal ThirdPerson の非武装移動グラフ（<see cref="LocomotionStateMachine"/>、
/// ABP_Unarmed）。ゲーム側は入力（<see cref="Speed"/>、<see cref="Direction"/>、<see cref="ShouldMove"/>、
/// <see cref="Falling"/>、<see cref="VerticalSpeed"/>）を毎フレーム書き込む。Blueprint の BlueprintUpdateAnimation と
/// 同様に、エンジンの <c>LocomotionObserver</c> がキャラクターの移動から設定することもできる。速度はブレンドスペースのサンプル点（m/s）。<see cref="Walk"/>
///  と <see cref="Jog"/> は前進クリップ。各モードの他の7方向は省略可能で、方向別クリップがなければ前進クリップを使う。
/// </summary>
/// <name ja="移動アニメーション" en="Locomotion" es="Locomoción" zh="移动动画" ko="로코모션"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,3)]
public struct Locomotion(){
    /// <name ja="待機" en="Idle" es="Reposo" zh="待机" ko="대기"/>
    public string Idle="";
    /// <name ja="歩き（前）" en="Walk forward" es="Caminar adelante" zh="向前行走" ko="앞으로 걷기"/>
    public string Walk="";
    /// <name ja="歩き（右前）" en="Walk forward right" es="Caminar adelante derecha" zh="向右前行走" ko="오른쪽 앞으로 걷기"/>
    public string WalkForwardRight="";
    /// <name ja="歩き（右）" en="Walk right" es="Caminar a la derecha" zh="向右行走" ko="오른쪽으로 걷기"/>
    public string WalkRight="";
    /// <name ja="歩き（右後ろ）" en="Walk backward right" es="Caminar atrás derecha" zh="向右后行走" ko="오른쪽 뒤로 걷기"/>
    public string WalkBackwardRight="";
    /// <name ja="歩き（後ろ）" en="Walk backward" es="Caminar atrás" zh="向后行走" ko="뒤로 걷기"/>
    public string WalkBackward="";
    /// <name ja="歩き（左後ろ）" en="Walk backward left" es="Caminar atrás izquierda" zh="向左后行走" ko="왼쪽 뒤로 걷기"/>
    public string WalkBackwardLeft="";
    /// <name ja="歩き（左）" en="Walk left" es="Caminar a la izquierda" zh="向左行走" ko="왼쪽으로 걷기"/>
    public string WalkLeft="";
    /// <name ja="歩き（左前）" en="Walk forward left" es="Caminar adelante izquierda" zh="向左前行走" ko="왼쪽 앞으로 걷기"/>
    public string WalkForwardLeft="";
    /// <name ja="小走り（前）" en="Jog forward" es="Trotar adelante" zh="向前慢跑" ko="앞으로 조깅"/>
    public string Jog="";
    /// <name ja="小走り（右前）" en="Jog forward right" es="Trotar adelante derecha" zh="向右前慢跑" ko="오른쪽 앞으로 조깅"/>
    public string JogForwardRight="";
    /// <name ja="小走り（右）" en="Jog right" es="Trotar a la derecha" zh="向右慢跑" ko="오른쪽으로 조깅"/>
    public string JogRight="";
    /// <name ja="小走り（右後ろ）" en="Jog backward right" es="Trotar atrás derecha" zh="向右后慢跑" ko="오른쪽 뒤로 조깅"/>
    public string JogBackwardRight="";
    /// <name ja="小走り（後ろ）" en="Jog backward" es="Trotar atrás" zh="向后慢跑" ko="뒤로 조깅"/>
    public string JogBackward="";
    /// <name ja="小走り（左後ろ）" en="Jog backward left" es="Trotar atrás izquierda" zh="向左后慢跑" ko="왼쪽 뒤로 조깅"/>
    public string JogBackwardLeft="";
    /// <name ja="小走り（左）" en="Jog left" es="Trotar a la izquierda" zh="向左慢跑" ko="왼쪽으로 조깅"/>
    public string JogLeft="";
    /// <name ja="小走り（左前）" en="Jog forward left" es="Trotar adelante izquierda" zh="向左前慢跑" ko="왼쪽 앞으로 조깅"/>
    public string JogForwardLeft="";
    /// <name ja="ジャンプ" en="Jump" es="Salto" zh="跳跃" ko="점프"/>
    public string Jump="";
    /// <name ja="落下" en="Fall" es="Caída" zh="下落" ko="낙하"/>
    public string Fall="";
    /// <name ja="着地" en="Land" es="Aterrizaje" zh="着陆" ko="착지"/>
    public string Land="";
    /// <name ja="歩きの速さ" en="Walk speed" es="Velocidad al caminar" zh="行走速度" ko="걷기 속도"/>
    public float WalkSpeed=3f;
    /// <name ja="小走りの速さ" en="Jog speed" es="Velocidad de trote" zh="慢跑速度" ko="조깅 속도"/>
    public float JogSpeed=6f;
    /// <summary>ブレンドスペースで目標重みに近づく速度（1秒あたり、UE の TargetWeightInterpolationSpeedPerSec）。</summary>
    /// <name ja="ウェイト補間速度" en="Weight interpolation speed" es="Velocidad de interpolación de peso" zh="权重插值速度" ko="가중치 보간 속도"/>
    /// <summary xml:lang="en">Speed at which the blend space approaches the target weights (per second, UE TargetWeightInterpolationSpeedPerSec).</summary>
    /// <summary xml:lang="es">Velocidad con la que el blend space se acerca a los pesos objetivo (por segundo, TargetWeightInterpolationSpeedPerSec de UE).</summary>
    /// <summary xml:lang="zh">混合空间趋近目标权重的速度（每秒，UE 的 TargetWeightInterpolationSpeedPerSec）。</summary>
    /// <summary xml:lang="ko">블렌드 스페이스에서 목표 가중치에 다가가는 속도(초당, UE의 TargetWeightInterpolationSpeedPerSec).</summary>
    public float BlendWeightSpeed=LocomotionStateMachine.WeightInterpolationSpeed;
    /// <summary>このフレームの水平移動速度（m/s）。</summary>
    /// <name ja="移動速度" en="Ground speed" es="Velocidad en el suelo" zh="地面速度" ko="지면 속도"/>
    /// <summary xml:lang="en">Horizontal movement speed this frame (m/s).</summary>
    /// <summary xml:lang="es">Velocidad de desplazamiento horizontal en este fotograma (m/s).</summary>
    /// <summary xml:lang="zh">本帧的水平移动速度（m/s）。</summary>
    /// <summary xml:lang="ko">이 프레임의 수평 이동 속도(m/s).</summary>
    public float Speed=0f;
    /// <summary>ボディの前方から速度方向までの符号付き角度（度、−180～180）。Right クリップが進む側（+F を向いているときの +R 側）を正とする。</summary>
    /// <name ja="移動方向" en="Direction" es="Dirección" zh="方向" ko="방향"/>
    /// <summary xml:lang="en">Signed angle from the front of the body to the velocity direction (degrees, −180 to 180). The side where the Right clip moves (the +R side when facing +F) is positive.</summary>
    /// <summary xml:lang="es">Ángulo con signo desde el frente del cuerpo hasta la dirección de la velocidad (grados, −180 a 180). Es positivo hacia el lado del clip Right (el lado +R mirando a +F).</summary>
    /// <summary xml:lang="zh">从身体前方到速度方向的带符号角度（度，−180～180）。Right 片段移动的一侧（面向 +F 时的 +R 侧）为正。</summary>
    /// <summary xml:lang="ko">몸의 앞에서 속도 방향까지의 부호 있는 각도(도, −180~180). Right 클립이 나아가는 쪽(+F를 볼 때의 +R 쪽)이 양수입니다.</summary>
    public float Direction=0f;
    /// <summary>移動して押されている状態。地上速度が0.01 cm/sを超え、キャラクターに加速度がある。</summary>
    /// <name ja="移動中" en="Should move" es="Debe moverse" zh="应当移动" ko="이동해야 함"/>
    /// <summary xml:lang="en">Moving and being pushed: ground speed exceeds 0.01 cm/s and the character has acceleration.</summary>
    /// <summary xml:lang="es">Estado de movimiento con impulso: la velocidad en el suelo supera 0,01 cm/s y el personaje tiene aceleración.</summary>
    /// <summary xml:lang="zh">处于移动并受推动的状态：地面速度超过 0.01 cm/s 且角色有加速度。</summary>
    /// <summary xml:lang="ko">이동하며 밀리는 상태. 지상 속도가 0.01 cm/s를 넘고 캐릭터에 가속도가 있습니다.</summary>
    public bool ShouldMove=false;
    /// <name ja="落下中" en="Falling" es="Cayendo" zh="正在下落" ko="낙하 중"/>
    public bool Falling=false;
    /// <summary>このフレームの上昇速度（m/s）。上昇中は正。</summary>
    /// <name ja="上昇速度" en="Vertical speed" es="Velocidad vertical" zh="垂直速度" ko="수직 속도"/>
    /// <summary xml:lang="en">Upward speed this frame (m/s). Positive while rising.</summary>
    /// <summary xml:lang="es">Velocidad ascendente en este fotograma (m/s). Positiva al subir.</summary>
    /// <summary xml:lang="zh">本帧的上升速度（m/s）。上升时为正。</summary>
    /// <summary xml:lang="ko">이 프레임의 상승 속도(m/s). 올라가는 중이면 양수.</summary>
    public float VerticalSpeed=0f;
    /// <summary><paramref name="Direction"/> 方向の歩行クリップ（<see cref="LocomotionDirection"/>）。指定がなければ前進クリップ。</summary>
    public readonly string WalkClip(int Direction)=>Direction switch{
        LocomotionDirection.ForwardRight=>Pick(this.WalkForwardRight,this.Walk),
        LocomotionDirection.Right=>Pick(this.WalkRight,this.Walk),
        LocomotionDirection.BackwardRight=>Pick(this.WalkBackwardRight,this.Walk),
        LocomotionDirection.Backward=>Pick(this.WalkBackward,this.Walk),
        LocomotionDirection.BackwardLeft=>Pick(this.WalkBackwardLeft,this.Walk),
        LocomotionDirection.Left=>Pick(this.WalkLeft,this.Walk),
        LocomotionDirection.ForwardLeft=>Pick(this.WalkForwardLeft,this.Walk),
        _=>this.Walk??string.Empty,
    };
    /// <summary><paramref name="Direction"/> 方向のジョギングクリップ。指定がなければ前進クリップ。</summary>
    public readonly string JogClip(int Direction)=>Direction switch{
        LocomotionDirection.ForwardRight=>Pick(this.JogForwardRight,this.Jog),
        LocomotionDirection.Right=>Pick(this.JogRight,this.Jog),
        LocomotionDirection.BackwardRight=>Pick(this.JogBackwardRight,this.Jog),
        LocomotionDirection.Backward=>Pick(this.JogBackward,this.Jog),
        LocomotionDirection.BackwardLeft=>Pick(this.JogBackwardLeft,this.Jog),
        LocomotionDirection.Left=>Pick(this.JogLeft,this.Jog),
        LocomotionDirection.ForwardLeft=>Pick(this.JogForwardLeft,this.Jog),
        _=>this.Jog??string.Empty,
    };
    private static string Pick(string?Named,string?Forward)=>string.IsNullOrEmpty(Named)?Forward??string.Empty:Named;
}
public struct LocomotionRuntime:IRuntimeComponent<Locomotion>{
    public LocomotionStateMachine?Machine;
    public JointPose[]?Pose;
    public string?Error;
}
