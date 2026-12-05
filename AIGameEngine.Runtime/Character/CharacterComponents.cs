using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Runtime.Character;
public enum CharacterMotionMode:byte{
    Walking,
    Falling,
}
/// <summary>
/// UnrealのCharacterMovementComponentに相当するキネマティックなキャラクター移動（ADR-0067）。単位はメートル、秒、度で、Yが上。
/// 既定値はUnrealのThirdPerson Blueprintと同じ。EntityのTransform位置はカプセルの中心を表す。
/// <see cref="CapsuleHalfHeight"/>はUnrealと同じく半球部分を含む。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Gameplay,10)]
public struct CharacterMotion(){
    public LogicalScalar CapsuleRadius=LogicalScalar.FromSingle(0.35f);
    public LogicalScalar CapsuleHalfHeight=LogicalScalar.FromSingle(0.9f);
    public LogicalScalar WalkSpeed=LogicalScalar.FromSingle(6f);
    public LogicalScalar MinAnalogWalkSpeed=LogicalScalar.FromSingle(0.2f);
    public LogicalScalar Acceleration=LogicalScalar.FromSingle(15f);
    public LogicalScalar Braking=LogicalScalar.FromSingle(20f);
    public LogicalScalar AirBraking=LogicalScalar.FromSingle(15f);
    /// <summary>UE の <c>FixedPathBrakingDistance</c>(<c>bUseFixedBrakingDistanceForPaths</c>。m)。経路の最後の点へ近づくとき、この距離の手前から減速する。0 ならキャラクターの制動(速さの 2 乗 ÷ 2 × 制動)から計算する(ADR-0078/M0112。TopDown は 2 m)。</summary>
    public LogicalScalar FixedPathBrakingDistance=LogicalScalar.Zero;
    public LogicalScalar GroundFriction=LogicalScalar.FromSingle(8f);
    /// <summary>入力がないブレーキ中の摩擦（Unreal独自のブレーキ摩擦に係数を掛けた値）。</summary>
    public LogicalScalar BrakingFriction=LogicalScalar.Zero;
    public LogicalScalar JumpSpeed=LogicalScalar.FromSingle(5f);
    public LogicalScalar AirControl=LogicalScalar.FromSingle(0.35f);
    public LogicalScalar AirControlBoostMultiplier=LogicalScalar.FromSingle(2f);
    public LogicalScalar AirControlBoostVelocityThreshold=LogicalScalar.FromSingle(0.25f);
    public LogicalScalar GravityScale=LogicalScalar.One;
    public LogicalScalar StepHeight=LogicalScalar.FromSingle(0.45f);
    [Angle(AngleUnit.Degrees)]
    public LogicalScalar MaxSlopeDegrees=LogicalScalar.FromSingle(44.765083f);
    [Angle(AngleUnit.Degrees)]
    public LogicalScalar TurnRateDegrees=LogicalScalar.FromSingle(500f);
    public bool FaceMovement=true;
    /// <summary>地面を歩いて、この距離(m)進むごとに <see cref="Footstep"/> を1回送る。0以下なら送らない。</summary>
    public LogicalScalar StepLength=LogicalScalar.FromSingle(1.2f);
    public PhysicsLayerMask CollidesWith=PhysicsLayerMask.All;
    /// <summary>
    /// UEのbConstrainToPlane（ADR-0078/M0107）。入力、速度、すべての移動を、<see cref="PlaneNormal"/>を法線とする
    /// <see cref="PlaneOrigin"/>を通る平面へ投影するため、キャラクターは平面から出られない。法線は使用時に正規化する。
    /// 法線がゼロの場合（UE TopDownキャラクターの設定。bConstrainToPlaneは有効でPlaneConstraintNormalは未設定）は制約しない。
    /// </summary>
    public bool ConstrainToPlane=false;
    public Logical.Vector3 PlaneNormal=Logical.Vector3.Zero;
    public Logical.Vector3 PlaneOrigin=Logical.Vector3.Zero;
    /// <summary>UEのbSnapToPlaneAtStart。<see cref="ConstrainToPlane"/>が有効なら、最初のティックでキャラクターを平面上へ移動する。</summary>
    public bool SnapToPlaneAtStart=false;
}
/// <summary>権威ある移動状態。スナップショットの一部なので、リプレイも決定的に継続する。</summary>
[SceneComponentOrder(SceneComponentCategory.Gameplay,11)]
public struct CharacterMotionState{
    public Logical.Vector3 Velocity;
    public CharacterMotionMode Mode;
    /// <summary>水平面内の単位向き。最初のティックでTransformから初期化するまではゼロ。</summary>
    public Logical.Vector3 Facing;
    /// <summary>前回の <see cref="Footstep"/> からの歩行距離(m)。</summary>
    public LogicalScalar StrideDistance;
    /// <summary>最初のティックが実行済みで、<see cref="CharacterMotion.SnapToPlaneAtStart"/>の処理も完了している。</summary>
    public bool PlaneSnapped;
    /// <summary>歩行可能な床に立っている間true（ADR-0077）。<see cref="Mode"/>から導出するため保存しない。</summary>
    public readonly bool OnGround=>this.Mode==CharacterMotionMode.Walking;
    public readonly bool Falling=>this.Mode==CharacterMotionMode.Falling;
}
/// <summary>
/// プレイヤーがこの固定ティックで望む動作（ADR-0077）。ワールド空間の水平方向ベクトルは長さを最大1とし、加速度と速度の倍率となる。
/// 次のティックで消費するジャンプ要求も含む。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Gameplay,12)]
public struct MoveIntent{
    public Logical.Vector3 Direction;
    public bool JumpRequested;
    /// <summary>歩いて向かう地点(ADR-0077)。<see cref="HasDestination"/>のあいだ、毎tick<see cref="Direction"/>をこの地点へ向けて書き換える。</summary>
    public Logical.Vector3 Destination;
    public bool HasDestination;
    /// <summary>
    /// 目的地の手前の経由点(ADR-0079/M0106)。経路探索のプラグイン(Navigation)が置く。<see cref="HasWaypoint"/>のあいだ、<see cref="Steer"/>は
    /// <see cref="Destination"/>ではなくここへ向ける。<see cref="WaypointIsEnd"/>が false なら通過点(最高速度のまま、着いたかどうかは置いた側が決める)、
    /// true なら最後の点(<see cref="Destination"/>と同じく減速して止まり、着いたら<see cref="Stop"/>)。置くプラグインが無ければ使われない。
    /// </summary>
    public Logical.Vector3 Waypoint;
    public bool HasWaypoint;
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
    /// 通過点でない地点には、制動距離の手前から長さを縮めて減速するので、行き過ぎずに止まる。着いたら目的地を取り消す。
    /// </summary>
    public void Steer(in CharacterMotion Settings,Logical.Vector3 Position){
        if(!this.HasDestination){
            this.HasWaypoint=false;
            return;
        }
        Logical128.Vector3 Target;
        if(this.HasWaypoint){
            Target=this.Waypoint;
        }else{
            Target=this.Destination;
        }
        var Passing=this.HasWaypoint&&!this.WaypointIsEnd;
        var Planar=new Logical.Vector3(Target.R-Position.R,LogicalScalar.Zero,Target.F-Position.F);
        var HasDistance=LogicalScalar.TrySquareRoot(Planar.LengthSquared,out var Distance);
        if(Passing){
            // 通過点: 最高速度のまま向ける。重なったときは向きを持たない(次の tick に置く側が次の点へ進める)。
            if(HasDistance&&!Distance.IsZero){
                this.Direction=Planar/Distance;
            }else{
                this.Direction=default;
            }
            return;
        }
        if(!HasDistance||Distance<=ArrivalRadius){
            this.Stop();
            return;
        }
        // 経路の最後の点(Navigation の経路追従)には UE の固定の制動距離を使う。目的地へ直線で歩くときと、経路の通過点には使わない。
        var FixedRamp=this.HasWaypoint&&this.WaypointIsEnd&&Settings.FixedPathBrakingDistance>LogicalScalar.Zero;
        LogicalScalar Ramp;
        if(FixedRamp){
            Ramp=Settings.FixedPathBrakingDistance;
        }else if(Settings.Braking>LogicalScalar.Zero){
            Ramp=Settings.WalkSpeed*Settings.WalkSpeed/(Settings.Braking*LogicalScalar.FromInt64(2));
        }else{
            Ramp=LogicalScalar.One;
        }
        LogicalScalar Scale;
        if(Ramp>LogicalScalar.Zero){
            Scale=Distance/Ramp;
        }else{
            Scale=LogicalScalar.One;
        }
        if(Scale<SlowestApproach){
            Scale=SlowestApproach;
        }else if(Scale>LogicalScalar.One){
            Scale=LogicalScalar.One;
        }
        this.Direction=Planar/Distance*Scale;
    }
}
