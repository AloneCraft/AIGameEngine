using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Geometry;
using AIGameEngine.Import.Gltf;
using AIGameEngine.Rendering;

namespace AIGameEngine.Studio;

internal sealed partial record ScenePreviewGeometry{
    internal static ScenePreviewGeometry Read(string Text,string GameDirectory,string? TemplateDirectory,CancellationToken Token)=>
        Read(Text,AssetPath=>{
            var PathName=FindAsset(GameDirectory,AssetPath,".glb")??FindAsset(TemplateDirectory,AssetPath,".glb");
            return PathName!=null?GltfImporter.ImportScene(PathName).Scene:null;
        },Token,FilePath=>{
            var PathName=FindAsset(GameDirectory,FilePath,".cgeplaces")??FindAsset(TemplateDirectory,FilePath,".cgeplaces");
            return PathName!=null?File.ReadAllBytes(PathName):null;
        });

    internal static ScenePreviewGeometry Read(string Text,Func<string,ImportedScene?> Resolve,CancellationToken Token,Func<string,byte[]?>? ResolveBytes=null){
        var Scene=JsonNode.Parse(Text);
        var Root=Scene?["root"]?.AsObject()??throw new InvalidDataException("シーンにルートがありません。");
        var Models=new Dictionary<string,ImportedScene?>(StringComparer.Ordinal);
        var Placements=new Dictionary<string,Matrix4x4[]?>(StringComparer.Ordinal);
        var Vertices=new List<float>();
        var Nodes=new List<string>();
        var Spans=new List<NodeSpan>();
        var (Low,High)=(new Vector3(float.PositiveInfinity),new Vector3(float.NegativeInfinity));
        var Missing=0;
        var LightDirection=Vector3.Normalize(new Vector3(.3f,.8f,-.5f));
        var SunRadiance=new Vector3(.64f);
        var SkyIntensity=1f;
        var SkyTint=Vector3.One;
        Vector3? AtmosphereRadiance=null;
        var ExposureScale=1f;
        var UseUnrealFilmic=false;
        Vector3? Metering=null;
        string? SunNode=null;
        var Lights=new List<string>();
        var SunLux=-1f;
        var SkyDepth=Vector3.Zero;
        float? ShadowBiasMeters=null;
        void ReadLighting(JsonObject Node,Matrix4x4 Parent){
            var Components=ComponentsOf(Node);
            var World=WorldOf(Components,Parent);
            foreach(var Component in Components){
                var Members=Component["members"];
                if((string?)Component["type"]=="AIGameEngine.Runtime.Lighting.SkyLight"){
                    SkyIntensity=Math.Clamp((float?)Members?["Intensity"]??1,0,4);
                }
                if((string?)Component["type"]=="AIGameEngine.Runtime.Lighting.SkyAtmosphere"){
                    // 書いていない値は、SkyAtmosphere の既定値（地球の青い空）と同じにする。
                    var Rayleigh=new Vector3((float?)Members?["RayleighScatteringR"]??.175287f,
                        (float?)Members?["RayleighScatteringG"]??.409607f,(float?)Members?["RayleighScatteringB"]??1);
                    SkyTint=PreviewAtmosphere.SkyTint(Rayleigh);
                    var Scattering=(float?)Members?["RayleighScatteringScale"]??.0331f;
                    var HeightKm=(float?)Members?["RayleighExponentialDistributionKm"]??8;
                    AtmosphereRadiance=PreviewAtmosphere.Radiance(Rayleigh,Scattering,HeightKm);
                    SkyDepth=Vector3.Clamp(Rayleigh*(Scattering*HeightKm),Vector3.Zero,new(4));
                }
                if((string?)Component["type"]=="AIGameEngine.Runtime.Lighting.PostProcessVolume"){
                    bool IsManual=Members?["ExposureMethod"]?.ToString() is null or "Manual";
                    // 書いていない値は、PostProcessVolume の既定値と同じにする。
                    var Least=(float?)Members?["MinEv100"]??0;
                    var Most=(float?)Members?["MaxEv100"]??0;
                    var Compensation=(float?)Members?["ExposureCompensation"]??1;
                    ExposureScale=ExposureSettings.PreviewScale(Compensation,IsManual?Least:null);
                    Metering=null;
                    if(!IsManual&&Least<=Most){Metering=new(Least,Most,Compensation);}
                    UseUnrealFilmic=((string?)Members?["ToneMapper"]??"UnrealFilmic")=="UnrealFilmic";
                }
                if((string?)Component["type"]=="AIGameEngine.Runtime.Lighting.DirectionalLight"){
                    var Id=(string)Node["id"]!;
                    var Written=SceneComposition.Placed(Id)==Id;
                    if(Written){Lights.Add(Id);}
                    // 太陽は、いちばん明るい平行光源。同じ明るさなら先にある方を使う。
                    var Lux=MathF.Max(0,(float?)Members?["Illuminance"]?["Lux"]??6);
                    var Direction=Vector3.TransformNormal(-Vector3.UnitZ,World);
                    if(Direction.LengthSquared()>0&&Lux>SunLux){
                        SunLux=Lux;
                        // 置いた場面の中の太陽は、ここでは向きを変えられない。
                        SunNode=null;
                        if(Written){SunNode=Id;}
                        LightDirection=Vector3.Normalize(Direction);
                        var Color=(JsonObject?)Members?["Color"];
                        // ランバート面から反射する放射輝度は、照度に拡散反射率を掛けて π で割る。
                        SunRadiance=new Vector3((float?)Color?["R"]??1,(float?)Color?["G"]??1,(float?)Color?["B"]??1)*
                            (Lux/MathF.PI);
                        var Shadow=Components.FirstOrDefault(C=>(string?)C["type"]=="AIGameEngine.Runtime.Lighting.LightShadow");
                        ShadowBiasMeters=null;
                        if(Shadow!=null){ShadowBiasMeters=MathF.Max(0,(float?)Shadow["members"]?["Bias"]?["Meters"]??.005f);}
                    }
                }
            }
            if(Node["children"] is JsonArray Children){foreach(var Child in Children.OfType<JsonObject>()){ReadLighting(Child,World);}}
        }
        ReadLighting(Root,Matrix4x4.Identity);
        // フィルム調を使わないシーンでは、ゲームは照度を以前からの尺度で光に直す。
        if(!UseUnrealFilmic&&SunLux>=0){SunRadiance*=.64f*Math.Clamp(SunLux/6,0,4)/MathF.Max(SunLux/MathF.PI,1e-6f);}
        SunRadiance*=ExposureScale;
        var SkyRadiance=SkyTint*(.36f*SkyIntensity*ExposureScale);
        AtmosphereRadiance*=ExposureScale;

        void Add(IReadOnlyList<Vector3> Positions,IReadOnlyList<Vector3> Normals,IReadOnlyList<uint> Indices,
            Matrix4x4 World,Vector3 Color,int NodeIndex,ImportedWorldGrid? Grid=null){
            if(Indices.Count==0||!Matrix4x4.Invert(World,out var Inverse)){return;}
            var NormalMatrix=Matrix4x4.Transpose(Inverse);
            var Main=Grid?.GridColor??Vector3.Zero;
            var Sub=Grid?.SubGridColor??Vector3.Zero;
            var GridSize=Grid?.GridSizeMeters??0;
            var SubDiv=Grid?.SubGridDivisions??1;
            var WireWidth=Grid?.WireHalfWidth??0;
            var Offset=Vertices.Count;
            var Added=Indices.Count*VertexStride;
            Vertices.EnsureCapacity(Offset+Added);
            CollectionsMarshal.SetCount(Vertices,Offset+Added);
            var Target=CollectionsMarshal.AsSpan(Vertices).Slice(Offset,Added);
            var LocalLow=Low;
            var LocalHigh=High;
            for(var I=0;I<Indices.Count;I++){
                var Index=(int)Indices[I];
                var Position=Vector3.Transform(Positions[Index],World);
                var Normal=Vector3.TransformNormal(Normals[Index],NormalMatrix);
                if(Normal.LengthSquared()>0){Normal=Vector3.Normalize(Normal);}
                LocalLow=Vector3.Min(LocalLow,Position);
                LocalHigh=Vector3.Max(LocalHigh,Position);
                var At=I*VertexStride;
                Target[At]=Position.X;Target[At+1]=Position.Y;Target[At+2]=Position.Z;
                Target[At+3]=Color.X;Target[At+4]=Color.Y;Target[At+5]=Color.Z;
                Target[At+6]=NodeIndex;
                Target[At+7]=GridSize;Target[At+8]=SubDiv;Target[At+9]=WireWidth;
                Target[At+10]=Main.X;Target[At+11]=Main.Y;Target[At+12]=Main.Z;
                Target[At+13]=Sub.X;Target[At+14]=Sub.Y;Target[At+15]=Sub.Z;
                Target[At+16]=Normal.X;Target[At+17]=Normal.Y;Target[At+18]=Normal.Z;
            }
            Low=LocalLow;
            High=LocalHigh;
        }
        ImportedScene? ReadModel(string AssetPath){
            if(Models.TryGetValue(AssetPath,out var Cached)){return Cached;}
            var Imported=Resolve(AssetPath);
            Models.Add(AssetPath,Imported);
            if(Imported==null){Missing++;}
            return Imported;
        }
        Matrix4x4[]? ReadPlacements(string PlacementsPath){
            if(Placements.TryGetValue(PlacementsPath,out var Cached)){return Cached;}
            var Bytes=ResolveBytes?.Invoke(PlacementsPath);
            var Parsed=Bytes!=null?ParsePlacements(Bytes):null;
            Placements.Add(PlacementsPath,Parsed);
            if(Parsed==null){Missing++;}
            return Parsed;
        }
        void AddModel(ImportedScene Model,Matrix4x4 World,int Index){
            foreach(var Object in Model.Nodes){
                if(Object.MeshIndex is not {} MeshIndex){continue;}
                var Mesh=Model.Meshes[MeshIndex];
                var Material=Object.MaterialIndex is {} Slot?Model.Materials[Slot]:null;
                var Color=Material?.BaseColorFactor??Vector4.One;
                Add(Mesh.Positions,Mesh.Normals,Mesh.Indices,Object.WorldTransform*World,new(Color.X,Color.Y,Color.Z),Index,Material?.WorldGrid);
            }
        }
        // 戻り値は、子を含めた大きさ。
        (Vector3 Low,Vector3 High) Visit(JsonObject Node,Matrix4x4 Parent){
            Token.ThrowIfCancellationRequested();
            var Components=ComponentsOf(Node);
            var World=WorldOf(Components,Parent);
            var Index=Nodes.Count;
            var First=Vertices.Count/VertexStride;
            // 置いた場面の中の物は、置いた物として選ぶ。
            Nodes.Add(SceneComposition.Placed((string)Node["id"]!));
            Spans.Add(default);
            (Low,High)=(new(float.PositiveInfinity),new(float.NegativeInfinity));
            foreach(var Component in Components){
                var Members=Component["members"];
                switch((string?)Component["type"]){
                    case "AIGameEngine.Runtime.Windows.StaticMesh":
                    case "AIGameEngine.Runtime.Animation.SkeletalMesh":
                        if((string?)Members?["AssetPath"] is {Length:>0} AssetPath&&ReadModel(AssetPath) is {} Model){
                            AddModel(Model,World,Index);
                        }
                        break;
                    case "AIGameEngine.Runtime.Windows.PlacedMeshes":
                        if((string?)Members?["AssetPath"] is {Length:>0} PlacedAsset&&(string?)Members?["PlacementsPath"] is {Length:>0} PlacementsPath
                            &&ReadModel(PlacedAsset) is {} PlacedModel&&ReadPlacements(PlacementsPath) is {} Places){
                            foreach(var Place in Places){
                                Token.ThrowIfCancellationRequested();
                                AddModel(PlacedModel,Place*World,Index);
                            }
                        }
                        break;
                    case "AIGameEngine.Runtime.Windows.PrimitiveMesh":
                        if(PrimitiveMesh((string?)Members?["Type"]) is {} Primitive){
                            Add(Primitive.Positions,Primitive.Normals,Primitive.Indices,World,PrimitiveColor(Components),Index);
                        }
                        break;
                }
            }
            var (Smallest,Largest)=(Low,High);
            var Own=Vertices.Count/VertexStride-First;
            if(Node["children"] is JsonArray Children){
                foreach(var Child in Children.OfType<JsonObject>()){
                    var Inner=Visit(Child,World);
                    Smallest=Vector3.Min(Smallest,Inner.Low);
                    Largest=Vector3.Max(Largest,Inner.High);
                }
            }
            Spans[Index]=new(First,Own,Vertices.Count/VertexStride-First,Nodes.Count-1,Smallest,Largest);
            return (Smallest,Largest);
        }
        var (Minimum,Maximum)=Visit(Root,Matrix4x4.Identity);
        if(Vertices.Count==0){return new([],Nodes.ToArray(),Vector3.Zero,1,Missing,LightDirection,SunRadiance,SkyRadiance,ShadowBiasMeters,AtmosphereRadiance,UseUnrealFilmic,Spans.ToArray(),SunNode,SkyDepth,Lights.ToArray(),Metering);}
        return new(Vertices.ToArray(),Nodes.ToArray(),(Minimum+Maximum)*.5f,MathF.Max(1,(Maximum-Minimum).Length()*.5f),
            Missing,LightDirection,SunRadiance,SkyRadiance,ShadowBiasMeters,AtmosphereRadiance,UseUnrealFilmic,Spans.ToArray(),SunNode,SkyDepth,Lights.ToArray(),Metering);
    }

    internal static IEnumerable<string> MeshAssets(string Text){
        var Root=JsonNode.Parse(Text)?["root"]?.AsObject()??throw new InvalidDataException("シーンにルートがありません。");
        return Visit(Root).Distinct(StringComparer.Ordinal);
        static IEnumerable<string> Visit(JsonObject Node){
            foreach(var Component in ComponentsOf(Node)){
                if((string?)Component["type"] is "AIGameEngine.Runtime.Windows.StaticMesh" or "AIGameEngine.Runtime.Animation.SkeletalMesh"
                    &&(string?)Component["members"]?["AssetPath"] is {Length:>0} Path){yield return Path;}
            }
            if(Node["children"] is JsonArray Children){
                foreach(var Child in Children.OfType<JsonObject>()){
                    foreach(var Path in Visit(Child)){yield return Path;}
                }
            }
        }
    }

    private static JsonObject[] ComponentsOf(JsonObject Node)=>(Node["components"] as JsonArray??[]).OfType<JsonObject>().ToArray();
    internal static Vector3 RelativeToSceneRoot(string Text,Vector3 Position){
        var Root=JsonNode.Parse(Text)?["root"]?.AsObject()??throw new InvalidDataException("シーンにルートがありません。");
        if(!Matrix4x4.Invert(WorldOf(ComponentsOf(Root),Matrix4x4.Identity),out var Inverse)){
            throw new InvalidOperationException("シーンルートの変換を逆変換できません。");
        }
        return Vector3.Transform(Position,Inverse);
    }

    private static Matrix4x4 WorldOf(JsonObject[] Components,Matrix4x4 Parent){
        var Transform=Components.FirstOrDefault(C=>(string?)C["type"]=="AIGameEngine.Entities.Transform")?["members"];
        return Transform==null?Parent:
            Matrix4x4.CreateScale(Vector(Transform["Scale"],Vector3.One))*
            Matrix4x4.CreateFromQuaternion(Rotation(Transform["Rotation"]))*
            Matrix4x4.CreateTranslation(Vector(Transform["Position"],Vector3.Zero))*Parent;
    }

    private static Matrix4x4[]? ParsePlacements(ReadOnlySpan<byte> Bytes){
        const int FloatsPerPlace=10;
        const int Stride=FloatsPerPlace*sizeof(float);
        if(Bytes.Length%Stride!=0){return null;}
        var Places=new Matrix4x4[Bytes.Length/Stride];
        Span<float> Values=stackalloc float[FloatsPerPlace];
        for(var Index=0;Index<Places.Length;Index++){
            for(var Slot=0;Slot<FloatsPerPlace;Slot++){
                Values[Slot]=BinaryPrimitives.ReadSingleLittleEndian(Bytes[(Index*Stride+Slot*sizeof(float))..]);
                if(!float.IsFinite(Values[Slot])){return null;}
            }
            var Rotation=new Quaternion(Values[3],Values[4],Values[5],Values[6]);
            if(!(Rotation.LengthSquared()>1e-12f)){return null;}
            Places[Index]=
                Matrix4x4.CreateScale(new Vector3(Values[7],Values[8],Values[9]))*
                Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(Rotation))*
                Matrix4x4.CreateTranslation(new Vector3(Values[0],Values[1],Values[2]));
        }
        return Places;
    }

    private static string? FindAsset(string? Root,string AssetPath,string Extension){
        if(Root==null||Path.IsPathRooted(AssetPath)||!AssetPath.EndsWith(Extension,StringComparison.OrdinalIgnoreCase)){return null;}
        var Full=Path.GetFullPath(AssetPath,Root);
        var Relative=Path.GetRelativePath(Root,Full);
        return Relative!=".."&&!Relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)
            &&!Path.IsPathRooted(Relative)&&File.Exists(Full)?Full:null;
    }
    private static Vector3 Vector(JsonNode? Value,Vector3 Default)=>Value is JsonObject Object
        ?new((float?)Object["R"]??Default.X,(float?)Object["U"]??Default.Y,(float?)Object["F"]??Default.Z):Default;
    private static Quaternion Rotation(JsonNode? Value){
        if(Value is not JsonObject Object){return Quaternion.Identity;}
        if(Object["EulerRuf"] is {} Euler){
            var Angles=Vector(Euler,Vector3.Zero)*MathF.Tau;
            return Quaternion.CreateFromYawPitchRoll(Angles.Y,Angles.X,Angles.Z);
        }
        return Quaternion.Normalize(new Quaternion(Vector(Object,Vector3.Zero),(float?)Object["W"]??1));
    }
    /// <summary>基本の形の色。既定値と範囲は、ゲームの PrimitiveMaterial と同じにする。</summary>
    private static Vector3 PrimitiveColor(JsonObject[] Components){
        var Members=Components.FirstOrDefault(C=>(string?)C["type"]=="AIGameEngine.Runtime.Windows.PrimitiveMaterial")?["members"];
        return new(Channel("ColorR"),Channel("ColorG"),Channel("ColorB"));
        float Channel(string Name)=>Math.Clamp((float?)Members?[Name]??.6f,0,1);
    }
    private static ProceduralMeshData? PrimitiveMesh(string? Shape)=>Shape switch{
        null or "Plane"=>ProceduralMeshFactory.CreatePlane(1,1),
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
