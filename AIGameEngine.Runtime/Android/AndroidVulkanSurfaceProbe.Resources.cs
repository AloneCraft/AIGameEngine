#if CGE_ANDROID_VULKAN_SHADERS
using System.Runtime.InteropServices;

namespace CSharpGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe {
    private static unsafe partial class Vulkan {
        private const uint DeviceLocalMemory=0x1,HostVisibleCoherentMemory=0x6;
        private const uint LazyOrProtectedMemory=0x30;
        private const int MaxMemoryTypes=32,MaxMemoryHeaps=16;
        private const uint Image2D=1;

        private static BufferResource CreateBuffer(nint Physical,nint Device,ulong Size,uint Usage){
            ArgumentOutOfRangeException.ThrowIfZero(Size);
            var Info=new BufferCreateInfo{Type=12,Size=Size,Usage=Usage};
            ulong Buffer=0,Memory=0;
            try{
                Check(vkCreateBuffer(Device,&Info,0,&Buffer),"vkCreateBuffer");
                vkGetBufferMemoryRequirements(Device,Buffer,out var Requirements);
                Memory=AllocateMemory(Physical,Device,Requirements,HostVisibleCoherentMemory);
                Check(vkBindBufferMemory(Device,Buffer,Memory,0),"vkBindBufferMemory");
                return new(Device,Buffer,Memory,Size);
            }catch{
                if(Buffer!=0){vkDestroyBuffer(Device,Buffer,0);}
                if(Memory!=0){vkFreeMemory(Device,Memory,0);}
                throw;
            }
        }

        private static ImageResource CreateImage(nint Physical,nint Device,uint Width,uint Height,int Format,uint Usage,uint Aspect){
            ArgumentOutOfRangeException.ThrowIfZero(Width);
            ArgumentOutOfRangeException.ThrowIfZero(Height);
            var Info=new ImageCreateInfo{
                Type=14,Dimension=Image2D,Format=Format,Extent=new(){Width=Width,Height=Height,Depth=1},
                MipLevels=1,Layers=1,Samples=1,Usage=Usage
            };
            ulong Image=0,Memory=0;
            ImageViewResource? View=null;
            try{
                Check(vkCreateImage(Device,&Info,0,&Image),"vkCreateImage");
                vkGetImageMemoryRequirements(Device,Image,out var Requirements);
                Memory=AllocateMemory(Physical,Device,Requirements,DeviceLocalMemory);
                Check(vkBindImageMemory(Device,Image,Memory,0),"vkBindImageMemory");
                View=CreateImageView(Device,Image,Format,Aspect);
                return new(Device,Image,Memory,View);
            }catch{
                View?.Dispose();
                if(Image!=0){vkDestroyImage(Device,Image,0);}
                if(Memory!=0){vkFreeMemory(Device,Memory,0);}
                throw;
            }
        }

        private static ImageViewResource CreateImageView(nint Device,ulong Image,int Format,uint Aspect){
            var Info=new ImageViewCreateInfo{
                Type=15,Image=Image,Dimension=Image2D,Format=Format,
                Range=new(){Aspect=Aspect,LevelCount=1,LayerCount=1}
            };
            ulong View=0;
            Check(vkCreateImageView(Device,&Info,0,&View),"vkCreateImageView");
            return new(Device,View);
        }

        private static FramebufferResource CreateFramebuffer(nint Device,ulong RenderPass,uint Width,uint Height,ReadOnlySpan<ulong> Views){
            fixed(ulong* Attachments=Views){
                var Info=new FramebufferCreateInfo{
                    Type=37,RenderPass=RenderPass,Count=(uint)Views.Length,Attachments=Attachments,
                    Width=Width,Height=Height,Layers=1
                };
                ulong Framebuffer=0;
                Check(vkCreateFramebuffer(Device,&Info,0,&Framebuffer),"vkCreateFramebuffer");
                return new(Device,Framebuffer);
            }
        }

        private static ulong AllocateMemory(nint Physical,nint Device,MemoryRequirements Requirements,uint RequiredFlags){
            vkGetPhysicalDeviceMemoryProperties(Physical,out var Properties);
            for(uint Index=0;Index<Properties.TypeCount;Index++){
                if((Requirements.TypeBits&(1u<<(int)Index))==0){continue;}
                uint Flags=Properties.Types[Index*2];
                if((Flags&RequiredFlags)!=RequiredFlags||(Flags&LazyOrProtectedMemory)!=0){continue;}
                var Info=new MemoryAllocateInfo{Type=5,Size=Requirements.Size,TypeIndex=Index};
                ulong Memory=0;
                Check(vkAllocateMemory(Device,&Info,0,&Memory),"vkAllocateMemory");
                return Memory;
            }
            throw new InvalidOperationException($"No compatible Vulkan memory type for flags 0x{RequiredFlags:x}.");
        }

        private sealed class BufferResource(nint Device,ulong Buffer,ulong Memory,ulong Size):IDisposable {
            internal ulong Handle{get;private set;}=Buffer;

            internal void Write(ReadOnlySpan<byte> Bytes){
                ObjectDisposedException.ThrowIf(Handle==0,this);
                if(Bytes.IsEmpty){return;}
                void* Address=Map(Bytes.Length);
                try{
                    Bytes.CopyTo(new Span<byte>(Address,Bytes.Length));
                }finally{
                    vkUnmapMemory(Device,Memory);
                }
            }

            internal byte[] Read(int Count){
                ObjectDisposedException.ThrowIf(Handle==0,this);
                ArgumentOutOfRangeException.ThrowIfNegative(Count);
                if(Count==0){return [];}
                void* Address=Map(Count);
                try{
                    return new ReadOnlySpan<byte>(Address,Count).ToArray();
                }finally{
                    vkUnmapMemory(Device,Memory);
                }
            }

            private void* Map(int Count){
                if((ulong)Count>Size){throw new ArgumentOutOfRangeException(nameof(Count));}
                void* Address=null;
                Check(vkMapMemory(Device,Memory,0,(ulong)Count,0,&Address),"vkMapMemory");
                return Address;
            }

            public void Dispose(){
                if(Handle==0){return;}
                vkDestroyBuffer(Device,Handle,0);
                vkFreeMemory(Device,Memory,0);
                Handle=0;
            }
        }

        private sealed class ImageResource(nint Device,ulong Handle,ulong Memory,ImageViewResource ViewResource):IDisposable {
            internal ulong Image{get;private set;}=Handle;
            internal ulong View=>ViewResource.Handle;

            public void Dispose(){
                if(Image==0){return;}
                ViewResource.Dispose();
                vkDestroyImage(Device,Image,0);
                vkFreeMemory(Device,Memory,0);
                Image=0;
            }
        }

        private sealed class ImageViewResource(nint Device,ulong View):IDisposable {
            internal ulong Handle{get;private set;}=View;

            public void Dispose(){
                if(Handle==0){return;}
                vkDestroyImageView(Device,Handle,0);
                Handle=0;
            }
        }

        private sealed class FramebufferResource(nint Device,ulong Framebuffer):IDisposable {
            internal ulong Handle{get;private set;}=Framebuffer;

            public void Dispose(){
                if(Handle==0){return;}
                vkDestroyFramebuffer(Device,Handle,0);
                Handle=0;
            }
        }

        [StructLayout(LayoutKind.Sequential)] private struct PhysicalMemoryProperties {
            internal uint TypeCount;
            // VkMemoryType は propertyFlags と heapIndex の二つの uint32_t。
            internal fixed uint Types[MaxMemoryTypes*2];
            internal uint HeapCount;
            // VkMemoryHeap はサイズ、フラグ、64 ビット境界までのパディングを持つ。
            internal fixed ulong Heaps[MaxMemoryHeaps*2];
        }
        [StructLayout(LayoutKind.Sequential)] private struct MemoryRequirements {
            internal ulong Size,Alignment; internal uint TypeBits;
        }
        [StructLayout(LayoutKind.Sequential)] private struct MemoryAllocateInfo {
            internal uint Type; internal nint Next; internal ulong Size; internal uint TypeIndex;
        }
        [StructLayout(LayoutKind.Sequential)] private struct BufferCreateInfo {
            internal uint Type; internal nint Next; internal uint Flags; internal ulong Size;
            internal uint Usage,Sharing,QueueCount; internal nint QueueIndices;
        }
        [StructLayout(LayoutKind.Sequential)] private struct ResourceExtent3D {
            internal uint Width,Height,Depth;
        }
        [StructLayout(LayoutKind.Sequential)] private struct ImageCreateInfo {
            internal uint Type; internal nint Next; internal uint Flags,Dimension; internal int Format; internal ResourceExtent3D Extent;
            internal uint MipLevels,Layers,Samples,Tiling,Usage,Sharing,QueueCount;
            internal nint QueueIndices; internal uint InitialLayout;
        }
        [StructLayout(LayoutKind.Sequential)] private struct ImageViewCreateInfo {
            internal uint Type; internal nint Next; internal uint Flags; internal ulong Image;
            internal uint Dimension; internal int Format; internal uint Red,Green,Blue,Alpha;
            internal ImageRange Range;
        }
        [StructLayout(LayoutKind.Sequential)] private struct FramebufferCreateInfo {
            internal uint Type; internal nint Next; internal uint Flags; internal ulong RenderPass; internal uint Count;
            internal ulong* Attachments; internal uint Width,Height,Layers;
        }

        [DllImport(Library)] private static extern void vkGetPhysicalDeviceMemoryProperties(nint Physical,out PhysicalMemoryProperties Properties);
        [DllImport(Library)] private static extern int vkAllocateMemory(nint Device,MemoryAllocateInfo* Info,nint Allocator,ulong* Memory);
        [DllImport(Library)] private static extern void vkFreeMemory(nint Device,ulong Memory,nint Allocator);
        [DllImport(Library)] private static extern int vkMapMemory(nint Device,ulong Memory,ulong Offset,ulong Size,uint Flags,void** Address);
        [DllImport(Library)] private static extern void vkUnmapMemory(nint Device,ulong Memory);
        [DllImport(Library)] private static extern int vkCreateBuffer(nint Device,BufferCreateInfo* Info,nint Allocator,ulong* Buffer);
        [DllImport(Library)] private static extern void vkDestroyBuffer(nint Device,ulong Buffer,nint Allocator);
        [DllImport(Library)] private static extern void vkGetBufferMemoryRequirements(nint Device,ulong Buffer,out MemoryRequirements Requirements);
        [DllImport(Library)] private static extern int vkBindBufferMemory(nint Device,ulong Buffer,ulong Memory,ulong Offset);
        [DllImport(Library)] private static extern int vkCreateImage(nint Device,ImageCreateInfo* Info,nint Allocator,ulong* Image);
        [DllImport(Library)] private static extern void vkDestroyImage(nint Device,ulong Image,nint Allocator);
        [DllImport(Library)] private static extern void vkGetImageMemoryRequirements(nint Device,ulong Image,out MemoryRequirements Requirements);
        [DllImport(Library)] private static extern int vkBindImageMemory(nint Device,ulong Image,ulong Memory,ulong Offset);
        [DllImport(Library)] private static extern int vkCreateImageView(nint Device,ImageViewCreateInfo* Info,nint Allocator,ulong* View);
        [DllImport(Library)] private static extern void vkDestroyImageView(nint Device,ulong View,nint Allocator);
        [DllImport(Library)] private static extern int vkCreateFramebuffer(nint Device,FramebufferCreateInfo* Info,nint Allocator,ulong* Framebuffer);
        [DllImport(Library)] private static extern void vkDestroyFramebuffer(nint Device,ulong Framebuffer,nint Allocator);
    }
}
#endif
