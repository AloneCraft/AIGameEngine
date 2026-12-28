using System.Runtime.InteropServices;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// ゲームが渡した GPU の仕事（<see cref="GpuTask"/>）を、渡された順に行う。仕事の間には必ず書き終わりを待つ区切りを入れる。
/// ルートシグネチャ：0 = 定数 b0、1 = 並び u0、2 = CPU から渡す値 t0。
/// </summary>
internal sealed unsafe class StageCompute(GraphicsDevice Device,uint FrameCount,RetireResource Retire):IDisposable {
    private const uint StorageParameter=1;
    private const uint GivenParameter=2;
    private const uint ParameterCount=3;
    private const D3D12_RESOURCE_STATES Working=D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
    private readonly record struct Waiting(nint Buffer,int Words,GpuStorageReader Arrived);
    private readonly Dictionary<GpuStorage,nint>Storages=[];
    /// <summary>今の命令の並びで、もう <see cref="Working"/> の状態にした置き場。並びが終わると、D3D12 が共通の状態へ戻す。</summary>
    private readonly HashSet<nint>Turned=[];
    private readonly Dictionary<(GpuComputeProgram Program,string Kernel),nint>Pipelines=[];
    private readonly UploadPages[]Uploads=[.. Enumerable.Range(0,(int)FrameCount).Select(_=>new UploadPages(Device))];
    /// <summary>フレームの枠ごとの、CPU へ戻している途中の値。</summary>
    private readonly List<Waiting>[]Returning=[.. Enumerable.Range(0,(int)FrameCount).Select(static _=>new List<Waiting>())];
    /// <summary>使い終わった戻し先。大きさごとに使い直す。</summary>
    private readonly Dictionary<int,Stack<nint>>FreeReadbacks=[];
    private readonly List<GpuTask>Tasks=[];
    private ID3D12RootSignature*RootSignature;
    /// <summary>頼まれている、面の値の絵の大きさ。</summary>
    internal IEnumerable<(int Width,int Height)>SurfaceSizes=>this.Tasks.OfType<GpuSurfaces>().Where(static Task=>!Task.Storage.IsReleased).Select(static Task=>(Task.Width,Task.Height)).Distinct();
    internal bool HasWork=>this.Tasks.Count>0||this.Returning.Any(static List=>List.Count>0);
    internal void Add(ReadOnlySpan<GpuTask>Tasks)=>this.Tasks.AddRange(Tasks);
    /// <summary>前にこの枠で頼んだ値を渡し、溜まった仕事の命令を積む。枠のフェンスを待った後に呼ぶ。</summary>
    /// <param name="Picture">画像の、描画器の中の実体。材質から読める状態にある。</param>
    /// <param name="Surfaces">大きさごとの、このフレームに描き終えた面の値。</param>
    internal void Record(ID3D12GraphicsCommandList*CommandList,uint FrameIndex,Func<RenderTextureResource,nint>Picture,IReadOnlyDictionary<(int Width,int Height),StageSurfaceValues>Surfaces){
        this.Deliver(this.Returning[FrameIndex]);
        this.ReleaseStorages();
        if(this.Tasks.Count==0){ return; }
        var Upload=this.Uploads[FrameIndex];
        Upload.Reset();
        this.EnsureSignature();
        this.Turned.Clear();
        CommandList->SetComputeRootSignature(this.RootSignature);
        int[]?LastGiven=null;
        var GivenAddress=0UL;
        foreach(var Task in this.Tasks){
            if(Task.Storage.IsReleased){ continue; }
            var Buffer=this.BufferOf(CommandList,Task.Storage);
            switch(Task){
                case GpuRun Run:
                    if(GivenAddress==0||!ReferenceEquals(Run.Given,LastGiven)){
                        LastGiven=Run.Given;
                        GivenAddress=Send(Upload,Run.Given??[0]);
                    }
                    CommandList->SetPipelineState(this.PipelineOf(Run.Program,Run.Kernel));
                    CommandList->SetComputeRootConstantBufferView(0,Send(Upload,Run.Constants));
                    CommandList->SetComputeRootUnorderedAccessView(StorageParameter,Buffer->GetGPUVirtualAddress());
                    CommandList->SetComputeRootShaderResourceView(GivenParameter,GivenAddress);
                    CommandList->Dispatch((uint)Run.GroupsX,(uint)Run.GroupsY,(uint)Run.GroupsZ);
                    D3D12_RESOURCE_BARRIER Barrier=new(){ Type=D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_UAV };
                    CommandList->ResourceBarrier(1,&Barrier);
                    break;
                case GpuCopy Copy:
                    if(Copy.Target.IsReleased){ break; }
                    var Target=this.BufferOf(CommandList,Copy.Target);
                    Turn(CommandList,Buffer,Working,D3D12_RESOURCE_STATE_COPY_SOURCE);
                    Turn(CommandList,Target,Working,D3D12_RESOURCE_STATE_COPY_DEST);
                    CommandList->CopyBufferRegion(Target,(ulong)Copy.To*sizeof(int),Buffer,(ulong)Copy.From*sizeof(int),(ulong)Copy.Words*sizeof(int));
                    Turn(CommandList,Buffer,D3D12_RESOURCE_STATE_COPY_SOURCE,Working);
                    Turn(CommandList,Target,D3D12_RESOURCE_STATE_COPY_DEST,Working);
                    break;
                case GpuPicture Drawn: CopyPicture(CommandList,Buffer,Drawn,(ID3D12Resource*)Picture(Drawn.Target));break;
                case GpuSurfaces Seen:
                    if(!Surfaces.TryGetValue((Seen.Width,Seen.Height),out var Values)){ break; }
                    Turn(CommandList,Buffer,Working,D3D12_RESOURCE_STATE_COPY_DEST);
                    Values.Copy(CommandList,Buffer,Seen);
                    Turn(CommandList,Buffer,D3D12_RESOURCE_STATE_COPY_DEST,Working);
                    break;
                case GpuRead Read:
                    var Back=this.ReadbackOf(Read.Words);
                    Turn(CommandList,Buffer,Working,D3D12_RESOURCE_STATE_COPY_SOURCE);
                    CommandList->CopyBufferRegion(Back,0,Buffer,(ulong)Read.From*sizeof(int),(ulong)Read.Words*sizeof(int));
                    Turn(CommandList,Buffer,D3D12_RESOURCE_STATE_COPY_SOURCE,Working);
                    this.Returning[FrameIndex].Add(new((nint)Back,Read.Words,Read.Arrived));
                    break;
            }
        }
        this.Tasks.Clear();
    }
    private void Deliver(List<Waiting>Ready){
        // 受け取った側が、次の仕事を頼むことがある。
        foreach(var (Buffer,Words,Arrived) in Ready.ToArray()){
            D3D12_RANGE Range=new(0,(nuint)Words*sizeof(int));
            void*Mapped;
            D3D12Diagnostics.EnsureSuccess(((ID3D12Resource*)Buffer)->Map(0,&Range,&Mapped),"ID3D12Resource::Map","reading the results of the GPU steps");
            try{ Arrived(new(Mapped,Words)); } finally {
                D3D12_RANGE NoWrite=new();
                ((ID3D12Resource*)Buffer)->Unmap(0,&NoWrite);
            }
            if(!this.FreeReadbacks.TryGetValue(Words,out var Free)){ this.FreeReadbacks.Add(Words,Free=new()); }
            Free.Push(Buffer);
        }
        Ready.Clear();
    }
    private ID3D12Resource*ReadbackOf(int Words){
        if(this.FreeReadbacks.TryGetValue(Words,out var Free)&&Free.TryPop(out var Known)){ return (ID3D12Resource*)Known; }
        return UploadPages.CreateBuffer(Device,D3D12_HEAP_TYPE_READBACK,(ulong)Words*sizeof(int),D3D12_RESOURCE_FLAG_NONE,D3D12_RESOURCE_STATE_COPY_DEST);
    }
    private static ulong Send(UploadPages Upload,int[]Values){
        var Target=Upload.Take((ulong)Math.Max(Values.Length,1)*sizeof(int),out var Address);
        Values.CopyTo(new Span<int>(Target,Values.Length));
        return Address;
    }
    private static void CopyPicture(ID3D12GraphicsCommandList*CommandList,ID3D12Resource*Buffer,GpuPicture Drawn,ID3D12Resource*Texture){
        var (Width,Height)=((uint)Drawn.Target.Width,(uint)Drawn.Target.Height);
        Turn(CommandList,Buffer,Working,D3D12_RESOURCE_STATE_COPY_SOURCE);
        Turn(CommandList,Texture,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_COPY_DEST);
        D3D12_PLACED_SUBRESOURCE_FOOTPRINT Footprint=new(){ Offset=(ulong)Drawn.From*sizeof(int),
            Footprint=new(){ Format=DXGI_FORMAT.DXGI_FORMAT_R16G16B16A16_FLOAT,Width=Width,Height=Height,Depth=1,RowPitch=(uint)GpuPicture.RowWords((int)Width)*sizeof(int) } };
        D3D12_TEXTURE_COPY_LOCATION Source=new(Buffer,&Footprint);
        D3D12_TEXTURE_COPY_LOCATION Destination=new(Texture,0);
        CommandList->CopyTextureRegion(&Destination,0,0,0,&Source,null);
        Turn(CommandList,Texture,D3D12_RESOURCE_STATE_COPY_DEST,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        Turn(CommandList,Buffer,D3D12_RESOURCE_STATE_COPY_SOURCE,Working);
    }
    private static void Turn(ID3D12GraphicsCommandList*CommandList,ID3D12Resource*Resource,D3D12_RESOURCE_STATES From,D3D12_RESOURCE_STATES To){
        var Barrier=D3D12_RESOURCE_BARRIER.InitTransition(Resource,From,To);
        CommandList->ResourceBarrier(1,&Barrier);
    }
    private ID3D12Resource*BufferOf(ID3D12GraphicsCommandList*CommandList,GpuStorage Storage){
        if(!this.Storages.TryGetValue(Storage,out var Buffer)){
            // D3D12 は、新しい置き場を 0 で埋める。
            Buffer=(nint)UploadPages.CreateBuffer(Device,D3D12_HEAP_TYPE_DEFAULT,(ulong)Storage.Words*sizeof(int),D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,D3D12_RESOURCE_STATE_COMMON);
            this.Storages.Add(Storage,Buffer);
        }
        if(this.Turned.Add(Buffer)){ Turn(CommandList,(ID3D12Resource*)Buffer,D3D12_RESOURCE_STATE_COMMON,Working); }
        return (ID3D12Resource*)Buffer;
    }
    private void ReleaseStorages(){
        foreach(var Gone in this.Storages.Keys.Where(static Storage=>Storage.IsReleased).ToArray()){
            this.Storages.Remove(Gone,out var Buffer);
            Retire((ID3D12Resource*)Buffer);
        }
    }
    private ID3D12PipelineState*PipelineOf(GpuComputeProgram Program,string Kernel){
        if(this.Pipelines.TryGetValue((Program,Kernel),out var Known)){ return (ID3D12PipelineState*)Known; }
        var Bytecode=Program.Bytecode(Kernel);
        fixed(byte*Code=Bytecode){
            D3D12_COMPUTE_PIPELINE_STATE_DESC Desc=new(){ pRootSignature=this.RootSignature,CS=new D3D12_SHADER_BYTECODE { pShaderBytecode=Code,BytecodeLength=(nuint)Bytecode.Length } };
            ID3D12PipelineState*Pipeline;
            D3D12Diagnostics.EnsureSuccess(Device.Device->CreateComputePipelineState(&Desc,__uuidof<ID3D12PipelineState>(),(void**)&Pipeline),"ID3D12Device::CreateComputePipelineState",$"creating the pipeline of the compute kernel {Kernel}");
            this.Pipelines.Add((Program,Kernel),(nint)Pipeline);
            return Pipeline;
        }
    }
    private void EnsureSignature(){
        if(this.RootSignature!=null){ return; }
        var Parameters=stackalloc D3D12_ROOT_PARAMETER[(int)ParameterCount];
        Parameters[0]=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_CBV };
        Parameters[StorageParameter]=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_UAV };
        Parameters[GivenParameter]=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV };
        D3D12_ROOT_SIGNATURE_DESC Desc=new(){ NumParameters=ParameterCount,pParameters=Parameters };
        ID3DBlob*Signature=null;
        ID3DBlob*Error=null;
        try {
            D3D12Diagnostics.EnsureSuccess(D3D12SerializeRootSignature(&Desc,D3D_ROOT_SIGNATURE_VERSION.D3D_ROOT_SIGNATURE_VERSION_1,&Signature,&Error),"D3D12SerializeRootSignature","serializing the root signature of the compute programs");
            ID3D12RootSignature*Result;
            D3D12Diagnostics.EnsureSuccess(Device.Device->CreateRootSignature(0,Signature->GetBufferPointer(),Signature->GetBufferSize(),__uuidof<ID3D12RootSignature>(),(void**)&Result),"ID3D12Device::CreateRootSignature","creating the root signature of the compute programs");
            this.RootSignature=Result;
        } finally {
            if(Signature!=null){ _=Signature->Release(); }
            if(Error!=null){ _=Error->Release(); }
        }
    }
    /// <summary>GPU が止まっているときに呼ぶ。</summary>
    public void Dispose(){
        foreach(var Buffer in this.Storages.Values.Concat(this.FreeReadbacks.Values.SelectMany(static Free=>Free)).Concat(this.Returning.SelectMany(static List=>List.Select(static Item=>Item.Buffer)))){ _=((ID3D12Resource*)Buffer)->Release(); }
        this.Storages.Clear();
        this.FreeReadbacks.Clear();
        foreach(var List in this.Returning){ List.Clear(); }
        foreach(var Pages in this.Uploads){ Pages.Release(); }
        foreach(var Pipeline in this.Pipelines.Values){ _=((ID3D12PipelineState*)Pipeline)->Release(); }
        this.Pipelines.Clear();
        this.Tasks.Clear();
        if(this.RootSignature!=null){ _=this.RootSignature->Release();this.RootSignature=null; }
    }
}
