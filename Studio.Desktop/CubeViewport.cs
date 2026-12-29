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

namespace AIGameEngine.Studio;

internal sealed unsafe partial class CubeViewport:WebGpuCanvasElement{
    private const string SceneShader="""
        struct Camera {
            angles: vec4f, position: vec4f, lightProjection: mat4x4f,
            sun: vec4f, sky: vec4f, atmosphere: vec4f, toward: vec4f,
            // chosen は光を出す物の番号の範囲と、ドラッグで動かす物の番号の範囲。
            chosen: vec4f, cueAxis: vec4f, cueSide: vec4f, cueCenter: vec4f, moved: mat4x4f,
            // outline は中心、線の半分の太さ、探す画素数。flow は流れ、模様の数、画素の倍率、面の光の強さ。
            outline: vec4f, flow: vec4f, shade: vec4f, arc: array<vec4f,16>, exposure: vec4f,
        }
        @group(0) @binding(0) var<uniform> camera: Camera;
        @group(0) @binding(1) var encodedScene: texture_2d<f32>;
        @group(1) @binding(0) var shadowMap: texture_depth_2d;
        @group(1) @binding(1) var shadowSampler: sampler_comparison;
        struct Vertex { @builtin(position) position: vec4f, @location(0) color: vec3f, @location(1) distance: f32,
            @location(2) world: vec3f, @location(3) @interpolate(flat) isGround: u32,
            @location(4) @interpolate(flat) grid: vec3f, @location(5) mainColor: vec3f, @location(6) subColor: vec3f,
            @location(7) @interpolate(flat) selected: u32, @location(8) normal: vec3f, @location(9) near: vec3f }
        const points = array<vec3f,8>(
            vec3f(-1,-1,-1), vec3f(1,-1,-1), vec3f(1,1,-1), vec3f(-1,1,-1),
            vec3f(-1,-1,1), vec3f(1,-1,1), vec3f(1,1,1), vec3f(-1,1,1));
        const faces = array<u32,36>(
            0,3,2,0,2,1, 4,5,6,4,6,7, 0,4,7,0,7,3,
            1,2,6,1,6,5, 0,1,5,0,5,4, 3,7,6,3,6,2);
        const colors = array<vec3f,6>(
            vec3f(.08,.55,.42), vec3f(.13,.41,.65), vec3f(.68,.25,.12),
            vec3f(.58,.37,.12), vec3f(.14,.28,.40), vec3f(.23,.78,.58));
        const floor = array<vec2f,6>(vec2f(-50,-50),vec2f(50,-50),vec2f(50,50),vec2f(-50,-50),vec2f(50,50),vec2f(-50,50));
        @vertex fn vs(@builtin(vertex_index) i:u32) -> Vertex {
            var world: vec3f;
            var color = vec3f(.12,.17,.21);
            if (i<36u) {
                let point=points[faces[i]];
                let c=cos(camera.angles.w); let s=sin(camera.angles.w);
                world=vec3f(point.x*c+point.z*s,point.y+1,point.z*c-point.x*s);
                color=colors[i/6u];
            } else {
                let tile=floor[i-36u]; world=vec3f(tile.x,0,tile.y);
            }
            return project(world,color,u32(i>=36u));
        }
        @vertex fn scene(@location(0) world:vec3f,@location(1) color:vec3f,@location(2) node:f32,
            @location(3) grid:vec3f,@location(4) mainColor:vec3f,@location(5) subColor:vec3f,@location(6) normal:vec3f) -> Vertex {
            var result=project(place(world,node),color,0u);
            result.grid=grid;
            result.mainColor=mainColor;
            result.subColor=subColor;
            result.selected=u32(node>=camera.chosen.x-.25 && node<=camera.chosen.y+.25);
            result.normal=normal;
            if(dragged(node)){
                // 面の向きは、拡縮で傾きが変わる分を補って回す。
                let m=mat3x3f(camera.moved[0].xyz,camera.moved[1].xyz,camera.moved[2].xyz);
                result.normal=mat3x3f(cross(m[1],m[2]),cross(m[2],m[0]),cross(m[0],m[1]))*normal*sign(determinant(m));
            }
            return result;
        }
        fn dragged(node:f32) -> bool { return node>=camera.chosen.z-.25 && node<=camera.chosen.w+.25; }
        fn place(world:vec3f,node:f32) -> vec3f {
            if(dragged(node)){return (camera.moved*vec4f(world,1)).xyz;}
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
            let fovScale=select(2.0,camera.position.w,camera.position.w>0.0);
            return Vertex(vec4f(fovScale*x/camera.angles.z,fovScale*y,distance-.08,distance),color,distance,world,isGround,
                vec3f(0),vec3f(0),vec3f(0),0u,vec3f(0),p);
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
            let uv=v.world*scale;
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
            let direct=max(0,dot(v.normal/max(length(v.normal),1e-6),camera.toward.xyz));
            var color=albedo*(camera.sky.xyz+camera.sun.xyz*direct*visibility);
            var pixel=encodePixel(color,v.distance);
            // 選択の光は露出の計測に混ぜない。強さだけを A に書き、露出を合わせた後の線形の光に足す。
            if(v.selected!=0u){pixel.color.a=2+passing(v.near);}
            return pixel;
        }
        fn logDepth(distance:f32) -> f32 { return min(1,log2(1+max(0,distance))/log2(10001.0)); }
        fn encodePixel(color:vec3f,distance:f32) -> Pixel {
            return Pixel(vec4f(log2(vec3f(1)+color),1),logDepth(distance));
        }
        struct SkyVertex { @builtin(position) position:vec4f, @location(0) screen:vec2f }
        @vertex fn sky_vs(@builtin(vertex_index) i:u32) -> SkyVertex {
            let screen=vec2f(f32((i<<1u)&2u),f32(i&2u))*2-1;
            return SkyVertex(vec4f(screen,1,1),screen);
        }
        @fragment fn sky_fs(v:SkyVertex) -> @location(0) vec4f {
            let ray=v.screen*vec2f(camera.angles.z*.5,.5);
            let falloff=1/(1+dot(ray,ray));
            return vec4f(log2(vec3f(1)+camera.atmosphere.xyz*falloff),0);
        }
        @fragment fn display_fs(@builtin(position) position:vec4f) -> @location(0) vec4f {
            let encoded=textureLoad(encodedScene,vec2i(position.xy),0);
            return vec4f(overlay(displayed(encoded,position.xy),vec2i(position.xy)),1);
        }
        // 線形の光を画面の色にする。明るさがそろうように、ゲーム用の scene.wgsl の display と同じ式を使う。
        fn displayed(encoded:vec4f,position:vec2f) -> vec3f {
            // シーンを開いていないときの見本の箱は、画面の色で描いてある。
            if(camera.atmosphere.w<.5){return encoded.rgb;}
            // ゲームの描画結果は、画面の色になっている。選んだ物の光だけを、線形の光に戻して足す。
            if(camera.atmosphere.w>2.5){
                let shown=pictured(position);
                if(encoded.a<1.5){return shown;}
                return clamp(linearToSrgb(mix(srgbToLinear(shown),vec3f(.36,.13,1.0),.34)+(encoded.a-2)*vec3f(.62,.56,.42)),vec3f(0),vec3f(1));
            }
            // 中間色の A は、0 が背景、1 が物、2 以上が選んだ物で、2 を超えた分が選択の光の強さ。
            var c=exposed(encoded.rgb);
            if(encoded.a>1.5){c=mix(c,vec3f(.36,.13,1.0),.34)+(encoded.a-2)*vec3f(.62,.56,.42);}
            if(encoded.a<.5 && camera.toward.w>.5){return linearToSrgb(log2(1+c));}
            if(encoded.a>.5 && camera.atmosphere.w>1.5){return linearToSrgb(unrealFilmic(c));}
            return pow(c/(1+c),vec3f(1/2.2));
        }
        fn linearToSrgb(linear:vec3f) -> vec3f {
            return select(1.055*pow(linear,vec3f(1/2.4))-.055,12.92*linear,linear<=vec3f(.0031308));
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
            return camera.lightProjection*vec4f(place(world,node),1);
        }
        @fragment fn shadow_fs(@builtin(position) position:vec4f) -> @builtin(frag_depth) f32 {
            return shadowDepth(position.z);
        }
        """;

    private const string Shader=SceneShader+"\n"+MarkShader+"\n"+ExposureShader+"\n"+PictureShader;

    private readonly Stopwatch Clock=Stopwatch.StartNew();
    private RenderPipeline* Pipeline;
    private RenderPipeline* ScenePipeline;
    private RenderPipeline* SkyPipeline;
    private RenderPipeline* DisplayPipeline;
    private RenderPipeline* ShadowPipeline;
    private GpuBuffer* Uniforms;
    private GpuBuffer* SceneBuffer;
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
    private const uint UniformSize=38*16;
    private const uint SceneStride=ScenePreviewGeometry.VertexStride*sizeof(float);
    private ScenePreviewGeometry? SceneLighting;
    private float[]? SceneVertices,UploadedVertices;
    private int SelectedNode=-1;
    private Texture* Depth;
    private TextureView* DepthView;
    private uint DepthWidth,DepthHeight;
    private Point? Pointer;
    private bool Panning;
    /// <summary>つかんだ場所の奥行き。平行移動で、その場所がポインターに付いてくるようにする。</summary>
    private float PanDepth;
    private float Yaw,Pitch=.18f;
    private Vector3 Position=new(0,2.2f,-6);
    private FlightKeys Held;
    private double PreviousFrame;
    internal bool Animate{get;init;}=true;
    internal ContentControl InputHost{get;}
    internal event Action? ViewChanged;
    internal (Vector3 Position,Quaternion Rotation) ViewPose=>(this.Position,Quaternion.CreateFromYawPitchRoll(this.Yaw,this.Pitch,0));

    internal void ShowScene(float[]? Vertices,Vector3 Center,float Radius,bool Frame,ScenePreviewGeometry? Lighting=null){
        this.SceneVertices=Vertices;
        this.SceneLighting=Lighting;
        this.Moved=null;
        this.DraggedLight=null;
        this.ShadowDirty=true;
        if(Frame&&Vertices is {Length:>0}){
            this.Yaw=0;
            this.Pitch=.53f;
            this.Position=Center+new Vector3(0,Radius*1.25f,-Radius*2.12f);
        }
        this.Invalidate();
        this.ViewChanged?.Invoke();
    }
    internal void HighlightNode(int Index){
        if(Index!=this.SelectedNode){
            this.ChosenAt=UiMotion.Now;
            this.RestartCue();
        }
        this.SelectedNode=Index;
        this.Invalidate();
    }
    private float TimelineFovScale;
    private float TimelineSunScale=1f;
    private float ActiveFovScale=>this.TimelineFovScale>0f?this.TimelineFovScale:2f;

    internal void ApplyTimelinePreview(float? FovDegrees,float? SunScale){
        if(FovDegrees is { } Fov){
            var Clamped=Math.Clamp(Fov,15f,120f);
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
        var HalfFov=this.ActiveFovScale*.5f;
        var Height=(float)Math.Max(1,this.ActualHeight)*HalfFov;
        return (this.Position,Vector3.Normalize(Forward+
            Right*((float)(Point.X-this.ActualWidth*.5)/Height)+Up*((float)(this.ActualHeight*.5-Point.Y)/Height)));
    }

    internal Point? ProjectStagePoint(double R,double U,double F){
        if(this.ActualWidth<=0||this.ActualHeight<=0){return null;}
        var (Right,Up,Forward)=this.ViewAxes();
        var Offset=new Vector3((float)(R-this.Position.X),(float)(U-this.Position.Y),(float)(F-this.Position.Z));
        var Depth=Vector3.Dot(Offset,Forward);
        if(!float.IsFinite(Depth)||Depth<.08f){return null;}
        var HalfFov=this.ActiveFovScale*.5;
        var X=this.ActualWidth*.5+Vector3.Dot(Offset,Right)/Depth*this.ActualHeight*HalfFov;
        var Y=this.ActualHeight*.5-Vector3.Dot(Offset,Up)/Depth*this.ActualHeight*HalfFov;
        return X>=0&&X<=this.ActualWidth&&Y>=0&&Y<=this.ActualHeight?new Point(X,Y):null;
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
            if((Middle||Point.Properties.IsRightButtonPressed)&&this.InputHost.CapturePointer(Args.Pointer)){
                this.Panning=Middle;
                if(Middle){this.BeginPan(Point.Position);}
                this.Pointer=Point.Position;
                Args.Handled=true;
            }
        };
        this.InputHost.PointerMoved+=(_,Args)=>{
            if(this.Pointer is not Point From){return;}
            var To=Args.GetCurrentPoint(this).Position;
            var X=(float)(To.X-From.X);
            var Y=(float)(To.Y-From.Y);
            if(this.Panning){this.Pan(X,Y);}else{this.Orbit(X*.006f,Y*.006f);}
            this.Pointer=To;
        };
        this.InputHost.PointerWheelChanged+=(_,Args)=>{
            var Point=Args.GetCurrentPoint(this);
            if(Point.Properties.MouseWheelDelta==0){return;}
            this.Approach(Point.Position,Point.Properties.MouseWheelDelta/120f);
            Args.Handled=true;
        };
        this.InputHost.PointerCaptureLost+=(_,_)=>this.Pointer=null;
        this.InputHost.PointerReleased+=(_,Args)=>{
            if(this.Pointer!=null){this.InputHost.ReleasePointerCapture(Args.Pointer);}
        };
        this.InputHost.KeyDown+=(_,Args)=>{
            var Movement=MovementKey(Args.Key);
            if(Movement!=FlightKeys.None){
                if(!OperatingSystem.IsBrowser()){this.SetFlightKey(Movement,true);}
                Args.Handled=true;return;
            }
            switch(Args.Key){
                case VirtualKey.Left: this.Orbit(-.12f,0);break;
                case VirtualKey.Right: this.Orbit(.12f,0);break;
                case VirtualKey.Up: this.Orbit(0,-.12f);break;
                case VirtualKey.Down: this.Orbit(0,.12f);break;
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

    /// <summary>ポインターの下にある物の奥行き。何もなければ、シーンの中心の奥行きを使う。</summary>
    private float DepthAt(Point At){
        var Forward=this.ViewAxes().Forward;
        var (Origin,Direction)=this.PointerRay(At);
        var Target=this.SceneLighting?.PickPosition(Origin,Direction)??this.SceneLighting?.Center??Vector3.Zero;
        var Depth=Vector3.Dot(Target-this.Position,Forward);
        if(!float.IsFinite(Depth)){return 1;}
        return MathF.Max(Depth,1);
    }
    internal void BeginPan(Point At)=>this.PanDepth=this.DepthAt(At);
    /// <summary>視点を画面と平行に動かす。向きは変えない。</summary>
    internal void Pan(float X,float Y){
        var (Right,Up,_)=this.ViewAxes();
        this.MoveView((Up*Y-Right*X)*(this.PanDepth/(float)Math.Max(1,this.ActualHeight)));
    }
    /// <summary>ポインターの指す方向へ、奥行きに比例して近づく。負の値では離れる。</summary>
    internal void Approach(Point At,float Steps)=>
        this.MoveView(this.PointerRay(At).Direction*(this.DepthAt(At)*(1-MathF.Pow(.88f,Steps))));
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
                new(){Format=VertexFormat.Float32x3,Offset=64,ShaderLocation=6}
            };
            var VertexLayout=new VertexBufferLayout{ArrayStride=SceneStride,StepMode=VertexStepMode.Vertex,Attributes=Attributes,AttributeCount=7};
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
            if(this.Pipeline==null||this.ScenePipeline==null||this.SkyPipeline==null||this.DisplayPipeline==null){throw new InvalidOperationException("WebGPU パイプラインを作成できません。");}
            fixed(byte* CameraName="aige-camera\0"u8){
                var BufferSpec=new BufferDescriptor{Label=CameraName,Size=UniformSize,Usage=BufferUsage.Uniform|BufferUsage.CopyDst};
                this.Uniforms=Api.DeviceCreateBuffer(Context.Device,&BufferSpec);
            }
            this.Group=this.CreateGroup(Context,this.Pipeline);
            this.SceneGroup=this.CreateGroup(Context,this.ScenePipeline);
            this.SkyGroup=this.CreateGroup(Context,this.SkyPipeline);
            if(this.Uniforms==null||this.Group==null||this.SceneGroup==null||this.SkyGroup==null){throw new InvalidOperationException("WebGPU の定数バッファーを作成できません。");}
            this.InitShadow(Context,Module,&VertexLayout);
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

    private void InitShadow(WebGpuCanvasContext Context,ShaderModule* Module,VertexBufferLayout* VertexLayout){
        var Api=Context.Api;
        var PositionAttributes=stackalloc VertexAttribute[]{VertexLayout->Attributes[0],VertexLayout->Attributes[2]};
        var PositionLayout=*VertexLayout;
        PositionLayout.AttributeCount=2;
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

    private void RenderShadow(WebGPU Api,CommandEncoder* Encoder,int VertexCount){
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
        if(this.SceneVertices is {Length:>0} Vertices){
            var Size=(ulong)Vertices.Length*sizeof(float);
            var Descriptor=new BufferDescriptor{Size=Size,Usage=BufferUsage.Vertex|BufferUsage.CopyDst};
            this.SceneBuffer=Api.DeviceCreateBuffer(Context.Device,&Descriptor);
            if(this.SceneBuffer==null){throw new InvalidOperationException("シーンの頂点バッファーを作成できません。");}
            fixed(float* Data=Vertices){Api.QueueWriteBuffer(Context.Queue,this.SceneBuffer,0,Data,(nuint)Size);}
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
                Size=new Extent3D(Width,Height,1),MipLevelCount=1,SampleCount=1,
                Usage=TextureUsage.RenderAttachment|TextureUsage.TextureBinding,
            };
            this.Depth=Api.DeviceCreateTexture(Context.Device,&Specification);
            if(this.Depth==null){throw new InvalidOperationException("WebGPU の深度テクスチャを作成できません。");}
            this.DepthView=Api.TextureCreateView(this.Depth,null);
            if(this.DepthView==null){throw new InvalidOperationException("WebGPU の深度ビューを作成できません。");}
            Specification.Format=TextureFormat.Rgba16float;
            this.EncodedScene=Api.DeviceCreateTexture(Context.Device,&Specification);
            if(this.EncodedScene==null){throw new InvalidOperationException("WebGPU の対数カラーテクスチャを作成できません。");}
            this.EncodedSceneView=Api.TextureCreateView(this.EncodedScene,null);
            if(this.EncodedSceneView==null){throw new InvalidOperationException("WebGPU の対数カラービューを作成できません。");}
            this.CreateMarkTargets(Context,Width,Height);
            this.MeterGroup=this.ExposureGroup(Context,this.MeterPipeline,true,true,true,false);
            (this.DepthWidth,this.DepthHeight)=(Width,Height);
        }
        var Now=this.Clock.Elapsed.TotalSeconds;
        var Move=CameraFlight.Step(this.Held,this.Yaw,(float)(Now-this.PreviousFrame),3.2f);
        this.Position+=Move;
        this.PreviousFrame=Now;
        var Live=this.Moment;
        this.Drawing?.Invoke(Live,(int)Width,(int)Height);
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
            }
        }
        if(this.Animate||(this.Held&~FlightKeys.Fast)!=FlightKeys.None){this.Invalidate();}
        if(Move!=Vector3.Zero){this.ViewChanged?.Invoke();}
    }

    private void DrawFrame(WebGpuCanvasContext Context,uint Width,uint Height,double Now){
        var Api=Context.Api;
        var Lighting=this.SceneLighting;
        var Toward=this.TowardLight;
        var SkyShade=Lighting?.SkyShade(Toward)??Vector3.One;
        var Projection=Lighting?.ShadowProjection(Toward)??Matrix4x4.Identity;
        var HasShadow=Lighting?.ShadowBiasMeters is not null;
        var Bias=HasShadow?Lighting!.ShadowBiasMeters!.Value/(2.1f*Lighting.Radius):0;
        var Moving=this.Moving;
        var Motion=UiMotion.Now;
        // 止めている間は、白い線をその場に残す。
        if(Moving){this.OutlineFlow=(float)(Motion%1);}
        var Turn=(Motion-this.CueFrom)/UiMotion.CueSeconds%1;
        this.Marks.Begin(this.Position,this.ViewAxes(),new(Width,Height),(float)(Height/Math.Max(1,this.ActualHeight)),Moving?Turn:null);
        this.DrawMarks?.Invoke(this.Marks);
        this.UploadMarks(Context);
        var Chosen=this.Outlined();
        var Dragged=this.Moved is not null&&this.ChosenSpan is { } Branch?new Vector2(this.SelectedNode,Branch.LastNode):new(-2,-1);
        var Moved=this.Moved??Matrix4x4.Identity;
        var Scale=this.Marks.Scale;
        var Landing=Moving?(float)(1-UiMotion.Ease((Motion-this.ChosenAt)/LandingSeconds)):0;
        var Half=(OutlineWidth+(LandingWidth-OutlineWidth)*Landing)*.5f*Scale;
        var Search=MathF.Ceiling(Half+1.5f*Scale+1);
        (Vector2 Low,Vector2 High,Vector2 Center,float Periods) Shape=default;
        var (CueAxis,CueSide,CueCenter,CueReach)=(Vector3.UnitX,Vector3.UnitY,Vector3.Zero,1f);
        if(Chosen.Count>0&&this.ChosenSpan is { } Span){
            Shape=this.MeasureOutline(Span);
            if(this.Marks.Cue is { } Cue){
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
        if(this.SceneVertices!=null){
            DisplayMode=this.ShowsPicture?3:Lighting?.UseUnrealFilmic==true?2:1;
            // 空のないシーンの背景も、ゲームの背景と同じ光にする。log2(1+光) で書く。
            Backdrop=new(.0732,.1289,.2456,0);
        }
        // System.Numerics の行ベクトル行列を WGSL の列順にそのまま渡す。
        var Camera=stackalloc Vector4[]{
            new(this.Yaw,this.Pitch,(float)Width/Height,this.Animate?(float)Now*.55f:.42f),new(this.Position,this.ActiveFovScale),
            new(Projection.M11,Projection.M12,Projection.M13,Projection.M14),
            new(Projection.M21,Projection.M22,Projection.M23,Projection.M24),
            new(Projection.M31,Projection.M32,Projection.M33,Projection.M34),
            new(Projection.M41,Projection.M42,Projection.M43,Projection.M44),
            new((Lighting?.SunRadiance??new Vector3(.64f))*this.TimelineSunScale,Bias),new((Lighting?.SkyRadiance??new Vector3(.36f))*SkyShade,HasShadow?1:0),
            new((Lighting?.AtmosphereRadiance??Vector3.Zero)*SkyShade,DisplayMode),
            new(Toward,Lighting?.AtmosphereRadiance==null?0:1),
            Chosen.Count>0?new(this.SelectedNode,Chosen.LastNode,Dragged.X,Dragged.Y):new(-2,-1,Dragged.X,Dragged.Y),
            new(CueAxis,this.Marks.CueMode=="Scale"?2:this.Marks.CueMode=="Rotation"?1:0),
            new(CueSide,this.Marks.Cue?.Part??0),new(CueCenter,CueReach),
            new(Moved.M11,Moved.M12,Moved.M13,Moved.M14),new(Moved.M21,Moved.M22,Moved.M23,Moved.M24),
            new(Moved.M31,Moved.M32,Moved.M33,Moved.M34),new(Moved.M41,Moved.M42,Moved.M43,Moved.M44),
            new(Shape.Center,Half,Search),new(this.OutlineFlow,Shape.Periods,Scale,this.Marks.Cue==null?0:1),
            // 動きを止める設定では、白い破線の代わりに 1 本の明るい線にする。
            new(UiMotion.Enabled?0:1,Landing,0,0),
            default,default,default,default,default,default,default,default,default,default,default,default,default,default,default,default,
            Lighting?.Metering is { } Metering?new(Metering,1):default,
        };
        fixed(float* Lengths=this.Arc){System.Buffer.MemoryCopy(Lengths,Camera+21,ArcParts*sizeof(float),ArcParts*sizeof(float));}
        Api.QueueWriteBuffer(Context.Queue,this.Uniforms,0,Camera,UniformSize);
        var Encoder=Api.DeviceCreateCommandEncoder(Context.Device,null);
        try{
            if(this.ShadowDirty&&HasShadow&&this.SceneBuffer!=null&&!this.ShowsPicture){
                this.RenderShadow(Api,Encoder,this.SceneVertices!.Length/ScenePreviewGeometry.VertexStride);
            }
            var Color=new RenderPassColorAttachment{
                View=this.EncodedSceneView,DepthSlice=uint.MaxValue,LoadOp=LoadOp.Clear,StoreOp=StoreOp.Store,
                ClearValue=Backdrop,
            };
            var DepthAttachment=new RenderPassDepthStencilAttachment{
                View=this.DepthView,DepthClearValue=1,DepthLoadOp=LoadOp.Clear,DepthStoreOp=StoreOp.Store,StencilReadOnly=true,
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
            if(Lighting?.Metering!=null&&!this.ShowsPicture){this.MeterExposure(Api,Encoder,Width,Height);}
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
