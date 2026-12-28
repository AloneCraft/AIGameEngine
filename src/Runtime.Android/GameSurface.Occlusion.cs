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
        foreach(var Draw in Frame.Draws.Span){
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
}
