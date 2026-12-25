using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Kernels.Tests;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using VkBuffer=Silk.NET.Vulkan.Buffer;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>前からある煙の箱（<c>GasVolume.hlsl</c>）を、そのままの文で Vulkan で動かす。新しい煙と比べるために使う。</summary>
internal sealed unsafe class GasReference:IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    internal struct Settings {
        internal fixed uint Cells[4];
        internal Vector4 SizeAndStep;
        internal Vector4 Motion;
        internal Vector4 Look;
        internal Vector4 Fire;
        internal Vector4 Sun;
        internal Vector4 Clock;
        internal Source First;
        internal Source Second;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Source {
        /// <summary>箱の中の場所（0～1）と、箱の高さに対する半径。</summary>
        internal Vector4 PositionAndRadius;
        internal Vector4 Amounts;
        internal Vector4 Velocity;
    }
    private const int Buffers=6;
    /// <summary>置き場は、速さ 2 つ、煙 2 つ、圧力、描く値、箱の値、段の番号の順。</summary>
    private const int VolumeSlot=6,StepSlot=7,Slots=8;
    private readonly Vk Api=Vk.GetApi();
    private readonly Instance Instance;
    private readonly Device Device;
    private readonly Queue Queue;
    private readonly CommandPool Pool;
    private readonly CommandBuffer Commands;
    private readonly DescriptorSetLayout SetLayout;
    private readonly PipelineLayout Layout;
    private readonly DescriptorPool SetPool;
    private readonly DescriptorSet Set;
    private readonly Pipeline Pipeline;
    private readonly (VkBuffer Buffer,DeviceMemory Memory,ulong Bytes)[]Places=new (VkBuffer,DeviceMemory,ulong)[Slots];
    private readonly Vector3 Counts;
    private readonly int Count;
    private Settings Values;
    private ulong Serial;

    private static void Check(Result Result)=>Assert.True(Result==Result.Success,"Vulkan: "+Result);

    internal GasReference(Settings Values){
        this.Values=Values;
        this.Counts=new(Values.Cells[0],Values.Cells[1],Values.Cells[2]);
        this.Count=(int)(Values.Cells[0]*Values.Cells[1]*Values.Cells[2]);
        var Application=new ApplicationInfo{ SType=StructureType.ApplicationInfo,ApiVersion=Vk.Version11 };
        var InstanceInfo=new InstanceCreateInfo{ SType=StructureType.InstanceCreateInfo,PApplicationInfo=&Application };
        Check(this.Api.CreateInstance(in InstanceInfo,null,out this.Instance));
        uint Found=1;
        PhysicalDevice First;
        Assert.True(this.Api.EnumeratePhysicalDevices(this.Instance,&Found,&First) is Result.Success or Result.Incomplete&&Found==1);
        var Priority=1f;
        var QueueInfo=new DeviceQueueCreateInfo{ SType=StructureType.DeviceQueueCreateInfo,QueueCount=1,PQueuePriorities=&Priority };
        var DeviceInfo=new DeviceCreateInfo{ SType=StructureType.DeviceCreateInfo,QueueCreateInfoCount=1,PQueueCreateInfos=&QueueInfo };
        Check(this.Api.CreateDevice(First,in DeviceInfo,null,out this.Device));
        this.Api.GetDeviceQueue(this.Device,0,0,out this.Queue);
        var PoolInfo=new CommandPoolCreateInfo{ SType=StructureType.CommandPoolCreateInfo,Flags=CommandPoolCreateFlags.ResetCommandBufferBit };
        Check(this.Api.CreateCommandPool(this.Device,in PoolInfo,null,out this.Pool));
        var CommandInfo=new CommandBufferAllocateInfo{ SType=StructureType.CommandBufferAllocateInfo,CommandPool=this.Pool,Level=CommandBufferLevel.Primary,CommandBufferCount=1 };
        Check(this.Api.AllocateCommandBuffers(this.Device,in CommandInfo,out this.Commands));
        static DescriptorType KindOf(int Slot)=>Slot<Buffers?DescriptorType.StorageBuffer:DescriptorType.UniformBuffer;
        var Bindings=stackalloc DescriptorSetLayoutBinding[Slots];
        for(var Slot=0;Slot<Slots;Slot++){ Bindings[Slot]=new(){ Binding=(uint)Slot,DescriptorType=KindOf(Slot),DescriptorCount=1,StageFlags=ShaderStageFlags.ComputeBit }; }
        var LayoutInfo=new DescriptorSetLayoutCreateInfo{ SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=Slots,PBindings=Bindings };
        Check(this.Api.CreateDescriptorSetLayout(this.Device,in LayoutInfo,null,out this.SetLayout));
        var Used=this.SetLayout;
        var PipelineLayoutInfo=new PipelineLayoutCreateInfo{ SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=1,PSetLayouts=&Used };
        Check(this.Api.CreatePipelineLayout(this.Device,in PipelineLayoutInfo,null,out this.Layout));
        var Sizes=stackalloc DescriptorPoolSize[2];
        Sizes[0]=new(DescriptorType.StorageBuffer,Buffers);
        Sizes[1]=new(DescriptorType.UniformBuffer,Slots-Buffers);
        var SetPoolInfo=new DescriptorPoolCreateInfo{ SType=StructureType.DescriptorPoolCreateInfo,MaxSets=1,PoolSizeCount=2,PPoolSizes=Sizes };
        Check(this.Api.CreateDescriptorPool(this.Device,in SetPoolInfo,null,out this.SetPool));
        var SetInfo=new DescriptorSetAllocateInfo{ SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=this.SetPool,DescriptorSetCount=1,PSetLayouts=&Used };
        Check(this.Api.AllocateDescriptorSets(this.Device,in SetInfo,out this.Set));
        this.Pipeline=this.Compile();
        this.Api.GetPhysicalDeviceMemoryProperties(First,out var Kinds);
        const MemoryPropertyFlags Shared=MemoryPropertyFlags.HostVisibleBit|MemoryPropertyFlags.HostCoherentBit;
        var Kind=0u;
        while((Kinds.MemoryTypes[(int)Kind].PropertyFlags&Shared)!=Shared){ Kind++; }
        var Bytes=(ulong)this.Count*8ul;
        ReadOnlySpan<ulong>Rooms=[Bytes*2ul,Bytes*2ul,Bytes,Bytes,Bytes,Bytes,1024ul,16ul];
        for(var Slot=0;Slot<Slots;Slot++){
            var Info=new BufferCreateInfo{ SType=StructureType.BufferCreateInfo,Size=Rooms[Slot],Usage=BufferUsageFlags.StorageBufferBit|BufferUsageFlags.UniformBufferBit };
            Check(this.Api.CreateBuffer(this.Device,in Info,null,out var Buffer));
            this.Api.GetBufferMemoryRequirements(this.Device,Buffer,out var Needs);
            var Allocation=new MemoryAllocateInfo{ SType=StructureType.MemoryAllocateInfo,AllocationSize=Needs.Size,MemoryTypeIndex=Kind };
            Check(this.Api.AllocateMemory(this.Device,in Allocation,null,out var Memory));
            Check(this.Api.BindBufferMemory(this.Device,Buffer,Memory,0));
            this.Places[Slot]=(Buffer,Memory,Rooms[Slot]);
        }
    }
    /// <summary>1 刻み進める。順番は <c>StageGpuEffects.RecordVolume</c> と同じ。</summary>
    /// <param name="Rounds">圧力をならす回数。</param>
    internal void Advance(uint Rounds=40u){
        this.Serial++;
        // 新しい煙の最初の刻みは、時刻 0 で動く。
        this.Values.Clock=new((this.Serial-1ul)*this.Values.SizeAndStep.W,this.Serial==1ul?1f:0f,0f,0f);
        this.Write(VolumeSlot,MemoryMarshal.AsBytes(new ReadOnlySpan<Settings>(in this.Values)));
        if(this.Serial==1ul){
            // 初めの 1 回は、置き場を 0 にするだけなので、もう 1 度呼んで、同じ刻みを進める。
            this.Bind([0,1,2,3,4,5]);
            this.Run(0u,0u);
            this.Bind([1,0,3,2,4,5]);
            this.Run(0u,0u);
            this.Values.Clock.Y=0f;
            this.Write(VolumeSlot,MemoryMarshal.AsBytes(new ReadOnlySpan<Settings>(in this.Values)));
        }
        this.Bind([0,1,2,3,4,5]);
        this.Run(0u,0u);
        this.Bind([1,0,3,2,4,5]);
        this.Run(1u,0u);
        this.Bind([0,1,3,2,4,5]);
        this.Run(2u,0u);
        for(var Round=0u;Round<Rounds;Round++){ this.Run(3u,Round&1u); }
        this.Run(4u,0u);
        this.Run(5u,0u);
        (this.Places[0],this.Places[1])=(this.Places[1],this.Places[0]);
        (this.Places[2],this.Places[3])=(this.Places[3],this.Places[2]);
    }
    /// <summary>目ごとの速さ。番号の順。</summary>
    internal Vector3[]Flow()=>[..this.Read<Vector4>(0).Select(static Item=>new Vector3(Item.X,Item.Y,Item.Z))];
    /// <summary>目ごとの、煙の濃さと熱さ。</summary>
    internal Vector2[]Gas()=>this.Read<Vector2>(2);
    /// <summary>描く値。濃さ、熱さ、光の届き方。</summary>
    internal Vector3[]Shown(){
        var Halves=this.Read<Half>(5);
        return [..Enumerable.Range(0,this.Count).Select(Index=>new Vector3((float)Halves[Index*4],(float)Halves[Index*4+1],(float)Halves[Index*4+2]))];
    }

    private T[]Read<T>(int Slot) where T:unmanaged {
        void*Pointer;
        Check(this.Api.MapMemory(this.Device,this.Places[Slot].Memory,0,Vk.WholeSize,0,&Pointer));
        var Result=new ReadOnlySpan<T>(Pointer,(int)(this.Places[Slot].Bytes/(ulong)sizeof(T))).ToArray();
        this.Api.UnmapMemory(this.Device,this.Places[Slot].Memory);
        return Result;
    }
    private void Write(int Slot,ReadOnlySpan<byte>Bytes){
        void*Pointer;
        Check(this.Api.MapMemory(this.Device,this.Places[Slot].Memory,0,Vk.WholeSize,0,&Pointer));
        Bytes.CopyTo(new(Pointer,(int)this.Places[Slot].Bytes));
        this.Api.UnmapMemory(this.Device,this.Places[Slot].Memory);
    }
    private void Bind(ReadOnlySpan<int>Order){
        for(var Slot=0;Slot<Slots;Slot++){
            var From=Slot;
            var Kind=DescriptorType.UniformBuffer;
            if(Slot<Buffers){ (From,Kind)=(Order[Slot],DescriptorType.StorageBuffer); }
            var Range=new DescriptorBufferInfo(this.Places[From].Buffer,0,Vk.WholeSize);
            var Write=new WriteDescriptorSet{ SType=StructureType.WriteDescriptorSet,DstSet=this.Set,DstBinding=(uint)Slot,DescriptorCount=1,DescriptorType=Kind,PBufferInfo=&Range };
            this.Api.UpdateDescriptorSets(this.Device,1,in Write,0,null);
        }
    }
    private void Run(uint Step,uint Side){
        this.Write(StepSlot,MemoryMarshal.AsBytes<uint>([Step,Side,0u,0u]));
        var Begin=new CommandBufferBeginInfo{ SType=StructureType.CommandBufferBeginInfo };
        Check(this.Api.BeginCommandBuffer(this.Commands,in Begin));
        var Bound=this.Set;
        this.Api.CmdBindDescriptorSets(this.Commands,PipelineBindPoint.Compute,this.Layout,0,1,in Bound,0,null);
        this.Api.CmdBindPipeline(this.Commands,PipelineBindPoint.Compute,this.Pipeline);
        this.Api.CmdDispatch(this.Commands,((uint)this.Counts.X+3u)/4u,((uint)this.Counts.Y+3u)/4u,((uint)this.Counts.Z+3u)/4u);
        var Barrier=new MemoryBarrier{ SType=StructureType.MemoryBarrier,SrcAccessMask=AccessFlags.ShaderWriteBit,DstAccessMask=AccessFlags.HostReadBit|AccessFlags.HostWriteBit };
        this.Api.CmdPipelineBarrier(this.Commands,PipelineStageFlags.ComputeShaderBit,PipelineStageFlags.HostBit,0,1,in Barrier,0,null,0,null);
        Check(this.Api.EndCommandBuffer(this.Commands));
        var Sent=this.Commands;
        var Info=new SubmitInfo{ SType=StructureType.SubmitInfo,CommandBufferCount=1,PCommandBuffers=&Sent };
        Check(this.Api.QueueSubmit(this.Queue,1,in Info,default));
        Check(this.Api.QueueWaitIdle(this.Queue));
    }
    private Pipeline Compile(){
        using var Reader=new StreamReader(typeof(GasReference).Assembly.GetManifestResourceStream("GasVolume.hlsl")!);
        // 計算の文は変えずに、置き場の番号だけを Vulkan に合わせる。Linux の DXC は、日本語の注釈があると、文の終わりを読み落とす。
        var Source=string.Join('\n',Reader.ReadToEnd().Split('\n').Select(static Line=>Line.Split("//")[0])).Replace("register(b0)","register(b6)").Replace("register(b1)","register(b7)").Replace("CSMain","main");
        var Code=ShaderTools.HlslToSpirv(Source);
        var Name=(byte*)SilkMarshal.StringToPtr("main");
        try{
            fixed(uint*Words=MemoryMarshal.Cast<byte,uint>(Code)){
                var ModuleInfo=new ShaderModuleCreateInfo{ SType=StructureType.ShaderModuleCreateInfo,CodeSize=(nuint)Code.Length,PCode=Words };
                Check(this.Api.CreateShaderModule(this.Device,in ModuleInfo,null,out var Module));
                var Info=new ComputePipelineCreateInfo{ SType=StructureType.ComputePipelineCreateInfo,Layout=this.Layout,
                    Stage=new(){ SType=StructureType.PipelineShaderStageCreateInfo,Stage=ShaderStageFlags.ComputeBit,Module=Module,PName=Name } };
                Check(this.Api.CreateComputePipelines(this.Device,default,1,in Info,null,out var Made));
                this.Api.DestroyShaderModule(this.Device,Module,null);
                return Made;
            }
        }finally{ SilkMarshal.Free((nint)Name); }
    }
    public void Dispose(){
        this.Api.DestroyPipeline(this.Device,this.Pipeline,null);
        foreach(var (Buffer,Memory,_) in this.Places){
            this.Api.DestroyBuffer(this.Device,Buffer,null);
            this.Api.FreeMemory(this.Device,Memory,null);
        }
        this.Api.DestroyDescriptorPool(this.Device,this.SetPool,null);
        this.Api.DestroyPipelineLayout(this.Device,this.Layout,null);
        this.Api.DestroyDescriptorSetLayout(this.Device,this.SetLayout,null);
        this.Api.DestroyCommandPool(this.Device,this.Pool,null);
        this.Api.DestroyDevice(this.Device,null);
        this.Api.DestroyInstance(this.Instance,null);
    }
}
