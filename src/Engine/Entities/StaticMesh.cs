using AIGameEngine.Entities;
namespace AIGameEngine.Runtime.Windows;

/// <summary>
/// 外部 3D 資産を参照する Scene DSL コンポーネント。
/// 配置は所有 Node の Transform が担い、同じ <see cref="AssetPath"/> を参照する複数 Node は
/// 実行時に同じメッシュ／マテリアル資産を共有する。
/// </summary>
/// <name ja="静的メッシュ" en="Static mesh" es="Malla estática" zh="静态网格体" ko="스태틱 메시"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,10)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/StaticMesh.svg")]
public struct StaticMesh{
    /// <summary>アプリケーションのベースディレクトリからの相対パス。</summary>
    /// <summary xml:lang="en">Path relative to the application's base directory.</summary>
    /// <summary xml:lang="es">Ruta relativa al directorio base de la aplicación.</summary>
    /// <summary xml:lang="zh">相对于应用程序基目录的路径。</summary>
    /// <summary xml:lang="ko">애플리케이션 기본 디렉터리 기준 상대 경로.</summary>
    /// <name ja="モデルのパス" en="Mesh path" es="Ruta de malla" zh="网格体路径" ko="메시 경로"/>
    public string AssetPath;

    /// <name ja="可動性" en="Mobility" es="Movilidad" zh="移动性" ko="모빌리티"/>
    public MeshMobility Mobility;
}
