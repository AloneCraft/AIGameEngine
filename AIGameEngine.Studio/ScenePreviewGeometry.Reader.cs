using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Engine.Core.Geometry;
using AIGameEngine.Import.Gltf;
using AIGameEngine.Numerics;
using AIGameEngine.Engine.Rendering;
namespace AIGameEngine.Studio;
internal sealed partial record ScenePreviewGeometry{
    internal Logical.Vector3 SceneOrigin{get;private init;}
    internal static ScenePreviewGeometry?Read(string Text,string GameDirectory,string?TemplateDirectory,CancellationToken Token)=>
        Read(Text,AssetPath=>{
            var PathName=FindAsset(GameDirectory,AssetPath)??FindAsset(TemplateDirectory,AssetPath);
            if(PathName!=null){
                return GltfImporter.ImportScene(PathName).Scene;
            }else{
                return null;
            }
        },Token);
    internal static ScenePreviewGeometry Read(string Text,Func<string,ImportedScene?>Resolve)=>
        Read(Text,Resolve,CancellationToken.None)!;
    internal static ScenePreviewGeometry?Read(string Text,Func<string,ImportedScene?>Resolve,CancellationToken Token){
        if(Token.IsCancellationRequested){return null;}
        var Scene=JsonNode.Parse(Text);
        var Root=Scene?["root"]?.AsObject()??throw new InvalidDataException("シーンにルートがありません。");
        var Origin=ReadSceneOrigin(TransformOf(ComponentsOf(Root))?["Position"]);
        var Models=new Dictionary<string,ImportedScene?>(StringComparer.Ordinal);
        var Vertices=new List<float>();
        var Nodes=new List<string>();
        var Minimum=new Vector3(float.PositiveInfinity);
        var Maximum=new Vector3(float.NegativeInfinity);
        var Missing=0;
        var LightDirection=Vector3.Normalize(new Vector3(.3f,.8f,-.5f));
        var SunRadiance=new Vector3(.64f);
        var SkyIntensity=1f;
        var SkyTint=Vector3.One;
        Vector3?AtmosphereRadiance=null;
        var ExposureScale=1f;
        var UseUnrealFilmic=false;
        var HasSun=false;
        var HasExplicitSun=false;
        PhysicalHeightFogSettings?HeightFog=null;
        VolumetricCloudSettings?Clouds=null;
        var CloudWind=Vector2.Zero;
        float?ShadowBiasMeters=null;
        void ReadLighting(JsonObject Node,Matrix4x4 Parent,bool IsRoot=false){
            if(Token.IsCancellationRequested){return;}
            var Components=ComponentsOf(Node);
            var World=WorldOf(Components,Parent,IsRoot);
            var Solar=Components.FirstOrDefault(C=>(string?)C["type"]==SceneEditing.SunPositionType);
            var ExplicitSun=Solar!=null;
            foreach(var Component in Components){
                var Members=Component["members"];
                if((string?)Component["type"]=="AIGameEngine.Runtime.Lighting.SkyLight"){
                    SkyIntensity=Math.Clamp((float?)Members?["Intensity"]??1,0,4);
                }
                if((string?)Component["type"]=="AIGameEngine.Runtime.Lighting.SkyAtmosphere"){
                    var Rayleigh=new Vector3((float?)Members?["RayleighScatteringR"]??1,
                        (float?)Members?["RayleighScatteringG"]??1,(float?)Members?["RayleighScatteringB"]??1);
                    SkyTint=PreviewAtmosphere.SkyTint(Rayleigh);
                    AtmosphereRadiance=PreviewAtmosphere.Radiance(Rayleigh,
                        (float?)Members?["RayleighScatteringScale"]??.0331f,(float?)Members?["RayleighExponentialDistributionKm"]??8);
                }
                if((string?)Component["type"]=="AIGameEngine.Runtime.Lighting.PostProcessVolume"){
                    bool IsManual=Members?["ExposureMethod"]?.ToString()is null or"Manual";
                    float 前の値=(float?)Members?["ExposureCompensation"]??0;
                    float?選んだ値;
                    if(IsManual){
                        選んだ値=(float?)Members?["MinEv100"]??0;
                    }else{
                        選んだ値=null;
                    }
                    ExposureScale=ExposureSettings.PreviewScale(前の値,
                        選んだ値);
                    UseUnrealFilmic=((string?)Members?["ToneMapper"]??"UnrealFilmic")=="UnrealFilmic";
                }
                if((string?)Component["type"]=="AIGameEngine.Runtime.Lighting.ExponentialHeightFog"){
                    var Candidate=new PhysicalHeightFogSettings(((float?)Members?["FogDensity"]??.02f)*.1f,
                        ((float?)Members?["FogHeightFalloff"]??.2f)*.1f,(float?)Members?["FogHeight"]??0,
                        new Vector3((float?)Members?["InscatteringLuminanceR"]??0,(float?)Members?["InscatteringLuminanceG"]??0,
                            (float?)Members?["InscatteringLuminanceB"]??0),
                        (float?)Members?["SkyAtmosphereAmbientContributionScale"]??1,(float?)Members?["FogMaxOpacity"]??1);
                    if(Candidate.IsValid){HeightFog=Candidate;}
                }
                if((string?)Component["type"]=="AIGameEngine.Runtime.Lighting.VolumetricCloud"){
                    var Default=VolumetricCloudSettings.Unreal;
                    var Candidate=Default with{
                        LayerBottomAltitudeKm=Read("LayerBottomAltitudeKm",Default.LayerBottomAltitudeKm),
                        LayerHeightKm=Read("LayerHeightKm",Default.LayerHeightKm),
                        TracingStartMaxDistanceKm=Read("TracingStartMaxDistanceKm",Default.TracingStartMaxDistanceKm),
                        TracingMaxDistanceKm=Read("TracingMaxDistanceKm",Default.TracingMaxDistanceKm),
                        DensityPerMeter=Read("Density",Default.DensityPerMeter),
                        Coverage=Read("Coverage",Default.Coverage),
                        LayoutScaleKm=Read("LayoutScaleKm",Default.LayoutScaleKm),
                        Albedo=new(Read("AlbedoR",Default.Albedo.X),Read("AlbedoG",Default.Albedo.Y),Read("AlbedoB",Default.Albedo.Z)),
                        PhaseG=Read("PhaseG",Default.PhaseG),
                        MultiScatteringContribution=Read("MultiScatteringContribution",Default.MultiScatteringContribution),
                        SkyLightBottomOcclusion=Read("SkyLightCloudBottomOcclusion",Default.SkyLightBottomOcclusion),
                        StopTracingTransmittanceThreshold=Read("StopTracingTransmittanceThreshold",Default.StopTracingTransmittanceThreshold),
                    };
                    if(Candidate.IsValid){
                        Clouds=Candidate;
                        var Radians=Read("WindDirectionDegrees",45)*MathF.PI/180;
                        var Speed=Read("WindSpeedMetersPerSecond",10);
                        if(float.IsFinite(Radians)&&float.IsFinite(Speed)){
                            CloudWind=new Vector2(MathF.Sin(Radians),MathF.Cos(Radians))*(Speed*.001f);
                        }
                    }
                    float Read(string Key,float Fallback)=>(float?)Members?[Key]??Fallback;
                }
                if((!HasSun||ExplicitSun&&!HasExplicitSun)
                    &&(string?)Component["type"]=="AIGameEngine.Runtime.Lighting.DirectionalLight"){
                    if(Components.Any(C=>(string?)C["type"]=="AIGameEngine.Runtime.Lighting.LightVisibility"
                        &&(bool?)C["members"]?["Visible"]==false)){continue;}
                    var Direction=Vector3.TransformNormal(-Vector3.UnitZ,World);
                    if(ExplicitSun){
                        if(!SceneEditing.TryReadSunAngles(Solar!["members"],out var Angles)){continue;}
                        Direction=Angles.TowardSun();
                    }
                    if(Direction.LengthSquared()>0){
                        LightDirection=Vector3.Normalize(Direction);
                        var Color=(JsonObject?)Members?["Color"];
                        var Lux=(float?)Members?["Illuminance"]?["Lux"]??6;
                        // ランバート面から反射する放射輝度は、照度に拡散反射率を掛けて π で割る。
                        SunRadiance=new Vector3((float?)Color?["R"]??1,(float?)Color?["G"]??1,(float?)Color?["B"]??1)*
                            (MathF.Max(0,Lux)/MathF.PI);
                        var Shadow=Components.FirstOrDefault(C=>(string?)C["type"]=="AIGameEngine.Runtime.Lighting.LightShadow");
                        if(Shadow==null){
                            ShadowBiasMeters=null;
                        }else{
                            ShadowBiasMeters=MathF.Max(0,(float?)Shadow["members"]?["Bias"]?["Meters"]??.005f);
                        }
                        HasSun=true;
                        HasExplicitSun=ExplicitSun;
                    }
                }
            }
            if(Node["children"]is JsonArray Children){foreach(var Child in Children.OfType<JsonObject>()){ReadLighting(Child,World);}}
        }
        ReadLighting(Root,Matrix4x4.Identity,IsRoot:true);
        if(Token.IsCancellationRequested){return null;}
        SunRadiance*=ExposureScale;
        var SkyRadiance=SkyTint*(.36f*SkyIntensity*ExposureScale);
        AtmosphereRadiance*=ExposureScale;
        void Add(IReadOnlyList<Vector3>Positions,IReadOnlyList<Vector3>Normals,IReadOnlyList<uint>Indices,
            Matrix4x4 World,Vector3 Color,int NodeIndex,ImportedWorldGrid?Grid=null){
            if(!Matrix4x4.Invert(World,out var Inverse)){return;}
            var NormalMatrix=Matrix4x4.Transpose(Inverse);
            Vector3 Phase;
            if(Grid is{GridSizeMeters:>0}GridMaterial){
                Phase=GridPhase(Origin,MathF.Max(GridMaterial.GridSizeMeters,.001f));
            }else{
                Phase=Vector3.Zero;
            }
            foreach(var Index in Indices){
                if(Token.IsCancellationRequested){return;}
                var Position=Vector3.Transform(Positions[(int)Index],World);
                var Normal=Vector3.TransformNormal(Normals[(int)Index],NormalMatrix);
                if(Normal.LengthSquared()>0){
                    Normal=Vector3.Normalize(Normal);
                }else{
                    Normal=Vector3.Zero;
                }
                var Direct=MathF.Max(0,Vector3.Dot(Normal,LightDirection));
                Minimum=Vector3.Min(Minimum,Position);
                Maximum=Vector3.Max(Maximum,Position);
                Vertices.Add(Position.X);Vertices.Add(Position.Y);Vertices.Add(Position.Z);
                Vertices.Add(Color.X);Vertices.Add(Color.Y);Vertices.Add(Color.Z);
                Vertices.Add(NodeIndex);
                var Main=Grid?.GridColor??Vector3.Zero;
                var Sub=Grid?.SubGridColor??Vector3.Zero;
                Vertices.Add(Grid?.GridSizeMeters??0);Vertices.Add(Grid?.SubGridDivisions??1);Vertices.Add(Grid?.WireHalfWidth??0);
                Vertices.Add(Main.X);Vertices.Add(Main.Y);Vertices.Add(Main.Z);
                Vertices.Add(Sub.X);Vertices.Add(Sub.Y);Vertices.Add(Sub.Z);
                Vertices.Add(Direct);
                Vertices.Add(Phase.X);Vertices.Add(Phase.Y);Vertices.Add(Phase.Z);
                Vertices.Add(Normal.X);Vertices.Add(Normal.Y);Vertices.Add(Normal.Z);
            }
        }
        ImportedScene?ReadModel(string AssetPath){
            if(Models.TryGetValue(AssetPath,out var Cached)){return Cached;}
            var Imported=Resolve(AssetPath);
            Models.Add(AssetPath,Imported);
            if(Imported==null){Missing++;}
            return Imported;
        }
        void Visit(JsonObject Node,Matrix4x4 Parent,bool IsRoot=false){
            if(Token.IsCancellationRequested){return;}
            var Components=ComponentsOf(Node);
            var World=WorldOf(Components,Parent,IsRoot);
            var Index=Nodes.Count;
            Nodes.Add((string)Node["id"]!);
            foreach(var Component in Components){
                if(Token.IsCancellationRequested){return;}
                var Members=Component["members"];
                switch((string?)Component["type"]){
                    case"AIGameEngine.Runtime.Windows.StaticMesh":
                    case"AIGameEngine.Runtime.Windows.SkeletalMesh":
                    case"AIGameEngine.Runtime.Animation.SkeletalMesh":
                        if((string?)Members?["AssetPath"]is{Length:>0}AssetPath&&ReadModel(AssetPath)is{}Model){
                            foreach(var Object in Model.Nodes){
                                if(Token.IsCancellationRequested){return;}
                                if(Object.MeshIndex is not{}MeshIndex){continue;}
                                var Mesh=Model.Meshes[MeshIndex];
                                ImportedPbrMaterial?Material;
                                if(Object.MaterialIndex is{}Slot){
                                    Material=Model.Materials[Slot];
                                }else{
                                    Material=null;
                                }
                                var Color=Material?.BaseColorFactor??Vector4.One;
                                Add(Mesh.Positions,Mesh.Normals,Mesh.Indices,Object.WorldTransform*World,new(Color.X,Color.Y,Color.Z),Index,Material?.WorldGrid);
                            }
                        }
                        break;
                    case"AIGameEngine.Runtime.Windows.PrimitiveMesh":
                        if(PrimitiveMesh((string?)Members?["Type"])is{}Primitive){
                            Add(Primitive.Positions,Primitive.Normals,Primitive.Indices,World,new(.6f),Index);
                        }
                        break;
                    case"AIGameEngine.Runtime.Windows.MetaballSurface":
                        var Sources=new List<MetaballSource>();
                        if(Node["children"]is JsonArray Emitters){
                            foreach(var Child in Emitters.OfType<JsonObject>()){
                                var ChildComponents=ComponentsOf(Child);
                                var Emitter=ChildComponents.FirstOrDefault(Value=>(string?)Value["type"]=="AIGameEngine.Runtime.Windows.MetaballEmitter");
                                if(Emitter is null){continue;}
                                var Settings=Emitter["members"];
                                Sources.Add(new(Vector(TransformOf(ChildComponents)?["Position"],Vector3.Zero),
                                    (float?)Settings?["Radius"]??1f,(float?)Settings?["Strength"]??1f));
                            }
                        }
                        var Metaball=MetaballMesher.Build(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Sources),
                            (float?)Members?["Threshold"]??.3f,(int?)Members?["Resolution"]??28);
                        if(Metaball.Indices.Length>0){
                            Add(Metaball.Positions,Metaball.Normals,Metaball.Indices,World,new(.08f,.55f,.43f),Index);
                        }
                        break;
                }
            }
            if(Node["children"]is JsonArray Children){foreach(var Child in Children.OfType<JsonObject>()){Visit(Child,World);}}
        }
        Visit(Root,Matrix4x4.Identity,IsRoot:true);
        if(Token.IsCancellationRequested){return null;}
        Vector3 Center;
        float Radius;
        if(Vertices.Count==0){
            (Center,Radius)=(Vector3.Zero,1f);
        }else{
            (Center,Radius)=((Minimum+Maximum)*.5f,MathF.Max(1,(Maximum-Minimum).Length()*.5f));
        }
        return new(Vertices.ToArray(),Nodes.ToArray(),Center,Radius,Missing,
            LightDirection,SunRadiance,SkyRadiance,ShadowBiasMeters,AtmosphereRadiance,UseUnrealFilmic){
            SceneOrigin=Origin,HeightFog=HeightFog,Exposure=ExposureScale,ExplicitSun=HasExplicitSun,Clouds=Clouds,CloudWind=CloudWind,
        };
    }
    internal static IEnumerable<string>MeshAssets(string Text){
        var Root=JsonNode.Parse(Text)?["root"]?.AsObject()??throw new InvalidDataException("シーンにルートがありません。");
        return Visit(Root).Distinct(StringComparer.Ordinal);
        static IEnumerable<string>Visit(JsonObject Node){
            foreach(var Component in ComponentsOf(Node)){
                if((string?)Component["type"]is"AIGameEngine.Runtime.Windows.StaticMesh"or"AIGameEngine.Runtime.Windows.SkeletalMesh"or"AIGameEngine.Runtime.Animation.SkeletalMesh"
                    &&(string?)Component["members"]?["AssetPath"]is{Length:>0}Path){yield return Path;}
            }
            if(Node["children"]is JsonArray Children){
                foreach(var Child in Children.OfType<JsonObject>()){
                    foreach(var Path in Visit(Child)){yield return Path;}
                }
            }
        }
    }
    private static JsonObject[]ComponentsOf(JsonObject Node)=>(Node["components"]as JsonArray??[]).OfType<JsonObject>().ToArray();
    internal static Vector3 RelativeToSceneRoot(string Text,Vector3 Position){
        var Root=JsonNode.Parse(Text)?["root"]?.AsObject()??throw new InvalidDataException("シーンにルートがありません。");
        if(!Matrix4x4.Invert(WorldOf(ComponentsOf(Root),Matrix4x4.Identity,IsRoot:true),out var Inverse)){
            throw new InvalidOperationException("シーンルートの変換を逆変換できません。");
        }
        return Vector3.Transform(Position,Inverse);
    }
    private static JsonNode?TransformOf(JsonObject[]Components)=>
        Components.FirstOrDefault(C=>(string?)C["type"]=="AIGameEngine.Entities.Transform")?["members"];
    private static Matrix4x4 WorldOf(JsonObject[]Components,Matrix4x4 Parent,bool IsRoot){
        var Transform=TransformOf(Components);
        if(Transform==null){
            return Parent;
        }else{
            Matrix4x4 前の値2=Matrix4x4.CreateScale(Vector(Transform["Scale"],Vector3.One))*
            Matrix4x4.CreateFromQuaternion(Rotation(Transform["Rotation"]));
            Vector3 選んだ値2;
            if(IsRoot){
                選んだ値2=Vector3.Zero;
            }else{
                選んだ値2=Vector(Transform["Position"],Vector3.Zero);
            }
            return 前の値2*
            Matrix4x4.CreateTranslation(選んだ値2)*Parent;
        }
    }
    private static Logical.Vector3 ReadSceneOrigin(JsonNode?Position){
        LogicalScalar Axis(string Name){
            var Value=(Position as JsonObject)?[Name];
            if(Value==null){return default;}
            if(LogicalScalar.TryParseInvariant(Value.ToString(),out var Parsed)){return Parsed;}
            throw new InvalidDataException($"シーンルートの {Name} 座標を論理座標に変換できません。");
        }
        return new(Axis("R"),Axis("U"),Axis("F"));
    }
    internal bool TryProjectPosition(Logical.Vector3 Position,out Vector3 Relative){
        Relative=default;
        var Origin=this.SceneOrigin;
        return LogicalScalar.TrySubtract(Position.R,Origin.R,out var R)
            &&LogicalScalar.TrySubtract(Position.U,Origin.U,out var U)
            &&LogicalScalar.TrySubtract(Position.F,Origin.F,out var F)
            &&new Logical.Vector3(R,U,F).TryToSingle(out Relative);
    }
    private static Vector3 GridPhase(Logical.Vector3 Origin,float Spacing){
        if(!LogicalScalar.TryFromSingle(Spacing,out var Period)||Period.IsZero){return default;}
        if(new Logical.Vector3(Origin.R%Period,Origin.U%Period,Origin.F%Period).TryToSingle(out var Phase)){
            return Phase;
        }else{
            return default;
        }
    }
    internal static string?FindAsset(string?Root,string AssetPath){
        if(Root==null||Path.IsPathRooted(AssetPath)||
            !AssetPath.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)&&!AssetPath.EndsWith(".gltf",StringComparison.OrdinalIgnoreCase)){return null;}
        var Full=Path.GetFullPath(AssetPath,Root);
        var Relative=Path.GetRelativePath(Root,Full);
        if(Relative!=".."&&!Relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)
            &&!Path.IsPathRooted(Relative)&&File.Exists(Full)){
            return Full;
        }else{
            return null;
        }
    }
    private static Vector3 Vector(JsonNode?Value,Vector3 Default){
        if(Value is JsonObject Object){
            return new((float?)Object["R"]??Default.X,(float?)Object["U"]??Default.Y,(float?)Object["F"]??Default.Z);
        }else{
            return Default;
        }
    }
    private static Quaternion Rotation(JsonNode?Value){
        if(Value is not JsonObject Object){return Quaternion.Identity;}
        if(Object["EulerRuf"]is{}Euler){
            var Angles=Vector(Euler,Vector3.Zero)*MathF.Tau;
            return Quaternion.CreateFromYawPitchRoll(Angles.Y,Angles.X,Angles.Z);
        }
        return Quaternion.Normalize(new Quaternion(Vector(Object,Vector3.Zero),(float?)Object["W"]??1));
    }
    private static ProceduralMeshData?PrimitiveMesh(string?Shape)=>Shape switch{
        null or"Plane"=>ProceduralMeshFactory.CreatePlane(1,1),
        "Box"=>ProceduralMeshFactory.CreateBox(Vector3.One),
        "Sphere"=>ProceduralMeshFactory.CreateSphere(.5f),
        "Cylinder"=>ProceduralMeshFactory.CreateCylinder(.5f,2),
        "Cone"=>ProceduralMeshFactory.CreateCone(.5f,2),
        "Torus"=>ProceduralMeshFactory.CreateTorus(.35f,.15f),
        "Disk"=>ProceduralMeshFactory.CreateDisk(.5f),
        "Capsule"=>ProceduralMeshFactory.CreateCapsule(.5f,2),
        _=>null
    };
}
