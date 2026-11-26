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
    public const string LocomotionType="CSharpGameEngine.Runtime.Animation.Locomotion";
    public const string SkeletalMeshType="CSharpGameEngine.Runtime.Animation.SkeletalMesh";
    public const string ParticleBurstType="CSharpGameEngine.Runtime.Windows.ParticleBurst";

    /// <summary><c>Locomotion</c> のクリップ欄。方向の並びは前から時計回り。</summary>
    public static IReadOnlyList<LocomotionSlot> LocomotionSlots{get;}=CreateLocomotionSlots();

    /// <summary><c>ParticleBurst</c> の項目と実行側の既定値。</summary>
    public static IReadOnlyList<ParticleField> ParticleFields{get;}=[
        new("AssetPath","メッシュ（空なら形状を使う）",ParticleFieldKind.Text,""),
        new("Shape","形状",ParticleFieldKind.Shape,"Sphere"),
        new("Count","個数",ParticleFieldKind.Integer,"8",0,256),
        new("Lifetime","寿命（秒）",ParticleFieldKind.Number,"0.7",0),
        new("Speed","速さ（m/s）",ParticleFieldKind.Number,"0",0),
        new("SpeedJitter","速さのばらつき（割合）",ParticleFieldKind.Number,"0",0),
        new("Spread","広がり（上 1 あたりの横）",ParticleFieldKind.Number,"1",0),
        new("Gravity","重力（m/s²）",ParticleFieldKind.Number,"0"),
        new("StartScale","開始時の大きさ",ParticleFieldKind.Number,"1",0),
        new("EndScale","終了時の大きさ",ParticleFieldKind.Number,"0",0),
        new("Seed","乱数シード",ParticleFieldKind.Seed,"1",0,uint.MaxValue)
    ];

    /// <summary><c>PrimitiveType</c> の値。</summary>
    public static IReadOnlyList<string> PrimitiveShapes{get;}=["Plane","Box","Sphere","Cylinder","Cone","Torus","Disk","Capsule"];

    private static LocomotionSlot[] CreateLocomotionSlots(){
        var Slots=new List<LocomotionSlot>{new("Idle","待機",true)};
        (string Suffix,string Label)[] Directions=[("","前"),("ForwardRight","右前"),("Right","右"),("BackwardRight","右後ろ"),
            ("Backward","後ろ"),("BackwardLeft","左後ろ"),("Left","左"),("ForwardLeft","左前")];
        foreach(var (Gait,Name) in new[]{("Walk","歩き"),("Jog","走り")}){
            foreach(var (Suffix,Label) in Directions){
                Slots.Add(new(Gait+Suffix,Name+" · "+Label,Suffix==""));
            }
        }
        Slots.Add(new("Jump","ジャンプ",true));
        Slots.Add(new("Fall","落下",true));
        Slots.Add(new("Land","着地",true));
        return Slots.ToArray();
    }
}
