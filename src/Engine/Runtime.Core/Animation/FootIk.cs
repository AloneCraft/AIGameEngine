using System.Numerics;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
namespace AIGameEngine.Runtime.Animation;
/// <summary>接地区間の判定元。</summary>
public enum FootPlantSource:byte{
    /// <summary>足の高さと水平速度から自動判定しつつ、手動上書き区間があれば優先する。</summary>
    /// <name ja="自動" en="Auto" es="Automático" zh="自动" ko="자동"/>
    Auto,
    /// <summary>手動上書き区間のみで接地を判定する。</summary>
    /// <name ja="手動の区間のみ" en="Override only" es="Solo anulaciones" zh="仅手动覆盖" ko="수동 덮어쓰기만"/>
    OverrideOnly,
}
/// <summary>タイムライン等でユーザーが手動修正した接地区間（非破壊差分層）。</summary>
public readonly record struct FootPlantOverride(long StartTick,long EndTick,int Side,bool Planted);
/// <summary>地面トレースの結果（モデル空間の高さ、モデル空間の法線、支持床 Entity とそのワールド姿勢）。</summary>
public readonly record struct FootGroundSample(float Height,Vector3 Normal,Entity Support=default,Logical.Vector3 SupportPosition=default,LogicalQuaternion SupportRotation=default){
    public bool HasSupport=>this.Support!=default;
}
/// <summary>足滑り防止と地面密着の診断情報（UI 表示・ハーネス検査用）。</summary>
public readonly record struct FootSlipDiagnostics(float LeftSlipMeters,float RightSlipMeters,float LeftSlopeErrorRadians,float RightSlopeErrorRadians,bool LeftLocked,bool RightLocked);
/// <summary>
/// <see cref="SkeletalMesh"/>ノード上で<see cref="Locomotion"/>と組み合わせて使う、マネキンの足IK（UEのCR_Mannequin_FootIK、ADR-0078/M0107）。
/// 毎フレーム、各足の上方からレイを下ろす（メッシュ原点より上の<see cref="TraceTop"/>から下の<see cref="TraceBottom"/>まで、
/// 足首の前方<see cref="TraceForward"/>から開始）。レイが何も検出しなければ0、キャラクターが落下中なら両足とも0とし、地面の高さをメッシュ原点基準の足の目標オフセットにする。
/// オフセットは毎秒<see cref="InterpolationSpeed"/>の速度で目標へ近づけ、骨盤は低い方の足に追従する。その後、骨盤をオフセット分動かし、
/// <see cref="TwoBoneIk"/>で各脚を解いて足をそれぞれのオフセット位置へ戻す。Control Rigでは全身IKノードで解くが、立っているキャラクターの脚にはそれ以上必要ない。
/// ジョイント名はマネキンのものを使う。
/// </summary>
/// <name ja="足IK" en="Foot IK" es="IK de pies" zh="脚部IK" ko="발 IK"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,4)]
public struct FootIk(){
    /// <name ja="骨盤" en="Pelvis" es="Pelvis" zh="骨盆" ko="골반"/>
    public string Pelvis="pelvis";
    /// <name ja="左の太もも" en="Left thigh" es="Muslo izquierdo" zh="左大腿" ko="왼쪽 허벅지"/>
    public string LeftThigh="thigh_l";
    /// <name ja="左のすね" en="Left calf" es="Pantorrilla izquierda" zh="左小腿" ko="왼쪽 종아리"/>
    public string LeftCalf="calf_l";
    /// <name ja="左足" en="Left foot" es="Pie izquierdo" zh="左脚" ko="왼발"/>
    public string LeftFoot="foot_l";
    /// <name ja="左の母指球" en="Left ball" es="Antepié izquierdo" zh="左脚掌" ko="왼발 볼"/>
    public string LeftBall="ball_l";
    /// <name ja="右の太もも" en="Right thigh" es="Muslo derecho" zh="右大腿" ko="오른쪽 허벅지"/>
    public string RightThigh="thigh_r";
    /// <name ja="右のすね" en="Right calf" es="Pantorrilla derecha" zh="右小腿" ko="오른쪽 종아리"/>
    public string RightCalf="calf_r";
    /// <name ja="右足" en="Right foot" es="Pie derecho" zh="右脚" ko="오른발"/>
    public string RightFoot="foot_r";
    /// <name ja="右の母指球" en="Right ball" es="Antepié derecho" zh="右脚掌" ko="오른발 볼"/>
    public string RightBall="ball_r";
    /// <summary>メッシュ原点から上方へレイを開始する距離（m）。UEのルートボーンZ + 30 cm。</summary>
    /// <name ja="トレース上端" en="Trace top" es="Inicio del trazado" zh="射线起始高度" ko="트레이스 상단"/>
    /// <summary xml:lang="en">Distance above the mesh origin where the ray starts (m). UE root bone Z + 30 cm.</summary>
    /// <summary xml:lang="es">Distancia por encima del origen de la malla donde empieza el rayo (m). Z del hueso raíz de UE + 30 cm.</summary>
    /// <summary xml:lang="zh">射线起点在网格原点上方的距离（m）。UE 的根骨骼 Z + 30 cm。</summary>
    /// <summary xml:lang="ko">메시 원점에서 위로 광선을 시작하는 거리(m). UE의 루트 본 Z + 30 cm.</summary>
    public float TraceTop=0.3f;
    /// <summary>メッシュ原点から下方へレイを終了する距離（m）。UEのルートボーンZ - 50 cm。</summary>
    /// <name ja="トレース下端" en="Trace bottom" es="Fin del trazado" zh="射线结束深度" ko="트레이스 하단"/>
    /// <summary xml:lang="en">Distance below the mesh origin where the ray ends (m). UE root bone Z - 50 cm.</summary>
    /// <summary xml:lang="es">Distancia por debajo del origen de la malla donde termina el rayo (m). Z del hueso raíz de UE - 50 cm.</summary>
    /// <summary xml:lang="zh">射线终点在网格原点下方的距离（m）。UE 的根骨骼 Z - 50 cm。</summary>
    /// <summary xml:lang="ko">메시 원점에서 아래로 광선을 끝내는 거리(m). UE의 루트 본 Z - 50 cm.</summary>
    public float TraceBottom=0.5f;
    /// <summary>足首からつま先方向へレイを進める距離（m）。UEのメッシュ前方へ+5 cm。</summary>
    /// <name ja="トレースの前方距離" en="Trace forward" es="Adelanto del trazado" zh="射线前移距离" ko="트레이스 전방 거리"/>
    /// <summary xml:lang="en">Distance the ray is moved from the ankle toward the toes (m). +5 cm toward UE mesh forward.</summary>
    /// <summary xml:lang="es">Distancia que se adelanta el rayo del tobillo hacia la punta del pie (m). +5 cm hacia delante de la malla de UE.</summary>
    /// <summary xml:lang="zh">射线从脚踝向脚尖方向前移的距离（m）。UE 网格前方 +5 cm。</summary>
    /// <summary xml:lang="ko">발목에서 발끝 방향으로 광선을 옮기는 거리(m). UE의 메시 전방으로 +5 cm.</summary>
    public float TraceForward=0.05f;
    /// <summary>UEのAlphaInterp速度（両方向）、毎秒。</summary>
    /// <name ja="補間速度" en="Interpolation speed" es="Velocidad de interpolación" zh="插值速度" ko="보간 속도"/>
    /// <summary xml:lang="en">UE AlphaInterp speed (both directions), per second.</summary>
    /// <summary xml:lang="es">Velocidad AlphaInterp de UE (en ambos sentidos), por segundo.</summary>
    /// <summary xml:lang="zh">UE 的 AlphaInterp 速度（双向），每秒。</summary>
    /// <summary xml:lang="ko">UE의 AlphaInterp 속도(양방향), 초당.</summary>
    public float InterpolationSpeed=10f;
    /// <summary>接地中の足をワールド座標（動く床では床ローカル座標）に固定して滑りを防ぐ。</summary>
    /// <name ja="足の固定" en="Foot lock" es="Bloqueo de pies" zh="脚部锁定" ko="발 고정"/>
    /// <summary xml:lang="en">Fixes a planted foot in world coordinates (floor-local on moving floors) to stop sliding.</summary>
    /// <summary xml:lang="es">Fija el pie apoyado en coordenadas del mundo (locales del suelo si se mueve) para evitar que resbale.</summary>
    /// <summary xml:lang="zh">将着地的脚固定在世界坐标（移动地面则为地面局部坐标）上，防止打滑。</summary>
    /// <summary xml:lang="ko">접지한 발을 월드 좌표(움직이는 바닥에서는 바닥 로컬 좌표)에 고정해 미끄러짐을 막습니다.</summary>
    public bool LockEnabled=true;
    /// <summary>接地区間の判定元。</summary>
    /// <name ja="接地の判定元" en="Plant source" es="Origen del apoyo" zh="着地判定来源" ko="접지 판정 소스"/>
    /// <summary xml:lang="en">Source used to decide planted intervals.</summary>
    /// <summary xml:lang="es">Origen que decide los intervalos de apoyo.</summary>
    /// <summary xml:lang="zh">着地区间的判定来源。</summary>
    /// <summary xml:lang="ko">접지 구간의 판정 소스.</summary>
    public FootPlantSource PlantSource=FootPlantSource.Auto;
    /// <summary>自動判定で接地とみなす足首の水平速度上限（m/s）。</summary>
    /// <name ja="接地とみなす速さ" en="Plant speed threshold" es="Umbral de velocidad de apoyo" zh="着地速度阈值" ko="접지 속도 한계"/>
    /// <summary xml:lang="en">Maximum horizontal ankle speed (m/s) treated as planted by automatic detection.</summary>
    /// <summary xml:lang="es">Velocidad horizontal máxima del tobillo (m/s) que la detección automática considera apoyo.</summary>
    /// <summary xml:lang="zh">自动判定视为着地的脚踝水平速度上限（m/s）。</summary>
    /// <summary xml:lang="ko">자동 판정에서 접지로 보는 발목의 수평 속도 상한(m/s).</summary>
    public float PlantSpeedThreshold=0.35f;
    /// <summary>自動判定で接地とみなす地面からの高さ上限（m）。</summary>
    /// <name ja="接地とみなす高さ" en="Plant height threshold" es="Umbral de altura de apoyo" zh="着地高度阈值" ko="접지 높이 한계"/>
    /// <summary xml:lang="en">Maximum height above ground (m) treated as planted by automatic detection.</summary>
    /// <summary xml:lang="es">Altura máxima sobre el suelo (m) que la detección automática considera apoyo.</summary>
    /// <summary xml:lang="zh">自动判定视为着地的离地高度上限（m）。</summary>
    /// <summary xml:lang="ko">자동 판정에서 접지로 보는 지면으로부터의 높이 상한(m).</summary>
    public float PlantHeightThreshold=0.06f;
    /// <summary>ロック解除後に元のアニメ姿勢へ滑らかに戻す秒数。</summary>
    /// <name ja="固定解除の秒数" en="Release blend time" es="Tiempo de liberación" zh="解锁混合时间" ko="고정 해제 블렌드 시간"/>
    /// <summary xml:lang="en">Seconds to return smoothly to the original animation pose after unlocking.</summary>
    /// <summary xml:lang="es">Segundos para volver suavemente a la pose original de la animación tras soltar el bloqueo.</summary>
    /// <summary xml:lang="zh">解除锁定后平滑回到原动画姿势的秒数。</summary>
    /// <summary xml:lang="ko">고정 해제 뒤 원래 애니메이션 포즈로 부드럽게 돌아가는 시간(초).</summary>
    public float ReleaseBlendSeconds=0.08f;
    /// <summary>ロック中に脚がこの比率以上に伸び切ったら強制解除する上限。</summary>
    /// <name ja="脚の伸びの上限" en="Max stretch ratio" es="Estiramiento máximo" zh="最大拉伸比例" ko="최대 늘어남 비율"/>
    /// <summary xml:lang="en">If the leg stretches to this ratio or more while locked, the lock is forcibly released.</summary>
    /// <summary xml:lang="es">Si la pierna se estira hasta esta proporción o más mientras está bloqueada, se libera a la fuerza.</summary>
    /// <summary xml:lang="zh">锁定中腿部伸直超过此比例时强制解除。</summary>
    /// <summary xml:lang="ko">고정 중에 다리가 이 비율 이상 펴지면 강제로 해제합니다.</summary>
    public float MaxStretchRatio=0.98f;
    /// <summary>坂道・階段で地面の法線に合わせて足首を傾ける。</summary>
    /// <name ja="地面の傾きに合わせる" en="Align to ground normal" es="Alinear con la normal del suelo" zh="对齐地面法线" ko="지면 법선에 정렬"/>
    /// <summary xml:lang="en">Tilts the ankle to match the ground normal on slopes and stairs.</summary>
    /// <summary xml:lang="es">Inclina el tobillo según la normal del suelo en pendientes y escaleras.</summary>
    /// <summary xml:lang="zh">在坡道和楼梯上按地面法线倾斜脚踝。</summary>
    /// <summary xml:lang="ko">경사로와 계단에서 지면 법선에 맞춰 발목을 기울입니다.</summary>
    public bool AlignToGroundNormal=true;
    /// <summary>足首を傾けられる最大角度（rad）。</summary>
    /// <name ja="足首の最大傾斜" en="Max ankle slope" es="Inclinación máxima del tobillo" zh="脚踝最大倾角" ko="발목 최대 경사"/>
    /// <summary xml:lang="en">Maximum angle the ankle can tilt (rad).</summary>
    /// <summary xml:lang="es">Ángulo máximo que puede inclinarse el tobillo (rad).</summary>
    /// <summary xml:lang="zh">脚踝可倾斜的最大角度（rad）。</summary>
    /// <summary xml:lang="ko">발목을 기울일 수 있는 최대 각도(rad).</summary>
    public float MaxAnkleSlopeRadians=0.6f;
    /// <summary>ロック解除時にかかとから先に上がってつま先が残るロール制御を行う。</summary>
    /// <name ja="つま先ロール" en="Toe roll" es="Giro sobre la puntera" zh="脚尖滚动" ko="발끝 롤"/>
    /// <summary xml:lang="en">Rolls the foot on release so the heel lifts first and the toe stays.</summary>
    /// <summary xml:lang="es">Controla el balanceo al soltar para que el talón se levante primero y quede la puntera.</summary>
    /// <summary xml:lang="zh">解除锁定时进行滚动控制，脚跟先抬起、脚尖保留。</summary>
    /// <summary xml:lang="ko">고정 해제 때 뒤꿈치가 먼저 들리고 발끝이 남는 롤 제어를 합니다.</summary>
    public bool ToeRollEnabled=true;
    /// <summary>実移動速度とアニメ基準速度の差に応じて歩幅を伸縮する強さ（0..1）。</summary>
    /// <name ja="歩幅の伸縮の強さ" en="Stride warp strength" es="Intensidad de ajuste de zancada" zh="步幅扭曲强度" ko="보폭 워프 강도"/>
    /// <summary xml:lang="en">Strength of stride scaling by the difference between actual speed and animation reference speed (0..1).</summary>
    /// <summary xml:lang="es">Intensidad con la que la zancada se estira o acorta según la diferencia entre la velocidad real y la de referencia de la animación (0..1).</summary>
    /// <summary xml:lang="zh">根据实际移动速度与动画基准速度之差伸缩步幅的强度（0..1）。</summary>
    /// <summary xml:lang="ko">실제 이동 속도와 애니메이션 기준 속도의 차이에 따라 보폭을 늘이고 줄이는 강도(0..1).</summary>
    public float StrideWarpStrength=0.7f;
}
public struct FootIkRuntime:IRuntimeComponent<FootIk>{
    public FootIkPose?Pose;
    public Matrix4x4[]?Scratch;
    public FootSlipDiagnostics Diagnostics;
    public string?Error;
}
/// <summary>1つのスケルトンに対する足IKの状態と計算。地面をトレースするシステムがこれに値を渡す（<see cref="FootIk"/>を参照）。</summary>
public sealed class FootIkPose{
    private readonly Skeleton Skeleton;
    private readonly int PelvisJoint;
    private readonly int[]Joints;
    private readonly float TraceTop;
    private readonly float TraceForward;
    private readonly float InterpolationSpeed;
    private readonly float[]Target=new float[2];
    private readonly float[]Current=new float[2];
    private float PelvisCurrent;
    private bool Initialized;
    private bool LockEnabled;
    private FootPlantSource PlantSource;
    private float PlantSpeedThreshold;
    private float PlantHeightThreshold;
    private float ReleaseBlendSeconds;
    private float MaxStretchRatio;
    private bool AlignToGroundNormal;
    private float MaxAnkleSlopeRadians;
    private bool ToeRollEnabled;
    private float StrideWarpStrength;
    private bool UseGroundingTargets;
    private readonly bool[]Locked=new bool[2];
    private readonly float[]LockAlpha=new float[2];
    private readonly Logical.Vector3[]LockedWorld=new Logical.Vector3[2];
    private readonly Entity[]LockedSupport=new Entity[2];
    private readonly Logical.Vector3[]LockedSupportLocal=new Logical.Vector3[2];
    private readonly Vector3[]PrevFootModel=new Vector3[2];
    private readonly bool[]HasPrevFoot=new bool[2];
    private readonly Vector3[]TargetNormal=[Vector3.UnitY,Vector3.UnitY];
    private readonly Vector3[]CurrentNormal=[Vector3.UnitY,Vector3.UnitY];
    private readonly Vector3[]TargetFootModel=new Vector3[2];
    private readonly float[]ToeRollAlpha=new float[2];
    private readonly float[]LastSlipMeters=new float[2];
    private readonly float[]LastSlopeErrorRadians=new float[2];
    private float StrideWarpFactor=1f;
    public const int Left=0;
    public const int Right=1;
    private const int Thigh=0;
    private const int Calf=1;
    private const int Foot=2;
    private const int Ball=3;
    public FootIkPose(Skeleton Skeleton,in FootIk Settings){
        ArgumentNullException.ThrowIfNull(Skeleton);
        this.Skeleton=Skeleton;
        this.PelvisJoint=Find(Skeleton,Settings.Pelvis);
        this.Joints=[
            Find(Skeleton,Settings.LeftThigh),Find(Skeleton,Settings.LeftCalf),Find(Skeleton,Settings.LeftFoot),FindOptional(Skeleton,Settings.LeftBall),
            Find(Skeleton,Settings.RightThigh),Find(Skeleton,Settings.RightCalf),Find(Skeleton,Settings.RightFoot),FindOptional(Skeleton,Settings.RightBall),
        ];
        for(var Side=0;Side<2;Side++){
            if(Skeleton.ParentOf(this.Joints[(Side*4)+Calf])!=this.Joints[(Side*4)+Thigh]||Skeleton.ParentOf(this.Joints[(Side*4)+Foot])!=this.Joints[(Side*4)+Calf]){
                throw new ArgumentException("The thigh, calf and foot joints must form a chain.");
            }
        }
        this.TraceTop=Settings.TraceTop;
        this.TraceForward=Settings.TraceForward;
        this.InterpolationSpeed=float.IsFinite(Settings.InterpolationSpeed)?Math.Max(Settings.InterpolationSpeed,0f):0f;
        this.ConfigureGrounding(in Settings);
    }
    /// <summary>地面からの足の平滑化済み垂直オフセット（m）。正の値で足を持ち上げる。</summary>
    public float FootOffset(int Side)=>this.Current[Side];
    public float TargetOffset(int Side)=>this.Target[Side];
    /// <summary>骨盤のオフセット。平滑化済みの両足オフセットのうち低い方。</summary>
    public float PelvisOffset=>this.PelvisCurrent;
    /// <summary>
    /// <paramref name="Side"/>側のレイを開始するモデル空間位置。足首の上方（<see cref="FootIk.TraceTop"/>。モデルの上方向は+Y）かつ少し前方。
    /// スケルトンにボールジョイントがあれば、つま先側へ寄せる。<paramref name="Model"/>はアニメーション姿勢のモデル行列を保持する。
    /// </summary>
    public Vector3 TraceOrigin(ReadOnlySpan<Matrix4x4>Model,int Side){
        var Ankle=Model[this.Joints[(Side*4)+Foot]].Translation;
        var Ahead=Vector3.Zero;
        var BallJoint=this.Joints[(Side*4)+Ball];
        if(BallJoint>=0){
            var Toes=Model[BallJoint].Translation-Ankle;
            Toes.Y=0f;
            if(Toes.LengthSquared()>1e-8f){
                Ahead=Vector3.Normalize(Toes)*this.TraceForward;
            }
        }
        return new Vector3(Ankle.X+Ahead.X,this.TraceTop,Ankle.Z+Ahead.Z);
    }
    /// <summary>
    /// 平滑化処理を進める。キャラクターの落下中は<paramref name="Trace"/>がfalseとなり、両方の目標値は0になる。
    /// 地面の高さ（メッシュ原点基準、上向きが正）は、レイが何も検出しなかった場合nullとなり、目標値も0になる。
    /// </summary>
    public void Update(float DeltaSeconds,bool Trace,float?LeftGround,float?RightGround){
        this.UseGroundingTargets=false;
        this.Target[Left]=Trace&&LeftGround is{} L&&float.IsFinite(L)?L:0f;
        this.Target[Right]=Trace&&RightGround is{} R&&float.IsFinite(R)?R:0f;
        var Step=this.InterpolationSpeed>0f?Math.Clamp((float.IsFinite(DeltaSeconds)?Math.Max(DeltaSeconds,0f):0f)*this.InterpolationSpeed,0f,1f):1f;
        for(var Side=0;Side<2;Side++){
            this.Current[Side]=this.Initialized?this.Current[Side]+((this.Target[Side]-this.Current[Side])*Step):this.Target[Side];
        }
        this.Initialized=true;
        this.PelvisCurrent=MathF.Min(this.Current[Left],this.Current[Right]);
    }
    /// <summary>足滑り防止と地面密着の診断情報。</summary>
    public FootSlipDiagnostics Diagnostics=>new(
        this.LastSlipMeters[Left],this.LastSlipMeters[Right],
        this.LastSlopeErrorRadians[Left],this.LastSlopeErrorRadians[Right],
        this.Locked[Left],this.Locked[Right]);
    /// <summary>ユーザーがインスペクタ等で変更した設定をランタイム計算へ即時反映する。</summary>
    public void ConfigureGrounding(in FootIk Settings){
        this.LockEnabled=Settings.LockEnabled;
        this.PlantSource=Settings.PlantSource;
        this.PlantSpeedThreshold=float.IsFinite(Settings.PlantSpeedThreshold)?Math.Max(Settings.PlantSpeedThreshold,0f):0.35f;
        this.PlantHeightThreshold=float.IsFinite(Settings.PlantHeightThreshold)?Math.Max(Settings.PlantHeightThreshold,0f):0.06f;
        this.ReleaseBlendSeconds=float.IsFinite(Settings.ReleaseBlendSeconds)?Math.Max(Settings.ReleaseBlendSeconds,0f):0.08f;
        this.MaxStretchRatio=float.IsFinite(Settings.MaxStretchRatio)?Math.Clamp(Settings.MaxStretchRatio,0.5f,1.0f):0.98f;
        this.AlignToGroundNormal=Settings.AlignToGroundNormal;
        this.MaxAnkleSlopeRadians=float.IsFinite(Settings.MaxAnkleSlopeRadians)?Math.Clamp(Settings.MaxAnkleSlopeRadians,0f,MathF.PI*0.49f):0.6f;
        this.ToeRollEnabled=Settings.ToeRollEnabled;
        this.StrideWarpStrength=float.IsFinite(Settings.StrideWarpStrength)?Math.Clamp(Settings.StrideWarpStrength,0f,1f):0.7f;
        if(!this.LockEnabled){
            for(var Side=0;Side<2;Side++){
                this.Locked[Side]=false;
                this.LockAlpha[Side]=0f;
                this.ToeRollAlpha[Side]=0f;
                this.LockedSupport[Side]=default;
            }
        }
    }
    /// <summary>
    /// 地面サンプル（高さ・法線・支持床）、キャラクターの論理座標、手動接地上書き、歩幅比を使って
    /// フットロッキング・地面法線追従・歩幅伸縮の状態を更新する。
    /// </summary>
    public void UpdateGrounding(
        float DeltaSeconds,
        bool Trace,
        ReadOnlySpan<Matrix4x4> Model,
        Logical.Vector3 CharacterPosition,
        LogicalQuaternion CharacterRotation,
        FootGroundSample? LeftGround,
        FootGroundSample? RightGround,
        long Tick=0,
        ReadOnlySpan<FootPlantOverride> Overrides=default,
        float StrideWarpRatio=1f){
        var Dt=float.IsFinite(DeltaSeconds)?Math.Max(DeltaSeconds,0f):0f;
        var WasInitialized=this.Initialized;
        this.Update(Dt,Trace,LeftGround?.Height,RightGround?.Height);
        this.UseGroundingTargets=true;
        var Step=this.InterpolationSpeed>0f?Math.Clamp(Dt*this.InterpolationSpeed,0f,1f):1f;
        var ClampedRatio=float.IsFinite(StrideWarpRatio)?Math.Clamp(StrideWarpRatio,0.5f,1.5f):1f;
        this.StrideWarpFactor=1f+(ClampedRatio-1f)*this.StrideWarpStrength;
        var PelvisPos=Model[this.PelvisJoint].Translation;
        var CharInvRot=CharacterRotation.Conjugate();
        for(var Side=0;Side<2;Side++){
            var Sample=Side==Left?LeftGround:RightGround;
            var ThighIndex=this.Joints[(Side*4)+Thigh];
            var CalfIndex=this.Joints[(Side*4)+Calf];
            var FootIndex=this.Joints[(Side*4)+Foot];
            var Ankle=Model[FootIndex].Translation;
            // 歩幅伸縮（骨盤の水平位置を基準に足の水平開きを伸縮する）
            var WarpedAnkle=Ankle;
            if(MathF.Abs(this.StrideWarpFactor-1f)>1e-4f){
                WarpedAnkle.X=PelvisPos.X+(Ankle.X-PelvisPos.X)*this.StrideWarpFactor;
                WarpedAnkle.Z=PelvisPos.Z+(Ankle.Z-PelvisPos.Z)*this.StrideWarpFactor;
            }
            var BaseTarget=WarpedAnkle+new Vector3(0f,this.Current[Side],0f);
            // 地面法線の平滑化
            var DesiredNormal=Vector3.UnitY;
            if(Trace&&this.AlignToGroundNormal&&Sample is{} S&&S.Normal.LengthSquared()>1e-6f){
                DesiredNormal=Vector3.Normalize(S.Normal);
            }
            this.TargetNormal[Side]=DesiredNormal;
            var BlendedNormal=WasInitialized?Vector3.Lerp(this.CurrentNormal[Side],DesiredNormal,Step):DesiredNormal;
            this.CurrentNormal[Side]=BlendedNormal.LengthSquared()>1e-6f?Vector3.Normalize(BlendedNormal):Vector3.UnitY;
            // 接地判定（手動上書き優先、未指定時は自動判定）
            var Planted=false;
            var HasOverride=false;
            for(var Index=0;Index<Overrides.Length;Index++){
                var Ov=Overrides[Index];
                if(Ov.Side==Side&&Tick>=Ov.StartTick&&Tick<=Ov.EndTick){
                    Planted=Ov.Planted;
                    HasOverride=true;
                }
            }
            if(!HasOverride&&this.PlantSource==FootPlantSource.Auto&&Trace&&Sample is{} Ground){
                var HeightAboveGround=MathF.Abs(Ankle.Y-Ground.Height);
                var HorizontalSpeed=0f;
                if(this.HasPrevFoot[Side]&&Dt>1e-5f){
                    HorizontalSpeed=new Vector2(Ankle.X-this.PrevFootModel[Side].X,Ankle.Z-this.PrevFootModel[Side].Z).Length()/Dt;
                }
                Planted=HeightAboveGround<=this.PlantHeightThreshold&&HorizontalSpeed<=this.PlantSpeedThreshold;
            }
            this.PrevFootModel[Side]=Ankle;
            this.HasPrevFoot[Side]=true;
            // フットロッキング更新（Logical 座標＋動く床ローカル座標）
            if(this.LockEnabled&&Trace&&Sample is{} SupportSample){
                var UpperLen=Vector3.Distance(Model[ThighIndex].Translation,Model[CalfIndex].Translation);
                var LowerLen=Vector3.Distance(Model[CalfIndex].Translation,Ankle);
                var LegLen=UpperLen+LowerLen;
                var MaxHorizontalReach=LegLen*this.MaxStretchRatio;
                if(Planted){
                    if(!this.Locked[Side]){
                        this.Locked[Side]=true;
                        this.LockAlpha[Side]=1f;
                        this.ToeRollAlpha[Side]=0f;
                        var LockModel=new Vector3(BaseTarget.X,SupportSample.Height,BaseTarget.Z);
                        this.LockedWorld[Side]=ModelToWorld(CharacterPosition,CharacterRotation,LockModel);
                        if(SupportSample.HasSupport){
                            this.LockedSupport[Side]=SupportSample.Support;
                            this.LockedSupportLocal[Side]=WorldToSupportLocal(SupportSample.SupportPosition,SupportSample.SupportRotation,this.LockedWorld[Side]);
                        }else{
                            this.LockedSupport[Side]=default;
                        }
                    }else if(SupportSample.HasSupport&&SupportSample.Support==this.LockedSupport[Side]){
                        this.LockedWorld[Side]=SupportLocalToWorld(SupportSample.SupportPosition,SupportSample.SupportRotation,this.LockedSupportLocal[Side]);
                    }
                    var LockedInModel=WorldToModel(CharacterPosition,CharInvRot,this.LockedWorld[Side]);
                    var HipBase=Model[ThighIndex].Translation;
                    var HorizontalDist=new Vector2(LockedInModel.X-HipBase.X,LockedInModel.Z-HipBase.Z).Length();
                    if(MaxHorizontalReach>1e-4f&&HorizontalDist>MaxHorizontalReach){
                        this.Locked[Side]=false;
                        this.ToeRollAlpha[Side]=1f;
                    }else{
                        this.LockAlpha[Side]=1f;
                        this.ToeRollAlpha[Side]=0f;
                    }
                }else{
                    if(this.Locked[Side]){
                        this.Locked[Side]=false;
                        this.ToeRollAlpha[Side]=1f;
                    }
                    if(this.LockAlpha[Side]>0f){
                        var Decay=this.ReleaseBlendSeconds>1e-4f?Dt/this.ReleaseBlendSeconds:1f;
                        this.LockAlpha[Side]=Math.Max(0f,this.LockAlpha[Side]-Decay);
                    }
                    if(this.ToeRollAlpha[Side]>0f){
                        var Decay=this.ReleaseBlendSeconds>1e-4f?Dt/this.ReleaseBlendSeconds:1f;
                        this.ToeRollAlpha[Side]=Math.Max(0f,this.ToeRollAlpha[Side]-Decay);
                    }
                }
                if(this.LockAlpha[Side]>1e-4f){
                    var LockedInModel=WorldToModel(CharacterPosition,CharInvRot,this.LockedWorld[Side]);
                    this.TargetFootModel[Side]=Vector3.Lerp(BaseTarget,LockedInModel,this.LockAlpha[Side]);
                    this.LastSlipMeters[Side]=Vector3.Distance(this.TargetFootModel[Side],LockedInModel);
                    // 歩幅が広がって脚が斜めになった分だけ骨盤を自然に沈め、2ボーンIKが確実に足先へ届くようにする
                    var HipBase=Model[ThighIndex].Translation;
                    var Horiz=new Vector2(this.TargetFootModel[Side].X-HipBase.X,this.TargetFootModel[Side].Z-HipBase.Z).Length();
                    var SafeLeg=LegLen*0.995f;
                    if(SafeLeg>Horiz&&SafeLeg>1e-4f){
                        var MaxVertical=MathF.Sqrt((SafeLeg*SafeLeg)-(Horiz*Horiz));
                        var NeededPelvisY=this.TargetFootModel[Side].Y+MaxVertical-HipBase.Y;
                        if(NeededPelvisY<this.PelvisCurrent){
                            this.PelvisCurrent=NeededPelvisY;
                        }
                    }
                }else{
                    this.TargetFootModel[Side]=BaseTarget;
                    this.LastSlipMeters[Side]=0f;
                }
            }else{
                this.Locked[Side]=false;
                this.LockAlpha[Side]=0f;
                this.ToeRollAlpha[Side]=0f;
                this.LockedSupport[Side]=default;
                this.TargetFootModel[Side]=BaseTarget;
                this.LastSlipMeters[Side]=0f;
            }
        }
    }
    /// <summary>平滑化済みオフセットがすべて0であり、適用しても変化しない場合はtrue。</summary>
    public bool IsNeutral{
        get{
            if(MathF.Abs(this.Current[Left])>=1e-5f||MathF.Abs(this.Current[Right])>=1e-5f||MathF.Abs(this.PelvisCurrent)>=1e-5f){
                return false;
            }
            if(!this.UseGroundingTargets){
                return true;
            }
            if(this.LockAlpha[Left]>1e-4f||this.LockAlpha[Right]>1e-4f||this.ToeRollAlpha[Left]>1e-4f||this.ToeRollAlpha[Right]>1e-4f){
                return false;
            }
            if(MathF.Abs(this.StrideWarpFactor-1f)>1e-4f){
                return false;
            }
            if(this.AlignToGroundNormal&&(Vector3.Dot(this.CurrentNormal[Left],Vector3.UnitY)<0.99999f||Vector3.Dot(this.CurrentNormal[Right],Vector3.UnitY)<0.99999f)){
                return false;
            }
            return true;
        }
    }
    /// <summary>
    /// 骨盤を<see cref="PelvisOffset"/>分移動し、各脚を解いて、足がアニメーション足の位置に固有のオフセットを加えた場所に来るようにする
    ///（モデル空間の上方向は+Y）。<paramref name="Local"/>はアニメーション済みのローカル姿勢で、直接編集する。<paramref name="Model"/>は作業領域。
    /// </summary>
    public void Apply(Span<JointPose>Local,Span<Matrix4x4>Model){
        if(this.IsNeutral){
            return;
        }
        this.Skeleton.ComputeModel(Local,Model);
        var Targets=new Vector3[2];
        var Bends=new Vector3[2];
        for(var Side=0;Side<2;Side++){
            var Ankle=Model[this.Joints[(Side*4)+Foot]].Translation;
            Targets[Side]=this.UseGroundingTargets?this.TargetFootModel[Side]:Ankle+new Vector3(0f,this.Current[Side],0f);
            var BallJoint=this.Joints[(Side*4)+Ball];
            var Toes=BallJoint>=0?Model[BallJoint].Translation-Ankle:Vector3.UnitZ;
            Toes.Y=0f;
            Bends[Side]=Toes.LengthSquared()>1e-8f?Vector3.Normalize(Toes):Vector3.UnitZ;
        }
        // 骨盤：骨盤の親座標系で表したモデル空間の移動量。
        var Parent=this.Skeleton.ParentOf(this.PelvisJoint);
        var ParentModel=Parent<0?this.Skeleton.RootTransform:Model[Parent];
        if(Matrix4x4.Invert(ParentModel,out var Inverse)){
            Local[this.PelvisJoint].Translation+=Vector3.TransformNormal(new Vector3(0f,this.PelvisCurrent,0f),Inverse);
        }
        for(var Side=0;Side<2;Side++){
            TwoBoneIk.Solve(this.Skeleton,Local,Model,this.Joints[(Side*4)+Thigh],this.Joints[(Side*4)+Calf],this.Joints[(Side*4)+Foot],Targets[Side],Bends[Side]);
        }
        if(this.UseGroundingTargets&&(this.AlignToGroundNormal||this.ToeRollEnabled)){
            this.Skeleton.ComputeModel(Local,Model);
            for(var Side=0;Side<2;Side++){
                var FootJoint=this.Joints[(Side*4)+Foot];
                var CalfJoint=this.Joints[(Side*4)+Calf];
                if(this.AlignToGroundNormal){
                    var Normal=this.CurrentNormal[Side];
                    var ClampedNormal=ClampSlopeNormal(Normal,this.MaxAnkleSlopeRadians);
                    var CurrentUp=Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY,Model[FootJoint]));
                    var DeltaModel=FromToRotation(CurrentUp,ClampedNormal);
                    var CalfRot=TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Model[CalfJoint]));
                    var FootRot=TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Model[FootJoint]));
                    var DesiredFootModel=Quaternion.Normalize(Quaternion.Concatenate(FootRot,DeltaModel));
                    Local[FootJoint].Rotation=Quaternion.Normalize(Quaternion.Concatenate(DesiredFootModel,Quaternion.Inverse(CalfRot)));
                    this.LastSlopeErrorRadians[Side]=MathF.Acos(Math.Clamp(Vector3.Dot(ClampedNormal,Normal),-1f,1f));
                }else{
                    this.LastSlopeErrorRadians[Side]=0f;
                }
                var BallJoint=this.Joints[(Side*4)+Ball];
                if(this.ToeRollEnabled&&BallJoint>=0&&this.ToeRollAlpha[Side]>1e-4f){
                    var RollAngle=0.35f*MathF.Sin(Math.Clamp(this.ToeRollAlpha[Side],0f,1f)*MathF.PI);
                    if(RollAngle>1e-4f){
                        Local[BallJoint].Rotation=Quaternion.Normalize(Quaternion.Concatenate(Local[BallJoint].Rotation,Quaternion.CreateFromAxisAngle(Vector3.UnitX,-RollAngle)));
                    }
                }
            }
        }
    }
    private static Logical.Vector3 ModelToWorld(Logical.Vector3 CharPos,LogicalQuaternion CharRot,Vector3 ModelPos){
        var Local=new Logical.Vector3(LogicalScalar.FromSingle(ModelPos.X),LogicalScalar.FromSingle(ModelPos.Y),LogicalScalar.FromSingle(ModelPos.Z));
        return CharRot.TryRotate(Local,out var Rotated)?CharPos+Rotated:CharPos+Local;
    }
    private static Vector3 WorldToModel(Logical.Vector3 CharPos,LogicalQuaternion CharInvRot,Logical.Vector3 WorldPos){
        var Delta=WorldPos-CharPos;
        var Local=CharInvRot.TryRotate(Delta,out var Rotated)?Rotated:Delta;
        return Local.TryToSingle(out Vector3 Result)?Result:Vector3.Zero;
    }
    private static Logical.Vector3 WorldToSupportLocal(Logical.Vector3 SupportPos,LogicalQuaternion SupportRot,Logical.Vector3 WorldPos){
        var Delta=WorldPos-SupportPos;
        return SupportRot.Conjugate().TryRotate(Delta,out var Local)?Local:Delta;
    }
    private static Logical.Vector3 SupportLocalToWorld(Logical.Vector3 SupportPos,LogicalQuaternion SupportRot,Logical.Vector3 LocalPos){
        return SupportRot.TryRotate(LocalPos,out var Rotated)?SupportPos+Rotated:SupportPos+LocalPos;
    }
    private static Vector3 ClampSlopeNormal(Vector3 Normal,float MaxSlopeRadians){
        var Dot=Math.Clamp(Vector3.Dot(Vector3.UnitY,Normal),-1f,1f);
        var Angle=MathF.Acos(Dot);
        if(Angle<=MaxSlopeRadians||Angle<1e-5f){return Normal;}
        var Axis=Vector3.Cross(Vector3.UnitY,Normal);
        if(Axis.LengthSquared()<1e-8f){return Vector3.UnitY;}
        var Rot=Quaternion.CreateFromAxisAngle(Vector3.Normalize(Axis),MaxSlopeRadians);
        return Vector3.Normalize(Vector3.Transform(Vector3.UnitY,Rot));
    }
    private static Quaternion FromToRotation(Vector3 From,Vector3 To){
        var Dot=Math.Clamp(Vector3.Dot(From,To),-1f,1f);
        if(Dot>0.999999f){return Quaternion.Identity;}
        if(Dot<-0.999999f){return Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI);}
        var Axis=Vector3.Cross(From,To);
        return Quaternion.Normalize(new Quaternion(Axis.X,Axis.Y,Axis.Z,1f+Dot));
    }
    private static int Find(Skeleton Skeleton,string Name){
        var Joint=Skeleton.IndexOf(Name??string.Empty);
        if(Joint<0){
            throw new ArgumentException($"The skeleton has no joint named '{Name}'.");
        }
        return Joint;
    }
    private static int FindOptional(Skeleton Skeleton,string Name)=>string.IsNullOrEmpty(Name)?-1:Skeleton.IndexOf(Name);
}
