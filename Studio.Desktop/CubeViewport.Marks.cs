using System.Numerics;
using Silk.NET.WebGPU;
using Uno.WinUI.Graphics3DWebGpu;
using GpuBuffer=Silk.NET.WebGPU.Buffer;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 選択の光、輪郭、ギズモの描画。線形の光で重ね合わせてから、シーンと同じ対数の色で表示する。編集画面だけで使う。
/// </summary>
internal sealed unsafe partial class CubeViewport{
    private const string MarkShader="""
        @group(0) @binding(2) var sceneDepth: texture_depth_2d;
        @group(0) @binding(3) var chosenDepth: texture_depth_2d;
        @group(0) @binding(4) var reach: texture_2d<f32>;
        @group(0) @binding(5) var marks: texture_2d<f32>;

        // 面を通る光。移動は軸の向き、回転は軸のまわり、拡縮は中心からの距離。位置はカメラからの相対座標。
        fn passing(near:vec3f) -> f32 {
            let v=near-camera.cueCenter.xyz;
            let axis=camera.cueAxis.xyz;
            let side=camera.cueSide.xyz;
            let part=camera.cueSide.w;
            var d=0.0;
            if(camera.cueAxis.w<.5){d=dot(v,axis)/camera.cueCenter.w-mix(-1.4,1.4,part);}
            else if(camera.cueAxis.w<1.5){d=(fract(atan2(dot(v,cross(axis,side)),dot(v,side))/6.2831853-part+.5)-.5)*4;}
            else{d=length(v)/camera.cueCenter.w-part*1.1;}
            return camera.flow.w*(1-smoothstep(0,.4,abs(d)));
        }
        @fragment fn chosen_fs(v:Vertex) -> @builtin(frag_depth) f32 { return logDepth(v.distance); }

        fn chosen(at:vec2i) -> bool { return textureLoad(chosenDepth,at,0)<1; }
        // 横に見て、いちばん近い「選んだ物の中」と「外」までの画素数。
        @fragment fn reach_fs(@builtin(position) position:vec4f) -> @location(0) vec4f {
            let at=vec2i(position.xy);
            let right=i32(textureDimensions(chosenDepth).x);
            let limit=i32(camera.outline.w);
            var found=vec2f(1000);
            for(var step=-limit;step<=limit;step++){
                let x=at.x+step;
                if(x<0 || x>=right){continue;}
                let near=f32(step);
                if(chosen(vec2i(x,at.y))){if(abs(near)<abs(found.x)){found.x=near;}}
                else if(abs(near)<abs(found.y)){found.y=near;}
            }
            return vec4f(found,0,0);
        }
        @fragment fn outline_fs(@builtin(position) position:vec4f) -> @location(0) vec4f {
            let at=vec2i(position.xy);
            let inside=chosen(at);
            let bottom=i32(textureDimensions(chosenDepth).y);
            let limit=i32(camera.outline.w);
            var best=1e6;
            var edge=vec2i(0);
            for(var step=-limit;step<=limit;step++){
                let y=at.y+step;
                if(y<0 || y>=bottom){continue;}
                let across=textureLoad(reach,vec2i(at.x,y),0).xy;
                let x=select(across.x,across.y,inside);
                let away=x*x+f32(step*step);
                if(away<best){best=away;edge=vec2i(i32(x),step);}
            }
            let distance=sqrt(best)-.5;
            let line=clamp(camera.outline.z+.5-distance,0,1);
            let rim=clamp(camera.outline.z+1.5*camera.flow.z+.5-distance,0,1);
            if(rim<=0){return vec4f(0);}
            // 白い線は、輪郭に沿った長さで 14、すき間は 26。1 秒に 1 組ぶん流れる。
            let away=position.xy-camera.outline.xy;
            let turn=fract(atan2(away.y,away.x)/6.2831853)*64;
            let index=u32(min(turn,63));
            let begin=camera.arc[index/4u][index%4u];
            let next=(index+1u)%64u;
            let end=camera.arc[next/4u][next%4u]+select(0.0,1.0,next==0u);
            let phase=fract(mix(begin,end,fract(turn))*camera.flow.y-camera.flow.x)*40;
            let white=clamp(phase+.5,0,1)*clamp(14.5-phase,0,1);
            let violet=vec3f(.6548,.5447,1.0);
            var color=mix(violet,vec3f(1),max(white,max(camera.shade.x,camera.shade.y)));
            // 手前の物に隠れた輪郭は暗くする。
            var shown=at;
            if(!inside){shown=at+edge;}
            let hidden=textureLoad(sceneDepth,shown,0)<textureLoad(chosenDepth,shown,0)-2e-5;
            if(hidden){color*=.38;}
            let strength=line*mix(1,.2,camera.shade.y);
            let ink=rim*.75*(1-strength)*(1-camera.shade.y);
            return vec4f(color*strength+vec3f(.03,.027,.041)*ink,strength+ink);
        }

        struct Mark { @builtin(position) position:vec4f, @location(0) near:f32, @location(1) edge:vec4f, @location(2) color:vec4f }
        @vertex fn mark_vs(@location(0) at:vec3f,@location(1) edge:vec4f,@location(2) color:vec4f) -> Mark {
            return Mark(vec4f(at.xy,0,1),at.z,edge,color);
        }
        @fragment fn mark_fs(v:Mark) -> @location(0) vec4f {
            let side=clamp(v.edge.y+.5-abs(v.edge.x),0,1);
            let ends=clamp(v.edge.z+.5,0,1)*clamp(v.edge.w+.5,0,1);
            var light=v.color.rgb;
            if(v.near>0){
                let behind=logDepth(1/v.near)-textureLoad(sceneDepth,vec2i(v.position.xy),0);
                light*=mix(1,.42,smoothstep(2e-5,4e-4,behind));
            }
            let alpha=v.color.a*side*ends;
            return vec4f(light*alpha,alpha);
        }
        struct GizmoVertex { @builtin(position) position:vec4f, @location(0) distance:f32, @location(1) normal:vec3f, @location(2) color:vec4f, @location(3) world:vec3f }
        struct GizmoPixel { @location(0) color:vec4f, @builtin(frag_depth) depth:f32 }
        @vertex fn gizmo_vs(@location(0) world:vec3f,@location(1) normal:vec3f,@location(2) color:vec4f) -> GizmoVertex {
            let p=project(world,color.rgb,0u);
            return GizmoVertex(vec4f(p.position.xy,logDepth(p.distance)*p.position.w,p.position.w),p.distance,normal,color,world);
        }
        @fragment fn gizmo_fs(v:GizmoVertex,@builtin(front_facing) front:bool) -> GizmoPixel {
            let depth=logDepth(v.distance);
            var n=normalize(v.normal);
            if(!front){n=-n;}
            // カメラ空間の右・上・手前を基準に、立体感の出る 2 灯＋ハイライトを当てる。
            let c=cos(camera.angles.x); let s=sin(camera.angles.x);
            let tilt=cos(camera.angles.y); let tip=sin(camera.angles.y);
            let viewRight=vec3f(c,0,-s);
            let viewUp=vec3f(s*tip,tilt,c*tip);
            let viewForward=vec3f(s*tilt,-tip,c*tilt);
            var viewDir=normalize(camera.position.xyz-v.world);
            if(camera.lens.y>0){viewDir=-viewForward;}
            let keyDir=normalize(viewRight*.55+viewUp*.75-viewForward*.65);
            let fillDir=normalize(-viewRight*.6-viewUp*.2-viewForward*.4);
            let ndl=max(0.0,dot(n,keyDir));
            let fill=max(0.0,dot(n,fillDir));
            let halfVec=normalize(keyDir+viewDir);
            let spec=pow(max(0.0,dot(n,halfVec)),28.0);
            let rim=pow(1.0-max(0.0,dot(n,viewDir)),3.0);
            var light=v.color.rgb*(0.48+0.62*ndl+0.18*fill);
            if(v.color.a>=0.999){
                light+=vec3f(0.45*spec+0.14*rim);
            }
            let behind=depth-textureLoad(sceneDepth,vec2i(v.position.xy),0);
            light*=mix(1.0,0.46,smoothstep(2e-5,4e-4,behind));
            let alpha=v.color.a;
            return GizmoPixel(vec4f(light*alpha,alpha),depth);
        }
        // 画面の色を対数の色とみなして光に戻し、印を重ねて、また対数の色へ直す。
        // シーンの表示変換の後に行うので、印の色は露出やトーンマッピングで変わらない。
        fn overlay(shown:vec3f,at:vec2i) -> vec3f {
            let mark=textureLoad(marks,at,0);
            return log2(vec3f(1)+(exp2(shown)-1)*(1-mark.a)+mark.rgb);
        }
        """;

    /// <summary>輪郭の太さと、選んだ瞬間に収まる前の太さ。</summary>
    private const float OutlineWidth=3,LandingWidth=26,LandingSeconds=.42f;
    private const int ArcParts=64;

    private RenderPipeline* ChosenPipeline;
    private RenderPipeline* ReachPipeline;
    private RenderPipeline* OutlinePipeline;
    private RenderPipeline* MarkPipeline;
    private RenderPipeline* GizmoOpaquePipeline;
    private RenderPipeline* GizmoTranslucentPipeline;
    private BindGroup* ChosenGroup;
    private BindGroup* ReachGroup;
    private BindGroup* OutlineGroup;
    private BindGroup* MarkGroup;
    private BindGroup* GizmoOpaqueGroup;
    private BindGroup* GizmoTranslucentGroup;
    private Texture* ChosenDepth;
    private TextureView* ChosenDepthView;
    private Texture* Reach;
    private TextureView* ReachView;
    private Texture* MarkLayer;
    private TextureView* MarkLayerView;
    private Texture* GizmoDepth;
    private TextureView* GizmoDepthView;
    private GpuBuffer* MarkBuffer;
    private ulong MarkBufferSize;
    private GpuBuffer* GizmoOpaqueBuffer;
    private ulong GizmoOpaqueBufferSize;
    private GpuBuffer* GizmoTranslucentBuffer;
    private ulong GizmoTranslucentBufferSize;
    private readonly SceneMarks Marks=new();
    private readonly float[] Arc=new float[ArcParts];
    private float OutlineFlow;
    private double CueFrom,ChosenAt=double.NegativeInfinity;
    private Matrix4x4? Moved;
    private Vector3? DraggedLight;

    /// <summary>1 コマごとに、ギズモなどの線を足す。</summary>
    internal Action<SceneMarks>? DrawMarks{get;set;}
    /// <summary>値を合わせている間は真。選択の動きを止める。</summary>
    internal bool Adjusting{
        get;
        set{
            if(field==value){return;}
            field=value;
            this.RestartCue();
            this.Invalidate();
        }
    }
    /// <summary>太陽のある向き。ドラッグ中は、動かした後の向き。</summary>
    internal Vector3 TowardLight=>this.DraggedLight??this.Look?.TowardLight??this.SceneLighting?.TowardLight??Vector3.UnitY;
    private bool Moving=>!this.Animate&&!this.Adjusting&&UiMotion.Enabled;

    /// <summary>選択の動きを、R または中心から始め直す。</summary>
    internal void RestartCue()=>this.CueFrom=UiMotion.Now;

    /// <summary>
    /// ドラッグ中の見た目。<paramref name="Moved"/> は選んだ物と子に掛ける変換、<paramref name="TowardLight"/> は太陽の向き。
    /// 新しい形が届くまで保つので、離した後に元の場所へ戻って見えることがない。
    /// </summary>
    internal void Preview(Matrix4x4? Moved,Vector3? TowardLight=null){
        if(this.Moved==Moved&&this.DraggedLight==TowardLight){return;}
        this.Moved=Moved;
        this.DraggedLight=TowardLight;
        this.ShadowDirty=true;
        foreach(var Other in this.Followers){Other.Preview(Moved,TowardLight);}
        this.Invalidate();
    }

    /// <summary>止まるときも 1 回は描き、動きのない見た目に替える。</summary>
    private void ShowMotionChange(){
        this.RestartCue();
        this.Invalidate();
    }
    private void StepMotion(double Now){
        // 選んだ物があり、見えている間だけ描き直す。
        if(this.Moving&&this.SelectedNode>=0&&this.XamlRoot is {IsHostVisible:true}){this.Invalidate();}
    }

    // ---- 選んだ物 ----

    private ScenePreviewGeometry? CachedChosenScene;
    private int CachedChosenNode=-2;
    private int ChosenLastNode=-1;
    private PreviewBatch[] CachedChosenBatches=[];
    private void InvalidateChosenBatches(){
        this.CachedChosenScene=null;
        this.CachedChosenNode=-2;
        this.ChosenLastNode=-1;
        this.CachedChosenBatches=[];
    }

    private NodeSpan? ChosenSpan=>this.SceneLighting is {} Scene&&this.SelectedNode>=0&&this.SelectedNode<Scene.Spans.Length
        ?Scene.Spans[this.SelectedNode]:null;
    /// <summary>光と輪郭を出すインスタンスのバッチ一覧。子も一緒に動くので含める。シーン全体を含むルートだけは、自身の形に限る。</summary>
    private PreviewBatch[] Outlined(){
        if(this.SceneLighting is not {HasGeometry:true} Scene||this.ChosenSpan is not {} Span){
            this.ChosenLastNode=-1;
            return [];
        }
        if(ReferenceEquals(this.CachedChosenScene,Scene)&&this.CachedChosenNode==this.SelectedNode){
            return this.CachedChosenBatches;
        }
        var First=this.SelectedNode;
        var Last=First==0?0:Span.LastNode;
        var List=new List<PreviewBatch>();
        var Instances=Scene.Instances;
        var Start=-1;
        var CurrentMesh=-1;
        for(var I=0;I<Instances.Length;I++){
            var Inst=Instances[I];
            var Inside=Inst.NodeIndex>=First&&Inst.NodeIndex<=Last;
            if(Inside&&Start<0){
                Start=I;
                CurrentMesh=Inst.MeshIndex;
            }else if(Inside&&Inst.MeshIndex!=CurrentMesh){
                List.Add(new(CurrentMesh,Start,I-Start));
                Start=I;
                CurrentMesh=Inst.MeshIndex;
            }else if(!Inside&&Start>=0){
                List.Add(new(CurrentMesh,Start,I-Start));
                Start=-1;
            }
        }
        if(Start>=0){List.Add(new(CurrentMesh,Start,Instances.Length-Start));}
        this.CachedChosenScene=Scene;
        this.CachedChosenNode=First;
        this.ChosenLastNode=Last;
        this.CachedChosenBatches=List.ToArray();
        return this.CachedChosenBatches;
    }

    /// <summary>選んだ物を囲む箱の、画面の上の範囲と、輪郭に沿った長さの表を作る。</summary>
    private (Vector2 Low,Vector2 High,Vector2 Center,float Periods) MeasureOutline(NodeSpan Span){
        Span<Vector2> Corners=stackalloc Vector2[8];
        var Moved=this.Moved??Matrix4x4.Identity;
        var Whole=(Vector2.Zero,this.Marks.Size,this.Marks.Size*.5f,24f);
        for(var Index=0;Index<ArcParts;Index++){this.Arc[Index]=Index/(float)ArcParts;}
        for(var Index=0;Index<8;Index++){
            var Corner=new Vector3((Index&1)==0?Span.Minimum.X:Span.Maximum.X,(Index&2)==0?Span.Minimum.Y:Span.Maximum.Y,(Index&4)==0?Span.Minimum.Z:Span.Maximum.Z);
            // 箱の一部がカメラの後ろにあるときは、囲む形が決まらない。画面全体を対象にする。
            if(this.Marks.Project(Vector3.Transform(Corner,Moved)) is not {} At){return Whole;}
            Corners[Index]=At;
        }
        Corners.Sort((A,B)=>A.X!=B.X?A.X.CompareTo(B.X):A.Y.CompareTo(B.Y));
        var Hull=new List<Vector2>(10);
        for(var Side=0;Side<2;Side++){
            var Start=Hull.Count;
            for(var Step=0;Step<8;Step++){
                var Next=Corners[Side==0?Step:7-Step];
                while(Hull.Count-Start>=2&&Turn(Hull[^2],Hull[^1],Next)<=0){Hull.RemoveAt(Hull.Count-1);}
                Hull.Add(Next);
            }
            Hull.RemoveAt(Hull.Count-1);
        }
        var (Low,High)=(Corners[0],Corners[0]);
        foreach(var Corner in Corners){
            Low=Vector2.Min(Low,Corner);
            High=Vector2.Max(High,Corner);
        }
        var Center=(Low+High)*.5f;
        if(Hull.Count<3){return (Low,High,Center,1);}
        // 中心から見た角度ごとに、輪郭に沿った長さを求める。白い線の長さが、縦横の比によらずそろう。
        var Total=0f;
        Span<float> Lengths=stackalloc float[ArcParts];
        var Previous=OnHull(0);
        for(var Index=0;Index<ArcParts;Index++){
            Lengths[Index]=Total;
            var Next=OnHull((Index+1)*MathF.Tau/ArcParts);
            Total+=Vector2.Distance(Previous,Next);
            Previous=Next;
        }
        if(!(Total>1)){return (Low,High,Center,1);}
        for(var Index=0;Index<ArcParts;Index++){this.Arc[Index]=Lengths[Index]/Total;}
        // つなぎ目が見えないように、模様の数を整数にする。
        return (Low,High,Center,MathF.Max(1,MathF.Round(Total/(40*this.Marks.Scale))));

        static float Turn(Vector2 A,Vector2 B,Vector2 C)=>(B.X-A.X)*(C.Y-A.Y)-(B.Y-A.Y)*(C.X-A.X);
        Vector2 OnHull(float Angle){
            var Ray=new Vector2(MathF.Cos(Angle),MathF.Sin(Angle));
            for(var Index=0;Index<Hull.Count;Index++){
                var A=Hull[Index]-Center;
                var Edge=Hull[(Index+1)%Hull.Count]-Hull[Index];
                var Across=Ray.X*Edge.Y-Ray.Y*Edge.X;
                if(MathF.Abs(Across)<1e-6f){continue;}
                var Distance=(A.X*Edge.Y-A.Y*Edge.X)/Across;
                var Part=(A.X*Ray.Y-A.Y*Ray.X)/Across;
                if(Distance>=0&&Part is >=-1e-4f and <=1.0001f){return Center+Ray*Distance;}
            }
            return Center;
        }
    }

    // ---- GPU の部品 ----

    private void InitMarks(WebGpuCanvasContext Context,ShaderModule* Module,VertexBufferLayout* SceneLayout){
        var Api=Context.Api;
        var DepthSpec=new DepthStencilState{Format=TextureFormat.Depth24Plus,DepthWriteEnabled=true,DepthCompare=CompareFunction.Less};
        var Over=new BlendState{
            Color=new(){SrcFactor=BlendFactor.One,DstFactor=BlendFactor.OneMinusSrcAlpha,Operation=BlendOperation.Add},
            Alpha=new(){SrcFactor=BlendFactor.One,DstFactor=BlendFactor.OneMinusSrcAlpha,Operation=BlendOperation.Add},
        };
        var Attributes=stackalloc VertexAttribute[]{
            new(){Format=VertexFormat.Float32x3,Offset=0,ShaderLocation=0},
            new(){Format=VertexFormat.Float32x4,Offset=12,ShaderLocation=1},
            new(){Format=VertexFormat.Float32x4,Offset=28,ShaderLocation=2},
        };
        var Layout=new VertexBufferLayout{ArrayStride=SceneMarks.Stride*sizeof(float),StepMode=VertexStepMode.Vertex,Attributes=Attributes,AttributeCount=3};
        var GizmoAttributes=stackalloc VertexAttribute[]{
            new(){Format=VertexFormat.Float32x3,Offset=0,ShaderLocation=0},
            new(){Format=VertexFormat.Float32x3,Offset=12,ShaderLocation=1},
            new(){Format=VertexFormat.Float32x4,Offset=24,ShaderLocation=2},
        };
        var GizmoLayout=new VertexBufferLayout{ArrayStride=SceneGizmo3D.Stride*sizeof(float),StepMode=VertexStepMode.Vertex,Attributes=GizmoAttributes,AttributeCount=3};
        var GizmoOpaqueDepth=new DepthStencilState{Format=TextureFormat.Depth24Plus,DepthWriteEnabled=true,DepthCompare=CompareFunction.Less};
        var GizmoTranslucentDepth=new DepthStencilState{Format=TextureFormat.Depth24Plus,DepthWriteEnabled=false,DepthCompare=CompareFunction.Less};
        fixed(byte* SceneVertex="scene\0"u8,ScreenVertex="sky_vs\0"u8,MarkVertex="mark_vs\0"u8,GizmoVertex="gizmo_vs\0"u8,
            ChosenFragment="chosen_fs\0"u8,ReachFragment="reach_fs\0"u8,OutlineFragment="outline_fs\0"u8,MarkFragment="mark_fs\0"u8,GizmoFragment="gizmo_fs\0"u8){
            this.ChosenPipeline=Make(SceneVertex,ChosenFragment,TextureFormat.Undefined,null,&DepthSpec,SceneLayout);
            this.ReachPipeline=Make(ScreenVertex,ReachFragment,TextureFormat.RG16float,null,null,null);
            this.OutlinePipeline=Make(ScreenVertex,OutlineFragment,TextureFormat.Rgba16float,&Over,null,null);
            this.MarkPipeline=Make(MarkVertex,MarkFragment,TextureFormat.Rgba16float,&Over,null,&Layout);
            this.GizmoOpaquePipeline=Make(GizmoVertex,GizmoFragment,TextureFormat.Rgba16float,&Over,&GizmoOpaqueDepth,&GizmoLayout);
            this.GizmoTranslucentPipeline=Make(GizmoVertex,GizmoFragment,TextureFormat.Rgba16float,&Over,&GizmoTranslucentDepth,&GizmoLayout);
        }
        if(this.ChosenPipeline==null||this.ReachPipeline==null||this.OutlinePipeline==null||this.MarkPipeline==null
            ||this.GizmoOpaquePipeline==null||this.GizmoTranslucentPipeline==null){
            throw new InvalidOperationException(T("選択とギズモの描画を準備できません。","Can't prepare selection and gizmo drawing.","No se puede preparar el dibujo de selección y gizmo.","无法准备选择框和操纵器的绘制。","선택과 기즈모 그리기를 준비할 수 없습니다."));
        }

        RenderPipeline* Make(byte* Vertex,byte* Entry,TextureFormat Format,BlendState* Blend,DepthStencilState* Depth,VertexBufferLayout* Buffers){
            var Target=new ColorTargetState{Format=Format,WriteMask=ColorWriteMask.All,Blend=Blend};
            var Fragment=new FragmentState{Module=Module,EntryPoint=Entry};
            if(Format!=TextureFormat.Undefined){
                Fragment.TargetCount=1;
                Fragment.Targets=&Target;
            }
            var Spec=new RenderPipelineDescriptor{
                Vertex=new(){Module=Module,EntryPoint=Vertex,BufferCount=(nuint)(Buffers==null?0:1),Buffers=Buffers},
                Fragment=&Fragment,DepthStencil=Depth,Primitive=new(){Topology=PrimitiveTopology.TriangleList},
                Multisample=new(){Count=1,Mask=uint.MaxValue},
            };
            return Api.DeviceCreateRenderPipeline(Context.Device,&Spec);
        }
    }

    private void CreateMarkTargets(WebGpuCanvasContext Context,uint Width,uint Height){
        (this.ChosenDepth,this.ChosenDepthView)=Target(TextureFormat.Depth24Plus);
        (this.Reach,this.ReachView)=Target(TextureFormat.RG16float);
        (this.MarkLayer,this.MarkLayerView)=Target(TextureFormat.Rgba16float);
        (this.GizmoDepth,this.GizmoDepthView)=Target(TextureFormat.Depth24Plus);
        this.ReachGroup=this.BindViews(Context,this.ReachPipeline,true,false,(3,(nint)this.ChosenDepthView));
        this.OutlineGroup=this.BindViews(Context,this.OutlinePipeline,true,false,
            (2,(nint)this.DepthView),(3,(nint)this.ChosenDepthView),(4,(nint)this.ReachView));
        this.MarkGroup=this.BindViews(Context,this.MarkPipeline,false,false,(2,(nint)this.DepthView));
        this.GizmoOpaqueGroup=this.BindViews(Context,this.GizmoOpaquePipeline,true,false,(2,(nint)this.DepthView));
        this.GizmoTranslucentGroup=this.BindViews(Context,this.GizmoTranslucentPipeline,true,false,(2,(nint)this.DepthView));

        TexturePair Target(TextureFormat Format){
            var Spec=new TextureDescriptor{
                Dimension=TextureDimension.Dimension2D,Format=Format,Size=new Extent3D(Width,Height,1),MipLevelCount=1,SampleCount=1,
                Usage=TextureUsage.RenderAttachment|TextureUsage.TextureBinding,
            };
            var Made=Context.Api.DeviceCreateTexture(Context.Device,&Spec);
            if(Made==null){throw new InvalidOperationException(T("選択とギズモの描画先を作成できません。","Can't create the draw target for selection and gizmo.","No se puede crear el destino de dibujo de selección y gizmo.","无法创建选择框和操纵器的绘制目标。","선택과 기즈모의 그리기 대상을 만들 수 없습니다."));}
            return new(Made,Context.Api.TextureCreateView(Made,null));
        }
    }
    private readonly struct TexturePair(Texture* Made,TextureView* View){
        internal void Deconstruct(out Texture* Texture,out TextureView* TextureView){Texture=Made;TextureView=View;}
    }

    private BindGroup* BindViews(WebGpuCanvasContext Context,RenderPipeline* Pipeline,bool WithCamera,bool WithExposure,params (uint Binding,nint View)[] Views){
        var Api=Context.Api;
        var Layout=Api.RenderPipelineGetBindGroupLayout(Pipeline,0);
        try{
            var Entries=stackalloc BindGroupEntry[Views.Length+2];
            nuint Count=0;
            if(WithCamera){Entries[Count++]=new(){Binding=0,Buffer=this.Uniforms,Size=UniformSize};}
            if(WithExposure){Entries[Count++]=new(){Binding=8,Buffer=this.Measured,Size=16};}
            foreach(var (Binding,View) in Views){Entries[Count++]=new(){Binding=Binding,TextureView=(TextureView*)View};}
            var Spec=new BindGroupDescriptor{Layout=Layout,Entries=Entries,EntryCount=Count};
            var Made=Api.DeviceCreateBindGroup(Context.Device,&Spec);
            if(Made==null){throw new InvalidOperationException(T("描画先をシェーダーへ渡せません。","Can't pass the render target to the shader.","No se puede pasar el destino de dibujo al shader.","无法将绘制目标传给着色器。","그리기 대상을 셰이더에 넘길 수 없습니다."));}
            return Made;
        }finally{Api.BindGroupLayoutRelease(Layout);}
    }

    private void UploadMarks(WebGpuCanvasContext Context){
        var Api=Context.Api;
        UploadFloats(Api,Context,this.Marks.Data,ref this.MarkBuffer,ref this.MarkBufferSize,T("ギズモの頂点バッファーを作成できません。","Can't create the gizmo vertex buffer.","No se puede crear el búfer de vértices del gizmo.","无法创建操纵器顶点缓冲区。","기즈모 정점 버퍼를 만들 수 없습니다."));
        UploadFloats(Api,Context,this.Marks.Gizmo3D.OpaqueData,ref this.GizmoOpaqueBuffer,ref this.GizmoOpaqueBufferSize,T("3D ギズモの頂点バッファーを作成できません。","Can't create the 3D gizmo vertex buffer.","No se puede crear el búfer de vértices del gizmo 3D.","无法创建 3D 操纵器顶点缓冲区。","3D 기즈모 정점 버퍼를 만들 수 없습니다."));
        UploadFloats(Api,Context,this.Marks.Gizmo3D.TranslucentData,ref this.GizmoTranslucentBuffer,ref this.GizmoTranslucentBufferSize,T("3D ギズモの半透明頂点バッファーを作成できません。","Can't create the translucent 3D gizmo vertex buffer.","No se puede crear el búfer de vértices translúcido del gizmo 3D.","无法创建 3D 操纵器半透明顶点缓冲区。","3D 기즈모 반투명 정점 버퍼를 만들 수 없습니다."));
    }
    private static void UploadFloats(WebGPU Api,WebGpuCanvasContext Context,ReadOnlySpan<float> Data,ref GpuBuffer* Buffer,ref ulong BufferSize,string Error){
        if(Data.Length==0){return;}
        var Size=(ulong)Data.Length*sizeof(float);
        if(Size>BufferSize){
            if(Buffer!=null){Api.BufferRelease(Buffer);}
            BufferSize=Math.Max(Size*2,65536);
            var Spec=new BufferDescriptor{Size=BufferSize,Usage=BufferUsage.Vertex|BufferUsage.CopyDst};
            Buffer=Api.DeviceCreateBuffer(Context.Device,&Spec);
            if(Buffer==null){
                BufferSize=0;
                throw new InvalidOperationException(Error);
            }
        }
        fixed(float* Pointer=Data){Api.QueueWriteBuffer(Context.Queue,Buffer,0,Pointer,(nuint)Size);}
    }

    /// <summary>選んだ物だけの深度 → 輪郭までの距離 → 輪郭とギズモ、の順に描く。範囲は輪郭が届く所に限る。</summary>
    private void RenderMarks(WebGPU Api,CommandEncoder* Encoder,PreviewBatch[] Chosen,(uint X,uint Y,uint Width,uint Height) Area){
        var Outline=Chosen.Length>0&&this.ChosenGroup!=null&&this.InstanceBuffer!=null&&Area.Width>0&&Area.Height>0;
        if(Outline){
            var Depth=new RenderPassDepthStencilAttachment{
                View=this.ChosenDepthView,DepthClearValue=1,DepthLoadOp=LoadOp.Clear,DepthStoreOp=StoreOp.Store,StencilReadOnly=true,
            };
            var DepthOnly=new RenderPassDescriptor{DepthStencilAttachment=&Depth};
            var Pass=Api.CommandEncoderBeginRenderPass(Encoder,&DepthOnly);
            Api.RenderPassEncoderSetPipeline(Pass,this.ChosenPipeline);
            Api.RenderPassEncoderSetBindGroup(Pass,0,this.ChosenGroup,0,(uint*)null);
            foreach(var Batch in Chosen){
                var Mesh=this.MeshBuffers[Batch.MeshIndex];
                Api.RenderPassEncoderSetVertexBuffer(Pass,0,Mesh.Vertices,0,Mesh.VertexBytes);
                Api.RenderPassEncoderSetIndexBuffer(Pass,Mesh.Indices,IndexFormat.Uint32,0,Mesh.IndexBytes);
                Api.RenderPassEncoderDrawIndexed(Pass,Mesh.IndexCount,(uint)Batch.InstanceCount,0,0,(uint)Batch.FirstInstance);
            }
            End(Pass);
            // 描かない所は「見つからない」と読ませる。
            Pass=Begin(this.ReachView,1000);
            Screen(Pass,this.ReachPipeline,this.ReachGroup);
            End(Pass);
        }
        // 印がないコマも消去する。前のコマの線を残さないため。
        var Layer=Begin(this.MarkLayerView);
        if(Outline){
            Screen(Layer,this.OutlinePipeline,this.OutlineGroup);
            Api.RenderPassEncoderSetScissorRect(Layer,0,0,this.DepthWidth,this.DepthHeight);
        }
        if(this.Marks.Count>0){
            Api.RenderPassEncoderSetPipeline(Layer,this.MarkPipeline);
            Api.RenderPassEncoderSetBindGroup(Layer,0,this.MarkGroup,0,(uint*)null);
            Api.RenderPassEncoderSetVertexBuffer(Layer,0,this.MarkBuffer,0,(ulong)this.Marks.Data.Length*sizeof(float));
            Api.RenderPassEncoderDraw(Layer,(uint)this.Marks.Count,1,0,0);
        }
        End(Layer);

        var OpaqueCount=this.Marks.Gizmo3D.OpaqueCount;
        var TranslucentCount=this.Marks.Gizmo3D.TranslucentCount;
        if((OpaqueCount>0||TranslucentCount>0)&&this.GizmoDepthView!=null&&this.GizmoOpaqueGroup!=null&&this.GizmoTranslucentGroup!=null){
            var GizmoColor=new RenderPassColorAttachment{View=this.MarkLayerView,DepthSlice=uint.MaxValue,LoadOp=LoadOp.Load,StoreOp=StoreOp.Store};
            var GizmoDepthAttachment=new RenderPassDepthStencilAttachment{
                View=this.GizmoDepthView,DepthClearValue=1,DepthLoadOp=LoadOp.Clear,DepthStoreOp=StoreOp.Store,StencilReadOnly=true,
            };
            var GizmoPassSpec=new RenderPassDescriptor{ColorAttachmentCount=1,ColorAttachments=&GizmoColor,DepthStencilAttachment=&GizmoDepthAttachment};
            var GizmoPass=Api.CommandEncoderBeginRenderPass(Encoder,&GizmoPassSpec);
            if(OpaqueCount>0&&this.GizmoOpaqueBuffer!=null){
                Api.RenderPassEncoderSetPipeline(GizmoPass,this.GizmoOpaquePipeline);
                Api.RenderPassEncoderSetBindGroup(GizmoPass,0,this.GizmoOpaqueGroup,0,(uint*)null);
                Api.RenderPassEncoderSetVertexBuffer(GizmoPass,0,this.GizmoOpaqueBuffer,0,(ulong)this.Marks.Gizmo3D.OpaqueData.Length*sizeof(float));
                Api.RenderPassEncoderDraw(GizmoPass,(uint)OpaqueCount,1,0,0);
            }
            if(TranslucentCount>0&&this.GizmoTranslucentBuffer!=null){
                Api.RenderPassEncoderSetPipeline(GizmoPass,this.GizmoTranslucentPipeline);
                Api.RenderPassEncoderSetBindGroup(GizmoPass,0,this.GizmoTranslucentGroup,0,(uint*)null);
                Api.RenderPassEncoderSetVertexBuffer(GizmoPass,0,this.GizmoTranslucentBuffer,0,(ulong)this.Marks.Gizmo3D.TranslucentData.Length*sizeof(float));
                Api.RenderPassEncoderDraw(GizmoPass,(uint)TranslucentCount,1,0,0);
            }
            End(GizmoPass);
        }

        RenderPassEncoder* Begin(TextureView* View,double Empty=0){
            var Color=new RenderPassColorAttachment{View=View,DepthSlice=uint.MaxValue,LoadOp=LoadOp.Clear,StoreOp=StoreOp.Store,
                ClearValue=new(Empty,Empty,0,0)};
            var Spec=new RenderPassDescriptor{ColorAttachmentCount=1,ColorAttachments=&Color};
            return Api.CommandEncoderBeginRenderPass(Encoder,&Spec);
        }
        void Screen(RenderPassEncoder* Pass,RenderPipeline* Pipeline,BindGroup* Group){
            Api.RenderPassEncoderSetPipeline(Pass,Pipeline);
            Api.RenderPassEncoderSetBindGroup(Pass,0,Group,0,(uint*)null);
            Api.RenderPassEncoderSetScissorRect(Pass,Area.X,Area.Y,Area.Width,Area.Height);
            Api.RenderPassEncoderDraw(Pass,3,1,0,0);
        }
        void End(RenderPassEncoder* Pass){
            Api.RenderPassEncoderEnd(Pass);
            Api.RenderPassEncoderRelease(Pass);
        }
    }

    private void ReleaseMarkTargets(WebGPU Api){
        if(this.ReachGroup!=null){Api.BindGroupRelease(this.ReachGroup);this.ReachGroup=null;}
        if(this.OutlineGroup!=null){Api.BindGroupRelease(this.OutlineGroup);this.OutlineGroup=null;}
        if(this.MarkGroup!=null){Api.BindGroupRelease(this.MarkGroup);this.MarkGroup=null;}
        if(this.GizmoOpaqueGroup!=null){Api.BindGroupRelease(this.GizmoOpaqueGroup);this.GizmoOpaqueGroup=null;}
        if(this.GizmoTranslucentGroup!=null){Api.BindGroupRelease(this.GizmoTranslucentGroup);this.GizmoTranslucentGroup=null;}
        if(this.ChosenDepthView!=null){Api.TextureViewRelease(this.ChosenDepthView);this.ChosenDepthView=null;}
        if(this.ChosenDepth!=null){Api.TextureRelease(this.ChosenDepth);this.ChosenDepth=null;}
        if(this.ReachView!=null){Api.TextureViewRelease(this.ReachView);this.ReachView=null;}
        if(this.Reach!=null){Api.TextureRelease(this.Reach);this.Reach=null;}
        if(this.MarkLayerView!=null){Api.TextureViewRelease(this.MarkLayerView);this.MarkLayerView=null;}
        if(this.MarkLayer!=null){Api.TextureRelease(this.MarkLayer);this.MarkLayer=null;}
        if(this.GizmoDepthView!=null){Api.TextureViewRelease(this.GizmoDepthView);this.GizmoDepthView=null;}
        if(this.GizmoDepth!=null){Api.TextureRelease(this.GizmoDepth);this.GizmoDepth=null;}
    }
    private void ReleaseMarks(WebGPU Api){
        if(this.ChosenGroup!=null){Api.BindGroupRelease(this.ChosenGroup);this.ChosenGroup=null;}
        if(this.MarkBuffer!=null){Api.BufferRelease(this.MarkBuffer);this.MarkBuffer=null;}
        this.MarkBufferSize=0;
        if(this.GizmoOpaqueBuffer!=null){Api.BufferRelease(this.GizmoOpaqueBuffer);this.GizmoOpaqueBuffer=null;}
        this.GizmoOpaqueBufferSize=0;
        if(this.GizmoTranslucentBuffer!=null){Api.BufferRelease(this.GizmoTranslucentBuffer);this.GizmoTranslucentBuffer=null;}
        this.GizmoTranslucentBufferSize=0;
        if(this.ChosenPipeline!=null){Api.RenderPipelineRelease(this.ChosenPipeline);this.ChosenPipeline=null;}
        if(this.ReachPipeline!=null){Api.RenderPipelineRelease(this.ReachPipeline);this.ReachPipeline=null;}
        if(this.OutlinePipeline!=null){Api.RenderPipelineRelease(this.OutlinePipeline);this.OutlinePipeline=null;}
        if(this.MarkPipeline!=null){Api.RenderPipelineRelease(this.MarkPipeline);this.MarkPipeline=null;}
        if(this.GizmoOpaquePipeline!=null){Api.RenderPipelineRelease(this.GizmoOpaquePipeline);this.GizmoOpaquePipeline=null;}
        if(this.GizmoTranslucentPipeline!=null){Api.RenderPipelineRelease(this.GizmoTranslucentPipeline);this.GizmoTranslucentPipeline=null;}
    }
}
