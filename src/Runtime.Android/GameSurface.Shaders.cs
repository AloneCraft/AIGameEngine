using Android.Opengl;
using System.Diagnostics;
using Java.Nio;
using Javax.Microedition.Khronos.Opengles;
using EGLConfig=Javax.Microedition.Khronos.Egl.EGLConfig;
using AIGameEngine.Runtime.Windows;
using AIGameEngine.Rendering;
using System.Numerics;
using GL=Android.Opengl.GLES20;
using GL3=Android.Opengl.GLES30;

namespace AIGameEngine.Runtime.Android;

internal sealed partial class GameSurface {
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
}
