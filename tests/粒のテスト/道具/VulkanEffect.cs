using System.Runtime.InteropServices;
using CSharpGameEngine.Kernels;
using CSharpGameEngine.Kernels.Tests;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using VkBuffer=Silk.NET.Vulkan.Buffer;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>HLSL と GLSL を SPIR-V に直し、Vulkan で動かす。計算 1 つごとに送って待つので、遅いが順番は確実である。</summary>
internal sealed unsafe class VulkanEffect:EffectGpu {
    private readonly Vk Api=Vk.GetApi();
    private readonly KernelLanguage Language;
    private readonly Instance Instance;
    private readonly Device Device;
    private readonly Queue Queue;
    private readonly uint MemoryType;
    private readonly CommandPool Pool;
    private readonly CommandBuffer Commands;
    private readonly DescriptorSetLayout SetLayout;
    private readonly PipelineLayout Layout;
    private readonly DescriptorPool SetPool;
    private readonly DescriptorSet Set;
    private readonly (VkBuffer Buffer,DeviceMemory Memory,uint Words)[]Slots=new (VkBuffer,DeviceMemory,uint)[Count];
    private readonly Dictionary<EffectKernel,Pipeline>Pipelines=[];

    private static void Check(Result Result)=>Assert.True(Result==Result.Success,"Vulkan: "+Result);

    internal VulkanEffect(EffectProgram Program,KernelLanguage Language):base(Program){
        this.Language=Language;
        var Application=new ApplicationInfo{ SType=StructureType.ApplicationInfo,ApiVersion=Vk.Version11 };
        var InstanceInfo=new InstanceCreateInfo{ SType=StructureType.InstanceCreateInfo,PApplicationInfo=&Application };
        Check(this.Api.CreateInstance(in InstanceInfo,null,out this.Instance));
        uint Found=1;
        PhysicalDevice First;
        var Answer=this.Api.EnumeratePhysicalDevices(this.Instance,&Found,&First);
        Assert.True(Answer is Result.Success or Result.Incomplete&&Found==1,"Vulkan の動く GPU がありません: "+Answer);
        uint Families=0;
        this.Api.GetPhysicalDeviceQueueFamilyProperties(First,&Families,null);
        var Properties=new QueueFamilyProperties[Families];
        fixed(QueueFamilyProperties*Pointer=Properties){ this.Api.GetPhysicalDeviceQueueFamilyProperties(First,&Families,Pointer); }
        var Family=(uint)Array.FindIndex(Properties,static Item=>(Item.QueueFlags&QueueFlags.ComputeBit)!=0);
        var Priority=1f;
        var QueueInfo=new DeviceQueueCreateInfo{ SType=StructureType.DeviceQueueCreateInfo,QueueFamilyIndex=Family,QueueCount=1,PQueuePriorities=&Priority };
        var DeviceInfo=new DeviceCreateInfo{ SType=StructureType.DeviceCreateInfo,QueueCreateInfoCount=1,PQueueCreateInfos=&QueueInfo };
        Check(this.Api.CreateDevice(First,in DeviceInfo,null,out this.Device));
        this.Api.GetDeviceQueue(this.Device,Family,0,out this.Queue);
        this.Api.GetPhysicalDeviceMemoryProperties(First,out var Kinds);
        const MemoryPropertyFlags Shared=MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit;
        while((Kinds.MemoryTypes[(int)this.MemoryType].PropertyFlags&Shared)!=Shared){ this.MemoryType++; }
        var PoolInfo=new CommandPoolCreateInfo{ SType=StructureType.CommandPoolCreateInfo,QueueFamilyIndex=Family,Flags=CommandPoolCreateFlags.ResetCommandBufferBit };
        Check(this.Api.CreateCommandPool(this.Device,in PoolInfo,null,out this.Pool));
        var CommandInfo=new CommandBufferAllocateInfo{ SType=StructureType.CommandBufferAllocateInfo,CommandPool=this.Pool,Level=CommandBufferLevel.Primary,CommandBufferCount=1 };
        Check(this.Api.AllocateCommandBuffers(this.Device,in CommandInfo,out this.Commands));
        var Bindings=stackalloc DescriptorSetLayoutBinding[Count];
        for(var Index=0;Index<Count;Index++){ Bindings[Index]=new(){ Binding=(uint)Index,DescriptorType=KindOf(Index),DescriptorCount=1,StageFlags=ShaderStageFlags.ComputeBit }; }
        var LayoutInfo=new DescriptorSetLayoutCreateInfo{ SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=Count,PBindings=Bindings };
        Check(this.Api.CreateDescriptorSetLayout(this.Device,in LayoutInfo,null,out this.SetLayout));
        var Used=this.SetLayout;
        var PipelineLayoutInfo=new PipelineLayoutCreateInfo{ SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=1,PSetLayouts=&Used };
        Check(this.Api.CreatePipelineLayout(this.Device,in PipelineLayoutInfo,null,out this.Layout));
        var Sizes=stackalloc DescriptorPoolSize[2];
        Sizes[0]=new(DescriptorType.UniformBuffer,1);
        Sizes[1]=new(DescriptorType.StorageBuffer,Count-1);
        var SetPoolInfo=new DescriptorPoolCreateInfo{ SType=StructureType.DescriptorPoolCreateInfo,MaxSets=1,PoolSizeCount=2,PPoolSizes=Sizes };
        Check(this.Api.CreateDescriptorPool(this.Device,in SetPoolInfo,null,out this.SetPool));
        var SetInfo=new DescriptorSetAllocateInfo{ SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=this.SetPool,DescriptorSetCount=1,PSetLayouts=&Used };
        Check(this.Api.AllocateDescriptorSets(this.Device,in SetInfo,out this.Set));
    }
    private static DescriptorType KindOf(int Slot){
        if(Slot==Parameters){ return DescriptorType.UniformBuffer; }
        return DescriptorType.StorageBuffer;
    }

    private protected override void Create(int Slot,uint Words,bool Keep=false){
        if(this.Slots[Slot].Words==Words){ return; }
        this.Free(Slot);
        var Usage=BufferUsageFlags.StorageBufferBit;
        if(Slot==Parameters){ Usage=BufferUsageFlags.UniformBufferBit; }
        if(Slot==Args){ Usage|=BufferUsageFlags.IndirectBufferBit; }
        var Info=new BufferCreateInfo{ SType=StructureType.BufferCreateInfo,Size=Words*4ul,Usage=Usage };
        Check(this.Api.CreateBuffer(this.Device,in Info,null,out var Buffer));
        this.Api.GetBufferMemoryRequirements(this.Device,Buffer,out var Needs);
        var Allocation=new MemoryAllocateInfo{ SType=StructureType.MemoryAllocateInfo,AllocationSize=Needs.Size,MemoryTypeIndex=this.MemoryType };
        Check(this.Api.AllocateMemory(this.Device,in Allocation,null,out var Memory));
        Check(this.Api.BindBufferMemory(this.Device,Buffer,Memory,0));
        this.Slots[Slot]=(Buffer,Memory,Words);
        // 前の中身が残っていても困らないことを確かめるため、ごみで埋めておく。
        this.Mapped(Slot).Fill(0xCDCDCDCDu);
        this.Api.UnmapMemory(this.Device,Memory);
        var Range=new DescriptorBufferInfo(Buffer,0,Vk.WholeSize);
        var Write=new WriteDescriptorSet{ SType=StructureType.WriteDescriptorSet,DstSet=this.Set,DstBinding=(uint)Slot,DescriptorCount=1,DescriptorType=KindOf(Slot),PBufferInfo=&Range };
        this.Api.UpdateDescriptorSets(this.Device,1,in Write,0,null);
    }
    private void Free(int Slot){
        if(this.Slots[Slot].Words==0){ return; }
        this.Api.DestroyBuffer(this.Device,this.Slots[Slot].Buffer,null);
        this.Api.FreeMemory(this.Device,this.Slots[Slot].Memory,null);
        this.Slots[Slot]=default;
    }
    private Span<uint>Mapped(int Slot){
        void*Pointer;
        Check(this.Api.MapMemory(this.Device,this.Slots[Slot].Memory,0,Vk.WholeSize,0,&Pointer));
        return new(Pointer,(int)this.Slots[Slot].Words);
    }
    private protected override void Write(int Slot,ReadOnlySpan<uint>Words){
        Words.CopyTo(this.Mapped(Slot));
        this.Api.UnmapMemory(this.Device,this.Slots[Slot].Memory);
    }
    private protected override uint[]Read(int Slot){
        var Result=this.Mapped(Slot).ToArray();
        this.Api.UnmapMemory(this.Device,this.Slots[Slot].Memory);
        return Result;
    }

    private protected override void Dispatch(EffectKernel Kernel,uint Groups)=>this.Submit(Kernel,()=>this.Api.CmdDispatch(this.Commands,Groups,1,1));
    private protected override void DispatchIndirect(EffectKernel Kernel,uint ArgsWord)=>this.Submit(Kernel,()=>this.Api.CmdDispatchIndirect(this.Commands,this.Slots[Args].Buffer,ArgsWord*4ul));
    private void Submit(EffectKernel Kernel,Action Record){
        if(!this.Pipelines.TryGetValue(Kernel,out var Pipeline)){
            Pipeline=this.Compile(SourceOf(Kernel,this.Language));
            this.Pipelines.Add(Kernel,Pipeline);
        }
        var Begin=new CommandBufferBeginInfo{ SType=StructureType.CommandBufferBeginInfo };
        Check(this.Api.BeginCommandBuffer(this.Commands,in Begin));
        var Bound=this.Set;
        this.Api.CmdBindDescriptorSets(this.Commands,PipelineBindPoint.Compute,this.Layout,0,1,in Bound,0,null);
        this.Api.CmdBindPipeline(this.Commands,PipelineBindPoint.Compute,Pipeline);
        Record();
        var Barrier=new MemoryBarrier{ SType=StructureType.MemoryBarrier,SrcAccessMask=AccessFlags.ShaderWriteBit,DstAccessMask=AccessFlags.HostReadBit|AccessFlags.HostWriteBit };
        this.Api.CmdPipelineBarrier(this.Commands,PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.HostBit,0,1,in Barrier,0,null,0,null);
        Check(this.Api.EndCommandBuffer(this.Commands));
        var Sent=this.Commands;
        var Info=new SubmitInfo{ SType=StructureType.SubmitInfo,CommandBufferCount=1,PCommandBuffers=&Sent };
        Check(this.Api.QueueSubmit(this.Queue,1,in Info,default));
        Check(this.Api.QueueWaitIdle(this.Queue));
    }

    private Pipeline Compile(string Source){
        byte[]Code;
        if(this.Language==KernelLanguage.Hlsl){
            // Windows で使う形にも、警告なしで翻訳できること。
            ShaderTools.Dxil(Source);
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
                    SType=StructureType.ComputePipelineCreateInfo,Layout=this.Layout,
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

    public override void Dispose(){
        foreach(var Pipeline in this.Pipelines.Values){ this.Api.DestroyPipeline(this.Device,Pipeline,null); }
        for(var Slot=0;Slot<Count;Slot++){ this.Free(Slot); }
        this.Api.DestroyDescriptorPool(this.Device,this.SetPool,null);
        this.Api.DestroyPipelineLayout(this.Device,this.Layout,null);
        this.Api.DestroyDescriptorSetLayout(this.Device,this.SetLayout,null);
        this.Api.DestroyCommandPool(this.Device,this.Pool,null);
        this.Api.DestroyDevice(this.Device,null);
        this.Api.DestroyInstance(this.Instance,null);
    }
}
