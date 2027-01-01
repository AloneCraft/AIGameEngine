using System.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Pipeline;
using AIGameEngine.Rendering.View;
using AIGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static AIGameEngine.Rendering.Pipeline.StageGpuLayouts;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.Windows.Windows;
namespace AIGameEngine.Graphics.D3D12;
/// <summary>
/// 画面の効果（<see cref="StageScreenEffects"/>）のうち、Stage の束縛で描く所。
/// 霧の光の筋は、光源と影の一覧を使って視線をたどる。動いた物は、前のフレームの画面での位置との差を描く。
/// </summary>
public sealed unsafe partial class StageRenderer{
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
    /// <summary>動いた物の表の先頭に置く、共通の値の数（StageSurface.hlsl の MovedClipSlot と MovedTimeSlot）。</summary>
    private const int MovedSharedSlots=2;
    /// <summary>前のフレームで、材質の計算に渡した時刻。</summary>
    private (float Seconds,float DeltaSeconds)EarlierMaterialTime;
    private Matrix4x4 PreviousEffectViewProjection;
    private uint EffectHistoryFrame;
    private bool HasEffectHistory;
    /// <summary>前のコマで、描画空間の原点（カメラ）が動いた距離（m）。</summary>
    private float EarlierOriginMove;
    /// <summary>描く場所をずらす点の数。1 画素の中をむらなく覆う列（Halton）を、この数で繰り返す。</summary>
    private const uint ViewShiftCount=16;
    /// <summary>視点が止まっている間と動いている間に、平均するコマの数の上限。</summary>
    private const int StillFrames=32,MovingFrames=10;
    /// <summary>このコマの視点のずれ（クリップ空間）。ずらさないコマは 0。</summary>
    private Vector2 ViewShift;
    private Matrix4x4 UnshiftedViewProjection,UnshiftedAuxiliaryViewProjection;
    private int TemporalFrames;
    private Matrix4x4 ViewShiftMatrix=>Matrix4x4.Identity with{M41=this.ViewShift.X,M42=this.ViewShift.Y};
    /// <summary>続くコマを重ねるか。画素の角が絵の一部の粗い画面と、2 つの絵を並べる影の比較では重ねない。</summary>
    private bool TemporalActive=>this.PresentationMode==RenderPresentationMode.Lit&&!this.PixelLookSettings.IsEnabled&&!this.ShadowSettings.Compare
        &&this.EnvironmentSettings.Effects is{TemporalAntialias:true};
    /// <summary>重ねるコマのために、描く場所を 1 画素の中でずらす。影と光源の計画は、ずらす前の視点で済んでいる。<see cref="RestoreView"/> で戻す。</summary>
    private void ShiftView(){
        this.UnshiftedViewProjection=this.CurrentViewProjection;
        this.UnshiftedAuxiliaryViewProjection=this.CurrentAuxiliaryViewProjection;
        this.ViewShift=Vector2.Zero;
        if(!this.TemporalActive){return;}
        var Index=(uint)this.FramesRendered%ViewShiftCount+1u;
        this.ViewShift=new((Halton(Index,2)*2f-1f)/this.Width,(Halton(Index,3)*2f-1f)/this.Height);
        var Shift=this.ViewShiftMatrix;
        this.CurrentViewProjection*=Shift;
        this.CurrentAuxiliaryViewProjection*=Shift;
    }
    private void RestoreView(){
        if(this.ViewShift==Vector2.Zero){return;}
        this.CurrentViewProjection=this.UnshiftedViewProjection;
        this.CurrentAuxiliaryViewProjection=this.UnshiftedAuxiliaryViewProjection;
        this.ViewShift=Vector2.Zero;
    }
    internal static float Halton(uint Index,uint Base){
        var (Result,Share)=(0f,1f);
        for(;Index>0u;Index/=Base){
            Share/=Base;
            Result+=Share*(Index%Base);
        }
        return Result;
    }
    private ulong MotionTableAddress=>this.MotionTableBuffer->GetGPUVirtualAddress()+(ulong)this.FrameIndex*MaximumMovedObjects*(ulong)sizeof(Matrix4x4);
    private void CreateMotionTable()=>
        this.CreateUploadBuffer((uint)(MaximumMovedObjects*sizeof(Matrix4x4)*FrameCount),out this.MotionTableBuffer,out this.MotionTableMapped,"creating the moved-object table");
    private void ReleaseMotionTable(){
        this.ScreenEffects?.Dispose();
        this.ScreenEffects=null;
        if(this.MotionTableBuffer==null){return;}
        this.MotionTableBuffer->Unmap(0,null);
        this.MotionTableMapped=null;
        _=this.MotionTableBuffer->Release();
        this.MotionTableBuffer=null;
    }
    private void RecordScreenEffects(ref FrameRecording Recording){
        if(this.PresentationMode!=RenderPresentationMode.Lit){
            this.HasEffectHistory=false;
            return;
        }
        var (Before,After)=(this.HasScreenMaterials(MaterialProgramScreenPlace.BeforeFocus),this.HasScreenMaterials(MaterialProgramScreenPlace.AfterFocus));
        if(this.EnvironmentSettings.Effects is not{IsActive:true} Settings){
            this.HasEffectHistory=false;
            if(Before){this.DrawScreenMaterials(MaterialProgramScreenPlace.BeforeFocus);}
            if(After){this.DrawScreenMaterials(MaterialProgramScreenPlace.AfterFocus);}
            if(Before||After){
                this.MeterExposure(ref Recording);
                this.ReturnToMainTargets(ref Recording);
            }
            return;
        }
        var Effects=this.ScreenEffects??=new StageScreenEffects(this.Device!,this.ShaderArtifactPath,FrameCount);
        Effects.EnsureSize(this.Width,this.Height,this.WaitForGpuIdle);
        if(Settings.Kernel is{}Kernel){Effects.EnsureWaves(Kernel,this.WaitForGpuIdle);}
        var ToPrevious=Matrix4x4.CreateTranslation(Settings.OriginMovedMeters);
        var OriginMove=Settings.OriginMovedMeters.Length();
        var MotionUsable=Settings.NeedsMotion&&this.HasEffectHistory&&this.EffectHistoryFrame+1==(uint)this.FramesRendered&&float.IsFinite(OriginMove)
            &&!CameraCut.Happened(OriginMove,this.EarlierOriginMove);
        this.EarlierOriginMove=OriginMove;
        var FogUsable=Settings.HasVolumetricFog&&this.EnvironmentSettings.Fog is not null;
        if(FogUsable||MotionUsable){
            var Barrier=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneDistanceBuffer,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
            this.CommandList->ResourceBarrier(1,&Barrier);
            // どちらの描画も色を読まない。シーン色は描画先のままなので、表に入っている書き込み用の見え方は使わない。
            if(FogUsable){this.DrawVolumetricFog(Effects,Settings);}
            if(MotionUsable){this.DrawObjectMotion(Effects,ToPrevious);}
            Barrier=D3D12_RESOURCE_BARRIER.InitTransition(this.SceneDistanceBuffer,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
            this.CommandList->ResourceBarrier(1,&Barrier);
        }
        // 画面の材質を間に掛けるときだけ、効果を前と後ろに分ける。
        var Rest=Settings;
        var Continues=false;
        if(this.TemporalActive){
            // 光の筋のざらつきも一緒にならすため、霧を先に掛ける。ぼけやにじみは、ならした絵から作る。
            if(FogUsable){this.ApplyScreenEffects(Effects,Settings.OnlyFog,ToPrevious,true,false,ref Continues);}
            (Rest,FogUsable)=(Rest with{FogDistanceMeters=0f},false);
            this.BlendWithEarlier(Effects,ToPrevious,MotionUsable);
        }
        if(Before){
            if(FogUsable){this.ApplyScreenEffects(Effects,Rest.OnlyFog,ToPrevious,true,false,ref Continues);}
            this.DrawScreenMaterials(MaterialProgramScreenPlace.BeforeFocus);
            if(!After){this.MeterExposure(ref Recording);}
            (Rest,FogUsable)=(Rest with{FogDistanceMeters=0f},false);
        }
        if(After){
            if(FogUsable||Rest.HasDepthOfField){
                var Early=Rest.OnlyFocus with{FogDistanceMeters=Rest.FogDistanceMeters};
                this.ApplyScreenEffects(Effects,Early,ToPrevious,FogUsable,false,ref Continues);
            }
            this.DrawScreenMaterials(MaterialProgramScreenPlace.AfterFocus);
            this.MeterExposure(ref Recording);
            (Rest,FogUsable)=(Rest.Late,false);
        }
        this.ApplyScreenEffects(Effects,Rest,ToPrevious,FogUsable,MotionUsable&&Settings.HasMotionBlur,ref Continues);
        if(Settings.NeedsMotion){this.RememberMotion();}
        this.ReturnToMainTargets(ref Recording);
    }
    /// <summary>
    /// このコマの絵を、前のコマまでの平均と重ねる。視点が止まっている間は同じ重さで平均し、動いている間は新しい絵を重くする。
    /// </summary>
    private void BlendWithEarlier(StageScreenEffects Effects,in Matrix4x4 ToPrevious,bool MotionUsable){
        if(!MotionUsable||!Effects.HasTemporalHistory){
            this.TemporalFrames=0;
        }else if(ToPrevious.Translation==Vector3.Zero&&this.PreviousEffectViewProjection==this.UnshiftedInvertibleViewProjection){
            this.TemporalFrames=Math.Min(this.TemporalFrames+1,StillFrames-1);
        }else{
            this.TemporalFrames=Math.Min(this.TemporalFrames+1,MovingFrames-1);
        }
        Effects.BlendTemporal(this.CommandList,this.FrameIndex,this.HdrColorBuffer,this.SceneDistanceBuffer,this.InvertibleViewProjection,
            ToPrevious*this.PreviousClip,this.CurrentCameraPosition,1f/(this.TemporalFrames+1),1f/MovingFrames,(uint)this.FramesRendered);
    }
    /// <summary>前のコマの画面へ写す行列。このコマのずれを足してあるので、止まっている物の動きは 0 になる。</summary>
    private Matrix4x4 PreviousClip=>this.PreviousEffectViewProjection*this.ViewShiftMatrix;
    private Matrix4x4 UnshiftedInvertibleViewProjection=>
        this.CurrentViewDepth.Encoding==RenderDepthEncoding.Logarithmic?this.UnshiftedAuxiliaryViewProjection:this.UnshiftedViewProjection;
    private void ApplyScreenEffects(StageScreenEffects Effects,in ScreenEffectSettings Settings,in Matrix4x4 ToPrevious,bool Fog,bool Motion,ref bool Continues){
        Effects.Record(this.CommandList,this.FrameIndex,(uint)this.FramesRendered,this.HdrColorBuffer,this.SceneDistanceBuffer,Settings,Fog,Motion,
            this.InvertibleViewProjection,ToPrevious*this.PreviousClip,this.CurrentCameraPosition,this.EnvironmentSettings.BloomIntensity,
            this.EffectPicture(Settings.Flares?.Shape,RenderTextureColorSpace.Srgb),this.EffectPicture(Settings.Dirt?.Image,RenderTextureColorSpace.Srgb),this.EffectPicture(Settings.Kernel?.Image,RenderTextureColorSpace.Srgb),this.MaterialTime.DeltaSeconds,Continues);
        Continues=true;
    }
    /// <summary>画面の効果と、周りの景色の光が読む画像を用意する。画像は、フレームを記録する前に作る。</summary>
    private void PrepareEffectPictures(){
        if(this.EnvironmentSettings.AmbientImage is{}Ambient){_=this.GetOrCreateMaterialTexture(Ambient.Image,RenderTextureColorSpace.Srgb);}
        if(this.EnvironmentSettings.Effects is not{}Settings){return;}
        if(Settings.Flares?.Shape is{}Shape){_=this.GetOrCreateMaterialTexture(Shape,RenderTextureColorSpace.Srgb);}
        if(Settings.Dirt?.Image is{}Dirt){_=this.GetOrCreateMaterialTexture(Dirt,RenderTextureColorSpace.Srgb);}
        if(Settings.Kernel?.Image is{}Kernel){_=this.GetOrCreateMaterialTexture(Kernel,RenderTextureColorSpace.Srgb);}
        if(Settings.Tables is{}Tables){
            _=this.GetOrCreateMaterialTexture(Tables.First,RenderTextureColorSpace.Linear);
            if(Tables.Second is{}Second){_=this.GetOrCreateMaterialTexture(Second,RenderTextureColorSpace.Linear);}
        }
    }
    /// <summary><see cref="PrepareEffectPictures"/> で作った画像。無ければ null。</summary>
    private ID3D12Resource*EffectPicture(RenderTextureResource?Picture,RenderTextureColorSpace ColorSpace){
        if(Picture is null||!this.ResidentTextures.TryGetValue((Picture.ContentHash,Picture.PreparedColorSpace??ColorSpace),out var Known)){return null;}
        return (ID3D12Resource*)Known;
    }
    /// <summary>完成した絵の色を、表で置き換える。画面 UI を重ねる前に呼ぶ。描画先の束縛は変わらない。</summary>
    private void GradeOutput(ID3D12Resource*Output){
        if(this.PresentationMode!=RenderPresentationMode.Lit||this.EnvironmentSettings.Effects?.Tables is not{}Tables){return;}
        var First=this.EffectPicture(Tables.First,RenderTextureColorSpace.Linear);
        if(First==null){return;}
        var Effects=this.ScreenEffects??=new StageScreenEffects(this.Device!,this.ShaderArtifactPath,FrameCount);
        Effects.EnsureDisplay(this.OutputWidth,this.OutputHeight,this.WaitForGpuIdle);
        Effects.GradeDisplay(this.CommandList,this.FrameIndex,Output,First,Tables.FirstWeight,this.EffectPicture(Tables.Second,RenderTextureColorSpace.Linear),Tables.SecondWeight);
    }
    /// <summary>完成した絵の輪郭をならす。色の表と画面 UI より前に呼ぶ。描画先の束縛は変わらない。粗い画面の絵は、角を残す。</summary>
    private void AntialiasOutput(ID3D12Resource*Output){
        if(this.PresentationMode!=RenderPresentationMode.Lit||!this.EnvironmentSettings.Fxaa){return;}
        var Effects=this.ScreenEffects??=new StageScreenEffects(this.Device!,this.ShaderArtifactPath,FrameCount);
        Effects.EnsureDisplay(this.OutputWidth,this.OutputHeight,this.WaitForGpuIdle);
        Effects.AntialiasDisplay(this.CommandList,this.FrameIndex,Output);
    }
    private void ReturnToMainTargets(ref FrameRecording Recording){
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
            if(!this.ObjectActive[ObjectIndex]){continue;}
            this.PreviousObjectTransforms[ObjectIndex]=this.ObjectTransforms[ObjectIndex];
            this.ObjectMotionFrames[ObjectIndex]=Frame;
        }
        this.PreviousEffectViewProjection=this.UnshiftedInvertibleViewProjection;
        this.EarlierMaterialTime=this.MaterialTime;
        this.EffectHistoryFrame=Frame;
        this.HasEffectHistory=true;
    }
    private void OpenEffectTarget(D3D12_CPU_DESCRIPTOR_HANDLE Target,int Width,int Height,in StagePipelineDesc Pipeline){
        this.CommandList->OMSetRenderTargets(1,&Target,FALSE,null);
        var Clear=stackalloc float[4];
        this.CommandList->ClearRenderTargetView(Target,Clear,0,null);
        this.BindMainPassState(this.ResolvePipelineState(Pipeline));
        D3D12_VIEWPORT View=new(){Width=Width,Height=Height,MaxDepth=1f};
        RECT Scissor=new(){right=Width,bottom=Height};
        this.CommandList->RSSetViewports(1,&View);
        this.CommandList->RSSetScissorRects(1,&Scissor);
        this.CommandList->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    }
    private void DrawVolumetricFog(StageScreenEffects Effects,in ScreenEffectSettings Settings){
        Effects.OpenFog(this.CommandList);
        this.OpenEffectTarget(Effects.FogTarget,Effects.FogWidth,Effects.FogHeight,StagePipelines.VolumetricFog);
        var Values=stackalloc float[4]{Settings.FogDistanceMeters,Settings.FogAnisotropy,Settings.FogExtinctionScale,(uint)this.FramesRendered&63u};
        this.CommandList->SetGraphicsRoot32BitConstants(DrawConstantsRootParameter,DrawConstantCount,Values,0);
        this.CommandList->DrawInstanced(3,1,0,0);
        Effects.CloseFog(this.CommandList);
    }
    private void DrawObjectMotion(StageScreenEffects Effects,in Matrix4x4 ToPrevious){
        this.MovedObjects.Clear();
        var PreviousClip=this.PreviousClip;
        var Table=(Matrix4x4*)(this.MotionTableMapped+(ulong)this.FrameIndex*MaximumMovedObjects*(ulong)sizeof(Matrix4x4));
        Table[0]=ToPrevious*PreviousClip;
        Table[1]=new(){M11=this.EarlierMaterialTime.Seconds,M12=this.EarlierMaterialTime.DeltaSeconds};
        Matrix4x4.Invert(ToPrevious,out var FromPrevious);
        for(var ObjectIndex=0;ObjectIndex<this.ObjectCount&&this.MovedObjects.Count<MaximumMovedObjects-MovedSharedSlots;ObjectIndex++){
            if(!this.ObjectActive[ObjectIndex]||this.ObjectHiddenFromView[ObjectIndex]||ObjectIndex>=this.ObjectMotionFrames.Length||this.ObjectMotionFrames[ObjectIndex]!=this.EffectHistoryFrame
                ||this.BlendsWithScene(ObjectIndex)){continue;}
            var World=this.ObjectTransforms[ObjectIndex];
            var Previous=this.PreviousObjectTransforms[ObjectIndex];
            var Offsets=this.MovesVertices(ObjectIndex);
            if(!Offsets&&!Moved(World*ToPrevious,Previous)&&!this.TryEarlierVertices(ObjectIndex,out _)){continue;}
            // 材質の計算は、世界の場所でも頂点を動かす。前の場所を今の原点から測って渡し、画面へは計算の後で写す。
            var Slot=MovedSharedSlots+this.MovedObjects.Count;
            if(Offsets){Table[Slot]=Previous*FromPrevious;}else{Table[Slot]=Previous*PreviousClip;}
            this.MovedObjects.Add(ObjectIndex);
        }
        Effects.OpenMotion(this.CommandList);
        this.OpenEffectTarget(Effects.MotionTarget,this.Width,this.Height,StagePipelines.ObjectMotion);
        var Base=this.ResolvePipelineState(StagePipelines.ObjectMotion);
        var Bound=Base;
        for(var Index=0;Index<this.MovedObjects.Count;Index++){
            // 2 本目の頂点の列は、前のフレームの場所。形が変わらない物は、今の場所と同じ。
            var ObjectIndex=this.MovedObjects[Index];
            var Pipeline=Base;
            if(this.MovesVertices(ObjectIndex)){Pipeline=this.ProgramPipeline(StagePipelines.ObjectMotion,this.ProgramOf(ObjectIndex));}
            if(Bound!=Pipeline){
                Bound=Pipeline;
                this.CommandList->SetPipelineState(Pipeline);
            }
            if(!this.TryEarlierVertices(ObjectIndex,out var Earlier)){Earlier=this.VertexBufferViews[this.ObjectMeshIndices[ObjectIndex]];}
            this.CommandList->IASetVertexBuffers(1,1,&Earlier);
            this.DrawPlainMesh(ObjectIndex,(uint)(MovedSharedSlots+Index));
        }
        Effects.CloseMotion(this.CommandList);
    }
    /// <summary>骨・布・粒のように、このフレームで頂点が動いた物の、前のフレームの頂点の場所。</summary>
    private bool TryEarlierVertices(int ObjectIndex,out D3D12_VERTEX_BUFFER_VIEW View){
        var MeshIndex=this.ObjectMeshIndices[ObjectIndex];
        return this.Skinning!.TryEarlier(MeshIndex,out View)||this.DynamicMeshes!.TryEarlier(MeshIndex,out View);
    }
    private static bool Moved(in Matrix4x4 First,in Matrix4x4 Second){
        var Difference=First-Second;
        var Turn=MathF.Abs(Difference.M11)+MathF.Abs(Difference.M12)+MathF.Abs(Difference.M13)+MathF.Abs(Difference.M21)+MathF.Abs(Difference.M22)+MathF.Abs(Difference.M23)
            +MathF.Abs(Difference.M31)+MathF.Abs(Difference.M32)+MathF.Abs(Difference.M33);
        return Turn+Difference.Translation.Length()>1e-3f;
    }
}
