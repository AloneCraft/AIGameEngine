using Android.Opengl;
using System.Diagnostics;
using Java.Nio;
using Javax.Microedition.Khronos.Opengles;
using EGLConfig=Javax.Microedition.Khronos.Egl.EGLConfig;
using AIGameEngine.Runtime.Windows;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Pipeline;
using System.Numerics;
using GL=Android.Opengl.GLES20;
using GL3=Android.Opengl.GLES30;

namespace AIGameEngine.Runtime.Android;

/// <param name="Density">160 分の 1 インチが何画素になるか。</param>
internal sealed partial class GameSurface(float Density):Java.Lang.Object,GLSurfaceView.IRenderer {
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
            foreach(var D in Frame.Draws.Span){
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
        &&Before.Draws.Span.SequenceEqual(After.Draws.Span);
    private void SubmitMatrix(int Location,in Matrix4x4 M){
        var Data=this.MatrixData;
        Data[0]=M.M11;Data[1]=M.M12;Data[2]=M.M13;Data[3]=M.M14;
        Data[4]=M.M21;Data[5]=M.M22;Data[6]=M.M23;Data[7]=M.M24;
        Data[8]=M.M31;Data[9]=M.M32;Data[10]=M.M33;Data[11]=M.M34;
        Data[12]=M.M41;Data[13]=M.M42;Data[14]=M.M43;Data[15]=M.M44;
        GL.GlUniformMatrix4fv(Location,1,false,Data,0);
    }
}
