#if CGE_ANDROID_VULKAN_SHADERS
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Engine.Rendering.Pipeline;
using AIGameEngine.Runtime.Portable;

namespace AIGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe {
    private static unsafe partial class Vulkan {
        private sealed class LocalAtlasState:IDisposable {
            private static readonly Extent2 Extent=new(){
                Width=PortableLocalShadowPages.AtlasSize,Height=PortableLocalShadowPages.AtlasSize
            };
            private readonly PortableLocalShadowPages Pages=new();
            private readonly int Occlusion;
            private readonly GraphicsPass Pass;
            private readonly ImageResource Atlas=null!;
            private readonly FramebufferResource Target=null!;
            private readonly BufferResource Parameters=null!;
            private int[] DrawSlots=[];
            private int DrawCount,SubmittedTiles,LightCount,PointLights,SpotLights;
            private long ReportStart;
            private bool Initialized,Planned;
            internal const uint BufferSize=PortableLocalShadowPages.DataVectors*16;
            internal ulong Buffer=>this.Parameters.Handle;
            internal ulong View=>this.Atlas.View;
            internal bool HasCasters=>this.PointLights!=0||this.SpotLights!=0;

            internal LocalAtlasState(nint Physical,nint Device,int Occlusion){
                if(Occlusion is >=0 and <=3){
                    this.Occlusion=Occlusion;
                }else{
                    this.Occlusion=3;
                }
                this.Pass=CreateVirtualShadowPass(Device);
                try{
                    this.Atlas=CreateImage(Physical,Device,Extent.Width,Extent.Height,LogDepthFormat,32u|4u,DepthAspect);
                    this.Target=CreateFramebuffer(Device,this.Pass.RenderPass,Extent.Width,Extent.Height,[this.Atlas.View]);
                    this.Parameters=CreateBuffer(Physical,Device,BufferSize,32);
                }catch{
                    this.Dispose();
                    throw;
                }
            }

            internal void Prepare(PortableFrame Frame){
                this.DrawCount=Frame.Draws.Length;
                this.LightCount=Frame.LocalLights.Length;
                if(this.Occlusion!=3&&Frame.LocalShadowAllocations.Length>0){
                    Frame=Frame with {LocalShadowAllocations=this.Occlusion switch {
                        0=>[],
                        1=>Array.FindAll(Frame.LocalShadowAllocations,static Light=>Light.Kind==StageLocalLightType.Point),
                        _=>Array.FindAll(Frame.LocalShadowAllocations,static Light=>Light.Kind==StageLocalLightType.Spot)
                    }};
                }
                this.PointLights=0;
                this.SpotLights=0;
                foreach(var Light in Frame.LocalShadowAllocations){
                    if(Light.Kind==StageLocalLightType.Point){this.PointLights++;}
                    else{this.SpotLights++;}
                }
                int Revision=this.Pages.Revision;
                this.Pages.Update(Frame);
                this.Planned=Revision!=this.Pages.Revision;
                if(this.Initialized&&!this.Planned){return;}
                ReadOnlySpan<byte> Packet=this.Pages.Packet;
                if(Packet.IsEmpty){
                    Span<byte> Header=stackalloc byte[16];
                    Header.Clear();
                    this.Parameters.Write(Header);
                }else{
                    int DataBytes=checked((int)MemoryMarshal.Read<float>(Packet)*sizeof(float));
                    this.Parameters.Write(Packet.Slice(sizeof(float),DataBytes));
                }
            }

            internal void Record(nint Command,ReadOnlySpan<LiveDraw> Draws,ReadOnlySpan<ulong> ShadowSets,
                Dictionary<object,LiveMesh> Meshes){
                if(!this.Initialized){InitializeShadowAtlas(Command,this.Atlas.Image);}
                if(!this.Planned||this.Pages.Packet.Length==0){return;}
                var Packed=MemoryMarshal.Cast<byte,float>(this.Pages.Packet.AsSpan());
                int Start=1+(int)Packed[0];
                if(Start==Packed.Length){return;}
                PrepareShadowDrawSlots(ref this.DrawSlots,this.DrawCount,Draws);
                BeginDrawPass(Command,Extent,this.Pass,this.Target.Handle,null,0);
                while(Start<Packed.Length){
                    var Projection=MemoryMarshal.Read<Matrix4x4>(MemoryMarshal.AsBytes(Packed.Slice(Start,16)));
                    int X=(int)Packed[Start+16],Y=(int)Packed[Start+17],Count=(int)Packed[Start+18];
                    BeginShadowTile(Command,this.Pass,X,Y,LocalShadowPages.PhysicalSize,Projection);
                    LiveMesh? Bound=null;
                    foreach(float Source in Packed.Slice(Start+19,Count)){
                        RecordShadowCaster(Command,this.Pass,this.DrawSlots[(int)Source],Draws,ShadowSets,Meshes,ref Bound);
                    }
                    Start+=19+Count;
                    this.SubmittedTiles++;
                }
                vkCmdEndRenderPass(Command);
            }

            internal void Complete(){
                this.Initialized=true;
                if(this.LightCount==0&&this.SubmittedTiles==0){return;}
                long Now=Stopwatch.GetTimestamp();
                if(this.ReportStart==0){this.ReportStart=Now;}
                if(Now-this.ReportStart<Stopwatch.Frequency){return;}
                global::Android.Util.Log.Info("AigeVulkanLocal",
                    $"lights={this.LightCount} tiles={this.SubmittedTiles} atlas={Extent.Width} point={this.PointLights} spot={this.SpotLights}");
                this.ReportStart=Now;
                this.SubmittedTiles=0;
            }

            internal void InvalidatePlan()=>this.Pages.InvalidateAtlas();

            public void Dispose(){
                this.Parameters?.Dispose();
                this.Target?.Dispose();
                this.Atlas?.Dispose();
                this.Pass.Dispose();
            }
        }
    }
}
#endif
