using AIGameEngine.Rendering.Backend;
using static AIGameEngine.Rendering.Pipeline.StageGpuLayouts;
using AIGameEngine.Rendering.Pipeline;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Rendering;
using System.Runtime.CompilerServices;
using AIGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.DirectX.D3D_ROOT_SIGNATURE_VERSION;
using static TerraFX.Interop.DirectX.D3D12_COMMAND_LIST_TYPE;
using static TerraFX.Interop.DirectX.D3D12_COMPARISON_FUNC;
using static TerraFX.Interop.DirectX.D3D12_CULL_MODE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_RANGE_TYPE;
using static TerraFX.Interop.DirectX.D3D12_FENCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_FILTER;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INPUT_CLASSIFICATION;
using static TerraFX.Interop.DirectX.D3D12_PRIMITIVE_TOPOLOGY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_ROOT_SIGNATURE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_SHADER_VISIBILITY;
using static TerraFX.Interop.DirectX.D3D12_SRV_DIMENSION;
using static TerraFX.Interop.DirectX.D3D12_STATIC_BORDER_COLOR;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_ADDRESS_MODE;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_COPY_TYPE;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.DirectX.DXGI;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.DirectX.DXGI_SWAP_EFFECT;
using static TerraFX.Interop.Windows.Windows;

namespace AIGameEngine.Graphics.D3D12;

/// <summary>
/// テクスチャ付きメッシュを変換してネイティブの対数Stageパイプラインで描画する。物理ライティング、影、環境効果、プレゼンテーションに対応する。
/// 単一の所有者が、インポート済み／プロシージャルジオメトリのスワップチェーン、フレームリソース、ホットリロード、リサイズを管理する。
/// </summary>
public sealed unsafe partial class StageRenderer:IDisposable{
    public const int FrameCount=2;
    private const int CameraPassCount=1+RenderCameraPreview.MaximumCount+RenderSceneCapture.MaximumPerFrame+StageAtmosphere.DistantSceneFaces+1;
    public const DXGI_FORMAT BackBufferFormat=DXGI_FORMAT_R8G8B8A8_UNORM;
    public const DXGI_FORMAT DepthBufferFormat=DXGI_FORMAT_D32_FLOAT;
    private const DXGI_FORMAT HdrColorFormat=DXGI_FORMAT_R16G16B16A16_FLOAT;
    private const DXGI_FORMAT MaterialTextureFormat=DXGI_FORMAT_R8G8B8A8_UNORM;
    /// <summary>
    /// マテリアルのテクスチャは型なしで確保し、各スロットに必要なビューから同じ常駐テクスチャを読み取れるようにする。
    /// glTFのベースカラーと発光はsRGBエンコード、法線とmetallic-roughnessはリニア値である。
    /// </summary>
    private const DXGI_FORMAT MaterialTextureResourceFormat=DXGI_FORMAT_R8G8B8A8_TYPELESS;
    private const DXGI_FORMAT MaterialColorTextureViewFormat=DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;
    private const float GltfImportEmissiveDefaultNits=100f;
    /// <summary>マテリアルサンプラーの異方性（M0110、Unrealのr.MaxAnisotropy既定値）。</summary>
    internal const uint MaterialMaxAnisotropy=8;
    private const DXGI_FORMAT ShadowAtlasResourceFormat=DXGI_FORMAT_R32_TYPELESS;
    private const DXGI_FORMAT ShadowAtlasDsvFormat=DXGI_FORMAT_D32_FLOAT;
    private const DXGI_FORMAT ShadowAtlasSrvFormat=DXGI_FORMAT_R32_FLOAT;
    public const int ShadowAtlasSizePixels=PhysicalShadowAtlasPlan.AtlasSizePixels;
    public const int ShadowAtlasTileSizePixels=PhysicalShadowAtlasPlan.TileSizePixels;
    public const int DirectionalShadowAtlasTileIndex=PhysicalShadowAtlasPlan.DirectionalTileIndex;

    /// <summary>D3D12の定数バッファビューは256バイト境界にそろったGPUアドレスから始める必要がある。</summary>
    private const uint ConstantAlignment=512;

    /// <summary>1フレームに受け付ける加算式ディレクショナルライトの最大数。StageシェーダーのABIと一致させる。</summary>
    public const int MaxDirectionalLights=4;

    /// <summary>ポイントライトとスポットライトの送信を合わせた、1フレームに受け付けるローカルライトの最大数。</summary>
    public const int MaxLocalLights=1024;
    public const int MaxOverlayVertices=32_768;
    /// <summary>観測者プレビューの上に描画する中央カメラマーカーの線頂点（M0099）。8本の線からなる視錐台。</summary>
    private const int ObserverMarkerVertexCount=16;
    /// <summary>フレームスロットごとのオーバーレイ頂点数。呼び出し側のオーバーレイに、カメラプレビューごとに1つのマーカーを加える。</summary>
    private const int OverlayFrameVertexCapacity=MaxOverlayVertices+ObserverMarkerVertexCount*RenderCameraPreview.MaximumCount;

    /// <summary>ソース互換性のため残している従来の公開上限。現在はポイントライトとスポットライトで1024ライトのStructuredBufferを共有する。</summary>
    public const int MaxPointLights=MaxLocalLights;

    /// <summary>ソース互換性のため残している従来の公開上限。現在はポイントライトとスポットライトで1024ライトのStructuredBufferを共有する。</summary>
    public const int MaxSpotLights=MaxLocalLights;

    /// <summary>Forward+のスクリーンスペースタイルの1辺の長さ（物理ピクセル）。</summary>
    public const int ForwardPlusTileSizePixels=16;

    /// <summary>Forward+の各タイルが評価するローカルライト候補の最大数。</summary>
    public const int MaxLightsPerForwardPlusTile=64;

    /// <summary>アトラス計画が選んだ物理Pointライト1つに用いる、90度の投影6面。</summary>
    public const int MaxPointShadowProjections=
        PhysicalShadowAtlasPlan.PointLightBudget*PhysicalShadowAtlasPlan.PointTilesPerLight;

    /// <summary>物理アトラス計画で選択する、投影対象スポットライトの最大数。</summary>
    public const int MaxSpotShadowProjections=PhysicalShadowAtlasPlan.SpotTileBudget;

    /// <summary>物理アトラス予算を共有する、投影対象Area／Emissiveライトの最大数。</summary>
    public const int MaxAreaAndEmissiveShadowProjections=
        PhysicalShadowAtlasPlan.AreaAndEmissiveTileBudget;

    private const uint DirectionalLightStride=32; // float4を2つ。StageシェーダーABIのDirectionalLightDataを参照。
    private const uint LocalLightStride=96; // float4を6つ。StageシェーダーABIのLocalLightDataを参照。
    private const uint PointShadowProjectionStride=80; // float4x4とfloat4。StageシェーダーABIを参照。
    private const uint SpotShadowProjectionStride=80; // float4x4とfloat4。StageシェーダーABIを参照。
    private const uint AreaShadowMetadataStride=16; // float4を1つ。StageシェーダーABIを参照。
    private const uint AreaShadowProjectionStride=80; // float4x4とfloat4。StageシェーダーABIを参照。
    private const int PointShadowProjectionConstantSlotOffset=1+MaxSpotShadowProjections;
    private const int AreaShadowProjectionConstantSlotOffset=
        PointShadowProjectionConstantSlotOffset+MaxPointShadowProjections;
    /// <summary>Cascade 0はslot 0を使う。Cascade 1～3は各ローカルライト投影スロットの後に続く。</summary>
    private const int CascadeShadowConstantSlotOffset=
        AreaShadowProjectionConstantSlotOffset+MaxAreaAndEmissiveShadowProjections;
    private const int ShadowAtlasProjectionConstantSlotCount=
        CascadeShadowConstantSlotOffset+DirectionalShadowCascades.Count-1;
    private const uint ForwardPlusTileRecordUIntCount=1u+(uint)MaxLightsPerForwardPlusTile;
    private const uint ForwardPlusTileRecordStride=sizeof(uint)*ForwardPlusTileRecordUIntCount;

    /// <summary>
    /// FrameConstantsBuffer専用のフレームスロット幅。FrameConstantsSize以上、かつD3D12のroot CBV
    /// アライメント要件(256バイト)の倍数でなければならない。汎用のConstantAlignmentを流用せず
    /// FrameConstantsSizeから計算するのは、FrameCBを将来また拡張したとき(ShadowViewProjection追加時に
    /// スロット幅の更新を忘れ、フレームスロット間でデータが衝突・範囲外書き込みを起こしていた実際の
    /// 回帰の再発を防ぐため)にスロット幅が自動的に追従するようにするため。
    /// </summary>
    private static readonly uint FrameConstantsStride=((FrameConstantsSize+255u)/256u)*256u;

    // HDRクリア値には、公開されるLDRのClearColorに対応する逆ACES値を使う。これにより、
    // 新しいポストプロセスパスでも空シーンの背景を安定させつつ、ジオメトリには
    // HDRライティングとブルームの利点を保てる。
    private static readonly Vector4 ClearColorVector=StageRenderDefaults.HdrClearColor;
    public static readonly PixelColor ClearColor=StageRenderDefaults.ClearColor;
    /// <summary>メインパスとカメラプレビューのクリア色。環境設定に背景色があればそれを、なければ従来の <see cref="ClearColorVector"/> を使う（インスタンスごとに独立する）。</summary>
    private Vector4 BackgroundClearVector{
        get{
            var Linear=this.EnvironmentSettings.Background is{}Color?StageRenderDefaults.HdrFromDisplay(Color):ClearColorVector;
            static float Encode(float Channel)=>MathF.Log2(1f+256f*MathF.Max(0f,Channel));
            return new(Encode(Linear.X),Encode(Linear.Y),Encode(Linear.Z),Linear.W);
        }
    }

    private static readonly Vector3 DefaultLightDirectionTowardLight=Vector3.Normalize(new Vector3(0.4f,0.7f,0.5f));
    private static readonly ShadowAtlasTile DirectionalShadowAtlasTile=
        ShadowAtlasTile.FromIndex(DirectionalShadowAtlasTileIndex);
    private static readonly Vector3 DefaultLightColor=new(1.0f,1.0f,1.0f);
    private static readonly Vector3 DefaultAmbientColor=new(0.12f,0.12f,0.15f);

    private struct Vertex{
        public Vector3 Position;
        public Vector3 Normal;
        public Vector4 Tangent;
        public Vector2 Uv;
    }

    private struct OverlayVertexGpu{
        public Vector3 Position;
        public Vector4 Color;
    }

    /// <summary>StageシェーダーABIの6要素float4 LocalLightDataと完全に一致する。</summary>
    private struct LocalLightGpuData{
        public Vector4 PositionAndRange;
        public Vector4 DirectionAndInnerCos;
        public Vector4 ColorAndOuterCos;
        public Vector4 TypeAndPadding;
        public Vector4 RightAndHalfWidth;
        public Vector4 UpAndHalfHeight;
    }

    /// <summary>Pointライトの各面に使う、行列とPhysicalShadowAtlasPlanのUV矩形レコード。StageシェーダーABIと一致する。</summary>
    private struct PointShadowProjectionGpuData{
        public Matrix4x4 ViewProjection;
        public Vector4 UvScaleOffset;
    }

    /// <summary>行列とPhysicalShadowAtlasPlanのUV矩形レコード。StageシェーダーABIと一致する。</summary>
    private struct SpotShadowProjectionGpuData{
        public Matrix4x4 ViewProjection;
        public Vector4 UvScaleOffset;
    }

    /// <summary>t9にあるArea／Emissive用PCSSの光源半径とクリップ距離レコード。StageシェーダーABIと一致する。</summary>
    private struct AreaShadowMetadataGpuData{
        public Vector4 SourceRadiusAndPadding;
    }

    /// <summary>t10にあるArea／Emissive用の独立した中心投影レコード。StageシェーダーABIと一致する。</summary>
    private struct AreaShadowProjectionGpuData{
        public Matrix4x4 ViewProjection;
        public Vector4 UvScaleOffset;
    }

    /// <summary>アトラス投影1面分のレンダーターゲットと、シャドウ専用定数バッファのスロット。</summary>
    private readonly struct ShadowAtlasProjection(ShadowAtlasTile Tile,int ShadowConstantsSlot){
        public ShadowAtlasTile Tile{get;}=Tile;
        public int ShadowConstantsSlot{get;}=ShadowConstantsSlot;
    }

    private GraphicsDevice?Device;
    private IDXGISwapChain3*SwapChain;
    private ID3D12DescriptorHeap*RtvHeap;
    private uint RtvDescriptorSize;
    private readonly ID3D12Resource*[]BackBuffers=new ID3D12Resource*[FrameCount];
    private ID3D12DescriptorHeap*DsvHeap;
    private uint DsvDescriptorSize;
    private ID3D12Resource*DepthBuffer;
    private ID3D12Resource*HdrColorBuffer;
    private ID3D12Resource*SceneDistanceBuffer;
    private ID3D12DescriptorHeap*HdrSrvHeap;
    private ID3D12Resource*ShadowAtlas;
    /// <summary>今のアトラスを作ったときの、段付きの影の 1 段の細かさ。アトラスの高さはこれで決まる。</summary>
    private int ShadowAtlasCascadeResolution=DirectionalShadowCascades.ResolutionPixels;
    private int ShadowAtlasHeight=>DirectionalShadowCascades.AtlasHeightPixels(this.ShadowAtlasCascadeResolution);
    private readonly ID3D12CommandAllocator*[]CommandAllocators=new ID3D12CommandAllocator*[FrameCount];
    private ID3D12GraphicsCommandList*CommandList;
    private ID3D12Fence*Fence;
    private readonly ulong[]FenceValues=new ulong[FrameCount];
    private HANDLE FenceEvent;
    private ID3D12RootSignature*RootSignature;
    private ID3D12PipelineState*PipelineState;
    private ID3D12PipelineState*PresentationPipelineState;
    private ID3D12PipelineState*WireframePipelineState;
    private ID3D12PipelineState*CameraPreviewPipelineState;
    private ID3D12PipelineState*CameraPreviewWireframePipelineState;
    private ID3D12PipelineState*OverlayTrianglePipelineState;
    private ID3D12PipelineState*OverlayLinePipelineState;
    private ID3D12PipelineState*ObserverPipelineState;
    private ID3D12PipelineState*ObserverWireframePipelineState;
    private ID3D12RootSignature*ShadowRootSignature;
    private ID3D12PipelineState*ShadowPipelineState;
    private ID3D12RootSignature*PostProcessRootSignature;
    private StageAtmosphere?Atmosphere;
    private StageGlobalIllumination?GlobalIllumination;
    private StageAmbientOcclusion?AmbientOcclusion;
    private StageAutoExposure?AutoExposureStage;
    private StageSkinning?Skinning;
    private StageDynamicMeshes?DynamicMeshes;
    private StageMeshInstancing?Instancing;
    private StageGlobalDistanceField?GlobalDistanceField;
    private bool AutoExposureInitialized;
    private readonly Stopwatch AutoExposureClock=Stopwatch.StartNew();
    private TimeSpan LastAutoExposureTime;
    private bool GlobalIlluminationDescriptorsLive;
    private int AmbientOcclusionDescriptorGeneration;
    private EnvironmentLightingSettings EnvironmentSettings=EnvironmentLightingSettings.Legacy;
    private AtmosphereFrame CurrentAtmosphereFrame;
    private float CameraAltitudeMeters;
    private float RenderOriginAltitudeMeters;
    private float CurrentCameraEv100;
    private Vector3 CurrentAmbientColor=DefaultAmbientColor;
    private FogParams CurrentFog=FogParams.None;
    private Matrix4x4 CurrentViewProjection=Matrix4x4.Identity;
    private Vector3 AtmosphereSunDirection=Vector3.UnitY;
    private Vector3 CurrentCameraPosition;
    private RenderViewDepth CurrentViewDepth=RenderViewDepth.ForOrthographic(Matrix4x4.Identity);
    /// <summary>カメラの回転と、放射状投影用の有限な補助平面（放射状モードのみ）。</summary>
    private Matrix4x4 CurrentAuxiliaryViewProjection=Matrix4x4.Identity;
    /// <summary>放射状メインパスのビュー投影。カメラの投影に保守的な深度行を加える（放射状モードのみ）。</summary>
    /// <summary>最後の<see cref="SetCamera"/>で設定したカメラ基底と視野角。観測者マーカーに使う。</summary>
    private bool HasCameraBasis;
    /// <summary>メインパスの描画前後で取得するテスト専用GPUタイムスタンプ（性能の証拠）。有効化されていなければnull。</summary>
    private ID3D12QueryHeap*MainPassTimestampHeap;
    private StageFeedbackReadback?MainPassTimestampReadback;
    private ulong MainPassTimestampFrequency;
    private uint LastTimedFrameIndex=uint.MaxValue;
    private Vector3 CurrentCameraForward;
    private Vector3 CurrentCameraUp;
    private Vector3 CurrentCameraRight;
    private float CurrentCameraTanHalfFovY;
    private float CurrentCameraAspectRatio;
    private Vector3 AtmosphereSunIlluminance;
    private ID3D12PipelineState*PostProcessPipelineState;
    private byte[]ShadowVertexShaderBytecode=[];
    private byte[]ShadowPixelShaderBytecode=[];
    private byte[]FullscreenVertexShaderBytecode=[];
    private byte[]PostProcessPixelShaderBytecode=[];
    private byte[]PreviewPixelShaderBytecode=[];
    private byte[]PreviewCleanPixelShaderBytecode=[];
    private byte[]OverlayVertexShaderBytecode=[];
    private byte[]OverlayPixelShaderBytecode=[];
    private byte[]ObserverVertexShaderBytecode=[];

    // メッシュ単位（meshIndexでインデックス化）。
    private int MeshCount;
    private ID3D12Resource*[]VertexBuffers=[];
    private D3D12_VERTEX_BUFFER_VIEW[]VertexBufferViews=[];
    private ID3D12Resource*[]IndexBuffers=[];
    private D3D12_INDEX_BUFFER_VIEW[]IndexBufferViews=[];
    private uint[]IndexCounts=[];

    // マテリアル単位（materialIndexでインデックス化）。4つのテクスチャは番号引きの配列の番号で持つ（StageRenderer.MaterialTextures.cs）。
    private int MaterialCount;
    /// <summary>
    /// 材質の配列と材質の表が今置ける材質の数。作成時は作成済みのものに<see cref="DynamicMaterialHeadroom"/>を加えた数で、
    /// <see cref="AddMaterial"/>が足りなくなると倍に広げる（M0129 単位 4）。
    /// </summary>
    private int MaterialCapacity;
    private readonly List<nint>OwnedMaterialTextures=[];
    /// <summary>コンテンツと色空間ごとのマテリアルテクスチャ（M0110：同じテクセルでもsRGBとリニアではミップの平均が異なる）。</summary>
    private readonly Dictionary<(Hash256 Hash,RenderTextureColorSpace ColorSpace),nint>ResidentTextures=[];
    private ID3D12DescriptorHeap*SrvHeap;
    private uint SrvDescriptorSize;
    private Vector4[]MaterialBaseColorFactors=[];
    private float[]MaterialRoughnessFactors=[];
    private float[]MaterialMetallicFactors=[];
    private Vector3[]MaterialEmissiveNits=[];
    private StageWorldGrid?[]MaterialWorldGrids=[];
    private Vector3[]MaterialWorldGridAnchors=[];

    // オブジェクト単位（objectIndexでインデックス化）。ObjectCountはこれまで割り当てたスロット数。オブジェクトを削除するとそのスロットは
    // 次のAddObjectで再利用する。ObjectCapacityは今の物体の表に収まる数で、足りなければ倍に広げる。
    private int ObjectCount;
    private int ObjectCapacity;
    private bool[]ObjectActive=[];
    /// <summary>カメラから見えないオブジェクト（UEのOwnerNoSee）。メインパス、GIプローブ、カメラプレビューでは省くが、影には使う（M0107）。</summary>
    private bool[]ObjectHiddenFromView=[];
    /// <summary>影を落とさないオブジェクト（UEでCastShadowを無効化）。シャドウパスから省く（M0107）。</summary>
    private bool[]ObjectNoShadow=[];
    private bool[]ObjectNoIndirectLight=[];
    /// <summary>生きていて、映像か影のどちらかに出る。完全に隠した物は、間接光と距離場からも外す（見えない光る物が周りを照らさない）。</summary>
    private bool[]ObjectInScene=[];
    /// <summary>各オブジェクトでマテリアルの発光に掛ける係数（ADR-0078/M0109。ブレーキライトなど、ゲーム実行中に変更するマテリアルのスカラー値）。既定値は1。</summary>
    private float[]ObjectEmissiveScales=[];
    private readonly List<int>FreeObjectSlots=[];
    private int[]ObjectMeshIndices=[];
    /// <summary>各メッシュの境界中心。オブジェクトの保守的な放射状ラスター深度が接触する位置（M0100）。</summary>
    private Vector3[]MeshBoundsCentres=[];
    private Vector3[]MeshBoundsMinimums=[];
    private Vector3[]MeshBoundsMaximums=[];
    private int[]ObjectMaterialIndices=[];
    private Matrix4x4[]ObjectTransforms=[];
    private float[]ObjectSelectionWeights=[];
    private RenderPresentationMode PresentationMode;
    private int SelectedObjectCount;
    private readonly RenderCameraPreview[]RequestedCameraPreviews=
        new RenderCameraPreview[RenderCameraPreview.MaximumCount];
    private readonly RenderCameraPreview[]EffectiveCameraPreviews=
        new RenderCameraPreview[RenderCameraPreview.MaximumCount];
    private readonly RenderCameraPreviewDiagnostics[]CameraPreviewDiagnostics=
        new RenderCameraPreviewDiagnostics[RenderCameraPreview.MaximumCount];
    private int RequestedCameraPreviewCount;
    private int CameraPreviewCount;
    private bool CameraPreviewDiagnosticsDirty;

    private ID3D12Resource*FrameConstantsBuffer;
    private byte*FrameConstantsMapped;
    private ID3D12Resource*LocalLightsBuffer;
    private byte*LocalLightsMapped;
    private ID3D12Resource*ForwardPlusTileListBuffer;
    private byte*ForwardPlusTileListMapped;
    /// <summary>
    /// タイルごとのライト一覧を組み立てる場所。アップロードヒープは書き込み結合で、読むと桁違いに遅いため、件数を読みながら足す作業は
    /// ここで済ませ、できた一覧だけを <see cref="PublishForwardPlusTiles"/> でまとめて書く。
    /// </summary>
    private uint[] ForwardPlusTileRecords=[];
    private uint ForwardPlusTileFrameSize;
    private int ForwardPlusTileCountX;
    private int ForwardPlusTileCountY;
    private ID3D12Resource*OverlayVertexBuffer;
    private byte*OverlayVertexMapped;
    private int OverlayTriangleVertexCount;
    private int OverlayLineVertexCount;
    private ID3D12Resource*ShadowConstantsBuffer;
    private byte*ShadowConstantsMapped;
    private ID3D12Resource*SpotShadowProjectionBuffer;
    private byte*SpotShadowProjectionMapped;
    private ID3D12Resource*PointShadowProjectionBuffer;
    private byte*PointShadowProjectionMapped;
    private ID3D12Resource*AreaShadowMetadataBuffer;
    private byte*AreaShadowMetadataMapped;
    private ID3D12Resource*AreaShadowProjectionBuffer;
    private byte*AreaShadowProjectionMapped;

    // AddDirectionalLightTowardLight、ポイントライト、スポットライトの追加はフレームごとに有効。従来の
    // SetDirectionalLight単一設定値は、置き換えられるまでスワップチェーンの全フレームスロットへ反映する。
    // これは元のsetterの動作に合わせている。追加数はリセットするため、所有Entityを削除しても
    // ライトが残り続けない。ライトが送信されるまでは照明しない。InitializeConstantsToDefaultsが書く既定ライトを1にすると、
    // 最初のフレームだけ照明され、
    // フレーム末のリセット後はライトが消えて、1回のpresent後にシーンが暗転してしまう。
    /// <summary>
    /// 直前の <see cref="Execute"/> で受け取った、計画済みの光源（M0120 単位 5b）。提出・持続の規則・計画は L4（RenderServer）が持ち、
    /// L0 は結果を GPU へ書くだけ。まだ描いていなければ光源の無い計画。
    /// </summary>
    private StageLightSubmissions Lights=NoLights;
    private static readonly StageLightSubmissions NoLights=new();
    private int DirectionalLightCount=>this.Lights.DirectionalLightCount;
    private int DirectionalShadowIndex=>this.Lights.DirectionalShadowIndex;
    private int LocalLightCount=>this.Lights.LocalLightCount;
    private int SpotShadowProjectionCount=>this.Lights.SpotShadowProjectionCount;
    private readonly List<ShadowAtlasProjection>PointShadowAtlasProjections=[];
    private readonly List<ShadowAtlasProjection>SpotShadowAtlasProjections=[];
    private readonly List<ShadowAtlasProjection>AreaShadowAtlasProjections=[];
    private int DroppedTileLightReferencesThisFrameValue;

    /// <summary>4灯の上限を超えたDirectional送信数を表示する診断カウンター。</summary>
    public int DroppedDirectionalLightsThisFrame=>this.Lights.DroppedDirectionalLightsThisFrame;

    /// <summary>前フレームの送信時に記録したDirectionalの超過数。</summary>
    public int DroppedDirectionalLightsLastFrame=>this.Lights.DroppedDirectionalLightsLastFrame;

    /// <summary>表示用診断カウンター。選択済みライトの直接照明は継続する。</summary>
    public int DroppedLocalLightsThisFrame=>this.Lights.DroppedLocalLightsThisFrame;

    /// <summary>前フレームの送信時に記録した超過数。</summary>
    public int DroppedLocalLightsLastFrame=>this.Lights.DroppedLocalLightsLastFrame;

    /// <summary>今フレームに64灯／タイルの上限で除外した、候補参照の表示数。</summary>
    public int DroppedTileLightReferencesThisFrame=>this.DroppedTileLightReferencesThisFrameValue;

    /// <summary>前フレームの送信時に記録したタイルリストの超過数。</summary>
    public int DroppedTileLightReferencesLastFrame{get;private set;}

    /// <summary><see cref="FrameReader"/> へ毎コマの画素を渡す。</summary>
    private StageFrameReadback?FrameReadback;
    private ID3D12Resource*ReadbackBuffer;
    private ulong ReadbackBufferSize;
    private D3D12_PLACED_SUBRESOURCE_FOOTPRINT ReadbackFootprint;

    private uint FrameIndex;
    private int Width;
    private int Height;
    private bool SizeIsZero;
    private bool Disposed;
    private string ShaderArtifactPath=string.Empty;
    private ShaderArtifactMonitor?ShaderArtifactMonitor;
    private ShaderArtifactPackage?LastKnownGoodShaderPackage;

    private D3D12_VIEWPORT Viewport;
    private RECT ScissorRect;

    public string AdapterDescription=>this.Device?.AdapterDescription??string.Empty;

    public bool IsDisposed=>this.Disposed;

    public bool IsWarp=>this.Device?.IsWarp??false;

    public bool DebugLayerEnabled=>this.Device?.DebugLayerEnabled??false;

    public bool GpuBasedValidationEnabled=>this.Device?.GpuBasedValidationEnabled??false;

    public IReadOnlyList<RenderDeviceMessage>DebugMessages=>this.Device?.RenderMessages??[];

    public int ErrorOrWorseMessageCount=>this.Device?.ErrorOrWorseMessageCount??0;

    public static bool ShaderHotReloadEnabled=>ShaderArtifactMonitor.IsEnabled;

    public bool ShaderArtifactLoaded{get;private set;}

    public string ShaderSemanticHash{get;private set;}=string.Empty;

    public IReadOnlyList<string>ShaderArtifactDiagnostics{get;private set;}=[];

    public uint FramesRendered{get;private set;}
    public int ResidentMaterialTextureCount=>this.OwnedMaterialTextures.Count;
    /// <summary>レンダラー作成時の数を超えて<see cref="AddObject"/>で追加できるオブジェクト数（M0105）。</summary>
    public const int DynamicObjectHeadroom=StageRenderLimits.DynamicObjectHeadroom;
    /// <summary>レンダラー作成時に、作成時の数に加えて用意しておく材質の枠（M0105）。使い切っても <see cref="AddMaterial"/> が広げる（M0129 単位 4）。</summary>
    public const int DynamicMaterialHeadroom=StageRenderLimits.DynamicMaterialHeadroom;
    /// <summary><see cref="AddMaterial"/>が追加で受け付けるマテリアル数。</summary>
    /// <summary>材質の数に上限は無い（M0129 単位 4）。足りなければ <see cref="AddMaterial"/> が材質の表と記述子の置き場を広げる。</summary>
    public int FreeMaterialSlots=>int.MaxValue-this.MaterialCount;
    /// <summary>現在描画中のオブジェクト数。</summary>
    public int ActiveObjectCount=>this.ObjectCount-this.FreeObjectSlots.Count;
    /// <summary>距離場を持つメッシュ数（ADR-0078/M0110）。</summary>
    public int DistanceFieldMeshCount=>this.GlobalDistanceField?.MeshesWithFields??0;
    /// <summary>直近フレームのグローバル距離場にあるオブジェクト数（距離場がなければ0）。</summary>
    public int DistanceFieldObjectCount=>this.GlobalDistanceField?.LastFieldObjects??0;
    internal ulong CompletedFence=>this.Fence==null?0:this.Fence->GetCompletedValue();

    public PixelReadbackResult?LastCapturedFrame{get;private set;}
    public FramePixelReader?FrameReader{get;set;}
    /// <summary>書き換えない置き場（頂点、索引など）を GPU のメモリに作る。</summary>
    private StageStaticBuffers?StaticBuffers;
    /// <summary>段ごとの時間の計測。環境変数で頼んだときだけある。</summary>
    private StagePassTimings?PassTimings;

    internal ShaderArtifactPackage LastKnownGoodShaderArtifact=>
        this.LastKnownGoodShaderPackage
        ??throw new InvalidOperationException("The renderer has no validated shader artifact.");

    internal AtmosphereReadback ReadAtmosphereForTesting(){
        this.ThrowIfDisposed();
        this.WaitForGpuIdle();
        return this.Atmosphere!.ReadbackForTesting();
    }

    /// <summary>雲のパノラマのテスト専用読み戻し（M0110）。GPUの完了を待つ。</summary>
    internal (Vector4[]Texels,int Width,int Height) ReadCloudPanoramaForTesting(){
        this.ThrowIfDisposed();
        this.WaitForGpuIdle();
        return this.Atmosphere!.ReadCloudPanoramaForTesting();
    }
    /// <summary>GPU自動露出状態（EV100、スケール、収束済み、有効）のテスト専用読み戻し。GPU完了を待つ。</summary>
    internal Vector4 ReadAutoExposureStateForTesting(){
        this.ThrowIfDisposed();
        this.WaitForGpuIdle();
        return this.AutoExposureStage!.ReadStateForTesting();
    }

    /// <summary>決定的テスト用の固定適応ステップ。nullならフレーム間の壁時計時間を計測する。</summary>
    internal float?AutoExposureDeltaSecondsForTesting{get;set;}

    internal (float[]Values,int Width,int Height) ReadAmbientOcclusionForTesting(){
        this.ThrowIfDisposed();
        this.WaitForGpuIdle();
        return (this.AmbientOcclusion!.ReadbackForTesting(),this.AmbientOcclusion.Width,this.AmbientOcclusion.Height);
    }

    internal GlobalIlluminationReadback ReadGlobalIlluminationForTesting(){
        this.ThrowIfDisposed();
        this.WaitForGpuIdle();
        return this.GlobalIllumination!.ReadbackForTesting();
    }

    internal void RemoveDeviceForTesting(){
        this.ThrowIfDisposed();
        this.Device!.RemoveDeviceForTesting();
    }

    public static StageRenderer Create(
        nint Hwnd,int Width,int Height,GraphicsDeviceOptions DeviceOptions,string ShaderArtifactPath,
        IReadOnlyList<StageMeshCreateInfo>Meshes,IReadOnlyList<StageMaterialCreateInfo>Materials,IReadOnlyList<StageObjectCreateInfo>Objects){
        ArgumentNullException.ThrowIfNull(ShaderArtifactPath);
        ArgumentNullException.ThrowIfNull(Meshes);
        ArgumentNullException.ThrowIfNull(Materials);
        ArgumentNullException.ThrowIfNull(Objects);
        if(Width<=0||Height<=0){
            throw new ArgumentOutOfRangeException(nameof(Width),"Initial width/height must both be positive.");
        }

        if(Meshes.Count==0){
            throw new ArgumentException("At least one mesh is required.",nameof(Meshes));
        }
        if(Materials.Count==0){
            throw new ArgumentException("At least one material is required.",nameof(Materials));
        }
        if(Objects.Count==0){
            throw new ArgumentException("At least one object is required.",nameof(Objects));
        }

        foreach(StageMeshCreateInfo Mesh in Meshes){
            if(Mesh.Positions.Count==0||Mesh.Positions.Count!=Mesh.Normals.Count
                ||Mesh.Positions.Count!=Mesh.Tangents.Count||Mesh.Positions.Count!=Mesh.Uvs.Count
                ||Mesh.Indices.Count==0){
                throw new ArgumentException("Each mesh must have at least one vertex with matching Positions/Normals/Tangents/Uvs counts, and at least one index.",nameof(Meshes));
            }
        }

        foreach(StageObjectCreateInfo Obj in Objects){
            if(Obj.MeshIndex<0||Obj.MeshIndex>=Meshes.Count){
                throw new ArgumentOutOfRangeException(nameof(Objects),$"Object references out-of-range MeshIndex {Obj.MeshIndex}.");
            }
            if(Obj.MaterialIndex<0||Obj.MaterialIndex>=Materials.Count){
                throw new ArgumentOutOfRangeException(nameof(Objects),$"Object references out-of-range MaterialIndex {Obj.MaterialIndex}.");
            }
        }

        StageRenderer Renderer=new(){
            Width=Width,
            Height=Height,
        };

        var Completed=false;
        try{
            Renderer.Initialize((HWND)Hwnd,Width,Height,DeviceOptions,ShaderArtifactPath,Meshes,Materials,Objects);
            Completed=true;
            return Renderer;
        }finally{
            if(!Completed){
                Renderer.Dispose();
            }
        }
    }

    /// <summary>
    /// 前の世代ですでに検証され、適用に成功したシェーダーパッケージから、ネイティブデバイスの世代を1つ作り直す。
    /// パスは以降のDebugホットリロード用としてのみ保持し、復旧時に再読み込みはしない。
    /// </summary>
    internal static StageRenderer CreateFromLastKnownGood(
        nint Hwnd,int Width,int Height,GraphicsDeviceOptions DeviceOptions,string ShaderArtifactPath,
        ShaderArtifactPackage ShaderPackage,
        IReadOnlyList<StageMeshCreateInfo>Meshes,
        IReadOnlyList<StageMaterialCreateInfo>Materials,
        IReadOnlyList<StageObjectCreateInfo>Objects){
        ArgumentNullException.ThrowIfNull(DeviceOptions);
        ArgumentNullException.ThrowIfNull(ShaderArtifactPath);
        ArgumentNullException.ThrowIfNull(ShaderPackage);
        ArgumentNullException.ThrowIfNull(Meshes);
        ArgumentNullException.ThrowIfNull(Materials);
        ArgumentNullException.ThrowIfNull(Objects);
        if(Width<=0||Height<=0){
            throw new ArgumentOutOfRangeException(nameof(Width),
                "Recovery width/height must both be positive.");
        }

        StageRenderer Renderer=new(){Width=Width,Height=Height};
        var Completed=false;
        try{
            Renderer.Initialize(
                (HWND)Hwnd,Width,Height,DeviceOptions,ShaderArtifactPath,
                Meshes,Materials,Objects,ShaderPackage);
            Completed=true;
            return Renderer;
        }finally{
            if(!Completed){Renderer.Dispose();}
        }
    }

    private StageRenderer(){
    }

    private void Initialize(HWND Hwnd,int Width,int Height,GraphicsDeviceOptions DeviceOptions,string ShaderArtifactPath,
        IReadOnlyList<StageMeshCreateInfo>Meshes,IReadOnlyList<StageMaterialCreateInfo>Materials,
        IReadOnlyList<StageObjectCreateInfo>Objects,
        ShaderArtifactPackage?ValidatedShaderPackage=null){
        this.Device=GraphicsDevice.Create(DeviceOptions);
        RequireResourceBindingTier(this.Device.ResourceBindingTier,this.Device.AdapterDescription);

        this.CreateSwapChain(Hwnd,Width,Height);
        this.OutputWidth=Width;
        this.OutputHeight=Height;
        this.CreateRtvHeap();
        this.CreateRenderTargetViews();
        this.CreateDsvHeap();
        this.CreateDepthBuffer(Width,Height);
        this.CreateHdrColorBuffer(Width,Height);
        this.CreateSceneDistanceBuffer(Width,Height);
        this.CreateShadowAtlas();
        this.CreateVirtualShadows();

        for(var I=0;I<FrameCount;I++){
            ID3D12CommandAllocator*Allocator;
            D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT,__uuidof<ID3D12CommandAllocator>(),(void**)&Allocator),
                "ID3D12Device::CreateCommandAllocator","creating a frame command allocator");
            this.CommandAllocators[I]=Allocator;
        }

        ID3D12GraphicsCommandList*CommandList;
        D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateCommandList(0,D3D12_COMMAND_LIST_TYPE_DIRECT,this.CommandAllocators[0],null,__uuidof<ID3D12GraphicsCommandList>(),(void**)&CommandList),
            "ID3D12Device::CreateCommandList","creating the graphics command list");
        this.CommandList=CommandList;
        D3D12Diagnostics.EnsureSuccess(CommandList->Close(),"ID3D12GraphicsCommandList::Close","closing the initial command list state");

        ID3D12Fence*Fence;
        D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateFence(0,D3D12_FENCE_FLAG_NONE,__uuidof<ID3D12Fence>(),(void**)&Fence),
            "ID3D12Device::CreateFence","creating the frame fence");
        this.Fence=Fence;

        this.FenceEvent=CreateEventW(lpEventAttributes:null,bManualReset:FALSE,bInitialState:FALSE,lpName:null);
        if(this.FenceEvent==HANDLE.NULL){
            throw new InvalidOperationException("CreateEventW failed while creating the frame fence event.");
        }

        this.FrameIndex=this.SwapChain->GetCurrentBackBufferIndex();
        this.FenceValues[this.FrameIndex]=1;

        this.ShaderArtifactPath=Path.GetFullPath(ShaderArtifactPath);
        this.Atmosphere=new StageAtmosphere(this.Device,this.ShaderArtifactPath,FrameCount);
        this.GlobalIllumination=new StageGlobalIllumination(this.Device,this.ShaderArtifactPath,FrameCount,FrameConstantsStride);
        this.AmbientOcclusion=new StageAmbientOcclusion(this.Device,this.ShaderArtifactPath,FrameCount);
        this.HiZ=new StageHiZ(this.Device,this.ShaderArtifactPath);
        this.ShadowRequests=new StageVirtualShadowRequests(this.Device,this.ShaderArtifactPath,FrameCount);
        this.AutoExposureStage=new StageAutoExposure(this.Device,this.ShaderArtifactPath,FrameCount);
        this.Atmosphere.ExposureStateAddress=this.AutoExposureStage.StateAddress;
        this.StaticBuffers=new StageStaticBuffers(this.Device,Resource=>this.Retire((void*)Resource));
        this.Skinning=new StageSkinning(this.Device,this.StaticBuffers,this.ShaderArtifactPath,FrameCount);
        this.DynamicMeshes=new StageDynamicMeshes(this.Device,FrameCount);
        this.Instancing=new StageMeshInstancing(this.Device,this.StaticBuffers,this.ShaderArtifactPath,FrameCount);
        this.GlobalDistanceField=new StageGlobalDistanceField(this.Device,this.ShaderArtifactPath,FrameCount);
        this.PassTimings=StagePassTimings.FromEnvironment(this.Device,FrameCount);
        this.FrameReadback=new StageFrameReadback(this.Device,FrameCount);
        this.Lumen=new StageLumen(this.Device,this.ShaderArtifactPath,FrameCount,FrameConstantsStride){Timings=this.PassTimings};
        this.Scalability=RenderScalability.DefaultFor(this.Device.IsWarp);
        if(ValidatedShaderPackage is null){
            this.LoadShaderArtifact(this.ShaderArtifactPath);
        }else{
            this.ApplyShaderArtifact(ValidatedShaderPackage);
            this.CommitShaderArtifact(ValidatedShaderPackage);
        }
        this.CreateRootSignature();
        this.CreateShadowRootSignature();
        this.CreatePostProcessRootSignature();
        this.CreateScreenRootSignature();
        _=this.UsePipelineStates(this.BuildPipelineStates());
        this.ShaderArtifactMonitor=new ShaderArtifactMonitor(this.ShaderArtifactPath);
        this.CreateMeshBuffers(Meshes);
        this.CreateMaterialResources(Materials);
        this.PlaceVirtualGeometryNormalMaps();
        this.CreateObjectMappings(Objects);
        this.CreateConstantBuffers();
        this.CreateForwardPlusTileBuffer(Width,Height);
        this.CreateShadowConstantsBuffer();
        this.UpdateViewportAndScissor(Width,Height);
        this.InitializeConstantsToDefaults();
    }

    private void ThrowIfDisposed(){
        if(this.Disposed){
            throw new ObjectDisposedException(nameof(StageRenderer));
        }
    }

    private byte*FrameSlot(uint FrameIndex,int PassIndex=0){
        if((uint)PassIndex>=(uint)CameraPassCount){
            throw new ArgumentOutOfRangeException(nameof(PassIndex));
        }
        uint LinearSlot=checked((FrameIndex*(uint)CameraPassCount)+(uint)PassIndex);
        return this.FrameConstantsMapped+(LinearSlot*FrameConstantsStride);
    }
}
