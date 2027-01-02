using System.Diagnostics;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Silk.NET.Core.Native;
using Silk.NET.WebGPU;
using Uno.WinUI.Graphics3DWebGpu;
using Windows.Foundation;
using Windows.System;
using GpuBuffer=Silk.NET.WebGPU.Buffer;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

internal sealed unsafe partial class CubeViewport:WebGpuCanvasElement{
    internal static readonly string Shader=CubeViewportShaders.SceneShader+"\n"+MarkShader+"\n"+ExposureShader+"\n"+PictureShader;

    private readonly Stopwatch Clock=Stopwatch.StartNew();
    private readonly struct MeshBuffer(GpuBuffer* Vertices,ulong VertexBytes,GpuBuffer* Indices,ulong IndexBytes,uint IndexCount){
        internal readonly GpuBuffer* Vertices=Vertices;
        internal readonly ulong VertexBytes=VertexBytes;
        internal readonly GpuBuffer* Indices=Indices;
        internal readonly ulong IndexBytes=IndexBytes;
        internal readonly uint IndexCount=IndexCount;
    }

    private RenderPipeline* Pipeline;
    private RenderPipeline* ScenePipeline;
    private RenderPipeline* SkyPipeline;
    private RenderPipeline* DisplayPipeline;
    private RenderPipeline* ShadowPipeline;
    private GpuBuffer* Uniforms;
    private MeshBuffer[] MeshBuffers=[];
    private GpuBuffer* InstanceBuffer;
    private ulong InstanceBufferSize;
    private BindGroup* Group;
    private BindGroup* SceneGroup;
    private BindGroup* SkyGroup;
    private BindGroup* DisplayGroup;
    private Texture* EncodedScene;
    private TextureView* EncodedSceneView;
    private BindGroup* ShadowGroup;
    private BindGroup* ShadowSamplingGroup;
    private Texture* ShadowTexture;
    private TextureView* ShadowView;
    private Sampler* ShadowSampler;
    private bool ShadowDirty;
    private const uint ShadowSize=2048;
    private const uint UniformSize=40*16;
    private const uint SceneStride=ScenePreviewGeometry.VertexStride*sizeof(float);
    private const uint InstanceBytes=ScenePreviewGeometry.InstanceStride*sizeof(float);
    private ScenePreviewGeometry? SceneLighting,UploadedScene;
    private int SelectedNode=-1;
    private Texture* Depth;
    private TextureView* DepthView;
    private uint DepthWidth,DepthHeight;
    private Point? Pointer;
    private bool Panning;
    private bool RightLooking;
    private readonly StudioCursorLock CursorLock=new();
    internal bool IsRightLooking=>this.RightLooking;
    internal void BeginCursorLock(object Owner)=>this.CursorLock.Begin(Owner,this.XamlRoot?.RasterizationScale??1.0);
    internal (float Dx,float Dy,bool UsedLock) ConsumeCursorLockDelta(object Owner)=>this.CursorLock.ConsumeDelta(Owner);
    internal void EndCursorLock(object Owner)=>this.CursorLock.End(Owner);
    /// <summary>右クリック移動中に押していたキー。離される（KeyUp）までツール切替をさせない。</summary>
    private readonly HashSet<VirtualKey> SuppressedToolKeys=[];
    internal bool IsToolKeySuppressed(VirtualKey Key)=>this.SuppressedToolKeys.Contains(Key);
    private void EndRightLook(){
        if(this.RightLooking){
            foreach(var Key in new[]{VirtualKey.Q,VirtualKey.W,VirtualKey.E,VirtualKey.R,VirtualKey.A,VirtualKey.S,VirtualKey.D}){
                if((Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Key)&Windows.UI.Core.CoreVirtualKeyStates.Down)!=0){
                    this.SuppressedToolKeys.Add(Key);
                }
            }
        }
        this.RightLooking=false;
        this.Held=FlightKeys.None;
    }
    /// <summary>つかんだ場所の奥行き。平行移動で、その場所がポインターに付いてくるようにする。</summary>
    private float PanDepth;
    private float Yaw,Pitch=.18f;
    private Vector3 Position=new(0,2.2f,-6);
    private FlightKeys Held;
    private FlightMomentum Flight;
    private double PreviousFrame;
    internal bool Animate{get;init;}=true;
    internal ContentControl InputHost{get;}
    internal event Action? ViewChanged;
    internal (Vector3 Position,Quaternion Rotation) ViewPose=>(this.Position,Quaternion.CreateFromYawPitchRoll(this.Yaw,this.Pitch,0));

    internal void ShowScene(ScenePreviewGeometry? Scene,bool Frame){
        this.SceneLighting=Scene;
        this.Moved=null;
        this.DraggedLight=null;
        this.ShadowDirty=true;
        if(Frame){this.FrameScene();}
        foreach(var Other in this.Followers){Other.ShowScene(Scene,Frame);}
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }
    /// <summary>現在の視線方向を維持したまま、指定した中心と半径の球が画面に収まる距離へ移動する。</summary>
    internal void FramePoint(Vector3 Center,float Radius){
        if(!float.IsFinite(Center.X)||!float.IsFinite(Center.Y)||!float.IsFinite(Center.Z)||!float.IsFinite(Radius)){return;}
        var SafeRadius=MathF.Max(.5f,Radius);
        if(this.Lens.IsFlat){this.LookFlat(Center,SafeRadius*2.7f);}
        else{this.Position=Center-this.ViewAxes().Forward*MathF.Max(1.5f,SafeRadius*this.Lens.Scale*1.35f);}
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }
    /// <summary>今の向きを基準に、右・上・前へ動かす（m）。上は世界の上で、前は水平に進む。角度は度で、右と上を向くほうが正。</summary>
    internal void MoveView(Vector3 Step,float TurnRight,float TurnUp){
        var (Sin,Cos)=MathF.SinCos(this.Yaw);
        this.Position+=new Vector3(Cos,0,-Sin)*Step.X+Vector3.UnitY*Step.Y+new Vector3(Sin,0,Cos)*Step.Z;
        this.Orbit(TurnRight*MathF.PI/180,-TurnUp*MathF.PI/180);
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }
    /// <summary>カメラを置き、指定した点へ向ける。</summary>
    internal void PlaceView(Vector3 At,Vector3 Target){
        if(this.Lens.IsFlat){throw new InvalidOperationException(T("今は平行投影の表示です。パースペクティブにすると、向きを決められます。","The view is in parallel projection. Switch to perspective to set the direction.","La vista es proyección paralela. Cambie a perspectiva para fijar la dirección.","当前为平行投影。切换到透视后可设定朝向。","지금은 평행 투영입니다. 원근으로 바꾸면 방향을 정할 수 있습니다."));}
        var Way=Target-At;
        if(!(Way.Length()>1e-4f)){throw new ArgumentException(T("カメラの場所と、向ける先が同じです。","Camera position and target are the same.","La posición de la cámara y el objetivo coinciden.","相机位置与目标相同。","카메라 위치와 바라볼 곳이 같습니다."));}
        Way=Vector3.Normalize(Way);
        this.Position=At;
        this.Yaw=MathF.Atan2(Way.X,Way.Z);
        this.Pitch=Math.Clamp(MathF.Asin(Math.Clamp(-Way.Y,-1,1)),-1.5f,1.5f);
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }
    internal void HighlightNode(int Index){
        if(Index!=this.SelectedNode){
            this.ChosenAt=UiMotion.Now;
            this.RestartCue();
        }
        this.SelectedNode=Index;
        foreach(var Other in this.Followers){Other.HighlightNode(Index);}
        this.Invalidate();
    }
    /// <summary>シーンの光の代わりに使う、太陽・空・霧・露出。形と影の範囲は、元のシーンのまま。</summary>
    private ScenePreviewGeometry? Look;
    internal void ShowLook(ScenePreviewGeometry? Lights){
        this.Look=Lights;
        this.ShadowDirty=true;
        foreach(var Other in this.Followers){Other.ShowLook(Lights);}
        this.Invalidate();
    }
    /// <summary>カメラから見た、右と上への揺れ（m）。</summary>
    internal Vector2 Shake{
        get;
        set{
            if(field==value){return;}
            field=value;
            this.Invalidate();
        }
    }
    private float TimelineFovScale;
    private float TimelineSunScale=1f;

    internal void ApplyTimelinePreview(float? FovDegrees,float? SunScale){
        if(FovDegrees is { } Fov){
            var Clamped=Math.Clamp(Fov,5f,170f);
            this.TimelineFovScale=1f/MathF.Tan(Clamped*MathF.PI/360f);
        }else{
            this.TimelineFovScale=0f;
        }
        this.TimelineSunScale=SunScale is { } Scale?Math.Clamp(Scale,0f,8f):1f;
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }

    internal void ResetTimelinePreview(){
        if(this.TimelineFovScale==0f&&MathF.Abs(this.TimelineSunScale-1f)<1e-6f){return;}
        this.TimelineFovScale=0f;
        this.TimelineSunScale=1f;
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }

    internal (Vector3 Origin,Vector3 Direction) PointerRay(Point Point){
        var (Right,Up,Forward)=this.ViewAxes();
        var Height=Math.Max(1,this.ActualHeight);
        return this.Lens.Ray(this.Position,Right,Up,Forward,new((float)((Point.X-this.ActualWidth*.5)/Height),(float)((this.ActualHeight*.5-Point.Y)/Height)));
    }

    internal Point? ProjectStagePoint(double R,double U,double F)=>
        this.ProjectBeyondStage(R,U,F) is {At:var At}&&At.X>=0&&At.X<=this.ActualWidth&&At.Y>=0&&At.Y<=this.ActualHeight?At:null;

    /// <summary>画面の外にある点も、画面を広げた場所として返す。カメラの後ろなら null。</summary>
    internal (Point At,float Depth)? ProjectBeyondStage(double R,double U,double F){
        if(this.ActualWidth<=0||this.ActualHeight<=0){return null;}
        var (Right,Up,Forward)=this.ViewAxes();
        var Offset=new Vector3((float)(R-this.Position.X),(float)(U-this.Position.Y),(float)(F-this.Position.Z));
        var Depth=Vector3.Dot(Offset,Forward);
        if(!float.IsFinite(Depth)||Depth<.08f){return null;}
        var PerMetre=this.ActualHeight/this.Lens.SpanAt(Depth);
        var X=this.ActualWidth*.5+Vector3.Dot(Offset,Right)*PerMetre;
        var Y=this.ActualHeight*.5-Vector3.Dot(Offset,Up)*PerMetre;
        return (new Point(X,Y),Depth);
    }

    private (Vector3 Right,Vector3 Up,Vector3 Forward) ViewAxes(){
        var Sin=MathF.Sin(this.Yaw);var Cos=MathF.Cos(this.Yaw);
        var Tilt=MathF.Cos(this.Pitch);var Tip=MathF.Sin(this.Pitch);
        var Right=new Vector3(Cos,0,-Sin);
        var Up=new Vector3(Sin*Tip,Tilt,Cos*Tip);
        var Forward=new Vector3(Sin*Tilt,-Tip,Cos*Tilt);
        return (Right,Up,Forward);
    }

    public CubeViewport(){
        // 地がない部品はマウスの入力を受け取れず、選択も視点の操作も後ろの部品へ抜けてしまう。
        this.Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        this.InputHost=new ContentControl{
            Content=this,IsTabStop=true,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,
        };
        this.InputHost.PointerPressed+=(_,Args)=>{
            this.InputHost.Focus(FocusState.Pointer);
            if(OperatingSystem.IsBrowser()){return;}
            var Point=Args.GetCurrentPoint(this);
            var Middle=Point.Properties.IsMiddleButtonPressed;
            var Right=Point.Properties.IsRightButtonPressed;
            if(Middle||Right){
                this.InputHost.CapturePointer(Args.Pointer);
                // 平行投影は向きを変えないので、右ドラッグでも平行に動かす。
                this.Panning=(Middle&&!Right)||this.Lens.IsFlat;
                this.RightLooking=Right&&!this.Lens.IsFlat;
                if(this.Panning){this.BeginPan(Point.Position);}
                this.Pointer=Point.Position;
                this.BeginCursorLock(this);
                Args.Handled=true;
            }
        };
        this.InputHost.PointerMoved+=(_,Args)=>{
            if(this.Pointer is not Point From){return;}
            var Current=Args.GetCurrentPoint(this);
            if(!Current.Properties.IsRightButtonPressed&&!Current.Properties.IsMiddleButtonPressed){
                this.Pointer=null;
                this.Panning=false;
                this.EndRightLook();
                this.EndCursorLock(this);
                return;
            }
            var (LockDx,LockDy,UsedLock)=this.ConsumeCursorLockDelta(this);
            float X,Y;
            if(UsedLock){
                if(LockDx==0&&LockDy==0){return;}
                (X,Y)=(LockDx,LockDy);
            }else{
                var To=Current.Position;
                X=(float)(To.X-From.X);
                Y=(float)(To.Y-From.Y);
                this.Pointer=To;
            }
            if(this.Panning){this.Pan(X,Y);}else{this.Orbit(X*.006f,Y*.006f);}
        };
        OwnWheel.Mark(this.InputHost);
        this.InputHost.PointerWheelChanged+=(_,Args)=>{
            var Point=Args.GetCurrentPoint(this);
            if(Point.Properties.MouseWheelDelta==0){return;}
            // 右ドラッグで動き回っている間は、ホイールで速さを変える。
            if(this.RightLooking){this.SpeedTurned?.Invoke(Math.Sign(Point.Properties.MouseWheelDelta));}
            else{this.Approach(Point.Position,Point.Properties.MouseWheelDelta/120f);}
            Args.Handled=true;
        };
        this.InputHost.PointerCaptureLost+=(_,_)=>{this.Pointer=null;this.Panning=false;this.EndRightLook();this.EndCursorLock(this);};
        this.InputHost.PointerReleased+=(_,Args)=>{
            var Current=Args.GetCurrentPoint(this);
            if(!Current.Properties.IsRightButtonPressed){this.EndRightLook();}
            this.Panning=(Current.Properties.IsMiddleButtonPressed||(this.Lens.IsFlat&&Current.Properties.IsRightButtonPressed))&&!this.RightLooking;
            if(!this.RightLooking&&!this.Panning&&this.Pointer!=null){
                this.Pointer=null;
                this.EndCursorLock(this);
                this.InputHost.ReleasePointerCapture(Args.Pointer);
            }
        };
        this.InputHost.KeyDown+=(_,Args)=>{
            var Key=Args.Typed();
            if(this.RightLooking&&Key is VirtualKey.Q or VirtualKey.W or VirtualKey.E or VirtualKey.A or VirtualKey.S or VirtualKey.D){
                this.SuppressedToolKeys.Add(Key);
            }
            var Movement=MovementKey(Key);
            if(Movement!=FlightKeys.None){
                if(this.RightLooking){
                    if(!OperatingSystem.IsBrowser()){this.SetFlightKey(Movement,true);}
                    Args.Handled=true;return;
                }
                if(this.SuppressedToolKeys.Contains(Key)){
                    Args.Handled=true;return;
                }
                return;
            }
            if(this.SuppressedToolKeys.Contains(Key)){
                Args.Handled=true;return;
            }
            switch(Key){
                case VirtualKey.Left:this.Orbit(-.12f,0);break;
                case VirtualKey.Right:this.Orbit(.12f,0);break;
                case VirtualKey.Up:this.Orbit(0,-.12f);break;
                case VirtualKey.Down:this.Orbit(0,.12f);break;
                default:return;
            }
            Args.Handled=true;
        };
        this.InputHost.KeyUp+=(_,Args)=>{
            var Key=Args.Typed();
            var WasSuppressed=this.SuppressedToolKeys.Remove(Key);
            var Movement=MovementKey(Key);
            if(Movement!=FlightKeys.None){
                if(!OperatingSystem.IsBrowser()){this.SetFlightKey(Movement,false);}
                if(this.RightLooking||WasSuppressed){Args.Handled=true;}
            }
        };
        this.InputHost.LostFocus+=(_,_)=>{
            // ブラウザー版のキーは App.browserwasm が受け、止める時もそこで決める。焦点の通知は遅れて届き、押した直後のキーを消す。
            if(OperatingSystem.IsBrowser()){this.Pointer=null;}
            else{this.ClearInput();}
        };
        this.Loaded+=(_,_)=>{
            UiMotion.Tick-=this.StepMotion;
            UiMotion.Tick+=this.StepMotion;
            UiMotion.Changed-=this.ShowMotionChange;
            UiMotion.Changed+=this.ShowMotionChange;
            UiMotion.Start();
        };
        this.Unloaded+=(_,_)=>{
            UiMotion.Tick-=this.StepMotion;
            UiMotion.Changed-=this.ShowMotionChange;
            this.ClearInput();
        };
    }

    internal void ClearInput(){this.Held=FlightKeys.None;this.Flight.Reset();this.Pointer=null;this.Panning=false;this.RightLooking=false;this.SuppressedToolKeys.Clear();this.CursorLock.EndAll();}
    internal void SetFlightKey(FlightKeys Key,bool Pressed){
        if(Key==FlightKeys.None){return;}
        if(Pressed){
            if((this.Held&~FlightKeys.Fast)==FlightKeys.None&&!this.Flight.IsMoving){this.PreviousFrame=this.Clock.Elapsed.TotalSeconds;}
            this.Held|=Key;
            this.Invalidate();
        }else{this.Held&=~Key;}
    }
    private static FlightKeys MovementKey(VirtualKey Key)=>Key switch{
        VirtualKey.W=>FlightKeys.Forward,VirtualKey.S=>FlightKeys.Back,
        VirtualKey.A=>FlightKeys.Left,VirtualKey.D=>FlightKeys.Right,
        VirtualKey.Q=>FlightKeys.Down,VirtualKey.E=>FlightKeys.Up,
        VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift=>FlightKeys.Fast,
        _=>FlightKeys.None,
    };

    internal void Orbit(float Yaw,float Pitch){
        if(this.Lens.IsFlat){return;}
        this.Yaw+=Yaw;
        this.Pitch=Math.Clamp(this.Pitch+Pitch,-1.5f,1.5f);
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }

    /// <summary>ポインターの下にある物の奥行き。何もなければ、シーンの中心の奥行きを使う。</summary>
    private float DepthAt(Point At){
        var Forward=this.ViewAxes().Forward;
        var (Origin,Direction)=this.PointerRay(At);
        var Target=this.SceneLighting?.PickPosition(Origin,Direction,this.HiddenNodes)??this.SceneLighting?.Center??Vector3.Zero;
        var Depth=Vector3.Dot(Target-this.Position,Forward);
        if(!float.IsFinite(Depth)){return 1;}
        return MathF.Max(Depth,1);
    }
    internal void BeginPan(Point At)=>this.PanDepth=this.DepthAt(At);
    /// <summary>視点を画面と平行に動かす。向きは変えない。</summary>
    internal void Pan(float X,float Y){
        var (Right,Up,_)=this.ViewAxes();
        this.MoveView((Up*Y-Right*X)*(this.Lens.SpanAt(this.PanDepth)/(float)Math.Max(1,this.ActualHeight)));
    }
    /// <summary>ポインターの指す方向へ、奥行きに比例して近づく。負の値では離れる。</summary>
    internal void Approach(Point At,float Steps){
        var Part=MathF.Pow(.88f,Steps);
        if(!this.Lens.IsFlat){
            this.MoveView(this.PointerRay(At).Direction*(this.DepthAt(At)*(1-Part)));
            return;
        }
        // 平行投影では、写す高さを変える。ポインターの下の場所は動かさない。
        var Before=this.PointerRay(At).Origin;
        this.FlatHeight=Math.Clamp(this.FlatHeight*Part,.05f,20000);
        this.MoveView(Before-this.PointerRay(At).Origin);
    }
    private void MoveView(Vector3 Offset){
        this.Position+=Offset;
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }

    protected override void Init(WebGpuCanvasContext Context){
        var Api=Context.Api;
        var Source=SilkMarshal.StringToPtr(Shader);
        byte* VertexName=stackalloc byte[]{(byte)'v',(byte)'s',0};
        byte* SceneName=stackalloc byte[]{(byte)'s',(byte)'c',(byte)'e',(byte)'n',(byte)'e',0};
        byte* FragmentName=stackalloc byte[]{(byte)'f',(byte)'s',0};
        ShaderModule* Module=null;
        try{
            var Wgsl=new ShaderModuleWGSLDescriptor{Chain=new(){SType=SType.ShaderModuleWgslDescriptor},Code=(byte*)Source};
            var ModuleSpec=new ShaderModuleDescriptor{NextInChain=&Wgsl.Chain};
            Module=Api.DeviceCreateShaderModule(Context.Device,&ModuleSpec);
            if(Module==null){throw new InvalidOperationException(T("WGSL モジュールを作成できません。","Could not create the WGSL module.","No se pudo crear el módulo WGSL.","无法创建 WGSL 模块。","WGSL 모듈을 만들 수 없습니다."));}
            var Color=new ColorTargetState{Format=TextureFormat.Rgba16float,WriteMask=ColorWriteMask.All};
            var Fragment=new FragmentState{Module=Module,EntryPoint=FragmentName,TargetCount=1,Targets=&Color};
            var DepthSpec=new DepthStencilState{Format=TextureFormat.Depth24Plus,DepthWriteEnabled=true,DepthCompare=CompareFunction.Less};
            var PipelineSpec=new RenderPipelineDescriptor{
                Vertex=new(){Module=Module,EntryPoint=VertexName},Fragment=&Fragment,DepthStencil=&DepthSpec,
                Primitive=new(){Topology=PrimitiveTopology.TriangleList},Multisample=new(){Count=1,Mask=uint.MaxValue},
            };
            this.Pipeline=Api.DeviceCreateRenderPipeline(Context.Device,&PipelineSpec);
            var Attributes=stackalloc VertexAttribute[]{
                new(){Format=VertexFormat.Float32x3,Offset=0,ShaderLocation=0},
                new(){Format=VertexFormat.Float32x3,Offset=12,ShaderLocation=1},
            };
            var VertexLayout=new VertexBufferLayout{ArrayStride=SceneStride,StepMode=VertexStepMode.Vertex,Attributes=Attributes,AttributeCount=2};
            PipelineSpec.Vertex.EntryPoint=SceneName;
            PipelineSpec.Vertex.BufferCount=1;
            PipelineSpec.Vertex.Buffers=&VertexLayout;
            fixed(byte* LitFragment="scene_fs\0"u8){
                Fragment.EntryPoint=LitFragment;
                this.ScenePipeline=Api.DeviceCreateRenderPipeline(Context.Device,&PipelineSpec);
            }
            fixed(byte* SkyVertex="sky_vs\0"u8,SkyFragment="sky_fs\0"u8){
                PipelineSpec.Vertex.EntryPoint=SkyVertex;
                PipelineSpec.Vertex.BufferCount=0;
                PipelineSpec.Vertex.Buffers=null;
                Fragment.EntryPoint=SkyFragment;
                DepthSpec.DepthCompare=CompareFunction.LessEqual;
                DepthSpec.DepthWriteEnabled=false;
                this.SkyPipeline=Api.DeviceCreateRenderPipeline(Context.Device,&PipelineSpec);
            }
            fixed(byte* DisplayVertex="sky_vs\0"u8,DisplayFragment="display_fs\0"u8){
                PipelineSpec.Vertex.EntryPoint=DisplayVertex;
                PipelineSpec.DepthStencil=null;
                Fragment.EntryPoint=DisplayFragment;
                Color.Format=Context.TargetFormat;
                this.DisplayPipeline=Api.DeviceCreateRenderPipeline(Context.Device,&PipelineSpec);
            }
            if(this.Pipeline==null||this.ScenePipeline==null||this.SkyPipeline==null||this.DisplayPipeline==null){throw new InvalidOperationException(T("WebGPU パイプラインを作成できません。","Could not create the WebGPU pipeline.","No se pudo crear la canalización de WebGPU.","无法创建 WebGPU 管线。","WebGPU 파이프라인을 만들 수 없습니다."));}
            fixed(byte* CameraName="aige-camera\0"u8){
                var BufferSpec=new BufferDescriptor{Label=CameraName,Size=UniformSize,Usage=BufferUsage.Uniform|BufferUsage.CopyDst};
                this.Uniforms=Api.DeviceCreateBuffer(Context.Device,&BufferSpec);
            }
            this.Group=this.CreateGroup(Context,this.Pipeline);
            this.SkyGroup=this.CreateGroup(Context,this.SkyPipeline);
            if(this.Uniforms==null||this.Group==null||this.SkyGroup==null){throw new InvalidOperationException(T("WebGPU の定数バッファーを作成できません。","Could not create the WebGPU uniform buffer.","No se pudo crear el búfer uniforme de WebGPU.","无法创建 WebGPU 常量缓冲区。","WebGPU 상수 버퍼를 만들 수 없습니다."));}
            this.InitShadow(Context,Module,&VertexLayout);
            this.InitWire(Context,Module,&VertexLayout);
            this.InitMarks(Context,Module,&VertexLayout);
            this.InitExposure(Context,Module);
        }catch{
            this.OnDestroy(Context);
            throw;
        }finally{
            if(Module!=null){Api.ShaderModuleRelease(Module);}
            SilkMarshal.Free(Source);
        }
    }

    private BindGroup* CreateGroup(WebGpuCanvasContext Context,RenderPipeline* Pipeline){
        var Api=Context.Api;
        var Layout=Api.RenderPipelineGetBindGroupLayout(Pipeline,0);
        try{
            var Binding=new BindGroupEntry{Binding=0,Buffer=this.Uniforms,Size=UniformSize};
            var GroupSpec=new BindGroupDescriptor{Layout=Layout,EntryCount=1,Entries=&Binding};
            return Api.DeviceCreateBindGroup(Context.Device,&GroupSpec);
        }finally{Api.BindGroupLayoutRelease(Layout);}
    }

    private BindGroup* CreateInstanceGroup(WebGpuCanvasContext Context,RenderPipeline* Pipeline){
        var Api=Context.Api;
        var Layout=Api.RenderPipelineGetBindGroupLayout(Pipeline,0);
        try{
            var Entries=stackalloc BindGroupEntry[]{
                new(){Binding=0,Buffer=this.Uniforms,Size=UniformSize},
                new(){Binding=10,Buffer=this.InstanceBuffer,Size=this.InstanceBufferSize},
            };
            var GroupSpec=new BindGroupDescriptor{Layout=Layout,EntryCount=2,Entries=Entries};
            return Api.DeviceCreateBindGroup(Context.Device,&GroupSpec);
        }finally{Api.BindGroupLayoutRelease(Layout);}
    }

    private void ReleaseInstanceGroups(WebGPU Api){
        if(this.SceneGroup!=null){Api.BindGroupRelease(this.SceneGroup);this.SceneGroup=null;}
        if(this.ShadowGroup!=null){Api.BindGroupRelease(this.ShadowGroup);this.ShadowGroup=null;}
        if(this.ChosenGroup!=null){Api.BindGroupRelease(this.ChosenGroup);this.ChosenGroup=null;}
        if(this.WireGroup!=null){Api.BindGroupRelease(this.WireGroup);this.WireGroup=null;}
    }

    private void ReleaseMeshBuffers(WebGPU Api){
        foreach(var Mesh in this.MeshBuffers){
            if(Mesh.Vertices!=null){Api.BufferRelease(Mesh.Vertices);}
            if(Mesh.Indices!=null){Api.BufferRelease(Mesh.Indices);}
        }
        this.MeshBuffers=[];
        this.ReleaseWireBuffers(Api);
    }

    private void InitShadow(WebGpuCanvasContext Context,ShaderModule* Module,VertexBufferLayout* VertexLayout){
        var Api=Context.Api;
        var PositionAttributes=stackalloc VertexAttribute[]{VertexLayout->Attributes[0]};
        var PositionLayout=*VertexLayout;
        PositionLayout.AttributeCount=1;
        PositionLayout.Attributes=PositionAttributes;
        fixed(byte* ShadowVertex="shadow_vs\0"u8,ShadowFragment="shadow_fs\0"u8){
            var Fragment=new FragmentState{Module=Module,EntryPoint=ShadowFragment};
            var Depth=new DepthStencilState{Format=TextureFormat.Depth24Plus,DepthWriteEnabled=true,DepthCompare=CompareFunction.Less};
            var Spec=new RenderPipelineDescriptor{
                Vertex=new(){Module=Module,EntryPoint=ShadowVertex,BufferCount=1,Buffers=&PositionLayout},
                Fragment=&Fragment,DepthStencil=&Depth,Primitive=new(){Topology=PrimitiveTopology.TriangleList},
                Multisample=new(){Count=1,Mask=uint.MaxValue},
            };
            this.ShadowPipeline=Api.DeviceCreateRenderPipeline(Context.Device,&Spec);
        }
        var TextureSpec=new TextureDescriptor{
            Dimension=TextureDimension.Dimension2D,Format=TextureFormat.Depth24Plus,
            Size=new Extent3D(ShadowSize,ShadowSize,1),MipLevelCount=1,SampleCount=1,
            Usage=TextureUsage.RenderAttachment|TextureUsage.TextureBinding,
        };
        this.ShadowTexture=Api.DeviceCreateTexture(Context.Device,&TextureSpec);
        var SamplerSpec=new SamplerDescriptor{
            AddressModeU=AddressMode.ClampToEdge,AddressModeV=AddressMode.ClampToEdge,AddressModeW=AddressMode.ClampToEdge,
            MinFilter=FilterMode.Linear,MagFilter=FilterMode.Linear,MipmapFilter=MipmapFilterMode.Nearest,
            LodMaxClamp=0,Compare=CompareFunction.LessEqual,MaxAnisotropy=1,
        };
        this.ShadowSampler=Api.DeviceCreateSampler(Context.Device,&SamplerSpec);
        if(this.ShadowPipeline==null||this.ShadowTexture==null||this.ShadowSampler==null){
            throw new InvalidOperationException(T("WebGPU のシャドウマップを作成できません。","Could not create the WebGPU shadow map.","No se pudo crear el mapa de sombras de WebGPU.","无法创建 WebGPU 阴影贴图。","WebGPU 섀도 맵을 만들 수 없습니다."));
        }
        this.ShadowView=Api.TextureCreateView(this.ShadowTexture,null);
        if(this.ShadowView==null){throw new InvalidOperationException(T("WebGPU のシャドウビューを作成できません。","Could not create the WebGPU shadow view.","No se pudo crear la vista de sombras de WebGPU.","无法创建 WebGPU 阴影视图。","WebGPU 섀도 뷰를 만들 수 없습니다."));}
        var Layout=Api.RenderPipelineGetBindGroupLayout(this.ScenePipeline,1);
        try{
            var Bindings=stackalloc BindGroupEntry[]{
                new(){Binding=0,TextureView=this.ShadowView},
                new(){Binding=1,Sampler=this.ShadowSampler},
            };
            var Spec=new BindGroupDescriptor{Layout=Layout,EntryCount=2,Entries=Bindings};
            this.ShadowSamplingGroup=Api.DeviceCreateBindGroup(Context.Device,&Spec);
        }finally{Api.BindGroupLayoutRelease(Layout);}
        if(this.ShadowSamplingGroup==null){throw new InvalidOperationException(T("WebGPU のシャドウマップをバインドできません。","Could not bind the WebGPU shadow map.","No se pudo enlazar el mapa de sombras de WebGPU.","无法绑定 WebGPU 阴影贴图。","WebGPU 섀도 맵을 바인드할 수 없습니다."));}
        this.ShadowDirty=true;
    }

    private void RenderShadow(WebGPU Api,CommandEncoder* Encoder,ScenePreviewGeometry Scene){
        var Depth=new RenderPassDepthStencilAttachment{
            View=this.ShadowView,DepthClearValue=1,DepthLoadOp=LoadOp.Clear,DepthStoreOp=StoreOp.Store,StencilReadOnly=true,
        };
        var Descriptor=new RenderPassDescriptor{DepthStencilAttachment=&Depth};
        var Pass=Api.CommandEncoderBeginRenderPass(Encoder,&Descriptor);
        try{
            Api.RenderPassEncoderSetPipeline(Pass,this.ShadowPipeline);
            Api.RenderPassEncoderSetBindGroup(Pass,0,this.ShadowGroup,0,(uint*)null);
            foreach(var Batch in Scene.Batches){
                var Mesh=this.MeshBuffers[Batch.MeshIndex];
                Api.RenderPassEncoderSetVertexBuffer(Pass,0,Mesh.Vertices,0,Mesh.VertexBytes);
                Api.RenderPassEncoderSetIndexBuffer(Pass,Mesh.Indices,IndexFormat.Uint32,0,Mesh.IndexBytes);
                Api.RenderPassEncoderDrawIndexed(Pass,Mesh.IndexCount,(uint)Batch.InstanceCount,0,0,(uint)Batch.FirstInstance);
            }
            Api.RenderPassEncoderEnd(Pass);
        }finally{Api.RenderPassEncoderRelease(Pass);}
    }

    private void UploadScene(WebGpuCanvasContext Context){
        if(ReferenceEquals(this.SceneLighting,this.UploadedScene)){
            this.UploadInstances(Context);
            return;
        }
        var Api=Context.Api;
        this.ReleaseInstanceGroups(Api);
        this.ReleaseMeshBuffers(Api);
        if(this.InstanceBuffer!=null){Api.BufferRelease(this.InstanceBuffer);this.InstanceBuffer=null;this.InstanceBufferSize=0;}
        if(this.SceneLighting is {HasGeometry:true} Scene){
            var Uploaded=new MeshBuffer[Scene.Meshes.Length];
            for(var I=0;I<Scene.Meshes.Length;I++){
                var Mesh=Scene.Meshes[I];
                if(Mesh.Vertices.Length==0||Mesh.Indices.Length==0){continue;}
                var VertexBytes=(ulong)Mesh.Vertices.Length*sizeof(float);
                var VertexSpec=new BufferDescriptor{Size=VertexBytes,Usage=BufferUsage.Vertex|BufferUsage.CopyDst};
                var VertexBuffer=Api.DeviceCreateBuffer(Context.Device,&VertexSpec);
                if(VertexBuffer==null){throw new InvalidOperationException(T("シーンの頂点バッファーを作成できません。","Could not create the scene vertex buffer.","No se pudo crear el búfer de vértices de la escena.","无法创建场景顶点缓冲区。","씬의 정점 버퍼를 만들 수 없습니다."));}
                fixed(float* Data=Mesh.Vertices){Api.QueueWriteBuffer(Context.Queue,VertexBuffer,0,Data,(nuint)VertexBytes);}
                var IndexBytes=(ulong)Mesh.Indices.Length*sizeof(uint);
                var IndexSpec=new BufferDescriptor{Size=IndexBytes,Usage=BufferUsage.Index|BufferUsage.CopyDst};
                var IndexBuffer=Api.DeviceCreateBuffer(Context.Device,&IndexSpec);
                if(IndexBuffer==null){
                    Api.BufferRelease(VertexBuffer);
                    throw new InvalidOperationException(T("シーンの索引バッファーを作成できません。","Could not create the scene index buffer.","No se pudo crear el búfer de índices de la escena.","无法创建场景索引缓冲区。","씬의 인덱스 버퍼를 만들 수 없습니다."));}
                fixed(uint* Indices=Mesh.Indices){Api.QueueWriteBuffer(Context.Queue,IndexBuffer,0,Indices,(nuint)IndexBytes);}
                Uploaded[I]=new(VertexBuffer,VertexBytes,IndexBuffer,IndexBytes,(uint)Mesh.Indices.Length);
            }
            this.MeshBuffers=Uploaded;
            var Size=Math.Max((ulong)Scene.InstanceBuffer.Length*sizeof(float),InstanceBytes);
            var InstanceSpec=new BufferDescriptor{Size=Size,Usage=BufferUsage.Storage|BufferUsage.CopyDst};
            this.InstanceBuffer=Api.DeviceCreateBuffer(Context.Device,&InstanceSpec);
            if(this.InstanceBuffer==null){throw new InvalidOperationException(T("シーンのインスタンスバッファーを作成できません。","Could not create the scene instance buffer.","No se pudo crear el búfer de instancias de la escena.","无法创建场景实例缓冲区。","씬의 인스턴스 버퍼를 만들 수 없습니다."));}
            this.InstanceBufferSize=Size;
            this.InstancesChanged=true;
            this.SceneGroup=this.CreateInstanceGroup(Context,this.ScenePipeline);
            this.ShadowGroup=this.CreateInstanceGroup(Context,this.ShadowPipeline);
            this.ChosenGroup=this.CreateInstanceGroup(Context,this.ChosenPipeline);
            this.WireGroup=this.CreateInstanceGroup(Context,this.WirePipeline);
            if(this.SceneGroup==null||this.ShadowGroup==null||this.ChosenGroup==null||this.WireGroup==null){
                throw new InvalidOperationException(T("シーンのインスタンスバインドグループを作成できません。","Could not create the scene instance bind group.","No se pudo crear el grupo de enlaces de instancias.","无法创建场景实例绑定组。","씬의 인스턴스 바인드 그룹을 만들 수 없습니다."));
            }
        }
        this.UploadedScene=this.SceneLighting;
        this.InvalidateChosenBatches();
        this.UploadInstances(Context);
    }

    protected override void RenderOverride(WebGpuCanvasContext Context){
        var (FullWidth,FullHeight)=((uint)Context.PixelWidth,(uint)Context.PixelHeight);
        if(FullWidth==0||FullHeight==0){return;}
        // ゲームの絵は届いた細かさのまま出すので、細かさの設定は、この画面が描くときだけに使う。
        var Detail=this.ShowsPicture?1:this.Detail;
        var Width=Math.Max(1,(uint)MathF.Round(FullWidth*Detail));
        var Height=Math.Max(1,(uint)MathF.Round(FullHeight*Detail));
        var Started=Stopwatch.GetTimestamp();
        var Api=Context.Api;
        this.UploadScene(Context);
        if(this.DepthWidth!=Width||this.DepthHeight!=Height){
            this.ReleaseFrameTargets(Api);
            var Specification=new TextureDescriptor{
                Dimension=TextureDimension.Dimension2D,Format=TextureFormat.Depth24Plus,
                Size=new Extent3D(Width,Height,1),MipLevelCount=1,SampleCount=1,
                Usage=TextureUsage.RenderAttachment|TextureUsage.TextureBinding,
            };
            this.Depth=Api.DeviceCreateTexture(Context.Device,&Specification);
            if(this.Depth==null){throw new InvalidOperationException(T("WebGPU の深度テクスチャを作成できません。","Could not create the WebGPU depth texture.","No se pudo crear la textura de profundidad de WebGPU.","无法创建 WebGPU 深度纹理。","WebGPU 깊이 텍스처를 만들 수 없습니다."));}
            this.DepthView=Api.TextureCreateView(this.Depth,null);
            if(this.DepthView==null){throw new InvalidOperationException(T("WebGPU の深度ビューを作成できません。","Could not create the WebGPU depth view.","No se pudo crear la vista de profundidad de WebGPU.","无法创建 WebGPU 深度视图。","WebGPU 깊이 뷰를 만들 수 없습니다."));}
            Specification.Format=TextureFormat.Rgba16float;
            this.EncodedScene=Api.DeviceCreateTexture(Context.Device,&Specification);
            if(this.EncodedScene==null){throw new InvalidOperationException(T("WebGPU の対数カラーテクスチャを作成できません。","Could not create the WebGPU log color texture.","No se pudo crear la textura de color logarítmico de WebGPU.","无法创建 WebGPU 对数颜色纹理。","WebGPU 로그 컬러 텍스처를 만들 수 없습니다."));}
            this.EncodedSceneView=Api.TextureCreateView(this.EncodedScene,null);
            if(this.EncodedSceneView==null){throw new InvalidOperationException(T("WebGPU の対数カラービューを作成できません。","Could not create the WebGPU log color view.","No se pudo crear la vista de color logarítmico de WebGPU.","无法创建 WebGPU 对数颜色视图。","WebGPU 로그 컬러 뷰를 만들 수 없습니다."));}
            this.CreateMarkTargets(Context,Width,Height);
            this.MeterGroup=this.ExposureGroup(Context,this.MeterPipeline,true,true,true,false);
            (this.DepthWidth,this.DepthHeight)=(Width,Height);
        }
        var Now=this.Clock.Elapsed.TotalSeconds;
        var Move=this.Flight.Step(this.Held,this.Yaw,this.RightLooking?this.Pitch:0,(float)(Now-this.PreviousFrame),3.2f*this.Speed);
        if(this.Lens.IsFlat){Move=Vector3.Zero;}
        this.Position+=Move;
        this.PreviousFrame=Now;
        var Rest=this.Position;
        if(this.Shake!=Vector2.Zero){
            var (Right,Up,_)=this.ViewAxes();
            this.Position+=Right*this.Shake.X+Up*this.Shake.Y;
        }
        var Live=this.Moment;
        this.Drawing?.Invoke(Live,(int)FullWidth,(int)FullHeight);
        this.UploadPicture(Context);
        if(this.DisplayGroup==null){
            this.DisplayGroup=this.BindViews(Context,this.DisplayPipeline,true,true,
                (1,(nint)this.EncodedSceneView),(5,(nint)this.MarkLayerView),(9,(nint)this.PictureView));
        }
        if(!this.ShowsPicture){this.DrawFrame(Context,Width,Height,Now);}
        else{
            this.Restore(this.PictureMoment!);
            try{this.DrawFrame(Context,Width,Height,Now);}
            finally{
                (this.Position,this.Yaw,this.Pitch)=(Live.Position,Live.Yaw,Live.Pitch);
                (this.Moved,this.DraggedLight)=(Live.Moved,Live.DraggedLight);
                this.PictureLens=null;
            }
        }
        this.Position=Rest;
        this.Count(Started,Width,Height);
        if(this.Animate||(this.Held&~FlightKeys.Fast)!=FlightKeys.None||this.Flight.IsMoving){this.Invalidate();}
        if(Move!=Vector3.Zero){this.ViewChanged?.Invoke();}
    }

    private void DrawFrame(WebGpuCanvasContext Context,uint Width,uint Height,double Now){
        var Api=Context.Api;
        var Lighting=this.SceneLighting;
        var Light=this.Look??Lighting;
        var Toward=this.TowardLight;
        var SkyShade=Light?.SkyShade(Toward)??Vector3.One;
        var Projection=Lighting?.ShadowProjection(Toward)??Matrix4x4.Identity;
        var HasShadow=this.ShowsShadows&&Lighting?.ShadowBiasMeters is not null;
        var Mode=this.ShowsPicture?ViewShading.Lit:this.Shading;
        var ShowsSky=this.ShowsSky&&Light?.AtmosphereRadiance is not null&&Mode is ViewShading.Lit or ViewShading.Unlit or ViewShading.LightOnly;
        var Bias=HasShadow?Lighting!.ShadowBiasMeters!.Value/(2.1f*Lighting.Radius):0;
        var Moving=this.Moving;
        var Motion=UiMotion.Now;
        // 止めている間は、白い線をその場に残す。
        if(Moving){this.OutlineFlow=(float)(Motion%1);}
        var Turn=(Motion-this.CueFrom)/UiMotion.CueSeconds%1;
        this.Marks.Begin(this.Position,this.ViewAxes(),this.Lens,new(Width,Height),(float)(Height/Math.Max(1,this.ActualHeight)),Moving?Turn:null);
        this.DrawMarks?.Invoke(this.Marks);
        this.UploadMarks(Context);
        PreviewBatch[] Chosen=this.ShowsOutline?this.Outlined():[];
        var Dragged=this.Moved is not null&&this.ChosenSpan is {} Branch?new Vector2(this.SelectedNode,Branch.LastNode):new(-2,-1);
        var Moved=this.Moved??Matrix4x4.Identity;
        var Scale=this.Marks.Scale;
        var Landing=Moving?(float)(1-UiMotion.Ease((Motion-this.ChosenAt)/LandingSeconds)):0;
        var Half=(OutlineWidth+(LandingWidth-OutlineWidth)*Landing)*.5f*Scale;
        var Search=MathF.Ceiling(Half+1.5f*Scale+1);
        (Vector2 Low,Vector2 High,Vector2 Center,float Periods) Shape=default;
        var (CueAxis,CueSide,CueCenter,CueReach)=(Vector3.UnitX,Vector3.UnitY,Vector3.Zero,1f);
        if(Chosen.Length>0&&this.ChosenSpan is {} Span){
            Shape=this.MeasureOutline(Span);
            if(this.Marks.Cue is {} Cue){
                var Size=(Span.Maximum-Span.Minimum)*.5f;
                CueCenter=(Span.Maximum+Span.Minimum)*.5f-this.Position;
                CueReach=Size.Length();
                if(Cue.Axis>=0){
                    CueAxis=this.Marks.CueAxes[Cue.Axis];
                    CueSide=this.Marks.CueAxes[(Cue.Axis+1)%3];
                    CueReach=Vector3.Dot(Vector3.Abs(CueAxis),Size);
                }
                CueReach=MathF.Max(CueReach,.01f);
            }
        }
        // 画面の色にする式。0 は見本の箱、1 はフィルム調を使わないシーン、2 はフィルム調のシーン、3 はゲームの描画結果。
        var DisplayMode=0;
        var Backdrop=new Color(.10,.18,.24,0);
        if(this.SceneLighting!=null){
            DisplayMode=this.ShowsPicture?3:Light?.UseUnrealFilmic==true?2:1;
            // 空のないシーンの背景も、ゲームの背景と同じ光にする。log2(1+光) で書く。
            Backdrop=new(.0732,.1289,.2456,0);
        }
        var Fog=Light?.Fog??Vector3.Zero;
        var FogHere=Fog.X*MathF.Pow(2,Math.Clamp(-Fog.Y*(this.Position.Y-Fog.Z),-20,20));
        // System.Numerics の行ベクトル行列を WGSL の列順にそのまま渡す。
        var Camera=stackalloc Vector4[]{
            new(this.Yaw,this.Pitch,(float)Width/Height,this.Animate?(float)Now*.55f:.42f),new(this.Position,this.Lens.Scale),
            new(Projection.M11,Projection.M12,Projection.M13,Projection.M14),
            new(Projection.M21,Projection.M22,Projection.M23,Projection.M24),
            new(Projection.M31,Projection.M32,Projection.M33,Projection.M34),
            new(Projection.M41,Projection.M42,Projection.M43,Projection.M44),
            new((Light?.SunRadiance??new Vector3(.64f))*this.TimelineSunScale,Bias),new((Light?.SkyRadiance??new Vector3(.36f))*SkyShade,HasShadow?1:0),
            new((Light?.AtmosphereRadiance??Vector3.Zero)*SkyShade,DisplayMode),
            new(Toward,ShowsSky?1:0),
            Chosen.Length>0?new(this.SelectedNode,this.ChosenLastNode,Dragged.X,Dragged.Y):new(-2,-1,Dragged.X,Dragged.Y),
            new(CueAxis,this.Marks.CueMode=="Scale"?2:this.Marks.CueMode=="Rotation"?1:0),
            new(CueSide,this.Marks.Cue?.Part??0),new(CueCenter,CueReach),
            new(Moved.M11,Moved.M12,Moved.M13,Moved.M14),new(Moved.M21,Moved.M22,Moved.M23,Moved.M24),
            new(Moved.M31,Moved.M32,Moved.M33,Moved.M34),new(Moved.M41,Moved.M42,Moved.M43,Moved.M44),
            new(Shape.Center,Half,Search),new(this.OutlineFlow,Shape.Periods,Scale,this.Marks.Cue==null?0:1),
            // 動きを止める設定では、白い破線の代わりに 1 本の明るい線にする。
            new(UiMotion.Enabled?0:1,Landing,FogHere,Fog.Y),
            default,default,default,default,default,default,default,default,default,default,default,default,default,default,default,default,
            Light?.Metering is {} Metering?new(Metering,1):default,
            new((float)Mode,this.Lens.Height,Height/(float)Context.PixelHeight,0),
            new(this.ShownDepths(),0,0),
        };
        fixed(float* Lengths=this.Arc){System.Buffer.MemoryCopy(Lengths,Camera+21,ArcParts*sizeof(float),ArcParts*sizeof(float));}
        Api.QueueWriteBuffer(Context.Queue,this.Uniforms,0,Camera,UniformSize);
        var Encoder=Api.DeviceCreateCommandEncoder(Context.Device,null);
        try{
            if(this.ShadowDirty&&HasShadow&&this.InstanceBuffer!=null&&Lighting is {HasGeometry:true}&&!this.ShowsPicture){
                this.RenderShadow(Api,Encoder,Lighting);
            }
            var Color=new RenderPassColorAttachment{
                View=this.EncodedSceneView,DepthSlice=uint.MaxValue,LoadOp=LoadOp.Clear,StoreOp=StoreOp.Store,
                ClearValue=Backdrop,
            };
            var DepthAttachment=new RenderPassDepthStencilAttachment{
                View=this.DepthView,DepthClearValue=1,DepthLoadOp=LoadOp.Clear,DepthStoreOp=StoreOp.Store,StencilReadOnly=true,
            };
            var Descriptor=new RenderPassDescriptor{ColorAttachmentCount=1,ColorAttachments=&Color,DepthStencilAttachment=&DepthAttachment};
            var NeedWebGpuScene=!this.ShowsPicture||Chosen.Length>0||this.Marks.Count>0;
            if(NeedWebGpuScene){
                var Pass=Api.CommandEncoderBeginRenderPass(Encoder,&Descriptor);
                try{
                    if(this.SceneLighting==null){
                        Api.RenderPassEncoderSetPipeline(Pass,this.Pipeline);
                        Api.RenderPassEncoderSetBindGroup(Pass,0,this.Group,0,(uint*)null);
                        Api.RenderPassEncoderDraw(Pass,36,1,0,0);
                        Api.RenderPassEncoderDraw(Pass,6,1,36,0);
                    }else if(Mode==ViewShading.Wire){
                        this.DrawWire(Context,Pass);
                    }else if(this.InstanceBuffer!=null&&this.SceneGroup!=null&&this.SceneLighting.HasGeometry){
                        Api.RenderPassEncoderSetPipeline(Pass,this.ScenePipeline);
                        Api.RenderPassEncoderSetBindGroup(Pass,0,this.SceneGroup,0,(uint*)null);
                        Api.RenderPassEncoderSetBindGroup(Pass,1,this.ShadowSamplingGroup,0,(uint*)null);
                        foreach(var Batch in this.SceneLighting.Batches){
                            var Mesh=this.MeshBuffers[Batch.MeshIndex];
                            Api.RenderPassEncoderSetVertexBuffer(Pass,0,Mesh.Vertices,0,Mesh.VertexBytes);
                            Api.RenderPassEncoderSetIndexBuffer(Pass,Mesh.Indices,IndexFormat.Uint32,0,Mesh.IndexBytes);
                            Api.RenderPassEncoderDrawIndexed(Pass,Mesh.IndexCount,(uint)Batch.InstanceCount,0,0,(uint)Batch.FirstInstance);
                        }
                    }
                    if(ShowsSky&&!this.ShowsPicture){
                        Api.RenderPassEncoderSetPipeline(Pass,this.SkyPipeline);
                        Api.RenderPassEncoderSetBindGroup(Pass,0,this.SkyGroup,0,(uint*)null);
                        Api.RenderPassEncoderDraw(Pass,3,1,0,0);
                    }
                    Api.RenderPassEncoderEnd(Pass);
                }finally{Api.RenderPassEncoderRelease(Pass);}
            }
            if(Light?.Metering!=null&&!this.ShowsPicture){this.MeterExposure(Api,Encoder,Width,Height);}
            var Low=Vector2.Clamp(Shape.Low-new Vector2(Search),Vector2.Zero,this.Marks.Size);
            var High=Vector2.Clamp(Shape.High+new Vector2(Search+1),Vector2.Zero,this.Marks.Size);
            this.RenderMarks(Api,Encoder,Chosen,((uint)Low.X,(uint)Low.Y,(uint)High.X-(uint)Low.X,(uint)High.Y-(uint)Low.Y));
            Color.View=Context.TargetView;
            Descriptor.DepthStencilAttachment=null;
            var DisplayPass=Api.CommandEncoderBeginRenderPass(Encoder,&Descriptor);
            try{
                Api.RenderPassEncoderSetPipeline(DisplayPass,this.DisplayPipeline);
                Api.RenderPassEncoderSetBindGroup(DisplayPass,0,this.DisplayGroup,0,(uint*)null);
                Api.RenderPassEncoderDraw(DisplayPass,3,1,0,0);
                Api.RenderPassEncoderEnd(DisplayPass);
            }finally{Api.RenderPassEncoderRelease(DisplayPass);}
            var Commands=Api.CommandEncoderFinish(Encoder,null);
            try{Api.QueueSubmit(Context.Queue,1,&Commands);this.ShadowDirty=this.ShowsPicture;}
            finally{Api.CommandBufferRelease(Commands);}
        }finally{Api.CommandEncoderRelease(Encoder);}
    }

    private void ReleaseFrameTargets(WebGPU Api){
        this.ReleaseMarkTargets(Api);
        this.ReleaseMeterGroup(Api);
        if(this.DisplayGroup!=null){Api.BindGroupRelease(this.DisplayGroup);this.DisplayGroup=null;}
        if(this.EncodedSceneView!=null){Api.TextureViewRelease(this.EncodedSceneView);this.EncodedSceneView=null;}
        if(this.EncodedScene!=null){Api.TextureRelease(this.EncodedScene);this.EncodedScene=null;}
        if(this.DepthView!=null){Api.TextureViewRelease(this.DepthView);this.DepthView=null;}
        if(this.Depth!=null){Api.TextureRelease(this.Depth);this.Depth=null;}
        (this.DepthWidth,this.DepthHeight)=(0,0);
    }

    protected override void OnDestroy(WebGpuCanvasContext Context){
        var Api=Context.Api;
        this.ReleaseFrameTargets(Api);
        this.ReleaseMarks(Api);
        this.ReleaseExposure(Api);
        this.ReleasePicture(Api);
        if(this.Group!=null){Api.BindGroupRelease(this.Group);this.Group=null;}
        this.ReleaseInstanceGroups(Api);
        if(this.SkyGroup!=null){Api.BindGroupRelease(this.SkyGroup);this.SkyGroup=null;}
        if(this.ShadowSamplingGroup!=null){Api.BindGroupRelease(this.ShadowSamplingGroup);this.ShadowSamplingGroup=null;}
        if(this.ShadowView!=null){Api.TextureViewRelease(this.ShadowView);this.ShadowView=null;}
        if(this.ShadowTexture!=null){Api.TextureRelease(this.ShadowTexture);this.ShadowTexture=null;}
        if(this.ShadowSampler!=null){Api.SamplerRelease(this.ShadowSampler);this.ShadowSampler=null;}
        if(this.ShadowPipeline!=null){Api.RenderPipelineRelease(this.ShadowPipeline);this.ShadowPipeline=null;}
        this.ReleaseMeshBuffers(Api);
        if(this.WirePipeline!=null){Api.RenderPipelineRelease(this.WirePipeline);this.WirePipeline=null;}
        if(this.InstanceBuffer!=null){Api.BufferRelease(this.InstanceBuffer);this.InstanceBuffer=null;this.InstanceBufferSize=0;}
        this.UploadedScene=null;
        this.InvalidateChosenBatches();
        if(this.ScenePipeline!=null){Api.RenderPipelineRelease(this.ScenePipeline);this.ScenePipeline=null;}
        if(this.SkyPipeline!=null){Api.RenderPipelineRelease(this.SkyPipeline);this.SkyPipeline=null;}
        if(this.DisplayPipeline!=null){Api.RenderPipelineRelease(this.DisplayPipeline);this.DisplayPipeline=null;}
        if(this.Uniforms!=null){Api.BufferRelease(this.Uniforms);this.Uniforms=null;}
        if(this.Pipeline!=null){Api.RenderPipelineRelease(this.Pipeline);this.Pipeline=null;}
    }
}
