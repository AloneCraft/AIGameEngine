using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Backend;
using AIGameEngine.Rendering.Pipeline;
namespace AIGameEngine.Graphics.D3D12;
public sealed unsafe partial class StageRenderer:IStageRenderBackend {
    IStageShaderArtifact IStageRenderBackend.LastKnownGoodShaderArtifact=>this.LastKnownGoodShaderArtifact;
    ulong IStageRenderBackend.CompletedFence=>this.CompletedFence;
    bool IStageRenderBackend.LumenActiveLastFrame=>this.LumenActiveLastFrame;
    void IStageRenderBackend.SetCameraPreviews(ReadOnlySpan<RenderCameraPreview>Previews)=>this.SetCameraPreviews(Previews);
    void IStageRenderBackend.SetGpuEffects(ReadOnlySpan<StageParticleField>Fields,ReadOnlySpan<StageGasVolume>Volumes)=>this.SetGpuEffects(Fields,Volumes);
    void IStageRenderBackend.SetEffects(AIGameEngine.Effects.EffectBatch?Batch)=>this.SetEffects(Batch);
    void IStageRenderBackend.SetSceneCaptures(ReadOnlySpan<RenderSceneCapture>Captures)=>this.SetSceneCaptures(Captures);
    void IStageRenderBackend.SetScreenPanels(ReadOnlySpan<RenderScreenPanel>Panels)=>this.SetScreenPanels(Panels);
    void IStageRenderBackend.DrawCanvases(ReadOnlySpan<RenderCanvasDraw>Draws)=>this.DrawCanvases(Draws);
    RenderCameraPreviewDiagnostics[]IStageRenderBackend.GetCameraPreviewDiagnostics()=>this.GetCameraPreviewDiagnostics();
}
