using AIGameEngine.Rendering.Backend;
using static AIGameEngine.Rendering.Pipeline.StageGpuLayouts;
using AIGameEngine.Rendering.Pipeline;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Rendering;
using System.Runtime.CompilerServices;
using AIGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.DirectX.D3D_ROOT_SIGNATURE_VERSION;
using static TerraFX.Interop.DirectX.D3D12_COMMAND_LIST_TYPE;
using static TerraFX.Interop.DirectX.D3D12_COMPARISON_FUNC;
using static TerraFX.Interop.DirectX.D3D12_CULL_MODE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_RANGE_TYPE;
using static TerraFX.Interop.DirectX.D3D12_FENCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_FILTER;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INPUT_CLASSIFICATION;
using static TerraFX.Interop.DirectX.D3D12_PRIMITIVE_TOPOLOGY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_ROOT_SIGNATURE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_SHADER_VISIBILITY;
using static TerraFX.Interop.DirectX.D3D12_SRV_DIMENSION;
using static TerraFX.Interop.DirectX.D3D12_STATIC_BORDER_COLOR;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_ADDRESS_MODE;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_COPY_TYPE;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.DirectX.DXGI;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.DirectX.DXGI_SWAP_EFFECT;
using static TerraFX.Interop.Windows.Windows;

namespace AIGameEngine.Graphics.D3D12;

public sealed unsafe partial class StageRenderer{
    public void SetOverlay(
        ReadOnlySpan<RenderOverlayVertex>Triangles,
        ReadOnlySpan<RenderOverlayVertex>Lines){
        this.ThrowIfDisposed();
        int TotalCount=checked(Triangles.Length+Lines.Length);
        if(TotalCount>MaxOverlayVertices){
            throw new ArgumentOutOfRangeException(
                nameof(Triangles),$"Overlay exceeds {MaxOverlayVertices} vertices.");
        }
        if(Triangles.Length%3!=0){
            throw new ArgumentException(
                "Overlay triangle vertices must form complete triangles.",
                nameof(Triangles));
        }
        if(Lines.Length%2!=0){
            throw new ArgumentException(
                "Overlay line vertices must form complete lines.",nameof(Lines));
        }
        int Stride=Unsafe.SizeOf<OverlayVertexGpu>();
        byte*Destination=this.OverlayVertexMapped+
            ((nuint)this.FrameIndex*(nuint)OverlayFrameVertexCapacity*(nuint)Stride);
        int OutputIndex=0;
        foreach(RenderOverlayVertex Vertex in Triangles){
            WriteOverlayVertex(Destination,Stride,OutputIndex++,Vertex);
        }
        foreach(RenderOverlayVertex Vertex in Lines){
            WriteOverlayVertex(Destination,Stride,OutputIndex++,Vertex);
        }
        this.OverlayTriangleVertexCount=Triangles.Length;
        this.OverlayLineVertexCount=Lines.Length;
    }

    internal void SetCameraPreviews(ReadOnlySpan<RenderCameraPreview>Previews){
        this.ThrowIfDisposed();
        if(Previews.Length>RenderCameraPreview.MaximumCount){
            throw new ArgumentOutOfRangeException(
                nameof(Previews),
                $"At most {RenderCameraPreview.MaximumCount} camera previews are supported.");
        }
        for(int Index=0;Index<Previews.Length;Index++){
            RenderCameraPreview Preview=Previews[Index];
            ValidateCameraPreview(Preview,Index,this.ObjectCount);
            this.RequestedCameraPreviews[Index]=Preview;
        }
        Array.Clear(
            this.RequestedCameraPreviews,Previews.Length,
            this.RequestedCameraPreviews.Length-Previews.Length);
        this.RequestedCameraPreviewCount=Previews.Length;
        this.RebuildEffectiveCameraPreviews();
    }

    internal RenderCameraPreviewDiagnostics[]GetCameraPreviewDiagnostics(){
        this.ThrowIfDisposed();
        this.RefreshCameraPreviewDiagnostics();
        RenderCameraPreviewDiagnostics[]Result=
            new RenderCameraPreviewDiagnostics[this.CameraPreviewCount];
        Array.Copy(this.CameraPreviewDiagnostics,Result,this.CameraPreviewCount);
        return Result;
    }

    private static void ValidateCameraPreview(
        in RenderCameraPreview Preview,int PreviewIndex,int ObjectCount){
        if(!IsFiniteMatrix(Preview.ViewProjection)){
            throw new ArgumentException(
                $"Camera preview {PreviewIndex} view-projection must be finite.",
                nameof(Preview));
        }
        if(!IsFinite(Preview.CameraPosition)){
            throw new ArgumentException(
                $"Camera preview {PreviewIndex} position must be finite.",
                nameof(Preview));
        }
        if(Preview.ExcludedObjectIndex<-1
            ||Preview.ExcludedObjectIndex>=ObjectCount){
            throw new ArgumentOutOfRangeException(
                nameof(Preview),
                $"Camera preview {PreviewIndex} excluded object is outside the roster.");
        }
        if(!Preview.Depth.IsValid
            ||RadialDepthProjection.IsPerspective(Preview.ViewProjection)!=(Preview.Depth.Encoding!=RenderDepthEncoding.OrthographicLogarithmic)
            ||Preview.Depth.Encoding==RenderDepthEncoding.OrthographicLogarithmic&&Preview.Depth!=RenderViewDepth.ForOrthographic(Preview.ViewProjection)
            ||Preview.Depth.Encoding==RenderDepthEncoding.Logarithmic&&Preview.Depth.Packet1.W!=0f){
            throw new ArgumentException(
                $"Camera preview {PreviewIndex} needs validated depth matching its projection.",
                nameof(Preview));
        }
    }

    private static bool IsFiniteMatrix(in Matrix4x4 Value)=>
        float.IsFinite(Value.M11)&&float.IsFinite(Value.M12)
        &&float.IsFinite(Value.M13)&&float.IsFinite(Value.M14)
        &&float.IsFinite(Value.M21)&&float.IsFinite(Value.M22)
        &&float.IsFinite(Value.M23)&&float.IsFinite(Value.M24)
        &&float.IsFinite(Value.M31)&&float.IsFinite(Value.M32)
        &&float.IsFinite(Value.M33)&&float.IsFinite(Value.M34)
        &&float.IsFinite(Value.M41)&&float.IsFinite(Value.M42)
        &&float.IsFinite(Value.M43)&&float.IsFinite(Value.M44);

    private void RebuildEffectiveCameraPreviews(){
        int Count=0;
        for(int Index=0;Index<this.RequestedCameraPreviewCount;Index++){
            RenderCameraPreview Preview=this.RequestedCameraPreviews[Index];
            if(Preview.Width<=0||Preview.Height<=0){continue;}
            int Left=ClampToSurface(Preview.X,this.Width);
            int Top=ClampToSurface(Preview.Y,this.Height);
            int Right=ClampToSurface((long)Preview.X+Preview.Width,this.Width);
            int Bottom=ClampToSurface((long)Preview.Y+Preview.Height,this.Height);
            if(Right<=Left||Bottom<=Top){continue;}
            this.EffectiveCameraPreviews[Count++]=Preview with{
                X=Left,Y=Top,Width=Right-Left,Height=Bottom-Top,
            };
        }
        Array.Clear(
            this.EffectiveCameraPreviews,Count,
            this.EffectiveCameraPreviews.Length-Count);
        this.CameraPreviewCount=Count;
        this.CameraPreviewDiagnosticsDirty=true;
    }

    private static int ClampToSurface(long Value,int Maximum)=>
        (int)Math.Min(Math.Max(Value,0L),Maximum);

    private void RefreshCameraPreviewDiagnostics(){
        if(!this.CameraPreviewDiagnosticsDirty){return;}
        for(int PreviewIndex=0;PreviewIndex<this.CameraPreviewCount;PreviewIndex++){
            RenderCameraPreview Preview=this.EffectiveCameraPreviews[PreviewIndex];
            int Candidates=0;
            for(int ObjectIndex=0;ObjectIndex<this.ObjectCount;ObjectIndex++){
                if(!this.ObjectActive[ObjectIndex]){continue;}
                Vector3 Position=Vector3.Transform(
                    Vector3.Zero,this.ObjectTransforms[ObjectIndex]);
                Vector4 Clip=Vector4.Transform(
                    new Vector4(Position,1f),Preview.ViewProjection);
                if(Clip.W>1e-5f&&MathF.Abs(Clip.X)<=Clip.W
                    &&MathF.Abs(Clip.Y)<=Clip.W&&Clip.Z>=0f&&Clip.Z<=Clip.W){
                    Candidates++;
                }
            }
            int DrawCalls=this.ActiveObjectCount-
                (Preview.ExcludedObjectIndex>=0&&this.ObjectActive[Preview.ExcludedObjectIndex]?1:0);
            this.CameraPreviewDiagnostics[PreviewIndex]=
                new RenderCameraPreviewDiagnostics(
                    this.ActiveObjectCount,Candidates,DrawCalls,
                    ComputeMatrixHash(Preview.ViewProjection));
        }
        Array.Clear(
            this.CameraPreviewDiagnostics,this.CameraPreviewCount,
            this.CameraPreviewDiagnostics.Length-this.CameraPreviewCount);
        this.CameraPreviewDiagnosticsDirty=false;
    }

    private static uint ComputeMatrixHash(in Matrix4x4 Value){
        unchecked {
            uint Hash=2166136261;
            Hash=(Hash^(uint)Value.M11.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M12.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M13.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M14.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M21.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M22.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M23.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M24.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M31.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M32.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M33.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M34.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M41.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M42.GetHashCode())*16777619;
            Hash=(Hash^(uint)Value.M43.GetHashCode())*16777619;
            return(Hash^(uint)Value.M44.GetHashCode())*16777619;
        }
    }

    private static void WriteOverlayVertex(
        byte*Destination,int Stride,int Index,RenderOverlayVertex Vertex){
        if(!IsFinite(Vertex.Position)
            ||!float.IsFinite(Vertex.Color.X)
            ||!float.IsFinite(Vertex.Color.Y)
            ||!float.IsFinite(Vertex.Color.Z)
            ||!float.IsFinite(Vertex.Color.W)
            ||Vertex.Color.W<0f||Vertex.Color.W>1f){
            throw new ArgumentException(
                "Overlay vertices require finite positions/colors and alpha between zero and one.",
                nameof(Vertex));
        }
        OverlayVertexGpu Packed=new(){
            Position=Vertex.Position,
            Color=Vertex.Color,
        };
        Unsafe.CopyBlock(
            Destination+(Index*Stride),&Packed,(uint)Stride);
    }

    private void RenderOverlay(){
        int TotalCount=
            this.OverlayTriangleVertexCount+this.OverlayLineVertexCount;
        int MarkerCount=this.PrepareObserverMarkers();
        if(TotalCount==0&&MarkerCount==0){return;}
        int Stride=Unsafe.SizeOf<OverlayVertexGpu>();
        ulong FrameOffset=checked(
            (ulong)this.FrameIndex*(ulong)OverlayFrameVertexCapacity*(ulong)Stride);
        ulong BaseAddress=this.OverlayVertexBuffer->GetGPUVirtualAddress()+FrameOffset;
        this.CommandList->SetGraphicsRootSignature(this.RootSignature);
        this.CommandList->SetGraphicsRootConstantBufferView(
            0,this.GetFrameConstantsAddress(this.FrameIndex));
        // 線や印は 1 コマの絵なので、重ねるためにずらした分を戻して描く。
        this.SetOutputViewport(this.ViewShift);
        if(this.OverlayTriangleVertexCount>0){
            D3D12_VERTEX_BUFFER_VIEW View=new(){
                BufferLocation=BaseAddress,
                SizeInBytes=checked(
                    (uint)(this.OverlayTriangleVertexCount*Stride)),
                StrideInBytes=(uint)Stride,
            };
            this.CommandList->SetPipelineState(
                this.OverlayTrianglePipelineState);
            this.CommandList->IASetPrimitiveTopology(
                D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
            this.CommandList->IASetVertexBuffers(0,1,&View);
            this.CommandList->DrawInstanced(
                (uint)this.OverlayTriangleVertexCount,1,0,0);
        }
        if(this.OverlayLineVertexCount>0){
            D3D12_VERTEX_BUFFER_VIEW View=new(){
                BufferLocation=BaseAddress+
                    (ulong)(this.OverlayTriangleVertexCount*Stride),
                SizeInBytes=checked(
                    (uint)(this.OverlayLineVertexCount*Stride)),
                StrideInBytes=(uint)Stride,
            };
            this.CommandList->SetPipelineState(this.OverlayLinePipelineState);
            this.CommandList->IASetPrimitiveTopology(
                D3D_PRIMITIVE_TOPOLOGY_LINELIST);
            this.CommandList->IASetVertexBuffers(0,1,&View);
            this.CommandList->DrawInstanced(
                (uint)this.OverlayLineVertexCount,1,0,0);
        }
        if(MarkerCount>0){
            // 各マーカーは、観測者ビューの定数（観測者のビュー投影）を使って、その観測者プレビュー内に描画する。
            this.CommandList->SetPipelineState(this.OverlayLinePipelineState);
            this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_LINELIST);
            for(int PreviewIndex=0;PreviewIndex<this.CameraPreviewCount;PreviewIndex++){
                RenderCameraPreview Preview=this.EffectiveCameraPreviews[PreviewIndex];
                if(!this.IsMarkedObserver(Preview)){continue;}
                D3D12_VERTEX_BUFFER_VIEW View=new(){
                    BufferLocation=BaseAddress+(ulong)((MaxOverlayVertices+PreviewIndex*ObserverMarkerVertexCount)*Stride),
                    SizeInBytes=(uint)(ObserverMarkerVertexCount*Stride),
                    StrideInBytes=(uint)Stride,
                };
                RECT Rect=new(){left=Preview.X,top=Preview.Y,right=Preview.X+Preview.Width,bottom=Preview.Y+Preview.Height};
                D3D12_VIEWPORT Viewport=new(){TopLeftX=Preview.X,TopLeftY=Preview.Y,Width=Preview.Width,Height=Preview.Height,MinDepth=0f,MaxDepth=1f};
                this.CommandList->SetGraphicsRootConstantBufferView(0,this.GetFrameConstantsAddress(this.FrameIndex,PreviewIndex+1));
                this.CommandList->RSSetViewports(1,&Viewport);
                this.CommandList->RSSetScissorRects(1,&Rect);
                this.CommandList->IASetVertexBuffers(0,1,&View);
                this.CommandList->DrawInstanced(ObserverMarkerVertexCount,1,0,0);
            }
        }
    }

    private bool IsMarkedObserver(in RenderCameraPreview Preview)=>
        Preview.Depth.Encoding==RenderDepthEncoding.Observer&&Preview.MarkRadialCenter&&this.HasCameraBasis;

    /// <summary>
    /// マーカー対象の各観測者プレビューについて、メインカメラの視錐台をオーバーレイスロットへ書き込む。
    /// 頂点は圧縮ワールド中心を頂点とし、半径の5 %の長さで、観測者相対座標を使う。書き込んだマーカー数を返す。
    /// </summary>
    private int PrepareObserverMarkers(){
        int Count=0;
        int Stride=Unsafe.SizeOf<OverlayVertexGpu>();
        byte*Destination=this.OverlayVertexMapped+((nuint)this.FrameIndex*(nuint)OverlayFrameVertexCapacity*(nuint)Stride);
        Vector4 Color=new(1f,0.85f,0.1f,1f);
        Span<Vector3>Corners=stackalloc Vector3[4];
        for(int PreviewIndex=0;PreviewIndex<this.CameraPreviewCount;PreviewIndex++){
            RenderCameraPreview Preview=this.EffectiveCameraPreviews[PreviewIndex];
            if(!this.IsMarkedObserver(Preview)){continue;}
            float Length=0.05f*Preview.Depth.Projection.ObservedWorldRadius;
            Vector3 Apex=new Vector3(Preview.Depth.Packet1.X,Preview.Depth.Packet1.Y,Preview.Depth.Packet1.Z)-Preview.CameraPosition;
            Vector3 HalfUp=this.CurrentCameraUp*(Length*this.CurrentCameraTanHalfFovY);
            Vector3 HalfRight=this.CurrentCameraRight*(Length*this.CurrentCameraTanHalfFovY*this.CurrentCameraAspectRatio);
            Vector3 BaseCenter=Apex+this.CurrentCameraForward*Length;
            Corners[0]=BaseCenter-HalfRight-HalfUp;
            Corners[1]=BaseCenter+HalfRight-HalfUp;
            Corners[2]=BaseCenter+HalfRight+HalfUp;
            Corners[3]=BaseCenter-HalfRight+HalfUp;
            int Output=MaxOverlayVertices+PreviewIndex*ObserverMarkerVertexCount;
            for(int Corner=0;Corner<4;Corner++){
                WriteOverlayVertex(Destination,Stride,Output++,new RenderOverlayVertex(Apex,Color));
                WriteOverlayVertex(Destination,Stride,Output++,new RenderOverlayVertex(Corners[Corner],Color));
                WriteOverlayVertex(Destination,Stride,Output++,new RenderOverlayVertex(Corners[Corner],Color));
                WriteOverlayVertex(Destination,Stride,Output++,new RenderOverlayVertex(Corners[(Corner+1)%4],Color));
            }
            Count++;
        }
        return Count;
    }

    private void PrepareCameraPreviewConstants(uint FrameIndex){
        this.RefreshCameraPreviewDiagnostics();
        byte*Source=this.FrameSlot(FrameIndex);
        for(int PreviewIndex=0;PreviewIndex<this.CameraPreviewCount;PreviewIndex++){
            RenderCameraPreview Preview=this.EffectiveCameraPreviews[PreviewIndex];
            byte*Destination=this.FrameSlot(FrameIndex,PreviewIndex+1);
            Unsafe.CopyBlock(Destination,Source,FrameConstantsSize);
            Matrix4x4 ViewProjection=Preview.ViewProjection;
            Unsafe.CopyBlock(
                Destination+FrameViewProjectionOffset,&ViewProjection,
                (uint)sizeof(Matrix4x4));
            Vector4 CameraPosition=new(Preview.CameraPosition,0f);
            Unsafe.CopyBlock(
                Destination+FrameCameraPositionOffset,&CameraPosition,
                (uint)sizeof(Vector4));
            // Forward+のタイル一覧は主カメラ向けに作成済み。プレビューのパスではその一覧を維持する。
            // Directional／アンビエントライトはそのまま使うが、カメラ依存のアクティブ集合を古いままサンプリングしないよう、ローカルライトは無効にする。
            //（次の行コメントと結合して読む）。
            int*LightCounts=(int*)(Destination+FrameLightCountsOffset);
            LightCounts[0]=0;
            // スクリーン空間オクルージョンとLumen出力は、主カメラのピクセルに対応する。
            ((float*)(Destination+FrameAmbientOcclusionOffset))[0]=0f;
            *(Vector4*)(Destination+FrameLumenParamsOffset)=Vector4.Zero;
            var Depth=Preview.Depth;
            var DepthEncoding0=Depth.Packet0;
            var DepthEncoding1=Depth.Packet1;
            Unsafe.CopyBlock(Destination+FrameDepthEncoding0Offset,&DepthEncoding0,(uint)sizeof(Vector4));
            Unsafe.CopyBlock(Destination+FrameDepthEncoding1Offset,&DepthEncoding1,(uint)sizeof(Vector4));
        }
    }

    /// <summary>
    /// 見える物体を描く。今の PSO は <paramref name="Desc"/> のものであること。塊を選んだ物体は、<paramref name="Desc"/> に仮想ジオメトリの版があれば、
    /// 普通の物体の後でその版の間接描画で描く（M0130）。
    /// </summary>
    /// <param name="CountForTesting">主パスでは、間接描画で描いた物体の数を試験用に残す。</param>
    /// <param name="Proxy">主ビューと関係の無い視点（光のプローブの撮影）では、仮想ジオメトリのメッシュを代理メッシュ（根の段の塊）で描く。</param>
    private void DrawObjects(int ExcludedObjectIndex,in StagePipelineDesc Desc,bool CountForTesting=false,bool Proxy=false,VirtualGeometryList List=VirtualGeometryList.Selected,float FartherThan=0f){
        var VariantAvailable=this.VirtualGeometryPipelineFor(Desc)!=null;
        var SurfacePipeline=this.SurfacePipelineFor(Desc);
        for(int ObjectIndex=0;ObjectIndex<this.ObjectCount;ObjectIndex++){
            if(ObjectIndex==ExcludedObjectIndex||!this.ObjectActive[ObjectIndex]||this.ObjectHiddenFromView[ObjectIndex]){continue;}
            if(FartherThan>0f&&!this.ReachesBeyond(ObjectIndex,FartherThan)){continue;}
            if(this.SurfaceOf(ObjectIndex) is{}Surface){
                // 特別な表面は後でまとめて描く。混ぜる表面は、主な描画の後の別のパスで描く。
                if(!Surface.BlendsWithScene){this.SpecialSurfaceObjects.Add(ObjectIndex);}
                continue;
            }
            if(Proxy){
                if(this.DrawVirtualGeometryProxy(ObjectIndex,Desc,VirtualGeometryVerticesRootParameter,StageDrawFlags.None)){continue;}
            }else if(this.SkipsNormalDraw(ObjectIndex,VariantAvailable)){continue;}
            int MeshIndex=this.ObjectMeshIndices[ObjectIndex];
            this.SetDrawConstants(ObjectIndex);
            fixed(D3D12_VERTEX_BUFFER_VIEW*PVertexBufferView=
                &this.VertexBufferViews[MeshIndex])
            fixed(D3D12_INDEX_BUFFER_VIEW*PIndexBufferView=
                &this.IndexBufferViews[MeshIndex]){
                this.CommandList->IASetVertexBuffers(0,1,PVertexBufferView);
                this.CommandList->IASetIndexBuffer(PIndexBufferView);
                this.CommandList->DrawIndexedInstanced(
                    this.IndexCounts[MeshIndex],1,0,0,0);
            }
        }
        this.DrawSpecialSurfaces(SurfacePipeline,Desc);
        if(Proxy){return;}
        var Drawn=this.DrawSelectedVirtualGeometry(Desc,VirtualGeometryVerticesRootParameter,ExcludedObjectIndex<0?null:Index=>Index!=ExcludedObjectIndex,List:List);
        if(CountForTesting){this.VirtualGeometryObjectsDrawnLastFrameForTesting=Drawn;}
    }

    private void RenderCameraPreviews(
        D3D12_CPU_DESCRIPTOR_HANDLE HdrRtvHandle,
        D3D12_CPU_DESCRIPTOR_HANDLE DsvHandle){
        if(this.CameraPreviewCount==0){return;}
        var Wireframe=this.PresentationMode==RenderPresentationMode.Wireframe;
        Vector4 ClearColor=this.BackgroundClearVector;
        for(int PreviewIndex=0;PreviewIndex<this.CameraPreviewCount;PreviewIndex++){
            RenderCameraPreview Preview=this.EffectiveCameraPreviews[PreviewIndex];
            var PipelineDesc=Preview.Depth.Encoding==RenderDepthEncoding.Observer
                ?Wireframe?StagePipelines.ObserverWireframe:StagePipelines.Observer
                :Wireframe?StagePipelines.CameraPreviewWireframe:StagePipelines.CameraPreview;
            ID3D12PipelineState*Pipeline=this.ResolvePipelineState(PipelineDesc);
            RECT Rect=new(){
                left=Preview.X,top=Preview.Y,
                right=Preview.X+Preview.Width,bottom=Preview.Y+Preview.Height,
            };
            D3D12_VIEWPORT Viewport=new(){
                TopLeftX=Preview.X,TopLeftY=Preview.Y,
                Width=Preview.Width,Height=Preview.Height,
                MinDepth=0f,MaxDepth=1f,
            };
            this.CommandList->ClearRenderTargetView(
                HdrRtvHandle,(float*)&ClearColor,1,&Rect);
            this.CommandList->ClearDepthStencilView(
                DsvHandle,D3D12_CLEAR_FLAGS.D3D12_CLEAR_FLAG_DEPTH,
                1f,0,1,&Rect);
            this.CommandList->SetPipelineState(Pipeline);
            this.CommandList->SetGraphicsRootConstantBufferView(
                0,this.GetFrameConstantsAddress(
                    this.FrameIndex,PreviewIndex+1));
            this.CommandList->RSSetViewports(1,&Viewport);
            this.CommandList->RSSetScissorRects(1,&Rect);
            this.DrawObjects(Preview.ExcludedObjectIndex,PipelineDesc);
        }
    }
}
