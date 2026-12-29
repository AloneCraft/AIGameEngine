using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Runtime.Physics;

public enum ColliderShape:byte {
    Box,
    Sphere,
    Capsule,
    ConvexAsset,
    StaticTriangleMesh,
    /// <summary><see cref="PhysicsShapeAssetKind.Compound"/> のアセット。複数の凸形状の子要素が、1つのボディとして動く（ADR-0078/M0113、破壊された破壊可能オブジェクトの破片など）。</summary>
    Compound,
}

public enum PhysicsMotionType:byte {
    Dynamic,
    Kinematic,
}

public enum PhysicsCcdMode:byte {
    Discrete,
    ContinuousStatic,
    ContinuousDynamic,
}

/// <summary>物ごとに、場所で変わる重力に合わせるかどうか。</summary>
public enum GravityResponse:byte {
    /// <summary>その場所に <see cref="GravitySource"/> が効けばそれに従い、効かなければ <see cref="GravitySettings"/> に従う。</summary>
    Local,
    /// <summary>重力の源と <see cref="GravitySettings"/> に関係なく、いつも標準の下向きの重力を受ける。</summary>
    Uniform,
}

/// <summary>座標枠の全体で、標準の重力と重力の源のどちらを使うか。</summary>
public enum GravityMethod:byte {
    /// <summary>源が効く場所は源。それ以外は標準の下向きの重力。</summary>
    Automatic,
    /// <summary>源をすべて無視する。</summary>
    UniformOnly,
    /// <summary>源が効かない場所は無重力にする。</summary>
    SourcesOnly,
}

public enum GravityShape:byte {
    /// <summary>源の場所へ引く。表面より外では距離の 2 乗に反比例し、内側では中心に近いほど弱い。</summary>
    Center,
    /// <summary>どこでも同じ強さで、源の Entity の下へ引く。</summary>
    Direction,
}

public enum GravityArea:byte {
    Unlimited,
    Sphere,
    /// <summary>源の Entity の向きにそろう箱。</summary>
    Box,
}

public enum GravityMode:byte {
    /// <summary>優先順位の低い源と、標準の重力を置き換える。</summary>
    Replace,
    /// <summary>優先順位に関係なく、選ばれた重力に足す。</summary>
    Add,
}

public readonly record struct PhysicsLayer(byte Value);

public readonly record struct PhysicsLayerMask(ulong Value) {
    public static PhysicsLayerMask None=>default;
    public static PhysicsLayerMask All=>new(ulong.MaxValue);
    public static PhysicsLayerMask FromLayer(int Layer)=>Layer is >=0 and <64?new(1UL<<Layer):throw new ArgumentOutOfRangeException(nameof(Layer));
    public bool Contains(PhysicsLayer Layer)=>Layer.Value<64&&(this.Value&(1UL<<Layer.Value))!=0;
}

public struct PhysicsMaterial() {
    public LogicalScalar Friction = LogicalScalar.FromSingle(0.5f);
    public LogicalScalar Restitution = LogicalScalar.Zero;
}

[SceneComponentOrder(SceneComponentCategory.Spatial,20)]
public struct Collider() {
    public ColliderShape Shape = ColliderShape.Box;
    public Logical.Vector3 Center;
    public Logical.Vector3 HalfExtents = new(
                                            LogicalScalar.FromSingle(0.5f),
                                            LogicalScalar.FromSingle(0.5f),
                                            LogicalScalar.FromSingle(0.5f));
    public LogicalScalar Radius = LogicalScalar.FromSingle(0.5f);
    public LogicalScalar HalfHeight = LogicalScalar.FromSingle(0.5f);
    public PhysicsMaterial Material = new();
    public PhysicsLayer Layer;
    public PhysicsLayerMask CollidesWith = PhysicsLayerMask.All;
    /// <summary>形の素材の名前。凸の形では、<c>Assets/</c> で始まる JSON（<c>{"convex":[{"vertices":[…],"indices":[…]}]}</c>）の場所も書ける。</summary>
    public string? Asset;
    public bool IsTrigger;
}

[SceneComponentOrder(SceneComponentCategory.Spatial,21)]
public struct RigidBody() {
    public PhysicsMotionType MotionType = PhysicsMotionType.Dynamic;
    public LogicalScalar Mass = LogicalScalar.One;
    public LogicalScalar GravityFactor = LogicalScalar.One;
    public bool AllowSleep = true;
    public PhysicsCcdMode Ccd;
    /// <summary>
    /// UE の LinearDamping（1/s、ADR-0078/M0109）。各ティックで線速度に max(0, 1 - LinearDamping × Δt) を掛ける。0 なら速度を保つ。ゲーム
    /// 実行中にシステムが値を変更でき、ボディは次回の同期時にその値を反映する。
    /// </summary>
    public LogicalScalar LinearDamping;
    /// <summary>UE の AngularDamping（1/s、ADR-0078/M0109）。角速度に同様の減衰を適用する（車両は空中で3、地上で0に設定する）。</summary>
    public LogicalScalar AngularDamping;
    /// <summary>場所で変わる重力に合わせるか。<see cref="GravitySettings"/> より、この値を優先する。実行中に変えると次のティックから効く。</summary>
    public GravityResponse GravityResponse;
}

/// <summary>
/// 重力の源。Entity の Transform の位置と向きを使い、大きさ（拡大縮小）は使わない。長さはどれも m で書く。
/// ほかの源と標準の重力とは、範囲の中で <see cref="Priority"/> が一番高い物だけが効き、同じなら足し合わせる。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,28)]
public struct GravitySource() {
    public bool Enabled = true;
    public GravityShape Shape = GravityShape.Center;
    /// <summary>強さ（m/s²）。<see cref="GravityShape.Center"/> では表面での強さ。負なら押し返す。</summary>
    public LogicalScalar Acceleration = GravityQuery.RestingStrength;
    /// <summary><see cref="GravityShape.Center"/> の表面の半径。</summary>
    public LogicalScalar SurfaceRadius = LogicalScalar.One;
    public GravityArea Area = GravityArea.Unlimited;
    /// <summary><see cref="GravityArea.Sphere"/> の半径。</summary>
    public LogicalScalar AreaRadius = LogicalScalar.FromInt64(10);
    /// <summary><see cref="GravityArea.Box"/> の、中心から面までの長さ。</summary>
    public Logical.Vector3 AreaHalfExtents = new(5,5,5);
    /// <summary>範囲の端から内側へ、この幅で少しずつ効かせる。0 なら端で切り替わる。</summary>
    public LogicalScalar BlendDistance;
    public int Priority;
    public GravityMode Mode = GravityMode.Replace;
}

/// <summary>この Entity の座標枠の全体で、どの重力を使うか。置かなければ <see cref="GravityMethod.Automatic"/>。実行中に変えると次のティックから効く。</summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,29)]
public struct GravitySettings {
    public GravityMethod Method;
}

/// <summary>物理の中での番号。場面が node ごとに決める。</summary>
[EcsSnapshotOutsideCells]
public struct PhysicsStableId:IRuntimeComponent<Collider> {
    public ulong Value;
}

[SceneComponentOrder(SceneComponentCategory.Spatial,23)]
public struct PhysicsRotation() {
    public LogicalQuaternion Value = LogicalQuaternion.Identity;
}

/// <summary>剛体の所属枠で表した初期速度。実行中は各物理ティックから確定した速度を書き戻す。</summary>
[SceneComponentOrder(SceneComponentCategory.Spatial,24)]
public struct PhysicsVelocity {
    public Logical.Vector3 Linear;
    public Logical.Vector3 Angular;
    public static PhysicsVelocity Zero=>default;
}

public enum PhysicsCachePlaybackState:byte {
    Stopped,
    Playing,
    HandedOffToRealtime,
    Faulted,
}

[SceneComponentOrder(SceneComponentCategory.Spatial,25)]
public struct PhysicsCachePlayback {
    public string Cache;
    public PhysicsCachePlaybackState State;
    public bool AllowRealtimeHandoff;
}
