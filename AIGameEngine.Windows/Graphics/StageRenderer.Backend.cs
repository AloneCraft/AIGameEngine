using AIGameEngine.Engine.Rendering;
using AIGameEngine.Engine.Rendering.Backend;
using AIGameEngine.Engine.Rendering.Pipeline;
namespace AIGameEngine.Windows.Graphics;
public sealed unsafe partial class StageRenderer:IStageRenderBackend {
    IStageShaderArtifact IStageRenderBackend.LastKnownGoodShaderArtifact=>this.LastKnownGoodShaderArtifact;
    ulong IStageRenderBackend.CompletedFence=>this.CompletedFence;
    bool IStageRenderBackend.LumenActiveLastFrame=>this.LumenActiveLastFrame;
    void IStageRenderBackend.SetCameraPreviews(ReadOnlySpan<RenderCameraPreview>Previews)=>this.SetCameraPreviews(Previews);
    RenderCameraPreviewDiagnostics[]IStageRenderBackend.GetCameraPreviewDiagnostics()=>this.GetCameraPreviewDiagnostics();
}
