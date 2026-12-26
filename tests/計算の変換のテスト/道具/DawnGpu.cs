using System.Text;
using WebGpuSharp;

namespace CSharpGameEngine.Kernels.Tests;

/// <summary>WGSL を、Chrome と同じ WebGPU の実装（Dawn）で動かす。</summary>
internal sealed class DawnGpu:Gpu {
    private const ulong Timeout=60_000_000_000;
    private readonly List<string>Errors=[];
    private readonly Device Device;
    private readonly Queue Queue;
    private readonly BindGroupLayout Layout;

    internal DawnGpu(){
        var Instance=WebGPU.CreateInstance()!;
        var Adapter=Instance.RequestAdapterSync(new RequestAdapterOptions{ CompatibleSurface=null! },Timeout);
        Assert.True(Adapter!=null,"WebGPU の動く GPU がありません。");
        this.Device=Adapter!.RequestDeviceSync(new DeviceDescriptor{ UncapturedErrorCallback=(Kind,Message)=>this.Errors.Add(Kind+": "+Encoding.UTF8.GetString(Message)) },Timeout)!;
        this.Queue=this.Device.GetQueue();
        this.Layout=this.Device.CreateBindGroupLayout(new(){ Entries=[
            new(){ Binding=0,Visibility=ShaderStage.Compute,Buffer=new(){ Type=BufferBindingType.Uniform } },
            new(){ Binding=1,Visibility=ShaderStage.Compute,Buffer=new(){ Type=BufferBindingType.Storage } },
            new(){ Binding=2,Visibility=ShaderStage.Compute,Buffer=new(){ Type=BufferBindingType.Storage } },
            new(){ Binding=3,Visibility=ShaderStage.Compute,Buffer=new(){ Type=BufferBindingType.Storage } }
        ] })!;
    }

    protected override GpuMemory Run(string[]Sources,KernelLanguage Language,uint[]Parameters,GpuMemory Memory,int Groups,int Steps){
        this.Errors.Clear();
        uint[][]Contents=[Parameters,Memory.Data,Memory.Cells,Memory.Drawn];
        var Buffers=new WebGpuSharp.Buffer[4];
        for(var Index=0;Index<4;Index++){
            var Usage=BufferUsage.Storage|BufferUsage.CopySrc|BufferUsage.CopyDst;
            if(Index==0){ Usage=BufferUsage.Uniform|BufferUsage.CopyDst; }
            Buffers[Index]=this.Device.CreateBuffer(new(){ Size=(ulong)Contents[Index].Length*4,Usage=Usage })!;
            this.Queue.WriteBuffer(Buffers[Index],0,Contents[Index]);
        }
        var PipelineLayout=this.Device.CreatePipelineLayout(new(){ BindGroupLayouts=[this.Layout] })!;
        var Pipelines=Array.ConvertAll(Sources,Source=>{
            this.Device.PushErrorScope(ErrorFilter.Validation);
            var Module=this.Device.CreateShaderModuleWGSL(new(){ Code=Source })!;
            var Pipeline=this.Device.CreateComputePipelineSync(new(){ Layout=PipelineLayout,Compute=new(){ EntryPoint="main",Module=Module } })!;
            var (Kind,Message)=this.Device.PopErrorScopeSync(Timeout);
            if(Kind!=ErrorType.NoError){ Assert.Fail("WGSL: "+Message+"\n"+ShaderTools.Numbered(Source)); }
            return Pipeline;
        });
        var Group=this.Device.CreateBindGroup(new(){ Layout=this.Layout,Entries=[
            new(){ Binding=0,Buffer=Buffers[0],Size=Buffers[0].GetSize() },
            new(){ Binding=1,Buffer=Buffers[1],Size=Buffers[1].GetSize() },
            new(){ Binding=2,Buffer=Buffers[2],Size=Buffers[2].GetSize() },
            new(){ Binding=3,Buffer=Buffers[3],Size=Buffers[3].GetSize() }
        ] })!;
        var Encoder=this.Device.CreateCommandEncoder();
        var Pass=Encoder.BeginComputePass();
        Pass.SetBindGroup(0,Group);
        for(var Step=0;Step<Steps;Step++){
            foreach(var Pipeline in Pipelines){
                Pass.SetPipeline(Pipeline);
                Pass.DispatchWorkgroups((uint)Groups,1,1);
            }
        }
        Pass.End();
        var Total=(ulong)Contents.Skip(1).Sum(static Words=>Words.Length)*4;
        var Back=this.Device.CreateBuffer(new(){ Size=Total,Usage=BufferUsage.MapRead|BufferUsage.CopyDst })!;
        ulong Offset=0;
        for(var Index=1;Index<4;Index++){
            Encoder.CopyBufferToBuffer(Buffers[Index],0,Back,Offset,Buffers[Index].GetSize());
            Offset+=Buffers[Index].GetSize();
        }
        this.Queue.Submit(Encoder.Finish());
        Back.MapSync(MapMode.Read,0,null,Timeout);
        Back.GetConstMappedRange<uint>(Words=>{
            Words[..Memory.Data.Length].CopyTo(Memory.Data);
            Words.Slice(Memory.Data.Length,Memory.Cells.Length).CopyTo(Memory.Cells);
            Words[(Memory.Data.Length+Memory.Cells.Length)..].CopyTo(Memory.Drawn);
        });
        Back.Unmap();
        Back.Destroy();
        foreach(var Buffer in Buffers){ Buffer.Destroy(); }
        Assert.True(this.Errors.Count==0,string.Join("\n",this.Errors));
        return Memory;
    }
}
