using System.Numerics;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Destruction;
/// <summary>破壊時にも位置を保つ <see cref="Destructible"/> の破片（UE のアンカーフィールド）。</summary>
public enum DestructibleAnchor:byte{
    /// <summary>None：オブジェクトが壊れると、すべての破片が落下する。</summary>
    /// <name ja="なし" en="None" es="Ninguno" zh="无" ko="없음"/>
    None,
    /// <summary>オブジェクトの最下部の面（1 cm 以内）にある破片。壁や柱の足元を保持する。<c>RigidBody</c> のないオブジェクトに限る。</summary>
    /// <name ja="下面" en="Bottom" es="Base" zh="底部" ko="바닥"/>
    Bottom,
}
/// <summary>
/// 壊れるオブジェクト（ADR-0078/M0113、UE の Geometry Collection）。シーンノード上で <c>Collider</c>（ボックス、元の体積）と並べて配置する。落下・回転
/// するオブジェクトには <c>RigidBody</c> も付ける。ビルド時にノードの破断アセットを生成し、ボックス（または閉じた凸メッシュである <see cref="SourceMesh"/>）を
/// <see cref="Seed"/> に従って <see cref="FragmentCount"/> 個のボロノイ破片に分割する。それらを <see cref="ClusterCount"/> 個の
/// クラスターにまとめ、さらに階層ごとに <see cref="ClusterLevels"/> 段にまとめる。接触する破片同士は、共有面積と <see cref="BondStrength"/> の積を
/// 結合の強度として接続し、<c>Assets/Destruction/&lt;FractureAsset&gt;.cgefracture</c> に保存する。実行時は破片として描画し（外側は
/// <see cref="OuterColor"/>、切断面は <see cref="InteriorColor"/>）、衝突物の力積で結合にひずみを加える。過去の衝撃による内部ひずみは
/// <see cref="StrainDecay"/> に従って減衰し、その値を含むひずみが強度に達すると結合が切れる。分離した部分は独立したボディになり、固定された破片は動かない。破片は分離から
/// <see cref="FragmentLifetime"/> 秒後に削除され、一度に存在できる分離破片は最大 <see cref="FragmentBudget"/> 個で、古いものから削除される。
/// 道具で割ってある形を使うときは <see cref="PreCut"/> にする。
/// ノードの大きさ（スケール）を変えると、破片の重さは体積に、結合の強さは面積に合わせて変わる。ただしビルドが分割する物では、サイズはコライダーで決め、スケールは 1 にする。
/// </summary>
/// <name ja="破壊可能" en="Destructible" es="Destructible" zh="可破坏物" ko="파괴 가능"/>
[SceneComponentOrder(SceneComponentCategory.Spatial,22)]
public struct Destructible(){
    /// <summary>
    /// 事前生成したアセットの名前（英字、数字、<c>-_.</c>）。ファイルは <c>Assets/Destruction/&lt;name&gt;.cgefracture</c>。同じ名前のノードは、同
    /// じ元形状と分割方法を共有する必要がある。
    /// </summary>
    /// <name ja="破断アセット" en="Fracture asset" es="Asset de fractura" zh="破裂资产" ko="프랙처 애셋"/>
    /// <summary xml:lang="en">Name of the pre-generated asset (letters, digits and <c>-_.</c>). The file is <c>Assets/Destruction/&lt;name&gt;.cgefracture</c>. Nodes with the same name must share the same source shape and fracture method.</summary>
    /// <summary xml:lang="es">Nombre del asset generado de antemano (letras, dígitos y <c>-_.</c>). El archivo es <c>Assets/Destruction/&lt;name&gt;.cgefracture</c>. Los nodos con el mismo nombre deben compartir la misma forma original y el mismo método de fractura.</summary>
    /// <summary xml:lang="zh">预先生成的资产名称（字母、数字和 <c>-_.</c>）。文件为 <c>Assets/Destruction/&lt;name&gt;.cgefracture</c>。同名节点必须使用相同的原始形状和分割方法。</summary>
    /// <summary xml:lang="ko">미리 생성한 애셋의 이름(영문자, 숫자, <c>-_.</c>). 파일은 <c>Assets/Destruction/&lt;name&gt;.cgefracture</c>입니다. 이름이 같은 노드는 원래 모양과 분할 방법이 같아야 합니다.</summary>
    public string FractureAsset=string.Empty;
    /// <summary>ボロノイ破片の数（2～256）。</summary>
    /// <name ja="破片数" en="Fragment count" es="Número de fragmentos" zh="碎片数量" ko="파편 수"/>
    /// <summary xml:lang="en">Number of Voronoi fragments (2 to 256).</summary>
    /// <summary xml:lang="es">Número de fragmentos de Voronoi (de 2 a 256).</summary>
    /// <summary xml:lang="zh">Voronoi 碎片的数量（2～256）。</summary>
    /// <summary xml:lang="ko">보로노이 파편의 수(2~256).</summary>
    public int FragmentCount=DestructionDefaults.FragmentCount;
    /// <summary>破片を分割する生成点を決めるシード。同じシードなら、バイト単位で同じ分割結果になる。</summary>
    /// <name ja="シード" en="Seed" es="Semilla" zh="随机种子" ko="시드"/>
    /// <summary xml:lang="en">Seed that determines the points used to split the fragments. The same seed gives a byte-for-byte identical result.</summary>
    /// <summary xml:lang="es">Semilla que decide los puntos de generación para dividir los fragmentos. Con la misma semilla, la división es idéntica byte a byte.</summary>
    /// <summary xml:lang="zh">决定分割碎片所用生成点的种子。种子相同时，分割结果逐字节一致。</summary>
    /// <summary xml:lang="ko">파편을 나누는 생성점을 정하는 시드. 시드가 같으면 바이트 단위로 같은 분할 결과가 나옵니다.</summary>
    public int Seed=0;
    /// <summary>破片をまとめる最上位クラスターの数。0 の場合は √<see cref="FragmentCount"/> に最も近い整数を選ぶ。</summary>
    /// <name ja="クラスター数" en="Cluster count" es="Número de clústeres" zh="簇数量" ko="클러스터 수"/>
    /// <summary xml:lang="en">Number of top-level clusters that group the fragments. 0 picks the integer closest to √<see cref="FragmentCount"/>.</summary>
    /// <summary xml:lang="es">Número de clústeres de nivel superior que agrupan los fragmentos. Con 0 se elige el entero más cercano a √<see cref="FragmentCount"/>.</summary>
    /// <summary xml:lang="zh">归并碎片的最高层簇数量。为 0 时取最接近 √<see cref="FragmentCount"/> 的整数。</summary>
    /// <summary xml:lang="ko">파편을 묶는 최상위 클러스터의 수. 0이면 √<see cref="FragmentCount"/>에 가장 가까운 정수를 고릅니다.</summary>
    public int ClusterCount=0;
    /// <summary>
    /// クラスター階層の段数（1～4、M0124、UE の Geometry Collection の階層）。各段で、直前の段のクラスターをそれぞれ、その中の破片数の平方根に最も近い整数個のクラスターに分割す
    /// る。2 の場合、オブジェクトはまず大きな塊に分かれ、各塊がさらに小さな塊に分かれてから破片になる。
    /// </summary>
    /// <name ja="クラスター階層数" en="Cluster levels" es="Niveles de clústeres" zh="簇层级数" ko="클러스터 레벨 수"/>
    /// <summary xml:lang="en">Number of cluster hierarchy levels (1 to 4, like the UE Geometry Collection hierarchy). Each level splits every cluster of the level above into the integer number of clusters closest to the square root of its fragment count. With 2, the object first breaks into large chunks, then each chunk into smaller chunks, and finally into fragments.</summary>
    /// <summary xml:lang="es">Número de niveles de la jerarquía de clústeres (de 1 a 4, como la jerarquía de Geometry Collection de UE). Cada nivel divide cada clúster del nivel anterior en el número entero de clústeres más cercano a la raíz cuadrada de sus fragmentos. Con 2, el objeto se rompe primero en bloques grandes, luego cada bloque en bloques pequeños y por último en fragmentos.</summary>
    /// <summary xml:lang="zh">簇层级的层数（1～4，相当于 UE 的 Geometry Collection 层级）。每一层把上一层的每个簇再分成最接近其碎片数平方根的整数个簇。为 2 时，对象先裂成大块，大块再裂成小块，最后裂成碎片。</summary>
    /// <summary xml:lang="ko">클러스터 계층의 단계 수(1~4, UE의 Geometry Collection 계층). 각 단계에서 앞 단계의 클러스터를 그 안의 파편 수의 제곱근에 가장 가까운 정수 개의 클러스터로 나눕니다. 2이면 오브젝트가 먼저 큰 덩어리로, 각 덩어리가 작은 덩어리로 나뉜 뒤 파편이 됩니다.</summary>
    public int ClusterLevels=DestructionDefaults.ClusterLevels;
    /// <summary>コライダーのボックスの代わりに分割する、ゲームのフォルダー内にある閉じた凸形状の <c>.glb</c>。空ならボックスを使う。</summary>
    /// <name ja="元メッシュ" en="Source mesh" es="Malla de origen" zh="源网格" ko="원본 메시"/>
    /// <summary xml:lang="en">A closed convex <c>.glb</c> inside the game folder to split instead of the collider box. Empty uses the box.</summary>
    /// <summary xml:lang="es">Un <c>.glb</c> convexo y cerrado, dentro de la carpeta del juego, que se divide en lugar de la caja del colisionador. Si está vacío se usa la caja.</summary>
    /// <summary xml:lang="zh">代替碰撞体盒子进行分割的、游戏文件夹内的封闭凸形 <c>.glb</c>。留空则使用盒子。</summary>
    /// <summary xml:lang="ko">콜라이더 상자 대신 분할할, 게임 폴더 안의 닫힌 볼록 <c>.glb</c>. 비우면 상자를 씁니다.</summary>
    public string SourceMesh=string.Empty;
    /// <summary>
    /// <see cref="SourceMesh"/> は、すでに割ってある形である。形を持つノード（名前の順）が、そのまま 1 つずつの破片になる。破片は凸でなくてもよく、当たりは凸の形で包む。
    /// 描くときは、<see cref="SourceMesh"/> の形と材質をそのまま使う。<see cref="FragmentCount"/>・<see cref="Seed"/> と色は使わない。
    /// 当たりには、<c>Collider</c> の <c>Shape</c> を <c>Compound</c>、<c>Asset</c> を <c>Assets/Destruction/&lt;name&gt;.cgefracture</c> にすると、破片の形を全部まとめて使える。
    /// </summary>
    /// <name ja="分割済み" en="Pre-cut" es="Precortado" zh="已预切割" ko="미리 분할됨"/>
    /// <summary xml:lang="en"><see cref="SourceMesh"/> is a shape that is already cut. Each node with a shape (in name order) becomes one fragment. Fragments need not be convex; collision wraps them in a convex shape. Drawing uses the shape and materials of <see cref="SourceMesh"/> as they are. <see cref="FragmentCount"/>, <see cref="Seed"/> and the colors are not used. For collision, setting <c>Shape</c> of <c>Collider</c> to <c>Compound</c> and <c>Asset</c> to <c>Assets/Destruction/&lt;name&gt;.cgefracture</c> uses all fragment shapes together.</summary>
    /// <summary xml:lang="es"><see cref="SourceMesh"/> es una forma ya cortada. Cada nodo con forma (por orden de nombre) pasa a ser un fragmento. Los fragmentos no tienen que ser convexos; la colisión los envuelve en una forma convexa. Se dibuja con la forma y los materiales de <see cref="SourceMesh"/> tal cual. No se usan <see cref="FragmentCount"/>, <see cref="Seed"/> ni los colores. Para la colisión, si el <c>Shape</c> del <c>Collider</c> es <c>Compound</c> y el <c>Asset</c> es <c>Assets/Destruction/&lt;name&gt;.cgefracture</c>, se usan juntas todas las formas de los fragmentos.</summary>
    /// <summary xml:lang="zh"><see cref="SourceMesh"/> 是已经切割好的形状。带形状的节点（按名称顺序）各自成为一个碎片。碎片不必是凸形，碰撞时用凸形包住。绘制时直接使用 <see cref="SourceMesh"/> 的形状和材质。不使用 <see cref="FragmentCount"/>、<see cref="Seed"/> 和颜色。碰撞方面，把 <c>Collider</c> 的 <c>Shape</c> 设为 <c>Compound</c>、<c>Asset</c> 设为 <c>Assets/Destruction/&lt;name&gt;.cgefracture</c>，即可一起使用全部碎片的形状。</summary>
    /// <summary xml:lang="ko"><see cref="SourceMesh"/>가 이미 분할해 둔 모양입니다. 모양을 가진 노드(이름순)가 그대로 하나씩 파편이 됩니다. 파편은 볼록하지 않아도 되며 충돌은 볼록한 모양으로 감쌉니다. 그릴 때는 <see cref="SourceMesh"/>의 모양과 머티리얼을 그대로 씁니다. <see cref="FragmentCount"/>, <see cref="Seed"/>와 색은 쓰지 않습니다. 충돌에는 <c>Collider</c>의 <c>Shape</c>를 <c>Compound</c>, <c>Asset</c>을 <c>Assets/Destruction/&lt;name&gt;.cgefracture</c>로 하면 모든 파편 모양을 함께 쓸 수 있습니다.</summary>
    public bool PreCut=false;
    /// <summary><see cref="PreCut"/> の形の材質を替える。モデルの材質の番号の順に、<c>MeshMaterials.Paths</c> と同じ書き方で並べる。</summary>
    /// <name ja="材質の差し替え" en="Material overrides" es="Materiales sustitutos" zh="替换材质" ko="머티리얼 교체"/>
    /// <summary xml:lang="en">Replaces the materials of the <see cref="PreCut"/> shape. List them in the order of the model material numbers, written the same way as <c>MeshMaterials.Paths</c>.</summary>
    /// <summary xml:lang="es">Sustituye los materiales de la forma <see cref="PreCut"/>. Se enumeran según el orden de los materiales del modelo, escritos igual que en <c>MeshMaterials.Paths</c>.</summary>
    /// <summary xml:lang="zh">替换 <see cref="PreCut"/> 形状的材质。按模型材质编号的顺序排列，写法与 <c>MeshMaterials.Paths</c> 相同。</summary>
    /// <summary xml:lang="ko"><see cref="PreCut"/> 모양의 머티리얼을 바꿉니다. 모델의 머티리얼 번호 순서로, <c>MeshMaterials.Paths</c>와 같은 방식으로 적습니다.</summary>
    public string Materials=string.Empty;
    /// <summary>破片の密度（kg/m³。木材は約500、コンクリートは約2400）。</summary>
    /// <name ja="密度" en="Density" es="Densidad" zh="密度" ko="밀도"/>
    /// <summary xml:lang="en">Density of the fragments (kg/m³; wood is about 500, concrete about 2400).</summary>
    /// <summary xml:lang="es">Densidad de los fragmentos (kg/m³; la madera unos 500, el hormigón unos 2400).</summary>
    /// <summary xml:lang="zh">碎片的密度（kg/m³。木材约 500，混凝土约 2400）。</summary>
    /// <summary xml:lang="ko">파편의 밀도(kg/m³. 목재 약 500, 콘크리트 약 2400).</summary>
    public LogicalScalar Density=LogicalScalar.FromInt64(DestructionDefaults.Density);
    /// <summary>結合が切れるまでに、面積1平方メートルあたりが受けるひずみ（N·s/m²）。ひずみは力積であり、質量100 kgのキャラクターが速度6 m/sで衝突すると600 N·sになる。</summary>
    /// <name ja="結合の強度" en="Bond strength" es="Resistencia de unión" zh="连接强度" ko="결합 강도"/>
    /// <summary xml:lang="en">Strain per square metre of area that a bond takes before it breaks (N·s/m²). Strain is an impulse: a 100 kg character hitting at 6 m/s gives 600 N·s.</summary>
    /// <summary xml:lang="es">Tensión por metro cuadrado de superficie que soporta una unión antes de romperse (N·s/m²). La tensión es un impulso: un personaje de 100 kg que choca a 6 m/s produce 600 N·s.</summary>
    /// <summary xml:lang="zh">连接断裂前每平方米面积承受的应变（N·s/m²）。应变是冲量：质量 100 kg 的角色以 6 m/s 撞击为 600 N·s。</summary>
    /// <summary xml:lang="ko">결합이 끊어지기까지 면적 1제곱미터가 받는 변형(N·s/m²). 변형은 충격량이며, 질량 100 kg의 캐릭터가 6 m/s로 부딪히면 600 N·s입니다.</summary>
    public LogicalScalar BondStrength=LogicalScalar.FromInt64(DestructionDefaults.BondStrength);
    /// <summary>正なら、触れる面積に関係なく、どの結合もこのひずみ（N·s）で切れる（UE の Damage Threshold）。</summary>
    /// <name ja="破断ひずみ" en="Damage threshold" es="Umbral de daño" zh="破坏阈值" ko="대미지 한계치"/>
    /// <summary xml:lang="en">If positive, every bond breaks at this strain (N·s) regardless of contact area (UE Damage Threshold).</summary>
    /// <summary xml:lang="es">Si es positivo, todas las uniones se rompen con esta tensión (N·s), sin importar la superficie de contacto (Damage Threshold de UE).</summary>
    /// <summary xml:lang="zh">若为正数，无论接触面积多大，所有连接都在此应变（N·s）下断裂（UE 的 Damage Threshold）。</summary>
    /// <summary xml:lang="ko">양수이면 접촉 면적과 관계없이 모든 결합이 이 변형(N·s)에서 끊어집니다(UE의 Damage Threshold).</summary>
    public LogicalScalar BreakStrain=LogicalScalar.Zero;
    /// <summary>同じクラスター内の結合を、クラスター間の結合よりどれだけ強くするか。両破片を含むクラスターの各階層で一度ずつ適用するため、衝撃でまず最上位のクラスター全体が外れ、続いて下位クラスター、最後に個々の破片が分離する。</summary>
    /// <name ja="クラスター強度の倍率" en="Cluster strength scale" es="Escala de resistencia de clúster" zh="簇强度倍率" ko="클러스터 강도 배율"/>
    /// <summary xml:lang="en">How much stronger bonds inside a cluster are than bonds between clusters. It applies once for each cluster level that contains both fragments, so an impact first breaks off whole top-level clusters, then lower clusters, and finally single fragments.</summary>
    /// <summary xml:lang="es">Cuánto más fuertes son las uniones dentro de un clúster que las uniones entre clústeres. Se aplica una vez por cada nivel de clúster que contiene ambos fragmentos, de modo que un impacto desprende primero clústeres superiores enteros, luego los inferiores y por último fragmentos sueltos.</summary>
    /// <summary xml:lang="zh">同一簇内的连接比簇间连接强多少。对同时包含两个碎片的每个簇层级各应用一次，因此冲击先使最高层的整簇脱落，然后是下层簇，最后是单个碎片。</summary>
    /// <summary xml:lang="ko">같은 클러스터 안의 결합을 클러스터 사이의 결합보다 얼마나 강하게 할지 정합니다. 두 파편을 모두 포함하는 클러스터 단계마다 한 번씩 적용하므로, 충격을 받으면 먼저 최상위 클러스터가 통째로 떨어지고, 이어서 하위 클러스터, 마지막에 개별 파편이 분리됩니다.</summary>
    public LogicalScalar ClusterStrengthScale=LogicalScalar.FromInt64(2);
    /// <summary>
    /// 過去の衝撃による内部ひずみが、1秒あたりにどれだけ減衰するか（M0124、UE の Chaos internal strain）。各ティックで結合はその値の max(0, 1 − decay × Δt
    /// ) を保持するため、短い間隔で繰り返し叩けば、一度では壊れないものも壊れる。0 なら減衰しない。60 Hz で60以上なら一度で消え、M0113 と同じ動作になる。物体の上に載り続けるボディによる
    /// 静的荷重は内部ひずみに加算されない。
    /// </summary>
    /// <name ja="ひずみの減衰" en="Strain decay" es="Atenuación de tensión" zh="应变衰减" ko="변형 감쇠"/>
    /// <summary xml:lang="en">How much the internal strain from past impacts decays per second (UE Chaos internal strain). Each tick a bond keeps max(0, 1 − decay × Δt) of it, so hits repeated at short intervals can break what one hit cannot. 0 means no decay. At 60 Hz, 60 or more clears it in one tick. The static load of a body resting on the object is not added to the internal strain.</summary>
    /// <summary xml:lang="es">Cuánto se atenúa por segundo la tensión interna de impactos anteriores (Chaos internal strain de UE). En cada tick la unión conserva max(0, 1 − decay × Δt) de ella, así que golpes repetidos a intervalos cortos rompen lo que uno solo no rompe. Con 0 no se atenúa. A 60 Hz, 60 o más la elimina de una vez. La carga estática de un cuerpo apoyado sobre el objeto no se suma a la tensión interna.</summary>
    /// <summary xml:lang="zh">过去冲击造成的内部应变每秒衰减多少（UE 的 Chaos internal strain）。每个 Tick，连接保留其 max(0, 1 − decay × Δt)，因此短间隔反复敲击能打碎一次打不碎的东西。为 0 时不衰减。60 Hz 下取 60 以上会一次清零。压在物体上的刚体所产生的静载荷不计入内部应变。</summary>
    /// <summary xml:lang="ko">과거의 충격으로 생긴 내부 변형이 1초에 얼마나 줄어드는지 정합니다(UE의 Chaos internal strain). 각 틱마다 결합은 그 값의 max(0, 1 − decay × Δt)를 유지하므로, 짧은 간격으로 거듭 치면 한 번에 안 깨지는 것도 깨집니다. 0이면 줄지 않습니다. 60 Hz에서 60 이상이면 한 번에 사라집니다. 물체 위에 계속 얹혀 있는 바디의 정적 하중은 내부 변형에 더하지 않습니다.</summary>
    public LogicalScalar StrainDecay=LogicalScalar.One/LogicalScalar.FromInt64(2);
    /// <summary>力積のうち、衝撃点から一つ隣の破片に伝わる割合（0～1）。隣接する輪ごとに適用する。</summary>
    /// <name ja="衝撃の伝わる割合" en="Damage propagation" es="Propagación del daño" zh="伤害传播" ko="대미지 전파"/>
    /// <summary xml:lang="en">Fraction of the impulse passed on to the next fragment from the impact point (0 to 1). Applied to each ring of neighbors.</summary>
    /// <summary xml:lang="es">Parte del impulso que pasa al fragmento siguiente desde el punto de impacto (de 0 a 1). Se aplica en cada anillo de vecinos.</summary>
    /// <summary xml:lang="zh">冲量从撞击点传到相邻下一个碎片的比例（0～1）。按相邻的每一圈应用。</summary>
    /// <summary xml:lang="ko">충격량 중 충격 지점에서 옆 파편으로 전달되는 비율(0~1). 인접한 고리마다 적용합니다.</summary>
    public LogicalScalar DamagePropagation=LogicalScalar.One/LogicalScalar.FromInt64(2);
    /// <name ja="固定する破片" en="Anchor" es="Anclaje" zh="锚定" ko="고정"/>
    public DestructibleAnchor Anchor=DestructibleAnchor.Bottom;
    /// <summary>同時に存在できる分離中（移動中）の破片の最大数。古いものから削除する。0以下なら上限なし。</summary>
    /// <name ja="分離破片の上限" en="Max loose fragments" es="Máximo de fragmentos sueltos" zh="分离碎片上限" ko="분리 파편 최대 수"/>
    /// <summary xml:lang="en">Maximum number of loose (moving) fragments that can exist at once. The oldest are removed first. 0 or less means no limit.</summary>
    /// <summary xml:lang="es">Número máximo de fragmentos sueltos (en movimiento) que pueden existir a la vez. Se eliminan primero los más antiguos. Con 0 o menos no hay límite.</summary>
    /// <summary xml:lang="zh">可同时存在的分离（移动中）碎片的最大数量。从最旧的开始删除。0 以下表示无上限。</summary>
    /// <summary xml:lang="ko">동시에 존재할 수 있는 분리된(움직이는) 파편의 최대 수. 오래된 것부터 지웁니다. 0 이하이면 상한이 없습니다.</summary>
    public int FragmentBudget=64;
    /// <summary>分離した破片が生存する秒数。0以下なら削除しない。</summary>
    /// <name ja="破片の寿命" en="Fragment lifetime" es="Vida de los fragmentos" zh="碎片寿命" ko="파편 수명"/>
    /// <summary xml:lang="en">Seconds that a loose fragment lives. 0 or less means it is never removed.</summary>
    /// <summary xml:lang="es">Segundos que vive un fragmento suelto. Con 0 o menos no se elimina.</summary>
    /// <summary xml:lang="zh">分离的碎片存活的秒数。0 以下则不删除。</summary>
    /// <summary xml:lang="ko">분리된 파편이 남아 있는 초. 0 이하이면 지우지 않습니다.</summary>
    public LogicalScalar FragmentLifetime=LogicalScalar.FromInt64(10);
    /// <summary>オブジェクト外側のリニア RGB 色（<c>ScreenText</c> の色と同様にチャンネルごとに指定）。</summary>
    /// <name ja="外側の色 R" en="Outer color R" es="Color exterior R" zh="外表颜色 R" ko="외부 색 R"/>
    /// <summary xml:lang="en">Linear RGB color of the outside of the object (set per channel, like the color of <c>ScreenText</c>).</summary>
    /// <summary xml:lang="es">Color RGB lineal del exterior del objeto (se indica por canal, como el color de <c>ScreenText</c>).</summary>
    /// <summary xml:lang="zh">对象外表的线性 RGB 颜色（与 <c>ScreenText</c> 的颜色一样按通道指定）。</summary>
    /// <summary xml:lang="ko">오브젝트 바깥쪽의 선형 RGB 색(<c>ScreenText</c>의 색처럼 채널별로 지정).</summary>
    public float OuterColorR=0.6f;
    /// <name ja="外側の色 G" en="Outer color G" es="Color exterior G" zh="外表颜色 G" ko="외부 색 G"/>
    public float OuterColorG=0.6f;
    /// <name ja="外側の色 B" en="Outer color B" es="Color exterior B" zh="外表颜色 B" ko="외부 색 B"/>
    public float OuterColorB=0.6f;
    /// <summary>切断面のリニア RGB 色（UE の interior material）。</summary>
    /// <name ja="切断面の色 R" en="Interior color R" es="Color interior R" zh="内部颜色 R" ko="내부 색 R"/>
    /// <summary xml:lang="en">Linear RGB color of the cut faces (UE interior material).</summary>
    /// <summary xml:lang="es">Color RGB lineal de las caras de corte (interior material de UE).</summary>
    /// <summary xml:lang="zh">切割面的线性 RGB 颜色（UE 的 interior material）。</summary>
    /// <summary xml:lang="ko">절단면의 선형 RGB 색(UE의 interior material).</summary>
    public float InteriorColorR=0.4f;
    /// <name ja="切断面の色 G" en="Interior color G" es="Color interior G" zh="内部颜色 G" ko="내부 색 G"/>
    public float InteriorColorG=0.38f;
    /// <name ja="切断面の色 B" en="Interior color B" es="Color interior B" zh="内部颜色 B" ko="내부 색 B"/>
    public float InteriorColorB=0.35f;
    internal readonly Vector3 OuterColor=>new(this.OuterColorR,this.OuterColorG,this.OuterColorB);
    internal readonly Vector3 InteriorColor=>new(this.InteriorColorR,this.InteriorColorG,this.InteriorColorB);
}
/// <summary><see cref="Destructible"/> の実行時状態。同じオブジェクトに付属し、ゲームとテストから参照できる値だけを保持する。</summary>
[EcsSnapshotOutsideCells]
public struct DestructibleState:IRuntimeComponent<Destructible>{
    /// <summary>読み込みを試みた（試行は一度だけ）。</summary>
    public bool Attempted;
    /// <summary>事前生成したアセットを読み込み、破片を描画している。</summary>
    public bool Loaded;
    /// <summary>結合が切れた（設定されたボディはなくなり、各破片が独立したボディになった）。</summary>
    public bool Broken;
    public int Fragments;
    public int BrokenBonds;
    /// <summary>生存中の破片（固定されたものと分離したもの）。</summary>
    public int Pieces;
    /// <summary>生存中で分離した（移動中の）破片。</summary>
    public int LoosePieces;
    /// <summary>
    /// 結合が切れたティックごとに 1 増える。ゲームは前に見た値と比べて、音・粒子・得点などのきっかけにする。
    /// 同じティックに切れた結合は、まとめて 1 回と数える。
    /// </summary>
    public int BreakSerial;
    /// <summary>最後に切れた結合の平均の場所と、数と、かかったひずみの合計（N·s）。</summary>
    public Logical.Vector3 LastBreakPosition;
    public int LastBreakBonds;
    public LogicalScalar LastBreakStrain;
    /// <summary>オブジェクトが壊れない理由（アセットがない、形式が不正、または大きさが使えない）。壊せる場合は null。</summary>
    public string?Problem;
}
public enum DestructionReplayMode{
    /// <summary>記録も再生もしない。記録は残る。</summary>
    /// <name ja="オフ" en="Off" es="Desactivado" zh="关闭" ko="끔"/>
    Off,
    /// <summary>破片の動きを記録し続ける。<see cref="DestructionReplay.Seconds"/> より古い分は捨てる。</summary>
    /// <name ja="記録" en="Record" es="Grabar" zh="录制" ko="녹화"/>
    Record,
    /// <summary>記録を再生する。物理はそのまま進み、破片の見た目だけが記録に従う。</summary>
    /// <name ja="再生" en="Play" es="Reproducir" zh="播放" ko="재생"/>
    Play,
}
/// <summary>
/// 壊れる様子を遊んでいる間に記録し、好きな速さや逆向きで見せる。<see cref="Destructible"/> と同じ Entity に付ける。
/// 当たりの形とゲームの状態は巻き戻さない。寿命で消えた破片は再生に出てこない。
/// </summary>
/// <name ja="破壊の再生" en="Destruction replay" es="Repetición de destrucción" zh="破坏回放" ko="파괴 리플레이"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,43)]
public struct DestructionReplay(){
    /// <name ja="モード" en="Mode" es="Modo" zh="模式" ko="모드"/>
    public DestructionReplayMode Mode=DestructionReplayMode.Record;
    /// <summary>残しておく長さ（秒）。</summary>
    /// <name ja="記録の長さ" en="Record length" es="Duración grabada" zh="记录时长" ko="기록 길이"/>
    /// <summary xml:lang="en">Length to keep (seconds).</summary>
    /// <summary xml:lang="es">Duración que se conserva (segundos).</summary>
    /// <summary xml:lang="zh">保留的时长（秒）。</summary>
    /// <summary xml:lang="ko">남겨 두는 길이(초).</summary>
    public float Seconds=6f;
    /// <summary>再生の速さ。1 が元の速さ、負なら逆向き、0 なら <see cref="DestructionReplayState.Time"/> で止まる。</summary>
    /// <name ja="再生速度" en="Playback speed" es="Velocidad de reproducción" zh="回放速度" ko="재생 속도"/>
    /// <summary xml:lang="en">Playback speed. 1 is the original speed, negative plays backwards, and 0 stops at <see cref="DestructionReplayState.Time"/>.</summary>
    /// <summary xml:lang="es">Velocidad de reproducción. 1 es la original, un valor negativo va hacia atrás y 0 se detiene en <see cref="DestructionReplayState.Time"/>.</summary>
    /// <summary xml:lang="zh">回放速度。1 为原速，负数为倒放，0 停在 <see cref="DestructionReplayState.Time"/>。</summary>
    /// <summary xml:lang="ko">재생 속도. 1이 원래 속도, 음수면 거꾸로, 0이면 <see cref="DestructionReplayState.Time"/>에서 멈춥니다.</summary>
    public float Speed=1f;
}
public struct DestructionReplayState:IRuntimeComponent<DestructionReplay>{
    /// <summary>再生している所（記録の始めからの秒）。逆向きの再生は、記録の終わりから始まる。</summary>
    public float Time;
    /// <summary>記録の長さ（秒）。</summary>
    public float Length;
    internal DestructionReplayMode Previous;
    internal DestructionRecording?Recording;
}
/// <summary>
/// 読み込んだ <see cref="Destructible"/> 1 つの、割れ方の記録。エンジンが 1 つの Entity に作り、<see cref="Root"/> が消えると消す。
/// 保存に入り、読み直した後は、<see cref="Destruction"/> がここから割れ方を作り直す。ゲームが見る値は <see cref="DestructibleState"/> にある。
/// </summary>
public struct DestructibleFracture{
    public Entity Root;
    public ulong RootStableId;
    /// <summary>読み込んだ時の設定、大きさ、当たり、剛体。後で書き換えられても、割れ方は変わらない。</summary>
    public Destructible Settings;
    public Logical.Vector3 Scale;
    public Collider Collider;
    /// <summary>落下・回転する物。<see cref="Body"/> の重力と減衰を、破片が引き継ぐ。</summary>
    public bool Dynamic;
    public RigidBody Body;
    /// <summary>内部ひずみが 1 ティックに残る割合。</summary>
    public LogicalScalar StrainRetention;
    /// <summary>ひずみか、寿命のある破片が残る間に進めたティックの数。ゲームのティックの番号は、読み直す世界ごとに違う。</summary>
    public long Clock;
    /// <summary><see cref="InternalStrain"/> を書いた時の <see cref="Clock"/>。</summary>
    public long StrainClock;
    /// <summary>割れ方。書き方は <c>FractureMemory</c> にある。</summary>
    public string BrokenBonds;
    public string InternalStrain;
    public string Pieces;
    public int NextPiece;
    /// <summary>分離した破片。「番号:分離した時の <see cref="Clock"/>」を番号の順に <c>;</c> でつなぐ。</summary>
    public string Loose;
    /// <summary><see cref="Root"/> に書いた状態。区画の物では、読み直す先に値が無い。</summary>
    public DestructibleState State;
}
/// <summary>触れ続けているキャラクターと、壊れる物（またはその破片）。衝撃と数えるのは、触れ始めたティックだけ。</summary>
public struct DestructionTouch{
    public Entity Character;
    public Entity Body;
}
/// <summary><see cref="ForceField"/> が押したボディ。同じ物は 1 回だけ押す。</summary>
public struct ForceFieldPush{
    public Entity Field;
    public Entity Body;
}
/// <summary>壊れた <see cref="Destructible"/> の破片から作られたボディ。破壊可能オブジェクトの Entity と、<c>FractureState</c> 内の破片番号を持つ。</summary>
public struct DestructiblePiece{
    public Entity Root;
    public int Piece;
}
/// <summary>
/// <see cref="Destructible"/> の描画用破片1つ。<see cref="Body"/>（壊れるまでは破壊可能オブジェクト、壊れた後は破片のボディ）に追従し、そのボディの座標枠で
/// <see cref="Offset"/> の位置に配置する。
/// </summary>
public struct DestructibleFragment{
    public Entity Root;
    public int Fragment;
    public Entity Body;
    public Logical.Vector3 Offset;
}
/// <summary>
/// キャラクターが衝突した物体を壊せるようにする（ADR-0078/M0113。UE ではキャラクターが質量を使って物理ボディを押す）。<c>CharacterMotion</c> と同じノードに付ける。
/// キャラクターが破壊可能オブジェクト（またはその破片）に <see cref="MinimumSpeed"/> を超える速度で衝突すると、衝突点に <see cref="Mass"/> × 接近速度の
/// 力積を加え、分離した破片にはその力積で押す力を加える。
/// </summary>
/// <name ja="衝突による破壊" en="Destruction impact" es="Impacto destructivo" zh="破坏冲击" ko="파괴 충격"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,40)]
public struct DestructionImpact(){
    /// <summary>質量（kg。UE の CharacterMovement Mass は100）。</summary>
    /// <name ja="質量" en="Mass" es="Masa" zh="质量" ko="질량"/>
    /// <summary xml:lang="en">Mass (kg; UE CharacterMovement Mass is 100).</summary>
    /// <summary xml:lang="es">Masa (kg; la Mass de CharacterMovement en UE es 100).</summary>
    /// <summary xml:lang="zh">质量（kg。UE 的 CharacterMovement Mass 为 100）。</summary>
    /// <summary xml:lang="ko">질량(kg. UE의 CharacterMovement Mass는 100).</summary>
    public LogicalScalar Mass=LogicalScalar.FromInt64(100);
    /// <summary>速度（m/s）。これより遅い接近（壁にもたれるなど）では、ひずみも押す力も発生しない。</summary>
    /// <name ja="最低速度" en="Minimum speed" es="Velocidad mínima" zh="最低速度" ko="최소 속도"/>
    /// <summary xml:lang="en">Speed (m/s). Slower approaches, such as leaning on a wall, cause no strain and no push.</summary>
    /// <summary xml:lang="es">Velocidad (m/s). Un acercamiento más lento, como apoyarse en una pared, no produce tensión ni empuje.</summary>
    /// <summary xml:lang="zh">速度（m/s）。低于此速度的接近（如靠在墙上）不产生应变和推力。</summary>
    /// <summary xml:lang="ko">속도(m/s). 이보다 느린 접근(벽에 기대는 등)은 변형도 미는 힘도 생기지 않습니다.</summary>
    public LogicalScalar MinimumSpeed=LogicalScalar.One;
}
/// <summary>
/// ひずみフィールド（ADR-0078/M0113、UE の External Strain field）。ノードから <see cref="Radius"/> 以内にある結合に
/// <see cref="Strain"/>（N·s）を加える。強さは距離とともに弱まり、半径上でゼロになる。存在する最初の固定ティックに作用し、<see cref="Repeat"/> が有効なら毎
/// ティック作用する。<see cref="ForceField"/> と <c>Lifetime</c> を組み合わせると爆発になる。
/// </summary>
/// <name ja="ひずみフィールド" en="Strain field" es="Campo de tensión" zh="应变场" ko="변형 필드"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,41)]
public struct StrainField(){
    /// <name ja="半径" en="Radius" es="Radio" zh="半径" ko="반경"/>
    public LogicalScalar Radius=LogicalScalar.FromInt64(2);
    /// <name ja="ひずみ" en="Strain" es="Tensión" zh="应变" ko="변형"/>
    public LogicalScalar Strain=LogicalScalar.FromInt64(5000);
    /// <name ja="繰り返し" en="Repeat" es="Repetir" zh="重复" ko="반복"/>
    public bool Repeat=false;
}
/// <summary><see cref="StrainField"/> が作用済みかどうか。</summary>
[EcsSnapshotOutsideCells]
public struct StrainFieldState:IRuntimeComponent<StrainField>{
    public bool Fired;
}
/// <summary>
/// フォースフィールド（ADR-0078/M0113、UE の radial vector field）。ノードから <see cref="Radius"/> 以内にいる移動中のボディを一度だけ押し離す。
/// 中心での強さは <see cref="Speed"/>（m/s）で、距離とともに弱まり半径上でゼロになる。フィールドの有効期間中に分離したボディも、出現した次のティックに押す。
/// </summary>
/// <name ja="フォースフィールド" en="Force field" es="Campo de fuerza" zh="力场" ko="포스 필드"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,42)]
public struct ForceField(){
    /// <name ja="半径" en="Radius" es="Radio" zh="半径" ko="반경"/>
    public LogicalScalar Radius=LogicalScalar.FromInt64(3);
    /// <name ja="速さ" en="Speed" es="Velocidad" zh="速度" ko="속도"/>
    public LogicalScalar Speed=LogicalScalar.FromInt64(6);
}
/// <summary><see cref="ForceField"/> とともに付加する。どのボディを押したかは <see cref="ForceFieldPush"/> が持つ。</summary>
[EcsSnapshotOutsideCells]
public struct ForceFieldState:IRuntimeComponent<ForceField>{
    /// <summary>これまでに押したボディの数。</summary>
    public int Pushed;
}
