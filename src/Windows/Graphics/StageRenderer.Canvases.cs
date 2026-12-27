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
/// 材質の計算で画像へ描く（<see cref="RenderCanvasDraw"/>）。主な描画の直前に、渡された順に描く。前に描いた画像は、次の描画の材質から読める。
/// 値の並び（t30）は、描画ごとに「置き方の行、材質の行」を続けた、このフレームだけの物を使う。
/// </summary>
public sealed unsafe partial class StageRenderer {
    private const DXGI_FORMAT CanvasFormat=DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT;
    /// <summary>描く 1 件。<paramref name="First"/> は、<see cref="CanvasRows"/> の中の材質の行の始まり。塗るだけなら 0。</summary>
    private readonly record struct PendingCanvas(RenderCanvasDraw Draw,nint Texture,int Program,int First);
    private readonly List<PendingCanvas>PendingCanvases=[];
    private Vector4[]CanvasRows=new Vector4[256];
    private int CanvasRowCount=MaterialProgramDocument.SharedRows;
    private ID3D12Resource*CanvasRowsBuffer;
    private byte*CanvasRowsMapped;
    private int CanvasRowsCapacity;
    /// <summary>このフレームに写した値の並び。写していなければ 0。</summary>
    private ulong CanvasRowsAddress;
    /// <summary>画像へ写す画素の、このフレームの置き場。大きさはフレーム 1 つ分。</summary>
    private ID3D12Resource*CanvasPixelsBuffer;
    private byte*CanvasPixelsMapped;
    private ulong CanvasPixelsCapacity;
    internal void DrawCanvases(ReadOnlySpan<RenderCanvasDraw>Draws){
        this.ThrowIfDisposed();
        foreach(var Draw in Draws){
            ArgumentNullException.ThrowIfNull(Draw);
            // 画像は、フレームを記録する前に作る。
            var Texture=(nint)this.GetOrCreateMaterialTexture(Draw.Target,RenderTextureColorSpace.Linear);
            if(Draw.Material is not{ }Material){
                this.PendingCanvases.Add(new(Draw,Texture,0,0));
                continue;
            }
            var First=this.AddCanvasRows(Material,new(Draw.Origin,1f/Draw.Target.Width,1f/Draw.Target.Height),new(Draw.Right,Draw.Down.X,Draw.Down.Y),new(Draw.Uv,Draw.UvSize.X,Draw.UvSize.Y));
            this.PendingCanvases.Add(new(Draw,Texture,this.NumberOf(Material.Program),First));
        }
    }
    /// <summary>四角形 1 つ分の行を足して、材質の行の始まりを返す。</summary>
    /// <param name="Place">左上（描く先の幅と高さを 1 とする）と、1 画素の大きさ。</param>
    /// <param name="Axes">上の辺と左の辺。</param>
    /// <param name="Uv">左上の貼り位置と、右下までの差。</param>
    private int AddCanvasRows(StageMaterialProgramInputs Material,Vector4 Place,Vector4 Axes,Vector4 Uv){
        var First=this.CanvasRowCount+MaterialProgramDocument.CanvasRows;
        this.CanvasRowCount=First+Material.Program.Document.RowCount;
        if(this.CanvasRowCount>this.CanvasRows.Length){ Array.Resize(ref this.CanvasRows,Math.Max(this.CanvasRowCount,this.CanvasRows.Length*2)); }
        (this.CanvasRows[First-3],this.CanvasRows[First-2],this.CanvasRows[First-1])=(Place,Axes,Uv);
        this.WriteInputs(Material,this.CanvasRows.AsSpan(First,Material.Program.Document.RowCount));
        return First;
    }
    private void RecordCanvases(){
        this.CanvasRowsAddress=0;
        this.AddScreenMaterialRows();
        if(this.CanvasRowCount==MaterialProgramDocument.SharedRows&&this.PendingCanvases.Count==0){ return; }
        var Rows=this.UploadCanvasRows();
        this.CanvasRowsAddress=Rows;
        this.UploadCanvasPixels();
        var PixelsOffset=(ulong)this.FrameIndex*this.CanvasPixelsCapacity;
        for(var Index=0;Index<this.PendingCanvases.Count;){
            if(this.PendingCanvases[Index].Draw.Pixels is not null){
                this.CopyCanvasPixels(this.PendingCanvases[Index],ref PixelsOffset);
                Index++;
                continue;
            }
            var Texture=(ID3D12Resource*)this.PendingCanvases[Index].Texture;
            var Barrier=D3D12_RESOURCE_BARRIER.InitTransition(Texture,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
            this.CommandList->ResourceBarrier(1,&Barrier);
            this.BindCanvas(this.PendingCanvases[Index].Draw.Target,Texture,Rows,out var Target);
            // 同じ画像へ続けて描く間は、切り替えない。
            for(;Index<this.PendingCanvases.Count&&this.PendingCanvases[Index].Texture==(nint)Texture&&this.PendingCanvases[Index].Draw.Pixels is null;Index++){ this.RecordCanvas(this.PendingCanvases[Index],Target); }
            Barrier=D3D12_RESOURCE_BARRIER.InitTransition(Texture,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
            this.CommandList->ResourceBarrier(1,&Barrier);
        }
        this.PendingCanvases.Clear();
        this.CanvasRowCount=MaterialProgramDocument.SharedRows;
    }
    /// <summary>写す画素の、1 行の長さと、1 枚の始まりの揃え（D3D12 の決まり）。</summary>
    private const ulong PixelRowAlignment=256,PixelAlignment=512;
    private static ulong PixelRowBytes(RenderTextureResource Canvas)=>((ulong)Canvas.Width*8+PixelRowAlignment-1)/PixelRowAlignment*PixelRowAlignment;
    private static ulong PixelBytes(RenderTextureResource Canvas)=>(PixelRowBytes(Canvas)*(ulong)Canvas.Height+PixelAlignment-1)/PixelAlignment*PixelAlignment;
    /// <summary>画像へ写す画素を、このフレームの置き場へ、頼まれた順に並べる。</summary>
    private void UploadCanvasPixels(){
        var Total=0UL;
        foreach(var Pending in this.PendingCanvases){
            if(Pending.Draw.Pixels is not null){ Total+=PixelBytes(Pending.Draw.Target); }
        }
        if(Total==0){ return; }
        if(this.CanvasPixelsCapacity<Total){
            this.RetireCanvasPixels();
            this.CanvasPixelsCapacity=Total;
            this.CreateUploadBuffer(checked((uint)(Total*FrameCount)),out this.CanvasPixelsBuffer,out this.CanvasPixelsMapped,"creating the canvas pixels");
        }
        var Offset=(ulong)this.FrameIndex*this.CanvasPixelsCapacity;
        foreach(var Pending in this.PendingCanvases){
            if(Pending.Draw.Pixels is not{ }Pixels){ continue; }
            var (Width,Stride)=(Pending.Draw.Target.Width*4,PixelRowBytes(Pending.Draw.Target));
            for(var Row=0;Row<Pending.Draw.Target.Height;Row++){ Pixels.AsSpan(Row*Width,Width).CopyTo(new Span<Half>(this.CanvasPixelsMapped+Offset+(ulong)Row*Stride,Width)); }
            Offset+=PixelBytes(Pending.Draw.Target);
        }
    }
    private void CopyCanvasPixels(in PendingCanvas Pending,ref ulong Offset){
        var Canvas=Pending.Draw.Target;
        var Texture=(ID3D12Resource*)Pending.Texture;
        var Barrier=D3D12_RESOURCE_BARRIER.InitTransition(Texture,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_COPY_DEST);
        this.CommandList->ResourceBarrier(1,&Barrier);
        D3D12_PLACED_SUBRESOURCE_FOOTPRINT Footprint=new(){ Offset=Offset,Footprint=new(){ Format=CanvasFormat,Width=(uint)Canvas.Width,Height=(uint)Canvas.Height,Depth=1,RowPitch=(uint)PixelRowBytes(Canvas) } };
        D3D12_TEXTURE_COPY_LOCATION Source=new(this.CanvasPixelsBuffer,&Footprint);
        D3D12_TEXTURE_COPY_LOCATION Destination=new(Texture,0);
        this.CommandList->CopyTextureRegion(&Destination,0,0,0,&Source,null);
        Barrier=D3D12_RESOURCE_BARRIER.InitTransition(Texture,D3D12_RESOURCE_STATE_COPY_DEST,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        this.CommandList->ResourceBarrier(1,&Barrier);
        Offset+=PixelBytes(Canvas);
    }
    private void RetireCanvasPixels(){
        if(this.CanvasPixelsBuffer==null){ return; }
        this.CanvasPixelsBuffer->Unmap(0,null);
        this.Retire(this.CanvasPixelsBuffer);
        this.CanvasPixelsBuffer=null;
        this.CanvasPixelsMapped=null;
    }
    private void BindCanvas(RenderTextureResource Canvas,ID3D12Resource*Texture,ulong Rows,out D3D12_CPU_DESCRIPTOR_HANDLE Target){
        Target=new(this.RtvHeap->GetCPUDescriptorHandleForHeapStart(),FrameCount+2,this.RtvDescriptorSize);
        D3D12_RENDER_TARGET_VIEW_DESC Desc=new(){ Format=CanvasFormat,ViewDimension=D3D12_RTV_DIMENSION.D3D12_RTV_DIMENSION_TEXTURE2D };
        this.Device!.Device->CreateRenderTargetView(Texture,&Desc,Target);
        this.BindCanvasTarget(Target,Canvas.Width,Canvas.Height,Rows);
    }
    private void BindCanvasTarget(D3D12_CPU_DESCRIPTOR_HANDLE Target,int Width,int Height,ulong Rows){
        this.CommandList->OMSetRenderTargets(1,&Target,FALSE,null);
        this.BindMainPassState(this.PipelineState);
        this.CommandList->SetGraphicsRootShaderResourceView(ProgramRowsRootParameter,Rows);
        D3D12_VIEWPORT Viewport=new(){ Width=Width,Height=Height,MaxDepth=1f };
        RECT Area=new(){ right=Width,bottom=Height };
        this.CommandList->RSSetViewports(1,&Viewport);
        this.CommandList->RSSetScissorRects(1,&Area);
        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    }
    private void RecordCanvas(in PendingCanvas Pending,D3D12_CPU_DESCRIPTOR_HANDLE Target){
        if(Pending.Draw.Clear is{ }Clear){ this.CommandList->ClearRenderTargetView(Target,(float*)&Clear,0,null); }
        if(Pending.Draw.Material is not{ }Material){ return; }
        this.CommandList->SetPipelineState(this.ProgramPipeline(StagePipelines.Canvas(Pending.Program,Material.Program.Document.Blend)));
        this.SetDrawConstants(Pending.First);
        this.CommandList->DrawInstanced(6,1,0,0);
    }
    /// <summary>値の並びを、このフレームの置き場へ写して、その場所を返す。先頭は、全部の材質で共通の行。</summary>
    private ulong UploadCanvasRows(){
        if(this.CanvasRowsCapacity<this.CanvasRows.Length){
            this.RetireCanvasRows();
            this.CanvasRowsCapacity=this.CanvasRows.Length;
            this.CreateUploadBuffer(checked((uint)(sizeof(Vector4)*this.CanvasRowsCapacity*FrameCount)),out this.CanvasRowsBuffer,out this.CanvasRowsMapped,"creating the canvas rows");
        }
        this.ProgramRows.AsSpan(0,MaterialProgramDocument.SharedRows).CopyTo(this.CanvasRows);
        var Offset=(ulong)this.FrameIndex*(ulong)this.CanvasRowsCapacity*(ulong)sizeof(Vector4);
        this.CanvasRows.AsSpan(0,this.CanvasRowCount).CopyTo(new Span<Vector4>(this.CanvasRowsMapped+Offset,this.CanvasRowsCapacity));
        return this.CanvasRowsBuffer->GetGPUVirtualAddress()+Offset;
    }
    private void RetireCanvasRows(){
        if(this.CanvasRowsBuffer==null){ return; }
        this.CanvasRowsBuffer->Unmap(0,null);
        this.Retire(this.CanvasRowsBuffer);
        this.CanvasRowsBuffer=null;
        this.CanvasRowsMapped=null;
    }
    private void ReleaseCanvasResources(){
        this.PendingCanvases.Clear();
        this.CanvasRowCount=MaterialProgramDocument.SharedRows;
        if(this.CanvasPixelsBuffer!=null){
            this.CanvasPixelsBuffer->Unmap(0,null);
            _=this.CanvasPixelsBuffer->Release();
            this.CanvasPixelsBuffer=null;
            this.CanvasPixelsMapped=null;
            this.CanvasPixelsCapacity=0;
        }
        if(this.CanvasRowsBuffer==null){ return; }
        this.CanvasRowsBuffer->Unmap(0,null);
        _=this.CanvasRowsBuffer->Release();
        this.CanvasRowsBuffer=null;
        this.CanvasRowsMapped=null;
        this.CanvasRowsCapacity=0;
    }
}
