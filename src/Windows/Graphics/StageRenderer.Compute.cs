using System.Numerics;
using System.Runtime.CompilerServices;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using static CSharpGameEngine.Rendering.Pipeline.StageGpuLayouts;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>ゲームが渡した GPU の仕事（<see cref="StageCompute"/>）を、画像へ描く仕事の前に行う。</summary>
public sealed unsafe partial class StageRenderer {
    private StageCompute?Compute;
    internal void RunCompute(ReadOnlySpan<GpuTask>Tasks){
        this.ThrowIfDisposed();
        // 画像は、フレームを記録する前に作る。
        foreach(var Task in Tasks){
            if(Task is GpuPicture Picture){ _=this.PictureOf(Picture.Target); }
        }
        this.Compute??=new(this.Device!,FrameCount,Resource=>this.Retire(Resource));
        this.Compute.Add(Tasks);
    }
    private nint PictureOf(RenderTextureResource Target)=>(nint)this.GetOrCreateMaterialTexture(Target,RenderTextureColorSpace.Linear);
    private void RecordCompute(){
        if(this.Compute is not{ HasWork:true }Compute){ return; }
        foreach(var Size in Compute.SurfaceSizes.ToArray()){ this.RecordSurfaceValues(Size); }
        Compute.Record(this.CommandList,this.FrameIndex,this.PictureOf,this.SurfaceValueTargets);
    }
    private const int SurfaceValuesPass=CameraPassCount-1;
    private readonly Dictionary<(int Width,int Height),StageSurfaceValues>SurfaceValueTargets=[];
    /// <summary>主カメラから見える不透明な面の、材質の値を描く。</summary>
    private void RecordSurfaceValues((int Width,int Height) Size){
        if(!this.SurfaceValueTargets.TryGetValue(Size,out var Values)){ this.SurfaceValueTargets.Add(Size,Values=new(this.Device!,Size.Width,Size.Height)); }
        var Constants=this.FrameSlot(this.FrameIndex,SurfaceValuesPass);
        Unsafe.CopyBlock(Constants,this.FrameSlot(this.FrameIndex),FrameConstantsSize);
        *(Vector4*)(Constants+FrameViewportSizeOffset)=new Vector4(Size.Width,Size.Height,1f/Size.Width,1f/Size.Height);
        Values.Begin(this.CommandList);
        this.BindMainPassState(this.ResolvePipelineState(StagePipelines.Values),this.GetFrameConstantsAddress(this.FrameIndex,SurfaceValuesPass));
        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        this.DrawObjects(-1,StagePipelines.Values,Proxy:true);
        Values.End(this.CommandList);
    }
    private void ReleaseSurfaceValues(){
        foreach(var Values in this.SurfaceValueTargets.Values){ Values.Release(); }
        this.SurfaceValueTargets.Clear();
    }
}
