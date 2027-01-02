using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Particles;
/// <summary>
/// 粒の計算が中身を読む素材（形、画像、向きの箱）を、ゲームの <c>粒の材料</c> がそのまま読める並びにして <c>.cgeparticle</c> に書く。
/// 始めの 4 文字が種類（MESH、IMAG、FLOW）。位置は UE の軸の cm。画像の色は、直す前の明るさ（線形）。
/// </summary>
internal sealed class Supplies(Source Source){
    internal const string Extension=".cgeparticle";
    /// <summary>書いた物の数と、書き出しが無くて直せなかった物。</summary>
    internal int Count{get;private set;}
    internal readonly SortedSet<string> Lacking=new(StringComparer.Ordinal);
    private readonly HashSet<string> Seen=new(StringComparer.Ordinal);
    internal void Write(string Package){
        if(!this.Seen.Add(Package)){return;}
        var To=Source.AssetFile(UnrealImport.Source.Asset(Package,Extension));
        foreach(var (From,Make) in new(string,Action<string,BinaryWriter>)[]{(".glb",Mesh),(".png",Image),(".flow.json",Flow)}){
            var File_=Source.File(Package,From);
            if(!File.Exists(File_)){continue;}
            Directory.CreateDirectory(Path.GetDirectoryName(To)!);
            using(var Output=new BinaryWriter(File.Create(To))){Make(File_,Output);}
            this.Count++;
            return;
        }
        this.Lacking.Add(Package);
    }
    private static void Kind(BinaryWriter To,string Name)=>To.Write(Encoding.ASCII.GetBytes(Name));
    private static void Mesh(string From,BinaryWriter To){
        var Bytes=File.ReadAllBytes(From);
        var Length=BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(12));
        var Root=JsonNode.Parse(Bytes.AsSpan(20,Length))!;
        var Data=28+Length;
        // 部品の値を、小数の並びとして読む。
        float[] Numbers(int Accessor,int Width){
            var Item=Root["accessors"]![Accessor]!;
            var View=Root["bufferViews"]![Item["bufferView"]!.GetValue<int>()]!;
            var Type=Item["componentType"]!.GetValue<int>();
            var Size=Type switch{5120 or 5121=>1,5122 or 5123=>2,_=>4};
            var Own=Item["type"]!.GetValue<string>() switch{"SCALAR"=>1,"VEC2"=>2,"VEC3"=>3,_=>4};
            var Step=View["byteStride"]?.GetValue<int>()??Size*Own;
            var Start=Data+(View["byteOffset"]?.GetValue<int>()??0)+(Item["byteOffset"]?.GetValue<int>()??0);
            var Result=new float[Item["count"]!.GetValue<int>()*Width];
            for(var Index=0;Index<Result.Length;Index++){
                var (Row,Column)=(Index/Width,Index%Width);
                Result[Index]=1f;
                if(Column>=Own){continue;}
                var At=Bytes.AsSpan(Start+Row*Step+Column*Size);
                Result[Index]=Type switch{5121=>At[0]/255f,5123=>BinaryPrimitives.ReadUInt16LittleEndian(At)/65535f,_=>BinaryPrimitives.ReadSingleLittleEndian(At)};
            }
            return Result;
        }
        int[] Indices(int Accessor){
            var Item=Root["accessors"]![Accessor]!;
            var Start=Data+(Root["bufferViews"]![Item["bufferView"]!.GetValue<int>()]!["byteOffset"]?.GetValue<int>()??0)+(Item["byteOffset"]?.GetValue<int>()??0);
            var Result=new int[Item["count"]!.GetValue<int>()];
            for(var Index=0;Index<Result.Length;Index++){
                Result[Index]=Item["componentType"]!.GetValue<int>() switch{
                    5121=>Bytes[Start+Index],5123=>BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(Start+Index*2)),_=>BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(Start+Index*4)),
                };
            }
            return Result;
        }
        List<float> Positions=[],Normals=[],Tangents=[],Colors=[],First=[],Second=[];
        List<int> Triangles=[];
        // 同じ形の 2 つめ以降は、遠くで使う粗い形なので読まない。
        foreach(var Part in Root["meshes"]![0]!["primitives"]!.AsArray()){
            var Fields=Part!["attributes"]!;
            int? Of(string Name)=>Fields[Name]?.GetValue<int>();
            var Base=Positions.Count/3;
            Triangles.AddRange(Indices(Part["indices"]!.GetValue<int>()).Select(Index=>Index+Base));
            var Place=Numbers(Of("POSITION")!.Value,3);
            Positions.AddRange(Place);
            void Add(List<float> List,string Name,int Width,float Else){
                if(Of(Name) is{} Found){List.AddRange(Numbers(Found,Width));}else{List.AddRange(Enumerable.Repeat(Else,Place.Length/3*Width));}
            }
            Add(Normals,"NORMAL",3,0f);
            Add(Colors,"COLOR_0",4,1f);
            Add(First,"TEXCOORD_0",2,0f);
            Add(Second,"TEXCOORD_1",2,0f);
            if(Of("TANGENT") is{} Side){Tangents.AddRange(Numbers(Side,4).Where(static (_,Index)=>Index%4<3));}else{Tangents.AddRange(Enumerable.Repeat(0f,Place.Length));}
        }
        Kind(To,"MESH");
        To.Write(Positions.Count/3);
        To.Write(Triangles.Count);
        // glTF の (x,y,z) は、UE の (x,z,y)。長さは m。
        void Turned(List<float> List,float Scale){
            for(var Index=0;Index<List.Count;Index+=3){
                To.Write(List[Index]*Scale);
                To.Write(List[Index+2]*Scale);
                To.Write(List[Index+1]*Scale);
            }
        }
        Turned(Positions,100f);
        Turned(Normals,1f);
        Turned(Tangents,1f);
        foreach(var Value in Colors.Concat(First).Concat(Second)){To.Write(Value);}
        foreach(var Index in Triangles){To.Write(Index);}
    }
    private static float Linear(byte Value){
        var Level=Value/255f;
        if(Level<=0.04045f){return Level/12.92f;}
        return MathF.Pow((Level+0.055f)/1.055f,2.4f);
    }
    private static void Image(string From,BinaryWriter To){
        var (Width,Height,Pixels)=Pixels_(File.ReadAllBytes(From));
        // 色の画像か、値の画像か。書いていなければ、UE の既定と同じ色の画像。
        var Facts=Path.ChangeExtension(From,".image.json");
        var Srgb=!File.Exists(Facts)||JsonNode.Parse(File.ReadAllText(Facts))!["srgb"]!.GetValue<bool>();
        Kind(To,"IMAG");
        foreach(var Size in new[]{Width,Height,1}){To.Write(Size);}
        for(var Index=0;Index<Pixels.Length;Index++){
            var Value=Pixels[Index]/255f;
            if(Srgb&&Index%4<3){Value=Linear(Pixels[Index]);}
            To.Write((Half)Value);
        }
    }
    /// <summary>1 色 8 ビットの PNG を、赤緑青と不透明さの並びにする。</summary>
    private static (int Width,int Height,byte[] Pixels) Pixels_(byte[] Bytes){
        var (Width,Height)=(BinaryPrimitives.ReadInt32BigEndian(Bytes.AsSpan(16)),BinaryPrimitives.ReadInt32BigEndian(Bytes.AsSpan(20)));
        var Channels=Bytes[25] switch{0=>1,2=>3,4=>2,6=>4,_=>0};
        if(Bytes[24]!=8||Channels==0||Bytes[28]!=0){throw new FormatException(T("読めない種類の PNG","Unsupported PNG type","Tipo de PNG no admitido","无法读取的 PNG 类型","읽을 수 없는 종류의 PNG"));}
        using var Packed=new MemoryStream();
        for(var At=8;At<Bytes.Length;){
            var Length=BinaryPrimitives.ReadInt32BigEndian(Bytes.AsSpan(At));
            if(Encoding.ASCII.GetString(Bytes,At+4,4)=="IDAT"){Packed.Write(Bytes,At+8,Length);}
            At+=Length+12;
        }
        Packed.Position=0;
        using var Open=new ZLibStream(Packed,CompressionMode.Decompress);
        var Line=Width*Channels;
        var (Now,Before,Result)=(new byte[Line],new byte[Line],new byte[Width*Height*4]);
        for(var Y=0;Y<Height;Y++){
            var Filter=Open.ReadByte();
            Open.ReadExactly(Now);
            for(var X=0;X<Line;X++){
                var (Left,Up,Corner)=(0,(int)Before[X],0);
                if(X>=Channels){(Left,Corner)=(Now[X-Channels],Before[X-Channels]);}
                var Guess=Left+Up-Corner;
                var (A,B,C)=(Math.Abs(Guess-Left),Math.Abs(Guess-Up),Math.Abs(Guess-Corner));
                var Near=Corner;
                if(A<=B&&A<=C){Near=Left;}else if(B<=C){Near=Up;}
                Now[X]+=(byte)(Filter switch{1=>Left,2=>Up,3=>(Left+Up)/2,4=>Near,_=>0});
            }
            for(var X=0;X<Width;X++){
                var From=Now.AsSpan(X*Channels,Channels);
                var Target=Result.AsSpan((Y*Width+X)*4,4);
                Target[3]=255;
                if(Channels<3){Target[..3].Fill(From[0]);}else{From[..3].CopyTo(Target);}
                if(Channels is 2 or 4){Target[3]=From[^1];}
            }
            (Now,Before)=(Before,Now);
        }
        return (Width,Height,Result);
    }
    private static void Flow(string From,BinaryWriter To){
        var Item=JsonNode.Parse(File.ReadAllText(From))!;
        Kind(To,"FLOW");
        foreach(var Size in Item["size"]!.AsArray()){To.Write(Size!.GetValue<int>());}
        foreach(var Edge in Item["min"]!.AsArray().Concat(Item["max"]!.AsArray())){To.Write((float)Edge!.GetValue<double>());}
        To.Write(Item["cpu"]!.GetValue<bool>());
        To.Write(System.Convert.FromBase64String(Item["half4"]!.GetValue<string>()));
    }
}
