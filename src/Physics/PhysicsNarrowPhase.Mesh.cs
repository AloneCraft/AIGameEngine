using System.Runtime.CompilerServices;
using AIGameEngine.Numerics;

namespace AIGameEngine.Runtime.Physics;

public sealed partial class PhysicsNarrowPhase {
    private bool TryMeshContacts(
        in PhysicsCollisionShape Convex,in PhysicsCollisionShape Mesh,bool MeshIsFirst,
        List<PhysicsContactCandidate>Patches){
        if(!IsConvex(Convex.Collider.Shape)||Mesh.Asset is not { Kind:PhysicsShapeAssetKind.StaticTriangleMesh } Asset){ return false; }
        PhysicsAabb WorldBounds=this.CalculateBounds(Convex);
        if(!TryTransformBoundsToLocal(WorldBounds,Mesh.Position,Mesh.Rotation,out PhysicsAabb LocalBounds)){ return false; }
        this.TriangleCandidates.Clear();
        Asset.QueryTriangles(LocalBounds,this.TriangleCandidates);
        // ADR-0078/M0109：メッシュ面に載る、または押し付けられたボックスは面で接触するため、接触面より下にある角ごとに接触点を作る。
        // （最大4点）。最深点1つだけでは、メッシュ床の上のボックス（車体）が揺れ、回転し、沈み込んだ。ADR-0078/M0113：凸多面体
        // （破片）も同様に、独自の角を使って接触させる。M0124：面の向きごとにパッチを作り、形状の面に食い込むメッシュの稜線も扱う。
        // 辺同士の接触は GJK に任せる。
        if(HasPolytope(Convex)&&this.TryPolytopeMeshContacts(Convex,Mesh,Asset,MeshIsFirst,Patches)){ return true; }
        bool Found=false;
        PhysicsContactCandidate Best=default;
        ShapeProxy ConvexProxy=new(Convex);
        CapsuleTriangleQuery CapsuleQuery=default;
        foreach(int Triangle in this.TriangleCandidates){
            Asset.GetTriangle(Triangle,out Logical.Vector3 A,out Logical.Vector3 B,out Logical.Vector3 C);
            if(Convex.Collider.Shape==ColliderShape.Sphere){
                if(TrySphereTriangleContact(Convex,Mesh,A,B,C,MeshIsFirst,checked((uint)Triangle),out PhysicsContactCandidate SphereContact)
                    &&(!Found||SphereContact.Penetration>Best.Penetration)){ Best=SphereContact;Found=true; }
                continue;
            }
            if(Convex.Collider.Shape==ColliderShape.Capsule){
                if(TryCapsuleTriangleContact(Convex,Mesh,A,B,C,MeshIsFirst,checked((uint)Triangle),ref CapsuleQuery,out PhysicsContactCandidate CapsuleContact)
                    &&(!Found||CapsuleContact.Penetration>Best.Penetration)){ Best=CapsuleContact;Found=true; }
                continue;
            }
            ShapeProxy TriangleProxy=new(Mesh.Position,Mesh.Rotation,A,B,C);
            bool Hit=MeshIsFirst
                ?TryConvexContact(TriangleProxy,ConvexProxy,checked((uint)Triangle),out PhysicsContactCandidate Candidate)
                :TryConvexContact(ConvexProxy,TriangleProxy,checked((uint)Triangle),out Candidate);
            if(Hit&&(!Found||Candidate.Penetration>Best.Penetration)){
                Best=Candidate;
                Found=true;
            }
        }
        if(!Found){ return false; }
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
        if(!TryColliderCenter(Convex,out var Center)){ return false; }
        var IsBox=Convex.Collider.Shape==ColliderShape.Box;
        Span<Logical.Vector3>Corners=stackalloc Logical.Vector3[MaximumPolytopeVertices];
        var CornerCount=PolytopeCorners(Convex,Corners);
        if(CornerCount<4){ return false; }
        Corners=Corners[..CornerCount];
        Span<Logical.Vector3>PlaneNormals=stackalloc Logical.Vector3[MaximumPolytopePlanes];
        Span<LogicalScalar>PlaneDistances=stackalloc LogicalScalar[MaximumPolytopePlanes];
        var PlaneCount=PolytopePlanes(Convex,PlaneNormals,PlaneDistances);
        if(PlaneCount<4){ return false; }
        PlaneNormals=PlaneNormals[..PlaneCount];
        PlaneDistances=PlaneDistances[..PlaneCount];
        var Half=Convex.Collider.HalfExtents;
        Logical.Vector3 AxisR=default,AxisU=default,AxisF=default;
        if(IsBox&&(!Convex.Rotation.TryRotate(Logical.Vector3.UnitR,out AxisR)||!Convex.Rotation.TryRotate(Logical.Vector3.UnitU,out AxisU)||!Convex.Rotation.TryRotate(Logical.Vector3.UnitF,out AxisF))){ return false; }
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
            if(!Mesh.Rotation.TryRotate(A,out A)||!Mesh.Rotation.TryRotate(B,out B)||!Mesh.Rotation.TryRotate(C,out C)){ continue; }
            A+=Mesh.Position;B+=Mesh.Position;C+=Mesh.Position;
            var Face=FaceToward(A,B,C,Center);
            if(Face.LengthSquared.IsZero){ continue; }
            var Highest=LogicalScalar.MinValue;
            var Lowest=LogicalScalar.MaxValue;
            for(var Index=0;Index<CornerCount;Index++){
                var Height=Logical.Vector3.Dot(Corners[Index]-A,Face);
                Heights[Index]=Height;
                if(Height>Highest){ Highest=Height; }
                if(Height<Lowest){ Lowest=Height; }
            }
            // 面に沿った形状の深さ：形状全体より深い角は、面の向こう側にある。
            LogicalScalar Spread;
            if(IsBox){
                var Thickness=Abs(Logical.Vector3.Dot(AxisR,Face))*Half.R+Abs(Logical.Vector3.Dot(AxisU,Face))*Half.U+Abs(Logical.Vector3.Dot(AxisF,Face))*Half.F;
                Spread=Thickness+Thickness;
            }
            else {
                Spread=Highest-Lowest;
            }
            var Deepest=-Spread;
            var Parallel=false;
            for(var Plane=0;Plane<PlaneCount&&!Parallel;Plane++){
                if(Abs(Logical.Vector3.Dot(PlaneNormals[Plane],Face))>=SameOrientation){ Parallel=true; }
            }
            var CornerOverlap=LogicalScalar.MinValue;
            for(var Index=0;Index<CornerCount;Index++){
                TriangleDepths[Index]=LogicalScalar.MinValue;
                var Height=Heights[Index];
                if(Height>=TriangleHalfThickness+BoxMeshSpeculativeMargin||Height<=Deepest){ continue; }
                var Projected=Corners[Index]-Face*Height;
                if(!ContainsFaceProjection(A,B,C,Projected)){ continue; }
                var Depth=TriangleHalfThickness-Height;
                // M0124：傾いた面の下に実際に入り込んだ角では、その角を囲む形状の側面が面の側にあるため、その真上の三角形上の点は内部に含まれる。
                // （角から面の法線方向に進んでも、その角で交わる各面の範囲内にとどまる）。一方、
                // 誤った側にある面（その平面が形状中心より上を通る）では、その点はすぐに形状の外へ出る。距離は角の「深さ」と同程度。
                if(!Parallel&&Depth>LogicalScalar.Zero&&Outside(PlaneNormals,PlaneDistances,Projected)>TriangleHalfThickness+Depth/LogicalScalar.FromInt64(2)){ continue; }
                TriangleDepths[Index]=Depth;
                if(Depth>CornerOverlap){ CornerOverlap=Depth; }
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
                    if(Reach<-TriangleHalfThickness){ NoEnteredCorners=true;break; }
                    if(Reach<=LogicalScalar.Zero){ Separated=true; }
                    if(Reach<RidgeOverlap){ RidgeOverlap=Reach;RidgePlane=Plane; }
                }
                // 面に接するだけの傾斜三角形にも、入り込んだ角はない。傾いた面の下に実際に入り込んだ角では、
                // 三角形が近くにある形状のすべての面を越えて内部に達する。平行な三角形では角を残す（床の三角形の継ぎ目にある角など）。
                if(Separated&&!Parallel){ NoEnteredCorners=true; }
                if(Parallel||Separated||NoEnteredCorners){ RidgePlane=-1; }
            }
            // どちらの重なりも、点の深さと同様に三角形の半分の厚みを含める。小さい方が、2形状を最も分離しにくい軸を表す。
            if(RidgePlane>=0&&RidgeOverlap+TriangleHalfThickness<CornerOverlap||RidgePlane>=0&&CornerOverlap<=LogicalScalar.Zero){
                // 三角形のうち、形状の他のすべての面の内側にある部分。その頂点が稜線側の面の内側にあれば接触点となり、その面に沿って押し戻す。
                Polygon[0]=A;Polygon[1]=B;Polygon[2]=C;
                var Count=3;
                for(var Plane=0;Plane<PlaneCount&&Count>0;Plane++){
                    if(Plane==RidgePlane){ continue; }
                    Count=ClipPolygonToPlane(Polygon[..Count],Clipped,PlaneNormals[Plane],PlaneDistances[Plane]);
                    Clipped[..Count].CopyTo(Polygon);
                }
                // 深さには三角形の半分の厚みも含める。これにより、面にちょうど触れる稜線を落として次の判定で再検出することがない。
                var RidgeNormal=PlaneNormals[RidgePlane];
                var RidgeStart=RidgeCount;
                for(var Index=0;Index<Count&&RidgeCount<MaximumRidgePoints;Index++){
                    var Depth=TriangleHalfThickness+PlaneDistances[RidgePlane]-Logical.Vector3.Dot(RidgeNormal,Polygon[Index]);
                    if(Depth<=LogicalScalar.Zero){ continue; }
                    RidgePoints[RidgeCount]=Polygon[Index];
                    RidgeDepths[RidgeCount]=Depth;
                    RidgeNormals[RidgeCount]=-RidgeNormal;
                    RidgeTriangles[RidgeCount++]=Triangle;
                }
                if(RidgeCount>RidgeStart){ continue; }
                // 稜線側の重なりが小さくても、接触許容幅を超える深さがない場合、角の重なりも実際の接触ではない。
                NoEnteredCorners=true;
            }
            for(var Index=0;Index<CornerCount;Index++){
                var Depth=TriangleDepths[Index];
                if(Depth==LogicalScalar.MinValue||NoEnteredCorners&&Depth>LogicalScalar.Zero||CornerTriangle[Index]>=0&&Depth<=CornerDepth[Index]){ continue; }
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
            if(CornerTriangle[Index]<0){ continue; }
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
                if(!Used[Index]&&Depths[Index]>LogicalScalar.Zero&&(Seed<0||Depths[Index]>Depths[Seed])){ Seed=Index; }
            }
            if(Seed<0){ break; }
            var Normal=Normals[Seed];
            var MemberCount=0;
            for(var Index=0;Index<Total;Index++){
                if(Used[Index]||Logical.Vector3.Dot(Normals[Index],Normal)<SameOrientation){ continue; }
                Used[Index]=true;
                if(NearAnEarlierPatch(Patches,Before,Points[Index])){ continue; }
                Members[MemberCount]=Points[Index];
                MemberDepths[MemberCount++]=Depths[Index];
            }
            if(MemberCount==0){ continue; }
            var Kept=IsBox
                ?DeepestFour(Members[..MemberCount],MemberDepths[..MemberCount],Patch,PatchDepths)
                :SpreadPoints(Members[..MemberCount],MemberDepths[..MemberCount],Patch,PatchDepths);
            // 接触法線は第1形状から第2形状へ向く。面法線はメッシュから形状へ向く。
            Patches.Add(PhysicsContactCandidate.CreatePatch(MeshIsFirst?Normal:-Normal,Features[Seed],Patch,PatchDepths,Kept) with { SurfaceNormal=Normal });
        }
        return Patches.Count>Before;
    }

    /// <summary>凸多面体の面平面に対する点の外側への距離（超過量の最大値。0以下なら内側）。</summary>
    private static LogicalScalar Outside(ReadOnlySpan<Logical.Vector3>Normals,ReadOnlySpan<LogicalScalar>Distances,Logical.Vector3 Point){
        var Result=LogicalScalar.MinValue;
        for(var Plane=0;Plane<Normals.Length;Plane++){
            var Excess=Logical.Vector3.Dot(Normals[Plane],Point)-Distances[Plane];
            if(Excess>Result){ Result=Excess; }
        }
        return Result;
    }

    /// <summary><paramref name="Points"/> のうち最も深い4点（深さが同じなら先の点）を、入力と同じ順に返す。これにより同じ姿勢では同じパッチになる。</summary>
    private static int DeepestFour(ReadOnlySpan<Logical.Vector3>Points,ReadOnlySpan<LogicalScalar>Depths,Span<Logical.Vector3>Patch,Span<LogicalScalar>PatchDepths){
        Span<bool>Taken=stackalloc bool[Points.Length];
        for(var Pick=0;Pick<4;Pick++){
            var Next=-1;
            for(var Index=0;Index<Points.Length;Index++){
                if(!Taken[Index]&&(Next<0||Depths[Index]>Depths[Next])){ Next=Index; }
            }
            if(Next<0){ break; }
            Taken[Next]=true;
        }
        var Count=0;
        for(var Index=0;Index<Points.Length;Index++){
            if(!Taken[Index]){ continue; }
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
            if(CurrentSide<=LogicalScalar.Zero){ Output[Count++]=Current; }
            if(CurrentSide<LogicalScalar.Zero&&NextSide>LogicalScalar.Zero||CurrentSide>LogicalScalar.Zero&&NextSide<LogicalScalar.Zero){
                var Fraction=CurrentSide/(CurrentSide-NextSide);
                Output[Count++]=Current+(Next-Current)*Fraction;
            }
        }
        return Count;
    }

    /// <summary>
    /// <paramref name="Mesh"/> 内で球またはカプセルが貫入している三角形をすべて返す。三角形順に並べ、法線は問い合わせ形状からメッシュへ向ける。床と壁の両方に接する場合など、
    /// キャラクター移動では最深の接触だけではなくすべてが必要になる。
    /// </summary>
    public int CollectMeshContacts(in PhysicsCollisionShape Query,in PhysicsCollisionShape Mesh,List<PhysicsContactCandidate> Results)=>
        this.CollectMeshContacts(Query,Mesh,Results,true);

    /// <param name="CullTriangles">
    /// 接触許容幅だけ拡大した問い合わせ境界と交差しない境界を持つ葉ノードの三角形を除外する。接触半径内の三角形には、掃引問い合わせ領域に含まれる点があるため、除外しても結果は変わらない。テストでは <see langword="false"/> と比較する。
    /// </param>
    public int CollectMeshContacts(in PhysicsCollisionShape Query,in PhysicsCollisionShape Mesh,List<PhysicsContactCandidate> Results,bool CullTriangles,
        LogicalScalar? WalkableCos=null){
        if(Query.Collider.Shape is not (ColliderShape.Sphere or ColliderShape.Capsule)
            ||Mesh.Asset is not { Kind:PhysicsShapeAssetKind.StaticTriangleMesh } Asset){ return 0; }
        if(IsFar(Query.Position)||IsFar(Mesh.Position)){
            var Origin=Query.Position;
            var First=Results.Count;
            var Count=this.CollectMeshContacts(Query with { Position=default },Mesh with { Position=Mesh.Position-Origin },Results,CullTriangles,WalkableCos);
            Translate(Results,First,Origin);
            return Count;
        }
        PhysicsAabb WorldBounds=this.CalculateBounds(Query);
        if(!TryTransformBoundsToLocal(WorldBounds,Mesh.Position,Mesh.Rotation,out PhysicsAabb LocalBounds)){ return 0; }
        this.TriangleCandidates.Clear();
        Asset.QueryTriangles(LocalBounds,this.TriangleCandidates);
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
            if(CullTriangles&&!TriangleTouches(CullBounds,A,B,C)){ continue; }
            if(FilterSupport&&(A.U!=B.U||A.U!=C.U)
                &&this.IsTooSteep(Asset,Triangle,A,B,C,MinimumSupport)){
                continue;
            }
            bool Hit=Query.Collider.Shape==ColliderShape.Sphere
                ?TrySphereTriangleContact(Query,Mesh,A,B,C,false,checked((uint)Triangle),out PhysicsContactCandidate Contact)
                :TryCapsuleTriangleContact(Query,Mesh,A,B,C,false,checked((uint)Triangle),ref CapsuleQuery,out Contact);
            if(Hit){ Results.Add(Contact); }
        }
        return Results.Count-Start;
    }

    /// <summary>床探索の区間で、歩行を支える接触が下方の水平面だけで決まるかを検査する。</summary>
    public bool HasOnlyHorizontalSupport(in PhysicsCollisionShape Mesh,in PhysicsAabb SweptBounds,
        LogicalScalar HighestPlane,LogicalScalar WalkableCos){
        if(Mesh.Rotation!=LogicalQuaternion.Identity||Mesh.Asset is not { Kind:PhysicsShapeAssetKind.StaticTriangleMesh } Asset){ return false; }
        PhysicsAabb Local=new(SweptBounds.Min-Mesh.Position,SweptBounds.Max-Mesh.Position);
        this.TriangleCandidates.Clear();
        Asset.QueryTriangles(Local,this.TriangleCandidates);
        Logical.Vector3 Slack=new(TriangleCullSlack,TriangleCullSlack,TriangleCullSlack);
        PhysicsAabb Cull=new(Local.Min-Slack,Local.Max+Slack);
        foreach(int Index in this.TriangleCandidates){
            Asset.GetTriangle(Index,out var A,out var B,out var C);
            if(!TriangleTouches(Cull,A,B,C)){ continue; }
            if(A.U==B.U&&A.U==C.U&&A.U+Mesh.Position.U<HighestPlane){ continue; }
            // どちらを向けても歩行不可の面は、床の高さを変えない。
            if(!this.IsTooSteep(Asset,Index,A,B,C,WalkableCos)){ return false; }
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
        if(Entry.Asset!=Asset||Entry.Triangle!=Triangle){ Entry=MeshFace.Create(Asset,Triangle,A,B,C); }
        return ref Entry;
    }

    /// <summary>
    /// 光線が静的三角形メッシュに最初に当たる点(両面。三角形の向きは問わない)。光線はワールドの座標で、メッシュの置き場所
    /// (<see cref="PhysicsCollisionShape.Position"/>・<see cref="PhysicsCollisionShape.Rotation"/>)でメッシュのローカルへ移して判定する。
    /// <paramref name="Normal"/>は当たった三角形の面の法線で、光線に向いた側(ワールド)。メッシュの外接ボックスではなく三角形そのものに当たるので、
    /// 坂や穴のある形でも正確。
    /// </summary>
    public bool TryRaycastMesh(in PhysicsRay Ray,in PhysicsCollisionShape Mesh,out LogicalScalar Distance,out Logical.Vector3 Normal){
        Distance=default;
        Normal=default;
        if(Mesh.Asset is not { Kind:PhysicsShapeAssetKind.StaticTriangleMesh } Asset){ return false; }
        LogicalQuaternion Inverse=Mesh.Rotation.Conjugate();
        if(!Inverse.TryRotate(Ray.Origin-Mesh.Position,out Logical.Vector3 Origin)||!Inverse.TryRotate(Ray.Direction,out Logical.Vector3 Direction)){ return false; }
        Logical.Vector3 End=Origin+Direction*Ray.MaxDistance;
        PhysicsAabb Bounds=new(
            new Logical.Vector3(Min3(Origin.R,End.R,End.R),Min3(Origin.U,End.U,End.U),Min3(Origin.F,End.F,End.F)),
            new Logical.Vector3(Max3(Origin.R,End.R,End.R),Max3(Origin.U,End.U,End.U),Max3(Origin.F,End.F,End.F)));
        this.TriangleCandidates.Clear();
        var Filter=new PhysicsShapeAsset.MeshRayFilter(Origin,Direction,Ray.MaxDistance);
        Asset.QueryTriangles(Bounds,this.TriangleCandidates,Filter);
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
            if(Determinant.IsZero){ continue; }
            Logical.Vector3 ToOrigin=Origin-A;
            LogicalScalar U=Logical.Vector3.Dot(ToOrigin,P)/Determinant;
            if(U<LogicalScalar.Zero||U>LogicalScalar.One){ continue; }
            Logical.Vector3 Q=Logical.Vector3.Cross(ToOrigin,Edge1);
            LogicalScalar V=Logical.Vector3.Dot(Direction,Q)/Determinant;
            if(V<LogicalScalar.Zero||U+V>LogicalScalar.One){ continue; }
            LogicalScalar T=Logical.Vector3.Dot(Edge2,Q)/Determinant;
            if(T<LogicalScalar.Zero||T>Best||(Found&&T==Best)){ continue; }
            Logical.Vector3 Face=Logical.Vector3.Cross(Edge1,Edge2);
            if(!Face.TryNormalize(out Face)){ continue; }
            Found=true;
            Best=T;
            BestNormal=Logical.Vector3.Dot(Face,Direction)>LogicalScalar.Zero?-Face:Face;
        }
        if(!Found||!Mesh.Rotation.TryRotate(BestNormal,out Normal)){ return false; }
        Distance=Best;
        return true;
    }

    private static bool TriangleTouches(in PhysicsAabb Bounds,Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C)=>
        Max3(A.R,B.R,C.R)>=Bounds.Min.R&&Min3(A.R,B.R,C.R)<=Bounds.Max.R
        &&Max3(A.U,B.U,C.U)>=Bounds.Min.U&&Min3(A.U,B.U,C.U)<=Bounds.Max.U
        &&Max3(A.F,B.F,C.F)>=Bounds.Min.F&&Min3(A.F,B.F,C.F)<=Bounds.Max.F;

    private static LogicalScalar Max3(LogicalScalar A,LogicalScalar B,LogicalScalar C){
        LogicalScalar Result=A>B?A:B;
        return Result>C?Result:C;
    }

    private static LogicalScalar Min3(LogicalScalar A,LogicalScalar B,LogicalScalar C){
        LogicalScalar Result=A<B?A:B;
        return Result<C?Result:C;
    }

    private struct CapsuleTriangleQuery {
        public LogicalScalar Radius;
        public Logical.Vector3 Center;
        public Logical.Vector3 Axis;
        public Logical.Vector3 Bottom;
        public Logical.Vector3 Top;
        public bool HasShape;
        public bool HasEndpoints;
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
                ||!Capsule.Rotation.TryRotate(new Logical.Vector3(LogicalScalar.Zero,Capsule.Collider.HalfHeight,LogicalScalar.Zero),out Query.Axis)){ return false; }
            Query.HasShape=true;
        }
        if(!Mesh.Rotation.TryRotate(A,out A)||!Mesh.Rotation.TryRotate(B,out B)||!Mesh.Rotation.TryRotate(C,out C)){ return false; }
        A+=Mesh.Position;B+=Mesh.Position;C+=Mesh.Position;
        if(!Query.HasEndpoints){
            Query.Bottom=Query.Center-Query.Axis;
            Query.Top=Query.Center+Query.Axis;
            Query.HasEndpoints=true;
        }
        var Bottom=Query.Bottom;
        var Top=Query.Top;
        MeshFace Transformed=default;
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        try{
#endif
            ref var Geometry=ref Transformed;
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
            // 恒等変換ではアセットの頂点と全ビットが一致する。
            if(Mesh.Position==default&&Mesh.Rotation==LogicalQuaternion.Identity&&Mesh.Asset is { } Asset){
                Geometry=ref this.GetLocalMeshFace(Asset,checked((int)Feature),A,B,C);
            }
            else
#endif
            {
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

    private static bool TryCapsuleTerrainCandidate(Logical.Vector3 Bottom,Logical.Vector3 Top,Logical.Vector3 Center,
        Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,LogicalScalar Radius,bool MeshIsFirst,uint Feature,bool Crossing,
        Logical.Vector3 OnSegment,Logical.Vector3 OnTriangle,ref MeshFace Geometry,bool Wide,out PhysicsContactCandidate Contact){
        Contact=default;
        var Delta=OnTriangle-OnSegment;
        var UseFace=Crossing||Delta==Logical.Vector3.Zero;
        Logical.Vector3 Normal=default;
        LogicalScalar Penetration=default;
        if(!UseFace&&!TrySpherePointContact(Delta,Radius,out Normal,out Penetration)){return false;}
        var SurfaceNormal=Wide?FaceToward(A,B,C,Center):
            Geometry.TryGetUnitNormal(out var UnitFace)?OrientFace(UnitFace,Center-A):Logical.Vector3.Zero;
        if(UseFace){
            if(SurfaceNormal==Logical.Vector3.Zero){return false;}
            LogicalScalar BottomHeight=Logical.Vector3.Dot(SurfaceNormal,Bottom-A);
            LogicalScalar TopHeight=Logical.Vector3.Dot(SurfaceNormal,Top-A);
            Normal=-SurfaceNormal;
            if(!LogicalScalar.TrySubtract(Radius,Min(BottomHeight,TopHeight),out Penetration)){return false;}
        }
        if(MeshIsFirst){ Normal=-Normal; }
        Contact=new PhysicsContactCandidate(OnTriangle,Normal,Penetration,Feature) { SurfaceNormal=SurfaceNormal };
        return true;
    }

    /// <summary>線分 PQ と三角形 ABC の最近接点を求める。線分が三角形を横切る場合は true を返す。</summary>
    public static bool ClosestSegmentTriangle(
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
        OnTriangle=ClosestPointOnTriangle(P,A,B,C,AB,AC,ref Geometry.EndpointProjection);
        LogicalScalar Best=(OnTriangle-OnSegment).LengthSquared;
        Consider(Q,ClosestPointOnTriangle(Q,A,B,C,AB,AC,ref Geometry.EndpointProjection),ref Best,ref OnSegment,ref OnTriangle);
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
    public static void ClosestSegmentSegment(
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
        }
        else if(A.IsZero){
            S=LogicalScalar.Zero;
            T=ClampSegmentRatio(F,E);
        }
        else {
            LogicalScalar Cd=Logical.Vector3.Dot(D1,R);
            if(E.IsZero){
                T=LogicalScalar.Zero;
                S=ClampSegmentRatio(-Cd,A);
            }
            else {
                LogicalScalar Bd=Edge.DirectionDot;
                LogicalScalar Denominator=Edge.Denominator;
                S=Denominator.IsZero?LogicalScalar.Zero:ClampSegmentRatio(Bd*F-Cd*E,Denominator);
                T=(Bd*S+F)/E;
                if(T<LogicalScalar.Zero){
                    T=LogicalScalar.Zero;
                    S=ClampSegmentRatio(-Cd,A);
                }
                else if(T>LogicalScalar.One){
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
            if(Numerator<=LogicalScalar.Zero){ return LogicalScalar.Zero; }
            if(Numerator>=Denominator){ return LogicalScalar.One; }
        }
#endif
        var Value=Numerator/Denominator;
        return Value<LogicalScalar.Zero?LogicalScalar.Zero:Value>LogicalScalar.One?LogicalScalar.One:Value;
    }

}
