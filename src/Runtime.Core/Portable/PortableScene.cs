using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Effects;
using AIGameEngine.Entities;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Lighting;

namespace AIGameEngine.Runtime.Windows;

public sealed record PortableDraw(int Mesh,Matrix4x4 Pose,Vector4 Color,Matrix4x4 GridPose,StageWorldGrid Grid,bool CastsShadow);
public sealed record PortableFrame(PortableScene Scene,ReadOnlyMemory<PortableDraw> Draws,Camera Camera,Vector3 TowardLight,Vector3 Sun,Vector3 Ambient,Vector3 LowerAmbient,
    Vector3 WorldUp,Vector3 WorldRight,float? ShadowBiasMeters,Vector3? AtmosphereRadiance,bool UnrealFilmic,
    ExposureSettings? AutoExposure){
    public PortableShadowView? ShadowView { get;init; }
    public AmbientOcclusionSettings? AmbientOcclusion { get;init; }
    /// <summary>上に重ねる画面の UI。</summary>
    public required ScreenLayerFrame Screen { get;init; }
    /// <summary><see cref="Screen"/> の絵の書き足しを持つ物。ゲームを始め直すと別の物になる。</summary>
    public required ScreenLayerRecorder ScreenLayers { get;init; }
    /// <summary>粒の効果。1 つもなければ null。</summary>
    public EffectBatch? Effects { get;init; }
    /// <summary>世界の向きからカメラの向きへ直す行列。</summary>
    public Matrix4x4 View { get;init; }=Matrix4x4.Identity;
    /// <summary>光の粒に掛ける明るさ。</summary>
    public float Exposure { get;init; }=1;
    /// <summary>粒を描くときの、画面と光。</summary>
    public EffectView EffectView(float LensX,float LensY)=>
        new(this.View,new(LensX,LensY,this.Camera.NearZ,this.Camera.FarZ),this.Camera.PortableOrthographicSize>0,this.TowardLight,this.Sun,this.Ambient,this.Exposure);
}

public sealed class PortableScene {
    private sealed record Part(int Mesh,Matrix4x4 Local,Vector4 Color,StageWorldGrid Grid=default);
    private readonly Dictionary<PrimitiveType,Part[]> Primitives=[];
    private readonly Dictionary<string,Part[]> Models=new(StringComparer.Ordinal);
    private readonly List<PortableMeshData> Geometry=[];
    private readonly List<PortableReceiverMesh> Receivers=[];
    private readonly List<PortableDraw> Draws=[];
    private readonly PortableDraw[][] DrawBuffers=[[],[]];
    private int DrawBufferIndex;
    private readonly HashSet<string> ReportedUnsupported=new(StringComparer.Ordinal);
    private readonly List<string> DiagnosticList=[];
    private Matrix4x4 View=Matrix4x4.Identity;
    private Camera Camera=new();
    private DirectionalLightSubmission? DirectionalLight;
    private EffectBatch? Effects;
    public IReadOnlyList<string>Diagnostics=>this.DiagnosticList;
    internal float FovYRadians=>this.Camera.FovYRadians;
    /// <summary>画面の縦に入る長さ[m]。透視なら 0。</summary>
    internal float OrthographicSize=>this.Camera.PortableOrthographicSize;
    internal PixelLookSettings PixelLook=>new(this.Camera.PixelWidth,this.Camera.PixelHeight,this.Camera.PixelColorLevels);
    private bool ReportedCamera;
    public PortableFrame? Latest { get;private set; }

    public void ReportUnsupportedOnce(string Feature){
        if(this.ReportedUnsupported.Add(Feature)){
            var Message=$"Portable renderer ({RuntimePlatformRegistry.Current.PlatformName}) does not support {Feature} yet.";
            this.DiagnosticList.Add(Message);
            Console.Error.WriteLine("CGE-PORTABLE-UNSUPPORTED "+Message);
        }
    }

    public static void OpenContent(string Root,System.Reflection.Assembly?ResourceAssembly=null){
        var Models=Path.Combine(Root,"Content","Models");
        Directory.CreateDirectory(Models);
        using var Archive=RuntimeResourceLoader.OpenEmbedded("Cge.Models.zip",ResourceAssembly);
        if(Archive!=null){
            RuntimePlatformRegistry.Current.ExtractModelArchive(Archive,Models);
        }
        ContentRoot.Use(Root);
    }

    public PortableMeshData Mesh(int Index){ lock(this.Geometry){ return this.Geometry[Index]; } }
    public PortableReceiverMesh ReceiverMesh(int Index){ lock(this.Geometry){ return this.Receivers[Index]; } }
    public DirectionalShadowProjection.MeshBounds MeshBounds(int Index)=>this.Mesh(Index).Bounds;

    private int Store(IReadOnlyList<Vector3> Positions,IReadOnlyList<Vector3> Normals,IReadOnlyList<uint> Indices){
        var Data=PortableMeshData.Create(Positions,Normals,Indices);
        var Receiver=new PortableReceiverMesh(Data.Vertices,Data.Indices16,Data.Indices32);
        lock(this.Geometry){
            this.Geometry.Add(Data);
            this.Receivers.Add(Receiver);
            return this.Geometry.Count-1;
        }
    }
    internal void SetCamera(in FixedAffineTransform World,Camera Camera){
        if(World.TryGetCameraBasis(out var Forward,out var Up)!=FixedTransformStatus.Success){return;}
        Forward=Vector3.Normalize(Forward);
        var Right=Vector3.Normalize(Vector3.Cross(Up,Forward));Up=Vector3.Cross(Forward,Right);
        this.View=new(Right.X,Up.X,Forward.X,0,Right.Y,Up.Y,Forward.Y,0,Right.Z,Up.Z,Forward.Z,0,0,0,0,1);
        if(Camera.Projection==CameraProjection.Orthographic&&!AIGameEngine.Runtime.Windows.Camera.IsUsableOrthographicSize(Camera.OrthographicSize)){
            // Windows と同じく、最後に使えた投影を保ち、項目名を知らせる。
            if(!this.ReportedCamera){ Console.Error.WriteLine("Camera.OrthographicSize の値は使えません: "+Camera.OrthographicSize.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
            this.ReportedCamera=true;
            return;
        }
        this.ReportedCamera=false;
        this.Camera=Camera;
    }
    internal void AddPrimitive(Entity Entity,PrimitiveType Type,EngineHost Host){
        if(!this.Primitives.TryGetValue(Type,out var Parts)){
            var Mesh=PrimitiveRoster.CreateProceduralMesh(Type);
            Parts=[new(this.Store(Mesh.Positions,Mesh.Normals,Mesh.Indices),Matrix4x4.Identity,new(.6f,.6f,.6f,1))];
            this.Primitives.Add(Type,Parts);
        }
        Vector4?Color=null;
        if(Host.World.TryGetComponent(Entity,out PrimitiveMaterial Material)){ Color=Material.ToStage().BaseColorFactor; }
        this.Add(Entity,Host,Parts,Color);
    }
    internal void AddModel(Entity Entity,string PathName,EngineHost Host){
        if(string.IsNullOrEmpty(PathName)){return;}
        this.Add(Entity,Host,this.GetModel(PathName));
    }
    internal void PrepareModel(ModelAsset Asset){
        if(!string.IsNullOrEmpty(Asset.Path)){this.GetModel(Asset.Path);}
    }
    private Part[] GetModel(string PathName){
        if(!this.Models.TryGetValue(PathName,out var Parts)){
            var Meshes=new List<StageMeshCreateInfo>();var Materials=new List<StageMaterialCreateInfo>();
            var Model=StageSceneDataBuilder.LoadAsset(ContentRoot.Resolve(PathName),Meshes,Materials,Portable:true);
            var Ids=Meshes.Select(M=>this.Store(M.Positions,M.Normals,M.Indices)).ToArray();
            Parts=Model.Objects.Select(O=>{
                var Material=Materials[O.MaterialIndex];
                return new Part(Ids[O.MeshIndex],O.LocalTransform,Material.BaseColorFactor,Material.WorldGrid??default);
            }).ToArray();
            this.Models.Add(PathName,Parts);
        }
        return Parts;
    }
    private void Add(Entity Entity,EngineHost Host,Part[] Parts,Vector4?Color=null){
        if(RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,Host.World,Host,out var Relative,out _)!=FixedTransformStatus.Success){return;}
        var CastsShadow=true;
        if(Host.World.TryGetComponent(Entity,out MeshVisibility Visibility)){
            if(!Visibility.VisibleToCamera){ return; }
            CastsShadow=Visibility.CastsShadow;
        }
        foreach(var P in Parts){
            var Pose=P.Local*Relative;
            var GridPose=Pose;
            var Grid=P.Grid;
            if(Grid.GridSizeMeters>0){
                if(Grid.AnchorToObject){GridPose.Translation-=Relative.Translation;}
                else if(LogicalScalar.TryFromSingle(Grid.GridSizeMeters,out var Cell)&&Cell>LogicalScalar.Zero){
                    var Camera=Host.CameraFrameLocalOrigin;
                    GridPose.Translation+=new Vector3(EngineHost.ReduceToGridCell(Camera.M41,Cell),
                        EngineHost.ReduceToGridCell(Camera.M42,Cell),EngineHost.ReduceToGridCell(Camera.M43,Cell));
                }else{Grid=default;}
            }
            this.Draws.Add(new(P.Mesh,Pose*this.View,Color??P.Color,GridPose,Grid,CastsShadow));
        }
    }
    internal void SetEffects(EffectBatch? Batch)=>this.Effects=Batch;
    internal void AddDirectionalLight(DirectionalLightSubmission Light)=>this.DirectionalLight??=Light;
    internal PortableFrame Submit(EnvironmentCollection Environment,EngineHost Host){
        var Toward=Vector3.Normalize(new Vector3(.3f,.8f,-.5f));
        var Sun=new Vector3(.64f);
        if(this.DirectionalLight is { } Light){
            Toward=-Vector3.Normalize(Light.Forward);
            Sun=new Vector3(Light.Color.R,Light.Color.G,Light.Color.B)*(.64f*Math.Clamp(Light.Illuminance.Lux/6,0,4));
        }
        var Ambient=.36f*(Environment.SkyLight?.Intensity is float Sky&&float.IsFinite(Sky)?Math.Clamp(Sky,0,4):1);
        var Post=Environment.PostProcess;
        var Exposure=ExposureSettings.PreviewScale(Post?.ExposureCompensation??0,
            Post is { ExposureMethod:ExposureMethod.Manual } Manual?Manual.MinEv100:null);
        var Filmic=Post?.ToneMapper==ToneMapperKind.UnrealFilmic;
        if(Filmic&&this.DirectionalLight is { } AuthoredSun){
            Sun=new Vector3(AuthoredSun.Color.R,AuthoredSun.Color.G,AuthoredSun.Color.B)*(AuthoredSun.Illuminance.Lux/MathF.PI);
        }
        // 粒の光の値は、照度と同じ物差しで書いてある。太陽を画面に合わせて縮めた割合だけ、粒の光も縮める。
        var EffectScale=.64f*MathF.PI/6;
        if(this.DirectionalLight is { Illuminance.Lux:>0 and var Lux }){
            if(Filmic){EffectScale=1;}
            else {EffectScale=.64f*Math.Clamp(Lux/6,0,4)*MathF.PI/Lux;}
        }
        var AmbientTint=Vector3.One;
        var GroundAlbedo=Vector3.Zero;
        Vector3? AtmosphereRadiance=null;
        if(Environment.Atmosphere is { } Atmosphere){
            var Rayleigh=new Vector3(Atmosphere.RayleighScatteringR,Atmosphere.RayleighScatteringG,Atmosphere.RayleighScatteringB);
            AmbientTint=PreviewAtmosphere.SkyTint(Rayleigh);
            AtmosphereRadiance=PreviewAtmosphere.Radiance(Rayleigh,Atmosphere.RayleighScatteringScale,
                Atmosphere.RayleighExponentialDistributionKm)*Exposure;
            var Albedo=new Vector3(Atmosphere.GroundAlbedoR,Atmosphere.GroundAlbedoG,Atmosphere.GroundAlbedoB);
            if(float.IsFinite(Albedo.X)&&float.IsFinite(Albedo.Y)&&float.IsFinite(Albedo.Z)){
                GroundAlbedo=Vector3.Clamp(Albedo,Vector3.Zero,Vector3.One);
            }
        }
        var UpperAmbient=AmbientTint*(Ambient*Exposure);
        var LowerAmbient=UpperAmbient;
        if(Environment.SkyLight is { } SkyLight){
            var LowerRadiance=new Vector3(SkyLight.LowerHemisphereR,SkyLight.LowerHemisphereG,SkyLight.LowerHemisphereB);
            if(new SkyLightSettings(SkyLight.Intensity,LowerRadiance).IsValid){
                // 地面は空の光を拡散反射し、下半球に設定された放射は別の光源として加える。
                LowerAmbient=UpperAmbient*GroundAlbedo+LowerRadiance*(Ambient*Exposure);
            }
        }
        ExposureSettings? Metering=Environment.Exposure() is { Mode:ExposureMode.AutoHistogram,IsValid:true } Settings?Settings:null;
        AmbientOcclusionSettings? Occlusion=null;
        if(Post is { AmbientOcclusionIntensity:>0 } OcclusionVolume){
            var Authored=new AmbientOcclusionSettings(OcclusionVolume.AmbientOcclusionIntensity,OcclusionVolume.AmbientOcclusionRadiusMeters);
            if(Authored.IsValid){Occlusion=Authored;}
        }
        var DrawCount=this.Draws.Count;
        ReadOnlyMemory<PortableDraw> Snapshot=ReadOnlyMemory<PortableDraw>.Empty;
        if(DrawCount>0){
            var Buffer=this.DrawBuffers[this.DrawBufferIndex];
            if(Buffer.Length<DrawCount){
                Buffer=new PortableDraw[Math.Max(DrawCount,Math.Max(16,Buffer.Length*2))];
                this.DrawBuffers[this.DrawBufferIndex]=Buffer;
            }
            this.Draws.CopyTo(Buffer,0);
            Snapshot=new ReadOnlyMemory<PortableDraw>(Buffer,0,DrawCount);
            this.DrawBufferIndex^=1;
        }
        var Frame=new PortableFrame(this,Snapshot,this.Camera,Vector3.TransformNormal(Toward,this.View),Sun*Exposure,UpperAmbient,LowerAmbient,
            Vector3.TransformNormal(Vector3.UnitY,this.View),Vector3.TransformNormal(Vector3.UnitX,this.View),
            this.DirectionalLight?.Shadow?.Bias.Meters,AtmosphereRadiance,Filmic,Metering)
            { ShadowView=PortableShadowView.Create(Host,Matrix4x4.Transpose(this.View),Toward),AmbientOcclusion=Occlusion,
              Effects=this.Effects,View=this.View,Exposure=Exposure*EffectScale,Screen=Host.ScreenLayers.Take(),ScreenLayers=Host.ScreenLayers };
        this.Latest=Frame;
        this.Draws.Clear();
        this.DirectionalLight=null;
        return Frame;
    }
}
