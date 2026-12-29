using Android.Opengl;
using System.Diagnostics;
using Java.Nio;
using Javax.Microedition.Khronos.Opengles;
using EGLConfig=Javax.Microedition.Khronos.Egl.EGLConfig;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using System.Numerics;
using GL=Android.Opengl.GLES20;
using GL3=Android.Opengl.GLES30;

namespace CSharpGameEngine.Runtime.Android;

/// <param name="Density">160 分の 1 インチが何画素になるか。</param>
internal sealed class GameSurface(float Density):Java.Lang.Object,GLSurfaceView.IRenderer {
    private const int ShadowSize=1024;
    private readonly record struct MeshBuffers(int VertexArray,int VertexBuffer,int IndexBuffer,int IndexCount,int IndexType,DirectionalShadowProjection.MeshBounds Bounds) {
        internal void Draw(){
            GL3.GlBindVertexArray(this.VertexArray);
            GL.GlDrawElements(GL.GlTriangles,this.IndexCount,this.IndexType,0);
        }
        internal void Delete(){
            GL3.GlDeleteVertexArrays(1,[this.VertexArray],0);
            GL.GlDeleteBuffers(2,[this.VertexBuffer,this.IndexBuffer],0);
        }
    }
    private readonly Dictionary<int,MeshBuffers> Buffers=[];
    private readonly float[] MatrixData=new float[16];
    private readonly AdaptiveRenderResolution Resolution=new();
    private AndroidGpuFrameTiming? GpuTiming;
    private readonly PortableVirtualShadowPages VirtualShadows=new();
    private readonly AndroidEffects Effects=new();
    private readonly AndroidScreenUi ScreenUi=new();
    /// <summary>画面に出す画像。粒があるときは、粒を合わせた後の画像。</summary>
    private int FinalColor;
    private PortableScene? Scene;
    private int Geometry,Sky,Display,Framebuffer,Color,Depth,Width,Height;
    private int RenderWidth,RenderHeight;
    /// <summary>粗く描くときの大きさ。使わないときは無効な値。</summary>
    private PixelLookSettings PixelLookSettings;
    private int ColorLevels;
    /// <summary>投影の縦横比を決める大きさ。粗く描くときは画面ではなく粗い画面。</summary>
    private (int Width,int Height)ViewSize=>this.PixelLookSettings.IsEnabled?(this.PixelLookSettings.Width,this.PixelLookSettings.Height):(this.Width,this.Height);
    private bool HasHdrFrame;
    private int DisplayCacheFramebuffer,DisplayCacheColor;
    private bool CanCacheDisplay,HasDisplayFrame;
    private long LastFrameTimestamp;
    private int Model,Tint,Lens,GridPose,Grid,GridColor,SubGridColor,TowardLight,Sun,Ambient;
    private int LowerAmbient,WorldUp;
    private int SkyRadiance,SkyLens,DisplayMode,DisplayLevels;
    private int ShadowProgram,ShadowFramebuffer,ShadowTexture,ShadowModel,ShadowProjection;
    private int LightProjection,ShadowBias,ShadowSampler;
    private int VirtualShadowFramebuffer,VirtualShadowTexture,VirtualProjection,VirtualBias,VirtualSlots,VirtualSampler;
    private int DetailProjection,DetailBias,DetailSlots;
    private int Parallel,ReceiverParallel,OcclusionParallel;
    private int ReceiverProgram,ReceiverModel,ReceiverLens,ReceiverTexture,ReceiverFramebuffer,ReceiverWidth,ReceiverHeight;
    private int AmbientOcclusion,ReceiverSampler,OcclusionSampler;
    private int ReceiverNormal,OcclusionProgram,OcclusionLens,OcclusionSettings,OcclusionTexture,OcclusionFramebuffer;
    private PortableFrame? PreparedShadow;
    private PortableFrame? CoarseShadowFrame;
    private Matrix4x4 ShadowMatrix;
    private float NormalizedShadowBias=-1;
    private const string TransformNormal="""
        vec3 transformNormal(mat4 pose,vec3 normal){
          vec3 x=pose[0].xyz,y=pose[1].xyz,z=pose[2].xyz;
          vec3 yz=cross(y,z);
          vec3 transformed=normal.x*yz+normal.y*cross(z,x)+normal.z*cross(x,y);
          float magnitude=length(transformed);
          if(magnitude==0.) return vec3(0.);
          return transformed*((dot(x,yz)<0.?-1.:1.)/magnitude);
        }
        """;
    /// <summary>投影の値。lens は横と縦の倍率、近い面、遠い面。parallel が真なら正投影で、奥行きで割らずに画面へ写す。</summary>
    private const string LensSource="""
        uniform vec4 lens;
        uniform bool parallel;
        // 深度に使う距離。正投影では、広い画面の端も同じ奥行きになるよう、カメラの向きに測る。
        float viewDistance(vec3 eye){return parallel?max(eye.z,0.):length(eye);}
        """;
    private const string ProjectSource="""
        uniform vec4 lens;
        uniform bool parallel;
        vec4 project(vec3 eye){
          if(parallel)return vec4(eye.xy*lens.xy,(eye.z-lens.z)/lens.w-1.,1.);
          return vec4(eye.xy*lens.xy,eye.z-2.*lens.z,eye.z);
        }
        """;
    private static readonly string GeometryVertex=$$"""
        #version 300 es
        layout(location=0) in vec3 p;
        layout(location=1) in vec3 n;
        uniform mat4 model;
        uniform mat4 gridPose;
        uniform vec3 grid;
        uniform mat4 lightProjection;
        uniform mat4 virtualProjection;
        uniform mat4 detailProjection;
        {{ProjectSource}}
        uniform vec3 towardLight;
        out vec3 position;
        out float light;
        out vec3 gridPoint;
        out vec3 coarseShadowPosition;
        out vec3 virtualShadowPosition;
        out vec3 detailShadowPosition;
        out vec3 surfaceNormal;
        {{TransformNormal}}
        void main(){
          position=(model*vec4(p,1)).xyz;
          coarseShadowPosition=(lightProjection*vec4(position,1.)).xyz;
          virtualShadowPosition=(virtualProjection*vec4(position,1.)).xyz;
          detailShadowPosition=(detailProjection*vec4(position,1.)).xyz;
          gridPoint=grid.x>0.?(gridPose*vec4(p,1)).xyz:vec3(0.);
          surfaceNormal=transformNormal(model,n);
          light=max(0.,dot(surfaceNormal,towardLight));
          gl_Position=project(position);
        }
        """;
    private static readonly string GeometryFragment=$$"""
        #version 300 es
        precision highp float;
        in vec3 position;
        in float light;
        in vec3 gridPoint;
        in vec3 coarseShadowPosition;
        in vec3 virtualShadowPosition;
        in vec3 detailShadowPosition;
        in vec3 surfaceNormal;
        uniform vec4 tint;
        {{LensSource}}
        uniform vec3 grid;
        uniform vec3 gridColor;
        uniform vec3 subGridColor;
        uniform vec3 sun;
        uniform vec3 ambient;
        uniform vec3 lowerAmbient;
        uniform vec3 worldUp;
        uniform vec2 ambientOcclusion;
        uniform highp sampler2D receiverDepth;
        uniform highp sampler2D occlusion;
        uniform float shadowBias;
        uniform highp sampler2DShadow shadowMap;
        uniform highp sampler2DShadow virtualShadowMap;
        uniform float virtualBias;
        uniform float detailBias;
        const int pageSide={{VirtualShadowPageWindow.Side}};
        const int detailSide={{VirtualShadowPageWindow.DetailSide}};
        const int physicalSide={{VirtualShadowPageWindow.SlotsPerAxis}};
        const float pageTexels=float({{VirtualShadowPageWindow.PageTexels}});
        const float tileSize=float({{VirtualShadowPageWindow.TileSize}});
        const float gutter=float({{VirtualShadowPageWindow.Gutter}});
        uniform int virtualSlots[{{VirtualShadowPageWindow.SlotCount}}];
        uniform int detailSlots[detailSide*detailSide];
        out vec4 color;
        float gridLine(vec2 point,vec2 width,float halfLine){
          vec2 footprint=max(width,vec2(.000001));
          vec2 center=fract(point+.5)-.5;
          vec2 lower=max(center-.5*footprint,vec2(-halfLine));
          vec2 upper=min(center+.5*footprint,vec2(halfLine));
          vec2 covered=clamp((upper-lower)/footprint,0.,1.);
          vec2 line=mix(covered,vec2(2.*halfLine),smoothstep(vec2(.5),vec2(1.),footprint));
          return line.x+line.y-line.x*line.y;
        }
        float depthSlope(vec3 dx,vec3 dy,vec2 texel){
          float determinant=dx.x*dy.y-dx.y*dy.x;
          vec2 gradient=vec2(dx.z*dy.y-dx.y*dy.z,dx.x*dy.z-dx.z*dy.x);
          return dot(abs(gradient),texel)/max(abs(determinant),1e-12);
        }
        bool insideWindow(vec2 page,int side,float depth){
          return all(greaterThanEqual(page,vec2(0.))) && all(lessThan(page,vec2(float(side)))) && depth>=0. && depth<=1.;
        }
        int detailSlotAt(ivec2 cell){
          if(any(lessThan(cell,ivec2(0))) || any(greaterThanEqual(cell,ivec2(detailSide))))return 0;
          return detailSlots[cell.y*detailSide+cell.x];
        }
        float detailWeight(vec2 page){
          vec2 local=fract(page);
          vec2 edges=min(local,1.-local)*pageTexels;
          if(min(edges.x,edges.y)>=2.)return 1.;
          ivec2 cell=ivec2(page);
          float distanceToEdge=1.;
          if(detailSlotAt(cell+ivec2(-1,0))==0)distanceToEdge=min(distanceToEdge,local.x);
          if(detailSlotAt(cell+ivec2(1,0))==0)distanceToEdge=min(distanceToEdge,1.-local.x);
          if(detailSlotAt(cell+ivec2(0,-1))==0)distanceToEdge=min(distanceToEdge,local.y);
          if(detailSlotAt(cell+ivec2(0,1))==0)distanceToEdge=min(distanceToEdge,1.-local.y);
          return smoothstep(0.,2.,distanceToEdge*pageTexels);
        }
        float samplePage(vec3 projected,vec2 page,int slot,int side,vec3 dx,vec3 dy,float bias){
          float receiverBias=depthSlope(dx,dy,vec2(2./(float(side)*pageTexels)));
          int index=slot-1;
          vec2 tile=vec2(index%physicalSide,index/physicalSide)*tileSize;
          vec2 uv=(tile+gutter+fract(page)*pageTexels)/vec2(textureSize(virtualShadowMap,0));
          float compareDepth=log2(1.+clamp(projected.z-max(bias,receiverBias),0.,1.));
          return texture(virtualShadowMap,vec3(uv,compareDepth));
        }
        vec3 gridSurface(){
          vec3 point=gridPoint/max(grid.x,.001);
          vec3 normal=abs(cross(dFdx(point),dFdy(point)));
          vec3 widths=fwidth(point);
          bool alongX=normal.x>=normal.y && normal.x>=normal.z;
          bool alongY=normal.y>normal.x && normal.y>=normal.z;
          vec2 plane=alongX?point.yz:alongY?point.xz:point.xy;
          vec2 width=alongX?widths.yz:alongY?widths.xz:widths.xy;
          float divisions=max(grid.y,1.);
          float sub=gridLine(plane*divisions,width*divisions,grid.z);
          float majorLine=gridLine(plane,width,grid.z);
          return mix(mix(tint.rgb,subGridColor,sub),gridColor,majorLine);
        }
        float ambientVisibility(float distance,float depthRange){
          if(ambientOcclusion.x==0.||dot(surfaceNormal,surfaceNormal)==0.)return 1.;
          ivec2 dims=textureSize(receiverDepth,0);
          vec2 pixel=(position.xy*lens.xy/(parallel?1.:position.z)*.5+.5)*vec2(dims)-.5;
          ivec2 first=ivec2(floor(pixel));
          vec2 fraction=fract(pixel);
          vec3 normal=normalize(surfaceNormal);
          float tolerance=min(.25*ambientOcclusion.y,3.*(parallel?1.:distance)/min(float(dims.x)*lens.x,float(dims.y)*lens.y));
          float weighted=0.,total=0.;
          for(int y=0;y<2;y++){
            for(int x=0;x<2;x++){
              ivec2 at=clamp(first+ivec2(x,y),ivec2(0),dims-1);
              float encoded=texelFetch(receiverDepth,at,0).r;
              if(encoded>=1.)continue;
              float error=abs(exp2(encoded*depthRange)-1.-distance);
              if(error>=tolerance)continue;
              vec4 receiver=texelFetch(occlusion,at,0);
              if(all(equal(receiver.xyz,vec3(0.)))||dot(normal,receiver.xyz*2.-1.)<.8)continue;
              float weight=(x==0?1.-fraction.x:fraction.x)*(y==0?1.-fraction.y:fraction.y);
              weight*=1.-error/tolerance;
              weighted+=weight*receiver.a;
              total+=weight;
            }
          }
          return total>0.?weighted/total:1.;
        }
        void main(){
          // 描画単位で値が一定なので、グリッドの微分は一様な分岐内で求められる。
          vec3 surface=grid.x>0.?gridSurface():tint.rgb;
          float distance=viewDistance(position),depthRange=log2(1.+lens.w);
          float depth=log2(1.+distance)/depthRange;
          vec3 projected=coarseShadowPosition,fine=virtualShadowPosition;
          vec3 coarseDx=dFdx(projected),coarseDy=dFdy(projected);
          vec3 fineDx=dFdx(fine),fineDy=dFdy(fine);
          vec3 detail=detailShadowPosition;
          vec3 detailDx=dFdx(detail),detailDy=dFdy(detail);
          if(depth>1.)discard;
          gl_FragDepth=depth;
          float visibility=1.;
          if(shadowBias>=0. && light>0.){
            float weight=0.,inner=1.;
            vec2 detailPage=(detail.xy*.5+.5)*float(detailSide);
            if(detailBias>=0. && insideWindow(detailPage,detailSide,detail.z)){
              int slot=detailSlotAt(ivec2(detailPage));
              if(slot>0){
                weight=detailWeight(detailPage);
                if(weight>0.)inner=samplePage(detail,detailPage,slot,detailSide,detailDx,detailDy,detailBias);
              }
            }
            if(weight<1.){
              vec2 page=(fine.xy*.5+.5)*float(pageSide);
              int slot=0;
              if(virtualBias>=0. && insideWindow(page,pageSide,fine.z)){
                ivec2 cell=ivec2(page);
                slot=virtualSlots[cell.y*pageSide+cell.x];
              }
              if(slot>0){
                visibility=samplePage(fine,page,slot,pageSide,fineDx,fineDy,virtualBias);
              }else if(all(lessThan(abs(projected.xy),vec2(1.))) && projected.z>=0. && projected.z<=1.){
                float receiverBias=depthSlope(coarseDx,coarseDy,2./vec2(textureSize(shadowMap,0)));
                vec2 uv=projected.xy*.5+.5;
                float compareDepth=log2(1.+clamp(projected.z-max(shadowBias,receiverBias),0.,1.));
                visibility=texture(shadowMap,vec3(uv,compareDepth));
              }
            }
            visibility=mix(visibility,inner,weight);
          }
          vec3 environmentIrradiance=ambient;
          if(dot(surfaceNormal,surfaceNormal)>0.){
            float upperWeight=.5+.5*clamp(dot(normalize(surfaceNormal),worldUp),-1.,1.);
            environmentIrradiance=mix(lowerAmbient,ambient,upperWeight);
          }
          vec3 lighting=environmentIrradiance*ambientVisibility(distance,depthRange)+sun*(visibility*light);
          color=vec4(log2(vec3(1.)+256.*max(surface*lighting,vec3(0.)))/16.,1.);
        }
        """;
    private static readonly string ReceiverVertex=$$"""
        #version 300 es
        layout(location=0) in vec3 p;
        layout(location=1) in vec3 n;
        uniform mat4 model;
        {{ProjectSource}}
        out vec3 position;
        out vec3 surfaceNormal;
        {{TransformNormal}}
        void main(){
          position=(model*vec4(p,1)).xyz;
          surfaceNormal=transformNormal(model,n);
          gl_Position=project(position);
        }
        """;
    private static readonly string ReceiverFragment=$$"""
        #version 300 es
        precision highp float;
        in vec3 position;
        in vec3 surfaceNormal;
        {{LensSource}}
        out vec4 normal;
        void main(){
          float depth=log2(1.+viewDistance(position))/log2(1.+lens.w);
          if(depth>1.)discard;
          gl_FragDepth=depth;
          float squared=dot(surfaceNormal,surfaceNormal);
          normal=squared>0.?vec4(normalize(surfaceNormal)*.5+.5,1.):vec4(0.);
        }
        """;
    private static readonly string OcclusionFragment=$$"""
        #version 300 es
        precision highp float;
        uniform highp sampler2D receiverDepth;
        uniform highp sampler2D receiverNormal;
        {{LensSource}}
        uniform vec2 settings;
        out vec4 visibility;
        vec3 positionAt(ivec2 pixel,vec2 dims,float encoded,float depthRange){
          vec2 ndc=(vec2(pixel)+.5)/dims*2.-1.;
          float distance=exp2(encoded*depthRange)-1.;
          if(parallel)return vec3(ndc/lens.xy,distance);
          return normalize(vec3(ndc/lens.xy,1.))*distance;
        }
        void main(){
          ivec2 center=ivec2(gl_FragCoord.xy);
          float depth=texelFetch(receiverDepth,center,0).r;
          vec4 packedNormal=texelFetch(receiverNormal,center,0);
          if(depth>=1.||packedNormal.a==0.){visibility=vec4(0.,0.,0.,1.);return;}
          vec2 dims=vec2(textureSize(receiverDepth,0));
          float depthRange=log2(1.+lens.w);
          vec3 position=positionAt(center,dims,depth,depthRange);
          vec3 normal=normalize(packedNormal.xyz*2.-1.);
          float radius=settings.y;
          vec2 uv=gl_FragCoord.xy/dims,scale=.5*radius*lens.xy/(parallel?1.:position.z);
          const vec2 directions[8]=vec2[8](
            vec2(1,0),vec2(.707,.707),vec2(0,1),vec2(-.707,.707),
            vec2(-1,0),vec2(-.707,-.707),vec2(0,-1),vec2(.707,-.707));
          float obscurance=0.;
          for(int i=0;i<8;i++){
            float horizon=0.;
            for(int step=1;step<=3;step++){
              vec2 coord=uv+directions[i]*scale*(float(step)/3.);
              if(any(lessThan(coord,vec2(0)))||any(greaterThanEqual(coord,vec2(1))))continue;
              ivec2 pixel=ivec2(coord*dims);
              float encoded=texelFetch(receiverDepth,pixel,0).r;
              if(encoded>=1.)continue;
              vec3 delta=positionAt(pixel,dims,encoded,depthRange)-position;
              float distance=length(delta);
              if(distance<=radius*.02||distance>=radius)continue;
              float direction=dot(normal,delta/distance);
              float contribution=clamp((direction-.12)/.88,0.,1.)*(1.-distance/radius);
              horizon=max(horizon,contribution);
            }
            obscurance+=horizon;
          }
          // 法線と可視率を同じテクセルから補間する。RGB がすべて 0 の値は有効な単位法線ではない。
          visibility=vec4(packedNormal.xyz,1.-settings.x*obscurance/8.);
        }
        """;
    private const string ShadowVertex="""
        #version 300 es
        layout(location=0) in vec3 p;
        uniform mat4 model;
        uniform mat4 lightProjection;
        void main(){
          vec3 clip=(lightProjection*model*vec4(p,1.)).xyz;
          gl_Position=vec4(clip.xy,2.*clip.z-1.,1.);
        }
        """;
    private const string ShadowFragment="""
        #version 300 es
        precision highp float;
        void main(){gl_FragDepth=log2(1.+clamp(gl_FragCoord.z,0.,1.));}
        """;
    private const string ScreenVertex="""
        #version 300 es
        out vec2 uv;
        void main(){uv=vec2((gl_VertexID<<1)&2,gl_VertexID&2);gl_Position=vec4(uv*2.-1.,0.,1.);}
        """;
    private static readonly string ScreenFragment=$$"""
        #version 300 es
        precision highp float;
        uniform sampler2D hdr;
        uniform highp sampler3D filmicCurve;
        uniform vec2 displayMode;
        uniform float colorLevels;
        in vec2 uv;
        out vec4 color;
        vec3 linearToSrgb(vec3 linear){
          return mix(1.055*pow(linear,vec3(1./2.4))-.055,12.92*linear,lessThanEqual(linear,vec3(.0031308)));
        }
        void toneMap(){
          vec4 encoded=texture(hdr,uv);
          if(encoded.a>=.5 && displayMode.y>0.){
            const float side=float({{AndroidFilmicCurve.Side}});
            color=textureLod(filmicCurve,(encoded.rgb*(side-1.)+.5)/side,0.);
            return;
          }
          vec3 c=(exp2(encoded.rgb*16.)-1.)/256.;
          if(encoded.a<.5 && displayMode.x>0.){
            color=vec4(linearToSrgb(log2(1.+c)),1.);
          }else{
            color=vec4(pow(c/(1.+c),vec3(1./2.2)),1.);
          }
        }
        void main(){
          toneMap();
          // 粗く描くときは、色を赤・緑・青それぞれ決めた段階にする。
          if(colorLevels>1.5){color.rgb=floor(clamp(color.rgb,0.,1.)*(colorLevels-1.)+.5)/(colorLevels-1.);}
        }
        """;
    private const string SkyFragment="""
        #version 300 es
        precision highp float;
        uniform vec3 atmosphere;
        uniform vec2 rayScale;
        in vec2 uv;
        out vec4 color;
        void main(){
          vec2 ray=(2.*uv-1.)*rayScale;
          vec3 radiance=atmosphere/(1.+dot(ray,ray));
          color=vec4(log2(1.+256.*radiance)/16.,0.);
        }
        """;
    private static int Compile(int Type,string Source){
        int Shader=GL.GlCreateShader(Type);GL.GlShaderSource(Shader,Source);GL.GlCompileShader(Shader);
        int[] Ok=[0];GL.GlGetShaderiv(Shader,GL.GlCompileStatus,Ok,0);
        if(Ok[0]==0){throw new InvalidOperationException(GL.GlGetShaderInfoLog(Shader));}
        return Shader;
    }
    private static int Link(string Vertex,string Fragment){
        int Program=GL.GlCreateProgram();int V=Compile(GL.GlVertexShader,Vertex),F=Compile(GL.GlFragmentShader,Fragment);
        GL.GlAttachShader(Program,V);GL.GlAttachShader(Program,F);GL.GlLinkProgram(Program);
        GL.GlDeleteShader(V);GL.GlDeleteShader(F);
        int[] Ok=[0];GL.GlGetProgramiv(Program,GL.GlLinkStatus,Ok,0);
        if(Ok[0]==0){throw new InvalidOperationException(GL.GlGetProgramInfoLog(Program));}
        return Program;
    }
    public void OnSurfaceCreated(IGL10? Gl,EGLConfig? Config){
        this.GpuTiming=AndroidFrameReport.GpuTimingEnabled||AndroidFrameReport.GpuSynchronizationEnabled
            ?AndroidGpuFrameTiming.Create(AndroidFrameReport.GpuSynchronizationEnabled):null;
        this.Buffers.Clear();this.Framebuffer=this.Color=this.Depth=this.FinalColor=0;
        this.Effects.Start();
        this.ScreenUi.Start(Link);
        this.ReceiverTexture=this.ReceiverFramebuffer=this.ReceiverWidth=this.ReceiverHeight=0;
        this.ReceiverNormal=this.OcclusionTexture=this.OcclusionFramebuffer=0;
        this.RenderWidth=this.RenderHeight=0;
        this.HasHdrFrame=false;
        this.DisplayCacheFramebuffer=this.DisplayCacheColor=0;
        this.HasDisplayFrame=false;
        this.LastFrameTimestamp=0;
        this.Resolution.ResetSamples();
        this.Geometry=Link(GeometryVertex,GeometryFragment);this.Display=Link(ScreenVertex,ScreenFragment);
        this.InitializeFilmicCurve();
        this.Sky=Link(ScreenVertex,SkyFragment);
        this.ShadowProgram=Link(ShadowVertex,ShadowFragment);
        this.ReceiverProgram=Link(ReceiverVertex,ReceiverFragment);
        this.OcclusionProgram=Link(ScreenVertex,OcclusionFragment);
        this.PreparedShadow=this.CoarseShadowFrame=null;this.NormalizedShadowBias=-1;
        this.VirtualShadows.Reset();
        this.InitializeShadowTarget();
        this.Model=GL.GlGetUniformLocation(this.Geometry,"model");this.Tint=GL.GlGetUniformLocation(this.Geometry,"tint");this.Lens=GL.GlGetUniformLocation(this.Geometry,"lens");
        this.Parallel=GL.GlGetUniformLocation(this.Geometry,"parallel");
        this.GridPose=GL.GlGetUniformLocation(this.Geometry,"gridPose");
        this.Grid=GL.GlGetUniformLocation(this.Geometry,"grid");
        this.GridColor=GL.GlGetUniformLocation(this.Geometry,"gridColor");
        this.SubGridColor=GL.GlGetUniformLocation(this.Geometry,"subGridColor");
        this.TowardLight=GL.GlGetUniformLocation(this.Geometry,"towardLight");
        this.LowerAmbient=GL.GlGetUniformLocation(this.Geometry,"lowerAmbient");
        this.WorldUp=GL.GlGetUniformLocation(this.Geometry,"worldUp");
        this.Sun=GL.GlGetUniformLocation(this.Geometry,"sun");
        this.Ambient=GL.GlGetUniformLocation(this.Geometry,"ambient");
        this.AmbientOcclusion=GL.GlGetUniformLocation(this.Geometry,"ambientOcclusion");
        this.ReceiverSampler=GL.GlGetUniformLocation(this.Geometry,"receiverDepth");
        this.OcclusionSampler=GL.GlGetUniformLocation(this.Geometry,"occlusion");
        this.ReceiverModel=GL.GlGetUniformLocation(this.ReceiverProgram,"model");
        this.ReceiverLens=GL.GlGetUniformLocation(this.ReceiverProgram,"lens");
        this.ReceiverParallel=GL.GlGetUniformLocation(this.ReceiverProgram,"parallel");
        GL.GlUseProgram(this.OcclusionProgram);
        GL.GlUniform1i(GL.GlGetUniformLocation(this.OcclusionProgram,"receiverDepth"),3);
        GL.GlUniform1i(GL.GlGetUniformLocation(this.OcclusionProgram,"receiverNormal"),4);
        this.OcclusionLens=GL.GlGetUniformLocation(this.OcclusionProgram,"lens");
        this.OcclusionParallel=GL.GlGetUniformLocation(this.OcclusionProgram,"parallel");
        this.OcclusionSettings=GL.GlGetUniformLocation(this.OcclusionProgram,"settings");
        this.SkyRadiance=GL.GlGetUniformLocation(this.Sky,"atmosphere");
        this.SkyLens=GL.GlGetUniformLocation(this.Sky,"rayScale");
        this.DisplayMode=GL.GlGetUniformLocation(this.Display,"displayMode");
        this.DisplayLevels=GL.GlGetUniformLocation(this.Display,"colorLevels");
        this.ShadowModel=GL.GlGetUniformLocation(this.ShadowProgram,"model");
        this.ShadowProjection=GL.GlGetUniformLocation(this.ShadowProgram,"lightProjection");
        this.LightProjection=GL.GlGetUniformLocation(this.Geometry,"lightProjection");
        this.ShadowBias=GL.GlGetUniformLocation(this.Geometry,"shadowBias");
        this.ShadowSampler=GL.GlGetUniformLocation(this.Geometry,"shadowMap");
        this.VirtualProjection=GL.GlGetUniformLocation(this.Geometry,"virtualProjection");
        this.VirtualBias=GL.GlGetUniformLocation(this.Geometry,"virtualBias");
        this.VirtualSlots=GL.GlGetUniformLocation(this.Geometry,"virtualSlots[0]");
        this.VirtualSampler=GL.GlGetUniformLocation(this.Geometry,"virtualShadowMap");
        this.DetailProjection=GL.GlGetUniformLocation(this.Geometry,"detailProjection");
        this.DetailBias=GL.GlGetUniformLocation(this.Geometry,"detailBias");
        this.DetailSlots=GL.GlGetUniformLocation(this.Geometry,"detailSlots[0]");
    }
    public void OnSurfaceChanged(IGL10? Gl,int Width,int Height){
        this.Width=Width;this.Height=Height;
        AndroidGameHost.Input.Resize(Width,Height,Density);
        this.ScreenUi.Resized();
        this.LastFrameTimestamp=0;
        this.PreparedShadow=null;
        this.HasHdrFrame=false;
        this.HasDisplayFrame=false;
        this.DeleteDisplayCache();
        this.Resolution.ResetSamples();
        if(Width>0&&Height>0){
            GL.GlBindFramebuffer(GL.GlFramebuffer,0);
            int[] Bits=[0];
            GL.GlGetIntegerv(GL.GlSampleBuffers,Bits,0);
            this.CanCacheDisplay=Bits[0]==0;
            GL.GlGetIntegerv(GL.GlRedBits,Bits,0);
            this.CanCacheDisplay&=Bits[0]==8;
            GL.GlGetIntegerv(GL.GlGreenBits,Bits,0);
            this.CanCacheDisplay&=Bits[0]==8;
            GL.GlGetIntegerv(GL.GlBlueBits,Bits,0);
            this.CanCacheDisplay&=Bits[0]==8;
            this.ResizeRenderTarget();
        }
    }
    private void InitializeShadowTarget(){
        (this.ShadowTexture,this.ShadowFramebuffer)=CreateDepthTarget(ShadowSize,ShadowSize,Compare:true);
        var AtlasSize=VirtualShadowPageWindow.AtlasSize;
        (this.VirtualShadowTexture,this.VirtualShadowFramebuffer)=CreateDepthTarget(AtlasSize,AtlasSize,Compare:true);
    }
    private static (int Texture,int Framebuffer) CreateDepthTarget(int Width,int Height,bool Compare){
        int[] Id=[0];
        GL.GlGenTextures(1,Id,0);var Texture=Id[0];
        GL.GlBindTexture(GL.GlTexture2d,Texture);
        GL.GlTexImage2D(GL.GlTexture2d,0,GL3.GlDepthComponent24,Width,Height,0,GL.GlDepthComponent,GL.GlUnsignedInt,null);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMinFilter,Compare?GL.GlLinear:GL.GlNearest);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMagFilter,Compare?GL.GlLinear:GL.GlNearest);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureWrapS,GL.GlClampToEdge);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureWrapT,GL.GlClampToEdge);
        if(Compare){
            GL.GlTexParameteri(GL.GlTexture2d,GL3.GlTextureCompareMode,GL3.GlCompareRefToTexture);
            GL.GlTexParameteri(GL.GlTexture2d,GL3.GlTextureCompareFunc,GL.GlLequal);
        }
        GL.GlGenFramebuffers(1,Id,0);var Framebuffer=Id[0];
        GL.GlBindFramebuffer(GL.GlFramebuffer,Framebuffer);
        GL.GlFramebufferTexture2D(GL.GlFramebuffer,GL.GlDepthAttachment,GL.GlTexture2d,Texture,0);
        GL3.GlDrawBuffers(1,[GL.GlNone],0);
        GL3.GlReadBuffer(GL.GlNone);
        if(GL.GlCheckFramebufferStatus(GL.GlFramebuffer)!=GL.GlFramebufferComplete){
            GL.GlDeleteFramebuffers(1,[Framebuffer],0);
            GL.GlDeleteTextures(1,[Texture],0);
            throw new InvalidOperationException("Depth framebuffer incomplete.");
        }
        GL.GlBindFramebuffer(GL.GlFramebuffer,0);
        return (Texture,Framebuffer);
    }
    private void InitializeFilmicCurve(){
        var Table=AndroidFilmicCurve.Create();
        using var Bytes=ByteBuffer.AllocateDirect(Table.Length)!;
        Bytes.Put(Table);
        Bytes.Position(0);
        int[] Id=[0];
        GL.GlGenTextures(1,Id,0);
        GL.GlActiveTexture(GL.GlTexture3);
        const int Target=GL3.GlTexture3d,Side=AndroidFilmicCurve.Side;
        GL.GlBindTexture(Target,Id[0]);
        GL3.GlTexImage3D(Target,0,GL3.GlRgba8,Side,Side,Side,0,GL.GlRgba,GL.GlUnsignedByte,Bytes);
        GL.GlTexParameteri(Target,GL.GlTextureMinFilter,GL.GlLinear);
        GL.GlTexParameteri(Target,GL.GlTextureMagFilter,GL.GlLinear);
        GL.GlTexParameteri(Target,GL.GlTextureWrapS,GL.GlClampToEdge);
        GL.GlTexParameteri(Target,GL.GlTextureWrapT,GL.GlClampToEdge);
        GL.GlTexParameteri(Target,GL3.GlTextureWrapR,GL.GlClampToEdge);
        GL.GlUseProgram(this.Display);
        GL.GlUniform1i(GL.GlGetUniformLocation(this.Display,"filmicCurve"),3);
        GL.GlActiveTexture(GL.GlTexture0);
    }
    private void ResizeRenderTarget(){
        int Width=this.Resolution.Scale(this.Width),Height=this.Resolution.Scale(this.Height);
        // 選んだ粗い画面の大きさは、負荷に合わせた解像度の調整で変えない。
        var Pixel=this.PixelLookSettings.IsEnabled;
        if(Pixel){ (Width,Height)=(this.PixelLookSettings.Width,this.PixelLookSettings.Height); }
        if(this.RenderWidth==Width&&this.RenderHeight==Height){ return; }
        if(this.Framebuffer==0){
            int[] Id=[0];
            GL.GlGenTextures(1,Id,0);this.Color=Id[0];
            GL.GlGenTextures(1,Id,0);this.Depth=Id[0];
            GL.GlGenFramebuffers(1,Id,0);this.Framebuffer=Id[0];
        }
        GL.GlBindTexture(GL.GlTexture2d,this.Color);
        GL.GlTexImage2D(GL.GlTexture2d,0,GL.GlRgba,Width,Height,0,GL.GlRgba,GL.GlUnsignedByte,null);
        int Filter=Pixel||this.Resolution.Percent==100?GL.GlNearest:GL.GlLinear;
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMinFilter,Filter);GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMagFilter,Filter);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureWrapS,GL.GlClampToEdge);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureWrapT,GL.GlClampToEdge);
        // 粒が場面の深度を読むので、画像にする。
        GL.GlBindTexture(GL.GlTexture2d,this.Depth);
        GL.GlTexImage2D(GL.GlTexture2d,0,GL.GlDepthComponent16,Width,Height,0,GL.GlDepthComponent,GL.GlUnsignedShort,null);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMinFilter,GL.GlNearest);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMagFilter,GL.GlNearest);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureWrapS,GL.GlClampToEdge);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureWrapT,GL.GlClampToEdge);
        GL.GlBindFramebuffer(GL.GlFramebuffer,this.Framebuffer);
        GL.GlFramebufferTexture2D(GL.GlFramebuffer,GL.GlColorAttachment0,GL.GlTexture2d,this.Color,0);
        GL.GlFramebufferTexture2D(GL.GlFramebuffer,GL.GlDepthAttachment,GL.GlTexture2d,this.Depth,0);
        if(GL.GlCheckFramebufferStatus(GL.GlFramebuffer)!=GL.GlFramebufferComplete){throw new InvalidOperationException("Log HDR framebuffer incomplete.");}
        this.RenderWidth=Width;this.RenderHeight=Height;
        this.PreparedShadow=null;
        this.HasHdrFrame=false;
    }
    public void OnDrawFrame(IGL10? Gl){
        if(this.Framebuffer==0||this.Width<=0||this.Height<=0){ return; }
        var Frame=AndroidGameHost.LatestFrame;
        if(Frame!=null){
            var Settings=new PixelLookSettings(Frame.Camera.PixelWidth,Frame.Camera.PixelHeight,Frame.Camera.PixelColorLevels);
            this.ColorLevels=Settings.ColorLevels;
            if(!Settings.IsEnabled){ Settings=default;this.ColorLevels=0; }
            if((this.PixelLookSettings.Width,this.PixelLookSettings.Height)!=(Settings.Width,Settings.Height)){
                this.PixelLookSettings=Settings;
                this.RenderWidth=this.RenderHeight=0;
                this.HasDisplayFrame=false;
                this.ScreenUi.Resized();
                this.ResizeRenderTarget();
            }
        }
        var Hold=StageSceneHold.None;
        if(Frame!=null){ Hold=this.ScreenUi.Next(Frame.Screen); }
        if(Frame!=null&&Hold==StageSceneHold.Show){
            // 3D を描かないフレームの速さは、解像度の調整に使わない。
            this.LastFrameTimestamp=0;
            this.ScreenUi.Draw(Frame.ScreenLayers,Frame.Screen,Hold,this.Width,this.Height);
            return;
        }
        var Report=AndroidFrameReport.Enabled&&Frame is { Draws.Length:>0 };
        if(Frame is { Draws.Length:>0 }){
            long Now=Stopwatch.GetTimestamp();
            if(this.LastFrameTimestamp!=0){
                long Elapsed=Stopwatch.GetElapsedTime(this.LastFrameTimestamp,Now).Ticks/10;
                if(this.Resolution.Observe(Elapsed)){ this.ResizeRenderTarget(); }
            }
            this.LastFrameTimestamp=Now;
        }
        else { this.LastFrameTimestamp=0; }
        var NewScene=!ReferenceEquals(this.PreparedShadow,Frame);
        // 同じ姿勢でも、前回の予算に収まらなかった影があれば先に仕上げる。
        bool RefreshPages=Frame!=null&&this.NormalizedShadowBias>=0&&this.VirtualShadows.HasPendingPages;
        bool Reuse=this.HasHdrFrame&&!RefreshPages&&(!NewScene||SameVisualFrame(this.PreparedShadow,Frame));
        var Timing=Frame is { Draws.Length:>0 }?this.GpuTiming:null;
        Timing?.StartFrame();
        Timing?.BeginPass(AndroidGpuFrameTiming.Pass.Shadows);
        if(!Reuse&&Frame!=null){
            if(this.Scene!=Frame.Scene){
                foreach(var B in this.Buffers.Values){B.Delete();}
                this.Buffers.Clear();this.Scene=Frame.Scene;
                this.CoarseShadowFrame=null;
                this.VirtualShadows.Reset();
            }
            if(NewScene||RefreshPages){
                this.PrepareFrame(Frame);
            }
        }
        Timing?.EndPass();
        Timing?.BeginPass(AndroidGpuFrameTiming.Pass.Geometry);
        int Culled=0;
        if(!Reuse){
            Culled=this.DrawGeometry(Frame);
            this.DrawEffects(Frame);
            this.HasHdrFrame=true;
        }
        if(!Reuse||(Frame?.UnrealFilmic==true)!=(this.PreparedShadow?.UnrealFilmic==true)){
            this.HasDisplayFrame=false;
        }
        this.PreparedShadow=Frame;
        Timing?.EndPass();
        Timing?.BeginPass(AndroidGpuFrameTiming.Pass.Display);
        bool ToneMapped=this.Present(Frame,Reuse);
        if(Frame!=null){ this.ScreenUi.Draw(Frame.ScreenLayers,Frame.Screen,Hold,this.Width,this.Height); }
        Timing?.EndPass();
        if(Report||Timing!=null){
            int Pages=!Reuse&&(NewScene||RefreshPages)&&this.NormalizedShadowBias>=0&&this.VirtualShadows.Ready?this.VirtualShadows.DirtyPages.Length:0;
            Timing?.FinishFrame(this.Resolution.Percent,Pages);
            if(Report){AndroidFrameReport.RecordDisplay(NewScene,Pages,this.Resolution.Percent,!Reuse,ToneMapped,Culled);}
        }
    }
    private bool Present(PortableFrame? Frame,bool Reuse){
        if(!Reuse||!this.CanCacheDisplay||Frame is not { Draws.Length:>0 }||!this.EnsureDisplayCache()){
            this.DrawDisplay(Frame,0);
            return true;
        }
        bool ToneMapped=!this.HasDisplayFrame;
        if(ToneMapped){
            // 補間とトーンマッピングの順序を保つため、出力解像度で一度描く。
            this.DrawDisplay(Frame,this.DisplayCacheFramebuffer);
            this.HasDisplayFrame=true;
        }
        GL.GlBindFramebuffer(GL3.GlReadFramebuffer,this.DisplayCacheFramebuffer);
        GL.GlBindFramebuffer(GL3.GlDrawFramebuffer,0);
        GL3.GlBlitFramebuffer(0,0,this.Width,this.Height,0,0,this.Width,this.Height,GL.GlColorBufferBit,GL.GlNearest);
        return ToneMapped;
    }
    private void DrawDisplay(PortableFrame? Frame,int Target){
        GL3.GlBindVertexArray(0);
        GL.GlBindFramebuffer(GL.GlFramebuffer,Target);GL.GlViewport(0,0,this.Width,this.Height);
        if(this.PixelLookSettings.IsEnabled){
            // 整数倍で拡大して中央に置き、余りは黒にする。OpenGL の縦の原点は下。
            GL.GlClearColor(0,0,0,1);GL.GlClear(GL.GlColorBufferBit);
            var Layout=PixelLook.Layout(this.Width,this.Height,this.PixelLookSettings.Width,this.PixelLookSettings.Height);
            GL.GlViewport(Layout.X,this.Height-(Layout.Y+Layout.Height),Layout.Width,Layout.Height);
        }
        GL.GlDisable(GL.GlDepthTest);GL.GlUseProgram(this.Display);
        GL.GlUniform1f(this.DisplayLevels,this.ColorLevels);
        GL.GlUniform2f(this.DisplayMode,Frame?.AtmosphereRadiance is not null?1:0,Frame?.UnrealFilmic==true?1:0);
        GL.GlBindTexture(GL.GlTexture2d,this.FinalColor);GL.GlDrawArrays(GL.GlTriangles,0,3);
    }
    private void DrawEffects(PortableFrame? Frame){
        this.FinalColor=this.Color;
        if(Frame is null){return;}
        var (X,Y,_)=this.LensOf(Frame.Camera);
        int Filter=this.PixelLookSettings.IsEnabled||this.Resolution.Percent==100?GL.GlNearest:GL.GlLinear;
        this.FinalColor=this.Effects.Draw(Frame.Effects,Frame.EffectView(X,Y),this.Color,this.Depth,this.RenderWidth,this.RenderHeight,Filter);
    }
    private bool EnsureDisplayCache(){
        if(this.DisplayCacheFramebuffer!=0){return true;}
        int[] Id=[0];
        GL.GlGenRenderbuffers(1,Id,0);this.DisplayCacheColor=Id[0];
        GL.GlBindRenderbuffer(GL.GlRenderbuffer,this.DisplayCacheColor);
        GL.GlRenderbufferStorage(GL.GlRenderbuffer,GL3.GlRgba8,this.Width,this.Height);
        GL.GlGenFramebuffers(1,Id,0);this.DisplayCacheFramebuffer=Id[0];
        GL.GlBindFramebuffer(GL.GlFramebuffer,this.DisplayCacheFramebuffer);
        GL.GlFramebufferRenderbuffer(GL.GlFramebuffer,GL.GlColorAttachment0,GL.GlRenderbuffer,this.DisplayCacheColor);
        if(GL.GlCheckFramebufferStatus(GL.GlFramebuffer)==GL.GlFramebufferComplete){return true;}
        this.DeleteDisplayCache();
        this.CanCacheDisplay=false;
        return false;
    }
    private void DeleteDisplayCache(){
        if(this.DisplayCacheFramebuffer!=0){GL.GlDeleteFramebuffers(1,[this.DisplayCacheFramebuffer],0);}
        if(this.DisplayCacheColor!=0){GL.GlDeleteRenderbuffers(1,[this.DisplayCacheColor],0);}
        this.DisplayCacheFramebuffer=this.DisplayCacheColor=0;
    }
    private int DrawGeometry(PortableFrame? Frame){
        int Culled=0;
        var (X,Y,HalfFov)=Frame is null?(0,0,0):this.LensOf(Frame.Camera);
        int Parallel=Frame?.Camera.PortableOrthographicSize>0?1:0;
        var Occlusion=Frame?.AmbientOcclusion;
        if(Frame is not null&&Occlusion is { } Settings){this.RenderOcclusion(Frame,X,Y,Parallel,Settings.Intensity,Settings.RadiusMeters);}
        else {this.DeleteReceiverDepth();}
        GL.GlViewport(0,0,this.RenderWidth,this.RenderHeight);GL.GlBindFramebuffer(GL.GlFramebuffer,this.Framebuffer);
        GL.GlClearColor(.24f,.29f,.35f,0);GL.GlClear(GL.GlColorBufferBit|GL.GlDepthBufferBit);
        if(Frame!=null){
            var C=Frame.Camera;
            if(Frame.AtmosphereRadiance is { } Atmosphere){
                GL3.GlBindVertexArray(0);
                GL.GlDisable(GL.GlDepthTest);
                GL.GlUseProgram(this.Sky);
                GL.GlUniform3f(this.SkyRadiance,Atmosphere.X,Atmosphere.Y,Atmosphere.Z);
                GL.GlUniform2f(this.SkyLens,HalfFov*this.ViewSize.Width/this.ViewSize.Height,HalfFov);
                GL.GlDrawArrays(GL.GlTriangles,0,3);
            }
            GL.GlEnable(GL.GlDepthTest);
            GL.GlUseProgram(this.Geometry);
            GL.GlUniform4f(this.Lens,X,Y,C.NearZ,C.FarZ);
            GL.GlUniform1i(this.Parallel,Parallel);
            GL.GlUniform3f(this.TowardLight,Frame.TowardLight.X,Frame.TowardLight.Y,Frame.TowardLight.Z);
            GL.GlUniform3f(this.Sun,Frame.Sun.X,Frame.Sun.Y,Frame.Sun.Z);
            GL.GlUniform3f(this.Ambient,Frame.Ambient.X,Frame.Ambient.Y,Frame.Ambient.Z);
            GL.GlUniform3f(this.LowerAmbient,Frame.LowerAmbient.X,Frame.LowerAmbient.Y,Frame.LowerAmbient.Z);
            GL.GlUniform3f(this.WorldUp,Frame.WorldUp.X,Frame.WorldUp.Y,Frame.WorldUp.Z);
            GL.GlUniform2f(this.AmbientOcclusion,Occlusion?.Intensity??0,Occlusion?.RadiusMeters??0);
            GL.GlUniform1i(this.ReceiverSampler,3);
            GL.GlUniform1i(this.OcclusionSampler,4);
            this.SubmitMatrix(this.LightProjection,this.ShadowMatrix);
            GL.GlUniform1f(this.ShadowBias,this.NormalizedShadowBias);
            GL.GlUniform1i(this.ShadowSampler,1);
            bool HasPages=this.NormalizedShadowBias>=0&&this.VirtualShadows.Ready;
            this.SubmitMatrix(this.VirtualProjection,this.VirtualShadows.WindowProjection);
            this.SubmitMatrix(this.DetailProjection,this.VirtualShadows.DetailProjection);
            GL.GlUniform1f(this.VirtualBias,HasPages?this.VirtualShadows.Bias:-1);
            GL.GlUniform1f(this.DetailBias,HasPages?this.VirtualShadows.DetailBias:-1);
            GL.GlUniform1i(this.VirtualSampler,2);
            if(HasPages){GL.GlUniform1iv(this.VirtualSlots,this.VirtualShadows.Slots.Length,this.VirtualShadows.Slots,0);}
            if(HasPages&&this.VirtualShadows.DetailBias>=0){GL.GlUniform1iv(this.DetailSlots,this.VirtualShadows.DetailSlots.Length,this.VirtualShadows.DetailSlots,0);}
            GL.GlActiveTexture(GL.GlTexture1);
            GL.GlBindTexture(GL.GlTexture2d,this.ShadowTexture);
            GL.GlActiveTexture(GL.GlTexture2);
            GL.GlBindTexture(GL.GlTexture2d,this.VirtualShadowTexture);
            GL.GlActiveTexture(GL.GlTexture3);
            GL.GlBindTexture(GL.GlTexture2d,this.ReceiverTexture);
            GL.GlActiveTexture(GL.GlTexture4);
            GL.GlBindTexture(GL.GlTexture2d,this.OcclusionTexture);
            GL.GlActiveTexture(GL.GlTexture0);
            StageWorldGrid? PreviousGrid=null;
            foreach(var D in Frame.Draws){
                var B=this.Buffers[D.Mesh];
                if(AndroidViewCull.Outside(D.Pose,B.Bounds,X,Y,C.NearZ,Parallel!=0)){Culled++;continue;}
                this.SubmitMatrix(this.Model,D.Pose);
                var Grid=D.Grid;
                if(Grid.GridSizeMeters<=0){Grid=default;}
                if(PreviousGrid!=Grid){
                    GL.GlUniform3f(this.Grid,Grid.GridSizeMeters,Grid.SubGridDivisions,Grid.WireHalfWidth);
                    if(Grid.GridSizeMeters>0){
                        GL.GlUniform3f(this.GridColor,Grid.GridColor.X,Grid.GridColor.Y,Grid.GridColor.Z);
                        GL.GlUniform3f(this.SubGridColor,Grid.SubGridColor.X,Grid.SubGridColor.Y,Grid.SubGridColor.Z);
                    }
                    PreviousGrid=Grid;
                }
                if(Grid.GridSizeMeters>0){this.SubmitMatrix(this.GridPose,D.GridPose);}
                GL.GlUniform4f(this.Tint,D.Color.X,D.Color.Y,D.Color.Z,D.Color.W);
                B.Draw();
            }
        }
        return Culled;
    }
    /// <summary>投影の横と縦の倍率と、縦の見える角の半分の傾き。</summary>
    private (float X,float Y,float HalfFov) LensOf(Camera Camera){
        float HalfFov=MathF.Tan(Camera.FovYRadians/2);
        float Y=1/HalfFov;
        if(Camera.PortableOrthographicSize is >0 and var Size){
            Y=2/Size;
            // 空の色は光線の傾きで決まる。平行な光線は傾かない。
            HalfFov=0;
        }
        return (Y*this.ViewSize.Height/this.ViewSize.Width,Y,HalfFov);
    }
    private void RenderOcclusion(PortableFrame Frame,float X,float Y,int Parallel,float Intensity,float Radius){
        int Width=(this.RenderWidth+1)/2,Height=(this.RenderHeight+1)/2;
        if(this.ReceiverWidth!=Width||this.ReceiverHeight!=Height){
            this.DeleteReceiverDepth();
            this.CreateOcclusionTargets(Width,Height);
        }
        GL.GlBindFramebuffer(GL.GlFramebuffer,this.ReceiverFramebuffer);
        GL.GlViewport(0,0,Width,Height);
        GL.GlClearColor(0,0,0,0);
        GL.GlClear(GL.GlColorBufferBit|GL.GlDepthBufferBit);
        GL.GlEnable(GL.GlDepthTest);
        GL.GlUseProgram(this.ReceiverProgram);
        var Camera=Frame.Camera;
        GL.GlUniform4f(this.ReceiverLens,X,Y,Camera.NearZ,Camera.FarZ);
        GL.GlUniform1i(this.ReceiverParallel,Parallel);
        foreach(var Draw in Frame.Draws){
            var Buffer=this.Buffers[Draw.Mesh];
            if(AndroidViewCull.Outside(Draw.Pose,Buffer.Bounds,X,Y,Camera.NearZ,Parallel!=0))continue;
            this.SubmitMatrix(this.ReceiverModel,Draw.Pose);
            Buffer.Draw();
        }
        GL.GlBindFramebuffer(GL.GlFramebuffer,this.OcclusionFramebuffer);
        GL.GlDisable(GL.GlDepthTest);
        GL3.GlBindVertexArray(0);
        GL.GlUseProgram(this.OcclusionProgram);
        GL.GlUniform4f(this.OcclusionLens,X,Y,Camera.NearZ,Camera.FarZ);
        GL.GlUniform1i(this.OcclusionParallel,Parallel);
        GL.GlUniform2f(this.OcclusionSettings,Intensity,Radius);
        GL.GlActiveTexture(GL.GlTexture3);
        GL.GlBindTexture(GL.GlTexture2d,this.ReceiverTexture);
        GL.GlActiveTexture(GL.GlTexture4);
        GL.GlBindTexture(GL.GlTexture2d,this.ReceiverNormal);
        GL.GlActiveTexture(GL.GlTexture0);
        GL.GlDrawArrays(GL.GlTriangles,0,3);
    }
    private void CreateOcclusionTargets(int Width,int Height){
        try{
            (this.ReceiverTexture,this.ReceiverFramebuffer)=CreateDepthTarget(Width,Height,Compare:false);
            this.ReceiverNormal=CreateOcclusionColor(Width,Height);
            GL.GlBindFramebuffer(GL.GlFramebuffer,this.ReceiverFramebuffer);
            AttachOcclusionColor(this.ReceiverNormal);
            this.OcclusionTexture=CreateOcclusionColor(Width,Height);
            int[] Id=[0];
            GL.GlGenFramebuffers(1,Id,0);
            this.OcclusionFramebuffer=Id[0];
            GL.GlBindFramebuffer(GL.GlFramebuffer,this.OcclusionFramebuffer);
            AttachOcclusionColor(this.OcclusionTexture);
            this.ReceiverWidth=Width;
            this.ReceiverHeight=Height;
        }catch{
            this.DeleteReceiverDepth();
            throw;
        }
    }
    private static int CreateOcclusionColor(int Width,int Height){
        int[] Id=[0];
        GL.GlGenTextures(1,Id,0);
        GL.GlBindTexture(GL.GlTexture2d,Id[0]);
        GL.GlTexImage2D(GL.GlTexture2d,0,GL3.GlRgba8,Width,Height,0,GL.GlRgba,GL.GlUnsignedByte,null);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMinFilter,GL.GlNearest);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMagFilter,GL.GlNearest);
        return Id[0];
    }
    private static void AttachOcclusionColor(int Texture){
        GL.GlFramebufferTexture2D(GL.GlFramebuffer,GL.GlColorAttachment0,GL.GlTexture2d,Texture,0);
        GL3.GlDrawBuffers(1,[GL.GlColorAttachment0],0);
        GL3.GlReadBuffer(GL.GlColorAttachment0);
        if(GL.GlCheckFramebufferStatus(GL.GlFramebuffer)!=GL.GlFramebufferComplete){
            throw new InvalidOperationException("Occlusion framebuffer incomplete.");
        }
    }
    private void DeleteReceiverDepth(){
        if(this.ReceiverFramebuffer==0)return;
        GL.GlDeleteFramebuffers(2,[this.ReceiverFramebuffer,this.OcclusionFramebuffer],0);
        GL.GlDeleteTextures(3,[this.ReceiverTexture,this.ReceiverNormal,this.OcclusionTexture],0);
        this.ReceiverTexture=this.ReceiverFramebuffer=this.ReceiverWidth=this.ReceiverHeight=0;
        this.ReceiverNormal=this.OcclusionTexture=this.OcclusionFramebuffer=0;
    }
    private static bool SameVisualFrame(PortableFrame? Before,PortableFrame? After)=>
        Before!=null&&After!=null&&ReferenceEquals(Before.Scene,After.Scene)
        &&Before.Camera.FovYRadians==After.Camera.FovYRadians&&Before.Camera.PortableOrthographicSize==After.Camera.PortableOrthographicSize&&Before.Camera.NearZ==After.Camera.NearZ
        &&Before.Camera.FarZ==After.Camera.FarZ&&Before.TowardLight==After.TowardLight
        &&Before.WorldUp==After.WorldUp&&Before.WorldRight==After.WorldRight
        &&Before.Sun==After.Sun&&Before.Ambient==After.Ambient&&Before.AtmosphereRadiance==After.AtmosphereRadiance
        &&Before.LowerAmbient==After.LowerAmbient
        &&Before.AmbientOcclusion==After.AmbientOcclusion
        &&Before.Effects==null&&After.Effects==null
        &&Before.Camera.PixelWidth==After.Camera.PixelWidth&&Before.Camera.PixelHeight==After.Camera.PixelHeight&&Before.Camera.PixelColorLevels==After.Camera.PixelColorLevels
        &&Before.ShadowBiasMeters==After.ShadowBiasMeters&&Before.ShadowView==After.ShadowView
        &&Before.Draws.AsSpan().SequenceEqual(After.Draws);
    private void PrepareFrame(PortableFrame Frame){
        var Projection=new DirectionalShadowProjection(Frame.TowardLight,Frame.WorldUp,Frame.WorldRight);
        var HasCaster=false;
        foreach(var Draw in Frame.Draws){
            if(!this.Buffers.TryGetValue(Draw.Mesh,out var Mesh)){
                this.Buffers[Draw.Mesh]=Mesh=UploadMesh(Frame.Scene.Mesh(Draw.Mesh));
            }
            if(Frame.ShadowBiasMeters.HasValue){Projection.Include(Draw.Pose,Mesh.Bounds);}
            HasCaster|=Draw.CastsShadow;
        }
        this.NormalizedShadowBias=-1;
        if(HasCaster&&Frame.ShadowBiasMeters is { } Bias){
            var (Matrix,NormalizedBias)=Projection.Finish(Bias);
            this.NormalizedShadowBias=NormalizedBias;
            if(Matrix!=this.ShadowMatrix||!SameCasters(this.CoarseShadowFrame,Frame)){
                this.ShadowMatrix=Matrix;
                this.RenderShadow(Frame);
            }
            this.CoarseShadowFrame=Frame;
            var ScaleX=new Vector3(Matrix.M11,Matrix.M21,Matrix.M31).Length();
            var ScaleY=new Vector3(Matrix.M12,Matrix.M22,Matrix.M32).Length();
            var CoarseTexelMeters=2/(ShadowSize*MathF.Max(ScaleX,ScaleY));
            this.VirtualShadows.Prepare(Frame,this.RenderWidth,this.RenderHeight,this.ViewSize.Width/(float)this.ViewSize.Height,Bias,CoarseTexelMeters);
            if(this.VirtualShadows.Ready&&!this.VirtualShadows.DirtyPages.IsEmpty){this.RenderVirtualShadow(Frame);}
        }
    }
    private static bool SameCasters(PortableFrame? Previous,PortableFrame Frame){
        if(Previous==null||Previous.Draws.Length!=Frame.Draws.Length){return false;}
        for(var I=0;I<Frame.Draws.Length;I++){
            var A=Previous.Draws[I];var B=Frame.Draws[I];
            if(A.CastsShadow!=B.CastsShadow||B.CastsShadow&&(A.Mesh!=B.Mesh||A.Pose!=B.Pose)){return false;}
        }
        return true;
    }
    private static MeshBuffers UploadMesh(AndroidIndexedMesh Mesh){
        int[] Array=[0];
        GL3.GlGenVertexArrays(1,Array,0);
        GL3.GlBindVertexArray(Array[0]);
        int[] Ids=[0,0];
        GL.GlGenBuffers(2,Ids,0);
        GL.GlBindBuffer(GL.GlArrayBuffer,Ids[0]);
        int VertexBytes=checked(Mesh.Vertices.Length*sizeof(float));
        using var Bytes=ByteBuffer.AllocateDirect(VertexBytes)!;
        Bytes.Order(ByteOrder.NativeOrder()!);
        using var Floats=Bytes.AsFloatBuffer()!;
        Floats.Put(Mesh.Vertices);
        Floats.Position(0);
        GL.GlBufferData(GL.GlArrayBuffer,VertexBytes,Floats,GL.GlStaticDraw);
        GL.GlEnableVertexAttribArray(0);
        GL.GlEnableVertexAttribArray(1);
        GL.GlVertexAttribPointer(0,3,GL.GlFloat,false,24,0);
        GL.GlVertexAttribPointer(1,3,GL.GlFloat,false,24,12);

        GL.GlBindBuffer(GL.GlElementArrayBuffer,Ids[1]);
        if(Mesh.Indices16 is { } Indices16){
            int Size=checked(Indices16.Length*sizeof(short));
            using var IndexBytes=ByteBuffer.AllocateDirect(Size)!;
            IndexBytes.Order(ByteOrder.NativeOrder()!);
            using var Buffer=IndexBytes.AsShortBuffer()!;
            Buffer.Put(Indices16);
            Buffer.Position(0);
            GL.GlBufferData(GL.GlElementArrayBuffer,Size,Buffer,GL.GlStaticDraw);
            return new(Array[0],Ids[0],Ids[1],Indices16.Length,GL.GlUnsignedShort,Mesh.Bounds);
        }

        var Indices32=Mesh.Indices32!;
        int Size32=checked(Indices32.Length*sizeof(int));
        using var IndexBytes32=ByteBuffer.AllocateDirect(Size32)!;
        IndexBytes32.Order(ByteOrder.NativeOrder()!);
        using var Buffer32=IndexBytes32.AsIntBuffer()!;
        Buffer32.Put(Indices32);
        Buffer32.Position(0);
        GL.GlBufferData(GL.GlElementArrayBuffer,Size32,Buffer32,GL.GlStaticDraw);
        return new(Array[0],Ids[0],Ids[1],Indices32.Length,GL.GlUnsignedInt,Mesh.Bounds);
    }
    private void RenderShadow(PortableFrame Frame){
        GL.GlActiveTexture(GL.GlTexture1);GL.GlBindTexture(GL.GlTexture2d,0);GL.GlActiveTexture(GL.GlTexture0);
        GL.GlBindFramebuffer(GL.GlFramebuffer,this.ShadowFramebuffer);GL.GlViewport(0,0,ShadowSize,ShadowSize);
        this.BeginShadowTile(this.ShadowMatrix);
        foreach(var Draw in Frame.Draws){
            if(Draw.CastsShadow){this.DrawShadowCaster(Draw);}
        }
    }
    private void RenderVirtualShadow(PortableFrame Frame){
        GL.GlActiveTexture(GL.GlTexture2);GL.GlBindTexture(GL.GlTexture2d,0);GL.GlActiveTexture(GL.GlTexture0);
        GL.GlBindFramebuffer(GL.GlFramebuffer,this.VirtualShadowFramebuffer);
        GL.GlEnable(GL.GlScissorTest);
        foreach(var Page in this.VirtualShadows.DirtyPages){
            const int Size=VirtualShadowPageWindow.TileSize;
            GL.GlViewport(Page.X,Page.Y,Size,Size);
            GL.GlScissor(Page.X,Page.Y,Size,Size);
            this.BeginShadowTile(Page.Projection);
            foreach(var Index in this.VirtualShadows.DrawIndices(Page)){
                this.DrawShadowCaster(Frame.Draws[Index]);
            }
        }
        GL.GlDisable(GL.GlScissorTest);
    }
    private void BeginShadowTile(in Matrix4x4 Projection){
        GL.GlEnable(GL.GlDepthTest);GL.GlClear(GL.GlDepthBufferBit);
        GL.GlUseProgram(this.ShadowProgram);
        this.SubmitMatrix(this.ShadowProjection,Projection);
    }
    private void DrawShadowCaster(PortableDraw Draw){
        this.SubmitMatrix(this.ShadowModel,Draw.Pose);
        this.Buffers[Draw.Mesh].Draw();
    }
    private void SubmitMatrix(int Location,in Matrix4x4 M){
        var Data=this.MatrixData;
        Data[0]=M.M11;Data[1]=M.M12;Data[2]=M.M13;Data[3]=M.M14;
        Data[4]=M.M21;Data[5]=M.M22;Data[6]=M.M23;Data[7]=M.M24;
        Data[8]=M.M31;Data[9]=M.M32;Data[10]=M.M33;Data[11]=M.M34;
        Data[12]=M.M41;Data[13]=M.M42;Data[14]=M.M43;Data[15]=M.M44;
        GL.GlUniformMatrix4fv(Location,1,false,Data,0);
    }
}
