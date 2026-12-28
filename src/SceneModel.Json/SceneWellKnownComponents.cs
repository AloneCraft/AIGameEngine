namespace AIGameEngine.SceneAnalysis.Json;

/// <summary>
/// オーサリング・プレビュー・エディタ層で共有する既知の標準コンポーネント完全修飾型名。
/// 文字列リテラルの重複ハードコードを防ぎ、名前空間移行時の変更点を 1 箇所へ集約する。
/// </summary>
public static class SceneWellKnownComponents {
    public const string Transform="AIGameEngine.Entities.Transform";
    public const string StaticMesh="AIGameEngine.Runtime.Windows.StaticMesh";
    public const string SkeletalMesh="AIGameEngine.Runtime.Animation.SkeletalMesh";
    public const string PrimitiveMesh="AIGameEngine.Runtime.Windows.PrimitiveMesh";
    public const string PrimitiveMaterial="AIGameEngine.Runtime.Windows.PrimitiveMaterial";
    public const string DirectionalLight="AIGameEngine.Runtime.Windows.DirectionalLight";
    public const string PointLight="AIGameEngine.Runtime.Windows.PointLight";
    public const string SpotLight="AIGameEngine.Runtime.Windows.SpotLight";
    public const string RectAreaLight="AIGameEngine.Runtime.Windows.RectAreaLight";
    public const string LightShadow="AIGameEngine.Runtime.Windows.LightShadow";
    public const string SkyLight="AIGameEngine.Runtime.Windows.SkyLight";
    public const string SkyAtmosphere="AIGameEngine.Runtime.Windows.SkyAtmosphere";
    public const string PostProcessVolume="AIGameEngine.Runtime.Windows.PostProcessVolume";
    public const string Collider="AIGameEngine.Runtime.Physics.Collider";
    public const string RigidBody="AIGameEngine.Runtime.Physics.RigidBody";
    public const string Locomotion="AIGameEngine.Runtime.Character.Locomotion";
}
