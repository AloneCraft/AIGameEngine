using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Rendering.Pipeline;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using VkBuffer=Silk.NET.Vulkan.Buffer;

namespace AIGameEngine.Drawing.Tests;

/// <summary>
/// 影、不透明な表面、輪郭線を、製品の描画の設定（<see cref="StagePipelines"/>）が指す入口で、製品と同じ順に描く。
/// 影は 1 段だけを使い、製品と同じ 4096 の画像の隅の 512 に描く。
/// </summary>
internal sealed unsafe class VulkanStage:IDisposable {
    private static readonly Lazy<VulkanStage>Made=new(static ()=>{
        var Stage=new VulkanStage();
        AppDomain.CurrentDomain.ProcessExit+=(_,_)=>Stage.Dispose();
        return Stage;
    });
    internal static VulkanStage Shared=>Made.Value;
    private const int AtlasSize=4096,TileSize=512;
    private const float ShadowRadius=15f,ShadowDepth=60f;
    private const Format ColorFormat=Format.R32G32B32A32Sfloat,DistanceFormat=Format.R32Sfloat,DepthFormat=Format.D32Sfloat;
    private static readonly uint[]Buffers=[105,106,107,108,109,110,111,115,119,120,121,122,123,124,125,126,129,130,131];
    private static readonly uint[]Images=[112,113,114,116,117,118,127,128];
    private readonly Lock Gate=new();
    private readonly Vk Api=Vk.GetApi();
    private readonly Instance Instance;
    private readonly Device Device;
    private readonly Queue Queue;
    private readonly PhysicalDeviceMemoryProperties Kinds;
    private readonly CommandPool Pool;
    private readonly CommandBuffer Commands;
    private readonly DescriptorSetLayout MainLayout;
    private readonly DescriptorSetLayout TextureLayout;
    private readonly PipelineLayout Layout;
    private readonly Sampler Linear;
    private readonly Sampler Compare;
    private readonly Picture Color;
    private readonly Picture Distance;
    private readonly Picture Depth;
    private readonly Picture Atlas;
    private readonly Picture[]Textures;
    private readonly Dictionary<(string,string),Pipeline>Pipelines=[];
    private bool Disposed;

    private readonly record struct Picture(Image Image,ImageView View,DeviceMemory Memory);
    private readonly record struct Block(VkBuffer Buffer,DeviceMemory Memory);

    private static void Check(Result Result)=>Assert.True(Result==Result.Success,"Vulkan: "+Result);

    private VulkanStage(){
        var Application=new ApplicationInfo{ SType=StructureType.ApplicationInfo,ApiVersion=Vk.Version13 };
        var InstanceInfo=new InstanceCreateInfo{ SType=StructureType.InstanceCreateInfo,PApplicationInfo=&Application };
        Check(this.Api.CreateInstance(in InstanceInfo,null,out this.Instance));
        uint Count=1;
        PhysicalDevice Physical;
        var Found=this.Api.EnumeratePhysicalDevices(this.Instance,&Count,&Physical);
        Assert.True(Found is Result.Success or Result.Incomplete&&Count==1,"Vulkan の動く GPU がありません: "+Found);
        uint Families=0;
        this.Api.GetPhysicalDeviceQueueFamilyProperties(Physical,&Families,null);
        var Properties=new QueueFamilyProperties[Families];
        fixed(QueueFamilyProperties*Pointer=Properties){ this.Api.GetPhysicalDeviceQueueFamilyProperties(Physical,&Families,Pointer); }
        var Family=(uint)Array.FindIndex(Properties,static Item=>(Item.QueueFlags&QueueFlags.GraphicsBit)!=0);
        var Priority=1f;
        var QueueInfo=new DeviceQueueCreateInfo{ SType=StructureType.DeviceQueueCreateInfo,QueueFamilyIndex=Family,QueueCount=1,PQueuePriorities=&Priority };
        var Dynamic=new PhysicalDeviceVulkan13Features{ SType=StructureType.PhysicalDeviceVulkan13Features,DynamicRendering=true,ShaderDemoteToHelperInvocation=true };
        var Features=new PhysicalDeviceFeatures{ ShaderClipDistance=true,ShaderSampledImageArrayDynamicIndexing=true };
        var DeviceInfo=new DeviceCreateInfo{ SType=StructureType.DeviceCreateInfo,PNext=&Dynamic,QueueCreateInfoCount=1,PQueueCreateInfos=&QueueInfo,PEnabledFeatures=&Features };
        Check(this.Api.CreateDevice(Physical,in DeviceInfo,null,out this.Device));
        this.Api.GetDeviceQueue(this.Device,Family,0,out this.Queue);
        this.Api.GetPhysicalDeviceMemoryProperties(Physical,out this.Kinds);
        var PoolInfo=new CommandPoolCreateInfo{ SType=StructureType.CommandPoolCreateInfo,QueueFamilyIndex=Family,Flags=CommandPoolCreateFlags.ResetCommandBufferBit };
        Check(this.Api.CreateCommandPool(this.Device,in PoolInfo,null,out this.Pool));
        var CommandInfo=new CommandBufferAllocateInfo{ SType=StructureType.CommandBufferAllocateInfo,CommandPool=this.Pool,Level=CommandBufferLevel.Primary,CommandBufferCount=1 };
        Check(this.Api.AllocateCommandBuffers(this.Device,in CommandInfo,out this.Commands));

        List<DescriptorSetLayoutBinding>Bindings=[Slot(0,DescriptorType.UniformBuffer),Slot(1,DescriptorType.UniformBuffer),Slot(200,DescriptorType.Sampler),Slot(201,DescriptorType.Sampler)];
        Bindings.AddRange(Buffers.Select(static Index=>Slot(Index,DescriptorType.StorageBuffer)));
        Bindings.Add(Slot(104,DescriptorType.SampledImage));
        Bindings.AddRange(Images.Select(static Index=>Slot(Index,DescriptorType.SampledImage)));
        this.MainLayout=this.SetLayout([..Bindings]);
        this.TextureLayout=this.SetLayout([Slot(0,DescriptorType.SampledImage) with{ DescriptorCount=StageShader.TextureCount }]);
        var Sets=stackalloc DescriptorSetLayout[2]{ this.MainLayout,this.TextureLayout };
        var LayoutInfo=new PipelineLayoutCreateInfo{ SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=2,PSetLayouts=Sets };
        Check(this.Api.CreatePipelineLayout(this.Device,in LayoutInfo,null,out this.Layout));
        var LinearInfo=new SamplerCreateInfo{ SType=StructureType.SamplerCreateInfo,MagFilter=Filter.Linear,MinFilter=Filter.Linear,MaxLod=16f };
        Check(this.Api.CreateSampler(this.Device,in LinearInfo,null,out this.Linear));
        var CompareInfo=new SamplerCreateInfo{ SType=StructureType.SamplerCreateInfo,CompareEnable=true,CompareOp=CompareOp.LessOrEqual,AddressModeU=SamplerAddressMode.ClampToEdge,AddressModeV=SamplerAddressMode.ClampToEdge };
        Check(this.Api.CreateSampler(this.Device,in CompareInfo,null,out this.Compare));

        this.Color=this.CreatePicture(ColorFormat,Stage.Size,ImageUsageFlags.ColorAttachmentBit);
        this.Distance=this.CreatePicture(DistanceFormat,Stage.Size,ImageUsageFlags.ColorAttachmentBit);
        this.Depth=this.CreatePicture(DepthFormat,Stage.Size,ImageUsageFlags.DepthStencilAttachmentBit);
        this.Atlas=this.CreatePicture(DepthFormat,AtlasSize,ImageUsageFlags.DepthStencilAttachmentBit);
        // 白、平らな法線、左半分だけ透明な白、予備の白。
        this.Textures=[this.Plain(static _=>0xFFFFFFFFu),this.Plain(static _=>0xFFFF8080u),this.Plain(static X=>0x00FFFFFFu|(uint)(X/4)*0xFF000000u),this.Plain(static _=>0xFFFFFFFFu)];
    }

    private static DescriptorSetLayoutBinding Slot(uint Index,DescriptorType Kind)=>new(){ Binding=Index,DescriptorType=Kind,DescriptorCount=1,StageFlags=ShaderStageFlags.VertexBit|ShaderStageFlags.FragmentBit };

    private DescriptorSetLayout SetLayout(DescriptorSetLayoutBinding[]Bindings){
        fixed(DescriptorSetLayoutBinding*Pointer=Bindings){
            var Info=new DescriptorSetLayoutCreateInfo{ SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=(uint)Bindings.Length,PBindings=Pointer };
            Check(this.Api.CreateDescriptorSetLayout(this.Device,in Info,null,out var Made));
            return Made;
        }
    }

    private DeviceMemory Allocate(MemoryRequirements Needs,MemoryPropertyFlags Wanted){
        var Kind=0;
        while((Needs.MemoryTypeBits>>Kind&1)==0||(this.Kinds.MemoryTypes[Kind].PropertyFlags&Wanted)!=Wanted){ Kind++; }
        var Info=new MemoryAllocateInfo{ SType=StructureType.MemoryAllocateInfo,AllocationSize=Needs.Size,MemoryTypeIndex=(uint)Kind };
        Check(this.Api.AllocateMemory(this.Device,in Info,null,out var Memory));
        return Memory;
    }

    private Picture CreatePicture(Format Format,int Side,ImageUsageFlags Usage){
        var Info=new ImageCreateInfo{ SType=StructureType.ImageCreateInfo,ImageType=ImageType.Type2D,Format=Format,Extent=new((uint)Side,(uint)Side,1),MipLevels=1,ArrayLayers=1,Samples=SampleCountFlags.Count1Bit,
            Tiling=ImageTiling.Optimal,Usage=Usage|ImageUsageFlags.SampledBit|ImageUsageFlags.TransferSrcBit|ImageUsageFlags.TransferDstBit };
        Check(this.Api.CreateImage(this.Device,in Info,null,out var Image));
        this.Api.GetImageMemoryRequirements(this.Device,Image,out var Needs);
        var Memory=this.Allocate(Needs,MemoryPropertyFlags.DeviceLocalBit);
        Check(this.Api.BindImageMemory(this.Device,Image,Memory,0));
        var ViewInfo=new ImageViewCreateInfo{ SType=StructureType.ImageViewCreateInfo,Image=Image,ViewType=ImageViewType.Type2D,Format=Format,SubresourceRange=new(AspectOf(Format),0,1,0,1) };
        Check(this.Api.CreateImageView(this.Device,in ViewInfo,null,out var View));
        // 以後はずっと General のまま使い、並びの切り替えを省く。
        this.Submit(()=>this.Barrier(Image,Format,ImageLayout.Undefined));
        return new(Image,View,Memory);
    }

    private static ImageAspectFlags AspectOf(Format Format){
        if(Format==DepthFormat){ return ImageAspectFlags.DepthBit; }
        return ImageAspectFlags.ColorBit;
    }

    private void Barrier(Image Image,Format Format,ImageLayout From=ImageLayout.General){
        var Change=new ImageMemoryBarrier{ SType=StructureType.ImageMemoryBarrier,OldLayout=From,NewLayout=ImageLayout.General,Image=Image,SubresourceRange=new(AspectOf(Format),0,1,0,1),
            SrcAccessMask=AccessFlags.MemoryWriteBit,DstAccessMask=AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit };
        this.Api.CmdPipelineBarrier(this.Commands,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.AllCommandsBit,0,0,null,0,null,1,in Change);
    }

    /// <summary>8×8 の画像。色は横の位置で決める。</summary>
    private Picture Plain(Func<int,uint>ColorAt){
        var Made=this.CreatePicture(Format.R8G8B8A8Unorm,8,0);
        var Block=this.Upload([..Enumerable.Range(0,64).Select(Index=>ColorAt(Index%8))],BufferUsageFlags.TransferSrcBit);
        this.Submit(()=>{
            var Region=new BufferImageCopy{ ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(8,8,1) };
            this.Api.CmdCopyBufferToImage(this.Commands,Block.Buffer,Made.Image,ImageLayout.General,1,in Region);
        });
        this.Free(Block);
        return Made;
    }

    private Block Upload<T>(ReadOnlySpan<T>Values,BufferUsageFlags Usage) where T:unmanaged{
        var Block=this.CreateBlock(Math.Max(Values.Length*sizeof(T),256),Usage);
        void*Pointer;
        Check(this.Api.MapMemory(this.Device,Block.Memory,0,Vk.WholeSize,0,&Pointer));
        Values.CopyTo(new Span<T>(Pointer,Values.Length));
        this.Api.UnmapMemory(this.Device,Block.Memory);
        return Block;
    }

    private Block CreateBlock(int Bytes,BufferUsageFlags Usage){
        var Info=new BufferCreateInfo{ SType=StructureType.BufferCreateInfo,Size=(ulong)Bytes,Usage=Usage };
        Check(this.Api.CreateBuffer(this.Device,in Info,null,out var Buffer));
        this.Api.GetBufferMemoryRequirements(this.Device,Buffer,out var Needs);
        var Memory=this.Allocate(Needs,MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit);
        Check(this.Api.BindBufferMemory(this.Device,Buffer,Memory,0));
        return new(Buffer,Memory);
    }

    private void Free(Block Block){
        this.Api.DestroyBuffer(this.Device,Block.Buffer,null);
        this.Api.FreeMemory(this.Device,Block.Memory,null);
    }

    private void Submit(Action Record){
        var Begin=new CommandBufferBeginInfo{ SType=StructureType.CommandBufferBeginInfo,Flags=CommandBufferUsageFlags.OneTimeSubmitBit };
        Check(this.Api.BeginCommandBuffer(this.Commands,in Begin));
        Record();
        Check(this.Api.EndCommandBuffer(this.Commands));
        var Commands=this.Commands;
        var Info=new SubmitInfo{ SType=StructureType.SubmitInfo,CommandBufferCount=1,PCommandBuffers=&Commands };
        Check(this.Api.QueueSubmit(this.Queue,1,in Info,default));
        Check(this.Api.QueueWaitIdle(this.Queue));
    }

    private ShaderModule Module(string Entry,string Profile){
        var Code=StageShader.Spirv(Entry,Profile);
        fixed(byte*Words=Code){
            var Info=new ShaderModuleCreateInfo{ SType=StructureType.ShaderModuleCreateInfo,CodeSize=(nuint)Code.Length,PCode=(uint*)Words };
            Check(this.Api.CreateShaderModule(this.Device,in Info,null,out var Made));
            return Made;
        }
    }

    /// <summary>製品の設定が指す入口で、同じ描き込み先のパイプラインを作る。表と裏の選び分けは、製品と同じくシェーダーに任せる。</summary>
    private Pipeline PipelineOf(string VertexEntry,string PixelEntry,bool Shadow){
        if(this.Pipelines.TryGetValue((VertexEntry,PixelEntry),out var Known)){ return Known; }
        var Names=stackalloc nint[2]{ SilkMarshal.StringToPtr(VertexEntry),SilkMarshal.StringToPtr(PixelEntry) };
        var Stages=stackalloc PipelineShaderStageCreateInfo[2];
        var VertexModule=this.Module(VertexEntry,"vs_6_0");
        var PixelModule=this.Module(PixelEntry,"ps_6_0");
        Stages[0]=new(){ SType=StructureType.PipelineShaderStageCreateInfo,Stage=ShaderStageFlags.VertexBit,Module=VertexModule,PName=(byte*)Names[0] };
        Stages[1]=new(){ SType=StructureType.PipelineShaderStageCreateInfo,Stage=ShaderStageFlags.FragmentBit,Module=PixelModule,PName=(byte*)Names[1] };
        var Binding=new VertexInputBindingDescription(0,(uint)sizeof(StageVirtualGeometryVertex),VertexInputRate.Vertex);
        var Attributes=stackalloc VertexInputAttributeDescription[4]{ new(0,0,Format.R32G32B32Sfloat,0),new(1,0,Format.R32G32B32Sfloat,12),new(2,0,Format.R32G32B32A32Sfloat,24),new(3,0,Format.R32G32Sfloat,40) };
        var Input=new PipelineVertexInputStateCreateInfo{ SType=StructureType.PipelineVertexInputStateCreateInfo,VertexBindingDescriptionCount=1,PVertexBindingDescriptions=&Binding,VertexAttributeDescriptionCount=4,PVertexAttributeDescriptions=Attributes };
        var Assembly=new PipelineInputAssemblyStateCreateInfo{ SType=StructureType.PipelineInputAssemblyStateCreateInfo,Topology=PrimitiveTopology.TriangleList };
        var View=new PipelineViewportStateCreateInfo{ SType=StructureType.PipelineViewportStateCreateInfo,ViewportCount=1,ScissorCount=1 };
        var Raster=new PipelineRasterizationStateCreateInfo{ SType=StructureType.PipelineRasterizationStateCreateInfo,CullMode=CullModeFlags.None,LineWidth=1f };
        var Samples=new PipelineMultisampleStateCreateInfo{ SType=StructureType.PipelineMultisampleStateCreateInfo,RasterizationSamples=SampleCountFlags.Count1Bit };
        var Test=new PipelineDepthStencilStateCreateInfo{ SType=StructureType.PipelineDepthStencilStateCreateInfo,DepthTestEnable=true,DepthWriteEnable=true,DepthCompareOp=CompareOp.LessOrEqual };
        var All=ColorComponentFlags.RBit|ColorComponentFlags.GBit|ColorComponentFlags.BBit|ColorComponentFlags.ABit;
        var Blends=stackalloc PipelineColorBlendAttachmentState[2]{ new(){ ColorWriteMask=All },new(){ ColorWriteMask=All } };
        var Formats=stackalloc Format[2]{ ColorFormat,DistanceFormat };
        uint Targets=2;
        if(Shadow){ Targets=0; }
        var Blend=new PipelineColorBlendStateCreateInfo{ SType=StructureType.PipelineColorBlendStateCreateInfo,AttachmentCount=Targets,PAttachments=Blends };
        var States=stackalloc DynamicState[2]{ DynamicState.Viewport,DynamicState.Scissor };
        var Dynamic=new PipelineDynamicStateCreateInfo{ SType=StructureType.PipelineDynamicStateCreateInfo,DynamicStateCount=2,PDynamicStates=States };
        var Into=new PipelineRenderingCreateInfo{ SType=StructureType.PipelineRenderingCreateInfo,ColorAttachmentCount=Targets,PColorAttachmentFormats=Formats,DepthAttachmentFormat=DepthFormat };
        var Info=new GraphicsPipelineCreateInfo{ SType=StructureType.GraphicsPipelineCreateInfo,PNext=&Into,StageCount=2,PStages=Stages,PVertexInputState=&Input,PInputAssemblyState=&Assembly,PViewportState=&View,PRasterizationState=&Raster,
            PMultisampleState=&Samples,PDepthStencilState=&Test,PColorBlendState=&Blend,PDynamicState=&Dynamic,Layout=this.Layout };
        try{
            Check(this.Api.CreateGraphicsPipelines(this.Device,default,1,in Info,null,out var Made));
            this.Pipelines.Add((VertexEntry,PixelEntry),Made);
            return Made;
        }finally{
            this.Api.DestroyShaderModule(this.Device,VertexModule,null);
            this.Api.DestroyShaderModule(this.Device,PixelModule,null);
            SilkMarshal.Free(Names[0]);
            SilkMarshal.Free(Names[1]);
        }
    }

    private static Matrix4x4 ShadowCamera(Stage Stage){
        var Up=Vector3.UnitY;
        if(MathF.Abs(Vector3.Normalize(Stage.Sun).Y)>0.9f){ Up=Vector3.UnitZ; }
        return Matrix4x4.CreateLookAt(Vector3.Normalize(Stage.Sun)*ShadowDepth*0.5f,Vector3.Zero,Up)*Matrix4x4.CreateOrthographic(2f*ShadowRadius,2f*ShadowRadius,0f,ShadowDepth);
    }

    private static StageFrameConstants Constants(Stage Stage){
        var (ViewProjection,Depth)=Stage.Camera();
        Assert.True(Matrix4x4.Invert(ViewProjection,out var Inverse));
        StageFrameConstants Frame=new(){
            ViewProjection=ViewProjection,InverseViewProjection=Inverse,CameraPositionWS=new(Stage.Eye,0f),AmbientColor=new(Stage.Ambient,0f),
            FogParams0=new(Stage.FogDensity,0f,0f,0f),FogColor=new(Stage.FogColor,0f),ExposureParams=new(Stage.Exposure,0f,0f,0f),
            LightCounts=new(){ X=0,Y=-1,Z=1 },ForwardPlusGrid=new(){ X=1,Y=1,Z=Stage.Size },ViewportSize=new(Stage.Size,Stage.Size,1f/Stage.Size,1f/Stage.Size),
            DepthEncoding0=Depth.Packet0,DepthEncoding1=Depth.Packet1,CascadeDepthRanges=new(ShadowDepth),
        };
        Frame.DirectionalLights[0]=new(){ DirectionAndShadowBias=new(Vector3.Normalize(Stage.Sun),0.02f),ColorTimesIntensity=new(Stage.SunLight,0f) };
        if(Stage.SunShadow){ Frame.LightCounts.Y=0; }
        if(Stage.Lamp is not null){ Frame.LightCounts.X=1; }
        for(var Cascade=0;Cascade<4;Cascade++){
            Frame.CascadeViewProjection[Cascade]=ShadowCamera(Stage);
            Frame.CascadeSpheres[Cascade]=new(0f,0f,0f,ShadowRadius);
            Frame.CascadeUvScaleOffsets[Cascade]=new((float)TileSize/AtlasSize,(float)TileSize/AtlasSize,0f,0f);
        }
        return Frame;
    }

    internal StagePicture Draw(Stage Stage,Prop[]Props){
        lock(this.Gate){ return this.DrawLocked(Stage,Props); }
    }

    private StagePicture DrawLocked(Stage Stage,Prop[]Props){
        List<Block>Used=[];
        Block Keep<T>(ReadOnlySpan<T>Values,BufferUsageFlags Usage) where T:unmanaged{
            var Made=this.Upload(Values,Usage);
            Used.Add(Made);
            return Made;
        }
        var Instances=Props.Select((Prop,Index)=>new StageInstanceData{ World=Prop.World,EmissiveScale=1f,Material=(uint)Index }).ToArray();
        var Materials=Props.Select(static Prop=>StageMaterialData.Create(new(Prop.Color,1f),Prop.Roughness,0f,Prop.Glow,null,default,new(){ X=Prop.ColorTexture,Y=1 })).ToArray();
        var Surfaces=new StageSurfaceData[Props.Length];
        for(var Index=0;Index<Props.Length;Index++){
            if(Props[Index].Surface is{ }Surface){ Surfaces[Index]=StageSurfaceData.Create(Surface,0,0); }
        }
        var Lamp=new Vector4[6];
        if(Stage.Lamp is{ }Place){
            Lamp[0]=Place;
            Lamp[2]=new(Stage.LampLight,0f);
            Lamp[3]=new(0f,-1f,0f,0f);
        }
        const BufferUsageFlags Storage=BufferUsageFlags.StorageBufferBit;
        var Empty=Keep<uint>(new uint[256],Storage);
        var Contents=Buffers.ToDictionary(static Index=>Index,_=>Empty);
        Contents[105]=Keep<Vector4>(Lamp,Storage);
        Contents[106]=Keep<uint>([1,0],Storage);
        Contents[120]=Keep<StageInstanceData>(Instances,Storage);
        Contents[121]=Keep<StageMaterialData>(Materials,Storage);
        Contents[126]=Keep<StageSurfaceData>(Surfaces,Storage);
        var Frame=Keep<StageFrameConstants>([Constants(Stage)],BufferUsageFlags.UniformBufferBit);
        var Shadow=Keep<Matrix4x4>([ShadowCamera(Stage)],BufferUsageFlags.UniformBufferBit);
        var Shapes=Props.Select(static Prop=>Prop.Shape).Distinct().ToDictionary(static Shape=>Shape,Shape=>(Vertices:Keep<StageVirtualGeometryVertex>(Shape.Vertices,BufferUsageFlags.VertexBufferBit),Indices:Keep<uint>(Shape.Indices,BufferUsageFlags.IndexBufferBit)));
        var Sizes=stackalloc DescriptorPoolSize[4]{ new(DescriptorType.UniformBuffer,1024),new(DescriptorType.StorageBuffer,8192),new(DescriptorType.SampledImage,4096),new(DescriptorType.Sampler,1024) };
        var SetsInfo=new DescriptorPoolCreateInfo{ SType=StructureType.DescriptorPoolCreateInfo,MaxSets=256,PoolSizeCount=4,PPoolSizes=Sizes };
        Check(this.Api.CreateDescriptorPool(this.Device,in SetsInfo,null,out var Sets));
        var TextureSet=this.CreateSet(Sets,this.TextureLayout);
        for(var Index=0;Index<StageShader.TextureCount;Index++){ this.WriteImage(TextureSet,0,(uint)Index,this.Textures[Index].View,default,DescriptorType.SampledImage); }
        DescriptorSet Bind(Block Constants,int Instance){
            var Set=this.CreateSet(Sets,this.MainLayout);
            this.WriteBuffer(Set,0,Constants,DescriptorType.UniformBuffer);
            this.WriteBuffer(Set,1,Keep<StageDrawConstants>([new(){ Instance=(uint)Instance }],BufferUsageFlags.UniformBufferBit),DescriptorType.UniformBuffer);
            foreach(var Index in Buffers){ this.WriteBuffer(Set,Index,Contents[Index],DescriptorType.StorageBuffer); }
            foreach(var Index in Images){ this.WriteImage(Set,Index,0,this.Textures[0].View,default,DescriptorType.SampledImage); }
            this.WriteImage(Set,104,0,this.Atlas.View,default,DescriptorType.SampledImage);
            this.WriteImage(Set,200,0,default,this.Linear,DescriptorType.Sampler);
            this.WriteImage(Set,201,0,default,this.Compare,DescriptorType.Sampler);
            return Set;
        }
        void DrawOne(int Index,Block Constants,Pipeline Pipeline){
            var Bound=stackalloc DescriptorSet[2]{ Bind(Constants,Index),TextureSet };
            this.Api.CmdBindPipeline(this.Commands,PipelineBindPoint.Graphics,Pipeline);
            this.Api.CmdBindDescriptorSets(this.Commands,PipelineBindPoint.Graphics,this.Layout,0,2,Bound,0,null);
            var (Vertices,Indices)=Shapes[Props[Index].Shape];
            ulong Start=0;
            var Buffer=Vertices.Buffer;
            this.Api.CmdBindVertexBuffers(this.Commands,0,1,&Buffer,&Start);
            this.Api.CmdBindIndexBuffer(this.Commands,Indices.Buffer,0,IndexType.Uint32);
            this.Api.CmdDrawIndexed(this.Commands,(uint)Props[Index].Shape.Indices.Length,1,0,0,0);
        }
        var Read=this.CreateBlock(Stage.Size*Stage.Size*24,BufferUsageFlags.TransferDstBit);
        Used.Add(Read);
        this.Submit(()=>{
            this.Open(this.Atlas,null,null,TileSize);
            if(Stage.SunShadow){
                for(var Index=0;Index<Props.Length;Index++){ DrawOne(Index,Shadow,this.PipelineOf(StagePipelines.Shadow.VertexEntry,StagePipelines.Shadow.PixelEntry!,true)); }
            }
            this.Api.CmdEndRendering(this.Commands);
            this.Barrier(this.Atlas.Image,DepthFormat);
            this.Open(this.Depth,this.Color,this.Distance,Stage.Size);
            for(var Index=0;Index<Props.Length;Index++){
                if(Props[Index].ShadowOnly){ continue; }
                var Main=StagePipelines.Lit;
                if(Props[Index].Surface is not null){ Main=StagePipelines.SurfaceLit; }
                DrawOne(Index,Frame,this.PipelineOf(Main.VertexEntry,Props[Index].PixelEntry??Main.PixelEntry!,false));
            }
            if(StagePipelines.Outline(StagePipelines.Lit) is{ }Outline){
                for(var Index=0;Index<Props.Length;Index++){
                    if(!Props[Index].ShadowOnly&&Props[Index].Surface is{ DrawsOutline:true }){ DrawOne(Index,Frame,this.PipelineOf(Outline.VertexEntry,Outline.PixelEntry!,false)); }
                }
            }
            this.Api.CmdEndRendering(this.Commands);
            ulong Offset=0;
            foreach(var (Picture,Format,Bytes) in new[]{ (this.Color,ColorFormat,16),(this.Distance,DistanceFormat,4),(this.Depth,DepthFormat,4) }){
                this.Barrier(Picture.Image,Format);
                var Region=new BufferImageCopy{ BufferOffset=Offset,ImageSubresource=new(AspectOf(Format),0,0,1),ImageExtent=new(Stage.Size,Stage.Size,1) };
                this.Api.CmdCopyImageToBuffer(this.Commands,Picture.Image,ImageLayout.General,Read.Buffer,1,in Region);
                Offset+=(ulong)(Stage.Size*Stage.Size*Bytes);
            }
        });
        void*Pointer;
        Check(this.Api.MapMemory(this.Device,Read.Memory,0,Vk.WholeSize,0,&Pointer));
        const int Pixels=Stage.Size*Stage.Size;
        StagePicture Result=new(new Span<Vector4>(Pointer,Pixels).ToArray(),new Span<float>((byte*)Pointer+Pixels*16,Pixels).ToArray(),new Span<float>((byte*)Pointer+Pixels*20,Pixels).ToArray());
        this.Api.UnmapMemory(this.Device,Read.Memory);
        this.Api.DestroyDescriptorPool(this.Device,Sets,null);
        foreach(var Block in Used){ this.Free(Block); }
        return Result;
    }

    /// <summary>描き込み先を空にして開く。上が画面の上になるよう、縦を裏返した表示範囲を使う（Direct3D と同じ画素の並び）。</summary>
    private void Open(Picture Depth,Picture?Color,Picture?Distance,int Side){
        var Colors=stackalloc RenderingAttachmentInfo[2];
        Colors[0]=new(){ SType=StructureType.RenderingAttachmentInfo,ImageView=Color.GetValueOrDefault().View,ImageLayout=ImageLayout.General,LoadOp=AttachmentLoadOp.Clear,StoreOp=AttachmentStoreOp.Store };
        Colors[1]=Colors[0] with{ ImageView=Distance.GetValueOrDefault().View };
        var Deep=new RenderingAttachmentInfo{ SType=StructureType.RenderingAttachmentInfo,ImageView=Depth.View,ImageLayout=ImageLayout.General,LoadOp=AttachmentLoadOp.Clear,StoreOp=AttachmentStoreOp.Store,ClearValue=new(){ DepthStencil=new(1f,0) } };
        var Area=new Rect2D(new(0,0),new((uint)Side,(uint)Side));
        uint Targets=2;
        if(Color is null){ Targets=0; }
        var Info=new RenderingInfo{ SType=StructureType.RenderingInfo,RenderArea=Area,LayerCount=1,ColorAttachmentCount=Targets,PColorAttachments=Colors,PDepthAttachment=&Deep };
        this.Api.CmdBeginRendering(this.Commands,in Info);
        var View=new Viewport(0f,Side,Side,-Side,0f,1f);
        this.Api.CmdSetViewport(this.Commands,0,1,in View);
        this.Api.CmdSetScissor(this.Commands,0,1,in Area);
    }

    private DescriptorSet CreateSet(DescriptorPool Sets,DescriptorSetLayout Shape){
        var Info=new DescriptorSetAllocateInfo{ SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=Sets,DescriptorSetCount=1,PSetLayouts=&Shape };
        Check(this.Api.AllocateDescriptorSets(this.Device,in Info,out var Set));
        return Set;
    }
    private void WriteBuffer(DescriptorSet Set,uint Binding,Block Block,DescriptorType Kind){
        var Range=new DescriptorBufferInfo(Block.Buffer,0,Vk.WholeSize);
        var Write=new WriteDescriptorSet{ SType=StructureType.WriteDescriptorSet,DstSet=Set,DstBinding=Binding,DescriptorCount=1,DescriptorType=Kind,PBufferInfo=&Range };
        this.Api.UpdateDescriptorSets(this.Device,1,in Write,0,null);
    }
    private void WriteImage(DescriptorSet Set,uint Binding,uint Element,ImageView View,Sampler Sampler,DescriptorType Kind){
        var Info=new DescriptorImageInfo(Sampler,View,ImageLayout.General);
        var Write=new WriteDescriptorSet{ SType=StructureType.WriteDescriptorSet,DstSet=Set,DstBinding=Binding,DstArrayElement=Element,DescriptorCount=1,DescriptorType=Kind,PImageInfo=&Info };
        this.Api.UpdateDescriptorSets(this.Device,1,in Write,0,null);
    }

    private void DestroyPicture(Picture Picture){
        this.Api.DestroyImageView(this.Device,Picture.View,null);
        this.Api.DestroyImage(this.Device,Picture.Image,null);
        this.Api.FreeMemory(this.Device,Picture.Memory,null);
    }

    public void Dispose(){
        lock(this.Gate){
            if(this.Disposed){ return; }
            this.Disposed=true;
            this.Api.DeviceWaitIdle(this.Device);
            foreach(var Pipeline in this.Pipelines.Values){ this.Api.DestroyPipeline(this.Device,Pipeline,null); }
            this.Pipelines.Clear();
            foreach(var Texture in this.Textures){ this.DestroyPicture(Texture); }
            this.DestroyPicture(this.Atlas);
            this.DestroyPicture(this.Depth);
            this.DestroyPicture(this.Distance);
            this.DestroyPicture(this.Color);
            this.Api.DestroySampler(this.Device,this.Compare,null);
            this.Api.DestroySampler(this.Device,this.Linear,null);
            this.Api.DestroyPipelineLayout(this.Device,this.Layout,null);
            this.Api.DestroyDescriptorSetLayout(this.Device,this.TextureLayout,null);
            this.Api.DestroyDescriptorSetLayout(this.Device,this.MainLayout,null);
            this.Api.DestroyCommandPool(this.Device,this.Pool,null);
            this.Api.DestroyDevice(this.Device,null);
            this.Api.DestroyInstance(this.Instance,null);
            this.Api.Dispose();
        }
    }
}
