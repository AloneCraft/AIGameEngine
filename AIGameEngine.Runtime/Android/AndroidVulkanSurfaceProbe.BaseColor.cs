#if CGE_ANDROID_VULKAN_SHADERS
using System.Runtime.InteropServices;
using AIGameEngine.Contracts;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;

namespace AIGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe {
    private static unsafe partial class Vulkan {
        private const uint BaseColorImageBinding=8,BaseColorSamplerBinding=9;
        private sealed class BaseColorImages(nint Physical,nint Device):IDisposable {
            private const int SrgbRgba8=43,MaximumImageDimension=4096;
            private readonly Dictionary<Hash256,ImageResource> Images=[];
            private readonly List<TextureUpload> Pending=[];
            internal ulong Sampler { get; private set; }

            internal ulong View(RenderTextureResource Texture){
                if(this.Images.TryGetValue(Texture.ContentHash,out var Existing)){return Existing.View;}
                if(this.Sampler==0){
                    var Info=new SamplerCreateInfo{Type=31,MagFilter=1,MinFilter=1,MaxLod=0};
                    ulong Handle=0;
                    Check(vkCreateSampler(Device,&Info,0,&Handle),"vkCreateSampler");
                    this.Sampler=Handle;
                }
                var Pixels=Texture.Pixels;
                int Width=Texture.Width,Height=Texture.Height;
                if(Math.Max(Width,Height)>MaximumImageDimension){
                    var Fit=Texture.PreparedMipChain?.Levels.FirstOrDefault(Level=>Math.Max(Level.Width,Level.Height)<=MaximumImageDimension);
                    if(Fit is { } Mip){
                        Width=Mip.Width;Height=Mip.Height;Pixels=Mip.Pixels;
                    }else{
                        while(Math.Max(Width,Height)>MaximumImageDimension){Width=Math.Max(1,Width/2);Height=Math.Max(1,Height/2);}
                        var Reduced=new byte[checked(Width*Height*4)];
                        for(int Y=0;Y<Height;Y++){
                            int SourceRow=Y*Texture.Height/Height*Texture.Width;
                            for(int X=0;X<Width;X++){
                                int SourceColumn=X*Texture.Width/Width;
                                Pixels.Slice((SourceRow+SourceColumn)*4,4).CopyTo(Reduced.AsSpan((Y*Width+X)*4,4));
                            }
                        }
                        Pixels=Reduced;
                    }
                }
                var Staging=CreateBuffer(Physical,Device,(ulong)Pixels.Length,Usage:1);
                ImageResource? Image=null;
                try{
                    Staging.Write(Pixels);
                    Image=CreateImage(Physical,Device,(uint)Width,(uint)Height,SrgbRgba8,TransferDestinationUsage|4u,ColorAspect);
                    this.Images.Add(Texture.ContentHash,Image);
                    this.Pending.Add(new(Staging,Image.Image,(uint)Width,(uint)Height));
                    return Image.View;
                }catch{
                    Image?.Dispose();
                    Staging.Dispose();
                    throw;
                }
            }

            internal void RecordUploads(nint Command){
                const uint TransferDestinationLayout=7,FragmentStage=0x80,ShaderRead=0x20;
                foreach(var Upload in this.Pending){
                    var Barrier=new ImageMemoryBarrier{
                        Type=45,NewLayout=TransferDestinationLayout,DestinationAccess=TransferWrite,
                        SourceFamily=uint.MaxValue,DestinationFamily=uint.MaxValue,Image=Upload.Image,
                        Range=new(){Aspect=ColorAspect,LevelCount=1,LayerCount=1}
                    };
                    vkCmdPipelineBarrier(Command,TopOfPipe,TransferStage,0,0,0,0,0,1,&Barrier);
                    var Copy=new BufferImageCopy{Aspect=ColorAspect,LayerCount=1,Width=Upload.Width,Height=Upload.Height,Depth=1};
                    vkCmdCopyBufferToImage(Command,Upload.Staging.Handle,Upload.Image,TransferDestinationLayout,1,&Copy);
                    Barrier.OldLayout=TransferDestinationLayout;
                    Barrier.NewLayout=ShaderReadLayout;
                    Barrier.SourceAccess=TransferWrite;
                    Barrier.DestinationAccess=ShaderRead;
                    vkCmdPipelineBarrier(Command,TransferStage,FragmentStage,0,0,0,0,0,1,&Barrier);
                }
            }

            internal void CompleteUploads(){
                foreach(var Upload in this.Pending){Upload.Staging.Dispose();}
                this.Pending.Clear();
            }

            public void Dispose(){
                this.CompleteUploads();
                foreach(var Image in this.Images.Values){Image.Dispose();}
                this.Images.Clear();
                if(this.Sampler!=0){vkDestroySampler(Device,this.Sampler,0);this.Sampler=0;}
            }
        }

        private readonly record struct TextureUpload(BufferResource Staging,ulong Image,uint Width,uint Height);

        [StructLayout(LayoutKind.Sequential)] private struct SamplerCreateInfo {
            internal uint Type; internal nint Next; internal uint Flags,MagFilter,MinFilter,MipmapMode,AddressU,AddressV,AddressW;
            internal float LodBias; internal uint EnableAnisotropy; internal float MaxAnisotropy;
            internal uint EnableCompare,CompareOp; internal float MinLod,MaxLod;
            internal uint BorderColor,UnnormalizedCoordinates;
        }
        [DllImport(Library)] private static extern int vkCreateSampler(nint Device,SamplerCreateInfo* Info,nint Allocator,ulong* Sampler);
        [DllImport(Library)] private static extern void vkDestroySampler(nint Device,ulong Sampler,nint Allocator);
        [DllImport(Library)] private static extern void vkCmdCopyBufferToImage(nint Command,ulong Source,ulong Image,uint Layout,uint Count,BufferImageCopy* Regions);
    }
}
#endif

