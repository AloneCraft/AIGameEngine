namespace CSharpGameEngine.ShaderArtifacts;

/// <summary>
/// DXC の前にすべての Stage 翻訳単位へ追加する、エンジン所有のプレゼンテーション用エントリー。
/// 実体ソースは <c>assets/Shaders/Stage/</c> 配下の .hlsl/.hlsli ファイルとして管理し、埋め込みリソースから読み込む。
/// </summary>
public static class StagePresentationShaderSource {
    public static readonly string ColorEncoding=EmbeddedShaderSourceLoader.Load("Stage.StagePresentationColorEncoding.hlsli");
    public static readonly string SceneEncoding=EmbeddedShaderSourceLoader.Load("Stage.StagePresentationSceneEncoding.hlsli")+ColorEncoding;
    private static readonly string Presentation=EmbeddedShaderSourceLoader.Load("Stage.StagePresentation.hlsl");
    public static readonly string Source=Presentation+StageSurfaceShaderSource.Source;
}
