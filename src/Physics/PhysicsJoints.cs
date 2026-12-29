using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Runtime.Physics;

public enum JointType:byte {
    /// <summary>軸のまわりにだけ回る（扉、車輪）。</summary>
    Hinge,
    /// <summary>1 点でつながり、どの向きにも回る（鎖、肩）。</summary>
    Ball,
    /// <summary>まったく動かない。力で外れるようにもできる。</summary>
    Fixed,
    /// <summary>軸に沿ってだけ動く（引き出し、昇降機）。</summary>
    Slider,
    /// <summary>2 点の間の距離だけを決める（縄、棒、ばね）。</summary>
    Distance,
}

/// <summary>
/// 2 つの剛体をつなぐ関節。関節の Entity を置いた場所がつなぐ点になり、その +U が軸になる。つなぐ位置は、両方の剛体がそろった最初の
/// ティックに決まる。距離の関節では、2 つ目の点は相手の剛体の <see cref="JointSocket"/> の場所になる（<see cref="SharedPoint"/> なら関節の場所）。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,26)]
public struct Joint() {
    public JointType Type=JointType.Hinge;
    /// <summary>1 つ目の剛体の <see cref="JointSocket"/> の名前。空なら、この Entity 自身か、いちばん近い親の剛体。</summary>
    public string First="";
    /// <summary>2 つ目の剛体の名前。同じ名前が複数あるときは、関節にいちばん近い物を選ぶ。空なら世界に固定する。</summary>
    public string Second="";
    /// <summary>距離の関節で、2 つ目の点も、相手の <see cref="JointSocket"/> の場所でなく関節の場所にするか。伸び縮みする 1 点のつなぎになる。</summary>
    public bool SharedPoint;
    /// <summary>つないだ 2 つの剛体どうしもぶつかるか。</summary>
    public bool CollideConnected;
    /// <summary>動ける範囲を区切るか。角度は蝶番と球のひねり、長さは直動と距離で使う。</summary>
    public bool Limited;
    [Angle(AngleUnit.Radians)]public LogicalScalar MinimumAngle;
    [Angle(AngleUnit.Radians)]public LogicalScalar MaximumAngle;
    public LogicalScalar MinimumDistance;
    public LogicalScalar MaximumDistance;
    /// <summary>球の関節で、軸どうしが開ける角度。0 なら区切らない。</summary>
    [Angle(AngleUnit.Radians)]public LogicalScalar SwingLimit;
    /// <summary>モーターが出せる力の上限（蝶番は N·m、直動は N）。0 ならモーターは無い。</summary>
    public LogicalScalar MotorForce;
    /// <summary>蝶番のモーターが目指す速さ（毎秒の角度）。</summary>
    [Angle(AngleUnit.Radians)]public LogicalScalar MotorTurnRate;
    /// <summary>直動のモーターが目指す速さ（m/s）。</summary>
    public LogicalScalar MotorSpeed;
    /// <summary>ばねの強さ（蝶番と球は N·m/rad、直動と距離は N/m）。0 ならばねは無い。</summary>
    public LogicalScalar Stiffness;
    /// <summary>ばねの揺れを止める強さ。</summary>
    public LogicalScalar Damping;
    [Angle(AngleUnit.Radians)]public LogicalScalar RestAngle;
    public LogicalScalar RestDistance;
    /// <summary>この力（N）を超えると外れる。0 なら外れない。</summary>
    public LogicalScalar BreakForce;
    /// <summary>この回す力（N·m）を超えると外れる。0 なら外れない。</summary>
    public LogicalScalar BreakTorque;
}

/// <summary>関節のつなぎ先。剛体か、その子の Entity に付ける。距離の関節は、この Entity の場所につながる。</summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,27)]
public struct JointSocket() {
    public string Name="";
}

/// <summary>関節の実行中の状態。つなぐ位置とためた力を持つので、保存した場面は同じ動きで続く。</summary>
[EcsSnapshotOutsideCells]
public struct JointState:IRuntimeComponent<Joint> {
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
public struct JointPlacement {
    public Logical.Vector3 FirstPoint;
    public LogicalQuaternion FirstFrame;
    public Logical.Vector3 SecondPoint;
    public LogicalQuaternion SecondFrame;
}

public readonly record struct PhysicsJointDescription(Entity Entity,ulong StableId,Joint Settings,Entity First,Entity Second,JointPlacement Placement,
    Logical.Vector3 PointImpulse=default,Logical.Vector3 TurnImpulse=default);

public readonly record struct PhysicsJointState(bool Broken,Logical.Vector3 PointImpulse,Logical.Vector3 TurnImpulse,
    LogicalScalar Position,LogicalScalar Force,LogicalScalar Torque);
