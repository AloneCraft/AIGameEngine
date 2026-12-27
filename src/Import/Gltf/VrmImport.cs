using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Cooking;
using CSharpGameEngine.Import.Models;
using CSharpGameEngine.Interchange;
namespace CSharpGameEngine.Import.Gltf;
/// <summary>
/// VRM 0.x と 1.0 が glTF の外に持つ内容を、エンジンの取り込みの形にする。拡張子ではなく、JSON の中の拡張で見分ける。
/// 向き（1.0 は 180 度回して、ほかの版と同じ前向きにする）、表情（名前つきの形の差分にまとめる）、人型の骨、利用条件、トゥーンの陰影を読む。
/// </summary>
/// <param name="NodeOfSource">glTF のノード番号から、文書のノード番号。</param>
/// <param name="MeshesOfNode">glTF のノード番号から、そのノードの形を文書の形の番号（部分ごと）にしたもの。</param>
/// <param name="MeshesOfSource">glTF のメッシュ番号から、文書の形の番号。</param>
internal sealed class VrmImport(JsonElement Json,Func<int,int>NodeOfSource,Func<int,int[]>MeshesOfNode,Func<int,int[]>MeshesOfSource,Action<string,string>Warn) {
    /// <summary>VRM 0.x の表情の名前を、1.0 の名前にする。ゲームのコードが、版を気にせず同じ名前で指定できる。</summary>
    private static readonly Dictionary<string,string>Presets=new(StringComparer.OrdinalIgnoreCase){
        ["a"]="aa",["i"]="ih",["u"]="ou",["e"]="ee",["o"]="oh",["blink"]="blink",["blink_l"]="blinkLeft",["blink_r"]="blinkRight",
        ["joy"]="happy",["angry"]="angry",["sorrow"]="sad",["fun"]="relaxed",["neutral"]="neutral",
        ["lookup"]="lookUp",["lookdown"]="lookDown",["lookleft"]="lookLeft",["lookright"]="lookRight",
    };
    /// <summary>1 つの形が持てる、形の差分の数の上限。</summary>
    private const int MaximumMorphs=256;
    /// <summary>glTF の JSON の部分。GLB ではその塊、テキストの glTF では全体。</summary>
    internal static JsonDocument?ReadJson(ReadOnlySpan<byte>Bytes){
        if(Bytes.Length>=20&&Bytes[..4].SequenceEqual("glTF"u8)){
            var Length=(int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(Bytes[12..]);
            if(Length<0||Length>Bytes.Length-20){ return null; }
            Bytes=Bytes.Slice(20,Length);
        }
        return JsonDocument.Parse(Bytes.ToArray());
    }
    /// <summary>VRM なら、内容を足した文書。VRM でなければ、そのまま。</summary>
    internal InterchangeDocument Apply(InterchangeDocument Document){
        if(!Json.TryGetProperty("extensions",out var Extensions)){ return Document; }
        var Modern=Extensions.TryGetProperty("VRMC_vrm",out var Vrm);
        if(!Modern&&!Extensions.TryGetProperty("VRM",out Vrm)){ return Document; }
        Document=Document with { Provenance=Document.Provenance with { License=License(Vrm,Modern) },Materials=Toon(Document.Materials,Vrm,Modern) };
        Document=Expressions(Document,Vrm,Modern);
        // 1.0 は glTF の +Z、0.x は -Z を向く。エンジンの前は、座標系を直した後の -Z の側なので、1.0 だけ回す。
        if(Modern){ Document=TurnAround(Document); }
        return Humanoid(Document,Vrm,Modern);
    }
    private static InterchangeLicense License(JsonElement Vrm,bool Modern){
        if(!Vrm.TryGetProperty("meta",out var Meta)){ return new("VRM",false,string.Empty,string.Empty,["ModificationProhibited"]); }
        List<string>Restrictions=[];
        if(Modern){
            var Authors=Meta.TryGetProperty("authors",out var Array)?string.Join(", ",Array.EnumerateArray().Select(static Value=>Value.GetString())):string.Empty;
            // 何も書いていなければ、改変は禁止（VRM 1.0 の既定）。
            if(Text(Meta,"modification") is not("allowModification" or "allowModificationRedistribution")){ Restrictions.Add("ModificationProhibited"); }
            if(!(Meta.TryGetProperty("allowRedistribution",out var Redistribution)&&Redistribution.ValueKind==JsonValueKind.True)){ Restrictions.Add("RedistributionProhibited"); }
            if(Text(Meta,"commercialUsage") is not("personalProfit" or "corporation")){ Restrictions.Add("NonCommercial"); }
            var Required=Text(Meta,"creditNotation")!="unnecessary";
            return new("VRM-1.0",false,Required?Authors:string.Empty,Text(Meta,"licenseUrl"),[..Restrictions]);
        }
        var Name=Text(Meta,"licenseName");
        if(Name.Contains("ND",StringComparison.OrdinalIgnoreCase)){ Restrictions.Add("ModificationProhibited"); }
        if(Name=="Redistribution_Prohibited"){ Restrictions.Add("RedistributionProhibited"); }
        if(Text(Meta,"commercialUssageName")!="Allow"){ Restrictions.Add("NonCommercial"); }
        return new(Name.Length==0?"VRM-0":"VRM-0:"+Name,false,Text(Meta,"author"),Text(Meta,"otherLicenseUrl"),[..Restrictions]);
    }
    private ImmutableArray<InterchangeMaterial>Toon(ImmutableArray<InterchangeMaterial>Materials,JsonElement Vrm,bool Modern){
        var Result=Materials.ToArray();
        var Sources=Json.TryGetProperty("materials",out var Array)?Array.EnumerateArray().ToArray():[];
        var Legacy=!Modern&&Vrm.TryGetProperty("materialProperties",out var Properties)?Properties.EnumerateArray().ToArray():[];
        for(var Index=0;Index<Result.Length;Index++){
            InterchangeBlock?Block=null;
            if(Modern&&Index<Sources.Length&&Sources[Index].TryGetProperty("extensions",out var Own)&&Own.TryGetProperty("VRMC_materials_mtoon",out var Mtoon)){
                Block=ModelToonBlock.FromMtoon(Mtoon,Result[Index].BaseColorFactor);
            } else if(Index<Legacy.Length&&Text(Legacy[Index],"shader")=="VRM/MToon"){
                Block=ModelToonBlock.FromLegacyMtoon(Legacy[Index]);
            }
            // MToon は金属でも光沢でもない。glTF の代わりの材質の値（金属度 1 など）は使わない。
            if(Block is not null){ Result[Index]=Result[Index] with { MetallicFactor=0f,RoughnessFactor=1f,Blocks=Result[Index].Blocks.Add(Block) }; }
        }
        return [..Result];
    }
    /// <summary>表情 1 つを、同じ名前の形の差分 1 つにまとめる。部品 <c>MorphWeight</c> が名前でそのまま動かせる。</summary>
    private InterchangeDocument Expressions(InterchangeDocument Document,JsonElement Vrm,bool Modern){
        List<(string Name,List<(int[]Meshes,int Target,float Weight)>Binds)>Found=[];
        void Add(string Name,JsonElement Expression){
            List<(int[],int,float)>Binds=[];
            if(Expression.TryGetProperty(Modern?"morphTargetBinds":"binds",out var Array)){
                foreach(var Bind in Array.EnumerateArray()){
                    var Meshes=Modern?MeshesOfNode(Bind.GetProperty("node").GetInt32()):MeshesOfSource(Bind.GetProperty("mesh").GetInt32());
                    var Weight=Bind.GetProperty("weight").GetSingle()*(Modern?1f:0.01f);
                    Binds.Add((Meshes,Bind.GetProperty("index").GetInt32(),Weight));
                }
            }
            if(Binds.Count>0&&!Found.Any(Value=>Value.Name==Name)){ Found.Add((Name,Binds)); }
        }
        if(Modern){
            if(Vrm.TryGetProperty("expressions",out var All)){
                foreach(var Group in (ReadOnlySpan<string>)["preset","custom"]){
                    if(All.TryGetProperty(Group,out var Values)){
                        foreach(var Expression in Values.EnumerateObject()){ Add(Expression.Name,Expression.Value); }
                    }
                }
            }
        } else if(Vrm.TryGetProperty("blendShapeMaster",out var Master)&&Master.TryGetProperty("blendShapeGroups",out var Groups)){
            foreach(var Group in Groups.EnumerateArray()){
                var Preset=Text(Group,"presetName");
                var Name=Presets.TryGetValue(Preset,out var Modernised)?Modernised:Text(Group,"name");
                if(Name.Length>0){ Add(Name,Group); }
            }
        }
        if(Found.Count==0){ return Document; }
        var Meshes=Document.Meshes.ToBuilder();
        foreach(var MeshIndex in Found.SelectMany(static Value=>Value.Binds).SelectMany(static Bind=>Bind.Meshes).Distinct().Order().ToArray()){
            var Mesh=Meshes[MeshIndex];
            var Added=new List<InterchangeMorphTarget>();
            foreach(var (Name,Binds) in Found){
                var Parts=Binds.Where(Bind=>Bind.Meshes.Contains(MeshIndex)&&Bind.Target>=0&&Bind.Target<Mesh.MorphTargets.Length).Select(Bind=>(Mesh.MorphTargets[Bind.Target],Bind.Weight)).ToArray();
                if(Parts.Length>0){ Added.Add(Combine(Name,Parts,Mesh.Vertices.Count)); }
            }
            // 同じ名前の元の差分は、名前を変えて残す。表情の名前は、表情を指す。
            var Own=Mesh.MorphTargets.Select(Morph=>Added.Any(Value=>Value.Name==Morph.Name)?Morph with { Name=Morph.Name+"~shape" }:Morph).ToList();
            var Room=MaximumMorphs-Own.Count;
            if(Added.Count>Room){
                Warn("IMP145",$"Mesh '{Mesh.Name}' has room for only {Math.Max(0,Room)} of its {Added.Count} expressions.");
                Added.RemoveRange(Math.Max(0,Room),Added.Count-Math.Max(0,Room));
            }
            Meshes[MeshIndex]=Mesh with { MorphTargets=[..Own,..Added] };
        }
        return Document with { Meshes=Meshes.ToImmutable() };
    }
    private static InterchangeMorphTarget Combine(string Name,(InterchangeMorphTarget Morph,float Weight)[]Parts,int VertexCount){
        var Positions=new SortedDictionary<int,(Vector3 Position,Vector3 Normal)>();
        var WithNormals=Parts.Any(static Part=>Part.Morph.NormalDeltas.Length>0);
        foreach(var (Morph,Weight) in Parts){
            for(var Index=0;Index<Morph.PositionDeltas.Length;Index++){
                var Vertex=Morph.SparseVertices.Length==0?Index:Morph.SparseVertices[Index];
                if(Vertex<0||Vertex>=VertexCount){ continue; }
                Positions.TryGetValue(Vertex,out var Sum);
                Sum.Position+=Morph.PositionDeltas[Index]*Weight;
                if(Morph.NormalDeltas.Length>0){ Sum.Normal+=Morph.NormalDeltas[Index]*Weight; }
                Positions[Vertex]=Sum;
            }
        }
        // 空の並びは「全部の頂点」の意味になるので、何も動かさない表情は、動かない頂点を 1 つだけ持つ。
        if(Positions.Count==0){ Positions.Add(0,default); }
        return new(Name,[..Positions.Keys],[..Positions.Values.Select(static Value=>Value.Position)],WithNormals?[..Positions.Values.Select(static Value=>Value.Normal)]:[],[],0f,[]);
    }
    /// <summary>全体を、上向きの軸の周りに 180 度回す。関節の逆行列も合わせるので、骨との結び付きは変わらない。</summary>
    private static InterchangeDocument TurnAround(InterchangeDocument Document){
        var Turn=new Quaternion(0f,1f,0f,0f);
        static Vector3 Point(Vector3 Value)=>new(-Value.X,Value.Y,-Value.Z);
        var Matrix=Matrix4x4.CreateScale(-1f,1f,-1f);
        var Skinned=Document.Nodes.Where(static Node=>Node.SkinIndex>=0&&Node.MeshIndex>=0).Select(static Node=>Node.MeshIndex).ToHashSet();
        ImmutableArray<Vector3>Points(ImmutableArray<Vector3>Values)=>[..Values.Select(Point)];
        return Document with {
            Nodes=[..Document.Nodes.Select(Node=>Node.ParentIndex>=0?Node:Node with { Local=Node.Local with { Translation=Point(Node.Local.Translation),Rotation=Quaternion.Concatenate(Node.Local.Rotation,Turn) } })],
            Meshes=[..Document.Meshes.Select((Mesh,Index)=>!Skinned.Contains(Index)?Mesh:Mesh with {
                Vertices=Mesh.Vertices with { Positions=Points(Mesh.Vertices.Positions),Normals=Points(Mesh.Vertices.Normals),Tangents=[..Mesh.Vertices.Tangents.Select(static Value=>new Vector4(-Value.X,Value.Y,-Value.Z,Value.W))] },
                MorphTargets=[..Mesh.MorphTargets.Select(Morph=>Morph with { PositionDeltas=Points(Morph.PositionDeltas),NormalDeltas=Points(Morph.NormalDeltas),TangentDeltas=Points(Morph.TangentDeltas) })],
                Bounds=new(Vector3.Min(Point(Mesh.Bounds.Min),Point(Mesh.Bounds.Max)),Vector3.Max(Point(Mesh.Bounds.Min),Point(Mesh.Bounds.Max)))
            })],
            Skins=[..Document.Skins.Select(Skin=>Skin with { InverseBindMatrices=[..Skin.InverseBindMatrices.Select(Inverse=>Matrix*Inverse)] })],
            Clips=[..Document.Clips.Select(Clip=>Clip with { Transforms=[..Clip.Transforms.Select(Track=>Document.Nodes[Track.NodeIndex].ParentIndex>=0?Track:Track with {
                Translation=Track.Translation is null?null:Track.Translation with { Values=Points(Track.Translation.Values) },
                Rotation=Track.Rotation is null?null:Track.Rotation with { Values=[..Track.Rotation.Values.Select(Value=>Quaternion.Concatenate(Value,Turn))] }
            })] })]
        };
    }
    /// <summary>人型の骨の割り当てを、骨格に入れる。どのスキンも使わない骨（目やつま先）も、骨格の関節にする。</summary>
    private InterchangeDocument Humanoid(InterchangeDocument Document,JsonElement Vrm,bool Modern){
        if(Document.Skins.Length==0||!Vrm.TryGetProperty("humanoid",out var Humanoid)||!Humanoid.TryGetProperty("humanBones",out var Bones)){ return Document; }
        List<(HumanoidBone Bone,int Node)>Mapped=[];
        void Add(string Name,int Source){
            // 0.x の親指は、付け根からの名前が 1.0 と 1 つずれる。
            if(!Modern){ Name=Name.Replace("ThumbProximal","ThumbMetacarpal").Replace("ThumbIntermediate","ThumbProximal"); }
            if(Enum.TryParse<HumanoidBone>(Name,true,out var Bone)&&Enum.IsDefined(Bone)&&!Mapped.Any(Value=>Value.Bone==Bone)){ Mapped.Add((Bone,NodeOfSource(Source))); }
        }
        if(Modern){
            foreach(var Entry in Bones.EnumerateObject()){ Add(Entry.Name,Entry.Value.GetProperty("node").GetInt32()); }
        } else {
            foreach(var Entry in Bones.EnumerateArray()){ Add(Text(Entry,"bone"),Entry.GetProperty("node").GetInt32()); }
        }
        if(Mapped.Count==0){ return Document; }
        Document=SkeletonClosure.Include(Document,Mapped.Select(static Value=>Value.Node));
        var Joints=Document.Skeletons[0].JointNodes;
        var World=Matrix4x4.Identity;
        var Hips=Mapped.FirstOrDefault(static Value=>Value.Bone==HumanoidBone.Hips);
        for(var Node=Mapped.Any(static Value=>Value.Bone==HumanoidBone.Hips)?Hips.Node:-1;Node>=0;Node=Document.Nodes[Node].ParentIndex){ World*=Document.Nodes[Node].Local.ToMatrix(); }
        var Avatar=new InterchangeAvatar(0,0,[..Mapped.Select(Value=>new InterchangeHumanBone(Value.Bone,Joints.IndexOf(Value.Node)))],ReferencePoseKind.TPose,[],MathF.Max(0f,World.Translation.Y),"VRM",[]);
        return Document with { Rig=new([Avatar]) };
    }
    private static string Text(JsonElement Value,string Name)=>Value.TryGetProperty(Name,out var Found)&&Found.ValueKind==JsonValueKind.String?Found.GetString()!:string.Empty;
}
