using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport;
/// <summary>書き出した形を、エンジンが読める形に整える。UE は、つぶれた面の頂点に長さ 0 の法線や接線を書くことがある。</summary>
internal static class Glb{
    /// <returns>直した頂点の数。</returns>
    internal static int Repair(byte[] Bytes){
        if(Bytes.Length<28||BinaryPrimitives.ReadUInt32LittleEndian(Bytes)!=0x46546C67){return 0;}
        var JsonLength=BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(12));
        using var Document=JsonDocument.Parse(Bytes.AsMemory(20,JsonLength));
        var Root=Document.RootElement;
        if(!Root.TryGetProperty("meshes",out var Meshes)){return 0;}
        var Data=Bytes.AsSpan(20+JsonLength+8);
        var Fixed=0;
        var Seen=new HashSet<int>();
        foreach(var Mesh in Meshes.EnumerateArray()){
            foreach(var Primitive in Mesh.GetProperty("primitives").EnumerateArray()){
                var Attributes=Primitive.GetProperty("attributes");
                if(!Attributes.TryGetProperty("NORMAL",out var NormalIndex)){continue;}
                var Normals=View<Vector3>(Root,NormalIndex.GetInt32(),Data);
                if(Seen.Add(NormalIndex.GetInt32())){
                    foreach(ref var Normal in Normals){
                        var Length=Normal.Length();
                        if(float.IsFinite(Length)&&MathF.Abs(Length-1)<0.005f){continue;}
                        if(!float.IsFinite(Length)||Length<1e-6f){Normal=Vector3.UnitY;}else{Normal/=Length;}
                        Fixed++;
                    }
                }
                if(!Attributes.TryGetProperty("TANGENT",out var TangentIndex)||!Seen.Add(TangentIndex.GetInt32())){continue;}
                var Tangents=View<Vector4>(Root,TangentIndex.GetInt32(),Data);
                for(var Index=0;Index<Tangents.Length;Index++){
                    ref var Tangent=ref Tangents[Index];
                    var Direction=new Vector3(Tangent.X,Tangent.Y,Tangent.Z);
                    var Length=Direction.Length();
                    if(float.IsFinite(Length)&&MathF.Abs(Length-1)<0.005f&&MathF.Abs(Tangent.W)==1){continue;}
                    if(!float.IsFinite(Length)||Length<1e-6f){
                        var Normal=Normals[Index];
                        var Axis=Vector3.UnitX;
                        if(MathF.Abs(Normal.X)>0.9f){Axis=Vector3.UnitZ;}
                        Direction=Vector3.Normalize(Vector3.Cross(Axis,Normal));
                    }else{
                        Direction/=Length;
                    }
                    var Side=1f;
                    if(Tangent.W<0){Side=-1f;}
                    Tangent=new(Direction,Side);
                    Fixed++;
                }
            }
        }
        return Fixed;
    }
    /// <summary>
    /// 中の画像と材質の細かい設定を外す。見た目は別に作った材質の素材が持つので、形の中の物は使わない。
    /// 形の差分（モーフ）は、動く頂点だけを書く形に直して小さくする。骨の影響は、強い順に 8 つまでにまとめる。中身の無い並びも外す。
    /// UE が動きだけを書き出すと、形の無い節に骨の指定（skin）が付く。glTF の決まりに反して読めないので、その指定も外す。骨の一覧は残る。
    /// </summary>
    internal static byte[] Tidy(byte[] Bytes,string Morphs="[]"){
        if(Bytes.Length<28||BinaryPrimitives.ReadUInt32LittleEndian(Bytes)!=0x46546C67){return Bytes;}
        var JsonLength=BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(12));
        var Root=JsonNode.Parse(Bytes.AsSpan(20,JsonLength))!.AsObject();
        var Bare=(Root["nodes"]?.AsArray()??[]).Select(static Item=>Item!.AsObject()).Where(static Item=>Item.ContainsKey("skin")&&!Item.ContainsKey("mesh")).ToArray();
        if(Root["bufferViews"] is not JsonArray Views||Root["accessors"] is not JsonArray Accessors){return Bytes;}
        foreach(var Node in Bare){Node.Remove("skin");}
        foreach(var Item in Root["meshes"]?.AsArray()??[]){
            var Mesh=Item!.AsObject();
            if(Morphs.Length>2&&Mesh["primitives"]![0]!["targets"] is not null){Mesh["extras"]=new JsonObject{["targetNames"]=JsonNode.Parse(Morphs)};}
        }
        foreach(var Name in (string[])["images","textures","samplers","extensionsUsed","extensionsRequired"]){Root.Remove(Name);}
        foreach(var Item in Root["materials"]?.AsArray()??[]){
            var Material=Item!.AsObject();
            foreach(var Name in Material.Where(static Pair=>Pair.Key is "extensions"||Pair.Key.EndsWith("Texture",StringComparison.Ordinal)).Select(static Pair=>Pair.Key).ToArray()){Material.Remove(Name);}
            if(Material["pbrMetallicRoughness"] is JsonObject Surface){
                foreach(var Name in Surface.Where(static Pair=>Pair.Key.EndsWith("Texture",StringComparison.Ordinal)).Select(static Pair=>Pair.Key).ToArray()){Surface.Remove(Name);}
            }
        }
        var Data=Bytes.AsMemory(20+JsonLength+8);
        var Added=new List<byte[]>();
        Compact(Root,Accessors,Views,Data,Added);
        // どこからも使われなくなった並びは、番号を変えずに、中身の無い 1 個の値にする。
        var Used=UsedAccessors(Root);
        for(var Index=0;Index<Accessors.Count;Index++){
            if(Used.Contains(Index)){continue;}
            Accessors[Index]=new JsonObject{["componentType"]=5126,["count"]=1,["type"]="SCALAR"};
        }
        var Alive=Accessors.SelectMany(static Item=>new[]{Item!["bufferView"],Item["sparse"]?["indices"]!["bufferView"],Item["sparse"]?["values"]!["bufferView"]}).Select(static Item=>(int?)Item).OfType<int>().ToHashSet();
        // 残す区間だけを前から詰め直し、区間の番号と始まりの位置を書き換える。
        using var Packed=new MemoryStream();
        var Kept=new JsonArray();
        var Numbers=new Dictionary<int,int>();
        for(var Index=0;Index<Views.Count;Index++){
            if(!Alive.Contains(Index)){continue;}
            var View=Views[Index]!.DeepClone().AsObject();
            while(Packed.Length%4!=0){Packed.WriteByte(0);}
            var Start=(int?)View["byteOffset"]??0;
            View["byteOffset"]=Packed.Length;
            if((int?)View["足した番号"] is{}Own){
                View.Remove("足した番号");
                Packed.Write(Added[Own]);
            }else{
                Packed.Write(Data.Span.Slice(Start,(int)View["byteLength"]!));
            }
            Numbers.Add(Index,Kept.Count);
            Kept.Add(View);
        }
        while(Packed.Length%4!=0){Packed.WriteByte(0);}
        void Renumber(JsonNode? Holder){if(Holder?["bufferView"] is{}Old){Holder["bufferView"]=Numbers[(int)Old];}}
        foreach(var Accessor in Accessors){
            Renumber(Accessor);
            Renumber(Accessor!["sparse"]?["indices"]);
            Renumber(Accessor["sparse"]?["values"]);
        }
        Root["bufferViews"]=Kept;
        Root["buffers"]=new JsonArray(new JsonObject{["byteLength"]=Packed.Length});
        var Text=Encoding.UTF8.GetBytes(Root.ToJsonString());
        var TextLength=(Text.Length+3)&~3;
        var Result=new byte[20+TextLength+8+Packed.Length];
        Bytes.AsSpan(0,8).CopyTo(Result);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(8),Result.Length);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(12),TextLength);
        BinaryPrimitives.WriteUInt32LittleEndian(Result.AsSpan(16),0x4E4F534A);
        Result.AsSpan(20,TextLength).Fill((byte)' ');
        Text.CopyTo(Result,20);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(20+TextLength),(int)Packed.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(Result.AsSpan(24+TextLength),0x004E4942);
        Packed.GetBuffer().AsSpan(0,(int)Packed.Length).CopyTo(Result.AsSpan(28+TextLength));
        return Result;
    }
    /// <summary>三角形の並び 1 つだけの形を書く。</summary>
    internal static byte[] Write(string Name,Vector3[] Positions,Vector3[] Normals,Vector4[] Tangents,Vector2[] Uvs,byte[] Colors,ReadOnlySpan<ushort> Indices){
        using var Data=new MemoryStream();
        var (Views,Accessors)=(new JsonArray(),new JsonArray());
        int Add(ReadOnlySpan<byte> Content,int Target,int Kind,int Count,string Shape){
            while(Data.Length%4!=0){Data.WriteByte(0);}
            Views.Add(new JsonObject{["buffer"]=0,["byteOffset"]=Data.Length,["byteLength"]=Content.Length,["target"]=Target});
            Data.Write(Content);
            Accessors.Add(new JsonObject{["bufferView"]=Views.Count-1,["componentType"]=Kind,["count"]=Count,["type"]=Shape});
            return Accessors.Count-1;
        }
        const int Float=5126;
        var Attributes=new JsonObject{["POSITION"]=Add(MemoryMarshal.AsBytes(Positions.AsSpan()),34962,Float,Positions.Length,"VEC3")};
        var (Low,High)=(Positions[0],Positions[0]);
        foreach(var Position in Positions){(Low,High)=(Vector3.Min(Low,Position),Vector3.Max(High,Position));}
        Accessors[0]!["min"]=new JsonArray(Low.X,Low.Y,Low.Z);
        Accessors[0]!["max"]=new JsonArray(High.X,High.Y,High.Z);
        Attributes["NORMAL"]=Add(MemoryMarshal.AsBytes(Normals.AsSpan()),34962,Float,Normals.Length,"VEC3");
        Attributes["TANGENT"]=Add(MemoryMarshal.AsBytes(Tangents.AsSpan()),34962,Float,Tangents.Length,"VEC4");
        Attributes["TEXCOORD_0"]=Add(MemoryMarshal.AsBytes(Uvs.AsSpan()),34962,Float,Uvs.Length,"VEC2");
        Attributes["COLOR_0"]=Add(Colors,34962,5121,Colors.Length/4,"VEC4");
        Accessors[^1]!["normalized"]=true;
        var Order=Add(MemoryMarshal.AsBytes(Indices),34963,5123,Indices.Length,"SCALAR");
        while(Data.Length%4!=0){Data.WriteByte(0);}
        var Root=new JsonObject{["asset"]=new JsonObject{["version"]="2.0"},["scene"]=0,["scenes"]=new JsonArray(new JsonObject{["nodes"]=new JsonArray(0)}),
            ["nodes"]=new JsonArray(new JsonObject{["name"]=Name,["mesh"]=0}),["materials"]=new JsonArray(new JsonObject{["name"]=Name}),
            ["meshes"]=new JsonArray(new JsonObject{["name"]=Name,["primitives"]=new JsonArray(new JsonObject{["attributes"]=Attributes,["indices"]=Order,["material"]=0})}),
            ["accessors"]=Accessors,["bufferViews"]=Views,["buffers"]=new JsonArray(new JsonObject{["byteLength"]=Data.Length})};
        var Text=Encoding.UTF8.GetBytes(Root.ToJsonString());
        var TextLength=(Text.Length+3)&~3;
        var Result=new byte[20+TextLength+8+Data.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(Result,0x46546C67);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(4),2);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(8),Result.Length);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(12),TextLength);
        BinaryPrimitives.WriteUInt32LittleEndian(Result.AsSpan(16),0x4E4F534A);
        Result.AsSpan(20,TextLength).Fill((byte)' ');
        Text.CopyTo(Result,20);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(20+TextLength),(int)Data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(Result.AsSpan(24+TextLength),0x004E4942);
        Data.GetBuffer().AsSpan(0,(int)Data.Length).CopyTo(Result.AsSpan(28+TextLength));
        return Result;
    }
    private static HashSet<int> UsedAccessors(JsonObject Root){
        var Used=new HashSet<int>();
        void Use(JsonNode? Value){if(Value is not null){Used.Add((int)Value);}}
        foreach(var Primitive in (Root["meshes"]?.AsArray()??[]).SelectMany(static Item=>Item!["primitives"]!.AsArray())){
            foreach(var (_,Value) in Primitive!["attributes"]!.AsObject()){Use(Value);}
            Use(Primitive["indices"]);
            foreach(var Target in Primitive["targets"]?.AsArray()??[]){
                foreach(var (_,Value) in Target!.AsObject()){Use(Value);}
            }
        }
        foreach(var Skin in Root["skins"]?.AsArray()??[]){Use(Skin!["inverseBindMatrices"]);}
        foreach(var Sampler in (Root["animations"]?.AsArray()??[]).SelectMany(static Item=>Item!["samplers"]!.AsArray())){
            Use(Sampler!["input"]);
            Use(Sampler["output"]);
        }
        return Used;
    }
    private static void Compact(JsonObject Root,JsonArray Accessors,JsonArray Views,ReadOnlyMemory<byte> Data,List<byte[]> Added){
        ReadOnlySpan<byte> Raw(int Accessor,int Size){
            var Info=Accessors[Accessor]!;
            var View=Views[(int)Info["bufferView"]!]!;
            if((int?)View["byteStride"] is{}Stride&&Stride!=Size){throw new InvalidDataException(Contracts.UiText.T("間を空けた並びは直せない","Cannot convert interleaved data with gaps","No se pueden convertir datos intercalados con huecos","无法转换带间隔的数据排列","간격이 있는 데이터 배열은 변환할 수 없습니다"));}
            return Data.Span.Slice(((int?)View["byteOffset"]??0)+((int?)Info["byteOffset"]??0),(int)Info["count"]!*Size);
        }
        int Append(ReadOnlySpan<byte> Content){
            Views.Add(new JsonObject{["buffer"]=0,["byteLength"]=Content.Length,["足した番号"]=Added.Count});
            Added.Add(Content.ToArray());
            return Views.Count-1;
        }
        var Seen=new HashSet<int>();
        foreach(var Primitive in (Root["meshes"]?.AsArray()??[]).SelectMany(static Item=>Item!["primitives"]!.AsArray())){
            foreach(var Target in Primitive!["targets"]?.AsArray()??[]){
                // 接線は、法線の差分から分かる。エンジンも読まない。
                Target!.AsObject().Remove("TANGENT");
                foreach(var (_,Value) in Target.AsObject()){
                    var Accessor=(int)Value!;
                    if(!Seen.Add(Accessor)||Accessors[Accessor]!["bufferView"] is null||Accessors[Accessor]!["sparse"] is not null){continue;}
                    var Moves=MemoryMarshal.Cast<byte,Vector3>(Raw(Accessor,12));
                    var (Places,Values)=(new List<int>(),new List<Vector3>());
                    for(var Vertex=0;Vertex<Moves.Length;Vertex++){
                        if(Moves[Vertex].LengthSquared()<1e-16f){continue;}
                        Places.Add(Vertex);
                        Values.Add(Moves[Vertex]);
                    }
                    if(Places.Count*16>=Moves.Length*12){continue;}
                    var Info=Accessors[Accessor]!.AsObject();
                    Info.Remove("bufferView");
                    Info.Remove("byteOffset");
                    if(Places.Count==0){continue;}
                    Info["sparse"]=new JsonObject{["count"]=Places.Count,
                        ["indices"]=new JsonObject{["bufferView"]=Append(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(Places))),["componentType"]=5125},
                        ["values"]=new JsonObject{["bufferView"]=Append(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(Values)))}};
                }
            }
            var Attributes=Primitive["attributes"]!.AsObject();
            if(!Attributes.ContainsKey("JOINTS_2")){continue;}
            Strongest(Attributes,Accessors,Raw,Append);
        }
    }
    private delegate ReadOnlySpan<byte> Reader(int Accessor,int Size);
    private delegate int Writer(ReadOnlySpan<byte> Content);
    /// <summary>1 つの頂点が受ける骨の影響を、強い順に 8 つだけ残し、合計を元の 1 に戻す。</summary>
    private static void Strongest(JsonObject Attributes,JsonArray Accessors,Reader Raw,Writer Append){
        const int Kept=8;
        var Sets=0;
        while(Attributes.ContainsKey("JOINTS_"+Sets)){Sets++;}
        var Count=(int)Accessors[(int)Attributes["JOINTS_0"]!]!["count"]!;
        var (Joints,Weights)=(new int[Count*Sets*4],new float[Count*Sets*4]);
        for(var Set=0;Set<Sets;Set++){
            void Read(string Name,Action<int,float> Put){
                var Accessor=(int)Attributes[Name+Set]!;
                var Kind=(int)Accessors[Accessor]!["componentType"]!;
                var Bytes=Kind switch{5121=>1,5123=>2,5126=>4,_=>throw new InvalidDataException(Contracts.UiText.T("骨の影響の数の種類が分からない","Unknown component type for bone influences","Tipo de dato desconocido en las influencias de huesos","无法识别骨骼影响数据的类型","본 영향 데이터의 형식을 알 수 없습니다"))};
                var Content=Raw(Accessor,Bytes*4);
                for(var Index=0;Index<Count*4;Index++){
                    var Item=Content.Slice(Index*Bytes,Bytes);
                    Put(Index/4*Sets*4+Set*4+Index%4,Bytes switch{1=>Item[0],2=>BinaryPrimitives.ReadUInt16LittleEndian(Item),_=>BinaryPrimitives.ReadSingleLittleEndian(Item)});
                }
            }
            Read("JOINTS_",(At,Value)=>Joints[At]=(int)Value);
            Read("WEIGHTS_",(At,Value)=>Weights[At]=Value);
        }
        var Results=new[]{(Joints:new ushort[Count*4],Weights:new float[Count*4]),(Joints:new ushort[Count*4],Weights:new float[Count*4])};
        var Order=new int[Sets*4];
        for(var Vertex=0;Vertex<Count;Vertex++){
            var Start=Vertex*Sets*4;
            for(var Index=0;Index<Order.Length;Index++){Order[Index]=Start+Index;}
            Array.Sort(Order,(Left,Right)=>{
                var Result=Weights[Right].CompareTo(Weights[Left]);
                if(Result==0){Result=Left.CompareTo(Right);}
                return Result;
            });
            var Sum=0f;
            for(var Index=0;Index<Kept;Index++){Sum+=Weights[Order[Index]];}
            for(var Index=0;Index<Kept;Index++){
                var Weight=Weights[Order[Index]];
                if(Weight<=0){continue;}
                Results[Index/4].Joints[Vertex*4+Index%4]=(ushort)Joints[Order[Index]];
                Results[Index/4].Weights[Vertex*4+Index%4]=Weight/Sum;
            }
        }
        for(var Set=0;Set<Sets;Set++){
            if(Set>=Results.Length){
                Attributes.Remove("JOINTS_"+Set);
                Attributes.Remove("WEIGHTS_"+Set);
                continue;
            }
            Accessors.Add(new JsonObject{["bufferView"]=Append(MemoryMarshal.AsBytes(Results[Set].Joints.AsSpan())),["componentType"]=5123,["count"]=Count,["type"]="VEC4"});
            Attributes["JOINTS_"+Set]=Accessors.Count-1;
            Accessors.Add(new JsonObject{["bufferView"]=Append(MemoryMarshal.AsBytes(Results[Set].Weights.AsSpan())),["componentType"]=5126,["count"]=Count,["type"]="VEC4"});
            Attributes["WEIGHTS_"+Set]=Accessors.Count-1;
        }
    }
    private static Span<T> View<T>(JsonElement Root,int Accessor,Span<byte> Data)where T:unmanaged{
        var Info=Root.GetProperty("accessors")[Accessor];
        var View=Root.GetProperty("bufferViews")[Info.GetProperty("bufferView").GetInt32()];
        int Number(JsonElement Value,string Name){
            if(Value.TryGetProperty(Name,out var Found)){return Found.GetInt32();}
            return 0;
        }
        if(Number(View,"byteStride") is not 0 and var Stride&&Stride!=Marshal.SizeOf<T>()){throw new InvalidDataException(Contracts.UiText.T("間を空けた並びは直せない","Cannot convert interleaved data with gaps","No se pueden convertir datos intercalados con huecos","无法转换带间隔的数据排列","간격이 있는 데이터 배열은 변환할 수 없습니다"));}
        return MemoryMarshal.Cast<byte,T>(Data.Slice(Number(View,"byteOffset")+Number(Info,"byteOffset"),Info.GetProperty("count").GetInt32()*Marshal.SizeOf<T>()));
    }
}
