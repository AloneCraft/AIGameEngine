using System.Numerics;
using AIGameEngine.Import.Gltf;
using SharpGLTF.Schema2;
using SharpGLTF.Validation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>キャラクターの形の差分（表情など）1 つ。</summary>
public sealed record DccCharacterMorph(string Name,Vector3[] Offsets);

/// <summary>キャラクターの、材質が 1 つの部分。座標はエンジンの向き（右・上・前）。</summary>
public sealed class DccCharacterPart{
    public required string Material{get;init;}
    /// <summary>リニアの色。</summary>
    public required Vector4 Color{get;init;}
    public required Vector3[] Positions{get;init;}
    public required Vector3[] Normals{get;init;}
    public Vector2[]? Uvs{get;init;}
    public required int[] Indices{get;init;}
    /// <summary>頂点ごとに 4 つの骨の番号と重み。骨が無ければ空。</summary>
    public int[] Joints{get;init;}=[];
    public float[] Weights{get;init;}=[];
    public IReadOnlyList<DccCharacterMorph> Morphs{get;init;}=[];
    /// <summary>色の絵（PNG か JPEG）。</summary>
    public byte[]? Image{get;init;}
}

/// <summary>骨組み。値は、親から見た休みの姿勢。</summary>
public sealed class DccCharacterSkeleton{
    public required string[] Names{get;init;}
    public required int[] Parents{get;init;}
    public required Vector3[] Translations{get;init;}
    public required Quaternion[] Rotations{get;init;}
    public required Vector3[] Scales{get;init;}
    public required Matrix4x4[] InverseBind{get;init;}
    /// <summary>根の骨の外側の置き方。</summary>
    public Matrix4x4 Outside{get;init;}=Matrix4x4.Identity;

    public int IndexOf(string Name)=>Array.IndexOf(this.Names,Name);

    /// <summary>親から見た姿勢を、体から見た行列へ直す。親は必ず子より前に並ぶ。</summary>
    public Matrix4x4[] ToModel(Vector3[] Translations,Quaternion[] Rotations){
        var Result=new Matrix4x4[this.Names.Length];
        for(var Joint=0;Joint<Result.Length;Joint++){
            var Local=Matrix4x4.CreateScale(this.Scales[Joint])*Matrix4x4.CreateFromQuaternion(Rotations[Joint])*Matrix4x4.CreateTranslation(Translations[Joint]);
            Result[Joint]=Local*(this.Parents[Joint]<0?this.Outside:Result[this.Parents[Joint]]);
        }
        return Result;
    }

    public Matrix4x4[] RestModel()=>this.ToModel(this.Translations,this.Rotations);

    /// <summary>頂点へ掛ける行列。休みの姿勢では、形が動かない。</summary>
    public Matrix4x4[] Palette(Matrix4x4[] Model){
        var Result=new Matrix4x4[Model.Length];
        for(var Joint=0;Joint<Result.Length;Joint++){Result[Joint]=this.InverseBind[Joint]*Model[Joint];}
        return Result;
    }
}

/// <summary>道具が読んだキャラクターの GLB。見本の絵、骨付け、検査が同じ物を使う。</summary>
public sealed class DccCharacterModel{
    public required IReadOnlyList<DccCharacterPart> Parts{get;init;}
    public DccCharacterSkeleton? Skeleton{get;init;}
    public Vector3 Minimum{get;private init;}
    public Vector3 Maximum{get;private init;}
    public int VertexCount=>this.Parts.Sum(static Part=>Part.Positions.Length);
    public int TriangleCount=>this.Parts.Sum(static Part=>Part.Indices.Length/3);
    public float Height=>this.Maximum.Y-this.Minimum.Y;
    public IReadOnlyList<string> MorphNames=>[..this.Parts.SelectMany(static Part=>Part.Morphs).Select(static Morph=>Morph.Name).Distinct()];
    public IReadOnlyList<string> Materials=>[..this.Parts.Select(static Part=>Part.Material).Distinct()];

    public static DccCharacterModel Load(string FilePath)=>Parse(File.ReadAllBytes(FilePath),Path.GetDirectoryName(Path.GetFullPath(FilePath))!);

    internal static ModelRoot ReadRoot(byte[] Bytes,string Folder){
        try{
            var Context=ReadContext.Create(Name=>new(Name=="model.glb"?BuiltInGltfImporter.SanitizeGlbIfNeeded(Bytes):File.ReadAllBytes(Path.Combine(Folder,Uri.UnescapeDataString(Name)))));
            Context.Validation=ValidationMode.Skip;
            return Context.ReadSchema2("model.glb");
        }catch(Exception Failure)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Failure)){
            throw new InvalidDataException(T("モデルを読めません: ","Cannot read the model: ","No se puede leer el modelo: ","无法读取模型：","모델을 읽을 수 없습니다: ")+Failure.Message,Failure);
        }
    }

    /// <summary>形のある節を、場面の中の置き方と一緒に並べる。</summary>
    internal static IEnumerable<Node> MeshNodes(ModelRoot Root){
        var Scene=Root.DefaultScene??throw new InvalidDataException(T("モデルに、表示する場面がありません。","The model has no scene to display.","El modelo no tiene ninguna escena que mostrar.","模型中没有要显示的场景。","모델에 표시할 장면이 없습니다."));
        return Node.Flatten(Scene).Where(static Node=>Node.Mesh!=null);
    }

    internal static DccCharacterModel Parse(byte[] Bytes,string Folder){
        var Root=ReadRoot(Bytes,Folder);
        var Nodes=MeshNodes(Root).ToArray();
        var Skins=Nodes.Select(static Node=>Node.Skin).Where(static Skin=>Skin!=null).Distinct().ToArray();
        if(Skins.Length>1){throw new InvalidDataException(T("骨組みが 2 つ以上あります。1 体だけの GLB を選んでください。","There are two or more skeletons. Choose a GLB with a single figure.","Hay dos o más esqueletos. Elige un GLB con una sola figura.","骨架有两个以上。请选择只含一个角色的 GLB。","뼈대가 2개 이상입니다. 한 몸만 있는 GLB를 선택하세요."));}
        var (Skeleton,Places)=Skins.Length==1?ReadSkeleton(Skins[0]!):(null,[]);
        var Parts=new List<DccCharacterPart>();
        foreach(var Node in Nodes){
            // 骨付きの形は、節の置き方ではなく骨で場所が決まる。
            var Place=Node.Skin==null?GltfAxisConversion.ConvertMatrix(Node.WorldMatrix):Matrix4x4.Identity;
            Matrix4x4.Invert(Place,out var Back);
            var Turned=Matrix4x4.Transpose(Back);
            foreach(var Primitive in Node.Mesh.Primitives){
                if(Primitive.GetVertexAccessor("POSITION") is not {} Accessor){continue;}
                var Indices=Primitive.GetTriangleIndices().SelectMany(static Face=>new[]{Face.A,Face.C,Face.B}).ToArray();
                if(Indices.Length==0){continue;}
                if(Place.GetDeterminant()<0f){
                    for(var Corner=0;Corner<Indices.Length;Corner+=3){(Indices[Corner+1],Indices[Corner+2])=(Indices[Corner+2],Indices[Corner+1]);}
                }
                Vector3[] Positions=[..Accessor.AsVector3Array().Select(Value=>Vector3.Transform(GltfAxisConversion.ConvertVector(Value),Place))];
                var Normals=Primitive.GetVertexAccessor("NORMAL")?.AsVector3Array().Select(Value=>Unit(Vector3.TransformNormal(GltfAxisConversion.ConvertVector(Value),Turned))).ToArray();
                var Base=Primitive.Material?.FindChannel("BaseColor");
                var (Joints,Weights)=Node.Skin==null?([],[]):ReadWeights(Primitive,Positions.Length,Places);
                Parts.Add(new(){
                    Material=Primitive.Material?.Name??"材質なし",Color=Base?.Color??Vector4.One,Positions=Positions,
                    Normals=Normals??Smooth(Positions,Indices),Uvs=Primitive.GetVertexAccessor("TEXCOORD_0")?.AsVector2Array().ToArray(),Indices=Indices,
                    Joints=Joints,Weights=Weights,Morphs=ReadMorphs(Node.Mesh,Primitive,Place),Image=Base?.Texture?.PrimaryImage?.Content.Content.ToArray()
                });
            }
        }
        if(Parts.Count==0){throw new InvalidDataException(T("モデルに、三角形の形がありません。","The model has no triangle geometry.","El modelo no tiene geometría de triángulos.","模型中没有三角形形状。","모델에 삼각형 형태가 없습니다."));}
        var Shown=Parts.SelectMany(static Part=>Part.Positions);
        if(Skeleton!=null){
            var Palette=Skeleton.Palette(Skeleton.RestModel());
            Shown=Parts.SelectMany(Part=>Part.Positions.Select((Value,Vertex)=>Skinned(Part,Vertex,Value,Palette)));
        }
        var (Low,High)=(new Vector3(float.MaxValue),new Vector3(float.MinValue));
        foreach(var Value in Shown){(Low,High)=(Vector3.Min(Low,Value),Vector3.Max(High,Value));}
        return new(){Parts=Parts,Skeleton=Skeleton,Minimum=Low,Maximum=High};
    }

    internal static Vector3 Skinned(DccCharacterPart Part,int Vertex,Vector3 Value,Matrix4x4[] Palette){
        if(Part.Weights.Length==0){return Value;}
        var Result=Vector3.Zero;
        for(var Slot=Vertex*4;Slot<Vertex*4+4;Slot++){
            if(Part.Weights[Slot]>0f){Result+=Vector3.Transform(Value,Palette[Part.Joints[Slot]])*Part.Weights[Slot];}
        }
        return Result;
    }

    private static Vector3 Unit(Vector3 Value)=>Value.LengthSquared()>1e-12f?Vector3.Normalize(Value):Vector3.UnitY;

    internal static Vector3[] Smooth(Vector3[] Positions,int[] Indices){
        var Result=new Vector3[Positions.Length];
        for(var Corner=0;Corner<Indices.Length;Corner+=3){
            var (A,B,C)=(Indices[Corner],Indices[Corner+1],Indices[Corner+2]);
            var Face=Vector3.Cross(Positions[B]-Positions[A],Positions[C]-Positions[A]);
            Result[A]+=Face;
            Result[B]+=Face;
            Result[C]+=Face;
        }
        return Array.ConvertAll(Result,Unit);
    }

    private static List<DccCharacterMorph> ReadMorphs(Mesh Mesh,MeshPrimitive Primitive,Matrix4x4 Place){
        var Names=Mesh.Extras?["targetNames"] as System.Text.Json.Nodes.JsonArray;
        var Result=new List<DccCharacterMorph>();
        for(var Index=0;Index<Primitive.MorphTargetsCount;Index++){
            if(!Primitive.GetMorphTargetAccessors(Index).TryGetValue("POSITION",out var Accessor)){continue;}
            var Name=Index<(Names?.Count??0)?Names![Index]?.ToString():null;
            Result.Add(new(Name??$"morph[{Index}]",[..Accessor.AsVector3Array().Select(Value=>Vector3.TransformNormal(GltfAxisConversion.ConvertVector(Value),Place))]));
        }
        return Result;
    }

    private static (int[] Joints,float[] Weights) ReadWeights(MeshPrimitive Primitive,int Count,int[] Places){
        var Joints=Primitive.GetVertexAccessor("JOINTS_0")?.AsVector4Array();
        var Weights=Primitive.GetVertexAccessor("WEIGHTS_0")?.AsVector4Array();
        if(Joints==null||Weights==null){throw new InvalidDataException(T("骨付きの形に、骨の重みがありません。","The skinned shape has no bone weights.","La forma con huesos no tiene pesos de huesos.","带骨骼的形状没有骨骼权重。","뼈가 있는 형태에 뼈 가중치가 없습니다."));}
        var Result=(Joints:new int[Count*4],Weights:new float[Count*4]);
        for(var Vertex=0;Vertex<Count;Vertex++){
            for(var Slot=0;Slot<4;Slot++){
                Result.Joints[Vertex*4+Slot]=Places[(int)Joints[Vertex][Slot]];
                Result.Weights[Vertex*4+Slot]=Weights[Vertex][Slot];
            }
        }
        return Result;
    }

    private static (DccCharacterSkeleton Skeleton,int[] Places) ReadSkeleton(Skin Skin){
        var Joints=Skin.Joints;
        var Numbers=Joints.Select(static (Joint,Index)=>(Joint,Index)).ToDictionary(static Pair=>Pair.Joint,static Pair=>Pair.Index);
        static int Depth(Node Node)=>Node.VisualParent is {} Parent?Depth(Parent)+1:0;
        // 親が先になるよう並べ直す。
        int[] Order=[..Enumerable.Range(0,Joints.Count).OrderBy(Index=>Depth(Joints[Index]))];
        var Places=new int[Order.Length];
        for(var Place=0;Place<Order.Length;Place++){Places[Order[Place]]=Place;}
        var Result=new DccCharacterSkeleton{
            Names=new string[Order.Length],Parents=new int[Order.Length],Translations=new Vector3[Order.Length],Rotations=new Quaternion[Order.Length],
            Scales=new Vector3[Order.Length],InverseBind=new Matrix4x4[Order.Length],
            Outside=Joints[Order[0]].VisualParent is {} Owner?GltfAxisConversion.ConvertMatrix(Owner.WorldMatrix):Matrix4x4.Identity
        };
        for(var Place=0;Place<Order.Length;Place++){
            var Joint=Joints[Order[Place]];
            Result.Names[Place]=Joint.Name??$"joint{Order[Place]}";
            Result.Parents[Place]=Joint.VisualParent is {} Parent&&Numbers.TryGetValue(Parent,out var Number)?Places[Number]:-1;
            if(!Matrix4x4.Decompose(Joint.LocalMatrix,out var Scale,out var Rotation,out var Translation)){throw new InvalidDataException(T("骨「","Cannot read the placement of bone “","No se puede leer la colocación del hueso “","无法读取骨骼“","뼈 '")+Joint.Name+T("」の置き方を読めません。","”.","”.","”的放置方式。","'의 배치를 읽을 수 없습니다."));}
            Result.Translations[Place]=GltfAxisConversion.ConvertVector(Translation);
            Result.Rotations[Place]=GltfAxisConversion.ConvertRotation(Rotation);
            Result.Scales[Place]=Scale;
            Result.InverseBind[Place]=GltfAxisConversion.ConvertMatrix(Skin.InverseBindMatrices[Order[Place]]);
        }
        return (Result,Places);
    }
}
