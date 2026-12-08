using System.IO.Compression;
using System.Numerics;
using AIGameEngine.Engine.Core.Authoring;
using AIGameEngine.Engine.Content.Models;
using AIGameEngine.Entities;
using AIGameEngine.Engine.Core.Geometry;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Engine.Rendering.Pipeline;
using AIGameEngine.Runtime.Lighting;
using AIGameEngine.Runtime.Physics;
#if CGE_PLATFORM_ANDROID
using AIGameEngine.Runtime.Android;
using MeshData=AIGameEngine.Runtime.Android.AndroidIndexedMesh;
#else
using MeshData=float[];
using AIGameEngine.Runtime.Windows;
#endif
namespace AIGameEngine.Runtime.Portable;
internal sealed record PortableDraw(int Mesh,Matrix4x4 Pose,Vector4 Color,Matrix4x4 GridPose,StageWorldGrid Grid,bool CastsShadow,bool VisibleToCamera,
    float Roughness,float Metallic,uint MeshRevision=0){
#if CGE_PLATFORM_ANDROID
    internal AndroidSkinMesh.Pose? SkinPose { get;init; }
    internal PortableProceduralMesh? Procedural { get;init; }
#if CGE_ANDROID_VULKAN_SHADERS
    internal AndroidSurface? Surface { get;init; }
#endif
#elif CGE_PLATFORM_BROWSER
    /// <summary>面の素材の番号（<see cref="PortableScene.RegisterSurface"/>）。0 は画像も発光もない素材。</summary>
    internal int Surface { get;init; }
#endif
}
#if CGE_PLATFORM_ANDROID
internal sealed record PortableProceduralMesh(AndroidIndexedMesh Geometry,PortableReceiverMesh Receiver);
#if CGE_ANDROID_VULKAN_SHADERS
/// <summary>Android Vulkan の面の素材。メッシュの頂点ごとの UV と接線（元の頂点の並び）と、素材の画像の組。</summary>
internal sealed record AndroidSurface(IReadOnlyList<Vector2> Uvs,IReadOnlyList<Vector4> Tangents,PortableSurface Material){
    internal static AndroidSurface? Create(in StageMeshCreateInfo Mesh,in StageMaterialCreateInfo Material){
        if(PortableSurface.From(Material) is not { } Surface){return null;}
        IReadOnlyList<Vector4> Tangents;
        if(Mesh.Tangents.Count==Mesh.Positions.Count){
            Tangents=Mesh.Tangents;
        }else{
            var Generated=new Vector4[Mesh.Positions.Count];
            for(int Vertex=0;Vertex<Generated.Length;Vertex++){Generated[Vertex]=PortableSurface.Tangent(Mesh,Vertex);}
            Tangents=Generated;
        }
        return new(Mesh.Uvs,Tangents,Surface);
    }
}
#endif
#endif
internal readonly record struct PortableIndirectInput(GlobalIlluminationSettings Volume,Matrix4x4 EyeToWorld,Vector3 Toward,Vector3 Radiance);
internal sealed record PortableFrame(PortableScene Scene,PortableDraw[]Draws,Camera Camera,Vector3 TowardLight,Vector3 Sun,Vector3 Ambient,Vector3 LowerAmbient,
    Vector3 WorldUp,Vector3 WorldRight,float?ShadowBiasMeters,Vector3?AtmosphereRadiance,bool UnrealFilmic,
    ExposureSettings?AutoExposure){
    internal PortableShadowView?ShadowView{get;init;}
    internal AmbientOcclusionSettings?AmbientOcclusion{get;init;}
    internal float VignetteIntensity{get;init;}
    internal StageLocalLight[]LocalLights{get;init;}=[];
    internal StageLocalShadowAllocation[]LocalShadowAllocations{get;init;}=[];
    internal Matrix4x4[]PointFaces{get;init;}=[];
    internal float LocalExposure{get;init;}
    internal PortableIndirectInput?IndirectInput{get;init;}
    internal PhysicalHeightFogSettings?Fog{get;init;}
    internal float AtmosphereAltitudeMeters{get;init;}
    internal float AtmosphereExposure{get;init;}
    internal SkyAtmosphereSettings?Atmosphere{get;init;}
    internal VolumetricCloudSettings?Clouds{get;init;}
    internal Vector3 AtmosphereSun{get;init;}
    /// <summary>発光の輝度（nit）を、この画面の光の単位（露出を含む）へ換算する係数（<c>PortableSurface.EmissiveScale</c>）。</summary>
    internal float EmissiveScale{get;init;}
}
internal sealed partial class PortableScene{
    private sealed record Part(int Mesh,Matrix4x4 Local,Vector4 Color,StageWorldGrid Grid=default,float Roughness=1f,float Metallic=0f,uint Revision=0){
#if CGE_PLATFORM_BROWSER
        internal int Surface { get;init; }
#elif CGE_ANDROID_VULKAN_SHADERS
        internal AndroidSurface? Surface { get;init; }
#endif
    }
    private readonly Dictionary<PrimitiveType,Part[]>Primitives=[];
    private readonly Dictionary<string,Part[]>Models=new(StringComparer.Ordinal);
    private readonly Dictionary<(string Path,int Fragment,Vector3 Outer,Vector3 Interior),Part[]>Fragments=[];
    private readonly List<MeshData>Geometry=[];
    private readonly List<PortableReceiverMesh>Receivers=[];
    private uint ProceduralRevision;
#if CGE_PLATFORM_ANDROID
    private readonly Dictionary<int,PortableProceduralMesh> ProceduralMeshes=[];
#endif
#if CGE_PLATFORM_BROWSER
    private readonly List<DirectionalShadowProjection.MeshBounds> Bounds=[];
    private PortableIndirectLighting? Indirect;
    internal ReadOnlySpan<Vector4> IndirectLightPacket{
        get{
            if(this.Indirect is { } State){
                return State.Packet;
            }else{
                return [];
            }
        }
    }
    internal int IndirectLightRevision { get;private set; }
    internal PortableSurfaceSkyOcclusion SurfaceSkyOcclusion { get; }=new();
#endif
    private readonly List<PortableDraw>Draws=[];
    private Matrix4x4 View=Matrix4x4.Identity;
    private Camera Camera=new();
    private DirectionalLightSubmission?DirectionalLight;
    private(SkyAtmosphereSettings Atmosphere,float Altitude,Vector3 Direction,Vector3 Value)?DirectionalTransmittance;
    private readonly StageLightSubmissions LocalLighting=new();
    internal float FovYRadians=>this.Camera.FovYRadians;
    internal PortableFrame?Latest{get;private set;}
    private static(string Directory,ModelAssetBundle.PortableCatalog Catalog)?ModelCatalog;
    internal static void OpenContent(string Root){
        var Models=Path.Combine(Root,"Content","Models");
        Directory.CreateDirectory(Models);
        using var Archive=typeof(PortableScene).Assembly.GetManifestResourceStream("Cge.Models.zip");
        if(Archive!=null){
#if CGE_PLATFORM_BROWSER
            ExtractBrowserModels(Archive,Models);
#else
            ZipFile.ExtractToDirectory(Archive,Models,true);
#endif
        }
        ContentRoot.Use(Root);
        ModelCatalog=(ContentRoot.ModelDirectory,new(ContentRoot.ModelDirectory));
    }
    internal static Task<ModelAssetBundle>OpenModelBundle(string SourceUri){
        if(ModelCatalog is{}Snapshot&&Snapshot.Directory==ContentRoot.ModelDirectory){
            return Snapshot.Catalog.OpenAsync(SourceUri);
        }else{
            return ModelAssetBundle.OpenPortableAsync(ContentRoot.ModelDirectory,SourceUri);
        }
    }
#if CGE_PLATFORM_BROWSER
    private static void ExtractBrowserModels(Stream Archive,string Models){
        using var Zip=new ZipArchive(Archive,ZipArchiveMode.Read,leaveOpen:true);
        var DirectoryPrefix=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Models))+Path.DirectorySeparatorChar;
        foreach(var Entry in Zip.Entries){
            var Relative=Entry.FullName.Replace('\\','/');
            var Destination=Path.GetFullPath(Path.Combine(DirectoryPrefix,Relative));
            if(!Destination.StartsWith(DirectoryPrefix,StringComparison.Ordinal)){
                throw new InvalidDataException("A model archive entry escapes its content directory.");
            }
            if(Relative.EndsWith('/')){
                Directory.CreateDirectory(Destination);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Destination)!);
            // Emscripten の utimensat は ZIP 展開時のタイムスタンプ復元に使うフラグに対応しない。
            using var Source=Entry.Open();
            using var Output=File.Create(Destination);
            Source.CopyTo(Output);
        }
    }
#endif
    internal MeshData Mesh(int Index){lock(this.Geometry){return this.Geometry[Index];}}
    internal PortableReceiverMesh ReceiverMesh(int Index){lock(this.Geometry){return this.Receivers[Index];}}
    internal PortableReceiverMesh ReceiverMesh(PortableDraw Draw){
#if CGE_PLATFORM_ANDROID
        if(Draw.Procedural is { } Generated){return Generated.Receiver;}
        var BindReceiver=this.ReceiverMesh(Draw.Mesh);
        if(Draw.SkinPose is { } Pose){return BindReceiver.Refit(Pose.Geometry.Vertices);}
        return BindReceiver;
#else
        return this.ReceiverMesh(Draw.Mesh);
#endif
    }
    internal DirectionalShadowProjection.MeshBounds MeshBounds(PortableDraw Draw){
#if CGE_PLATFORM_ANDROID
        if(Draw.Procedural is { } Generated){return Generated.Geometry.Bounds;}
        if(Draw.SkinPose is { } Pose){return Pose.Geometry.Bounds;}
#endif
        return this.MeshBounds(Draw.Mesh);
    }
    internal DirectionalShadowProjection.MeshBounds MeshBounds(int Index){
#if CGE_PLATFORM_ANDROID
        return this.Mesh(Index).Bounds;
#else
        lock(this.Geometry){return this.Bounds[Index];}
#endif
    }
    private int Store(IReadOnlyList<Vector3>Positions,IReadOnlyList<Vector3>Normals,IReadOnlyList<uint>Indices,int Replace=-1){
#if CGE_PLATFORM_ANDROID
        var Data=MeshData.Create(Positions,Normals,Indices);
        var Receiver=new PortableReceiverMesh(Data.Vertices,Data.Indices16,Data.Indices32);
#else
        var Data=new float[checked(Indices.Count*6)];
        int Offset=0;
        var Minimum=new Vector3(float.PositiveInfinity);
        var Maximum=new Vector3(float.NegativeInfinity);
        foreach(var Index in Indices){
            var P=Positions[(int)Index];var N=Normals[(int)Index];
            Minimum=Vector3.Min(Minimum,P);
            Maximum=Vector3.Max(Maximum,P);
            Data[Offset++]=P.X;Data[Offset++]=P.Y;Data[Offset++]=P.Z;
            Data[Offset++]=N.X;Data[Offset++]=N.Y;Data[Offset++]=N.Z;
        }
        var Receiver=new PortableReceiverMesh(Data);
#endif
        lock(this.Geometry){
            if(Replace>=0){
                this.Geometry[Replace]=Data;
                this.Receivers[Replace]=Receiver;
#if CGE_PLATFORM_BROWSER
                this.Bounds[Replace]=new((Minimum+Maximum)*.5f,(Maximum-Minimum)*.5f);
#endif
                return Replace;
            }
            this.Geometry.Add(Data);
            this.Receivers.Add(Receiver);
#if CGE_PLATFORM_BROWSER
            this.Bounds.Add(Indices.Count==0?default:new((Minimum+Maximum)*.5f,(Maximum-Minimum)*.5f));
#endif
            return this.Geometry.Count-1;
        }
    }
    internal int UpdateMetaball(in ProceduralMeshData Mesh,int Slot,out uint Revision){
        var Index=this.Store(Mesh.Positions,Mesh.Normals,Mesh.Indices,Slot);
        Revision=unchecked(++this.ProceduralRevision);
        if(Revision==0){Revision=++this.ProceduralRevision;}
#if CGE_PLATFORM_ANDROID
        this.ProceduralMeshes[Index]=new(this.Mesh(Index),this.ReceiverMesh(Index));
#endif
        return Index;
    }
    internal void AddMetaball(Entity Entity,EngineHost Host,int Slot,uint Revision)=>
        this.Add(Entity,Host,[new(Slot,Matrix4x4.Identity,new(.08f,.55f,.43f,1),Roughness:.42f,Revision:Revision)]);
    internal void SetCamera(in FixedAffineTransform World,Camera Camera){
        if(World.TryGetCameraBasis(out var Forward,out var Up)!=FixedTransformStatus.Success){return;}
        Forward=Vector3.Normalize(Forward);
        var Right=Vector3.Normalize(Vector3.Cross(Up,Forward));Up=Vector3.Cross(Forward,Right);
        this.View=new(Right.X,Up.X,Forward.X,0,Right.Y,Up.Y,Forward.Y,0,Right.Z,Up.Z,Forward.Z,0,0,0,0,1);
        this.Camera=Camera;
    }
    internal void AddPrimitive(Entity Entity,PrimitiveType Type,EngineHost Host){
        if(!this.Primitives.TryGetValue(Type,out var Parts)){
            var Mesh=PrimitiveRoster.CreateProceduralMesh(Type);
            Parts=[new(this.Store(Mesh.Positions,Mesh.Normals,Mesh.Indices),Matrix4x4.Identity,new(.6f,.6f,.6f,1))];
            this.Primitives.Add(Type,Parts);
        }
        this.Add(Entity,Host,Parts);
    }
    internal void AddModel(Entity Entity,string PathName,EngineHost Host){
        if(string.IsNullOrEmpty(PathName)){return;}
        this.Add(Entity,Host,this.GetModel(PathName));
    }
    internal void AddFragment(Entity Entity,in FragmentMesh Fragment,EngineHost Host){
        if(string.IsNullOrEmpty(Fragment.AssetPath)){return;}
        var Path=ContentRoot.Resolve(Fragment.AssetPath);
        var Key=(Path,Fragment.Fragment,Fragment.OuterColor,Fragment.InteriorColor);
        if(!this.Fragments.TryGetValue(Key,out var Parts)){
            if(RuntimeCutVisualCache.Find(Path,Fragment.Fragment)is{}Visuals){
                Parts=[..Visuals.Select(Visual=>this.CreateModelPart(Visual.Mesh,Visual.Material,Visual.Local,
                    this.Store(Visual.Mesh.Positions,Visual.Mesh.Normals,Visual.Mesh.Indices)))];
            }else{
                if(!PrefractureAssetCache.TryGet(Path,out var Asset,out _)||(uint)Fragment.Fragment>=(uint)Asset.Meshes.Count){return;}
                List<Part>Built=[];
                foreach(byte Slot in(ReadOnlySpan<byte>)[FractureMesh.OuterSlot,FractureMesh.InteriorSlot]){
                    if(FragmentMeshBuilder.Build(Asset,Fragment.Fragment,Slot)is not{}Mesh){continue;}
                    var Color=Fragment.InteriorColor;
                    var 粗さ=.95f;
                    if(Slot==FractureMesh.OuterSlot){
                        Color=Fragment.OuterColor;
                        粗さ=.8f;
                    }
                    Built.Add(new(this.Store(Mesh.Positions,Mesh.Normals,Mesh.Indices),Matrix4x4.Identity,new(Color,1),
                        Roughness:粗さ));
                }
                Parts=[..Built];
            }
            this.Fragments.Add(Key,Parts);
        }
        this.Add(Entity,Host,Parts);
    }
    internal void PrepareModel(ModelAsset Asset){
        if(!string.IsNullOrEmpty(Asset.Path)){this.GetModel(Asset.Path);}
    }
    private Part[]GetModel(string PathName){
        if(!this.Models.TryGetValue(PathName,out var Parts)){
            var Meshes=new List<StageMeshCreateInfo>();var Materials=new List<StageMaterialCreateInfo>();
            var Model=StageSceneDataBuilder.LoadAsset(ContentRoot.Resolve(PathName),Meshes,Materials,Portable:true
#if CGE_PLATFORM_BROWSER || CGE_ANDROID_VULKAN_SHADERS
                ,PortableTextures:true
#endif
            );
            var Ids=Meshes.Select(M=>this.Store(M.Positions,M.Normals,M.Indices)).ToArray();
            Parts=Model.Objects.Select(O=>this.CreateModelPart(Meshes[O.MeshIndex],Materials[O.MaterialIndex],
                O.LocalTransform,Ids[O.MeshIndex])).ToArray();
            this.Models.Add(PathName,Parts);
        }
        return Parts;
    }
    private Part CreateModelPart(in StageMeshCreateInfo Mesh,in StageMaterialCreateInfo Material,Matrix4x4 Local,int Id){
        var Part=new Part(Id,Local,Material.BaseColorFactor,Material.WorldGrid??default,Material.RoughnessFactor,Material.MetallicFactor);
#if CGE_PLATFORM_BROWSER
        return Part with{Surface=this.RegisterSurface(Id,Mesh,Material)};
#elif CGE_ANDROID_VULKAN_SHADERS
        return Part with{Surface=AndroidSurface.Create(Mesh,Material)};
#else
        return Part;
#endif
    }
    private void Add(Entity Entity,EngineHost Host,Part[]Parts){
        if(RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,Host.World,Host,out var Relative,out _)!=FixedTransformStatus.Success){return;}
        this.Add(Entity,Host,Parts,Relative);
    }
    private void Add(Entity Entity,EngineHost Host,Part[]Parts,Matrix4x4 Relative
#if CGE_PLATFORM_ANDROID
        ,AndroidSkinInstance? SkinInstance=null,Matrix4x4[]? Palette=null
#endif
        ){
        var HasVisibility=Host.World.TryGetComponent(Entity,out MeshVisibility Visibility);
        var CastsShadow=!HasVisibility||Visibility.CastsShadow;
        var VisibleToCamera=!HasVisibility||Visibility.VisibleToCamera;
        if(!CastsShadow&&!VisibleToCamera){return;}
        var FirstPerson=Matrix4x4.Identity;
        if(Host.World.TryGetComponent(Entity,out FirstPersonView View)){
            FirstPerson=FirstPersonViewWarp.CameraSpaceMatrix(View);
        }
        foreach(var P in Parts){
            var Pose=P.Local*Relative;
            var GridPose=Pose;
            var Grid=P.Grid;
            if(Grid.GridSizeMeters>0){
                if(Grid.AnchorToObject){GridPose.Translation-=Relative.Translation;}else if(LogicalScalar.TryFromSingle(Grid.GridSizeMeters,out var Cell)&&Cell>LogicalScalar.Zero){
                    var Camera=Host.CameraFrameLocalOrigin;
                    GridPose.Translation+=new Vector3(EngineHost.ReduceToGridCell(Camera.M41,Cell),
                        EngineHost.ReduceToGridCell(Camera.M42,Cell),EngineHost.ReduceToGridCell(Camera.M43,Cell));
                }else{Grid=default;}
            }
#if CGE_PLATFORM_ANDROID
            var SkinPose=Palette!=null&&SkinInstance!=null&&SkinInstance.Meshes.TryGetValue(P.Mesh,out var Skin)
                ?Skin.Capture(Palette,this.NextAndroidSkinRevision()):null;
            this.Draws.Add(new(P.Mesh,Pose*this.View*FirstPerson,P.Color,GridPose,Grid,CastsShadow,VisibleToCamera,
                P.Roughness,P.Metallic,SkinPose?.MeshRevision??P.Revision){
                SkinPose=SkinPose,Procedural=P.Revision==0?null:this.ProceduralMeshes[P.Mesh]
#if CGE_ANDROID_VULKAN_SHADERS
                ,Surface=P.Surface
#endif
            });
#else
            this.Draws.Add(new(P.Mesh,Pose*this.View*FirstPerson,P.Color,GridPose,Grid,CastsShadow,VisibleToCamera,P.Roughness,P.Metallic
#if CGE_PLATFORM_BROWSER
                ,P.Revision!=0?P.Revision:this.SkinnedMeshRevisions.GetValueOrDefault(P.Mesh)
            ){Surface=P.Surface});
#else
            ));
#endif
#endif
        }
    }
    internal void AddDirectionalLight(DirectionalLightSubmission Light){
        if(this.DirectionalLight is not{}Previous||Light.IsAtmosphereSun&&!Previous.IsAtmosphereSun){
            this.DirectionalLight=Light;
        }
    }
    internal void AddPointLight(PointLightSubmission Light)=>
        this.LocalLighting.Submit(Light with{Position=Vector3.Transform(Light.Position,this.View)});
    internal void AddSpotLight(SpotLightSubmission Light)=>
        this.LocalLighting.Submit(Light with{Position=Vector3.Transform(Light.Position,this.View),Forward=Vector3.TransformNormal(Light.Forward,this.View)});
    internal PortableFrame Submit(EnvironmentCollection Environment,EngineHost Host){
        var Toward=Vector3.Normalize(new Vector3(.3f,.8f,-.5f));
        var Sun=new Vector3(.64f);
        if(this.DirectionalLight is{}Light){
            Toward=-Vector3.Normalize(Light.Forward);
            Sun=new Vector3(Light.Color.R,Light.Color.G,Light.Color.B)*(.64f*Math.Clamp(Light.Illuminance.Lux/6,0,4));
        }
        var 空の強さ=1f;
        if(Environment.SkyLight?.Intensity is float Sky&&float.IsFinite(Sky)){
            空の強さ=Math.Clamp(Sky,0,4);
        }
        var Ambient=.36f*空の強さ;
        var Post=Environment.PostProcess;
        float?手動の露出=null;
        if(Post is{ExposureMethod:ExposureMethod.Manual}Manual){
            手動の露出=Manual.MinEv100;
        }
        var Exposure=ExposureSettings.PreviewScale(Post?.ExposureCompensation??0,
            手動の露出);
        var Filmic=Post?.ToneMapper==ToneMapperKind.UnrealFilmic;
        if(Filmic&&this.DirectionalLight is{}AuthoredSun){
            Sun=new Vector3(AuthoredSun.Color.R,AuthoredSun.Color.G,AuthoredSun.Color.B)*(AuthoredSun.Illuminance.Lux/MathF.PI);
        }
        var PhysicalAtmosphere=Environment.BuildAtmosphere();
        var CameraAltitude=0f;
        if(Host.CameraFrameLocalOrigin.M42.TryToSingle(out var Altitude)){
            CameraAltitude=Altitude;
        }
        if(this.DirectionalLight is{IsValid:true}&&PhysicalAtmosphere is{IsValid:true}SkyAtmosphere){
            // Sky scattering takes the authored illuminance separately. Only surface lighting uses this attenuation.
            if(this.DirectionalTransmittance is not{}Cached||Cached.Atmosphere!=SkyAtmosphere||
                Cached.Altitude!=CameraAltitude||Cached.Direction!=Toward){
                Cached=(SkyAtmosphere,CameraAltitude,Toward,AtmosphereTransmittance.Evaluate(SkyAtmosphere,CameraAltitude,Toward));
                this.DirectionalTransmittance=Cached;
            }
            Sun*=Cached.Value;
        }
        var AmbientTint=Vector3.One;
        var GroundAlbedo=Vector3.Zero;
        Vector3?AtmosphereRadiance=null;
        if(Environment.Atmosphere is{}Atmosphere){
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
        if(Environment.SkyLight is{}SkyLight){
            var LowerRadiance=new Vector3(SkyLight.LowerHemisphereR,SkyLight.LowerHemisphereG,SkyLight.LowerHemisphereB);
            if(new SkyLightSettings(SkyLight.Intensity,LowerRadiance).IsValid){
                // 地面は空の光を拡散反射し、下半球に設定された放射は別の光源として加える。
                LowerAmbient=UpperAmbient*GroundAlbedo+LowerRadiance*(Ambient*Exposure);
            }
        }
        if(Environment.AmbientLight is{}AuthoredAmbient){
            // 一様な環境光はスカイライトがある場合は両半球へ加え、単独なら既定値を置き換える。
            var Flat=AuthoredAmbient*Exposure;
            if(Environment.SkyLight is null){UpperAmbient=LowerAmbient=Flat;}else{UpperAmbient+=Flat;LowerAmbient+=Flat;}
        }
        ExposureSettings?Metering;
        if(Environment.Exposure()is{Mode:ExposureMode.AutoHistogram,IsValid:true}Settings){
            Metering=Settings;
        }else{
            Metering=null;
        }
        AmbientOcclusionSettings?Occlusion=null;
        if(Post is{AmbientOcclusionIntensity:>0}OcclusionVolume){
            var Authored=new AmbientOcclusionSettings(OcclusionVolume.AmbientOcclusionIntensity,OcclusionVolume.AmbientOcclusionRadiusMeters);
            if(Authored.IsValid){Occlusion=Authored;}
        }
        var LocalProjection=Matrix4x4.CreatePerspectiveFieldOfViewLeftHanded(this.Camera.FovYRadians,1f,this.Camera.NearZ,this.Camera.FarZ);
        this.LocalLighting.PlanLocal(LocalProjection,1,1,1,1,1);
        this.LocalLighting.PlanLocalShadows(LocalProjection);
        var Draws=this.Draws.ToArray();
        PortableIndirectInput?IndirectInput;
        if(Environment.BuildGlobalIllumination()is{IsValid:true,Intensity:>0}Volume
            &&Draws.Length>0&&this.DirectionalLight is{IsValid:true}&&Sun!=Vector3.Zero){
            IndirectInput=new(Volume,Matrix4x4.Transpose(this.View),Toward,Sun);
        }else{
            IndirectInput=null;
        }
        Matrix4x4[]点光源の面=[];
        if(this.LocalLighting.PointShadowProjectionCount!=0){
            点光源の面=this.LocalLighting.PointFaceViewProjections.ToArray();
        }
        VolumetricCloudSettings?雲=null;
        if(Environment.Clouds is{}Clouds){
            雲=EnvironmentCollection.ToCloudSettings(Clouds,Environment.CameraHorizontalMeters,Environment.CloudSeconds);
        }
        var 大気の太陽=Vector3.Zero;
        if(this.DirectionalLight is{IsValid:true}Solar){
            大気の太陽=new Vector3(Solar.Color.R,Solar.Color.G,Solar.Color.B)*Solar.Illuminance.Lux;
        }
        var Frame=new PortableFrame(this,Draws,this.Camera,Vector3.TransformNormal(Toward,this.View),Sun*Exposure,UpperAmbient,LowerAmbient,
            Vector3.TransformNormal(Vector3.UnitY,this.View),Vector3.TransformNormal(Vector3.UnitX,this.View),
            this.DirectionalLight?.Shadow?.Bias.Meters,AtmosphereRadiance,Filmic,Metering){ShadowView=PortableShadowView.Create(Host,Matrix4x4.Transpose(this.View),Toward),AmbientOcclusion=Occlusion,
                LocalLights=this.LocalLighting.SelectedLocals.ToArray(),LocalShadowAllocations=this.LocalLighting.ShadowAllocations.ToArray(),
                PointFaces=点光源の面,LocalExposure=Exposure,
                IndirectInput=IndirectInput,
                VignetteIntensity=Post?.DisplayVignette()??0f,
                Fog=Environment.BuildFog(),
                AtmosphereAltitudeMeters=CameraAltitude,
                AtmosphereExposure=Exposure,
                Atmosphere=PhysicalAtmosphere,
                Clouds=雲,
                AtmosphereSun=大気の太陽,
#if CGE_PLATFORM_BROWSER || CGE_ANDROID_VULKAN_SHADERS
                EmissiveScale=PortableSurface.EmissiveScale(Filmic&&this.DirectionalLight is not null,this.DirectionalLight?.Illuminance.Lux)*Exposure,
#endif
            };
#if CGE_PLATFORM_ANDROID
        this.RetireAndroidSkins();
#endif
#if CGE_PLATFORM_BROWSER
        this.RetireSkinnedMeshes();
        this.SurfaceSkyOcclusion.Select(Frame.IndirectInput.HasValue&&Environment.CanSampleSurfaceSkyOcclusion
            ?Environment.GlobalIllumination?.SurfaceSkyOcclusionAsset:null);
        if(Frame.IndirectInput is { } Input){
            var Lighting=this.Indirect??=new();
            int Previous=Lighting.PacketRevision;
#if CGE_BROWSER_ECS_PROFILING
            long Started=global::AIGameEngine.Runtime.Browser.BrowserFrameProfile.StartTiming();
#endif
            Frame.UpdateIndirect(Lighting,Input);
#if CGE_BROWSER_ECS_PROFILING
            if(Started!=0){global::AIGameEngine.Runtime.Browser.BrowserFrameProfile.RecordSystem("PortableScene.UpdateIndirect",Started);}
#endif
            if(Lighting.PacketRevision!=Previous){this.IndirectLightRevision++;}
        }else if(this.Indirect!=null){
            this.Indirect=null;
            this.IndirectLightRevision++;
        }
#endif
        this.Latest=Frame;
        this.Draws.Clear();
        this.LocalLighting.EndFrame();
        this.DirectionalLight=null;
        return Frame;
    }
}
internal static class PortableIndirectFrame{
    internal static void UpdateIndirect(this PortableFrame Frame,PortableIndirectLighting Lighting,in PortableIndirectInput Input){
        var Volume=Input.Volume;
        Lighting.Begin(Volume,Input.EyeToWorld,Frame.LocalExposure,Frame.Draws.Length);
        for(int Index=0;Index<Frame.Draws.Length;Index++){
            var Draw=Frame.Draws[Index];
            var Pose=Draw.Pose*Input.EyeToWorld;
            Pose.Translation-=Volume.Center;
            Lighting.SetSurface(Index,new(Frame.Scene.ReceiverMesh(Draw),Pose,new(Draw.Color.X,Draw.Color.Y,Draw.Color.Z),Draw.CastsShadow));
        }
        Lighting.Update(Volume with{Center=Vector3.Zero},Input.Toward,Input.Radiance,Frame.ShadowBiasMeters.HasValue);
    }
}
