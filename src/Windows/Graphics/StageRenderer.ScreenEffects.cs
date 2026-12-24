using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static CSharpGameEngine.Rendering.Pipeline.StageGpuLayouts;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 画面の効果（<see cref="StageScreenEffects"/>）のうち、Stage の束縛で描く所。
/// 霧の光の筋は、光源と影の一覧を使って視線をたどる。動いた物は、前のフレームの画面での位置との差を描く。
/// </summary>
public sealed unsafe partial class StageRenderer {
    /// <summary>主パスのルートシグネチャで、動いた物の行列の表（t29）を置く引数の番号。</summary>
    private const uint MotionTableRootParameter=BlendTableRootParameter+1;
    /// <summary>主パスのルートシグネチャで、材質の計算の値（t30）と頂点の追加の値（t31）を置く引数の番号。</summary>
    private const uint ProgramRowsRootParameter=MotionTableRootParameter+1;
    private const uint VertexExtrasRootParameter=ProgramRowsRootParameter+1;
    private const uint MainRootParameterCount=VertexExtrasRootParameter+1;
    /// <summary>1 フレームに、物ごとの動きを描く数の上限。超えた分は、カメラの動きだけでぼかす。</summary>
    private const int MaximumMovedObjects=4096;
    private StageScreenEffects?ScreenEffects;
    private ID3D12Resource*MotionTableBuffer;
    private byte*MotionTableMapped;
    private Matrix4x4[]PreviousObjectTransforms=[];
    /// <summary>物の位置を最後に控えたフレーム。前のフレームに無かった物は、動きを求めない。</summary>
    private uint[]ObjectMotionFrames=[];
    private readonly List<int>MovedObjects=[];
    private Matrix4x4 PreviousEffectViewProjection;
    private uint EffectHistoryFrame;
    private bool HasEffectHistory;
    private ulong MotionTableAddress=>this.MotionTableBuffer->GetGPUVirtualAddress()+(ulong)this.FrameIndex*MaximumMovedObjects*(ulong)sizeof(Matrix4x4);
    private void CreateMotionTable()=>
        this.CreateUploadBuffer((uint)(MaximumMovedObjects*sizeof(Matrix4x4)*FrameCount),out this.MotionTableBuffer,out this.MotionTableMapped,"creating the moved-object table");
    private void ReleaseMotionTable(){
        this.ScreenEffects?.Dispose();
        this.ScreenEffects=null;
        if(this.MotionTableBuffer==null){ return; }
        this.MotionTableBuffer->Unmap(0,null);
        this.MotionTableMapped=null;
        _=this.MotionTableBuffer->Release();
        this.MotionTableBuffer=null;
    }
    private void RecordScreenEffects(ref FrameRecording Recording){
        if(this.EnvironmentSettings.Effects is not{ IsActive:true } Settings||this.PresentationMode!=RenderPresentationMode.Lit){
            this.HasEffectHistory=false;
            return;
        }
        var Effects=this.ScreenEffects??=new StageScreenEffects(this.Device!,this.ShaderArtifactPath,FrameCount);
        Effects.EnsureSize(this.Width,this.Height,this.WaitForGpuIdle);
        var ToPrevious=Matrix4x4.CreateTranslation(Settings.OriginMovedMeters);
        var MotionUsable=Settings.HasMotionBlur&&this.HasEffectHistory&&this.EffectHistoryFrame+1==(uint)this.FramesRendered&&float.IsFinite(Settings.OriginMovedMeters.LengthSquared());
        var FogUsable=Settings.HasVolumetricFog&&this.EnvironmentSettings.Fog is not null;
        if(FogUsable||MotionUsable){
            var Barrier=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneDistanceBuffer,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
            this.CommandList->ResourceBarrier(1,&Barrier);
            // どちらの描画も色を読まない。シーン色は描画先のままなので、表に入っている書き込み用の見え方は使わない。
            if(FogUsable){ this.DrawVolumetricFog(Effects,Settings); }
            if(MotionUsable){ this.DrawObjectMotion(Effects,ToPrevious); }
            Barrier=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneDistanceBuffer,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
            this.CommandList->ResourceBarrier(1,&Barrier);
        }
        Effects.Record(this.CommandList,this.FrameIndex,(uint)this.FramesRendered,this.HdrColorBuffer,this.SceneDistanceBuffer,Settings,FogUsable,MotionUsable,
            this.InvertibleViewProjection,ToPrevious*this.PreviousEffectViewProjection,this.CurrentCameraPosition,this.EnvironmentSettings.BloomIntensity);
        if(Settings.HasMotionBlur){ this.RememberMotion(); }
        // この後のカメラプレビューは、主パスの描画先がそのまま束縛されている前提で描く。
        var Hdr=this.HdrRenderTargetHandle;
        var Depth=this.DsvHeap->GetCPUDescriptorHandleForHeapStart();
        this.CommandList->OMSetRenderTargets(2,&Hdr,TRUE,&Depth);
        Recording.RanComputeAfterMainPass=true;
    }
    private void RememberMotion(){
        if(this.PreviousObjectTransforms.Length<this.ObjectCount){
            Array.Resize(ref this.PreviousObjectTransforms,this.ObjectCapacity);
            Array.Resize(ref this.ObjectMotionFrames,this.ObjectCapacity);
        }
        var Frame=(uint)this.FramesRendered;
        for(var ObjectIndex=0;ObjectIndex<this.ObjectCount;ObjectIndex++){
            if(!this.ObjectActive[ObjectIndex]){ continue; }
            this.PreviousObjectTransforms[ObjectIndex]=this.ObjectTransforms[ObjectIndex];
            this.ObjectMotionFrames[ObjectIndex]=Frame;
        }
        this.PreviousEffectViewProjection=this.InvertibleViewProjection;
        this.EffectHistoryFrame=Frame;
        this.HasEffectHistory=true;
    }
    private void OpenEffectTarget(D3D12_CPU_DESCRIPTOR_HANDLE Target,int Width,int Height,in StagePipelineDesc Pipeline){
        this.CommandList->OMSetRenderTargets(1,&Target,FALSE,null);
        var Clear=stackalloc float[4];
        this.CommandList->ClearRenderTargetView(Target,Clear,0,null);
        this.BindMainPassState(this.ResolvePipelineState(Pipeline));
        D3D12_VIEWPORT View=new(){ Width=Width,Height=Height,MaxDepth=1f };
        RECT Scissor=new(){ right=Width,bottom=Height };
        this.CommandList->RSSetViewports(1,&View);
        this.CommandList->RSSetScissorRects(1,&Scissor);
        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    }
    private void DrawVolumetricFog(StageScreenEffects Effects,in ScreenEffectSettings Settings){
        Effects.OpenFog(this.CommandList);
        this.OpenEffectTarget(Effects.FogTarget,Effects.FogWidth,Effects.FogHeight,StagePipelines.VolumetricFog);
        var Values=stackalloc float[4]{ Settings.FogDistanceMeters,Settings.FogAnisotropy,Settings.FogExtinctionScale,(uint)this.FramesRendered&63u };
        this.CommandList->SetGraphicsRoot32BitConstants(DrawConstantsRootParameter,DrawConstantCount,Values,0);
        this.CommandList->DrawInstanced(3,1,0,0);
        Effects.CloseFog(this.CommandList);
    }
    private void DrawObjectMotion(StageScreenEffects Effects,in Matrix4x4 ToPrevious){
        this.MovedObjects.Clear();
        var Table=(Matrix4x4*)(this.MotionTableMapped+(ulong)this.FrameIndex*MaximumMovedObjects*(ulong)sizeof(Matrix4x4));
        for(var ObjectIndex=0;ObjectIndex<this.ObjectCount&&this.MovedObjects.Count<MaximumMovedObjects;ObjectIndex++){
            if(!this.ObjectActive[ObjectIndex]||this.ObjectHiddenFromView[ObjectIndex]||ObjectIndex>=this.ObjectMotionFrames.Length||this.ObjectMotionFrames[ObjectIndex]!=this.EffectHistoryFrame
                ||this.BlendsWithScene(ObjectIndex)){ continue; }
            var World=this.ObjectTransforms[ObjectIndex];
            var Previous=this.PreviousObjectTransforms[ObjectIndex];
            if(!Moved(World*ToPrevious,Previous)||!Matrix4x4.Invert(World,out var Inverse)){ continue; }
            Table[this.MovedObjects.Count]=Inverse*Previous*this.PreviousEffectViewProjection;
            this.MovedObjects.Add(ObjectIndex);
        }
        Effects.OpenMotion(this.CommandList);
        this.OpenEffectTarget(Effects.MotionTarget,this.Width,this.Height,StagePipelines.ObjectMotion);
        for(var Slot=0;Slot<this.MovedObjects.Count;Slot++){
            // 骨で動く体も、体全体の動きだけでぼかす。
            this.DrawPlainMesh(this.MovedObjects[Slot],(uint)Slot);
        }
        Effects.CloseMotion(this.CommandList);
    }
    private static bool Moved(in Matrix4x4 First,in Matrix4x4 Second){
        var Difference=First-Second;
        var Turn=MathF.Abs(Difference.M11)+MathF.Abs(Difference.M12)+MathF.Abs(Difference.M13)+MathF.Abs(Difference.M21)+MathF.Abs(Difference.M22)+MathF.Abs(Difference.M23)
            +MathF.Abs(Difference.M31)+MathF.Abs(Difference.M32)+MathF.Abs(Difference.M33);
        return Turn+Difference.Translation.Length()>1e-3f;
    }
}
