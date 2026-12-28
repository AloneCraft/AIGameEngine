using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using CSharpGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static CSharpGameEngine.Rendering.Pipeline.StageGpuLayouts;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 特別な表面（<see cref="StageSurface"/>）の描画。
/// 不透明と抜きは、普通の物体と同じパスの中で、画素シェーダーだけを替えて描く。普通の物体の描き方は変わらない。
/// 半透明とデカールは、空を合成した後の <see cref="StagePass.BlendedSurfaces"/> で、奥から順に、対数の色を読んで線形で混ぜて書く。
/// </summary>
public sealed unsafe partial class StageRenderer {
    /// <summary>主パスのルートシグネチャで、特別な表面の表（t26）を置く引数の番号。</summary>
    private const uint SurfaceTableRootParameter=VirtualGeometryVerticesRootParameter+VirtualGeometryRootParameterCount;
    /// <summary>主パスのルートシグネチャで、混ぜる描画が使う画像（t27・t28・u0）を置く引数の番号。</summary>
    private const uint BlendTableRootParameter=SurfaceTableRootParameter+1;
    private const uint ShadowMaterialTableRootParameter=ShadowVirtualGeometryVerticesRootParameter+VirtualGeometryRootParameterCount;
    private const uint ShadowSurfaceTableRootParameter=ShadowMaterialTableRootParameter+1;
    private const uint ShadowTextureTableRootParameter=ShadowSurfaceTableRootParameter+1;
    private const uint ShadowProgramRowsRootParameter=ShadowTextureTableRootParameter+1;
    private const uint ShadowVertexExtrasRootParameter=ShadowProgramRowsRootParameter+1;
    private const uint ShadowRootParameterCount=ShadowVertexExtrasRootParameter+1;
    /// <summary>記述子の置き場で、混ぜる描画の画像（距離、色の写し、書く色）が始まる位置。影の画像の次。</summary>
    private const int BlendDescriptorBase=ShadowAtlasEnvironmentSlot+1;
    private const int BlendDescriptorCount=3;
    private static readonly string[]SurfaceEntries=["SurfacePSMain","ValuesPSMain","SurfaceValuesPSMain","OutlineVSMain","OutlinePSMain","SurfaceNormalPSMain","SurfaceShadowVSMain","SurfaceShadowPSMain","BlendPSMain","VolumetricFogPSMain","ObjectMotionVSMain","ObjectMotionPSMain","SceneCaptureCopyPS","ParticleVSMain","ParticlePSMain","ParticleMeshVSMain","ParticleMeshPSMain","GasVSMain","GasPSMain","LiquidPSMain"];
    private Dictionary<string,byte[]>SurfaceBytecodes=[];
    private StageSurface?[]MaterialSurfaces=[];
    private StageSurfaceData[]MaterialSurfaceData=[];
    /// <summary>材質の中身を差し替えた回数。間接光のカードが、古い色のまま残らないように見る。</summary>
    private int[]MaterialVersions=[];
    private ID3D12Resource*SurfaceTableBuffer;
    private byte*SurfaceTableMapped;
    /// <summary>混ぜる描画の前のシーン色の写し（対数のまま）。奥の絵をずらす表面があるフレームだけ写す。</summary>
    private ID3D12Resource*SceneColorCopy;
    private readonly List<int>SpecialSurfaceObjects=[];
    private readonly List<(int Object,float Distance)>BlendedObjects=[];
    /// <summary>今の影の描き方。0 は普通の影、-1 は抜いた影、正の数は材質の計算の番号。</summary>
    private int ActiveShadowPipeline;
    private bool?BlendingSupportedValue;
    /// <summary>直近のフレームで混ぜて描いた物体の数（診断と試験用）。</summary>
    internal int BlendedObjectsLastFrame { get;private set; }
    /// <summary>この GPU で、対数の色を読んで混ぜられるか。順序つきの読み書きと、浮動小数の色の読み取りが要る。</summary>
    internal bool BlendingSupported{
        get{
            if(this.BlendingSupportedValue is{ }Known){ return Known; }
            D3D12_FEATURE_DATA_D3D12_OPTIONS Options=default;
            var Supported=this.Device!.Device->CheckFeatureSupport(D3D12_FEATURE.D3D12_FEATURE_D3D12_OPTIONS,&Options,(uint)sizeof(D3D12_FEATURE_DATA_D3D12_OPTIONS)).SUCCEEDED
                &&Options.ROVsSupported&&Options.TypedUAVLoadAdditionalFormats;
            this.BlendingSupportedValue=Supported;
            return Supported;
        }
    }
    private static D3D12_ROOT_PARAMETER PixelTable(uint Register){
        D3D12_ROOT_PARAMETER Parameter=new(){ ParameterType=D3D12_ROOT_PARAMETER_TYPE.D3D12_ROOT_PARAMETER_TYPE_SRV,ShaderVisibility=D3D12_SHADER_VISIBILITY.D3D12_SHADER_VISIBILITY_PIXEL };
        Parameter.Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=Register };
        return Parameter;
    }
    private StageSurface?SurfaceOf(int ObjectIndex)=>this.MaterialSurfaces[this.ObjectMaterialIndices[ObjectIndex]];
    private bool BlendsWithScene(int ObjectIndex)=>this.SurfaceOf(ObjectIndex) is{ BlendsWithScene:true };
    /// <summary>影を落とす物か。混ぜる表面は落とさないが、体積は濃さに応じて落とす。</summary>
    private bool CastsShadow(int ObjectIndex)=>!this.ObjectNoShadow[ObjectIndex]&&(!this.BlendsWithScene(ObjectIndex)||this.FillsVolume(ObjectIndex));
    /// <summary>間接光と距離場に入れる物体か。完全に隠した物、間接光に関わらない物、混ぜる表面は入れない。</summary>
    private void RefreshObjectInScene(int ObjectIndex)=>
        this.ObjectInScene[ObjectIndex]=this.ObjectActive[ObjectIndex]&&!this.ObjectNoIndirectLight[ObjectIndex]&&!(this.ObjectHiddenFromView[ObjectIndex]&&this.ObjectNoShadow[ObjectIndex])&&!this.BlendsWithScene(ObjectIndex);
    /// <summary>材質の値と画像を差し替える。画像は中身で共有するので、同じ画像なら GPU へ送り直さない。</summary>
    public void SetMaterial(int MaterialIndex,StageMaterialCreateInfo Material){
        this.ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfNegative(MaterialIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(MaterialIndex,this.MaterialCount);
        var Blended=this.MaterialSurfaces[MaterialIndex] is{ BlendsWithScene:true };
        this.SetUpMaterial(MaterialIndex,Material);
        this.SendTexturesWhenFull();
        this.MaterialVersions[MaterialIndex]++;
        if(Blended==(Material.Surface is{ BlendsWithScene:true })){ return; }
        for(var ObjectIndex=0;ObjectIndex<this.ObjectCount;ObjectIndex++){
            if(this.ObjectMaterialIndices[ObjectIndex]==MaterialIndex){ this.RefreshObjectInScene(ObjectIndex); }
        }
    }
    /// <summary>物体の材質を取り替える。</summary>
    public void SetObjectMaterial(int ObjectIndex,int MaterialIndex){
        this.ThrowIfDisposed();
        if((uint)ObjectIndex>=(uint)this.ObjectCount){ throw new ArgumentOutOfRangeException(nameof(ObjectIndex)); }
        ArgumentOutOfRangeException.ThrowIfNegative(MaterialIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(MaterialIndex,this.MaterialCount);
        this.ObjectMaterialIndices[ObjectIndex]=MaterialIndex;
        this.RefreshObjectInScene(ObjectIndex);
    }
    private void SetUpSurface(int MaterialIndex,StageSurface?Surface){
        this.MaterialSurfaces[MaterialIndex]=Surface;
        if(Surface is null){
            this.MaterialSurfaceData[MaterialIndex]=default;
            this.ReleaseProgramRows(MaterialIndex);
            this.MaterialPrograms[MaterialIndex]=0;
            return;
        }
        var Rows=this.SetUpProgram(MaterialIndex,Surface.Program);
        this.MaterialSurfaceData[MaterialIndex]=StageSurfaceData.Create(Surface,this.SurfaceTexture(Surface.HeightTexture),this.SurfaceTexture(Surface.LayerTexture),Rows);
    }
    private uint SurfaceTexture(RenderTextureResource?Texture)=>
        this.GetOrAddMaterialTextureView((nint)this.GetOrCreateMaterialTexture(Texture??RenderMaterialDefaults.White,RenderTextureColorSpace.Linear),Srgb:false);
    private void CreateSurfaceTable()=>
        this.CreateUploadBuffer(checked(SurfaceDataSize*(uint)this.MaterialCapacity*FrameCount),out this.SurfaceTableBuffer,out this.SurfaceTableMapped,"creating the surface table");
    private void GrowSurfaceTable(){
        this.SurfaceTableBuffer->Unmap(0,null);
        this.Retire(this.SurfaceTableBuffer);
        this.CreateSurfaceTable();
    }
    private void ReleaseSurfaceTable(){
        if(this.SceneColorCopy!=null){ _=this.SceneColorCopy->Release();this.SceneColorCopy=null; }
        if(this.SurfaceTableBuffer==null){ return; }
        this.SurfaceTableBuffer->Unmap(0,null);
        this.SurfaceTableMapped=null;
        _=this.SurfaceTableBuffer->Release();
        this.SurfaceTableBuffer=null;
    }
    private ulong SurfaceTableOffset=>(ulong)this.FrameIndex*(ulong)this.MaterialCapacity*SurfaceDataSize;
    private ulong SurfaceTableAddress=>this.SurfaceTableBuffer->GetGPUVirtualAddress()+this.SurfaceTableOffset;
    private void WriteSurfaceTable()=>
        this.MaterialSurfaceData.AsSpan(0,this.MaterialCount).CopyTo(new Span<StageSurfaceData>(this.SurfaceTableMapped+this.SurfaceTableOffset,this.MaterialCount));
    private void BindShadowSurfaceTables(){
        var Heap=this.SrvHeap;
        this.CommandList->SetDescriptorHeaps(1,&Heap);
        this.CommandList->SetGraphicsRootShaderResourceView(ShadowMaterialTableRootParameter,this.MaterialTableBuffer->GetGPUVirtualAddress()+this.MaterialTableOffset(this.FrameIndex));
        this.CommandList->SetGraphicsRootShaderResourceView(ShadowSurfaceTableRootParameter,this.SurfaceTableAddress);
        this.CommandList->SetGraphicsRootDescriptorTable(ShadowTextureTableRootParameter,this.GetMaterialTextureTable());
        this.CommandList->SetGraphicsRootShaderResourceView(ShadowProgramRowsRootParameter,this.ProgramRowsAddress);
        this.CommandList->SetGraphicsRootShaderResourceView(ShadowVertexExtrasRootParameter,this.NoVertexExtras->GetGPUVirtualAddress());
        this.ActiveShadowPipeline=0;
    }
    /// <summary>次の影の物体に合わせて、普通の影と抜いた影の描き方を切り替える。-1 なら普通の影へ戻す。</summary>
    private void UseShadowPipelineFor(int ObjectIndex){
        var Wanted=0;
        if(ObjectIndex>=0&&this.SurfaceOf(ObjectIndex) is{ }Surface){
            if(Surface.Program is{ }Inputs){
                if(Inputs.Program.Document.HasOwnShadow){ Wanted=this.ProgramOf(ObjectIndex); }
            } else if(Surface.Blend==StageSurfaceBlend.Masked){ Wanted=-1; }
        }
        if(Wanted==this.ActiveShadowPipeline){ return; }
        this.ActiveShadowPipeline=Wanted;
        this.CommandList->SetPipelineState(Wanted switch{
            0=>this.ResolvePipelineState(StagePipelines.Shadow),
            -1=>this.ResolvePipelineState(StagePipelines.SurfaceShadow),
            _=>this.ProgramPipeline(StagePipelines.Shadow,Wanted),
        });
    }
    /// <summary>特別な表面を描く PSO。照明以外の表示や変種の無い描画では null（普通の表面として描く）。</summary>
    private ID3D12PipelineState*SurfacePipelineFor(in StagePipelineDesc Desc){
        if(this.PresentationMode!=RenderPresentationMode.Lit||StagePipelines.Surface(Desc) is not{ }Variant){ return null; }
        return this.ResolvePipelineState(Variant);
    }
    /// <summary><see cref="DrawObjects"/> が後回しにした、特別な不透明の表面を描く。描いたら <paramref name="Desc"/> の PSO へ戻す。</summary>
    private void DrawSpecialSurfaces(ID3D12PipelineState*Pipeline,in StagePipelineDesc Desc){
        if(this.SpecialSurfaceObjects.Count==0){ return; }
        var Base=this.ResolvePipelineState(Desc);
        if(Pipeline==null){ Pipeline=Base; }
        // 同じ計算の物を続けて描き、描き方の切り替えを減らす。
        this.SpecialSurfaceObjects.Sort((Left,Right)=>{
            var Order=this.ProgramOf(Left).CompareTo(this.ProgramOf(Right));
            return Order!=0?Order:Left.CompareTo(Right);
        });
        var Bound=Base;
        foreach(var ObjectIndex in this.SpecialSurfaceObjects){
            var Wanted=Pipeline;
            var Program=this.ProgramOf(ObjectIndex);
            if(Program>0){ Wanted=this.PresentationMode==RenderPresentationMode.Lit?this.ProgramPipeline(Desc,Program):Base; }
            if(Wanted!=Bound){
                Bound=Wanted;
                this.CommandList->SetPipelineState(Wanted);
            }
            this.DrawPlainMesh(ObjectIndex);
        }
        if(this.PresentationMode==RenderPresentationMode.Lit&&StagePipelines.Outline(Desc) is{ }OutlineDesc){
            var OutlinePipeline=this.ResolvePipelineState(OutlineDesc);
            foreach(var ObjectIndex in this.SpecialSurfaceObjects){
                if(OutlinePipeline==null||this.SurfaceOf(ObjectIndex) is not{ DrawsOutline:true }){ continue; }
                if(Bound!=OutlinePipeline){
                    Bound=OutlinePipeline;
                    this.CommandList->SetPipelineState(OutlinePipeline);
                }
                this.DrawPlainMesh(ObjectIndex);
            }
        }
        this.SpecialSurfaceObjects.Clear();
        if(Bound!=Base){ this.CommandList->SetPipelineState(Base); }
    }
    /// <summary><paramref name="Mode"/> があれば、表示モードの代わりにその値を渡す。</summary>
    private void DrawPlainMesh(int ObjectIndex,uint?Mode=null){
        var MeshIndex=this.ObjectMeshIndices[ObjectIndex];
        this.SetDrawConstants(ObjectIndex,this.BindVertexExtras(ObjectIndex,VertexExtrasRootParameter));
        if(Mode is{ }Value){ this.CommandList->SetGraphicsRoot32BitConstants(DrawConstantsRootParameter,1,&Value,1); }
        fixed(D3D12_VERTEX_BUFFER_VIEW*Vertices=&this.VertexBufferViews[MeshIndex])
        fixed(D3D12_INDEX_BUFFER_VIEW*Indices=&this.IndexBufferViews[MeshIndex]){
            this.CommandList->IASetVertexBuffers(0,1,Vertices);
            this.CommandList->IASetIndexBuffer(Indices);
            this.CommandList->DrawIndexedInstanced(this.IndexCounts[MeshIndex],1,0,0,0);
        }
    }
    private D3D12_GPU_DESCRIPTOR_HANDLE BlendDescriptorTable=>new(this.SrvHeap->GetGPUDescriptorHandleForHeapStart(),BlendDescriptorBase,this.SrvDescriptorSize);
    /// <summary>距離・色の写し・書く色の見え方を書く。写しは窓と同じ大きさで作り直す。GPU が置き場を読んでいないときに呼ぶ。</summary>
    private void WriteBlendDescriptors(){
        if(this.SceneDistanceBuffer==null||this.HdrColorBuffer==null){ return; }
        var Wanted=this.HdrColorBuffer->GetDesc();
        if(this.SceneColorCopy!=null){
            var Current=this.SceneColorCopy->GetDesc();
            if(Current.Width!=Wanted.Width||Current.Height!=Wanted.Height){ this.Retire(this.SceneColorCopy);this.SceneColorCopy=null; }
        }
        if(this.SceneColorCopy==null){
            var CopyDesc=D3D12_RESOURCE_DESC.Tex2D(HdrColorFormat,Wanted.Width,Wanted.Height,mipLevels:1);
            D3D12_HEAP_PROPERTIES Heap=new(D3D12_HEAP_TYPE.D3D12_HEAP_TYPE_DEFAULT);
            ID3D12Resource*Created;
            D3D12Diagnostics.EnsureSuccess(this.Device!.Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAGS.D3D12_HEAP_FLAG_NONE,&CopyDesc,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,null,__uuidof<ID3D12Resource>(),(void**)&Created),
                "ID3D12Device::CreateCommittedResource","creating the scene color copy");
            this.SceneColorCopy=Created;
        }
        var Start=this.SrvHeap->GetCPUDescriptorHandleForHeapStart();
        void Read(ID3D12Resource*Resource,DXGI_FORMAT Format,int Slot){
            D3D12_SHADER_RESOURCE_VIEW_DESC Desc=new(){ Format=Format,ViewDimension=D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_TEXTURE2D,Shader4ComponentMapping=(uint)TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING };
            Desc.Texture2D.MipLevels=1;
            this.Device!.Device->CreateShaderResourceView(Resource,&Desc,new D3D12_CPU_DESCRIPTOR_HANDLE(Start,BlendDescriptorBase+Slot,this.SrvDescriptorSize));
        }
        Read(this.SceneDistanceBuffer,DXGI_FORMAT.DXGI_FORMAT_R32_FLOAT,0);
        Read(this.SceneColorCopy,HdrColorFormat,1);
        D3D12_UNORDERED_ACCESS_VIEW_DESC Write=new(){ Format=HdrColorFormat,ViewDimension=D3D12_UAV_DIMENSION.D3D12_UAV_DIMENSION_TEXTURE2D };
        this.Device!.Device->CreateUnorderedAccessView(this.HdrColorBuffer,null,&Write,new D3D12_CPU_DESCRIPTOR_HANDLE(Start,BlendDescriptorBase+2,this.SrvDescriptorSize));
    }
    /// <summary>デカールを先に、半透明の表面を奥から順に、シーン色へ混ぜる。</summary>
    private void RecordBlendedSurfaces(ref FrameRecording Recording){
        if(this.RecordGpuEffects()|this.DrawBlendedSurfaces(this.CurrentCameraPosition,0,0,this.Viewport,this.ScissorRect)){ Recording.RanComputeAfterMainPass=true; }
    }
    /// <summary>混ぜる表面を、<paramref name="Eye"/> から見て奥から順に描く。何も描かなければ false。定数と光の一覧の番地が 0 なら、主カメラのものを使う。</summary>
    private bool DrawBlendedSurfaces(Vector3 Eye,ulong Constants,ulong LightList,D3D12_VIEWPORT View,RECT Scissor){
        this.BlendedObjectsLastFrame=0;
        if(this.PresentationMode!=RenderPresentationMode.Lit||this.DirectionalShadows.Compare){ return false; }
        this.DrawEffectMeshes(Constants,LightList,View,Scissor);
        this.BlendedObjects.Clear();
        var Refracts=false;
        for(var ObjectIndex=0;ObjectIndex<this.ObjectCount;ObjectIndex++){
            if(!this.ObjectActive[ObjectIndex]||this.ObjectHiddenFromView[ObjectIndex]||this.SurfaceOf(ObjectIndex) is not{ BlendsWithScene:true }Surface){ continue; }
            if(Surface.Program is null&&Surface.Opacity<=0f&&Surface.Refraction<=0f&&Surface.Blend==StageSurfaceBlend.Decal){ continue; }
            var Decal=Surface.Blend==StageSurfaceBlend.Decal;
            // 画面全体を置き換える材質は、物体には塗らない。
            if(Surface.Program is{ Program.Document.Blend:MaterialProgramBlend.Screen }){ continue; }
            if(Surface.Program is{ }Inputs){ Refracts|=Inputs.Program.Document.ReadsScene; } else { Refracts|=!Decal&&Surface.Refraction>0f; }
            var Centre=Vector3.Transform(this.MeshBoundsCentres[this.ObjectMeshIndices[ObjectIndex]],this.ObjectTransforms[ObjectIndex]);
            this.BlendedObjects.Add((ObjectIndex,Decal?float.PositiveInfinity:Vector3.Distance(Centre,Eye)));
        }
        // 粒子と煙は、負の番号で同じ列に並べる。
        for(var Index=0;Index<this.VisibleEffects.Count;Index++){
            this.BlendedObjects.Add((-1-Index,Vector3.Distance(this.VisibleEffects[Index].Center,Eye)));
            Refracts|=this.VisibleEffects[Index].Liquid;
        }
        if(this.BlendedObjects.Count==0||!this.BlendingSupported){ return false; }
        this.BlendedObjects.Sort(static(Left,Right)=>{
            var Order=Right.Distance.CompareTo(Left.Distance);
            return Order!=0?Order:Left.Object.CompareTo(Right.Object);
        });
        var Barriers=stackalloc D3D12_RESOURCE_BARRIER[2];
        var HdrState=D3D12_RESOURCE_STATE_RENDER_TARGET;
        if(Refracts){
            Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.HdrColorBuffer,HdrState,D3D12_RESOURCE_STATE_COPY_SOURCE);
            Barriers[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneColorCopy,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_COPY_DEST);
            this.CommandList->ResourceBarrier(2,Barriers);
            this.CommandList->CopyResource(this.SceneColorCopy,this.HdrColorBuffer);
            Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneColorCopy,D3D12_RESOURCE_STATE_COPY_DEST,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
            this.CommandList->ResourceBarrier(1,Barriers);
            HdrState=D3D12_RESOURCE_STATE_COPY_SOURCE;
        }
        Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.HdrColorBuffer,HdrState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        Barriers[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneDistanceBuffer,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        this.CommandList->ResourceBarrier(2,Barriers);
        this.CommandList->OMSetRenderTargets(0,null,FALSE,null);
        this.BindMainPassState(this.ResolvePipelineState(StagePipelines.Blend),Constants);
        if(LightList!=0){ this.CommandList->SetGraphicsRootShaderResourceView(4,LightList); }
        this.CommandList->RSSetViewports(1,&View);
        this.CommandList->RSSetScissorRects(1,&Scissor);
        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        var Bound=StagePipelines.Blend;
        var BoundProgram=0;
        foreach(var (ObjectIndex,_) in this.BlendedObjects){
            var Wanted=StagePipelines.Blend;
            if(ObjectIndex<0){ Wanted=PipelineOf(this.VisibleEffects[-1-ObjectIndex]); }
            var Program=ObjectIndex>=0?this.ProgramOf(ObjectIndex):0;
            if(Wanted!=Bound||Program!=BoundProgram){
                Bound=Wanted;
                BoundProgram=Program;
                this.CommandList->SetPipelineState(Program>0?this.ProgramPipeline(Wanted,Program):this.ResolvePipelineState(Wanted));
            }
            if(ObjectIndex<0){ this.DrawEffect(this.VisibleEffects[-1-ObjectIndex]); } else if(this.FillsVolume(ObjectIndex)){ this.DrawVolume(ObjectIndex); } else { this.DrawPlainMesh(ObjectIndex); }
        }
        this.BlendedObjectsLastFrame=this.BlendedObjects.Count;
        Barriers[0]=D3D12_RESOURCE_BARRIER.InitTransition(this.HdrColorBuffer,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,D3D12_RESOURCE_STATE_RENDER_TARGET);
        Barriers[1]=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneDistanceBuffer,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
        this.CommandList->ResourceBarrier(2,Barriers);
        // この後のカメラプレビューは、主パスの描画先がそのまま束縛されている前提で描く。
        var Hdr=this.HdrRenderTargetHandle;
        var Depth=this.DsvHeap->GetCPUDescriptorHandleForHeapStart();
        this.CommandList->OMSetRenderTargets(2,&Hdr,TRUE,&Depth);
        return true;
    }
}
