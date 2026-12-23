using CSharpGameEngine.Rendering;
using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_RANGE_TYPE;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_SHADER_VISIBILITY;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 画面の効果（<see cref="ScreenEffectSettings"/>）。ScreenEffects.hlsl を、効果ごとに何回か実行する。
/// 霧の光の筋（<see cref="FogTarget"/>）と、動いた物の画面上の動き（<see cref="MotionTarget"/>）は、Stage の束縛を使うので <see cref="StageRenderer"/> が先に描く。
/// 色は 2 枚の画像を行き来させ、最後にシーン色へ戻す。どの画像も、使わない間はシェーダーから読める状態にしておく。
/// </summary>
internal sealed unsafe class StageScreenEffects:IDisposable {
    internal const string ArtifactFileName="ScreenEffects.cgeshaderartifact";
    internal const DXGI_FORMAT TargetFormat=DXGI_FORMAT_R16G16B16A16_FLOAT;
    private const int BloomLevels=6;
    /// <summary>動きの最大を調べる区切りの、一辺の最小。ぶれの長さの上限が大きければ、区切りも大きくする。</summary>
    private const int MinimumMotionTile=20;
    private const uint MaximumPasses=32;
    private const uint ViewsPerPass=5;
    private const uint ConstantsStride=512;
    private const D3D12_RESOURCE_STATES ReadState=D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE|D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    /// <summary>ScreenEffects.hlsl の <c>Pass.x</c>。</summary>
    private enum Kind:uint { Fog,FocusGather,FocusComposite,Velocity,VelocityTile,MotionBlur,BloomDown,BloomUp,Finish }
    [StructLayout(LayoutKind.Sequential)]
    private struct Constants {
        internal Matrix4x4 InverseViewProjection;
        internal Matrix4x4 PreviousClip;
        internal Vector4 ViewDepthRow;
        internal Vector4 CameraPosition;
        internal uint Kind;
        internal uint Width;
        internal uint Height;
        internal uint Frame;
        internal Vector4 SourceSize;
        internal Vector4 A;
        internal Vector4 B;
        internal Vector4 C;
    }
    private readonly GraphicsDevice Device;
    private readonly string ArtifactPath;
    private readonly uint FrameCount;
    private readonly ID3D12Resource*[]Down=new ID3D12Resource*[BloomLevels];
    private readonly ID3D12Resource*[]Up=new ID3D12Resource*[BloomLevels-1];
    private ID3D12Resource*Work;
    private ID3D12Resource*Fog;
    private ID3D12Resource*Focus;
    private ID3D12Resource*Motion;
    private ID3D12Resource*Velocity;
    private ID3D12Resource*VelocityTiles;
    private ID3D12Resource*ConstantsBuffer;
    private byte*MappedConstants;
    private ID3D12DescriptorHeap*Heap;
    private ID3D12DescriptorHeap*TargetHeap;
    private uint DescriptorSize;
    private uint TargetSize;
    private ID3D12RootSignature*RootSignature;
    private ID3D12PipelineState*PipelineState;
    private int Width;
    private int Height;
    private uint Slot;
    private bool Disposed;
    internal StageScreenEffects(GraphicsDevice Device,string StageArtifactPath,uint FrameCount){
        this.Device=Device;
        this.FrameCount=FrameCount;
        this.ArtifactPath=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(StageArtifactPath))??string.Empty,ArtifactFileName);
    }
    internal int FogWidth=>Math.Max(this.Width/2,1);
    internal int FogHeight=>Math.Max(this.Height/2,1);
    internal D3D12_CPU_DESCRIPTOR_HANDLE FogTarget=>new(this.TargetHeap->GetCPUDescriptorHandleForHeapStart(),0,this.TargetSize);
    internal D3D12_CPU_DESCRIPTOR_HANDLE MotionTarget=>new(this.TargetHeap->GetCPUDescriptorHandleForHeapStart(),1,this.TargetSize);
    /// <summary>画像を窓の大きさに合わせる。作り直すときだけ、GPU が使い終わるのを待つ。</summary>
    internal void EnsureSize(int Width,int Height,Action WaitForGpuIdle){
        if(this.Work!=null&&this.Width==Width&&this.Height==Height){ return; }
        if(this.Work!=null){ WaitForGpuIdle(); }
        this.ReleaseTargets();
        this.EnsurePipeline();
        this.Width=Width;
        this.Height=Height;
        this.Work=this.CreateTexture(Width,Height,false);
        this.Fog=this.CreateTexture(this.FogWidth,this.FogHeight,true);
        this.Focus=this.CreateTexture(this.FogWidth,this.FogHeight,false);
        this.Motion=this.CreateTexture(Width,Height,true);
        this.Velocity=this.CreateTexture(Width,Height,false);
        this.VelocityTiles=this.CreateTexture((Width+MinimumMotionTile-1)/MinimumMotionTile,(Height+MinimumMotionTile-1)/MinimumMotionTile,false);
        for(var Level=0;Level<BloomLevels;Level++){
            var (LevelWidth,LevelHeight)=(Math.Max(Width>>(Level+1),1),Math.Max(Height>>(Level+1),1));
            this.Down[Level]=this.CreateTexture(LevelWidth,LevelHeight,false);
            if(Level<BloomLevels-1){ this.Up[Level]=this.CreateTexture(LevelWidth,LevelHeight,false); }
        }
        this.Device.Device->CreateRenderTargetView(this.Fog,null,this.FogTarget);
        this.Device.Device->CreateRenderTargetView(this.Motion,null,this.MotionTarget);
    }
    internal void OpenFog(ID3D12GraphicsCommandList*List)=>Barrier(List,this.Fog,ReadState,D3D12_RESOURCE_STATE_RENDER_TARGET);
    internal void CloseFog(ID3D12GraphicsCommandList*List)=>Barrier(List,this.Fog,D3D12_RESOURCE_STATE_RENDER_TARGET,ReadState);
    internal void OpenMotion(ID3D12GraphicsCommandList*List)=>Barrier(List,this.Motion,ReadState,D3D12_RESOURCE_STATE_RENDER_TARGET);
    internal void CloseMotion(ID3D12GraphicsCommandList*List)=>Barrier(List,this.Motion,D3D12_RESOURCE_STATE_RENDER_TARGET,ReadState);
    /// <summary>
    /// 効果を順に掛ける。<paramref name="SceneColor"/> と <paramref name="SceneDistance"/> は描画先の状態で受け取り、同じ状態で返す。
    /// <paramref name="PreviousClip"/> は、今の描画空間の位置を前のフレームの画面へ写す行列。
    /// </summary>
    internal void Record(ID3D12GraphicsCommandList*List,uint FrameIndex,uint FrameNumber,ID3D12Resource*SceneColor,ID3D12Resource*SceneDistance,in ScreenEffectSettings Settings,
        bool FogDrawn,bool MotionDrawn,in Matrix4x4 ViewProjection,in Matrix4x4 PreviousClip,Vector3 CameraPosition,float BloomIntensity){
        this.Slot=FrameIndex*MaximumPasses;
        if(!Matrix4x4.Invert(ViewProjection,out var Inverse)){ Inverse=Matrix4x4.Identity; }
        var Shared=new Constants {
            InverseViewProjection=Inverse,PreviousClip=PreviousClip,Frame=FrameNumber,CameraPosition=new(CameraPosition,0f),
            ViewDepthRow=new(ViewProjection.M14,ViewProjection.M24,ViewProjection.M34,ViewProjection.M44),
        };
        var Perspective=new Vector3(ViewProjection.M14,ViewProjection.M24,ViewProjection.M34).LengthSquared()>1e-8f;
        Barrier(List,SceneColor,D3D12_RESOURCE_STATE_RENDER_TARGET,ReadState);
        Barrier(List,SceneDistance,D3D12_RESOURCE_STATE_RENDER_TARGET,ReadState);
        List->SetComputeRootSignature(this.RootSignature);
        List->SetPipelineState(this.PipelineState);
        var Heap=this.Heap;
        List->SetDescriptorHeaps(1,&Heap);
        var Current=SceneColor;
        var Other=this.Work;
        void Run(Kind Kind,ID3D12Resource*Source,ID3D12Resource*First,ID3D12Resource*Second,ID3D12Resource*Target,Constants Values){
            var SourceDesc=Source->GetDesc();
            var TargetDesc=Target->GetDesc();
            Values.Kind=(uint)Kind;
            Values.Width=(uint)TargetDesc.Width;
            Values.Height=TargetDesc.Height;
            Values.SourceSize=new(SourceDesc.Width,SourceDesc.Height,1f/SourceDesc.Width,1f/SourceDesc.Height);
            var Pass=this.Slot++;
            *(Constants*)(this.MappedConstants+Pass*ConstantsStride)=Values;
            var View=Pass*ViewsPerPass;
            this.WriteRead(Source,TargetFormat,View);
            this.WriteRead(SceneDistance,DXGI_FORMAT_R32_FLOAT,View+1);
            this.WriteRead(First,TargetFormat,View+2);
            this.WriteRead(Second,TargetFormat,View+3);
            D3D12_UNORDERED_ACCESS_VIEW_DESC Uav=new(){ Format=TargetFormat,ViewDimension=D3D12_UAV_DIMENSION.D3D12_UAV_DIMENSION_TEXTURE2D };
            this.Device.Device->CreateUnorderedAccessView(Target,null,&Uav,new D3D12_CPU_DESCRIPTOR_HANDLE(this.Heap->GetCPUDescriptorHandleForHeapStart(),(int)(View+4),this.DescriptorSize));
            Barrier(List,Target,ReadState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
            List->SetComputeRootConstantBufferView(0,this.ConstantsBuffer->GetGPUVirtualAddress()+Pass*ConstantsStride);
            List->SetComputeRootDescriptorTable(1,new D3D12_GPU_DESCRIPTOR_HANDLE(this.Heap->GetGPUDescriptorHandleForHeapStart(),(int)View,this.DescriptorSize));
            List->SetComputeRootDescriptorTable(2,new D3D12_GPU_DESCRIPTOR_HANDLE(this.Heap->GetGPUDescriptorHandleForHeapStart(),(int)(View+4),this.DescriptorSize));
            List->Dispatch((Values.Width+7u)/8u,(Values.Height+7u)/8u,1);
            Barrier(List,Target,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,ReadState);
        }
        void Replace(Kind Kind,ID3D12Resource*First,ID3D12Resource*Second,in Constants Values){
            Run(Kind,Current,First,Second,Other,Values);
            var Written=Other;
            Other=Current;
            Current=Written;
        }
        if(FogDrawn){ Replace(Kind.Fog,this.Fog,null,Shared); }
        if(Settings.HasDepthOfField&&Perspective){
            // 焦点距離は画角とセンサーの幅から決まる。ぼけの直径[m] = 焦点距離² / (絞り × (焦点 − 焦点距離)) × |深さ − 焦点| / 深さ。
            var FocalLength=Settings.SensorWidthMeters*0.5f*new Vector3(ViewProjection.M11,ViewProjection.M21,ViewProjection.M31).Length();
            var Focus=Math.Max(Settings.FocusDistanceMeters,FocalLength*1.01f);
            var Diameter=FocalLength*FocalLength/(Settings.ApertureFStop*(Focus-FocalLength));
            var Values=Shared;
            Values.A=new(Focus,Diameter/Settings.SensorWidthMeters*this.FogWidth*0.5f,Math.Max(this.FogWidth*0.03f,2f),0f);
            // 小さな光の点を集め損なって粒にならないよう、先に半分へ縮める（A.X が 0 なら、明るい所を選ばない縮小）。
            Run(Kind.BloomDown,Current,null,null,this.Down[0],Shared);
            Run(Kind.FocusGather,this.Down[0],null,null,this.Focus,Values);
            Replace(Kind.FocusComposite,this.Focus,null,Values);
        }
        if(MotionDrawn){
            var Values=Shared;
            var Longest=Settings.MotionBlurMaximumPercent*0.01f*this.Width;
            Values.A=new(Settings.MotionBlurAmount,Longest,Math.Max(MinimumMotionTile,MathF.Ceiling(Longest*0.5f)),0f);
            Run(Kind.Velocity,Current,this.Motion,null,this.Velocity,Values);
            Run(Kind.VelocityTile,Current,this.Velocity,null,this.VelocityTiles,Values);
            Replace(Kind.MotionBlur,this.Velocity,this.VelocityTiles,Values);
        }
        if(Settings.HasWideBloom){
            var Source=Current;
            for(var Level=0;Level<BloomLevels;Level++){
                var Values=Shared;
                Values.A.X=Level==0?1f:0f;
                Run(Kind.BloomDown,Source,null,null,this.Down[Level],Values);
                Source=this.Down[Level];
            }
            for(var Level=BloomLevels-2;Level>=0;Level--){
                var Values=Shared;
                Values.A.Y=Settings.BloomSpread;
                Run(Kind.BloomUp,this.Down[Level],Source,null,this.Up[Level],Values);
                Source=this.Up[Level];
            }
        }
        if(Settings.HasFinish){
            var Values=Shared;
            Values.A=new(Settings.HasWideBloom?BloomIntensity:0f,Settings.Vignette,Settings.ChromaticAberration,Settings.Grain);
            Values.B=new(Settings.Saturation,Settings.Contrast,0f,0f);
            Values.C=new(Settings.Tint,0f);
            Replace(Kind.Finish,this.Up[0],null,Values);
        }
        if(Current!=SceneColor){
            Barrier(List,Current,ReadState,D3D12_RESOURCE_STATE_COPY_SOURCE);
            Barrier(List,SceneColor,ReadState,D3D12_RESOURCE_STATE_COPY_DEST);
            List->CopyResource(SceneColor,Current);
            Barrier(List,Current,D3D12_RESOURCE_STATE_COPY_SOURCE,ReadState);
            Barrier(List,SceneColor,D3D12_RESOURCE_STATE_COPY_DEST,D3D12_RESOURCE_STATE_RENDER_TARGET);
        }else{
            Barrier(List,SceneColor,ReadState,D3D12_RESOURCE_STATE_RENDER_TARGET);
        }
        Barrier(List,SceneDistance,ReadState,D3D12_RESOURCE_STATE_RENDER_TARGET);
    }
    private static void Barrier(ID3D12GraphicsCommandList*List,ID3D12Resource*Resource,D3D12_RESOURCE_STATES Before,D3D12_RESOURCE_STATES After){
        var Value=D3D12_RESOURCE_BARRIER.InitTransition(Resource,Before,After);
        List->ResourceBarrier(1,&Value);
    }
    /// <summary><paramref name="Resource"/> が null なら、読むと 0 になる見え方を書く。</summary>
    private void WriteRead(ID3D12Resource*Resource,DXGI_FORMAT Format,uint Slot){
        D3D12_SHADER_RESOURCE_VIEW_DESC Srv=new(){ Format=Format,ViewDimension=D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_TEXTURE2D,Shader4ComponentMapping=(uint)TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING };
        Srv.Texture2D.MipLevels=1;
        this.Device.Device->CreateShaderResourceView(Resource,&Srv,new D3D12_CPU_DESCRIPTOR_HANDLE(this.Heap->GetCPUDescriptorHandleForHeapStart(),(int)Slot,this.DescriptorSize));
    }
    private ID3D12Resource*CreateTexture(int Width,int Height,bool Target){
        var Desc=D3D12_RESOURCE_DESC.Tex2D(TargetFormat,(ulong)Width,(uint)Height,1,1);
        Desc.Flags|=Target?D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET:D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS;
        D3D12_HEAP_PROPERTIES Properties=new(D3D12_HEAP_TYPE_DEFAULT);
        D3D12_CLEAR_VALUE Clear=new(){ Format=TargetFormat };
        ID3D12Resource*Resource;
        D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateCommittedResource(&Properties,D3D12_HEAP_FLAG_NONE,&Desc,ReadState,Target?&Clear:null,__uuidof<ID3D12Resource>(),(void**)&Resource),
            "ID3D12Device::CreateCommittedResource","creating a screen effect texture");
        return Resource;
    }
    private void EnsurePipeline(){
        if(this.PipelineState!=null){ return; }
        if(!ShaderArtifactRuntime.TryLoad(this.ArtifactPath,ShaderArtifactTargetKind.Compute,out var Package,out var Error)||Package is null){
            throw new InvalidDataException($"Screen effects require '{this.ArtifactPath}': {Error}");
        }
        var Bytecode=Package.GetBytecode("CSMain");
        this.RootSignature=this.CreateRootSignature();
        fixed(byte*Code=Bytecode){
            D3D12_COMPUTE_PIPELINE_STATE_DESC Desc=new(){ pRootSignature=this.RootSignature,CS=new D3D12_SHADER_BYTECODE { pShaderBytecode=Code,BytecodeLength=(nuint)Bytecode.Length } };
            ID3D12PipelineState*Pipeline;
            D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateComputePipelineState(&Desc,__uuidof<ID3D12PipelineState>(),(void**)&Pipeline),
                "ID3D12Device::CreateComputePipelineState","creating the screen effect pipeline");
            this.PipelineState=Pipeline;
        }
        D3D12_HEAP_PROPERTIES Upload=new(D3D12_HEAP_TYPE_UPLOAD);
        var BufferDesc=D3D12_RESOURCE_DESC.Buffer((ulong)this.FrameCount*MaximumPasses*ConstantsStride);
        ID3D12Resource*Resource;
        D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateCommittedResource(&Upload,D3D12_HEAP_FLAG_NONE,&BufferDesc,D3D12_RESOURCE_STATE_GENERIC_READ,null,__uuidof<ID3D12Resource>(),(void**)&Resource),
            "ID3D12Device::CreateCommittedResource","creating the screen effect constants");
        D3D12_RANGE NoRead=new();
        byte*Mapped;
        D3D12Diagnostics.EnsureSuccess(Resource->Map(0,&NoRead,(void**)&Mapped),"ID3D12Resource::Map","mapping the screen effect constants");
        this.ConstantsBuffer=Resource;
        this.MappedConstants=Mapped;
        this.Heap=this.CreateHeap(D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV,this.FrameCount*MaximumPasses*ViewsPerPass,D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE,out this.DescriptorSize);
        this.TargetHeap=this.CreateHeap(D3D12_DESCRIPTOR_HEAP_TYPE_RTV,2,D3D12_DESCRIPTOR_HEAP_FLAG_NONE,out this.TargetSize);
    }
    private ID3D12DescriptorHeap*CreateHeap(D3D12_DESCRIPTOR_HEAP_TYPE Type,uint Count,D3D12_DESCRIPTOR_HEAP_FLAGS Flags,out uint Size){
        D3D12_DESCRIPTOR_HEAP_DESC Desc=new(){ Type=Type,NumDescriptors=Count,Flags=Flags };
        ID3D12DescriptorHeap*Created;
        D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateDescriptorHeap(&Desc,__uuidof<ID3D12DescriptorHeap>(),(void**)&Created),"ID3D12Device::CreateDescriptorHeap","creating a screen effect descriptor heap");
        Size=this.Device.Device->GetDescriptorHandleIncrementSize(Type);
        return Created;
    }
    private ID3D12RootSignature*CreateRootSignature(){
        D3D12_DESCRIPTOR_RANGE Reads=new(){ RangeType=D3D12_DESCRIPTOR_RANGE_TYPE_SRV,NumDescriptors=4 };
        D3D12_DESCRIPTOR_RANGE Writes=new(){ RangeType=D3D12_DESCRIPTOR_RANGE_TYPE_UAV,NumDescriptors=1 };
        var Parameters=stackalloc D3D12_ROOT_PARAMETER[3];
        Parameters[0]=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_CBV,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL };
        Parameters[1]=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL };
        Parameters[1].DescriptorTable=new(){ NumDescriptorRanges=1,pDescriptorRanges=&Reads };
        Parameters[2]=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL };
        Parameters[2].DescriptorTable=new(){ NumDescriptorRanges=1,pDescriptorRanges=&Writes };
        D3D12_STATIC_SAMPLER_DESC Sampler=new(){
            Filter=D3D12_FILTER.D3D12_FILTER_MIN_MAG_MIP_LINEAR,AddressU=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_CLAMP,AddressV=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressW=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_CLAMP,MaxLOD=float.MaxValue,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL,
        };
        D3D12_ROOT_SIGNATURE_DESC Desc=new(){ NumParameters=3,pParameters=Parameters,NumStaticSamplers=1,pStaticSamplers=&Sampler };
        ID3DBlob*Signature=null;
        ID3DBlob*Error=null;
        try {
            D3D12Diagnostics.EnsureSuccess(D3D12SerializeRootSignature(&Desc,D3D_ROOT_SIGNATURE_VERSION.D3D_ROOT_SIGNATURE_VERSION_1,&Signature,&Error),"D3D12SerializeRootSignature","serializing the screen effect root signature");
            ID3D12RootSignature*Result;
            D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateRootSignature(0,Signature->GetBufferPointer(),Signature->GetBufferSize(),__uuidof<ID3D12RootSignature>(),(void**)&Result),
                "ID3D12Device::CreateRootSignature","creating the screen effect root signature");
            return Result;
        } finally {
            if(Signature!=null){ _=Signature->Release(); }
            if(Error!=null){ _=Error->Release(); }
        }
    }
    private static void Release(ref ID3D12Resource*Resource){
        if(Resource!=null){ _=Resource->Release();Resource=null; }
    }
    private void ReleaseTargets(){
        Release(ref this.Work);
        Release(ref this.Fog);
        Release(ref this.Focus);
        Release(ref this.Motion);
        Release(ref this.Velocity);
        Release(ref this.VelocityTiles);
        for(var Level=0;Level<BloomLevels;Level++){
            Release(ref this.Down[Level]);
            if(Level<BloomLevels-1){ Release(ref this.Up[Level]); }
        }
    }
    public void Dispose(){
        if(this.Disposed){ return; }
        this.Disposed=true;
        this.ReleaseTargets();
        if(this.ConstantsBuffer!=null){
            this.ConstantsBuffer->Unmap(0,null);
            _=this.ConstantsBuffer->Release();
        }
        if(this.PipelineState!=null){ _=this.PipelineState->Release(); }
        if(this.RootSignature!=null){ _=this.RootSignature->Release(); }
        if(this.Heap!=null){ _=this.Heap->Release(); }
        if(this.TargetHeap!=null){ _=this.TargetHeap->Release(); }
    }
}
