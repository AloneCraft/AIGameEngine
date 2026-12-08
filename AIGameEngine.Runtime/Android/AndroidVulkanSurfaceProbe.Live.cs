#if CGE_ANDROID_VULKAN_SHADERS
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Runtime.Portable;
using AIGameEngine.Runtime.Windows;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;

namespace AIGameEngine.Runtime.Android;

internal sealed partial class AndroidVulkanSurfaceProbe {
    private static unsafe partial class Vulkan {
        private sealed class LiveScene:IDisposable {
            private static readonly Extent2 ShadowSize=new(){Width=1024,Height=1024};
            private readonly nint Physical,Device;
            private readonly Extent2 Size;
            private readonly GraphicsPass Scene=null!,Display=null!;
            private readonly GraphicsPass? ShadowPass;
            private readonly ImageResource? ShadowMap;
            private readonly FramebufferResource? ShadowTarget;
            private readonly VirtualAtlasState? Virtual;
            private readonly LocalAtlasState? Local;
            private Matrix4x4 LastShadowProjection;
            private PortableFrame? LastShadowFrame;
            private bool ShadowReady;
            private int ShadowUpdates,LastCasterCount;
            private long ShadowReportStart;
            private readonly AdaptiveRenderResolution Resolution=new();
            private readonly int FixedScale;
            private readonly bool ReuseHdr;
            private LiveTargets? Targets;
            private PortableFrame? LastHdrFrame;
            private readonly (ImageViewResource View,FramebufferResource Target)[] Windows;
            private readonly SurfaceImages SurfaceImages;
            private readonly LiveSubmitter Submitter=null!;
            private readonly LiveGpuTiming? GpuTiming;
            private readonly Dictionary<object,LiveMesh> Meshes=new(ReferenceEqualityComparer.Instance);
            private readonly List<object> Stale=[];
            private BufferResource? UniformBuffer;
            private DrawDescriptors? Descriptors;
            private byte[] UniformBytes=[];
            private int Serial,UniformCapacity;
            private int TimedFrames,ReusedFrames;
            private long TimingStart,PlanTicks,UploadTicks,AcquireTicks,RecordTicks,QueueTicks,PresentTicks;
            internal bool HasPendingShadowPages=>this.Virtual?.HasPendingPages==true;

            internal LiveScene(nint Physical,nint Device,uint Family,int Format,Extent2 Size,
                ulong Swapchain,ReadOnlySpan<ulong> Images,int RenderScale,bool DirectionalShadows,bool VirtualShadows,
                bool LocalShadows,int LocalOcclusion,bool ReuseHdr,bool MeasureGpu){
                this.Physical=Physical;
                this.Device=Device;
                this.Size=Size;
                if(RenderScale==0){
                    this.FixedScale=0;
                }else{
                    this.FixedScale=Math.Clamp(RenderScale,50,100);
                }
                this.ReuseHdr=ReuseHdr;
                this.Windows=new (ImageViewResource,FramebufferResource)[Images.Length];
                this.SurfaceImages=new(Physical,Device);
                try{
                    this.Scene=CreatePass(Device,HdrFormat,true,Shadowed:DirectionalShadows,VirtualShadows:VirtualShadows,LocalShadows:LocalShadows);
                    this.Display=CreatePass(Device,Format,false);
                    if(DirectionalShadows){
                        this.ShadowPass=CreateDirectionalShadowPass(Device);
                        this.ShadowMap=CreateImage(Physical,Device,ShadowSize.Width,ShadowSize.Height,LogDepthFormat,32u|4u,DepthAspect);
                        this.ShadowTarget=CreateFramebuffer(Device,this.ShadowPass.RenderPass,ShadowSize.Width,ShadowSize.Height,[this.ShadowMap.View]);
                    }
                    if(VirtualShadows){this.Virtual=new VirtualAtlasState(Physical,Device);}
                    if(LocalShadows){this.Local=new LocalAtlasState(Physical,Device,LocalOcclusion);}
                    this.ResizeTargets(this.FixedScale==0?this.Resolution.Percent:this.FixedScale);
                    for(int I=0;I<Images.Length;I++){
                        this.Windows[I].View=CreateImageView(Device,Images[I],Format,ColorAspect);
                        this.Windows[I].Target=CreateFramebuffer(Device,this.Display.RenderPass,Size.Width,Size.Height,[this.Windows[I].View.Handle]);
                    }
                    this.Submitter=new LiveSubmitter(Device,Family,Swapchain,Images.Length);
                    if(MeasureGpu){this.GpuTiming=LiveGpuTiming.TryCreate(Physical,Device,Family);}
                }catch{
                    this.Dispose();
                    throw;
                }
            }

            internal uint Draw(PortableFrame Frame){
                long Started=Stopwatch.GetTimestamp();
                if(Frame.Clouds is { } Cloud){
                    var Up=Frame.WorldUp;
                    var HalfHeight=MathF.Tan(Frame.Camera.FovYRadians*.5f);
                    var VerticalRange=HalfHeight*(MathF.Abs(Up.Y)+MathF.Abs(Up.X)*this.Size.Width/this.Size.Height);
                    var Altitude=Frame.AtmosphereAltitudeMeters*.001f;
                    if((Altitude<Cloud.LayerBottomAltitudeKm&&Up.Z+VerticalRange<=0)
                        ||(Altitude>Cloud.LayerBottomAltitudeKm+Cloud.LayerHeightKm&&Up.Z-VerticalRange>=0)){
                        Frame=Frame with { Clouds=null };
                    }
                }
                if(this.ReuseHdr&&!this.HasPendingShadowPages&&this.LastHdrFrame is { } Before&&SameHdrInputs(Before,Frame)){
                    long Planned=Stopwatch.GetTimestamp();
                    uint Existing=this.Submitter.Submit(this.RecordReused);
                    this.GpuTiming?.Report(Reused:true);
                    // 表示だけのフレームは、実際に 3D を描画したサンプルへ含めない。
                    this.ReportTiming(Started,Planned-Started,0,this.Submitter.LastTiming,Reused:true);
                    return Existing;
                }

                var (Projection,Bias)=this.PrepareDirectionalShadow(Frame);
                bool RedrawShadow=this.ShadowPass!=null&&(!this.ShadowReady||
                    Bias>=0&&(Projection!=this.LastShadowProjection||!SameShadowCasters(this.LastShadowFrame,Frame)));
                this.Virtual?.Prepare(Frame,this.Targets!.Size,this.Size.Width/(float)this.Size.Height,
                    Bias>=0?Frame.ShadowBiasMeters:null,CoarseTexelMeters(Projection));
                this.Local?.Prepare(Frame);
                var Draws=CreateLiveDraws(Frame,this.Size.Width,this.Size.Height,Projection,Bias,
                    IncludeLocalCasters:this.Local?.HasCasters==true);
                long AfterPlan=Stopwatch.GetTimestamp();
                this.EnsureUniforms(Draws.Length);
                int UniformSize=sizeof(SceneUniform);
                int CurrentSerial=++this.Serial;
                for(int I=0;I<Draws.Length;I++){
                    ref readonly var Draw=ref Draws[I];
                    var Uniform=Draw.Uniform;
                    MemoryMarshal.Write(this.UniformBytes.AsSpan(I*UniformStride,UniformSize),in Uniform);
                    if(!this.Meshes.TryGetValue(Draw.MeshIdentity,out var Gpu)){
                        Gpu=new LiveMesh(this.Physical,this.Device,Draw.Mesh);
                        this.Meshes.Add(Draw.MeshIdentity,Gpu);
                    }else{
                        Gpu.UpdateVertices(Draw.Mesh);
                    }
                    var Source=Frame.Draws[Draw.Source];
                    if(Source.Surface is { } Surface){Gpu.UpdateSurface(this.Physical,this.Device,Surface,Source.SkinPose?.Tangents);}
                    this.Descriptors!.BindSurface(I,this.SurfaceImages.Views(Source.Surface?.Material),this.SurfaceImages.Sampler);
                    Gpu.LastUsed=CurrentSerial;
                }
                if(Draws.Length>0){this.UniformBuffer!.Write(this.UniformBytes.AsSpan(0,Draws.Length*UniformStride));}
                // Submit の完了後なので、使われなくなった変形メッシュも安全に解放できる。
                foreach(var (Mesh,Gpu) in this.Meshes){if(Gpu.LastUsed!=CurrentSerial){this.Stale.Add(Mesh);}}
                foreach(var Mesh in this.Stale){if(this.Meshes.Remove(Mesh,out var Gpu)){Gpu.Dispose();}}
                this.Stale.Clear();
                long AfterUpload=Stopwatch.GetTimestamp();
                uint Index;
                try{
                    var Background=SceneBackground(Frame);
                    bool DrawSky=Frame.AtmosphereRadiance.HasValue&&Draws.Length>0;
                    if(DrawSky){PrepareSky(this.Device,this.Scene);}
                    Index=this.Submitter.Submit((Command,ImageIndex)=>this.Record(Command,ImageIndex,Draws,RedrawShadow,Background,DrawSky));
                }catch(TimeoutException){
                    // ページが計画されても、画像取得で失敗すると GPU には記録されていない。
                    this.Virtual?.InvalidatePlan();
                    this.Local?.InvalidatePlan();
                    this.LastHdrFrame=null;
                    throw;
                }
                this.SurfaceImages.CompleteUploads();
                this.Virtual?.Complete();
                this.Local?.Complete();
                this.LastHdrFrame=Frame;
                this.GpuTiming?.Report(Reused:false);
                this.ReportTiming(Started,AfterPlan-Started,AfterUpload-AfterPlan,this.Submitter.LastTiming);
                if(RedrawShadow){
                    this.ShadowReady=true;
                    this.LastShadowProjection=Projection;
                    if(Bias>=0){
                        this.LastShadowFrame=Frame;
                    }else{
                        this.LastShadowFrame=null;
                    }
                    this.ShadowUpdates++;
                    this.LastCasterCount=0;
                    foreach(var Draw in Draws){if(Draw.CastsShadow){this.LastCasterCount++;}}
                }
                if(this.ShadowPass!=null){this.ReportShadowUpdates();}
                // 描画と表示の投入が終わったフレームの処理時間を使う。静止時間や HDR の再利用でサンプルを失わない。
                if(this.FixedScale==0&&this.Resolution.ObserveCompletedRender(Stopwatch.GetElapsedTime(Started).Ticks/10)){
                    this.ResizeTargets(this.Resolution.Percent);
                }
                return Index;
            }

            private static bool SameHdrInputs(PortableFrame Before,PortableFrame After)=>
                ReferenceEquals(Before.Scene,After.Scene)&&
                Before.Camera.FovYRadians==After.Camera.FovYRadians&&Before.Camera.NearZ==After.Camera.NearZ&&Before.Camera.FarZ==After.Camera.FarZ&&
                Before.TowardLight==After.TowardLight&&Before.Sun==After.Sun&&Before.Ambient==After.Ambient&&
                Before.WorldUp==After.WorldUp&&Before.WorldRight==After.WorldRight&&
                Before.ShadowBiasMeters==After.ShadowBiasMeters&&Before.ShadowView==After.ShadowView&&
                Before.LocalExposure==After.LocalExposure&&Before.LocalLights.AsSpan().SequenceEqual(After.LocalLights)&&
                Before.AtmosphereRadiance==After.AtmosphereRadiance&&
                Before.AtmosphereSun==After.AtmosphereSun&&Before.Atmosphere==After.Atmosphere&&Before.Clouds==After.Clouds&&
                Before.Fog==After.Fog&&Before.AtmosphereAltitudeMeters==After.AtmosphereAltitudeMeters&&
                Before.AtmosphereExposure==After.AtmosphereExposure&&
                Before.LocalShadowAllocations.AsSpan().SequenceEqual(After.LocalShadowAllocations)&&
                Before.PointFaces.AsSpan().SequenceEqual(After.PointFaces)&&Before.Draws.AsSpan().SequenceEqual(After.Draws);

            private void ReportTiming(long Started,long Plan,long Upload,SubmitTiming Submit,bool Reused=false){
                if(this.TimingStart==0){this.TimingStart=Started;}
                this.TimedFrames++;
                if(Reused){this.ReusedFrames++;}
                this.PlanTicks+=Plan;
                this.UploadTicks+=Upload;
                this.AcquireTicks+=Submit.Acquire;
                this.RecordTicks+=Submit.Record;
                this.QueueTicks+=Submit.Queue;
                this.PresentTicks+=Submit.Present;
                long Now=Stopwatch.GetTimestamp();
                if(Now-this.TimingStart<Stopwatch.Frequency){return;}
                long AverageMicroseconds(long Ticks)=>Ticks*1_000_000/Stopwatch.Frequency/this.TimedFrames;
                global::Android.Util.Log.Info("AigeVulkanTiming",
                    $"frames={this.TimedFrames} plan_us={AverageMicroseconds(this.PlanTicks)} upload_us={AverageMicroseconds(this.UploadTicks)} "+
                    $"acquire_us={AverageMicroseconds(this.AcquireTicks)} record_us={AverageMicroseconds(this.RecordTicks)} "+
                    $"queue_us={AverageMicroseconds(this.QueueTicks)} present_us={AverageMicroseconds(this.PresentTicks)} hdr_reused={this.ReusedFrames}");
                this.TimingStart=Now;
                this.TimedFrames=this.ReusedFrames=0;
                this.PlanTicks=this.UploadTicks=this.AcquireTicks=this.RecordTicks=this.QueueTicks=this.PresentTicks=0;
            }

            private static float CoarseTexelMeters(in Matrix4x4 Projection){
                var X=new Vector3(Projection.M11,Projection.M21,Projection.M31).Length();
                var Y=new Vector3(Projection.M12,Projection.M22,Projection.M32).Length();
                float Scale=MathF.Max(X,Y);
                if(Scale>0){
                    return 2/(ShadowSize.Width*Scale);
                }else{
                    return 0;
                }
            }

            private (Matrix4x4 Projection,float Bias) PrepareDirectionalShadow(PortableFrame Frame){
                if(this.ShadowPass==null||Frame.ShadowBiasMeters is not { } Bias){return (default,-1);}
                var Projection=new DirectionalShadowProjection(Frame.TowardLight,Frame.WorldUp,Frame.WorldRight);
                bool HasCaster=false;
                foreach(var Draw in Frame.Draws){
                    var Mesh=Frame.Scene.AndroidGeometry(Draw);
                    if(MeshIndexCount(Mesh)==0){continue;}
                    Projection.Include(Draw.Pose,Mesh.Bounds);
                    HasCaster|=Draw.CastsShadow;
                }
                if(HasCaster){
                    return Projection.Finish(Bias);
                }else{
                    return (default,-1);
                }
            }

            private static bool SameShadowCasters(PortableFrame? Before,PortableFrame After){
                if(Before==null||!ReferenceEquals(Before.Scene,After.Scene)||Before.Draws.Length!=After.Draws.Length){return false;}
                for(int I=0;I<After.Draws.Length;I++){
                    var A=Before.Draws[I];
                    var B=After.Draws[I];
                    if(A.CastsShadow!=B.CastsShadow||B.CastsShadow&&(A.Mesh!=B.Mesh||A.Pose!=B.Pose||A.MeshRevision!=B.MeshRevision)){return false;}
                }
                return true;
            }

            private void ReportShadowUpdates(){
                long Now=Stopwatch.GetTimestamp();
                if(this.ShadowReportStart==0){this.ShadowReportStart=Now;}
                if(Now-this.ShadowReportStart<Stopwatch.Frequency){return;}
                global::Android.Util.Log.Info("AigeVulkanShadow",
                    $"updates={this.ShadowUpdates} casters={this.LastCasterCount} size={ShadowSize.Width}");
                this.ShadowReportStart=Now;
                this.ShadowUpdates=0;
            }

            private void ResizeTargets(int Percent){
                var Extent=new Extent2{
                    Width=Math.Max(1,(uint)((ulong)this.Size.Width*(uint)Percent/100)),
                    Height=Math.Max(1,(uint)((ulong)this.Size.Height*(uint)Percent/100))
                };
                var New=new LiveTargets(this.Physical,this.Device,this.Scene.RenderPass,Extent);
                if(this.Descriptors is { } Sets){
                    UpdateDisplayDescriptor(this.Device,Sets.Sets[^1],New.Hdr.View);
                }
                var Old=this.Targets;
                this.Targets=New;
                this.LastHdrFrame=null;
                Old?.Dispose();
                global::Android.Util.Log.Info("AigeVulkanScale",
                    $"percent={Percent} width={Extent.Width} height={Extent.Height} output_width={this.Size.Width} output_height={this.Size.Height}");
            }

            private void EnsureUniforms(int Count){
                if(this.UniformCapacity>0&&Count<=this.UniformCapacity){return;}
                int Capacity=Math.Max(32,Math.Max(Count,checked(this.UniformCapacity*2)));
                var Bytes=new byte[checked(Capacity*UniformStride)];
                var Buffer=CreateBuffer(this.Physical,this.Device,(ulong)Bytes.Length,16);
                DrawDescriptors Sets;
                try{
                    Sets=CreateDrawDescriptors(this.Device,this.Scene.Resources,this.Display.Resources,Buffer.Handle,
                        (uint)sizeof(SceneUniform),Capacity,this.Targets!.Hdr.View,this.ShadowPass?.Resources??0,this.ShadowMap?.View??0,
                        this.Virtual?.Uniform??0,this.Virtual!=null?VirtualAtlasState.UniformSize:0,this.Virtual?.View??0,
                        this.Local?.Buffer??0,this.Local!=null?LocalAtlasState.BufferSize:0,this.Local?.View??0);
                }catch{
                    Buffer.Dispose();
                    throw;
                }
                this.Descriptors?.Dispose();
                this.UniformBuffer?.Dispose();
                this.UniformBuffer=Buffer;
                this.Descriptors=Sets;
                this.UniformBytes=Bytes;
                this.UniformCapacity=Capacity;
            }

            private void Record(nint Command,uint Index,ReadOnlySpan<LiveDraw> Draws,bool RedrawShadow,ClearColor Background,bool DrawSky){
                this.SurfaceImages.RecordUploads(Command);
                this.GpuTiming?.Begin(Command);
                var Sets=this.Descriptors!.Sets;
                if(RedrawShadow){
                    ClearColor ClearDepth=new(){Red=1};
                    var Shadow=this.ShadowPass!;
                    BeginDrawPass(Command,ShadowSize,Shadow,this.ShadowTarget!.Handle,&ClearDepth,1);
                    this.RecordMeshes(Command,Shadow,Draws,Sets.AsSpan(this.UniformCapacity),Shadow:true);
                    vkCmdEndRenderPass(Command);
                }
                this.Virtual?.Record(Command,Draws,Sets.AsSpan(this.UniformCapacity),this.Meshes);
                this.Local?.Record(Command,Draws,Sets.AsSpan(this.UniformCapacity),this.Meshes);
                this.GpuTiming?.Mark(Command,1);
                ClearColor* Clear=stackalloc ClearColor[2]{Background,new(){Red=1}};
                var Targets=this.Targets!;
                BeginDrawPass(Command,Targets.Size,this.Scene,Targets.Framebuffer.Handle,Clear,2);
                this.RecordMeshes(Command,this.Scene,Draws,Sets,Shadow:false);
                if(DrawSky){RecordSky(Command,this.Scene,Sets[0]);}
                vkCmdEndRenderPass(Command);
                this.GpuTiming?.Mark(Command,2);
                this.RecordDisplay(Command,Index);
                this.GpuTiming?.Mark(Command,3);
            }

            private void RecordReused(nint Command,uint Index){
                this.GpuTiming?.Begin(Command);
                this.GpuTiming?.Mark(Command,1);
                this.GpuTiming?.Mark(Command,2);
                this.RecordDisplay(Command,Index);
                this.GpuTiming?.Mark(Command,3);
            }

            private void RecordDisplay(nint Command,uint Index)=>
                RecordDisplayPass(Command,this.Size,this.Display,this.Windows[Index].Target.Handle,this.Descriptors!.Sets[^1]);

            private void RecordMeshes(nint Command,GraphicsPass Pass,ReadOnlySpan<LiveDraw> Draws,ReadOnlySpan<ulong> Sets,bool Shadow){
                LiveMesh? Bound=null;
                for(int I=0;I<Draws.Length;I++){
                    ref readonly var Draw=ref Draws[I];
                    if(!(Shadow?Draw.CastsShadow:Draw.Visible)){continue;}
                    var Mesh=this.Meshes[Draw.MeshIdentity];
                    if(!ReferenceEquals(Mesh,Bound)){
                        ulong Vertex=Mesh.Vertex.Handle,Offset=0;
                        vkCmdBindVertexBuffers(Command,0,1,&Vertex,&Offset);
                        if(!Shadow){
                            // 素材を持たない描画では、同じ幅の位置と法線の頂点バッファを素材の流れにも束縛する。シェーダーは画像を参照しない。
                            ulong Surface=Mesh.Surface?.Handle??Vertex;
                            vkCmdBindVertexBuffers(Command,1,1,&Surface,&Offset);
                        }
                        vkCmdBindIndexBuffer(Command,Mesh.Index.Handle,0,Mesh.IndexType);
                        Bound=Mesh;
                    }
                    ulong Set=Sets[I];
                    vkCmdBindDescriptorSets(Command,0,Pass.Layout,0,1,&Set,0,0);
                    vkCmdDrawIndexed(Command,Mesh.Count,1,0,0,0);
                }
            }

            public void Dispose(){
                this.Submitter?.Dispose();
                this.GpuTiming?.Dispose();
                this.Descriptors?.Dispose();
                this.SurfaceImages.Dispose();
                this.UniformBuffer?.Dispose();
                foreach(var Mesh in this.Meshes.Values){Mesh.Dispose();}
                this.Meshes.Clear();
                foreach(var Window in this.Windows){Window.Target?.Dispose();Window.View?.Dispose();}
                this.Targets?.Dispose();
                this.Virtual?.Dispose();
                this.Local?.Dispose();
                this.ShadowTarget?.Dispose();
                this.ShadowMap?.Dispose();
                this.ShadowPass?.Dispose();
                this.Display?.Dispose();
                this.Scene?.Dispose();
            }
        }

        private sealed class LiveTargets:IDisposable {
            internal readonly Extent2 Size;
            internal readonly ImageResource Hdr,Depth=null!;
            internal readonly FramebufferResource Framebuffer;

            internal LiveTargets(nint Physical,nint Device,ulong Pass,Extent2 Size){
                this.Size=Size;
                this.Hdr=CreateImage(Physical,Device,Size.Width,Size.Height,HdrFormat,ColorAttachmentUsage|4u,ColorAspect);
                try{
                    this.Depth=CreateImage(Physical,Device,Size.Width,Size.Height,LogDepthFormat,32,DepthAspect);
                    this.Framebuffer=CreateFramebuffer(Device,Pass,Size.Width,Size.Height,[this.Hdr.View,this.Depth.View]);
                }catch{
                    this.Depth?.Dispose();
                    this.Hdr.Dispose();
                    throw;
                }
            }

            public void Dispose(){this.Framebuffer.Dispose();this.Depth.Dispose();this.Hdr.Dispose();}
        }

        private sealed class LiveMesh:IDisposable {
            private AndroidIndexedMesh Geometry;
            internal readonly BufferResource Vertex,Index;
            internal BufferResource? Surface { get; private set; }
            private object? SurfaceSource;
            internal readonly uint Count,IndexType;
            internal int LastUsed;

            internal LiveMesh(nint Physical,nint Device,AndroidIndexedMesh Mesh){
                this.Geometry=Mesh;
                var Vertices=MemoryMarshal.AsBytes(Mesh.Vertices.AsSpan());
                var Indices=Mesh.Indices16!=null?MemoryMarshal.AsBytes(Mesh.Indices16.AsSpan())
                    :MemoryMarshal.AsBytes(Mesh.Indices32.AsSpan());
                this.Count=(uint)(Mesh.Indices16?.Length??Mesh.Indices32!.Length);
                if(Mesh.Indices16!=null){
                    this.IndexType=0u;
                }else{
                    this.IndexType=1u;
                }
                this.Vertex=CreateBuffer(Physical,Device,(ulong)Vertices.Length,128);
                try{
                    this.Vertex.Write(Vertices);
                    this.Index=CreateBuffer(Physical,Device,(ulong)Indices.Length,64);
                    this.Index.Write(Indices);
                }catch{
                    this.Index?.Dispose();
                    this.Vertex.Dispose();
                    throw;
                }
            }

            internal void UpdateVertices(AndroidIndexedMesh Mesh){
                if(ReferenceEquals(this.Geometry,Mesh)){return;}
                this.Vertex.Write(MemoryMarshal.AsBytes(Mesh.Vertices.AsSpan()));
                this.Geometry=Mesh;
            }

            /// <summary>
            /// 面の素材の UV と接線を書く。動かないメッシュは 1 度だけ、スキニングするメッシュは姿勢の接線が変わるたびに書く。
            /// </summary>
            internal void UpdateSurface(nint Physical,nint Device,AndroidSurface Source,Vector4[]? Deformed){
                // 同じメッシュを別の素材で描いても UV と接線は同じなので、メッシュの UV の並びを鍵にする。
                object Key=(object?)Deformed??Source.Uvs;
                if(ReferenceEquals(this.SurfaceSource,Key)){return;}
                if(Source.Uvs.Count!=this.Geometry.Vertices.Length/6){throw new InvalidDataException("The UV count must match the mesh vertex count.");}
                var Bytes=MemoryMarshal.AsBytes(SurfaceVertices(Source,Deformed).AsSpan());
                if(this.Surface==null){
                    var Buffer=CreateBuffer(Physical,Device,(ulong)Bytes.Length,128);
                    try{Buffer.Write(Bytes);}
                    catch{Buffer.Dispose();throw;}
                    this.Surface=Buffer;
                }else{
                    this.Surface.Write(Bytes);
                }
                this.SurfaceSource=Key;
            }

            public void Dispose(){this.Surface?.Dispose();this.Index.Dispose();this.Vertex.Dispose();}
        }
    }
}
#endif
