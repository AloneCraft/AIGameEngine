using System.Numerics;
using System.Runtime.CompilerServices;
using AIGameEngine.Engine.Rendering.Pipeline;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

namespace AIGameEngine.Windows.Graphics;

public sealed unsafe partial class StageRenderer {
    private readonly List<ShadowAtlasTile> LocalShadowPagePool=[];
    private readonly List<(ShadowAtlasTile Tile,Matrix4x4 Projection,int ConstantsSlot)> LocalShadowPageDraws=[];

    private void BeginLocalShadowPages(uint Frame){
        this.LocalShadowPageDraws.Clear();
        this.LocalShadowPagePool.Clear();
        foreach(var Light in this.Lights.ShadowAllocations){
            if(Light.Kind is not (StageLocalLightType.Point or StageLocalLightType.Spot)){continue;}
            for(var Face=0;Face<Light.Allocation.TileCount;Face++){
                this.LocalShadowPagePool.Add(Light.Allocation.GetTile(Face));
            }
        }
        if(this.LocalShadowPagePool.Count==0){return;}
        this.CollectShadowMapObjects();
        var PageRecords=this.SpotShadowProjectionFrameSlot(Frame)+MaxSpotShadowProjections*SpotShadowProjectionStride;
        new Span<byte>(PageRecords,LocalShadowPageCapacity*(int)SpotShadowProjectionStride).Clear();
    }

    private Vector4 PlanLocalShadowPages(uint Frame,Matrix4x4 Projection,int VirtualFace){
        var TableStart=MaxSpotShadowProjections+VirtualFace*LocalShadowPages.Count;
        for(var Page=0;Page<LocalShadowPages.Count;Page++){
            var View=LocalShadowPages.ProjectionForPage(Projection,Page);
            if(!this.HasLocalShadowCaster(View)){continue;}
            var Slot=this.LocalShadowPageDraws.Count;
            var Tile=LocalShadowPages.PhysicalTile(this.LocalShadowPagePool[Slot/LocalShadowPages.Count],Slot%LocalShadowPages.Count);
            var ConstantsSlot=ShadowAtlasProjectionConstantSlotCount-LocalShadowPageCapacity+Slot;
            var InverseAtlas=1f/PhysicalShadowAtlasPlan.AtlasSizePixels;
            var Rect=new Vector4(LocalShadowPages.Interior*InverseAtlas,LocalShadowPages.Interior*InverseAtlas,
                (Tile.X+LocalShadowPages.Gutter)*InverseAtlas,(Tile.Y+LocalShadowPages.Gutter)*InverseAtlas);
            var Record=this.SpotShadowProjectionFrameSlot(Frame)+(TableStart+Page)*SpotShadowProjectionStride;
            *(Vector4*)(Record+64)=Rect;
            Unsafe.CopyBlock(this.ShadowConstantsSlot(Frame,ConstantsSlot),&View,(uint)sizeof(Matrix4x4));
            this.LocalShadowPageDraws.Add((Tile,View,ConstantsSlot));
        }
        return new(-1f,LocalShadowPages.Side,TableStart,0);
    }

    private bool HasLocalShadowCaster(Matrix4x4 Projection){
        foreach(var Object in this.ShadowMapObjects){
            if(Object.CastsShadow&&IntersectsProjection(Object,Projection)){return true;}
        }
        return false;
    }

    private void RenderLocalShadowPages(D3D12_CPU_DESCRIPTOR_HANDLE Dsv){
        var VirtualGeometry=this.VirtualGeometryPipelineFor(StagePipelines.Shadow)!=null;
        foreach(var (Tile,Projection,Slot) in this.LocalShadowPageDraws){
            RECT Scissor=new(){left=Tile.X,top=Tile.Y,right=Tile.X+Tile.Width,bottom=Tile.Y+Tile.Height};
            D3D12_VIEWPORT Viewport=new(){TopLeftX=Tile.X,TopLeftY=Tile.Y,Width=Tile.Width,Height=Tile.Height,MaxDepth=1f};
            this.CommandList->ClearDepthStencilView(Dsv,D3D12_CLEAR_FLAGS.D3D12_CLEAR_FLAG_DEPTH,1f,0,1,&Scissor);
            this.CommandList->RSSetViewports(1,&Viewport);
            this.CommandList->RSSetScissorRects(1,&Scissor);
            this.CommandList->SetGraphicsRootConstantBufferView(0,this.GetShadowConstantsAddress(this.FrameIndex,Slot));
            this.DrawShadowCasters(Projection,this.ShadowMapObjects,VirtualGeometry);
        }
    }
}
