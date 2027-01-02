using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using AIGameEngine.Rendering;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>
/// UE の毛筋（tools/UnrealExport/GroomExport が書いた .groom）を、エンジンの毛筋（.cgehair）へ直す。
/// 毛は多すぎるので間引き、その分だけ太くして、見た目の濃さを保つ。太さ・本数・揺れるか・材質は、隣の表（<c>.毛筋.json</c>）に書く。
/// </summary>
internal static class Grooms{
    private const int Strands=6000;
    private const int Points=16;
    internal const string TableFile=".毛筋.json";
    /// <summary>直した毛の数、根元と先の太さ（m）、物理で揺れるか、束の材質（UE の場所。無ければ空）。</summary>
    internal readonly record struct Shape(int Count,double RootWidth,double TipWidth,bool Moves,string Material);
    private static readonly Dictionary<string,Shape?> Known=new(StringComparer.Ordinal);
    internal static Shape? Import(Source Source,Materials Materials,string Package){
        if(Known.TryGetValue(Package,out var Found)){return Found;}
        Shape? Result=null;
        if(File.Exists(Source.File(Package,".groom"))){Result=Convert(File.ReadAllBytes(Source.File(Package,".groom")),Source.AssetFile(Source.Asset(Package,".cgehair")));}
        if(Result is {} Made){
            var Material="";
            if(Made.Material.Length>0){Material=Materials.Import(Made.Material);}
            UnrealImport.Source.Write(Source.AssetFile(Source.Asset(Package,TableFile)),new JsonArray(Made.Count,Place.Round(Made.RootWidth),Place.Round(Made.TipWidth),Stiffness(Made),Material));
        }
        return Known[Package]=Result;
    }
    /// <summary>生えた形へ戻る強さ。UE で物理を切ってある毛（眉やまつ毛）は、まったく揺れない。</summary>
    internal static double Stiffness(Shape Shape){
        if(Shape.Moves){return 0.6;}
        return 1;
    }
    private static Shape? Convert(byte[] Bytes,string Target){
        var Reader=new BinaryReader(new MemoryStream(Bytes));
        if(!Reader.ReadBytes(4).AsSpan().SequenceEqual("CGRM"u8)||Reader.ReadInt32()!=2){throw new InvalidDataException(T("毛筋の書き出しの形が違います: ","Unexpected groom export format: ","Formato de exportación de cabello no esperado: ","毛发导出格式不正确: ","그룸 내보내기 형식이 다릅니다: ")+Target);}
        var Curves=new List<(int First,int Count)>();
        var (Moves,Material)=(false,"");
        foreach(var _ in Enumerable.Range(0,Reader.ReadInt32())){
            // 束が 2 つ以上あっても 1 つの形にするので、始めに見つかった材質を使う。
            var Name=Encoding.UTF8.GetString(Reader.ReadBytes(Reader.ReadInt32()));
            if(Material.Length==0){Material=Name;}
            Moves|=Reader.ReadByte()!=0;
            var Counts=new int[Reader.ReadInt32()];
            foreach(ref var Count in Counts.AsSpan()){Count=Reader.ReadInt32();}
            var Start=(int)Reader.BaseStream.Position;
            foreach(var Count in Counts){
                if(Count>1){Curves.Add((Start,Count));}
                Start+=Count*16;
            }
            Reader.BaseStream.Position=Start;
        }
        if(Curves.Count==0){return null;}
        // 始めの何本を取っても全体に散るように混ぜる。種は固定なので、何度直しても同じ物になる。
        var Random=new Random(20261225);
        for(var Index=Curves.Count-1;Index>0;Index--){
            var Other=Random.Next(Index+1);
            (Curves[Index],Curves[Other])=(Curves[Other],Curves[Index]);
        }
        var Kept=Math.Min(Curves.Count,Strands);
        var Positions=new Vector3[Kept*Points];
        var (Root,Tip)=(0.0,0.0);
        for(var Strand=0;Strand<Kept;Strand++){
            var (First,Count)=Curves[Strand];
            Root+=Number(Bytes,First+12);
            Tip+=Number(Bytes,First+(Count-1)*16+12);
            Spread(Bytes,First,Count,Positions.AsSpan(Strand*Points,Points));
        }
        // 半径（cm）の平均から太さ（m）へ。減らした割合だけ太くする。
        var Thicker=0.02*Curves.Count/Kept/Kept;
        Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        var Made=new HairStrands(Points,Positions).ToBytes();
        if(!File.Exists(Target)||!File.ReadAllBytes(Target).AsSpan().SequenceEqual(Made)){File.WriteAllBytes(Target,Made);}
        return new(Kept,Root*Thicker,Tip*Thicker,Moves,Material);
    }
    private static float Number(byte[] Bytes,int Place)=>BinaryPrimitives.ReadSingleLittleEndian(Bytes.AsSpan(Place));
    /// <summary>UE の軸の cm から、エンジンの軸の m へ。</summary>
    private static Vector3 Point(byte[] Bytes,int Place)=>new(Number(Bytes,Place)*0.01f,Number(Bytes,Place+8)*0.01f,Number(Bytes,Place+4)*-0.01f);
    /// <summary>毛の道のりを同じ長さに分けて、点を置き直す。</summary>
    private static void Spread(byte[] Bytes,int First,int Count,Span<Vector3> Result){
        var Line=new Vector3[Count];
        for(var Index=0;Index<Count;Index++){Line[Index]=Point(Bytes,First+Index*16);}
        var Length=0f;
        for(var Index=1;Index<Count;Index++){Length+=Vector3.Distance(Line[Index-1],Line[Index]);}
        var (Now,Passed)=(1,0f);
        for(var Index=0;Index<Result.Length;Index++){
            var Wanted=Length*Index/(Result.Length-1);
            var Piece=Vector3.Distance(Line[Now-1],Line[Now]);
            while(Now<Count-1&&Passed+Piece<Wanted){
                Passed+=Piece;
                Now++;
                Piece=Vector3.Distance(Line[Now-1],Line[Now]);
            }
            var Along=0f;
            if(Piece>0f){Along=Math.Clamp((Wanted-Passed)/Piece,0f,1f);}
            Result[Index]=Vector3.Lerp(Line[Now-1],Line[Now],Along);
        }
    }
}
