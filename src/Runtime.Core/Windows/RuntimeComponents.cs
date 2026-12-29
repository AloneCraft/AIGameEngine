using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Lighting;
using System.Numerics;
using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Runtime.Windows;

// コンポーネントには移植可能なアセット作成値、識別情報、導出された診断情報のみを保持する。
// EngineHostは生成ループのコンテキストであり、プロセスおよびネイティブリソースを排他的に所有する。

/// <summary>
/// プロセスのウィンドウに関するアセット作成設定。ランタイムウィンドウはEngineHostが所有する。
/// </summary>
[SceneComponentIcon("Assets/Editor/ComponentIcons/AppHost.svg")]
public struct AppHost {
    public string Title;
    public int Width;
    public int Height;
    /// <summary>trueなら、ウィンドウがマウスを捕捉して視点入力に使う(ADR-0077)。自動実行(automation)では捕捉しない。</summary>
    public bool CaptureMouse;


    /// <summary>パレットから追加した直後でも開けるウィンドウになるための既定値。</summary>
    public AppHost(){
        this.Title="C# Game Engine";
        this.Width=1280;
        this.Height=720;
    }
}

/// <summary>
/// レベル(= このエンジンではFBXファイル1つ)。LevelLoadがインポートし、その内容から
/// StageRendererを生成して、描画対象のEntityを撒く。
///
/// <para>
/// <b>どの</b>レベルをどのシェーダーでどのカメラから見るかは全部ゲーム側の決定なので、値はすべて
/// <c>MainScene</c>(Scenes/MainScene.json)の<c>[SceneEntity]</c>宣言が入れる。LevelLoadはここに
/// 入っているものを読むだけで、リテラルを1つも持たない。
/// </para>
/// </summary>
[SceneComponentIcon("Assets/Editor/ComponentIcons/Level.svg")]
public struct Level {
    /// <summary>シェーダーのパス。ゲームのディレクトリ(<see cref="ContentRoot"/>)からの相対。</summary>
    public string ShaderArtifactPath;
}

/// <summary>SkyLightをStageRendererの単純な環境光へ写像した宣言Component。</summary>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,0)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/AmbientLight.svg")]
public struct AmbientLight {
    public float ColorR;
    public float ColorG;
    public float ColorB;
    public float Intensity;

    /// <summary>追加した直後から実際に照らす既定値(黒・強度0だと何も起きず不具合に見える)。</summary>
    public AmbientLight(){
        this.ColorR=1f;
        this.ColorG=1f;
        this.ColorB=1f;
        this.Intensity=1f;
    }
}

/// <summary>
/// M0099（ADR-0076）：アクティブな放射状カメラの周囲のワールドを圧縮し、このノードのTransformを通して外側から見るインセット
///（OmniのRadialObserverRig）。ゲーム内で、アクティブカメラが放射状の場合だけ描画する。エディターのカメラプレビューはエディター側が所有する。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Camera,1)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/Camera.svg")]
public struct RadialObserver {
    public bool Enabled;
    /// <summary>サーフェス幅に対する割合で表すインセットの左端。</summary>
    public float ViewportX;
    /// <summary>サーフェス高さに対する割合で表すインセットの上端。</summary>
    public float ViewportY;
    public float ViewportWidth;
    public float ViewportHeight;
    [CSharpGameEngine.Contracts.Angle(CSharpGameEngine.Contracts.AngleUnit.Radians)]
    public float FovYRadians;
    public float NearZ;
    /// <summary>圧縮されたワールドの中央に、アクティブカメラの視錐台を描画する。</summary>
    public bool ShowCenterCamera;

    /// <summary>アクティブカメラを表示する、右下のインセット。</summary>
    public RadialObserver(){
        this.Enabled=true;
        this.ViewportX=0.68f;
        this.ViewportY=0.64f;
        this.ViewportWidth=0.3f;
        this.ViewportHeight=0.33f;
        this.FovYRadians=MathF.PI/4f;
        this.NearZ=0.1f;
        this.ShowCenterCamera=true;
    }
}

/// <summary>UEのExponentialHeightFogから取り込む単純な指数高さFog。</summary>
[SceneComponentOrder(SceneComponentCategory.LightingEnvironment,1)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/HeightFog.svg")]
public struct HeightFog {
    public float Density;
    public float HeightFalloff;
    public float ColorR;
    public float ColorG;
    public float ColorB;

    /// <summary>追加した直後から視認できる薄い灰青のFog。</summary>
    public HeightFog(){
        this.Density=0.02f;
        this.HeightFalloff=0.2f;
        this.ColorR=0.6f;
        this.ColorG=0.65f;
        this.ColorB=0.7f;
    }
}

/// <summary>実行時の初期一人称カメラ位置と向きを宣言する。</summary>
/// <summary>
/// 音を聞く「耳」。場面の中で 1 つだけ置く。<see cref="AudioSource"/> と、位置を指定した効果音の大きさと左右は、
/// この Entity から見た位置で決まる。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Audio,0)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/AudioListener.svg")]
public struct AudioListener {
}

/// <summary>
/// 場面に置いて鳴らす音。<see cref="Playing"/> の間だけ鳴り、値の変更は次のフレームに効く。再生位置は <see cref="Elapsed"/> が持つので、
/// 保存した場面は続きから鳴る。装置で鳴っている音は、この部品から毎フレーム導いた写しである。Entity が消えると音も止まる。
/// Android とブラウザーでは、始まりに 1 回鳴らすだけで、繰り返しと途中の変更はまだ効かない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Audio,10)]
[SceneComponentIcon("Assets/Editor/ComponentIcons/AudioSource.svg")]
public struct AudioSource {
    /// <summary>鳴らす音の道（<c>Assets/Sounds/Wind.wav</c>）。</summary>
    public string Sound="";
    public float Volume;
    /// <summary>高さと速さの倍率。1/16 から 4 まで。</summary>
    public float Pitch;
    /// <summary>この距離（m）までは音量が下がらない。</summary>
    public float MinimumDistance;
    /// <summary>この距離（m）で聞こえなくなる。</summary>
    public float MaximumDistance;
    public bool Loop;
    /// <summary>true の間だけ鳴る。false にすると止まり、次は始めから鳴る。繰り返さない音は、終わると自分で false になる。</summary>
    public bool Playing;
    /// <summary>音の中の今の位置（秒）。</summary>
    public float Elapsed;

    /// <summary>追加した直後から聞こえる音量。0だと無音で不具合に見える。</summary>
    public AudioSource(){
        this.Volume=1f;
        this.Pitch=1f;
        this.Playing=true;
        this.MinimumDistance=1f;
        this.MaximumDistance=100f;
    }
}

/// <summary>
/// ECSのEntityが所有するワールド変換。TransformSyncSystemが毎フレームStageRendererの
/// ワールド行列へ変換して書き込む。
/// </summary>

public struct Renderable:IRuntimeComponent {
    /// <summary>このEntityの変換を書き込む先のStageRendererオブジェクト。</summary>
    public int ObjectIndex;
    public Matrix4x4 MeshLocalTransform;
    /// <summary>Hierarchy を持つ作者 Entity。runtime wrapper 自身の Transform は互換用だけに残す。</summary>
    public Entity SourceEntity;
    public Matrix4x4 LastCameraRelativeWorld;
    public bool HasMeshLocalTransform;
    public bool HasSourceEntity;
    public bool HasLastCameraRelativeWorld;
    public FixedTransformStatus LastTransformStatus;
    public FixedTransformResolveStatus LastWorldResolveStatus;
    /// <summary>オブジェクトに<see cref="MeshVisibility"/>が設定されたことを記録する（M0107）。このコンポーネントがなくなった場合は既定値へ戻す。</summary>
    public bool VisibilityApplied;
    /// <summary>オブジェクトに<see cref="MeshEmissive"/>が設定されたことを記録する（M0109）。このコンポーネントがなくなった場合は発光を1へ戻す。</summary>
    public bool EmissiveApplied;
}

public struct LightShadowRuntime:IRuntimeComponent<LightShadow> {
    public string?InvalidProperty;
}

/// <summary>
/// ランタイム専用の発光メッシュバインディング。見た目を決める発光は引き続きソースマテリアルが担う。
/// この状態はTransformが変わるたびに、カメラ相対の直接光パッチを再構築する。
/// </summary>
public struct EmissiveMeshLighting:IRuntimeComponent {
    public StageMeshCreateInfo Mesh;
    public Vector3 EmissiveNits;
    /// <summary>発光テクスチャの線形輝度の平均。対応テクスチャが完全な黒なら0。</summary>
    public float EmissiveTextureLuminanceScale;
    public Matrix4x4 MeshLocalTransform;
    /// <summary>光る面を持つ描画物の番号。間接光で同じ光を二重に数えないために渡す。</summary>
    internal int ObjectIndex;
    /// <summary>Hierarchy を持つ作者 Entity。発光パッチもこの fixed world を追従する。</summary>
    public Entity SourceEntity;
    public Matrix4x4 LastCameraRelativeWorld;
    public float RangeMeters;
    public bool CastsShadows;
    public int ShadowPriority;
    public float ShadowBiasMeters;
    public bool HasLastCameraRelativeWorld;
    public bool HasSourceEntity;
    public FixedTransformStatus LastTransformStatus;
    public FixedTransformResolveStatus LastWorldResolveStatus;
    /// <summary>分けた光る面の控えと、分けたときの置き方・明るさ。向きと大きさが同じなら、場所だけずらして使う。</summary>
    internal IReadOnlyList<EmissivePatch>?Patches;
    internal Matrix4x4 PatchWorld;
    internal Vector3 PatchNits;
}

/// <summary>AppHostに対応するランタイムマーカー。ウィンドウや入力サーバーは所有しない。</summary>
public struct AppHostRuntime:IRuntimeComponent<AppHost> {
}

/// <summary>観測可能なレベル診断情報。レンダラーとカメラの状態はEngineHostが所有する。</summary>
public struct LevelRuntime:IRuntimeComponent<Level> {
    /// <summary>最後に解決したアクティブカメラ階層の状態。</summary>
    public FixedTransformResolveStatus LastCameraWorldResolveStatus;
    /// <summary>最後に解決したアクティブカメラの固定小数点からfloatへの基底変換状態。</summary>
    public FixedTransformStatus LastCameraTransformStatus;
    /// <summary>有効なカメラ原点とビューを確立できているかどうか。</summary>
    public bool HasLastCameraWorldPose;
    /// <summary>レンダラーが使用できないアクティブカメラのメンバー。ビューは最後に使用できた投影を維持する。該当なしならnull。</summary>
    public string?InvalidCameraProperty;
    public string?ShaderSemanticHash;
    public bool ShaderArtifactLoaded;
    public int ShaderArtifactDiagnosticCount;
    public bool Loaded;
}

/// <summary>DirectionalLightSyncが毎フレーム書き込む先。LevelLoadがレンダラー生成時に埋める。</summary>
public struct DirectionalLightRuntime:IRuntimeComponent<DirectionalLight> {
    public string?InvalidProperty;
    public Vector3 LastWorldForward;
    public bool HasLastWorldForward;
    public FixedTransformStatus LastTransformStatus;
    public FixedTransformResolveStatus LastWorldResolveStatus;
}

/// <summary>PointLightSyncが毎フレーム書き込む先。</summary>
public struct PointLightRuntime:IRuntimeComponent<PointLight> {
    public string?InvalidProperty;
    public Vector3 LastCameraRelativePosition;
    public bool HasLastCameraRelativePosition;
    public FixedTransformStatus LastTransformStatus;
    public FixedTransformResolveStatus LastWorldResolveStatus;
}

/// <summary>SpotLightSyncが毎フレーム書き込む先。</summary>
public struct SpotLightRuntime:IRuntimeComponent<SpotLight> {
    public string?InvalidProperty;
    public Vector3 LastCameraRelativePosition;
    public Vector3 LastWorldForward;
    public bool HasLastCameraRelativePosition;
    public bool HasLastWorldForward;
    public FixedTransformStatus LastTransformStatus;
    public FixedTransformResolveStatus LastWorldResolveStatus;
}

/// <summary>AreaLightSyncが毎フレーム書き込む先。</summary>
public struct RectAreaLightRuntime:IRuntimeComponent<RectAreaLight> {
    public string?InvalidProperty;
    public Vector3 LastCameraRelativePosition;
    public Vector3 LastWorldForward;
    public Vector3 LastWorldUp;
    public bool HasLastCameraRelativePosition;
    public bool HasLastWorldForward;
    public FixedTransformStatus LastTransformStatus;
    public FixedTransformResolveStatus LastWorldResolveStatus;
}
