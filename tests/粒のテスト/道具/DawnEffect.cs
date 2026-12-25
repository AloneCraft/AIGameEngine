using System.Text;
using CSharpGameEngine.Kernels;
using CSharpGameEngine.Kernels.Tests;
using WebGpuSharp;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>WGSL を、Chrome と同じ WebGPU の実装（Dawn）で動かす。</summary>
internal sealed class DawnEffect:EffectGpu {
    private const ulong Timeout=60_000_000_000;
    private static readonly Lock Gate=new();
    private readonly List<string>Errors=[];
    private readonly Device Device;
    private readonly Queue Queue;
    private readonly WebGpuSharp.Buffer?[]Slots=new WebGpuSharp.Buffer?[Count];
    private readonly Dictionary<EffectKernel,ComputePipeline>Pipelines=[];

    internal DawnEffect(EffectProgram Program):base(Program){
        lock(Gate){
            var Instance=WebGPU.CreateInstance()!;
            var Adapter=Instance.RequestAdapterSync(new RequestAdapterOptions{ CompatibleSurface=null! },Timeout);
            Assert.True(Adapter!=null,"WebGPU の動く GPU がありません。");
            this.Device=Adapter!.RequestDeviceSync(new DeviceDescriptor{ UncapturedErrorCallback=(Kind,Message)=>this.Errors.Add(Kind+": "+Encoding.UTF8.GetString(Message)) },Timeout)!;
            this.Queue=this.Device.GetQueue();
        }
    }
    private protected override void Create(int Slot,uint Words,bool Keep=false){
        if(this.Slots[Slot] is { } Known){
            if(Known.GetSize()==Words*4ul){ return; }
            Known.Destroy();
        }
        var Usage=BufferUsage.Storage|BufferUsage.CopySrc|BufferUsage.CopyDst;
        if(Slot==Parameters){ Usage=BufferUsage.Uniform|BufferUsage.CopyDst; }
        if(Slot==Args){ Usage|=BufferUsage.Indirect; }
        this.Slots[Slot]=this.Device.CreateBuffer(new(){ Size=Words*4ul,Usage=Usage })!;
    }
    private protected override void Write(int Slot,ReadOnlySpan<uint>Words)=>this.Queue.WriteBuffer(this.Slots[Slot]!,0,Words);
    private protected override uint[]Read(int Slot){
        var Source=this.Slots[Slot]!;
        var Size=Source.GetSize();
        var Back=this.Device.CreateBuffer(new(){ Size=Size,Usage=BufferUsage.MapRead|BufferUsage.CopyDst })!;
        var Encoder=this.Device.CreateCommandEncoder();
        Encoder.CopyBufferToBuffer(Source,0,Back,0,Size);
        this.Queue.Submit(Encoder.Finish());
        Back.MapSync(MapMode.Read,0,null,Timeout);
        var Result=new uint[Size/4];
        Back.GetConstMappedRange<uint>(Words=>Words.CopyTo(Result));
        Back.Unmap();
        Back.Destroy();
        Assert.True(this.Errors.Count==0,string.Join("\n",this.Errors));
        return Result;
    }
    private protected override void Dispatch(EffectKernel Kernel,uint Groups)=>this.Submit(Kernel,Pass=>Pass.DispatchWorkgroups(Groups,1,1));
    private protected override void DispatchIndirect(EffectKernel Kernel,uint ArgsWord)=>this.Submit(Kernel,Pass=>Pass.DispatchWorkgroupsIndirect(this.Slots[Args]!,ArgsWord*4ul));
    private void Submit(EffectKernel Kernel,Action<ComputePassEncoder>Record){
        if(!this.Pipelines.TryGetValue(Kernel,out var Pipeline)){
            var Source=SourceOf(Kernel,KernelLanguage.Wgsl);
            this.Device.PushErrorScope(ErrorFilter.Validation);
            var Module=this.Device.CreateShaderModuleWGSL(new(){ Code=Source })!;
            // 置き場の一覧は、計算の中身から決めてもらう。製品と同じく、使わない置き場はつながない。
            Pipeline=this.Device.CreateComputePipelineSync(new(){ Layout=null!,Compute=new(){ EntryPoint="main",Module=Module } })!;
            var (Kind,Message)=this.Device.PopErrorScopeSync(Timeout);
            if(Kind!=ErrorType.NoError){ Assert.Fail("WGSL: "+Message+"\n"+ShaderTools.Numbered(Source)); }
            this.Pipelines.Add(Kernel,Pipeline);
        }
        var Text=SourceOf(Kernel,KernelLanguage.Wgsl);
        var Entries=Enumerable.Range(0,Count).Where(Slot=>Text.Contains($"@binding({Slot})",StringComparison.Ordinal))
            .Select(Slot=>new BindGroupEntry{ Binding=(uint)Slot,Buffer=this.Slots[Slot]!,Size=this.Slots[Slot]!.GetSize() }).ToArray();
        this.Device.PushErrorScope(ErrorFilter.Validation);
        var Group=this.Device.CreateBindGroup(new(){ Layout=Pipeline.GetBindGroupLayout(0)!,Entries=Entries })!;
        var Encoder=this.Device.CreateCommandEncoder();
        var Pass=Encoder.BeginComputePass();
        Pass.SetPipeline(Pipeline);
        Pass.SetBindGroup(0,Group);
        Record(Pass);
        Pass.End();
        this.Queue.Submit(Encoder.Finish());
        var (Problem,Reason)=this.Device.PopErrorScopeSync(Timeout);
        Assert.True(Problem==ErrorType.NoError,Kernel.Name+": "+Reason);
    }
    public override void Dispose(){
        foreach(var Buffer in this.Slots){ Buffer?.Destroy(); }
    }
}
