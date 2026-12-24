using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Character;
public enum CharacterMotionMode:byte {
    Walking,
    Falling,
}
/// <summary>
/// UnrealのCharacterMovementComponentに相当するキネマティックなキャラクター移動（ADR-0067）。単位はメートル、秒、度で、Yが上。
/// 既定値はUnrealのThirdPerson Blueprintと同じ。EntityのTransform位置はカプセルの中心を表す。
/// <see cref="CapsuleHalfHeight"/>はUnrealと同じく半球部分を含む。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Gameplay,10)]
public struct CharacterMotion() {
    public LogicalScalar CapsuleRadius=LogicalScalar.ParseInvariant("0.35");
    public LogicalScalar CapsuleHalfHeight=LogicalScalar.ParseInvariant("0.9");
    public LogicalScalar WalkSpeed=LogicalScalar.FromSingle(6f);
    public LogicalScalar MinAnalogWalkSpeed=LogicalScalar.ParseInvariant("0.2");
    public LogicalScalar Acceleration=LogicalScalar.FromSingle(15f);
    public LogicalScalar Braking=LogicalScalar.FromSingle(20f);
    public LogicalScalar AirBraking=LogicalScalar.FromSingle(15f);
    /// <summary>UE の <c>FixedPathBrakingDistance</c>(<c>bUseFixedBrakingDistanceForPaths</c>。m)。経路の最後の点へ近づくとき、この距離の手前から減速する。0 ならキャラクターの制動(速さの 2 乗 ÷ 2 × 制動)から計算する(ADR-0078/M0112。TopDown は 2 m)。</summary>
    public LogicalScalar FixedPathBrakingDistance=LogicalScalar.Zero;
    public LogicalScalar GroundFriction=LogicalScalar.FromSingle(8f);
    /// <summary>入力がないブレーキ中の摩擦（Unreal独自のブレーキ摩擦に係数を掛けた値）。</summary>
    public LogicalScalar BrakingFriction=LogicalScalar.Zero;
    public LogicalScalar JumpSpeed=LogicalScalar.FromSingle(5f);
    public LogicalScalar AirControl=LogicalScalar.ParseInvariant("0.35");
    public LogicalScalar AirControlBoostMultiplier=LogicalScalar.FromSingle(2f);
    public LogicalScalar AirControlBoostVelocityThreshold=LogicalScalar.FromSingle(0.25f);
    public LogicalScalar GravityScale=LogicalScalar.One;
    public LogicalScalar StepHeight=LogicalScalar.ParseInvariant("0.45");
    [Angle(AngleUnit.Degrees)]
    public LogicalScalar MaxSlopeDegrees=LogicalScalar.ParseInvariant("44.765083");
    [Angle(AngleUnit.Degrees)]
    public LogicalScalar TurnRateDegrees=LogicalScalar.FromSingle(500f);
    public bool FaceMovement=true;
    /// <summary>地面を歩いて、この距離(m)進むごとに <see cref="Footstep"/> を1回送る。0以下なら送らない。</summary>
    public LogicalScalar StepLength=LogicalScalar.ParseInvariant("1.2");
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
    /// <summary>場所で変わる重力に合わせるか。<see cref="GravitySettings"/> より、この値を優先する。実行中に変えると次のティックから効く。</summary>
    public GravityResponse GravityResponse=GravityResponse.Local;
    /// <summary>重力の向きが変わったとき、体と視点の「上」が1秒に回る角度。丸い地面を歩くときの小さな変化には遅れない。0以下ならすぐに向く。</summary>
    [Angle(AngleUnit.Degrees)]
    public LogicalScalar UpTurnRateDegrees=LogicalScalar.FromInt64(360);
}
/// <summary>権威ある移動状態。スナップショットの一部なので、リプレイも決定的に継続する。</summary>
[SceneComponentOrder(SceneComponentCategory.Gameplay,11)]
public struct CharacterMotionState {
    /// <summary>ワールドの軸で表した速度(m/s)。</summary>
    public Logical.Vector3 Velocity;
    public CharacterMotionMode Mode;
    /// <summary>今の「上」に直角な面の中の、ワールドの軸で表した単位向き。最初のティックでTransformから初期化するまではゼロ。</summary>
    public Logical.Vector3 Facing;
    /// <summary>前回の <see cref="Footstep"/> からの歩行距離(m)。</summary>
    public LogicalScalar StrideDistance;
    /// <summary>最初のティックが実行済みで、<see cref="CharacterMotion.SnapToPlaneAtStart"/>の処理も完了している。</summary>
    public bool PlaneSnapped;
    /// <summary>ワールドの+Uを今の「上」へ移す回転。<see cref="CharacterMotion"/> の処理が重力から決める。最初のティックまでは、すべての成分がゼロ。</summary>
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
[SceneComponentOrder(SceneComponentCategory.Gameplay,12)]
public struct MoveIntent {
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
