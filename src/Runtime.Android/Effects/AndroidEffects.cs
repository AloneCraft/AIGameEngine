using System.Runtime.InteropServices;
using Android.Opengl;
using CSharpGameEngine.Effects;
using Java.Nio;
using GL=Android.Opengl.GLES20;
using GL3=Android.Opengl.GLES30;
using GL31=Android.Opengl.GLES31;

namespace CSharpGameEngine.Runtime.Android;

/// <summary>
/// C# で書いた効果を OpenGL ES で動かす。計算の順番は <see cref="EffectSchedule"/> が決め、ここは命令を出すだけ。
/// 計算機能（ES 3.1）がない機材では、状態を持たない粒だけを、頂点の計算で作って描く。
/// GL のスレッドだけで使う。
/// </summary>
internal sealed class AndroidEffects:PortableEffects {
    /// <summary>計算が使う置き場の番号。0 は見出しで、別の種類の置き場になる。</summary>
    private const int DataSlot=1,CellsSlot=2,DrawnSlot=3,GivenSlot=4,ArgsSlot=5;
    /// <summary>計算 1 つが同時に使う置き場の数の上限。</summary>
    private const int BlocksPerKernel=4;
    private const int WordBytes=sizeof(uint);
    private const int SpriteBytes=(int)EffectSizes.SpriteWords*WordBytes;
    /// <summary>頂点の計算が <c>Given</c> を読む画像の幅。1 点に 4 語を入れる。生成器の <c>GlslVertexWriter</c> と同じ。</summary>
    private const int GivenWidth=1024;
    private const int Barriers=GL31.GlShaderStorageBarrierBit|GL31.GlCommandBarrierBit|GL31.GlVertexAttribArrayBarrierBit;

    /// <summary>効果 1 種類の、GPU の置き場。番号は GL の物。</summary>
    private sealed class Buffers(int Drawings) {
        internal int Data;
        internal int Cells;
        internal int Args;
        internal readonly int[]Drawn=new int[Drawings];
        /// <summary>煙の箱ごとの、立体の画像。</summary>
        internal readonly Dictionary<(int Drawing,int Slot),(int Texture,int CountR,int CountU,int CountF)>Fogs=[];
        /// <summary>頂点の計算で作った粒の数。計算機能で作ったときは負の数。</summary>
        internal int Count=-1;
        /// <summary><see cref="Data"/> の写し。</summary>
        internal readonly Dictionary<int,int>Kept=[];
        internal int DataBytes;
    }
    private readonly record struct Look(int Program,int View,int Lens,int TowardLight,int Sun,int Ambient);
    private readonly Dictionary<Storage,Buffers>Places=[];
    /// <summary>中身が同じ計算は、効果が違っても 1 つを使う。</summary>
    private readonly Dictionary<string,int>Kernels=new(StringComparer.Ordinal);
    private readonly Dictionary<string,(int Program,int Parameters)>Makers=new(StringComparer.Ordinal);
    private readonly Dictionary<EffectShape,int>Shapes=[];
    private readonly HashSet<string>Reported=[];
    private Buffers Place=null!;
    private bool HasCompute;
    private bool CanGather;
    private int Parameters,Given,GivenTexture,VertexArray;
    private int GatherTexture,GatherFramebuffer,ResultTexture,ResultFramebuffer,Width,Height,Filter;
    private int Combine;
    private Look Glow,Smoke,Ribbon,Mesh,Fog,Liquid;
    private ByteBuffer?Bytes;
    private int[]Words=[];

    private const string SpriteVertex="""
        #version 300 es
        layout(location=0) in vec4 centerAndSize;
        layout(location=1) in vec4 color;
        layout(location=2) in vec4 stretchAndAngle;
        uniform mat4 view;
        uniform vec4 lens;
        uniform vec4 towardLight;
        out vec3 eye;
        out vec2 corner;
        out vec4 tint;
        flat out vec2 sizeAndAngle;
        void main(){
          int index=gl_VertexID%6;
          corner=vec2(index==1||index==2||index==4?1.:-1.,index==2||index==4||index==5?1.:-1.);
          float size=centerAndSize.w;
          vec2 along=vec2(0.,1.);
          float reach=size*.5;
          vec2 streak=(view*vec4(stretchAndAngle.xyz,0.)).xy;
          float streakLength=length(streak);
          if(streakLength>1e-5){
            along=streak/streakLength;
            reach+=streakLength*.5;
          }
          vec2 across=vec2(along.y,-along.x);
          eye=(view*vec4(centerAndSize.xyz,1.)).xyz+vec3(across*corner.x*size*.5+along*corner.y*reach,0.);
          gl_Position=vec4(eye.xy*lens.xy,0.,eye.z);
          if(towardLight.w>0.)gl_Position=vec4(eye.xy*lens.xy,0.,eye.z>0.?1.:-1.);
          if(color.a<=0.||size<=0.)gl_Position=vec4(2.,2.,0.,1.);
          tint=color;
          sizeAndAngle=vec2(size,stretchAndAngle.w);
        }
        """;
    /// <summary>帯の、この点と次の点の間の板。幅は、帯の向きとカメラの向きの両方に直角に広げる。</summary>
    private const string RibbonVertex="""
        #version 300 es
        layout(location=0) in vec4 hereAndSize;
        layout(location=1) in vec4 hereColor;
        layout(location=2) in vec4 hereAlongAndJoin;
        layout(location=3) in vec4 nextAndSize;
        layout(location=4) in vec4 nextColor;
        layout(location=5) in vec4 nextAlong;
        uniform mat4 view;
        uniform vec4 lens;
        uniform vec4 towardLight;
        out vec3 eye;
        out vec2 corner;
        out vec4 tint;
        flat out vec2 sizeAndAngle;
        void main(){
          int index=gl_VertexID%6;
          corner=vec2(index==1||index==2||index==4?1.:-1.,0.);
          bool isNext=index==2||index==4||index==5;
          vec4 centerAndSize=isNext?nextAndSize:hereAndSize;
          vec3 along=isNext?nextAlong.xyz:hereAlongAndJoin.xyz;
          vec3 center=(view*vec4(centerAndSize.xyz,1.)).xyz;
          vec3 toward=towardLight.w>0.?vec3(0.,0.,-1.):-normalize(center);
          vec3 across=cross((view*vec4(along,0.)).xyz,toward);
          eye=center+across/max(length(across),1e-20)*corner.x*centerAndSize.w*.5;
          gl_Position=vec4(eye.xy*lens.xy,0.,eye.z);
          if(towardLight.w>0.)gl_Position=vec4(eye.xy*lens.xy,0.,eye.z>0.?1.:-1.);
          if(hereAlongAndJoin.w<=0.)gl_Position=vec4(2.,2.,0.,1.);
          tint=isNext?nextColor:hereColor;
          sizeAndAngle=vec2(centerAndSize.w,0.);
        }
        """;
    /// <summary>粒ごとに置く形。不透明なので、集めずに、場面の色と深度へ直接書く。</summary>
    private const string MeshVertex="""
        #version 300 es
        layout(location=0) in vec4 centerAndSize;
        layout(location=1) in vec4 color;
        layout(location=2) in vec4 turn;
        layout(location=3) in vec3 point;
        layout(location=4) in vec3 normal;
        uniform mat4 view;
        uniform vec4 lens;
        uniform vec4 towardLight;
        out vec3 eye;
        out vec3 facing;
        flat out vec4 tint;
        vec3 turnBy(vec3 value){return value+2.*cross(turn.xyz,cross(turn.xyz,value)+turn.w*value);}
        void main(){
          eye=(view*vec4(centerAndSize.xyz+turnBy(point)*centerAndSize.w,1.)).xyz;
          facing=(view*vec4(turnBy(normal),0.)).xyz;
          tint=color;
          // 深度は画素で書くので、ここでは近い面の手前を切るだけ。
          gl_Position=vec4(eye.xy*lens.xy,eye.z-2.*lens.z,eye.z);
          if(towardLight.w>0.)gl_Position=vec4(eye.xy*lens.xy,eye.z>lens.z?0.:-2.,1.);
        }
        """;
    private const string MeshFragment="""
        #version 300 es
        precision highp float;
        in vec3 eye;
        in vec3 facing;
        flat in vec4 tint;
        uniform vec4 lens;
        uniform vec4 towardLight;
        uniform vec4 sun;
        uniform vec4 ambient;
        out vec4 result;
        void main(){
          bool parallel=towardLight.w>0.;
          float reach=parallel?eye.z:length(eye);
          vec3 normal=normalize(facing);
          if(dot(normal,parallel?vec3(0.,0.,1.):eye)>0.)normal=-normal;
          vec3 light=ambient.rgb+sun.rgb*clamp(dot(normal,towardLight.xyz),0.,1.);
          vec3 color=clamp(tint.rgb,0.,1.)*light+tint.rgb*(tint.a*sun.w);
          result=vec4(log2(1.+256.*max(color,vec3(0.)))/16.,1.);
          gl_FragDepth=log2(1.+reach)/log2(1.+lens.w);
        }
        """;
    private const string SpriteFragment="""
        #version 300 es
        precision highp float;
        in vec3 eye;
        in vec2 corner;
        in vec4 tint;
        flat in vec2 sizeAndAngle;
        uniform highp sampler2D sceneDepth;
        uniform vec4 lens;
        uniform vec4 towardLight;
        uniform vec4 sun;
        uniform vec4 ambient;
        out vec4 result;
        float visible(float share){
          // 面に刺さった所と、目の前に来た粒は、なめらかに消す。
          float encoded=texelFetch(sceneDepth,ivec2(gl_FragCoord.xy),0).r;
          float reach=towardLight.w>0.?eye.z:length(eye);
          float size=sizeAndAngle.x;
          float soft=1.;
          if(encoded<1.)soft=clamp((exp2(encoded*log2(1.+lens.w))-1.-reach)/max(size*share,1e-4),0.,1.);
          return soft*clamp(reach/max(size,1e-4)*2.-.3,0.,1.);
        }
        """;
    private const string GlowFragment=SpriteFragment+"""

        void main(){
          float falloff=1.-dot(corner,corner);
          float soft=visible(.1);
          if(falloff<=0.||soft<=0.)discard;
          result=vec4(tint.rgb*(tint.a*falloff*falloff*soft*sun.w),0.);
        }
        """;
    private const string SmokeFragment=SpriteFragment+"""

        float puffNoise(vec2 at){
          vec2 cell=floor(at);
          vec2 f=at-cell;
          f=f*f*(3.-2.*f);
          vec2 stride=vec2(127.1,311.7);
          vec4 corners=fract(sin(vec4(dot(cell,stride),dot(cell+vec2(1.,0.),stride),dot(cell+vec2(0.,1.),stride),dot(cell+1.,stride)))*43758.5453);
          return mix(mix(corners.x,corners.y,f.x),mix(corners.z,corners.w,f.x),f.y);
        }
        void main(){
          float falloff=1.-dot(corner,corner);
          float soft=visible(.5);
          if(falloff<=0.||soft<=0.)discard;
          float angle=sizeAndAngle.y;
          float s=sin(angle),c=cos(angle);
          vec2 turned=vec2(corner.x*c-corner.y*s,corner.x*s+corner.y*c);
          float wisp=puffNoise(turned*2.2+angle*17.)*.6+puffNoise(turned*5.1+angle*31.)*.4;
          float amount=clamp(tint.a*soft*smoothstep(0.,.7,falloff*(.55+.9*wisp)),0.,1.);
          if(amount<=.002)discard;
          vec3 toward=towardLight.w>0.?vec3(0.,0.,-1.):-normalize(eye);
          vec3 normal=vec3(corner,0.)+toward*sqrt(falloff);
          float wrapped=clamp((dot(normal,towardLight.xyz)+.6)/1.6,0.,1.);
          result=vec4(tint.rgb*(ambient.rgb+sun.rgb*wrapped)*amount,amount);
        }
        """;
    /// <summary>煙と炎の箱。箱の奥の面だけを描き、視線をたどる。式は、Windows 版の GasPSMain と同じ。</summary>
    private const string FogVertex="""
        #version 300 es
        uniform mat4 view;
        uniform vec4 lens;
        uniform vec4 towardLight;
        uniform vec4 center;
        uniform vec4 size;
        out vec3 at;
        flat out vec3 outward;
        void main(){
          int face=gl_VertexID/6,corner=gl_VertexID%6;
          float across=corner==1||corner==2||corner==4?.5:-.5;
          float up=corner==2||corner==4||corner==5?.5:-.5;
          float side=(face&1)!=0?.5:-.5;
          vec3 local=vec3(across,up,side);
          outward=vec3(0.,0.,side);
          if(face/2==0){local=vec3(side,across,up);outward=vec3(side,0.,0.);}
          if(face/2==1){local=vec3(across,side,up);outward=vec3(0.,side,0.);}
          at=center.xyz+local*size.xyz;
          vec3 eye=(view*vec4(at,1.)).xyz;
          // towardLight.w は 0 か 1。条件の式で選ぶと、NVIDIA のドライバーが最初の翻訳で遠近の割り戻しを落とし、箱が消える。
          gl_Position=vec4(eye.xy*lens.xy,0.,mix(eye.z,1.,towardLight.w));
        }
        """;
    /// <summary>視線が箱の中を通る範囲。煙と水で使う。</summary>
    private const string FogPath="""
        #version 300 es
        precision highp float;
        in vec3 at;
        flat in vec3 outward;
        uniform highp sampler2D sceneDepth;
        uniform highp sampler3D fogCells;
        uniform mat4 view;
        uniform vec4 lens;
        uniform vec4 towardLight;
        uniform vec4 sun;
        uniform vec4 ambient;
        uniform vec4 center;
        uniform vec4 size;
        uniform vec4 smoke;
        out vec4 result;
        vec3 ray,last,back;
        float first,span;
        // 奥の面から手前へ戻る長さで、first から span まで。
        void traceBox(){
          bool parallel=towardLight.w>0.;
          ray=normalize(parallel?vec3(view[0].z,view[1].z,view[2].z):at);
          if(dot(ray,outward)<=0.)discard;
          // 奥の面から手前へ戻る向きで、箱に入る点を求める。
          last=(at-center.xyz)/size.xyz;
          back=-ray/size.xyz;
          vec3 inverted=1./mix(back,vec3(1e-7),lessThan(abs(back),vec3(1e-7)));
          vec3 leave=max((-.5-last)*inverted,(.5-last)*inverted);
          float ahead=dot(at,ray);
          span=min(leave.x,min(leave.y,leave.z));
          if(!parallel)span=min(span,ahead);
          float encoded=texelFetch(sceneDepth,ivec2(gl_FragCoord.xy),0).r;
          first=0.;
          if(encoded<1.)first=max(ahead-(exp2(encoded*log2(1.+lens.w))-1.),0.);
          if(span<=first)discard;
        }

        """;
    private const string FogFragment=FogPath+"""
        void main(){
          traceBox();
          float width=(span-first)/64.;
          float noise=fract(52.9829189*fract(dot(gl_FragCoord.xy,vec2(.06711056,.00583715))));
          float cosine=dot((view*vec4(ray,0.)).xyz,towardLight.xyz);
          float base=max(1.1225-.7*cosine,1e-3);
          vec3 sunColor=sun.rgb*(.8775/(4.*3.14159265*base*sqrt(base))*2.);
          vec3 sum=vec3(0.);
          float kept=1.;
          // 手前から奥へたどる。
          for(int index=0;index<64;index++){
            vec3 place=last+back*(span-(float(index)+noise)*width)+.5;
            // 箱の天井と横の面では薄くして、煙が平らに切れて見えないようにする。
            vec3 side=min(place,1.-place);
            float edge=smoothstep(0.,.12,min(min(side.x,side.z),1.-place.y));
            vec3 gas=textureLod(fogCells,place,0.).rgb*vec3(edge,edge,1.);
            float passes=exp(-gas.x*width);
            vec3 light=ambient.rgb*(.35+.65*gas.z)+sunColor*gas.z;
            float hot=clamp(gas.y,0.,1.);
            vec3 flame=mix(vec3(1.,.13,.01),vec3(1.,.55,.18),smoothstep(.15,.8,hot))*(hot*hot*center.w*sun.w);
            sum+=kept*(smoke.rgb*light*(1.-passes)+flame*width);
            kept*=passes;
            if(kept<.01)break;
          }
          result=vec4(sum,1.-kept);
        }
        """;
    /// <summary>水の箱。水の量が半分になる所を水面とする。奥の絵は、まげずに透かす。式は、ブラウザー版と同じ。</summary>
    private const string LiquidFragment=FogPath+"""
        float fillAt(vec3 place){return textureLod(fogCells,place,0.).r;}
        void main(){
          traceBox();
          float width=(span-first)/96.;
          float noise=fract(52.9829189*fract(dot(gl_FragCoord.xy,vec2(.06711056,.00583715))));
          float depth=0.,hit=-1.;
          bool wasInside=true;
          for(int index=0;index<96;index++){
            float from=span-(float(index)+noise)*width;
            bool inside=fillAt(last+back*from+.5)>.5;
            if(inside&&!wasInside&&hit<0.){
              // 最初に水へ入る所を、細かく探す。
              float dry=from+width;
              hit=from;
              for(int halving=0;halving<6;halving++){
                float middle=(dry+hit)*.5;
                if(fillAt(last+back*middle+.5)>.5)hit=middle;else dry=middle;
              }
            }
            if(inside)depth+=width;
            wasInside=inside;
          }
          if(depth<=0.)discard;
          float opacity=1.-exp(-center.w*depth);
          // 水の中から見ているときは、面がないので、濁りだけを足す。
          if(hit<0.){result=vec4(smoke.rgb*ambient.rgb*opacity,opacity);return;}
          vec3 place=last+back*hit+.5;
          vec3 side=1./vec3(textureSize(fogCells,0));
          vec3 slope=vec3(
            fillAt(place-vec3(side.x,0.,0.))-fillAt(place+vec3(side.x,0.,0.)),
            fillAt(place-vec3(0.,side.y,0.))-fillAt(place+vec3(0.,side.y,0.)),
            fillAt(place-vec3(0.,0.,side.z))-fillAt(place+vec3(0.,0.,side.z)))/(side*size.xyz);
          vec3 normal=normalize(slope-ray*1e-5);
          normal=normalize(normal-ray*max(.02+dot(normal,ray),0.));
          float fresnel=.02+.98*pow(1.-clamp(-dot(normal,ray),0.,1.),5.);
          vec3 seen=(view*vec4(normal,0.)).xyz;
          vec3 halfway=normalize(towardLight.xyz-(view*vec4(ray,0.)).xyz);
          float lit=clamp(dot(seen,towardLight.xyz),0.,1.);
          float shine=(.02+.98*pow(1.-clamp(dot(halfway,towardLight.xyz),0.,1.),5.))*pow(clamp(dot(seen,halfway),0.,1.),400.)*16.*lit;
          vec3 light=smoke.rgb*opacity*(ambient.rgb+sun.rgb*lit);
          result=vec4(light*(1.-fresnel)+ambient.rgb*fresnel+sun.rgb*shine*3.14159265,1.-(1.-opacity)*(1.-fresnel));
        }
        """;
    private const string CoverVertex="""
        #version 300 es
        void main(){gl_Position=vec4(vec2((gl_VertexID<<1)&2,gl_VertexID&2)*2.-1.,0.,1.);}
        """;
    /// <summary>集めた画像の rgb は足す光、a は後ろの色が通る割合。場面の色は対数で書いてあるので、戻してから合わせる。</summary>
    private const string CombineFragment="""
        #version 300 es
        precision highp float;
        uniform highp sampler2D sceneColor;
        uniform highp sampler2D gathered;
        out vec4 result;
        void main(){
          ivec2 at=ivec2(gl_FragCoord.xy);
          vec4 encoded=texelFetch(sceneColor,at,0);
          vec4 extra=texelFetch(gathered,at,0);
          result=encoded;
          // 何も描いていない所は、1 ビットも変えない。
          if(extra!=vec4(0.,0.,0.,1.)){
            vec3 color=(exp2(encoded.rgb*16.)-1.)/256.*extra.a+extra.rgb;
            result.rgb=log2(1.+256.*max(color,vec3(0.)))/16.;
          }
        }
        """;
    /// <summary>頂点の計算だけを使うときの、何もしない後半。</summary>
    private const string EmptyFragment="""
        #version 300 es
        precision mediump float;
        out vec4 result;
        void main(){result=vec4(0.);}
        """;

    /// <summary>新しい画面で使い始める。前の GL の物は、もうない。</summary>
    internal void Start(){
        this.Forget();
        this.Places.Clear();
        this.Kernels.Clear();
        this.Makers.Clear();
        this.Shapes.Clear();
        this.Width=this.Height=0;
        this.GatherTexture=this.GatherFramebuffer=this.ResultTexture=this.ResultFramebuffer=0;
        this.Combine=0;
        this.Mesh=default;
        this.Fog=this.Liquid=default;
        int[]Value=[0,0,0,0];
        GL.GlGetIntegerv(GL3.GlMajorVersion,Value,0);
        GL.GlGetIntegerv(GL3.GlMinorVersion,Value,1);
        this.HasCompute=Value[0]>3||Value[0]==3&&Value[1]>=1;
        if(this.HasCompute){
            GL.GlGetIntegerv(GL31.GlMaxShaderStorageBufferBindings,Value,2);
            GL.GlGetIntegerv(GL31.GlMaxComputeShaderStorageBlocks,Value,3);
            this.HasCompute=Value[2]>ArgsSlot&&Value[3]>=BlocksPerKernel;
        }
        this.CanGather=true;
        this.Parameters=MakeBuffer();
        this.Given=MakeBuffer();
        int[]Id=[0];
        GL3.GlGenVertexArrays(1,Id,0);
        this.VertexArray=Id[0];
        this.GivenTexture=MakeTexture(GL.GlNearest);
    }
    /// <summary>試験で、計算機能のない機材と同じ道を通す。</summary>
    internal void UseVertexOnly()=>this.HasCompute=false;

    protected override bool CanRun(EffectProgram Program){
        if(this.HasCompute||Program.IsStill&&!Program.Drawings.Any(static Item=>Item.Look==EffectLook.Ribbon)){ return true; }
        this.Report(Program.Name,"needs OpenGL ES 3.1 compute shaders with 6 storage buffer bindings. Write a stage with [EffectLoop], and no ribbons, for devices without them.");
        return false;
    }
    private void Report(string Name,string Reason){
        if(this.Reported.Add(Name)){ Console.Error.WriteLine($"The effect '{Name}' is not shown on this device: it {Reason}"); }
    }

    /// <summary>
    /// 粒を進め、場面の色と合わせる。戻り値は、画面に出す画像。粒がなければ <paramref name="Color"/> のまま。
    /// 場面を描いたすぐ後に、場面の描き先をつないだままで呼ぶ。不透明な形は、そこへ直接描く。
    /// </summary>
    /// <param name="Depth">場面の深度。対数で書いてある。</param>
    /// <param name="Filter">画面へ拡大するときの補い方。</param>
    internal int Draw(EffectBatch?Batch,in EffectView View,int Color,int Depth,int Width,int Height,int Filter){
        if(Batch is null&&this.Places.Count==0||!this.CanGather){ return Color; }
        var Drawings=this.Record(Batch);
        if(Drawings.Count==0){ return Color; }
        this.DrawMeshes(Drawings,in View,Width,Height);
        if(Drawings.All(static Item=>Item.Look==EffectLook.Mesh)||!this.EnsureTargets(Width,Height,Filter)){ return Color; }
        this.Gather(Drawings,in View,Depth);
        GL.GlBindFramebuffer(GL.GlFramebuffer,this.ResultFramebuffer);
        GL.GlUseProgram(this.Combine);
        Bind(GL.GlTexture0,Color);
        Bind(GL.GlTexture1,this.GatherTexture);
        GL.GlActiveTexture(GL.GlTexture0);
        GL.GlDrawArrays(GL.GlTriangles,0,3);
        GL3.GlBindVertexArray(0);
        return this.ResultTexture;
    }
    private void DrawMeshes(IReadOnlyList<Shown>Drawings,in EffectView View,int Width,int Height){
        if(!Drawings.Any(static Item=>Item.Look==EffectLook.Mesh)){ return; }
        if(this.Mesh.Program==0){ this.Mesh=LookOf(MeshVertex,MeshFragment); }
        GL.GlViewport(0,0,Width,Height);
        GL.GlEnable(GL.GlDepthTest);
        GL3.GlBindVertexArray(this.VertexArray);
        this.UseLook(in this.Mesh,in View);
        foreach(var Shown in Drawings){
            if(Shown.Look!=EffectLook.Mesh){ continue; }
            var Place=this.Places[Shown.Storage];
            BindParticles(Place.Drawn[Shown.Drawing],0,0);
            GL.GlBindBuffer(GL.GlArrayBuffer,this.ShapeOf(Shown.Shape!));
            for(var Slot=3;Slot<5;Slot++){
                GL.GlEnableVertexAttribArray(Slot);
                GL.GlVertexAttribPointer(Slot,3,GL.GlFloat,false,EffectShape.PointFloats*WordBytes,(Slot-3)*3*WordBytes);
            }
            DrawAll(Place,in Shown,Shown.Shape!.Corners);
        }
        FreeSlots(5);
        GL3.GlBindVertexArray(0);
        GL.GlDisable(GL.GlDepthTest);
    }
    private int ShapeOf(EffectShape Shape){
        if(!this.Shapes.TryGetValue(Shape,out var Id)){
            Id=MakeBuffer();
            this.Upload(GL.GlArrayBuffer,Id,MemoryMarshal.Cast<float,uint>(Shape.Points));
            this.Shapes.Add(Shape,Id);
        }
        return Id;
    }
    /// <summary>粒 1 つ分の値を、頂点の計算の <paramref name="First"/> 番からの 3 つにつなぐ。</summary>
    /// <param name="Skip">読み始めを、何粒ずらすか。</param>
    private static void BindParticles(int Buffer,int First,int Skip){
        GL.GlBindBuffer(GL.GlArrayBuffer,Buffer);
        for(var Slot=0;Slot<3;Slot++){
            GL.GlEnableVertexAttribArray(First+Slot);
            GL3.GlVertexAttribDivisor(First+Slot,1);
            GL.GlVertexAttribPointer(First+Slot,4,GL.GlFloat,false,SpriteBytes,Skip*SpriteBytes+Slot*4*WordBytes);
        }
    }
    private static void FreeSlots(int Count){
        for(var Slot=0;Slot<Count;Slot++){
            GL3.GlVertexAttribDivisor(Slot,0);
            GL.GlDisableVertexAttribArray(Slot);
        }
    }
    private static void DrawAll(Buffers Place,in Shown Shown,int Corners){
        if(Place.Count>=0){
            GL3.GlDrawArraysInstanced(GL.GlTriangles,0,Corners,Place.Count);
        }else{
            GL.GlBindBuffer(GL31.GlDrawIndirectBuffer,Place.Args);
            GL31.GlDrawArraysIndirect(GL.GlTriangles,Shown.ArgsWord*WordBytes);
        }
    }
    private void Gather(IReadOnlyList<Shown>Drawings,in EffectView View,int Depth){
        foreach(var Shown in Drawings){
            if(Shown.Fog is { } Fog){ this.CopyFog(this.Places[Shown.Storage],Shown.Storage.Program,in Fog); }
        }
        GL.GlBindFramebuffer(GL.GlFramebuffer,this.GatherFramebuffer);
        GL.GlViewport(0,0,this.Width,this.Height);
        GL.GlDisable(GL.GlDepthTest);
        GL.GlClearColor(0,0,0,1);
        GL.GlClear(GL.GlColorBufferBit);
        GL.GlEnable(GL.GlBlend);
        GL.GlBlendFuncSeparate(GL.GlOne,GL.GlOneMinusSrcAlpha,GL.GlZero,GL.GlOneMinusSrcAlpha);
        Bind(GL.GlTexture0,Depth);
        GL3.GlBindVertexArray(this.VertexArray);
        foreach(var Shown in Drawings){
            if(Shown.Look==EffectLook.Mesh){ continue; }
            if(Shown.Fog is { } Fog){
                this.DrawFog(this.Places[Shown.Storage],this.BoxLook(Shown.Look),in Fog,in View);
                continue;
            }
            var Used=Shown.Look switch{ EffectLook.Smoke=>this.Smoke,EffectLook.Ribbon=>this.Ribbon,_=>this.Glow };
            this.UseLook(in Used,in View);
            var Place=this.Places[Shown.Storage];
            BindParticles(Place.Drawn[Shown.Drawing],0,0);
            // 帯は、次の点も読む。
            if(Shown.Look==EffectLook.Ribbon){ BindParticles(Place.Drawn[Shown.Drawing],3,1); }
            DrawAll(Place,in Shown,6);
            FreeSlots(6);
        }
        GL.GlDisable(GL.GlBlend);
    }
    /// <summary>計算した目の値を、立体の画像に写す。画素の計算から置き場を読めない機材があるためである。</summary>
    private void CopyFog(Buffers Place,EffectProgram Program,in EffectFogPlace Fog){
        var Key=(Fog.Drawing,Fog.Box.Slot);
        var Box=Fog.Box;
        GL.GlActiveTexture(GL.GlTexture1);
        if(!Place.Fogs.TryGetValue(Key,out var Known)||(Known.CountR,Known.CountU,Known.CountF)!=(Box.CountR,Box.CountU,Box.CountF)){
            if(Known.Texture!=0){ GL.GlDeleteTextures(1,[Known.Texture],0); }
            Known=(MakeTexture(GL.GlLinear,GL3.GlTexture3d),Box.CountR,Box.CountU,Box.CountF);
            GL.GlTexParameteri(GL3.GlTexture3d,GL3.GlTextureWrapR,GL.GlClampToEdge);
            GL3.GlTexImage3D(GL3.GlTexture3d,0,GL3.GlRgba16f,Box.CountR,Box.CountU,Box.CountF,0,GL.GlRgba,GL3.GlHalfFloat,null);
            Place.Fogs[Key]=Known;
        }
        GL.GlBindTexture(GL3.GlTexture3d,Known.Texture);
        GL31.GlMemoryBarrier(GL31.GlPixelBufferBarrierBit);
        GL.GlBindBuffer(GL3.GlPixelUnpackBuffer,Place.Drawn[Fog.Drawing]);
        GL3.GlTexSubImage3D(GL3.GlTexture3d,0,0,0,0,Box.CountR,Box.CountU,Box.CountF,GL.GlRgba,GL3.GlHalfFloat,checked((int)(Fog.DrawnAt(Program)*WordBytes)));
        GL.GlBindBuffer(GL3.GlPixelUnpackBuffer,0);
    }
    private Look BoxLook(EffectLook Kind){
        static Look Make(string Fragment){
            var Made=LookOf(FogVertex,Fragment);
            GL.GlUniform1i(GL.GlGetUniformLocation(Made.Program,"fogCells"),1);
            return Made;
        }
        if(Kind==EffectLook.Liquid){
            if(this.Liquid.Program==0){ this.Liquid=Make(LiquidFragment); }
            return this.Liquid;
        }
        if(this.Fog.Program==0){ this.Fog=Make(FogFragment); }
        return this.Fog;
    }
    private void DrawFog(Buffers Place,Look Used,in EffectFogPlace Fog,in EffectView View){
        this.UseLook(in Used,in View);
        GL.GlActiveTexture(GL.GlTexture1);
        GL.GlBindTexture(GL3.GlTexture3d,Place.Fogs[(Fog.Drawing,Fog.Box.Slot)].Texture);
        var Program=Used.Program;
        GL.GlUniform4f(GL.GlGetUniformLocation(Program,"center"),Fog.Center.X,Fog.Center.Y,Fog.Center.Z,Fog.Strength);
        GL.GlUniform4f(GL.GlGetUniformLocation(Program,"size"),Fog.Size.X,Fog.Size.Y,Fog.Size.Z,0f);
        GL.GlUniform4f(GL.GlGetUniformLocation(Program,"smoke"),Fog.Color.X,Fog.Color.Y,Fog.Color.Z,0f);
        GL.GlDrawArrays(GL.GlTriangles,0,36);
    }
    private void UseLook(in Look Used,in EffectView View){
        GL.GlUseProgram(Used.Program);
        var M=View.View;
        GL.GlUniformMatrix4fv(Used.View,1,false,[M.M11,M.M12,M.M13,M.M14,M.M21,M.M22,M.M23,M.M24,M.M31,M.M32,M.M33,M.M34,M.M41,M.M42,M.M43,M.M44],0);
        GL.GlUniform4f(Used.Lens,View.Lens.X,View.Lens.Y,View.Lens.Z,View.Lens.W);
        var Parallel=0f;
        if(View.IsParallel){ Parallel=1f; }
        GL.GlUniform4f(Used.TowardLight,View.TowardLight.X,View.TowardLight.Y,View.TowardLight.Z,Parallel);
        GL.GlUniform4f(Used.Sun,View.Sun.X,View.Sun.Y,View.Sun.Z,View.Exposure);
        GL.GlUniform4f(Used.Ambient,View.Ambient.X,View.Ambient.Y,View.Ambient.Z,0f);
    }

    protected override void Open(in EffectSizes Sizes,bool IsNew,bool IsGrown){
        if(IsNew){
            this.Places.Add(this.Current,new(this.Current.Program.Drawings.Length));
        }
        this.Place=this.Places[this.Current];
        if(this.HasCompute){
            if(IsNew){
                this.Place.Data=MakeStorage(Sizes.DataWords);
                this.Place.DataBytes=checked((int)(Sizes.DataWords*WordBytes));
            }
            if(IsGrown){
                ReleaseBuffers(this.Place.Cells,this.Place.Args);
                this.Place.Cells=MakeStorage(Sizes.CellWords);
                this.Place.Args=MakeStorage(Sizes.ArgWords);
            }
        }
        if(IsGrown){
            ReleaseBuffers(this.Place.Drawn);
            for(var Index=0;Index<this.Place.Drawn.Length;Index++){ this.Place.Drawn[Index]=MakeStorage(Sizes.DrawnWordsOf(Index)); }
        }
        if(this.HasCompute){
            GL3.GlBindBufferBase(GL31.GlShaderStorageBuffer,DataSlot,this.Place.Data);
            GL3.GlBindBufferBase(GL31.GlShaderStorageBuffer,CellsSlot,this.Place.Cells);
            GL3.GlBindBufferBase(GL31.GlShaderStorageBuffer,ArgsSlot,this.Place.Args);
            GL3.GlBindBufferBase(GL3.GlUniformBuffer,0,this.Parameters);
            this.UseDrawn(0);
        }
    }
    protected override void Close(Storage Storage){
        this.Places.Remove(Storage,out var Old);
        ReleaseBuffers(Old!.Data,Old.Cells,Old.Args);
        ReleaseBuffers(Old.Drawn);
        ReleaseBuffers([..Old.Kept.Values]);
        foreach(var Fog in Old.Fogs.Values){ GL.GlDeleteTextures(1,[Fog.Texture],0); }
    }
    public override void UseGiven(ReadOnlySpan<uint>Words){
        this.Upload(GL31.GlShaderStorageBuffer,this.Given,Words);
        GL3.GlBindBufferBase(GL31.GlShaderStorageBuffer,GivenSlot,this.Given);
    }
    public override void UseDrawn(int Drawing)=>GL3.GlBindBufferBase(GL31.GlShaderStorageBuffer,DrawnSlot,this.Place.Drawn[Drawing]);
    public override void Run(EffectKernel Kernel,in EffectPlan Plan,uint Groups){
        this.Use(Kernel,in Plan);
        GL31.GlDispatchCompute((int)Groups,1,1);
        GL31.GlMemoryBarrier(Barriers);
    }
    public override void RunIndirect(EffectKernel Kernel,in EffectPlan Plan,uint ArgsWord){
        this.Use(Kernel,in Plan);
        GL.GlBindBuffer(GL31.GlDispatchIndirectBuffer,this.Place.Args);
        GL31.GlDispatchComputeIndirect(ArgsWord*WordBytes);
        GL31.GlMemoryBarrier(Barriers);
    }
    public override void Keep(int Slot){
        if(!this.Place.Kept.TryGetValue(Slot,out var Copy)){
            Copy=MakeStorage((uint)this.Place.DataBytes/WordBytes);
            this.Place.Kept.Add(Slot,Copy);
        }
        this.CopyData(this.Place.Data,Copy);
    }
    public override void Return(int Slot)=>this.CopyData(this.Place.Kept[Slot],this.Place.Data);
    private void CopyData(int From,int To){
        GL31.GlMemoryBarrier(GL31.GlBufferUpdateBarrierBit);
        GL.GlBindBuffer(GL3.GlCopyReadBuffer,From);
        GL.GlBindBuffer(GL3.GlCopyWriteBuffer,To);
        GL3.GlCopyBufferSubData(GL3.GlCopyReadBuffer,GL3.GlCopyWriteBuffer,0,0,this.Place.DataBytes);
    }
    private void Use(EffectKernel Kernel,in EffectPlan Plan){
        if(!this.Kernels.TryGetValue(Kernel.Key,out var Program)){
            Program=Link(Kernel.Name,(GL31.GlComputeShader,Kernel.Text));
            this.Kernels.Add(Kernel.Key,Program);
        }
        this.Upload(GL3.GlUniformBuffer,this.Parameters,MemoryMarshal.Cast<EffectPlan,uint>(new ReadOnlySpan<EffectPlan>(in Plan)));
        GL.GlUseProgram(Program);
    }

    protected override void Prepare(EffectWork Work){
        if(this.HasCompute){
            base.Prepare(Work);
            return;
        }
        // 計算機能がないので、頂点の計算で描く物を作る。煙は、奥から並べずに描く。
        this.Place.Count=Work.Born;
        if(Work.Born==0){ return; }
        GL.GlActiveTexture(GL.GlTexture0);
        GL.GlBindTexture(GL.GlTexture2d,this.GivenTexture);
        var Height=(Work.Rows.Length+4*GivenWidth-1)/(4*GivenWidth);
        GL.GlTexImage2D(GL.GlTexture2d,0,GL3.GlRgba32ui,GivenWidth,Height,0,GL3.GlRgbaInteger,GL.GlUnsignedInt,this.Fill(Work.Rows,Height*GivenWidth*4));
        var Plan=this.Current.Schedule.PlanOf(Work);
        var Values=MemoryMarshal.Cast<EffectPlan,int>(new ReadOnlySpan<EffectPlan>(in Plan)).ToArray();
        GL3.GlBindVertexArray(0);
        GL.GlEnable(GL3.GlRasterizerDiscard);
        for(var Index=0;Index<this.Place.Drawn.Length;Index++){
            var Drawing=this.Current.Program.Drawings[Index];
            var (Program,Parameters)=this.MakerOf(Drawing);
            GL.GlUseProgram(Program);
            GL3.GlUniform4uiv(Parameters,Values.Length/4,Values,0);
            GL3.GlBindBufferBase(GL3.GlTransformFeedbackBuffer,0,this.Place.Drawn[Index]);
            GL3.GlBeginTransformFeedback(GL.GlPoints);
            GL.GlDrawArrays(GL.GlPoints,0,Work.Born);
            GL3.GlEndTransformFeedback();
        }
        GL3.GlBindBufferBase(GL3.GlTransformFeedbackBuffer,0,0);
        GL.GlDisable(GL3.GlRasterizerDiscard);
    }
    private (int Program,int Parameters)MakerOf(EffectDrawing Drawing){
        if(this.Makers.TryGetValue(Drawing.Draw.Key,out var Known)){ return Known; }
        var Program=Link(Drawing.Draw.Name,true,(GL.GlVertexShader,Drawing.VertexText),(GL.GlFragmentShader,EmptyFragment));
        Known=(Program,GL.GlGetUniformLocation(Program,"Params"));
        GL.GlUseProgram(Program);
        GL.GlUniform1i(GL.GlGetUniformLocation(Program,"GivenWords"),0);
        this.Makers.Add(Drawing.Draw.Key,Known);
        return Known;
    }

    /// <summary>粒を集める画像と、合わせた画像を用意する。小数の画像に描けない機材では、効果を出さない。</summary>
    private bool EnsureTargets(int Width,int Height,int Filter){
        if(this.Combine==0){
            this.Glow=LookOf(SpriteVertex,GlowFragment);
            this.Smoke=LookOf(SpriteVertex,SmokeFragment);
            this.Ribbon=LookOf(RibbonVertex,GlowFragment);
            this.Combine=Link("Combine",(GL.GlVertexShader,CoverVertex),(GL.GlFragmentShader,CombineFragment));
            GL.GlUseProgram(this.Combine);
            GL.GlUniform1i(GL.GlGetUniformLocation(this.Combine,"sceneColor"),0);
            GL.GlUniform1i(GL.GlGetUniformLocation(this.Combine,"gathered"),1);
        }
        if(this.Width==Width&&this.Height==Height&&this.Filter==Filter){ return true; }
        if(this.GatherTexture!=0){
            GL.GlDeleteTextures(2,[this.GatherTexture,this.ResultTexture],0);
            GL.GlDeleteFramebuffers(2,[this.GatherFramebuffer,this.ResultFramebuffer],0);
        }
        (this.Width,this.Height,this.Filter)=(Width,Height,Filter);
        GL.GlActiveTexture(GL.GlTexture0);
        this.GatherTexture=MakeTexture(GL.GlNearest);
        GL.GlTexImage2D(GL.GlTexture2d,0,GL3.GlRgba16f,Width,Height,0,GL.GlRgba,GL3.GlHalfFloat,null);
        this.GatherFramebuffer=MakeFramebuffer(this.GatherTexture);
        this.CanGather=GL.GlCheckFramebufferStatus(GL.GlFramebuffer)==GL.GlFramebufferComplete;
        this.ResultTexture=MakeTexture(Filter);
        GL.GlTexImage2D(GL.GlTexture2d,0,GL.GlRgba,Width,Height,0,GL.GlRgba,GL.GlUnsignedByte,null);
        this.ResultFramebuffer=MakeFramebuffer(this.ResultTexture);
        if(!this.CanGather){ this.Report("*","needs a floating-point render target (EXT_color_buffer_half_float)."); }
        return this.CanGather;
    }
    private static Look LookOf(string Vertex,string Fragment){
        var Program=Link("Sprites",(GL.GlVertexShader,Vertex),(GL.GlFragmentShader,Fragment));
        GL.GlUseProgram(Program);
        GL.GlUniform1i(GL.GlGetUniformLocation(Program,"sceneDepth"),0);
        int Find(string Name)=>GL.GlGetUniformLocation(Program,Name);
        return new(Program,Find("view"),Find("lens"),Find("towardLight"),Find("sun"),Find("ambient"));
    }
    private static void Bind(int Unit,int Texture){
        GL.GlActiveTexture(Unit);
        GL.GlBindTexture(GL.GlTexture2d,Texture);
    }
    private static int MakeTexture(int Filter,int Kind=GL.GlTexture2d){
        int[]Id=[0];
        GL.GlGenTextures(1,Id,0);
        GL.GlBindTexture(Kind,Id[0]);
        GL.GlTexParameteri(Kind,GL.GlTextureMinFilter,Filter);
        GL.GlTexParameteri(Kind,GL.GlTextureMagFilter,Filter);
        GL.GlTexParameteri(Kind,GL.GlTextureWrapS,GL.GlClampToEdge);
        GL.GlTexParameteri(Kind,GL.GlTextureWrapT,GL.GlClampToEdge);
        return Id[0];
    }
    private static int MakeFramebuffer(int Texture){
        int[]Id=[0];
        GL.GlGenFramebuffers(1,Id,0);
        GL.GlBindFramebuffer(GL.GlFramebuffer,Id[0]);
        GL.GlFramebufferTexture2D(GL.GlFramebuffer,GL.GlColorAttachment0,GL.GlTexture2d,Texture,0);
        return Id[0];
    }
    private static int MakeBuffer(){
        int[]Id=[0];
        GL.GlGenBuffers(1,Id,0);
        return Id[0];
    }
    private static int MakeStorage(uint Words){
        var Id=MakeBuffer();
        GL.GlBindBuffer(GL.GlArrayBuffer,Id);
        GL.GlBufferData(GL.GlArrayBuffer,checked((int)(Words*WordBytes)),null,GL3.GlDynamicCopy);
        return Id;
    }
    private static void ReleaseBuffers(params int[]Ids)=>GL.GlDeleteBuffers(Ids.Length,Ids,0);
    private void Upload(int Target,int Id,ReadOnlySpan<uint>Values){
        GL.GlBindBuffer(Target,Id);
        GL.GlBufferData(Target,Values.Length*WordBytes,this.Fill(Values,Values.Length),GL.GlStreamDraw);
    }
    /// <summary>GL へ渡すための、Java の側の置き場に写す。</summary>
    /// <param name="Room">置き場に要る語の数。<paramref name="Values"/> より後ろは、読まれない。</param>
    private ByteBuffer Fill(ReadOnlySpan<uint>Values,int Room){
        if(this.Words.Length<Room){
            this.Words=new int[Room*2];
            this.Bytes?.Dispose();
            this.Bytes=ByteBuffer.AllocateDirect(this.Words.Length*WordBytes)!;
            this.Bytes.Order(ByteOrder.NativeOrder()!);
        }
        MemoryMarshal.Cast<uint,int>(Values).CopyTo(this.Words);
        using var Target=this.Bytes!.AsIntBuffer()!;
        Target.Put(this.Words,0,Values.Length);
        return this.Bytes;
    }
    private static int Link(string Name,params (int Type,string Source)[]Parts)=>Link(Name,false,Parts);
    private static int Link(string Name,bool Capture,params (int Type,string Source)[]Parts){
        var Program=GL.GlCreateProgram();
        int[]Ok=[0];
        foreach(var (Type,Source) in Parts){
            var Shader=GL.GlCreateShader(Type);
            GL.GlShaderSource(Shader,Source);
            GL.GlCompileShader(Shader);
            GL.GlGetShaderiv(Shader,GL.GlCompileStatus,Ok,0);
            if(Ok[0]==0){ throw new InvalidOperationException($"The effect step '{Name}' does not compile. {GL.GlGetShaderInfoLog(Shader)}"); }
            GL.GlAttachShader(Program,Shader);
            GL.GlDeleteShader(Shader);
        }
        if(Capture){ GL3.GlTransformFeedbackVaryings(Program,["Made0","Made1","Made2"],GL3.GlInterleavedAttribs); }
        GL.GlLinkProgram(Program);
        GL.GlGetProgramiv(Program,GL.GlLinkStatus,Ok,0);
        if(Ok[0]==0){ throw new InvalidOperationException($"The effect step '{Name}' does not link. {GL.GlGetProgramInfoLog(Program)}"); }
        return Program;
    }
}
