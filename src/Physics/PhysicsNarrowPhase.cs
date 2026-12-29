using System.Runtime.CompilerServices;
using AIGameEngine.Numerics;

namespace AIGameEngine.Runtime.Physics;

public readonly record struct PhysicsCollisionShape(
    Collider Collider,Logical.Vector3 Position,LogicalQuaternion Rotation,PhysicsShapeAsset? Asset);

public readonly struct PhysicsContactCandidate {
    private readonly Logical.Vector3 Point0;
    private readonly Logical.Vector3 Point1;
    private readonly Logical.Vector3 Point2;
    private readonly Logical.Vector3 Point3;
    private readonly LogicalScalar Penetration0;
    private readonly LogicalScalar Penetration1;
    private readonly LogicalScalar Penetration2;
    private readonly LogicalScalar Penetration3;

    public PhysicsContactCandidate(
        Logical.Vector3 Position,Logical.Vector3 Normal,LogicalScalar Penetration,uint FeatureId){
        this.Point0=Position;
        this.Point1=default;
        this.Point2=default;
        this.Point3=default;
        this.Penetration0=Penetration;
        this.Penetration1=default;
        this.Penetration2=default;
        this.Penetration3=default;
        this.Normal=Normal;
        this.FeatureId=FeatureId;
        this.Count=1;
    }

    private PhysicsContactCandidate(
        Logical.Vector3 Normal,uint FeatureId,int Count,
        Logical.Vector3 Point0,Logical.Vector3 Point1,Logical.Vector3 Point2,Logical.Vector3 Point3,
        LogicalScalar Penetration0,LogicalScalar Penetration1,LogicalScalar Penetration2,LogicalScalar Penetration3){
        this.Normal=Normal;
        this.FeatureId=FeatureId;
        this.Count=(byte)Count;
        this.Point0=Point0;
        this.Point1=Point1;
        this.Point2=Point2;
        this.Point3=Point3;
        this.Penetration0=Penetration0;
        this.Penetration1=Penetration1;
        this.Penetration2=Penetration2;
        this.Penetration3=Penetration3;
    }

    public Logical.Vector3 Normal { get; }
    /// <summary>接触した三角形の面法線。もう一方の形状を向く。単一の面がない接触ではゼロ。</summary>
    public Logical.Vector3 SurfaceNormal { get;init; }
    public uint FeatureId { get; }
    public byte Count { get; }
    public SphereContactArithmetic? SphereArithmetic { get;init; }
    public Logical.Vector3 Position=>this.Point0;
    public LogicalScalar Penetration=>Max(this.Penetration0,Max(this.Penetration1,Max(this.Penetration2,this.Penetration3)));
    public Logical.Vector3 GetPosition(int Index)=>Index switch {
        0=>this.Point0,1=>this.Point1,2=>this.Point2,3=>this.Point3,_=>throw new ArgumentOutOfRangeException(nameof(Index)),
    };
    public LogicalScalar GetPenetration(int Index)=>Index switch {
        0=>this.Penetration0,1=>this.Penetration1,2=>this.Penetration2,3=>this.Penetration3,_=>throw new ArgumentOutOfRangeException(nameof(Index)),
    };

    /// <summary>接触点を <paramref name="Offset"/> だけ動かした写し。</summary>
    public PhysicsContactCandidate Translated(Logical.Vector3 Offset)=>new(
        this.Normal,this.FeatureId,this.Count,
        this.Point0+Offset,this.Count>1?this.Point1+Offset:default,this.Count>2?this.Point2+Offset:default,this.Count>3?this.Point3+Offset:default,
        this.Penetration0,this.Penetration1,this.Penetration2,this.Penetration3) { SurfaceNormal=this.SurfaceNormal,SphereArithmetic=this.SphereArithmetic };

    public static PhysicsContactCandidate CreatePatch(
        Logical.Vector3 Normal,uint FeatureId,Span<Logical.Vector3> Points,Span<LogicalScalar> Penetrations,int Count){
        if(Count is <1 or >4){ throw new ArgumentOutOfRangeException(nameof(Count)); }
        return new PhysicsContactCandidate(
            Normal,FeatureId,Count,
            Points[0],Count>1?Points[1]:default,Count>2?Points[2]:default,Count>3?Points[3]:default,
            Penetrations[0],Count>1?Penetrations[1]:default,Count>2?Penetrations[2]:default,Count>3?Penetrations[3]:default);
    }

    private static LogicalScalar Max(LogicalScalar Left,LogicalScalar Right)=>Left>Right?Left:Right;
}

/// <summary>サポート写像を使う凸形状の狭域判定。メッシュは調理済み BVH を使って問い合わせる。</summary>
public sealed partial class PhysicsNarrowPhase {
    private const int GjkIterations=32;
    private const int EpaIterations=48;
    private const int MaximumEpaVertices=64;
    private const int MaximumEpaFaces=128;
    private static readonly LogicalScalar EpaTolerance=LogicalScalar.FromSingle(0.0001f);
    private static readonly LogicalScalar EdgeAxisMargin=LogicalScalar.FromSingle(0.0005f);
    private static readonly LogicalScalar EdgeAxisRatio=LogicalScalar.FromSingle(0.05f);
    /// <summary>触れている箱の面で、まだ浮いている角を予測の接触点として残す高さ。</summary>
    private static readonly LogicalScalar BoxPatchMargin=LogicalScalar.FromSingle(0.02f);
    public static readonly LogicalScalar TriangleHalfThickness=LogicalScalar.FromSingle(0.0005f);
    private static readonly bool DivideFaceWeightsDirectly=LogicalScalar.FractionalBits<=32;
    /// <summary>面の重みの分母（辺長の 4 乗の大きさ）がこれ以上なら、逆数を作らず直接割る。大きいほど逆数に残る桁が減り、辺長数 km で接触点が大きくずれる。</summary>
    private static readonly LogicalScalar LargestReciprocalArea=DivideFaceWeightsDirectly?LogicalScalar.Zero:LogicalScalar.FromInt64(1L<<32);
    /// <summary>
    /// ボックスの角が接触パッチに含まれる、メッシュ面より上側の許容範囲（ADR-0078/M0109）。高速のボックスは、まず低い角から面に接触する（速度30 m/sなら1ティックに0.5 m進む）。接触し
    /// た角だけでパッチを作ると衝撃全体が2点に集中してボックスが回転するため、面のすぐ上にある角にも予測接触点として荷重を分担させる（深さを負の値とし、接触前に近づける速度を制限する）。
    /// </summary>
    private static readonly LogicalScalar BoxMeshSpeculativeMargin=LogicalScalar.FromSingle(0.05f);
    // 接触の許容幅に、サポート写像による問い合わせ境界の丸め分を加える。
    private static readonly LogicalScalar TriangleCullSlack=TriangleHalfThickness+LogicalScalar.FromSingle(0.001f);
    private readonly List<int> TriangleCandidates=[];
    private struct MeshFace(PhysicsShapeAsset? Asset,int Triangle,Logical.Vector3 AB,Logical.Vector3 AC,Logical.Vector3 Normal) {
        public readonly PhysicsShapeAsset? Asset=Asset;
        public readonly int Triangle=Triangle;
        public readonly Logical.Vector3 AB=AB;
        public readonly Logical.Vector3 AC=AC;
        public readonly Logical.Vector3 Normal=Normal;
        public TriangleEndpointProjection EndpointProjection;
        private bool NormalComputed;
        private bool HasUnitNormal;
        private Logical.Vector3 UnitNormal;
        private bool HasEdges;
        private Logical.Vector3 SegmentDirection;
        private SegmentEdge FirstEdge,SecondEdge,ThirdEdge;

        public void CompareEdges(Logical.Vector3 P,Logical.Vector3 Direction,LogicalScalar LengthSquared,
            Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,ref LogicalScalar Best,ref Logical.Vector3 OnSegment,ref Logical.Vector3 OnTriangle){
            // 線分の向きと長さは端点差の全成分で照合する。点 P に依存する項は毎回評価する。
            if(!this.HasEdges||this.SegmentDirection!=Direction){
                this.HasEdges=false;
                this.FirstEdge=new SegmentEdge(Direction,LengthSquared,B-A);
                this.SecondEdge=new SegmentEdge(Direction,LengthSquared,C-B);
                this.ThirdEdge=new SegmentEdge(Direction,LengthSquared,A-C);
                this.SegmentDirection=Direction;
                this.HasEdges=true;
            }
            ClosestSegmentSegment(P,Direction,LengthSquared,A,this.FirstEdge,out var Segment,out var Edge);
            Consider(Segment,Edge,ref Best,ref OnSegment,ref OnTriangle);
            ClosestSegmentSegment(P,Direction,LengthSquared,B,this.SecondEdge,out Segment,out Edge);
            Consider(Segment,Edge,ref Best,ref OnSegment,ref OnTriangle);
            ClosestSegmentSegment(P,Direction,LengthSquared,C,this.ThirdEdge,out Segment,out Edge);
            Consider(Segment,Edge,ref Best,ref OnSegment,ref OnTriangle);
        }


        public bool TryGetUnitNormal(out Logical.Vector3 Unit){
            if(!this.NormalComputed){
                this.HasUnitNormal=this.Normal.TryNormalize(out this.UnitNormal);
                this.NormalComputed=true;
            }
            Unit=this.UnitNormal;
            return this.HasUnitNormal;
        }

        public static MeshFace Create(PhysicsShapeAsset? Asset,int Triangle,in Logical.Vector3 A,in Logical.Vector3 B,in Logical.Vector3 C){
            var AB=B-A;
            var AC=C-A;
            return new MeshFace(Asset,Triangle,AB,AC,Logical.Vector3.Cross(AB,AC));
        }
    }
    [Flags]
    private enum ProjectionVertices { None=0, A=1, B=2, C=4 }

    private struct TriangleEndpointProjection {
        private LogicalScalar Right;
        private LogicalScalar Forward;
        public ProjectionVertices ValidVertices;
        public HorizontalEdgeProducts FromA,FromB,FromC;

        public void SetPoint(Logical.Vector3 Point){
            if(this.Right!=Point.R||this.Forward!=Point.F){
                this.ValidVertices=ProjectionVertices.None;
                this.Right=Point.R;
                this.Forward=Point.F;
            }
        }
    }

    private struct HorizontalEdgeProducts {
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        private LogicalScalar AbRight,AbForward,AcRight,AcForward;
#endif

        public void Evaluate(Logical.Vector3 AB,Logical.Vector3 AC,Logical.Vector3 Offset,
            ProjectionVertices Vertex,ref ProjectionVertices ValidVertices,out LogicalScalar DotAB,out LogicalScalar DotAC){
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
            DotAB=Logical.Vector3.Dot(AB,Offset);
            DotAC=Logical.Vector3.Dot(AC,Offset);
#else
            // 水平位置が同じ間は丸め済みの R・F の積を再利用し、加算時のオーバーフロー判定も従来の (R + U) + F の順序を保つ。
            if((ValidVertices&Vertex)==0){
                this.AbRight=AB.R*Offset.R;
                DotAB=this.AbRight+AB.U*Offset.U;
                this.AbForward=AB.F*Offset.F;
                DotAB+=this.AbForward;
                this.AcRight=AC.R*Offset.R;
                DotAC=this.AcRight+AC.U*Offset.U;
                this.AcForward=AC.F*Offset.F;
                DotAC+=this.AcForward;
                ValidVertices|=Vertex;
            }
            else {
                DotAB=this.AbRight+AB.U*Offset.U+this.AbForward;
                DotAC=this.AcRight+AC.U*Offset.U+this.AcForward;
            }
#endif
        }
    }

    private readonly struct SegmentEdge {
        public readonly Logical.Vector3 Direction;
        public readonly LogicalScalar LengthSquared;
        public readonly LogicalScalar DirectionDot;
        public readonly LogicalScalar Denominator;
        public SegmentEdge(Logical.Vector3 First,LogicalScalar FirstSquared,Logical.Vector3 Second){
            this.Direction=Second;
            this.LengthSquared=Second.LengthSquared;
            if(!FirstSquared.IsZero&&!this.LengthSquared.IsZero){
                this.DirectionDot=Logical.Vector3.Dot(First,Second);
                this.Denominator=FirstSquared*this.LengthSquared-this.DirectionDot*this.DirectionDot;
            }
        }
    }
    private MeshFace[]? LocalMeshFaces;
    private sealed class AssetBoundsSlot { public AssetBoundsEntry Entry; }
    private readonly ConditionalWeakTable<PhysicsShapeAsset,AssetBoundsSlot> AssetBounds=new();
    private const int MaximumPrimitiveBoundsEntries=256;
    private readonly Dictionary<PrimitiveBoundsKey,AssetBoundsEntry> PrimitiveBounds=[];

    public void ClearQueryCaches(){
        this.LocalMeshFaces=null;
        this.AssetBounds.Clear();
        this.PrimitiveBounds.Clear();
    }

    private readonly record struct PrimitiveBoundsKey(
        ColliderShape Shape,Logical.Vector3 Center,Logical.Vector3 HalfExtents,LogicalScalar Radius,LogicalScalar HalfHeight,LogicalQuaternion Rotation);

    private readonly record struct AssetBoundsEntry(
        LogicalQuaternion Rotation,Logical.Vector3 ColliderCenter,
        Logical.Vector3 PositiveR,Logical.Vector3 PositiveU,Logical.Vector3 PositiveF,
        Logical.Vector3 NegativeR,Logical.Vector3 NegativeU,Logical.Vector3 NegativeF);

    private readonly record struct SupportPoint(Logical.Vector3 Difference,Logical.Vector3 First,Logical.Vector3 Second);
    private readonly record struct EpaFace(int A,int B,int C,Logical.Vector3 Normal,LogicalScalar Distance,bool Active);
    private readonly record struct EpaEdge(int A,int B);

    /// <summary>
    /// 1つの接触が同時に保持できる面の向きの最大数（M0124）。メッシュ三角形に乗るボックス、多面体、複合形状（車が縁石の斜面と地面をまたぐ場合など）、または何らかの形状と接触する複合形状では、向きごとに
    /// 最大4点のパッチを1つずつ作る。そのため、1つの形状対に含まれる接触点は <see cref="MaximumContactPoints"/> 以下となる。
    /// </summary>
    public const int MaximumContactPatches=3;
    public const int MaximumContactPoints=MaximumContactPatches*4;
    /// <summary>内積が0.95以上（およそ18度以内）となる2つの接触法線は、同じ向きとして扱う。</summary>
    private static readonly LogicalScalar SameOrientation=LogicalScalar.FromSingle(0.95f);
    private readonly List<PhysicsContactCandidate>SinglePatches=[];

    /// <summary><see cref="TryCreateContacts"/> が返す、最も深いパッチ（向きが1つの形状対なら接触全体）。</summary>
    public bool TryCreateContact(
        in PhysicsCollisionShape First,in PhysicsCollisionShape Second,
        out PhysicsContactCandidate Contact){
        this.SinglePatches.Clear();
        if(!this.TryCreateContacts(First,Second,this.SinglePatches)){
            Contact=default;
            return false;
        }
        Contact=this.SinglePatches[0];
        return true;
    }

    /// <summary>
    /// 2つの形状の接触を <paramref name="Patches"/> に追加する。面の向きごとに最大 <see cref="MaximumContactPatches"/> 個のパッチを作り、深い
    /// 順に並べる。各パッチの法線は第1形状から第2形状へ向く。接触していない場合は false（何も追加しない）。
    /// </summary>
    public bool TryCreateContacts(in PhysicsCollisionShape First,in PhysicsCollisionShape Second,List<PhysicsContactCandidate>Patches){
        if(IsFar(First.Position)||IsFar(Second.Position)){
            // 地形の基準点は物から離れていることがあるので、物の側を原点にする。
            var Origin=First.Collider.Shape==ColliderShape.StaticTriangleMesh?Second.Position:First.Position;
            var Start=Patches.Count;
            var Found=this.TryCreateContacts(First with { Position=First.Position-Origin },Second with { Position=Second.Position-Origin },Patches);
            Translate(Patches,Start,Origin);
            return Found;
        }
        if(First.Collider.Shape==ColliderShape.Compound||Second.Collider.Shape==ColliderShape.Compound){
            return this.TryCompoundContacts(First,Second,Patches);
        }
        if(First.Collider.Shape==ColliderShape.StaticTriangleMesh){
            return this.TryMeshContacts(Second,First,true,Patches);
        }
        if(Second.Collider.Shape==ColliderShape.StaticTriangleMesh){
            return this.TryMeshContacts(First,Second,false,Patches);
        }
        if(!this.TryConvexPairContact(First,Second,out var Contact)){ return false; }
        Patches.Add(Contact);
        return true;
    }

    /// <summary>これより原点から遠いと、世界の座標どうしの和や射影が数値の範囲を超えることがある。</summary>
    private static readonly LogicalScalar FarLimit=LogicalScalar.MaxValue/LogicalScalar.FromInt64(4);

    /// <summary>遠い所の接触は、片方の位置を原点にずらして求める。原点の近くの計算は変えない。</summary>
    private static bool IsFar(Logical.Vector3 Position)=>
        Position.R>FarLimit||Position.R<-FarLimit||Position.U>FarLimit||Position.U<-FarLimit||Position.F>FarLimit||Position.F<-FarLimit;

    private static void Translate(List<PhysicsContactCandidate>Patches,int Start,Logical.Vector3 Offset){
        for(var Index=Start;Index<Patches.Count;Index++){ Patches[Index]=Patches[Index].Translated(Offset); }
    }

    private bool TryConvexPairContact(in PhysicsCollisionShape First,in PhysicsCollisionShape Second,out PhysicsContactCandidate Contact){
        Contact=default;
        if(!IsConvex(First.Collider.Shape)||!IsConvex(Second.Collider.Shape)){ return false; }
        if(First.Collider.Shape==ColliderShape.Sphere&&Second.Collider.Shape==ColliderShape.Sphere){
            return TrySphereSphereContact(First,Second,out Contact);
        }
        if(First.Collider.Shape==ColliderShape.Sphere&&Second.Collider.Shape==ColliderShape.Box){
            return TrySphereBoxContact(First,Second,false,out Contact);
        }
        if(First.Collider.Shape==ColliderShape.Box&&Second.Collider.Shape==ColliderShape.Sphere){
            return TrySphereBoxContact(Second,First,true,out Contact);
        }
        if(First.Collider.Shape==ColliderShape.Capsule&&HasCapsuleContact(Second)){ return TryCapsuleContact(First,Second,false,out Contact); }
        if(Second.Collider.Shape==ColliderShape.Capsule&&HasCapsuleContact(First)){ return TryCapsuleContact(Second,First,true,out Contact); }
        // 箱どうしは分離軸だけで接触の有無が決まる。離れている組を GJK へ回すと、触れているだけの面が 1 点の接触になり、積んだ箱が傾く。
        if(First.Collider.Shape==ColliderShape.Box&&Second.Collider.Shape==ColliderShape.Box){ return TryBoxBoxContact(First,Second,out Contact); }
        // ADR-0078/M0113：凸多面体同士（少なくとも一方は破片などの多面体）。多くの場合、面の平面を使って判定する（TryPolytopeContact を参照）。
        if((IsPolyhedron(First)||IsPolyhedron(Second))&&HasPolytope(First)&&HasPolytope(Second)
            &&this.TryPolytopeContact(First,Second,out var Touching,out Contact)){ return Touching; }
        if(!TryConvexContact(new ShapeProxy(First),new ShapeProxy(Second),0,out Contact)){ return false; }
        // ADR-0078/M0113：凸多面体（破片）が面に接触したとき、GJK の1点ではなく、もう一方の形状内にある各角から接触パッチを作る。
        if((IsPolyhedron(First)||IsPolyhedron(Second))&&HasPolytope(First)&&HasPolytope(Second)){
            Contact=ExpandPolytopeManifold(First,Second,Contact);
        }
        return true;
    }

    /// <summary>面の平面を持つ凸形状アセット（<see cref="PhysicsShapeAsset.CreateConvexPolyhedron"/>）。</summary>
    private static bool IsPolyhedron(in PhysicsCollisionShape Shape)=>
        Shape.Collider.Shape==ColliderShape.ConvexAsset&&Shape.Asset is { Kind:PhysicsShapeAssetKind.Convex,PlaneCount:>0 };

    /// <summary>角と内部形状が既知の形状。ボックスまたは凸多面体。</summary>
    private static bool HasPolytope(in PhysicsCollisionShape Shape)=>Shape.Collider.Shape==ColliderShape.Box||IsPolyhedron(Shape);

    private const int MaximumPolytopeVertices=64;

    /// <summary>ボックスのワールド座標上の角（8点）または多面体の頂点を <paramref name="Corners"/> に書き込む。格納できない、またはオーバーフローした場合は -1。</summary>
    private static int PolytopeCorners(in PhysicsCollisionShape Shape,Span<Logical.Vector3>Corners){
        if(!TryColliderCenter(Shape,out var Center)){ return -1; }
        if(Shape.Collider.Shape==ColliderShape.Box){
            var Half=Shape.Collider.HalfExtents;
            for(var Index=0;Index<8;Index++){
                var Local=new Logical.Vector3((Index&1)==0?-Half.R:Half.R,(Index&2)==0?-Half.U:Half.U,(Index&4)==0?-Half.F:Half.F);
                if(!Shape.Rotation.TryRotate(Local,out var World)){ return -1; }
                Corners[Index]=Center+World;
            }
            return 8;
        }
        var Vertices=Shape.Asset!.Vertices;
        if(Vertices.Count>Corners.Length){ return -1; }
        for(var Index=0;Index<Vertices.Count;Index++){
            if(!Shape.Rotation.TryRotate(Vertices[Index],out var World)){ return -1; }
            Corners[Index]=Center+World;
        }
        return Vertices.Count;
    }

    /// <summary>ワールド座標上の点が、各面から <paramref name="Tolerance"/> 以内でボックスまたは多面体の内部にあるか。</summary>
    private static bool PolytopeContains(in PhysicsCollisionShape Shape,Logical.Vector3 Point,LogicalScalar Tolerance){
        if(!TryColliderCenter(Shape,out var Center)||!Shape.Rotation.Conjugate().TryRotate(Point-Center,out var Local)){ return false; }
        if(Shape.Collider.Shape==ColliderShape.Box){
            var Half=Shape.Collider.HalfExtents;
            return Abs(Local.R)<=Half.R+Tolerance&&Abs(Local.U)<=Half.U+Tolerance&&Abs(Local.F)<=Half.F+Tolerance;
        }
        return Shape.Asset!.ContainsLocal(Local,Tolerance);
    }

    /// <summary>
    /// ADR-0078/M0113：GJK/EPA が2つの凸形状（少なくとも一方は凸多面体）に対して求めた接触を、接触パッチに広げる。一方の形状の角がもう一方の内部にあれば（0.1 mm以内）、その角を
    /// 接触点にする。深さは、接触法線に沿って測ったもう一方の形状の最外点から求める。最大4点を選び、最も深い点を先頭にし、その後は既に選んだ点から最も遠い点を選んで、接触面全体を覆うパッチにする。2点未満の
    /// 場合は、EPA の1点接触を維持する（辺または頂点での接触）。
    /// </summary>
    private static PhysicsContactCandidate ExpandPolytopeManifold(in PhysicsCollisionShape First,in PhysicsCollisionShape Second,in PhysicsContactCandidate Contact){
        if(!Contact.Normal.TryNormalize(out var Normal)){ return Contact; }
        Span<Logical.Vector3>FirstCorners=stackalloc Logical.Vector3[MaximumPolytopeVertices];
        Span<Logical.Vector3>SecondCorners=stackalloc Logical.Vector3[MaximumPolytopeVertices];
        var FirstCount=PolytopeCorners(First,FirstCorners);
        var SecondCount=PolytopeCorners(Second,SecondCorners);
        if(FirstCount<0||SecondCount<0){ return Contact; }
        var FirstTop=Logical.Vector3.Dot(new ShapeProxy(First).Support(Normal),Normal);
        var SecondBottom=Logical.Vector3.Dot(new ShapeProxy(Second).Support(-Normal),Normal);
        Span<Logical.Vector3>Points=stackalloc Logical.Vector3[MaximumPolytopeVertices*2];
        Span<LogicalScalar>Depths=stackalloc LogicalScalar[MaximumPolytopeVertices*2];
        var Count=0;
        var Half=LogicalScalar.One/LogicalScalar.FromInt64(2);
        for(var Index=0;Index<SecondCount;Index++){
            var Corner=SecondCorners[Index];
            var Depth=FirstTop-Logical.Vector3.Dot(Corner,Normal);
            if(Depth<-EpaTolerance||!PolytopeContains(First,Corner,EpaTolerance)){ continue; }
            Points[Count]=Corner+Normal*(Max(Depth,LogicalScalar.Zero)*Half);
            Depths[Count++]=Max(EpaTolerance,Min(Depth,Contact.Penetration+EpaTolerance));
        }
        for(var Index=0;Index<FirstCount;Index++){
            var Corner=FirstCorners[Index];
            var Depth=Logical.Vector3.Dot(Corner,Normal)-SecondBottom;
            if(Depth<-EpaTolerance||!PolytopeContains(Second,Corner,EpaTolerance)){ continue; }
            Points[Count]=Corner-Normal*(Max(Depth,LogicalScalar.Zero)*Half);
            Depths[Count++]=Max(EpaTolerance,Min(Depth,Contact.Penetration+EpaTolerance));
        }
        if(Count<2){ return Contact; }
        Span<Logical.Vector3>Patch=stackalloc Logical.Vector3[4];
        Span<LogicalScalar>PatchDepths=stackalloc LogicalScalar[4];
        var Kept=SpreadPoints(Points[..Count],Depths[..Count],Patch,PatchDepths);
        return PhysicsContactCandidate.CreatePatch(Contact.Normal,Contact.FeatureId,Patch,PatchDepths,Kept) with { SurfaceNormal=Contact.SurfaceNormal };
    }

    private const int MaximumPolytopePlanes=64;

    /// <summary>ボックス（6面）または多面体のワールド座標上の面平面（外向き法線と距離）を書き込む。格納できない、またはオーバーフローした場合は -1。</summary>
    private static int PolytopePlanes(in PhysicsCollisionShape Shape,Span<Logical.Vector3>Normals,Span<LogicalScalar>Distances){
        if(!TryColliderCenter(Shape,out var Center)){ return -1; }
        if(Shape.Collider.Shape==ColliderShape.Box){
            Span<Logical.Vector3>Axes=stackalloc Logical.Vector3[3];
            if(!TryAxes(Shape.Rotation,Axes)){ return -1; }
            var Half=Shape.Collider.HalfExtents;
            for(var Axis=0;Axis<3;Axis++){
                var Extent=GetAxis(Half,Axis);
                var Along=Logical.Vector3.Dot(Axes[Axis],Center);
                Normals[Axis*2]=Axes[Axis];
                Distances[Axis*2]=Along+Extent;
                Normals[Axis*2+1]=-Axes[Axis];
                Distances[Axis*2+1]=Extent-Along;
            }
            return 6;
        }
        var Asset=Shape.Asset!;
        if(Asset.PlaneCount>Normals.Length){ return -1; }
        for(var Plane=0;Plane<Asset.PlaneCount;Plane++){
            if(!Shape.Rotation.TryRotate(Asset.PlaneNormal(Plane),out var Normal)){ return -1; }
            Normals[Plane]=Normal;
            Distances[Plane]=Logical.Vector3.Dot(Normal,Center)+Asset.PlaneDistance(Plane);
        }
        return Asset.PlaneCount;
    }

    private static bool Inside(ReadOnlySpan<Logical.Vector3>Normals,ReadOnlySpan<LogicalScalar>Distances,Logical.Vector3 Point){
        for(var Plane=0;Plane<Normals.Length;Plane++){
            if(Logical.Vector3.Dot(Normals[Plane],Point)>Distances[Plane]+EpaTolerance){ return false; }
        }
        return true;
    }

    /// <summary>
    /// 1つの姿勢におけるワールド空間の凸形状。各角、外向き面平面、中心、および形状全体を囲む中心を基準とした球の半径を保持する。多面体の座標枠はアセットごとに保持し、姿勢が変わったときだけ再作成する。これに
    /// より、1ティック中にボディが関わるすべての形状対で回転計算を共有できる（Q64.64 では回転に約10 µs、内積に約1 µsかかる）。
    /// </summary>
    private sealed class PolytopeFrame {
        public readonly Logical.Vector3[]Corners=new Logical.Vector3[MaximumPolytopeVertices];
        public readonly Logical.Vector3[]Normals=new Logical.Vector3[MaximumPolytopePlanes];
        public readonly LogicalScalar[]Distances=new LogicalScalar[MaximumPolytopePlanes];
        public int CornerCount;
        public int PlaneCount;
        public Logical.Vector3 Center;
        public LogicalScalar Radius;
        public Logical.Vector3 Position;
        public LogicalQuaternion Rotation;
        public Logical.Vector3 ColliderCenter;
        public Logical.Vector3 HalfExtents;
        public bool Valid;
        public ReadOnlySpan<Logical.Vector3>CornerSpan=>this.Corners.AsSpan(0,this.CornerCount);
        public ReadOnlySpan<Logical.Vector3>NormalSpan=>this.Normals.AsSpan(0,this.PlaneCount);
        public ReadOnlySpan<LogicalScalar>DistanceSpan=>this.Distances.AsSpan(0,this.PlaneCount);
    }
    private readonly Dictionary<PhysicsShapeAsset,PolytopeFrame>PolyhedronFrames=new(ReferenceEqualityComparer.Instance);
    private readonly PolytopeFrame FirstBoxFrame=new();
    private readonly PolytopeFrame SecondBoxFrame=new();
    /// <summary>形状対の両方が同一の多面体アセットである場合の、第2形状の座標枠（そのような各形状対について再作成する）。</summary>
    private readonly PolytopeFrame SharedSecondFrame=new();
    private const int MaximumPolyhedronFrames=4096;

    /// <summary>
    /// ボックスまたは多面体のワールド座標枠（格納不能またはオーバーフロー時は null）。<paramref name="Taken"/> は形状対の第1形状がすでに保持している座標枠。同じ破砕アセットから
    /// 作られた2つのボディ（同じ調理結果を使う箱など）は各破片の衝突形状を共有するため、第2形状で第1形状の座標枠を上書きしてはならない。上書きすると形状対が自身と衝突判定され、完全に重なったものとして扱わ
    /// れる（ボディが互いに沈み込み、積み上げた物体がいつまでも跳ね続ける）。
    /// </summary>
    private PolytopeFrame?Frame(in PhysicsCollisionShape Shape,bool First,PolytopeFrame?Taken=null){
        PolytopeFrame Frame;
        if(Shape.Collider.Shape==ColliderShape.Box){
            Frame=First?this.FirstBoxFrame:this.SecondBoxFrame;
            if(Frame.Valid&&Frame.Position==Shape.Position&&Frame.Rotation==Shape.Rotation&&Frame.ColliderCenter==Shape.Collider.Center&&Frame.HalfExtents==Shape.Collider.HalfExtents){ return Frame; }
        }
        else {
            var Asset=Shape.Asset!;
            if(!this.PolyhedronFrames.TryGetValue(Asset,out var Existing)){
                if(this.PolyhedronFrames.Count>=MaximumPolyhedronFrames){ this.PolyhedronFrames.Clear(); }
                Existing=new PolytopeFrame();
                this.PolyhedronFrames.Add(Asset,Existing);
            }
            Frame=Existing;
            if(ReferenceEquals(Frame,Taken)){ Frame=this.SharedSecondFrame; }
            else if(Frame.Valid&&Frame.Position==Shape.Position&&Frame.Rotation==Shape.Rotation&&Frame.ColliderCenter==Shape.Collider.Center){ return Frame; }
        }
        Frame.Valid=false;
        var Corners=PolytopeCorners(Shape,Frame.Corners);
        var Planes=PolytopePlanes(Shape,Frame.Normals,Frame.Distances);
        if(Corners<4||Planes<4||!TryColliderCenter(Shape,out var Center)){ return null; }
        Frame.CornerCount=Corners;
        Frame.PlaneCount=Planes;
        Frame.Center=Center;
        var Reach=LogicalScalar.Zero;
        for(var Index=0;Index<Corners;Index++){
            var Distance=(Frame.Corners[Index]-Center).LengthSquared;
            if(Distance>Reach){ Reach=Distance; }
        }
        Frame.Radius=LogicalScalar.TrySquareRoot(Reach,out var Radius)?Radius:LogicalScalar.MaxValue;
        Frame.Position=Shape.Position;
        Frame.Rotation=Shape.Rotation;
        Frame.ColliderCenter=Shape.Collider.Center;
        Frame.HalfExtents=Shape.Collider.HalfExtents;
        Frame.Valid=true;
        return Frame;
    }

    /// <summary>
    /// ADR-0078/M0113：GJK/EPA の代わりに、2つの凸形状（それぞれボックスまたは凸多面体で、少なくとも一方は多面体）を面平面で判定する。形状を囲む2つの球が接触しなければ、すぐに非接触と
    /// 判断する。もう一方の形状の全頂点が面の外側（0.1 mmを超える距離）にある面が見つかれば、非接触と判断する。そうでなければ、重なりが最小の面から法線と深さを求め、その面について相手形状の内部にあるす
    /// べての角を接触パッチにする（<see cref="ExpandPolytopeManifold"/> と同様）。内部の角が見つからず判定できない場合は false を返す。辺同士の交差や、辺と辺の軸だ
    /// けで分離できる2形状などを、GJK/EPA で判定する。
    /// </summary>
    private bool TryPolytopeContact(in PhysicsCollisionShape First,in PhysicsCollisionShape Second,out bool Touching,out PhysicsContactCandidate Contact){
        Touching=false;
        Contact=default;
        if(this.Frame(First,true) is not { }A||this.Frame(Second,false,A) is not { }B){ return false; }
        var Reach=A.Radius+B.Radius+EpaTolerance;
        if((B.Center-A.Center).LengthSquared>Reach*Reach){ return true; }
        var FirstCorners=A.CornerSpan;
        var SecondCorners=B.CornerSpan;
        var FirstNormals=A.NormalSpan;
        var SecondNormals=B.NormalSpan;
        var FirstDistances=A.DistanceSpan;
        var SecondDistances=B.DistanceSpan;
        var BestDepth=LogicalScalar.MaxValue;
        var Normal=Logical.Vector3.UnitU;
        uint Feature=0;
        for(var Plane=0;Plane<FirstNormals.Length;Plane++){
            var Lowest=LogicalScalar.MaxValue;
            foreach(var Corner in SecondCorners){
                var Height=Logical.Vector3.Dot(FirstNormals[Plane],Corner);
                if(Height<Lowest){ Lowest=Height; }
            }
            var Gap=Lowest-FirstDistances[Plane];
            if(Gap>EpaTolerance){ return true; }
            if(-Gap<BestDepth){ BestDepth=-Gap;Normal=FirstNormals[Plane];Feature=(uint)Plane; }
        }
        for(var Plane=0;Plane<SecondNormals.Length;Plane++){
            var Lowest=LogicalScalar.MaxValue;
            foreach(var Corner in FirstCorners){
                var Height=Logical.Vector3.Dot(SecondNormals[Plane],Corner);
                if(Height<Lowest){ Lowest=Height; }
            }
            var Gap=Lowest-SecondDistances[Plane];
            if(Gap>EpaTolerance){ return true; }
            if(-Gap<BestDepth){ BestDepth=-Gap;Normal=-SecondNormals[Plane];Feature=(uint)(MaximumPolytopePlanes+Plane); }
        }
        var FirstTop=LogicalScalar.MinValue;
        foreach(var Corner in FirstCorners){
            var Height=Logical.Vector3.Dot(Corner,Normal);
            if(Height>FirstTop){ FirstTop=Height; }
        }
        var SecondBottom=LogicalScalar.MaxValue;
        foreach(var Corner in SecondCorners){
            var Height=Logical.Vector3.Dot(Corner,Normal);
            if(Height<SecondBottom){ SecondBottom=Height; }
        }
        Span<Logical.Vector3>Points=stackalloc Logical.Vector3[MaximumPolytopeVertices*2];
        Span<LogicalScalar>Depths=stackalloc LogicalScalar[MaximumPolytopeVertices*2];
        var Count=0;
        var Half=LogicalScalar.One/LogicalScalar.FromInt64(2);
        var Limit=Max(BestDepth,LogicalScalar.Zero)+EpaTolerance;
        foreach(var Corner in SecondCorners){
            var Depth=FirstTop-Logical.Vector3.Dot(Corner,Normal);
            if(Depth<-EpaTolerance||!Inside(FirstNormals,FirstDistances,Corner)){ continue; }
            Points[Count]=Corner+Normal*(Max(Depth,LogicalScalar.Zero)*Half);
            Depths[Count++]=Max(EpaTolerance,Min(Depth,Limit));
        }
        foreach(var Corner in FirstCorners){
            var Depth=Logical.Vector3.Dot(Corner,Normal)-SecondBottom;
            if(Depth<-EpaTolerance||!Inside(SecondNormals,SecondDistances,Corner)){ continue; }
            Points[Count]=Corner-Normal*(Max(Depth,LogicalScalar.Zero)*Half);
            Depths[Count++]=Max(EpaTolerance,Min(Depth,Limit));
        }
        if(Count==0){ return false; }
        Span<Logical.Vector3>Patch=stackalloc Logical.Vector3[4];
        Span<LogicalScalar>PatchDepths=stackalloc LogicalScalar[4];
        var Kept=SpreadPoints(Points[..Count],Depths[..Count],Patch,PatchDepths);
        Contact=PhysicsContactCandidate.CreatePatch(Normal,Feature,Patch,PatchDepths,Kept);
        Touching=true;
        return true;
    }
    /// <summary>
    /// <paramref name="Points"/> から最大4点を選び、入力された順序のまま返す。これにより各点はティック間で同じスロットとウォームスタート済み力積を保つ。まず最も深い点を選び、その後
    /// は選択済みの点から最も遠い点を順に選び、接触領域を幅広く覆うパッチにする。深さの差が0.5 mm以内、または距離の差が1 mm²以内なら同値として、先に現れた点を選ぶ。面に載ったボディの角は深さがほぼ
    /// 等しいため、毎ティック選択が入れ替わるとウォームスタート済み力積が別の角へ移り、ボディが揺れ続ける。
    /// </summary>
    private static int SpreadPoints(ReadOnlySpan<Logical.Vector3>Points,ReadOnlySpan<LogicalScalar>Depths,Span<Logical.Vector3>Patch,Span<LogicalScalar>PatchDepths){
        var First=0;
        for(var Index=1;Index<Points.Length;Index++){
            if(Depths[Index]>Depths[First]+SameDepth){ First=Index; }
        }
        Span<bool>Taken=stackalloc bool[Points.Length];
        Span<int>Chosen=stackalloc int[4];
        Taken[First]=true;
        Chosen[0]=First;
        var Kept=1;
        // M0124：まず面に入り込んだ点（深さが正の点）を広げて配置し、残ったスロットにだけ予測接触点（深さが負の、
        // 面から少し浮いた角など）を割り当てる。遠く離れた予測接触点が、ボディを支える稜線の反対端より先に選ばれ、ボディが1点を軸に回転していた。
        var EnteredOnly=Depths[First]>LogicalScalar.Zero;
        while(Kept<4){
            var Best=-1;
            var BestDistance=LogicalScalar.Zero;
            for(var Index=0;Index<Points.Length;Index++){
                if(Taken[Index]||EnteredOnly&&Depths[Index]<=LogicalScalar.Zero){ continue; }
                var Nearest=LogicalScalar.MaxValue;
                for(var Pick=0;Pick<Kept;Pick++){
                    var Distance=(Points[Index]-Points[Chosen[Pick]]).LengthSquared;
                    if(Distance<Nearest){ Nearest=Distance; }
                }
                if(Best<0?Nearest>LogicalScalar.Zero:Nearest>BestDistance+SameDistanceSquared){ Best=Index;BestDistance=Nearest; }
            }
            // 既に採用した点と重なる（0.1 mm以内の）点は、追加しても効果がない。
            if(Best<0||BestDistance<=EpaTolerance*EpaTolerance){
                if(EnteredOnly){ EnteredOnly=false;continue; }
                break;
            }
            Taken[Best]=true;
            Chosen[Kept++]=Best;
        }
        Chosen[..Kept].Sort();
        for(var Index=0;Index<Kept;Index++){
            Patch[Index]=Points[Chosen[Index]];
            PatchDepths[Index]=Depths[Chosen[Index]];
        }
        return Kept;
    }
    private static readonly LogicalScalar SameDepth=LogicalScalar.FromSingle(0.0005f);
    private static readonly LogicalScalar SameDistanceSquared=LogicalScalar.FromSingle(0.000001f);

    private readonly List<PhysicsContactCandidate>CompoundCandidates=[];
    private readonly List<int>CompoundChildren=[];
    private readonly List<Logical.Vector3>CompoundPoints=[];
    private readonly List<LogicalScalar>CompoundDepths=[];

    /// <summary>複合形状の子要素1つ。複合形状と同じ位置に配置する。</summary>
    private static PhysicsCollisionShape CompoundChild(in PhysicsCollisionShape Compound,PhysicsShapeAsset Child)=>
        new(Compound.Collider with { Shape=ColliderShape.ConvexAsset,Asset=Child.Id },Compound.Position,Compound.Rotation,Child);

    private readonly List<PhysicsContactCandidate>ChildPatches=[];
    private readonly List<bool>CompoundUsed=[];

    /// <summary>
    /// ADR-0078/M0113：複合形状（複数の破片からなる破片）と別の形状、または複合形状同士の接触を求める。境界が重なる各子要素を、それぞれ相手形状（または相手側の子要素）と判定する。子要素と
    /// メッシュの接触では、面の向きごとにパッチができる。最も深い子要素パッチの法線を基準にし、そこから約18度以内にある各パッチの点を1つの最大4点のパッチにまとめる（深い点を先にし、その後は広がりが最大に
    /// なるよう選ぶ）。M0124：三角形メッシュとの接触では、残った子要素パッチも同様に次の向きとしてまとめる（残った点のうち最深のものから始め、最大
    /// <see cref="MaximumContactPatches"/> 個）。先行パッチの点から1 mm以内にある点は除外する。凸形状との接触では向きは1つだけとする。この処理により、複数の破片が接地
    /// する破片は、接触するメッシュの各面で支えられる。
    /// </summary>
    private bool TryCompoundContacts(in PhysicsCollisionShape First,in PhysicsCollisionShape Second,List<PhysicsContactCandidate>Patches){
        this.CompoundCandidates.Clear();
        this.CompoundChildren.Clear();
        var FirstCompound=First.Collider.Shape==ColliderShape.Compound;
        var SecondCompound=Second.Collider.Shape==ColliderShape.Compound;
        if(FirstCompound&&First.Asset is not { Kind:PhysicsShapeAssetKind.Compound }||SecondCompound&&Second.Asset is not { Kind:PhysicsShapeAssetKind.Compound }){ return false; }
        var FirstChildren=FirstCompound?First.Asset!.Children.Count:1;
        var SecondChildren=SecondCompound?Second.Asset!.Children.Count:1;
        var SecondWhole=SecondCompound?default:this.CalculateBounds(Second);
        for(var FirstIndex=0;FirstIndex<FirstChildren;FirstIndex++){
            var FirstShape=FirstCompound?CompoundChild(First,First.Asset!.Children[FirstIndex]):First;
            var FirstBounds=this.CalculateBounds(FirstShape);
            if(!SecondCompound&&!FirstBounds.Intersects(SecondWhole)){ continue; }
            for(var SecondIndex=0;SecondIndex<SecondChildren;SecondIndex++){
                var SecondShape=SecondCompound?CompoundChild(Second,Second.Asset!.Children[SecondIndex]):Second;
                if(SecondCompound&&!FirstBounds.Intersects(this.CalculateBounds(SecondShape))){ continue; }
                this.ChildPatches.Clear();
                if(!this.TryCreateContacts(FirstShape,SecondShape,this.ChildPatches)){ continue; }
                foreach(var Candidate in this.ChildPatches){
                    this.CompoundCandidates.Add(Candidate);
                    this.CompoundChildren.Add(FirstIndex*SecondChildren+SecondIndex);
                }
            }
        }
        if(this.CompoundCandidates.Count==0){ return false; }
        this.CompoundUsed.Clear();
        for(var Index=0;Index<this.CompoundCandidates.Count;Index++){ this.CompoundUsed.Add(false); }
        var Before=Patches.Count;
        Span<Logical.Vector3>Patch=stackalloc Logical.Vector3[4];
        Span<LogicalScalar>PatchDepths=stackalloc LogicalScalar[4];
        // 凸形状（箱形の床、別の破片）との接触は従来どおり1つの向きとする。M0124 で向きを増やしたところ、
        // 破壊サンプルの破片の落ち着き方が変わり、爆発が最後の箱に届かなくなった。1つのボディ内に複数の面向きがあるのはメッシュだけ。
        var MostPatches=First.Collider.Shape==ColliderShape.StaticTriangleMesh||Second.Collider.Shape==ColliderShape.StaticTriangleMesh?MaximumContactPatches:1;
        while(Patches.Count-Before<MostPatches){
            var Deepest=-1;
            for(var Index=0;Index<this.CompoundCandidates.Count;Index++){
                if(this.CompoundUsed[Index]){ continue; }
                if(Deepest<0||this.CompoundCandidates[Index].Penetration>this.CompoundCandidates[Deepest].Penetration+SameDepth){ Deepest=Index; }
            }
            if(Deepest<0){ break; }
            var Best=this.CompoundCandidates[Deepest];
            this.CompoundUsed[Deepest]=true;
            if(!Best.Normal.TryNormalize(out var Normal)){ continue; }
            this.CompoundPoints.Clear();
            this.CompoundDepths.Clear();
            for(var Index=0;Index<this.CompoundCandidates.Count;Index++){
                var Candidate=this.CompoundCandidates[Index];
                if(Index!=Deepest&&(this.CompoundUsed[Index]||!Candidate.Normal.TryNormalize(out var CandidateNormal)||Logical.Vector3.Dot(CandidateNormal,Normal)<SameOrientation)){ continue; }
                this.CompoundUsed[Index]=true;
                for(var Point=0;Point<Candidate.Count;Point++){
                    var Position=Candidate.GetPosition(Point);
                    if(NearAnEarlierPatch(Patches,Before,Position)){ continue; }
                    this.CompoundPoints.Add(Position);
                    this.CompoundDepths.Add(Candidate.GetPenetration(Point));
                }
            }
            if(this.CompoundPoints.Count==0){ continue; }
            var Kept=SpreadPoints(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(this.CompoundPoints),System.Runtime.InteropServices.CollectionsMarshal.AsSpan(this.CompoundDepths),Patch,PatchDepths);
            // 形状要素には最深の子要素対を記録し、ソルバーのウォームスタートがティックごとに同じ子要素を追跡できるようにする。
            var Feature=unchecked(((uint)this.CompoundChildren[Deepest]<<16)^Best.FeatureId);
            Patches.Add(PhysicsContactCandidate.CreatePatch(Best.Normal,Feature,Patch,PatchDepths,Kept) with { SurfaceNormal=Best.SurfaceNormal });
        }
        return Patches.Count>Before;
    }

    /// <summary><paramref name="Position"/> が、<paramref name="Before"/> 以降に追加されたパッチのいずれかの点から1 mm以内にあるか（同じ点をすでに保持しているか）。</summary>
    private static bool NearAnEarlierPatch(List<PhysicsContactCandidate>Patches,int Before,Logical.Vector3 Position){
        for(var Index=Before;Index<Patches.Count;Index++){
            var Earlier=Patches[Index];
            for(var Point=0;Point<Earlier.Count;Point++){
                if((Earlier.GetPosition(Point)-Position).LengthSquared<=SameDistanceSquared){ return true; }
            }
        }
        return false;
    }

    public PhysicsAabb CalculateBounds(in PhysicsCollisionShape Shape){
        if(Shape.Collider.Shape is not (ColliderShape.ConvexAsset or ColliderShape.StaticTriangleMesh or ColliderShape.Compound)){
            // キャラクターとスプリングアームの問い合わせでは、ティックごとに同じカプセルの境界を何十回も求める。その
            // サポートオフセットは基本形状の寸法と回転だけで決まる。
            ShapeProxy PrimitiveProxy=new(Shape);
            PrimitiveBoundsKey Key=new(Shape.Collider.Shape,Shape.Collider.Center,Shape.Collider.HalfExtents,Shape.Collider.Radius,Shape.Collider.HalfHeight,Shape.Rotation);
            if(!this.PrimitiveBounds.TryGetValue(Key,out AssetBoundsEntry Primitive)){
                if(this.PrimitiveBounds.Count>=MaximumPrimitiveBoundsEntries){ this.PrimitiveBounds.Clear(); }
                Primitive=CreateBoundsEntry(PrimitiveProxy,Shape.Rotation,Shape.Collider.Center);
                this.PrimitiveBounds.Add(Key,Primitive);
            }
            return OffsetBounds(PrimitiveProxy.Center,Primitive);
        }
        if(Shape.Asset is null){ throw new InvalidOperationException("Cooked shape asset is unavailable."); }
        // アセットのサポート判定は全頂点を走査し、静的メッシュの境界も移動していないのにティックごとに複数回求める。
        // プロキシ中心からの6つのサポート点は、
        // アセット、回転、コライダー中心だけで決まり、平行移動は正確な加算なので、キャッシュした
        // エントリーから CalculateBoundsUncached とビット単位で同じ結果を再現できる。
        ShapeProxy Proxy=new(Shape);
        AssetBoundsEntry Entry;
        if(!this.AssetBounds.TryGetValue(Shape.Asset,out var Slot)
            ||Slot.Entry.Rotation!=Shape.Rotation||Slot.Entry.ColliderCenter!=Shape.Collider.Center){
            Entry=CreateBoundsEntry(Proxy,Shape.Rotation,Shape.Collider.Center);
            if(Slot is null){
                this.AssetBounds.AddOrUpdate(Shape.Asset,new AssetBoundsSlot { Entry=Entry });
            } else {
                Slot.Entry=Entry;
            }
        } else {
            Entry=Slot.Entry;
        }
        return OffsetBounds(Proxy.Center,Entry);
    }

    private static AssetBoundsEntry CreateBoundsEntry(in ShapeProxy Proxy,LogicalQuaternion Rotation,Logical.Vector3 ColliderCenter)=>new(
        Rotation,ColliderCenter,
        Proxy.Support(Logical.Vector3.UnitR)-Proxy.Center,Proxy.Support(Logical.Vector3.UnitU)-Proxy.Center,Proxy.Support(Logical.Vector3.UnitF)-Proxy.Center,
        Proxy.Support(-Logical.Vector3.UnitR)-Proxy.Center,Proxy.Support(-Logical.Vector3.UnitU)-Proxy.Center,Proxy.Support(-Logical.Vector3.UnitF)-Proxy.Center);

    private static PhysicsAabb OffsetBounds(Logical.Vector3 Center,in AssetBoundsEntry Entry)=>new(
        new Logical.Vector3((Center+Entry.NegativeR).R,(Center+Entry.NegativeU).U,(Center+Entry.NegativeF).F),
        new Logical.Vector3((Center+Entry.PositiveR).R,(Center+Entry.PositiveU).U,(Center+Entry.PositiveF).F));

    public static PhysicsAabb CalculateBoundsUncached(in PhysicsCollisionShape Shape){
        if(Shape.Collider.Shape is ColliderShape.ConvexAsset or ColliderShape.StaticTriangleMesh or ColliderShape.Compound){
            if(Shape.Asset is null){ throw new InvalidOperationException("Cooked shape asset is unavailable."); }
        }
        ShapeProxy Proxy=new(Shape);
        Logical.Vector3 Maximum=new(
            Proxy.Support(Logical.Vector3.UnitR).R,
            Proxy.Support(Logical.Vector3.UnitU).U,
            Proxy.Support(Logical.Vector3.UnitF).F);
        Logical.Vector3 Minimum=new(
            Proxy.Support(-Logical.Vector3.UnitR).R,
            Proxy.Support(-Logical.Vector3.UnitU).U,
            Proxy.Support(-Logical.Vector3.UnitF).F);
        return new PhysicsAabb(Minimum,Maximum);
    }

    private static bool TryBoxBoxContact(
        in PhysicsCollisionShape First,in PhysicsCollisionShape Second,
        out PhysicsContactCandidate Contact){
        Contact=default;
        Span<Logical.Vector3> FirstAxes=stackalloc Logical.Vector3[3];
        Span<Logical.Vector3> SecondAxes=stackalloc Logical.Vector3[3];
        if(!TryAxes(First.Rotation,FirstAxes)||!TryAxes(Second.Rotation,SecondAxes)
            ||!TryColliderCenter(First,out Logical.Vector3 FirstCenter)
            ||!TryColliderCenter(Second,out Logical.Vector3 SecondCenter)){ return false; }
        Logical.Vector3 Delta=SecondCenter-FirstCenter;
        LogicalScalar Minimum=LogicalScalar.MaxValue;
        Logical.Vector3 Best=default;
        uint Feature=0;
        uint CandidateFeature=0;
        for(int Index=0;Index<3;Index++){
            if(!TestObbAxis(First,Second,FirstAxes,SecondAxes,Delta,FirstAxes[Index],CandidateFeature++,ref Minimum,ref Best,ref Feature)){ return false; }
        }
        for(int Index=0;Index<3;Index++){
            if(!TestObbAxis(First,Second,FirstAxes,SecondAxes,Delta,SecondAxes[Index],CandidateFeature++,ref Minimum,ref Best,ref Feature)){ return false; }
        }
        for(int FirstIndex=0;FirstIndex<3;FirstIndex++){
            for(int SecondIndex=0;SecondIndex<3;SecondIndex++){
                Logical.Vector3 Axis=Logical.Vector3.Cross(FirstAxes[FirstIndex],SecondAxes[SecondIndex]);
                if(Axis.LengthSquared<=EpaTolerance*EpaTolerance){ CandidateFeature++;continue; }
                if(!TestObbAxis(First,Second,FirstAxes,SecondAxes,Delta,Axis,CandidateFeature++,ref Minimum,ref Best,ref Feature)){ return false; }
            }
        }
        if(Best.LengthSquared.IsZero){ return false; }
        if(Logical.Vector3.Dot(Best,Delta)<LogicalScalar.Zero){ Best=-Best; }
        return TryBuildBoxPatch(
            First,Second,FirstAxes,SecondAxes,FirstCenter,SecondCenter,Best,Minimum,Feature,out Contact);
    }

    private static bool TryBuildBoxPatch(
        in PhysicsCollisionShape First,in PhysicsCollisionShape Second,
        Span<Logical.Vector3> FirstAxes,Span<Logical.Vector3> SecondAxes,
        Logical.Vector3 FirstCenter,Logical.Vector3 SecondCenter,
        Logical.Vector3 Normal,LogicalScalar Minimum,uint Feature,
        out PhysicsContactCandidate Contact){
        Contact=default;
        if(Feature>=6){
            ShapeProxy FirstProxy=new(First);
            ShapeProxy SecondProxy=new(Second);
            Logical.Vector3 Position=Midpoint(FirstProxy.Support(Normal),SecondProxy.Support(-Normal));
            Contact=new PhysicsContactCandidate(Position,Normal,Minimum,Feature);
            return true;
        }
        bool ReferenceIsFirst=Feature<3;
        int ReferenceAxis=checked((int)(Feature%3));
        Span<Logical.Vector3> ReferenceAxes=ReferenceIsFirst?FirstAxes:SecondAxes;
        Span<Logical.Vector3> IncidentAxes=ReferenceIsFirst?SecondAxes:FirstAxes;
        Logical.Vector3 ReferenceCenter=ReferenceIsFirst?FirstCenter:SecondCenter;
        Logical.Vector3 IncidentCenter=ReferenceIsFirst?SecondCenter:FirstCenter;
        Logical.Vector3 ReferenceExtents=ReferenceIsFirst?First.Collider.HalfExtents:Second.Collider.HalfExtents;
        Logical.Vector3 IncidentExtents=ReferenceIsFirst?Second.Collider.HalfExtents:First.Collider.HalfExtents;
        Logical.Vector3 ReferenceNormal=ReferenceIsFirst?Normal:-Normal;
        LogicalScalar ReferenceExtent=GetAxis(ReferenceExtents,ReferenceAxis);
        LogicalScalar ReferenceSign=Logical.Vector3.Dot(ReferenceAxes[ReferenceAxis],ReferenceNormal)>=LogicalScalar.Zero
            ?LogicalScalar.One:-LogicalScalar.One;
        Logical.Vector3 ReferenceFaceCenter=ReferenceCenter+ReferenceAxes[ReferenceAxis]*(ReferenceExtent*ReferenceSign);

        int IncidentAxis=0;
        LogicalScalar Alignment=Abs(Logical.Vector3.Dot(IncidentAxes[0],ReferenceNormal));
        for(int Axis=1;Axis<3;Axis++){
            LogicalScalar Candidate=Abs(Logical.Vector3.Dot(IncidentAxes[Axis],ReferenceNormal));
            if(Candidate>Alignment){ Alignment=Candidate;IncidentAxis=Axis; }
        }
        LogicalScalar IncidentSign=Logical.Vector3.Dot(IncidentAxes[IncidentAxis],ReferenceNormal)>LogicalScalar.Zero
            ?-LogicalScalar.One:LogicalScalar.One;
        Logical.Vector3 IncidentFaceCenter=IncidentCenter
            +IncidentAxes[IncidentAxis]*(GetAxis(IncidentExtents,IncidentAxis)*IncidentSign);
        int IncidentSide0=(IncidentAxis+1)%3;
        int IncidentSide1=(IncidentAxis+2)%3;
        Logical.Vector3 IncidentOffset0=IncidentAxes[IncidentSide0]*GetAxis(IncidentExtents,IncidentSide0);
        Logical.Vector3 IncidentOffset1=IncidentAxes[IncidentSide1]*GetAxis(IncidentExtents,IncidentSide1);
        Span<Logical.Vector3> PolygonA=stackalloc Logical.Vector3[8];
        Span<Logical.Vector3> PolygonB=stackalloc Logical.Vector3[8];
        PolygonA[0]=IncidentFaceCenter-IncidentOffset0-IncidentOffset1;
        PolygonA[1]=IncidentFaceCenter+IncidentOffset0-IncidentOffset1;
        PolygonA[2]=IncidentFaceCenter+IncidentOffset0+IncidentOffset1;
        PolygonA[3]=IncidentFaceCenter-IncidentOffset0+IncidentOffset1;
        int Count=4;
        int ReferenceSide0=(ReferenceAxis+1)%3;
        int ReferenceSide1=(ReferenceAxis+2)%3;
        Count=ClipPolygon(PolygonA,Count,PolygonB,ReferenceCenter,ReferenceAxes[ReferenceSide0],GetAxis(ReferenceExtents,ReferenceSide0));
        Count=ClipPolygon(PolygonB,Count,PolygonA,ReferenceCenter,-ReferenceAxes[ReferenceSide0],GetAxis(ReferenceExtents,ReferenceSide0));
        Count=ClipPolygon(PolygonA,Count,PolygonB,ReferenceCenter,ReferenceAxes[ReferenceSide1],GetAxis(ReferenceExtents,ReferenceSide1));
        Count=ClipPolygon(PolygonB,Count,PolygonA,ReferenceCenter,-ReferenceAxes[ReferenceSide1],GetAxis(ReferenceExtents,ReferenceSide1));
        Span<Logical.Vector3> Points=stackalloc Logical.Vector3[8];
        Span<LogicalScalar> Penetrations=stackalloc LogicalScalar[8];
        int PointCount=0;
        for(int Index=0;Index<Count;Index++){
            LogicalScalar Separation=Logical.Vector3.Dot(PolygonA[Index]-ReferenceFaceCenter,ReferenceNormal);
            // 少し浮いた角も予測の接触点（負の貫入量）として残す。残さないと、傾いた箱は支える角が毎ティック入れ替わって揺れ続ける。
            if(Separation>BoxPatchMargin){ continue; }
            Logical.Vector3 Point=PolygonA[Index]-ReferenceNormal*(Separation/LogicalScalar.FromInt64(2));
            bool Duplicate=false;
            for(int Existing=0;Existing<PointCount;Existing++){
                if((Points[Existing]-Point).LengthSquared<=EpaTolerance*EpaTolerance){ Duplicate=true;break; }
            }
            if(Duplicate){ continue; }
            Points[PointCount]=Point;
            Penetrations[PointCount]=Separation>EpaTolerance?-Separation:Max(EpaTolerance,-Separation);
            PointCount++;
        }
        if(PointCount==0){
            Contact=new PhysicsContactCandidate(
                Midpoint(FirstCenter,SecondCenter),Normal,Minimum,Feature);
            return true;
        }
        if(PointCount>4){
            Span<Logical.Vector3> Patch=stackalloc Logical.Vector3[4];
            Span<LogicalScalar> PatchDepths=stackalloc LogicalScalar[4];
            var Kept=SpreadPoints(Points[..PointCount],Penetrations[..PointCount],Patch,PatchDepths);
            Contact=PhysicsContactCandidate.CreatePatch(Normal,Feature,Patch,PatchDepths,Kept);
            return true;
        }
        Contact=PhysicsContactCandidate.CreatePatch(Normal,Feature,Points,Penetrations,PointCount);
        return true;
    }

    /// <summary>
    /// 2 点の中点。和の半分は、端数の切り捨て方が原点からの向きで変わり、和が数値の範囲を超える遠い所では求まらない。
    /// 差は場所によらないので、差の半分を足す。差が範囲を超えるのは 2 点の符号が逆のときだけで、そのときの和は超えない。
    /// </summary>
    private static Logical.Vector3 Midpoint(Logical.Vector3 First,Logical.Vector3 Second){
        return new(Middle(First.R,Second.R),Middle(First.U,Second.U),Middle(First.F,Second.F));

        static LogicalScalar Middle(LogicalScalar First,LogicalScalar Second){
            var Two=LogicalScalar.FromInt64(2);
            if(LogicalScalar.TrySubtract(Second,First,out var Difference)){ return First+Difference/Two; }
            return (First+Second)/Two;
        }
    }

    private static int ClipPolygon(
        Span<Logical.Vector3> Input,int Count,Span<Logical.Vector3> Output,
        Logical.Vector3 PlaneCenter,Logical.Vector3 PlaneNormal,LogicalScalar Limit){
        if(Count==0){ return 0; }
        int OutputCount=0;
        Logical.Vector3 Previous=Input[Count-1];
        LogicalScalar PreviousDistance=Logical.Vector3.Dot(Previous-PlaneCenter,PlaneNormal)-Limit;
        bool PreviousInside=PreviousDistance<=LogicalScalar.Zero;
        for(int Index=0;Index<Count;Index++){
            Logical.Vector3 Current=Input[Index];
            LogicalScalar CurrentDistance=Logical.Vector3.Dot(Current-PlaneCenter,PlaneNormal)-Limit;
            bool CurrentInside=CurrentDistance<=LogicalScalar.Zero;
            if(CurrentInside!=PreviousInside){
                LogicalScalar Denominator=PreviousDistance-CurrentDistance;
                if(!Denominator.IsZero){
                    LogicalScalar T=PreviousDistance/Denominator;
                    Output[OutputCount++]=Previous+(Current-Previous)*T;
                }
            }
            if(CurrentInside){ Output[OutputCount++]=Current; }
            Previous=Current;
            PreviousDistance=CurrentDistance;
            PreviousInside=CurrentInside;
        }
        return OutputCount;
    }

    private static LogicalScalar GetAxis(Logical.Vector3 Value,int Axis)=>Axis switch {
        0=>Value.R,1=>Value.U,2=>Value.F,_=>throw new ArgumentOutOfRangeException(nameof(Axis)),
    };

    private static bool TestObbAxis(
        in PhysicsCollisionShape First,in PhysicsCollisionShape Second,
        Span<Logical.Vector3> FirstAxes,Span<Logical.Vector3> SecondAxes,Logical.Vector3 Delta,
        Logical.Vector3 Axis,uint CandidateFeature,
        ref LogicalScalar Minimum,ref Logical.Vector3 Best,ref uint Feature){
        if(!Axis.TryNormalize(out Logical.Vector3 Unit)){ return true; }
        LogicalScalar FirstRadius=ProjectionRadius(First.Collider.HalfExtents,FirstAxes,Unit);
        LogicalScalar SecondRadius=ProjectionRadius(Second.Collider.HalfExtents,SecondAxes,Unit);
        LogicalScalar Overlap=FirstRadius+SecondRadius-Abs(Logical.Vector3.Dot(Delta,Unit));
        // ちょうど触れている面も接触に数える（丸めの幅は EpaTolerance）。
        if(Overlap<-EpaTolerance){ return false; }
        Overlap=Max(Overlap,LogicalScalar.Zero);
        // 面がほぼそろった箱では、2 本の辺の外積も面の法線とほとんど同じ重なりになる。その僅差で辺を選ぶと接触が 1 点になるので、
        // 辺は面よりはっきり浅いときだけ選ぶ。第 2 の箱の面も、僅差なら第 1 の箱の面を保ち、力積を引き継げるようにする。
        LogicalScalar Bias=CandidateFeature<3?LogicalScalar.Zero:EdgeAxisMargin+Overlap*EdgeAxisRatio;
        if(Overlap+Bias<Minimum){
            Minimum=Overlap;
            Best=Unit;
            Feature=CandidateFeature;
        }
        return true;
    }

    private static LogicalScalar ProjectionRadius(
        Logical.Vector3 HalfExtents,Span<Logical.Vector3> Axes,Logical.Vector3 Axis)=>
        HalfExtents.R*Abs(Logical.Vector3.Dot(Axes[0],Axis))
        +HalfExtents.U*Abs(Logical.Vector3.Dot(Axes[1],Axis))
        +HalfExtents.F*Abs(Logical.Vector3.Dot(Axes[2],Axis));

    public static bool TrySweepSphere(in PhysicsRay CenterRay,Logical.Vector3 Displacement,LogicalScalar MovingRadius,in PhysicsCollisionShape Target,
        out LogicalScalar Distance,out Logical.Vector3 OutwardNormal,out bool Tangent){
        if(TryColliderCenter(Target,out var Center)){
            return TrySweepSphere(CenterRay,Displacement,MovingRadius,Center,Target.Collider.Radius,out Distance,out OutwardNormal,out Tangent);
        }
        Distance=default;
        OutwardNormal=default;
        Tangent=false;
        return false;
    }

    public List<int> FindTerrainSweepTriangles(PhysicsShapeAsset Mesh,Logical.Vector3 Center,LogicalScalar Reach){
        this.TriangleCandidates.Clear();
        Mesh.QueryTriangles(PhysicsAabb.FromCenterHalfExtents(Center,new(Reach,Reach,Reach)),this.TriangleCandidates);
        return this.TriangleCandidates;
    }

    public bool TrySweepLinearTerrain(PhysicsShapeAsset Mesh,Logical.Vector3 Center,Logical.Vector3 Delta,LogicalScalar Radius,
        out LogicalScalar Time,out Logical.Vector3 Point,out Logical.Vector3 Normal){
        Time=default;
        Point=Normal=default;
        var End=Center+Delta;
        var Bounds=new PhysicsAabb(new(Min(Center.R,End.R),Min(Center.U,End.U),Min(Center.F,End.F)),
            new(Max(Center.R,End.R),Max(Center.U,End.U),Max(Center.F,End.F))).ExpandClamped(Radius);
        this.TriangleCandidates.Clear();
        Mesh.QueryTriangles(Bounds,this.TriangleCandidates);
        if(this.TriangleCandidates.Count==0||!TrySweepVector(Delta,out var Length,out var Direction)||Length.IsZero){return false;}
        var Ray=new PhysicsRay(Center,Direction,Length);
        var Best=LogicalScalar.One;
        var BestTriangle=int.MaxValue;
        foreach(var Triangle in this.TriangleCandidates){
            Mesh.GetTriangle(Triangle,out var A,out var B,out var C);
            if(!TriangleTouches(Bounds,A,B,C)
                ||!TrySweepTriangle(Ray,Delta,Radius,A,B,C,out var At,out var HitPoint,out var Outward)
                ||At>Best||At==Best&&Triangle>=BestTriangle){continue;}
            Best=At;
            BestTriangle=Triangle;
            Point=HitPoint;
            Normal=Outward;
        }
        if(BestTriangle==int.MaxValue){return false;}
        Time=Best;
        return true;
    }

    private static bool TrySweepTriangle(in PhysicsRay Ray,Logical.Vector3 Delta,LogicalScalar Radius,
        Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,
        out LogicalScalar Time,out Logical.Vector3 Point,out Logical.Vector3 Normal){
        Time=default;
        Point=Normal=default;
        var Face=FaceToward(A,B,C,Ray.Origin);
        var Nearest=ClosestPointOnTriangle(Ray.Origin,A,B,C);
        if(!TrySweepVector(Ray.Origin-Nearest,out var Gap,out var InitialNormal)){return false;}
        if(Gap<=Radius){
            if(Gap.IsZero){InitialNormal=Face;}
            if(Logical.Vector3.Dot(Delta,InitialNormal)>=LogicalScalar.Zero){return false;}
            Point=Nearest;
            Normal=InitialNormal;
            return true;
        }

        var Best=LogicalScalar.One;
        var Center=Ray.Origin;
        var HitPoint=Logical.Vector3.Zero;
        var Outward=Logical.Vector3.Zero;
        var Approach=-Logical.Vector3.Dot(Delta,Face);
        if(Approach>LogicalScalar.Zero){
            var Height=Logical.Vector3.Dot(Ray.Origin-A,Face);
            var Travel=Height-Radius;
            if(Travel>=LogicalScalar.Zero&&Travel<=Approach){
                var At=Travel/Approach;
                var OnPlane=Ray.Origin+Delta*At-Face*Radius;
                if(ContainsFaceProjection(A,B,C,OnPlane)){
                    Consider(At,OnPlane,Face);
                }
            }
        }

        CheckEdge(A,B);
        CheckEdge(B,C);
        CheckEdge(C,A);
        CheckVertex(A,Ray);
        CheckVertex(B,Ray);
        CheckVertex(C,Ray);
        if(Outward==Logical.Vector3.Zero){return false;}
        Time=Best;
        Point=HitPoint;
        Normal=Outward;
        return true;

        void Consider(LogicalScalar At,Logical.Vector3 Contact,Logical.Vector3 SurfaceNormal){
            if(At>Best||At==Best&&Outward!=Logical.Vector3.Zero){return;}
            Best=At;
            HitPoint=Contact;
            Outward=SurfaceNormal;
        }

        void CheckVertex(Logical.Vector3 Vertex,in PhysicsRay Sweep){
            if(TrySweepSphere(Sweep,Delta,Radius,Vertex,default,out var Travel,out var N,out var Tangent)&&!Tangent){
                Consider(Travel/Sweep.MaxDistance,Vertex,N);
            }
        }

        void CheckEdge(Logical.Vector3 Start,Logical.Vector3 End){
            if(!TrySweepVector(End-Start,out var EdgeLength,out var Axis)||EdgeLength.IsZero){return;}
            var Offset=Center-Start;
            var Along=Logical.Vector3.Dot(Offset,Axis);
            var Advance=Logical.Vector3.Dot(Delta,Axis);
            var Across=Delta-Axis*Advance;
            if(!TrySweepVector(Across,out var Distance,out var Direction)||Distance.IsZero){return;}
            if(!TrySweepSphere(new(Offset-Axis*Along,Direction,Distance),Across,Radius,default,default,
                out var Travel,out var N,out var Tangent)||Tangent){return;}
            var At=Travel/Distance;
            var Foot=Along+Advance*At;
            if(Foot>=LogicalScalar.Zero&&Foot<=EdgeLength){Consider(At,Start+Axis*Foot,N);}
        }
    }

    private static bool ContainsFaceProjection(Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,Logical.Vector3 Point){
        if(Logical.Vector3.TrySubtract(B,A,out var AB)
            &&Logical.Vector3.TrySubtract(C,A,out var AC)
            &&Logical.Vector3.TryCross(AB,AC,out var Winding)
            &&TrySide(A,B,Point,Winding,out var First)
            &&TrySide(B,C,Point,Winding,out var Second)
            &&TrySide(C,A,Point,Winding,out var Third)){
            return First>=LogicalScalar.Zero&&Second>=LogicalScalar.Zero&&Third>=LogicalScalar.Zero;
        }
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
        return false;
#else
        return TriangleGeometry.WideContainsFaceProjection(Point,A,B,C);
#endif
    }

    private static bool TrySide(Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 Point,Logical.Vector3 Winding,out LogicalScalar Side){
        Side=default;
        return Logical.Vector3.TrySubtract(B,A,out var Edge)
            &&Logical.Vector3.TrySubtract(Point,A,out var Offset)
            &&Logical.Vector3.TryCross(Edge,Offset,out var Cross)
            &&Logical.Vector3.TryDot(Cross,Winding,out Side);
    }

    private static bool TrySweepVector(Logical.Vector3 Value,out LogicalScalar Length,out Logical.Vector3 Direction){
        var Success=Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Value.R,Value.U,Value.F),out Length,out var Unit);
        Direction=new(Unit.R,Unit.U,Unit.F);
        return Success;
    }

    public static bool TryTerrainDistance(PhysicsShapeAsset Mesh,List<int> Triangles,Logical.Vector3 Center,
        out LogicalScalar Distance,out Logical.Vector3 Point,out Logical.Vector3 Outward){
        Distance=default;
        Point=default;
        Outward=default;
        var Feature=int.MaxValue;
        foreach(var Triangle in Triangles){
            Mesh.GetTriangle(Triangle,out var A,out var B,out var C);
            var Closest=ClosestPointOnTriangle(Center,A,B,C);
            var Delta=Center-Closest;
            if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Delta.R,Delta.U,Delta.F),out var Length,out var Unit)
                ||Feature!=int.MaxValue&&(Length>Distance||Length==Distance&&Triangle>=Feature)){continue;}
            var Normal=Length.IsZero?FaceToward(A,B,C,Center):new Logical.Vector3(Unit.R,Unit.U,Unit.F);
            if(Normal==Logical.Vector3.Zero){continue;}
            Feature=Triangle;
            Distance=Length;
            Point=Closest;
            Outward=Normal;
        }
        return Feature!=int.MaxValue;
    }

    public static bool TrySweepSphere(in PhysicsRay CenterRay,Logical.Vector3 Displacement,LogicalScalar MovingRadius,
        Logical.Vector3 Center,LogicalScalar TargetRadius,out LogicalScalar Distance,out Logical.Vector3 OutwardNormal,out bool Tangent){
        Tangent=false;
        try{
            if(TrySweepSphereAtStoragePrecision(CenterRay,MovingRadius,Center,TargetRadius,out Distance,out OutwardNormal) is { } Hit){return Hit;}
        }catch(OverflowException){
            // 計算自体が格納範囲を超えた場合も、元の座標から判定し直す。
        }
        return TrySweepSphereWide(CenterRay,Displacement,MovingRadius,Center,TargetRadius,out Distance,out OutwardNormal,out Tangent);
    }

    // null は判定境界が丸め幅内、または保存型で計算できなかった場合。
    private static bool? TrySweepSphereAtStoragePrecision(in PhysicsRay CenterRay,LogicalScalar MovingRadius,
        Logical.Vector3 Center,LogicalScalar TargetRadius,out LogicalScalar Distance,out Logical.Vector3 OutwardNormal){
        Distance=default;
        OutwardNormal=default;
        var Radius=TargetRadius+MovingRadius;
        var Offset=CenterRay.Origin-Center;
        var Scale=Max(LogicalScalar.One,Max(Radius,Max(CenterRay.MaxDistance,Max3(Abs(Offset.R),Abs(Offset.U),Abs(Offset.F)))));
        var Width=Scale*SphereSweepQuantum*16;
        var Along=-Logical.Vector3.Dot(Offset,CenterRay.Direction);
        if(IsSweepBoundary(Along,Width)){return null;}
        if(Along<=LogicalScalar.Zero){return false;}

        var Perpendicular=Offset+CenterRay.Direction*Along;
        if(!Space<LogicalScalar>.TryLength<ProfileScalarMath>(
            new(Perpendicular.R,Perpendicular.U,Perpendicular.F),out var Separation)){return null;}
        var Gap=Radius-Separation;
        if(IsSweepBoundary(Gap,Width)){return null;}
        if(Gap<LogicalScalar.Zero){return false;}

        var HalfChord=Radius;
        if(!Separation.IsZero){
            if(!TrySweepHalfChord(Radius,Separation,Gap,out HalfChord)){return null;}
            if(HalfChord.IsZero){return null;}
            // 接線に近いと、線と円の距離の誤差が交点の進行距離で増幅される。
            // 弦が半径の半分以上なら、除算をせず増幅率の上限を使える。
            if(!Width.IsZero){
                if(HalfChord>=Radius-HalfChord){Width*=3;}
                else{Width+=Width*(Radius/HalfChord);}
            }
        }
        var Entry=Along-HalfChord;
        if(IsSweepBoundary(Entry,Width)||IsSweepBoundary(Entry-CenterRay.MaxDistance,Width)){return null;}
        if(Entry>CenterRay.MaxDistance){return false;}
        var Travel=Max(LogicalScalar.Zero,Entry);
        var HitOffset=Offset+CenterRay.Direction*Travel;
        if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(HitOffset.R,HitOffset.U,HitOffset.F),out var Length,out var Direction)
            ||Length.IsZero){return null;}
        OutwardNormal=new(Direction.R,Direction.U,Direction.F);
        Distance=Travel;
        return true;
    }

    private static readonly LogicalScalar MinimumSweepChordSquared=LogicalScalar.FromRatio(1,4);

    private static bool TrySweepHalfChord(LogicalScalar Radius,LogicalScalar Separation,LogicalScalar Gap,out LogicalScalar Chord){
        // 弦の二乗が 1/4 以上なら、平方根の感度が 1 以下で、積の丸めが大きく増幅されない。
        if(LogicalScalar.TryAdd(Radius,Separation,out var Sum)&&LogicalScalar.TryMultiply(Gap,Sum,out var Squared)
            &&Squared>=MinimumSweepChordSquared){
            return LogicalScalar.TrySquareRoot(Squared,out Chord);
        }
        // 微小な積や巨大な半径には、格納範囲を超えにくい因数分解を使う。
        Chord=default;
        if(!LogicalScalar.TrySquareRoot(Gap,out var RootGap)
            ||!LogicalScalar.TrySquareRoot(Radius,out var RootRadius)
            ||!LogicalScalar.TrySquareRoot(LogicalScalar.One+Separation/Radius,out var RootScale)){return false;}
        Chord=RootGap*RootRadius*RootScale;
        return true;
    }

    private static bool IsSweepBoundary(LogicalScalar Difference,LogicalScalar Width)=>!Width.IsZero&&Abs(Difference)<=Width;

#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
    private static readonly LogicalScalar SphereSweepQuantum=default;
#else
    private static readonly LogicalScalar SphereSweepQuantum=ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.One,out var Unit)?Unit:default;
#endif

    private static bool TrySweepSphereWide(in PhysicsRay Ray,Logical.Vector3 Displacement,LogicalScalar MovingRadius,
        Logical.Vector3 Center,LogicalScalar TargetRadius,out LogicalScalar Distance,out Logical.Vector3 Normal,out bool Tangent){
        Distance=default;
        Normal=default;
        Tangent=false;
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
        return false;
#else
        var R=ProfileScalarMath.ReadFixedInteger(Ray.Origin.R)-ProfileScalarMath.ReadFixedInteger(Center.R);
        var U=ProfileScalarMath.ReadFixedInteger(Ray.Origin.U)-ProfileScalarMath.ReadFixedInteger(Center.U);
        var F=ProfileScalarMath.ReadFixedInteger(Ray.Origin.F)-ProfileScalarMath.ReadFixedInteger(Center.F);
        var DR=ProfileScalarMath.ReadFixedInteger(Displacement.R);
        var DU=ProfileScalarMath.ReadFixedInteger(Displacement.U);
        var DF=ProfileScalarMath.ReadFixedInteger(Displacement.F);
        var A=DR*DR+DU*DU+DF*DF;
        var B=default(WideFixedInteger)-(R*DR+U*DU+F*DF);
        if(B.CompareTo(default)<=0){return false;}
        var Radius=ProfileScalarMath.ReadFixedInteger(TargetRadius)+ProfileScalarMath.ReadFixedInteger(MovingRadius);
        var C=R*R+U*U+F*F-Radius*Radius;
        const int TimeBits=256;
        var One=WideFixedInteger.PowerOfTwo(TimeBits);
        WideFixedInteger Time=default;
        bool TouchOnly=false;
        if(C.CompareTo(default)>0){
            // a·t² - 2b·t + c。判別式と区間終端の符号を保存整数で厳密に評価する。
            var Discriminant=B*B-A*C;
            if(Discriminant.CompareTo(default)<0||B.CompareTo(A)>0&&(A-(B<<1)+C).CompareTo(default)>0){return false;}
            TouchOnly=Discriminant.IsZero;
            var Entry=(B<<TimeBits)-WideFixedInteger.SquareRoot(Discriminant,2*TimeBits);
            Time=WideFixedInteger.Divide(Entry,A,0);
            if(Time.CompareTo(One)>0){Time=One;}
        }
        var HitR=(R<<TimeBits)+DR*Time;
        var HitU=(U<<TimeBits)+DU*Time;
        var HitF=(F<<TimeBits)+DF*Time;
        var Length=WideFixedInteger.SquareRoot(HitR*HitR+HitU*HitU+HitF*HitF,0);
        var Fraction=LogicalScalar.FractionalBits;
        if(Length.IsZero
            ||!ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.Divide(HitR,Length,Fraction),out var NR)
            ||!ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.Divide(HitU,Length,Fraction),out var NU)
            ||!ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.Divide(HitF,Length,Fraction),out var NF)
            ||!ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.Divide(ProfileScalarMath.ReadFixedInteger(Ray.MaxDistance)*Time,One,0),out var Travel)){
            return false;
        }
        Normal=new(NR,NU,NF);
        Distance=Travel;
        Tangent=TouchOnly;
        return true;
#endif
    }

    private static bool TrySphereSphereContact(
        in PhysicsCollisionShape First,in PhysicsCollisionShape Second,
        out PhysicsContactCandidate Contact){
        Contact=default;
        if(!TryColliderCenter(First,out Logical.Vector3 FirstCenter)||!TryColliderCenter(Second,out Logical.Vector3 SecondCenter)){ return false; }
        var Status=Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(
            new(FirstCenter.R,FirstCenter.U,FirstCenter.F),new(First.Collider.Radius),
            new(SecondCenter.R,SecondCenter.U,SecondCenter.F),new(Second.Collider.Radius),
            out var SphereContact,out var Arithmetic);
        if(Status!=SphereContactStatus.Overlapping){return false;}
        Contact=new PhysicsContactCandidate(
            new(SphereContact.Point.R,SphereContact.Point.U,SphereContact.Point.F),
            new(SphereContact.Normal.R,SphereContact.Normal.U,SphereContact.Normal.F),SphereContact.Penetration,0){
                SphereArithmetic=Arithmetic,
            };
        return true;
    }

    private static bool TrySphereBoxContact(
        in PhysicsCollisionShape Sphere,in PhysicsCollisionShape Box,bool Reverse,
        out PhysicsContactCandidate Contact){
        Contact=default;
        if(!TryColliderCenter(Sphere,out Logical.Vector3 SphereCenter)||!TryColliderCenter(Box,out Logical.Vector3 BoxCenter)){ return false; }
        LogicalQuaternion Inverse=Box.Rotation.Conjugate();
        if(!Inverse.TryRotate(SphereCenter-BoxCenter,out Logical.Vector3 Local)){ return false; }
        Logical.Vector3 Closest=new(
            Clamp(Local.R,-Box.Collider.HalfExtents.R,Box.Collider.HalfExtents.R),
            Clamp(Local.U,-Box.Collider.HalfExtents.U,Box.Collider.HalfExtents.U),
            Clamp(Local.F,-Box.Collider.HalfExtents.F,Box.Collider.HalfExtents.F));
        Logical.Vector3 DeltaLocal=Closest-Local;
        Logical.Vector3 LocalNormal;
        LogicalScalar Penetration;
        if(DeltaLocal==Logical.Vector3.Zero){
            Logical.Vector3 FaceDistance=new(
                Box.Collider.HalfExtents.R-Abs(Local.R),
                Box.Collider.HalfExtents.U-Abs(Local.U),
                Box.Collider.HalfExtents.F-Abs(Local.F));
            LocalNormal=FaceDistance.R<=FaceDistance.U&&FaceDistance.R<=FaceDistance.F
                ?new Logical.Vector3(Local.R>=LogicalScalar.Zero?LogicalScalar.One:-LogicalScalar.One,0,0)
                :FaceDistance.U<=FaceDistance.F
                    ?new Logical.Vector3(0,Local.U>=LogicalScalar.Zero?LogicalScalar.One:-LogicalScalar.One,0)
                    :new Logical.Vector3(0,0,Local.F>=LogicalScalar.Zero?LogicalScalar.One:-LogicalScalar.One);
            var Depth=Min(FaceDistance.R,Min(FaceDistance.U,FaceDistance.F));
            if(!LogicalScalar.TryAdd(Sphere.Collider.Radius,Depth,out Penetration)){return false;}
            Closest=Local+LocalNormal*Depth;
        }
        else if(!TrySpherePointContact(DeltaLocal,Sphere.Collider.Radius,out LocalNormal,out Penetration)){return false;}
        if(!Box.Rotation.TryRotate(LocalNormal,out Logical.Vector3 Normal)
            ||!Box.Rotation.TryRotate(Closest,out Logical.Vector3 RotatedClosest)){ return false; }
        if(Reverse){ Normal=-Normal; }
        Contact=new PhysicsContactCandidate(BoxCenter+RotatedClosest,Normal,Penetration,0);
        return true;
    }

    private static bool HasCapsuleContact(in PhysicsCollisionShape Other)=>Other.Collider.Shape is ColliderShape.Sphere or ColliderShape.Capsule or ColliderShape.Box;

    /// <summary>カプセルと、球・カプセル・箱の接触。</summary>
    /// <remarks>寝ているカプセルは両端の 2 点で支える。1 点だけでは、支える場所が端から端へ移り続けて揺れる。</remarks>
    private static bool TryCapsuleContact(in PhysicsCollisionShape Capsule,in PhysicsCollisionShape Other,bool Reverse,out PhysicsContactCandidate Contact){
        Contact=default;
        if(!TryCapsuleSegment(Capsule,out var P,out var Q)){ return false; }
        if(Other.Collider.Shape==ColliderShape.Box){ return TryCapsuleBoxContact(P,Q,Capsule.Collider.Radius,Other,Reverse,out Contact); }
        if(!TryCapsuleSegment(Other,out var OtherP,out var OtherQ)){ return false; }
        ClosestSegmentSegment(P,Q,OtherP,OtherQ,out var Near,out var Far);
        if(!LogicalScalar.TryAdd(Capsule.Collider.Radius,Other.Collider.Radius,out var Reach)){ return false; }
        var Delta=Far-Near;
        Logical.Vector3 Normal;
        LogicalScalar Penetration;
        if(Delta==Logical.Vector3.Zero){
            // 芯どうしが交わっている。両方に垂直な向きへ離す。
            var Across=Logical.Vector3.Cross(Q-P,OtherQ-OtherP);
            if(!Across.TryNormalize(out Normal)&&!ChoosePerpendicular(Q-P).TryNormalize(out Normal)){ Normal=Logical.Vector3.UnitU; }
            Penetration=Reach;
        }else if(!TrySpherePointContact(Delta,Reach,out Normal,out Penetration)){ return false; }
        var Position=Near+Normal*(Capsule.Collider.Radius-Penetration/LogicalScalar.FromInt64(2));
        Contact=new PhysicsContactCandidate(Position,Reverse?-Normal:Normal,Penetration,0);
        return true;
    }

    /// <summary>芯の両端。球は 1 点に縮んだ芯とみなす。</summary>
    private static bool TryCapsuleSegment(in PhysicsCollisionShape Shape,out Logical.Vector3 P,out Logical.Vector3 Q){
        P=Q=default;
        if(!TryColliderCenter(Shape,out var Center)){ return false; }
        var Axis=Logical.Vector3.Zero;
        if(Shape.Collider.Shape==ColliderShape.Capsule
            &&!Shape.Rotation.TryRotate(new Logical.Vector3(LogicalScalar.Zero,Shape.Collider.HalfHeight,LogicalScalar.Zero),out Axis)){ return false; }
        P=Center-Axis;
        Q=Center+Axis;
        return true;
    }

    private static bool TryCapsuleBoxContact(Logical.Vector3 WorldP,Logical.Vector3 WorldQ,LogicalScalar Radius,in PhysicsCollisionShape Box,bool Reverse,
        out PhysicsContactCandidate Contact){
        Contact=default;
        if(!TryColliderCenter(Box,out var Center)){ return false; }
        var Inverse=Box.Rotation.Conjugate();
        if(!Inverse.TryRotate(WorldP-Center,out var P)||!Inverse.TryRotate(WorldQ-Center,out var Q)){ return false; }
        var Half=Box.Collider.HalfExtents;
        // 面から半径より離れた組はここで終わる。残りの計算は、カプセルの大きさの数だけを扱う。
        for(var Axis=0;Axis<3;Axis++){
            var Limit=PartOf(Half,Axis)+Radius;
            if(Min(PartOf(P,Axis),PartOf(Q,Axis))>=Limit||Max(PartOf(P,Axis),PartOf(Q,Axis))<=-Limit){ return false; }
        }
        var Direction=Q-P;
        var Time=NearestToBox(P,Direction,Half);
        var OnSegment=P+Direction*Time;
        var OnBox=new Logical.Vector3(Clamp(OnSegment.R,-Half.R,Half.R),Clamp(OnSegment.U,-Half.U,Half.U),Clamp(OnSegment.F,-Half.F,Half.F));
        var Delta=OnSegment-OnBox;
        Logical.Vector3 Normal;
        LogicalScalar Penetration;
        // 外にあるときは、箱から芯のいちばん近い点へ向く。芯が箱へ入っているときは、いちばん浅く抜ける面か辺を選ぶ。
        var Face=-1;
        if(Delta==Logical.Vector3.Zero){
            Penetration=LogicalScalar.MaxValue;
            Normal=default;
            for(var Axis=0;Axis<3;Axis++){
                var Below=PartOf(Half,Axis)-Min(PartOf(P,Axis),PartOf(Q,Axis));
                var Above=PartOf(Half,Axis)+Max(PartOf(P,Axis),PartOf(Q,Axis));
                if(Below<Penetration){ Penetration=Below;Face=Axis;Normal=UnitOf(Axis); }
                if(Above<Penetration){ Penetration=Above;Face=Axis;Normal=-UnitOf(Axis); }
            }
            for(var Axis=0;Axis<3;Axis++){
                if(!Logical.Vector3.Cross(Direction,UnitOf(Axis)).TryNormalize(out var Across)){ continue; }
                if(Logical.Vector3.Dot(Across,OnSegment)<LogicalScalar.Zero){ Across=-Across; }
                var Depth=Half.R*Abs(Across.R)+Half.U*Abs(Across.U)+Half.F*Abs(Across.F)-Logical.Vector3.Dot(Across,P);
                // 面とほとんど同じ深さなら面を選ぶ。刻みごとに向きが入れ替わると揺れる。
                if(Depth>=Penetration*SameOrientation){ continue; }
                Penetration=Depth;
                Face=-1;
                Normal=Across;
                var Corner=new Logical.Vector3(Across.R<LogicalScalar.Zero?-Half.R:Half.R,Across.U<LogicalScalar.Zero?-Half.U:Half.U,Across.F<LogicalScalar.Zero?-Half.F:Half.F);
                var Along=UnitOf(Axis)*(PartOf(Half,Axis)*LogicalScalar.FromInt64(2));
                var Start=Corner-UnitOf(Axis)*(PartOf(Corner,Axis)+PartOf(Half,Axis));
                ClosestSegmentSegment(P,Q,Start,Start+Along,out _,out OnBox);
            }
            Penetration+=Radius;
        }else{
            if(!TrySpherePointContact(Delta,Radius,out Normal,out Penetration)){ return false; }
            // 外へ出た成分が 1 つだけなら、面に触れている。
            var Outside=0;
            for(var Axis=0;Axis<3;Axis++){ if(!PartOf(Delta,Axis).IsZero){ Outside++;Face=Axis; } }
            if(Outside!=1){ Face=-1; }
        }
        Span<Logical.Vector3>Points=stackalloc Logical.Vector3[4];
        Span<LogicalScalar>Depths=stackalloc LogicalScalar[4];
        var Count=0;
        var Feature=0u;
        if(Face>=0){
            // 芯のうち面の真上にある部分の両端を、支える点にする。
            var Start=LogicalScalar.Zero;
            var End=LogicalScalar.One;
            for(var Axis=0;Axis<3;Axis++){
                if(Axis==Face||PartOf(Direction,Axis).IsZero){ continue; }
                var Near=-PartOf(Half,Axis)-PartOf(P,Axis);
                var Far=PartOf(Half,Axis)-PartOf(P,Axis);
                if(PartOf(Direction,Axis)<LogicalScalar.Zero){ (Near,Far)=(Far,Near); }
                // 面とほとんど平行な芯では、箱の端を横切る所が表せないほど遠い。芯の長さの中では横切らない。
                if(LogicalScalar.TryDivide(Near,PartOf(Direction,Axis),out var Enter)){ Start=Max(Start,Enter); }
                if(LogicalScalar.TryDivide(Far,PartOf(Direction,Axis),out var Leave)){ End=Min(End,Leave); }
            }
            var Up=PartOf(Normal,Face)<LogicalScalar.Zero?-LogicalScalar.One:LogicalScalar.One;
            for(var Side=0;Side<2&&Start<End;Side++){
                var Point=P+Direction*(Side==0?Start:End);
                var Height=PartOf(Point,Face)*Up-PartOf(Half,Face);
                var Depth=Radius-Height;
                // 半径より高く浮いた端は、次の刻みでも届かない。
                if(Depth<=-Radius){ continue; }
                Points[Count]=Point-UnitOf(Face)*(Height*Up);
                Depths[Count++]=Depth;
                Feature|=1u<<Side;
            }
            Feature|=(uint)(Face*2+(Up<LogicalScalar.Zero?1:0)+1)<<2;
        }
        if(Count==0){
            Points[0]=OnBox;
            Depths[0]=Penetration;
            Count=1;
        }
        for(var Index=0;Index<Count;Index++){
            if(!Box.Rotation.TryRotate(Points[Index],out var Turned)){ return false; }
            Points[Index]=Center+Turned;
        }
        if(!Box.Rotation.TryRotate(Normal,out var World)){ return false; }
        // 接触の向きは、1 つ目の形から 2 つ目の形へ。ここまでは箱からカプセルへ向いている。
        Contact=PhysicsContactCandidate.CreatePatch(Reverse?World:-World,Feature,Points,Depths,Count);
        return true;
    }

    /// <summary>
    /// 芯 P+D*t（t は 0～1）のうち、箱にいちばん近い点の t。距離の 2 乗の傾きは、箱の面をまたぐ所で折れる増えるだけの折れ線になるので、
    /// 折れる所の間で 0 になる点を直接求められる。
    /// </summary>
    private static LogicalScalar NearestToBox(Logical.Vector3 P,Logical.Vector3 D,Logical.Vector3 Half){
        var Low=LogicalScalar.Zero;
        var High=LogicalScalar.One;
        var LowSlope=Slope(Low);
        var HighSlope=Slope(High);
        if(LowSlope>=LogicalScalar.Zero){ return Low; }
        if(HighSlope<=LogicalScalar.Zero){ return High; }
        for(var Axis=0;Axis<3;Axis++){
            if(PartOf(D,Axis).IsZero){ continue; }
            for(var Side=0;Side<2;Side++){
                // 表せないほど遠い折れ目は、芯の外にある。
                if(!LogicalScalar.TryDivide((Side==0?-PartOf(Half,Axis):PartOf(Half,Axis))-PartOf(P,Axis),PartOf(D,Axis),out var Bend)||Bend<=Low||Bend>=High){ continue; }
                var Value=Slope(Bend);
                if(Value.IsZero){ return Bend; }
                if(Value<LogicalScalar.Zero){ Low=Bend;LowSlope=Value; }
                else{ High=Bend;HighSlope=Value; }
            }
        }
        return Low+(High-Low)*(-LowSlope/(HighSlope-LowSlope));

        LogicalScalar Slope(LogicalScalar Time){
            var Point=P+D*Time;
            return (Point.R-Clamp(Point.R,-Half.R,Half.R))*D.R+(Point.U-Clamp(Point.U,-Half.U,Half.U))*D.U+(Point.F-Clamp(Point.F,-Half.F,Half.F))*D.F;
        }
    }

    /// <summary>回した箱の軸と接触の向きの内積が、これより小さければ、回すときの端数とみなす。</summary>
    private static readonly LogicalScalar TouchedFaceEpsilon=LogicalScalar.FromRatio(1,1_000_000);

    /// <summary>
    /// 箱に外から触れているとき、触れている面のうち、いちばん <paramref name="Up"/> を向いた面の外向きの法線。<paramref name="Outward"/> は箱から外への接触の向きで、触れている面の法線の間にある。
    /// どの面よりも <paramref name="Outward"/> が <paramref name="Up"/> を向いているとき、箱ではないとき、横か下から触れているときは <paramref name="Outward"/> を返す。
    /// </summary>
    public static Logical.Vector3 UpwardFace(in PhysicsCollisionShape Box,Logical.Vector3 Outward,Logical.Vector3 Up){
        var Highest=Logical.Vector3.Dot(Outward,Up);
        if(Highest<=LogicalScalar.Zero||Outward==Up||Box.Collider.Shape!=ColliderShape.Box){ return Outward; }
        Span<Logical.Vector3>Axes=stackalloc Logical.Vector3[3];
        if(!TryAxes(Box.Rotation,Axes)){ return Outward; }
        var Result=Outward;
        foreach(var Axis in Axes){
            var Side=Logical.Vector3.Dot(Axis,Outward);
            if(Abs(Side)<=TouchedFaceEpsilon){ continue; }
            var Face=Axis;
            if(Side<LogicalScalar.Zero){ Face=-Axis; }
            var Height=Logical.Vector3.Dot(Face,Up);
            if(Height>Highest){ Highest=Height;Result=Face; }
        }
        return Result;
    }

    private static LogicalScalar PartOf(Logical.Vector3 Value,int Axis)=>Axis switch { 0=>Value.R,1=>Value.U,_=>Value.F };
    private static Logical.Vector3 UnitOf(int Axis)=>Axis switch { 0=>Logical.Vector3.UnitR,1=>Logical.Vector3.UnitU,_=>Logical.Vector3.UnitF };

    // 3 成分の二乗と半径の二乗はそれぞれ最大半量子丸められる。
    private static readonly LogicalScalar SpherePointSquareUncertainty=2*SphereSweepQuantum;

    // Delta は球の中心から形状上の最近点へ向く。最近点と中心が一致するときは呼び出し側で面を選ぶ。
    private static bool TrySpherePointContact(Logical.Vector3 Delta,LogicalScalar Radius,
        out Logical.Vector3 Normal,out LogicalScalar Penetration){
        Normal=default;
        Penetration=default;
        if(LogicalScalar.TryMultiply(Delta.R,Delta.R,out var R)
            &&LogicalScalar.TryMultiply(Delta.U,Delta.U,out var U)
            &&LogicalScalar.TryMultiply(Delta.F,Delta.F,out var F)
            &&LogicalScalar.TryAdd(R,U,out var RU)&&LogicalScalar.TryAdd(RU,F,out var Squared)
            &&LogicalScalar.TryMultiply(Radius,Radius,out var RadiusSquared)
            &&!Squared.IsZero&&Abs(RadiusSquared-Squared)>SpherePointSquareUncertainty){
            if(Squared>=RadiusSquared){return false;}
            if(LogicalScalar.TrySquareRoot(Squared,out var Distance)&&Distance<Radius){
                Normal=Delta/Distance;
                Penetration=Radius-Distance;
                return true;
            }
        }
        return TrySpherePointWideContact(Delta,Radius,out Normal,out Penetration);
    }

    private static bool TrySpherePointWideContact(Logical.Vector3 Delta,LogicalScalar Radius,
        out Logical.Vector3 Normal,out LogicalScalar Penetration){
        Normal=default;
        Penetration=default;
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
        if(!Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Delta.R,Delta.U,Delta.F),out var Distance,out var Direction)
            ||Distance>=Radius){return false;}
        Normal=new(Direction.R,Direction.U,Direction.F);
        Penetration=Radius-Distance;
#else
        var R=ProfileScalarMath.ReadFixedInteger(Delta.R);
        var U=ProfileScalarMath.ReadFixedInteger(Delta.U);
        var F=ProfileScalarMath.ReadFixedInteger(Delta.F);
        var Limit=ProfileScalarMath.ReadFixedInteger(Radius);
        var Squared=R*R+U*U+F*F;
        if(Squared.CompareTo(Limit*Limit)>=0){return false;}
        var Depth=Limit-WideFixedInteger.SquareRoot(Squared,0);
        if(Depth.IsZero||!ProfileScalarMath.TryCreateFixedInteger(Depth,out Penetration)){return false;}
        int Fraction=LogicalScalar.FractionalBits;
        int GuardBits=Fraction+2;
        var Root=WideFixedInteger.SquareRoot(Squared,2*GuardBits);
        if(!ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.Divide(R,Root,Fraction+GuardBits),out var NR)
            ||!ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.Divide(U,Root,Fraction+GuardBits),out var NU)
            ||!ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.Divide(F,Root,Fraction+GuardBits),out var NF)){return false;}
        Normal=new(NR,NU,NF);
#endif
        return true;
    }

    private static bool TrySphereTriangleContact(
        in PhysicsCollisionShape Sphere,in PhysicsCollisionShape Mesh,
        Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,bool MeshIsFirst,uint Feature,
        out PhysicsContactCandidate Contact){
        Contact=default;
        if(!LogicalScalar.TryAdd(Sphere.Collider.Radius,TriangleHalfThickness,out var Radius)
            ||!TryColliderCenter(Sphere,out Logical.Vector3 Center)
            ||!Mesh.Rotation.TryRotate(A,out A)||!Mesh.Rotation.TryRotate(B,out B)||!Mesh.Rotation.TryRotate(C,out C)){ return false; }
        A+=Mesh.Position;B+=Mesh.Position;C+=Mesh.Position;
        Logical.Vector3 Closest=ClosestPointOnTriangle(Center,A,B,C);
        Logical.Vector3 Delta=Closest-Center;
        Logical.Vector3 Normal;
        Logical.Vector3 SurfaceNormal;
        LogicalScalar Penetration;
        if(Delta==Logical.Vector3.Zero){
            SurfaceNormal=FaceToward(A,B,C,Center,out var OnPlane);
            if(SurfaceNormal==Logical.Vector3.Zero){return false;}
            Normal=OnPlane?SurfaceNormal:-SurfaceNormal;
            Penetration=Radius;
        }
        else if(!TrySpherePointContact(Delta,Radius,out Normal,out Penetration)){return false;}
        else {SurfaceNormal=FaceToward(A,B,C,Center);}
        if(MeshIsFirst){ Normal=-Normal; }
        Contact=new PhysicsContactCandidate(Closest,Normal,Penetration,Feature) { SurfaceNormal=SurfaceNormal };
        return true;
    }

    /// <summary>点 <paramref name="Point"/> 側を向く三角形 ABC の単位面法線。三角形が退化している場合はゼロ。</summary>
    private static Logical.Vector3 FaceToward(Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,Logical.Vector3 Point)=>
        FaceToward(A,B,C,Point,out _);

    private static Logical.Vector3 FaceToward(Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,Logical.Vector3 Point,out bool OnPlane){
        OnPlane=false;
        if(Logical.Vector3.TrySubtract(B,A,out var AB)
            &&Logical.Vector3.TrySubtract(C,A,out var AC)
            &&Logical.Vector3.TryCross(AB,AC,out var Cross)
            &&Cross.TryLengthSquared(out var Squared)){
            if(Squared.IsZero){ return Logical.Vector3.Zero; }
            if(Cross.TryNormalize(out Logical.Vector3 Face)
                &&Logical.Vector3.TrySubtract(Point,A,out var AP)
                &&Logical.Vector3.TryDot(Face,AP,out var Side)){
                OnPlane=Side.IsZero;
                if(Side<LogicalScalar.Zero){ return -Face; }
                return Face;
            }
        }
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        return TriangleGeometry.WideFaceToward(A,B,C,Point,out OnPlane);
#else
        return Logical.Vector3.Zero;
#endif
    }

    private static Logical.Vector3 OrientFace(Logical.Vector3 UnitFace,Logical.Vector3 Offset)=>
        Logical.Vector3.Dot(UnitFace,Offset)>=LogicalScalar.Zero?UnitFace:-UnitFace;

    private static Logical.Vector3 ClosestPointOnTriangle(
        Logical.Vector3 Point,Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C){
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        try{
#endif
            TriangleEndpointProjection Projection=default;
            return ClosestPointOnTriangle(Point,A,B,C,B-A,C-A,ref Projection);
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        }catch(OverflowException){return TriangleGeometry.WideClosestPoint(Point,A,B,C);}
#endif
    }

    private static Logical.Vector3 ClosestPointOnTriangle(
        Logical.Vector3 Point,Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,Logical.Vector3 AB,Logical.Vector3 AC,
        ref TriangleEndpointProjection Projection){
        Projection.SetPoint(Point);
        Logical.Vector3 AP=Point-A;
        Projection.FromA.Evaluate(AB,AC,AP,ProjectionVertices.A,ref Projection.ValidVertices,out var D1,out var D2);
        if(D1<=LogicalScalar.Zero&&D2<=LogicalScalar.Zero){ return A; }
        Logical.Vector3 BP=Point-B;
        Projection.FromB.Evaluate(AB,AC,BP,ProjectionVertices.B,ref Projection.ValidVertices,out var D3,out var D4);
        if(D3>=LogicalScalar.Zero&&D4<=D3){ return B; }
        LogicalScalar VC=D1*D4-D3*D2;
        if(VC<=LogicalScalar.Zero&&D1>=LogicalScalar.Zero&&D3<=LogicalScalar.Zero){
            LogicalScalar V=D1/(D1-D3);
            return A+AB*V;
        }
        Logical.Vector3 CP=Point-C;
        Projection.FromC.Evaluate(AB,AC,CP,ProjectionVertices.C,ref Projection.ValidVertices,out var D5,out var D6);
        if(D6>=LogicalScalar.Zero&&D5<=D6){ return C; }
        LogicalScalar VB=D5*D2-D1*D6;
        if(VB<=LogicalScalar.Zero&&D2>=LogicalScalar.Zero&&D6<=LogicalScalar.Zero){
            LogicalScalar W=D2/(D2-D6);
            return A+AC*W;
        }
        LogicalScalar VA=D3*D6-D5*D4;
        if(VA<=LogicalScalar.Zero&&D4-D3>=LogicalScalar.Zero&&D5-D6>=LogicalScalar.Zero){
            LogicalScalar W=(D4-D3)/((D4-D3)+(D5-D6));
            return B+(C-B)*W;
        }
        // 面積の二乗に相当する分母は、辺長約49 mで約560万になる。Q32.32で逆数を
        // 先に丸めると接触点が mm 単位でずれるため、低小数精度では比を直接求める。
        LogicalScalar AreaSum=VA+VB+VC;
        if(DivideFaceWeightsDirectly||AreaSum>=LargestReciprocalArea){ return A+AB*(VB/AreaSum)+AC*(VC/AreaSum); }
        LogicalScalar Denominator=LogicalScalar.One/AreaSum;
        if(Denominator.IsZero){return A+AB*(VB/AreaSum)+AC*(VC/AreaSum);}
        LogicalScalar FaceV=VB*Denominator;
        LogicalScalar FaceW=VC*Denominator;
        return A+AB*FaceV+AC*FaceW;
    }

    private static bool TryAxes(LogicalQuaternion Rotation,Span<Logical.Vector3> Axes)=>
        Rotation.TryRotate(Logical.Vector3.UnitR,out Axes[0])
        &&Rotation.TryRotate(Logical.Vector3.UnitU,out Axes[1])
        &&Rotation.TryRotate(Logical.Vector3.UnitF,out Axes[2]);

    public static bool TryColliderCenter(in PhysicsCollisionShape Shape,out Logical.Vector3 Center){
        Center=Shape.Position;
        if(!Shape.Rotation.TryRotate(Shape.Collider.Center,out Logical.Vector3 Rotated)){ return false; }
        Center+=Rotated;
        return true;
    }

}
