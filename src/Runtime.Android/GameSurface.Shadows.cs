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

    private void PrepareFrame(PortableFrame Frame){
        var Projection=new DirectionalShadowProjection(Frame.TowardLight,Frame.WorldUp,Frame.WorldRight);
        var HasCaster=false;
        foreach(var Draw in Frame.Draws.Span){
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
        var PrevDraws=Previous.Draws.Span;
        var CurrDraws=Frame.Draws.Span;
        for(var I=0;I<CurrDraws.Length;I++){
            var A=PrevDraws[I];var B=CurrDraws[I];
            if(A.CastsShadow!=B.CastsShadow||B.CastsShadow&&(A.Mesh!=B.Mesh||A.Pose!=B.Pose)){return false;}
        }
        return true;
    }
    private static MeshBuffers UploadMesh(PortableMeshData Mesh){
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
        foreach(var Draw in Frame.Draws.Span){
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
                this.DrawShadowCaster(Frame.Draws.Span[Index]);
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
}
