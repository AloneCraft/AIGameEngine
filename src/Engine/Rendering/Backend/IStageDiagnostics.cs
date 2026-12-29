using AIGameEngine.Rendering.Pipeline;

namespace AIGameEngine.Rendering.Backend;

/// <summary>
/// Stage 描画バックエンドの観測・診断・統計インターフェース。
/// 描画コマンド発行や資源管理から独立して、デバッグメッセージ・シェーダー診断・フレーム統計を取得する。
/// </summary>
public interface IStageDiagnostics {
    string AdapterDescription { get; }
    bool IsWarp { get; }
    bool DebugLayerEnabled { get; }
    bool GpuBasedValidationEnabled { get; }
    IReadOnlyList<RenderDeviceMessage>DebugMessages { get; }
    int ErrorOrWorseMessageCount { get; }
    bool ShaderArtifactLoaded { get; }
    string ShaderSemanticHash { get; }
    IReadOnlyList<string>ShaderArtifactDiagnostics { get; }
    uint FramesRendered { get; }
    ulong CompletedFence { get; }
    int ResidentMaterialTextureCount { get; }
    int ResidentScreenTextureCount { get; }
    PixelReadbackResult?LastCapturedFrame { get; }
    int FreeMaterialSlots { get; }
    int ActiveObjectCount { get; }
    int DistanceFieldMeshCount { get; }
    int DistanceFieldObjectCount { get; }
    VirtualShadowStatistics VirtualShadowStatistics { get; }
    DirectionalShadowSettings DirectionalShadows { get; }
    float CascadedShadowGpuMilliseconds { get; }
    float VirtualShadowGpuMilliseconds { get; }
    bool LumenActiveLastFrame { get; }
    IStageShaderArtifact LastKnownGoodShaderArtifact { get; }
    RenderCameraPreviewDiagnostics[]GetCameraPreviewDiagnostics();
}
