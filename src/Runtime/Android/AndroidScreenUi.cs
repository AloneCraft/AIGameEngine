using System.Numerics;
using System.Runtime.InteropServices;
using Android.Opengl;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using Java.Nio;
using GL=Android.Opengl.GLES20;
using GL3=Android.Opengl.GLES30;

namespace CSharpGameEngine.Runtime.Android;

/// <summary>
/// 画面の UI を、できあがった絵の上に OpenGL ES で重ねる。3D を止める画面が開いている間に敷く絵も持つ。GL のスレッドだけで使う。
/// </summary>
internal sealed class AndroidScreenUi {
    private const int CornerBytes=32;
    /// <summary>描き方の番号と式は、Windows の ScreenPSMain（StagePresentationShaderSource.cs）とブラウザーの screen.wgsl にそろえる。</summary>
    private const string Vertex="""
        #version 300 es
        layout(location=0) in vec2 position;
        layout(location=1) in vec2 corner;
        layout(location=2) in vec4 tint;
        uniform highp vec4 frame;
        out highp vec2 uv;
        out highp vec4 color;
        void main(){
          uv=corner;
          color=tint;
          gl_Position=vec4(position.x*2./frame.x-1.,1.-position.y*2./frame.y,0.,1.);
        }
        """;
    private const string Fragment="""
        #version 300 es
        precision highp float;
        precision highp int;
        // 幅、高さ、描き方の番号、点の大きさ（後ろの色では、元の色の濃さ）
        uniform highp vec4 frame;
        uniform vec2 origin;
        uniform sampler2D image;
        uniform sampler2D behind;
        in highp vec2 uv;
        in highp vec4 color;
        out vec4 result;
        void main(){
          // 傾きを使う計算は、分かれ道の前で全部済ませる。
          vec4 texel=texture(image,uv);
          vec4 change=fwidth(texel);
          // OpenGL の縦は下から数えるので、縦の傾きの向きを直す。
          vec2 across=dFdx(uv);
          vec2 down=-dFdy(uv);
          vec2 here=vec2(gl_FragCoord.x,frame.y-gl_FragCoord.y);
          if(frame.z>8.5){
            vec2 delta=origin+(floor((here-origin)/frame.w)+.5)*frame.w-here;
            vec2 at=uv+across*delta.x+down*delta.y;
            float way=floor(color.r);
            vec4 plain=vec4((color.r-way)*2.-.5,color.gba);
            ivec2 size=textureSize(image,0);
            if(way<.5){
              result=texelFetch(image,clamp(ivec2(floor(at*vec2(size))),ivec2(0),size-1),0)*plain;
            }else{
              int code=int(way+.5)-1;
              vec2 fine=vec2(size)*1024.;
              vec2 nextAcross=floor(across*frame.w*fine+.5)/fine;
              vec2 nextDown=floor(down*frame.w*fine+.5)/fine;
              at=(floor((uv+(nextAcross*delta.x+nextDown*delta.y)/frame.w)*fine)+.5)/fine;
              float center=textureLod(image,at,0.)[code&3];
              float right=textureLod(image,at+nextAcross,0.)[code&3];
              float under=textureLod(image,at+nextDown,0.)[code&3];
              float perDot=max(abs(right-center),abs(under-center));
              result=vec4(plain.rgb,plain.a*step(float(code>>2)/256.-.25*min(perDot,.3),center));
            }
          }else if(frame.z>7.5){
            vec3 shown=texelFetch(behind,ivec2(gl_FragCoord.xy),0).rgb;
            float grey=dot(shown,vec3(.2126,.7152,.0722));
            result=vec4(clamp(mix(vec3(grey),shown,frame.w)*color.rgb,0.,1.),color.a);
          }else if(frame.z>6.5){
            float way=floor(color.r);
            vec4 plain=vec4((color.r-way)*2.-.5,color.gba);
            if(way<.5){
              result=texel*plain;
            }else{
              int code=int(way+.5)-1;
              float inside=texel[code&3];
              float edge=float(code>>2)/256.;
              float width=max(change[code&3],1./255.);
              result=vec4(plain.rgb,plain.a*smoothstep(edge-width,edge+width,inside));
            }
          }else if(frame.z>2.5){
            vec2 delta=origin+(floor((here-origin)/frame.w)+.5)*frame.w-here;
            vec2 at=uv+across*delta.x+down*delta.y;
            float center=textureLod(image,at,0.).a;
            float right=textureLod(image,at+across*frame.w,0.).a;
            float under=textureLod(image,at+down*frame.w,0.).a;
            float perDot=max(abs(right-center),abs(under-center));
            result=vec4(color.rgb,color.a*step(.5-.25*min(perDot,.3),center));
          }else if(frame.z>1.5){
            ivec2 size=textureSize(image,0);
            result=texelFetch(image,clamp(ivec2(uv*vec2(size)),ivec2(0),size-1),0)*color;
          }else if(frame.z>.5){
            float width=max(change.a,1./255.);
            result=vec4(color.rgb,color.a*smoothstep(.5-width,.5+width,texel.a));
          }else{
            result=texel*color;
          }
        }
        """;
    private const string KeptVertex="""
        #version 300 es
        void main(){gl_Position=vec4(vec2((gl_VertexID<<1)&2,gl_VertexID&2)*2.-1.,0.,1.);}
        """;
    private const string KeptFragment="""
        #version 300 es
        precision highp float;
        uniform sampler2D kept;
        out vec4 result;
        void main(){result=vec4(texelFetch(kept,ivec2(gl_FragCoord.xy),0).rgb,1.);}
        """;
    private readonly Dictionary<RenderTextureResource,int>Images=[];
    private readonly SceneHold Scene=new();
    private ScreenLayerRecorder?Recorder;
    private int Program,FrameAt,OriginAt,KeptProgram,Corners,CornerArray;
    private (int Texture,int Width,int Height)Behind,Kept;
    private ByteBuffer?Bytes;

    /// <summary>GL の置き場が全部消えた後に呼ぶ。</summary>
    internal void Start(Func<string,string,int>Link){
        this.Images.Clear();
        this.Behind=this.Kept=default;
        this.Scene.Forget();
        this.Recorder=null;
        this.Program=Link(Vertex,Fragment);
        this.FrameAt=GL.GlGetUniformLocation(this.Program,"frame");
        this.OriginAt=GL.GlGetUniformLocation(this.Program,"origin");
        GL.GlUseProgram(this.Program);
        GL.GlUniform1i(GL.GlGetUniformLocation(this.Program,"image"),0);
        GL.GlUniform1i(GL.GlGetUniformLocation(this.Program,"behind"),1);
        this.KeptProgram=Link(KeptVertex,KeptFragment);
        GL.GlUseProgram(this.KeptProgram);
        GL.GlUniform1i(GL.GlGetUniformLocation(this.KeptProgram,"kept"),0);
        int[]Id=[0];
        GL.GlGenBuffers(1,Id,0);
        this.Corners=Id[0];
        GL3.GlGenVertexArrays(1,Id,0);
        this.CornerArray=Id[0];
        GL3.GlBindVertexArray(this.CornerArray);
        GL.GlBindBuffer(GL.GlArrayBuffer,this.Corners);
        foreach(var (Place,Count,Offset) in new[]{(0,2,0),(1,2,8),(2,4,16)}){
            GL.GlEnableVertexAttribArray(Place);
            GL.GlVertexAttribPointer(Place,Count,GL.GlFloat,false,CornerBytes,Offset);
        }
        GL3.GlBindVertexArray(0);
    }
    /// <summary>画面か、粗く描く大きさが変わった。</summary>
    internal void Resized()=>this.Scene.Forget();
    /// <summary>このフレームの 3D の絵の扱い。</summary>
    internal StageSceneHold Next(ScreenLayerFrame Frame)=>this.Scene.Next(Frame.HoldsScene);

    /// <summary>画面へ出す絵に重ねる。<paramref name="Hold"/> が Show なら、取っておいた絵を先に敷く。</summary>
    internal void Draw(ScreenLayerRecorder Recorder,ScreenLayerFrame Frame,StageSceneHold Hold,int Width,int Height){
        GL.GlBindFramebuffer(GL.GlFramebuffer,0);
        GL.GlViewport(0,0,Width,Height);
        GL.GlDisable(GL.GlDepthTest);
        GL.GlActiveTexture(GL.GlTexture0);
        if(Hold==StageSceneHold.Keep){ Copy(ref this.Kept,Width,Height); }
        if(Hold==StageSceneHold.Show){
            GL3.GlBindVertexArray(0);
            GL.GlUseProgram(this.KeptProgram);
            GL.GlBindTexture(GL.GlTexture2d,this.Kept.Texture);
            GL.GlDrawArrays(GL.GlTriangles,0,3);
        }
        this.Scene.Settle(Hold);
        if(!ReferenceEquals(this.Recorder,Recorder)){
            // ゲームを始め直したか、GL の置き場が消えた。前の絵は、もう使わない。
            foreach(var Texture in this.Images.Values){ GL.GlDeleteTextures(1,[Texture],0); }
            this.Images.Clear();
            this.Recorder=Recorder;
            Recorder.Restart();
        }
        // 描く側を作り直した直後は、絵がまだ無い古いフレームが 1 つ残っている。
        if(Recorder.TryApply(Frame,this.Upload)&&Frame.Batches.Length>0){ this.DrawBatches(Frame,Width,Height); }
        GL.GlActiveTexture(GL.GlTexture0);
    }
    private void DrawBatches(ScreenLayerFrame Frame,int Width,int Height){
        var Corners=MemoryMarshal.AsBytes(Frame.Vertices.AsSpan());
        GL3.GlBindVertexArray(this.CornerArray);
        GL.GlBindBuffer(GL.GlArrayBuffer,this.Corners);
        GL.GlBufferData(GL.GlArrayBuffer,Corners.Length,this.Fill(Corners),GL.GlStreamDraw);
        GL.GlUseProgram(this.Program);
        GL.GlEnable(GL.GlBlend);
        // 画面の濃さは、いつも 1 のままにする。
        GL.GlBlendFuncSeparate(GL.GlSrcAlpha,GL.GlOneMinusSrcAlpha,GL.GlZero,GL.GlOne);
        foreach(var Batch in Frame.Batches){
            if(Batch.Shading==RenderScreenShading.Behind){
                GL.GlActiveTexture(GL.GlTexture1);
                Copy(ref this.Behind,Width,Height);
                GL.GlActiveTexture(GL.GlTexture0);
            }else if(this.Images.TryGetValue(Batch.Texture,out var Image)){
                GL.GlBindTexture(GL.GlTexture2d,Image);
            }else{
                continue;
            }
            // 三角形の座標は、このフレームを作った時の大きさで書いてある。
            GL.GlUniform4f(this.FrameAt,Frame.Width,Frame.Height,(int)Batch.Shading,Batch.PixelScale);
            GL.GlUniform2f(this.OriginAt,Batch.PixelOrigin.X,Batch.PixelOrigin.Y);
            GL.GlDrawArrays(GL.GlTriangles,Batch.FirstVertex,Batch.VertexCount);
        }
        GL.GlDisable(GL.GlBlend);
        GL3.GlBindVertexArray(0);
    }
    /// <summary>画面に今ある絵を写す。大きさが同じなら使い回す。</summary>
    private static void Copy(ref (int Texture,int Width,int Height)Target,int Width,int Height){
        if(Target.Texture!=0&&(Target.Width,Target.Height)==(Width,Height)){
            GL.GlBindTexture(GL.GlTexture2d,Target.Texture);
            GL.GlCopyTexSubImage2D(GL.GlTexture2d,0,0,0,0,0,Width,Height);
            return;
        }
        if(Target.Texture!=0){ GL.GlDeleteTextures(1,[Target.Texture],0); }
        Target=(Create(GL.GlNearest),Width,Height);
        // 濃さの無い画面からも写せるように、赤緑青だけにする。
        GL.GlCopyTexImage2D(GL.GlTexture2d,0,GL.GlRgb,0,0,Width,Height,0);
    }
    private static int Create(int Filter){
        int[]Id=[0];
        GL.GlGenTextures(1,Id,0);
        GL.GlBindTexture(GL.GlTexture2d,Id[0]);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMinFilter,Filter);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureMagFilter,Filter);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureWrapS,GL.GlClampToEdge);
        GL.GlTexParameteri(GL.GlTexture2d,GL.GlTextureWrapT,GL.GlClampToEdge);
        return Id[0];
    }
    private void Upload(RenderTextureResource Texture,int X,int Y,int Width,int Height,ReadOnlySpan<byte>Rgba8){
        if(this.Images.TryGetValue(Texture,out var Image)){
            GL.GlBindTexture(GL.GlTexture2d,Image);
        }else{
            this.Images[Texture]=Create(GL.GlLinear);
            GL.GlTexImage2D(GL.GlTexture2d,0,GL.GlRgba,Texture.Width,Texture.Height,0,GL.GlRgba,GL.GlUnsignedByte,null);
        }
        GL.GlTexSubImage2D(GL.GlTexture2d,0,X,Y,Width,Height,GL.GlRgba,GL.GlUnsignedByte,this.Fill(Rgba8));
    }
    private ByteBuffer Fill(ReadOnlySpan<byte>Data){
        if(this.Bytes is null||this.Bytes.Capacity()<Data.Length){
            this.Bytes?.Dispose();
            this.Bytes=ByteBuffer.AllocateDirect(Math.Max(Data.Length*2,65536))!;
        }
        this.Bytes.Clear();
        Marshal.Copy(Data.ToArray(),0,this.Bytes.GetDirectBufferAddress(),Data.Length);
        return this.Bytes;
    }
}
