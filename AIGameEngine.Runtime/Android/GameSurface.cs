using Android.Opengl;
using System.Diagnostics;
using Java.Nio;
using Javax.Microedition.Khronos.Opengles;
using EGLConfig=Javax.Microedition.Khronos.Egl.EGLConfig;
using AIGameEngine.Runtime.Portable;
using AIGameEngine.Runtime.Windows;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Engine.Rendering.Pipeline;
using GL=Android.Opengl.GLES20;
using GL3=Android.Opengl.GLES30;
namespace AIGameEngine.Runtime.Android;
internal sealed class GameSurface:Java.Lang.Object,GLSurfaceView.IRenderer{
    internal bool?VisibilityOverride{get;init;}
    internal bool CompareVisibility{get;init;}
    private int ComparedGeometryFrames;
    private int VisibilityProgram,VisibilityLens,VisibilityModel,VisibilitySampler,VisibilityEnabled;
    private int VisibilityTexture,VisibilityFramebuffer,VisibilityWidth,VisibilityHeight;
    private const int ShadowSize=1024;
    private const int LocalLightDataWidth=1024;
    private const int LocalLightDataRows=(PortableLocalShadowPages.DataVectors+LocalLightDataWidth-1)/LocalLightDataWidth;
    private const int IndirectDataWidth=256;
    private const int IndirectDataRows=(PortableIndirectLighting.HeaderVectors+
        GlobalIlluminationSettings.MaxProbeCount*PortableIndirectLighting.VectorsPerProbe+IndirectDataWidth-1)/IndirectDataWidth;
    private readonly record struct MeshBuffers(int VertexArray,int VertexBuffer,int IndexBuffer,int IndexCount,int IndexType,DirectionalShadowProjection.MeshBounds Bounds,uint Revision){
        internal void Draw(){
            GL3.GlBindVertexArray(this.VertexArray);
            GL.GlDrawElements(GL.GlTriangles,this.IndexCount,this.IndexType,0);
        }
        internal void Delete(){
            GL3.GlDeleteVertexArrays(1,[this.VertexArray],0);
            GL.GlDeleteBuffers(2,[this.VertexBuffer,this.IndexBuffer],0);
        }
    }
    private readonly record struct NormalBasis(Vector3 X,Vector3 Y,Vector3 Z){
        internal static NormalBasis FromPose(in Matrix4x4 Pose){
            var X=new Vector3(Pose.M11,Pose.M12,Pose.M13);
            var Y=new Vector3(Pose.M21,Pose.M22,Pose.M23);
            var Z=new Vector3(Pose.M31,Pose.M32,Pose.M33);
            var YZ=Vector3.Cross(Y,Z);
            // 逆転置の余因子を使う。法線は頂点で正規化するため、行列式の符号だけが必要。
            var Sign=1f;
            if(Vector3.Dot(X,YZ)<0){
                Sign=-1f;
            }
            return new(YZ*Sign,Vector3.Cross(Z,X)*Sign,Vector3.Cross(X,Y)*Sign);
        }
    }
    private readonly Dictionary<object,MeshBuffers>Buffers=new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object>ActiveSkins=new(ReferenceEqualityComparer.Instance);
    private readonly List<object>StaleSkins=[];
    private readonly List<(PortableDraw Draw,MeshBuffers Buffer,NormalBasis Normal)>VisibleDraws=[];
    private readonly float[]MatrixData=new float[16];
    private readonly float[]NormalData=new float[9];
    private readonly AdaptiveRenderResolution Resolution=new();
    private AndroidGpuFrameTiming?GpuTiming;
    private readonly PortableVirtualShadowPages VirtualShadows=new();
    private readonly PortableLocalShadowPages LocalShadows=new();
    private PortableScene?Scene;
    private int Geometry,Sky,Display,Framebuffer,Color,Depth,Width,Height;
    private int RenderWidth,RenderHeight;
    private bool HasHdrFrame;
    private int DisplayCacheFramebuffer,DisplayCacheColor;
    private bool CanCacheDisplay,HasDisplayFrame;
    private long LastFrameTimestamp;
    private int Model,ModelNormalBasis,Tint,Lens,GridPose,Grid,GridColor,SubGridColor,TowardLight,Sun,Ambient;
    private int LowerAmbient,WorldUp;
    private int SkyRadiance,SkyLens,DisplayMode;
    private int ShadowProgram,ShadowFramebuffer,ShadowTexture,ShadowModel,ShadowProjection;
    private int LocalShadowFramebuffer,LocalShadowTexture,LocalLightTexture,LocalLightSampler,LocalShadowSampler,LocalLightCount;
    private ByteBuffer?LocalLightUpload;
    private int LocalLightRevision;
    private int IndirectTexture,IndirectSampler,IndirectEnabled;
    private bool HasIndirectTexture;
    private PortableIndirectLighting?Indirect;
    private ByteBuffer?IndirectUpload;
    private FloatBuffer?IndirectFloats;
    private float[]?IndirectStaging;
    private int IndirectUploadedRows;
    private int LightProjection,ShadowBias,ShadowSampler;
    private int VirtualShadowFramebuffer,VirtualShadowTexture,VirtualProjection,VirtualBias,VirtualSlots,VirtualSampler;
    private int DetailProjection,DetailBias,DetailSlots;
    private int ReceiverProgram,ReceiverModel,ReceiverNormalBasis,ReceiverLens,ReceiverTexture,ReceiverFramebuffer,ReceiverWidth,ReceiverHeight;
    private int AmbientOcclusion,ReceiverSampler,OcclusionSampler;
    private int ReceiverNormal,OcclusionProgram,OcclusionLens,OcclusionSettings,OcclusionTexture,OcclusionFramebuffer;
    private PortableFrame?PreparedShadow;
    private bool ShadowViewportChanged;
    private PortableFrame?CoarseShadowFrame;
    private Matrix4x4 ShadowMatrix;
    private float NormalizedShadowBias=-1;
    private const string TransformNormal="""
        uniform mat3 normalBasis;
        vec3 transformNormal(vec3 normal){
          vec3 transformed=normal.x*normalBasis[0]+normal.y*normalBasis[1]+normal.z*normalBasis[2];
          float magnitude=length(transformed);
          if(magnitude==0.) return vec3(0.);
          return transformed*(1./magnitude);
        }
        """;
    private const string SceneRadius="""
        float sceneRadius(vec3 eye){
          float largest=max(max(abs(eye.x),abs(eye.y)),abs(eye.z));
          // 遠距離では length の二乗和が単精度の範囲を超える。
          if(largest>1e18) return largest*length(eye/largest);
          return length(eye);
        }
        """;
    private static readonly string GeometryVertex=$$"""
        #version 300 es
        layout(location=0) in vec3 p;
        layout(location=1) in vec3 n;
        invariant gl_Position;
        uniform mat4 model;
        uniform mat4 gridPose;
        uniform vec3 grid;
        uniform mat4 lightProjection;
        uniform mat4 virtualProjection;
        uniform mat4 detailProjection;
        uniform vec4 lens;
        uniform vec3 towardLight;
        invariant out vec3 position;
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
          surfaceNormal=transformNormal(n);
          light=max(0.,dot(surfaceNormal,towardLight));
          gl_Position=vec4(position.xy*lens.xy,position.z-2.*lens.z,position.z);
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
        uniform vec4 lens;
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
        uniform highp sampler2D localLightData;
        uniform highp sampler2DShadow localShadowMap;
        uniform int localLightCount;
        uniform highp sampler2D indirectLight;
        uniform bool indirectEnabled;
        uniform bool visibilityEnabled;
        uniform highp sampler2D visibilityDepth;
        out vec4 color;
        const int localDataWidth={{LocalLightDataWidth}};
        vec4 localRecord(int index){return texelFetch(localLightData,ivec2(index%localDataWidth,index/localDataWidth),0);}
        const int indirectWidth={{IndirectDataWidth}};
        vec4 indirectRecord(int index){
          return texelFetch(indirectLight,ivec2(index%indirectWidth,index/indirectWidth),0);
        }
        vec4 indirectLighting(vec3 normal){
          if(dot(normal,normal)==0.)return vec4(0.,0.,0.,1.);
          vec4 settings=indirectRecord(4);
          if(settings.w<=0.)return vec4(0.,0.,0.,1.);
          mat4 toGrid=mat4(indirectRecord(0),indirectRecord(1),indirectRecord(2),indirectRecord(3));
          vec3 query=(toGrid*vec4(position,1.)).xyz;
          if(query.x<0.||query.z<0.||any(greaterThan(query,settings.xyz-1.)))return vec4(0.,0.,0.,1.);
          vec4 up=indirectRecord(6);
          vec3 n=normalize(mat3(indirectRecord(5).xyz,up.xyz,indirectRecord(7).xyz)*normal);
          float floorLimit=up.w+min(1e-5,up.w*.001);
          if(query.y<0.&&(n.y<=0.||query.y< -floorLimit))return vec4(0.,0.,0.,1.);
          vec3 point=vec3(query.x,max(query.y,0.),query.z);
          ivec3 dimensions=ivec3(settings.xyz);
          ivec3 cell=min(ivec3(point),dimensions-2);
          vec3 fraction=point-vec3(cell);
          vec3 light=vec3(0.);
          float obscurance=0.;
          // On a grid plane, one layer has exactly zero weight.
          int firstLayer=fraction.y==1.?1:0;
          int endLayer=fraction.y==0.?1:2;
          for(int z=0;z<2;z++)for(int y=firstLayer;y<endLayer;y++)for(int x=0;x<2;x++){
            ivec3 offset=ivec3(x,y,z),probe=cell+offset;
            int index={{PortableIndirectLighting.HeaderVectors}}+{{PortableIndirectLighting.VectorsPerProbe}}*
              ((probe.z*dimensions.y+probe.y)*dimensions.x+probe.x);
            vec3 weights=mix(1.-fraction,fraction,notEqual(offset,ivec3(0)));
            vec4 mean=indirectRecord(index);
            vec4 directional=n.x*indirectRecord(index+1)+n.y*indirectRecord(index+2)+n.z*indirectRecord(index+3);
            float weight=weights.x*weights.y*weights.z;
            light+=max(mean.xyz+directional.xyz,vec3(0.))*weight;
            obscurance+=clamp(mean.w-1.+directional.w,0.,1.)*weight;
          }
          return vec4(settings.w*light,1.-obscurance);
        }
        int localPointFace(vec3 direction){
          vec3 a=abs(direction);
          if(a.x>=a.y&&a.x>=a.z)return direction.x>=0.?0:1;
          if(a.y>=a.z)return direction.y>=0.?2:3;
          return direction.z>=0.?4:5;
        }
        float depthSlope(vec3 dx,vec3 dy,vec2 texel);
        float localVisibility(vec3 eyeDx,vec3 eyeDy,int face,float bias){
          vec4 header=localRecord(0);
          int base=int(header.y)+face*4;
          mat4 projection=mat4(localRecord(base),localRecord(base+1),localRecord(base+2),localRecord(base+3));
          vec4 clip=projection*vec4(position,1.);
          if(clip.w<=0.)return 1.;
          vec3 ndc=clip.xyz/clip.w;
          vec2 uv=ndc.xy*vec2(.5,-.5)+.5;
          if(any(lessThan(uv,vec2(0.)))||any(greaterThan(uv,vec2(1.)))||ndc.z<=0.||ndc.z>=1.)return 1.;
          int side=int(header.w);
          vec2 address=uv*header.w;
          ivec2 page=min(ivec2(address),ivec2(side-1));
          vec4 rect=localRecord(int(header.z)+face*side*side+page.y*side+page.x);
          if(rect.x<=0.)return 1.;
          vec2 withinPage=address-vec2(page);
          vec2 atlasUv=rect.zw+vec2(withinPage.x,1.-withinPage.y)*rect.xy;
          vec2 texel=1./vec2(textureSize(localShadowMap,0));
          vec4 dx=projection*vec4(eyeDx,0.),dy=projection*vec4(eyeDy,0.);
          float receiverBias=depthSlope(dx.xyz-ndc*dx.w,dy.xyz-ndc*dy.w,3.*texel/(header.w*rect.xy));
          float reference=log2(1.+clamp(ndc.z-max(bias,receiverBias),0.,1.));
          float visibility=0.;
          for(int y=-1;y<=1;y++){
            for(int x=-1;x<=1;x++){
              visibility+=textureGrad(localShadowMap,vec3(atlasUv+vec2(x,y)*texel,reference),vec2(0.),vec2(0.));
            }
          }
          return visibility/9.;
        }
        vec3 localIrradiance(vec3 eyeDx,vec3 eyeDy,vec3 normal){
          vec3 result=vec3(0.);
          for(int i=0;i<localLightCount;i++){
            int base=1+i*4;
            vec4 source=localRecord(base);
            vec4 direction=localRecord(base+1);
            vec4 radiance=localRecord(base+2);
            vec4 shadowData=localRecord(base+3);
            vec3 delta=source.xyz-position;
            float distanceSquared=dot(delta,delta),rangeSquared=source.w*source.w;
            if(distanceSquared<=1e-8||distanceSquared>=rangeSquared)continue;
            vec3 l=delta*inversesqrt(distanceSquared);
            float cosine=max(dot(normal,l),0.);
            if(cosine<=0.)continue;
            bool spot=shadowData.x>0.;
            float angular=1.;
            if(spot){
              angular=clamp((dot(direction.xyz,-l)-radiance.w)/max(direction.w-radiance.w,1e-5),0.,1.);
              angular*=angular;
              if(angular==0.)continue;
            }
            float ratio=distanceSquared/rangeSquared;
            float fade=1.-ratio*ratio;
            float visibility=shadowData.y<0.?1.:localVisibility(eyeDx,eyeDy,int(shadowData.y)+(spot?0:localPointFace(-delta)),shadowData.z);
            result+=radiance.rgb*(cosine*angular*fade*fade*visibility/max(distanceSquared,1e-4));
          }
          return result;
        }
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
          vec2 pixel=(position.xy*lens.xy/position.z*.5+.5)*vec2(dims)-.5;
          ivec2 first=ivec2(floor(pixel));
          vec2 fraction=fract(pixel);
          vec3 normal=normalize(surfaceNormal);
          float tolerance=min(.25*ambientOcclusion.y,3.*distance/min(float(dims.x)*lens.x,float(dims.y)*lens.y));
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
        {{SceneRadius}}
        void main(){
          // 描画単位で値が一定なので、グリッドの微分は一様な分岐内で求められる。
          vec3 surface=grid.x>0.?gridSurface():tint.rgb;
          float distance=sceneRadius(position),depthRange=log2(1.+lens.w);
          float depth=log2(1.+distance)/depthRange;
          vec3 projected=coarseShadowPosition,fine=virtualShadowPosition;
          vec3 coarseDx=dFdx(projected),coarseDy=dFdy(projected);
          vec3 fineDx=dFdx(fine),fineDy=dFdy(fine);
          vec3 detail=detailShadowPosition;
          vec3 detailDx=dFdx(detail),detailDy=dFdy(detail);
          vec3 eyeDx=dFdx(position),eyeDy=dFdy(position);
          if(depth>1.)discard;
          if(visibilityEnabled && depth>texelFetch(visibilityDepth,ivec2(gl_FragCoord.xy),0).r+2./65535.)discard;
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
          vec4 indirect=indirectEnabled?indirectLighting(surfaceNormal):vec4(0.,0.,0.,1.);
          vec3 lighting=environmentIrradiance*min(ambientVisibility(distance,depthRange),indirect.a)+indirect.rgb+sun*(visibility*light);
          if(localLightCount>0&&dot(surfaceNormal,surfaceNormal)>0.)lighting+=localIrradiance(eyeDx,eyeDy,normalize(surfaceNormal));
          color=vec4(log2(vec3(1.)+256.*max(surface*lighting,vec3(0.)))/16.,1.);
        }
        """;
    private static readonly string VisibilityFragment=$$"""
        #version 300 es
        precision highp float;
        in vec3 position;
        uniform vec4 lens;
        {{SceneRadius}}
        void main(){
          float depth=log2(1.+sceneRadius(position))/log2(1.+lens.w);
          if(depth>1.)discard;
          gl_FragDepth=depth;
        }
        """;
    private static readonly string ReceiverVertex=$$"""
        #version 300 es
        layout(location=0) in vec3 p;
        layout(location=1) in vec3 n;
        uniform mat4 model;
        uniform vec4 lens;
        out vec3 position;
        out vec3 surfaceNormal;
        {{TransformNormal}}
        void main(){
          position=(model*vec4(p,1)).xyz;
          surfaceNormal=transformNormal(n);
          gl_Position=vec4(position.xy*lens.xy,position.z-2.*lens.z,position.z);
        }
        """;
    private static readonly string ReceiverFragment=$$"""
        #version 300 es
        precision highp float;
        in vec3 position;
        in vec3 surfaceNormal;
        uniform vec4 lens;
        out vec4 normal;
        {{SceneRadius}}
        void main(){
          float depth=log2(1.+sceneRadius(position))/log2(1.+lens.w);
          if(depth>1.)discard;
          gl_FragDepth=depth;
          float squared=dot(surfaceNormal,surfaceNormal);
          normal=squared>0.?vec4(normalize(surfaceNormal)*.5+.5,1.):vec4(0.);
        }
        """;
    private const string OcclusionFragment="""
        #version 300 es
        precision highp float;
        uniform highp sampler2D receiverDepth;
        uniform highp sampler2D receiverNormal;
        uniform vec4 lens;
        uniform vec2 settings;
        out vec4 visibility;
        vec3 positionAt(ivec2 pixel,vec2 dims,float encoded,float depthRange){
          vec2 ndc=(vec2(pixel)+.5)/dims*2.-1.;
          return normalize(vec3(ndc/lens.xy,1.))*(exp2(encoded*depthRange)-1.);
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
          vec2 uv=gl_FragCoord.xy/dims,scale=.5*radius*lens.xy/position.z;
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
          vec4 clip=lightProjection*model*vec4(p,1.);
          gl_Position=vec4(clip.xy,2.*clip.z-clip.w,clip.w);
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
        uniform vec3 displayMode;
        in vec2 uv;
        out vec4 color;
        vec3 linearToSrgb(vec3 linear){
          return mix(1.055*pow(linear,vec3(1./2.4))-.055,12.92*linear,lessThanEqual(linear,vec3(.0031308)));
        }
        void main(){
          vec4 encoded=texture(hdr,uv);
          if(displayMode.z>0.){
            vec2 extent=vec2(textureSize(hdr,0));
            vec2 offset=(2.*uv-1.)*extent;
            float strength=displayMode.z;
            float attenuation=1.+2.*strength*strength*dot(offset,offset)/dot(extent,extent);
            encoded.rgb=log2(1.+(exp2(encoded.rgb*16.)-1.)/(attenuation*attenuation))/16.;
          }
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
        int[]Ok=[0];GL.GlGetShaderiv(Shader,GL.GlCompileStatus,Ok,0);
        if(Ok[0]==0){
            var Error=GL.GlGetShaderInfoLog(Shader);
            GL.GlDeleteShader(Shader);
            throw new InvalidOperationException(Error);
        }
        return Shader;
    }
    private void CreateSurfacePrograms(){
        // シェーダーのハンドルは、現在の GL コンテキストでだけ共有する。
        var Shaders=new Dictionary<(int Type,string Source),int>();
        var Programs=new List<int>();
        try{
            var Geometry=Link(GeometryVertex,GeometryFragment);
            this.VisibilityProgram=Link(GeometryVertex,VisibilityFragment);
            var Display=Link(ScreenVertex,ScreenFragment);
            var Sky=Link(ScreenVertex,SkyFragment);
            var Shadow=Link(ShadowVertex,ShadowFragment);
            var Receiver=Link(ReceiverVertex,ReceiverFragment);
            var Occlusion=Link(ScreenVertex,OcclusionFragment);
            (this.Geometry,this.Display,this.Sky,this.ShadowProgram,this.ReceiverProgram,this.OcclusionProgram)=
                (Geometry,Display,Sky,Shadow,Receiver,Occlusion);
        }catch{
            foreach(var Program in Programs){GL.GlDeleteProgram(Program);}
            throw;
        }finally{
            foreach(var Shader in Shaders.Values){GL.GlDeleteShader(Shader);}
        }
        int GetShader(int Type,string Source){
            var Key=(Type,Source);
            if(Shaders.TryGetValue(Key,out var Cached)){return Cached;}
            var Shader=Compile(Type,Source);
            Shaders.Add(Key,Shader);
            return Shader;
        }
        int Link(string Vertex,string Fragment){
            var V=GetShader(GL.GlVertexShader,Vertex);
            var F=GetShader(GL.GlFragmentShader,Fragment);
            var Program=GL.GlCreateProgram();
            Programs.Add(Program);
            GL.GlAttachShader(Program,V);GL.GlAttachShader(Program,F);GL.GlLinkProgram(Program);
            int[]Ok=[0];GL.GlGetProgramiv(Program,GL.GlLinkStatus,Ok,0);
            if(Ok[0]==0){throw new InvalidOperationException(GL.GlGetProgramInfoLog(Program));}
            GL.GlDetachShader(Program,V);GL.GlDetachShader(Program,F);
            return Program;
        }
    }
    public void OnSurfaceCreated(IGL10?Gl,EGLConfig?Config){
        if(AndroidFrameReport.Enabled||AndroidFrameReport.GpuTimingEnabled||AndroidFrameReport.GpuSynchronizationEnabled){
            global::Android.Util.Log.Info("AigeGraphicsBackend",$"api=gles version={GL.GlGetString(GL.GlVersion)} renderer={GL.GlGetString(GL.GlRenderer)}");
        }
        if(AndroidFrameReport.GpuTimingEnabled||AndroidFrameReport.GpuSynchronizationEnabled){
            this.GpuTiming=AndroidGpuFrameTiming.Create(AndroidFrameReport.GpuSynchronizationEnabled);
        }else{
            this.GpuTiming=null;
        }
        this.Buffers.Clear();this.Framebuffer=this.Color=this.Depth=0;
        this.ComparedGeometryFrames=0;
        this.VisibilityTexture=this.VisibilityFramebuffer=this.VisibilityWidth=this.VisibilityHeight=0;
        this.ReceiverTexture=this.ReceiverFramebuffer=this.ReceiverWidth=this.ReceiverHeight=0;
        this.ReceiverNormal=this.OcclusionTexture=this.OcclusionFramebuffer=0;
        this.RenderWidth=this.RenderHeight=0;
        this.HasHdrFrame=false;
        this.DisplayCacheFramebuffer=this.DisplayCacheColor=0;
        this.HasDisplayFrame=false;
        this.LastFrameTimestamp=0;
        this.Resolution.ResetSamples();
        this.CreateSurfacePrograms();
        this.InitializeFilmicCurve();
        this.PreparedShadow=this.CoarseShadowFrame=null;this.NormalizedShadowBias=-1;
        this.VirtualShadows.Reset();
        this.InitializeShadowTarget();
        this.LocalShadowFramebuffer=this.LocalShadowTexture=this.LocalLightTexture=0;
        this.LocalShadows.InvalidateAtlas();
        this.LocalLightRevision=-1;
        this.LocalLightSampler=GL.GlGetUniformLocation(this.Geometry,"localLightData");
        this.LocalShadowSampler=GL.GlGetUniformLocation(this.Geometry,"localShadowMap");
        this.LocalLightCount=GL.GlGetUniformLocation(this.Geometry,"localLightCount");
        this.IndirectTexture=0;
        this.HasIndirectTexture=false;
        this.Indirect=null;
        this.IndirectSampler=GL.GlGetUniformLocation(this.Geometry,"indirectLight");
        this.IndirectEnabled=GL.GlGetUniformLocation(this.Geometry,"indirectEnabled");
        this.VisibilityEnabled=GL.GlGetUniformLocation(this.Geometry,"visibilityEnabled");
        this.VisibilitySampler=GL.GlGetUniformLocation(this.Geometry,"visibilityDepth");
        this.VisibilityLens=GL.GlGetUniformLocation(this.VisibilityProgram,"lens");
        this.VisibilityModel=GL.GlGetUniformLocation(this.VisibilityProgram,"model");
        this.Model=GL.GlGetUniformLocation(this.Geometry,"model");this.Tint=GL.GlGetUniformLocation(this.Geometry,"tint");this.Lens=GL.GlGetUniformLocation(this.Geometry,"lens");
        this.ModelNormalBasis=GL.GlGetUniformLocation(this.Geometry,"normalBasis");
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
        this.ReceiverNormalBasis=GL.GlGetUniformLocation(this.ReceiverProgram,"normalBasis");
        this.ReceiverLens=GL.GlGetUniformLocation(this.ReceiverProgram,"lens");
        GL.GlUseProgram(this.OcclusionProgram);
        GL.GlUniform1i(GL.GlGetUniformLocation(this.OcclusionProgram,"receiverDepth"),3);
        GL.GlUniform1i(GL.GlGetUniformLocation(this.OcclusionProgram,"receiverNormal"),4);
        this.OcclusionLens=GL.GlGetUniformLocation(this.OcclusionProgram,"lens");
        this.OcclusionSettings=GL.GlGetUniformLocation(this.OcclusionProgram,"settings");
        this.SkyRadiance=GL.GlGetUniformLocation(this.Sky,"atmosphere");
        this.SkyLens=GL.GlGetUniformLocation(this.Sky,"rayScale");
        this.DisplayMode=GL.GlGetUniformLocation(this.Display,"displayMode");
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
    public void OnSurfaceChanged(IGL10?Gl,int Width,int Height){
        this.Width=Width;this.Height=Height;
        AndroidGameHost.Input.Resize(Width,Height);
        this.LastFrameTimestamp=0;
        this.ShadowViewportChanged=true;
        this.HasHdrFrame=false;
        this.HasDisplayFrame=false;
        this.DeleteDisplayCache();
        this.Resolution.ResetSamples();
        if(Width>0&&Height>0){
            GL.GlBindFramebuffer(GL.GlFramebuffer,0);
            int[]Bits=[0];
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
    private static(int Texture,int Framebuffer)CreateDepthTarget(int Width,int Height,bool Compare,bool Depth16=false){
        int[]Id=[0];
        GL.GlGenTextures(1,Id,0);var Texture=Id[0];
        GL.GlBindTexture(GL.GlTexture2d,Texture);
        int 内部の形式;
        int 値の型;
        if(Depth16){
            内部の形式=GL.GlDepthComponent16;
            値の型=GL.GlUnsignedShort;
        }else{
            内部の形式=GL3.GlDepthComponent24;
            値の型=GL.GlUnsignedInt;
        }
        GL.GlTexImage2D(GL.GlTexture2d,0,内部の形式,
            Width,Height,0,GL.GlDepthComponent,値の型,null);
        var 補間=GL.GlNearest;
        if(Compare){
            補間=GL.GlLinear;
        }
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMinFilter,補間);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMagFilter,補間);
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
        return(Texture,Framebuffer);
    }
    private void InitializeFilmicCurve(){
        var Table=AndroidFilmicCurve.Create();
        using var Bytes=ByteBuffer.AllocateDirect(Table.Length)!;
        Bytes.Put(Table);
        Bytes.Position(0);
        int[]Id=[0];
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
        if(this.RenderWidth==Width&&this.RenderHeight==Height){return;}
        if(this.Framebuffer==0){
            int[]Id=[0];
            GL.GlGenTextures(1,Id,0);this.Color=Id[0];
            GL.GlGenRenderbuffers(1,Id,0);this.Depth=Id[0];
            GL.GlGenFramebuffers(1,Id,0);this.Framebuffer=Id[0];
        }
        GL.GlBindTexture(GL.GlTexture2d,this.Color);
        GL.GlTexImage2D(GL.GlTexture2d,0,GL.GlRgba,Width,Height,0,GL.GlRgba,GL.GlUnsignedByte,null);
        int Filter;
        if(this.Resolution.Percent==100){
            Filter=GL.GlNearest;
        }else{
            Filter=GL.GlLinear;
        }
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMinFilter,Filter);GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMagFilter,Filter);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureWrapS,GL.GlClampToEdge);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureWrapT,GL.GlClampToEdge);
        GL.GlBindRenderbuffer(GL.GlRenderbuffer,this.Depth);
        GL.GlRenderbufferStorage(GL.GlRenderbuffer,GL.GlDepthComponent16,Width,Height);
        GL.GlBindFramebuffer(GL.GlFramebuffer,this.Framebuffer);
        GL.GlFramebufferTexture2D(GL.GlFramebuffer,GL.GlColorAttachment0,GL.GlTexture2d,this.Color,0);
        GL.GlFramebufferRenderbuffer(GL.GlFramebuffer,GL.GlDepthAttachment,GL.GlRenderbuffer,this.Depth);
        if(GL.GlCheckFramebufferStatus(GL.GlFramebuffer)!=GL.GlFramebufferComplete){throw new InvalidOperationException("Log HDR framebuffer incomplete.");}
        this.RenderWidth=Width;this.RenderHeight=Height;
        // 仮想影のページ選択は描画解像度に依存する。間接光のプローブ履歴はワールド側に残す。
        this.ShadowViewportChanged=true;
        this.HasHdrFrame=false;
    }
    public void OnDrawFrame(IGL10?Gl){
        if(this.Framebuffer==0||this.Width<=0||this.Height<=0){return;}
        var Frame=AndroidGameHost.LatestFrame;
        var Report=AndroidFrameReport.Enabled&&Frame is{Draws.Length:>0};
        long RenderStarted=0;
        if(Report&&AndroidFrameReport.RenderTimingEnabled){
            RenderStarted=Stopwatch.GetTimestamp();
        }
        long IndirectElapsed=0,IndirectUploadElapsed=0;
        if(Frame is{Draws.Length:>0}){
            long Now=Stopwatch.GetTimestamp();
            if(this.LastFrameTimestamp!=0){
                long Elapsed=Stopwatch.GetElapsedTime(this.LastFrameTimestamp,Now).Ticks/10;
                if(this.Resolution.Observe(Elapsed)){this.ResizeRenderTarget();}
            }
            this.LastFrameTimestamp=Now;
        }else{this.LastFrameTimestamp=0;}
        var NewScene=!ReferenceEquals(this.PreparedShadow,Frame);
        // 同じ姿勢でも、前回の予算に収まらなかった影があれば先に仕上げる。
        bool RefreshPages=Frame!=null&&this.NormalizedShadowBias>=0&&this.VirtualShadows.HasPendingPages;
        bool PrepareShadows=NewScene||RefreshPages||this.ShadowViewportChanged;
        bool SameScene=!NewScene||SameVisualFrame(this.PreparedShadow,Frame);
        bool IndirectChanged=false;
        if(Frame?.IndirectInput is{}Input){
            if(this.Indirect==null||this.Indirect.RefreshPending||!SameScene){
                long IndirectStarted=0;
                if(RenderStarted!=0){
                    IndirectStarted=Stopwatch.GetTimestamp();
                }
                IndirectChanged=this.UpdateIndirect(Frame,Input,!SameScene,IndirectStarted!=0,out IndirectUploadElapsed);
                if(IndirectStarted!=0){IndirectElapsed=Stopwatch.GetTimestamp()-IndirectStarted;}
            }
        }else{
            this.Indirect=null;
            IndirectChanged=this.HasIndirectTexture;
            this.HasIndirectTexture=false;
        }
        bool Reuse=this.HasHdrFrame&&!RefreshPages&&!IndirectChanged&&SameScene;
        AndroidGpuFrameTiming?Timing=null;
        if(Frame is{Draws.Length:>0}){
            Timing=this.GpuTiming;
        }
        Timing?.StartFrame();
        Timing?.BeginPass(AndroidGpuFrameTiming.Pass.Shadows);
        if(!Reuse&&Frame!=null){
            if(this.Scene!=Frame.Scene){
                foreach(var B in this.Buffers.Values){B.Delete();}
                this.Buffers.Clear();this.Scene=Frame.Scene;
                this.CoarseShadowFrame=null;
                this.VirtualShadows.Reset();
            }
            if(PrepareShadows){
                this.PrepareFrame(Frame);
                this.ShadowViewportChanged=false;
            }
        }
        Timing?.EndPass();
        int Culled=0;
        if(!Reuse){
            // 受け面の照明が重い場合に、隠れた断片を先に落とす。
            bool Visibility=Frame is{Draws.Length:>0}&&(this.VisibilityOverride??
                (this.HasIndirectTexture&&Frame is{Draws.Length:>1,AmbientOcclusion.Intensity:>0}));
            if(Visibility&&this.CompareVisibility&&Frame is{Draws.Length:>0}&&this.HasIndirectTexture&&this.VirtualShadows.Ready
                &&++this.ComparedGeometryFrames is 1 or 8 or 16 or 32 or 64 or 96 or 128 or 160){
                Culled=this.CompareVisibilityFrame(Frame);
            }else{Culled=this.DrawGeometry(Frame,Timing,Visibility);}
            this.HasHdrFrame=true;
        }
        var Mode=DisplayParameters(Frame);
        if(!Reuse||Mode!=DisplayParameters(this.PreparedShadow)){
            this.HasDisplayFrame=false;
        }
        this.PreparedShadow=Frame;
        Timing?.BeginPass(AndroidGpuFrameTiming.Pass.Display);
        bool ToneMapped=this.Present(Frame,Reuse,Mode);
        Timing?.EndPass();
        if(Report||Timing!=null){
            int Pages;
            if(!Reuse&&PrepareShadows&&this.NormalizedShadowBias>=0&&this.VirtualShadows.Ready){
                Pages=this.VirtualShadows.DirtyPages.Length;
            }else{
                Pages=0;
            }
            Timing?.FinishFrame(this.Resolution.Percent,Pages);
            if(RenderStarted!=0){AndroidFrameReport.RecordRender(Stopwatch.GetTimestamp()-RenderStarted,IndirectElapsed,IndirectUploadElapsed);}
            if(Report){AndroidFrameReport.RecordDisplay(NewScene,Pages,this.Resolution.Percent,!Reuse,ToneMapped,Culled);}
        }
    }
    private static Vector3 DisplayParameters(PortableFrame?Frame){
        var 大気の印=0f;
        if(Frame?.AtmosphereRadiance is not null){
            大気の印=1f;
        }
        var 映画風のトーンの印=0f;
        if(Frame?.UnrealFilmic==true){
            映画風のトーンの印=1f;
        }
        return new(大気の印,映画風のトーンの印,Frame?.VignetteIntensity??0f);
    }
    private bool Present(PortableFrame?Frame,bool Reuse,Vector3 Mode){
        if(!Reuse||!this.CanCacheDisplay||Frame is not{Draws.Length:>0}||!this.EnsureDisplayCache()){
            this.DrawDisplay(Mode,0);
            return true;
        }
        bool ToneMapped=!this.HasDisplayFrame;
        if(ToneMapped){
            // 補間とトーンマッピングの順序を保つため、出力解像度で一度描く。
            this.DrawDisplay(Mode,this.DisplayCacheFramebuffer);
            this.HasDisplayFrame=true;
        }
        GL.GlBindFramebuffer(GL3.GlReadFramebuffer,this.DisplayCacheFramebuffer);
        GL.GlBindFramebuffer(GL3.GlDrawFramebuffer,0);
        GL3.GlBlitFramebuffer(0,0,this.Width,this.Height,0,0,this.Width,this.Height,GL.GlColorBufferBit,GL.GlNearest);
        return ToneMapped;
    }
    private void DrawDisplay(Vector3 Mode,int Target){
        GL3.GlBindVertexArray(0);
        GL.GlBindFramebuffer(GL.GlFramebuffer,Target);GL.GlViewport(0,0,this.Width,this.Height);
        GL.GlDisable(GL.GlDepthTest);GL.GlUseProgram(this.Display);
        GL.GlUniform3f(this.DisplayMode,Mode.X,Mode.Y,Mode.Z);
        GL.GlBindTexture(GL.GlTexture2d,this.Color);GL.GlDrawArrays(GL.GlTriangles,0,3);
    }
    private bool EnsureDisplayCache(){
        if(this.DisplayCacheFramebuffer!=0){return true;}
        int[]Id=[0];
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
    private int CompareVisibilityFrame(PortableFrame Frame){
        int Size=checked(this.RenderWidth*this.RenderHeight*4);
        using var Readback=ByteBuffer.AllocateDirect(Size)!;
        var Baseline=new byte[Size];
        var Candidate=new byte[Size];
        this.DrawGeometry(Frame,null,false);
        Read(Baseline);
        int Culled=this.DrawGeometry(Frame,null,true);
        Read(Candidate);
        int Different=0,Maximum=0;
        for(int Position=0;Position<Size;Position+=4){
            int Difference=0;
            for(int Channel=0;Channel<4;Channel++){
                Difference=Math.Max(Difference,Math.Abs(Baseline[Position+Channel]-Candidate[Position+Channel]));
            }
            if(Difference!=0){Different++;}
            Maximum=Math.Max(Maximum,Difference);
        }
        global::Android.Util.Log.Info("AigeVisibilityCompare",
            $"frame={this.ComparedGeometryFrames} width={this.RenderWidth} height={this.RenderHeight} pixels={Size/4} different={Different} max_channel_delta={Maximum}");
        return Culled;
        void Read(byte[]Output){
            Readback.Position(0);
            GL.GlReadPixels(0,0,this.RenderWidth,this.RenderHeight,GL.GlRgba,GL.GlUnsignedByte,Readback);
            if(GL.GlGetError()!=GL.GlNoError){throw new InvalidOperationException("Visibility comparison readback failed.");}
            Readback.Position(0);
            Readback.Get(Output,0,Output.Length);
        }
    }
    private int DrawGeometry(PortableFrame?Frame,AndroidGpuFrameTiming?Timing,bool Visibility){
        this.VisibleDraws.Clear();
        int Culled=0;
        float HalfFov;
        if(Frame is null){
            HalfFov=0;
        }else{
            HalfFov=MathF.Tan(Frame.Camera.FovYRadians/2);
        }
        float Y;
        if(Frame is null){
            Y=0;
        }else{
            Y=1/HalfFov;
        }
        float X=Y*this.Height/this.Width;
        var Occlusion=Frame?.AmbientOcclusion;
        bool UseVisibleList=Frame is not null&&(Occlusion.HasValue||Visibility);
        if(Frame is not null&&UseVisibleList){
            // AO の深度描画と本描画は同じ視錐台を使うため、可視判定とメッシュ探索を共有する。
            var Near=Frame.Camera.NearZ;
            foreach(var Draw in Frame.Draws){
                var Buffer=this.Buffers[Frame.Scene.AndroidMeshIdentity(Draw)];
                if(Draw.VisibleToCamera&&!AndroidViewCull.Outside(Draw.Pose,Buffer.Bounds,X,Y,Near)){
                    this.VisibleDraws.Add((Draw,Buffer,NormalBasis.FromPose(Draw.Pose)));
                }
            }
            Culled=Frame.Draws.Length-this.VisibleDraws.Count;
        }
        if(Frame is not null&&Occlusion is{}Settings){
            Timing?.BeginPass(AndroidGpuFrameTiming.Pass.ReceiverDepth);
            this.RenderOcclusion(Frame,X,Y,Settings.Intensity,Settings.RadiusMeters,Timing);
        }else{this.DeleteReceiverDepth();}
        if(Frame is not null&&Visibility){
            Timing?.BeginPass(AndroidGpuFrameTiming.Pass.VisibilityDepth);
            this.RenderVisibilityDepth(Frame.Camera,X,Y);
            Timing?.EndPass();
        }
        Timing?.BeginPass(AndroidGpuFrameTiming.Pass.Geometry);
        GL.GlViewport(0,0,this.RenderWidth,this.RenderHeight);GL.GlBindFramebuffer(GL.GlFramebuffer,this.Framebuffer);
        GL.GlClearColor(.24f,.29f,.35f,0);GL.GlClear(GL.GlColorBufferBit|GL.GlDepthBufferBit);
        if(Frame!=null){
            var C=Frame.Camera;
            if(Frame.AtmosphereRadiance is{}Atmosphere){
                GL3.GlBindVertexArray(0);
                GL.GlDisable(GL.GlDepthTest);
                GL.GlUseProgram(this.Sky);
                GL.GlUniform3f(this.SkyRadiance,Atmosphere.X,Atmosphere.Y,Atmosphere.Z);
                GL.GlUniform2f(this.SkyLens,HalfFov*this.Width/this.Height,HalfFov);
                GL.GlDrawArrays(GL.GlTriangles,0,3);
            }
            GL.GlEnable(GL.GlDepthTest);
            GL.GlUseProgram(this.Geometry);
            GL.GlUniform4f(this.Lens,X,Y,C.NearZ,C.FarZ);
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
            var 仮想の影のずれ=-1f;
            var 細部の影のずれ=-1f;
            if(HasPages){
                仮想の影のずれ=this.VirtualShadows.Bias;
                細部の影のずれ=this.VirtualShadows.DetailBias;
            }
            GL.GlUniform1f(this.VirtualBias,仮想の影のずれ);
            GL.GlUniform1f(this.DetailBias,細部の影のずれ);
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
            GL.GlUniform1i(this.LocalLightCount,Frame.LocalLights.Length);
            GL.GlUniform1i(this.LocalLightSampler,5);
            GL.GlUniform1i(this.LocalShadowSampler,6);
            GL.GlActiveTexture(GL.GlTexture0+5);
            GL.GlBindTexture(GL.GlTexture2d,this.LocalLightTexture);
            GL.GlActiveTexture(GL.GlTexture0+6);
            var 局所の影の画像=this.LocalShadowTexture;
            if(局所の影の画像==0){
                局所の影の画像=this.ShadowTexture;
            }
            GL.GlBindTexture(GL.GlTexture2d,局所の影の画像);
            var 間接光の印=0;
            if(this.HasIndirectTexture){
                間接光の印=1;
            }
            GL.GlUniform1i(this.IndirectEnabled,間接光の印);
            GL.GlUniform1i(this.IndirectSampler,7);
            var 可視性の印=0;
            if(Visibility){
                可視性の印=1;
            }
            GL.GlUniform1i(this.VisibilityEnabled,可視性の印);
            GL.GlUniform1i(this.VisibilitySampler,8);
            if(Visibility){
                GL.GlActiveTexture(GL.GlTexture0+8);
                GL.GlBindTexture(GL.GlTexture2d,this.VisibilityTexture);
            }
            GL.GlActiveTexture(GL.GlTexture0+7);
            GL.GlBindTexture(GL.GlTexture2d,this.IndirectTexture);
            GL.GlActiveTexture(GL.GlTexture0);
            StageWorldGrid?PreviousGrid=null;
            int DrawCount;
            if(UseVisibleList){
                DrawCount=this.VisibleDraws.Count;
            }else{
                DrawCount=Frame.Draws.Length;
            }
            for(var Index=0;Index<DrawCount;Index++){
                PortableDraw D;
                MeshBuffers B;
                NormalBasis Normal;
                if(UseVisibleList){
                    (D,B,Normal)=this.VisibleDraws[Index];
                }else{
                    D=Frame.Draws[Index];
                    B=this.Buffers[Frame.Scene.AndroidMeshIdentity(D)];
                    if(!D.VisibleToCamera||AndroidViewCull.Outside(D.Pose,B.Bounds,X,Y,C.NearZ)){Culled++;continue;}
                    Normal=NormalBasis.FromPose(D.Pose);
                }
                this.SubmitMatrix(this.Model,D.Pose);
                this.SubmitNormalBasis(this.ModelNormalBasis,Normal);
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
        Timing?.EndPass();
        return Culled;
    }
    private void RenderVisibilityDepth(Camera Camera,float X,float Y){
        if(this.VisibilityWidth!=this.RenderWidth||this.VisibilityHeight!=this.RenderHeight){
            if(this.VisibilityTexture!=0){
                GL.GlDeleteFramebuffers(1,[this.VisibilityFramebuffer],0);
                GL.GlDeleteTextures(1,[this.VisibilityTexture],0);
            }
            (this.VisibilityTexture,this.VisibilityFramebuffer)=CreateDepthTarget(this.RenderWidth,this.RenderHeight,false,Depth16:true);
            this.VisibilityWidth=this.RenderWidth;this.VisibilityHeight=this.RenderHeight;
            if(AndroidFrameReport.Enabled){
                var 自動の印=0;
                if(this.VisibilityOverride==null){
                    自動の印=1;
                }
                global::Android.Util.Log.Info("AigeVisibilityDepth",
                    $"width={this.VisibilityWidth} height={this.VisibilityHeight} automatic={自動の印}");
            }
        }
        GL.GlBindFramebuffer(GL.GlFramebuffer,this.VisibilityFramebuffer);
        GL.GlViewport(0,0,this.RenderWidth,this.RenderHeight);
        GL.GlEnable(GL.GlDepthTest);
        GL.GlClear(GL.GlDepthBufferBit);
        GL.GlUseProgram(this.VisibilityProgram);
        GL.GlUniform4f(this.VisibilityLens,X,Y,Camera.NearZ,Camera.FarZ);
        foreach(var(Draw,Buffer,_)in this.VisibleDraws){
            this.SubmitMatrix(this.VisibilityModel,Draw.Pose);
            Buffer.Draw();
        }
    }
    private void RenderOcclusion(PortableFrame Frame,float X,float Y,float Intensity,float Radius,AndroidGpuFrameTiming?Timing){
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
        foreach(var(Draw,Buffer,Normal)in this.VisibleDraws){
            this.SubmitMatrix(this.ReceiverModel,Draw.Pose);
            this.SubmitNormalBasis(this.ReceiverNormalBasis,Normal);
            Buffer.Draw();
        }
        Timing?.EndPass();
        Timing?.BeginPass(AndroidGpuFrameTiming.Pass.Occlusion);
        GL.GlBindFramebuffer(GL.GlFramebuffer,this.OcclusionFramebuffer);
        GL.GlDisable(GL.GlDepthTest);
        GL3.GlBindVertexArray(0);
        GL.GlUseProgram(this.OcclusionProgram);
        GL.GlUniform4f(this.OcclusionLens,X,Y,Camera.NearZ,Camera.FarZ);
        GL.GlUniform2f(this.OcclusionSettings,Intensity,Radius);
        GL.GlActiveTexture(GL.GlTexture3);
        GL.GlBindTexture(GL.GlTexture2d,this.ReceiverTexture);
        GL.GlActiveTexture(GL.GlTexture4);
        GL.GlBindTexture(GL.GlTexture2d,this.ReceiverNormal);
        GL.GlActiveTexture(GL.GlTexture0);
        GL.GlDrawArrays(GL.GlTriangles,0,3);
        Timing?.EndPass();
    }
    private void CreateOcclusionTargets(int Width,int Height){
        try{
            (this.ReceiverTexture,this.ReceiverFramebuffer)=CreateDepthTarget(Width,Height,Compare:false);
            this.ReceiverNormal=CreateOcclusionColor(Width,Height);
            GL.GlBindFramebuffer(GL.GlFramebuffer,this.ReceiverFramebuffer);
            AttachOcclusionColor(this.ReceiverNormal);
            this.OcclusionTexture=CreateOcclusionColor(Width,Height);
            int[]Id=[0];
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
        int[]Id=[0];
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
    private static bool SameVisualFrame(PortableFrame?Before,PortableFrame?After)=>
        Before!=null&&After!=null&&ReferenceEquals(Before.Scene,After.Scene)
        &&Before.Camera.FovYRadians==After.Camera.FovYRadians&&Before.Camera.NearZ==After.Camera.NearZ
        &&Before.Camera.FarZ==After.Camera.FarZ&&Before.TowardLight==After.TowardLight
        &&Before.WorldUp==After.WorldUp&&Before.WorldRight==After.WorldRight
        &&Before.Sun==After.Sun&&Before.Ambient==After.Ambient&&Before.AtmosphereRadiance==After.AtmosphereRadiance
        &&Before.LowerAmbient==After.LowerAmbient
        &&Before.AmbientOcclusion==After.AmbientOcclusion
        &&Before.IndirectInput==After.IndirectInput
        &&Before.LocalExposure==After.LocalExposure
        &&Before.LocalLights.AsSpan().SequenceEqual(After.LocalLights)
        &&Before.LocalShadowAllocations.AsSpan().SequenceEqual(After.LocalShadowAllocations)
        &&Before.PointFaces.AsSpan().SequenceEqual(After.PointFaces)
        &&Before.ShadowBiasMeters==After.ShadowBiasMeters&&Before.ShadowView==After.ShadowView
        &&Before.Draws.AsSpan().SequenceEqual(After.Draws);
    private bool UpdateIndirect(PortableFrame Frame,in PortableIndirectInput Input,bool Changed,bool MeasureUpload,out long UploadElapsed){
        UploadElapsed=0;
        if(!ReferenceEquals(this.PreparedShadow?.Scene,Frame.Scene)){this.Indirect=null;}
        var Lighting=this.Indirect??=new();
        if(Changed){Lighting.InvalidateConvergence();}
        Frame.UpdateIndirect(Lighting,Input);
        if(!Lighting.GridReady){
            bool PreviouslyReady=this.HasIndirectTexture;
            this.HasIndirectTexture=false;
            return PreviouslyReady;
        }
        // 静止中は未完成の更新で HDR キャッシュを無効化せず、収束時に一度だけ反映する。
        if(!Changed&&this.HasIndirectTexture&&Lighting.RefreshPending){return false;}
        var Data=MemoryMarshal.Cast<Vector4,float>(Lighting.Packet);
        const int RowSize=IndirectDataWidth*4;
        int Rows=(Data.Length+RowSize-1)/RowSize;
        bool FullUpload=!this.HasIndirectTexture||this.IndirectTexture==0||this.IndirectUploadedRows!=Rows;
        if(!FullUpload&&MemoryMarshal.AsBytes(Data).SequenceEqual(MemoryMarshal.AsBytes(this.IndirectStaging.AsSpan(0,Data.Length)))){
            return false;
        }
        long UploadStarted=0;
        if(MeasureUpload){
            UploadStarted=Stopwatch.GetTimestamp();
        }
        GL.GlActiveTexture(GL.GlTexture0+7);
        if(this.IndirectTexture==0){
            int[]Id=[0];
            GL.GlGenTextures(1,Id,0);
            this.IndirectTexture=Id[0];
            GL.GlBindTexture(GL.GlTexture2d,this.IndirectTexture);
            GL.GlTexImage2D(GL.GlTexture2d,0,GL3.GlRgba32f,IndirectDataWidth,IndirectDataRows,0,GL.GlRgba,GL.GlFloat,null);
            GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMinFilter,GL.GlNearest);
            GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMagFilter,GL.GlNearest);
        }
        GL.GlBindTexture(GL.GlTexture2d,this.IndirectTexture);
        if(this.IndirectUpload==null){
            this.IndirectStaging=new float[IndirectDataWidth*IndirectDataRows*4];
            this.IndirectUpload=ByteBuffer.AllocateDirect(this.IndirectStaging.Length*sizeof(float))!;
            this.IndirectUpload.Order(ByteOrder.NativeOrder()!);
            this.IndirectFloats=this.IndirectUpload.AsFloatBuffer()!;
        }
        int Row=0;
        while(Row<Rows){
            if(!FullUpload&&!this.IndirectRowChanged(Data,Row,RowSize)){Row++;continue;}
            int First=Row++;
            while(Row<Rows&&(FullUpload||this.IndirectRowChanged(Data,Row,RowSize))){Row++;}
            int Offset=First*RowSize;
            int Length=(Row-First)*RowSize;
            Data.Slice(Offset,Math.Min(Length,Data.Length-Offset)).CopyTo(this.IndirectStaging.AsSpan(Offset));
            this.IndirectFloats!.Position(0);
            this.IndirectFloats.Put(this.IndirectStaging!,Offset,Length);
            GL.GlTexSubImage2D(GL.GlTexture2d,0,0,First,IndirectDataWidth,Row-First,GL.GlRgba,GL.GlFloat,this.IndirectUpload);
            if(MeasureUpload){AndroidFrameReport.RecordIndirectUploadRows(Row-First);}
        }
        this.IndirectUploadedRows=Rows;
        if(UploadStarted!=0){UploadElapsed=Stopwatch.GetTimestamp()-UploadStarted;}
        if(!this.HasIndirectTexture&&AndroidFrameReport.Enabled){
            int Probes=(Lighting.Packet.Length-PortableIndirectLighting.HeaderVectors)/PortableIndirectLighting.VectorsPerProbe;
            global::Android.Util.Log.Info("AigeIndirectLight",$"probes={Probes} upload_gl_error={GL.GlGetError()}");
        }
        GL.GlActiveTexture(GL.GlTexture0);
        this.HasIndirectTexture=true;
        return true;
    }
    private bool IndirectRowChanged(ReadOnlySpan<float>Data,int Row,int RowSize){
        int Offset=Row*RowSize;
        int Length=Math.Min(RowSize,Data.Length-Offset);
        return!MemoryMarshal.AsBytes(Data.Slice(Offset,Length))
            .SequenceEqual(MemoryMarshal.AsBytes(this.IndirectStaging.AsSpan(Offset,Length)));
    }
    private void PrepareFrame(PortableFrame Frame){
        var Projection=new DirectionalShadowProjection(Frame.TowardLight,Frame.WorldUp,Frame.WorldRight);
        var HasCaster=false;
        foreach(var Draw in Frame.Draws){
            var Identity=Frame.Scene.AndroidMeshIdentity(Draw);
            if(Identity is AndroidSkinMesh or PortableProceduralMesh){this.ActiveSkins.Add(Identity);}
            if(!this.Buffers.TryGetValue(Identity,out var Mesh)){
                this.Buffers[Identity]=Mesh=UploadMesh(Frame.Scene.AndroidGeometry(Draw),Draw.MeshRevision);
            }else if(Mesh.Revision!=Draw.MeshRevision){
                var Geometry=Frame.Scene.AndroidGeometry(Draw);
                UploadVertices(Mesh.VertexBuffer,Geometry,GL.GlDynamicDraw);
                this.Buffers[Identity]=Mesh=Mesh with{Bounds=Geometry.Bounds,Revision=Draw.MeshRevision};
            }
            if(Frame.ShadowBiasMeters.HasValue){Projection.Include(Draw.Pose,Mesh.Bounds);}
            HasCaster|=Draw.CastsShadow;
        }
        foreach(var Identity in this.Buffers.Keys){
            if((Identity is AndroidSkinMesh or PortableProceduralMesh)&&!this.ActiveSkins.Contains(Identity)){this.StaleSkins.Add(Identity);}
        }
        foreach(var Identity in this.StaleSkins){
            if(this.Buffers.Remove(Identity,out var Stale)){Stale.Delete();}
        }
        this.StaleSkins.Clear();
        this.ActiveSkins.Clear();
        this.NormalizedShadowBias=-1;
        if(HasCaster&&Frame.ShadowBiasMeters is{}Bias){
            var(Matrix,NormalizedBias)=Projection.Finish(Bias);
            this.NormalizedShadowBias=NormalizedBias;
            if(Matrix!=this.ShadowMatrix||!SameCasters(this.CoarseShadowFrame,Frame)){
                this.ShadowMatrix=Matrix;
                this.RenderShadow(Frame);
            }
            this.CoarseShadowFrame=Frame;
            var ScaleX=new Vector3(Matrix.M11,Matrix.M21,Matrix.M31).Length();
            var ScaleY=new Vector3(Matrix.M12,Matrix.M22,Matrix.M32).Length();
            var CoarseTexelMeters=2/(ShadowSize*MathF.Max(ScaleX,ScaleY));
            this.VirtualShadows.Prepare(Frame,this.RenderWidth,this.RenderHeight,this.Width/(float)this.Height,Bias,CoarseTexelMeters);
            if(this.VirtualShadows.Ready&&!this.VirtualShadows.DirtyPages.IsEmpty){this.RenderVirtualShadow(Frame);}
        }
        this.RenderLocalShadows(Frame);
    }
    private void RenderLocalShadows(PortableFrame Frame){
        this.LocalShadows.Update(Frame);
        if(this.LocalLightRevision==this.LocalShadows.Revision){return;}
        this.LocalLightRevision=this.LocalShadows.Revision;
        if(Frame.LocalLights.Length==0){return;}
        var Bytes=this.LocalShadows.Packet;
        var Plan=MemoryMarshal.Cast<byte,float>(Bytes.AsSpan());
        var DataFloats=(int)Plan[0];
        GL.GlActiveTexture(GL.GlTexture0+5);
        if(this.LocalLightTexture==0){
            int[]Id=[0];
            GL.GlGenTextures(1,Id,0);
            this.LocalLightTexture=Id[0];
            GL.GlBindTexture(GL.GlTexture2d,this.LocalLightTexture);
            GL.GlTexImage2D(GL.GlTexture2d,0,GL3.GlRgba32f,LocalLightDataWidth,LocalLightDataRows,0,GL.GlRgba,GL.GlFloat,null);
            GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMinFilter,GL.GlNearest);
            GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMagFilter,GL.GlNearest);
        }
        GL.GlBindTexture(GL.GlTexture2d,this.LocalLightTexture);
        var Upload=this.LocalLightUpload??=ByteBuffer.AllocateDirect(LocalLightDataWidth*LocalLightDataRows*16)!;
        Upload.Position(0);
        Upload.Put(Bytes,sizeof(float),DataFloats*sizeof(float));
        Upload.Position(0);
        var Rows=(DataFloats/4+LocalLightDataWidth-1)/LocalLightDataWidth;
        GL.GlTexSubImage2D(GL.GlTexture2d,0,0,0,LocalLightDataWidth,Rows,GL.GlRgba,GL.GlFloat,Upload);
        GL.GlActiveTexture(GL.GlTexture0);
        var Start=DataFloats+1;
        if(Start==Plan.Length){return;}
        if(this.LocalShadowFramebuffer==0){
            var Size=PortableLocalShadowPages.AtlasSize;
            (this.LocalShadowTexture,this.LocalShadowFramebuffer)=CreateDepthTarget(Size,Size,Compare:true);
        }
        GL.GlActiveTexture(GL.GlTexture0+6);
        GL.GlBindTexture(GL.GlTexture2d,0);
        GL.GlActiveTexture(GL.GlTexture0);
        GL.GlBindFramebuffer(GL.GlFramebuffer,this.LocalShadowFramebuffer);
        GL.GlEnable(GL.GlScissorTest);
        for(var Offset=Start;Offset<Plan.Length;){
            var Projection=MemoryMarshal.Read<Matrix4x4>(Bytes.AsSpan(Offset*sizeof(float)));
            var X=(int)Plan[Offset+16];var Y=(int)Plan[Offset+17];var Count=(int)Plan[Offset+18];
            const int Size=LocalShadowPages.PhysicalSize;
            GL.GlViewport(X,Y,Size,Size);
            GL.GlScissor(X,Y,Size,Size);
            this.BeginShadowTile(Projection);
            Offset+=19;
            for(var I=0;I<Count;I++){this.DrawShadowCaster(Frame.Draws[(int)Plan[Offset+I]]);}
            Offset+=Count;
        }
        GL.GlDisable(GL.GlScissorTest);
    }
    private static bool SameCasters(PortableFrame?Previous,PortableFrame Frame){
        if(Previous==null||Previous.Draws.Length!=Frame.Draws.Length){return false;}
        for(var I=0;I<Frame.Draws.Length;I++){
            var A=Previous.Draws[I];var B=Frame.Draws[I];
            if(A.CastsShadow!=B.CastsShadow||B.CastsShadow&&(A.Mesh!=B.Mesh||A.Pose!=B.Pose||A.MeshRevision!=B.MeshRevision)){return false;}
        }
        return true;
    }
    private static void UploadVertices(int Buffer,AndroidIndexedMesh Mesh,int Usage){
        GL.GlBindBuffer(GL.GlArrayBuffer,Buffer);
        int VertexBytes=checked(Mesh.Vertices.Length*sizeof(float));
        using var Bytes=ByteBuffer.AllocateDirect(VertexBytes)!;
        Bytes.Order(ByteOrder.NativeOrder()!);
        using var Floats=Bytes.AsFloatBuffer()!;
        Floats.Put(Mesh.Vertices);
        Floats.Position(0);
        GL.GlBufferData(GL.GlArrayBuffer,VertexBytes,Floats,Usage);
    }
    private static MeshBuffers UploadMesh(AndroidIndexedMesh Mesh,uint Revision){
        int[]Array=[0];
        GL3.GlGenVertexArrays(1,Array,0);
        GL3.GlBindVertexArray(Array[0]);
        int[]Ids=[0,0];
        GL.GlGenBuffers(2,Ids,0);
        var 使い方=GL.GlDynamicDraw;
        if(Revision==0){
            使い方=GL.GlStaticDraw;
        }
        UploadVertices(Ids[0],Mesh,使い方);
        GL.GlEnableVertexAttribArray(0);
        GL.GlEnableVertexAttribArray(1);
        GL.GlVertexAttribPointer(0,3,GL.GlFloat,false,24,0);
        GL.GlVertexAttribPointer(1,3,GL.GlFloat,false,24,12);
        GL.GlBindBuffer(GL.GlElementArrayBuffer,Ids[1]);
        if(Mesh.Indices16 is{}Indices16){
            int Size=checked(Indices16.Length*sizeof(short));
            using var IndexBytes=ByteBuffer.AllocateDirect(Size)!;
            IndexBytes.Order(ByteOrder.NativeOrder()!);
            using var Buffer=IndexBytes.AsShortBuffer()!;
            Buffer.Put(Indices16);
            Buffer.Position(0);
            GL.GlBufferData(GL.GlElementArrayBuffer,Size,Buffer,GL.GlStaticDraw);
            return new(Array[0],Ids[0],Ids[1],Indices16.Length,GL.GlUnsignedShort,Mesh.Bounds,Revision);
        }
        var Indices32=Mesh.Indices32!;
        int Size32=checked(Indices32.Length*sizeof(int));
        using var IndexBytes32=ByteBuffer.AllocateDirect(Size32)!;
        IndexBytes32.Order(ByteOrder.NativeOrder()!);
        using var Buffer32=IndexBytes32.AsIntBuffer()!;
        Buffer32.Put(Indices32);
        Buffer32.Position(0);
        GL.GlBufferData(GL.GlElementArrayBuffer,Size32,Buffer32,GL.GlStaticDraw);
        return new(Array[0],Ids[0],Ids[1],Indices32.Length,GL.GlUnsignedInt,Mesh.Bounds,Revision);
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
        this.Buffers[this.Scene!.AndroidMeshIdentity(Draw)].Draw();
    }
    private void SubmitMatrix(int Location,in Matrix4x4 M){
        var Data=this.MatrixData;
        Data[0]=M.M11;Data[1]=M.M12;Data[2]=M.M13;Data[3]=M.M14;
        Data[4]=M.M21;Data[5]=M.M22;Data[6]=M.M23;Data[7]=M.M24;
        Data[8]=M.M31;Data[9]=M.M32;Data[10]=M.M33;Data[11]=M.M34;
        Data[12]=M.M41;Data[13]=M.M42;Data[14]=M.M43;Data[15]=M.M44;
        GL.GlUniformMatrix4fv(Location,1,false,Data,0);
    }
    private void SubmitNormalBasis(int Location,in NormalBasis Basis){
        var Data=this.NormalData;
        Data[0]=Basis.X.X;Data[1]=Basis.X.Y;Data[2]=Basis.X.Z;
        Data[3]=Basis.Y.X;Data[4]=Basis.Y.Y;Data[5]=Basis.Y.Z;
        Data[6]=Basis.Z.X;Data[7]=Basis.Z.Y;Data[8]=Basis.Z.Z;
        GL.GlUniformMatrix3fv(Location,1,false,Data,0);
    }
}
