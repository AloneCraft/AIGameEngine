using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
namespace CSharpGameEngine.ContentCompiler.Tests;
/// <summary>
/// 試験用の小さな VRM。1.0 は glTF の +Z、0.x は -Z を向くが、表す人物は同じなので、取り込んだ結果も同じになる。
/// 体は関節と同じ姿勢で、顔は「頭を 10cm 上げて 90 度回した姿勢」で骨に結び付けてある。2 つのスキンは骨格の根も違う。
/// </summary>
internal sealed class VrmSample(bool Legacy) {
    /// <summary>頭の関節の位置から見た、顔の頂点。取り込んだ後は、頭の位置（高さ 1.6m）にこれを足した所にある。</summary>
    internal static readonly Vector3[]Face=[new(-0.1f,0f,0f),new(0.1f,0f,0f),new(0f,0.2f,0f),new(0f,0.05f,0.1f)];
    internal static readonly Vector3[]Eye=[new(0.03f,0.2f,0.08f),new(0.07f,0.2f,0.08f),new(0.05f,0.25f,0.08f)];
    internal static readonly Vector3[]Body=[new(-0.2f,1f,0f),new(0.2f,1f,0f),new(0f,1.3f,0f),new(0.5f,1.2f,0f)];
    internal static readonly Vector3 Head=new(0f,1.6f,0f);
    private static readonly Vector3 BindHead=new(0f,1.7f,0f);
    private readonly MemoryStream Binary=new();
    private readonly JsonArray Views=[];
    private readonly JsonArray Accessors=[];
    /// <summary>VRM の meta の改変の扱い。null なら書かない。</summary>
    internal string?Modification{ get; init;}="allowModification";
    internal string LicenseName{ get; init;}="CC_BY";

    /// <summary>1.0 の向きで書いた値を、この版の向きにする。</summary>
    private Vector3 Turn(Vector3 Value){
        if(Legacy){ return new(-Value.X,Value.Y,-Value.Z); }
        return Value;
    }
    private static JsonArray Numbers(params float[]Values)=>new([..Values.Select(static Value=>(JsonNode)Value)]);
    private static JsonArray Integers(params int[]Values)=>new([..Values.Select(static Value=>(JsonNode)Value)]);
    private static JsonArray Vector(Vector3 Value)=>Numbers(Value.X,Value.Y,Value.Z);
    private static JsonArray List(params JsonNode[]Values)=>new(Values);
    private int Add(byte[]Bytes,int ComponentType,string Type,int Count,JsonArray?Min=null,JsonArray?Max=null){
        while(this.Binary.Length%4!=0){ this.Binary.WriteByte(0); }
        this.Views.Add(new JsonObject { ["buffer"]=0,["byteOffset"]=this.Binary.Length,["byteLength"]=Bytes.Length });
        this.Binary.Write(Bytes);
        var Accessor=new JsonObject { ["bufferView"]=this.Views.Count-1,["componentType"]=ComponentType,["count"]=Count,["type"]=Type };
        if(Min is not null){ Accessor["min"]=Min;Accessor["max"]=Max; }
        this.Accessors.Add(Accessor);
        return this.Accessors.Count-1;
    }
    private static byte[]Floats(IEnumerable<float>Values)=>[..Values.SelectMany(BitConverter.GetBytes)];
    private int Points(Vector3[]Values){
        var Min=Values.Aggregate(Vector3.Min);var Max=Values.Aggregate(Vector3.Max);
        return this.Add(Floats(Values.SelectMany(static Value=>new[]{ Value.X,Value.Y,Value.Z })),5126,"VEC3",Values.Length,Vector(Min),Vector(Max));
    }
    private JsonObject Primitive(Vector3[]Positions,Vector3 Normal,int[]Joints,ushort[]Indices,int Material,params Vector3[][]Morphs){
        var Count=Positions.Length;
        var Result=new JsonObject {
            ["attributes"]=new JsonObject {
                ["POSITION"]=this.Points(Positions),
                ["NORMAL"]=this.Add(Floats(Enumerable.Range(0,Count).SelectMany(_=>new[]{ Normal.X,Normal.Y,Normal.Z })),5126,"VEC3",Count),
                ["TEXCOORD_0"]=this.Add(Floats(Enumerable.Range(0,Count).SelectMany(static Index=>new[]{ Index%2*1f,Index/2*1f })),5126,"VEC2",Count),
                ["JOINTS_0"]=this.Add([..Joints.SelectMany(static Joint=>new byte[]{ (byte)Joint,0,0,0 })],5121,"VEC4",Count),
                ["WEIGHTS_0"]=this.Add(Floats(Enumerable.Range(0,Count).SelectMany(static _=>new[]{ 1f,0f,0f,0f })),5126,"VEC4",Count)
            },
            ["indices"]=this.Add([..Indices.SelectMany(BitConverter.GetBytes)],5123,"SCALAR",Indices.Length),
            ["material"]=Material
        };
        if(Morphs.Length>0){ Result["targets"]=new JsonArray([..Morphs.Select(Morph=>(JsonNode)new JsonObject { ["POSITION"]=this.Points(Morph) })]); }
        return Result;
    }
    private int Matrices(params Matrix4x4[]Values)=>this.Add(Floats(Values.SelectMany(static M=>new[]{
        M.M11,M.M12,M.M13,M.M14,M.M21,M.M22,M.M23,M.M24,M.M31,M.M32,M.M33,M.M34,M.M41,M.M42,M.M43,M.M44 })),5126,"MAT4",Values.Length);

    internal byte[]Build(){
        // 顔を骨に結び付けた姿勢。頭の関節から見た点を、この行列で写した所に頂点がある。
        var Bind=Matrix4x4.CreateRotationY(MathF.PI/2f)*Matrix4x4.CreateTranslation(this.Turn(BindHead));
        Vector3 Bound(Vector3 Local)=>Vector3.Transform(this.Turn(Local),Bind);
        Vector3 Delta(Vector3 Value)=>Vector3.TransformNormal(this.Turn(Value),Bind);
        var Body=this.Primitive([..VrmSample.Body.Select(this.Turn)],this.Turn(Vector3.UnitZ),[0,0,1,1],[0,1,2,1,3,2],0);
        var Face=this.Primitive([..VrmSample.Face.Select(Bound)],Delta(Vector3.UnitZ),[0,0,0,0],[0,1,2,1,3,2],1,
            [..new[]{ Vector3.Zero,new(0f,-0.04f,0f),Vector3.Zero,Vector3.Zero }.Select(Delta)],
            [..new[]{ Vector3.Zero,Vector3.Zero,new(0f,-0.02f,0.01f),Vector3.Zero }.Select(Delta)]);
        var Eye=this.Primitive([..VrmSample.Eye.Select(Bound)],Delta(Vector3.UnitZ),[0,0,0],[0,1,2],2,
            [..new[]{ Vector3.Zero,Vector3.Zero,Vector3.Zero }.Select(Delta)],
            [..new[]{ Vector3.Zero,Vector3.Zero,new(0f,-0.05f,0f) }.Select(Delta)]);
        JsonNode Names()=>new JsonObject { ["targetNames"]=new JsonArray("mouthOpen","eyeClose") };
        var FaceMesh=new JsonObject { ["name"]="Face",["primitives"]=List(Face,Eye) };
        // UniVRM の 0.x の書き出しは、名前を部分の extras に書く。
        if(Legacy){ Face["extras"]=Names();Eye["extras"]=Names(); }else{ FaceMesh["extras"]=Names(); }
        Matrix4x4.Invert(Bind,out var FaceInverse);
        var HipsInverse=Matrix4x4.CreateTranslation(0f,-1f,0f);
        var SpineInverse=Matrix4x4.CreateTranslation(0f,-1.3f,0f);
        JsonObject Node(string Name,Vector3 Translation,params int[]Children){
            var Result=new JsonObject { ["name"]=Name,["translation"]=Vector(this.Turn(Translation)) };
            if(Children.Length>0){ Result["children"]=Integers(Children); }
            return Result;
        }
        var Nodes=List(
            Node("Root",Vector3.Zero,1),Node("hips",new(0f,1f,0f),2),Node("spine",new(0f,0.3f,0f),3,7),Node("head",new(0f,0.3f,0f),4),
            Node("leftEye",new(0.05f,0.05f,0.05f)),
            new JsonObject { ["name"]="Body",["mesh"]=0,["skin"]=0 },new JsonObject { ["name"]="FaceNode",["mesh"]=1,["skin"]=1 },
            Node("thumb",new(0.4f,-0.1f,0f)));
        var Root=new JsonObject {
            ["asset"]=new JsonObject { ["version"]="2.0" },
            ["extensionsUsed"]=new JsonArray(Legacy?"VRM":"VRMC_vrm","KHR_materials_unlit","VRMC_materials_mtoon"),
            ["scene"]=0,["scenes"]=List(new JsonObject { ["nodes"]=Integers(0,5,6) }),
            ["nodes"]=Nodes,
            ["meshes"]=List(new JsonObject { ["name"]="Body",["primitives"]=List(Body) },FaceMesh),
            ["skins"]=List(
                new JsonObject { ["joints"]=Integers(1,2),["inverseBindMatrices"]=this.Matrices(HipsInverse,SpineInverse) },
                new JsonObject { ["joints"]=Integers(3),["inverseBindMatrices"]=this.Matrices(FaceInverse) }),
            ["materials"]=this.Materials(),
            ["extensions"]=Legacy?new JsonObject { ["VRM"]=this.LegacyVrm() }:new JsonObject { ["VRMC_vrm"]=this.Vrm() }
        };
        Root["accessors"]=this.Accessors;Root["bufferViews"]=this.Views;
        Root["buffers"]=List(new JsonObject { ["byteLength"]=this.Binary.Length });
        return Glb(Root,this.Binary.ToArray());
    }
    private static byte[]Glb(JsonObject Root,byte[]Binary){
        static byte[]Padded(byte[]Bytes,byte Fill)=>[..Bytes,..Enumerable.Repeat(Fill,(4-Bytes.Length%4)%4)];
        var Json=Padded(Encoding.UTF8.GetBytes(Root.ToJsonString()),(byte)' ');
        var Data=Padded(Binary,0);
        using var Result=new MemoryStream();
        using var Writer=new BinaryWriter(Result);
        Writer.Write(0x46546C67u);Writer.Write(2u);Writer.Write((uint)(28+Json.Length+Data.Length));
        Writer.Write((uint)Json.Length);Writer.Write(0x4E4F534Au);Writer.Write(Json);
        Writer.Write((uint)Data.Length);Writer.Write(0x004E4942u);Writer.Write(Data);
        Writer.Flush();
        return Result.ToArray();
    }
    private JsonArray Materials(){
        JsonObject Surface(string Name,float Grey,string Alpha)=>new() {
            ["name"]=Name,["alphaMode"]=Alpha,
            ["pbrMetallicRoughness"]=new JsonObject { ["baseColorFactor"]=Numbers(Grey,Grey,Grey,1f) }
        };
        var Cloth=Surface("cloth",0.8f,"MASK");
        Cloth["alphaCutoff"]=0.4f;Cloth["doubleSided"]=true;
        var Skin=Surface("face",1f,"BLEND");
        var Eye=Surface("eye",1f,"BLEND");
        Eye["extensions"]=new JsonObject { ["KHR_materials_unlit"]=new JsonObject() };
        if(!Legacy){
            Cloth["extensions"]=new JsonObject { ["VRMC_materials_mtoon"]=new JsonObject {
                ["specVersion"]="1.0",["shadingToonyFactor"]=0.8f,["shadingShiftFactor"]=-0.2f,["shadeColorFactor"]=Numbers(0.4f,0.4f,0.4f),
                ["outlineWidthMode"]="worldCoordinates",["outlineWidthFactor"]=0.002f,["outlineColorFactor"]=Numbers(0.1f,0f,0f) } };
            Skin["extensions"]=new JsonObject { ["VRMC_materials_mtoon"]=new JsonObject { ["specVersion"]="1.0",["transparentWithZWrite"]=true } };
        }
        return List(Cloth,Skin,Eye);
    }
    private static JsonObject Toon(string Name,float Shift,float Blend)=>new() {
        ["name"]=Name,["shader"]="VRM/MToon",
        ["floatProperties"]=new JsonObject { ["_ShadeShift"]=Shift,["_ShadeToony"]=0.8f,["_OutlineWidthMode"]=1,["_OutlineWidth"]=0.2f,["_BlendMode"]=Blend },
        ["vectorProperties"]=new JsonObject { ["_Color"]=Numbers(1f,1f,1f,1f),["_ShadeColor"]=Numbers(0.5f,0.5f,0.5f,1f),["_OutlineColor"]=Numbers(0f,0f,0f,1f) }
    };
    private JsonObject Vrm(){
        static JsonObject Expression(params (int Index,float Weight)[]Binds)=>new() {
            ["morphTargetBinds"]=new JsonArray([..Binds.Select(static Bind=>(JsonNode)new JsonObject { ["node"]=6,["index"]=Bind.Index,["weight"]=Bind.Weight })])
        };
        var Meta=new JsonObject { ["name"]="sample",["authors"]=new JsonArray("tester"),["licenseUrl"]="https://vrm.dev/licenses/1.0/",
            ["commercialUsage"]="corporation",["creditNotation"]="required",["allowRedistribution"]=false };
        if(this.Modification is not null){ Meta["modification"]=this.Modification; }
        var Bones=new JsonObject();
        foreach(var (Bone,Index) in new[]{ ("hips",1),("spine",2),("head",3),("leftEye",4),("leftThumbMetacarpal",7) }){ Bones[Bone]=new JsonObject { ["node"]=Index }; }
        return new JsonObject {
            ["specVersion"]="1.0",["meta"]=Meta,["humanoid"]=new JsonObject { ["humanBones"]=Bones },
            ["expressions"]=new JsonObject {
                ["preset"]=new JsonObject { ["happy"]=Expression((0,0.5f),(1,1f)),["aa"]=Expression((0,1f)),["neutral"]=Expression() },
                ["custom"]=new JsonObject { ["eyeClose"]=Expression((1,0.5f)) }
            }
        };
    }
    private JsonObject LegacyVrm(){
        static JsonObject Group(string Name,string Preset,params (int Index,float Weight)[]Binds)=>new() {
            ["name"]=Name,["presetName"]=Preset,
            ["binds"]=new JsonArray([..Binds.Select(static Bind=>(JsonNode)new JsonObject { ["mesh"]=1,["index"]=Bind.Index,["weight"]=Bind.Weight })])
        };
        return new JsonObject {
            ["specVersion"]="0.0",
            ["meta"]=new JsonObject { ["title"]="sample",["author"]="tester",["licenseName"]=this.LicenseName,["commercialUssageName"]="Allow" },
            ["humanoid"]=new JsonObject { ["humanBones"]=new JsonArray([..new[]{ ("hips",1),("spine",2),("head",3),("leftEye",4),("leftThumbProximal",7) }
                .Select(static Value=>(JsonNode)new JsonObject { ["bone"]=Value.Item1,["node"]=Value.Item2 })]) },
            ["blendShapeMaster"]=new JsonObject { ["blendShapeGroups"]=List(
                Group("Joy","joy",(0,50f),(1,100f)),Group("A","a",(0,100f)),Group("Neutral","neutral"),Group("eyeClose","unknown",(1,50f))) },
            ["materialProperties"]=List(Toon("cloth",-0.2f,1f),Toon("face",0f,3f),new JsonObject { ["name"]="eye",["shader"]="VRM_USE_GLTFSHADER" })
        };
    }
}
