namespace CSharpGameEngine.Contracts;

public enum RenderPreviewHostCommand:byte {
    Open,
    ReplaceScene,
    UpdateFrame,
    Resize,
    Render,
    Close,
    /// <summary>
    /// 開いているランタイムビューを、新しいゲームに替える。中身は <see cref="Open"/> と同じ。
    /// 失敗したら、前のゲームを出し続ける。
    /// </summary>
    Swap,
}

public enum RenderPreviewHostResultState:byte {
    Succeeded,
    Failed,
    VersionMismatch,
    SessionNotFound,
    StaleSequence,
    HostCrashed,
}

public enum RenderPreviewPresentationMode:byte {
    Lit,
    BaseColor,
    Normal,
    Wireframe,
}

public sealed class RenderPreviewHostRequest {
    public int ProtocolVersion { get;set; }=RenderPreviewHostProtocol.CurrentVersion;
    public Guid RequestId { get;set; }
    public Guid SessionId { get;set; }
    public ulong Sequence { get;set; }
    public RenderPreviewHostCommand Command { get;set; }
    public long SurfaceHandle { get;set; }
    public int Width { get;set; }
    public int Height { get;set; }
    public string ShaderArtifactPath { get;set; }=string.Empty;
    public bool CaptureForVerification { get;set; }
    public RenderPreviewScene?Scene { get;set; }
    public RenderPreviewFrame?Frame { get;set; }
    /// <summary>
    /// ADR-0070 B1：Open時、<see cref="Scene"/>ではなく、実行時環境を使ってビルド済みゲーム自身のワールドを描画する
    ///（ゲームのスタートアップシーンと<see cref="RenderPreviewRuntimeView.SceneName"/>）。
    /// </summary>
    public RenderPreviewRuntimeView?RuntimeView { get;set; }
    /// <summary>
    /// ランタイムビューのOpenおよびReplaceScene時に使う、編集中のシーンの現在のシーンJSON文書。
    /// ビルドせず、その値を実行中のワールドへ適用する。
    /// </summary>
    public string SceneJson { get;set; }=string.Empty;
}

public sealed class RenderPreviewRuntimeView {
    /// <summary>ビルド済みゲームのアセンブリ。通常はコピーを使い、ビルド出力を書き込み可能な状態に保つ。</summary>
    public string AssemblyPath { get;set; }=string.Empty;
    /// <summary>ゲームビルドのディレクトリ。コンテンツのパスはこのディレクトリを基準とする。空の場合はアセンブリのディレクトリを使う。</summary>
    public string ContentDirectory { get;set; }=string.Empty;
    public string SceneName { get;set; }=string.Empty;
    public bool UseWarp { get;set; }
    /// <summary>
    /// 描いた画像を書く、名前付き共有メモリ（<see cref="RenderPreviewHostProtocol.MaximumImagePixels"/>×4 バイト）。
    /// 指定すると窓を使わず、すき間のない RGBA を先頭から書く。応答の <see cref="RenderPreviewHostResponse.ImageWidth"/> が画像の大きさを示す。
    /// </summary>
    public string ImageName { get;set; }=string.Empty;
    /// <summary>
    /// ゲームのアセンブリとシンボルを続けて置いた、名前付き共有メモリ。空なら <see cref="AssemblyPath"/> のファイルを読む。
    /// 指定しても、参照する dll は <see cref="AssemblyPath"/> のフォルダーから読む。
    /// </summary>
    public string CodeName { get;set; }=string.Empty;
    public int AssemblyLength { get;set; }
    public int SymbolsLength { get;set; }
}

public sealed class RenderPreviewHostResponse {
    public int ProtocolVersion { get;set; }=RenderPreviewHostProtocol.CurrentVersion;
    public Guid RequestId { get;set; }
    public Guid SessionId { get;set; }
    public ulong Sequence { get;set; }
    public RenderPreviewHostResultState State { get;set; }
    public uint DeviceGeneration { get;set; }
    public ulong CompletedFence { get;set; }
    public string FrameHash { get;set; }=string.Empty;
    /// <summary>
    /// この要求で共有メモリへ書いた画像の大きさ。書いていなければ 0（レベルを読み込む前、最初のコマ、大きさを変えた直後）。
    /// 要求と描画を重ねて進めるので、画像は <see cref="ImageAge"/> 回前の Render の内容になる。
    /// </summary>
    public int ImageWidth { get;set; }
    public int ImageHeight { get;set; }
    public int ImageAge { get;set; }
    /// <summary>使い終えたのに、まだ記憶に残っている古いゲームの数。増え続けるなら、プロセスを作り直す。</summary>
    public int UnreleasedGames { get;set; }
    public string DiagnosticCode { get;set; }=string.Empty;
    public string Message { get;set; }=string.Empty;
    public RenderPreviewCameraDiagnostics[]CameraPreviews { get;set; }=[];
    /// <summary>
    /// 実行中のビルド後にシーン文書の構造（ノードまたはコンポーネント型）が変わったランタイムビュー。
    /// 次のビルドまでは、ビルド時の構造に文書の値を適用して表示する。
    /// </summary>
    public bool BuildRequired { get;set; }
    /// <summary>
    /// M0096（ADR-0047）：ランタイムビューのエディターワールドが、ホストプロセスのSpatialデバッグパイプ上で持つID。
    /// 存在しない場合は空。Spatial要求にワールドIDがなければ、このワールドが既に選択される。
    /// </summary>
    public Guid EditorSpatialWorldId { get;set; }
    /// <summary>Open／ReplaceScene でスケルタルアセットを読んだときの要約（ADR-0090）。それ以外は null。</summary>
    public RenderPreviewAssetSummary?AssetSummary { get;set; }
    /// <summary>静的 glTF の描画ノード全体の境界。対象がない場合は null。</summary>
    public RenderPreviewAssetBounds?StaticBounds { get;set; }
}

public sealed class RenderPreviewAssetBounds {
    public float[]Min { get;set; }=[];
    public float[]Max { get;set; }=[];
    /// <summary>参照される各プリミティブを一度ずつ数えた頂点数。</summary>
    public int VertexCount { get;set; }
    /// <summary>参照される各プリミティブを一度ずつ数えた三角形数。</summary>
    public int TriangleCount { get;set; }
}

public sealed class RenderPreviewScene {
    public RenderPreviewCamera?Camera { get;set; }
    public RenderPreviewMesh[]Meshes { get;set; }=[];
    public RenderPreviewMaterial[]Materials { get;set; }=[];
    public RenderPreviewObject[]Objects { get;set; }=[];
    /// <summary>生成済みスケルタルモデルの参照。明示分の後ろへメッシュ・マテリアル・オブジェクトを追加する。</summary>
    public RenderPreviewAssetSource?Asset { get;set; }
    /// <summary>静的モデルの画面上のソース識別子。ファイル入力はStaticModelが指定する生成物だけを使う。</summary>
    public string StaticAssetPath { get;set; }=string.Empty;
    public RenderPreviewModelSource?StaticModel { get;set; }
}

public sealed class RenderPreviewFrame {
    public RenderPreviewCamera?Camera { get;set; }
    public RenderPreviewPresentationMode PresentationMode { get;set; }
    /// <summary>ランタイムビューで見せる効果。</summary>
    public RenderPreviewEffects Effects { get;set; }=RenderPreviewEffects.All;
    /// <summary>プレビュー環境（照明・背景・環境）。null ならホストは直前の内容を変えない（最初のフレームではホストの従来の既定）。</summary>
    public RenderPreviewLighting?Lighting { get;set; }
    /// <summary>スケルタルアセットのアニメーション姿勢（ADR-0090）。null なら直前の姿勢を保つ（最初のフレームはバインド姿勢）。</summary>
    public RenderPreviewAnimation?Animation { get;set; }
    /// <summary>ホストがスケルトンの骨をオーバーレイの線として描く。</summary>
    public bool ShowSkeleton { get;set; }
    /// <summary>強調するジョイントの番号。-1 なら強調しない。</summary>
    public int SelectedJoint { get;set; }=-1;
    public RenderPreviewObjectTransform[]Objects { get;set; }=[];
    public RenderPreviewOverlayVertex[]OverlayTriangles { get;set; }=[];
    public RenderPreviewOverlayVertex[]OverlayLines { get;set; }=[];
    public RenderPreviewCameraPass[]CameraPreviews { get;set; }=[];
    /// <summary>
    /// M0096：ランタイムビューは<see cref="Objects"/>ではなくゲーム自身のワールドを描画する。そのためギズモのドラッグ時、
    /// ドラッグしたノードの親相対変換をここへ送り、文書が追いつくまで（コミットによるReplaceScene、またはキャンセル時）ビューへ適用する。
    /// </summary>
    public RenderPreviewTransformOverride[]TransformOverrides { get;set; }=[];
}

/// <summary>RUF座標系でのノードの親相対変換。Position（3値）、回転クォータニオンR、U、F、W（4値）、Scale（3値）。</summary>
public sealed class RenderPreviewTransformOverride {
    public string ObjectId { get;set; }=string.Empty;
    public float[]Position { get;set; }=[0f,0f,0f];
    public float[]Rotation { get;set; }=[0f,0f,0f,1f];
    public float[]Scale { get;set; }=[1f,1f,1f];
}

public sealed class RenderPreviewCameraPass {
    public int X { get;set; }
    public int Y { get;set; }
    public int Width { get;set; }
    public int Height { get;set; }
    public RenderPreviewCamera?Camera { get;set; }
    public string ExcludedObjectId { get;set; }=string.Empty;
}

public sealed class RenderPreviewCameraDiagnostics {
    public int SceneObjectCount { get;set; }
    public int FrustumCandidateCount { get;set; }
    public int DrawCallCount { get;set; }
    public uint ViewProjectionHash { get;set; }
}

public sealed class RenderPreviewOverlayVertex {
    public float[]Position { get;set; }=[];
    public float[]Color { get;set; }=[];
}

public sealed class RenderPreviewObjectTransform {
    public string ObjectId { get;set; }=string.Empty;
    public RenderPreviewMatrix4x4 World { get;set; }=RenderPreviewMatrix4x4.Identity;
    public float SelectionWeight { get;set; }
}

public sealed class RenderPreviewCamera {
    public RenderPreviewMatrix4x4 ViewProjection { get;set; }=RenderPreviewMatrix4x4.Identity;
    public float[]Position { get;set; }=[0f,0f,0f];
    /// <summary>RUFクォータニオン（R、U、F、W）で表すカメラのワールド回転。ランタイムビューでは下記の投影と組み合わせて使う。</summary>
    public float[]Rotation { get;set; }=[0f,0f,0f,1f];
    public float FovYRadians { get;set; }
    public float NearZ { get;set; }
    public float FarZ { get;set; }
    /// <summary>放射状深度カーブの遷移長T（メートル）。</summary>
    public float RadialTransitionMeters { get;set; }=1f;
}

public sealed class RenderPreviewMesh {
    public float[]Positions { get;set; }=[];
    public float[]Normals { get;set; }=[];
    public uint[]Indices { get;set; }=[];
}

public sealed class RenderPreviewMaterial {
    public float[]BaseColor { get;set; }=[1f,1f,1f,1f];
    /// <summary>粗さ（0..1）。従来のプレビューは常に 1。</summary>
    public float Roughness { get;set; }=1f;
    /// <summary>金属度（0..1）。従来のプレビューは常に 0。</summary>
    public float Metallic { get;set; }
    /// <summary>ワールドグリッド（床の格子など）。null なら無し。</summary>
    public RenderPreviewWorldGrid?WorldGrid { get;set; }
}

public sealed class RenderPreviewObject {
    public string ObjectId { get;set; }=string.Empty;
    public int MeshIndex { get;set; }
    public int MaterialIndex { get;set; }
    public RenderPreviewMatrix4x4 World { get;set; }=RenderPreviewMatrix4x4.Identity;
}

public sealed class RenderPreviewMatrix4x4 {
    public float[]Values { get;set; }=[];

    public static RenderPreviewMatrix4x4 Identity=>new(){
        Values=[
            1f,0f,0f,0f,
            0f,1f,0f,0f,
            0f,0f,1f,0f,
            0f,0f,0f,1f,
        ],
    };
}
