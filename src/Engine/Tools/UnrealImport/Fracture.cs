using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>
/// UE で割ってある物（Geometry Collection）。書き出しは、破片をたがいに離して並べた 1 つの形なので、破片ごとのノードに分けて元の場所へ戻す。
/// 破片が 2 つ以上なら壊れる物、1 つだけなら普通の形と凸の当たりにする。
/// </summary>
internal sealed class Fracture(Source Source,Materials Materials,Collision Hits){
    private const string Windows="AIGameEngine.Runtime.Windows.";
    private const string Destructible="AIGameEngine.Destruction.Destructible";
    /// <param name="Tops">いちばん上のまとまりの数。破片の数と同じなら、まとまりは無い。</param>
    private sealed record Cut(string Model,string Name,int Pieces,int Tops,int Levels,double[] Damage,double Mass,int[] Slots);
    private readonly Dictionary<string,Cut?> Known=new(StringComparer.Ordinal);
    internal void Write(Part Part,Pieces Result){
        var Path_=UnrealText.Reference(Part.Value("RestCollection"));
        if(Path_ is null){return;}
        var Package=UnrealImport.Source.Package(Path_);
        if(!this.Known.TryGetValue(Package,out var Item)){this.Known.Add(Package,Item=this.Read(Package));}
        if(Item is null){
            Source.Miss(T("割ってある形の書き出しが無い：","Missing fractured mesh export: ","Falta la exportación de la malla fracturada: ","缺少破碎网格导出：","파괴된 메시 내보내기가 없음: ")+Package);
            return;
        }
        var Paths=string.Join('|',Item.Slots.Select(Slot=>{
            if(Slot>=Part.Materials.Length){return "";}
            return Materials.Import(Part.Materials[Slot]);
        }));
        var Asset="Assets/Destruction/"+Item.Name+".cgefracture";
        if(Item.Pieces==1){
            Asset=UnrealImport.Source.Asset(Package,".collision.json");
            Result.Add(Windows+"StaticMesh",new(){["AssetPath"]=Item.Model});
            if(Paths.Trim('|').Length>0){Result.Add(Windows+"MeshMaterials",new(){["Paths"]=Paths});}
        }
        var Shape="Compound";
        if(Item.Pieces==1){Shape="ConvexAsset";}
        if(!Hits.WriteCut(Part,Result,Shape,Asset,Item.Mass)||Item.Pieces==1){return;}
        var Threshold=UnrealText.Number(Part.Value("DamageThreshold(0)"),Item.Damage[0]);
        var Next=UnrealText.Number(Part.Value("DamageThreshold(1)"),Item.Damage.ElementAtOrDefault(1));
        // UE は、下の段の値が無ければ、上の段の値をそのまま使う。
        var Ratio=1.0;
        if(Next>0&&Threshold>0){Ratio=Next/Threshold;}
        var Spread=UnrealText.Struct(Part.Value("DamagePropagationData"));
        var Passed=0.0;
        if(UnrealText.Bool(Spread.GetValueOrDefault("bEnabled"),false)){Passed=Math.Clamp(UnrealText.Number(Spread.GetValueOrDefault("ShockDamagePropagationFactor"),0.5),0,1);}
        Result.Add(Destructible,new(){
            ["FractureAsset"]=Item.Name,["PreCut"]=true,["SourceMesh"]=Item.Model,["Materials"]=Paths,["ClusterCount"]=Item.Tops,["ClusterLevels"]=Item.Levels,["Anchor"]="None",
            ["Density"]=Place.Round(Item.Mass/Math.Max(this.Volumes[Package],1e-9)),
            // UE のひずみは kg·cm/s、エンジンは N·s。
            ["BreakStrain"]=Place.Round(Math.Max(Threshold*0.01,0.001)),["ClusterStrengthScale"]=Place.Round(Ratio),["DamagePropagation"]=Place.Round(Passed),
            // UE は、1 回の衝撃ごとに比べ、壊れた破片を消さない。
            ["StrainDecay"]=60,["FragmentBudget"]=0,["FragmentLifetime"]=0,
        });
    }
    private readonly Dictionary<string,double> Volumes=new(StringComparer.Ordinal);
    private Cut? Read(string Package){
        var (From,Info)=(Source.File(Package,".glb"),Source.File(Package,".collection.json"));
        if(!File.Exists(From)||!File.Exists(Info)){return null;}
        using var Document=JsonDocument.Parse(File.ReadAllText(Info));
        var Root=Document.RootElement;
        var (Pieces,Primitives)=Split(File.ReadAllBytes(From),Root.GetProperty("side").GetInt32(),Root.GetProperty("spacing").GetDouble()*0.01);
        if(Pieces.Count==0){return null;}
        var Asset=UnrealImport.Source.Asset(Package,".glb");
        var To=Source.AssetFile(Asset);
        var Written=Build(Pieces,Primitives);
        Glb.Repair(Written);
        Directory.CreateDirectory(Path.GetDirectoryName(To)!);
        if(!File.Exists(To)||!File.ReadAllBytes(To).AsSpan().SequenceEqual(Written)){File.WriteAllBytes(To,Written);}
        var Volume=Pieces.Values.Sum(static Item=>Item.Volume);
        this.Volumes.Add(Package,Volume);
        if(Pieces.Count==1){
            var Points=Pieces.Values.First().Points.Distinct().SelectMany(static Item=>new[]{(double)Item.X,Item.Y,-Item.Z}).Select(Place.Round);
            UnrealImport.Source.Write(Source.AssetFile(UnrealImport.Source.Asset(Package,".collision.json")),new JsonObject{["convex"]=new JsonArray(new JsonObject{["vertices"]=new JsonArray([.. Points])})});
        }
        static double Number(JsonElement Root,string Name,double Fallback){
            if(Root.TryGetProperty(Name,out var Value)&&double.TryParse(Value.ToString(),CultureInfo.InvariantCulture,out var Result)){return Result;}
            return Fallback;
        }
        double[] Damage=[.. Root.GetProperty("damage_threshold").GetString()!.Trim('[',']').Split(',',StringSplitOptions.RemoveEmptyEntries).Select(static Item=>double.Parse(Item,CultureInfo.InvariantCulture))];
        if(Damage.Length==0){Damage=[500000];}
        // 段の数は、いちばん深い破片まで。破片どうしの間には、まとまりが「深さ−1」段ある。
        var Levels=Root.GetProperty("levels").EnumerateArray().Select(static Item=>Item.GetInt32()).ToArray();
        var Depth=Levels.Max();
        var Tops=Pieces.Count;
        if(Depth>1){Tops=Math.Clamp(Levels.Count(static Level=>Level==1),2,Pieces.Count);}
        var Mass=Number(Root,"mass",2500);
        if(Root.TryGetProperty("mass_as_density",out var ByDensity)&&ByDensity.ToString()=="True"){Mass*=Volume;}
        return new(Asset,Package[(Package.LastIndexOf('/')+1)..],Pieces.Count,Tops,Math.Clamp(Depth-1,1,4),Damage,Mass,SlotsOf(Root,Primitives));
    }
    /// <summary>形の部分ごとの、UE の材質の番号。UE は、同じ材質の番号を 1 つの部分にまとめることがある。</summary>
    private static int[] SlotsOf(JsonElement Root,int Primitives){
        var Names=Root.GetProperty("materials").EnumerateArray().Select(static Item=>Item.ToString()).ToArray();
        if(Names.Length==Primitives){return [.. Enumerable.Range(0,Primitives)];}
        var Firsts=Names.Distinct().Select(Name=>Array.IndexOf(Names,Name)).ToArray();
        if(Firsts.Length>=Primitives){return [.. Firsts.Take(Primitives)];}
        return [.. Enumerable.Range(0,Primitives)];
    }
    /// <summary>破片 1 つの、材質ごとの頂点（属性の名前から中身）と三角形。</summary>
    private sealed class Piece{
        internal SortedDictionary<int,(Dictionary<int,uint> Numbers,List<int> Vertices,List<uint> Indices,JsonObject Attributes,Func<string,int,byte[]> Read,Dictionary<string,JsonNode> Kinds)> Parts{get;}=[];
        internal List<(float X,float Y,float Z)> Points{get;}=[];
        internal double Volume;
        internal double[] Offset=[0,0,0];
    }
    private static (SortedDictionary<long,Piece> Pieces,int Primitives) Split(byte[] Bytes,int Side,double Spacing){
        var JsonLength=BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(12));
        var Root=JsonNode.Parse(Bytes.AsSpan(20,JsonLength))!.AsObject();
        var Data=20+JsonLength+8;
        var Pieces=new SortedDictionary<long,Piece>();
        var Primitives=Root["meshes"]!.AsArray().SelectMany(static Mesh=>Mesh!["primitives"]!.AsArray()).ToArray();
        byte[] Read(int Accessor,int Index){
            var Info=Root["accessors"]![Accessor]!;
            var View=Root["bufferViews"]![(int)Info["bufferView"]!]!;
            var Size=SizeOf(Info);
            var Start=Data+((int?)View["byteOffset"]??0)+((int?)Info["byteOffset"]??0)+Index*((int?)View["byteStride"]??Size);
            return Bytes[Start..(Start+Size)];
        }
        for(var Slot=0;Slot<Primitives.Length;Slot++){
            var Attributes=Primitives[Slot]!["attributes"]!.AsObject();
            var Position=(int)Attributes["POSITION"]!;
            (float X,float Y,float Z) At(int Index){
                var Value=Read(Position,Index);
                return (BinaryPrimitives.ReadSingleLittleEndian(Value),BinaryPrimitives.ReadSingleLittleEndian(Value.AsSpan(4)),BinaryPrimitives.ReadSingleLittleEndian(Value.AsSpan(8)));
            }
            var Count=(int)Root["accessors"]![Position]!["count"]!;
            Func<int,int> Corner=static Index=>Index;
            if(Primitives[Slot]!["indices"] is {} Indices){
                var Accessor=(int)Indices;
                Count=(int)Root["accessors"]![Accessor]!["count"]!;
                Corner=Index=>{
                    var Value=Read(Accessor,Index);
                    if(Value.Length==4){return BinaryPrimitives.ReadInt32LittleEndian(Value);}
                    if(Value.Length==2){return BinaryPrimitives.ReadUInt16LittleEndian(Value);}
                    return Value[0];
                };
            }
            var Kinds=Attributes.ToDictionary(static Pair=>Pair.Key,Pair=>Root["accessors"]![(int)Pair.Value!]!);
            for(var Triangle=0;Triangle+2<Count;Triangle+=3){
                int[] Corners=[Corner(Triangle),Corner(Triangle+1),Corner(Triangle+2)];
                // glb の並びは（UE の X、Z、Y）。格子の番号は X、Y、Z の順に進む。
                var First=At(Corners[0]);
                var (X,Y,Z)=((long)Math.Round(First.X/Spacing),(long)Math.Round(First.Z/Spacing),(long)Math.Round(First.Y/Spacing));
                var Number=X+Side*(Y+Side*Z);
                if(!Pieces.TryGetValue(Number,out var Piece)){Pieces.Add(Number,Piece=new(){Offset=[X*Spacing,Z*Spacing,Y*Spacing]});}
                if(!Piece.Parts.TryGetValue(Slot,out var Part)){Piece.Parts.Add(Slot,Part=(new(),[],[],Attributes,(Name,Index)=>Read((int)Attributes[Name]!,Index),Kinds));}
                var Places=new(double X,double Y,double Z)[3];
                for(var Index=0;Index<3;Index++){
                    var Vertex=At(Corners[Index]);
                    Places[Index]=(Vertex.X-Piece.Offset[0],Vertex.Y-Piece.Offset[1],Vertex.Z-Piece.Offset[2]);
                    if(!Part.Numbers.TryGetValue(Corners[Index],out var New)){
                        New=(uint)Part.Vertices.Count;
                        Part.Numbers.Add(Corners[Index],New);
                        Part.Vertices.Add(Corners[Index]);
                        Piece.Points.Add(((float)Places[Index].X,(float)Places[Index].Y,(float)Places[Index].Z));
                    }
                    Part.Indices.Add(New);
                }
                var (A,B,C)=(Places[0],Places[1],Places[2]);
                Piece.Volume+=(A.X*(B.Y*C.Z-B.Z*C.Y)+A.Y*(B.Z*C.X-B.X*C.Z)+A.Z*(B.X*C.Y-B.Y*C.X))/6;
            }
        }
        foreach(var Piece in Pieces.Values){Piece.Volume=Math.Abs(Piece.Volume);}
        return (Pieces,Primitives.Length);
    }
    private static int SizeOf(JsonNode Accessor){
        var Width=(int)Accessor["componentType"]! switch{5120 or 5121=>1,5122 or 5123=>2,_=>4};
        return Width*((string)Accessor["type"]! switch{"SCALAR"=>1,"VEC2"=>2,"VEC3"=>3,_=>4});
    }
    /// <summary>破片ごとのノードを持つ glb。ノードの名前は、並べる順が番号の順になるようにそろえる。材質の番号は、元の形の部分の番号。</summary>
    private static byte[] Build(SortedDictionary<long,Piece> Pieces,int Primitives){
        using var Data=new MemoryStream();
        var (Views,Accessors,Meshes,Nodes)=(new JsonArray(),new JsonArray(),new JsonArray(),new JsonArray());
        int Append(byte[] Content,JsonObject Accessor){
            while(Data.Length%4!=0){Data.WriteByte(0);}
            Views.Add((JsonNode)new JsonObject{["buffer"]=0,["byteOffset"]=Data.Length,["byteLength"]=Content.Length});
            Data.Write(Content);
            Accessor["bufferView"]=Views.Count-1;
            Accessors.Add((JsonNode)Accessor);
            return Accessors.Count-1;
        }
        foreach(var Piece in Pieces.Values){
            var Parts=new JsonArray();
            foreach(var (Slot,Part) in Piece.Parts){
                var Attributes=new JsonObject();
                foreach(var (Name,Kind) in Part.Kinds){
                    var Accessor=new JsonObject{["componentType"]=(int)Kind["componentType"]!,["count"]=Part.Vertices.Count,["type"]=(string)Kind["type"]!};
                    if((bool?)Kind["normalized"]==true){Accessor["normalized"]=true;}
                    var Content=Part.Vertices.SelectMany(Vertex=>Part.Read(Name,Vertex)).ToArray();
                    if(Name=="POSITION"){
                        var (Low,High)=(new float[]{float.MaxValue,float.MaxValue,float.MaxValue},new float[]{float.MinValue,float.MinValue,float.MinValue});
                        for(var Index=0;Index<Content.Length/4;Index++){
                            var At=Content.AsSpan(Index*4);
                            var Value=(float)(BinaryPrimitives.ReadSingleLittleEndian(At)-Piece.Offset[Index%3]);
                            BinaryPrimitives.WriteSingleLittleEndian(At,Value);
                            (Low[Index%3],High[Index%3])=(Math.Min(Low[Index%3],Value),Math.Max(High[Index%3],Value));
                        }
                        Accessor["min"]=new JsonArray([.. Low.Select(static Value=>(JsonNode)Value)]);
                        Accessor["max"]=new JsonArray([.. High.Select(static Value=>(JsonNode)Value)]);
                    }
                    Attributes[Name]=Append(Content,Accessor);
                }
                var Indices=new byte[Part.Indices.Count*4];
                for(var Index=0;Index<Part.Indices.Count;Index++){BinaryPrimitives.WriteUInt32LittleEndian(Indices.AsSpan(Index*4),Part.Indices[Index]);}
                Parts.Add((JsonNode)new JsonObject{["attributes"]=Attributes,["indices"]=Append(Indices,new(){["componentType"]=5125,["count"]=Part.Indices.Count,["type"]="SCALAR"}),["material"]=Slot});
            }
            Nodes.Add((JsonNode)new JsonObject{["name"]=$"piece{Nodes.Count:0000}",["mesh"]=Meshes.Count});
            Meshes.Add((JsonNode)new JsonObject{["primitives"]=Parts});
        }
        while(Data.Length%4!=0){Data.WriteByte(0);}
        var Root=new JsonObject{
            ["asset"]=new JsonObject{["version"]="2.0"},["scene"]=0,["scenes"]=new JsonArray(new JsonObject{["nodes"]=new JsonArray([.. Enumerable.Range(0,Nodes.Count).Select(static Index=>(JsonNode)Index)])}),
            ["nodes"]=Nodes,["meshes"]=Meshes,["accessors"]=Accessors,["bufferViews"]=Views,["buffers"]=new JsonArray(new JsonObject{["byteLength"]=Data.Length}),
            ["materials"]=new JsonArray([.. Enumerable.Range(0,Primitives).Select(static Index=>(JsonNode)new JsonObject{["name"]="slot"+Index})]),
        };
        var Text=Encoding.UTF8.GetBytes(Root.ToJsonString());
        var TextLength=(Text.Length+3)&~3;
        var Result=new byte[28+TextLength+Data.Length];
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
}
