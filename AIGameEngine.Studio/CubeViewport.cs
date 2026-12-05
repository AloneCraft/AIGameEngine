using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Silk.NET.Core.Native;
using Silk.NET.WebGPU;
using Uno.WinUI.Graphics3DWebGpu;
using Windows.Foundation;
using Windows.System;
using GpuBuffer=Silk.NET.WebGPU.Buffer;
namespace AIGameEngine.Studio;
internal sealed unsafe class CubeViewport:WebGpuCanvasElement{
    internal const float NearClipDepth=.08f;
    internal const float FarClipDepth=10000f;
    private static readonly string Shader=$$"""
        struct Camera {
            angles: vec4f, position: vec4f, lightProjection: mat4x4f,
            sun: vec4f, sky: vec4f, atmosphere: vec4f,
            dragTransform: mat4x4f, dragNodes: vec4f, towardSun: vec4f, fog: vec4f, fogColor: vec4f,
            cloudLayer: vec4f, cloudTrace: vec4f, cloudOrigin: vec4f, cloudAlbedo: vec4f,
        }
        @group(0) @binding(0) var<uniform> camera: Camera;
        @group(0) @binding(1) var encodedScene: texture_2d<f32>;
        @group(1) @binding(0) var shadowMap: texture_depth_2d;
        @group(1) @binding(1) var shadowSampler: sampler_comparison;
        struct Vertex { @builtin(position) position: vec4f, @location(0) color: vec3f, @location(1) distance: f32,
            @location(2) world: vec3f, @location(3) @interpolate(flat) isGround: u32,
            @location(4) @interpolate(flat) grid: vec3f, @location(5) mainColor: vec3f, @location(6) subColor: vec3f,
            @location(7) @interpolate(flat) selected: u32, @location(8) normal: vec3f, @location(9) gridPhase: vec3f }
        const points = array<vec3f,8>(
            vec3f(-1,-1,-1), vec3f(1,-1,-1), vec3f(1,1,-1), vec3f(-1,1,-1),
            vec3f(-1,-1,1), vec3f(1,-1,1), vec3f(1,1,1), vec3f(-1,1,1));
        const faces = array<u32,36>(
            0,3,2,0,2,1, 4,5,6,4,6,7, 0,4,7,0,7,3,
            1,2,6,1,6,5, 0,1,5,0,5,4, 3,7,6,3,6,2);
        const colors = array<vec3f,6>(
            vec3f(.08,.55,.42), vec3f(.13,.41,.65), vec3f(.68,.25,.12),
            vec3f(.58,.37,.12), vec3f(.14,.28,.40), vec3f(.23,.78,.58));
        const floorTiles = array<vec2f,6>(vec2f(-50,-50),vec2f(50,-50),vec2f(50,50),vec2f(-50,-50),vec2f(50,50),vec2f(-50,50));
        @vertex fn vs(@builtin(vertex_index) i:u32) -> Vertex {
            var world: vec3f;
            var color = vec3f(.12,.17,.21);
            if (i<36u) {
                let point=points[faces[i]];
                let c=cos(camera.angles.w); let s=sin(camera.angles.w);
                world=vec3f(point.x*c+point.z*s,point.y+1,point.z*c-point.x*s);
                color=colors[i/6u];
            } else {
                let tile=floorTiles[i-36u]; world=vec3f(tile.x,0,tile.y);
            }
            return project(world,color,u32(i>=36u));
        }
        @vertex fn scene(@location(0) world:vec3f,@location(1) color:vec3f,@location(2) node:f32,
            @location(3) grid:vec3f,@location(4) mainColor:vec3f,@location(5) subColor:vec3f,@location(6) normal:vec3f,
            @location(7) gridPhase:vec3f) -> Vertex {
            var result=project(dragPosition(world,node),color,0u);
            result.grid=grid;
            result.mainColor=mainColor;
            result.subColor=subColor;
            result.selected=u32(abs(node-camera.position.w)<.25);
            result.normal=normal;
            if(node>=camera.dragNodes.x && node<camera.dragNodes.y) {
                let a=camera.dragTransform[0].xyz;
                let b=camera.dragTransform[1].xyz;
                let c=camera.dragTransform[2].xyz;
                let cofactor=mat3x3f(cross(b,c),cross(c,a),cross(a,b));
                result.normal=(cofactor*normal)*sign(dot(a,cross(b,c)));
            }
            result.gridPhase=gridPhase;
            return result;
        }
        fn dragPosition(world:vec3f,node:f32) -> vec3f {
            if(node>=camera.dragNodes.x && node<camera.dragNodes.y) {
                return (camera.dragTransform*vec4f(world,1)).xyz;
            }
            return world;
        }
        fn project(world:vec3f,color:vec3f,isGround:u32) -> Vertex {
            let p=world-camera.position.xyz;
            let c=cos(camera.angles.x); let s=sin(camera.angles.x);
            let x=p.x*c-p.z*s;
            let z=p.z*c+p.x*s;
            let tilt=cos(camera.angles.y); let tip=sin(camera.angles.y);
            let y=p.y*tilt+z*tip;
            let distance=z*tilt-p.y*tip;
            return Vertex(vec4f(2*x/camera.angles.z,2*y,distance-f32({{NearClipDepth.ToString("R",CultureInfo.InvariantCulture)}}),distance),color,distance,world,isGround,
                vec3f(0),vec3f(0),vec3f(0),0u,vec3f(0),vec3f(0));
        }
        fn gridLine(distance:vec2f,width:vec2f,halfLine:f32) -> f32 {
            let footprint=max(width,vec2f(.000001));
            let center=fract(distance+.5)-.5;
            let lower=max(center-.5*footprint,vec2f(-halfLine));
            let upper=min(center+.5*footprint,vec2f(halfLine));
            let covered=clamp((upper-lower)/footprint,vec2f(0),vec2f(1));
            let line=mix(covered,vec2f(2*halfLine),smoothstep(vec2f(.5),vec2f(1),footprint));
            return line.x+line.y-line.x*line.y;
        }
        struct Pixel { @location(0) color: vec4f, @builtin(frag_depth) depth: f32 }
        @fragment fn fs(v:Vertex) -> Pixel {
            let ground=v.world.xz;
            let cell=abs(fract(ground-.5)-.5)/max(fwidth(ground),vec2f(.001));
            let line=(1-min(min(cell.x,cell.y),1))*exp(-.045*v.distance);
            return encodePixel(v.color+select(vec3f(0),vec3f(.10,.15,.18)*line,v.isGround!=0u),v.distance);
        }
        @fragment fn scene_fs(v:Vertex) -> Pixel {
            let normal=abs(cross(dpdx(v.world),dpdy(v.world)));
            let scale=1/max(v.grid.x,.001);
            let divisions=max(v.grid.y,1);
            let uv=(v.world+v.gridPhase)*scale;
            let width=fwidth(uv);
            let alongX=normal.x>=normal.y && normal.x>=normal.z;
            let alongY=normal.y>normal.x && normal.y>=normal.z;
            let plane=select(select(uv.xy,uv.yz,alongX),uv.xz,alongY);
            let planeWidth=select(select(width.xy,width.yz,alongX),width.xz,alongY);
            let sub=gridLine(plane*divisions,planeWidth*divisions,v.grid.z);
            let main=gridLine(plane,planeWidth,v.grid.z);
            let gridColor=mix(mix(v.color,v.subColor,sub),v.mainColor,main);
            let albedo=select(v.color,gridColor,v.grid.x>0);
            let projected=(camera.lightProjection*vec4f(v.world,1)).xyz;
            // 比較サンプラーが参照するシャドウマップ1テクセル分の深度差を受光面から求める。
            let dx=dpdx(projected);
            let dy=dpdy(projected);
            let determinant=dx.x*dy.y-dx.y*dy.x;
            let gradientOverDet=vec2f(dx.z*dy.y-dx.y*dy.z,dx.x*dy.z-dx.z*dy.x);
            let texelSize=2/vec2f(textureDimensions(shadowMap));
            let texelDepthSpan=dot(abs(gradientOverDet),texelSize)/max(abs(determinant),1e-12);
            var visibility=1.0;
            if (camera.sky.w>0 && all(abs(projected.xy)<vec2f(1)) && projected.z>=0 && projected.z<=1) {
                let shadowUv=projected.xy*vec2f(.5,-.5)+.5;
                let bias=max(camera.sun.w,texelDepthSpan);
                visibility=textureSampleCompareLevel(shadowMap,shadowSampler,shadowUv,shadowDepth(projected.z-bias));
            }
            let direct=max(0,dot(v.normal,camera.towardSun.xyz)*inverseSqrt(max(dot(v.normal,v.normal),1e-12)));
            var color=albedo*(camera.sky.xyz+camera.sun.xyz*direct*visibility);
            color=applyFog(color,v.world-camera.position.xyz);
            color=select(color,mix(color,vec3f(.05,.8,1),.43),v.selected!=0u);
            return encodePixel(color,v.distance);
        }
        fn applyFog(radiance:vec3f,ray:vec3f) -> vec3f {
            if(camera.fog.x<=0.){return radiance;}
            let falloff=max(-127.,camera.fog.y*ray.y);
            var integral=.69314718;
            if(abs(falloff)>1e-4){integral=(1.-exp2(-falloff))/falloff;}
            let transmittance=max(1.-camera.fog.z,exp2(-camera.fog.x*integral*length(ray)));
            return mix(camera.fogColor.xyz,radiance,transmittance);
        }
        fn encodePixel(color:vec3f,distance:f32) -> Pixel {
            return Pixel(vec4f(log2(vec3f(1)+color),1),min(1,log2(1+max(0,distance))/log2(1.+f32({{FarClipDepth.ToString("R",CultureInfo.InvariantCulture)}}))));
        }
        struct SkyVertex { @builtin(position) position:vec4f, @location(0) screen:vec2f }
        @vertex fn sky_vs(@builtin(vertex_index) i:u32) -> SkyVertex {
            let screen=vec2f(f32((i<<1u)&2u),f32(i&2u))*2-1;
            return SkyVertex(vec4f(screen,1,1),screen);
        }
        @fragment fn sky_fs(v:SkyVertex) -> @location(0) vec4f {
            let ray=v.screen*vec2f(camera.angles.z*.5,.5);
            let falloff=1/(1+dot(ray,ray));
            let yaw= camera.angles.x;
            let pitch=camera.angles.y;
            let right=vec3f(cos(yaw),0,-sin(yaw));
            let forward=vec3f(sin(yaw)*cos(pitch),-sin(pitch),cos(yaw)*cos(pitch));
            let up=cross(forward,right);
            let view=normalize(forward+right*ray.x+up*ray.y);
            let SunDot=dot(view,camera.towardSun.xyz);
            let disk=smoothstep(.999985,.999992,SunDot)*step(0,camera.towardSun.y)*camera.towardSun.w;
            let background=camera.atmosphere.xyz*falloff+camera.sun.xyz*disk;
            let clouds=traceCloudLayer(view,background,camera.fog.w,camera.towardSun.y,SunDot,camera.sun.xyz*3.14159265,
                camera.sky.xyz,camera.cloudLayer,camera.cloudTrace,camera.cloudOrigin,camera.cloudAlbedo);
            let radiance=applyFog(clouds,view*1000000.);
            return vec4f(log2(vec3f(1)+radiance),0);
        }
        @fragment fn display_fs(@builtin(position) position:vec4f) -> @location(0) vec4f {
            let encoded=textureLoad(encodedScene,vec2i(position.xy),0);
            // 中間色の A は、地形・オブジェクトと大気背景を識別する。
            if(camera.atmosphere.w>.5 && encoded.a>.5){
                return vec4f(unrealFilmic(exp2(encoded.rgb)-1),1);
            }
            return vec4f(encoded.rgb,1);
        }
        // ゲーム用シェーダーと同じ AP1 のカーブを使い、出力先の色空間へ戻す。
        fn unrealFilmic(linear:vec3f) -> vec3f {
            let toAp1=mat3x3f(vec3f(.6131324224,.0701243808,.0205876575),
                vec3f(.3395380158,.9163940113,.1095745716),vec3f(.047416696,.013451524,.869785404));
            let fromAp1=mat3x3f(vec3f(1.7048586763,-.1300768242,-.0239640729),
                vec3f(-.6217160219,1.1407357748,-.1289755083),vec3f(-.0832993717,-.0105598017,1.1530140189));
            let luminance=vec3f(.2722287168,.6740817658,.0536895174);
            let ap1=toAp1*linear;
            let luma=dot(ap1,luminance);
            let chroma=ap1/max(luma,1e-10)-vec3f(1);
            let expansion=(1-exp2(-4*dot(chroma,chroma)))*(1-exp2(-4*luma*luma));
            // UE の広色域原色を AP1 に変換した列。明るく彩度の高い色ほどこの変換に近づく。
            let wide=mat3x3f(vec3f(1.3702837053,-.0832629592,-.0257467580),
                vec3f(-.3292409064,1.0970272621,-.0986347670),vec3f(-.0637177844,-.0108735443,1.2037379763));
            let expanded=mix(ap1,wide*ap1,expansion);
            // AP1 での既定の青補正。フィルム曲線の前後で対になる変換を行う。
            let working=max(expanded+(expanded.bbb-expanded)*vec3f(.0368163733,.1015235202,0),vec3f(0));
            let color=mix(vec3f(dot(working,luminance)),working,.96);
            let slope=.88;
            let toeScale=.45;
            let shoulderScale=.78;
            let bt=.18/toeScale-1;
            let toeMatch=log(.18)/log(10.)-.5*log((1+bt)/(1-bt))*toeScale/slope;
            let straightMatch=toeScale/slope-toeMatch;
            let shoulderMatch=.26/slope-straightMatch;
            let lc=log(max(color,vec3f(1e-10)))/log(10.);
            let straight=slope*(lc+straightMatch);
            let toe=(2*toeScale)/(1+exp((-2*slope/toeScale)*(lc-toeMatch)));
            let shoulder=1.04-(2*shoulderScale)/(1+exp((2*slope/shoulderScale)*(lc-shoulderMatch)));
            let t=1-clamp((lc-toeMatch)/(shoulderMatch-toeMatch),vec3f(0),vec3f(1));
            let tone=mix(select(straight,toe,lc<vec3f(toeMatch)),select(straight,shoulder,lc>vec3f(shoulderMatch)),(3-2*t)*t*t);
            let film=max(mix(vec3f(dot(tone,luminance)),tone,.93),vec3f(0));
            let restored=film+(film-film.bbb)*vec3f(.0392231289,.1222005744,0);
            return clamp(fromAp1*restored,vec3f(0),vec3f(1));
        }
        fn shadowDepth(depth:f32) -> f32 { return log2(1+clamp(depth,0,1)); }
        @vertex fn shadow_vs(@location(0) world:vec3f,@location(2) node:f32) -> @builtin(position) vec4f {
            return camera.lightProjection*vec4f(dragPosition(world,node),1);
        }
        @fragment fn shadow_fs(@builtin(position) position:vec4f) -> @builtin(frag_depth) f32 {
            return shadowDepth(position.z);
        }
        """;
    private readonly Stopwatch Clock=Stopwatch.StartNew();
    private RenderPipeline*Pipeline;
    private RenderPipeline*ScenePipeline;
    private RenderPipeline*SkyPipeline;
    private RenderPipeline*DisplayPipeline;
    private RenderPipeline*ShadowPipeline;
    private GpuBuffer*Uniforms;
    private GpuBuffer*SceneBuffer;
    private BindGroup*Group;
    private BindGroup*SceneGroup;
    private BindGroup*SkyGroup;
    private BindGroup*DisplayGroup;
    private Texture*EncodedScene;
    private TextureView*EncodedSceneView;
    private BindGroup*ShadowGroup;
    private BindGroup*ShadowSamplingGroup;
    private Texture*ShadowTexture;
    private TextureView*ShadowView;
    private Sampler*ShadowSampler;
    private bool ShadowDirty;
    private const uint ShadowSize=2048;
    private const uint UniformSize=336;
    private static readonly Lazy<string>CloudShader=new(()=>{
        using var Stream=typeof(CubeViewport).Assembly.GetManifestResourceStream("Studio.VolumetricCloud.wgsl")
            ??throw new InvalidOperationException("雲のシェーダーを読み込めません。");
        using var Reader=new StreamReader(Stream);
        return Reader.ReadToEnd();
    });
    private sealed record DragPreview(int First,int End,Matrix4x4 Transform,long InputTick);
    private volatile DragPreview ActivePreview=new(0,0,Matrix4x4.Identity,0);
    private DragPreview?RenderedShadowPreview;
    private long LastTracedGizmoInput;
    internal void PreviewTransform(int First,int End,Matrix4x4 Transform,long InputTick=0){
        var Current=this.ActivePreview;
        if(Current.First==First&&Current.End==End&&Current.Transform==Transform){return;}
        this.ActivePreview=new(First,End,Transform,InputTick);
        this.Invalidate();
    }
    private const uint SceneStride=ScenePreviewGeometry.VertexStride*sizeof(float);
    private ScenePreviewGeometry?SceneLighting;
    private ScenePreviewGeometry?PreviewLighting;
    private float[]?SceneVertices,UploadedVertices;
    private int SelectedNode=-1;
    private Texture*Depth;
    private TextureView*DepthView;
    private uint DepthWidth,DepthHeight;
    private Point?Pointer;
    private float Yaw,Pitch=.18f;
    private Vector3 Position=new(0,2.2f,-6);
    private FlightKeys Held;
    private double PreviousFrame;
    internal bool Animate{get;init;}=true;
    internal ContentControl InputHost{get;}
    internal event Action?ViewChanged;
    internal(Vector3 Position,Quaternion Rotation)ViewPose=>(this.Position,Quaternion.CreateFromYawPitchRoll(this.Yaw,this.Pitch,0));
    internal void ShowScene(float[]?Vertices,Vector3 Center,float Radius,bool Frame,ScenePreviewGeometry?Lighting=null){
        this.SceneVertices=Vertices;
        this.PreviewTransform(0,0,Matrix4x4.Identity);
        this.SceneLighting=Lighting;
        this.PreviewLighting=null;
        this.ShadowDirty=true;
        if(Frame&&Vertices is{Length:>0}){
            this.FrameScene(Center,Radius);
            return;
        }
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }
    internal void TranslateCamera(Vector3 Delta){
        if(Delta==Vector3.Zero){return;}
        this.Position+=Delta;
        this.Invalidate();
    }
    internal void PreviewSun(Vector3?TowardSun){
        if(TowardSun is{}Direction&&this.SceneLighting is{}Scene){
            if(this.PreviewLighting?.TowardLight==Direction){return;}
            this.PreviewLighting=Scene with{TowardLight=Direction};
        }else{
            if(this.PreviewLighting==null){return;}
            this.PreviewLighting=null;
        }
        this.ShadowDirty=true;
        this.Invalidate();
    }
    internal void FrameScene(Vector3 Center,float Radius){
        this.Yaw=0;
        this.Pitch=.53f;
        this.Position=Center+new Vector3(0,Radius*1.25f,-Radius*2.12f);
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }
    internal void HighlightNode(int Index){
        this.SelectedNode=Index;
        this.Invalidate();
    }
    internal(Vector3 Origin,Vector3 Direction,float Near,float Far)PointerRay(Point Point){
        var(Right,Up,Forward)=this.ViewAxes();
        var Height=(float)Math.Max(1,this.ActualHeight);
        var Direction=Vector3.Normalize(Forward+
            Right*((float)(Point.X-this.ActualWidth*.5)/Height)+Up*((float)(this.ActualHeight*.5-Point.Y)/Height));
        var DepthPerMeter=Vector3.Dot(Direction,Forward);
        return(this.Position,Direction,NearClipDepth/DepthPerMeter,FarClipDepth/DepthPerMeter);
    }
    internal Point?ProjectStagePoint(Vector3 Position){
        if(this.ActualWidth<=0||this.ActualHeight<=0){return null;}
        var(Right,Up,Forward)=this.ViewAxes();
        var Offset=Position-this.Position;
        var Depth=Vector3.Dot(Offset,Forward);
        if(!float.IsFinite(Depth)||Depth<NearClipDepth||Depth>=FarClipDepth){return null;}
        var X=this.ActualWidth*.5+Vector3.Dot(Offset,Right)/Depth*this.ActualHeight;
        var Y=this.ActualHeight*.5-Vector3.Dot(Offset,Up)/Depth*this.ActualHeight;
        if(X>=0&&X<=this.ActualWidth&&Y>=0&&Y<=this.ActualHeight){
            return new Point(X,Y);
        }else{
            return null;
        }
    }
    private(Vector3 Right,Vector3 Up,Vector3 Forward)ViewAxes(){
        var Sin=MathF.Sin(this.Yaw);var Cos=MathF.Cos(this.Yaw);
        var Tilt=MathF.Cos(this.Pitch);var Tip=MathF.Sin(this.Pitch);
        var Right=new Vector3(Cos,0,-Sin);
        var Up=new Vector3(Sin*Tip,Tilt,Cos*Tip);
        var Forward=new Vector3(Sin*Tilt,-Tip,Cos*Tilt);
        return(Right,Up,Forward);
    }
    internal Func<VirtualKey,bool>?KeyboardCommand{get;set;}
    public CubeViewport(){
        var Surface=new Grid();
        Surface.Children.Add(this);
        // WebGPU の描画面全体を XAML のポインター入力領域にする。
        Surface.Children.Add(new Border{Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent)});
        this.InputHost=new ContentControl{
            Content=Surface,IsTabStop=true,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,
        };
        this.InputHost.PointerPressed+=(_,Args)=>{
            this.InputHost.Focus(FocusState.Pointer);
            if(OperatingSystem.IsBrowser()){return;}
            var Point=Args.GetCurrentPoint(this.InputHost);
            if(Point.Properties.IsRightButtonPressed&&this.InputHost.CapturePointer(Args.Pointer)){this.Pointer=Point.Position;Args.Handled=true;}
        };
        this.InputHost.PointerMoved+=(_,Args)=>{
            if(this.Pointer is not Point From){return;}
            var To=Args.GetCurrentPoint(this.InputHost).Position;
            this.Orbit((float)(To.X-From.X)*.006f,(float)(To.Y-From.Y)*.006f);
            this.Pointer=To;
        };
        this.InputHost.PointerCaptureLost+=(_,_)=>this.Pointer=null;
        this.InputHost.PointerReleased+=(_,Args)=>{
            if(this.Pointer!=null){this.InputHost.ReleasePointerCapture(Args.Pointer);}
        };
        this.InputHost.KeyDown+=(_,Args)=>{
            if(this.Pointer==null&&this.KeyboardCommand?.Invoke(Args.Key)==true){Args.Handled=true;return;}
            var Movement=MovementKey(Args.Key);
            if(Movement!=FlightKeys.None){
                if(!OperatingSystem.IsBrowser()){this.SetFlightKey(Movement,true);}
                Args.Handled=true;return;
            }
            switch(Args.Key){
                case VirtualKey.Left:this.Orbit(-.12f,0);break;
                case VirtualKey.Right:this.Orbit(.12f,0);break;
                case VirtualKey.Up:this.Orbit(0,-.12f);break;
                case VirtualKey.Down:this.Orbit(0,.12f);break;
                default:return;
            }
            Args.Handled=true;
        };
        this.InputHost.KeyUp+=(_,Args)=>{
            var Movement=MovementKey(Args.Key);
            if(Movement!=FlightKeys.None){
                if(!OperatingSystem.IsBrowser()){this.SetFlightKey(Movement,false);}
                Args.Handled=true;
            }
        };
        this.InputHost.LostFocus+=(_,_)=>this.ClearInput();
        this.Unloaded+=(_,_)=>this.ClearInput();
    }
    internal void ClearInput(){this.Held=FlightKeys.None;this.Pointer=null;}
    internal void SetFlightKey(FlightKeys Key,bool Pressed){
        if(Key==FlightKeys.None){return;}
        if(Pressed){
            if((this.Held&~FlightKeys.Fast)==FlightKeys.None){this.PreviousFrame=this.Clock.Elapsed.TotalSeconds;}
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
        this.Yaw+=Yaw;
        this.Pitch=Math.Clamp(this.Pitch+Pitch,-1.5f,1.5f);
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }
    protected override void Init(WebGpuCanvasContext Context){
        var Api=Context.Api;
        var Source=SilkMarshal.StringToPtr(Shader+"\n"+CloudShader.Value);
        byte*VertexName=stackalloc byte[]{(byte)'v',(byte)'s',0};
        byte*SceneName=stackalloc byte[]{(byte)'s',(byte)'c',(byte)'e',(byte)'n',(byte)'e',0};
        byte*FragmentName=stackalloc byte[]{(byte)'f',(byte)'s',0};
        ShaderModule*Module=null;
        try{
            var Wgsl=new ShaderModuleWGSLDescriptor{Chain=new(){SType=SType.ShaderModuleWgslDescriptor},Code=(byte*)Source};
            var ModuleSpec=new ShaderModuleDescriptor{NextInChain=&Wgsl.Chain};
            Module=Api.DeviceCreateShaderModule(Context.Device,&ModuleSpec);
            if(Module==null){throw new InvalidOperationException("WGSL モジュールを作成できません。");}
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
                new(){Format=VertexFormat.Float32,Offset=24,ShaderLocation=2},
                new(){Format=VertexFormat.Float32x3,Offset=28,ShaderLocation=3},
                new(){Format=VertexFormat.Float32x3,Offset=40,ShaderLocation=4},
                new(){Format=VertexFormat.Float32x3,Offset=52,ShaderLocation=5},
                new(){Format=VertexFormat.Float32x3,Offset=80,ShaderLocation=6},
                new(){Format=VertexFormat.Float32x3,Offset=68,ShaderLocation=7}
            };
            var VertexLayout=new VertexBufferLayout{ArrayStride=SceneStride,StepMode=VertexStepMode.Vertex,Attributes=Attributes,AttributeCount=8};
            PipelineSpec.Vertex.EntryPoint=SceneName;
            PipelineSpec.Vertex.BufferCount=1;
            PipelineSpec.Vertex.Buffers=&VertexLayout;
            fixed(byte*LitFragment="scene_fs\0"u8){
                Fragment.EntryPoint=LitFragment;
                this.ScenePipeline=Api.DeviceCreateRenderPipeline(Context.Device,&PipelineSpec);
            }
            fixed(byte*SkyVertex="sky_vs\0"u8,SkyFragment="sky_fs\0"u8){
                PipelineSpec.Vertex.EntryPoint=SkyVertex;
                PipelineSpec.Vertex.BufferCount=0;
                PipelineSpec.Vertex.Buffers=null;
                Fragment.EntryPoint=SkyFragment;
                DepthSpec.DepthCompare=CompareFunction.LessEqual;
                DepthSpec.DepthWriteEnabled=false;
                this.SkyPipeline=Api.DeviceCreateRenderPipeline(Context.Device,&PipelineSpec);
            }
            fixed(byte*DisplayVertex="sky_vs\0"u8,DisplayFragment="display_fs\0"u8){
                PipelineSpec.Vertex.EntryPoint=DisplayVertex;
                PipelineSpec.DepthStencil=null;
                Fragment.EntryPoint=DisplayFragment;
                Color.Format=Context.TargetFormat;
                this.DisplayPipeline=Api.DeviceCreateRenderPipeline(Context.Device,&PipelineSpec);
            }
            if(this.Pipeline==null||this.ScenePipeline==null||this.SkyPipeline==null||this.DisplayPipeline==null){throw new InvalidOperationException("WebGPU パイプラインを作成できません。");}
            fixed(byte*CameraName="aige-camera\0"u8){
                var BufferSpec=new BufferDescriptor{Label=CameraName,Size=UniformSize,Usage=BufferUsage.Uniform|BufferUsage.CopyDst};
                this.Uniforms=Api.DeviceCreateBuffer(Context.Device,&BufferSpec);
            }
            this.Group=this.CreateGroup(Context,this.Pipeline);
            this.SceneGroup=this.CreateGroup(Context,this.ScenePipeline);
            this.SkyGroup=this.CreateGroup(Context,this.SkyPipeline);
            if(this.Uniforms==null||this.Group==null||this.SceneGroup==null||this.SkyGroup==null){throw new InvalidOperationException("WebGPU の定数バッファーを作成できません。");}
            this.InitShadow(Context,Module,&VertexLayout);
        }catch{
            this.OnDestroy(Context);
            throw;
        }finally{
            if(Module!=null){Api.ShaderModuleRelease(Module);}
            SilkMarshal.Free(Source);
        }
    }
    private BindGroup*CreateGroup(WebGpuCanvasContext Context,RenderPipeline*Pipeline){
        var Api=Context.Api;
        var Layout=Api.RenderPipelineGetBindGroupLayout(Pipeline,0);
        try{
            var Binding=new BindGroupEntry{Binding=0,Buffer=this.Uniforms,Size=UniformSize};
            var GroupSpec=new BindGroupDescriptor{Layout=Layout,EntryCount=1,Entries=&Binding};
            return Api.DeviceCreateBindGroup(Context.Device,&GroupSpec);
        }finally{Api.BindGroupLayoutRelease(Layout);}
    }
    private void InitShadow(WebGpuCanvasContext Context,ShaderModule*Module,VertexBufferLayout*VertexLayout){
        var Api=Context.Api;
        var PositionLayout=*VertexLayout;
        var PositionAndNode=stackalloc VertexAttribute[]{VertexLayout->Attributes[0],VertexLayout->Attributes[2]};
        PositionLayout.Attributes=PositionAndNode;
        PositionLayout.AttributeCount=2;
        fixed(byte*ShadowVertex="shadow_vs\0"u8,ShadowFragment="shadow_fs\0"u8){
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
            throw new InvalidOperationException("WebGPU のシャドウマップを作成できません。");
        }
        this.ShadowView=Api.TextureCreateView(this.ShadowTexture,null);
        if(this.ShadowView==null){throw new InvalidOperationException("WebGPU のシャドウビューを作成できません。");}
        this.ShadowGroup=this.CreateGroup(Context,this.ShadowPipeline);
        var Layout=Api.RenderPipelineGetBindGroupLayout(this.ScenePipeline,1);
        try{
            var Bindings=stackalloc BindGroupEntry[]{
                new(){Binding=0,TextureView=this.ShadowView},
                new(){Binding=1,Sampler=this.ShadowSampler},
            };
            var Spec=new BindGroupDescriptor{Layout=Layout,EntryCount=2,Entries=Bindings};
            this.ShadowSamplingGroup=Api.DeviceCreateBindGroup(Context.Device,&Spec);
        }finally{Api.BindGroupLayoutRelease(Layout);}
        if(this.ShadowGroup==null||this.ShadowSamplingGroup==null){throw new InvalidOperationException("WebGPU のシャドウマップをバインドできません。");}
        this.ShadowDirty=true;
    }
    private void RenderShadow(WebGPU Api,CommandEncoder*Encoder,int VertexCount){
        var Depth=new RenderPassDepthStencilAttachment{
            View=this.ShadowView,DepthClearValue=1,DepthLoadOp=LoadOp.Clear,DepthStoreOp=StoreOp.Store,StencilReadOnly=true,
        };
        var Descriptor=new RenderPassDescriptor{DepthStencilAttachment=&Depth};
        var Pass=Api.CommandEncoderBeginRenderPass(Encoder,&Descriptor);
        try{
            Api.RenderPassEncoderSetPipeline(Pass,this.ShadowPipeline);
            Api.RenderPassEncoderSetBindGroup(Pass,0,this.ShadowGroup,0,(uint*)null);
            Api.RenderPassEncoderSetVertexBuffer(Pass,0,this.SceneBuffer,0,(ulong)VertexCount*SceneStride);
            Api.RenderPassEncoderDraw(Pass,(uint)VertexCount,1,0,0);
            Api.RenderPassEncoderEnd(Pass);
        }finally{Api.RenderPassEncoderRelease(Pass);}
    }
    private void UploadScene(WebGpuCanvasContext Context){
        if(ReferenceEquals(this.SceneVertices,this.UploadedVertices)){return;}
        var Api=Context.Api;
        if(this.SceneBuffer!=null){Api.BufferRelease(this.SceneBuffer);this.SceneBuffer=null;}
        if(this.SceneVertices is{Length:>0}Vertices){
            var Size=(ulong)Vertices.Length*sizeof(float);
            var Descriptor=new BufferDescriptor{Size=Size,Usage=BufferUsage.Vertex|BufferUsage.CopyDst};
            this.SceneBuffer=Api.DeviceCreateBuffer(Context.Device,&Descriptor);
            if(this.SceneBuffer==null){throw new InvalidOperationException("シーンの頂点バッファーを作成できません。");}
            fixed(float*Data=Vertices){Api.QueueWriteBuffer(Context.Queue,this.SceneBuffer,0,Data,(nuint)Size);}
        }
        this.UploadedVertices=this.SceneVertices;
    }
    protected override void RenderOverride(WebGpuCanvasContext Context){
        var Width=(uint)Context.PixelWidth;
        var Height=(uint)Context.PixelHeight;
        if(Width==0||Height==0){return;}
        var Api=Context.Api;
        this.UploadScene(Context);
        if(this.DepthWidth!=Width||this.DepthHeight!=Height){
            this.ReleaseFrameTargets(Api);
            var Specification=new TextureDescriptor{
                Dimension=TextureDimension.Dimension2D,Format=TextureFormat.Depth24Plus,
                Size=new Extent3D(Width,Height,1),MipLevelCount=1,SampleCount=1,Usage=TextureUsage.RenderAttachment,
            };
            this.Depth=Api.DeviceCreateTexture(Context.Device,&Specification);
            if(this.Depth==null){throw new InvalidOperationException("WebGPU の深度テクスチャを作成できません。");}
            this.DepthView=Api.TextureCreateView(this.Depth,null);
            if(this.DepthView==null){throw new InvalidOperationException("WebGPU の深度ビューを作成できません。");}
            Specification.Format=TextureFormat.Rgba16float;
            Specification.Usage=TextureUsage.RenderAttachment|TextureUsage.TextureBinding;
            this.EncodedScene=Api.DeviceCreateTexture(Context.Device,&Specification);
            if(this.EncodedScene==null){throw new InvalidOperationException("WebGPU の対数カラーテクスチャを作成できません。");}
            this.EncodedSceneView=Api.TextureCreateView(this.EncodedScene,null);
            if(this.EncodedSceneView==null){throw new InvalidOperationException("WebGPU の対数カラービューを作成できません。");}
            var Layout=Api.RenderPipelineGetBindGroupLayout(this.DisplayPipeline,0);
            try{
                var Entries=stackalloc BindGroupEntry[]{
                    new(){Binding=0,Buffer=this.Uniforms,Size=UniformSize},
                    new(){Binding=1,TextureView=this.EncodedSceneView},
                };
                var GroupSpec=new BindGroupDescriptor{Layout=Layout,Entries=Entries,EntryCount=2};
                this.DisplayGroup=Api.DeviceCreateBindGroup(Context.Device,&GroupSpec);
            }finally{Api.BindGroupLayoutRelease(Layout);}
            if(this.DisplayGroup==null){throw new InvalidOperationException("WebGPU の表示用バインドグループを作成できません。");}
            (this.DepthWidth,this.DepthHeight)=(Width,Height);
        }
        var Now=this.Clock.Elapsed.TotalSeconds;
        var Move=CameraFlight.Step(this.Held,this.Yaw,(float)(Now-this.PreviousFrame),3.2f);
        this.Position+=Move;
        this.PreviousFrame=Now;
        var Lighting=this.PreviewLighting??this.SceneLighting;
        var Projection=Lighting?.ShadowProjection()??Matrix4x4.Identity;
        var HasShadow=Lighting?.ShadowBiasMeters is not null;
        float Bias;
        if(HasShadow){
            Bias=Lighting!.ShadowBiasMeters!.Value/(2.1f*Lighting.Radius);
        }else{
            Bias=0;
        }
        // System.Numerics の行ベクトル行列を WGSL の列順にそのまま渡す。
        var Preview=this.ActivePreview;
        var Drag=Preview.Transform;
        var Sun=Lighting?.SunRadiance??new Vector3(.64f);
        if(Lighting is{ExplicitSun:true,TowardLight.Y:<0}){Sun=Vector3.Zero;}
        var WorldOrigin=Lighting?.SceneOrigin;
        float 選んだ値;
        if(WorldOrigin is{}Origin&&Origin.U.TryToSingle(out var U)){
            選んだ値=U;
        }else{
            選んだ値=0;
        }
        var Altitude=選んだ値+this.Position.Y;
        var FogSettings=new Vector4(0,0,0,Altitude*.001f);
        var FogColor=Vector4.Zero;
        if(Lighting?.HeightFog is{DensityPerMeter:>0,MaxOpacity:>0}Fog){
            var Density=MathF.Min(float.MaxValue,Fog.RayOriginTerms(Altitude));
            FogSettings=new(Density,Fog.HeightFalloffPerMeter,Fog.MaxOpacity,Altitude*.001f);
            FogColor=new(Fog.InscatteringLuminance*Lighting.Exposure+
                Lighting.SkyRadiance*Fog.SkyAtmosphereContributionScale,0);
        }
        var CloudLayer=Vector4.Zero;
        var CloudTrace=Vector4.Zero;
        var CloudOrigin=Vector4.Zero;
        var CloudAlbedo=Vector4.Zero;
        if(Lighting?.Clouds is{}Cloud&&WorldOrigin is{}Root){
            float R;
            if(Root.R.TryToSingle(out var WorldR)){
                R=WorldR;
            }else{
                R=0;
            }
            float F;
            if(Root.F.TryToSingle(out var WorldF)){
                F=WorldF;
            }else{
                F=0;
            }
            var Horizontal=new Vector2(R+this.Position.X,F+this.Position.Z)*.001f-Lighting.CloudWind*(float)Now;
            CloudLayer=new(Cloud.LayerBottomAltitudeKm,Cloud.LayerHeightKm,Cloud.DensityPerMeter,Cloud.Coverage);
            CloudTrace=new(Cloud.TracingStartMaxDistanceKm,Cloud.TracingMaxDistanceKm,Cloud.LayoutScaleKm,Cloud.StopTracingTransmittanceThreshold);
            CloudOrigin=new(Horizontal,Cloud.PhaseG,Cloud.MultiScatteringContribution);
            CloudAlbedo=new(Cloud.Albedo,Cloud.SkyLightBottomOcclusion);
        }
        float 前の値=(float)Width/Height;
        float 選んだ値2;
        if(this.Animate){
            選んだ値2=(float)Now*.55f;
        }else{
            選んだ値2=.42f;
        }
        float 選んだ値3;
        if(HasShadow){
            選んだ値3=1;
        }else{
            選んだ値3=0;
        }
        float 選んだ値4;
        if(Lighting is{ExplicitSun:true,AtmosphereRadiance:not null}){
            選んだ値4=1;
        }else{
            選んだ値4=0;
        }
        float 映画風のトーンの値=0;
        if(Lighting?.UseUnrealFilmic==true){
            映画風のトーンの値=1;
        }
        var Camera=stackalloc Vector4[]{
            new(this.Yaw,this.Pitch,前の値,選んだ値2),new(this.Position,this.SelectedNode),
            new(Projection.M11,Projection.M12,Projection.M13,Projection.M14),
            new(Projection.M21,Projection.M22,Projection.M23,Projection.M24),
            new(Projection.M31,Projection.M32,Projection.M33,Projection.M34),
            new(Projection.M41,Projection.M42,Projection.M43,Projection.M44),
            new(Sun,Bias),new(Lighting?.SkyRadiance??new Vector3(.36f),選んだ値3),
            new(Lighting?.AtmosphereRadiance??Vector3.Zero,映画風のトーンの値),
            new(Drag.M11,Drag.M12,Drag.M13,Drag.M14),new(Drag.M21,Drag.M22,Drag.M23,Drag.M24),
            new(Drag.M31,Drag.M32,Drag.M33,Drag.M34),new(Drag.M41,Drag.M42,Drag.M43,Drag.M44),
            new(Preview.First,Preview.End,0,0),
            new(Lighting?.TowardLight??Vector3.Normalize(new Vector3(.3f,.8f,-.5f)),選んだ値4),
            FogSettings,FogColor,
            CloudLayer,CloudTrace,CloudOrigin,CloudAlbedo,
        };
        Api.QueueWriteBuffer(Context.Queue,this.Uniforms,0,Camera,UniformSize);
        var Encoder=Api.DeviceCreateCommandEncoder(Context.Device,null);
        try{
            var UpdateShadow=(this.ShadowDirty||this.RenderedShadowPreview!=Preview)&&HasShadow&&this.SceneBuffer!=null;
            if(UpdateShadow){this.RenderShadow(Api,Encoder,this.SceneVertices!.Length/ScenePreviewGeometry.VertexStride);}
            var Color=new RenderPassColorAttachment{
                View=this.EncodedSceneView,DepthSlice=uint.MaxValue,LoadOp=LoadOp.Clear,StoreOp=StoreOp.Store,
                ClearValue=new Color(.10,.18,.24,0),
            };
            var DepthAttachment=new RenderPassDepthStencilAttachment{
                View=this.DepthView,DepthClearValue=1,DepthLoadOp=LoadOp.Clear,DepthStoreOp=StoreOp.Discard,StencilReadOnly=true,
            };
            var Descriptor=new RenderPassDescriptor{ColorAttachmentCount=1,ColorAttachments=&Color,DepthStencilAttachment=&DepthAttachment};
            var Pass=Api.CommandEncoderBeginRenderPass(Encoder,&Descriptor);
            try{
                if(this.SceneVertices==null){
                    Api.RenderPassEncoderSetPipeline(Pass,this.Pipeline);
                    Api.RenderPassEncoderSetBindGroup(Pass,0,this.Group,0,(uint*)null);
                    Api.RenderPassEncoderDraw(Pass,36,1,0,0);
                    Api.RenderPassEncoderDraw(Pass,6,1,36,0);
                }else if(this.SceneBuffer!=null){
                    Api.RenderPassEncoderSetPipeline(Pass,this.ScenePipeline);
                    Api.RenderPassEncoderSetBindGroup(Pass,0,this.SceneGroup,0,(uint*)null);
                    Api.RenderPassEncoderSetBindGroup(Pass,1,this.ShadowSamplingGroup,0,(uint*)null);
                    Api.RenderPassEncoderSetVertexBuffer(Pass,0,this.SceneBuffer,0,(ulong)this.SceneVertices.Length*sizeof(float));
                    Api.RenderPassEncoderDraw(Pass,(uint)this.SceneVertices.Length/(SceneStride/sizeof(float)),1,0,0);
                }
                if(Lighting?.AtmosphereRadiance is not null){
                    Api.RenderPassEncoderSetPipeline(Pass,this.SkyPipeline);
                    Api.RenderPassEncoderSetBindGroup(Pass,0,this.SkyGroup,0,(uint*)null);
                    Api.RenderPassEncoderDraw(Pass,3,1,0,0);
                }
                Api.RenderPassEncoderEnd(Pass);
            }finally{Api.RenderPassEncoderRelease(Pass);}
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
            try{
                Api.QueueSubmit(Context.Queue,1,&Commands);
                if(Preview.InputTick!=0&&Preview.InputTick!=this.LastTracedGizmoInput){
                    this.LastTracedGizmoInput=Preview.InputTick;
                    GizmoTiming.Log.Mark("gpu-submit",Preview.InputTick);
                }
                if(UpdateShadow){this.RenderedShadowPreview=Preview;}
                this.ShadowDirty=false;
            }finally{Api.CommandBufferRelease(Commands);}
        }finally{Api.CommandEncoderRelease(Encoder);}
        if(this.Animate||(this.Held&~FlightKeys.Fast)!=FlightKeys.None){this.Invalidate();}
        if(Move!=Vector3.Zero){this.ViewChanged?.Invoke();}
    }
    private void ReleaseFrameTargets(WebGPU Api){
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
        if(this.Group!=null){Api.BindGroupRelease(this.Group);this.Group=null;}
        if(this.SceneGroup!=null){Api.BindGroupRelease(this.SceneGroup);this.SceneGroup=null;}
        if(this.SkyGroup!=null){Api.BindGroupRelease(this.SkyGroup);this.SkyGroup=null;}
        if(this.ShadowGroup!=null){Api.BindGroupRelease(this.ShadowGroup);this.ShadowGroup=null;}
        if(this.ShadowSamplingGroup!=null){Api.BindGroupRelease(this.ShadowSamplingGroup);this.ShadowSamplingGroup=null;}
        if(this.ShadowView!=null){Api.TextureViewRelease(this.ShadowView);this.ShadowView=null;}
        if(this.ShadowTexture!=null){Api.TextureRelease(this.ShadowTexture);this.ShadowTexture=null;}
        if(this.ShadowSampler!=null){Api.SamplerRelease(this.ShadowSampler);this.ShadowSampler=null;}
        if(this.ShadowPipeline!=null){Api.RenderPipelineRelease(this.ShadowPipeline);this.ShadowPipeline=null;}
        if(this.SceneBuffer!=null){Api.BufferRelease(this.SceneBuffer);this.SceneBuffer=null;}
        this.UploadedVertices=null;
        if(this.ScenePipeline!=null){Api.RenderPipelineRelease(this.ScenePipeline);this.ScenePipeline=null;}
        if(this.SkyPipeline!=null){Api.RenderPipelineRelease(this.SkyPipeline);this.SkyPipeline=null;}
        if(this.DisplayPipeline!=null){Api.RenderPipelineRelease(this.DisplayPipeline);this.DisplayPipeline=null;}
        if(this.Uniforms!=null){Api.BufferRelease(this.Uniforms);this.Uniforms=null;}
        if(this.Pipeline!=null){Api.RenderPipelineRelease(this.Pipeline);this.Pipeline=null;}
    }
}
