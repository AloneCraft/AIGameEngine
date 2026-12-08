#if CGE_ANDROID_VULKAN_SHADERS
using System.Runtime.InteropServices;
using System.Text;

namespace AIGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe {
    private static unsafe partial class Vulkan {
        private const int HdrFormat=97,LogDepthFormat=124;
        private const uint ColorAttachmentLayout=2,DepthAttachmentLayout=3,ShaderReadLayout=5;
        private enum PassKind { Scene,ShadowedScene,VirtualScene,LocalScene,VirtualLocalScene,DirectionalShadow,VirtualShadow,Display,Sky }

        private static void VerifyAttachmentFormats(nint Physical){
            vkGetPhysicalDeviceFormatProperties(Physical,HdrFormat,out var Hdr);
            vkGetPhysicalDeviceFormatProperties(Physical,LogDepthFormat,out var Depth);
            const uint SampledColorAttachment=0x81,DepthAttachment=0x200;
            if((Hdr.Optimal&SampledColorAttachment)!=SampledColorAttachment||(Depth.Optimal&DepthAttachment)==0){
                throw new InvalidOperationException("Vulkan cannot use RGBA16F color and D16 depth attachments.");
            }
        }

        private static void VerifyDirectionalShadowFormat(nint Physical){
            vkGetPhysicalDeviceFormatProperties(Physical,LogDepthFormat,out var Depth);
            const uint SampledDepthAttachment=0x201;
            if((Depth.Optimal&SampledDepthAttachment)!=SampledDepthAttachment){
                throw new InvalidOperationException("Vulkan cannot sample the D16 directional shadow attachment.");
            }
        }

        private static void VerifyScenePipelines(nint Device,int SurfaceFormat){
            using var Scene=CreatePass(Device,HdrFormat,true);
            using var Display=CreatePass(Device,SurfaceFormat,false);
            global::Android.Util.Log.Info("AigeVulkanPipeline",$"scene=created color_format={HdrFormat} depth_format={LogDepthFormat} display=created surface_format={SurfaceFormat}");
        }

        private sealed class GraphicsPass(nint Device):IDisposable {
            internal ulong Resources,Layout,RenderPass,Pipeline,SkyPipeline;
            public void Dispose(){
                if(SkyPipeline!=0){vkDestroyPipeline(Device,SkyPipeline,0);SkyPipeline=0;}
                if(Pipeline!=0){vkDestroyPipeline(Device,Pipeline,0);Pipeline=0;}
                if(RenderPass!=0){vkDestroyRenderPass(Device,RenderPass,0);RenderPass=0;}
                if(Layout!=0){vkDestroyPipelineLayout(Device,Layout,0);Layout=0;}
                if(Resources!=0){vkDestroyDescriptorSetLayout(Device,Resources,0);Resources=0;}
            }
        }

        private static GraphicsPass CreatePass(nint Device,int ColorFormat,bool Scene,bool Shadowed=false,bool VirtualShadows=false,bool LocalShadows=false)=>
            CreatePass(Device,ColorFormat,!Scene?PassKind.Display:
                LocalShadows?(VirtualShadows?PassKind.VirtualLocalScene:PassKind.LocalScene):
                VirtualShadows?PassKind.VirtualScene:Shadowed?PassKind.ShadowedScene:PassKind.Scene);

        private static GraphicsPass CreateDirectionalShadowPass(nint Device)=>
            CreatePass(Device,LogDepthFormat,PassKind.DirectionalShadow);

        private static GraphicsPass CreateVirtualShadowPass(nint Device)=>
            CreatePass(Device,LogDepthFormat,PassKind.VirtualShadow);

        private static GraphicsPass CreatePass(nint Device,int ColorFormat,PassKind Kind){
            bool Geometry=Kind!=PassKind.Display;
            bool VirtualShadow=Kind==PassKind.VirtualShadow;
            bool DirectionalShadows=Kind is PassKind.ShadowedScene or PassKind.VirtualScene or PassKind.LocalScene or PassKind.VirtualLocalScene;
            bool VirtualShadows=Kind is PassKind.VirtualScene or PassKind.VirtualLocalScene;
            bool LocalShadows=Kind is PassKind.LocalScene or PassKind.VirtualLocalScene;
            (string VertexEntry,string FragmentEntry,string? FragmentResource)=Kind switch {
                PassKind.Scene=>("SceneVertexMain","SceneFragmentMain",null),
                PassKind.ShadowedScene=>("SceneVertexMain","ShadowedSceneFragmentMain",null),
                PassKind.VirtualScene=>("SceneVertexMain","VirtualSceneFragmentMain",null),
                PassKind.LocalScene=>("SceneVertexMain","LocalSceneFragmentMain","AndroidVulkanLocalSceneFragment"),
                PassKind.VirtualLocalScene=>("SceneVertexMain","VirtualLocalSceneFragmentMain","AndroidVulkanVirtualLocalSceneFragment"),
                PassKind.DirectionalShadow=>("ShadowVertexMain","ShadowFragmentMain",null),
                PassKind.VirtualShadow=>("VirtualShadowVertexMain","ShadowFragmentMain",null),
                _=>("DisplayVertexMain","DisplayFragmentMain",null)
            };
            var Pass=new GraphicsPass(Device);
            ulong Vertex=0,Fragment=0;
            try{
                Vertex=LoadShaderModule(Device,VertexEntry);
                Fragment=LoadShaderModule(Device,FragmentEntry,FragmentResource);
                const uint SampledImage=2,UniformBuffer=6,StorageBuffer=7;
                const uint FragmentStage=16,GeometryStages=17;
                DescriptorBinding* ResourcesInfo=stackalloc DescriptorBinding[12];
                uint DescriptorCount=0;
                ResourcesInfo[DescriptorCount++]=new(){Binding=Geometry?0u:1u,Kind=Geometry?UniformBuffer:SampledImage,
                    Count=1,Stages=Geometry?GeometryStages:FragmentStage};
                if(DirectionalShadows){
                    ResourcesInfo[DescriptorCount++]=new(){Binding=2,Kind=SampledImage,Count=1,Stages=FragmentStage};
                }
                if(VirtualShadows){
                    ResourcesInfo[DescriptorCount++]=new(){Binding=3,Kind=UniformBuffer,Count=1,Stages=FragmentStage};
                    ResourcesInfo[DescriptorCount++]=new(){Binding=4,Kind=SampledImage,Count=1,Stages=FragmentStage};
                }
                if(LocalShadows){
                    ResourcesInfo[DescriptorCount++]=new(){Binding=5,Kind=StorageBuffer,Count=1,Stages=FragmentStage};
                    ResourcesInfo[DescriptorCount++]=new(){Binding=6,Kind=SampledImage,Count=1,Stages=FragmentStage};
                }
                if(Kind is not (PassKind.Display or PassKind.DirectionalShadow or PassKind.VirtualShadow)){
                    foreach(uint Binding in SurfaceImageBindings){
                        ResourcesInfo[DescriptorCount++]=new(){Binding=Binding,Kind=SampledImage,Count=1,Stages=FragmentStage};
                    }
                    ResourcesInfo[DescriptorCount++]=new(){Binding=SurfaceSamplerBinding,Kind=SamplerDescriptor,Count=1,Stages=FragmentStage};
                }
                var Descriptor=new DescriptorLayoutInfo{Type=32,Count=DescriptorCount,Bindings=ResourcesInfo};
                ulong Resources=0;
                Check(vkCreateDescriptorSetLayout(Device,&Descriptor,0,&Resources),"vkCreateDescriptorSetLayout");
                Pass.Resources=Resources;
                var PushRange=new PushConstantRange{Stages=1,Size=64};
                var LayoutInfo=new PipelineLayoutInfo{
                    Type=30,Count=1,Layouts=&Resources,PushCount=VirtualShadow?1u:0u,
                    PushRanges=VirtualShadow?&PushRange:null
                };
                ulong Layout=0;
                Check(vkCreatePipelineLayout(Device,&LayoutInfo,0,&Layout),"vkCreatePipelineLayout");
                Pass.Layout=Layout;
                Pass.RenderPass=CreateRenderPass(Device,ColorFormat,Kind);
                Pass.Pipeline=CreateGraphicsPipeline(Device,Pass,Vertex,Fragment,VertexEntry,FragmentEntry,Kind);
                return Pass;
            }catch{
                Pass.Dispose();
                throw;
            }finally{
                if(Fragment!=0){vkDestroyShaderModule(Device,Fragment,0);}
                if(Vertex!=0){vkDestroyShaderModule(Device,Vertex,0);}
            }
        }

        private static ulong CreateRenderPass(nint Device,int ColorFormat,PassKind Kind){
            const uint Load=0,LoadClear=1,Store=0,IgnoreLoad=2,IgnoreStore=1;
            const uint ColorOutput=0x400,DepthTests=0x300,FragmentShader=0x80;
            const uint ColorWrite=0x100,DepthRead=0x200,DepthWrite=0x400,ShaderRead=0x20;
            bool VirtualShadow=Kind==PassKind.VirtualShadow;
            bool DepthOnly=Kind is PassKind.DirectionalShadow or PassKind.VirtualShadow;
            bool Geometry=Kind!=PassKind.Display;
            AttachmentDescription* Attachments=stackalloc AttachmentDescription[2]{
                new(){Format=ColorFormat,Samples=1,Load=LoadClear,Store=Store,StencilLoad=IgnoreLoad,StencilStore=IgnoreStore,
                    FinalLayout=Geometry?ShaderReadLayout:PresentLayout},
                new(){Format=LogDepthFormat,Samples=1,Load=VirtualShadow?Load:LoadClear,Store=Store,
                    StencilLoad=IgnoreLoad,StencilStore=IgnoreStore,InitialLayout=VirtualShadow?ShaderReadLayout:0,
                    FinalLayout=DepthOnly?ShaderReadLayout:DepthAttachmentLayout}
            };
            var Color=new AttachmentReference{Attachment=0,Layout=ColorAttachmentLayout};
            var Depth=new AttachmentReference{Attachment=DepthOnly?0u:1u,Layout=DepthAttachmentLayout};
            var Subpass=new SubpassDescription{
                ColorCount=DepthOnly?0u:1u,Colors=DepthOnly?null:&Color,Depth=Geometry?&Depth:null
            };
            SubpassDependency* Dependencies=stackalloc SubpassDependency[2]{
                // 仮想アトラスの読み取りと、前のページ更新を終えてから次のページを更新する。
                new(){Source=uint.MaxValue,Destination=0,
                    SourceStages=FragmentShader|DepthTests,DestinationStages=DepthTests,
                    SourceAccess=ShaderRead|DepthWrite,DestinationAccess=DepthRead|DepthWrite},
                // HDR または影の深度を、後続パスのフラグメントシェーダーへ公開する。
                new(){Source=0,Destination=uint.MaxValue,
                    SourceStages=DepthOnly?DepthTests:ColorOutput,
                    DestinationStages=VirtualShadow?FragmentShader|DepthTests:FragmentShader,
                    SourceAccess=DepthOnly?DepthWrite:ColorWrite,
                    DestinationAccess=VirtualShadow?ShaderRead|DepthRead|DepthWrite:ShaderRead}
            };
            var Info=new RenderPassCreateInfo{Type=38,AttachmentCount=Geometry&&!DepthOnly?2u:1u,
                Attachments=DepthOnly?Attachments+1:Attachments,SubpassCount=1,
                Subpasses=&Subpass,DependencyCount=VirtualShadow?2u:Geometry?1u:0u,
                Dependencies=VirtualShadow?Dependencies:Geometry?Dependencies+1:null};
            ulong Result=0;
            Check(vkCreateRenderPass(Device,&Info,0,&Result),"vkCreateRenderPass");
            return Result;
        }

        private static ulong CreateGraphicsPipeline(nint Device,GraphicsPass Pass,ulong Vertex,ulong Fragment,
            string VertexEntry,string FragmentEntry,PassKind Kind){
            bool Geometry=Kind is not (PassKind.Display or PassKind.Sky);
            bool DepthOnly=Kind is PassKind.DirectionalShadow or PassKind.VirtualShadow;
            fixed(byte* VertexName=Encoding.UTF8.GetBytes(VertexEntry+"\0"),FragmentName=Encoding.UTF8.GetBytes(FragmentEntry+"\0")){
                ShaderStage* Stages=stackalloc ShaderStage[2]{
                    new(){Type=18,Stage=1,Module=Vertex,Name=VertexName},
                    new(){Type=18,Stage=16,Module=Fragment,Name=FragmentName}
                };
                // 頂点の流れ 0 は位置と法線、流れ 1 は面の素材の UV と接線（SurfaceVertexFloats 個の float）。
                VertexBinding* Bindings=stackalloc VertexBinding[2]{
                    new(){Stride=6*sizeof(float)},new(){Binding=1,Stride=SurfaceVertexFloats*sizeof(float)}
                };
                const uint Float2Format=103,Float3Format=106,Float4Format=109;
                VertexAttribute* Attributes=stackalloc VertexAttribute[4]{
                    new(){Location=0,Format=Float3Format},
                    new(){Location=1,Format=Float3Format,Offset=3*sizeof(float)},
                    new(){Location=2,Binding=1,Format=Float2Format},
                    new(){Location=3,Binding=1,Format=Float4Format,Offset=2*sizeof(float)}
                };
                var Inputs=new VertexInput{Type=19,BindingCount=Geometry?(DepthOnly?1u:2u):0u,Bindings=Geometry?Bindings:null,
                    AttributeCount=Geometry?(DepthOnly?2u:4u):0u,Attributes=Geometry?Attributes:null};
                var Assembly=new InputAssembly{Type=20,Topology=3};
                var Viewport=new ViewportState{Type=22,ViewportCount=1,ScissorCount=1};
                var Raster=new RasterState{Type=23,LineWidth=1};
                var Samples=new MultisampleState{Type=24,Samples=1};
                var Depth=new DepthState{Type=25,Test=1,Write=1,Comparison=1,MaxBounds=1};
                if(Kind==PassKind.Sky){Depth.Write=0;Depth.Comparison=2;}
                var BlendAttachment=new ColorBlendAttachment{WriteMask=15};
                var Color=new ColorBlendState{Type=26,Count=DepthOnly?0u:1u,Attachments=DepthOnly?null:&BlendAttachment};
                uint* DynamicStates=stackalloc uint[2]{0,1};
                var Dynamic=new DynamicState{Type=27,Count=2,States=DynamicStates};
                var Info=new GraphicsPipelineCreateInfo{Type=28,StageCount=2,Stages=Stages,Inputs=&Inputs,Assembly=&Assembly,
                    Viewport=&Viewport,Raster=&Raster,Samples=&Samples,Depth=Kind!=PassKind.Display?&Depth:null,Color=&Color,Dynamic=&Dynamic,
                    Layout=Pass.Layout,RenderPass=Pass.RenderPass,BaseIndex=-1};
                ulong Result=0;
                int Status=vkCreateGraphicsPipelines(Device,0,1,&Info,0,&Result);
                if(Status!=0){
                    if(Result!=0){vkDestroyPipeline(Device,Result,0);}
                    Check(Status,"vkCreateGraphicsPipelines");
                }
                return Result;
            }
        }

        private static void PrepareSky(nint Device,GraphicsPass Pass){
            if(Pass.SkyPipeline!=0){return;}
            ulong Vertex=0,Fragment=0;
            try{
                Vertex=LoadShaderModule(Device,"SkyVertexMain");
                Fragment=LoadShaderModule(Device,"SkyFragmentMain");
                Pass.SkyPipeline=CreateGraphicsPipeline(Device,Pass,Vertex,Fragment,"SkyVertexMain","SkyFragmentMain",PassKind.Sky);
            }finally{
                if(Fragment!=0){vkDestroyShaderModule(Device,Fragment,0);}
                if(Vertex!=0){vkDestroyShaderModule(Device,Vertex,0);}
            }
        }

        [StructLayout(LayoutKind.Sequential)] private struct FormatProperties {internal uint Linear,Optimal,Buffer;}
        [StructLayout(LayoutKind.Sequential)] private struct DescriptorBinding {
            internal uint Binding,Kind,Count,Stages; internal nint ImmutableSamplers;
        }
        [StructLayout(LayoutKind.Sequential)] private struct DescriptorLayoutInfo {
            internal uint Type; internal nint Next; internal uint Flags,Count; internal DescriptorBinding* Bindings;
        }
        [StructLayout(LayoutKind.Sequential)] private struct PushConstantRange {internal uint Stages,Offset,Size;}
        [StructLayout(LayoutKind.Sequential)] private struct PipelineLayoutInfo {
            internal uint Type; internal nint Next; internal uint Flags,Count; internal ulong* Layouts;
            internal uint PushCount; internal PushConstantRange* PushRanges;
        }
        [StructLayout(LayoutKind.Sequential)] private struct AttachmentDescription {
            internal uint Flags; internal int Format; internal uint Samples,Load,Store,StencilLoad,StencilStore,InitialLayout,FinalLayout;
        }
        [StructLayout(LayoutKind.Sequential)] private struct AttachmentReference {
            internal uint Attachment,Layout;
        }
        [StructLayout(LayoutKind.Sequential)] private struct SubpassDescription {
            internal uint Flags,BindPoint,InputCount; internal nint Inputs; internal uint ColorCount;
            internal AttachmentReference* Colors,Resolves,Depth; internal uint PreserveCount; internal nint Preserves;
        }
        [StructLayout(LayoutKind.Sequential)] private struct SubpassDependency {
            internal uint Source,Destination,SourceStages,DestinationStages,SourceAccess,DestinationAccess,Flags;
        }
        [StructLayout(LayoutKind.Sequential)] private struct RenderPassCreateInfo {
            internal uint Type; internal nint Next; internal uint Flags,AttachmentCount; internal AttachmentDescription* Attachments;
            internal uint SubpassCount; internal SubpassDescription* Subpasses; internal uint DependencyCount; internal SubpassDependency* Dependencies;
        }
        [StructLayout(LayoutKind.Sequential)] private struct ShaderStage {
            internal uint Type; internal nint Next; internal uint Flags,Stage; internal ulong Module; internal byte* Name; internal nint Specialization;
        }
        [StructLayout(LayoutKind.Sequential)] private struct VertexBinding {internal uint Binding,Stride,Rate;}
        [StructLayout(LayoutKind.Sequential)] private struct VertexAttribute {internal uint Location,Binding,Format,Offset;}
        [StructLayout(LayoutKind.Sequential)] private struct VertexInput {
            internal uint Type; internal nint Next; internal uint Flags,BindingCount; internal VertexBinding* Bindings;
            internal uint AttributeCount; internal VertexAttribute* Attributes;
        }
        [StructLayout(LayoutKind.Sequential)] private struct InputAssembly {
            internal uint Type; internal nint Next; internal uint Flags,Topology,Restart;
        }
        [StructLayout(LayoutKind.Sequential)] private struct ViewportState {
            internal uint Type; internal nint Next; internal uint Flags,ViewportCount; internal nint Viewports; internal uint ScissorCount; internal nint Scissors;
        }
        [StructLayout(LayoutKind.Sequential)] private struct RasterState {
            internal uint Type; internal nint Next; internal uint Flags,DepthClamp,Discard,Polygon,Cull,FrontFace,DepthBias;
            internal float BiasConstant,BiasClamp,BiasSlope,LineWidth;
        }
        [StructLayout(LayoutKind.Sequential)] private struct MultisampleState {
            internal uint Type; internal nint Next; internal uint Flags,Samples,Shading; internal float Minimum;
            internal nint SampleMask; internal uint AlphaCoverage,AlphaOne;
        }
        [StructLayout(LayoutKind.Sequential)] private struct StencilState {
            internal uint Fail,Pass,DepthFail,Comparison,CompareMask,WriteMask,Reference;
        }
        [StructLayout(LayoutKind.Sequential)] private struct DepthState {
            internal uint Type; internal nint Next; internal uint Flags,Test,Write,Comparison,Bounds,Stencil;
            internal StencilState Front,Back; internal float MinBounds,MaxBounds;
        }
        [StructLayout(LayoutKind.Sequential)] private struct ColorBlendAttachment {
            internal uint Enabled,SourceColor,DestinationColor,ColorOp,SourceAlpha,DestinationAlpha,AlphaOp,WriteMask;
        }
        [StructLayout(LayoutKind.Sequential)] private struct ColorBlendState {
            internal uint Type; internal nint Next; internal uint Flags,LogicEnabled,Logic,Count;
            internal ColorBlendAttachment* Attachments; internal fixed float Constants[4];
        }
        [StructLayout(LayoutKind.Sequential)] private struct DynamicState {
            internal uint Type; internal nint Next; internal uint Flags,Count; internal uint* States;
        }
        [StructLayout(LayoutKind.Sequential)] private struct GraphicsPipelineCreateInfo {
            internal uint Type; internal nint Next; internal uint Flags,StageCount; internal ShaderStage* Stages;
            internal VertexInput* Inputs; internal InputAssembly* Assembly; internal nint Tessellation;
            internal ViewportState* Viewport; internal RasterState* Raster; internal MultisampleState* Samples; internal DepthState* Depth;
            internal ColorBlendState* Color; internal DynamicState* Dynamic; internal ulong Layout,RenderPass; internal uint Subpass;
            internal ulong BasePipeline; internal int BaseIndex;
        }

        [DllImport(Library)] private static extern void vkGetPhysicalDeviceFormatProperties(nint Physical,int Format,out FormatProperties Properties);
        [DllImport(Library)] private static extern int vkCreateDescriptorSetLayout(nint Device,DescriptorLayoutInfo* Info,nint Allocator,ulong* Layout);
        [DllImport(Library)] private static extern void vkDestroyDescriptorSetLayout(nint Device,ulong Layout,nint Allocator);
        [DllImport(Library)] private static extern int vkCreatePipelineLayout(nint Device,PipelineLayoutInfo* Info,nint Allocator,ulong* Layout);
        [DllImport(Library)] private static extern void vkDestroyPipelineLayout(nint Device,ulong Layout,nint Allocator);
        [DllImport(Library)] private static extern int vkCreateRenderPass(nint Device,RenderPassCreateInfo* Info,nint Allocator,ulong* Pass);
        [DllImport(Library)] private static extern void vkDestroyRenderPass(nint Device,ulong Pass,nint Allocator);
        [DllImport(Library)] private static extern int vkCreateGraphicsPipelines(nint Device,ulong Cache,uint Count,GraphicsPipelineCreateInfo* Infos,nint Allocator,ulong* Pipelines);
        [DllImport(Library)] private static extern void vkDestroyPipeline(nint Device,ulong Pipeline,nint Allocator);
    }
}
#endif
