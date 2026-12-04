#if CGE_ANDROID_VULKAN_SHADERS
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Portable;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe {
    private static unsafe partial class Vulkan {
        private sealed class VirtualAtlasState:IDisposable {
            private static readonly Extent2 AtlasExtent=new(){
                Width=VirtualShadowPageWindow.AtlasSize,Height=VirtualShadowPageWindow.AtlasSize
            };
            private readonly PortableVirtualShadowPages Pages=new();
            private readonly GraphicsPass Pass;
            private readonly ImageResource Atlas=null!;
            private readonly FramebufferResource Target=null!;
            private readonly BufferResource Parameters=null!;
            private PortableFrame? Previous;
            private Extent2 PreviousExtent;
            private float PreviousCoarseTexel;
            private bool Initialized,Planned;
            private int[] DrawSlots=[];
            private int SubmittedTiles,DetailTiles;
            private long ReportStart;
            internal ulong Uniform=>this.Parameters.Handle;
            internal ulong View=>this.Atlas.View;
            internal bool HasPendingPages=>this.Pages.HasPendingPages;
            internal static uint UniformSize=>(uint)sizeof(VirtualUniform);

            internal VirtualAtlasState(nint Physical,nint Device){
                this.Pass=CreateVirtualShadowPass(Device);
                try{
                    this.Atlas=CreateImage(Physical,Device,AtlasExtent.Width,AtlasExtent.Height,LogDepthFormat,32u|4u,DepthAspect);
                    this.Target=CreateFramebuffer(Device,this.Pass.RenderPass,AtlasExtent.Width,AtlasExtent.Height,[this.Atlas.View]);
                    this.Parameters=CreateBuffer(Physical,Device,UniformSize,16);
                }catch{
                    this.Dispose();
                    throw;
                }
            }

            internal void Prepare(PortableFrame Frame,Extent2 Extent,float Aspect,float? BiasMeters,float CoarseTexel){
                this.Planned=false;
                if(this.Initialized&&!this.Pages.HasPendingPages&&this.Previous is { } Before&&
                    this.PreviousExtent.Width==Extent.Width&&this.PreviousExtent.Height==Extent.Height&&this.PreviousCoarseTexel==CoarseTexel&&
                    ReferenceEquals(Before.Scene,Frame.Scene)&&Before.ShadowBiasMeters==Frame.ShadowBiasMeters&&Before.ShadowView==Frame.ShadowView&&
                    Before.Camera.FovYRadians==Frame.Camera.FovYRadians&&Before.Camera.NearZ==Frame.Camera.NearZ&&
                    Before.Camera.FarZ==Frame.Camera.FarZ&&Before.Draws.AsSpan().SequenceEqual(Frame.Draws)){return;}
                if(BiasMeters is { } Bias){
                    this.Pages.Prepare(Frame,checked((int)Extent.Width),checked((int)Extent.Height),Aspect,Bias,CoarseTexel);
                }else{this.Pages.Reset();}
                this.Previous=Frame;
                this.PreviousExtent=Extent;
                this.PreviousCoarseTexel=CoarseTexel;
                this.Planned=true;
                this.WriteParameters();
            }

            private void WriteParameters(){
                VirtualUniform Data=default;
                Data.Settings=new(this.Pages.Ready?this.Pages.Bias:-1,this.Pages.Ready?this.Pages.DetailBias:-1,
                    VirtualShadowPageWindow.Side,VirtualShadowPageWindow.DetailSide);
                Data.Tile=new(VirtualShadowPageWindow.SlotsPerAxis,VirtualShadowPageWindow.TileSize,
                    VirtualShadowPageWindow.PageTexels,VirtualShadowPageWindow.Gutter);
                if(this.Pages.Ready){
                    Data.WindowProjection=this.Pages.WindowProjection;
                    Data.DetailProjection=this.Pages.DetailProjection;
                    this.Pages.Slots.AsSpan().CopyTo(new Span<int>(Data.OuterSlots,VirtualShadowPageWindow.SlotCount));
                    this.Pages.DetailSlots.AsSpan().CopyTo(new Span<int>(Data.DetailSlots,VirtualShadowPageWindow.DetailSlotCount));
                }
                this.Parameters.Write(new ReadOnlySpan<byte>(&Data,sizeof(VirtualUniform)));
            }

            internal void Record(nint Command,ReadOnlySpan<LiveDraw> Draws,ReadOnlySpan<ulong> ShadowSets,
                Dictionary<object,LiveMesh> Meshes){
                if(!this.Initialized){InitializeShadowAtlas(Command,this.Atlas.Image);}
                if(!this.Planned||this.Pages.DirtyPages.IsEmpty){return;}
                PrepareShadowDrawSlots(ref this.DrawSlots,this.Previous!.Draws.Length,Draws);
                BeginDrawPass(Command,AtlasExtent,this.Pass,this.Target.Handle,null,0);
                const uint TileSize=VirtualShadowPageWindow.TileSize;
                foreach(var Page in this.Pages.DirtyPages){
                    BeginShadowTile(Command,this.Pass,Page.X,Page.Y,TileSize,Page.Projection);
                    LiveMesh? Bound=null;
                    foreach(int Source in this.Pages.DrawIndices(Page)){
                        RecordShadowCaster(Command,this.Pass,this.DrawSlots[Source],Draws,ShadowSets,Meshes,ref Bound);
                    }
                }
                vkCmdEndRenderPass(Command);
            }

            internal void Complete(){
                this.Initialized=true;
                if(this.Planned){
                    this.SubmittedTiles+=this.Pages.DirtyPages.Length;
                    foreach(var Page in this.Pages.DirtyPages){
                        int Slot=Page.Y/VirtualShadowPageWindow.TileSize*VirtualShadowPageWindow.SlotsPerAxis+
                            Page.X/VirtualShadowPageWindow.TileSize+1;
                        if(this.Pages.DetailSlots.AsSpan().Contains(Slot)){this.DetailTiles++;}
                    }
                }
                long Now=Stopwatch.GetTimestamp();
                if(this.ReportStart==0){this.ReportStart=Now;}
                if(Now-this.ReportStart<Stopwatch.Frequency){return;}
                int Window;
                if(this.Pages.Ready){
                    Window=this.Pages.Slots.Count(static Slot=>Slot>0);
                }else{
                    Window=0;
                }
                int Detail;
                if(this.Pages.Ready){
                    Detail=this.Pages.DetailSlots.Count(static Slot=>Slot>0);
                }else{
                    Detail=0;
                }
                global::Android.Util.Log.Info("AigeVulkanVirtual",
                    $"tiles={this.SubmittedTiles} detail_tiles={this.DetailTiles} resident={Window} detail_resident={Detail} atlas={AtlasExtent.Width}");
                this.SubmittedTiles=this.DetailTiles=0;
                this.ReportStart=Now;
            }

            internal void InvalidatePlan(){
                this.Pages.Reset();
                this.Previous=null;
                this.Planned=false;
            }

            public void Dispose(){
                this.Parameters?.Dispose();
                this.Target?.Dispose();
                this.Atlas?.Dispose();
                this.Pass.Dispose();
            }
        }

        private static void InitializeShadowAtlas(nint Command,ulong Image){
            var Init=new ImageMemoryBarrier{Type=45,DestinationAccess=0x20,
                OldLayout=UndefinedLayout,NewLayout=ShaderReadLayout,SourceFamily=uint.MaxValue,DestinationFamily=uint.MaxValue,
                Image=Image,Range=new(){Aspect=DepthAspect,LevelCount=1,LayerCount=1}};
            vkCmdPipelineBarrier(Command,TopOfPipe,0x80,0,0,0,0,0,1,&Init);
        }

        private static void PrepareShadowDrawSlots(ref int[] Slots,int Count,ReadOnlySpan<LiveDraw> Draws){
            if(Slots.Length<Count){Array.Resize(ref Slots,Count);}
            Slots.AsSpan(0,Count).Fill(-1);
            for(int I=0;I<Draws.Length;I++){Slots[Draws[I].Source]=I;}
        }

        private static void BeginShadowTile(nint Command,GraphicsPass Pass,int X,int Y,uint Size,Matrix4x4 Projection){
            var Rectangle=new Scissor{X=X,Y=Y,Width=Size,Height=Size};
            var Tile=new ClearRectangle{Area=Rectangle,Layers=1};
            var Clear=new ClearAttachment{Aspect=DepthAspect,Value=new(){Red=1}};
            vkCmdClearAttachments(Command,1,&Clear,1,&Tile);
            var Viewport=new Viewport{X=X,Y=Y,Width=Size,Height=Size,MaxDepth=1};
            vkCmdSetViewport(Command,0,1,&Viewport);
            vkCmdSetScissor(Command,0,1,&Rectangle);
            vkCmdPushConstants(Command,Pass.Layout,1,0,(uint)sizeof(Matrix4x4),&Projection);
        }

        private static void RecordShadowCaster(nint Command,GraphicsPass Pass,int Index,ReadOnlySpan<LiveDraw> Draws,
            ReadOnlySpan<ulong> ShadowSets,Dictionary<object,LiveMesh> Meshes,ref LiveMesh? Bound){
            if(Index<0){return;}
            var Mesh=Meshes[Draws[Index].MeshIdentity];
            if(!ReferenceEquals(Mesh,Bound)){
                ulong Vertex=Mesh.Vertex.Handle,Offset=0;
                vkCmdBindVertexBuffers(Command,0,1,&Vertex,&Offset);
                vkCmdBindIndexBuffer(Command,Mesh.Index.Handle,0,Mesh.IndexType);
                Bound=Mesh;
            }
            ulong Set=ShadowSets[Index];
            vkCmdBindDescriptorSets(Command,0,Pass.Layout,0,1,&Set,0,0);
            vkCmdDrawIndexed(Command,Mesh.Count,1,0,0,0);
        }

        [StructLayout(LayoutKind.Sequential)] private struct VirtualUniform {
            internal Matrix4x4 WindowProjection,DetailProjection;
            internal Vector4 Settings,Tile;
            internal fixed int OuterSlots[VirtualShadowPageWindow.SlotCount];
            internal fixed int DetailSlots[VirtualShadowPageWindow.DetailSlotCount];
        }
        [StructLayout(LayoutKind.Sequential)] private struct ClearAttachment {
            internal uint Aspect,ColorAttachment;
            internal ClearColor Value;
        }
        [StructLayout(LayoutKind.Sequential)] private struct ClearRectangle {
            internal Scissor Area;
            internal uint BaseLayer,Layers;
        }
        [DllImport(Library)] private static extern void vkCmdClearAttachments(nint Command,uint AttachmentCount,
            ClearAttachment* Attachments,uint RectangleCount,ClearRectangle* Rectangles);
        [DllImport(Library)] private static extern void vkCmdPushConstants(nint Command,ulong Layout,uint Stages,uint Offset,uint Size,void* Values);
    }
}
#endif
