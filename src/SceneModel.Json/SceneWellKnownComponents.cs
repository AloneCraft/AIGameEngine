namespace CSharpGameEngine.SceneAnalysis.Json;

/// <summary>
/// オーサリング・プレビュー・エディタ層で共有する既知の標準コンポーネント完全修飾型名。
/// 文字列リテラルの重複ハードコードを防ぎ、名前空間移行時の変更点を 1 箇所へ集約する。
/// </summary>
public static class SceneWellKnownComponents {
    public const string Transform="CSharpGameEngine.Entities.Transform";
    public const string StaticMesh="CSharpGameEngine.Runtime.Windows.StaticMesh";
    public const string SkeletalMesh="CSharpGameEngine.Runtime.Animation.SkeletalMesh";
    public const string PrimitiveMesh="CSharpGameEngine.Runtime.Windows.PrimitiveMesh";
    public const string PrimitiveMaterial="CSharpGameEngine.Runtime.Windows.PrimitiveMaterial";
    public const string DirectionalLight="CSharpGameEngine.Runtime.Windows.DirectionalLight";
    public const string PointLight="CSharpGameEngine.Runtime.Windows.PointLight";
    public const string SpotLight="CSharpGameEngine.Runtime.Windows.SpotLight";
    public const string RectAreaLight="CSharpGameEngine.Runtime.Windows.RectAreaLight";
    public const string LightShadow="CSharpGameEngine.Runtime.Windows.LightShadow";
    public const string SkyLight="CSharpGameEngine.Runtime.Windows.SkyLight";
    public const string SkyAtmosphere="CSharpGameEngine.Runtime.Windows.SkyAtmosphere";
    public const string PostProcessVolume="CSharpGameEngine.Runtime.Windows.PostProcessVolume";
    public const string Collider="CSharpGameEngine.Runtime.Physics.Collider";
    public const string RigidBody="CSharpGameEngine.Runtime.Physics.RigidBody";
    public const string Locomotion="CSharpGameEngine.Runtime.Character.Locomotion";
}
