using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Effects;
using CSharpGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// C# で書いた効果（<see cref="EffectProgram"/>）を D3D12 で動かす。計算の順番は <see cref="EffectSchedule"/> が決め、ここは命令を積むだけ。
/// 見た目だけに使い、結果を CPU へは戻さない。
/// ルートシグネチャ：0 = 定数 b0、1～3 = 値 u1・格子 u2・描く物 u3、4 = CPU から渡す値 t4、5 = 間接の引数 u5。
/// </summary>
internal sealed unsafe class StageEffects(GraphicsDevice Device,string StageArtifactPath,uint FrameCount,RetireResource Retire):IEffectCommands,IDisposable {
    private const uint DataParameter=1;
    private const uint CellsParameter=2;
    private const uint DrawnParameter=3;
    private const uint GivenParameter=4;
    private const uint ArgsParameter=5;
    private const uint ParameterCount=6;
    /// <summary>描くときに物体の表の代わりに渡す、2 行分の値。</summary>
    private const int DrawValueFloats=42;
    private const ulong ConstantAlignment=256;
    private const D3D12_RESOURCE_STATES ReadState=D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE|D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    private readonly string ArtifactFolder=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(StageArtifactPath))??string.Empty,"Effects");
    private readonly Dictionary<object,Storage>Storages=[];
    /// <summary>中身が同じ計算は、効果が違っても 1 つのパイプラインを使う。</summary>
    private readonly Dictionary<string,nint>Pipelines=[];
    private readonly UploadPages[]Uploads=[.. Enumerable.Range(0,(int)FrameCount).Select(_=>new UploadPages(Device))];
    /// <summary>描く形の頂点。形は変わらないので、1 度だけ写す。</summary>
    private readonly Dictionary<EffectShape,nint>Shapes=[];
    /// <summary>粒ごとに置く形 1 組。</summary>
    internal readonly record struct Mesh(ulong Data,ulong Shape,nint Args,ulong ArgsAt);
    internal List<Mesh>VisibleMeshes { get; }=[];
    private EffectBatch?Batch;
    private ID3D12RootSignature*RootSignature;
    private ID3D12CommandSignature*DispatchSignature;
    private ID3D12CommandSignature*DrawSignature;
    // 命令を積んでいる間だけ使う。
    private ID3D12GraphicsCommandList*CommandList;
    private UploadPages Upload=null!;
    private Storage Current=null!;
    private EffectPlan LastPlan;
    private ulong LastPlanAddress;

    /// <summary>効果 1 種類の、GPU の置き場。</summary>
    private sealed class Storage(EffectProgram Program) {
        internal readonly EffectSchedule Schedule=new(Program);
        /// <summary><see cref="Data"/> の写し。時刻を外から決める効果だけが使う。</summary>
        internal readonly Dictionary<int,nint>Kept=[];
        internal readonly ulong DataBytes=new EffectSizes(Program,0).DataWords*(ulong)sizeof(uint);
        internal readonly ID3D12Resource*[]Drawn=new ID3D12Resource*[Program.Drawings.Length];
        internal ID3D12Resource*Data;
        internal ID3D12Resource*Cells;
        internal ID3D12Resource*Args;
        /// <summary>置いた物をいくつまで入れられるか。</summary>
        internal int Rows;
        internal bool Used;
    }

    /// <summary>1 フレームの間だけ使う、CPU から GPU へ渡す値。足りなくなったらページを足し、次に同じ枠が回ってきたら先頭から使い直す。</summary>
    private sealed class UploadPages(GraphicsDevice Device) {
        private const ulong PageSize=1<<18;
        private readonly List<(nint Resource,nint Mapped,ulong Size)>Pages=[];
        private int Page;
        private ulong Next;
        internal void Reset()=>(this.Page,this.Next)=(0,0);
        internal byte*Take(ulong Bytes,out ulong Address){
            var At=(this.Next+ConstantAlignment-1)&~(ConstantAlignment-1);
            while(this.Page<this.Pages.Count&&At+Bytes>this.Pages[this.Page].Size){
                this.Page++;
                At=0;
            }
            if(this.Page==this.Pages.Count){
                At=0;
                var Size=Math.Max(PageSize,Bytes);
                var Made=CreateBuffer(Device,D3D12_HEAP_TYPE_UPLOAD,Size,D3D12_RESOURCE_FLAG_NONE,D3D12_RESOURCE_STATE_GENERIC_READ);
                D3D12_RANGE NoRead=new();
                byte*Mapped;
                D3D12Diagnostics.EnsureSuccess(Made->Map(0,&NoRead,(void**)&Mapped),"ID3D12Resource::Map","mapping the values of the effects");
                this.Pages.Add(((nint)Made,(nint)Mapped,Size));
            }
            this.Next=At+Bytes;
            var Used=this.Pages[this.Page];
            Address=((ID3D12Resource*)Used.Resource)->GetGPUVirtualAddress()+At;
            return (byte*)Used.Mapped+At;
        }
        internal void Release(){
            foreach(var (Resource,_,_) in this.Pages){
                ((ID3D12Resource*)Resource)->Unmap(0,null);
                _=((ID3D12Resource*)Resource)->Release();
            }
            this.Pages.Clear();
            this.Reset();
        }
    }

    internal void Set(EffectBatch?Batch)=>this.Batch=Batch;

    /// <summary>渡された効果を進め、描く一覧を <paramref name="Visible"/> に足す。命令を積んだら true。</summary>
    internal bool Record(ID3D12GraphicsCommandList*CommandList,uint FrameIndex,List<StageGpuEffects.Drawn>Visible){
        this.VisibleMeshes.Clear();
        foreach(var Storage in this.Storages.Values){ Storage.Used=false; }
        if(this.Batch is { } Batch){
            this.CommandList=CommandList;
            this.Upload=this.Uploads[FrameIndex];
            this.Upload.Reset();
            this.LastPlanAddress=0;
            this.EnsureSignatures();
            CommandList->SetComputeRootSignature(this.RootSignature);
            var Advances=Batch.Take();
            foreach(var Work in Batch.Works){ this.Record(Work,Advances,Visible); }
        }
        this.ReleaseUnused();
        return this.Batch is not null;
    }
    private void Record(EffectWork Work,bool Advances,List<StageGpuEffects.Drawn>Visible){
        var Program=Work.Program;
        if(!this.Storages.TryGetValue(Work.Key,out var Storage)){
            Storage=new(Program){ Data=this.CreateStorage(new EffectSizes(Program,0).DataWords,D3D12_RESOURCE_STATE_UNORDERED_ACCESS) };
            this.Storages.Add(Work.Key,Storage);
        }
        this.Current=Storage;
        Storage.Used=true;
        this.EnsureRows(Program,Storage,Math.Max(Work.RowCount,Work.Ticks.Select(static Tick=>Tick.Rows).DefaultIfEmpty().Max()));
        this.CommandList->SetComputeRootUnorderedAccessView(DataParameter,Storage.Data->GetGPUVirtualAddress());
        this.CommandList->SetComputeRootUnorderedAccessView(CellsParameter,Storage.Cells->GetGPUVirtualAddress());
        this.CommandList->SetComputeRootUnorderedAccessView(ArgsParameter,Storage.Args->GetGPUVirtualAddress());
        this.UseDrawn(0);
        this.TurnDrawn(Storage,ReadState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        if(Advances){
            foreach(var Tick in Work.Ticks){ Storage.Schedule.Advance(this,Tick); }
        }
        Storage.Schedule.Draw(this,Work,Vector3.Zero);
        this.TurnDrawn(Storage,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,ReadState);
        if(Storage.Schedule.HasStarted){ this.List(Work,Storage,Visible); }
    }
    /// <summary>描く一覧。光を足す粒は 1 度にまとめて描き、奥を隠す粒は、ほかの物との前後を決められるように、置いた物ごとに分ける。</summary>
    private void List(EffectWork Work,Storage Storage,List<StageGpuEffects.Drawn>Visible){
        var Program=Work.Program;
        var Middle=Vector3.Zero;
        var Count=0;
        for(var Row=0;Row<Work.RowCount;Row++){
            if(!IsPlaced(Work,Row)){ continue; }
            Middle+=Work.Centers[Row];
            Count++;
        }
        if(Count==0){ return; }
        Middle/=Count;
        for(var Index=0;Index<Program.Drawings.Length;Index++){
            var Data=Storage.Drawn[Index]->GetGPUVirtualAddress();
            if(Program.Drawings[Index].Look==EffectLook.Mesh){
                if(Index<Work.Shapes.Length&&Work.Shapes[Index] is { } Shape){ this.VisibleMeshes.Add(new(Data,this.ShapeOf(Shape),(nint)Storage.Args,EffectSizes.MeshArgs(Program,Index)*sizeof(uint))); }
                continue;
            }
            if(Program.Drawings[Index].IsVolume){
                foreach(var Fog in Work.Fogs){
                    if(Fog.Drawing==Index&&Storage.Schedule.Holds(Fog.Box)){ Visible.Add(new(true,36u,Fog.Center,this.FogValues(in Fog),Data+Fog.DrawnAt(Program)*sizeof(uint),Liquid:Program.Drawings[Index].Look==EffectLook.Liquid)); }
                }
                continue;
            }
            if(Program.Drawings[Index].Look==EffectLook.Ribbon){
                Visible.Add(new(false,0u,Middle,this.DrawValues(2f,0),Data,(nint)Storage.Args,EffectSizes.AllArgs*sizeof(uint)));
                continue;
            }
            if(Program.Drawings[Index].Look==EffectLook.Glow){
                Visible.Add(new(false,0u,Middle,this.DrawValues(0f,0),Data,(nint)Storage.Args,EffectSizes.AllArgs*sizeof(uint)));
                continue;
            }
            for(var Row=0;Row<Work.RowCount;Row++){
                if(IsPlaced(Work,Row)){ Visible.Add(new(false,0u,Work.Centers[Row],this.DrawValues(1f,Program.Capacity+Row+1),Data,(nint)Storage.Args,EffectSizes.RowArgs(Row)*sizeof(uint))); }
            }
        }
    }
    private ulong ShapeOf(EffectShape Shape){
        if(!this.Shapes.TryGetValue(Shape,out var Known)){
            var Bytes=(ulong)Shape.Points.Length*sizeof(float);
            var Made=CreateBuffer(Device,D3D12_HEAP_TYPE_UPLOAD,Bytes,D3D12_RESOURCE_FLAG_NONE,D3D12_RESOURCE_STATE_GENERIC_READ);
            D3D12_RANGE NoRead=new();
            void*Mapped;
            D3D12Diagnostics.EnsureSuccess(Made->Map(0,&NoRead,&Mapped),"ID3D12Resource::Map","mapping the shape of an effect");
            Shape.Points.CopyTo(new Span<float>(Mapped,Shape.Points.Length));
            Made->Unmap(0,null);
            Known=(nint)Made;
            this.Shapes.Add(Shape,Known);
        }
        return ((ID3D12Resource*)Known)->GetGPUVirtualAddress();
    }
    private static bool IsPlaced(EffectWork Work,int Row)=>Work.Rows[Row*Work.Program.RowWords]!=0u;
    /// <param name="Header">始まりの番号を書いた行の番号に 1 を足した数。0 なら先頭から描く。</param>
    private ulong DrawValues(float Look,int Header){
        var Values=new Span<float>(this.Upload.Take(DrawValueFloats*sizeof(float),out var Address),DrawValueFloats);
        Values.Clear();
        Values[0]=Look;
        Values[1]=Header;
        return Address;
    }
    /// <summary>煙か水の箱の、2 行分の値。1 行目は箱の行列と、濃さの倍率・炎の明るさか水の濁り・色、2 行目は逆行列と目の数。</summary>
    private ulong FogValues(in EffectFogPlace Fog){
        const int RowFloats=DrawValueFloats/2;
        var Values=new Span<float>(this.Upload.Take(DrawValueFloats*sizeof(float),out var Address),DrawValueFloats);
        Values.Clear();
        var World=Matrix4x4.CreateScale(Fog.Size)*Matrix4x4.CreateTranslation(Fog.Center);
        _=Matrix4x4.Invert(World,out var ToBox);
        MemoryMarshal.Cast<float,Matrix4x4>(Values)[0]=World;
        Values[16]=1f;
        Values[17]=Fog.Strength;
        Fog.Color.CopyTo(Values[18..]);
        var Second=Values[RowFloats..];
        MemoryMarshal.Cast<float,Matrix4x4>(Second)[0]=ToBox;
        new Vector3(Fog.Box.CountR,Fog.Box.CountU,Fog.Box.CountF).CopyTo(Second[16..]);
        return Address;
    }
    /// <summary><see cref="Record"/> の一覧の 1 つを描く。</summary>
    internal void Draw(ID3D12GraphicsCommandList*CommandList,in StageGpuEffects.Drawn Drawn)=>
        CommandList->ExecuteIndirect(this.DrawSignature,1,(ID3D12Resource*)Drawn.Args,Drawn.ArgsAt,null,0);

    /// <summary><see cref="VisibleMeshes"/> の 1 つを描く。</summary>
    internal void Draw(ID3D12GraphicsCommandList*CommandList,in Mesh Mesh)=>CommandList->ExecuteIndirect(this.DrawSignature,1,(ID3D12Resource*)Mesh.Args,Mesh.ArgsAt,null,0);

    public void UseGiven(ReadOnlySpan<uint>Words){
        var Target=this.Upload.Take((ulong)Words.Length*sizeof(uint),out var Address);
        Words.CopyTo(new Span<uint>(Target,Words.Length));
        this.CommandList->SetComputeRootShaderResourceView(GivenParameter,Address);
    }
    public void UseDrawn(int Drawing)=>this.CommandList->SetComputeRootUnorderedAccessView(DrawnParameter,this.Current.Drawn[Drawing]->GetGPUVirtualAddress());
    public void Run(EffectKernel Kernel,in EffectPlan Plan,uint Groups){
        this.Use(Kernel,in Plan);
        this.CommandList->Dispatch(Groups,1,1);
        this.Wait();
    }
    public void RunIndirect(EffectKernel Kernel,in EffectPlan Plan,uint ArgsWord){
        this.Use(Kernel,in Plan);
        // 間接の引数として読む間は、書ける状態にできない。この間の計算は引数を書かないので、つなぐ先を替えておく。
        this.CommandList->SetComputeRootUnorderedAccessView(ArgsParameter,this.Current.Data->GetGPUVirtualAddress());
        this.Turn(this.Current.Args,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,D3D12_RESOURCE_STATE_INDIRECT_ARGUMENT);
        this.CommandList->ExecuteIndirect(this.DispatchSignature,1,this.Current.Args,ArgsWord*sizeof(uint),null,0);
        this.Turn(this.Current.Args,D3D12_RESOURCE_STATE_INDIRECT_ARGUMENT,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        this.CommandList->SetComputeRootUnorderedAccessView(ArgsParameter,this.Current.Args->GetGPUVirtualAddress());
        this.Wait();
    }
    public void Keep(int Slot){
        if(!this.Current.Kept.TryGetValue(Slot,out var Kept)){
            Kept=(nint)CreateBuffer(Device,D3D12_HEAP_TYPE_DEFAULT,this.Current.DataBytes,D3D12_RESOURCE_FLAG_NONE,D3D12_RESOURCE_STATE_COPY_DEST);
            this.Current.Kept.Add(Slot,Kept);
        }
        this.Turn(this.Current.Data,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,D3D12_RESOURCE_STATE_COPY_SOURCE);
        this.CommandList->CopyBufferRegion((ID3D12Resource*)Kept,0,this.Current.Data,0,this.Current.DataBytes);
        this.Turn(this.Current.Data,D3D12_RESOURCE_STATE_COPY_SOURCE,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
    }
    public void Return(int Slot){
        var Kept=(ID3D12Resource*)this.Current.Kept[Slot];
        this.Turn(Kept,D3D12_RESOURCE_STATE_COPY_DEST,D3D12_RESOURCE_STATE_COPY_SOURCE);
        this.Turn(this.Current.Data,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,D3D12_RESOURCE_STATE_COPY_DEST);
        this.CommandList->CopyBufferRegion(this.Current.Data,0,Kept,0,this.Current.DataBytes);
        this.Turn(this.Current.Data,D3D12_RESOURCE_STATE_COPY_DEST,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        this.Turn(Kept,D3D12_RESOURCE_STATE_COPY_SOURCE,D3D12_RESOURCE_STATE_COPY_DEST);
    }
    private void Use(EffectKernel Kernel,in EffectPlan Plan){
        this.CommandList->SetPipelineState(this.PipelineOf(Kernel));
        // 続く計算の多くは同じ見出しを使う。
        if(this.LastPlanAddress==0||!MemoryMarshal.AsBytes(new ReadOnlySpan<EffectPlan>(in Plan)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<EffectPlan>(in this.LastPlan)))){
            *(EffectPlan*)this.Upload.Take((ulong)sizeof(EffectPlan),out this.LastPlanAddress)=Plan;
            this.LastPlan=Plan;
        }
        this.CommandList->SetComputeRootConstantBufferView(0,this.LastPlanAddress);
    }
    private void Wait(){
        D3D12_RESOURCE_BARRIER Barrier=new(){ Type=D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_UAV };
        this.CommandList->ResourceBarrier(1,&Barrier);
    }
    private void Turn(ID3D12Resource*Resource,D3D12_RESOURCE_STATES From,D3D12_RESOURCE_STATES To){
        var Barrier=D3D12_RESOURCE_BARRIER.InitTransition(Resource,From,To);
        this.CommandList->ResourceBarrier(1,&Barrier);
    }
    /// <summary>描いている間、描く物は読むだけに、引数は間接の引数にしておく。</summary>
    private void TurnDrawn(Storage Storage,D3D12_RESOURCE_STATES From,D3D12_RESOURCE_STATES To){
        foreach(var Drawn in Storage.Drawn){ this.Turn(Drawn,From,To); }
        if(To==ReadState){
            this.Turn(Storage.Args,From,D3D12_RESOURCE_STATE_INDIRECT_ARGUMENT);
        }else{
            this.Turn(Storage.Args,D3D12_RESOURCE_STATE_INDIRECT_ARGUMENT,To);
        }
    }

    /// <summary>置いた物の数で大きさが変わる置き場を用意する。どれも使う直前に書き直すので、前の中身は写さない。</summary>
    private void EnsureRows(EffectProgram Program,Storage Storage,int Rows){
        if(Storage.Args!=null&&Rows<=Storage.Rows){ return; }
        RetireIfAny(Storage.Cells);
        RetireIfAny(Storage.Args);
        Rows=(int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(Rows,4));
        EffectSizes Sizes=new(Program,Rows);
        Storage.Cells=this.CreateStorage(Sizes.CellWords,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        Storage.Args=this.CreateStorage(Sizes.ArgWords,D3D12_RESOURCE_STATE_INDIRECT_ARGUMENT);
        for(var Index=0;Index<Storage.Drawn.Length;Index++){
            RetireIfAny(Storage.Drawn[Index]);
            Storage.Drawn[Index]=this.CreateStorage(Sizes.DrawnWordsOf(Index),ReadState);
        }
        Storage.Rows=Rows;
    }
    private void RetireIfAny(ID3D12Resource*Resource){
        if(Resource!=null){ Retire(Resource); }
    }
    private void ReleaseUnused(){
        List<object>?Gone=null;
        foreach(var (Key,Storage) in this.Storages){
            if(!Storage.Used){ (Gone??=[]).Add(Key); }
        }
        if(Gone is null){ return; }
        foreach(var Key in Gone){
            this.Storages.Remove(Key,out var Storage);
            this.RetireIfAny(Storage!.Data);
            this.RetireIfAny(Storage.Cells);
            this.RetireIfAny(Storage.Args);
            foreach(var Drawn in Storage.Drawn){ this.RetireIfAny(Drawn); }
            foreach(var Kept in Storage.Kept.Values){ Retire((ID3D12Resource*)Kept); }
        }
    }

    private ID3D12Resource*CreateStorage(uint Words,D3D12_RESOURCE_STATES State)=>CreateBuffer(Device,D3D12_HEAP_TYPE_DEFAULT,Words*(ulong)sizeof(uint),D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,State);
    private static ID3D12Resource*CreateBuffer(GraphicsDevice Device,D3D12_HEAP_TYPE Type,ulong Bytes,D3D12_RESOURCE_FLAGS Flags,D3D12_RESOURCE_STATES State){
        D3D12_HEAP_PROPERTIES Heap=new(Type);
        var Desc=D3D12_RESOURCE_DESC.Buffer(Bytes,Flags);
        ID3D12Resource*Buffer;
        D3D12Diagnostics.EnsureSuccess(Device.Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAG_NONE,&Desc,State,null,__uuidof<ID3D12Resource>(),(void**)&Buffer),
            "ID3D12Device::CreateCommittedResource","creating the storage of an effect");
        return Buffer;
    }

    private ID3D12PipelineState*PipelineOf(EffectKernel Kernel){
        if(this.Pipelines.TryGetValue(Kernel.Key,out var Known)){ return (ID3D12PipelineState*)Known; }
        var ArtifactPath=Path.Combine(this.ArtifactFolder,Kernel.Key+".cgeshaderartifact");
        if(!ShaderArtifactRuntime.TryLoad(ArtifactPath,ShaderArtifactTargetKind.Compute,out var Package,out var Error)||Package is null){
            throw new InvalidDataException($"The effect step '{Kernel.Name}' requires '{ArtifactPath}'. Rebuild the game. {Error}");
        }
        var Bytecode=Package.GetBytecode("CSMain");
        fixed(byte*Code=Bytecode){
            D3D12_COMPUTE_PIPELINE_STATE_DESC Desc=new(){ pRootSignature=this.RootSignature,CS=new D3D12_SHADER_BYTECODE { pShaderBytecode=Code,BytecodeLength=(nuint)Bytecode.Length } };
            ID3D12PipelineState*Pipeline;
            D3D12Diagnostics.EnsureSuccess(Device.Device->CreateComputePipelineState(&Desc,__uuidof<ID3D12PipelineState>(),(void**)&Pipeline),"ID3D12Device::CreateComputePipelineState",$"creating the pipeline of the effect step {Kernel.Name}");
            this.Pipelines.Add(Kernel.Key,(nint)Pipeline);
            return Pipeline;
        }
    }
    private void EnsureSignatures(){
        if(this.RootSignature!=null){ return; }
        var Parameters=stackalloc D3D12_ROOT_PARAMETER[(int)ParameterCount];
        for(var Index=0u;Index<ParameterCount;Index++){
            // 引数の番号とレジスターの番号は同じ。
            Parameters[Index]=new(){ ParameterType=Index switch{ 0=>D3D12_ROOT_PARAMETER_TYPE_CBV,GivenParameter=>D3D12_ROOT_PARAMETER_TYPE_SRV,_=>D3D12_ROOT_PARAMETER_TYPE_UAV } };
            Parameters[Index].Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=Index };
        }
        D3D12_ROOT_SIGNATURE_DESC Desc=new(){ NumParameters=ParameterCount,pParameters=Parameters };
        ID3DBlob*Signature=null;
        ID3DBlob*Error=null;
        try {
            D3D12Diagnostics.EnsureSuccess(D3D12SerializeRootSignature(&Desc,D3D_ROOT_SIGNATURE_VERSION.D3D_ROOT_SIGNATURE_VERSION_1,&Signature,&Error),"D3D12SerializeRootSignature","serializing the root signature of the effects");
            ID3D12RootSignature*Result;
            D3D12Diagnostics.EnsureSuccess(Device.Device->CreateRootSignature(0,Signature->GetBufferPointer(),Signature->GetBufferSize(),__uuidof<ID3D12RootSignature>(),(void**)&Result),"ID3D12Device::CreateRootSignature","creating the root signature of the effects");
            this.RootSignature=Result;
        } finally {
            if(Signature!=null){ _=Signature->Release(); }
            if(Error!=null){ _=Error->Release(); }
        }
        this.DispatchSignature=this.CreateCommandSignature(D3D12_INDIRECT_ARGUMENT_TYPE.D3D12_INDIRECT_ARGUMENT_TYPE_DISPATCH,(uint)sizeof(D3D12_DISPATCH_ARGUMENTS));
        this.DrawSignature=this.CreateCommandSignature(D3D12_INDIRECT_ARGUMENT_TYPE.D3D12_INDIRECT_ARGUMENT_TYPE_DRAW,(uint)sizeof(D3D12_DRAW_ARGUMENTS));
    }
    private ID3D12CommandSignature*CreateCommandSignature(D3D12_INDIRECT_ARGUMENT_TYPE Type,uint Stride){
        D3D12_INDIRECT_ARGUMENT_DESC Argument=new(){ Type=Type };
        D3D12_COMMAND_SIGNATURE_DESC Desc=new(){ ByteStride=Stride,NumArgumentDescs=1,pArgumentDescs=&Argument };
        ID3D12CommandSignature*Result;
        D3D12Diagnostics.EnsureSuccess(Device.Device->CreateCommandSignature(&Desc,null,__uuidof<ID3D12CommandSignature>(),(void**)&Result),"ID3D12Device::CreateCommandSignature","creating the indirect calls of the effects");
        return Result;
    }

    /// <summary>GPU が止まっているときに呼ぶ。</summary>
    public void Dispose(){
        foreach(var Storage in this.Storages.Values){
            if(Storage.Data!=null){ _=Storage.Data->Release(); }
            if(Storage.Cells!=null){ _=Storage.Cells->Release(); }
            if(Storage.Args!=null){ _=Storage.Args->Release(); }
            foreach(var Drawn in Storage.Drawn){
                if(Drawn!=null){ _=Drawn->Release(); }
            }
            foreach(var Kept in Storage.Kept.Values){ _=((ID3D12Resource*)Kept)->Release(); }
        }
        this.Storages.Clear();
        foreach(var Shape in this.Shapes.Values){ _=((ID3D12Resource*)Shape)->Release(); }
        this.Shapes.Clear();
        foreach(var Pages in this.Uploads){ Pages.Release(); }
        foreach(var Pipeline in this.Pipelines.Values){ _=((ID3D12PipelineState*)Pipeline)->Release(); }
        this.Pipelines.Clear();
        if(this.DispatchSignature!=null){ _=this.DispatchSignature->Release();this.DispatchSignature=null; }
        if(this.DrawSignature!=null){ _=this.DrawSignature->Release();this.DrawSignature=null; }
        if(this.RootSignature!=null){ _=this.RootSignature->Release();this.RootSignature=null; }
    }
}
