using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

namespace AIGameEngine.Runtime.Physics;

/// <summary>
/// 閉じた凸形状の元形状を分割する方法（ADR-0078/M0113）。<see cref="ClusterCount"/> は破片をまとめる最上位クラスターの数。0 なら √
/// <see cref="FragmentCount"/> に最も近い整数を選び、1 なら階層を作らない。<see cref="ClusterLevels"/>（M0124、1～4、UE Geometry
///  Collection の階層）は、各階層のクラスターをそれぞれ、含まれる破片数の平方根に最も近い数の連結クラスターに順次分割する。2 なら、大きな塊に分かれた後、それぞれが小さな塊に分かれ、最後に
/// 破片になる。
/// </summary>
public readonly record struct PrefractureCookSettings(
    int FragmentCount,int Seed,LogicalScalar Density,LogicalScalar BondStrengthPerArea,int ClusterCount=0,int ClusterLevels=1){
    /// <summary>調理処理が作成するクラスター階層の最大段数。</summary>
    public const int MaximumClusterLevels=4;
}

public sealed class FractureMesh {
    /// <summary>元形状の表面にある三角形の材質スロット。</summary>
    public const byte OuterSlot=0;
    /// <summary>ボロノイ分割面（元形状の内側、UE の interior material）にある三角形の材質スロット。</summary>
    public const byte InteriorSlot=1;
    private struct EdgeUse {
        internal int Count;
        internal int OrientationBalance;
        internal int FirstTriangle;
        internal int SecondTriangle;
    }

    private readonly Logical.Vector3[]VertexStorage;
    private readonly int[]IndexStorage;
    private readonly byte[]SlotStorage;

    internal FractureMesh(IReadOnlyList<Logical.Vector3>Vertices,IReadOnlyList<int>Indices,IReadOnlyList<byte>?Slots=null){
        ArgumentNullException.ThrowIfNull(Vertices);
        ArgumentNullException.ThrowIfNull(Indices);
        if(Vertices.Count<4||Indices.Count<12||Indices.Count%3!=0){
            throw new ArgumentException("A fracture mesh must contain a closed triangulated volume.");
        }
        this.VertexStorage=Vertices.ToArray();
        this.IndexStorage=Indices.ToArray();
        this.SlotStorage=Slots is null?new byte[this.IndexStorage.Length/3]:Slots.ToArray();
        if(this.SlotStorage.Length!=this.IndexStorage.Length/3||this.SlotStorage.Any(static Slot=>Slot>InteriorSlot)){
            throw new ArgumentException("A fracture mesh needs one known material slot per triangle.",nameof(Slots));
        }
        for(int Index=0;Index<this.IndexStorage.Length;Index++){
            if((uint)this.IndexStorage[Index]>=(uint)this.VertexStorage.Length){
                throw new ArgumentOutOfRangeException(nameof(Indices));
            }
        }
    }

    public IReadOnlyList<Logical.Vector3>Vertices=>this.VertexStorage;
    public IReadOnlyList<int>Indices=>this.IndexStorage;
    /// <summary>各三角形の材質スロット（<see cref="OuterSlot"/> または <see cref="InteriorSlot"/>）。</summary>
    public IReadOnlyList<byte>Slots=>this.SlotStorage;
    /// <summary>三角形が囲む符号付き体積（m³）。頂点の巻き順が外向きなら正。</summary>
    public LogicalScalar SignedVolume(){
        var SixVolume=LogicalScalar.Zero;
        for(var Index=0;Index<this.IndexStorage.Length;Index+=3){
            SixVolume+=Logical.Vector3.Dot(this.VertexStorage[this.IndexStorage[Index]],Logical.Vector3.Cross(this.VertexStorage[this.IndexStorage[Index+1]],this.VertexStorage[this.IndexStorage[Index+2]]));
        }
        return SixVolume/LogicalScalar.FromInt64(6);
    }

    public bool IsClosedManifold(){
        return this.TryGetTopologyError(out _);
    }

    internal bool TryGetTopologyError(out string Error){
        Dictionary<(int First,int Second),EdgeUse>Edges=[];
        bool[]Referenced=new bool[this.VertexStorage.Length];
        int TriangleCount=this.IndexStorage.Length/3;
        for(int Index=0;Index<this.IndexStorage.Length;Index+=3){
            int A=this.IndexStorage[Index];
            int B=this.IndexStorage[Index+1];
            int C=this.IndexStorage[Index+2];
            if(A==B||B==C||C==A){
                Error=$"triangle {Index/3} is degenerate ({A},{B},{C})";
                return false;
            }
            if(Logical.Vector3.Cross(
                this.VertexStorage[B]-this.VertexStorage[A],
                this.VertexStorage[C]-this.VertexStorage[A]).LengthSquared.IsZero){
                Error=$"triangle {Index/3} has zero area";
                return false;
            }
            Referenced[A]=true;
            Referenced[B]=true;
            Referenced[C]=true;
            int Triangle=Index/3;
            AddEdge(Edges,A,B,Triangle);
            AddEdge(Edges,B,C,Triangle);
            AddEdge(Edges,C,A,Triangle);
        }
        for(int Index=0;Index<Referenced.Length;Index++){
            if(Referenced[Index]){ continue; }
            Error=$"vertex {Index} is not referenced";
            return false;
        }
        int[]Parents=new int[TriangleCount];
        for(int Index=0;Index<Parents.Length;Index++){ Parents[Index]=Index; }
        foreach(KeyValuePair<(int First,int Second),EdgeUse>Edge in Edges){
            EdgeUse Use=Edge.Value;
            if(Use.Count!=2){
                Error=$"edge ({Edge.Key.First},{Edge.Key.Second}) is shared {Use.Count} time(s)";
                return false;
            }
            if(Use.OrientationBalance!=0){
                Error=$"edge ({Edge.Key.First},{Edge.Key.Second}) has inconsistent winding";
                return false;
            }
            Union(Parents,Use.FirstTriangle,Use.SecondTriangle);
        }
        int Root=Find(Parents,0);
        for(int Triangle=1;Triangle<Parents.Length;Triangle++){
            if(Find(Parents,Triangle)==Root){ continue; }
            Error=$"triangle {Triangle} belongs to a disconnected shell";
            return false;
        }
        Error=Edges.Count==0?"the mesh has no edges":string.Empty;
        return Edges.Count>0;
    }

    private static void AddEdge(
        Dictionary<(int First,int Second),EdgeUse>Edges,int First,int Second,int Triangle){
        (int First,int Second)Key=First<Second?(First,Second):(Second,First);
        Edges.TryGetValue(Key,out EdgeUse Use);
        if(Use.Count==0){ Use.FirstTriangle=Triangle; }
        else if(Use.Count==1){ Use.SecondTriangle=Triangle; }
        Use.Count++;
        Use.OrientationBalance+=First<Second?1:-1;
        Edges[Key]=Use;
    }

    private static int Find(int[]Parents,int Value){
        while(Parents[Value]!=Value){
            Parents[Value]=Parents[Parents[Value]];
            Value=Parents[Value];
        }
        return Value;
    }

    private static void Union(int[]Parents,int First,int Second){
        int FirstRoot=Find(Parents,First);
        int SecondRoot=Find(Parents,Second);
        if(FirstRoot!=SecondRoot){ Parents[SecondRoot]=FirstRoot; }
    }
}

