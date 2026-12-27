using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Backend;
using CSharpGameEngine.Rendering.Pipeline;
namespace CSharpGameEngine.Graphics.D3D12;
public sealed unsafe partial class StageRenderer:IStageRenderBackend {
    IStageShaderArtifact IStageRenderBackend.LastKnownGoodShaderArtifact=>this.LastKnownGoodShaderArtifact;
    ulong IStageRenderBackend.CompletedFence=>this.CompletedFence;
    bool IStageRenderBackend.LumenActiveLastFrame=>this.LumenActiveLastFrame;
    void IStageRenderBackend.SetCameraPreviews(ReadOnlySpan<RenderCameraPreview>Previews)=>this.SetCameraPreviews(Previews);
    void IStageRenderBackend.SetGpuEffects(ReadOnlySpan<StageParticleField>Fields,ReadOnlySpan<StageGasVolume>Volumes)=>this.SetGpuEffects(Fields,Volumes);
    void IStageRenderBackend.SetEffects(CSharpGameEngine.Effects.EffectBatch?Batch)=>this.SetEffects(Batch);
    void IStageRenderBackend.SetSceneCaptures(ReadOnlySpan<RenderSceneCapture>Captures)=>this.SetSceneCaptures(Captures);
    void IStageRenderBackend.SetScreenPanels(ReadOnlySpan<RenderScreenPanel>Panels)=>this.SetScreenPanels(Panels);
    void IStageRenderBackend.SetScreenMaterials(ReadOnlySpan<StageMaterialProgramInputs>Materials)=>this.SetScreenMaterials(Materials);
    void IStageRenderBackend.DrawCanvases(ReadOnlySpan<RenderCanvasDraw>Draws)=>this.DrawCanvases(Draws);
    void IStageRenderBackend.RunCompute(ReadOnlySpan<GpuTask>Tasks)=>this.RunCompute(Tasks);
    RenderCameraPreviewDiagnostics[]IStageRenderBackend.GetCameraPreviewDiagnostics()=>this.GetCameraPreviewDiagnostics();
}
