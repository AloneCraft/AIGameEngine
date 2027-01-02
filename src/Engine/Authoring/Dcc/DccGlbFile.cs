using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>GLB の中身（JSON と、数値の並び）。材質と画像はそのまま残し、形・骨・動きだけを足したり替えたりする。</summary>
internal sealed partial class DccGlbFile{
    private const uint Magic=0x46546C67u,JsonChunk=0x4E4F534Au,BinaryChunk=0x004E4942u;
    private const int Float=5126,UnsignedShort=5123,UnsignedInt=5125;
    private MemoryStream Binary=new();

    internal JsonObject Root{get;private init;}=new(){["asset"]=new JsonObject{["version"]="2.0",["generator"]="AIGameEngine DCC"}};

    /// <param name="Folder">別のファイルになっている画像と数値を探す場所。</param>
    internal static DccGlbFile Parse(byte[] Bytes,string Folder){
        if(Bytes.Length<20||BinaryPrimitives.ReadUInt32LittleEndian(Bytes)!=Magic||BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(16))!=JsonChunk){
            throw new InvalidDataException(T("GLB ファイルではありません。","This is not a GLB file.","No es un archivo GLB.","不是 GLB 文件。","GLB 파일이 아닙니다."));
        }
        var JsonLength=(int)BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(12));
        if(JsonLength<0||JsonLength>Bytes.Length-20){throw new InvalidDataException(T("GLB ファイルが途中で切れています。","The GLB file is truncated.","El archivo GLB está cortado.","GLB 文件中途被截断。","GLB 파일이 중간에 끊겼습니다."));}
        var Result=new DccGlbFile{Root=JsonNode.Parse(Bytes.AsSpan(20,JsonLength)) as JsonObject??throw new InvalidDataException(T("GLB の中身を読めません。","Cannot read the GLB contents.","No se puede leer el contenido del GLB.","无法读取 GLB 的内容。","GLB의 내용을 읽을 수 없습니다."))};
        var Next=20+JsonLength;
        if(Next+8<=Bytes.Length&&BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(Next+4))==BinaryChunk){
            var Length=(int)BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(Next));
            if(Length<0||Length>Bytes.Length-Next-8){throw new InvalidDataException(T("GLB ファイルが途中で切れています。","The GLB file is truncated.","El archivo GLB está cortado.","GLB 文件中途被截断。","GLB 파일이 중간에 끊겼습니다."));}
            Result.Binary.Write(Bytes,Next+8,Length);
        }
        foreach(var Name in Strings(Result.Root["extensionsRequired"])){
            if(Name is "KHR_draco_mesh_compression" or "EXT_meshopt_compression"){throw new InvalidDataException(T("圧縮された GLB（","Compressed GLB (","No se admite GLB comprimido (","不支持压缩的 GLB（","압축된 GLB(")+Name+T("）には対応していません。圧縮せずに書き出してください。",") is not supported. Export without compression.","). Expórtalo sin compresión.","）。请不压缩导出。",")는 지원하지 않습니다. 압축하지 말고 내보내세요."));}
        }
        if(Result.Array("buffers").Count>1||(string?)Result.Array("buffers").FirstOrDefault()?["uri"]!=null){
            throw new InvalidDataException(T("数値が別のファイルに分かれています。1 つの GLB として書き出してください。","Numeric data is split into separate files. Export as a single GLB.","Los datos numéricos están en archivos separados. Expórtalo como un único GLB.","数值分散在别的文件中。请导出为单个 GLB。","수치가 다른 파일에 나뉘어 있습니다. 하나의 GLB로 내보내세요."));
        }
        // 保存先が変わっても絵が外れないよう、別のファイルの画像を中へ入れる。
        foreach(var Image in Result.Array("images").OfType<JsonObject>()){
            if((string?)Image["uri"] is not {} Uri||Uri.StartsWith("data:",StringComparison.Ordinal)){continue;}
            var Full=Path.Combine(Folder,global::System.Uri.UnescapeDataString(Uri));
            if(!File.Exists(Full)){throw new InvalidDataException(T("画像が見つかりません: ","Image not found: ","No se encontró la imagen: ","找不到图像：","이미지를 찾을 수 없습니다: ")+Uri);}
            Image["bufferView"]=Result.AddView(File.ReadAllBytes(Full),null);
            Image["mimeType"]=Path.GetExtension(Full).Equals(".png",StringComparison.OrdinalIgnoreCase)?"image/png":"image/jpeg";
            Image.Remove("uri");
        }
        return Result;
    }

    private static IEnumerable<string> Strings(JsonNode? Node)=>(Node as JsonArray)?.Select(static Entry=>(string?)Entry??"")??[];

    internal JsonArray Array(string Name){
        if(this.Root[Name] is not JsonArray Result){this.Root[Name]=Result=[];}
        return Result;
    }

    internal int Add(string Name,JsonObject Entry){
        var List=this.Array(Name);
        List.Add((JsonNode)Entry);
        return List.Count-1;
    }

    private int AddView(ReadOnlySpan<byte> Data,int? Target){
        while(this.Binary.Length%4!=0){this.Binary.WriteByte(0);}
        this.Binary.Position=this.Binary.Length;
        var View=new JsonObject{["buffer"]=0,["byteOffset"]=(int)this.Binary.Length,["byteLength"]=Data.Length};
        if(Target!=null){View["target"]=Target;}
        this.Binary.Write(Data);
        return this.Add("bufferViews",View);
    }

    private int AddAccessor(ReadOnlySpan<byte> Data,int ComponentType,string Type,int Count,int? Target,JsonArray? Min=null,JsonArray? Max=null){
        var Accessor=new JsonObject{["bufferView"]=this.AddView(Data,Target),["componentType"]=ComponentType,["count"]=Count,["type"]=Type};
        if(Min!=null){
            Accessor["min"]=Min;
            Accessor["max"]=Max;
        }
        return this.Add("accessors",Accessor);
    }

    internal int AddVectors(Vector3[] Values,bool Vertices=true)=>this.AddAccessor(MemoryMarshal.AsBytes<Vector3>(Values),Float,"VEC3",Values.Length,Vertices?34962:null,
        ToJson(Values.Aggregate(Vector3.Min)),ToJson(Values.Aggregate(Vector3.Max)));
    internal int AddVectors(Vector2[] Values)=>this.AddAccessor(MemoryMarshal.AsBytes<Vector2>(Values),Float,"VEC2",Values.Length,34962);
    internal int AddVectors(Vector4[] Values)=>this.AddAccessor(MemoryMarshal.AsBytes<Vector4>(Values),Float,"VEC4",Values.Length,34962);
    internal int AddRotations(Quaternion[] Values)=>this.AddAccessor(MemoryMarshal.AsBytes<Quaternion>(Values),Float,"VEC4",Values.Length,null);
    internal int AddMatrices(Matrix4x4[] Values)=>this.AddAccessor(MemoryMarshal.AsBytes<Matrix4x4>(Values),Float,"MAT4",Values.Length,null);
    internal int AddJoints(ushort[] Values)=>this.AddAccessor(MemoryMarshal.AsBytes<ushort>(Values),UnsignedShort,"VEC4",Values.Length/4,34962);
    internal int AddIndices(int[] Values)=>this.AddAccessor(MemoryMarshal.AsBytes<int>(Values),UnsignedInt,"SCALAR",Values.Length,34963);
    internal int AddTimes(float[] Values)=>this.AddAccessor(MemoryMarshal.AsBytes<float>(Values),Float,"SCALAR",Values.Length,null,[Values[0]],[Values[^1]]);

    internal static JsonArray ToJson(Vector3 Value)=>[Value.X,Value.Y,Value.Z];
    internal static JsonArray ToJson(Quaternion Value)=>[Value.X,Value.Y,Value.Z,Value.W];

    /// <summary>使わなくなった数値を捨てる。</summary>
    private void Compact(){
        var Used=new List<JsonObject>();
        void Point(JsonNode? Holder,string Name){
            if(Holder is JsonObject Owner&&Owner[Name] is JsonValue){Used.Add(Owner);Names.Add(Name);}
        }
        foreach(var Mesh in this.Array("meshes")){
            foreach(var Primitive in Mesh!["primitives"]!.AsArray()){
                Point(Primitive,"indices");
                foreach(var Attribute in Primitive!["attributes"]!.AsObject().ToArray()){Point(Primitive["attributes"],Attribute.Key);}
                foreach(var Target in Primitive["targets"] as JsonArray??[]){
                    foreach(var Attribute in Target!.AsObject().ToArray()){Point(Target,Attribute.Key);}
                }
            }
        }
        foreach(var Skin in this.Array("skins")){Point(Skin,"inverseBindMatrices");}
        foreach(var Animation in this.Array("animations")){
            foreach(var Sampler in Animation!["samplers"]!.AsArray()){
                Point(Sampler,"input");
                Point(Sampler,"output");
            }
        }
        var Accessors=this.Array("accessors");
        var Kept=Renumber(Used,Names,Accessors.Count);
        var NewAccessors=new JsonArray([..Kept.Select(Index=>Accessors[Index]!.DeepClone())]);
        this.Root["accessors"]=NewAccessors;
        Used.Clear();
        Names.Clear();
        foreach(var Accessor in NewAccessors){
            Point(Accessor,"bufferView");
            Point(Accessor!["sparse"]?["indices"],"bufferView");
            Point(Accessor["sparse"]?["values"],"bufferView");
        }
        foreach(var Image in this.Array("images")){Point(Image,"bufferView");}
        var Views=this.Array("bufferViews");
        Kept=Renumber(Used,Names,Views.Count);
        Names.Clear();
        var Old=this.Binary.ToArray();
        this.Binary=new();
        this.Root["bufferViews"]=new JsonArray();
        foreach(var Index in Kept){
            var View=Views[Index]!.AsObject();
            var Added=this.AddView(Old.AsSpan((int?)View["byteOffset"]??0,(int)View["byteLength"]!),(int?)View["target"]);
            if(View["byteStride"] is {} Stride){this.Array("bufferViews")[Added]!["byteStride"]=Stride.DeepClone();}
        }
    }

    /// <summary><see cref="Compact"/> の途中で、番号を持つ項目の名前を並べる。</summary>
    private readonly List<string> Names=[];

    private static int[] Renumber(List<JsonObject> Owners,List<string> Fields,int Count){
        var Places=new Dictionary<int,int>();
        for(var Index=0;Index<Owners.Count;Index++){
            var Old=(int)Owners[Index][Fields[Index]]!;
            if((uint)Old>=(uint)Count){throw new InvalidDataException(T("GLB の番号が範囲の外です。","A GLB index is out of range.","Un índice del GLB está fuera de rango.","GLB 的编号超出范围。","GLB의 번호가 범위를 벗어났습니다."));}
            if(!Places.TryGetValue(Old,out var New)){Places.Add(Old,New=Places.Count);}
            Owners[Index][Fields[Index]]=New;
        }
        return [..Places.OrderBy(static Pair=>Pair.Value).Select(static Pair=>Pair.Key)];
    }

    internal byte[] ToBytes(){
        this.Compact();
        while(this.Binary.Length%4!=0){this.Binary.WriteByte(0);}
        this.Root["buffers"]=new JsonArray(new JsonObject{["byteLength"]=(int)this.Binary.Length});
        foreach(var Name in this.Root.Where(static Entry=>Entry.Value is JsonArray{Count:0}).Select(static Entry=>Entry.Key).ToArray()){this.Root.Remove(Name);}
        var Text=Encoding.UTF8.GetBytes(this.Root.ToJsonString());
        var Padded=(Text.Length+3)/4*4;
        using var Output=new MemoryStream();
        using var Writer=new BinaryWriter(Output);
        Writer.Write(Magic);
        Writer.Write(2u);
        Writer.Write(checked((uint)(12+8+Padded+8+this.Binary.Length)));
        Writer.Write((uint)Padded);
        Writer.Write(JsonChunk);
        Writer.Write(Text);
        for(var Index=Text.Length;Index<Padded;Index++){Writer.Write((byte)0x20);}
        Writer.Write((uint)this.Binary.Length);
        Writer.Write(BinaryChunk);
        Writer.Write(this.Binary.GetBuffer(),0,(int)this.Binary.Length);
        return Output.ToArray();
    }
}
