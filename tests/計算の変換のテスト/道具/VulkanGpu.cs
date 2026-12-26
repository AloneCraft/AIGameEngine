using System.Runtime.InteropServices;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using VkBuffer=Silk.NET.Vulkan.Buffer;

namespace CSharpGameEngine.Kernels.Tests;

/// <summary>HLSL と GLSL を SPIR-V に直し、Vulkan で動かす。</summary>
internal sealed unsafe class VulkanGpu:Gpu {
    private readonly Vk Api=Vk.GetApi();
    private readonly PhysicalDevice Physical;
    private readonly Device Device;
    private readonly Queue Queue;
    private readonly uint Family;
    private readonly uint MemoryType;
    private readonly CommandPool Pool;

    internal VulkanGpu(){
        var Application=new ApplicationInfo{ SType=StructureType.ApplicationInfo,ApiVersion=Vk.Version11 };
        var InstanceInfo=new InstanceCreateInfo{ SType=StructureType.InstanceCreateInfo,PApplicationInfo=&Application };
        Check(this.Api.CreateInstance(in InstanceInfo,null,out var Instance));
        uint Count=1;
        PhysicalDevice First;
        // 1 つ目だけを使うので、残りがあるという返事（Incomplete）も成功とみなす。
        var Found=this.Api.EnumeratePhysicalDevices(Instance,&Count,&First);
        Assert.True(Found is Result.Success or Result.Incomplete&&Count==1,"Vulkan の動く GPU がありません: "+Found);
        this.Physical=First;
        uint Families=0;
        this.Api.GetPhysicalDeviceQueueFamilyProperties(First,&Families,null);
        var Properties=new QueueFamilyProperties[Families];
        fixed(QueueFamilyProperties*Pointer=Properties){ this.Api.GetPhysicalDeviceQueueFamilyProperties(First,&Families,Pointer); }
        this.Family=(uint)Array.FindIndex(Properties,static Item=>(Item.QueueFlags&QueueFlags.ComputeBit)!=0);
        var Priority=1f;
        var QueueInfo=new DeviceQueueCreateInfo{ SType=StructureType.DeviceQueueCreateInfo,QueueFamilyIndex=this.Family,QueueCount=1,PQueuePriorities=&Priority };
        var DeviceInfo=new DeviceCreateInfo{ SType=StructureType.DeviceCreateInfo,QueueCreateInfoCount=1,PQueueCreateInfos=&QueueInfo };
        Check(this.Api.CreateDevice(First,in DeviceInfo,null,out this.Device));
        this.Api.GetDeviceQueue(this.Device,this.Family,0,out this.Queue);
        this.Api.GetPhysicalDeviceMemoryProperties(First,out var Kinds);
        const MemoryPropertyFlags Shared=MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit;
        while((Kinds.MemoryTypes[(int)this.MemoryType].PropertyFlags&Shared)!=Shared){ this.MemoryType++; }
        var PoolInfo=new CommandPoolCreateInfo{ SType=StructureType.CommandPoolCreateInfo,QueueFamilyIndex=this.Family };
        Check(this.Api.CreateCommandPool(this.Device,in PoolInfo,null,out this.Pool));
    }

    private static void Check(Result Result)=>Assert.True(Result==Result.Success,"Vulkan: "+Result);

    protected override GpuMemory Run(string[]Sources,KernelLanguage Language,uint[]Parameters,GpuMemory Memory,int Groups,int Steps){
        uint[][]Contents=[Parameters,Memory.Data,Memory.Cells,Memory.Drawn];
        var Buffers=stackalloc VkBuffer[4];
        var Memories=stackalloc DeviceMemory[4];
        var Bindings=stackalloc DescriptorSetLayoutBinding[4];
        for(var Index=0;Index<4;Index++){
            var (Usage,Kind)=(BufferUsageFlags.StorageBufferBit,DescriptorType.StorageBuffer);
            if(Index==0){ (Usage,Kind)=(BufferUsageFlags.UniformBufferBit,DescriptorType.UniformBuffer); }
            var BufferInfo=new BufferCreateInfo{ SType=StructureType.BufferCreateInfo,Size=(ulong)Contents[Index].Length*4,Usage=Usage };
            Check(this.Api.CreateBuffer(this.Device,in BufferInfo,null,out Buffers[Index]));
            this.Api.GetBufferMemoryRequirements(this.Device,Buffers[Index],out var Needs);
            var Allocation=new MemoryAllocateInfo{ SType=StructureType.MemoryAllocateInfo,AllocationSize=Needs.Size,MemoryTypeIndex=this.MemoryType };
            Check(this.Api.AllocateMemory(this.Device,in Allocation,null,out Memories[Index]));
            Check(this.Api.BindBufferMemory(this.Device,Buffers[Index],Memories[Index],0));
            this.Mapped(Memories[Index],Contents[Index].Length,Contents[Index],static (Words,Target)=>Words.CopyTo(Target));
            Bindings[Index]=new(){ Binding=(uint)Index,DescriptorType=Kind,DescriptorCount=1,StageFlags=ShaderStageFlags.ComputeBit };
        }
        var LayoutInfo=new DescriptorSetLayoutCreateInfo{ SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=4,PBindings=Bindings };
        Check(this.Api.CreateDescriptorSetLayout(this.Device,in LayoutInfo,null,out var SetLayout));
        var PipelineLayoutInfo=new PipelineLayoutCreateInfo{ SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=1,PSetLayouts=&SetLayout };
        Check(this.Api.CreatePipelineLayout(this.Device,in PipelineLayoutInfo,null,out var Layout));
        var Sizes=stackalloc DescriptorPoolSize[2];
        Sizes[0]=new(DescriptorType.UniformBuffer,1);
        Sizes[1]=new(DescriptorType.StorageBuffer,3);
        var SetPoolInfo=new DescriptorPoolCreateInfo{ SType=StructureType.DescriptorPoolCreateInfo,MaxSets=1,PoolSizeCount=2,PPoolSizes=Sizes };
        Check(this.Api.CreateDescriptorPool(this.Device,in SetPoolInfo,null,out var SetPool));
        var SetInfo=new DescriptorSetAllocateInfo{ SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=SetPool,DescriptorSetCount=1,PSetLayouts=&SetLayout };
        Check(this.Api.AllocateDescriptorSets(this.Device,in SetInfo,out var Set));
        for(var Index=0;Index<4;Index++){
            var Range=new DescriptorBufferInfo(Buffers[Index],0,Vk.WholeSize);
            var Write=new WriteDescriptorSet{ SType=StructureType.WriteDescriptorSet,DstSet=Set,DstBinding=(uint)Index,DescriptorCount=1,DescriptorType=Bindings[Index].DescriptorType,PBufferInfo=&Range };
            this.Api.UpdateDescriptorSets(this.Device,1,in Write,0,null);
        }
        var Pipelines=Array.ConvertAll(Sources,Source=>this.Compile(Source,Language,Layout));
        var CommandInfo=new CommandBufferAllocateInfo{ SType=StructureType.CommandBufferAllocateInfo,CommandPool=this.Pool,Level=CommandBufferLevel.Primary,CommandBufferCount=1 };
        Check(this.Api.AllocateCommandBuffers(this.Device,in CommandInfo,out var Commands));
        var Begin=new CommandBufferBeginInfo{ SType=StructureType.CommandBufferBeginInfo };
        Check(this.Api.BeginCommandBuffer(Commands,in Begin));
        this.Api.CmdBindDescriptorSets(Commands,PipelineBindPoint.Compute,Layout,0,1,in Set,0,null);
        for(var Step=0;Step<Steps;Step++){
            foreach(var Pipeline in Pipelines){
                this.Api.CmdBindPipeline(Commands,PipelineBindPoint.Compute,Pipeline);
                this.Api.CmdDispatch(Commands,(uint)Groups,1,1);
                var Barrier=new MemoryBarrier{ SType=StructureType.MemoryBarrier,SrcAccessMask=AccessFlags.ShaderWriteBit,DstAccessMask=AccessFlags.ShaderReadBit|AccessFlags.ShaderWriteBit|AccessFlags.HostReadBit };
                this.Api.CmdPipelineBarrier(Commands,PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.ComputeShaderBit|PipelineStageFlags.HostBit,0,1,in Barrier,0,null,0,null);
            }
        }
        Check(this.Api.EndCommandBuffer(Commands));
        var Submit=new SubmitInfo{ SType=StructureType.SubmitInfo,CommandBufferCount=1,PCommandBuffers=&Commands };
        Check(this.Api.QueueSubmit(this.Queue,1,in Submit,default));
        Check(this.Api.QueueWaitIdle(this.Queue));
        for(var Index=1;Index<4;Index++){ this.Mapped(Memories[Index],Contents[Index].Length,Contents[Index],static (Words,Source)=>Source.CopyTo(Words)); }
        this.Api.FreeCommandBuffers(this.Device,this.Pool,1,in Commands);
        foreach(var Pipeline in Pipelines){ this.Api.DestroyPipeline(this.Device,Pipeline,null); }
        this.Api.DestroyDescriptorPool(this.Device,SetPool,null);
        this.Api.DestroyPipelineLayout(this.Device,Layout,null);
        this.Api.DestroyDescriptorSetLayout(this.Device,SetLayout,null);
        for(var Index=0;Index<4;Index++){
            this.Api.DestroyBuffer(this.Device,Buffers[Index],null);
            this.Api.FreeMemory(this.Device,Memories[Index],null);
        }
        return Memory;
    }

    private delegate void Copy(uint[]Words,Span<uint>Mapped);
    private void Mapped(DeviceMemory Memory,int Length,uint[]Words,Copy Copy){
        void*Pointer;
        Check(this.Api.MapMemory(this.Device,Memory,0,Vk.WholeSize,0,&Pointer));
        Copy(Words,new Span<uint>(Pointer,Length));
        this.Api.UnmapMemory(this.Device,Memory);
    }

    private Pipeline Compile(string Source,KernelLanguage Language,PipelineLayout Layout){
        byte[]Code;
        if(Language==KernelLanguage.Hlsl){
            Code=ShaderTools.HlslToSpirv(Source);
        }else{
            Code=ShaderTools.GlslToSpirv(Source);
        }
        var Name=(byte*)SilkMarshal.StringToPtr("main");
        try{
            fixed(uint*Words=MemoryMarshal.Cast<byte,uint>(Code)){
                var ModuleInfo=new ShaderModuleCreateInfo{ SType=StructureType.ShaderModuleCreateInfo,CodeSize=(nuint)Code.Length,PCode=Words };
                Check(this.Api.CreateShaderModule(this.Device,in ModuleInfo,null,out var Module));
                var Info=new ComputePipelineCreateInfo{
                    SType=StructureType.ComputePipelineCreateInfo,Layout=Layout,
                    Stage=new(){ SType=StructureType.PipelineShaderStageCreateInfo,Stage=ShaderStageFlags.ComputeBit,Module=Module,PName=Name }
                };
                Check(this.Api.CreateComputePipelines(this.Device,default,1,in Info,null,out var Pipeline));
                this.Api.DestroyShaderModule(this.Device,Module,null);
                return Pipeline;
            }
        }finally{
            SilkMarshal.Free((nint)Name);
        }
    }
}
