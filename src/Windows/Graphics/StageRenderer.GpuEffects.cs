using System.Numerics;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>GPU の粒子と煙（<see cref="StageGpuEffects"/>）と、C# で書いた効果（<see cref="StageEffects"/>）を、描画の順番の中へ組み込む。</summary>
public sealed unsafe partial class StageRenderer {
    private StageGpuEffects?GpuEffects;
    private StageEffects?Effects;
    private readonly List<StageGpuEffects.Drawn>VisibleEffects=[];
    /// <summary>描く粒子の組と煙の箱。次に渡すまで、同じ物を描き続ける。計算は番号（Serial）が変わったときだけ進む。</summary>
    internal void SetGpuEffects(ReadOnlySpan<StageParticleField>Fields,ReadOnlySpan<StageGasVolume>Volumes){
        this.ThrowIfDisposed();
        if(this.GpuEffects is null){
            if(Fields.IsEmpty&&Volumes.IsEmpty){ return; }
            this.GpuEffects=new(this.Device!,this.ShaderArtifactPath,FrameCount,Resource=>this.Retire(Resource));
        }
        this.GpuEffects.Set(Fields,Volumes);
    }
    /// <summary>C# で書いた効果の仕事。次に渡すまで、進めずに同じ物を描き続ける。</summary>
    internal void SetEffects(EffectBatch?Batch){
        this.ThrowIfDisposed();
        if(this.Effects is null){
            if(Batch is null){ return; }
            this.Effects=new(this.Device!,this.ShaderArtifactPath,FrameCount,Resource=>this.Retire(Resource));
        }
        this.Effects.Set(Batch);
    }
    private bool RecordGpuEffects(){
        this.VisibleEffects.Clear();
        if(!this.BlendingSupported){ return false; }
        var Recorded=this.RecordParticlesAndGas();
        if(this.Effects is { } Effects){ Recorded|=Effects.Record(this.CommandList,this.FrameIndex,this.VisibleEffects); }
        return Recorded;
    }
    private bool RecordParticlesAndGas(){
        if(this.GpuEffects is not{ }Effects){ return false; }
        var TowardSun=this.Lights.PlannedDirectionals.Count>0?this.Lights.PlannedDirectionals[0].DirectionTowardLight:Vector3.UnitY;
        var Barrier=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneDistanceBuffer,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
        this.CommandList->ResourceBarrier(1,&Barrier);
        var Recorded=Effects.Record(this.CommandList,this.FrameIndex,this.InvertibleViewProjection,this.CurrentCameraPosition,Vector3.Normalize(TowardSun),this.SrvHeap,this.BlendDescriptorTable);
        Barrier=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneDistanceBuffer,D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
        this.CommandList->ResourceBarrier(1,&Barrier);
        this.VisibleEffects.AddRange(Effects.Visible);
        return Recorded;
    }
    /// <summary>粒ごとに置く不透明な形を、空まで描いた絵に足す。この後に混ぜる物は、これとも前後を比べる。</summary>
    private void DrawEffectMeshes(ulong Constants,ulong LightList,D3D12_VIEWPORT View,RECT Scissor){
        if(this.Effects is not { VisibleMeshes.Count:>0 }Effects||!this.BlendingSupported){ return; }
        var Hdr=this.HdrRenderTargetHandle;
        var Depth=this.DsvHeap->GetCPUDescriptorHandleForHeapStart();
        this.CommandList->OMSetRenderTargets(2,&Hdr,TRUE,&Depth);
        this.BindMainPassState(this.ResolvePipelineState(StagePipelines.ParticleMeshes),Constants);
        if(LightList!=0){ this.CommandList->SetGraphicsRootShaderResourceView(4,LightList); }
        this.CommandList->RSSetViewports(1,&View);
        this.CommandList->RSSetScissorRects(1,&Scissor);
        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        foreach(var Mesh in Effects.VisibleMeshes){
            this.CommandList->SetGraphicsRootShaderResourceView(MotionTableRootParameter,Mesh.Data);
            this.CommandList->SetGraphicsRootShaderResourceView(VirtualGeometryVerticesRootParameter,Mesh.Shape);
            Effects.Draw(this.CommandList,in Mesh);
        }
        this.BindSceneTables();
    }
    private static StagePipelineDesc PipelineOf(in StageGpuEffects.Drawn Effect){
        if(Effect.Liquid){ return StagePipelines.Liquid; }
        if(Effect.Gas){ return StagePipelines.Gas; }
        return StagePipelines.Particles;
    }
    private void DrawEffect(in StageGpuEffects.Drawn Effect){
        this.CommandList->SetGraphicsRootShaderResourceView(InstanceTableRootParameter,Effect.Values);
        this.CommandList->SetGraphicsRootShaderResourceView(MotionTableRootParameter,Effect.Data);
        if(Effect.Args!=0){
            this.Effects!.Draw(this.CommandList,in Effect);
        }else{
            this.CommandList->DrawInstanced(Effect.VertexCount,1,0,0);
        }
        this.BindSceneTables();
    }
}
