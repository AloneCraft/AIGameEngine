using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Import.Gltf;
using SharpGLTF.Schema2;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>骨付けの設定。保存して、あとから直せる。</summary>
public sealed class DccRigRecipe{
    public required string Name{get;set;}
    /// <summary>骨を付けるモデル（<c>Assets/…/名前.glb</c>）。空なら、見本の体。</summary>
    public string SourceModel{get;set;}="";
    /// <summary>モデルの正面が、GLB のふつうの向き（+Z）と逆。</summary>
    public bool FacesBack{get;set;}
    /// <summary>仕上がりの身長（m）。0 なら、モデルの大きさのまま。</summary>
    public float HeightMeters{get;set;}
    /// <summary>身長を 1 としたときの、脚の付け根、肩、首の高さ。</summary>
    public float HipRatio{get;set;}=0.5f;
    public float ShoulderRatio{get;set;}=0.81f;
    public float NeckRatio{get;set;}=0.86f;
    /// <summary>大きいほど、骨の境目がはっきり折れる。</summary>
    public float Sharpness{get;set;}=2f;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccRigRecipe);

    public static DccRigRecipe ReadJson(string Json){
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccRigRecipe);
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.Name)){throw new InvalidDataException("骨付けの設定に名前がありません。");}
        Recipe.Check();
        return Recipe;
    }

    internal void Check(){
        this.SourceModel??="";
        if(!(this.HipRatio is >=0.3f and <=0.7f)||!(this.ShoulderRatio is >=0.55f and <=0.95f)||!(this.NeckRatio>=this.ShoulderRatio)||this.NeckRatio>0.97f||!(this.Sharpness is >=1f and <=6f)||!(this.HeightMeters is >=0f and <=50f)){
            throw new InvalidDataException("骨付けの設定の値が、使える範囲の外です。");
        }
    }

    public static DccRigRecipe CreateDefault(string Name="Hero")=>new(){Name=Name};
}

/// <summary>書き出したファイルを読み直して測った結果。</summary>
/// <param name="StretchedShare">関節を曲げたときに、大きく伸びた三角形の割合。</param>
public sealed record DccRigReport(bool Passed,int VertexCount,int ReadBackVertices,int BoneCount,int ReadBackBones,float LargestWeightError,int UnweightedVertices,
    IReadOnlyList<string> EmptyBones,float StretchedShare,float HeightMeters,string Summary);

public sealed record DccRigResult(byte[] Glb,IReadOnlyList<DccRigBone> Bones,DccCharacterModel Model,DccRigReport Report);

/// <summary>骨の無いモデルに、人の形の骨 17 本と、頂点ごとの重みを付けて、骨付きの GLB にする。</summary>
public static class DccRigBuilder{
    private const int Influences=4;

    public static DccRigResult Build(string ModelPath,DccRigRecipe Recipe)=>Build(File.ReadAllBytes(ModelPath),Path.GetDirectoryName(Path.GetFullPath(ModelPath))!,Recipe);

    internal static DccRigResult Build(byte[] Source,string Folder,DccRigRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        Recipe.Check();
        var File=DccGlbFile.Parse(Source,Folder);
        var Root=DccCharacterModel.ReadRoot(Source,Folder);
        if(Root.LogicalSkins.Count>0){throw new InvalidDataException("このモデルには、もう骨があります。骨の無いモデルを選んでください。");}
        var Nodes=DccCharacterModel.MeshNodes(Root).ToArray();
        var Turn=Recipe.FacesBack?Matrix4x4.Identity:Matrix4x4.CreateRotationY(MathF.PI);
        var (Low,High)=(new Vector3(float.MaxValue),new Vector3(float.MinValue));
        foreach(var Value in Nodes.SelectMany(Node=>Positions(Node,Node.WorldMatrix*Turn))){(Low,High)=(Vector3.Min(Low,Value),Vector3.Max(High,Value));}
        if(!(High.Y-Low.Y>1e-4f)){throw new InvalidDataException("モデルに、立体の形がありません。");}
        // 足もとを原点に、正面をエンジンの前（GLB の -Z）にそろえる。
        var Scale=Recipe.HeightMeters>0f?Recipe.HeightMeters/(High.Y-Low.Y):1f;
        var Settle=Turn*Matrix4x4.CreateTranslation(-(Low.X+High.X)/2f,-Low.Y,-(Low.Z+High.Z)/2f)*Matrix4x4.CreateScale(Scale);
        Vector3[] All=[..Nodes.SelectMany(Node=>Positions(Node,Node.WorldMatrix*Settle)).Select(GltfAxisConversion.ConvertVector)];
        var Bones=DccAutoRig.FitHumanoid(All,Recipe.HipRatio,Recipe.ShoulderRatio,Recipe.NeckRatio);
        var Height=(High.Y-Low.Y)*Scale;
        float[] Radii=[..Bones.Select(Bone=>Bone.Name switch{"Hips" or "Spine" or "Chest"=>0.08f,"Head"=>0.06f,"Neck"=>0.03f,_=>0.022f}).Select(Ratio=>Ratio*Height)];

        var OldMeshes=File.Array("meshes").DeepClone().AsArray();
        foreach(var Name in new[]{"meshes","nodes","skins","animations","cameras","scenes"}){File.Root.Remove(Name);}
        var Body=new JsonArray();
        var Meshes=new List<JsonObject>();
        foreach(var Node in Nodes){
            var Made=Bake(File,Node,Node.WorldMatrix*Settle,OldMeshes[Node.Mesh.LogicalIndex]!.AsObject(),Bones,Radii,Recipe.Sharpness,Height);
            Meshes.Add(new JsonObject{["name"]=Node.Name??Node.Mesh.Name??"body",["mesh"]=File.Add("meshes",Made),["skin"]=0});
        }
        var Top=File.Add("nodes",new JsonObject{["name"]=Recipe.Name,["children"]=Body});
        foreach(var Node in Meshes){Body.Add((JsonNode)File.Add("nodes",Node));}
        AddSkin(File,Bones,Body);
        File.Array("scenes").Add((JsonNode)new JsonObject{["nodes"]=new JsonArray(Top)});
        File.Root["scene"]=0;
        var Glb=File.ToBytes();
        var Model=DccCharacterModel.Parse(Glb,Folder);
        return new(Glb,Bones,Model,Measure(Glb,Model,All.Length,Bones));
    }

    private static IEnumerable<Vector3> Positions(Node Node,Matrix4x4 Place)=>
        Node.Mesh.Primitives.Where(Usable).SelectMany(static Primitive=>Primitive.GetVertexAccessor("POSITION").AsVector3Array()).Select(Value=>Vector3.Transform(Value,Place));

    private static bool Usable(MeshPrimitive Primitive)=>Primitive.GetVertexAccessor("POSITION")!=null&&Primitive.GetTriangleIndices().Any();

    /// <summary>節の置き方を頂点に入れ、重みを付けた形を作る。材質、絵の座標、差分は引き継ぐ。</summary>
    private static JsonObject Bake(DccGlbFile File,Node Node,Matrix4x4 Place,JsonObject Old,IReadOnlyList<DccRigBone> Bones,float[] Radii,float Sharpness,float Height){
        var Result=Old.DeepClone().AsObject();
        var Made=new JsonArray();
        if(!Matrix4x4.Invert(Place,out var Back)){throw new InvalidDataException("部分「"+Node.Name+"」は、大きさが 0 なので使えません。");}
        var Turned=Matrix4x4.Transpose(Back);
        var Mirrored=Place.GetDeterminant()<0f;
        for(var Index=0;Index<Node.Mesh.Primitives.Count;Index++){
            var Primitive=Node.Mesh.Primitives[Index];
            if(!Usable(Primitive)){continue;}
            var Entry=Result["primitives"]![Index]!.DeepClone().AsObject();
            var Attributes=Entry["attributes"]!.AsObject();
            Vector3[] Points=[..Primitive.GetVertexAccessor("POSITION").AsVector3Array().Select(Value=>Vector3.Transform(Value,Place))];
            Attributes["POSITION"]=File.AddVectors(Points);
            if(Primitive.GetVertexAccessor("NORMAL") is {} Normals){
                Attributes["NORMAL"]=File.AddVectors([..Normals.AsVector3Array().Select(Value=>Unit(Vector3.TransformNormal(Value,Turned)))]);
            }
            if(Primitive.GetVertexAccessor("TANGENT") is {} Tangents){
                Attributes["TANGENT"]=File.AddVectors([..Tangents.AsVector4Array().Select(Value=>new Vector4(Unit(Vector3.TransformNormal(new(Value.X,Value.Y,Value.Z),Place)),Mirrored?-Value.W:Value.W))]);
            }
            foreach(var Extra in Attributes.Select(static Pair=>Pair.Key).Where(static Key=>Key.StartsWith("JOINTS_",StringComparison.Ordinal)||Key.StartsWith("WEIGHTS_",StringComparison.Ordinal)).ToArray()){Attributes.Remove(Extra);}
            var Targets=Entry["targets"] as JsonArray;
            for(var Target=0;Target<Primitive.MorphTargetsCount;Target++){
                var Sources=Primitive.GetMorphTargetAccessors(Target);
                foreach(var (Name,Accessor) in Sources){
                    if(Name is not ("POSITION" or "NORMAL" or "TANGENT")){continue;}
                    var Matrix=Name=="NORMAL"?Turned:Place;
                    Targets![Target]![Name]=File.AddVectors([..Accessor.AsVector3Array().Select(Value=>Vector3.TransformNormal(Value,Matrix))]);
                }
            }
            if(Mirrored){
                Entry["indices"]=File.AddIndices([..Primitive.GetTriangleIndices().SelectMany(static Face=>new[]{Face.A,Face.C,Face.B})]);
                Entry.Remove("mode");
            }
            var Joints=new ushort[Points.Length*Influences];
            var Weights=new Vector4[Points.Length];
            var Scored=DccAutoRig.ComputeWeights(Bones,Array.ConvertAll(Points,GltfAxisConversion.ConvertVector),Influences,null,Sharpness,Radii,ConnectedOnly:true);
            for(var Vertex=0;Vertex<Points.Length;Vertex++){
                var List=Scored[Vertex].Influences;
                for(var Slot=0;Slot<List.Count;Slot++){
                    Joints[Vertex*Influences+Slot]=(ushort)List[Slot].BoneIndex;
                    Weights[Vertex][Slot]=List[Slot].Weight;
                }
            }
            Attributes["JOINTS_0"]=File.AddJoints(Joints);
            Attributes["WEIGHTS_0"]=File.AddVectors(Weights);
            Made.Add((JsonNode)Entry);
        }
        Result["primitives"]=Made;
        return Result;
    }

    private static Vector3 Unit(Vector3 Value)=>Value.LengthSquared()>1e-12f?Vector3.Normalize(Value):Vector3.UnitY;

    /// <summary>骨の節と、スキンを足す。骨は、親から見た場所だけを持つ。</summary>
    internal static int[] AddSkin(DccGlbFile File,IReadOnlyList<DccRigBone> Bones,JsonArray Siblings){
        var First=File.Array("nodes").Count;
        for(var Index=0;Index<Bones.Count;Index++){
            var Bone=Bones[Index];
            var Offset=Bone.Head-(Bone.ParentIndex<0?Vector3.Zero:Bones[Bone.ParentIndex].Head);
            var Node=new JsonObject{["name"]=Bone.Name,["translation"]=DccGlbFile.ToJson(GltfAxisConversion.ConvertVector(Offset))};
            var Children=new JsonArray([..Enumerable.Range(0,Bones.Count).Where(Child=>Bones[Child].ParentIndex==Index).Select(Child=>(JsonNode)(First+Child))]);
            if(Children.Count>0){Node["children"]=Children;}
            File.Add("nodes",Node);
            if(Bone.ParentIndex<0){Siblings.Add((JsonNode)(First+Index));}
        }
        int[] Joints=[..Enumerable.Range(First,Bones.Count)];
        File.Add("skins",new JsonObject{
            ["name"]="Humanoid",["skeleton"]=First,["joints"]=new JsonArray([..Joints.Select(static Joint=>(JsonNode)Joint)]),
            ["inverseBindMatrices"]=File.AddMatrices([..Bones.Select(static Bone=>Matrix4x4.CreateTranslation(-GltfAxisConversion.ConvertVector(Bone.Head)))])
        });
        return Joints;
    }

    /// <summary>書いた物を、エンジンの読み手と道具の読み手で読み直し、全部の頂点を測る。</summary>
    private static DccRigReport Measure(byte[] Glb,DccCharacterModel Model,int Written,IReadOnlyList<DccRigBone> Bones){
        using var Stream=new MemoryStream(Glb);
        var Imported=GltfImporter.ImportGlbScene(Stream);
        var Skin=Imported.Scene?.Skins.Count==1?Imported.Scene.Skins[0]:null;
        var ReadBack=Imported.Scene?.Meshes.Where(static Mesh=>Mesh.Influences!=null).Sum(static Mesh=>Mesh.Positions.Count)??0;
        var LargestError=0f;
        var Unweighted=0;
        var Held=new int[Bones.Count];
        foreach(var Part in Model.Parts){
            for(var Vertex=0;Vertex<Part.Positions.Length;Vertex++){
                var Sum=0f;
                var Strongest=Vertex*Influences;
                for(var Slot=Vertex*Influences;Slot<(Vertex+1)*Influences;Slot++){
                    Sum+=Part.Weights[Slot];
                    if(Part.Weights[Slot]>Part.Weights[Strongest]){Strongest=Slot;}
                }
                if(Sum<=0f){
                    Unweighted++;
                    continue;
                }
                LargestError=Math.Max(LargestError,MathF.Abs(Sum-1f));
                Held[Part.Joints[Strongest]]++;
            }
        }
        string[] Empty=[..Enumerable.Range(0,Bones.Count).Where(Bone=>Held[Model.Skeleton!.IndexOf(Bones[Bone].Name)]==0).Select(Bone=>Bones[Bone].Name)];
        var Stretched=Stretch(Model);
        // 法線の無い形は、読み手が三角形ごとに頂点を分けるので、読み直した数は書いた数より多くなることがある。
        var Passed=Skin!=null&&Skin.JointNames.Count==Bones.Count&&ReadBack>=Written&&Unweighted==0&&LargestError<1e-3f&&Empty.Length==0&&Stretched<0.03f;
        var Notes=new List<string>();
        if(Skin==null){Notes.Add("エンジンで骨組みを読めません");}
        if(ReadBack<Written){Notes.Add($"読み直した頂点が {Written-ReadBack} 個足りません");}
        if(Unweighted>0){Notes.Add($"骨の付かない頂点が {Unweighted} 個あります");}
        if(Empty.Length>0){Notes.Add("頂点の付かない骨: "+string.Join("、",Empty));}
        if(Stretched>=0.03f){Notes.Add("曲げると伸びすぎる所があります。骨の高さか正面の向きを直してください");}
        if(Model.Height is <0.3f or >5f){Notes.Add($"身長が {Model.Height:0.##} m です。身長を決めると、大きさを直せます");}
        var Summary=(Passed?"検証 OK":"要確認")+$" · 頂点 {Written} / 骨 {Bones.Count} 本 / 重みの合計の誤差 {LargestError:0.00000} / 曲げて伸びた三角形 {Stretched*100f:0.0}%"
            +(Notes.Count>0?" · "+string.Join("。",Notes):"");
        return new(Passed,Written,ReadBack,Bones.Count,Skin?.JointNames.Count??0,LargestError,Unweighted,Empty,Stretched,Model.Height,Summary);
    }

    /// <summary>肘・膝・肩・腿を 40 度ずつ曲げ、辺が身長の 4% より長く、もとの 2.5 倍を超えて伸びた三角形を数える。</summary>
    private static float Stretch(DccCharacterModel Model){
        var Skeleton=Model.Skeleton!;
        var Rotations=(Quaternion[])Skeleton.Rotations.Clone();
        foreach(var (Name,Degrees) in new[]{("LeftUpperLeg",-40f),("RightUpperLeg",40f),("LeftLowerLeg",40f),("RightLowerLeg",40f),("LeftUpperArm",-40f),("RightUpperArm",40f),("LeftLowerArm",-40f),("RightLowerArm",-40f)}){
            var Joint=Skeleton.IndexOf(Name);
            Rotations[Joint]*=Quaternion.CreateFromAxisAngle(Vector3.UnitX,Degrees*MathF.PI/180f);
        }
        var Palette=Skeleton.Palette(Skeleton.ToModel(Skeleton.Translations,Rotations));
        var (Count,Bad)=(0,0);
        foreach(var Part in Model.Parts){
            var Moved=new Vector3[Part.Positions.Length];
            for(var Vertex=0;Vertex<Moved.Length;Vertex++){Moved[Vertex]=DccCharacterModel.Skinned(Part,Vertex,Part.Positions[Vertex],Palette);}
            for(var Corner=0;Corner<Part.Indices.Length;Corner+=3){
                Count++;
                for(var Side=0;Side<3;Side++){
                    var (A,B)=(Part.Indices[Corner+Side],Part.Indices[Corner+(Side+1)%3]);
                    var Now=Vector3.Distance(Moved[A],Moved[B]);
                    if(Now>Model.Height*0.04f&&Now>Vector3.Distance(Part.Positions[A],Part.Positions[B])*2.5f){
                        Bad++;
                        break;
                    }
                }
            }
        }
        return Bad/(float)Math.Max(1,Count);
    }
}
