using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Buffers;
using System.Numerics;
using System.Text;
using System.Text.Json;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Engine.Rendering.Pipeline;
using AIGameEngine.Runtime.Portable;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Runtime.Browser;
[SupportedOSPlatform("browser")]
public static partial class BrowserGame{
    private static BrowserGameSession?Primary;
    [JSExport]
    public static int ScreenTextRevision()=>Primary?.ScreenTextUi.PortableTextRevision??0;
    [JSExport]
    public static string ScreenTexts(){
        var Output=new ArrayBufferWriter<byte>();
        using var Writer=new Utf8JsonWriter(Output);
        Writer.WriteStartArray();
        foreach(var Text in Primary?.ScreenTextUi.PortableTexts.OrderBy(Text=>Text.Layer)??Enumerable.Empty<ScreenText>()){
            if(!float.IsFinite(Text.Size)||Text.Size<=0||!float.IsFinite(Text.OffsetX)||!float.IsFinite(Text.OffsetY)){continue;}
            Writer.WriteStartObject();
            Writer.WriteString("text",Text.Text);
            Writer.WriteNumber("size",Text.Size);
            Writer.WriteNumber("left",ScreenUiPlacement.FractionX(Text.Anchor));
            Writer.WriteNumber("top",ScreenUiPlacement.FractionY(Text.Anchor));
            Writer.WriteNumber("pivotX",ScreenUiPlacement.FractionX(Text.Pivot));
            Writer.WriteNumber("pivotY",ScreenUiPlacement.FractionY(Text.Pivot));
            Writer.WriteNumber("offsetX",Text.OffsetX);
            Writer.WriteNumber("offsetY",Text.OffsetY);
            Writer.WriteString("alignment",Text.Alignment.ToString().ToLowerInvariant());
            Writer.WriteString("color",FormattableString.Invariant($"rgba({Level(Text.ColorR)*255:F0}, {Level(Text.ColorG)*255:F0}, {Level(Text.ColorB)*255:F0}, {Level(Text.ColorA):F3})"));
            Writer.WriteEndObject();
        }
        Writer.WriteEndArray();
        Writer.Flush();
        return Encoding.UTF8.GetString(Output.WrittenSpan);
        static float Level(float Value){
            if(float.IsFinite(Value)){
                return Math.Clamp(Value,0,1);
            }else{
                return 0;
            }
        }
    }
    [JSExport]
    public static void Start(){
        Stop();
        PortableScene.OpenContent("/cge");
        Primary=new BrowserGameSession();
    }
    [JSExport]
    public static string ReadPhysicsDiagnostics()=>Primary?.ReadPhysicsDiagnostics()??"";
    [JSExport]
    public static void EnableSpherePrecisionCapture()=>Primary?.EnableSpherePrecisionCapture();
    [JSExport]
    public static byte[]Frame(int Microseconds){
        var Frame=Primary?.Advance(Microseconds);
        if(Frame==null){return[];}
        const int HeaderSize=29;
        const int DrawStride=55;
        var Data=new float[HeaderSize+DrawStride*Frame.Draws.Length];
        Data[0]=Frame.Camera.FovYRadians;Data[1]=Frame.Camera.NearZ;Data[2]=Frame.Camera.FarZ;
        Data[3]=Frame.TowardLight.X;Data[4]=Frame.TowardLight.Y;Data[5]=Frame.TowardLight.Z;
        if(Frame.AutoExposure.HasValue){
            Data[6]=1;
        }else{
            Data[6]=0;
        }
        Data[7]=Frame.Sun.X;Data[8]=Frame.Sun.Y;Data[9]=Frame.Sun.Z;
        Data[10]=Frame.ShadowBiasMeters??-1f;
        Data[11]=Frame.WorldUp.X;Data[12]=Frame.WorldUp.Y;Data[13]=Frame.WorldUp.Z;
        Data[14]=Frame.WorldRight.X;Data[15]=Frame.WorldRight.Y;Data[16]=Frame.WorldRight.Z;
        Data[17]=Frame.Ambient.X;Data[18]=Frame.Ambient.Y;Data[19]=Frame.Ambient.Z;
        if(Frame.AtmosphereRadiance is{}Atmosphere){
            Data[20]=Atmosphere.X;Data[21]=Atmosphere.Y;Data[22]=Atmosphere.Z;Data[23]=1;
        }
        if(Frame.UnrealFilmic){
            Data[24]=1;
        }else{
            Data[24]=0;
        }
        Data[25]=Frame.LowerAmbient.X;Data[26]=Frame.LowerAmbient.Y;Data[27]=Frame.LowerAmbient.Z;
        Data[28]=Frame.VignetteIntensity;
        int I=HeaderSize;
        foreach(var Draw in Frame.Draws){
            Data[I++]=Draw.Mesh;var M=Draw.Pose;
            var Row=MemoryMarshal.Cast<float,System.Numerics.Matrix4x4>(Data.AsSpan(I,16));Row[0]=M;I+=16;
            Data[I++]=Draw.Color.X;Data[I++]=Draw.Color.Y;Data[I++]=Draw.Color.Z;Data[I++]=Draw.Color.W;
            MemoryMarshal.Cast<float,System.Numerics.Matrix4x4>(Data.AsSpan(I,16))[0]=Draw.GridPose;I+=16;
            var Grid=Draw.Grid;
            // グリッドの各 vec4 の第4成分に粗さ・金属度を格納する。game.js が素材の定数へ展開する。
            Data[I++]=Grid.GridSizeMeters;Data[I++]=Grid.SubGridDivisions;Data[I++]=Grid.WireHalfWidth;Data[I++]=Draw.Roughness;
            Data[I++]=Grid.GridColor.X;Data[I++]=Grid.GridColor.Y;Data[I++]=Grid.GridColor.Z;Data[I++]=Draw.Metallic;
            Data[I++]=Grid.SubGridColor.X;Data[I++]=Grid.SubGridColor.Y;Data[I++]=Grid.SubGridColor.Z;
            var 影と表示の印=0;
            if(Draw.CastsShadow){
                影と表示の印|=1;
            }
            if(!Draw.VisibleToCamera){
                影と表示の印|=2;
            }
            Data[I++]=影と表示の印;
            Data[I++]=BitConverter.UInt32BitsToSingle(Draw.MeshRevision);
            Data[I++]=Frame.Scene.SkinSourceIndex(Draw.Mesh)+1;
            Data[I++]=Draw.Surface;
            // 発光はこの画面の光の単位に換算した放射輝度で渡す（game.js が素材の定数へ写す）。
            var Emission=Frame.Scene.SurfaceEmissiveNits(Draw.Surface)*Frame.EmissiveScale;
            Data[I++]=Emission.X;Data[I++]=Emission.Y;Data[I++]=Emission.Z;
        }
        return MemoryMarshal.AsBytes(Data.AsSpan()).ToArray();
    }
    [JSExport]
    public static byte[]IndirectLight()=>Primary?.IndirectLight()??[];
    [JSExport]
    public static int IndirectLightRevision()=>Primary?.IndirectLightRevision??0;
    [JSExport]
    public static byte[]SurfaceSkyOcclusion()=>Primary?.SurfaceSkyOcclusion.Packet??[];
    [JSExport]
    public static int SurfaceSkyOcclusionRevision()=>Primary?.SurfaceSkyOcclusion.Revision??0;
    [JSExport]
    public static byte[]ExposureMetering(){
        if(Primary?.Metering is not{}Metering){return[];}
        Span<float>Values=stackalloc float[5]{
            Metering.Ev100,Metering.MaxEv100,Metering.SpeedUp,Metering.SpeedDown,Metering.Compensation
        };
        return MemoryMarshal.AsBytes(Values).ToArray();
    }
    [JSExport]
    public static byte[]AmbientOcclusion(){
        if(Primary?.Occlusion is not{}Occlusion){return[];}
        Span<float>Values=stackalloc float[2]{Occlusion.Intensity,Occlusion.RadiusMeters};
        return MemoryMarshal.AsBytes(Values).ToArray();
    }
    [JSExport]
    public static byte[]HeightFog(){
        if(Primary?.Latest is not{Fog:{IsValid:true,DensityPerMeter:>0f,MaxOpacity:>0f}Fog}Frame){return[];}
        var Color=Fog.InscatteringLuminance;
        var SkyContribution=0f;
        if(Frame.Atmosphere is{IsValid:true}){
            SkyContribution=Fog.SkyAtmosphereContributionScale;
        }
        Span<float>Values=stackalloc float[8]{
            MathF.Min(float.MaxValue,Fog.RayOriginTerms(Frame.AtmosphereAltitudeMeters)),Fog.HeightFalloffPerMeter,Fog.MaxOpacity,SkyContribution,
            Color.X,Color.Y,Color.Z,Frame.AtmosphereExposure,
        };
        return MemoryMarshal.AsBytes(Values).ToArray();
    }
    [JSExport]
    public static byte[]Atmosphere(){
        if(Primary?.Latest is not{Atmosphere:{IsValid:true}Sky}Frame){return[];}
        var Rayleigh=Sky.RayleighScatteringPerKm;
        var Mie=Sky.MieScatteringPerKm;
        var Absorption=Sky.MieAbsorptionPerKm;
        var Ozone=Sky.OzoneAbsorptionPerKm;
        var Ground=Sky.GroundAlbedo;
        var Sun=Frame.AtmosphereSun;
        var Altitude=MathF.Max(1f,Frame.AtmosphereAltitudeMeters);
        PhysicalHeightFogSettings Fog=default;
        if(Frame.Fog is{IsValid:true}Physical){
            Fog=Physical;
        }
        var FogColor=Fog.InscatteringLuminance;
        VolumetricCloudSettings Cloud=default;
        if(Frame.Clouds is{IsValid:true}Config){
            Cloud=Config;
        }
        var 縦の多重散乱=0f;
        if(Sky.UseVerticalMultiScatteringSamples){
            縦の多重散乱=1f;
        }
        Span<float>Values=stackalloc float[52]{
            Sky.BottomRadiusKm,Sky.AtmosphereHeightKm,Altitude*.001f,Sky.MultiScatteringFactor,
            Rayleigh.X,Rayleigh.Y,Rayleigh.Z,Sky.RayleighScaleHeightKm,
            Mie.X,Mie.Y,Mie.Z,Sky.MieScaleHeightKm,
            Absorption.X,Absorption.Y,Absorption.Z,Sky.MieAnisotropy,
            Ozone.X,Ozone.Y,Ozone.Z,Sky.OzoneTipAltitudeKm,
            Ground.X,Ground.Y,Ground.Z,Sky.OzoneWidthKm,
            Sun.X,Sun.Y,Sun.Z,縦の多重散乱,
            Fog.RayOriginTerms(Altitude),Fog.HeightFalloffPerMeter,Fog.MaxOpacity,Fog.SkyAtmosphereContributionScale,
            FogColor.X,FogColor.Y,FogColor.Z,Frame.AtmosphereExposure,
            Cloud.LayerBottomAltitudeKm,Cloud.LayerHeightKm,Cloud.DensityPerMeter,Cloud.Coverage,
            Cloud.TracingStartMaxDistanceKm,Cloud.TracingMaxDistanceKm,Cloud.LayoutScaleKm,Cloud.StopTracingTransmittanceThreshold,
            Cloud.CameraPositionKm.X-Cloud.WindOffsetKm.X,Cloud.CameraPositionKm.Y-Cloud.WindOffsetKm.Y,
            Cloud.PhaseG,Cloud.MultiScatteringContribution,
            Cloud.Albedo.X,Cloud.Albedo.Y,Cloud.Albedo.Z,Cloud.SkyLightBottomOcclusion,
        };
        return MemoryMarshal.AsBytes(Values).ToArray();
    }
#if CGE_BROWSER_ECS_PROFILING
    [JSExport]
    public static void SetFrameProfiling(bool Enabled)=>Primary?.SetFrameProfiling(Enabled);
    [JSExport]
    public static string ReadFrameProfile()=>Primary?.ReadFrameProfile()??"";
#endif
    [JSExport]
    public static void Key(int Code,bool Down)=>Primary?.Controls.Key(Code,Down);
    [JSExport]
    public static void Gamepad(int Buttons,float LeftX,float LeftY,float RightX,float RightY,float LeftTrigger,float RightTrigger)=>
        Primary?.Controls.Gamepad(Buttons,LeftX,LeftY,RightX,RightY,LeftTrigger,RightTrigger);
    [JSExport]
    public static void Look(int X,int Y)=>Primary?.Controls.Look(X,Y);
    [JSExport]
    public static void Resize(int Width,int Height)=>Primary?.Controls.Resize(Width,Height);
    [JSExport]
    public static void Point(float X,float Y,bool Inside,int Button){
        bool?押したか=null;
        if(Button>=0){
            押したか=Button!=0;
        }
        Primary?.Controls.Point(X,Y,Inside,押したか);
    }
    [JSExport]
    public static byte[]Mesh(int Index)=>Primary?.Mesh(Index)??[];
    [JSExport]
    public static byte[]MeshSurfaceUvs(int Index)=>Primary?.MeshSurfaceUvs(Index)??[];
    [JSExport]
    public static byte[]MeshSurfaceTangents(int Index)=>Primary?.MeshSurfaceTangents(Index)??[];
    /// <summary>面の素材の 4 枚の画像の番号（基本色、法線、metallic と粗さ、発光）を int32 で返す。</summary>
    [JSExport]
    public static byte[]SurfaceTextures(int Surface)=>Primary?.SurfaceTextures(Surface)??[];
    [JSExport]
    public static byte[]SurfaceTexture(int Id,int MaximumDimension)=>Primary?.SurfaceTexture(Id,MaximumDimension)??[];
    [JSExport]
    public static byte[]SkinVertices(int Source)=>Primary?.SkinVertices(Source)??[];
    [JSExport]
    public static byte[]SkinPose(int Mesh)=>Primary?.SkinPose(Mesh)??[];
    [JSExport]
    public static int ShadowAtlasSize()=>VirtualShadowPageWindow.AtlasSize;
    [JSExport]
    public static int ShadowTileSize()=>VirtualShadowPageWindow.TileSize;
    [JSExport]
    public static int ShadowPageCapacity()=>VirtualShadowPageWindow.Capacity;
    [JSExport]
    public static int LocalShadowAtlasSize()=>PortableLocalShadowPages.AtlasSize;
    [JSExport]
    public static int LocalShadowTileSize()=>LocalShadowPages.PhysicalSize;
    [JSExport]
    public static int LocalShadowCapacity()=>PortableLocalShadowPages.Capacity;
    [JSExport]
    public static int LocalShadowBufferFloats()=>PortableLocalShadowPages.DataVectors*4;
    [JSExport]
    public static byte[]LocalLightPlan()=>Primary?.LocalLightPlan()??[];
    [JSExport]
    public static int LocalLightPlanRevision()=>Primary?.LocalLightPlanRevision()??0;
    [JSExport]
    public static byte[]ShadowPages(float Aspect,float CoarseTexelMeters)=>Primary?.ShadowPages(0,0,Aspect,CoarseTexelMeters)??[];
    [JSExport]
    public static byte[]ShadowPagesForViewport(int Width,int Height,float CoarseTexelMeters){
        if(Width<=0||Height<=0){return[];}
        return Primary?.ShadowPages(Width,Height,Width/(float)Height,CoarseTexelMeters)??[];
    }
    [JSExport]
    public static void Stop(){
        var Session=Primary;
        Primary=null;
        Session?.Dispose();
    }
}
[SupportedOSPlatform("browser")]
internal sealed class BrowserGameSession:IDisposable{
    private readonly PortableLocalShadowPages LocalPages=new();
    internal byte[]LocalLightPlan(){
        this.LocalPages.Update(this.Latest);
        return this.LocalPages.Packet;
    }
    internal int LocalLightPlanRevision(){
        this.LocalPages.Update(this.Latest);
        return this.LocalPages.Revision;
    }
    private readonly EngineHost Host=new();
    internal ScreenUi ScreenTextUi=>this.Host.Ui;
    private readonly PortableVirtualShadowPages VirtualShadows=new();
    private readonly ArrayBufferWriter<float>ShadowPacket=new();
    private readonly Engine<LogicalScalar>Engine;
    private bool Disposed;
#if CGE_BROWSER_ECS_PROFILING
    private BrowserFrameProfile? FrameProfile;
#endif
    internal BrowserGameSession(){
        try{
            this.Engine=new(this.Host);
            this.Engine.World.Create(new Bootstrap());
        }catch{
            this.Host.Dispose();
            throw;
        }
    }
    internal PortableInput Controls=>this.Host.PortableControls;
    internal ExposureSettings?Metering=>this.Host.PortableScene.Latest?.AutoExposure;
    internal AmbientOcclusionSettings?Occlusion=>this.Host.PortableScene.Latest?.AmbientOcclusion;
    internal PortableFrame?Latest=>this.Host.PortableScene.Latest;
    internal void EnableSpherePrecisionCapture()=>this.Host.Physics.EnableSpherePrecisionCapture();
    internal string ReadPhysicsDiagnostics(){
        var Physics=this.Host.Physics;
        var Frame=Physics.Frame;
        var Substeps=Physics.GetSubstepRange(Frame);
        Physics.TryGetSimulatedDomain(Frame,out var Domain);
        var Buffer=new ArrayBufferWriter<byte>();
        using(var Writer=new Utf8JsonWriter(Buffer)){
            Writer.WriteStartObject();
            PlaytestPhysicsReport.Write(Writer,Frame,Substeps.Minimum,Substeps.Maximum,Domain?.MutableWorld,
                ResolveScene:this.Host.World.GetOwningSceneDefinition,CrossFrameImpacts:Physics.RecordedCrossFrameSphereImpacts,
                Orbit:Physics.ReadOrbitalConservation(),CrossFrameSolve:Physics.LastCrossFrameContactSolve);
            Writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(Buffer.WrittenSpan);
    }
#if CGE_BROWSER_ECS_PROFILING
    internal void SetFrameProfiling(bool Enabled)=>this.FrameProfile=Enabled?this.FrameProfile??new():null;
    internal string ReadFrameProfile()=>this.FrameProfile?.ReadAndReset()??"";
#endif
    internal PortableFrame?Advance(int Microseconds){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.Engine.IsEnabled){return null;}
        var Time=this.Host.FrameTime(Microseconds,1000000);
#if CGE_BROWSER_ECS_PROFILING
        if(this.FrameProfile is { } Profile){
            var Previous=BrowserFrameProfile.Active;
            BrowserFrameProfile.Active=Profile;
            try{
                this.Engine.Update(Time.ElapsedCounter,Time.CounterFrequency);
                Profile.RecordFrame();
            }finally{BrowserFrameProfile.Active=Previous;}
        }else
#endif
        {
            this.Engine.Update(Time.ElapsedCounter,Time.CounterFrequency);
        }
        return this.Host.PortableScene.Latest;
    }
    internal byte[]Mesh(int Index)=>MemoryMarshal.AsBytes(this.Host.PortableScene.Mesh(Index).AsSpan()).ToArray();
    internal byte[]MeshSurfaceUvs(int Index)=>this.Host.PortableScene.MeshSurfaceUvs(Index);
    internal byte[]MeshSurfaceTangents(int Index)=>this.Host.PortableScene.MeshSurfaceTangents(Index);
    internal byte[]SurfaceTextures(int Surface)=>MemoryMarshal.AsBytes(this.Host.PortableScene.SurfaceTextureIdsOf(Surface).AsSpan()).ToArray();
    internal byte[]SurfaceTexture(int Id,int MaximumDimension)=>this.Host.PortableScene.SurfaceTextureBytes(Id,MaximumDimension);
    internal byte[]SkinVertices(int Source)=>this.Host.PortableScene.SkinVertices(Source);
    internal byte[]SkinPose(int Mesh)=>this.Host.PortableScene.SkinPose(Mesh);
    internal byte[]IndirectLight()=>MemoryMarshal.AsBytes(this.Host.PortableScene.IndirectLightPacket).ToArray();
    internal int IndirectLightRevision=>this.Host.PortableScene.IndirectLightRevision;
    internal PortableSurfaceSkyOcclusion SurfaceSkyOcclusion=>this.Host.PortableScene.SurfaceSkyOcclusion;
    internal byte[]ShadowPages(int Width,int Height,float Aspect,float CoarseTexelMeters){
        var Frame=this.Host.PortableScene.Latest;
        if(Frame?.ShadowBiasMeters is not{}Bias||Bias<0||!Frame.Draws.Any(static Draw=>Draw.CastsShadow)){
            this.VirtualShadows.Reset();
            return[];
        }
        this.VirtualShadows.Prepare(Frame,Width,Height,Aspect,Bias,CoarseTexelMeters);
        if(!this.VirtualShadows.Ready){return[];}
        var Writer=this.ShadowPacket;
        Writer.Clear();
        // WGSL VirtualShadowData: 行列、設定、ページ表（u32 をそのまま転送する）。
        const int SlotOffset=24;
        const int DetailMatrixOffset=SlotOffset+VirtualShadowPageWindow.SlotCount;
        const int DetailSlotOffset=DetailMatrixOffset+16;
        bool WithDetail=Width>0&&Height>0;
        int HeaderSize;
        if(WithDetail){
            HeaderSize=DetailSlotOffset+VirtualShadowPageWindow.DetailSlotCount;
        }else{
            HeaderSize=DetailMatrixOffset;
        }
        var Header=Writer.GetSpan(HeaderSize)[..HeaderSize];
        Header.Clear();
        MemoryMarshal.Cast<float,Matrix4x4>(Header[..16])[0]=this.VirtualShadows.WindowProjection;
        Header[16]=this.VirtualShadows.Bias;
        Header[17]=VirtualShadowPageWindow.Side;
        Header[18]=VirtualShadowPageWindow.SlotsPerAxis;
        Header[19]=VirtualShadowPageWindow.TileSize;
        Header[20]=VirtualShadowPageWindow.Gutter;
        Header[21]=VirtualShadowPageWindow.PageTexels;
        this.VirtualShadows.Slots.CopyTo(MemoryMarshal.Cast<float,int>(Header[SlotOffset..]));
        if(WithDetail){
            Header[22]=this.VirtualShadows.DetailBias;
            Header[23]=VirtualShadowPageWindow.DetailSide;
            MemoryMarshal.Cast<float,Matrix4x4>(Header.Slice(DetailMatrixOffset,16))[0]=this.VirtualShadows.DetailProjection;
            this.VirtualShadows.DetailSlots.CopyTo(MemoryMarshal.Cast<float,int>(Header[DetailSlotOffset..]));
        }
        Writer.Advance(HeaderSize);
        foreach(var Page in this.VirtualShadows.DirtyPages){
            var Indices=this.VirtualShadows.DrawIndices(Page);
            var Record=Writer.GetSpan(checked(19+Indices.Length));
            MemoryMarshal.Cast<float,Matrix4x4>(Record[..16])[0]=Page.Projection;
            Record[16]=Page.X;Record[17]=Page.Y;
            Record[18]=Indices.Length;
            for(var I=0;I<Indices.Length;I++){
                Record[19+I]=Indices[I];
            }
            Writer.Advance(19+Indices.Length);
        }
        return MemoryMarshal.AsBytes(Writer.WrittenSpan).ToArray();
    }
    public void Dispose(){
        if(this.Disposed){return;}
        this.Disposed=true;
        try{this.Engine.Dispose();}finally{this.Host.Dispose();}
    }
}
