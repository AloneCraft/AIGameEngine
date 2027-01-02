using System.Reflection;
using System.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>Studio ビューポート用の埋め込み WGSL シェーダーを読み込んでキャッシュする。</summary>
internal static class CubeViewportShaders{
    private const string SceneResourceName="AIGameEngine.Studio.Shaders.CubeViewportScene.wgsl";
    private static readonly Lazy<string> CachedSceneShader=new(LoadSceneShader);

    internal static string SceneShader=>CachedSceneShader.Value;

    private static string LoadSceneShader(){
        var Assembly=typeof(CubeViewportShaders).Assembly;
        using var Stream=Assembly.GetManifestResourceStream(SceneResourceName)
            ??throw new InvalidOperationException(T($"埋め込みシェーダーリソース '{SceneResourceName}' が見つかりません。",$"Embedded shader resource '{SceneResourceName}' not found.",$"No se encuentra el recurso de shader incrustado '{SceneResourceName}'.",$"找不到嵌入的着色器资源 '{SceneResourceName}'。",$"포함된 셰이더 리소스 '{SceneResourceName}'을(를) 찾을 수 없습니다."));
        using var Reader=new StreamReader(Stream,Encoding.UTF8);
        return Reader.ReadToEnd();
    }
}
