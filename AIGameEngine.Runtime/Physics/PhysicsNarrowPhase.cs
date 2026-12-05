using AIGameEngine.Numerics;
using Fixed128=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q64_64>;
namespace AIGameEngine.Runtime.Physics;
internal readonly record struct PhysicsCollisionShape(
    Collider Collider,Logical.Vector3 Position,LogicalQuaternion Rotation,PhysicsShapeAsset?Asset);
internal readonly struct PhysicsContactCandidate{
    private readonly Logical.Vector3 Point0;
    private readonly Logical.Vector3 Point1;
    private readonly Logical.Vector3 Point2;
    private readonly Logical.Vector3 Point3;
    private readonly LogicalScalar Penetration0;
    private readonly LogicalScalar Penetration1;
    private readonly LogicalScalar Penetration2;
    private readonly LogicalScalar Penetration3;
    internal PhysicsContactCandidate(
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
    internal Logical.Vector3 Normal{get;}
    /// <summary>接触した三角形の面法線。もう一方の形状を向く。単一の面がない接触ではゼロ。</summary>
    internal Logical.Vector3 SurfaceNormal{get;init;}
    internal uint FeatureId{get;}
    internal byte Count{get;}
    internal SphereContactArithmetic?SphereArithmetic{get;init;}
    internal SphereContactPrecisionReason?SpherePrecisionReason{get;init;}
    internal bool RetainHighSpherePrecision{get;init;}
    internal Logical.Vector3 Position=>this.Point0;
    internal LogicalScalar Penetration=>Max(this.Penetration0,Max(this.Penetration1,Max(this.Penetration2,this.Penetration3)));
    internal Logical.Vector3 GetPosition(int Index)=>Index switch{
        0=>this.Point0,1=>this.Point1,2=>this.Point2,3=>this.Point3,_=>throw new ArgumentOutOfRangeException(nameof(Index)),
    };
    internal LogicalScalar GetPenetration(int Index)=>Index switch{
        0=>this.Penetration0,1=>this.Penetration1,2=>this.Penetration2,3=>this.Penetration3,_=>throw new ArgumentOutOfRangeException(nameof(Index)),
    };
    internal static PhysicsContactCandidate CreatePatch(
        Logical.Vector3 Normal,uint FeatureId,Span<Logical.Vector3>Points,Span<LogicalScalar>Penetrations,int Count){
        if(Count is<1 or>4){throw new ArgumentOutOfRangeException(nameof(Count));}
        Logical.Vector3 前の値=Points[0];
        Logical.Vector3 選んだ値;
        if(Count>1){
            選んだ値=Points[1];
        }else{
            選んだ値=default;
        }
        Logical.Vector3 選んだ値2;
        if(Count>2){
            選んだ値2=Points[2];
        }else{
            選んだ値2=default;
        }
        Logical.Vector3 選んだ値3;
        if(Count>3){
            選んだ値3=Points[3];
        }else{
            選んだ値3=default;
        }
        LogicalScalar 前の値2=Penetrations[0];
        LogicalScalar 選んだ値4;
        if(Count>1){
            選んだ値4=Penetrations[1];
        }else{
            選んだ値4=default;
        }
        LogicalScalar 選んだ値5;
        if(Count>2){
            選んだ値5=Penetrations[2];
        }else{
            選んだ値5=default;
        }
        LogicalScalar 選んだ値6;
        if(Count>3){
            選んだ値6=Penetrations[3];
        }else{
            選んだ値6=default;
        }
        return new PhysicsContactCandidate(
            Normal,FeatureId,Count,
            前の値,選んだ値,選んだ値2,選んだ値3,
            前の値2,選んだ値4,選んだ値5,選んだ値6);
    }
    private static LogicalScalar Max(LogicalScalar Left,LogicalScalar Right){
        if(Left>Right){
            return Left;
        }else{
            return Right;
        }
    }
}
/// <summary>サポート写像を使う凸形状の狭域判定。メッシュは調理済み BVH を使って問い合わせる。</summary>
internal sealed class PhysicsNarrowPhase{
    private const int GjkIterations=32;
    private const int EpaIterations=48;
    private const int MaximumEpaVertices=64;
    private const int MaximumEpaFaces=128;
    private static readonly LogicalScalar EpaTolerance=LogicalScalar.FromSingle(0.0001f);
    internal static readonly LogicalScalar TriangleHalfThickness=LogicalScalar.FromSingle(0.0005f);
    private static readonly bool DivideFaceWeightsDirectly=LogicalScalar.FractionalBits<=32;
    /// <summary>
    /// ボックスの角が接触パッチに含まれる、メッシュ面より上側の許容範囲（ADR-0078/M0109）。高速のボックスは、まず低い角から面に接触する（速度30 m/sなら1ティックに0.5 m進む）。接触し
    /// た角だけでパッチを作ると衝撃全体が2点に集中してボックスが回転するため、面のすぐ上にある角にも予測接触点として荷重を分担させる（深さを負の値とし、接触前に近づける速度を制限する）。
    /// </summary>
    private static readonly LogicalScalar BoxMeshSpeculativeMargin=LogicalScalar.FromSingle(0.05f);
    // 接触の許容幅に、サポート写像による問い合わせ境界の丸め分を加える。
    private static readonly LogicalScalar TriangleCullSlack=TriangleHalfThickness+LogicalScalar.FromSingle(0.001f);
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE && !CGE_FIXED_64
    private static readonly LogicalScalar CapsuleBoundsMargin=LogicalScalar.FromRatio(1,1000);
#endif
    private readonly List<int>TriangleCandidates=[];
    private struct MeshFace(PhysicsShapeAsset?Asset,int Triangle,Logical.Vector3 AB,Logical.Vector3 AC,Logical.Vector3 Normal){
        internal readonly PhysicsShapeAsset?Asset=Asset;
        internal readonly int Triangle=Triangle;
        internal readonly Logical.Vector3 AB=AB;
        internal readonly Logical.Vector3 AC=AC;
        internal readonly Logical.Vector3 Normal=Normal;
        private TriangleEndpointProjection EndpointProjection;
        private bool NormalComputed;
        private bool HasUnitNormal;
        private Logical.Vector3 UnitNormal;
        private bool HasEdges;
        private Logical.Vector3 SegmentDirection;
        private SegmentEdge FirstEdge,SecondEdge,ThirdEdge;
        internal Logical.Vector3 ClosestEndpoint(Logical.Vector3 Point,Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C){
#if CGE_BROWSER_ECS_PROFILING
            using var Profile=Browser.BrowserFrameProfile.MeasureFloorDetail("FloorBisection.ClosestEndpoint");
#endif
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
            if(A.U==B.U&&A.U==C.U){
                this.EndpointProjection.SetPoint(Point);
                // 床と同じ高さの頂点では U の差は選択結果に影響しない。差の表現範囲は従来どおり検査する。
                if(this.EndpointProjection.HasHorizontalResult&&LogicalScalar.TrySubtract(Point.U,A.U,out _)){
                    return this.EndpointProjection.HorizontalResult;
                }
                var Result=ClosestPointOnTriangle(Point,A,B,C,this.AB,this.AC,ref this.EndpointProjection);
                this.EndpointProjection.HorizontalResult=Result;
                this.EndpointProjection.HasHorizontalResult=true;
                return Result;
            }
#endif
            return ClosestPointOnTriangle(Point,A,B,C,this.AB,this.AC,ref this.EndpointProjection);
        }
        internal void CompareEdges(Logical.Vector3 P,Logical.Vector3 Direction,LogicalScalar LengthSquared,
            Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,ref LogicalScalar Best,ref Logical.Vector3 OnSegment,ref Logical.Vector3 OnTriangle){
#if CGE_BROWSER_ECS_PROFILING
            using var Profile=Browser.BrowserFrameProfile.MeasureFloorDetail("FloorBisection.ClosestEdges");
#endif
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
        internal bool TryGetUnitNormal(out Logical.Vector3 Unit){
            if(!this.NormalComputed){
                this.HasUnitNormal=this.Normal.TryNormalize(out this.UnitNormal);
                this.NormalComputed=true;
            }
            Unit=this.UnitNormal;
            return this.HasUnitNormal;
        }
        internal static MeshFace Create(PhysicsShapeAsset?Asset,int Triangle,in Logical.Vector3 A,in Logical.Vector3 B,in Logical.Vector3 C){
            var AB=B-A;
            var AC=C-A;
            return new MeshFace(Asset,Triangle,AB,AC,Logical.Vector3.Cross(AB,AC));
        }
    }
    [Flags]
    private enum ProjectionVertices{None=0,A=1,B=2,C=4}
    private struct TriangleEndpointProjection{
        private LogicalScalar Right;
        private LogicalScalar Forward;
        internal ProjectionVertices ValidVertices;
        internal HorizontalEdgeProducts FromA,FromB,FromC;
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        internal bool HasHorizontalResult;
        internal Logical.Vector3 HorizontalResult;
#endif
        internal void SetPoint(Logical.Vector3 Point){
            if(this.Right!=Point.R||this.Forward!=Point.F){
                this.ValidVertices=ProjectionVertices.None;
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
                this.HasHorizontalResult=false;
#endif
                this.Right=Point.R;
                this.Forward=Point.F;
            }
        }
    }
    private struct HorizontalEdgeProducts{
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        private LogicalScalar AbRight,AbForward,AcRight,AcForward;
#endif
        internal void Evaluate(Logical.Vector3 AB,Logical.Vector3 AC,Logical.Vector3 Offset,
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
            }else{
                DotAB=this.AbRight+AB.U*Offset.U+this.AbForward;
                DotAC=this.AcRight+AC.U*Offset.U+this.AcForward;
            }
#endif
        }
    }
    private readonly struct SegmentEdge{
        internal readonly Logical.Vector3 Direction;
        internal readonly LogicalScalar LengthSquared;
        internal readonly LogicalScalar DirectionDot;
        internal readonly LogicalScalar Denominator;
        internal SegmentEdge(Logical.Vector3 First,LogicalScalar FirstSquared,Logical.Vector3 Second){
            this.Direction=Second;
            this.LengthSquared=Second.LengthSquared;
            if(!FirstSquared.IsZero&&!this.LengthSquared.IsZero){
                this.DirectionDot=Logical.Vector3.Dot(First,Second);
                this.Denominator=FirstSquared*this.LengthSquared-this.DirectionDot*this.DirectionDot;
            }
        }
    }
    private MeshFace[]?LocalMeshFaces;
    private readonly Dictionary<PhysicsShapeAsset,AssetBoundsEntry>AssetBounds=new(ReferenceEqualityComparer.Instance);
    private const int MaximumPrimitiveBoundsEntries=256;
    private readonly Dictionary<PrimitiveBoundsKey,AssetBoundsEntry>PrimitiveBounds=[];
    internal void ClearQueryCaches(){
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
    internal const int MaximumContactPatches=3;
    internal const int MaximumContactPoints=MaximumContactPatches*4;
    /// <summary>内積が0.95以上（およそ18度以内）となる2つの接触法線は、同じ向きとして扱う。</summary>
    private static readonly LogicalScalar SameOrientation=LogicalScalar.FromSingle(0.95f);
    private readonly List<PhysicsContactCandidate>SinglePatches=[];
    /// <summary><see cref="TryCreateContacts"/> が返す、最も深いパッチ（向きが1つの形状対なら接触全体）。</summary>
    internal bool TryCreateContact(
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
    internal bool TryCreateContacts(in PhysicsCollisionShape First,in PhysicsCollisionShape Second,List<PhysicsContactCandidate>Patches){
        if(First.Collider.Shape==ColliderShape.Compound||Second.Collider.Shape==ColliderShape.Compound){
            return this.TryCompoundContacts(First,Second,Patches);
        }
        if(First.Collider.Shape==ColliderShape.StaticTriangleMesh){
            return this.TryMeshContacts(Second,First,true,Patches);
        }
        if(Second.Collider.Shape==ColliderShape.StaticTriangleMesh){
            return this.TryMeshContacts(First,Second,false,Patches);
        }
        if(!this.TryConvexPairContact(First,Second,out var Contact)){return false;}
        Patches.Add(Contact);
        return true;
    }
    private bool TryConvexPairContact(in PhysicsCollisionShape First,in PhysicsCollisionShape Second,out PhysicsContactCandidate Contact){
        Contact=default;
        if(!IsConvex(First.Collider.Shape)||!IsConvex(Second.Collider.Shape)){return false;}
        if(First.Collider.Shape==ColliderShape.Sphere&&Second.Collider.Shape==ColliderShape.Sphere){
            return TrySphereSphereContact(First,Second,out Contact);
        }
        if(First.Collider.Shape==ColliderShape.Sphere&&Second.Collider.Shape==ColliderShape.Box){
            return TrySphereBoxContact(First,Second,false,out Contact);
        }
        if(First.Collider.Shape==ColliderShape.Box&&Second.Collider.Shape==ColliderShape.Sphere){
            return TrySphereBoxContact(Second,First,true,out Contact);
        }
        if(First.Collider.Shape==ColliderShape.Box&&Second.Collider.Shape==ColliderShape.Box
            &&TryBoxBoxContact(First,Second,out Contact)){return true;}
        // ADR-0078/M0113：凸多面体同士（少なくとも一方は破片などの多面体）。多くの場合、面の平面を使って判定する（TryPolytopeContact を参照）。
        if((IsPolyhedron(First)||IsPolyhedron(Second))&&HasPolytope(First)&&HasPolytope(Second)
            &&this.TryPolytopeContact(First,Second,out var Touching,out Contact)){return Touching;}
        if(!TryConvexContact(new ShapeProxy(First),new ShapeProxy(Second),0,out Contact)){return false;}
        // ADR-0078/M0113：凸多面体（破片）が面に接触したとき、GJK の1点ではなく、もう一方の形状内にある各角から接触パッチを作る。
        if((IsPolyhedron(First)||IsPolyhedron(Second))&&HasPolytope(First)&&HasPolytope(Second)){
            Contact=ExpandPolytopeManifold(First,Second,Contact);
        }
        return true;
    }
    /// <summary>面の平面を持つ凸形状アセット（<see cref="PhysicsShapeAsset.CreateConvexPolyhedron"/>）。</summary>
    private static bool IsPolyhedron(in PhysicsCollisionShape Shape)=>
        Shape.Collider.Shape==ColliderShape.ConvexAsset&&Shape.Asset is{Kind:PhysicsShapeAssetKind.Convex,PlaneCount:>0};
    /// <summary>角と内部形状が既知の形状。ボックスまたは凸多面体。</summary>
    private static bool HasPolytope(in PhysicsCollisionShape Shape)=>Shape.Collider.Shape==ColliderShape.Box||IsPolyhedron(Shape);
    private const int MaximumPolytopeVertices=64;
    /// <summary>ボックスのワールド座標上の角（8点）または多面体の頂点を <paramref name="Corners"/> に書き込む。格納できない、またはオーバーフローした場合は -1。</summary>
    private static int PolytopeCorners(in PhysicsCollisionShape Shape,Span<Logical.Vector3>Corners){
        if(!TryColliderCenter(Shape,out var Center)){return-1;}
        if(Shape.Collider.Shape==ColliderShape.Box){
            var Half=Shape.Collider.HalfExtents;
            for(var Index=0;Index<8;Index++){
                LogicalScalar 選んだ値;
                if((Index&1)==0){
                    選んだ値=-Half.R;
                }else{
                    選んだ値=Half.R;
                }
                LogicalScalar 選んだ値2;
                if((Index&2)==0){
                    選んだ値2=-Half.U;
                }else{
                    選んだ値2=Half.U;
                }
                LogicalScalar 選んだ値3;
                if((Index&4)==0){
                    選んだ値3=-Half.F;
                }else{
                    選んだ値3=Half.F;
                }
                var Local=new Logical.Vector3(選んだ値,選んだ値2,選んだ値3);
                if(!Shape.Rotation.TryRotate(Local,out var World)){return-1;}
                Corners[Index]=Center+World;
            }
            return 8;
        }
        var Vertices=Shape.Asset!.Vertices;
        if(Vertices.Count>Corners.Length){return-1;}
        for(var Index=0;Index<Vertices.Count;Index++){
            if(!Shape.Rotation.TryRotate(Vertices[Index],out var World)){return-1;}
            Corners[Index]=Center+World;
        }
        return Vertices.Count;
    }
    /// <summary>ワールド座標上の点が、各面から <paramref name="Tolerance"/> 以内でボックスまたは多面体の内部にあるか。</summary>
    private static bool PolytopeContains(in PhysicsCollisionShape Shape,Logical.Vector3 Point,LogicalScalar Tolerance){
        if(!TryColliderCenter(Shape,out var Center)||!Shape.Rotation.Conjugate().TryRotate(Point-Center,out var Local)){return false;}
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
        if(!Contact.Normal.TryNormalize(out var Normal)){return Contact;}
        Span<Logical.Vector3>FirstCorners=stackalloc Logical.Vector3[MaximumPolytopeVertices];
        Span<Logical.Vector3>SecondCorners=stackalloc Logical.Vector3[MaximumPolytopeVertices];
        var FirstCount=PolytopeCorners(First,FirstCorners);
        var SecondCount=PolytopeCorners(Second,SecondCorners);
        if(FirstCount<0||SecondCount<0){return Contact;}
        var FirstTop=Logical.Vector3.Dot(new ShapeProxy(First).Support(Normal),Normal);
        var SecondBottom=Logical.Vector3.Dot(new ShapeProxy(Second).Support(-Normal),Normal);
        Span<Logical.Vector3>Points=stackalloc Logical.Vector3[MaximumPolytopeVertices*2];
        Span<LogicalScalar>Depths=stackalloc LogicalScalar[MaximumPolytopeVertices*2];
        var Count=0;
        var Half=LogicalScalar.One/LogicalScalar.FromInt64(2);
        for(var Index=0;Index<SecondCount;Index++){
            var Corner=SecondCorners[Index];
            var Depth=FirstTop-Logical.Vector3.Dot(Corner,Normal);
            if(Depth<-EpaTolerance||!PolytopeContains(First,Corner,EpaTolerance)){continue;}
            Points[Count]=Corner+Normal*(Max(Depth,LogicalScalar.Zero)*Half);
            Depths[Count++]=Max(EpaTolerance,Min(Depth,Contact.Penetration+EpaTolerance));
        }
        for(var Index=0;Index<FirstCount;Index++){
            var Corner=FirstCorners[Index];
            var Depth=Logical.Vector3.Dot(Corner,Normal)-SecondBottom;
            if(Depth<-EpaTolerance||!PolytopeContains(Second,Corner,EpaTolerance)){continue;}
            Points[Count]=Corner-Normal*(Max(Depth,LogicalScalar.Zero)*Half);
            Depths[Count++]=Max(EpaTolerance,Min(Depth,Contact.Penetration+EpaTolerance));
        }
        if(Count<2){return Contact;}
        Span<Logical.Vector3>Patch=stackalloc Logical.Vector3[4];
        Span<LogicalScalar>PatchDepths=stackalloc LogicalScalar[4];
        var Kept=SpreadPoints(Points[..Count],Depths[..Count],Patch,PatchDepths);
        return PhysicsContactCandidate.CreatePatch(Contact.Normal,Contact.FeatureId,Patch,PatchDepths,Kept)with{SurfaceNormal=Contact.SurfaceNormal};
    }
    private const int MaximumPolytopePlanes=64;
    /// <summary>ボックス（6面）または多面体のワールド座標上の面平面（外向き法線と距離）を書き込む。格納できない、またはオーバーフローした場合は -1。</summary>
    private static int PolytopePlanes(in PhysicsCollisionShape Shape,Span<Logical.Vector3>Normals,Span<LogicalScalar>Distances){
        if(!TryColliderCenter(Shape,out var Center)){return-1;}
        if(Shape.Collider.Shape==ColliderShape.Box){
            Span<Logical.Vector3>Axes=stackalloc Logical.Vector3[3];
            if(!TryAxes(Shape.Rotation,Axes)){return-1;}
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
        if(Asset.PlaneCount>Normals.Length){return-1;}
        for(var Plane=0;Plane<Asset.PlaneCount;Plane++){
            if(!Shape.Rotation.TryRotate(Asset.PlaneNormal(Plane),out var Normal)){return-1;}
            Normals[Plane]=Normal;
            Distances[Plane]=Logical.Vector3.Dot(Normal,Center)+Asset.PlaneDistance(Plane);
        }
        return Asset.PlaneCount;
    }
    private static bool Inside(ReadOnlySpan<Logical.Vector3>Normals,ReadOnlySpan<LogicalScalar>Distances,Logical.Vector3 Point){
        for(var Plane=0;Plane<Normals.Length;Plane++){
            if(Logical.Vector3.Dot(Normals[Plane],Point)>Distances[Plane]+EpaTolerance){return false;}
        }
        return true;
    }
    /// <summary>
    /// 1つの姿勢におけるワールド空間の凸形状。各角、外向き面平面、中心、および形状全体を囲む中心を基準とした球の半径を保持する。多面体の座標枠はアセットごとに保持し、姿勢が変わったときだけ再作成する。これに
    /// より、1ティック中にボディが関わるすべての形状対で回転計算を共有できる（Q64.64 では回転に約10 µs、内積に約1 µsかかる）。
    /// </summary>
    private sealed class PolytopeFrame{
        internal readonly Logical.Vector3[]Corners=new Logical.Vector3[MaximumPolytopeVertices];
        internal readonly Logical.Vector3[]Normals=new Logical.Vector3[MaximumPolytopePlanes];
        internal readonly LogicalScalar[]Distances=new LogicalScalar[MaximumPolytopePlanes];
        internal int CornerCount;
        internal int PlaneCount;
        internal Logical.Vector3 Center;
        internal LogicalScalar Radius;
        internal Logical.Vector3 Position;
        internal LogicalQuaternion Rotation;
        internal Logical.Vector3 ColliderCenter;
        internal Logical.Vector3 HalfExtents;
        internal bool Valid;
        internal ReadOnlySpan<Logical.Vector3>CornerSpan=>this.Corners.AsSpan(0,this.CornerCount);
        internal ReadOnlySpan<Logical.Vector3>NormalSpan=>this.Normals.AsSpan(0,this.PlaneCount);
        internal ReadOnlySpan<LogicalScalar>DistanceSpan=>this.Distances.AsSpan(0,this.PlaneCount);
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
            if(First){
                Frame=this.FirstBoxFrame;
            }else{
                Frame=this.SecondBoxFrame;
            }
            if(Frame.Valid&&Frame.Position==Shape.Position&&Frame.Rotation==Shape.Rotation&&Frame.ColliderCenter==Shape.Collider.Center&&Frame.HalfExtents==Shape.Collider.HalfExtents){return Frame;}
        }else{
            var Asset=Shape.Asset!;
            if(!this.PolyhedronFrames.TryGetValue(Asset,out var Existing)){
                if(this.PolyhedronFrames.Count>=MaximumPolyhedronFrames){this.PolyhedronFrames.Clear();}
                Existing=new PolytopeFrame();
                this.PolyhedronFrames.Add(Asset,Existing);
            }
            Frame=Existing;
            if(ReferenceEquals(Frame,Taken)){Frame=this.SharedSecondFrame;}else if(Frame.Valid&&Frame.Position==Shape.Position&&Frame.Rotation==Shape.Rotation&&Frame.ColliderCenter==Shape.Collider.Center){return Frame;}
        }
        Frame.Valid=false;
        var Corners=PolytopeCorners(Shape,Frame.Corners);
        var Planes=PolytopePlanes(Shape,Frame.Normals,Frame.Distances);
        if(Corners<4||Planes<4||!TryColliderCenter(Shape,out var Center)){return null;}
        Frame.CornerCount=Corners;
        Frame.PlaneCount=Planes;
        Frame.Center=Center;
        var Reach=LogicalScalar.Zero;
        for(var Index=0;Index<Corners;Index++){
            var Distance=(Frame.Corners[Index]-Center).LengthSquared;
            if(Distance>Reach){Reach=Distance;}
        }
        if(LogicalScalar.TrySquareRoot(Reach,out var Radius)){
            Frame.Radius=Radius;
        }else{
            Frame.Radius=LogicalScalar.MaxValue;
        }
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
        if(this.Frame(First,true)is not{}A||this.Frame(Second,false,A)is not{}B){return false;}
        var Reach=A.Radius+B.Radius+EpaTolerance;
        if((B.Center-A.Center).LengthSquared>Reach*Reach){return true;}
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
                if(Height<Lowest){Lowest=Height;}
            }
            var Gap=Lowest-FirstDistances[Plane];
            if(Gap>EpaTolerance){return true;}
            if(-Gap<BestDepth){BestDepth=-Gap;Normal=FirstNormals[Plane];Feature=(uint)Plane;}
        }
        for(var Plane=0;Plane<SecondNormals.Length;Plane++){
            var Lowest=LogicalScalar.MaxValue;
            foreach(var Corner in FirstCorners){
                var Height=Logical.Vector3.Dot(SecondNormals[Plane],Corner);
                if(Height<Lowest){Lowest=Height;}
            }
            var Gap=Lowest-SecondDistances[Plane];
            if(Gap>EpaTolerance){return true;}
            if(-Gap<BestDepth){BestDepth=-Gap;Normal=-SecondNormals[Plane];Feature=(uint)(MaximumPolytopePlanes+Plane);}
        }
        var FirstTop=LogicalScalar.MinValue;
        foreach(var Corner in FirstCorners){
            var Height=Logical.Vector3.Dot(Corner,Normal);
            if(Height>FirstTop){FirstTop=Height;}
        }
        var SecondBottom=LogicalScalar.MaxValue;
        foreach(var Corner in SecondCorners){
            var Height=Logical.Vector3.Dot(Corner,Normal);
            if(Height<SecondBottom){SecondBottom=Height;}
        }
        Span<Logical.Vector3>Points=stackalloc Logical.Vector3[MaximumPolytopeVertices*2];
        Span<LogicalScalar>Depths=stackalloc LogicalScalar[MaximumPolytopeVertices*2];
        var Count=0;
        var Half=LogicalScalar.One/LogicalScalar.FromInt64(2);
        var Limit=Max(BestDepth,LogicalScalar.Zero)+EpaTolerance;
        foreach(var Corner in SecondCorners){
            var Depth=FirstTop-Logical.Vector3.Dot(Corner,Normal);
            if(Depth<-EpaTolerance||!Inside(FirstNormals,FirstDistances,Corner)){continue;}
            Points[Count]=Corner+Normal*(Max(Depth,LogicalScalar.Zero)*Half);
            Depths[Count++]=Max(EpaTolerance,Min(Depth,Limit));
        }
        foreach(var Corner in FirstCorners){
            var Depth=Logical.Vector3.Dot(Corner,Normal)-SecondBottom;
            if(Depth<-EpaTolerance||!Inside(SecondNormals,SecondDistances,Corner)){continue;}
            Points[Count]=Corner-Normal*(Max(Depth,LogicalScalar.Zero)*Half);
            Depths[Count++]=Max(EpaTolerance,Min(Depth,Limit));
        }
        if(Count==0){return false;}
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
            if(Depths[Index]>Depths[First]+SameDepth){First=Index;}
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
                if(Taken[Index]||EnteredOnly&&Depths[Index]<=LogicalScalar.Zero){continue;}
                var Nearest=LogicalScalar.MaxValue;
                for(var Pick=0;Pick<Kept;Pick++){
                    var Distance=(Points[Index]-Points[Chosen[Pick]]).LengthSquared;
                    if(Distance<Nearest){Nearest=Distance;}
                }
                bool 選んだ真偽値2か;
                if(Best<0){
                    選んだ真偽値2か=Nearest>LogicalScalar.Zero;
                }else{
                    選んだ真偽値2か=Nearest>BestDistance+SameDistanceSquared;
                }
                if(選んだ真偽値2か){Best=Index;BestDistance=Nearest;}
            }
            // 既に採用した点と重なる（0.1 mm以内の）点は、追加しても効果がない。
            if(Best<0||BestDistance<=EpaTolerance*EpaTolerance){
                if(EnteredOnly){EnteredOnly=false;continue;}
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
        new(Compound.Collider with{Shape=ColliderShape.ConvexAsset,Asset=Child.Id},Compound.Position,Compound.Rotation,Child);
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
        if(FirstCompound&&First.Asset is not{Kind:PhysicsShapeAssetKind.Compound}||SecondCompound&&Second.Asset is not{Kind:PhysicsShapeAssetKind.Compound}){return false;}
        int FirstChildren;
        if(FirstCompound){
            FirstChildren=First.Asset!.Children.Count;
        }else{
            FirstChildren=1;
        }
        int SecondChildren;
        if(SecondCompound){
            SecondChildren=Second.Asset!.Children.Count;
        }else{
            SecondChildren=1;
        }
        PhysicsAabb SecondWhole;
        if(SecondCompound){
            SecondWhole=default;
        }else{
            SecondWhole=this.CalculateBounds(Second);
        }
        for(var FirstIndex=0;FirstIndex<FirstChildren;FirstIndex++){
            PhysicsCollisionShape FirstShape;
            if(FirstCompound){
                FirstShape=CompoundChild(First,First.Asset!.Children[FirstIndex]);
            }else{
                FirstShape=First;
            }
            var FirstBounds=this.CalculateBounds(FirstShape);
            if(!SecondCompound&&!FirstBounds.Intersects(SecondWhole)){continue;}
            for(var SecondIndex=0;SecondIndex<SecondChildren;SecondIndex++){
                PhysicsCollisionShape SecondShape;
                if(SecondCompound){
                    SecondShape=CompoundChild(Second,Second.Asset!.Children[SecondIndex]);
                }else{
                    SecondShape=Second;
                }
                if(SecondCompound&&!FirstBounds.Intersects(this.CalculateBounds(SecondShape))){continue;}
                this.ChildPatches.Clear();
                if(!this.TryCreateContacts(FirstShape,SecondShape,this.ChildPatches)){continue;}
                foreach(var Candidate in this.ChildPatches){
                    this.CompoundCandidates.Add(Candidate);
                    this.CompoundChildren.Add(FirstIndex*SecondChildren+SecondIndex);
                }
            }
        }
        if(this.CompoundCandidates.Count==0){return false;}
        this.CompoundUsed.Clear();
        for(var Index=0;Index<this.CompoundCandidates.Count;Index++){this.CompoundUsed.Add(false);}
        var Before=Patches.Count;
        Span<Logical.Vector3>Patch=stackalloc Logical.Vector3[4];
        Span<LogicalScalar>PatchDepths=stackalloc LogicalScalar[4];
        // 凸形状（箱形の床、別の破片）との接触は従来どおり1つの向きとする。M0124 で向きを増やしたところ、
        // 破壊サンプルの破片の落ち着き方が変わり、爆発が最後の箱に届かなくなった。1つのボディ内に複数の面向きがあるのはメッシュだけ。
        int MostPatches;
        if(First.Collider.Shape==ColliderShape.StaticTriangleMesh||Second.Collider.Shape==ColliderShape.StaticTriangleMesh){
            MostPatches=MaximumContactPatches;
        }else{
            MostPatches=1;
        }
        while(Patches.Count-Before<MostPatches){
            var Deepest=-1;
            for(var Index=0;Index<this.CompoundCandidates.Count;Index++){
                if(this.CompoundUsed[Index]){continue;}
                if(Deepest<0||this.CompoundCandidates[Index].Penetration>this.CompoundCandidates[Deepest].Penetration+SameDepth){Deepest=Index;}
            }
            if(Deepest<0){break;}
            var Best=this.CompoundCandidates[Deepest];
            this.CompoundUsed[Deepest]=true;
            if(!Best.Normal.TryNormalize(out var Normal)){continue;}
            this.CompoundPoints.Clear();
            this.CompoundDepths.Clear();
            for(var Index=0;Index<this.CompoundCandidates.Count;Index++){
                var Candidate=this.CompoundCandidates[Index];
                if(Index!=Deepest&&(this.CompoundUsed[Index]||!Candidate.Normal.TryNormalize(out var CandidateNormal)||Logical.Vector3.Dot(CandidateNormal,Normal)<SameOrientation)){continue;}
                this.CompoundUsed[Index]=true;
                for(var Point=0;Point<Candidate.Count;Point++){
                    var Position=Candidate.GetPosition(Point);
                    if(NearAnEarlierPatch(Patches,Before,Position)){continue;}
                    this.CompoundPoints.Add(Position);
                    this.CompoundDepths.Add(Candidate.GetPenetration(Point));
                }
            }
            if(this.CompoundPoints.Count==0){continue;}
            var Kept=SpreadPoints(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(this.CompoundPoints),System.Runtime.InteropServices.CollectionsMarshal.AsSpan(this.CompoundDepths),Patch,PatchDepths);
            // 形状要素には最深の子要素対を記録し、ソルバーのウォームスタートがティックごとに同じ子要素を追跡できるようにする。
            var Feature=unchecked(((uint)this.CompoundChildren[Deepest]<<16)^Best.FeatureId);
            Patches.Add(PhysicsContactCandidate.CreatePatch(Best.Normal,Feature,Patch,PatchDepths,Kept)with{SurfaceNormal=Best.SurfaceNormal});
        }
        return Patches.Count>Before;
    }
    /// <summary><paramref name="Position"/> が、<paramref name="Before"/> 以降に追加されたパッチのいずれかの点から1 mm以内にあるか（同じ点をすでに保持しているか）。</summary>
    private static bool NearAnEarlierPatch(List<PhysicsContactCandidate>Patches,int Before,Logical.Vector3 Position){
        for(var Index=Before;Index<Patches.Count;Index++){
            var Earlier=Patches[Index];
            for(var Point=0;Point<Earlier.Count;Point++){
                if((Earlier.GetPosition(Point)-Position).LengthSquared<=SameDistanceSquared){return true;}
            }
        }
        return false;
    }
    internal PhysicsAabb CalculateBounds(in PhysicsCollisionShape Shape){
        if(Shape.Collider.Shape is not(ColliderShape.ConvexAsset or ColliderShape.StaticTriangleMesh or ColliderShape.Compound)){
            // キャラクターとスプリングアームの問い合わせでは、ティックごとに同じカプセルの境界を何十回も求める。その
            // サポートオフセットは基本形状の寸法と回転だけで決まる。
            ShapeProxy PrimitiveProxy=new(Shape);
            PrimitiveBoundsKey Key=new(Shape.Collider.Shape,Shape.Collider.Center,Shape.Collider.HalfExtents,Shape.Collider.Radius,Shape.Collider.HalfHeight,Shape.Rotation);
            if(!this.PrimitiveBounds.TryGetValue(Key,out AssetBoundsEntry Primitive)){
                if(this.PrimitiveBounds.Count>=MaximumPrimitiveBoundsEntries){this.PrimitiveBounds.Clear();}
                Primitive=CreateBoundsEntry(PrimitiveProxy,Shape.Rotation,Shape.Collider.Center);
                this.PrimitiveBounds.Add(Key,Primitive);
            }
            return OffsetBounds(PrimitiveProxy.Center,Primitive);
        }
        if(Shape.Asset is null){throw new InvalidOperationException("Cooked shape asset is unavailable.");}
        if(Shape.Collider.Shape==ColliderShape.StaticTriangleMesh&&Shape.Asset.Kind==PhysicsShapeAssetKind.StaticTriangleMesh
            &&Shape.Position==default&&Shape.Rotation==LogicalQuaternion.Identity&&Shape.Collider.Center==default){
            var Bounds=Shape.Asset.Bounds;
            // 旧経路の負軸サポートでは最小値を符号反転する。表現できない境界では従来の検証経路を使う。
            var Min=Bounds.Min;
            if(Min.R!=LogicalScalar.MinValue&&Min.U!=LogicalScalar.MinValue&&Min.F!=LogicalScalar.MinValue){return Bounds;}
        }
        // アセットのサポート判定は全頂点を走査し、静的メッシュの境界も移動していないのにティックごとに複数回求める。
        // プロキシ中心からの6つのサポート点は、
        // アセット、回転、コライダー中心だけで決まり、平行移動は正確な加算なので、キャッシュした
        // エントリーから CalculateBoundsUncached とビット単位で同じ結果を再現できる。
        ShapeProxy Proxy=new(Shape);
        if(!this.AssetBounds.TryGetValue(Shape.Asset,out AssetBoundsEntry Entry)
            ||Entry.Rotation!=Shape.Rotation||Entry.ColliderCenter!=Shape.Collider.Center){
            Entry=CreateBoundsEntry(Proxy,Shape.Rotation,Shape.Collider.Center);
            this.AssetBounds[Shape.Asset]=Entry;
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
    internal static PhysicsAabb CalculateBoundsUncached(in PhysicsCollisionShape Shape){
        if(Shape.Collider.Shape is ColliderShape.ConvexAsset or ColliderShape.StaticTriangleMesh or ColliderShape.Compound){
            if(Shape.Asset is null){throw new InvalidOperationException("Cooked shape asset is unavailable.");}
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
    private bool TryMeshContacts(
        in PhysicsCollisionShape Convex,in PhysicsCollisionShape Mesh,bool MeshIsFirst,
        List<PhysicsContactCandidate>Patches){
        if(!IsConvex(Convex.Collider.Shape)||Mesh.Asset is not{Kind:PhysicsShapeAssetKind.StaticTriangleMesh}Asset){return false;}
        PhysicsAabb WorldBounds=this.CalculateBounds(Convex);
        if(!TryTransformBoundsToLocal(WorldBounds,Mesh.Position,Mesh.Rotation,out PhysicsAabb LocalBounds)){return false;}
        this.TriangleCandidates.Clear();
        Asset.QueryTriangles(LocalBounds,this.TriangleCandidates);
        // ADR-0078/M0109：メッシュ面に載る、または押し付けられたボックスは面で接触するため、接触面より下にある角ごとに接触点を作る。
        // （最大4点）。最深点1つだけでは、メッシュ床の上のボックス（車体）が揺れ、回転し、沈み込んだ。ADR-0078/M0113：凸多面体
        // （破片）も同様に、独自の角を使って接触させる。M0124：面の向きごとにパッチを作り、形状の面に食い込むメッシュの稜線も扱う。
        // 辺同士の接触は GJK に任せる。
        if(HasPolytope(Convex)&&this.TryPolytopeMeshContacts(Convex,Mesh,Asset,MeshIsFirst,Patches)){return true;}
        bool Found=false;
        PhysicsContactCandidate Best=default;
        ShapeProxy ConvexProxy=new(Convex);
        CapsuleTriangleQuery CapsuleQuery=default;
        foreach(int Triangle in this.TriangleCandidates){
            Asset.GetTriangle(Triangle,out Logical.Vector3 A,out Logical.Vector3 B,out Logical.Vector3 C);
            if(Convex.Collider.Shape==ColliderShape.Sphere){
                if(TrySphereTriangleContact(Convex,Mesh,A,B,C,MeshIsFirst,checked((uint)Triangle),out PhysicsContactCandidate SphereContact)
                    &&(!Found||SphereContact.Penetration>Best.Penetration)){Best=SphereContact;Found=true;}
                continue;
            }
            if(Convex.Collider.Shape==ColliderShape.Capsule){
                if(TryCapsuleTriangleContact(Convex,Mesh,A,B,C,MeshIsFirst,checked((uint)Triangle),ref CapsuleQuery,out PhysicsContactCandidate CapsuleContact)
                    &&(!Found||CapsuleContact.Penetration>Best.Penetration)){Best=CapsuleContact;Found=true;}
                continue;
            }
            ShapeProxy TriangleProxy=new(Mesh.Position,Mesh.Rotation,A,B,C);
            bool Hit;
            PhysicsContactCandidate Candidate;
            if(MeshIsFirst){
                Hit=TryConvexContact(TriangleProxy,ConvexProxy,checked((uint)Triangle),out Candidate);
            }else{
                Hit=TryConvexContact(ConvexProxy,TriangleProxy,checked((uint)Triangle),out Candidate);
            }
            if(Hit&&(!Found||Candidate.Penetration>Best.Penetration)){
                Best=Candidate;
                Found=true;
            }
        }
        if(!Found){return false;}
        Patches.Add(Best);
        return true;
    }
    private const int MaximumRidgePoints=64;
    /// <summary>メッシュの稜線が形状の面に入り込むパッチの特徴ビット（メッシュ三角形の下にある形状の角ではない）。</summary>
    private const uint RidgeFeature=0x8000_0000u;
    /// <summary>
    /// メッシュの候補三角形とボックスまたは凸多面体との接触を、面の向きごとにパッチとして求める（ADR-0078/M0109、M0113、M0124）。各三角形について、分離軸テストと同様に2種類の重なりを
    /// 比較する。1つ目は、形状の角が三角形の面よりどれだけ深く入り込んでいるか（形状中心側の面を採用するため、薄い壁に押し付けられたボックスは元来た側へ押し戻される）。三角形内に投影され、三角形面から
    /// 形状内部の深さの範囲にある角と、<see cref="BoxMeshSpeculativeMargin"/> 以内の上方にある角を予測接触点として含める。2つ目は、三角形が形状の面を通じてどれだけ内部
    /// に入り込むか（車の床に縁石上端の稜線が入り込む場合など）。その深さは、形状の他の面の内側にある三角形部分を面から測る。重なりの小さい方を、最も分離しにくい軸として採用する。三角形の面が形状の面とほぼ
    /// 平行（約18度以内）なら、角だけを使う（ボックスの下の床など）。M0124 より前は角だけを数え、最深の角が属する面の角だけを使っていた。そのため、縁石の斜面と地面をまたぐ車が地面の支えを失う、
    /// 縁石上端の稜線が車体の床に見えないまま入り込む、斜面の小さな三角形の面がボックス中心より上を通るとボックスを引き下げる、といった問題があった。各角は最も深い面について一度だけ数える。接触パッチでは、最
    /// も深く入り込んだ点が最初の向きを決め、法線が約18度以内の各点を同じパッチに加える。残りから最も深い点を選び、次のパッチを作る。最大数は
    /// <see cref="MaximumContactPatches"/>。ボックスでは候補順（角が先）のまま最深の4点を使い、多面体では最深点に続けて最も広がる点を選ぶ。先行パッチの点から1 mm以内に
    /// ある点は除外する。入り込んだ点がない場合は false（辺同士の接触は GJK に渡す）。
    /// </summary>
    private bool TryPolytopeMeshContacts(in PhysicsCollisionShape Convex,in PhysicsCollisionShape Mesh,PhysicsShapeAsset Asset,bool MeshIsFirst,List<PhysicsContactCandidate>Patches){
        if(!TryColliderCenter(Convex,out var Center)){return false;}
        var IsBox=Convex.Collider.Shape==ColliderShape.Box;
        Span<Logical.Vector3>Corners=stackalloc Logical.Vector3[MaximumPolytopeVertices];
        var CornerCount=PolytopeCorners(Convex,Corners);
        if(CornerCount<4){return false;}
        Corners=Corners[..CornerCount];
        Span<Logical.Vector3>PlaneNormals=stackalloc Logical.Vector3[MaximumPolytopePlanes];
        Span<LogicalScalar>PlaneDistances=stackalloc LogicalScalar[MaximumPolytopePlanes];
        var PlaneCount=PolytopePlanes(Convex,PlaneNormals,PlaneDistances);
        if(PlaneCount<4){return false;}
        PlaneNormals=PlaneNormals[..PlaneCount];
        PlaneDistances=PlaneDistances[..PlaneCount];
        var Half=Convex.Collider.HalfExtents;
        Logical.Vector3 AxisR=default,AxisU=default,AxisF=default;
        if(IsBox&&(!Convex.Rotation.TryRotate(Logical.Vector3.UnitR,out AxisR)||!Convex.Rotation.TryRotate(Logical.Vector3.UnitU,out AxisU)||!Convex.Rotation.TryRotate(Logical.Vector3.UnitF,out AxisF))){return false;}
        Span<LogicalScalar>CornerDepth=stackalloc LogicalScalar[CornerCount];
        Span<int>CornerTriangle=stackalloc int[CornerCount];
        Span<Logical.Vector3>CornerNormal=stackalloc Logical.Vector3[CornerCount];
        Span<LogicalScalar>Heights=stackalloc LogicalScalar[CornerCount];
        Span<LogicalScalar>TriangleDepths=stackalloc LogicalScalar[CornerCount];
        CornerTriangle.Fill(-1);
        Span<Logical.Vector3>RidgePoints=stackalloc Logical.Vector3[MaximumRidgePoints];
        Span<LogicalScalar>RidgeDepths=stackalloc LogicalScalar[MaximumRidgePoints];
        Span<Logical.Vector3>RidgeNormals=stackalloc Logical.Vector3[MaximumRidgePoints];
        Span<int>RidgeTriangles=stackalloc int[MaximumRidgePoints];
        var RidgeCount=0;
        Span<Logical.Vector3>Polygon=stackalloc Logical.Vector3[3+MaximumPolytopePlanes];
        Span<Logical.Vector3>Clipped=stackalloc Logical.Vector3[3+MaximumPolytopePlanes];
        foreach(int Triangle in this.TriangleCandidates){
            Asset.GetTriangle(Triangle,out var A,out var B,out var C);
            if(!Mesh.Rotation.TryRotate(A,out A)||!Mesh.Rotation.TryRotate(B,out B)||!Mesh.Rotation.TryRotate(C,out C)){continue;}
            A+=Mesh.Position;B+=Mesh.Position;C+=Mesh.Position;
            var Face=FaceToward(A,B,C,Center);
            if(Face.LengthSquared.IsZero){continue;}
            var Highest=LogicalScalar.MinValue;
            var Lowest=LogicalScalar.MaxValue;
            for(var Index=0;Index<CornerCount;Index++){
                var Height=Logical.Vector3.Dot(Corners[Index]-A,Face);
                Heights[Index]=Height;
                if(Height>Highest){Highest=Height;}
                if(Height<Lowest){Lowest=Height;}
            }
            // 面に沿った形状の深さ：形状全体より深い角は、面の向こう側にある。
            LogicalScalar Spread;
            if(IsBox){
                var Thickness=Abs(Logical.Vector3.Dot(AxisR,Face))*Half.R+Abs(Logical.Vector3.Dot(AxisU,Face))*Half.U+Abs(Logical.Vector3.Dot(AxisF,Face))*Half.F;
                Spread=Thickness+Thickness;
            }else{
                Spread=Highest-Lowest;
            }
            var Deepest=-Spread;
            var Parallel=false;
            for(var Plane=0;Plane<PlaneCount&&!Parallel;Plane++){
                if(Abs(Logical.Vector3.Dot(PlaneNormals[Plane],Face))>=SameOrientation){Parallel=true;}
            }
            var CornerOverlap=LogicalScalar.MinValue;
            for(var Index=0;Index<CornerCount;Index++){
                TriangleDepths[Index]=LogicalScalar.MinValue;
                var Height=Heights[Index];
                if(Height>=TriangleHalfThickness+BoxMeshSpeculativeMargin||Height<=Deepest){continue;}
                var Projected=Corners[Index]-Face*Height;
                if(!InsideTriangle(Projected,A,B,C)){continue;}
                var Depth=TriangleHalfThickness-Height;
                // M0124：傾いた面の下に実際に入り込んだ角では、その角を囲む形状の側面が面の側にあるため、その真上の三角形上の点は内部に含まれる。
                // （角から面の法線方向に進んでも、その角で交わる各面の範囲内にとどまる）。一方、
                // 誤った側にある面（その平面が形状中心より上を通る）では、その点はすぐに形状の外へ出る。距離は角の「深さ」と同程度。
                if(!Parallel&&Depth>LogicalScalar.Zero&&Outside(PlaneNormals,PlaneDistances,Projected)>TriangleHalfThickness+Depth/LogicalScalar.FromInt64(2)){continue;}
                TriangleDepths[Index]=Depth;
                if(Depth>CornerOverlap){CornerOverlap=Depth;}
            }
            // 形状の各面を通じた、三角形の形状内部への入り込み（面とほぼ平行な三角形では発生しない）。
            var RidgePlane=-1;
            var RidgeOverlap=LogicalScalar.MaxValue;
            // 形状の面で分離される三角形（接触許容幅を超えるもの）には、入り込んだ角がない。その下にあるように見える角は、
            // 平面を辺の外まで延長した部分の下にあり、形状中心側にあるのは平面が中心より上を通るためだけである（大きなボックスの横にある小さな斜面三角形や、登坂中に傾いたボックスの下など）。予測接触点は残し、面に届く分だけ支える。テストは、稜線の候補となる各三角形と、入り込んだ角を持つ各三角形（1ティックに数個）に対して行う。形状が上に突き出ているだけで接触しない平行三角形には行わない。
            // 接触許容幅以内で面に触れているだけの傾斜三角形にも、入り込んだ角はない。傾いた面の下に実際に入り込んだ角では、その
            // 三角形は近くにある形状のすべての面を越えて内部に達する。平行な三角形では、角を残す（床の三角形の継ぎ目にある角など）。
            // その形状が上に突き出ているだけで接触しない。
            var NoEnteredCorners=false;
            if(!Parallel||CornerOverlap>LogicalScalar.Zero){
                var Separated=false;
                for(var Plane=0;Plane<PlaneCount;Plane++){
                    var Normal=PlaneNormals[Plane];
                    var Reach=PlaneDistances[Plane]-Min3(Logical.Vector3.Dot(Normal,A),Logical.Vector3.Dot(Normal,B),Logical.Vector3.Dot(Normal,C));
                    if(Reach<-TriangleHalfThickness){NoEnteredCorners=true;break;}
                    if(Reach<=LogicalScalar.Zero){Separated=true;}
                    if(Reach<RidgeOverlap){RidgeOverlap=Reach;RidgePlane=Plane;}
                }
                // 面に接するだけの傾斜三角形にも、入り込んだ角はない。傾いた面の下に実際に入り込んだ角では、
                // 三角形が近くにある形状のすべての面を越えて内部に達する。平行な三角形では角を残す（床の三角形の継ぎ目にある角など）。
                if(Separated&&!Parallel){NoEnteredCorners=true;}
                if(Parallel||Separated||NoEnteredCorners){RidgePlane=-1;}
            }
            // どちらの重なりも、点の深さと同様に三角形の半分の厚みを含める。小さい方が、2形状を最も分離しにくい軸を表す。
            if(RidgePlane>=0&&RidgeOverlap+TriangleHalfThickness<CornerOverlap||RidgePlane>=0&&CornerOverlap<=LogicalScalar.Zero){
                // 三角形のうち、形状の他のすべての面の内側にある部分。その頂点が稜線側の面の内側にあれば接触点となり、その面に沿って押し戻す。
                Polygon[0]=A;Polygon[1]=B;Polygon[2]=C;
                var Count=3;
                for(var Plane=0;Plane<PlaneCount&&Count>0;Plane++){
                    if(Plane==RidgePlane){continue;}
                    Count=ClipPolygonToPlane(Polygon[..Count],Clipped,PlaneNormals[Plane],PlaneDistances[Plane]);
                    Clipped[..Count].CopyTo(Polygon);
                }
                // 深さには三角形の半分の厚みも含める。これにより、面にちょうど触れる稜線を落として次の判定で再検出することがない。
                var RidgeNormal=PlaneNormals[RidgePlane];
                var RidgeStart=RidgeCount;
                for(var Index=0;Index<Count&&RidgeCount<MaximumRidgePoints;Index++){
                    var Depth=TriangleHalfThickness+PlaneDistances[RidgePlane]-Logical.Vector3.Dot(RidgeNormal,Polygon[Index]);
                    if(Depth<=LogicalScalar.Zero){continue;}
                    RidgePoints[RidgeCount]=Polygon[Index];
                    RidgeDepths[RidgeCount]=Depth;
                    RidgeNormals[RidgeCount]=-RidgeNormal;
                    RidgeTriangles[RidgeCount++]=Triangle;
                }
                if(RidgeCount>RidgeStart){continue;}
                // 稜線側の重なりが小さくても、接触許容幅を超える深さがない場合、角の重なりも実際の接触ではない。
                NoEnteredCorners=true;
            }
            for(var Index=0;Index<CornerCount;Index++){
                var Depth=TriangleDepths[Index];
                if(Depth==LogicalScalar.MinValue||NoEnteredCorners&&Depth>LogicalScalar.Zero||CornerTriangle[Index]>=0&&Depth<=CornerDepth[Index]){continue;}
                CornerDepth[Index]=Depth;
                CornerTriangle[Index]=Triangle;
                CornerNormal[Index]=Face;
            }
        }
        // すべての候補点。角（角の順）を先にし、次に稜線の点（三角形の順）を並べる。
        var Total=0;
        Span<Logical.Vector3>Points=stackalloc Logical.Vector3[MaximumPolytopeVertices+MaximumRidgePoints];
        Span<LogicalScalar>Depths=stackalloc LogicalScalar[MaximumPolytopeVertices+MaximumRidgePoints];
        Span<Logical.Vector3>Normals=stackalloc Logical.Vector3[MaximumPolytopeVertices+MaximumRidgePoints];
        Span<uint>Features=stackalloc uint[MaximumPolytopeVertices+MaximumRidgePoints];
        for(var Index=0;Index<CornerCount;Index++){
            if(CornerTriangle[Index]<0){continue;}
            Points[Total]=Corners[Index];
            Depths[Total]=CornerDepth[Index];
            Normals[Total]=CornerNormal[Index];
            Features[Total++]=checked((uint)CornerTriangle[Index]);
        }
        for(var Index=0;Index<RidgeCount;Index++){
            Points[Total]=RidgePoints[Index];
            Depths[Total]=RidgeDepths[Index];
            Normals[Total]=RidgeNormals[Index];
            Features[Total++]=checked((uint)RidgeTriangles[Index])|RidgeFeature;
        }
        Span<bool>Used=stackalloc bool[Total];
        Span<Logical.Vector3>Members=stackalloc Logical.Vector3[Total];
        Span<LogicalScalar>MemberDepths=stackalloc LogicalScalar[Total];
        Span<Logical.Vector3>Patch=stackalloc Logical.Vector3[4];
        Span<LogicalScalar>PatchDepths=stackalloc LogicalScalar[4];
        var Before=Patches.Count;
        while(Patches.Count-Before<MaximumContactPatches){
            // どの点も面に入り込んでいない場合は接触なし。許容幅内の点は予測接触点なので、実際に入り込んだパッチと同じ向きにのみ加える。
            var Seed=-1;
            for(var Index=0;Index<Total;Index++){
                if(!Used[Index]&&Depths[Index]>LogicalScalar.Zero&&(Seed<0||Depths[Index]>Depths[Seed])){Seed=Index;}
            }
            if(Seed<0){break;}
            var Normal=Normals[Seed];
            var MemberCount=0;
            for(var Index=0;Index<Total;Index++){
                if(Used[Index]||Logical.Vector3.Dot(Normals[Index],Normal)<SameOrientation){continue;}
                Used[Index]=true;
                if(NearAnEarlierPatch(Patches,Before,Points[Index])){continue;}
                Members[MemberCount]=Points[Index];
                MemberDepths[MemberCount++]=Depths[Index];
            }
            if(MemberCount==0){continue;}
            int Kept;
            if(IsBox){
                Kept=DeepestFour(Members[..MemberCount],MemberDepths[..MemberCount],Patch,PatchDepths);
            }else{
                Kept=SpreadPoints(Members[..MemberCount],MemberDepths[..MemberCount],Patch,PatchDepths);
            }
            // 接触法線は第1形状から第2形状へ向く。面法線はメッシュから形状へ向く。
            Logical.Vector3 選んだ値3;
            if(MeshIsFirst){
                選んだ値3=Normal;
            }else{
                選んだ値3=-Normal;
            }
            Patches.Add(PhysicsContactCandidate.CreatePatch(選んだ値3,Features[Seed],Patch,PatchDepths,Kept)with{SurfaceNormal=Normal});
        }
        return Patches.Count>Before;
    }
    /// <summary>凸多面体の面平面に対する点の外側への距離（超過量の最大値。0以下なら内側）。</summary>
    private static LogicalScalar Outside(ReadOnlySpan<Logical.Vector3>Normals,ReadOnlySpan<LogicalScalar>Distances,Logical.Vector3 Point){
        var Result=LogicalScalar.MinValue;
        for(var Plane=0;Plane<Normals.Length;Plane++){
            var Excess=Logical.Vector3.Dot(Normals[Plane],Point)-Distances[Plane];
            if(Excess>Result){Result=Excess;}
        }
        return Result;
    }
    /// <summary><paramref name="Points"/> のうち最も深い4点（深さが同じなら先の点）を、入力と同じ順に返す。これにより同じ姿勢では同じパッチになる。</summary>
    private static int DeepestFour(ReadOnlySpan<Logical.Vector3>Points,ReadOnlySpan<LogicalScalar>Depths,Span<Logical.Vector3>Patch,Span<LogicalScalar>PatchDepths){
        Span<bool>Taken=stackalloc bool[Points.Length];
        for(var Pick=0;Pick<4;Pick++){
            var Next=-1;
            for(var Index=0;Index<Points.Length;Index++){
                if(!Taken[Index]&&(Next<0||Depths[Index]>Depths[Next])){Next=Index;}
            }
            if(Next<0){break;}
            Taken[Next]=true;
        }
        var Count=0;
        for(var Index=0;Index<Points.Length;Index++){
            if(!Taken[Index]){continue;}
            Patch[Count]=Points[Index];
            PatchDepths[Count++]=Depths[Index];
        }
        return Count;
    }
    /// <summary>平面の内側（法線 · 点 ≤ 距離）にある凸多角形部分を <paramref name="Output"/> に書き込み、頂点数を返す。</summary>
    private static int ClipPolygonToPlane(ReadOnlySpan<Logical.Vector3>Polygon,Span<Logical.Vector3>Output,Logical.Vector3 Normal,LogicalScalar Distance){
        var Count=0;
        for(var Index=0;Index<Polygon.Length;Index++){
            var Current=Polygon[Index];
            var Next=Polygon[(Index+1)%Polygon.Length];
            var CurrentSide=Logical.Vector3.Dot(Normal,Current)-Distance;
            var NextSide=Logical.Vector3.Dot(Normal,Next)-Distance;
            if(CurrentSide<=LogicalScalar.Zero){Output[Count++]=Current;}
            if(CurrentSide<LogicalScalar.Zero&&NextSide>LogicalScalar.Zero||CurrentSide>LogicalScalar.Zero&&NextSide<LogicalScalar.Zero){
                var Fraction=CurrentSide/(CurrentSide-NextSide);
                Output[Count++]=Current+(Next-Current)*Fraction;
            }
        }
        return Count;
    }
    /// <summary>三角形の平面上にある <paramref name="Point"/> が、辺を含めて三角形 ABC の内側にあるか。</summary>
    private static bool InsideTriangle(Logical.Vector3 Point,Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C){
        Logical.Vector3 Normal=Logical.Vector3.Cross(B-A,C-A);
        return Logical.Vector3.Dot(Logical.Vector3.Cross(B-A,Point-A),Normal)>=LogicalScalar.Zero
            &&Logical.Vector3.Dot(Logical.Vector3.Cross(C-B,Point-B),Normal)>=LogicalScalar.Zero
            &&Logical.Vector3.Dot(Logical.Vector3.Cross(A-C,Point-C),Normal)>=LogicalScalar.Zero;
    }
    /// <summary>
    /// <paramref name="Mesh"/> 内で球またはカプセルが貫入している三角形をすべて返す。三角形順に並べ、法線は問い合わせ形状からメッシュへ向ける。床と壁の両方に接する場合など、
    /// キャラクター移動では最深の接触だけではなくすべてが必要になる。
    /// </summary>
    internal int CollectMeshContacts(in PhysicsCollisionShape Query,in PhysicsCollisionShape Mesh,List<PhysicsContactCandidate>Results){
        if(Query.Collider.Shape is not(ColliderShape.Sphere or ColliderShape.Capsule)
            ||Mesh.Asset is not{Kind:PhysicsShapeAssetKind.StaticTriangleMesh}){return 0;}
        return this.CollectMeshContacts(Query,this.CalculateBounds(Query),Mesh,Results,true);
    }
    /// <param name="CullTriangles">
    /// 接触許容幅だけ拡大した問い合わせ境界と交差しない境界を持つ葉ノードの三角形を除外する。接触半径内の三角形には、掃引問い合わせ領域に含まれる点があるため、除外しても結果は変わらない。テストでは <see langword="false"/> と比較する。
    /// </param>
    internal int CollectMeshContacts(in PhysicsCollisionShape Query,in PhysicsAabb WorldBounds,in PhysicsCollisionShape Mesh,
        List<PhysicsContactCandidate>Results,bool CullTriangles,LogicalScalar?WalkableCos=null){
        if(Query.Collider.Shape is not(ColliderShape.Sphere or ColliderShape.Capsule)
            ||Mesh.Asset is not{Kind:PhysicsShapeAssetKind.StaticTriangleMesh}Asset){return 0;}
        if(!TryTransformBoundsToLocal(WorldBounds,Mesh.Position,Mesh.Rotation,out PhysicsAabb LocalBounds)){return 0;}
        this.TriangleCandidates.Clear();
#if CGE_BROWSER_ECS_PROFILING
        long BvhStarted=Browser.BrowserFrameProfile.StartFloorDetail();
#endif
        Asset.QueryTriangles(LocalBounds,this.TriangleCandidates);
#if CGE_BROWSER_ECS_PROFILING
        Browser.BrowserFrameProfile.RecordPhysicsDetail("FloorBisection.MeshBvh",BvhStarted);
        long ContactsStarted=Browser.BrowserFrameProfile.StartFloorDetail();
#endif
        Logical.Vector3 Slack=new(TriangleCullSlack,TriangleCullSlack,TriangleCullSlack);
        PhysicsAabb CullBounds=new(LocalBounds.Min-Slack,LocalBounds.Max+Slack);
        // 焼き込み済みのメッシュでは、接触で使う面法線を頂点から直接求められる。
        var MinimumSupport=WalkableCos.GetValueOrDefault();
        var FilterSupport=MinimumSupport>LogicalScalar.Zero&&Mesh.Position==default
            &&Mesh.Rotation==LogicalQuaternion.Identity;
        int Start=Results.Count;
        CapsuleTriangleQuery CapsuleQuery=default;
        foreach(int Triangle in this.TriangleCandidates){
            Asset.GetTriangle(Triangle,out Logical.Vector3 A,out Logical.Vector3 B,out Logical.Vector3 C);
            if(CullTriangles&&!TriangleTouches(CullBounds,A,B,C)){continue;}
            if(FilterSupport&&(A.U!=B.U||A.U!=C.U)
                &&this.IsTooSteep(Asset,Triangle,A,B,C,MinimumSupport)){
                continue;
            }
            bool Hit;
            PhysicsContactCandidate Contact;
            if(Query.Collider.Shape==ColliderShape.Sphere){
                Hit=TrySphereTriangleContact(Query,Mesh,A,B,C,false,checked((uint)Triangle),out Contact);
            }else{
                Hit=TryCapsuleTriangleContact(Query,Mesh,A,B,C,false,checked((uint)Triangle),ref CapsuleQuery,out Contact);
            }
            if(Hit){Results.Add(Contact);}
        }
#if CGE_BROWSER_ECS_PROFILING
        Browser.BrowserFrameProfile.RecordPhysicsDetail("FloorBisection.MeshContacts",ContactsStarted);
#endif
        return Results.Count-Start;
    }
    /// <summary>床探索の区間で、歩行を支える接触が下方の水平面だけで決まるかを検査する。</summary>
    internal bool HasOnlyHorizontalSupport(in PhysicsCollisionShape Mesh,in PhysicsAabb SweptBounds,
        LogicalScalar HighestPlane,LogicalScalar WalkableCos){
        if(Mesh.Asset is not{Kind:PhysicsShapeAssetKind.StaticTriangleMesh}Asset){
#if CGE_BROWSER_ECS_PROFILING
            Browser.BrowserFrameProfile.RecordPhysicsEvent("FloorSupport.NonTriangleMesh");
#endif
            return false;
        }
        if(Mesh.Rotation!=LogicalQuaternion.Identity){
#if CGE_BROWSER_ECS_PROFILING
            Browser.BrowserFrameProfile.RecordPhysicsEvent("FloorSupport.RotatedMesh");
#endif
            return false;
        }
        PhysicsAabb Local=new(SweptBounds.Min-Mesh.Position,SweptBounds.Max-Mesh.Position);
        this.TriangleCandidates.Clear();
        Asset.QueryTriangles(Local,this.TriangleCandidates);
        Logical.Vector3 Slack=new(TriangleCullSlack,TriangleCullSlack,TriangleCullSlack);
        PhysicsAabb Cull=new(Local.Min-Slack,Local.Max+Slack);
        foreach(int Index in this.TriangleCandidates){
            Asset.GetTriangle(Index,out var A,out var B,out var C);
            if(!TriangleTouches(Cull,A,B,C)){continue;}
            if(A.U==B.U&&A.U==C.U&&A.U+Mesh.Position.U<HighestPlane){continue;}
            // どちらを向けても歩行不可の面は、床の高さを変えない。
            if(!this.IsTooSteep(Asset,Index,A,B,C,WalkableCos)){
#if CGE_BROWSER_ECS_PROFILING
                Browser.BrowserFrameProfile.RecordPhysicsEvent(A.U==B.U&&A.U==C.U?"FloorSupport.HorizontalFaceTooHigh":"FloorSupport.PossibleSlopedFace");
#endif
                return false;
            }
        }
        return true;
    }
    // 床の二分探索では、カプセルの高さが変わっても不変メッシュの同じ面の傾斜を使用する。
    private bool IsTooSteep(PhysicsShapeAsset Asset,int Triangle,in Logical.Vector3 A,in Logical.Vector3 B,in Logical.Vector3 C,LogicalScalar WalkableCos){
        ref var Face=ref this.GetLocalMeshFace(Asset,Triangle,A,B,C);
        return Face.TryGetUnitNormal(out var Unit)&&Abs(Unit.U)<WalkableCos;
    }
    // アセット内の3頂点だけで決まる辺・面法線を共有する。正規化は元の判定で必要になった時点で行う。
    private ref MeshFace GetLocalMeshFace(PhysicsShapeAsset Asset,int Triangle,in Logical.Vector3 A,in Logical.Vector3 B,in Logical.Vector3 C){
        var Faces=this.LocalMeshFaces??=new MeshFace[128];
        ref var Entry=ref Faces[HashCode.Combine(Asset,Triangle)&(Faces.Length-1)];
        if(Entry.Asset!=Asset||Entry.Triangle!=Triangle){Entry=MeshFace.Create(Asset,Triangle,A,B,C);}
        return ref Entry;
    }
    /// <summary>
    /// 光線が静的三角形メッシュに最初に当たる点(両面。三角形の向きは問わない)。光線はワールドの座標で、メッシュの置き場所
    /// (<see cref="PhysicsCollisionShape.Position"/>・<see cref="PhysicsCollisionShape.Rotation"/>)でメッシュのローカルへ移して判定する。
    /// <paramref name="Normal"/>は当たった三角形の面の法線で、光線に向いた側(ワールド)。メッシュの外接ボックスではなく三角形そのものに当たるので、
    /// 坂や穴のある形でも正確。
    /// </summary>
    internal bool TryRaycastMesh(in PhysicsRay Ray,in PhysicsCollisionShape Mesh,
        ref PhysicsShapeAsset.MeshRayFilter.DirectionCache DirectionCache,out LogicalScalar Distance,out Logical.Vector3 Normal){
        Distance=default;
        Normal=default;
        if(Mesh.Asset is not{Kind:PhysicsShapeAssetKind.StaticTriangleMesh}Asset){return false;}
        LogicalQuaternion Inverse=Mesh.Rotation.Conjugate();
        if(!Inverse.TryRotate(Ray.Origin-Mesh.Position,out Logical.Vector3 Origin)||!Inverse.TryRotate(Ray.Direction,out Logical.Vector3 Direction)){return false;}
        Logical.Vector3 End=Origin+Direction*Ray.MaxDistance;
        PhysicsAabb Bounds=new(
            new Logical.Vector3(Min3(Origin.R,End.R,End.R),Min3(Origin.U,End.U,End.U),Min3(Origin.F,End.F,End.F)),
            new Logical.Vector3(Max3(Origin.R,End.R,End.R),Max3(Origin.U,End.U,End.U),Max3(Origin.F,End.F,End.F)));
        this.TriangleCandidates.Clear();
#if CGE_BROWSER_ECS_PROFILING
        var TraversalStarted=Browser.BrowserFrameProfile.StartPhysicsDetail();
#endif
        var Filter=new PhysicsShapeAsset.MeshRayFilter(Origin,Direction,Ray.MaxDistance,ref DirectionCache);
        Asset.QueryTriangles(Bounds,this.TriangleCandidates,Filter);
#if CGE_BROWSER_ECS_PROFILING
        Browser.BrowserFrameProfile.RecordPhysicsDetail("Raycast.MeshBvh",TraversalStarted);
        Browser.BrowserFrameProfile.RecordPhysicsEvent("Raycast.TriangleCandidates",this.TriangleCandidates.Count);
        var TrianglesStarted=Browser.BrowserFrameProfile.StartPhysicsDetail();
#endif
        bool Found=false;
        LogicalScalar Best=Ray.MaxDistance;
        Logical.Vector3 BestNormal=default;
        foreach(int Triangle in this.TriangleCandidates){
            Asset.GetTriangle(Triangle,out Logical.Vector3 A,out Logical.Vector3 B,out Logical.Vector3 C);
            // Möller–Trumbore。行列式が0なら光線は三角形と平行。
            Logical.Vector3 Edge1=B-A;
            Logical.Vector3 Edge2=C-A;
            Logical.Vector3 P=Logical.Vector3.Cross(Direction,Edge2);
            LogicalScalar Determinant=Logical.Vector3.Dot(Edge1,P);
            if(Determinant.IsZero){continue;}
            Logical.Vector3 ToOrigin=Origin-A;
            LogicalScalar U=Logical.Vector3.Dot(ToOrigin,P)/Determinant;
            if(U<LogicalScalar.Zero||U>LogicalScalar.One){continue;}
            Logical.Vector3 Q=Logical.Vector3.Cross(ToOrigin,Edge1);
            LogicalScalar V=Logical.Vector3.Dot(Direction,Q)/Determinant;
            if(V<LogicalScalar.Zero||U+V>LogicalScalar.One){continue;}
            LogicalScalar T=Logical.Vector3.Dot(Edge2,Q)/Determinant;
            if(T<LogicalScalar.Zero||T>Best||(Found&&T==Best)){continue;}
            Logical.Vector3 Face=Logical.Vector3.Cross(Edge1,Edge2);
            if(!Face.TryNormalize(out Face)){continue;}
            Found=true;
            Best=T;
            if(Logical.Vector3.Dot(Face,Direction)>LogicalScalar.Zero){
                BestNormal=-Face;
            }else{
                BestNormal=Face;
            }
        }
#if CGE_BROWSER_ECS_PROFILING
        Browser.BrowserFrameProfile.RecordPhysicsDetail("Raycast.Triangles",TrianglesStarted);
#endif
        if(!Found||!Mesh.Rotation.TryRotate(BestNormal,out Normal)){return false;}
        Distance=Best;
        return true;
    }
    internal static bool TriangleTouches(in PhysicsAabb Bounds,Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C)=>
        Max3(A.R,B.R,C.R)>=Bounds.Min.R&&Min3(A.R,B.R,C.R)<=Bounds.Max.R
        &&Max3(A.U,B.U,C.U)>=Bounds.Min.U&&Min3(A.U,B.U,C.U)<=Bounds.Max.U
        &&Max3(A.F,B.F,C.F)>=Bounds.Min.F&&Min3(A.F,B.F,C.F)<=Bounds.Max.F;
    private static LogicalScalar Max3(LogicalScalar A,LogicalScalar B,LogicalScalar C){
        LogicalScalar Result;
        if(A>B){
            Result=A;
        }else{
            Result=B;
        }
        if(Result>C){
            return Result;
        }else{
            return C;
        }
    }
    private static LogicalScalar Min3(LogicalScalar A,LogicalScalar B,LogicalScalar C){
        LogicalScalar Result;
        if(A<B){
            Result=A;
        }else{
            Result=B;
        }
        if(Result<C){
            return Result;
        }else{
            return C;
        }
    }
    private struct CapsuleTriangleQuery{
        internal LogicalScalar Radius;
        internal Logical.Vector3 Center;
        internal Logical.Vector3 Axis;
        internal Logical.Vector3 Bottom;
        internal Logical.Vector3 Top;
        internal bool HasShape;
        internal bool HasEndpoints;
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE && !CGE_FIXED_64
        internal LogicalScalar BoundsRadiusSquared;
#endif
    }
    /// <summary>カプセルと三角形の接触を閉形式で求める。カプセルの線分と三角形の最近接点を使う。線分が三角形を貫通する場合は、カプセル中心側へ向く面法線に沿って押し出し、線分の両端がともに面の外へ出る深さを確保する。</summary>
    private bool TryCapsuleTriangleContact(
        in PhysicsCollisionShape Capsule,in PhysicsCollisionShape Mesh,
        Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,bool MeshIsFirst,uint Feature,
        ref CapsuleTriangleQuery Query,out PhysicsContactCandidate Contact){
        Contact=default;
        // カプセルの幾何は候補三角形をまたいで共通。必要になった時点で従来と同じ順序で計算する。
        if(!Query.HasShape){
            if(!LogicalScalar.TryAdd(Capsule.Collider.Radius,TriangleHalfThickness,out Query.Radius)
                ||!TryColliderCenter(Capsule,out Query.Center)
                ||!Capsule.Rotation.TryRotate(new Logical.Vector3(LogicalScalar.Zero,Capsule.Collider.HalfHeight,LogicalScalar.Zero),out Query.Axis)){return false;}
            Query.HasShape=true;
        }
        if(!Mesh.Rotation.TryRotate(A,out A)||!Mesh.Rotation.TryRotate(B,out B)||!Mesh.Rotation.TryRotate(C,out C)){return false;}
        A+=Mesh.Position;B+=Mesh.Position;C+=Mesh.Position;
        if(!Query.HasEndpoints){
            Query.Bottom=Query.Center-Query.Axis;
            Query.Top=Query.Center+Query.Axis;
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE && !CGE_FIXED_64
            if(Query.Radius>LogicalScalar.Zero&&LogicalScalar.TryAdd(Query.Radius,CapsuleBoundsMargin,out var PaddedRadius)){
                LogicalScalar.TryMultiply(PaddedRadius,PaddedRadius,out Query.BoundsRadiusSquared);
            }
#endif
            Query.HasEndpoints=true;
        }
        var Bottom=Query.Bottom;
        var Top=Query.Top;
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE && !CGE_FIXED_64
        if(CapsuleTriangleBoundsSeparated(Bottom,Top,A,B,C,Query.BoundsRadiusSquared)){return false;}
#endif
        MeshFace Transformed=default;
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        try{
#endif
            ref var Geometry=ref Transformed;
            var 恒等変換か=false;
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
            // 恒等変換ではアセットの頂点と全ビットが一致する。
            if(Mesh.Position==default&&Mesh.Rotation==LogicalQuaternion.Identity&&Mesh.Asset is{}Asset){
                Geometry=ref this.GetLocalMeshFace(Asset,checked((int)Feature),A,B,C);
                恒等変換か=true;
            }
#endif
            if(!恒等変換か){
                Transformed=MeshFace.Create(null,0,A,B,C);
            }
            var Crossing=ClosestSegmentTriangle(Bottom,Top,A,B,C,ref Geometry,out var OnSegment,out var OnTriangle);
            return TryCapsuleTerrainCandidate(Bottom,Top,Query.Center,A,B,C,Query.Radius,MeshIsFirst,Feature,Crossing,
                OnSegment,OnTriangle,ref Geometry,false,out Contact);
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        }catch(OverflowException){
            var Crossing=TriangleGeometry.WideClosestSegment(Bottom,Top,A,B,C,out var OnSegment,out var OnTriangle);
            return TryCapsuleTerrainCandidate(Bottom,Top,Query.Center,A,B,C,Query.Radius,MeshIsFirst,Feature,Crossing,
                OnSegment,OnTriangle,ref Transformed,true,out Contact);
        }
#endif
    }
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE && !CGE_FIXED_64
    // 軸線と三角形を包む箱の距離は、実際の形状間距離の下限。接触の許容幅と丸めの余裕を足した半径を
    // 厳密に超えるときだけ省く。差や二乗を表せない場合は詳細判定へ進む。
    private static bool CapsuleTriangleBoundsSeparated(in Logical.Vector3 Bottom,in Logical.Vector3 Top,
        in Logical.Vector3 A,in Logical.Vector3 B,in Logical.Vector3 C,LogicalScalar RadiusSquared)=>
        RadiusSquared>LogicalScalar.Zero
        &&TrySquareBoundsGap(Bottom.R,Top.R,A.R,B.R,C.R,out var R)
        &&TrySquareBoundsGap(Bottom.U,Top.U,A.U,B.U,C.U,out var U)
        &&TrySquareBoundsGap(Bottom.F,Top.F,A.F,B.F,C.F,out var F)
        &&LogicalScalar.TryAdd(R,U,out var RU)&&LogicalScalar.TryAdd(RU,F,out var Sum)&&Sum>RadiusSquared;
    private static bool TrySquareBoundsGap(LogicalScalar Start,LogicalScalar End,
        LogicalScalar A,LogicalScalar B,LogicalScalar C,out LogicalScalar Square){
        Square=LogicalScalar.Zero;
        var LineMin=Min(Start,End);
        var LineMax=Max(Start,End);
        var TriangleMin=Min3(A,B,C);
        var TriangleMax=Max3(A,B,C);
        if(LineMax<TriangleMin){
            return LogicalScalar.TrySubtract(TriangleMin,LineMax,out var Gap)&&LogicalScalar.TryMultiply(Gap,Gap,out Square);
        }
        if(TriangleMax<LineMin){
            return LogicalScalar.TrySubtract(LineMin,TriangleMax,out var Gap)&&LogicalScalar.TryMultiply(Gap,Gap,out Square);
        }
        return true;
    }
#endif
    private static bool TryCapsuleTerrainCandidate(Logical.Vector3 Bottom,Logical.Vector3 Top,Logical.Vector3 Center,
        Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,LogicalScalar Radius,bool MeshIsFirst,uint Feature,bool Crossing,
        Logical.Vector3 OnSegment,Logical.Vector3 OnTriangle,ref MeshFace Geometry,bool Wide,out PhysicsContactCandidate Contact){
#if CGE_BROWSER_ECS_PROFILING
        using var Profile=Browser.BrowserFrameProfile.MeasureFloorDetail("FloorBisection.ContactFinalize");
#endif
        Contact=default;
        var Delta=OnTriangle-OnSegment;
        var UseFace=Crossing||Delta==Logical.Vector3.Zero;
        Logical.Vector3 Normal=default;
        LogicalScalar Penetration=default;
        if(!UseFace&&!TrySpherePointContact(Delta,Radius,out Normal,out Penetration,out _)){return false;}
        Logical.Vector3 SurfaceNormal;
        if(Wide){
            SurfaceNormal=FaceToward(A,B,C,Center);
        }else if(Geometry.TryGetUnitNormal(out var UnitFace)){
            SurfaceNormal=OrientFace(UnitFace,Center-A);
        }else{
            SurfaceNormal=Logical.Vector3.Zero;
        }
        if(UseFace){
            if(SurfaceNormal==Logical.Vector3.Zero){return false;}
            LogicalScalar BottomHeight=Logical.Vector3.Dot(SurfaceNormal,Bottom-A);
            LogicalScalar TopHeight=Logical.Vector3.Dot(SurfaceNormal,Top-A);
            Normal=-SurfaceNormal;
            if(!LogicalScalar.TrySubtract(Radius,Min(BottomHeight,TopHeight),out Penetration)){return false;}
        }
        if(MeshIsFirst){Normal=-Normal;}
        Contact=new PhysicsContactCandidate(OnTriangle,Normal,Penetration,Feature){SurfaceNormal=SurfaceNormal};
        return true;
    }
    /// <summary>線分 PQ と三角形 ABC の最近接点を求める。線分が三角形を横切る場合は true を返す。</summary>
    internal static bool ClosestSegmentTriangle(
        Logical.Vector3 P,Logical.Vector3 Q,Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,
        out Logical.Vector3 OnSegment,out Logical.Vector3 OnTriangle){
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        try{
#endif
            var Geometry=MeshFace.Create(null,0,A,B,C);
            return ClosestSegmentTriangle(P,Q,A,B,C,ref Geometry,out OnSegment,out OnTriangle);
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        }catch(OverflowException){
            return TriangleGeometry.WideClosestSegment(P,Q,A,B,C,out OnSegment,out OnTriangle);
        }
#endif
    }
    private static bool ClosestSegmentTriangle(
        Logical.Vector3 P,Logical.Vector3 Q,Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,
        ref MeshFace Geometry,out Logical.Vector3 OnSegment,out Logical.Vector3 OnTriangle){
#if CGE_BROWSER_ECS_PROFILING
        using var Profile=Browser.BrowserFrameProfile.MeasureFloorDetail("FloorBisection.ClosestPoint");
#endif
        var AB=Geometry.AB;
        var AC=Geometry.AC;
        var Face=Geometry.Normal;
        LogicalScalar PHeight=Logical.Vector3.Dot(Face,P-A);
        LogicalScalar QHeight=Logical.Vector3.Dot(Face,Q-A);
        bool OppositeSides=PHeight<=LogicalScalar.Zero&&QHeight>=LogicalScalar.Zero||PHeight>=LogicalScalar.Zero&&QHeight<=LogicalScalar.Zero;
        if(OppositeSides&&PHeight!=QHeight){
            Logical.Vector3 Crossing=P+(Q-P)*(PHeight/(PHeight-QHeight));
            if(Logical.Vector3.Dot(Face,Logical.Vector3.Cross(AB,Crossing-A))>=LogicalScalar.Zero
                &&Logical.Vector3.Dot(Face,Logical.Vector3.Cross(C-B,Crossing-B))>=LogicalScalar.Zero
                &&Logical.Vector3.Dot(Face,Logical.Vector3.Cross(A-C,Crossing-C))>=LogicalScalar.Zero){
                OnSegment=Crossing;
                OnTriangle=Crossing;
                return true;
            }
        }
        OnSegment=P;
        OnTriangle=Geometry.ClosestEndpoint(P,A,B,C);
        LogicalScalar Best=(OnTriangle-OnSegment).LengthSquared;
        Consider(Q,Geometry.ClosestEndpoint(Q,A,B,C),ref Best,ref OnSegment,ref OnTriangle);
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        // 平面に近い端点の真上または真下に接触候補があれば、どの辺上の点でも距離を縮められない。
        // 線分が平面をまたぐ場合や端からはみ出す場合は、引き続き各辺を調べる。
        if(P.R==Q.R&&P.F==Q.F&&A.U==B.U&&A.U==C.U
            &&OnSegment.R==OnTriangle.R&&OnSegment.F==OnTriangle.F
            &&(A.U<=P.U&&A.U<=Q.U&&OnSegment.U==Min(P.U,Q.U)
                ||A.U>=P.U&&A.U>=Q.U&&OnSegment.U==Max(P.U,Q.U))){
            return false;
        }
#endif
        Logical.Vector3 D=Q-P;
        LogicalScalar LengthSquared=D.LengthSquared;
        Geometry.CompareEdges(P,D,LengthSquared,A,B,C,ref Best,ref OnSegment,ref OnTriangle);
        return false;
    }
    private static void Consider(Logical.Vector3 Segment,Logical.Vector3 Triangle,ref LogicalScalar Best,ref Logical.Vector3 OnSegment,ref Logical.Vector3 OnTriangle){
        LogicalScalar Candidate=(Triangle-Segment).LengthSquared;
        if(Candidate<Best){
            Best=Candidate;
            OnSegment=Segment;
            OnTriangle=Triangle;
        }
    }
    /// <summary>線分 P1Q1 と P2Q2 の最近接点を求める（Ericson, Real-Time Collision Detection 5.1.9）。</summary>
    internal static void ClosestSegmentSegment(
        Logical.Vector3 P1,Logical.Vector3 Q1,Logical.Vector3 P2,Logical.Vector3 Q2,
        out Logical.Vector3 First,out Logical.Vector3 Second){
        Logical.Vector3 D1=Q1-P1;
        var Squared=D1.LengthSquared;
        ClosestSegmentSegment(P1,D1,Squared,P2,new SegmentEdge(D1,Squared,Q2-P2),out First,out Second);
    }
    private static void ClosestSegmentSegment(
        Logical.Vector3 P1,Logical.Vector3 D1,LogicalScalar A,Logical.Vector3 P2,in SegmentEdge Edge,
        out Logical.Vector3 First,out Logical.Vector3 Second){
        Logical.Vector3 D2=Edge.Direction;
        Logical.Vector3 R=P1-P2;
        LogicalScalar E=Edge.LengthSquared;
        LogicalScalar F=Logical.Vector3.Dot(D2,R);
        LogicalScalar S;
        LogicalScalar T;
        if(A.IsZero&&E.IsZero){
            S=LogicalScalar.Zero;
            T=LogicalScalar.Zero;
        }else if(A.IsZero){
            S=LogicalScalar.Zero;
            T=ClampSegmentRatio(F,E);
        }else{
            LogicalScalar Cd=Logical.Vector3.Dot(D1,R);
            if(E.IsZero){
                T=LogicalScalar.Zero;
                S=ClampSegmentRatio(-Cd,A);
            }else{
                LogicalScalar Bd=Edge.DirectionDot;
                LogicalScalar Denominator=Edge.Denominator;
                if(Denominator.IsZero){
                    S=LogicalScalar.Zero;
                }else{
                    S=ClampSegmentRatio(Bd*F-Cd*E,Denominator);
                }
                T=(Bd*S+F)/E;
                if(T<LogicalScalar.Zero){
                    T=LogicalScalar.Zero;
                    S=ClampSegmentRatio(-Cd,A);
                }else if(T>LogicalScalar.One){
                    T=LogicalScalar.One;
                    S=ClampSegmentRatio(Bd-Cd,A);
                }
            }
        }
        First=P1+D1*S;
        Second=P2+D2*T;
    }
    private static LogicalScalar ClampSegmentRatio(LogicalScalar Numerator,LogicalScalar Denominator){
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        // 正の分母が1以上なら商は表現範囲に収まり、区間外の結果は丸めにかかわらず同じ端点になる。
        if(Denominator>=LogicalScalar.One){
            if(Numerator<=LogicalScalar.Zero){return LogicalScalar.Zero;}
            if(Numerator>=Denominator){return LogicalScalar.One;}
        }
#endif
        var Value=Numerator/Denominator;
        if(Value<LogicalScalar.Zero){
            return LogicalScalar.Zero;
        }else if(Value>LogicalScalar.One){
            return LogicalScalar.One;
        }else{
            return Value;
        }
    }
    private static bool TryBoxBoxContact(
        in PhysicsCollisionShape First,in PhysicsCollisionShape Second,
        out PhysicsContactCandidate Contact){
        Contact=default;
        Span<Logical.Vector3>FirstAxes=stackalloc Logical.Vector3[3];
        Span<Logical.Vector3>SecondAxes=stackalloc Logical.Vector3[3];
        if(!TryAxes(First.Rotation,FirstAxes)||!TryAxes(Second.Rotation,SecondAxes)
            ||!TryColliderCenter(First,out Logical.Vector3 FirstCenter)
            ||!TryColliderCenter(Second,out Logical.Vector3 SecondCenter)){return false;}
        Logical.Vector3 Delta=SecondCenter-FirstCenter;
        LogicalScalar Minimum=LogicalScalar.MaxValue;
        Logical.Vector3 Best=default;
        uint Feature=0;
        uint CandidateFeature=0;
        for(int Index=0;Index<3;Index++){
            if(!TestObbAxis(First,Second,FirstAxes,SecondAxes,Delta,FirstAxes[Index],CandidateFeature++,ref Minimum,ref Best,ref Feature)){return false;}
        }
        for(int Index=0;Index<3;Index++){
            if(!TestObbAxis(First,Second,FirstAxes,SecondAxes,Delta,SecondAxes[Index],CandidateFeature++,ref Minimum,ref Best,ref Feature)){return false;}
        }
        for(int FirstIndex=0;FirstIndex<3;FirstIndex++){
            for(int SecondIndex=0;SecondIndex<3;SecondIndex++){
                Logical.Vector3 Axis=Logical.Vector3.Cross(FirstAxes[FirstIndex],SecondAxes[SecondIndex]);
                if(Axis.LengthSquared<=EpaTolerance*EpaTolerance){CandidateFeature++;continue;}
                if(!TestObbAxis(First,Second,FirstAxes,SecondAxes,Delta,Axis,CandidateFeature++,ref Minimum,ref Best,ref Feature)){return false;}
            }
        }
        if(Best.LengthSquared.IsZero){return false;}
        if(Logical.Vector3.Dot(Best,Delta)<LogicalScalar.Zero){Best=-Best;}
        return TryBuildBoxPatch(
            First,Second,FirstAxes,SecondAxes,FirstCenter,SecondCenter,Best,Minimum,Feature,out Contact);
    }
    private static bool TryBuildBoxPatch(
        in PhysicsCollisionShape First,in PhysicsCollisionShape Second,
        Span<Logical.Vector3>FirstAxes,Span<Logical.Vector3>SecondAxes,
        Logical.Vector3 FirstCenter,Logical.Vector3 SecondCenter,
        Logical.Vector3 Normal,LogicalScalar Minimum,uint Feature,
        out PhysicsContactCandidate Contact){
        Contact=default;
        if(Feature>=6){
            ShapeProxy FirstProxy=new(First);
            ShapeProxy SecondProxy=new(Second);
            Logical.Vector3 Position=(FirstProxy.Support(Normal)+SecondProxy.Support(-Normal))/LogicalScalar.FromInt64(2);
            Contact=new PhysicsContactCandidate(Position,Normal,Minimum,Feature);
            return true;
        }
        bool ReferenceIsFirst=Feature<3;
        int ReferenceAxis=checked((int)(Feature%3));
        Span<Logical.Vector3>ReferenceAxes;
        if(ReferenceIsFirst){
            ReferenceAxes=FirstAxes;
        }else{
            ReferenceAxes=SecondAxes;
        }
        Span<Logical.Vector3>IncidentAxes;
        if(ReferenceIsFirst){
            IncidentAxes=SecondAxes;
        }else{
            IncidentAxes=FirstAxes;
        }
        Logical.Vector3 ReferenceCenter;
        if(ReferenceIsFirst){
            ReferenceCenter=FirstCenter;
        }else{
            ReferenceCenter=SecondCenter;
        }
        Logical.Vector3 IncidentCenter;
        if(ReferenceIsFirst){
            IncidentCenter=SecondCenter;
        }else{
            IncidentCenter=FirstCenter;
        }
        Logical.Vector3 ReferenceExtents;
        if(ReferenceIsFirst){
            ReferenceExtents=First.Collider.HalfExtents;
        }else{
            ReferenceExtents=Second.Collider.HalfExtents;
        }
        Logical.Vector3 IncidentExtents;
        if(ReferenceIsFirst){
            IncidentExtents=Second.Collider.HalfExtents;
        }else{
            IncidentExtents=First.Collider.HalfExtents;
        }
        Logical.Vector3 ReferenceNormal;
        if(ReferenceIsFirst){
            ReferenceNormal=Normal;
        }else{
            ReferenceNormal=-Normal;
        }
        LogicalScalar ReferenceExtent=GetAxis(ReferenceExtents,ReferenceAxis);
        LogicalScalar ReferenceSign;
        if(Logical.Vector3.Dot(ReferenceAxes[ReferenceAxis],ReferenceNormal)>=LogicalScalar.Zero){
            ReferenceSign=LogicalScalar.One;
        }else{
            ReferenceSign=-LogicalScalar.One;
        }
        Logical.Vector3 ReferenceFaceCenter=ReferenceCenter+ReferenceAxes[ReferenceAxis]*(ReferenceExtent*ReferenceSign);
        int IncidentAxis=0;
        LogicalScalar Alignment=Abs(Logical.Vector3.Dot(IncidentAxes[0],ReferenceNormal));
        for(int Axis=1;Axis<3;Axis++){
            LogicalScalar Candidate=Abs(Logical.Vector3.Dot(IncidentAxes[Axis],ReferenceNormal));
            if(Candidate>Alignment){Alignment=Candidate;IncidentAxis=Axis;}
        }
        LogicalScalar IncidentSign;
        if(Logical.Vector3.Dot(IncidentAxes[IncidentAxis],ReferenceNormal)>LogicalScalar.Zero){
            IncidentSign=-LogicalScalar.One;
        }else{
            IncidentSign=LogicalScalar.One;
        }
        Logical.Vector3 IncidentFaceCenter=IncidentCenter
            +IncidentAxes[IncidentAxis]*(GetAxis(IncidentExtents,IncidentAxis)*IncidentSign);
        int IncidentSide0=(IncidentAxis+1)%3;
        int IncidentSide1=(IncidentAxis+2)%3;
        Logical.Vector3 IncidentOffset0=IncidentAxes[IncidentSide0]*GetAxis(IncidentExtents,IncidentSide0);
        Logical.Vector3 IncidentOffset1=IncidentAxes[IncidentSide1]*GetAxis(IncidentExtents,IncidentSide1);
        Span<Logical.Vector3>PolygonA=stackalloc Logical.Vector3[8];
        Span<Logical.Vector3>PolygonB=stackalloc Logical.Vector3[8];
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
        Span<Logical.Vector3>Points=stackalloc Logical.Vector3[4];
        Span<LogicalScalar>Penetrations=stackalloc LogicalScalar[4];
        int PointCount=0;
        for(int Index=0;Index<Count&&PointCount<4;Index++){
            LogicalScalar Separation=Logical.Vector3.Dot(PolygonA[Index]-ReferenceFaceCenter,ReferenceNormal);
            if(Separation>EpaTolerance){continue;}
            Logical.Vector3 Point=PolygonA[Index]-ReferenceNormal*(Separation/LogicalScalar.FromInt64(2));
            bool Duplicate=false;
            for(int Existing=0;Existing<PointCount;Existing++){
                if((Points[Existing]-Point).LengthSquared<=EpaTolerance*EpaTolerance){Duplicate=true;break;}
            }
            if(Duplicate){continue;}
            Points[PointCount]=Point;
            Penetrations[PointCount]=Max(EpaTolerance,-Separation);
            PointCount++;
        }
        if(PointCount==0){
            Contact=new PhysicsContactCandidate(
                (FirstCenter+SecondCenter)/LogicalScalar.FromInt64(2),Normal,Minimum,Feature);
            return true;
        }
        Contact=PhysicsContactCandidate.CreatePatch(Normal,Feature,Points,Penetrations,PointCount);
        return true;
    }
    private static int ClipPolygon(
        Span<Logical.Vector3>Input,int Count,Span<Logical.Vector3>Output,
        Logical.Vector3 PlaneCenter,Logical.Vector3 PlaneNormal,LogicalScalar Limit){
        if(Count==0){return 0;}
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
            if(CurrentInside){Output[OutputCount++]=Current;}
            Previous=Current;
            PreviousDistance=CurrentDistance;
            PreviousInside=CurrentInside;
        }
        return OutputCount;
    }
    private static LogicalScalar GetAxis(Logical.Vector3 Value,int Axis)=>Axis switch{
        0=>Value.R,1=>Value.U,2=>Value.F,_=>throw new ArgumentOutOfRangeException(nameof(Axis)),
    };
    private static bool TestObbAxis(
        in PhysicsCollisionShape First,in PhysicsCollisionShape Second,
        Span<Logical.Vector3>FirstAxes,Span<Logical.Vector3>SecondAxes,Logical.Vector3 Delta,
        Logical.Vector3 Axis,uint CandidateFeature,
        ref LogicalScalar Minimum,ref Logical.Vector3 Best,ref uint Feature){
        if(!Axis.TryNormalize(out Logical.Vector3 Unit)){return true;}
        LogicalScalar FirstRadius=ProjectionRadius(First.Collider.HalfExtents,FirstAxes,Unit);
        LogicalScalar SecondRadius=ProjectionRadius(Second.Collider.HalfExtents,SecondAxes,Unit);
        LogicalScalar Overlap=FirstRadius+SecondRadius-Abs(Logical.Vector3.Dot(Delta,Unit));
        if(Overlap<=LogicalScalar.Zero){return false;}
        if(Overlap<Minimum){
            Minimum=Overlap;
            Best=Unit;
            Feature=CandidateFeature;
        }
        return true;
    }
    private static LogicalScalar ProjectionRadius(
        Logical.Vector3 HalfExtents,Span<Logical.Vector3>Axes,Logical.Vector3 Axis)=>
        HalfExtents.R*Abs(Logical.Vector3.Dot(Axes[0],Axis))
        +HalfExtents.U*Abs(Logical.Vector3.Dot(Axes[1],Axis))
        +HalfExtents.F*Abs(Logical.Vector3.Dot(Axes[2],Axis));
    internal static bool TrySweepSphere(in PhysicsRay CenterRay,Logical.Vector3 Displacement,LogicalScalar MovingRadius,in PhysicsCollisionShape Target,
        out LogicalScalar Distance,out Logical.Vector3 OutwardNormal,out bool Tangent){
        if(TryColliderCenter(Target,out var Center)){
            return TrySweepSphere(CenterRay,Displacement,MovingRadius,Center,Target.Collider.Radius,out Distance,out OutwardNormal,out Tangent);
        }
        Distance=default;
        OutwardNormal=default;
        Tangent=false;
        return false;
    }
    internal List<int>FindTerrainSweepTriangles(PhysicsShapeAsset Mesh,Logical.Vector3 Center,LogicalScalar Reach){
        this.TriangleCandidates.Clear();
        Mesh.QueryTriangles(PhysicsAabb.FromCenterHalfExtents(Center,new(Reach,Reach,Reach)),this.TriangleCandidates);
        return this.TriangleCandidates;
    }
    internal static bool TrySweepSphereBox(Logical.Vector3 Center,Logical.Vector3 Delta,LogicalScalar Radius,
        in PhysicsCollisionShape Box,out LogicalScalar Time,out Logical.Vector3 Point,out Logical.Vector3 Normal){
        Time=default;
        Point=Normal=default;
        if(!TryColliderCenter(Box,out var BoxCenter)){return false;}
        var Inverse=Box.Rotation.Conjugate();
        if(!Inverse.TryRotate(Center-BoxCenter,out var Start)||!Inverse.TryRotate(Delta,out var Step)
            ||!TrySweepSphereLocalBox(Start,Step,Radius,Box.Collider.HalfExtents,out Time,out var Closest,out var Outward)
            ||!Box.Rotation.TryRotate(Closest,out var Surface)||!Box.Rotation.TryRotate(Outward,out Normal)){return false;}
        Point=BoxCenter+Surface;
        return true;
    }
    internal static bool TrySweepSphereLocalBox(Logical.Vector3 Start,Logical.Vector3 Step,LogicalScalar Radius,Logical.Vector3 Half,
        out LogicalScalar Time,out Logical.Vector3 Point,out Logical.Vector3 Normal){
        Time=default;
        Point=Normal=default;
        var Closest=ClosestPointOnBox(Start,Half);
        if(!TrySweepVector(Start-Closest,out var Gap,out var Outward)||Gap.IsZero){return false;}
        if(Gap<=Radius){
            if(Logical.Vector3.Dot(Step,Outward)>=LogicalScalar.Zero){return false;}
        }else{
            // 箱の面を横切る時刻で区切ると、球の中心と最近点との差は区間ごとに直線になる。
            Span<LogicalScalar>Times=stackalloc LogicalScalar[8];
            Times[0]=LogicalScalar.Zero;
            Times[1]=LogicalScalar.One;
            var Count=2;
            var End=Start+Step;
            AddBoundary(Times,ref Count,Start.R,End.R,Step.R,-Half.R);
            AddBoundary(Times,ref Count,Start.R,End.R,Step.R,Half.R);
            AddBoundary(Times,ref Count,Start.U,End.U,Step.U,-Half.U);
            AddBoundary(Times,ref Count,Start.U,End.U,Step.U,Half.U);
            AddBoundary(Times,ref Count,Start.F,End.F,Step.F,-Half.F);
            AddBoundary(Times,ref Count,Start.F,End.F,Step.F,Half.F);
            Times[..Count].Sort(static(A,B)=>{int 選んだ値;
            if(A<B){
                選んだ値=-1;
            }else if(A>B){
                選んだ値=1;
            }else{
                選んだ値=0;
            }
            return 選んだ値;});
            var Offset=Start-Closest;
            var Hit=false;
            for(var Index=1;Index<Count;Index++){
                var From=Times[Index-1];
                var To=Times[Index];
                if(From==To){continue;}
                var AtEnd=Start+Step*To;
                var EndOffset=AtEnd-ClosestPointOnBox(AtEnd,Half);
                var Span=EndOffset-Offset;
                if(TrySweepVector(Span,out var Length,out var Direction)&&!Length.IsZero
                    &&TrySweepSphere(new(Offset,Direction,Length),Span,Radius,default,default,
                        out var Travel,out var CandidateNormal,out var Tangent)&&!Tangent){
                    Time=From+(To-From)*(Travel/Length);
                    Closest=ClosestPointOnBox(Start+Step*Time,Half);
                    Outward=CandidateNormal;
                    Hit=true;
                    break;
                }
                Offset=EndOffset;
            }
            if(!Hit){return false;}
        }
        Point=Closest;
        Normal=Outward;
        return true;
        static void AddBoundary(Span<LogicalScalar>Times,ref int Count,LogicalScalar Start,LogicalScalar End,LogicalScalar Step,LogicalScalar Plane){
            if(Plane>Min(Start,End)&&Plane<Max(Start,End)){Times[Count++]=(Plane-Start)/Step;}
        }
    }
    private static Logical.Vector3 ClosestPointOnBox(Logical.Vector3 Local,Logical.Vector3 Half)=>new(
        Clamp(Local.R,-Half.R,Half.R),Clamp(Local.U,-Half.U,Half.U),Clamp(Local.F,-Half.F,Half.F));
    internal static bool TryBoxDistance(Logical.Vector3 Center,Logical.Vector3 Half,out LogicalScalar Distance,
        out Logical.Vector3 Point,out Logical.Vector3 Normal){
        Point=ClosestPointOnBox(Center,Half);
        if(!TrySweepVector(Center-Point,out Distance,out Normal)){return false;}
        if(Center==Point){
            Normal=NearestBoxFace(Center,Half,out var Depth);
            Point+=Normal*Depth;
        }
        return true;
    }
    private static Logical.Vector3 NearestBoxFace(Logical.Vector3 Local,Logical.Vector3 Half,out LogicalScalar Depth){
        var FaceDistance=new Logical.Vector3(Half.R-Abs(Local.R),Half.U-Abs(Local.U),Half.F-Abs(Local.F));
        Depth=Min(FaceDistance.R,Min(FaceDistance.U,FaceDistance.F));
        if(Depth==FaceDistance.R){if(Local.R>=LogicalScalar.Zero){
            return Logical.Vector3.UnitR;
        }else{
            return-Logical.Vector3.UnitR;
        }}
        if(Depth==FaceDistance.U){if(Local.U>=LogicalScalar.Zero){
            return Logical.Vector3.UnitU;
        }else{
            return-Logical.Vector3.UnitU;
        }}
        if(Local.F>=LogicalScalar.Zero){
            return Logical.Vector3.UnitF;
        }else{
            return-Logical.Vector3.UnitF;
        }
    }
    internal bool TrySweepLinearTerrain(PhysicsShapeAsset Mesh,Logical.Vector3 Center,Logical.Vector3 Delta,LogicalScalar Radius,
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
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        try{
#endif
            var Winding=Logical.Vector3.Cross(B-A,C-A);
            return OnTriangleSide(A,B,Point,Winding)&&OnTriangleSide(B,C,Point,Winding)&&OnTriangleSide(C,A,Point,Winding);
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        }catch(OverflowException){
            return TriangleGeometry.WideContainsFaceProjection(Point,A,B,C);
        }
#endif
    }
    private static bool OnTriangleSide(Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 Point,Logical.Vector3 Winding)=>
        Logical.Vector3.Dot(Logical.Vector3.Cross(B-A,Point-A),Winding)>=LogicalScalar.Zero;
    private static bool TrySweepVector(Logical.Vector3 Value,out LogicalScalar Length,out Logical.Vector3 Direction){
        var Success=Space<LogicalScalar>.TryLengthAndDirection<ProfileScalarMath>(new(Value.R,Value.U,Value.F),out Length,out var Unit);
        Direction=new(Unit.R,Unit.U,Unit.F);
        return Success;
    }
    internal static bool TryTerrainDistance(PhysicsShapeAsset Mesh,List<int>Triangles,Logical.Vector3 Center,
        out LogicalScalar Distance,out Logical.Vector3 Point,out Logical.Vector3 Outward){
        Distance=default;
        Point=default;
        Outward=default;
        var Feature=int.MaxValue;
        foreach(var Triangle in Triangles){
            Mesh.GetTriangle(Triangle,out var A,out var B,out var C);
            if(!TryTriangleDistance(Center,A,B,C,out var Length,out var Closest,out var Normal)
                ||Feature!=int.MaxValue&&(Length>Distance||Length==Distance&&Triangle>=Feature)){continue;}
            Feature=Triangle;
            Distance=Length;
            Point=Closest;
            Outward=Normal;
        }
        return Feature!=int.MaxValue;
    }
    internal static bool TryTriangleDistance(Logical.Vector3 Center,Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,
        out LogicalScalar Distance,out Logical.Vector3 Point,out Logical.Vector3 Outward){
        Point=ClosestPointOnTriangle(Center,A,B,C);
        if(!TrySweepVector(Center-Point,out Distance,out Outward)){return false;}
        if(Distance.IsZero){Outward=FaceToward(A,B,C,Center);}
        return Outward!=default;
    }
    internal static bool TrySweepSphere(in PhysicsRay CenterRay,Logical.Vector3 Displacement,LogicalScalar MovingRadius,
        Logical.Vector3 Center,LogicalScalar TargetRadius,out LogicalScalar Distance,out Logical.Vector3 OutwardNormal,out bool Tangent){
        Tangent=false;
        try{
            if(TrySweepSphereAtStoragePrecision(CenterRay,MovingRadius,Center,TargetRadius,out Distance,out OutwardNormal)is{}Hit){return Hit;}
        }catch(OverflowException){
            // 計算自体が格納範囲を超えた場合も、元の座標から判定し直す。
        }
        return TrySweepSphereWide(CenterRay,Displacement,MovingRadius,Center,TargetRadius,out Distance,out OutwardNormal,out Tangent);
    }
    // null は判定境界が丸め幅内、または保存型で計算できなかった場合。
    private static bool?TrySweepSphereAtStoragePrecision(in PhysicsRay CenterRay,LogicalScalar MovingRadius,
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
                if(HalfChord>=Radius-HalfChord){Width*=3;}else{Width+=Width*(Radius/HalfChord);}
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
    /// <summary>向きの成分が負なら値の符号を反転する（支持点の計算用）。</summary>
    private static LogicalScalar 向きの符号を付ける(LogicalScalar 向き,LogicalScalar 値){
        if(向き>=LogicalScalar.Zero){
            return 値;
        }else{
            return-値;
        }
    }
    private static bool IsSweepBoundary(LogicalScalar Difference,LogicalScalar Width)=>!Width.IsZero&&Abs(Difference)<=Width;
#if CGE_NUMERIC_FLOAT || CGE_NUMERIC_DOUBLE
    private static readonly LogicalScalar SphereSweepQuantum=default;
#else
    private static readonly LogicalScalar SphereSweepQuantum=球の掃引の刻み();
    private static LogicalScalar 球の掃引の刻み(){
        if(ProfileScalarMath.TryCreateFixedInteger(WideFixedInteger.One,out var Unit)){
            return Unit;
        }else{
            return default;
        }
    }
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
        if(!TryColliderCenter(First,out Logical.Vector3 FirstCenter)||!TryColliderCenter(Second,out Logical.Vector3 SecondCenter)){return false;}
        if(ProfileScalarMath.UsesQ96_96){
            var Pair=CreateFixedSpherePair(FirstCenter,First.Collider.Radius,SecondCenter,Second.Collider.Radius);
            var FixedStatus=FixedSphereContact.Evaluate(Pair,out var Result,out var Precision,out var FixedArithmetic,out var Reason);
            return TryGetFixedSphereCandidate(FixedStatus,Result,Precision,FixedArithmetic,Reason,out Contact);
        }
        var Status=Physics<LogicalScalar>.EvaluateSpheres<ProfileScalarMath>(
            new(FirstCenter.R,FirstCenter.U,FirstCenter.F),new(First.Collider.Radius),
            new(SecondCenter.R,SecondCenter.U,SecondCenter.F),new(Second.Collider.Radius),
            out var SphereContact,out var Arithmetic);
        if(Status!=SphereContactStatus.Overlapping){return false;}
        SphereContactPrecisionReason?選んだ値;
        if(Arithmetic==SphereContactArithmetic.Storage){
            選んだ値=SphereContactPrecisionReason.StorageProfile;
        }else{
            選んだ値=SphereContactPrecisionReason.StorageNeedsWiderArithmetic;
        }
        Contact=new PhysicsContactCandidate(
            new(SphereContact.Point.R,SphereContact.Point.U,SphereContact.Point.F),
            new(SphereContact.Normal.R,SphereContact.Normal.U,SphereContact.Normal.F),SphereContact.Penetration,0){
                SphereArithmetic=Arithmetic,
                SpherePrecisionReason=選んだ値,
            };
        return true;
    }
    internal static FixedSphereContact.Pair CreateFixedSpherePair(Logical.Vector3 First,LogicalScalar FirstRadius,
        Logical.Vector3 Second,LogicalScalar SecondRadius)=>new(
            new(ProfileScalarMath.ToQ96_96(First.R),ProfileScalarMath.ToQ96_96(First.U),ProfileScalarMath.ToQ96_96(First.F)),
            new(ProfileScalarMath.ToQ96_96(FirstRadius)),
            new(ProfileScalarMath.ToQ96_96(Second.R),ProfileScalarMath.ToQ96_96(Second.U),ProfileScalarMath.ToQ96_96(Second.F)),
            new(ProfileScalarMath.ToQ96_96(SecondRadius)));
    internal static bool TryGetFixedSphereCandidate(SphereContactStatus Status,
        in Physics<FixedScalar<Q96_96>>.Contact Result,FixedSphereContactPrecision Precision,SphereContactArithmetic Arithmetic,
        SphereContactPrecisionReason Reason,out PhysicsContactCandidate Contact){
        Contact=default;
        if(Status!=SphereContactStatus.Overlapping){return false;}
        SphereContactArithmetic?選んだ値2;
        if(Precision==FixedSphereContactPrecision.Q64_64){
            選んだ値2=SphereContactArithmetic.LocalQ64_64;
        }else{
            選んだ値2=Arithmetic;
        }
        Contact=new PhysicsContactCandidate(
            new(ProfileScalarMath.FromQ96_96(Result.Point.R),ProfileScalarMath.FromQ96_96(Result.Point.U),ProfileScalarMath.FromQ96_96(Result.Point.F)),
            new(ProfileScalarMath.FromQ96_96(Result.Normal.R),ProfileScalarMath.FromQ96_96(Result.Normal.U),ProfileScalarMath.FromQ96_96(Result.Normal.F)),
            ProfileScalarMath.FromQ96_96(Result.Penetration),0){
                SphereArithmetic=選んだ値2,
                SpherePrecisionReason=Reason,
                RetainHighSpherePrecision=Precision==FixedSphereContactPrecision.Q96_96,
            };
        return true;
    }
    private static bool TrySphereBoxContact(
        in PhysicsCollisionShape Sphere,in PhysicsCollisionShape Box,bool Reverse,
        out PhysicsContactCandidate Contact){
        Contact=default;
        if(!TryColliderCenter(Sphere,out Logical.Vector3 SphereCenter)||!TryColliderCenter(Box,out Logical.Vector3 BoxCenter)){return false;}
        LogicalQuaternion Inverse=Box.Rotation.Conjugate();
        if(!Inverse.TryRotate(SphereCenter-BoxCenter,out Logical.Vector3 Local)){return false;}
        var Closest=ClosestPointOnBox(Local,Box.Collider.HalfExtents);
        Logical.Vector3 DeltaLocal=Closest-Local;
        Logical.Vector3 LocalNormal;
        LogicalScalar Penetration;
        var Arithmetic=SphereContactArithmetic.Storage;
        if(DeltaLocal==Logical.Vector3.Zero){
            LocalNormal=NearestBoxFace(Local,Box.Collider.HalfExtents,out var Depth);
            if(!LogicalScalar.TryAdd(Sphere.Collider.Radius,Depth,out Penetration)){return false;}
            Closest=Local+LocalNormal*Depth;
        }else if(!TrySpherePointContact(DeltaLocal,Sphere.Collider.Radius,out LocalNormal,out Penetration,out Arithmetic)){return false;}
        if(!Box.Rotation.TryRotate(LocalNormal,out Logical.Vector3 Normal)
            ||!Box.Rotation.TryRotate(Closest,out Logical.Vector3 RotatedClosest)){return false;}
        if(Reverse){Normal=-Normal;}
        Contact=new PhysicsContactCandidate(BoxCenter+RotatedClosest,Normal,Penetration,0){
            SphereArithmetic=Arithmetic,
            SpherePrecisionReason=SpherePointPrecisionReason(Arithmetic),
        };
        return true;
    }
    private static SphereContactPrecisionReason SpherePointPrecisionReason(SphereContactArithmetic Arithmetic)=>Arithmetic switch{
        SphereContactArithmetic.LocalQ64_64=>SphereContactPrecisionReason.ExactLocalGeometry,
        SphereContactArithmetic.WideFixed=>SphereContactPrecisionReason.StorageNeedsWiderArithmetic,
        _=>SphereContactPrecisionReason.StorageProfile,
    };
    // 最近点までの差が1軸だけなら、距離はその成分の絶対値になる。
    // 局所精度への変換に失敗した場合は、格納精度の距離判定に戻す。
    private static bool TrySpherePointLocalAxis(Logical.Vector3 Delta,LogicalScalar Radius,
        out Logical.Vector3 Normal,out LogicalScalar Penetration){
        Normal=default;
        Penetration=default;
        LogicalScalar Offset;
        Logical.Vector3 Axis;
        if(Delta.U.IsZero&&Delta.F.IsZero){Offset=Delta.R;Axis=Logical.Vector3.UnitR;}else if(Delta.R.IsZero&&Delta.F.IsZero){Offset=Delta.U;Axis=Logical.Vector3.UnitU;}else if(Delta.R.IsZero&&Delta.U.IsZero){Offset=Delta.F;Axis=Logical.Vector3.UnitF;}else{return false;}
        if(!ProfileScalarMath.ToQ96_96(Offset).TryConvertExactly<Q64_64>(out var Distance)
            ||!ProfileScalarMath.ToQ96_96(Radius).TryConvertExactly<Q64_64>(out var LocalRadius)){return false;}
        bool Negative=Fixed128.Compare(Distance,Fixed128.Zero)<0;
        if(Negative&&!Fixed128.TrySubtract(Fixed128.Zero,Distance,out Distance)){return false;}
        if(Fixed128.Compare(Distance,LocalRadius)>=0){return true;}
        if(!Fixed128.TrySubtract(LocalRadius,Distance,out var Depth)
            ||!Depth.TryConvertExactly<Q96_96>(out var WideDepth)){return false;}
        if(Negative){
            Normal=-Axis;
        }else{
            Normal=Axis;
        }
        Penetration=ProfileScalarMath.FromQ96_96(WideDepth);
        return true;
    }
    private static bool TrySpherePointLocalOblique(Logical.Vector3 Delta,LogicalScalar Radius,
        out Logical.Vector3 Normal,out LogicalScalar Penetration){
        Normal=default;
        Penetration=default;
        if(!ProfileScalarMath.ToQ96_96(Delta.R).TryConvertExactly<Q64_64>(out var R)
            ||!ProfileScalarMath.ToQ96_96(Delta.U).TryConvertExactly<Q64_64>(out var U)
            ||!ProfileScalarMath.ToQ96_96(Delta.F).TryConvertExactly<Q64_64>(out var F)
            ||!ProfileScalarMath.ToQ96_96(Radius).TryConvertExactly<Q64_64>(out var LocalRadius)){return false;}
        // 各成分の小数部が32ビット以内なら、その平方は64ビットの小数部で丸めずに表せる。
        if((uint)(R.Raw.Low|U.Raw.Low|F.Raw.Low)!=0
            ||!Fixed128.TryMultiply(R,R,out var RR)||!Fixed128.TryMultiply(U,U,out var UU)||!Fixed128.TryMultiply(F,F,out var FF)
            ||!Fixed128.TryAdd(RR,UU,out var RU)||!Fixed128.TryAdd(RU,FF,out var Squared)
            ||!Fixed128.TrySquareRoot(Squared,out var Distance)||Distance==Fixed128.Zero
            ||(uint)Distance.Raw.Low!=0||!Fixed128.TryMultiply(Distance,Distance,out var Check)||Check!=Squared){
            return false;
        }
        if(Fixed128.Compare(Distance,LocalRadius)>=0){return true;}
        if(!Fixed128.TrySubtract(LocalRadius,Distance,out var Depth)
            ||!Depth.TryConvertExactly<Q96_96>(out var WideDepth)
            ||!Distance.TryConvertExactly<Q96_96>(out var WideDistance)){return false;}
        // 正規化には丸めがあり得るので、法線は格納精度で求める。
        Normal=Delta/ProfileScalarMath.FromQ96_96(WideDistance);
        Penetration=ProfileScalarMath.FromQ96_96(WideDepth);
        return true;
    }
    // 3 成分の二乗と半径の二乗はそれぞれ最大半量子丸められる。
    private static readonly LogicalScalar SpherePointSquareUncertainty=2*SphereSweepQuantum;
    // Delta は球の中心から形状上の最近点へ向く。最近点と中心が一致するときは呼び出し側で面を選ぶ。
    private static bool TrySpherePointContact(Logical.Vector3 Delta,LogicalScalar Radius,
        out Logical.Vector3 Normal,out LogicalScalar Penetration,out SphereContactArithmetic Arithmetic){
        Normal=default;
        Penetration=default;
        Arithmetic=SphereContactArithmetic.Storage;
        if(ProfileScalarMath.UsesQ96_96&&(TrySpherePointLocalAxis(Delta,Radius,out Normal,out Penetration)
            ||TrySpherePointLocalOblique(Delta,Radius,out Normal,out Penetration))){
            Arithmetic=SphereContactArithmetic.LocalQ64_64;
            return!Penetration.IsZero;
        }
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
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        Arithmetic=SphereContactArithmetic.WideFixed;
#endif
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
            ||!Mesh.Rotation.TryRotate(A,out A)||!Mesh.Rotation.TryRotate(B,out B)||!Mesh.Rotation.TryRotate(C,out C)){return false;}
        A+=Mesh.Position;B+=Mesh.Position;C+=Mesh.Position;
        Logical.Vector3 Closest=ClosestPointOnTriangle(Center,A,B,C);
        Logical.Vector3 Delta=Closest-Center;
        Logical.Vector3 Normal;
        Logical.Vector3 SurfaceNormal;
        LogicalScalar Penetration;
        var Arithmetic=SphereContactArithmetic.Storage;
        if(Delta==Logical.Vector3.Zero){
            SurfaceNormal=FaceToward(A,B,C,Center,out var OnPlane);
            if(SurfaceNormal==Logical.Vector3.Zero){return false;}
            if(OnPlane){
                Normal=SurfaceNormal;
            }else{
                Normal=-SurfaceNormal;
            }
            Penetration=Radius;
        }else if(!TrySpherePointContact(Delta,Radius,out Normal,out Penetration,out Arithmetic)){return false;}else{SurfaceNormal=FaceToward(A,B,C,Center);}
        if(MeshIsFirst){Normal=-Normal;}
        Contact=new PhysicsContactCandidate(Closest,Normal,Penetration,Feature){
            SurfaceNormal=SurfaceNormal,
            SphereArithmetic=Arithmetic,
            SpherePrecisionReason=SpherePointPrecisionReason(Arithmetic),
        };
        return true;
    }
    /// <summary>点 <paramref name="Point"/> 側を向く三角形 ABC の単位面法線。三角形が退化している場合はゼロ。</summary>
    private static Logical.Vector3 FaceToward(Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,Logical.Vector3 Point)=>
        FaceToward(A,B,C,Point,out _);
    private static Logical.Vector3 FaceToward(Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,Logical.Vector3 Point,out bool OnPlane){
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        try{
#endif
            OnPlane=false;
            if(!Logical.Vector3.Cross(B-A,C-A).TryNormalize(out Logical.Vector3 Face)){return Logical.Vector3.Zero;}
            var Side=Logical.Vector3.Dot(Face,Point-A);
            OnPlane=Side.IsZero;
            if(Side<LogicalScalar.Zero){
                return-Face;
            }else{
                return Face;
            }
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        }catch(OverflowException){return TriangleGeometry.WideFaceToward(A,B,C,Point,out OnPlane);}
#endif
    }
    private static Logical.Vector3 OrientFace(Logical.Vector3 UnitFace,Logical.Vector3 Offset){
        if(Logical.Vector3.Dot(UnitFace,Offset)>=LogicalScalar.Zero){
            return UnitFace;
        }else{
            return-UnitFace;
        }
    }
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
        if(D1<=LogicalScalar.Zero&&D2<=LogicalScalar.Zero){return A;}
        Logical.Vector3 BP=Point-B;
        Projection.FromB.Evaluate(AB,AC,BP,ProjectionVertices.B,ref Projection.ValidVertices,out var D3,out var D4);
        if(D3>=LogicalScalar.Zero&&D4<=D3){return B;}
        LogicalScalar VC=D1*D4-D3*D2;
        if(VC<=LogicalScalar.Zero&&D1>=LogicalScalar.Zero&&D3<=LogicalScalar.Zero){
            LogicalScalar V=D1/(D1-D3);
            return A+AB*V;
        }
        Logical.Vector3 CP=Point-C;
        Projection.FromC.Evaluate(AB,AC,CP,ProjectionVertices.C,ref Projection.ValidVertices,out var D5,out var D6);
        if(D6>=LogicalScalar.Zero&&D5<=D6){return C;}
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
        if(DivideFaceWeightsDirectly){return A+AB*(VB/AreaSum)+AC*(VC/AreaSum);}
        LogicalScalar Denominator=LogicalScalar.One/AreaSum;
        if(Denominator.IsZero){return A+AB*(VB/AreaSum)+AC*(VC/AreaSum);}
        LogicalScalar FaceV=VB*Denominator;
        LogicalScalar FaceW=VC*Denominator;
        return A+AB*FaceV+AC*FaceW;
    }
    private static bool TryAxes(LogicalQuaternion Rotation,Span<Logical.Vector3>Axes)=>
        Rotation.TryRotate(Logical.Vector3.UnitR,out Axes[0])
        &&Rotation.TryRotate(Logical.Vector3.UnitU,out Axes[1])
        &&Rotation.TryRotate(Logical.Vector3.UnitF,out Axes[2]);
    internal static bool TryColliderCenter(in PhysicsCollisionShape Shape,out Logical.Vector3 Center){
        Center=Shape.Position;
        if(!Shape.Rotation.TryRotate(Shape.Collider.Center,out Logical.Vector3 Rotated)){return false;}
        Center+=Rotated;
        return true;
    }
    private static bool TryConvexContact(ShapeProxy First,ShapeProxy Second,uint FeatureId,out PhysicsContactCandidate Contact){
        Contact=default;
        Span<SupportPoint>Simplex=stackalloc SupportPoint[4];
        int Count=0;
        Logical.Vector3 Direction=Second.Center-First.Center;
        if(Direction.LengthSquared.IsZero){Direction=Logical.Vector3.UnitR;}
        SupportPoint Initial=Support(First,Second,Direction);
        Simplex[Count++]=Initial;
        Direction=-Initial.Difference;
        for(int Iteration=0;Iteration<GjkIterations;Iteration++){
            if(Direction.LengthSquared.IsZero){
                Direction=ChoosePerpendicular(Simplex[Count-1].Difference);
            }
            SupportPoint Next=Support(First,Second,Direction);
            if(Logical.Vector3.Dot(Next.Difference,Direction)<LogicalScalar.Zero){return false;}
            Simplex[Count++]=Next;
            if(UpdateSimplex(Simplex,ref Count,ref Direction)){
                return TryEpa(First,Second,Simplex,Count,FeatureId,out Contact)
                    ||TryFallbackPenetration(First,Second,FeatureId,out Contact);
            }
        }
        return false;
    }
    private static bool TryFallbackPenetration(
        ShapeProxy First,ShapeProxy Second,uint FeatureId,out PhysicsContactCandidate Contact){
        Contact=default;
        Logical.Vector3 Normal=Second.Center-First.Center;
        if(!Normal.TryNormalize(out Normal)){Normal=Logical.Vector3.UnitU;}
        Logical.Vector3 FirstPoint=First.Support(Normal);
        Logical.Vector3 SecondPoint=Second.Support(-Normal);
        LogicalScalar Penetration=Logical.Vector3.Dot(FirstPoint-SecondPoint,Normal);
        if(Penetration<=LogicalScalar.Zero){return false;}
        Contact=new PhysicsContactCandidate(
            (FirstPoint+SecondPoint)/LogicalScalar.FromInt64(2),Normal,Penetration,FeatureId);
        return true;
    }
    private static bool UpdateSimplex(Span<SupportPoint>Simplex,ref int Count,ref Logical.Vector3 Direction){
        return Count switch{
            2=>UpdateLine(Simplex,ref Count,ref Direction),
            3=>UpdateTriangle(Simplex,ref Count,ref Direction),
            4=>UpdateTetrahedron(Simplex,ref Count,ref Direction),
            _=>false,
        };
    }
    private static bool UpdateLine(Span<SupportPoint>Simplex,ref int Count,ref Logical.Vector3 Direction){
        SupportPoint A=Simplex[Count-1];
        SupportPoint B=Simplex[Count-2];
        Logical.Vector3 AO=-A.Difference;
        Logical.Vector3 AB=B.Difference-A.Difference;
        if(Logical.Vector3.Dot(AB,AO)>LogicalScalar.Zero){
            Direction=Logical.Vector3.Cross(Logical.Vector3.Cross(AB,AO),AB);
            if(Direction.LengthSquared.IsZero){Direction=ChoosePerpendicular(AB);}
            Simplex[0]=B;
            Simplex[1]=A;
            Count=2;
        }else{
            Simplex[0]=A;
            Count=1;
            Direction=AO;
        }
        return false;
    }
    private static bool UpdateTriangle(Span<SupportPoint>Simplex,ref int Count,ref Logical.Vector3 Direction){
        SupportPoint A=Simplex[Count-1];
        SupportPoint B=Simplex[Count-2];
        SupportPoint C=Simplex[Count-3];
        Logical.Vector3 AO=-A.Difference;
        Logical.Vector3 AB=B.Difference-A.Difference;
        Logical.Vector3 AC=C.Difference-A.Difference;
        Logical.Vector3 ABC=Logical.Vector3.Cross(AB,AC);
        if(Logical.Vector3.Dot(Logical.Vector3.Cross(ABC,AC),AO)>LogicalScalar.Zero){
            if(Logical.Vector3.Dot(AC,AO)>LogicalScalar.Zero){
                Simplex[0]=C;
                Simplex[1]=A;
                Count=2;
                Direction=Logical.Vector3.Cross(Logical.Vector3.Cross(AC,AO),AC);
            }else{
                Simplex[0]=B;
                Simplex[1]=A;
                Count=2;
                return UpdateLine(Simplex,ref Count,ref Direction);
            }
            return false;
        }
        if(Logical.Vector3.Dot(Logical.Vector3.Cross(AB,ABC),AO)>LogicalScalar.Zero){
            Simplex[0]=B;
            Simplex[1]=A;
            Count=2;
            return UpdateLine(Simplex,ref Count,ref Direction);
        }
        if(Logical.Vector3.Dot(ABC,AO)>LogicalScalar.Zero){
            Simplex[0]=C;
            Simplex[1]=B;
            Simplex[2]=A;
            Direction=ABC;
        }else{
            Simplex[0]=B;
            Simplex[1]=C;
            Simplex[2]=A;
            Direction=-ABC;
        }
        Count=3;
        return false;
    }
    private static bool UpdateTetrahedron(Span<SupportPoint>Simplex,ref int Count,ref Logical.Vector3 Direction){
        SupportPoint A=Simplex[3];
        SupportPoint B=Simplex[2];
        SupportPoint C=Simplex[1];
        SupportPoint D=Simplex[0];
        Logical.Vector3 AO=-A.Difference;
        if(IsOutsideFace(A,B,C,D,AO,out Logical.Vector3 Normal)){
            Simplex[0]=C;Simplex[1]=B;Simplex[2]=A;Count=3;Direction=Normal;return false;
        }
        if(IsOutsideFace(A,C,D,B,AO,out Normal)){
            Simplex[0]=D;Simplex[1]=C;Simplex[2]=A;Count=3;Direction=Normal;return false;
        }
        if(IsOutsideFace(A,D,B,C,AO,out Normal)){
            Simplex[0]=B;Simplex[1]=D;Simplex[2]=A;Count=3;Direction=Normal;return false;
        }
        return true;
    }
    private static bool IsOutsideFace(
        SupportPoint A,SupportPoint B,SupportPoint C,SupportPoint Opposite,
        Logical.Vector3 AO,out Logical.Vector3 Normal){
        Normal=Logical.Vector3.Cross(B.Difference-A.Difference,C.Difference-A.Difference);
        if(Logical.Vector3.Dot(Normal,Opposite.Difference-A.Difference)>LogicalScalar.Zero){Normal=-Normal;}
        return Logical.Vector3.Dot(Normal,AO)>LogicalScalar.Zero;
    }
    private static bool TryEpa(
        ShapeProxy First,ShapeProxy Second,Span<SupportPoint>Simplex,int SimplexCount,uint FeatureId,
        out PhysicsContactCandidate Contact){
        Contact=default;
        if(SimplexCount<4){return false;}
        Span<SupportPoint>Vertices=stackalloc SupportPoint[MaximumEpaVertices];
        for(int Index=0;Index<4;Index++){Vertices[Index]=Simplex[Index];}
        int VertexCount=4;
        Span<EpaFace>Faces=stackalloc EpaFace[MaximumEpaFaces];
        int FaceCount=0;
        if(!TryAppendFace(Vertices,Faces,ref FaceCount,0,1,2)
            ||!TryAppendFace(Vertices,Faces,ref FaceCount,0,3,1)
            ||!TryAppendFace(Vertices,Faces,ref FaceCount,0,2,3)
            ||!TryAppendFace(Vertices,Faces,ref FaceCount,1,3,2)){return false;}
        Span<EpaEdge>Edges=stackalloc EpaEdge[MaximumEpaFaces*3];
        for(int Iteration=0;Iteration<EpaIterations;Iteration++){
            int Closest=-1;
            for(int Index=0;Index<FaceCount;Index++){
                if(!Faces[Index].Active){continue;}
                if(Closest<0||Faces[Index].Distance<Faces[Closest].Distance){Closest=Index;}
            }
            if(Closest<0){return false;}
            EpaFace Face=Faces[Closest];
            SupportPoint Point=Support(First,Second,Face.Normal);
            LogicalScalar Projection=Logical.Vector3.Dot(Point.Difference,Face.Normal);
            if(Projection-Face.Distance<=EpaTolerance||VertexCount==MaximumEpaVertices){
                Logical.Vector3 Normal=Face.Normal;
                Logical.Vector3 CenterDelta=Second.Center-First.Center;
                if(Logical.Vector3.Dot(Normal,CenterDelta)<LogicalScalar.Zero){Normal=-Normal;}
                Logical.Vector3 Position=(Vertices[Face.A].First+Vertices[Face.A].Second
                    +Vertices[Face.B].First+Vertices[Face.B].Second
                    +Vertices[Face.C].First+Vertices[Face.C].Second)/LogicalScalar.FromInt64(6);
                Contact=new PhysicsContactCandidate(Position,Normal,Max(Face.Distance,EpaTolerance),FeatureId);
                return true;
            }
            int NewVertex=VertexCount++;
            Vertices[NewVertex]=Point;
            int EdgeCount=0;
            for(int Index=0;Index<FaceCount;Index++){
                EpaFace Candidate=Faces[Index];
                if(!Candidate.Active){continue;}
                if(Logical.Vector3.Dot(Candidate.Normal,Point.Difference-Vertices[Candidate.A].Difference)<=EpaTolerance){continue;}
                Faces[Index]=Candidate with{Active=false};
                AddBoundaryEdge(Edges,ref EdgeCount,Candidate.A,Candidate.B);
                AddBoundaryEdge(Edges,ref EdgeCount,Candidate.B,Candidate.C);
                AddBoundaryEdge(Edges,ref EdgeCount,Candidate.C,Candidate.A);
            }
            for(int Index=0;Index<EdgeCount;Index++){
                if(FaceCount==Faces.Length||!TryAppendFace(Vertices,Faces,ref FaceCount,Edges[Index].A,Edges[Index].B,NewVertex)){return false;}
            }
        }
        return false;
    }
    private static bool TryAppendFace(Span<SupportPoint>Vertices,Span<EpaFace>Faces,ref int Count,int A,int B,int C){
        Logical.Vector3 AB=Vertices[B].Difference-Vertices[A].Difference;
        Logical.Vector3 AC=Vertices[C].Difference-Vertices[A].Difference;
        Logical.Vector3 Normal=Logical.Vector3.Cross(AB,AC);
        if(!Normal.TryNormalize(out Normal)){return false;}
        LogicalScalar Distance=Logical.Vector3.Dot(Normal,Vertices[A].Difference);
        if(Distance<LogicalScalar.Zero){
            (B,C)=(C,B);
            Normal=-Normal;
            Distance=-Distance;
        }
        Faces[Count++]=new EpaFace(A,B,C,Normal,Distance,true);
        return true;
    }
    private static void AddBoundaryEdge(Span<EpaEdge>Edges,ref int Count,int A,int B){
        for(int Index=0;Index<Count;Index++){
            if(Edges[Index].A==B&&Edges[Index].B==A){
                Edges[Index]=Edges[--Count];
                return;
            }
        }
        if(Count<Edges.Length){Edges[Count++]=new EpaEdge(A,B);}
    }
    private static SupportPoint Support(ShapeProxy First,ShapeProxy Second,Logical.Vector3 Direction){
        Logical.Vector3 FirstPoint=First.Support(Direction);
        Logical.Vector3 SecondPoint=Second.Support(-Direction);
        return new SupportPoint(FirstPoint-SecondPoint,FirstPoint,SecondPoint);
    }
    private static bool TryTransformBoundsToLocal(
        in PhysicsAabb Bounds,Logical.Vector3 Position,LogicalQuaternion Rotation,out PhysicsAabb Local){
        // 回転がなければ、変換後の最小・最大点は移動した最小・最大点に一致する。
        if(Rotation==LogicalQuaternion.Identity){
            if(Position==Logical.Vector3.Zero){
                Local=Bounds;
            }else{
                Local=new PhysicsAabb(Bounds.Min-Position,Bounds.Max-Position);
            }
            return true;
        }
        LogicalQuaternion Inverse=Rotation.Conjugate();
        Span<Logical.Vector3>Corners=stackalloc Logical.Vector3[8];
        int Index=0;
        for(int R=0;R<2;R++){
            for(int U=0;U<2;U++){
                for(int F=0;F<2;F++){
                    LogicalScalar 選んだ値4;
                    if(R==0){
                        選んだ値4=Bounds.Min.R;
                    }else{
                        選んだ値4=Bounds.Max.R;
                    }
                    LogicalScalar 選んだ値3;
                    if(U==0){
                        選んだ値3=Bounds.Min.U;
                    }else{
                        選んだ値3=Bounds.Max.U;
                    }
                    LogicalScalar 選んだ値5;
                    if(F==0){
                        選んだ値5=Bounds.Min.F;
                    }else{
                        選んだ値5=Bounds.Max.F;
                    }
                    Logical.Vector3 Point=new(
                        選んだ値4,
                        選んだ値3,
                        選んだ値5);
                    if(!Inverse.TryRotate(Point-Position,out Corners[Index++])){Local=default;return false;}
                }
            }
        }
        Logical.Vector3 Minimum=Corners[0];
        Logical.Vector3 Maximum=Corners[0];
        for(Index=1;Index<Corners.Length;Index++){
            Logical.Vector3 Point=Corners[Index];
            Minimum=new Logical.Vector3(Min(Minimum.R,Point.R),Min(Minimum.U,Point.U),Min(Minimum.F,Point.F));
            Maximum=new Logical.Vector3(Max(Maximum.R,Point.R),Max(Maximum.U,Point.U),Max(Maximum.F,Point.F));
        }
        Local=new PhysicsAabb(Minimum,Maximum);
        return true;
    }
    private static bool IsConvex(ColliderShape Shape)=>Shape is ColliderShape.Box or ColliderShape.Sphere or ColliderShape.Capsule or ColliderShape.ConvexAsset;
    private static Logical.Vector3 ChoosePerpendicular(Logical.Vector3 Value){
        Logical.Vector3 Axis;
        if(Abs(Value.R)<=Abs(Value.U)&&Abs(Value.R)<=Abs(Value.F)){
            Axis=Logical.Vector3.UnitR;
        }else if(Abs(Value.U)<=Abs(Value.F)){
            Axis=Logical.Vector3.UnitU;
        }else{
            Axis=Logical.Vector3.UnitF;
        }
        Logical.Vector3 Result=Logical.Vector3.Cross(Value,Axis);
        if(Result.LengthSquared.IsZero){
            return Logical.Vector3.UnitR;
        }else{
            return Result;
        }
    }
    private static LogicalScalar Abs(LogicalScalar Value){
        if(Value<LogicalScalar.Zero){
            return-Value;
        }else{
            return Value;
        }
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
    private static LogicalScalar Clamp(LogicalScalar Value,LogicalScalar Minimum,LogicalScalar Maximum){
        if(Value<Minimum){
            return Minimum;
        }else if(Value>Maximum){
            return Maximum;
        }else{
            return Value;
        }
    }
    private readonly struct ShapeProxy{
        private readonly Collider Collider;
        private readonly LogicalQuaternion Rotation;
        private readonly PhysicsShapeAsset?Asset;
        private readonly Logical.Vector3 TriangleA;
        private readonly Logical.Vector3 TriangleB;
        private readonly Logical.Vector3 TriangleC;
        private readonly Logical.Vector3 TriangleNormal;
        private readonly bool IsTriangle;
        internal ShapeProxy(in PhysicsCollisionShape Shape){
            this.Collider=Shape.Collider;
            this.Rotation=Shape.Rotation;
            if(!Shape.Rotation.TryRotate(Shape.Collider.Center,out Logical.Vector3 RotatedCenter)){throw new OverflowException();}
            this.Center=Shape.Position+RotatedCenter;
            this.Asset=Shape.Asset;
            this.TriangleA=default;
            this.TriangleB=default;
            this.TriangleC=default;
            this.TriangleNormal=default;
            this.IsTriangle=false;
        }
        internal ShapeProxy(
            Logical.Vector3 Position,LogicalQuaternion Rotation,
            Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C){
            this.Collider=default;
            this.Center=Position;
            this.Rotation=Rotation;
            this.Asset=null;
            this.TriangleA=A;
            this.TriangleB=B;
            this.TriangleC=C;
            Logical.Vector3 Normal=Logical.Vector3.Cross(B-A,C-A);
            if(Normal.TryNormalize(out Logical.Vector3 Unit)){
                this.TriangleNormal=Unit;
            }else{
                this.TriangleNormal=Logical.Vector3.UnitU;
            }
            this.IsTriangle=true;
        }
        internal Logical.Vector3 Center{get;}
        internal Logical.Vector3 Support(Logical.Vector3 Direction){
            LogicalQuaternion Inverse=this.Rotation.Conjugate();
            if(!Inverse.TryRotate(Direction,out Logical.Vector3 LocalDirection)){throw new OverflowException();}
            Logical.Vector3 Local;
            if(this.IsTriangle){
                LogicalScalar ADot=Logical.Vector3.Dot(this.TriangleA,LocalDirection);
                LogicalScalar BDot=Logical.Vector3.Dot(this.TriangleB,LocalDirection);
                LogicalScalar CDot=Logical.Vector3.Dot(this.TriangleC,LocalDirection);
                if(ADot>=BDot&&ADot>=CDot){
                    Local=this.TriangleA;
                }else if(BDot>=CDot){
                    Local=this.TriangleB;
                }else{
                    Local=this.TriangleC;
                }
                LogicalScalar 選んだ値5;
                if(Logical.Vector3.Dot(this.TriangleNormal,LocalDirection)>=LogicalScalar.Zero){
                    選んだ値5=TriangleHalfThickness;
                }else{
                    選んだ値5=-TriangleHalfThickness;
                }
                Local+=this.TriangleNormal*選んだ値5;
            }else{
                Local=this.Collider.Shape switch{
                    ColliderShape.Box=>new Logical.Vector3(
                        向きの符号を付ける(LocalDirection.R,this.Collider.HalfExtents.R),
                        向きの符号を付ける(LocalDirection.U,this.Collider.HalfExtents.U),
                        向きの符号を付ける(LocalDirection.F,this.Collider.HalfExtents.F)),
                    ColliderShape.Sphere=>NormalizeOrAxis(LocalDirection)*this.Collider.Radius,
                    ColliderShape.Capsule=>new Logical.Vector3(
                        LogicalScalar.Zero,
                        向きの符号を付ける(LocalDirection.U,this.Collider.HalfHeight),
                        LogicalScalar.Zero)+NormalizeOrAxis(LocalDirection)*this.Collider.Radius,
                    ColliderShape.ConvexAsset when this.Asset is{Kind:PhysicsShapeAssetKind.Convex}Asset=>Asset.Support(LocalDirection),
                    ColliderShape.StaticTriangleMesh when this.Asset is{}Mesh=>Mesh.Support(LocalDirection),
                    ColliderShape.Compound when this.Asset is{Kind:PhysicsShapeAssetKind.Compound}Compound=>Compound.Support(LocalDirection),
                    _=>throw new InvalidOperationException("The collider is not support-mapped."),
                };
                Local+=this.Collider.Center;
            }
            if(!this.Rotation.TryRotate(Local,out Logical.Vector3 Rotated)){throw new OverflowException();}
            return this.Center+Rotated;
        }
        private static Logical.Vector3 NormalizeOrAxis(Logical.Vector3 Value){
            if(Value.TryNormalize(out Logical.Vector3 Unit)){
                return Unit;
            }else{
                return Logical.Vector3.UnitR;
            }
        }
    }
}
