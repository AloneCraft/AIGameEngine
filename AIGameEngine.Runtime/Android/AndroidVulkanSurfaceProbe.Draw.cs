#if CGE_ANDROID_VULKAN_SHADERS
using System.Runtime.InteropServices;
using AIGameEngine.Runtime.Portable;
using AIGameEngine.Runtime.Windows;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;

namespace AIGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe {
    private static unsafe partial class Vulkan {
        private const uint TransferSourceLayout=6,ColorAspect=1,DepthAspect=2;
        private const uint UniformAlignment=256; // Vulkan 1.0 の必須上限。実際のアライメントはこの約数になる。
        private static int UniformStride=>(sizeof(SceneUniform)+(int)UniformAlignment-1)&~((int)UniformAlignment-1);

        private static uint PresentScene(nint Physical,nint Device,uint Family,int Format,Extent2 Size,
            ulong Swapchain,ReadOnlySpan<ulong> Images,PortableFrame Frame){
            var Data=CreateFrameDrawData(Frame,Size.Width,Size.Height);
            if(Data.Draws.Length==0){throw new InvalidOperationException("The game frame has no indexed Vulkan draws.");}
            using var Scene=CreatePass(Device,HdrFormat,true);
            if(Frame.AtmosphereRadiance.HasValue){PrepareSky(Device,Scene);}
            using var Display=CreatePass(Device,Format,false);
            using var Hdr=CreateImage(Physical,Device,Size.Width,Size.Height,HdrFormat,ColorAttachmentUsage|4u|1u,ColorAspect);
            using var Depth=CreateImage(Physical,Device,Size.Width,Size.Height,LogDepthFormat,32u|1u,DepthAspect);
            using var Target=CreateFramebuffer(Device,Scene.RenderPass,Size.Width,Size.Height,[Hdr.View,Depth.View]);
            var Vertices=MemoryMarshal.AsBytes(Data.Vertices.AsSpan());
            var Indices=MemoryMarshal.AsBytes(Data.Indices.AsSpan());
            var Uvs=MemoryMarshal.AsBytes(Data.Uvs.AsSpan());
            using var UvBuffer=CreateBuffer(Physical,Device,(ulong)Uvs.Length,128);
            UvBuffer.Write(Uvs);
            using var VertexBuffer=CreateBuffer(Physical,Device,(ulong)Vertices.Length,128);
            using var IndexBuffer=CreateBuffer(Physical,Device,(ulong)Indices.Length,64);
            VertexBuffer.Write(Vertices);
            IndexBuffer.Write(Indices);

            var UniformBytes=new byte[checked(Data.Uniforms.Length*UniformStride)];
            int UniformSize=sizeof(SceneUniform);
            for(int I=0;I<Data.Uniforms.Length;I++){
                MemoryMarshal.Write(UniformBytes.AsSpan(I*UniformStride,UniformSize),in Data.Uniforms[I]);
            }
            using var UniformBuffer=CreateBuffer(Physical,Device,(ulong)UniformBytes.Length,16);
            UniformBuffer.Write(UniformBytes);
            using var BaseColors=new BaseColorImages(Physical,Device);
            using var Descriptors=CreateDrawDescriptors(Device,Scene.Resources,Display.Resources,UniformBuffer.Handle,
                (uint)UniformSize,Data.Draws.Length,Hdr.View);
            for(int I=0;I<Data.Draws.Length;I++){
                ulong View=BaseColors.View(Data.BaseColors[I]?.Texture??RenderMaterialDefaults.White);
                Descriptors.BindBaseColor(I,View,BaseColors.Sampler);
            }
            int Pixels=checked((int)(Size.Width*Size.Height));
            int HdrBytes=checked(Pixels*8),DepthBytes=checked(Pixels*2);
            using var HdrReadback=CreateBuffer(Physical,Device,(ulong)HdrBytes,2);
            using var DepthReadback=CreateBuffer(Physical,Device,(ulong)DepthBytes,2);
            var Windows=new (ImageViewResource View,FramebufferResource Target)[Images.Length];
            try{
                for(int I=0;I<Images.Length;I++){
                    Windows[I].View=CreateImageView(Device,Images[I],Format,ColorAspect);
                    Windows[I].Target=CreateFramebuffer(Device,Display.RenderPass,Size.Width,Size.Height,[Windows[I].View.Handle]);
                }
                uint Index=PresentImage(Device,Family,Swapchain,Images,(Command,ImageIndex,_)=>{
                    BaseColors.RecordUploads(Command);
                    RecordDraws(Command,Size,Scene,Target.Handle,Display,Windows[ImageIndex].Target.Handle,
                        VertexBuffer.Handle,UvBuffer.Handle,IndexBuffer.Handle,Data.Draws,Descriptors.Sets,SceneBackground(Frame));
                    RecordReadback(Command,Size,Hdr.Image,Depth.Image,HdrReadback.Handle,DepthReadback.Handle);
                });
                ReportReadback(Data,HdrReadback.Read(HdrBytes),DepthReadback.Read(DepthBytes));
                return Index;
            }finally{
                foreach(var Window in Windows){Window.Target?.Dispose();Window.View?.Dispose();}
            }
        }

        private static void RecordDraws(nint Command,Extent2 Size,GraphicsPass Scene,ulong SceneTarget,
            GraphicsPass Display,ulong DisplayTarget,ulong Vertices,ulong Uvs,ulong Indices,DrawRange[] Draws,ulong[] Descriptors,
            ClearColor Background){
            ClearColor* Clear=stackalloc ClearColor[2]{Background,new(){Red=1}};
            BeginDrawPass(Command,Size,Scene,SceneTarget,Clear,2);
            ulong Offset=0;
            vkCmdBindVertexBuffers(Command,0,1,&Vertices,&Offset);
            vkCmdBindVertexBuffers(Command,1,1,&Uvs,&Offset);
            vkCmdBindIndexBuffer(Command,Indices,0,1);
            for(int I=0;I<Draws.Length;I++){
                ulong Set=Descriptors[I];
                var Draw=Draws[I];
                vkCmdBindDescriptorSets(Command,0,Scene.Layout,0,1,&Set,0,0);
                vkCmdDrawIndexed(Command,Draw.IndexCount,1,Draw.FirstIndex,Draw.BaseVertex,0);
            }
            if(Scene.SkyPipeline!=0){RecordSky(Command,Scene,Descriptors[0]);}
            vkCmdEndRenderPass(Command);
            RecordDisplayPass(Command,Size,Display,DisplayTarget,Descriptors[^1]);
        }

        private static ClearColor SceneBackground(PortableFrame Frame){
            if(Frame.AtmosphereRadiance is not { } Sky){return default;}
            // HDR アタッチメントにはメッシュと同じ log2(1 + 256 * radiance) で書く。
            return new(){Red=Encode(Sky.X),Green=Encode(Sky.Y),Blue=Encode(Sky.Z)};
            static float Encode(float Channel)=>MathF.Log2(1+256*MathF.Max(Channel,0));
        }

        private static void BeginDrawPass(nint Command,Extent2 Size,GraphicsPass Pass,ulong Target,ClearColor* Clears,uint Count){
            var Area=new Scissor{Width=Size.Width,Height=Size.Height};
            var Viewport=new Viewport{Width=Size.Width,Height=Size.Height,MaxDepth=1};
            var Begin=new RenderBegin{Type=43,Pass=Pass.RenderPass,Target=Target,Area=Area,ClearCount=Count,Clears=Clears};
            vkCmdBeginRenderPass(Command,&Begin,0);
            vkCmdBindPipeline(Command,0,Pass.Pipeline);
            vkCmdSetViewport(Command,0,1,&Viewport);
            vkCmdSetScissor(Command,0,1,&Area);
        }

        private static void RecordDisplayPass(nint Command,Extent2 Size,GraphicsPass Display,ulong Target,ulong DisplaySet){
            ClearColor Clear=default;
            BeginDrawPass(Command,Size,Display,Target,&Clear,1);
            vkCmdBindDescriptorSets(Command,0,Display.Layout,0,1,&DisplaySet,0,0);
            vkCmdDraw(Command,3,1,0,0);
            vkCmdEndRenderPass(Command);
        }

        private static void RecordSky(nint Command,GraphicsPass Scene,ulong Set){
            vkCmdBindPipeline(Command,0,Scene.SkyPipeline);
            vkCmdBindDescriptorSets(Command,0,Scene.Layout,0,1,&Set,0,0);
            vkCmdDraw(Command,3,1,0,0);
        }

        private static void RecordReadback(nint Command,Extent2 Size,ulong Hdr,ulong Depth,ulong HdrBuffer,ulong DepthBuffer){
            var ColorBarrier=new ImageMemoryBarrier{Type=45,SourceAccess=0x120,DestinationAccess=0x800,
                OldLayout=ShaderReadLayout,NewLayout=TransferSourceLayout,SourceFamily=uint.MaxValue,DestinationFamily=uint.MaxValue,
                Image=Hdr,Range=new(){Aspect=ColorAspect,LevelCount=1,LayerCount=1}};
            var DepthBarrier=ColorBarrier;
            DepthBarrier.SourceAccess=0x400;
            DepthBarrier.OldLayout=DepthAttachmentLayout;
            DepthBarrier.Image=Depth;
            DepthBarrier.Range.Aspect=DepthAspect;
            ImageMemoryBarrier* Barriers=stackalloc ImageMemoryBarrier[2]{ColorBarrier,DepthBarrier};
            vkCmdPipelineBarrier(Command,0x780,TransferStage,0,0,0,0,0,2,Barriers);
            var Copy=new BufferImageCopy{Aspect=ColorAspect,LayerCount=1,Width=Size.Width,Height=Size.Height,Depth=1};
            vkCmdCopyImageToBuffer(Command,Hdr,TransferSourceLayout,HdrBuffer,1,&Copy);
            Copy.Aspect=DepthAspect;
            vkCmdCopyImageToBuffer(Command,Depth,TransferSourceLayout,DepthBuffer,1,&Copy);
            var Host=new HostReadBarrier{Type=46,SourceAccess=TransferWrite,DestinationAccess=0x2000};
            vkCmdPipelineBarrier(Command,TransferStage,0x4000,0,1,(nint)(&Host),0,0,0,null);
        }

        private static void ReportReadback(FrameDrawData Data,ReadOnlySpan<byte> Hdr,ReadOnlySpan<byte> Depth){
            var Color=MemoryMarshal.Cast<byte,Half>(Hdr);
            var DepthValues=MemoryMarshal.Cast<byte,ushort>(Depth);
            int Covered=0;
            ushort Nearest=ushort.MaxValue,Farthest=0;
            float Peak=0;
            for(int I=0;I<DepthValues.Length;I++){
                ushort Value=DepthValues[I];
                if(Value==ushort.MaxValue){continue;}
                Covered++;
                Nearest=Math.Min(Nearest,Value);
                Farthest=Math.Max(Farthest,Value);
                int Channel=I*4;
                Peak=Math.Max(Peak,Math.Max((float)Color[Channel],Math.Max((float)Color[Channel+1],(float)Color[Channel+2])));
            }
            if(Covered==0||!float.IsFinite(Peak)||Peak<=0){
                throw new InvalidOperationException("Vulkan scene readback contains no lit geometry.");
            }
            int PeakMilli=(int)MathF.Round(Peak*1000);
            global::Android.Util.Log.Info("AigeVulkanDraw",
                $"draws={Data.Draws.Length} indices={Data.Indices.Length} covered={Covered} depth_min={Nearest} depth_max={Farthest} hdr_peak_milli={PeakMilli}");
        }

        [StructLayout(LayoutKind.Sequential)] private struct Scissor {
            internal int X,Y; internal uint Width,Height;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Viewport {
            internal float X,Y,Width,Height,MinDepth,MaxDepth;
        }
        [StructLayout(LayoutKind.Sequential)] private struct RenderBegin {
            internal uint Type; internal nint Next; internal ulong Pass,Target; internal Scissor Area;
            internal uint ClearCount; internal ClearColor* Clears;
        }
        [StructLayout(LayoutKind.Sequential)] private struct BufferImageCopy {
            internal ulong Offset; internal uint RowLength,ImageHeight,Aspect,Mip,BaseLayer,LayerCount;
            internal int X,Y,Z; internal uint Width,Height,Depth;
        }
        [StructLayout(LayoutKind.Sequential)] private struct HostReadBarrier {
            internal uint Type; internal nint Next; internal uint SourceAccess,DestinationAccess;
        }
        [DllImport(Library)] private static extern void vkCmdBeginRenderPass(nint Command,RenderBegin* Info,uint Contents);
        [DllImport(Library)] private static extern void vkCmdEndRenderPass(nint Command);
        [DllImport(Library)] private static extern void vkCmdBindPipeline(nint Command,uint BindPoint,ulong Pipeline);
        [DllImport(Library)] private static extern void vkCmdSetViewport(nint Command,uint First,uint Count,Viewport* Items);
        [DllImport(Library)] private static extern void vkCmdSetScissor(nint Command,uint First,uint Count,Scissor* Items);
        [DllImport(Library)] private static extern void vkCmdBindVertexBuffers(nint Command,uint First,uint Count,ulong* Buffers,ulong* Offsets);
        [DllImport(Library)] private static extern void vkCmdBindIndexBuffer(nint Command,ulong Buffer,ulong Offset,uint IndexType);
        [DllImport(Library)] private static extern void vkCmdBindDescriptorSets(nint Command,uint BindPoint,ulong Layout,uint First,
            uint Count,ulong* Sets,uint DynamicCount,nint DynamicOffsets);
        [DllImport(Library)] private static extern void vkCmdDrawIndexed(nint Command,uint Count,uint Instances,uint First,int BaseVertex,uint FirstInstance);
        [DllImport(Library)] private static extern void vkCmdDraw(nint Command,uint Count,uint Instances,uint First,uint FirstInstance);
        [DllImport(Library)] private static extern void vkCmdCopyImageToBuffer(nint Command,ulong Image,uint Layout,ulong Destination,uint Count,BufferImageCopy* Regions);
    }
}
#endif
