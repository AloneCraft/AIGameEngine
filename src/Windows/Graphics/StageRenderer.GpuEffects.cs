using System.Numerics;
using CSharpGameEngine.Rendering;
using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>GPU の粒子と煙（<see cref="StageGpuEffects"/>）を、描画の順番の中へ組み込む。</summary>
public sealed unsafe partial class StageRenderer {
    private StageGpuEffects?GpuEffects;
    private List<StageGpuEffects.Drawn>VisibleEffects=>this.GpuEffects?.Visible??NoEffects;
    private static readonly List<StageGpuEffects.Drawn>NoEffects=[];
    /// <summary>描く粒子の組と煙の箱。次に渡すまで、同じ物を描き続ける。計算は番号（Serial）が変わったときだけ進む。</summary>
    internal void SetGpuEffects(ReadOnlySpan<StageParticleField>Fields,ReadOnlySpan<StageGasVolume>Volumes){
        this.ThrowIfDisposed();
        if(this.GpuEffects is null){
            if(Fields.IsEmpty&&Volumes.IsEmpty){ return; }
            this.GpuEffects=new(this.Device!,this.ShaderArtifactPath,FrameCount,Resource=>this.Retire(Resource));
        }
        this.GpuEffects.Set(Fields,Volumes);
    }
    private bool RecordGpuEffects(){
        if(this.GpuEffects is not{ }Effects||!this.BlendingSupported){ return false; }
        var TowardSun=this.Lights.PlannedDirectionals.Count>0?this.Lights.PlannedDirectionals[0].DirectionTowardLight:Vector3.UnitY;
        var Barrier=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneDistanceBuffer,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
        this.CommandList->ResourceBarrier(1,&Barrier);
        var Recorded=Effects.Record(this.CommandList,this.FrameIndex,this.InvertibleViewProjection,this.CurrentCameraPosition,Vector3.Normalize(TowardSun),this.SrvHeap,this.BlendDescriptorTable);
        Barrier=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneDistanceBuffer,D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
        this.CommandList->ResourceBarrier(1,&Barrier);
        return Recorded;
    }
    private void DrawEffect(in StageGpuEffects.Drawn Effect){
        this.CommandList->SetGraphicsRootShaderResourceView(InstanceTableRootParameter,Effect.Values);
        this.CommandList->SetGraphicsRootShaderResourceView(MotionTableRootParameter,Effect.Data);
        this.CommandList->DrawInstanced(Effect.VertexCount,1,0,0);
        this.BindSceneTables();
    }
}
