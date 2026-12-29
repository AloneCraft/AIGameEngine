using System.Reflection;
using System.Text;

namespace AIGameEngine.Studio;

/// <summary>Studio ビューポート用の埋め込み WGSL シェーダーを読み込んでキャッシュする。</summary>
internal static class CubeViewportShaders {
    private const string SceneResourceName="AIGameEngine.Studio.Shaders.CubeViewportScene.wgsl";
    private static readonly Lazy<string> CachedSceneShader=new(LoadSceneShader);

    internal static string SceneShader=>CachedSceneShader.Value;

    private static string LoadSceneShader(){
        var Assembly=typeof(CubeViewportShaders).Assembly;
        using var Stream=Assembly.GetManifestResourceStream(SceneResourceName)
            ??throw new InvalidOperationException($"埋め込みシェーダーリソース '{SceneResourceName}' が見つかりません。");
        using var Reader=new StreamReader(Stream,Encoding.UTF8);
        return Reader.ReadToEnd();
    }
}
