using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AIGameEngine.Authoring;
using AIGameEngine.Geometry;
using AIGameEngine.Import.Gltf;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Windows;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

internal sealed partial record ScenePreviewGeometry{
    [GeneratedRegex(@"o\.BaseColor\s*=\s*\((V\d+)\)\.xyz\s*;")]
    private static partial Regex SurfaceBaseColorParamRegex();
    [GeneratedRegex(@"o\.BaseColor\s*=\s*\(\(float3\)\(([^)]+)\)\)\s*;")]
    private static partial Regex SurfaceBaseColorScalarRegex();
    [GeneratedRegex(@"//@value\s+(V\d+)\s+""([^""]+)""\s*=\s*([^\r\n]+)")]
    private static partial Regex SurfaceValueDeclRegex();

    internal static ScenePreviewGeometry Read(string Text,string GameDirectory,string? TemplateDirectory,CancellationToken Token)=>
        Read(Text,AssetPath=>{
            var PathName=FindAsset(GameDirectory,AssetPath,".glb")??FindAsset(TemplateDirectory,AssetPath,".glb");
            return PathName!=null?GltfImporter.ImportScene(PathName).Scene:null;
        },Token,FilePath=>{
            var PathName=FindAsset(GameDirectory,FilePath,".cgeplaces",".material.json",".cgesurface")
                ??FindAsset(TemplateDirectory,FilePath,".cgeplaces",".material.json",".cgesurface");
            return PathName!=null?File.ReadAllBytes(PathName):null;
        },Tiles=>FindTiles(GameDirectory,TemplateDirectory,Tiles));

    internal static ScenePreviewGeometry Read(string Text,Func<string,ImportedScene?> Resolve,CancellationToken Token,Func<string,byte[]?>? ResolveBytes=null,Func<string,string?>? ResolveFile=null){
        var Scene=JsonNode.Parse(Text);
        var Root=Scene?["root"]?.AsObject()??throw new InvalidDataException(T("シーンにルートがありません。","The scene has no root.","La escena no tiene raíz.","场景没有根节点。","씬에 루트가 없습니다."));
        var Models=new Dictionary<string,(ImportedScene Scene,(int MeshIndex,Matrix4x4 Local,Vector3 Color,ImportedWorldGrid? Grid,int? MaterialIndex)[] Parts)?>(StringComparer.Ordinal);
        var Placements=new Dictionary<string,Matrix4x4[]?>(StringComparer.Ordinal);
        var MaterialColors=new Dictionary<string,Vector3?>(StringComparer.Ordinal);
        var SurfaceTexts=new Dictionary<string,string?>(StringComparer.Ordinal);
        var PrimitiveCache=new Dictionary<string,int>(StringComparer.Ordinal);
        var Meshes=new List<PreviewMesh>();
        var Instances=new List<PreviewInstance>();
        var Nodes=new List<string>();
        var Spans=new List<NodeSpan>();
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
        var Fog=Vector3.Zero;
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
                if((string?)Component["type"]=="AIGameEngine.Runtime.Lighting.ExponentialHeightFog"){
                    // 書いていない値は ExponentialHeightFog の既定値。ゲームと同じく、濃さと薄くなる割合は 10 分の 1 で使う。
                    Fog=new(Math.Clamp((float?)Members?["FogDensity"]??.02f,0,10)*.1f,Math.Clamp((float?)Members?["FogHeightFalloff"]??.2f,0,10)*.1f,World.M42);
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

        int RegisterMesh(IReadOnlyList<Vector3> Positions,IReadOnlyList<Vector3> Normals,IReadOnlyList<uint> Indices){
            var Vertices=new float[Positions.Count*VertexStride];
            var Min=new Vector3(float.PositiveInfinity);
            var Max=new Vector3(float.NegativeInfinity);
            for(var I=0;I<Positions.Count;I++){
                var P=Positions[I];
                var N=Normals[I];
                if(N.LengthSquared()>0){N=Vector3.Normalize(N);}
                Min=Vector3.Min(Min,P);
                Max=Vector3.Max(Max,P);
                var At=I*VertexStride;
                Vertices[At]=P.X;Vertices[At+1]=P.Y;Vertices[At+2]=P.Z;
                Vertices[At+3]=N.X;Vertices[At+4]=N.Y;Vertices[At+5]=N.Z;
            }
            var IndexArray=Indices as uint[]??Indices.ToArray();
            if(Positions.Count==0){(Min,Max)=(Vector3.Zero,Vector3.Zero);}
            var MeshIndex=Meshes.Count;
            Meshes.Add(new(Vertices,IndexArray,Min,Max));
            return MeshIndex;
        }

        (ImportedScene Scene,(int MeshIndex,Matrix4x4 Local,Vector3 Color,ImportedWorldGrid? Grid,int? MaterialIndex)[] Parts)? ReadModel(string AssetPath){
            if(Models.TryGetValue(AssetPath,out var Cached)){return Cached;}
            var Imported=Resolve(AssetPath);
            if(Imported==null){
                Models.Add(AssetPath,null);
                Missing++;
                return null;
            }
            var MeshMap=new int[Imported.Meshes.Count];
            Array.Fill(MeshMap,-1);
            var Parts=new List<(int,Matrix4x4,Vector3,ImportedWorldGrid?,int?)>(Imported.Nodes.Count);
            foreach(var Object in Imported.Nodes){
                if(Object.MeshIndex is not {} SourceMeshIndex){continue;}
                var SourceMesh=Imported.Meshes[SourceMeshIndex];
                if(SourceMesh.Indices.Count==0||SourceMesh.Positions.Count==0){continue;}
                var Registered=MeshMap[SourceMeshIndex];
                if(Registered<0){
                    Registered=RegisterMesh(SourceMesh.Positions,SourceMesh.Normals,SourceMesh.Indices);
                    MeshMap[SourceMeshIndex]=Registered;
                }
                var Material=Object.MaterialIndex is {} Slot?Imported.Materials[Slot]:null;
                var Color=Material?.BaseColorFactor??Vector4.One;
                Parts.Add((Registered,Object.WorldTransform,new(Color.X,Color.Y,Color.Z),Material?.WorldGrid,Object.MaterialIndex));
            }
            var Entry=(Imported,Parts.ToArray());
            Models.Add(AssetPath,Entry);
            return Entry;
        }

        Vector3? ReadSurfaceBaseColor(string SurfacePath,string? ProgramValues){
            if(!SurfaceTexts.TryGetValue(SurfacePath,out var SurfaceText)){
                var Bytes=ResolveBytes?.Invoke(SurfacePath);
                SurfaceText=Bytes!=null?Encoding.UTF8.GetString(Bytes):null;
                SurfaceTexts.Add(SurfacePath,SurfaceText);
            }
            if(string.IsNullOrEmpty(SurfaceText)){return null;}
            if(SurfaceBaseColorParamRegex().Match(SurfaceText) is {Success:true} ParamMatch){
                var VarId=ParamMatch.Groups[1].Value;
                foreach(Match Decl in SurfaceValueDeclRegex().Matches(SurfaceText)){
                    if(Decl.Groups[1].Value!=VarId){continue;}
                    var ParamName=Decl.Groups[2].Value;
                    var Raw=Decl.Groups[3].Value.Trim();
                    if(!string.IsNullOrEmpty(ProgramValues)){
                        foreach(var Entry in ProgramValues.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
                            var Eq=Entry.IndexOf('=');
                            if(Eq>0&&Entry[..Eq].Trim().Equals(ParamName,StringComparison.Ordinal)){
                                Raw=Entry[(Eq+1)..].Trim();
                            }
                        }
                    }
                    if(TryParseColor(Raw,out var Parsed)){return Parsed;}
                }
            }
            if(SurfaceBaseColorScalarRegex().Match(SurfaceText) is {Success:true} ScalarMatch
                &&float.TryParse(ScalarMatch.Groups[1].Value.Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out var Scalar)){
                var V=Math.Clamp(Scalar,0f,1f);
                return new(V,V,V);
            }
            return null;
        }

        Vector3? ReadMaterialColor(string SlotSpec){
            if(string.IsNullOrWhiteSpace(SlotSpec)||ResolveBytes==null){return null;}
            if(MaterialColors.TryGetValue(SlotSpec,out var Cached)){return Cached;}
            var QueryIndex=SlotSpec.IndexOf('?');
            var MaterialPath=(QueryIndex>=0?SlotSpec[..QueryIndex]:SlotSpec).Trim();
            var OverrideValues=QueryIndex>=0?SlotSpec[(QueryIndex+1)..]:null;
            JsonObject? MaterialJson=null;
            try{
                MaterialJson=MeshMaterials.Flatten(MaterialPath,ResolveBytes);
            }catch(Exception Error) when(Error is InvalidDataException or System.Text.Json.JsonException){
                // 読めない素材は、色を置き換えない。理由はゲームの実行時に報告する。
            }
            Vector3? Result=null;
            if(MaterialJson!=null){
                float Channel(string Name)=>Math.Clamp((float?)MaterialJson[Name]??.6f,0f,1f);
                var Color=new Vector3(Channel("ColorR"),Channel("ColorG"),Channel("ColorB"));
                var HasColorMap=!string.IsNullOrEmpty((string?)MaterialJson["ColorMap"]);
                var ProgramPath=(string?)MaterialJson["Program"];
                if(!HasColorMap&&Color==Vector3.Zero&&!string.IsNullOrEmpty(ProgramPath)){
                    var MergedValues=(string?)MaterialJson["ProgramValues"];
                    if(!string.IsNullOrEmpty(OverrideValues)){
                        MergedValues=string.IsNullOrEmpty(MergedValues)?OverrideValues:MergedValues+";"+OverrideValues;
                    }
                    if(ReadSurfaceBaseColor(ProgramPath,MergedValues) is {} SurfaceColor){
                        Color=SurfaceColor;
                    }
                }
                Result=Color;
            }
            MaterialColors.Add(SlotSpec,Result);
            return Result;
        }

        Vector3 PartColor((int MeshIndex,Matrix4x4 Local,Vector3 Color,ImportedWorldGrid? Grid,int? MaterialIndex) Part,string[]? Overrides){
            if(Overrides!=null&&Part.MaterialIndex is {} Slot&&Slot>=0&&Slot<Overrides.Length
                &&ReadMaterialColor(Overrides[Slot]) is {} OverrideColor){
                return OverrideColor;
            }
            return Part.Color;
        }

        int GetPrimitiveMesh(string Shape){
            if(PrimitiveCache.TryGetValue(Shape,out var Cached)){return Cached;}
            if(PrimitiveMesh(Shape) is not {} Data){return -1;}
            var Registered=RegisterMesh(Data.Positions,Data.Normals,Data.Indices);
            PrimitiveCache.Add(Shape,Registered);
            return Registered;
        }

        Matrix4x4[]? ReadPlacements(string PlacementsPath){
            if(Placements.TryGetValue(PlacementsPath,out var Cached)){return Cached;}
            var Bytes=ResolveBytes?.Invoke(PlacementsPath);
            var Parsed=Bytes!=null?ParsePlacements(Bytes):null;
            Placements.Add(PlacementsPath,Parsed);
            if(Parsed==null){Missing++;}
            return Parsed;
        }

        static (Vector3 Low,Vector3 High) TransformBounds(Vector3 Min,Vector3 Max,Matrix4x4 World){
            var Low=new Vector3(float.PositiveInfinity);
            var High=new Vector3(float.NegativeInfinity);
            for(var I=0;I<8;I++){
                var Corner=new Vector3((I&1)==0?Min.X:Max.X,(I&2)==0?Min.Y:Max.Y,(I&4)==0?Min.Z:Max.Z);
                var Transformed=Vector3.Transform(Corner,World);
                Low=Vector3.Min(Low,Transformed);
                High=Vector3.Max(High,Transformed);
            }
            return (Low,High);
        }

        void AddInstance(int MeshIndex,int NodeIndex,Matrix4x4 World,Vector3 Color,ImportedWorldGrid? Grid,ref Vector3 Low,ref Vector3 High){
            if(MathF.Abs(World.GetDeterminant())<1e-12f){return;}
            var Mesh=Meshes[MeshIndex];
            var Bounds=TransformBounds(Mesh.Minimum,Mesh.Maximum,World);
            Low=Vector3.Min(Low,Bounds.Low);
            High=Vector3.Max(High,Bounds.High);
            Instances.Add(new(MeshIndex,NodeIndex,World,Color,Grid));
        }

        // 戻り値は、子を含めた大きさ。Solid は地形を除いた大きさで、全体の視点合わせに使う（地形は展示よりずっと広い）。
        (Vector3 Low,Vector3 High,Vector3 SolidLow,Vector3 SolidHigh) Visit(JsonObject Node,Matrix4x4 Parent){
            Token.ThrowIfCancellationRequested();
            var Components=ComponentsOf(Node);
            var World=WorldOf(Components,Parent);
            var Index=Nodes.Count;
            // 置いた場面の中の物は、置いた物として選ぶ。
            Nodes.Add(SceneComposition.Placed((string)Node["id"]!));
            Spans.Add(default);
            var Smallest=new Vector3(float.PositiveInfinity);
            var Largest=new Vector3(float.NegativeInfinity);
            var GroundLow=new Vector3(float.PositiveInfinity);
            var GroundHigh=new Vector3(float.NegativeInfinity);
            var MeshMaterialPaths=(string?)Components.FirstOrDefault(C=>(string?)C["type"]=="AIGameEngine.Runtime.Windows.MeshMaterials")?["members"]?["Paths"];
            var MaterialOverrides=!string.IsNullOrEmpty(MeshMaterialPaths)?MeshMaterialPaths.Split('|'):null;
            foreach(var Component in Components){
                var Members=Component["members"];
                switch((string?)Component["type"]){
                    case "AIGameEngine.Runtime.Windows.StaticMesh":
                    case "AIGameEngine.Runtime.Animation.SkeletalMesh":
                        if((string?)Members?["AssetPath"] is {Length:>0} AssetPath&&ReadModel(AssetPath) is {} Model){
                            foreach(var Part in Model.Parts){
                                AddInstance(Part.MeshIndex,Index,Part.Local*World,PartColor(Part,MaterialOverrides),Part.Grid,ref Smallest,ref Largest);
                            }
                        }
                        break;
                    case "AIGameEngine.Runtime.Windows.PlacedMeshes":
                        if((string?)Members?["AssetPath"] is {Length:>0} PlacedAsset&&(string?)Members?["PlacementsPath"] is {Length:>0} PlacementsPath
                            &&ReadModel(PlacedAsset) is {} PlacedModel&&ReadPlacements(PlacementsPath) is {} Places){
                            foreach(var Place in Places){
                                Token.ThrowIfCancellationRequested();
                                var InstanceWorld=Place*World;
                                foreach(var Part in PlacedModel.Parts){
                                    AddInstance(Part.MeshIndex,Index,Part.Local*InstanceWorld,PartColor(Part,MaterialOverrides),Part.Grid,ref Smallest,ref Largest);
                                }
                            }
                        }
                        break;
                    case "AIGameEngine.Runtime.Windows.PrimitiveMesh":
                        var Shape=(string?)Members?["Type"]??"Plane";
                        var Primitive=GetPrimitiveMesh(Shape);
                        if(Primitive>=0){
                            var Shaded=PrimitiveColor(Components);
                            // 実行時と同じく、SurfaceMaterial が無ければ部分ごとの材質の 1 つ目を使う。
                            if(MaterialOverrides!=null&&!Components.Any(C=>(string?)C["type"]=="AIGameEngine.Runtime.Windows.SurfaceMaterial")&&ReadMaterialColor(MaterialOverrides[0]) is {} Slotted){
                                Shaded=Slotted;
                            }
                            AddInstance(Primitive,Index,World,Shaded,null,ref Smallest,ref Largest);
                        }
                        break;
                    case "AIGameEngine.Runtime.Windows.Terrain":
                        foreach(var Cell in TerrainMeshes(Members,World.Translation,ResolveFile,Token)){
                            Cell.Anchor.TryToSingle(out var Anchor);
                            AddInstance(RegisterMesh(Cell.Positions,Cell.Normals,Cell.Indices),Index,Matrix4x4.CreateTranslation(Anchor),TerrainColor,null,ref GroundLow,ref GroundHigh);
                        }
                        break;
                    case "AIGameEngine.Runtime.Windows.ParticleBurst":
                        var BurstCount=(int?)Members?["Count"]??8;
                        if(BurstCount<=0){break;}
                        var StartScale=(float?)Members?["StartScale"]??1f;
                        var BurstWorld=Matrix4x4.CreateScale(StartScale)*World;
                        if((string?)Members?["AssetPath"] is {Length:>0} BurstAsset){
                            if(ReadModel(BurstAsset) is {} BurstModel){
                                foreach(var Part in BurstModel.Parts){
                                    AddInstance(Part.MeshIndex,Index,Part.Local*BurstWorld,PartColor(Part,MaterialOverrides),Part.Grid,ref Smallest,ref Largest);
                                }
                            }
                        }else{
                            var BurstShape=(string?)Members?["Shape"]??"Sphere";
                            var BurstPrimitive=GetPrimitiveMesh(BurstShape);
                            if(BurstPrimitive>=0){
                                AddInstance(BurstPrimitive,Index,BurstWorld,PrimitiveColor(Components),null,ref Smallest,ref Largest);
                            }
                        }
                        break;
                }
            }
            if(Node["children"] is JsonArray Children){
                foreach(var Child in Children.OfType<JsonObject>()){
                    var Inner=Visit(Child,World);
                    Smallest=Vector3.Min(Smallest,Inner.SolidLow);
                    Largest=Vector3.Max(Largest,Inner.SolidHigh);
                    GroundLow=Vector3.Min(GroundLow,Inner.Low);
                    GroundHigh=Vector3.Max(GroundHigh,Inner.High);
                }
            }
            var Low=Vector3.Min(Smallest,GroundLow);
            var High=Vector3.Max(Largest,GroundHigh);
            Spans[Index]=new(Nodes.Count-1,Low,High);
            return (Low,High,Smallest,Largest);
        }

        var Whole=Visit(Root,Matrix4x4.Identity);
        var (Minimum,Maximum)=(Whole.SolidLow,Whole.SolidHigh);
        if(Minimum.X>Maximum.X){(Minimum,Maximum)=(Whole.Low,Whole.High);}
        var IsPlaceholder=false;
        string? PlaceholderSummary=null;
        if(Instances.Count==0){
            IsPlaceholder=true;
            (Minimum,Maximum,PlaceholderSummary)=AddPlaceholders(Root,Matrix4x4.Identity);
            if(Instances.Count==0){
                return new(Meshes.ToArray(),[],[],[],Nodes.ToArray(),Vector3.Zero,1,Missing,LightDirection,SunRadiance,SkyRadiance,ShadowBiasMeters,AtmosphereRadiance,UseUnrealFilmic,Spans.ToArray(),SunNode,SkyDepth,Lights.ToArray(),Metering,true,PlaceholderSummary){Fog=Fog,Exposure=ExposureScale};
            }
        }

        // 同じメッシュのインスタンスを連続配置して、GPU インスタンス描画バッチを組む。
        Instances.Sort(static (A,B)=>A.MeshIndex!=B.MeshIndex?A.MeshIndex.CompareTo(B.MeshIndex):A.NodeIndex.CompareTo(B.NodeIndex));
        var SortedInstances=Instances.ToArray();
        var Batches=new List<PreviewBatch>(Meshes.Count);
        var BatchStart=0;
        for(var I=1;I<=SortedInstances.Length;I++){
            if(I==SortedInstances.Length||SortedInstances[I].MeshIndex!=SortedInstances[BatchStart].MeshIndex){
                Batches.Add(new(SortedInstances[BatchStart].MeshIndex,BatchStart,I-BatchStart));
                BatchStart=I;
            }
        }
        var InstanceData=PackInstances(SortedInstances);
        return new(Meshes.ToArray(),SortedInstances,Batches.ToArray(),InstanceData,Nodes.ToArray(),
            (Minimum+Maximum)*.5f,MathF.Max(1,(Maximum-Minimum).Length()*.5f),
            Missing,LightDirection,SunRadiance,SkyRadiance,ShadowBiasMeters,AtmosphereRadiance,UseUnrealFilmic,Spans.ToArray(),SunNode,SkyDepth,Lights.ToArray(),Metering,IsPlaceholder,PlaceholderSummary){Fog=Fog,Exposure=ExposureScale};

        (Vector3 Low,Vector3 High,string? Summary) AddPlaceholders(JsonObject StartRoot,Matrix4x4 StartParent){
            var NodeCursor=0;
            var Labels=new List<string>();
            var SeenLabels=new HashSet<string>(StringComparer.Ordinal);
            static void AddLabel(List<string> List,HashSet<string> Seen,string TypeName){
                var Short=TypeName[(TypeName.LastIndexOf('.')+1)..];
                if(Short is "Transform" or "MeshMaterials" or "MeshVisibility"){return;}
                if(Seen.Add(Short)&&List.Count<4){List.Add(Short);}
            }
            static (string Shape,Vector3 Color,Vector3 Scale)? ProxyFor(JsonObject[] Comps){
                foreach(var C in Comps){
                    var T=(string?)C["type"]??"";
                    var Short=T[(T.LastIndexOf('.')+1)..];
                    switch(Short){
                        case "SpotLight":return ("Cone",new(1f,.85f,.25f),new(.5f,.4f,.5f));
                        case "DirectionalLight":
                        case "PointLight":
                        case "AreaLight":
                        case "RectLight":return ("Sphere",new(1f,.85f,.25f),new(.6f,.6f,.6f));
                        case "Camera":return ("Cone",new(.2f,.8f,.95f),new(.45f,.35f,.45f));
                        case "AudioSource":return ("Sphere",new(.25f,.85f,.45f),new(.65f,.65f,.65f));
                        case "WorldText":return ("Plane",new(.85f,.9f,1f),new(1.2f,1.2f,1.2f));
                        case "Collider":
                        case "RigidBody":return ("Box",new(.65f,.5f,1f),new(.8f,.8f,.8f));
                        case "StaticMesh":
                        case "SkeletalMesh":
                        case "PlacedMeshes":return ("Box",new(.55f,.58f,.62f),new(.8f,.8f,.8f));
                        default:
                            if(Short.Contains("粒子",StringComparison.Ordinal)||Short.Contains("파티클",StringComparison.Ordinal)||Short.Contains("입자",StringComparison.Ordinal)||Short.Contains("artícula",StringComparison.Ordinal)||Short.Contains("Particle",StringComparison.Ordinal)||Short.Contains("Niagara",StringComparison.Ordinal)){
                                return ("Torus",new(1f,.5f,.15f),new(.9f,.9f,.9f));
                            }
                            break;
                    }
                }
                return null;
            }
            (Vector3 Low,Vector3 High) Walk(JsonObject Node,Matrix4x4 Parent){
                var Index=NodeCursor++;
                var Comps=ComponentsOf(Node);
                var World=WorldOf(Comps,Parent);
                foreach(var C in Comps){
                    if((string?)C["type"] is {Length:>0} TypeName){AddLabel(Labels,SeenLabels,TypeName);}
                }
                var Low=new Vector3(float.PositiveInfinity);
                var High=new Vector3(float.NegativeInfinity);
                if(ProxyFor(Comps) is {} Proxy){
                    var MeshIdx=GetPrimitiveMesh(Proxy.Shape);
                    if(MeshIdx>=0){
                        var ProxyWorld=Matrix4x4.CreateScale(Proxy.Scale)*World;
                        AddInstance(MeshIdx,Index,ProxyWorld,Proxy.Color,null,ref Low,ref High);
                    }
                }
                if(Node["children"] is JsonArray Kids){
                    foreach(var Kid in Kids.OfType<JsonObject>()){
                        var Inner=Walk(Kid,World);
                        Low=Vector3.Min(Low,Inner.Low);
                        High=Vector3.Max(High,Inner.High);
                    }
                }
                if(Low.X<=High.X){Spans[Index]=new(NodeCursor-1,Low,High);}
                return (Low,High);
            }
            var (PLow,PHigh)=Walk(StartRoot,StartParent);
            // どのノードにも役割マーカーが無かった場合（Transform のみ等）、原点に基準マーカーを置く。
            if(Instances.Count==0){
                var BoxIdx=GetPrimitiveMesh("Box");
                var RootWorld=WorldOf(ComponentsOf(StartRoot),StartParent);
                var MarkerWorld=Matrix4x4.CreateScale(new Vector3(.6f,.6f,.6f))*RootWorld;
                (PLow,PHigh)=(new(float.PositiveInfinity),new(float.NegativeInfinity));
                AddInstance(BoxIdx,0,MarkerWorld,new(.35f,.42f,.52f),null,ref PLow,ref PHigh);
                Spans[0]=new(Nodes.Count-1,PLow,PHigh);
            }
            return (PLow,PHigh,Labels.Count>0?string.Join(" / ",Labels):null);
        }
    }

    private static float[] PackInstances(PreviewInstance[] Instances){
        var Data=new float[Instances.Length*InstanceStride];
        for(var I=0;I<Instances.Length;I++){
            ref readonly var Inst=ref Instances[I];
            var At=I*InstanceStride;
            var M=Inst.World;
            Data[At+0]=M.M11;Data[At+1]=M.M12;Data[At+2]=M.M13;Data[At+3]=M.M14;
            Data[At+4]=M.M21;Data[At+5]=M.M22;Data[At+6]=M.M23;Data[At+7]=M.M24;
            Data[At+8]=M.M31;Data[At+9]=M.M32;Data[At+10]=M.M33;Data[At+11]=M.M34;
            Data[At+12]=M.M41;Data[At+13]=M.M42;Data[At+14]=M.M43;Data[At+15]=M.M44;
            Data[At+16]=Inst.Color.X;Data[At+17]=Inst.Color.Y;Data[At+18]=Inst.Color.Z;Data[At+19]=Inst.NodeIndex;
            var Grid=Inst.Grid;
            Data[At+20]=Grid?.GridSizeMeters??0;Data[At+21]=Grid?.SubGridDivisions??1;Data[At+22]=Grid?.WireHalfWidth??0;Data[At+23]=0;
            var Main=Grid?.GridColor??Vector3.Zero;
            Data[At+24]=Main.X;Data[At+25]=Main.Y;Data[At+26]=Main.Z;Data[At+27]=0;
            var Sub=Grid?.SubGridColor??Vector3.Zero;
            Data[At+28]=Sub.X;Data[At+29]=Sub.Y;Data[At+30]=Sub.Z;Data[At+31]=0;
        }
        return Data;
    }

    internal static IEnumerable<string> MeshAssets(string Text){
        var Root=JsonNode.Parse(Text)?["root"]?.AsObject()??throw new InvalidDataException(T("シーンにルートがありません。","The scene has no root.","La escena no tiene raíz.","场景没有根节点。","씬에 루트가 없습니다."));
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

    internal static JsonObject[] ComponentsOf(JsonObject Node)=>(Node["components"] as JsonArray??[]).OfType<JsonObject>().ToArray();
    internal static Vector3 RelativeToSceneRoot(string Text,Vector3 Position){
        var Root=JsonNode.Parse(Text)?["root"]?.AsObject()??throw new InvalidDataException(T("シーンにルートがありません。","The scene has no root.","La escena no tiene raíz.","场景没有根节点。","씬에 루트가 없습니다."));
        if(!Matrix4x4.Invert(WorldOf(ComponentsOf(Root),Matrix4x4.Identity),out var Inverse)){
            throw new InvalidOperationException(T("シーンルートの変換を逆変換できません。","Cannot invert the scene root transform.","No se puede invertir la transformación de la raíz.","无法对场景根节点的变换求逆。","씬 루트 변환의 역변환을 할 수 없습니다."));
        }
        return Vector3.Transform(Position,Inverse);
    }

    internal static Matrix4x4 WorldOf(JsonObject[] Components,Matrix4x4 Parent){
        var Transform=Components.FirstOrDefault(C=>(string?)C["type"]=="AIGameEngine.Entities.Transform")?["members"];
        return Transform==null?Parent:
            Matrix4x4.CreateScale(Vector(Transform["Scale"],Vector3.One))*
            Matrix4x4.CreateFromQuaternion(Rotation(Transform["Rotation"]))*
            Matrix4x4.CreateTranslation(Vector(Transform["Position"],Vector3.Zero))*Parent;
    }

    internal static Matrix4x4[]? ParsePlacements(ReadOnlySpan<byte> Bytes){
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

    private static bool TryParseColor(string Raw,out Vector3 Color){
        Color=default;
        var Parts=Raw.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(Parts.Length>=3
            &&float.TryParse(Parts[0],NumberStyles.Float,CultureInfo.InvariantCulture,out var R)
            &&float.TryParse(Parts[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var G)
            &&float.TryParse(Parts[2],NumberStyles.Float,CultureInfo.InvariantCulture,out var B)){
            Color=new(Math.Clamp(R,0f,1f),Math.Clamp(G,0f,1f),Math.Clamp(B,0f,1f));
            return true;
        }
        return false;
    }

    internal static string? FindAsset(string? Root,string AssetPath,params string[] Extensions){
        if(Root==null||Path.IsPathRooted(AssetPath)||!Extensions.Any(Ext=>AssetPath.EndsWith(Ext,StringComparison.OrdinalIgnoreCase))){return null;}
        var Full=Path.GetFullPath(AssetPath,Root);
        var Relative=Path.GetRelativePath(Root,Full);
        return Relative!=".."&&!Relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)
            &&!Path.IsPathRooted(Relative)&&File.Exists(Full)?Full:null;
    }
    internal static Vector3 Vector(JsonNode? Value,Vector3 Default)=>Value is JsonObject Object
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
    internal static ProceduralMeshData? PrimitiveMesh(string? Shape)=>Shape switch{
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
