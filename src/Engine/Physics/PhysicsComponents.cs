using AIGameEngine.Entities;

namespace AIGameEngine.Runtime.Physics;

public enum ColliderShape:byte{
    /// <name ja="ボックス" en="Box" es="Caja" zh="盒体" ko="박스"/>
    Box,
    /// <name ja="球" en="Sphere" es="Esfera" zh="球体" ko="스피어"/>
    Sphere,
    /// <name ja="カプセル" en="Capsule" es="Cápsula" zh="胶囊体" ko="캡슐"/>
    Capsule,
    /// <name ja="凸形状アセット" en="Convex asset" es="Recurso convexo" zh="凸体资产" ko="컨벡스 애셋"/>
    ConvexAsset,
    /// <name ja="静的な三角形メッシュ" en="Static triangle mesh" es="Malla de triángulos estática" zh="静态三角形网格体" ko="스태틱 삼각형 메시"/>
    StaticTriangleMesh,
    /// <summary><see cref="PhysicsShapeAssetKind.Compound"/> のアセット。複数の凸形状の子要素が、1つのボディとして動く（ADR-0078/M0113、破壊された破壊可能オブジェクトの破片など）。</summary>
    /// <name ja="複合形状" en="Compound" es="Compuesto" zh="复合形状" ko="복합 형태"/>
    Compound,
}

public enum PhysicsMotionType:byte{
    /// <name ja="ダイナミック" en="Dynamic" es="Dinámico" zh="动态" ko="다이내믹"/>
    Dynamic,
    /// <name ja="キネマティック" en="Kinematic" es="Cinemático" zh="运动学" ko="키네마틱"/>
    Kinematic,
}

public enum PhysicsCcdMode:byte{
    /// <name ja="離散" en="Discrete" es="Discreta" zh="离散" ko="이산"/>
    Discrete,
    /// <name ja="連続（静止物）" en="Continuous static" es="Continua (estáticos)" zh="连续（静态物体）" ko="연속(정적 물체)"/>
    ContinuousStatic,
    /// <name ja="連続（移動物も）" en="Continuous dynamic" es="Continua (dinámicos)" zh="连续（动态物体）" ko="연속(동적 물체)"/>
    ContinuousDynamic,
}

/// <summary>物ごとに、場所で変わる重力に合わせるかどうか。</summary>
public enum GravityResponse:byte{
    /// <summary>その場所に <see cref="GravitySource"/> が効けばそれに従い、効かなければ <see cref="GravitySettings"/> に従う。</summary>
    /// <name ja="場所の重力" en="Local" es="Local" zh="局部重力" ko="지역 중력"/>
    Local,
    /// <summary>重力の源と <see cref="GravitySettings"/> に関係なく、いつも標準の下向きの重力を受ける。</summary>
    /// <name ja="一様な重力" en="Uniform" es="Uniforme" zh="均匀重力" ko="균일 중력"/>
    Uniform,
}

/// <summary>座標枠の全体で、標準の重力と重力の源のどちらを使うか。</summary>
public enum GravityMethod:byte{
    /// <summary>源が効く場所は源。それ以外は標準の下向きの重力。</summary>
    /// <name ja="自動" en="Automatic" es="Automático" zh="自动" ko="자동"/>
    Automatic,
    /// <summary>源をすべて無視する。</summary>
    /// <name ja="一様な重力のみ" en="Uniform only" es="Solo uniforme" zh="仅均匀重力" ko="균일 중력만"/>
    UniformOnly,
    /// <summary>源が効かない場所は無重力にする。</summary>
    /// <name ja="重力の源のみ" en="Sources only" es="Solo fuentes" zh="仅重力源" ko="중력 소스만"/>
    SourcesOnly,
}

public enum GravityShape:byte{
    /// <summary>源の場所へ引く。表面より外では距離の 2 乗に反比例し、内側では中心に近いほど弱い。</summary>
    /// <name ja="中心へ" en="Toward center" es="Hacia el centro" zh="指向中心" ko="중심 방향"/>
    Center,
    /// <summary>どこでも同じ強さで、源の Entity の下へ引く。</summary>
    /// <name ja="一方向" en="Direction" es="Dirección" zh="单一方向" ko="단일 방향"/>
    Direction,
}

public enum GravityArea:byte{
    /// <name ja="無制限" en="Unlimited" es="Ilimitada" zh="无限制" ko="무제한"/>
    Unlimited,
    /// <name ja="球" en="Sphere" es="Esfera" zh="球体" ko="스피어"/>
    Sphere,
    /// <summary>源の Entity の向きにそろう箱。</summary>
    /// <name ja="ボックス" en="Box" es="Caja" zh="盒体" ko="박스"/>
    Box,
}

public enum GravityMode:byte{
    /// <summary>優先順位の低い源と、標準の重力を置き換える。</summary>
    /// <name ja="置き換え" en="Replace" es="Reemplazar" zh="替换" ko="대체"/>
    Replace,
    /// <summary>優先順位に関係なく、選ばれた重力に足す。</summary>
    /// <name ja="加算" en="Add" es="Añadir" zh="叠加" ko="추가"/>
    Add,
}

/// <name ja="物理の層" en="Physics layer" es="Capa de física" zh="物理层" ko="물리 레이어"/>
/// <name of="Value" ja="番号" en="Layer index" es="Índice de capa" zh="层编号" ko="레이어 번호"/>
public readonly record struct PhysicsLayer(byte Value);

/// <name ja="物理の層の組" en="Physics layer mask" es="Máscara de capas de física" zh="物理层掩码" ko="물리 레이어 마스크"/>
/// <name of="Value" ja="層のビット" en="Layer bits" es="Bits de capas" zh="层位掩码" ko="레이어 비트"/>
public readonly record struct PhysicsLayerMask(ulong Value){
    public static PhysicsLayerMask None=>default;
    public static PhysicsLayerMask All=>new(ulong.MaxValue);
    public static PhysicsLayerMask FromLayer(int Layer)=>Layer is >=0 and <64?new(1UL<<Layer):throw new ArgumentOutOfRangeException(nameof(Layer));
    public bool Contains(PhysicsLayer Layer)=>Layer.Value<64&&(this.Value&(1UL<<Layer.Value))!=0;
}

/// <name ja="物理マテリアル" en="Physical material" es="Material físico" zh="物理材质" ko="피지컬 머티리얼"/>
public struct PhysicsMaterial(){
    /// <name ja="摩擦" en="Friction" es="Fricción" zh="摩擦力" ko="마찰"/>
    public LogicalScalar Friction=LogicalScalar.FromSingle(0.5f);
    /// <name ja="反発" en="Restitution" es="Restitución" zh="弹性恢复系数" ko="반발 계수"/>
    public LogicalScalar Restitution=LogicalScalar.Zero;
}

/// <name ja="当たり判定" en="Collider" es="Colisionador" zh="碰撞体" ko="콜라이더"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,20)]
public struct Collider(){
    /// <name ja="形" en="Shape" es="Forma" zh="形状" ko="형태"/>
    public ColliderShape Shape=ColliderShape.Box;
    /// <name ja="中心" en="Center" es="Centro" zh="中心" ko="중심"/>
    public Logical.Vector3 Center;
    /// <name ja="半分の大きさ" en="Half extents" es="Semiextensiones" zh="半尺寸" ko="절반 크기"/>
    public Logical.Vector3 HalfExtents=new(
                                            LogicalScalar.FromSingle(0.5f),
                                            LogicalScalar.FromSingle(0.5f),
                                            LogicalScalar.FromSingle(0.5f));
    /// <name ja="半径" en="Radius" es="Radio" zh="半径" ko="반경"/>
    public LogicalScalar Radius=LogicalScalar.FromSingle(0.5f);
    /// <name ja="半分の高さ" en="Half height" es="Semialtura" zh="半高" ko="절반 높이"/>
    public LogicalScalar HalfHeight=LogicalScalar.FromSingle(0.5f);
    /// <name ja="物理マテリアル" en="Physical material" es="Material físico" zh="物理材质" ko="피지컬 머티리얼"/>
    public PhysicsMaterial Material=new();
    /// <name ja="層" en="Layer" es="Capa" zh="层" ko="레이어"/>
    public PhysicsLayer Layer;
    /// <name ja="衝突する層" en="Collides with" es="Colisiona con" zh="碰撞层" ko="충돌 대상 레이어"/>
    public PhysicsLayerMask CollidesWith=PhysicsLayerMask.All;
    /// <summary>形の素材の名前。凸の形では、<c>Assets/</c> で始まる JSON（<c>{"convex":[{"vertices":[…],"indices":[…]}]}</c>）の場所も書ける。</summary>
    /// <summary xml:lang="en">Name of the shape asset. For convex shapes, a JSON path starting with <c>Assets/</c> (<c>{"convex":[{"vertices":[…],"indices":[…]}]}</c>) can also be written.</summary>
    /// <summary xml:lang="es">Nombre del recurso de forma. En formas convexas también se puede escribir la ruta de un JSON que empiece por <c>Assets/</c> (<c>{"convex":[{"vertices":[…],"indices":[…]}]}</c>).</summary>
    /// <summary xml:lang="zh">形状资产的名称。凸形状时也可以写以 <c>Assets/</c> 开头的 JSON 路径（<c>{"convex":[{"vertices":[…],"indices":[…]}]}</c>）。</summary>
    /// <summary xml:lang="ko">형태 애셋의 이름. 볼록 형태에서는 <c>Assets/</c>로 시작하는 JSON(<c>{"convex":[{"vertices":[…],"indices":[…]}]}</c>) 경로도 쓸 수 있습니다.</summary>
    /// <name ja="形の素材" en="Shape asset" es="Recurso de forma" zh="形状资产" ko="형태 애셋"/>
    public string? Asset;
    /// <name ja="トリガー" en="Is trigger" es="Es disparador" zh="触发器" ko="트리거 여부"/>
    public bool IsTrigger;
}

/// <name ja="剛体" en="Rigid body" es="Cuerpo rígido" zh="刚体" ko="리지드 바디"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,21)]
public struct RigidBody(){
    /// <name ja="動き方" en="Motion type" es="Tipo de movimiento" zh="运动类型" ko="움직임 유형"/>
    public PhysicsMotionType MotionType=PhysicsMotionType.Dynamic;
    /// <name ja="質量" en="Mass" es="Masa" zh="质量" ko="질량"/>
    public LogicalScalar Mass=LogicalScalar.One;
    /// <name ja="重力の倍率" en="Gravity scale" es="Escala de gravedad" zh="重力缩放" ko="중력 배율"/>
    public LogicalScalar GravityFactor=LogicalScalar.One;
    /// <name ja="休止を許す" en="Allow sleep" es="Permitir reposo" zh="允许休眠" ko="슬립 허용"/>
    public bool AllowSleep=true;
    /// <name ja="連続衝突検出" en="CCD" es="CCD" zh="连续碰撞检测" ko="연속 충돌 감지"/>
    public PhysicsCcdMode Ccd;
    /// <summary>
    /// UE の LinearDamping（1/s、ADR-0078/M0109）。各ティックで線速度に max(0, 1 - LinearDamping × Δt) を掛ける。0 なら速度を保つ。ゲーム
    /// 実行中にシステムが値を変更でき、ボディは次回の同期時にその値を反映する。
    /// </summary>
    /// <summary xml:lang="en">UE LinearDamping (1/s, ADR-0078/M0109). Each tick multiplies linear velocity by max(0, 1 - LinearDamping × Δt). 0 keeps the speed. Systems may change it during play; the body applies it at the next sync.</summary>
    /// <summary xml:lang="es">LinearDamping de UE (1/s, ADR-0078/M0109). En cada tick multiplica la velocidad lineal por max(0, 1 - LinearDamping × Δt). 0 conserva la velocidad. Los sistemas pueden cambiarlo en juego; el cuerpo lo aplica en la siguiente sincronización.</summary>
    /// <summary xml:lang="zh">UE 的 LinearDamping（1/s，ADR-0078/M0109）。每个 tick 将线速度乘以 max(0, 1 - LinearDamping × Δt)。0 保持速度。游戏运行中系统可修改，刚体在下次同步时应用。</summary>
    /// <summary xml:lang="ko">UE의 LinearDamping(1/s, ADR-0078/M0109). 틱마다 선속도에 max(0, 1 - LinearDamping × Δt)를 곱합니다. 0이면 속도를 유지합니다. 게임 실행 중 시스템이 바꿀 수 있고 다음 동기화 때 반영됩니다.</summary>
    /// <name ja="移動の減衰" en="Linear damping" es="Amortiguación lineal" zh="线性阻尼" ko="선형 감쇠"/>
    public LogicalScalar LinearDamping;
    /// <summary>UE の AngularDamping（1/s、ADR-0078/M0109）。角速度に同様の減衰を適用する（車両は空中で3、地上で0に設定する）。</summary>
    /// <summary xml:lang="en">UE AngularDamping (1/s, ADR-0078/M0109). Applies the same damping to angular velocity (vehicles use 3 in the air and 0 on the ground).</summary>
    /// <summary xml:lang="es">AngularDamping de UE (1/s, ADR-0078/M0109). Aplica la misma amortiguación a la velocidad angular (los vehículos usan 3 en el aire y 0 en el suelo).</summary>
    /// <summary xml:lang="zh">UE 的 AngularDamping（1/s，ADR-0078/M0109）。对角速度施加同样的衰减（车辆在空中设为 3，地面设为 0）。</summary>
    /// <summary xml:lang="ko">UE의 AngularDamping(1/s, ADR-0078/M0109). 각속도에 같은 감쇠를 적용합니다(차량은 공중에서 3, 지상에서 0).</summary>
    /// <name ja="回転の減衰" en="Angular damping" es="Amortiguación angular" zh="角阻尼" ko="각 감쇠"/>
    public LogicalScalar AngularDamping;
    /// <summary>場所で変わる重力に合わせるか。<see cref="GravitySettings"/> より、この値を優先する。実行中に変えると次のティックから効く。</summary>
    /// <summary xml:lang="en">Whether to follow location-dependent gravity. This value takes priority over <see cref="GravitySettings"/>. Changes during play take effect from the next tick.</summary>
    /// <summary xml:lang="es">Si sigue la gravedad que varía según el lugar. Tiene prioridad sobre <see cref="GravitySettings"/>. Los cambios en juego se aplican desde el siguiente tick.</summary>
    /// <summary xml:lang="zh">是否跟随随位置变化的重力。此值优先于 <see cref="GravitySettings"/>。运行中修改从下一个 tick 生效。</summary>
    /// <summary xml:lang="ko">장소에 따라 달라지는 중력을 따를지 여부. <see cref="GravitySettings"/>보다 우선합니다. 실행 중 바꾸면 다음 틱부터 적용됩니다.</summary>
    /// <name ja="重力への合わせ方" en="Gravity response" es="Respuesta a la gravedad" zh="重力响应" ko="중력 반응"/>
    public GravityResponse GravityResponse;
}

/// <summary>
/// 重力の源。Entity の Transform の位置と向きを使い、大きさ（拡大縮小）は使わない。長さはどれも m で書く。
/// ほかの源と標準の重力とは、範囲の中で <see cref="Priority"/> が一番高い物だけが効き、同じなら足し合わせる。
/// </summary>
/// <name ja="重力の源" en="Gravity source" es="Fuente de gravedad" zh="重力源" ko="중력원"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,28)]
public struct GravitySource(){
    /// <name ja="有効" en="Enabled" es="Activado" zh="启用" ko="활성화"/>
    public bool Enabled=true;
    /// <name ja="引き方" en="Shape" es="Forma" zh="形状" ko="형태"/>
    public GravityShape Shape=GravityShape.Center;
    /// <summary>強さ（m/s²）。<see cref="GravityShape.Center"/> では表面での強さ。負なら押し返す。</summary>
    /// <summary xml:lang="en">Strength (m/s²). With <see cref="GravityShape.Center"/> it is the strength at the surface. Negative values push away.</summary>
    /// <summary xml:lang="es">Intensidad (m/s²). Con <see cref="GravityShape.Center"/> es la intensidad en la superficie. Negativo repele.</summary>
    /// <summary xml:lang="zh">强度（m/s²）。<see cref="GravityShape.Center"/> 时为表面处的强度。负值则排斥。</summary>
    /// <summary xml:lang="ko">세기(m/s²). <see cref="GravityShape.Center"/>에서는 표면에서의 세기. 음수면 밀어냅니다.</summary>
    /// <name ja="重力の強さ" en="Acceleration" es="Aceleración" zh="加速度" ko="가속도"/>
    public LogicalScalar Acceleration=GravityQuery.RestingStrength;
    /// <summary><see cref="GravityShape.Center"/> の表面の半径。</summary>
    /// <summary xml:lang="en">Surface radius for <see cref="GravityShape.Center"/>.</summary>
    /// <summary xml:lang="es">Radio de la superficie para <see cref="GravityShape.Center"/>.</summary>
    /// <summary xml:lang="zh"><see cref="GravityShape.Center"/> 的表面半径。</summary>
    /// <summary xml:lang="ko"><see cref="GravityShape.Center"/>의 표면 반경.</summary>
    /// <name ja="表面の半径" en="Surface radius" es="Radio de superficie" zh="表面半径" ko="표면 반경"/>
    public LogicalScalar SurfaceRadius=LogicalScalar.One;
    /// <name ja="効く範囲" en="Area" es="Área" zh="作用范围" ko="영향 범위"/>
    public GravityArea Area=GravityArea.Unlimited;
    /// <summary><see cref="GravityArea.Sphere"/> の半径。</summary>
    /// <summary xml:lang="en">Radius for <see cref="GravityArea.Sphere"/>.</summary>
    /// <summary xml:lang="es">Radio de <see cref="GravityArea.Sphere"/>.</summary>
    /// <summary xml:lang="zh"><see cref="GravityArea.Sphere"/> 的半径。</summary>
    /// <summary xml:lang="ko"><see cref="GravityArea.Sphere"/>의 반경.</summary>
    /// <name ja="範囲の半径" en="Area radius" es="Radio del área" zh="范围半径" ko="범위 반경"/>
    public LogicalScalar AreaRadius=LogicalScalar.FromInt64(10);
    /// <summary><see cref="GravityArea.Box"/> の、中心から面までの長さ。</summary>
    /// <summary xml:lang="en">Distance from center to faces for <see cref="GravityArea.Box"/>.</summary>
    /// <summary xml:lang="es">Distancia del centro a las caras de <see cref="GravityArea.Box"/>.</summary>
    /// <summary xml:lang="zh"><see cref="GravityArea.Box"/> 从中心到面的长度。</summary>
    /// <summary xml:lang="ko"><see cref="GravityArea.Box"/>의 중심에서 면까지의 길이.</summary>
    /// <name ja="範囲の箱の半分の大きさ" en="Area half extents" es="Semiextensiones del área" zh="范围半尺寸" ko="범위 절반 크기"/>
    public Logical.Vector3 AreaHalfExtents=new(5,5,5);
    /// <summary>範囲の端から内側へ、この幅で少しずつ効かせる。0 なら端で切り替わる。</summary>
    /// <summary xml:lang="en">Fades in gradually over this width from the edge of the area inward. 0 switches at the edge.</summary>
    /// <summary xml:lang="es">Se aplica gradualmente en este ancho desde el borde hacia dentro. 0 cambia en el borde.</summary>
    /// <summary xml:lang="zh">从范围边缘向内按此宽度逐渐生效。0 则在边缘直接切换。</summary>
    /// <summary xml:lang="ko">범위 끝에서 안쪽으로 이 폭에 걸쳐 서서히 적용합니다. 0이면 끝에서 바로 바뀝니다.</summary>
    /// <name ja="なじませる幅" en="Blend distance" es="Distancia de fusión" zh="混合距离" ko="블렌드 거리"/>
    public LogicalScalar BlendDistance;
    /// <name ja="優先順位" en="Priority" es="Prioridad" zh="优先级" ko="우선순위"/>
    public int Priority;
    /// <name ja="重ね方" en="Blend mode" es="Modo de combinación" zh="叠加方式" ko="중첩 방식"/>
    public GravityMode Mode=GravityMode.Replace;
}

/// <summary>この Entity の座標枠の全体で、どの重力を使うか。置かなければ <see cref="GravityMethod.Automatic"/>。実行中に変えると次のティックから効く。</summary>
/// <name ja="重力の設定" en="Gravity settings" es="Ajustes de gravedad" zh="重力设置" ko="중력 설정"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,29)]
public struct GravitySettings{
    /// <name ja="重力の使い方" en="Gravity method" es="Método de gravedad" zh="重力方式" ko="중력 방식"/>
    public GravityMethod Method;
}

/// <summary>物理の中での番号。場面が node ごとに決める。</summary>
[EcsSnapshotOutsideCells]
public struct PhysicsStableId:IRuntimeComponent<Collider>{
    public ulong Value;
}

/// <name ja="物理の回転" en="Physics rotation" es="Rotación física" zh="物理旋转" ko="물리 회전"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,23)]
public struct PhysicsRotation(){
    /// <name ja="回転" en="Rotation" es="Rotación" zh="旋转" ko="회전"/>
    public LogicalQuaternion Value=LogicalQuaternion.Identity;
}

/// <summary>剛体の所属枠で表した初期速度。実行中は各物理ティックから確定した速度を書き戻す。</summary>
/// <name ja="物理の速度" en="Physics velocity" es="Velocidad física" zh="物理速度" ko="물리 속도"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,24)]
public struct PhysicsVelocity{
    /// <name ja="移動の速度" en="Linear velocity" es="Velocidad lineal" zh="线速度" ko="선속도"/>
    public Logical.Vector3 Linear;
    /// <name ja="回転の速度" en="Angular velocity" es="Velocidad angular" zh="角速度" ko="각속도"/>
    public Logical.Vector3 Angular;
    public static PhysicsVelocity Zero=>default;
}

public enum PhysicsCachePlaybackState:byte{
    /// <name ja="停止" en="Stopped" es="Detenido" zh="已停止" ko="정지됨"/>
    Stopped,
    /// <name ja="再生中" en="Playing" es="Reproduciendo" zh="播放中" ko="재생 중"/>
    Playing,
    /// <name ja="リアルタイムに引き継ぎ済み" en="Handed off to realtime" es="Transferido a tiempo real" zh="已移交实时模拟" ko="실시간으로 인계됨"/>
    HandedOffToRealtime,
    /// <name ja="失敗" en="Faulted" es="Con error" zh="出错" ko="오류"/>
    Faulted,
}

/// <name ja="物理キャッシュの再生" en="Physics cache playback" es="Reproducción de caché física" zh="物理缓存回放" ko="물리 캐시 재생"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,25)]
public struct PhysicsCachePlayback{
    /// <name ja="キャッシュ" en="Cache" es="Caché" zh="缓存" ko="캐시"/>
    public string Cache;
    /// <name ja="再生の状態" en="Playback state" es="Estado de reproducción" zh="回放状态" ko="재생 상태"/>
    public PhysicsCachePlaybackState State;
    /// <name ja="リアルタイム計算への引き継ぎを許す" en="Allow realtime handoff" es="Permitir paso a tiempo real" zh="允许移交实时模拟" ko="실시간 전환 허용"/>
    public bool AllowRealtimeHandoff;
}
