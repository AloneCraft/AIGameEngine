using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using CSharpGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 画面全体を置き換える材質の計算（<see cref="MaterialProgramBlend.Screen"/>）。渡された順に、焦点のぼけの前か後で掛ける。
/// 1 つ掛けるたびに絵を写すので、次の材質は前の材質の結果を読む。値は、画像へ描く材質と同じ並びに置く。
/// </summary>
public sealed unsafe partial class StageRenderer {
    private readonly List<StageMaterialProgramInputs>ScreenPrograms=[];
    /// <summary>このフレームの、材質の行の始まり。<see cref="ScreenPrograms"/> と同じ並び。</summary>
    private readonly List<int>ScreenProgramRows=[];
    internal void SetScreenMaterials(ReadOnlySpan<StageMaterialProgramInputs>Materials){
        this.ThrowIfDisposed();
        foreach(var Material in Materials){
            if(Material.Program.Document.Blend!=MaterialProgramBlend.Screen){ throw new ArgumentException("A screen material needs the blend 'Screen'.",nameof(Materials)); }
            // 画像は、フレームを記録する前に作る。
            this.WriteInputs(Material,new Vector4[Material.Program.Document.RowCount]);
        }
        this.ScreenPrograms.Clear();
        this.ScreenPrograms.AddRange(Materials);
    }
    /// <summary>このフレームに掛ける材質の値を、画像へ描く材質の並びに足す。</summary>
    private void AddScreenMaterialRows(){
        this.ScreenProgramRows.Clear();
        foreach(var Material in this.ScreenPrograms){ this.ScreenProgramRows.Add(this.AddCanvasRows(Material,default,default,default)); }
    }
    private bool HasScreenMaterials(MaterialProgramScreenPlace Place){
        if(!this.BlendingSupported||this.CanvasRowsAddress==0){ return false; }
        foreach(var Material in this.ScreenPrograms){
            if(Material.Program.Document.ScreenPlace==Place){ return true; }
        }
        return false;
    }
    /// <summary><paramref name="Place"/> の材質を、順に掛ける。HDR 色と距離は描画先の状態で受け取り、同じ状態で返す。束縛は変わる。</summary>
    private void DrawScreenMaterials(MaterialProgramScreenPlace Place){
        var Barriers=stackalloc D3D12_RESOURCE_BARRIER[3];
        Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneDistanceBuffer,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        this.CommandList->ResourceBarrier(1,Barriers);
        var HdrState=D3D12_RESOURCE_STATE_RENDER_TARGET;
        this.CommandList->OMSetRenderTargets(0,null,FALSE,null);
        this.BindMainPassState(this.ResolvePipelineState(StagePipelines.Blend));
        this.CommandList->SetGraphicsRootShaderResourceView(ProgramRowsRootParameter,this.CanvasRowsAddress);
        var (View,Scissor)=(this.Viewport,this.ScissorRect);
        this.CommandList->RSSetViewports(1,&View);
        this.CommandList->RSSetScissorRects(1,&Scissor);
        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        for(var Index=0;Index<this.ScreenPrograms.Count;Index++){
            var Program=this.ScreenPrograms[Index].Program;
            if(Program.Document.ScreenPlace!=Place){ continue; }
            Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.HdrColorBuffer,HdrState,D3D12_RESOURCE_STATE_COPY_SOURCE);
            Barriers[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneColorCopy,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_COPY_DEST);
            this.CommandList->ResourceBarrier(2,Barriers);
            this.CommandList->CopyResource(this.SceneColorCopy,this.HdrColorBuffer);
            Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneColorCopy,D3D12_RESOURCE_STATE_COPY_DEST,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
            Barriers[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.HdrColorBuffer,D3D12_RESOURCE_STATE_COPY_SOURCE,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
            this.CommandList->ResourceBarrier(2,Barriers);
            HdrState=D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
            this.CommandList->SetPipelineState(this.ProgramPipeline(StagePipelines.Blend,this.NumberOf(Program)));
            this.SetDrawConstants(this.ScreenProgramRows[Index]);
            this.CommandList->DrawInstanced(3,1,0,0);
        }
        Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneDistanceBuffer,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
        Barriers[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.HdrColorBuffer,HdrState,D3D12_RESOURCE_STATE_RENDER_TARGET);
        this.CommandList->ResourceBarrier(2,Barriers);
    }
}
