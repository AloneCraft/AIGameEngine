using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Import.Gltf;
using SharpGLTF.Schema2;
using static AIGameEngine.Contracts.UiText;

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
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.Name)){throw new InvalidDataException(T("骨付けの設定に名前がありません。","The rigging settings have no name.","La configuración de huesos no tiene nombre.","骨骼绑定设置没有名称。","뼈 붙이기 설정에 이름이 없습니다."));}
        Recipe.Check();
        return Recipe;
    }

    internal void Check(){
        this.SourceModel??="";
        if(!(this.HipRatio is >=0.3f and <=0.7f)||!(this.ShoulderRatio is >=0.55f and <=0.95f)||!(this.NeckRatio>=this.ShoulderRatio)||this.NeckRatio>0.97f||!(this.Sharpness is >=1f and <=6f)||!(this.HeightMeters is >=0f and <=50f)){
            throw new InvalidDataException(T("骨付けの設定の値が、使える範囲の外です。","A rigging setting value is out of range.","Un valor de la configuración de huesos está fuera de rango.","骨骼绑定设置的值超出可用范围。","뼈 붙이기 설정 값이 사용할 수 있는 범위를 벗어났습니다."));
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
        if(Root.LogicalSkins.Count>0){throw new InvalidDataException(T("このモデルには、もう骨があります。骨の無いモデルを選んでください。","This model already has bones. Choose a model without bones.","Este modelo ya tiene huesos. Elige uno sin huesos.","此模型已有骨骼。请选择没有骨骼的模型。","이 모델에는 이미 뼈가 있습니다. 뼈가 없는 모델을 선택하세요."));}
        var Nodes=DccCharacterModel.MeshNodes(Root).ToArray();
        var Turn=Recipe.FacesBack?Matrix4x4.Identity:Matrix4x4.CreateRotationY(MathF.PI);
        var (Low,High)=(new Vector3(float.MaxValue),new Vector3(float.MinValue));
        foreach(var Value in Nodes.SelectMany(Node=>Positions(Node,Node.WorldMatrix*Turn))){(Low,High)=(Vector3.Min(Low,Value),Vector3.Max(High,Value));}
        if(!(High.Y-Low.Y>1e-4f)){throw new InvalidDataException(T("モデルに、立体の形がありません。","The model has no three-dimensional shape.","El modelo no tiene forma tridimensional.","模型中没有立体形状。","모델에 입체 형태가 없습니다."));}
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
        if(!Matrix4x4.Invert(Place,out var Back)){throw new InvalidDataException(T("部分「","Part “","La parte “","部分“","부분 '")+Node.Name+T("」は、大きさが 0 なので使えません。","” has size 0 and cannot be used.","” tiene tamaño 0 y no se puede usar.","”大小为 0，无法使用。","'은(는) 크기가 0이라 사용할 수 없습니다."));}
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
        if(Skin==null){Notes.Add(T("エンジンで骨組みを読めません","The engine cannot read the skeleton","El motor no puede leer el esqueleto","引擎无法读取骨架","엔진에서 뼈대를 읽을 수 없습니다"));}
        if(ReadBack<Written){Notes.Add(T($"読み直した頂点が {Written-ReadBack} 個足りません",$"{Written-ReadBack} vertices are missing after rereading",$"Faltan {Written-ReadBack} vértices al volver a leer",$"重新读取后缺少 {Written-ReadBack} 个顶点",$"다시 읽은 정점이 {Written-ReadBack}개 부족합니다"));}
        if(Unweighted>0){Notes.Add(T($"骨の付かない頂点が {Unweighted} 個あります",$"There are {Unweighted} vertices with no bone",$"Hay {Unweighted} vértices sin hueso",$"有 {Unweighted} 个顶点未绑定骨骼",$"뼈가 붙지 않은 정점이 {Unweighted}개 있습니다"));}
        if(Empty.Length>0){Notes.Add(T("頂点の付かない骨: ","Bones with no vertices: ","Huesos sin vértices: ","没有顶点的骨骼: ","정점이 없는 뼈: ")+string.Join(T("、",", ",", ","、",", "),Empty));}
        if(Stretched>=0.03f){Notes.Add(T("曲げると伸びすぎる所があります。骨の高さか正面の向きを直してください","Some areas stretch too much when bent. Adjust bone heights or the front direction","Algunas zonas se estiran demasiado al doblar. Corrige la altura de los huesos o la dirección frontal","弯曲时有些部位拉伸过度。请调整骨骼高度或正面朝向","구부리면 지나치게 늘어나는 곳이 있습니다. 뼈 높이나 정면 방향을 고치세요"));}
        if(Model.Height is <0.3f or >5f){Notes.Add(T($"身長が {Model.Height:0.##} m です。身長を決めると、大きさを直せます",$"Height is {Model.Height:0.##} m. Set a height to fix the size",$"La altura es {Model.Height:0.##} m. Fija una altura para corregir el tamaño",$"身高为 {Model.Height:0.##} m。设定身高即可修正大小",$"키가 {Model.Height:0.##} m입니다. 키를 정하면 크기를 고칠 수 있습니다"));}
        var Verdict=T("要確認","Check needed","Revisar","需确认","확인 필요");
        if(Passed){Verdict=T("検証 OK","Check OK","Verificación correcta","验证 OK","검증 OK");}
        var Summary=Verdict+T($" · 頂点 {Written} / 骨 {Bones.Count} 本 / 重みの合計の誤差 {LargestError:0.00000} / 曲げて伸びた三角形 {Stretched*100f:0.0}%",$" · vertices {Written} / bones {Bones.Count} / weight sum error {LargestError:0.00000} / triangles stretched when bent {Stretched*100f:0.0}%",$" · vértices {Written} / huesos {Bones.Count} / error en la suma de pesos {LargestError:0.00000} / triángulos estirados al doblar {Stretched*100f:0.0}%",$" · 顶点 {Written} / 骨骼 {Bones.Count} 根 / 权重总和误差 {LargestError:0.00000} / 弯曲时拉伸的三角形 {Stretched*100f:0.0}%",$" · 정점 {Written} / 뼈 {Bones.Count}개 / 가중치 합계 오차 {LargestError:0.00000} / 구부려 늘어난 삼각형 {Stretched*100f:0.0}%")
            +(Notes.Count>0?" · "+string.Join(T("。",". ",". ","。",". "),Notes):"");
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
