using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Rendering;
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
internal unsafe delegate void RetireResource(ID3D12Resource*Resource);
/// <summary>
/// GPU だけで進める粒子（GpuParticles.hlsl）と、煙と炎の箱（GasVolume.hlsl）。主な景色を描いた後、混ぜる表面を描く前に進める。
/// 描く値は、混ぜる表面と同じ束縛の t29 から読む。どちらも見た目だけで、CPU へは戻さない。
/// 値の置き場は、描く値のほかはいつも読み書きできる状態にしておく。
/// ルートシグネチャ：0 = 定数 b0、1 = ルート定数 4 つ b1、2～7 = ルート UAV u0～u5、8 = 距離の絵 t0。
/// </summary>
internal sealed unsafe class StageGpuEffects(GraphicsDevice Device,string StageArtifactPath,uint FrameCount,RetireResource Retire):IDisposable {
    private const uint StorageCount=6;
    private const uint DistanceParameter=2+StorageCount;
    private const uint ConstantsSize=2048;
    /// <summary>描くときに物体の表（t20）の代わりに渡す、2 行分の値の位置。</summary>
    private const uint DrawValuesOffset=ConstantsSize-256;
    private const uint DrawRowFloats=21;
    private const D3D12_RESOURCE_STATES ReadState=D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE|D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    private readonly string ArtifactFolder=Path.GetDirectoryName(Path.GetFullPath(StageArtifactPath))??string.Empty;
    private readonly Dictionary<ulong,Effect>Effects=[];
    private readonly List<StageParticleField>Fields=[];
    private readonly List<StageGasVolume>Volumes=[];
    private ID3D12RootSignature*RootSignature;
    private ID3D12PipelineState*ParticlePipeline;
    private ID3D12PipelineState*GasPipeline;
    /// <summary>描く 1 組。<paramref name="Args"/> があれば、頂点の数を GPU の置き場の <paramref name="ArgsAt"/> バイト目から読む。</summary>
    internal readonly record struct Drawn(bool Gas,uint VertexCount,Vector3 Center,ulong Values,ulong Data,nint Args=0,ulong ArgsAt=0,bool Liquid=false);
    internal List<Drawn>Visible { get; }=[];
    private sealed class Effect {
        public required ulong Shape;
        public required bool Gas;
        public readonly ID3D12Resource*[]Storage=new ID3D12Resource*[(int)StorageCount];
        /// <summary>描く値の置き場の番号。</summary>
        public required int Shown;
        public ID3D12Resource*Upload;
        public byte*Mapped;
        public ulong Serial;
        public bool Fresh=true;
        public bool Used;
        public ulong Address(int Index)=>this.Storage[Index]==null?0:this.Storage[Index]->GetGPUVirtualAddress();
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ParticleConstants {
        public StageParticleSettings Settings;
        public Matrix4x4 ViewProjection;
        public Matrix4x4 InverseViewProjection;
        public Vector4 CameraPosition;
        public fixed uint Birth[4];
        public fixed uint Count[4];
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct GasConstants {
        public fixed uint Cells[4];
        public Vector4 SizeAndStep;
        public Vector4 Motion;
        public Vector4 Look;
        public Vector4 Fire;
        public Vector4 Sun;
        public Vector4 Clock;
    }
    internal bool IsEmpty=>this.Fields.Count==0&&this.Volumes.Count==0;
    internal void Set(ReadOnlySpan<StageParticleField>Fields,ReadOnlySpan<StageGasVolume>Volumes){
        foreach(ref readonly var Field in Fields){
            if(Field.Capacity is <1 or >StageParticleField.MaximumCapacity){ throw new ArgumentException($"A particle field holds 1 to {StageParticleField.MaximumCapacity} particles, not {Field.Capacity}.",nameof(Fields)); }
        }
        foreach(ref readonly var Volume in Volumes){
            if(Volume.CellsR<4||Volume.CellsU<4||Volume.CellsF<4||(long)Volume.CellsR*Volume.CellsU*Volume.CellsF>StageGasVolume.MaximumCells||Volume.Sources.Length>StageGasVolume.MaximumSources){
                throw new ArgumentException($"A gas volume needs at least 4 cells per side, at most {StageGasVolume.MaximumCells} cells and at most {StageGasVolume.MaximumSources} sources.",nameof(Volumes));
            }
        }
        this.Fields.Clear();
        this.Fields.AddRange(Fields);
        this.Volumes.Clear();
        this.Volumes.AddRange(Volumes);
    }
    /// <summary>渡された組を進め、描く一覧を作る。命令を積んだら true。距離の絵は、計算から読める状態にしておく。</summary>
    internal bool Record(ID3D12GraphicsCommandList*CommandList,uint FrameIndex,in Matrix4x4 ViewProjection,Vector3 Camera,Vector3 TowardSun,ID3D12DescriptorHeap*Heap,D3D12_GPU_DESCRIPTOR_HANDLE Distance){
        this.Visible.Clear();
        foreach(var Effect in this.Effects.Values){ Effect.Used=false; }
        if(!this.IsEmpty){
            this.EnsurePipelines();
            CommandList->SetComputeRootSignature(this.RootSignature);
            CommandList->SetDescriptorHeaps(1,&Heap);
            CommandList->SetComputeRootDescriptorTable(DistanceParameter,Distance);
            var CanInvert=Matrix4x4.Invert(ViewProjection,out var Inverse);
            foreach(var Field in this.Fields){ this.RecordField(CommandList,FrameIndex,Field,ViewProjection,Inverse,new Vector4(Camera,CanInvert?1f:0f)); }
            foreach(var Volume in this.Volumes){ this.RecordVolume(CommandList,FrameIndex,Volume,TowardSun); }
        }
        this.ReleaseUnused();
        return !this.IsEmpty;
    }
    private void ReleaseUnused(){
        List<ulong>?Gone=null;
        foreach(var (Key,Effect) in this.Effects){
            if(!Effect.Used){ (Gone??=[]).Add(Key); }
        }
        if(Gone is null){ return; }
        foreach(var Key in Gone){
            this.Effects.Remove(Key,out var Effect);
            this.RetireEffect(Effect!);
        }
    }
    private void RetireEffect(Effect Effect){
        foreach(var Storage in Effect.Storage){
            if(Storage!=null){ Retire(Storage); }
        }
        Effect.Upload->Unmap(0,null);
        Retire(Effect.Upload);
    }
    private Effect Use(ulong Key,bool Gas,ulong Shape,int Shown,ReadOnlySpan<ulong>Sizes){
        if(this.Effects.TryGetValue(Key,out var Known)){
            if(Known.Shape==Shape&&Known.Gas==Gas){
                Known.Used=true;
                return Known;
            }
            this.RetireEffect(Known);
        }
        Effect Made=new(){ Shape=Shape,Gas=Gas,Shown=Shown,Used=true };
        for(var Index=0;Index<Sizes.Length;Index++){
            if(Sizes[Index]>0){ Made.Storage[Index]=this.CreateBuffer(D3D12_HEAP_TYPE_DEFAULT,Sizes[Index],D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,Index==Shown?ReadState:D3D12_RESOURCE_STATE_UNORDERED_ACCESS); }
        }
        Made.Upload=this.CreateBuffer(D3D12_HEAP_TYPE_UPLOAD,(ulong)ConstantsSize*FrameCount,D3D12_RESOURCE_FLAG_NONE,D3D12_RESOURCE_STATE_GENERIC_READ);
        D3D12_RANGE NoRead=new();
        byte*Mapped;
        D3D12Diagnostics.EnsureSuccess(Made.Upload->Map(0,&NoRead,(void**)&Mapped),"ID3D12Resource::Map","mapping the constants of a GPU effect");
        Made.Mapped=Mapped;
        this.Effects[Key]=Made;
        return Made;
    }
    private void Bind(ID3D12GraphicsCommandList*CommandList,Effect Effect,ReadOnlySpan<int>Order,ulong Constants){
        CommandList->SetComputeRootConstantBufferView(0,Constants);
        var Any=Effect.Address(0);
        for(var Register=0;Register<StorageCount;Register++){
            var Address=Register<Order.Length&&Order[Register]>=0?Effect.Address(Order[Register]):0;
            // 読まない所も、空のままにはできない。
            CommandList->SetComputeRootUnorderedAccessView(2+(uint)Register,Address==0?Any:Address);
        }
    }
    private static void Run(ID3D12GraphicsCommandList*CommandList,uint Mode,uint A,uint B,uint X,uint Y,uint Z){
        var Control=stackalloc uint[4]{ Mode,A,B,0 };
        CommandList->SetComputeRoot32BitConstants(1,4,Control,0);
        CommandList->Dispatch(X,Y,Z);
        D3D12_RESOURCE_BARRIER Barrier=new(){ Type=D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_UAV };
        CommandList->ResourceBarrier(1,&Barrier);
    }
    private static void Turn(ID3D12GraphicsCommandList*CommandList,Effect Effect,D3D12_RESOURCE_STATES From,D3D12_RESOURCE_STATES To){
        var Barrier=D3D12_RESOURCE_BARRIER.InitTransition(Effect.Storage[Effect.Shown],From,To);
        CommandList->ResourceBarrier(1,&Barrier);
    }
    private void RecordField(ID3D12GraphicsCommandList*CommandList,uint FrameIndex,in StageParticleField Field,in Matrix4x4 ViewProjection,in Matrix4x4 Inverse,Vector4 Camera){
        var Capacity=(uint)Field.Capacity;
        var Sorted=Field.Look==StageParticleLook.Smoke&&Capacity<=StageParticleField.MaximumSortedCapacity;
        var OrderCount=Sorted?BitOperations.RoundUpToPowerOf2(Capacity):0u;
        var Effect=this.Use(Field.Key,Gas:false,Capacity|(Sorted?1ul<<32:0ul),Shown:3,[Capacity*48ul,0,OrderCount*8ul,Capacity*48ul]);
        // 元の組が先に並んでいないときは、生まれる粒子が無いだけにする。
        var HasSource=this.Effects.TryGetValue(Field.Source,out var Source)&&Source is{ Used:true,Gas:false };
        var Slot=Effect.Mapped+FrameIndex*ConstantsSize;
        var Address=Effect.Upload->GetGPUVirtualAddress()+FrameIndex*ConstantsSize;
        var Advances=Effect.Fresh||Field.Serial!=Effect.Serial;
        ParticleConstants Constants=new(){ Settings=Field.Settings,ViewProjection=ViewProjection,InverseViewProjection=Inverse,CameraPosition=Camera };
        Constants.Birth[0]=Field.FirstBorn;
        Constants.Birth[1]=Field.BornCount;
        Constants.Birth[2]=Field.Seed;
        Constants.Birth[3]=(uint)Field.Handoff;
        Constants.Count[0]=Capacity;
        Constants.Count[1]=HasSource?(uint)Source!.Shape:0u;
        Constants.Count[2]=OrderCount;
        Constants.Count[3]=Effect.Fresh?1u:0u;
        *(ParticleConstants*)Slot=Constants;
        CommandList->SetPipelineState(this.ParticlePipeline);
        this.Bind(CommandList,Effect,[0,-1,2,3],Address);
        if(HasSource){ CommandList->SetComputeRootUnorderedAccessView(3,Source!.Address(0)); }
        Turn(CommandList,Effect,ReadState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        var Groups=(Capacity+63u)/64u;
        if(Advances){ Run(CommandList,0,0,0,Groups,1,1); }
        if(Sorted){
            Run(CommandList,1,0,0,(OrderCount+63u)/64u,1,1);
            for(var Size=2u;Size<=OrderCount;Size*=2){
                for(var Gap=Size/2;Gap>0;Gap/=2){ Run(CommandList,2,Size,Gap,(OrderCount/2+63u)/64u,1,1); }
            }
        }
        Run(CommandList,3,Sorted?1u:0u,0,Groups,1,1);
        Turn(CommandList,Effect,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,ReadState);
        Effect.Fresh=false;
        Effect.Serial=Field.Serial;
        var Values=(float*)(Slot+DrawValuesOffset);
        new Span<float>(Values,(int)DrawRowFloats*2).Clear();
        Values[0]=Field.Look==StageParticleLook.Smoke?1f:0f;
        var Anchor=Field.Settings.AnchorAndCollide;
        var Origin=Field.Settings.OriginAndSpread;
        this.Visible.Add(new(false,Capacity*6u,new Vector3(Anchor.X+Origin.X,Anchor.Y+Origin.Y,Anchor.Z+Origin.Z),Address+DrawValuesOffset,Effect.Address(Effect.Shown)));
    }
    private void RecordVolume(ID3D12GraphicsCommandList*CommandList,uint FrameIndex,in StageGasVolume Volume,Vector3 TowardSun){
        if(!Matrix4x4.Invert(Volume.World,out var ToBox)){ return; }
        var Cells=(ulong)Volume.CellsR*(ulong)Volume.CellsU*(ulong)Volume.CellsF;
        var Effect=this.Use(Volume.Key,Gas:true,(uint)Volume.CellsR|(ulong)(uint)Volume.CellsU<<20|(ulong)(uint)Volume.CellsF<<40,Shown:5,[Cells*16,Cells*16,Cells*8,Cells*8,Cells*8,Cells*8]);
        var Slot=Effect.Mapped+FrameIndex*ConstantsSize;
        var Address=Effect.Upload->GetGPUVirtualAddress()+FrameIndex*ConstantsSize;
        // 箱の向きでの太陽。箱は軸ごとに大きさが違うので、向きだけを取り出す。
        Vector3 Axis(float R,float U,float F)=>Vector3.Normalize(new Vector3(R,U,F));
        var World=Volume.World;
        Vector3 Sun=new(Vector3.Dot(TowardSun,Axis(World.M11,World.M12,World.M13)),Vector3.Dot(TowardSun,Axis(World.M21,World.M22,World.M23)),Vector3.Dot(TowardSun,Axis(World.M31,World.M32,World.M33)));
        GasConstants Constants=new(){
            SizeAndStep=new Vector4(Volume.SizeMeters,Volume.StepSeconds),Motion=Volume.Motion,Look=Volume.Look,Fire=Volume.Fire,Sun=new Vector4(Sun,0f),
            Clock=new Vector4(Volume.Serial*Volume.StepSeconds%1000f,Effect.Fresh?1f:0f,0f,0f),
        };
        Constants.Cells[0]=(uint)Volume.CellsR;
        Constants.Cells[1]=(uint)Volume.CellsU;
        Constants.Cells[2]=(uint)Volume.CellsF;
        Constants.Cells[3]=(uint)Volume.Sources.Length;
        *(GasConstants*)Slot=Constants;
        Volume.Sources.CopyTo(new Span<StageGasSource>(Slot+sizeof(GasConstants),StageGasVolume.MaximumSources));
        if(Effect.Fresh||Volume.Serial!=Effect.Serial){
            CommandList->SetPipelineState(this.GasPipeline);
            Turn(CommandList,Effect,ReadState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
            var X=((uint)Volume.CellsR+3u)/4u;
            var Y=((uint)Volume.CellsU+3u)/4u;
            var Z=((uint)Volume.CellsF+3u)/4u;
            // 速さは、運ぶ→渦→圧力の 3 回で置き場が入れ替わる。3 回目の後に 0 番と 1 番を取り替えて、次のフレームに備える。
            this.Bind(CommandList,Effect,[0,1,2,3,4,5],Address);
            Run(CommandList,0,0,0,X,Y,Z);
            this.Bind(CommandList,Effect,[1,0,3,2,4,5],Address);
            Run(CommandList,1,0,0,X,Y,Z);
            this.Bind(CommandList,Effect,[0,1,3,2,4,5],Address);
            Run(CommandList,2,0,0,X,Y,Z);
            for(var Pass=0u;Pass<40u;Pass++){ Run(CommandList,3,Pass&1u,0,X,Y,Z); }
            Run(CommandList,4,0,0,X,Y,Z);
            Run(CommandList,5,0,0,X,Y,Z);
            Turn(CommandList,Effect,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,ReadState);
            Swap(Effect,0,1);
            Swap(Effect,2,3);
            Effect.Fresh=false;
            Effect.Serial=Volume.Serial;
        }
        var Values=(float*)(Slot+DrawValuesOffset);
        *(Matrix4x4*)Values=Volume.World;
        Values[16]=Volume.Look.W;
        Values[17]=Volume.Fire.X;
        Values[18]=Volume.Look.X;
        Values[19]=Volume.Look.Y;
        Values[20]=Volume.Look.Z;
        *(Matrix4x4*)(Values+DrawRowFloats)=ToBox;
        Values[DrawRowFloats+16]=Volume.CellsR;
        Values[DrawRowFloats+17]=Volume.CellsU;
        Values[DrawRowFloats+18]=Volume.CellsF;
        this.Visible.Add(new(true,36u,Volume.World.Translation,Address+DrawValuesOffset,Effect.Address(Effect.Shown)));
    }
    private static void Swap(Effect Effect,int A,int B){
        var Kept=Effect.Storage[A];
        Effect.Storage[A]=Effect.Storage[B];
        Effect.Storage[B]=Kept;
    }
    private ID3D12Resource*CreateBuffer(D3D12_HEAP_TYPE Type,ulong Bytes,D3D12_RESOURCE_FLAGS Flags,D3D12_RESOURCE_STATES State){
        D3D12_HEAP_PROPERTIES Heap=new(Type);
        var Desc=D3D12_RESOURCE_DESC.Buffer(Bytes,Flags);
        ID3D12Resource*Buffer;
        D3D12Diagnostics.EnsureSuccess(Device.Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAG_NONE,&Desc,State,null,__uuidof<ID3D12Resource>(),(void**)&Buffer),
            "ID3D12Device::CreateCommittedResource","creating the storage of a GPU effect");
        return Buffer;
    }
    private void EnsurePipelines(){
        if(this.RootSignature!=null){ return; }
        this.RootSignature=this.CreateRootSignature();
        this.ParticlePipeline=this.CreatePipeline("GpuParticles.cgeshaderartifact");
        this.GasPipeline=this.CreatePipeline("GasVolume.cgeshaderartifact");
    }
    private ID3D12PipelineState*CreatePipeline(string FileName){
        var ArtifactPath=Path.Combine(this.ArtifactFolder,FileName);
        if(!ShaderArtifactRuntime.TryLoad(ArtifactPath,ShaderArtifactTargetKind.Compute,out var Package,out var Error)||Package is null){
            throw new InvalidDataException($"GPU effects require '{ArtifactPath}': {Error}");
        }
        var Bytecode=Package.GetBytecode("CSMain");
        fixed(byte*Code=Bytecode){
            D3D12_COMPUTE_PIPELINE_STATE_DESC Desc=new(){ pRootSignature=this.RootSignature,CS=new D3D12_SHADER_BYTECODE { pShaderBytecode=Code,BytecodeLength=(nuint)Bytecode.Length } };
            ID3D12PipelineState*Pipeline;
            D3D12Diagnostics.EnsureSuccess(Device.Device->CreateComputePipelineState(&Desc,__uuidof<ID3D12PipelineState>(),(void**)&Pipeline),"ID3D12Device::CreateComputePipelineState",$"creating the {FileName} pipeline");
            return Pipeline;
        }
    }
    private ID3D12RootSignature*CreateRootSignature(){
        var Parameters=stackalloc D3D12_ROOT_PARAMETER[(int)DistanceParameter+1];
        Parameters[0]=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_CBV };
        Parameters[1]=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS };
        Parameters[1].Constants=new D3D12_ROOT_CONSTANTS { ShaderRegister=1,Num32BitValues=4 };
        for(var Register=0u;Register<StorageCount;Register++){
            Parameters[2+Register]=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_UAV };
            Parameters[2+Register].Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=Register };
        }
        D3D12_DESCRIPTOR_RANGE Range=new(){ RangeType=D3D12_DESCRIPTOR_RANGE_TYPE.D3D12_DESCRIPTOR_RANGE_TYPE_SRV,NumDescriptors=1 };
        Parameters[DistanceParameter]=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE };
        Parameters[DistanceParameter].DescriptorTable=new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges=1,pDescriptorRanges=&Range };
        D3D12_ROOT_SIGNATURE_DESC Desc=new(){ NumParameters=DistanceParameter+1,pParameters=Parameters };
        ID3DBlob*Signature=null;
        ID3DBlob*Error=null;
        try {
            D3D12Diagnostics.EnsureSuccess(D3D12SerializeRootSignature(&Desc,D3D_ROOT_SIGNATURE_VERSION.D3D_ROOT_SIGNATURE_VERSION_1,&Signature,&Error),"D3D12SerializeRootSignature","serializing the GPU effect root signature");
            ID3D12RootSignature*Result;
            D3D12Diagnostics.EnsureSuccess(Device.Device->CreateRootSignature(0,Signature->GetBufferPointer(),Signature->GetBufferSize(),__uuidof<ID3D12RootSignature>(),(void**)&Result),"ID3D12Device::CreateRootSignature","creating the GPU effect root signature");
            return Result;
        } finally {
            if(Signature!=null){ _=Signature->Release(); }
            if(Error!=null){ _=Error->Release(); }
        }
    }
    /// <summary>GPU が止まっているときに呼ぶ。</summary>
    public void Dispose(){
        foreach(var Effect in this.Effects.Values){
            foreach(var Storage in Effect.Storage){
                if(Storage!=null){ _=Storage->Release(); }
            }
            Effect.Upload->Unmap(0,null);
            _=Effect.Upload->Release();
        }
        this.Effects.Clear();
        if(this.ParticlePipeline!=null){ _=this.ParticlePipeline->Release();this.ParticlePipeline=null; }
        if(this.GasPipeline!=null){ _=this.GasPipeline->Release();this.GasPipeline=null; }
        if(this.RootSignature!=null){ _=this.RootSignature->Release();this.RootSignature=null; }
    }
}
