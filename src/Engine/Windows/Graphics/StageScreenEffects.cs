using AIGameEngine.Rendering;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AIGameEngine.ShaderArtifacts;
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
namespace AIGameEngine.Graphics.D3D12;
/// <summary>
/// 画面の効果（<see cref="ScreenEffectSettings"/>）。ScreenEffects.hlsl を、効果ごとに何回か実行する。
/// 霧の光の筋（<see cref="FogTarget"/>）と、動いた物の画面上の動き（<see cref="MotionTarget"/>）は、Stage の束縛を使うので <see cref="StageRenderer"/> が先に描く。
/// 色は 2 枚の画像を行き来させ、最後にシーン色へ戻す。どの画像も、使わない間はシェーダーから読める状態にしておく。
/// 完成した絵の上に重ねる画面 UI のための加工（<see cref="BlurDisplay"/>、<see cref="EncodeDisplay"/>）も、同じシェーダーで行う。こちらは表示用の値のまま扱う。
/// </summary>
internal sealed unsafe partial class StageScreenEffects:IDisposable{
    internal const string ArtifactFileName="ScreenEffects.cgeshaderartifact";
    internal const DXGI_FORMAT TargetFormat=DXGI_FORMAT_R16G16B16A16_FLOAT;
    private const int BloomLevels=BloomLayers.Count;
    /// <summary>重ねるにじみの、1 枚のぼけの半径の上限（その段の画素）。</summary>
    private const float MaximumGlowRadius=127f;
    /// <summary>動きの最大を調べる区切りの、一辺の最小。ぶれの長さの上限が大きければ、区切りも大きくする。</summary>
    private const int MinimumMotionTile=20;
    private const uint ScenePasses=64;
    /// <summary>シーンの加工のうち、色の表（<see cref="GradeDisplay"/>）のために空けておく番号。</summary>
    private const uint GradePass=ScenePasses-1;
    /// <summary>シーンの加工のうち、輪郭をならす加工（<see cref="AntialiasDisplay"/>）のために空けておく番号。</summary>
    private const uint AntialiasPass=ScenePasses-2;
    /// <summary>シーンの加工のうち、続くコマを重ねる加工（<see cref="BlendTemporal"/>）のために空けておく番号。</summary>
    private const uint TemporalPass=ScenePasses-3;
    /// <summary>レンズの光の輪を集めるときの、輪の一辺の上限（画素）。大きい輪は、小さく縮めた絵で集める。</summary>
    private const float MaximumFlareSize=24f;
    /// <summary>1 フレームに、画面 UI のために加工できる回数。</summary>
    private const uint DisplayPasses=64;
    private const uint MaximumPasses=ScenePasses+DisplayPasses;
    private const uint ViewsPerPass=5;
    private const uint ConstantsStride=512;
    private const D3D12_RESOURCE_STATES ReadState=D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE|D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE;
    /// <summary>ScreenEffects.hlsl の <c>Pass.x</c>。</summary>
    private enum Kind:uint{Fog,FocusGather,FocusComposite,Velocity,VelocityTile,MotionBlur,BloomDown,BloomUp,Finish,DisplayBlur,DisplayEncode,GlowDown,GlowBlur,FlareBright,FlareSpread,FlareAdd,DisplayGrade,DisplayAntialias,WaveLoad,WaveKernel,Wave,WaveMultiply,WaveStore,Temporal}
    [StructLayout(LayoutKind.Sequential)]
    private struct Constants{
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
        internal Vector4 D;
        internal GradeRows Grade;
    }
    [InlineArray(ColorGrading.Rows)]
    private struct GradeRows{
        private Vector4 First;
    }
    private readonly GraphicsDevice Device;
    private readonly string ArtifactPath;
    private readonly uint FrameCount;
    private readonly ID3D12Resource*[]Down=new ID3D12Resource*[BloomLevels];
    private readonly ID3D12Resource*[]Up=new ID3D12Resource*[BloomLevels];
    /// <summary>横だけぼかした、途中の画像。</summary>
    private readonly ID3D12Resource*[]Side=new ID3D12Resource*[BloomLevels];
    private ID3D12Resource*Work;
    private ID3D12Resource*Fog;
    private ID3D12Resource*Focus;
    private ID3D12Resource*Motion;
    private ID3D12Resource*Velocity;
    private ID3D12Resource*VelocityTiles;
    /// <summary>重ねた絵（rgb は対数）と、今の絵との明るさのずれの平均（a）。2 枚を交互に、前のコマの絵と書く先に使う。使うときに作る。</summary>
    private readonly ID3D12Resource*[]Blended=new ID3D12Resource*[2];
    private int BlendedNow;
    internal bool HasTemporalHistory{get;private set;}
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
    /// <summary>完成した絵の写し。</summary>
    private ID3D12Resource*DisplayCopy;
    private readonly ID3D12Resource*[]DisplayWork=new ID3D12Resource*[2];
    private ID3D12Resource*DisplaySurface;
    /// <summary>色の表を通した絵。使うときに作る。</summary>
    private ID3D12Resource*DisplayGraded;
    private int DisplayWidth;
    private int DisplayHeight;
    private uint DisplaySlot;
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
        if(this.Work!=null&&this.Width==Width&&this.Height==Height){return;}
        if(this.Work!=null){WaitForGpuIdle();}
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
            this.Up[Level]=this.CreateTexture(LevelWidth,LevelHeight,false);
            this.Side[Level]=this.CreateTexture(LevelWidth,LevelHeight,false);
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
    /// 1 フレームに 2 回目からは <paramref name="Continues"/> を true にして、前の値の置き場を残す。
    /// </summary>
    /// <param name="FrameSeconds">このコマの時間。ぶれの長さを決める。</param>
    /// <param name="FlareShape">レンズの光の形。無しなら丸。</param>
    /// <param name="Dirt">レンズの汚れ。</param>
    /// <param name="KernelImage">にじみの形。どの画像も、画素シェーダーから読める状態で受け取り、同じ状態で返す。</param>
    internal void Record(ID3D12GraphicsCommandList*List,uint FrameIndex,uint FrameNumber,ID3D12Resource*SceneColor,ID3D12Resource*SceneDistance,in ScreenEffectSettings Settings,
        bool FogDrawn,bool MotionDrawn,in Matrix4x4 ViewProjection,in Matrix4x4 PreviousClip,Vector3 CameraPosition,float BloomIntensity,ID3D12Resource*FlareShape,ID3D12Resource*Dirt,ID3D12Resource*KernelImage,float FrameSeconds,bool Continues=false){
        if(!Continues){this.Slot=FrameIndex*MaximumPasses;}
        if(!Matrix4x4.Invert(ViewProjection,out var Inverse)){Inverse=Matrix4x4.Identity;}
        var Shared=new Constants{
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
        void Run(Kind Kind,ID3D12Resource*Source,ID3D12Resource*First,ID3D12Resource*Second,ID3D12Resource*Target,Constants Values)
            =>this.RunPass(List,this.Slot++,Kind,Source,TargetFormat,SceneDistance,First,Second,Target,Values);
        void Replace(Kind Kind,ID3D12Resource*First,ID3D12Resource*Second,in Constants Values){
            Run(Kind,Current,First,Second,Other,Values);
            var Written=Other;
            Other=Current;
            Current=Written;
        }
        if(FogDrawn){Replace(Kind.Fog,this.Fog,null,Shared);}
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
            Values.A=new(Settings.MotionBlurScale(FrameSeconds),Longest,Math.Max(MinimumMotionTile,MathF.Ceiling(Longest*0.5f)),0f);
            Run(Kind.Velocity,Current,this.Motion,null,this.Velocity,Values);
            Run(Kind.VelocityTile,Current,this.Velocity,null,this.VelocityTiles,Values);
            Replace(Kind.MotionBlur,this.Velocity,this.VelocityTiles,Values);
        }
        var Glowing=Settings.HasWideBloom&&BloomIntensity>0f;
        var Bloom=this.Up[0];
        // 形の画像で広げるにじみは、割合を絵の側に掛け終えている。
        var (SceneShare,GlowStrength)=(Vector3.One,BloomIntensity);
        if(Glowing&&Settings.Kernel is{}Kernel&&KernelImage!=null){
            (SceneShare,GlowStrength)=(this.RunWaves(List,Current,KernelImage,Kernel,BloomIntensity,Bloom,Shared),1f);
        }else if(Glowing&&Settings.BloomGlow is{} Glow){
            var Source=Current;
            for(var Level=0;Level<BloomLevels;Level++){
                var Values=Shared;
                if(Level==0&&Glow.Threshold>-1f){Values.A=new(1f,Glow.Threshold,0f,0f);}
                Run(Kind.GlowDown,Source,null,null,this.Down[Level],Values);
                Source=this.Down[Level];
            }
            // 粗い段から順に、ぼかした物を足していく。
            Bloom=null;
            for(var Level=BloomLevels-1;Level>=0;Level--){
                var Layer=Glow.Layers[Level];
                if(Layer.W<=0f){continue;}
                var Radius=Math.Clamp(Math.Max(this.Width>>(Level+1),1)*Layer.W*Glow.SizeScale*0.005f,1e-3f,MaximumGlowRadius);
                var Values=Shared;
                Values.A=new(1f,0f,Radius,0f);
                Values.B=new(1f,1f,1f,0f);
                Run(Kind.GlowBlur,this.Down[Level],null,null,this.Side[Level],Values);
                Values.A=new(0f,1f,Radius,0f);
                Values.B=new(new Vector3(Layer.X,Layer.Y,Layer.Z)/BloomLevels,0f);
                if(Bloom!=null){Values.B.W=1f;}
                Run(Kind.GlowBlur,this.Side[Level],Bloom,null,this.Up[Level],Values);
                Bloom=this.Up[Level];
            }
            Glowing=Bloom!=null;
            if(Glowing){(SceneShare,GlowStrength)=Glow.Shares(BloomIntensity);}
        }else if(Glowing){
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
        if(Glowing&&Settings.Flares is{}Flares){
            // 明るい点を輪の形に広げ、画面の中心をはさんで並べる。にじみを作り終えたので、縮めた絵の置き場を使い回す。
            var Values=Shared;
            Values.A=new(Flares.Threshold,0f,0f,0f);
            Run(Kind.FlareBright,Current,null,null,this.Down[0],Values);
            var Level=0;
            float Size;
            do{
                Level++;
                Run(Kind.GlowDown,this.Down[Level-1],null,null,this.Down[Level],Shared);
                // Unreal は、画面の幅の「％の 2 倍」に広げる。
                Size=Flares.SizePercent*0.02f*Math.Max(this.Width>>(Level+1),1);
            }while(Size>MaximumFlareSize&&Level<BloomLevels-1);
            Values.A=new(Math.Max(Size,1f),0f,0f,0f);
            if(FlareShape!=null){Values.A.Y=1f;}
            Borrow(List,FlareShape,true);
            this.RunPass(List,this.Slot++,Kind.FlareSpread,this.Down[Level],TargetFormat,SceneDistance,FlareShape,null,this.Side[Level-1],Values,PictureFormat(FlareShape,true));
            Borrow(List,FlareShape,false);
            Values.B=new(Flares.Tint*Flares.Intensity*(BloomIntensity/GlowStrength),0f);
            // 足す先の大きさは半分の画面。にじみの細かい段と同じ。
            var Target=this.Side[0];
            if(Level==1){Target=this.Down[0];}
            Run(Kind.FlareAdd,this.Side[Level-1],Bloom,null,Target,Values);
            Bloom=Target;
        }
        if(Settings.HasFinish){
            var Values=Shared;
            Values.A=new(0f,Settings.Vignette,Settings.ChromaticAberration,Settings.Grain);
            if(Glowing){Values.A.X=GlowStrength;}
            Values.B=new(Settings.Saturation,Settings.Contrast,0f,0f);
            Values.C=new(Settings.Tint*SceneShare,0f);
            if(Settings.Grading is{}Grading){Grading.Write(Values.Grade);}
            if(Glowing&&Dirt!=null&&Settings.Dirt is{}Smear){Values.D=new(Smear.Strength,1f);}
            Borrow(List,Dirt,true);
            this.RunPass(List,this.Slot++,Kind.Finish,Current,TargetFormat,SceneDistance,Bloom,Dirt,Other,Values,SecondFormat:PictureFormat(Dirt,true));
            Borrow(List,Dirt,false);
            var Written=Other;
            Other=Current;
            Current=Written;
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
    /// <summary>
    /// シーン色を、前のコマまでを重ねた絵と混ぜて置き換える。1 フレームに 1 度だけ呼ぶ。<paramref name="SceneColor"/> と <paramref name="SceneDistance"/> は描画先の状態で受け取り、同じ状態で返す。
    /// </summary>
    /// <param name="NewShare">止まっている所で、新しい絵を混ぜる割合。1 なら前の絵を使わない。</param>
    /// <param name="MovingShare">動いている所で、新しい絵を混ぜる割合の下限。</param>
    /// <param name="Frame">描いたコマの番号。保存するときの端数の丸め方を、コマごとに変える。</param>
    internal void BlendTemporal(ID3D12GraphicsCommandList*List,uint FrameIndex,ID3D12Resource*SceneColor,ID3D12Resource*SceneDistance,in Matrix4x4 ViewProjection,in Matrix4x4 PreviousClip,Vector3 CameraPosition,float NewShare,float MovingShare,uint Frame){
        for(var Index=0;Index<this.Blended.Length;Index++){
            if(this.Blended[Index]==null){this.Blended[Index]=this.CreateTexture(this.Width,this.Height,false);}
        }
        if(!Matrix4x4.Invert(ViewProjection,out var Inverse)){(Inverse,NewShare)=(Matrix4x4.Identity,1f);}
        var Before=this.Blended[this.BlendedNow];
        this.BlendedNow^=1;
        var After=this.Blended[this.BlendedNow];
        Barrier(List,SceneColor,D3D12_RESOURCE_STATE_RENDER_TARGET,ReadState);
        Barrier(List,SceneDistance,D3D12_RESOURCE_STATE_RENDER_TARGET,ReadState);
        List->SetComputeRootSignature(this.RootSignature);
        List->SetPipelineState(this.PipelineState);
        var Heap=this.Heap;
        List->SetDescriptorHeaps(1,&Heap);
        this.RunPass(List,FrameIndex*MaximumPasses+TemporalPass,Kind.Temporal,SceneColor,TargetFormat,SceneDistance,this.Motion,Before,After,new Constants{
            InverseViewProjection=Inverse,PreviousClip=PreviousClip,CameraPosition=new(CameraPosition,0f),A=new(NewShare,Math.Max(NewShare,MovingShare),Frame%64u,0f),
        });
        Barrier(List,After,ReadState,D3D12_RESOURCE_STATE_COPY_SOURCE);
        Barrier(List,SceneColor,ReadState,D3D12_RESOURCE_STATE_COPY_DEST);
        List->CopyResource(SceneColor,After);
        Barrier(List,After,D3D12_RESOURCE_STATE_COPY_SOURCE,ReadState);
        Barrier(List,SceneColor,D3D12_RESOURCE_STATE_COPY_DEST,D3D12_RESOURCE_STATE_RENDER_TARGET);
        Barrier(List,SceneDistance,ReadState,D3D12_RESOURCE_STATE_RENDER_TARGET);
        this.HasTemporalHistory=true;
    }
    private void RunPass(ID3D12GraphicsCommandList*List,uint Pass,Kind Kind,ID3D12Resource*Source,DXGI_FORMAT SourceFormat,ID3D12Resource*SceneDistance,ID3D12Resource*First,ID3D12Resource*Second,ID3D12Resource*Target,Constants Values,
        DXGI_FORMAT FirstFormat=TargetFormat,DXGI_FORMAT SecondFormat=TargetFormat){
        var SourceDesc=Source->GetDesc();
        var TargetDesc=Target->GetDesc();
        Values.Kind=(uint)Kind;
        Values.Width=(uint)TargetDesc.Width;
        Values.Height=TargetDesc.Height;
        Values.SourceSize=new(SourceDesc.Width,SourceDesc.Height,1f/SourceDesc.Width,1f/SourceDesc.Height);
        *(Constants*)(this.MappedConstants+Pass*ConstantsStride)=Values;
        var View=Pass*ViewsPerPass;
        this.WriteRead(Source,SourceFormat,View);
        this.WriteRead(SceneDistance,DXGI_FORMAT_R32_FLOAT,View+1);
        this.WriteRead(First,FirstFormat,View+2);
        this.WriteRead(Second,SecondFormat,View+3);
        D3D12_UNORDERED_ACCESS_VIEW_DESC Uav=new(){Format=TargetDesc.Format,ViewDimension=D3D12_UAV_DIMENSION.D3D12_UAV_DIMENSION_TEXTURE2D};
        this.Device.Device->CreateUnorderedAccessView(Target,null,&Uav,new D3D12_CPU_DESCRIPTOR_HANDLE(this.Heap->GetCPUDescriptorHandleForHeapStart(),(int)(View+4),this.DescriptorSize));
        Barrier(List,Target,ReadState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        List->SetComputeRootConstantBufferView(0,this.ConstantsBuffer->GetGPUVirtualAddress()+Pass*ConstantsStride);
        List->SetComputeRootDescriptorTable(1,new D3D12_GPU_DESCRIPTOR_HANDLE(this.Heap->GetGPUDescriptorHandleForHeapStart(),(int)View,this.DescriptorSize));
        List->SetComputeRootDescriptorTable(2,new D3D12_GPU_DESCRIPTOR_HANDLE(this.Heap->GetGPUDescriptorHandleForHeapStart(),(int)(View+4),this.DescriptorSize));
        List->Dispatch((Values.Width+7u)/8u,(Values.Height+7u)/8u,1);
        Barrier(List,Target,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,ReadState);
    }
    /// <summary>素材の画像の読み方。8 ビットの画像は形を決めずに作ってあるので、色なら sRGB から線形に直して読む。</summary>
    internal static DXGI_FORMAT PictureFormat(ID3D12Resource*Picture,bool Color){
        if(Picture==null){return TargetFormat;}
        var Format=Picture->GetDesc().Format;
        if(Format!=DXGI_FORMAT_R8G8B8A8_TYPELESS){return Format;}
        if(Color){return DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;}
        return DXGI_FORMAT_R8G8B8A8_UNORM;
    }
    /// <summary>画素シェーダー用に置いてある素材の画像を、この型の計算から読める状態にするか、元へ戻す。</summary>
    internal static void Borrow(ID3D12GraphicsCommandList*List,ID3D12Resource*Picture,bool Read){
        if(Picture==null){return;}
        if(Read){Barrier(List,Picture,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,ReadState);}else{Barrier(List,Picture,ReadState,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);}
    }
    /// <summary>
    /// 完成した絵（<paramref name="Output"/>。描画先の状態で受け取り、同じ状態で返す）の色を、表で置き換える。1 フレームに 1 度だけ呼ぶ。
    /// </summary>
    internal void GradeDisplay(ID3D12GraphicsCommandList*List,uint FrameIndex,ID3D12Resource*Output,ID3D12Resource*First,float FirstWeight,ID3D12Resource*Second,float SecondWeight){
        if(this.DisplayGraded==null){this.DisplayGraded=this.CreateTexture(this.DisplayWidth,this.DisplayHeight,false,StageRenderer.BackBufferFormat);}
        this.CopyDisplay(List,Output);
        List->SetComputeRootSignature(this.RootSignature);
        List->SetPipelineState(this.PipelineState);
        var Heap=this.Heap;
        List->SetDescriptorHeaps(1,&Heap);
        Borrow(List,First,true);
        if(Second!=First){Borrow(List,Second,true);}
        this.RunPass(List,FrameIndex*MaximumPasses+GradePass,Kind.DisplayGrade,this.DisplayCopy,StageRenderer.BackBufferFormat,null,First,Second,this.DisplayGraded,
            new Constants{A=new(FirstWeight,SecondWeight,0f,0f)},PictureFormat(First,false),PictureFormat(Second,false));
        Borrow(List,First,false);
        if(Second!=First){Borrow(List,Second,false);}
        this.ReplaceDisplay(List,Output,this.DisplayGraded);
    }
    /// <summary>
    /// 完成した絵（<paramref name="Output"/>。描画先の状態で受け取り、同じ状態で返す）の輪郭をならす。1 フレームに 1 度だけ呼ぶ。
    /// </summary>
    internal void AntialiasDisplay(ID3D12GraphicsCommandList*List,uint FrameIndex,ID3D12Resource*Output){
        if(this.DisplayGraded==null){this.DisplayGraded=this.CreateTexture(this.DisplayWidth,this.DisplayHeight,false,StageRenderer.BackBufferFormat);}
        this.CopyDisplay(List,Output);
        List->SetComputeRootSignature(this.RootSignature);
        List->SetPipelineState(this.PipelineState);
        var Heap=this.Heap;
        List->SetDescriptorHeaps(1,&Heap);
        this.RunPass(List,FrameIndex*MaximumPasses+AntialiasPass,Kind.DisplayAntialias,this.DisplayCopy,StageRenderer.BackBufferFormat,null,null,null,this.DisplayGraded,new Constants());
        this.ReplaceDisplay(List,Output,this.DisplayGraded);
    }
    /// <summary>加工した絵 <paramref name="From"/> で、完成した絵を置き換える。</summary>
    private void ReplaceDisplay(ID3D12GraphicsCommandList*List,ID3D12Resource*Output,ID3D12Resource*From){
        Barrier(List,From,ReadState,D3D12_RESOURCE_STATE_COPY_SOURCE);
        Barrier(List,Output,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_COPY_DEST);
        List->CopyResource(Output,From);
        Barrier(List,Output,D3D12_RESOURCE_STATE_COPY_DEST,D3D12_RESOURCE_STATE_RENDER_TARGET);
        Barrier(List,From,D3D12_RESOURCE_STATE_COPY_SOURCE,ReadState);
    }
    /// <summary>今までに描いた絵を <see cref="DisplayCopy"/> へ写す。</summary>
    private void CopyDisplay(ID3D12GraphicsCommandList*List,ID3D12Resource*Output){
        Barrier(List,Output,D3D12_RESOURCE_STATE_RENDER_TARGET,D3D12_RESOURCE_STATE_COPY_SOURCE);
        Barrier(List,this.DisplayCopy,ReadState,D3D12_RESOURCE_STATE_COPY_DEST);
        List->CopyResource(this.DisplayCopy,Output);
        Barrier(List,this.DisplayCopy,D3D12_RESOURCE_STATE_COPY_DEST,ReadState);
        Barrier(List,Output,D3D12_RESOURCE_STATE_COPY_SOURCE,D3D12_RESOURCE_STATE_RENDER_TARGET);
    }
    /// <summary>画面 UI の材質を描く先。開いてから描き、<see cref="EncodeDisplay"/> で閉じる。</summary>
    internal D3D12_CPU_DESCRIPTOR_HANDLE DisplayTarget=>new(this.TargetHeap->GetCPUDescriptorHandleForHeapStart(),2,this.TargetSize);
    /// <summary>画面 UI のための画像を、出力の大きさで用意する。フレームを記録していないときに呼ぶ。</summary>
    internal void EnsureDisplay(int Width,int Height,Action WaitForGpuIdle){
        if(this.DisplayCopy!=null&&this.DisplayWidth==Width&&this.DisplayHeight==Height){return;}
        if(this.DisplayCopy!=null){WaitForGpuIdle();}
        this.ReleaseDisplay();
        this.EnsurePipeline();
        (this.DisplayWidth,this.DisplayHeight)=(Width,Height);
        this.DisplayCopy=this.CreateTexture(Width,Height,false,StageRenderer.BackBufferFormat);
    }
    /// <summary>画面 UI だけが使う画像。色の表や輪郭のならしだけの場面では作らない。</summary>
    private void EnsureDisplayWork(){
        if(this.DisplaySurface!=null){return;}
        for(var Index=0;Index<this.DisplayWork.Length;Index++){this.DisplayWork[Index]=this.CreateTexture(this.DisplayWidth,this.DisplayHeight,false);}
        this.DisplaySurface=this.CreateTexture(this.DisplayWidth,this.DisplayHeight,true);
        this.Device.Device->CreateRenderTargetView(this.DisplaySurface,null,this.DisplayTarget);
    }
    /// <summary>画面 UI を描き始める前に、1 フレームに 1 度呼ぶ。</summary>
    internal void BeginDisplay(uint FrameIndex)=>this.DisplaySlot=FrameIndex*MaximumPasses+ScenePasses;
    private bool OpenDisplayPasses(ID3D12GraphicsCommandList*List,uint Needed){
        if(this.DisplaySlot%MaximumPasses+Needed>MaximumPasses||this.DisplaySlot%MaximumPasses<ScenePasses){return false;}
        List->SetComputeRootSignature(this.RootSignature);
        List->SetPipelineState(this.PipelineState);
        var Heap=this.Heap;
        List->SetDescriptorHeaps(1,&Heap);
        return true;
    }
    /// <summary>
    /// 今までに描いた絵（<paramref name="Output"/>。描画先の状態で受け取り、同じ状態で返す）を写し、標準偏差 <paramref name="Pixels"/> 画素でぼかす。0 なら写すだけ。
    /// 返す画像は、次にこの型の加工を呼ぶまで使える。1 フレームの回数を使い切ったら null。
    /// </summary>
    internal ID3D12Resource*BlurDisplay(ID3D12GraphicsCommandList*List,ID3D12Resource*Output,float Pixels){
        if(!this.OpenDisplayPasses(List,2)){return null;}
        this.EnsureDisplayWork();
        this.CopyDisplay(List,Output);
        // 届く幅は、標準偏差の 1.5 倍まで。
        var Values=new Constants{A=new(1f/this.DisplayWidth,0f,Math.Max(Pixels,0.5f),Pixels*1.5f)};
        this.RunPass(List,this.DisplaySlot++,Kind.DisplayBlur,this.DisplayCopy,StageRenderer.BackBufferFormat,null,null,null,this.DisplayWork[0],Values);
        if(Pixels<=0f){return this.DisplayWork[0];}
        (Values.A.X,Values.A.Y)=(0f,1f/this.DisplayHeight);
        this.RunPass(List,this.DisplaySlot++,Kind.DisplayBlur,this.DisplayWork[0],TargetFormat,null,null,null,this.DisplayWork[1],Values);
        return this.DisplayWork[1];
    }
    internal void OpenDisplay(ID3D12GraphicsCommandList*List){
        this.EnsureDisplayWork();
        Barrier(List,this.DisplaySurface,ReadState,D3D12_RESOURCE_STATE_RENDER_TARGET);
    }
    /// <summary><see cref="DisplayTarget"/> に描いた線形の色を、表示用の値（sRGB）に直した画像を返す。1 フレームの回数を使い切ったら null。</summary>
    internal ID3D12Resource*EncodeDisplay(ID3D12GraphicsCommandList*List){
        Barrier(List,this.DisplaySurface,D3D12_RESOURCE_STATE_RENDER_TARGET,ReadState);
        if(!this.OpenDisplayPasses(List,1)){return null;}
        this.RunPass(List,this.DisplaySlot++,Kind.DisplayEncode,this.DisplaySurface,TargetFormat,null,null,null,this.DisplayWork[0],new Constants());
        return this.DisplayWork[0];
    }
    /// <summary><paramref name="From"/>（この型が返した画像）を、同じ大きさの画像 <paramref name="To"/> へ写す。</summary>
    internal static void Keep(ID3D12GraphicsCommandList*List,ID3D12Resource*From,ID3D12Resource*To){
        Barrier(List,From,ReadState,D3D12_RESOURCE_STATE_COPY_SOURCE);
        Barrier(List,To,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,D3D12_RESOURCE_STATE_COPY_DEST);
        List->CopyResource(To,From);
        Barrier(List,To,D3D12_RESOURCE_STATE_COPY_DEST,D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);
        Barrier(List,From,D3D12_RESOURCE_STATE_COPY_SOURCE,ReadState);
    }
    private static void Barrier(ID3D12GraphicsCommandList*List,ID3D12Resource*Resource,D3D12_RESOURCE_STATES Before,D3D12_RESOURCE_STATES After){
        var Value=D3D12_RESOURCE_BARRIER.InitTransition(Resource,Before,After);
        List->ResourceBarrier(1,&Value);
    }
    /// <summary><paramref name="Resource"/> が null なら、読むと 0 になる見え方を書く。</summary>
    private void WriteRead(ID3D12Resource*Resource,DXGI_FORMAT Format,uint Slot){
        D3D12_SHADER_RESOURCE_VIEW_DESC Srv=new(){Format=Format,ViewDimension=D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_TEXTURE2D,Shader4ComponentMapping=(uint)TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING};
        Srv.Texture2D.MipLevels=uint.MaxValue;
        this.Device.Device->CreateShaderResourceView(Resource,&Srv,new D3D12_CPU_DESCRIPTOR_HANDLE(this.Heap->GetCPUDescriptorHandleForHeapStart(),(int)Slot,this.DescriptorSize));
    }
    private ID3D12Resource*CreateTexture(int Width,int Height,bool Target,DXGI_FORMAT Format=TargetFormat){
        var Desc=D3D12_RESOURCE_DESC.Tex2D(Format,(ulong)Width,(uint)Height,1,1);
        Desc.Flags|=Target?D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET:D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS;
        D3D12_HEAP_PROPERTIES Properties=new(D3D12_HEAP_TYPE_DEFAULT);
        D3D12_CLEAR_VALUE Clear=new(){Format=Format};
        ID3D12Resource*Resource;
        D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateCommittedResource(&Properties,D3D12_HEAP_FLAG_NONE,&Desc,ReadState,Target?&Clear:null,__uuidof<ID3D12Resource>(),(void**)&Resource),
            "ID3D12Device::CreateCommittedResource","creating a screen effect texture");
        return Resource;
    }
    private void EnsurePipeline(){
        if(this.PipelineState!=null){return;}
        if(!ShaderArtifactRuntime.TryLoad(this.ArtifactPath,ShaderArtifactTargetKind.Compute,out var Package,out var Error)||Package is null){
            throw new InvalidDataException($"Screen effects require '{this.ArtifactPath}': {Error}");
        }
        var Bytecode=Package.GetBytecode("CSMain");
        this.RootSignature=this.CreateRootSignature();
        this.PipelineState=D3D12ComputePipelineHelper.Create(this.Device.Device,this.RootSignature,Bytecode,"screen effect pipeline");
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
        this.TargetHeap=this.CreateHeap(D3D12_DESCRIPTOR_HEAP_TYPE_RTV,3,D3D12_DESCRIPTOR_HEAP_FLAG_NONE,out this.TargetSize);
    }
    private ID3D12DescriptorHeap*CreateHeap(D3D12_DESCRIPTOR_HEAP_TYPE Type,uint Count,D3D12_DESCRIPTOR_HEAP_FLAGS Flags,out uint Size){
        D3D12_DESCRIPTOR_HEAP_DESC Desc=new(){Type=Type,NumDescriptors=Count,Flags=Flags};
        ID3D12DescriptorHeap*Created;
        D3D12Diagnostics.EnsureSuccess(this.Device.Device->CreateDescriptorHeap(&Desc,__uuidof<ID3D12DescriptorHeap>(),(void**)&Created),"ID3D12Device::CreateDescriptorHeap","creating a screen effect descriptor heap");
        Size=this.Device.Device->GetDescriptorHandleIncrementSize(Type);
        return Created;
    }
    private ID3D12RootSignature*CreateRootSignature(){
        D3D12_DESCRIPTOR_RANGE Reads=new(){RangeType=D3D12_DESCRIPTOR_RANGE_TYPE_SRV,NumDescriptors=4};
        D3D12_DESCRIPTOR_RANGE Writes=new(){RangeType=D3D12_DESCRIPTOR_RANGE_TYPE_UAV,NumDescriptors=1};
        var Parameters=stackalloc D3D12_ROOT_PARAMETER[3];
        Parameters[0]=new(){ParameterType=D3D12_ROOT_PARAMETER_TYPE_CBV,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL};
        Parameters[1]=new(){ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL};
        Parameters[1].DescriptorTable=new(){NumDescriptorRanges=1,pDescriptorRanges=&Reads};
        Parameters[2]=new(){ParameterType=D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL};
        Parameters[2].DescriptorTable=new(){NumDescriptorRanges=1,pDescriptorRanges=&Writes};
        D3D12_STATIC_SAMPLER_DESC Sampler=new(){
            Filter=D3D12_FILTER.D3D12_FILTER_MIN_MAG_MIP_LINEAR,AddressU=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_CLAMP,AddressV=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_CLAMP,
            AddressW=D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_CLAMP,MaxLOD=float.MaxValue,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL,
        };
        D3D12_ROOT_SIGNATURE_DESC Desc=new(){NumParameters=3,pParameters=Parameters,NumStaticSamplers=1,pStaticSamplers=&Sampler};
        return D3D12RootSignatureHelper.Create(this.Device.Device,Desc,"screen effect root signature");
    }
    private static void Release(ref ID3D12Resource*Resource){
        if(Resource!=null){_=Resource->Release();Resource=null;}
    }
    private void ReleaseTargets(){
        Release(ref this.Work);
        Release(ref this.Fog);
        Release(ref this.Focus);
        Release(ref this.Motion);
        Release(ref this.Velocity);
        Release(ref this.VelocityTiles);
        for(var Index=0;Index<this.Blended.Length;Index++){Release(ref this.Blended[Index]);}
        this.HasTemporalHistory=false;
        this.ReleaseWaves();
        for(var Level=0;Level<BloomLevels;Level++){
            Release(ref this.Down[Level]);
            Release(ref this.Up[Level]);
            Release(ref this.Side[Level]);
        }
    }
    private void ReleaseDisplay(){
        Release(ref this.DisplayCopy);
        Release(ref this.DisplaySurface);
        Release(ref this.DisplayGraded);
        for(var Index=0;Index<this.DisplayWork.Length;Index++){Release(ref this.DisplayWork[Index]);}
    }
    public void Dispose(){
        if(this.Disposed){return;}
        this.Disposed=true;
        this.ReleaseTargets();
        this.ReleaseDisplay();
        if(this.ConstantsBuffer!=null){
            this.ConstantsBuffer->Unmap(0,null);
            _=this.ConstantsBuffer->Release();
        }
        if(this.PipelineState!=null){_=this.PipelineState->Release();}
        if(this.RootSignature!=null){_=this.RootSignature->Release();}
        if(this.Heap!=null){_=this.Heap->Release();}
        if(this.TargetHeap!=null){_=this.TargetHeap->Release();}
    }
}
