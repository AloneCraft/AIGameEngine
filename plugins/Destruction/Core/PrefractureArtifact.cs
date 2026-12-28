using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

namespace AIGameEngine.Runtime.Physics;

/// <summary>
/// <c>.cgefracture</c> アーティファクト形式（L6、ADR-0078/M0113/M0124）。リトルエンディアンで、すべてのスカラーは16バイトの Q64.64
/// <see cref="LogicalScalar"/>、文字列は7ビット長付き UTF-8。バージョン3（<c>CGEFRAC3</c>）は、ソースハッシュ、シード、密度、面積あたりの強度、破片数、
/// クラスターの段数（int32、1〜<see cref="PrefractureCookSettings.MaximumClusterLevels"/>）に続き、各破片のインデックス、形状 ID、中心、質量、ボロノイサイト、
/// 各段のクラスター番号（最上位から）、頂点、インデックス、三角形ごとの材質スロット1バイトを格納し、その後にボンド（最初、2番目、面積、強度）を格納する。
/// 作り直せる生成物なので、読み書きともバージョン3だけを扱い、旧版は拒否して cook し直す（ADR-0098 §5 の C）。読み込み時に切り詰め、末尾の余分なデータ、
/// 範囲外の値、非正規形式を検出した場合は例外を投げずに拒否する。
/// </summary>
public static class PrefractureArtifact {
    private static ReadOnlySpan<byte>Magic=>"CGEFRAC4"u8;
    private static readonly UTF8Encoding StrictUtf8=new(false,true);
    /// <summary><see cref="Write"/> が書き込み、<see cref="TryRead(Stream,out PrefractureAsset?,out string)"/> が読むただ一つのバージョン。</summary>
    public const int Version=4;
    /// <summary>このビルドの数値プロファイル識別子。異なる数値プロファイルで生成されたバイナリの誤読み込みを防ぐ。</summary>
    public static string CurrentNumericProfileId=>LogicalNumericProfileId();
    private static string LogicalNumericProfileId(){
#if CGE_FIXED_192
        return "Logical192";
#elif CGE_FIXED_64
        return "Logical64";
#elif CGE_NUMERIC_FLOAT
        return "LogicalFloat";
#elif CGE_NUMERIC_DOUBLE
        return "LogicalDouble";
#else
        return "Logical128";
#endif
    }
    private const int MaximumStringBytes=4096;
    internal const int MaximumFragments=1024;
    private const int MaximumVerticesPerFragment=65_536;
    private const int MaximumIndicesPerFragment=1_000_000;

    public static void Write(Stream Output,PrefractureAsset Asset){
        ArgumentNullException.ThrowIfNull(Output);
        ArgumentNullException.ThrowIfNull(Asset);
        if(string.IsNullOrWhiteSpace(Asset.SourceHash)||!Asset.IsCanonicalArtifact()
            ||Asset.Fragments.Count is <2 or >MaximumFragments
            ||Asset.Sites.Count!=Asset.Fragments.Count||Asset.Clusters.Count!=Asset.Fragments.Count){
            throw new ArgumentException("Prefracture asset is not canonical.",nameof(Asset));
        }
        if(Asset.ClusterLevelCount is <1 or >PrefractureCookSettings.MaximumClusterLevels){ throw new ArgumentException("Prefracture asset has an unsupported number of cluster levels.",nameof(Asset)); }
        using BinaryWriter Writer=new(Output,Encoding.UTF8,true);
        Writer.Write(Magic);
        Writer.Write(Version);
        Writer.Write(CurrentNumericProfileId);
        Writer.Write(Asset.SourceHash);
        Writer.Write(Asset.Seed);
        WriteScalar(Writer,Asset.Density);
        WriteScalar(Writer,Asset.BondStrengthPerArea);
        Writer.Write(Asset.Fragments.Count);
        Writer.Write(Asset.ClusterLevelCount);
        for(var Index=0;Index<Asset.Fragments.Count;Index++){
            var Fragment=Asset.Fragments[Index];
            var Mesh=Asset.Meshes[Index];
            Writer.Write(Fragment.Index);
            Writer.Write(Fragment.ShapeId);
            WriteVector(Writer,Fragment.LocalCenter);
            WriteScalar(Writer,Fragment.Mass);
            WriteVector(Writer,Asset.Sites[Index]);
            for(var Level=0;Level<Asset.ClusterLevelCount;Level++){ Writer.Write(Asset.ClusterOf(Index,Level)); }
            Writer.Write(Mesh.Vertices.Count);
            foreach(var Vertex in Mesh.Vertices){ WriteVector(Writer,Vertex); }
            Writer.Write(Mesh.Indices.Count);
            foreach(var MeshIndex in Mesh.Indices){ Writer.Write(MeshIndex); }
            foreach(var Slot in Mesh.Slots){ Writer.Write(Slot); }
        }
        Writer.Write(Asset.Bonds.Count);
        foreach(var Bond in Asset.Bonds){
            Writer.Write(Bond.FirstFragment);
            Writer.Write(Bond.SecondFragment);
            WriteScalar(Writer,Bond.Area);
            WriteScalar(Writer,Bond.Strength);
        }
    }

    /// <summary><see cref="Write"/> が書き込むバイト列。同じアセットからは常に同じバイト列が得られる。</summary>
    public static byte[]ToBytes(PrefractureAsset Asset){
        using MemoryStream Stream=new();
        Write(Stream,Asset);
        return Stream.ToArray();
    }

    public static bool TryRead(Stream Input,out PrefractureAsset?Asset,out string Error){
        ArgumentNullException.ThrowIfNull(Input);
        Asset=null;
        Error=string.Empty;
        try {
            Span<byte>MagicBytes=stackalloc byte[Magic.Length];
            Input.ReadExactly(MagicBytes);
            if(!MagicBytes.SequenceEqual(Magic)){ throw new InvalidDataException(); }
            using BinaryReader Reader=new(Input,Encoding.UTF8,true);
            if(Reader.ReadInt32()!=Version){ throw new InvalidDataException(); }
            var ProfileId=ReadString(Reader);
            if(!string.Equals(ProfileId,CurrentNumericProfileId,StringComparison.Ordinal)){
                Error=$"Prefracture artifact numeric profile mismatch: expected '{CurrentNumericProfileId}', got '{ProfileId}'.";
                return false;
            }
            var SourceHash=ReadString(Reader);
            if(string.IsNullOrWhiteSpace(SourceHash)){ throw new InvalidDataException(); }
            var Seed=Reader.ReadInt32();
            var Density=ReadScalar(Reader);
            var StrengthPerArea=ReadScalar(Reader);
            if(Density<LogicalScalar.Zero||StrengthPerArea<LogicalScalar.Zero){ throw new InvalidDataException(); }
            var FragmentCount=ReadCount(Reader,2,MaximumFragments);
            var Levels=ReadCount(Reader,1,PrefractureCookSettings.MaximumClusterLevels);
            var SubClusters=new int[Levels-1][];
            for(var Level=0;Level<SubClusters.Length;Level++){ SubClusters[Level]=new int[FragmentCount]; }
            var Fragments=new FractureFragment[FragmentCount];
            var Meshes=new FractureMesh[FragmentCount];
            var Shapes=new PhysicsShapeAsset[FragmentCount];
            var Sites=new Logical.Vector3[FragmentCount];
            var Clusters=new int[FragmentCount];
            for(var FragmentIndex=0;FragmentIndex<FragmentCount;FragmentIndex++){
                if(Reader.ReadInt32()!=FragmentIndex){ throw new InvalidDataException(); }
                var ShapeId=ReadString(Reader);
                var Center=ReadVector(Reader);
                var Mass=ReadScalar(Reader);
                if(Mass<=LogicalScalar.Zero){ throw new InvalidDataException(); }
                Sites[FragmentIndex]=ReadVector(Reader);
                Clusters[FragmentIndex]=Reader.ReadInt32();
                foreach(var Level in SubClusters){ Level[FragmentIndex]=Reader.ReadInt32(); }
                var VertexCount=ReadCount(Reader,4,MaximumVerticesPerFragment);
                var Vertices=new Logical.Vector3[VertexCount];
                for(var VertexIndex=0;VertexIndex<VertexCount;VertexIndex++){ Vertices[VertexIndex]=ReadVector(Reader); }
                var IndexCount=ReadCount(Reader,12,MaximumIndicesPerFragment);
                if(IndexCount%3!=0){ throw new InvalidDataException(); }
                var Indices=new int[IndexCount];
                for(var MeshIndex=0;MeshIndex<IndexCount;MeshIndex++){ Indices[MeshIndex]=Reader.ReadInt32(); }
                var Slots=Reader.ReadBytes(IndexCount/3);
                if(Slots.Length!=IndexCount/3){ throw new EndOfStreamException(); }
                var Mesh=new FractureMesh(Vertices,Indices,Slots);
                if(!Mesh.IsClosedManifold()){ throw new InvalidDataException(); }
                Fragments[FragmentIndex]=new FractureFragment(FragmentIndex,ShapeId,Center,Mass);
                Meshes[FragmentIndex]=Mesh;
                Shapes[FragmentIndex]=PhysicsShapeAsset.CreateConvexPolyhedron(ShapeId,Vertices,Indices);
            }
            var MaximumBonds=checked(FragmentCount*(FragmentCount-1)/2);
            var BondCount=ReadCount(Reader,0,MaximumBonds);
            var Bonds=new FractureBond[BondCount];
            for(var BondIndex=0;BondIndex<BondCount;BondIndex++){
                var First=Reader.ReadInt32();
                var Second=Reader.ReadInt32();
                var Area=ReadScalar(Reader);
                Bonds[BondIndex]=new FractureBond(First,Second,ReadScalar(Reader),Area);
            }
            PrefractureAsset Candidate=new(){
                SourceHash=SourceHash,Seed=Seed,Fragments=Fragments,Bonds=Bonds,
                Meshes=Meshes,CollisionShapes=Shapes,Sites=Sites,Clusters=Clusters,SubClusters=SubClusters,
                Density=Density,BondStrengthPerArea=StrengthPerArea,
            };
            if(!Candidate.IsCanonicalArtifact()||Input.ReadByte()!=-1){ throw new InvalidDataException(); }
            Asset=Candidate;
            return true;
        }
        catch(Exception Exception)when(Exception is EndOfStreamException or IOException or InvalidDataException
            or DecoderFallbackException or ArgumentException or OverflowException){
            Asset=null;
            Error="Prefracture artifact is truncated, malformed, or non-canonical.";
            return false;
        }
    }

    /// <summary><paramref name="Bytes"/> を読み込む（<see cref="TryRead(Stream,out PrefractureAsset?,out string)"/> を参照）。</summary>
    public static bool TryRead(byte[]Bytes,out PrefractureAsset?Asset,out string Error){
        ArgumentNullException.ThrowIfNull(Bytes);
        using MemoryStream Stream=new(Bytes,false);
        return TryRead(Stream,out Asset,out Error);
    }

    private static int ReadCount(BinaryReader Reader,int Minimum,int Maximum){
        int Count=Reader.ReadInt32();
        return Count>=Minimum&&Count<=Maximum?Count:throw new InvalidDataException();
    }

    private static string ReadString(BinaryReader Reader){
        int Length=Reader.Read7BitEncodedInt();
        if(Length is <1 or >MaximumStringBytes){ throw new InvalidDataException(); }
        byte[]Bytes=Reader.ReadBytes(Length);
        if(Bytes.Length!=Length){ throw new EndOfStreamException(); }
        return StrictUtf8.GetString(Bytes);
    }

    private static void WriteVector(BinaryWriter Writer,in Logical.Vector3 Value){
        WriteScalar(Writer,Value.R);
        WriteScalar(Writer,Value.U);
        WriteScalar(Writer,Value.F);
    }

    private static Logical.Vector3 ReadVector(BinaryReader Reader)=>
        new(ReadScalar(Reader),ReadScalar(Reader),ReadScalar(Reader));

    private static void WriteScalar(BinaryWriter Writer,LogicalScalar Value){
        Span<byte>Bytes=stackalloc byte[LogicalScalar.SerializedSize];
        Value.WriteLittleEndian(Bytes);
        Writer.Write(Bytes);
    }

    private static LogicalScalar ReadScalar(BinaryReader Reader){
        Span<byte>Bytes=stackalloc byte[LogicalScalar.SerializedSize];
        Reader.ReadExactly(Bytes);
        return LogicalScalar.TryReadLittleEndian(Bytes,out LogicalScalar Value)
            ?Value:throw new InvalidDataException();
    }
}

