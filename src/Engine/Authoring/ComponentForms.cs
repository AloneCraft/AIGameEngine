using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring;

/// <summary>移動アニメーションの1つの枠。<see cref="Required"/> でない枠は空なら前進クリップを使う。</summary>
public sealed record LocomotionSlot(string Member,string Label,bool Required);

/// <summary>インスペクターで編集するパーティクルの1項目。<see cref="Default"/> はシーンに値がないときに実行側が使う値。</summary>
public sealed record ParticleField(string Member,string Label,ParticleFieldKind Kind,string Default,decimal? Minimum=null,decimal? Maximum=null);

public enum ParticleFieldKind{Text,Shape,Integer,Number,Seed}

/// <summary>
/// 専用のインスペクターで編集する部品の項目一覧。実行側の部品の写しなので、
/// <c>tests/AuthoringTests/ComponentForms.cs</c> が実行側のソースと照合する。
/// </summary>
public static class ComponentForms{
    public const string LocomotionType="AIGameEngine.Runtime.Animation.Locomotion";
    public const string SkeletalMeshType="AIGameEngine.Runtime.Animation.SkeletalMesh";
    public const string ParticleBurstType="AIGameEngine.Runtime.Windows.ParticleBurst";

    /// <summary><c>Locomotion</c> のクリップ欄。方向の並びは前から時計回り。</summary>
    public static IReadOnlyList<LocomotionSlot> LocomotionSlots=>CreateLocomotionSlots();

    /// <summary><c>ParticleBurst</c> の項目と実行側の既定値。</summary>
    public static IReadOnlyList<ParticleField> ParticleFields=>[
        new("AssetPath",T("メッシュ（空なら形状を使う）","Mesh (uses shape if empty)","Malla (si está vacía, usa la forma)","网格（留空则使用形状）","메시(비우면 형태 사용)"),ParticleFieldKind.Text,""),
        new("Shape",T("形状","Shape","Forma","形状","형태"),ParticleFieldKind.Shape,"Sphere"),
        new("Count",T("個数","Count","Cantidad","个数","개수"),ParticleFieldKind.Integer,"8",0,256),
        new("Lifetime",T("寿命（秒）","Lifetime (s)","Vida (s)","寿命（秒）","수명(초)"),ParticleFieldKind.Number,"0.7",0),
        new("Speed",T("速さ（m/s）","Speed (m/s)","Velocidad (m/s)","速度（m/s）","속도(m/s)"),ParticleFieldKind.Number,"0",0),
        new("SpeedJitter",T("速さのばらつき（割合）","Speed jitter (ratio)","Variación de velocidad (proporción)","速度波动（比例）","속도 편차(비율)"),ParticleFieldKind.Number,"0",0),
        new("Spread",T("広がり（上 1 あたりの横）","Spread (sideways per 1 up)","Dispersión (lateral por 1 hacia arriba)","扩散（每向上 1 的横向量）","퍼짐(위 1당 옆)"),ParticleFieldKind.Number,"1",0),
        new("Gravity",T("重力（m/s²）","Gravity (m/s²)","Gravedad (m/s²)","重力（m/s²）","중력(m/s²)"),ParticleFieldKind.Number,"0"),
        new("StartScale",T("開始時の大きさ","Start size","Tamaño inicial","开始时大小","시작 크기"),ParticleFieldKind.Number,"1",0),
        new("EndScale",T("終了時の大きさ","End size","Tamaño final","结束时大小","종료 크기"),ParticleFieldKind.Number,"0",0),
        new("Seed",T("乱数シード","Random seed","Semilla aleatoria","随机种子","난수 시드"),ParticleFieldKind.Seed,"1",0,uint.MaxValue)
    ];

    /// <summary><c>PrimitiveType</c> の値。</summary>
    public static IReadOnlyList<string> PrimitiveShapes{get;}=["Plane","Box","Sphere","Cylinder","Cone","Torus","Disk","Capsule"];

    private static LocomotionSlot[] CreateLocomotionSlots(){
        var Slots=new List<LocomotionSlot>{new("Idle",T("待機","Idle","Reposo","待机","대기"),true)};
        (string Suffix,string Label)[] Directions=[("",T("前","Forward","Adelante","前","앞")),("ForwardRight",T("右前","Forward right","Adelante derecha","右前","오른쪽 앞")),("Right",T("右","Right","Derecha","右","오른쪽")),("BackwardRight",T("右後ろ","Backward right","Atrás derecha","右后","오른쪽 뒤")),
            ("Backward",T("後ろ","Backward","Atrás","后","뒤")),("BackwardLeft",T("左後ろ","Backward left","Atrás izquierda","左后","왼쪽 뒤")),("Left",T("左","Left","Izquierda","左","왼쪽")),("ForwardLeft",T("左前","Forward left","Adelante izquierda","左前","왼쪽 앞"))];
        foreach(var (Gait,Name) in new[]{("Walk",T("歩き","Walk","Caminar","行走","걷기")),("Jog",T("走り","Jog","Correr","奔跑","달리기"))}){
            foreach(var (Suffix,Label) in Directions){
                Slots.Add(new(Gait+Suffix,Name+" · "+Label,Suffix==""));
            }
        }
        Slots.Add(new("Jump",T("ジャンプ","Jump","Salto","跳跃","점프"),true));
        Slots.Add(new("Fall",T("落下","Fall","Caída","下落","낙하"),true));
        Slots.Add(new("Land",T("着地","Land","Aterrizaje","着地","착지"),true));
        return Slots.ToArray();
    }
}
