using System.Security.Cryptography;
using System.Text;
namespace AIGameEngine.Runtime.Physics;
public enum PhysicsShapeAssetKind:byte{
    Convex,
    StaticTriangleMesh,
    /// <summary>
    /// ボディ座標枠での凸形状の子要素の結合（ADR-0078/M0113）。複数の破片を含む、壊れた <c>Destructible</c> の破片にあたる。UE Chaos では子形状をクラスター結合とし
    /// て保持する。実行時に作成し、調理済みアーティファクトには含めない。
    /// </summary>
    Compound,
}
/// <summary>不変の調理済み形状データ。実行時のボディはアセットの識別情報だけを保持する。</summary>
public sealed class PhysicsShapeAsset{
    private readonly Logical.Vector3[]VertexStorage;
    private readonly int[]IndexStorage;
    private readonly MeshNode[]MeshNodes;
    private readonly int[]MeshTriangles;
    private readonly Logical.Vector3[]PlaneNormalStorage;
    private readonly LogicalScalar[]PlaneDistanceStorage;
    private readonly PhysicsShapeAsset[]ChildStorage;
    private readonly record struct MeshNode(PhysicsAabb Bounds,int Left,int Right,int Start,int Count){
        internal bool IsLeaf=>this.Count>0;
    }
    internal readonly struct MeshRayFilter{
        // 固定小数点の丸めで境界上の候補を落とさないよう、各面を外側に広げる。
        private static readonly LogicalScalar Padding=LogicalScalar.FromRatio(1,1024);
        private static readonly LogicalScalar MinimumDirection=LogicalScalar.FromRatio(1,1024);
        private readonly Logical.Vector3 Origin;
        private readonly Logical.Vector3 Reciprocal;
        private readonly LogicalScalar Distance;
        internal MeshRayFilter(in Logical.Vector3 Origin,in Logical.Vector3 Direction,LogicalScalar Distance,
            ref DirectionCache Cache){
            this.Origin=Origin;
            this.Reciprocal=Cache.GetReciprocal(Direction);
            this.Distance=Distance;
        }
        // 1 回のワールド照会の間だけ保持し、同じローカル方向の除算を繰り返さない。
        internal struct DirectionCache{
            private Logical.Vector3 Direction;
            private Logical.Vector3 Reciprocal;
            private bool Initialized;
#if CGE_BROWSER_ECS_PROFILING
            internal int Reused { get;private set; }
#endif
            internal Logical.Vector3 GetReciprocal(in Logical.Vector3 Direction){
                if(this.Initialized&&this.Direction==Direction){
#if CGE_BROWSER_ECS_PROFILING
                    this.Reused++;
#endif
                    return this.Reciprocal;
                }
                this.Direction=Direction;
                this.Reciprocal=new(Inverse(Direction.R),Inverse(Direction.U),Inverse(Direction.F));
                this.Initialized=true;
                return this.Reciprocal;
            }
        }
        internal bool IsActive=>this.Distance>LogicalScalar.Zero;
        internal bool Intersects(in PhysicsAabb Bounds){
            LogicalScalar Near=LogicalScalar.Zero;
            LogicalScalar Far=this.Distance;
            return Clip(Bounds.Min.R,Bounds.Max.R,this.Origin.R,this.Reciprocal.R,ref Near,ref Far)
                &&Clip(Bounds.Min.U,Bounds.Max.U,this.Origin.U,this.Reciprocal.U,ref Near,ref Far)
                &&Clip(Bounds.Min.F,Bounds.Max.F,this.Origin.F,this.Reciprocal.F,ref Near,ref Far);
        }
        private static LogicalScalar Inverse(LogicalScalar Direction){
            if((Direction<=-MinimumDirection||Direction>=MinimumDirection)
            &&LogicalScalar.TryDivide(LogicalScalar.One,Direction,out LogicalScalar Value)){
                return Value;
            }else{
                return LogicalScalar.Zero;
            }
        }
        private static bool Clip(LogicalScalar Min,LogicalScalar Max,LogicalScalar Origin,LogicalScalar Reciprocal,
            ref LogicalScalar Near,ref LogicalScalar Far){
            // 平行に近い軸や表現範囲外の中間値では、この軸で候補を除外しない。
            if(Reciprocal.IsZero
                ||!LogicalScalar.TrySubtract(Min,Origin,out LogicalScalar First)
                ||!LogicalScalar.TrySubtract(Max,Origin,out LogicalScalar Last)
                ||!LogicalScalar.TrySubtract(First,Padding,out First)
                ||!LogicalScalar.TryAdd(Last,Padding,out Last)
                ||!LogicalScalar.TryMultiply(First,Reciprocal,out First)
                ||!LogicalScalar.TryMultiply(Last,Reciprocal,out Last)){return true;}
            if(First>Last){(First,Last)=(Last,First);}
            if(First>Near){Near=First;}
            if(Last<Far){Far=Last;}
            return Near<=Far;
        }
    }
    private PhysicsShapeAsset(string Id,PhysicsShapeAssetKind Kind,Logical.Vector3[]Vertices,int[]Indices,
        Logical.Vector3[]?PlaneNormals=null,LogicalScalar[]?PlaneDistances=null,PhysicsShapeAsset[]?Children=null){
        this.Id=Id;
        this.Kind=Kind;
        this.VertexStorage=Vertices;
        this.IndexStorage=Indices;
        this.PlaneNormalStorage=PlaneNormals??[];
        this.PlaneDistanceStorage=PlaneDistances??[];
        this.ChildStorage=Children??[];
        this.Bounds=CalculateBounds(Vertices);
        this.Fingerprint=ComputeFingerprint(Id,Kind,Vertices,Indices,this.ChildStorage);
        if(Kind==PhysicsShapeAssetKind.StaticTriangleMesh){
            List<MeshNode>Nodes=[];
            this.MeshTriangles=BuildMeshBvh(Vertices,Indices,Nodes);
            this.MeshNodes=Nodes.ToArray();
        }else{
            this.MeshNodes=[];
            this.MeshTriangles=[];
        }
    }
    public string Id{get;}
    public PhysicsShapeAssetKind Kind{get;}
    public IReadOnlyList<Logical.Vector3>Vertices=>this.VertexStorage;
    public IReadOnlyList<int>Indices=>this.IndexStorage;
    public PhysicsAabb Bounds{get;}
    public string Fingerprint{get;}
    public int TriangleBvhNodeCount=>this.MeshNodes.Length;
    /// <summary>凸多面体の外向き面平面（<see cref="CreateConvexPolyhedron"/>）。点群から作った凸形状アセットでは空。</summary>
    public int PlaneCount=>this.PlaneNormalStorage.Length;
    /// <summary><see cref="PhysicsShapeAssetKind.Compound"/> の凸形状子要素。ボディの座標枠に格納し、他の種類では空。</summary>
    public IReadOnlyList<PhysicsShapeAsset>Children=>this.ChildStorage;
    public static PhysicsShapeAsset CreateConvex(string Id,IReadOnlyList<Logical.Vector3>Vertices){
        ValidateId(Id);
        ArgumentNullException.ThrowIfNull(Vertices);
        if(Vertices.Count<4){throw new ArgumentException("A convex asset requires at least four vertices.",nameof(Vertices));}
        Logical.Vector3[]Copy=Vertices.ToArray();
        EnsureDistinctVertices(Copy,4);
        return new PhysicsShapeAsset(Id,PhysicsShapeAssetKind.Convex,Copy,[]);
    }
    /// <summary>
    /// 閉じた三角形メッシュ（<paramref name="Indices"/>）から面を得る凸多面体（ADR-0078/M0113、事前破砕メッシュの破片など）。衝突判定は
    /// <see cref="CreateConvex"/> と同様に行う。面平面により狭域判定で内部にある各角を検出できるため、面に載る破片には1点ではなく複数点の接触パッチができ、揺れを防ぐ。面平面は
    /// 頂点中心から外向きである。平面より0.1 mmを超えて外側にある頂点（凸形状ではない）、または面積ゼロの三角形があれば拒否する。
    /// </summary>
    public static PhysicsShapeAsset CreateConvexPolyhedron(string Id,IReadOnlyList<Logical.Vector3>Vertices,IReadOnlyList<int>Indices){
        ValidateId(Id);
        ArgumentNullException.ThrowIfNull(Vertices);
        ArgumentNullException.ThrowIfNull(Indices);
        if(Vertices.Count<4){throw new ArgumentException("A convex polyhedron requires at least four vertices.",nameof(Vertices));}
        if(Indices.Count<12||Indices.Count%3!=0){throw new ArgumentException("A convex polyhedron requires a closed triangle mesh.",nameof(Indices));}
        var VertexCopy=Vertices.ToArray();
        var IndexCopy=Indices.ToArray();
        EnsureDistinctVertices(VertexCopy,4);
        var Center=Logical.Vector3.Zero;
        foreach(var Vertex in VertexCopy){Center+=Vertex;}
        Center/=LogicalScalar.FromInt64(VertexCopy.Length);
        var Tolerance=LogicalScalar.FromSingle(0.0001f);
        List<Logical.Vector3>Normals=[];
        List<LogicalScalar>Distances=[];
        for(var Index=0;Index<IndexCopy.Length;Index+=3){
            if((uint)IndexCopy[Index]>=(uint)VertexCopy.Length||(uint)IndexCopy[Index+1]>=(uint)VertexCopy.Length||(uint)IndexCopy[Index+2]>=(uint)VertexCopy.Length){
                throw new ArgumentOutOfRangeException(nameof(Indices));
            }
            var A=VertexCopy[IndexCopy[Index]];
            var B=VertexCopy[IndexCopy[Index+1]];
            var C=VertexCopy[IndexCopy[Index+2]];
            if(!Logical.Vector3.Cross(B-A,C-A).TryNormalize(out var Normal)){
                throw new ArgumentException("Convex polyhedron triangles must not be degenerate.",nameof(Indices));
            }
            var Distance=Logical.Vector3.Dot(Normal,A);
            if(Logical.Vector3.Dot(Normal,Center)>Distance){
                Normal=-Normal;
                Distance=-Distance;
            }
            var Duplicate=false;
            for(var Plane=0;Plane<Normals.Count;Plane++){
                if(Logical.Vector3.Dot(Normals[Plane],Normal)>=LogicalScalar.One-Tolerance&&Abs(Distances[Plane]-Distance)<=Tolerance){Duplicate=true;break;}
            }
            if(Duplicate){continue;}
            Normals.Add(Normal);
            Distances.Add(Distance);
        }
        for(var Plane=0;Plane<Normals.Count;Plane++){
            foreach(var Vertex in VertexCopy){
                if(Logical.Vector3.Dot(Normals[Plane],Vertex)>Distances[Plane]+Tolerance){
                    throw new ArgumentException("A convex polyhedron must be convex: a vertex lies outside a face plane.",nameof(Vertices));
                }
            }
        }
        return new PhysicsShapeAsset(Id,PhysicsShapeAssetKind.Convex,VertexCopy,IndexCopy,[.. Normals],[.. Distances]);
    }
    /// <summary>
    /// <paramref name="Children"/> の凸形状をボディ自身の座標枠で結合し、1つの形状にする（ADR-0078/M0113）。境界や掃引判定では、すべての子要素の頂点の凸包を使う。
    /// 接触判定では、狭域判定が接触したボディごとに子要素の接触を1つのパッチへまとめる。
    /// </summary>
    public static PhysicsShapeAsset CreateCompound(string Id,IReadOnlyList<PhysicsShapeAsset>Children){
        ValidateId(Id);
        ArgumentNullException.ThrowIfNull(Children);
        if(Children.Count==0){throw new ArgumentException("A compound shape requires at least one child.",nameof(Children));}
        List<Logical.Vector3>Vertices=[];
        foreach(var Child in Children){
            if(Child is not{Kind:PhysicsShapeAssetKind.Convex}){throw new ArgumentException("Compound children must be convex assets.",nameof(Children));}
            Vertices.AddRange(Child.VertexStorage);
        }
        return new PhysicsShapeAsset(Id,PhysicsShapeAssetKind.Compound,[.. Vertices],[],null,null,[.. Children]);
    }
    internal Logical.Vector3 PlaneNormal(int Plane)=>this.PlaneNormalStorage[Plane];
    internal LogicalScalar PlaneDistance(int Plane)=>this.PlaneDistanceStorage[Plane];
    /// <summary>形状のローカル座標枠内の点が、<paramref name="Tolerance"/> の許容範囲で全ての面平面の内側にあるか。面平面がなければ false。</summary>
    internal bool ContainsLocal(Logical.Vector3 Point,LogicalScalar Tolerance){
        if(this.PlaneNormalStorage.Length==0){return false;}
        for(var Plane=0;Plane<this.PlaneNormalStorage.Length;Plane++){
            if(Logical.Vector3.Dot(this.PlaneNormalStorage[Plane],Point)>this.PlaneDistanceStorage[Plane]+Tolerance){return false;}
        }
        return true;
    }
    private static LogicalScalar Abs(LogicalScalar Value){
        if(Value<LogicalScalar.Zero){
            return-Value;
        }else{
            return Value;
        }
    }
    public static PhysicsShapeAsset CreateStaticTriangleMesh(string Id,IReadOnlyList<Logical.Vector3>Vertices,IReadOnlyList<int>Indices){
        ValidateId(Id);
        ArgumentNullException.ThrowIfNull(Vertices);
        ArgumentNullException.ThrowIfNull(Indices);
        if(Vertices.Count<3){throw new ArgumentException("A mesh requires at least three vertices.",nameof(Vertices));}
        if(Indices.Count==0||Indices.Count%3!=0){throw new ArgumentException("Mesh indices must contain complete triangles.",nameof(Indices));}
        Logical.Vector3[]VertexCopy=Vertices.ToArray();
        int[]IndexCopy=Indices.ToArray();
        _=ValidateAndFilterTriangles(VertexCopy,IndexCopy,FilterDegenerate:false);
        return new PhysicsShapeAsset(Id,PhysicsShapeAssetKind.StaticTriangleMesh,VertexCopy,IndexCopy);
    }
    internal static bool TryCreatePlacedTriangleMesh(string Id,Logical.Vector3[]OwnedVertices,int[]SourceIndices,out PhysicsShapeAsset Asset){
        ValidateId(Id);
        if(SourceIndices.Length%3!=0){throw new ArgumentException("Mesh indices must contain complete triangles.",nameof(SourceIndices));}
        var Indices=SourceIndices.ToArray();
        var Count=ValidateAndFilterTriangles(OwnedVertices,Indices,FilterDegenerate:true);
        if(Count==0){Asset=null!;return false;}
        if(Count!=Indices.Length){Array.Resize(ref Indices,Count);}
        Asset=new PhysicsShapeAsset(Id,PhysicsShapeAssetKind.StaticTriangleMesh,OwnedVertices,Indices);
        return true;
    }
    private static int ValidateAndFilterTriangles(Logical.Vector3[]Vertices,int[]Indices,bool FilterDegenerate){
        for(int Index=0;Index<Indices.Length;Index++){
            if((uint)Indices[Index]>=(uint)Vertices.Length){throw new ArgumentOutOfRangeException(nameof(Indices));}
        }
        var Count=0;
        for(int Index=0;Index<Indices.Length;Index+=3){
            var A=Indices[Index];
            var B=Indices[Index+1];
            var C=Indices[Index+2];
            if(!TriangleGeometry.HasArea(Vertices[A],Vertices[B],Vertices[C])){
                if(!FilterDegenerate){throw new ArgumentException("Mesh triangles must not be degenerate.",nameof(Indices));}
                continue;
            }
            if(Count!=Index){
                Indices[Count]=A;
                Indices[Count+1]=B;
                Indices[Count+2]=C;
            }
            Count+=3;
        }
        return Count;
    }
    /// <summary><see cref="Support"/> が全頂点を走査した回数。定常状態の境界問い合わせが頂点配列を走査しないことをテストで確認する。</summary>
    internal long SupportScanCount;
    internal Logical.Vector3 Support(Logical.Vector3 Direction){
        this.SupportScanCount++;
        int BestIndex=0;
        LogicalScalar Best=Logical.Vector3.Dot(this.VertexStorage[0],Direction);
        for(int Index=1;Index<this.VertexStorage.Length;Index++){
            LogicalScalar Candidate=Logical.Vector3.Dot(this.VertexStorage[Index],Direction);
            if(Candidate>Best){
                Best=Candidate;
                BestIndex=Index;
            }
        }
        return this.VertexStorage[BestIndex];
    }
    internal int QueryTriangles(in PhysicsAabb Bounds,List<int>Results,in MeshRayFilter Filter=default){
        int Start=Results.Count;
        bool FilterRay=Filter.IsActive;
        if(this.MeshNodes.Length==0){return 0;}
        Span<int>Initial=stackalloc int[64];
        var Stack=new ValueListBuilder<int>(Initial);
        try{
            Stack.Append(0);
            while(Stack.Length>0){
                int NodeIndex=Stack.Pop();
                MeshNode Node=this.MeshNodes[NodeIndex];
                if(!Node.Bounds.Intersects(Bounds)||(FilterRay&&!Filter.Intersects(Node.Bounds))){continue;}
                if(Node.IsLeaf){
                    for(int Index=0;Index<Node.Count;Index++){Results.Add(this.MeshTriangles[Node.Start+Index]);}
                    continue;
                }
                int First=Math.Min(Node.Left,Node.Right);
                int Second=Math.Max(Node.Left,Node.Right);
                Stack.Append(Second);
                Stack.Append(First);
            }
        }finally{
            Stack.Dispose();
        }
        Results.Sort(Start,Results.Count-Start,Comparer<int>.Default);
        return Results.Count-Start;
    }
    internal void GetTriangle(int Triangle,out Logical.Vector3 A,out Logical.Vector3 B,out Logical.Vector3 C){
        int Offset=checked(Triangle*3);
        A=this.VertexStorage[this.IndexStorage[Offset]];
        B=this.VertexStorage[this.IndexStorage[Offset+1]];
        C=this.VertexStorage[this.IndexStorage[Offset+2]];
    }
    private static int[]BuildMeshBvh(Logical.Vector3[]Vertices,int[]Indices,List<MeshNode>Nodes){
        int[]Triangles=Enumerable.Range(0,Indices.Length/3).ToArray();
        // 各ソート比較では中心を2つとも再計算していた（Q64.64 の除算）。一度だけ計算する。
        Logical.Vector3[]Centers=new Logical.Vector3[Triangles.Length];
        for(int Triangle=0;Triangle<Centers.Length;Triangle++){Centers[Triangle]=TriangleCenter(Vertices,Indices,Triangle);}
        BuildNode(Vertices,Indices,Centers,Triangles,0,Triangles.Length,Nodes);
        return Triangles;
    }
    private static int BuildNode(Logical.Vector3[]Vertices,int[]Indices,Logical.Vector3[]Centers,int[]Triangles,int Start,int Count,List<MeshNode>Nodes){
        int NodeIndex=Nodes.Count;
        Nodes.Add(default);
        if(Count<=4){
            var Bounds=TriangleBounds(Vertices,Indices,Triangles[Start]);
            for(int Index=1;Index<Count;Index++){
                Bounds=Combine(Bounds,TriangleBounds(Vertices,Indices,Triangles[Start+Index]));
            }
            Nodes[NodeIndex]=new MeshNode(Bounds,-1,-1,Start,Count);
            return NodeIndex;
        }
        var FirstCenter=Centers[Triangles[Start]];
        PhysicsAabb CenterBounds=new(FirstCenter,FirstCenter);
        for(int Index=1;Index<Count;Index++){
            var Center=Centers[Triangles[Start+Index]];
            CenterBounds=Combine(CenterBounds,new PhysicsAabb(Center,Center));
        }
        Logical.Vector3 Size=CenterBounds.Max-CenterBounds.Min;
        int Axis;
        if(Size.R>=Size.U&&Size.R>=Size.F){
            Axis=0;
        }else if(Size.U>=Size.F){
            Axis=1;
        }else{
            Axis=2;
        }
        Array.Sort(Triangles,Start,Count,new TriangleCenterComparer(Centers,Axis));
        int LeftCount=Count/2;
        int Left=BuildNode(Vertices,Indices,Centers,Triangles,Start,LeftCount,Nodes);
        int Right=BuildNode(Vertices,Indices,Centers,Triangles,Start+LeftCount,Count-LeftCount,Nodes);
        Nodes[NodeIndex]=new MeshNode(Combine(Nodes[Left].Bounds,Nodes[Right].Bounds),Left,Right,0,0);
        return NodeIndex;
    }
    private static PhysicsAabb TriangleBounds(Logical.Vector3[]Vertices,int[]Indices,int Triangle){
        int Offset=Triangle*3;
        Logical.Vector3 A=Vertices[Indices[Offset]];
        Logical.Vector3 B=Vertices[Indices[Offset+1]];
        Logical.Vector3 C=Vertices[Indices[Offset+2]];
        return new PhysicsAabb(
            new Logical.Vector3(Min(A.R,Min(B.R,C.R)),Min(A.U,Min(B.U,C.U)),Min(A.F,Min(B.F,C.F))),
            new Logical.Vector3(Max(A.R,Max(B.R,C.R)),Max(A.U,Max(B.U,C.U)),Max(A.F,Max(B.F,C.F))));
    }
    private static Logical.Vector3 TriangleCenter(Logical.Vector3[]Vertices,int[]Indices,int Triangle){
        int Offset=Triangle*3;
        return(Vertices[Indices[Offset]]+Vertices[Indices[Offset+1]]+Vertices[Indices[Offset+2]])/LogicalScalar.FromInt64(3);
    }
    private static PhysicsAabb CalculateBounds(Logical.Vector3[]Vertices){
        Logical.Vector3 MinValue=Vertices[0];
        Logical.Vector3 MaxValue=Vertices[0];
        for(int Index=1;Index<Vertices.Length;Index++){
            Logical.Vector3 Value=Vertices[Index];
            MinValue=new Logical.Vector3(Min(MinValue.R,Value.R),Min(MinValue.U,Value.U),Min(MinValue.F,Value.F));
            MaxValue=new Logical.Vector3(Max(MaxValue.R,Value.R),Max(MaxValue.U,Value.U),Max(MaxValue.F,Value.F));
        }
        return new PhysicsAabb(MinValue,MaxValue);
    }
    private static PhysicsAabb Combine(in PhysicsAabb Left,in PhysicsAabb Right)=>new(
        new Logical.Vector3(Min(Left.Min.R,Right.Min.R),Min(Left.Min.U,Right.Min.U),Min(Left.Min.F,Right.Min.F)),
        new Logical.Vector3(Max(Left.Max.R,Right.Max.R),Max(Left.Max.U,Right.Max.U),Max(Left.Max.F,Right.Max.F)));
    private static string ComputeFingerprint(string Id,PhysicsShapeAssetKind Kind,Logical.Vector3[]Vertices,int[]Indices,PhysicsShapeAsset[]Children){
        using MemoryStream Stream=new();
        using(BinaryWriter Writer=new(Stream,Encoding.UTF8,true)){
            Writer.Write(Id);
            Writer.Write((byte)Kind);
            Writer.Write(Vertices.Length);
            foreach(Logical.Vector3 Vertex in Vertices){WriteVector(Writer,Vertex);}
            Writer.Write(Indices.Length);
            foreach(int Index in Indices){Writer.Write(Index);}
            // 複合形状の子要素（M0113）。他の種類には何も書き込まないため、フィンガープリントは従来どおり。
            foreach(var Child in Children){Writer.Write(Child.Fingerprint);}
        }
        return Convert.ToHexString(SHA256.HashData(Stream.GetBuffer().AsSpan(0,checked((int)Stream.Length)))).ToLowerInvariant();
    }
    private static void WriteVector(BinaryWriter Writer,in Logical.Vector3 Value){
        WriteScalar(Writer,Value.R);
        WriteScalar(Writer,Value.U);
        WriteScalar(Writer,Value.F);
    }
    private static void WriteScalar(BinaryWriter Writer,LogicalScalar Value){
        Span<byte>Bytes=stackalloc byte[LogicalScalar.SerializedSize];
        Value.WriteLittleEndian(Bytes);
        Writer.Write(Bytes);
    }
    private static void ValidateId(string Id){
        ArgumentException.ThrowIfNullOrWhiteSpace(Id);
        if(Id.Length>1024){throw new ArgumentOutOfRangeException(nameof(Id));}
    }
    private static void EnsureDistinctVertices(Logical.Vector3[]Vertices,int Minimum){
        HashSet<Logical.Vector3>Unique=[];
        foreach(Logical.Vector3 Vertex in Vertices){Unique.Add(Vertex);}
        if(Unique.Count<Minimum){throw new ArgumentException("The asset does not contain enough distinct vertices.",nameof(Vertices));}
    }
    private static LogicalScalar Min(LogicalScalar Left,LogicalScalar Right){
        if(Left<Right){
            return Left;
        }else{
            return Right;
        }
    }
    private static LogicalScalar Max(LogicalScalar Left,LogicalScalar Right){
        if(Left>Right){
            return Left;
        }else{
            return Right;
        }
    }
    private sealed class TriangleCenterComparer(Logical.Vector3[]Centers,int Axis):IComparer<int>{
        public int Compare(int Left,int Right){
            Logical.Vector3 LeftCenter=Centers[Left];
            Logical.Vector3 RightCenter=Centers[Right];
            int Result=Axis switch{
                0=>LeftCenter.R.CompareTo(RightCenter.R),
                1=>LeftCenter.U.CompareTo(RightCenter.U),
                _=>LeftCenter.F.CompareTo(RightCenter.F),
            };
            if(Result!=0){
                return Result;
            }else{
                return Left.CompareTo(Right);
            }
        }
    }
    private ref struct ValueListBuilder<T>(Span<T>InitialBuffer){
        private Span<T>Buffer=InitialBuffer;
        private T[]?Array;
        internal int Length{get;private set;}
        internal void Append(T Value){
            if(this.Length==this.Buffer.Length){this.Grow();}
            this.Buffer[this.Length++]=Value;
        }
        internal T Pop()=>this.Buffer[--this.Length];
        internal void Dispose(){
            if(this.Array is not null){System.Buffers.ArrayPool<T>.Shared.Return(this.Array);}
        }
        private void Grow(){
            T[]NewArray=System.Buffers.ArrayPool<T>.Shared.Rent(Math.Max(4,this.Buffer.Length*2));
            this.Buffer.CopyTo(NewArray);
            T[]?Old=this.Array;
            this.Array=NewArray;
            this.Buffer=NewArray;
            if(Old is not null){System.Buffers.ArrayPool<T>.Shared.Return(Old);}
        }
    }
}
public sealed class PhysicsShapeCatalog{
    private readonly Dictionary<string,PhysicsShapeAsset>Assets=new(StringComparer.Ordinal);
    public int Count=>this.Assets.Count;
    public void Add(PhysicsShapeAsset Asset){
        ArgumentNullException.ThrowIfNull(Asset);
        if(this.Assets.TryGetValue(Asset.Id,out PhysicsShapeAsset?Existing)){
            if(Existing.Fingerprint==Asset.Fingerprint){return;}
            throw new InvalidOperationException($"Physics shape asset '{Asset.Id}' already has different cooked content.");
        }
        this.Assets.Add(Asset.Id,Asset);
    }
    public bool TryGet(string Id,out PhysicsShapeAsset Asset)=>this.Assets.TryGetValue(Id,out Asset!);
    internal void Remove(string Id)=>this.Assets.Remove(Id);
    internal void Clear()=>this.Assets.Clear();
}
public static class PhysicsShapeArtifact{
    private static ReadOnlySpan<byte>Magic=>"CGEPHYS3"u8;
    private static readonly UTF8Encoding StrictUtf8=new(false,true);
    private const int MaximumElementCount=3_000_000;
    private const int MaximumStringBytes=4096;
    public static void Write(Stream Output,PhysicsShapeAsset Asset){
        ArgumentNullException.ThrowIfNull(Output);
        ArgumentNullException.ThrowIfNull(Asset);
        if(Asset.Kind==PhysicsShapeAssetKind.Compound){throw new ArgumentException("A compound shape is built at run time and has no artifact.",nameof(Asset));}
        using BinaryWriter Writer=new(Output,Encoding.UTF8,true);
        Writer.Write(Magic);
        Writer.Write(1);
        WriteString(Writer,Asset.Id);
        Writer.Write((byte)Asset.Kind);
        Writer.Write(Asset.Vertices.Count);
        foreach(Logical.Vector3 Vertex in Asset.Vertices){WriteVector(Writer,Vertex);}
        Writer.Write(Asset.Indices.Count);
        foreach(int Index in Asset.Indices){Writer.Write(Index);}
        WriteString(Writer,Asset.Fingerprint);
    }
    public static bool TryRead(Stream Input,out PhysicsShapeAsset?Asset,out string Error){
        ArgumentNullException.ThrowIfNull(Input);
        Asset=null;
        Error=string.Empty;
        try{
            using BinaryReader Reader=new(Input,Encoding.UTF8,true);
            byte[]Header=Reader.ReadBytes(Magic.Length);
            if(!Header.AsSpan().SequenceEqual(Magic)||Reader.ReadInt32()!=1){throw new InvalidDataException();}
            string Id=ReadString(Reader);
            PhysicsShapeAssetKind Kind=(PhysicsShapeAssetKind)Reader.ReadByte();
            int VertexCount=ReadCount(Reader);
            Logical.Vector3[]Vertices=new Logical.Vector3[VertexCount];
            for(int Index=0;Index<VertexCount;Index++){Vertices[Index]=ReadVector(Reader);}
            int IndexCount=ReadCount(Reader);
            int[]Indices=new int[IndexCount];
            for(int Index=0;Index<IndexCount;Index++){Indices[Index]=Reader.ReadInt32();}
            string Fingerprint=ReadString(Reader);
            if(Input.CanSeek&&Input.Position!=Input.Length){throw new InvalidDataException();}
            Asset=Kind switch{
                PhysicsShapeAssetKind.Convex when Indices.Length>0=>PhysicsShapeAsset.CreateConvexPolyhedron(Id,Vertices,Indices),
                PhysicsShapeAssetKind.Convex=>PhysicsShapeAsset.CreateConvex(Id,Vertices),
                PhysicsShapeAssetKind.StaticTriangleMesh=>PhysicsShapeAsset.CreateStaticTriangleMesh(Id,Vertices,Indices),
                _=>throw new InvalidDataException(),
            };
            if(!StringComparer.Ordinal.Equals(Asset.Fingerprint,Fingerprint)){throw new InvalidDataException();}
            return true;
        }catch(Exception Exception)when(Exception is EndOfStreamException or IOException or InvalidDataException
            or ArgumentException or OverflowException or DecoderFallbackException){
            Asset=null;
            Error="Physics shape artifact is malformed or non-canonical.";
            return false;
        }
    }
    private static int ReadCount(BinaryReader Reader){
        int Count=Reader.ReadInt32();
        if(Count is>=0 and<=MaximumElementCount){
            return Count;
        }else{
            throw new InvalidDataException();
        }
    }
    private static void WriteString(BinaryWriter Writer,string Value){
        byte[]Bytes=Encoding.UTF8.GetBytes(Value);
        if(Bytes.Length>MaximumStringBytes){throw new ArgumentOutOfRangeException(nameof(Value));}
        Writer.Write7BitEncodedInt(Bytes.Length);
        Writer.Write(Bytes);
    }
    private static string ReadString(BinaryReader Reader){
        int Length=Reader.Read7BitEncodedInt();
        if(Length is<0 or>MaximumStringBytes){throw new InvalidDataException();}
        byte[]Bytes=Reader.ReadBytes(Length);
        if(Bytes.Length!=Length){throw new EndOfStreamException();}
        return StrictUtf8.GetString(Bytes);
    }
    private static void WriteVector(BinaryWriter Writer,in Logical.Vector3 Value){WriteScalar(Writer,Value.R);WriteScalar(Writer,Value.U);WriteScalar(Writer,Value.F);}
    private static Logical.Vector3 ReadVector(BinaryReader Reader)=>new(ReadScalar(Reader),ReadScalar(Reader),ReadScalar(Reader));
    private static void WriteScalar(BinaryWriter Writer,LogicalScalar Value){Span<byte>Bytes=stackalloc byte[LogicalScalar.SerializedSize];Value.WriteLittleEndian(Bytes);Writer.Write(Bytes);}
    private static LogicalScalar ReadScalar(BinaryReader Reader){Span<byte>Bytes=stackalloc byte[LogicalScalar.SerializedSize];Reader.ReadExactly(Bytes);if(LogicalScalar.TryReadLittleEndian(Bytes,out var Value)){
        return Value;
    }else{
        throw new InvalidDataException();
    }}
}
