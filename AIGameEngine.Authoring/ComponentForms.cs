using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace AIGameEngine.Authoring;
/// <summary>移動アニメーションの1つの枠。<see cref="Required"/> でない枠は空なら前進クリップを使う。</summary>
public sealed record LocomotionSlot(string Member,string Label,bool Required);
public sealed record LocomotionPlaybackField(string Member,string Label,string DefaultJson,bool StrictlyPositive=false){
    public JsonNode DefaultValue()=>JsonNode.Parse(this.DefaultJson)!;
    internal void Validate(JsonNode?Value){
        if(this.DefaultJson=="true"){
            if(Value?.GetValueKind()is JsonValueKind.True or JsonValueKind.False){return;}
            throw new InvalidDataException(this.Label+"にはオンまたはオフを指定してください。");
        }
        if(Value?.GetValueKind()==JsonValueKind.Number&&float.TryParse(Value.ToJsonString(),NumberStyles.Float,
            CultureInfo.InvariantCulture,out var Number)&&float.IsFinite(Number)&&(Number>0||!this.StrictlyPositive&&Number>=0)){
            return;
        }
        string 選んだ値;
        if(this.StrictlyPositive){
            選んだ値="は 0 より大きい数値を入力してください。";
        }else{
            選んだ値="は 0 以上の数値を入力してください。";
        }
        throw new InvalidDataException(this.Label+選んだ値);
    }
}
/// <summary>インスペクターで編集するパーティクルの1項目。<see cref="Default"/> はシーンに値がないときに実行側が使う値。</summary>
public sealed record ParticleField(string Member,string Label,ParticleFieldKind Kind,string Default,decimal?Minimum=null,decimal?Maximum=null);
public enum ParticleFieldKind{Text,Shape,Integer,Number,Seed}
/// <summary>
/// 専用のインスペクターで編集する部品の項目一覧。実行側の部品の写しなので、
/// <c>tests/AuthoringTests/ComponentForms.cs</c> が実行側のソースと照合する。
/// </summary>
public static class ComponentForms{
    public const string LocomotionType="AIGameEngine.Runtime.Animation.Locomotion";
    public const string SkeletalMeshType="AIGameEngine.Runtime.Animation.SkeletalMesh";
    public const string ParticleBurstType="AIGameEngine.Runtime.Windows.ParticleBurst";
    public const string MetaballSurfaceType="AIGameEngine.Runtime.Windows.MetaballSurface";
    public const string MetaballEmitterType="AIGameEngine.Runtime.Windows.MetaballEmitter";
    /// <summary><c>Locomotion</c> のクリップ欄。方向の並びは前から時計回り。</summary>
    public static IReadOnlyList<LocomotionSlot>LocomotionSlots{get;}=CreateLocomotionSlots();
    public static IReadOnlyList<LocomotionPlaybackField>LocomotionPlaybackFields{get;}=[
        new("PlaybackRate","再生倍率","1",StrictlyPositive:true),
        new("LoopIdle","待機を繰り返す","true"),
        new("IdleToMoveSeconds","待機 → 移動（秒）","0.2"),
        new("MoveToIdleSeconds","移動 → 待機（秒）","0.3"),
    ];
    /// <summary><c>ParticleBurst</c> の項目と実行側の既定値。</summary>
    public static IReadOnlyList<ParticleField>ParticleFields{get;}=[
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
    public static IReadOnlyList<string>PrimitiveShapes{get;}=["Plane","Box","Sphere","Cylinder","Cone","Torus","Disk","Capsule"];
    private static LocomotionSlot[]CreateLocomotionSlots(){
        var Slots=new List<LocomotionSlot>{new("Idle","待機",true)};
        (string Suffix,string Label)[]Directions=[("","前"),("ForwardRight","右前"),("Right","右"),("BackwardRight","右後ろ"),
            ("Backward","後ろ"),("BackwardLeft","左後ろ"),("Left","左"),("ForwardLeft","左前")];
        foreach(var(Gait,Name)in new[]{("Walk","歩き"),("Jog","走り")}){
            foreach(var(Suffix,Label)in Directions){
                Slots.Add(new(Gait+Suffix,Name+" · "+Label,Suffix==""));
            }
        }
        Slots.Add(new("Jump","ジャンプ",true));
        Slots.Add(new("Fall","落下",true));
        Slots.Add(new("Land","着地",true));
        return Slots.ToArray();
    }
}
