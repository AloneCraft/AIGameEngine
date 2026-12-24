using System.Numerics;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Rendering;
using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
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
    internal void SetEffects(ReadOnlySpan<EffectWork>Works){
        this.ThrowIfDisposed();
        if(this.Effects is null){
            if(Works.IsEmpty){ return; }
            this.Effects=new(this.Device!,this.ShaderArtifactPath,FrameCount,Resource=>this.Retire(Resource));
        }
        this.Effects.Set(Works);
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
