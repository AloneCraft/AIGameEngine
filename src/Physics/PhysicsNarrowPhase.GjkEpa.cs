using System.Runtime.CompilerServices;
using AIGameEngine.Numerics;

namespace AIGameEngine.Runtime.Physics;

public sealed partial class PhysicsNarrowPhase {
    private static bool TryConvexContact(ShapeProxy First,ShapeProxy Second,uint FeatureId,out PhysicsContactCandidate Contact){
        Contact=default;
        Span<SupportPoint> Simplex=stackalloc SupportPoint[4];
        int Count=0;
        Logical.Vector3 Direction=Second.Center-First.Center;
        if(Direction.LengthSquared.IsZero){ Direction=Logical.Vector3.UnitR; }
        SupportPoint Initial=Support(First,Second,Direction);
        Simplex[Count++]=Initial;
        Direction=-Initial.Difference;
        for(int Iteration=0;Iteration<GjkIterations;Iteration++){
            if(Direction.LengthSquared.IsZero){
                Direction=ChoosePerpendicular(Simplex[Count-1].Difference);
            }
            SupportPoint Next=Support(First,Second,Direction);
            if(Logical.Vector3.Dot(Next.Difference,Direction)<LogicalScalar.Zero){ return false; }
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
        if(!Normal.TryNormalize(out Normal)){ Normal=Logical.Vector3.UnitU; }
        Logical.Vector3 FirstPoint=First.Support(Normal);
        Logical.Vector3 SecondPoint=Second.Support(-Normal);
        LogicalScalar Penetration=Logical.Vector3.Dot(FirstPoint-SecondPoint,Normal);
        if(Penetration<=LogicalScalar.Zero){ return false; }
        Contact=new PhysicsContactCandidate(
            Midpoint(FirstPoint,SecondPoint),Normal,Penetration,FeatureId);
        return true;
    }

    /// <summary>単体の成分がこれより大きいと、向きを求める外積の重ね掛けと長さの 2 乗があふれる（大きな三角形で起きる）。</summary>
    private static readonly LogicalScalar LargestSimplexComponent=LogicalScalar.FromInt64(256);

    private static bool UpdateSimplex(Span<SupportPoint> Simplex,ref int Count,ref Logical.Vector3 Direction){
        var Largest=LogicalScalar.Zero;
        for(var Index=0;Index<Count;Index++){
            var Value=Simplex[Index].Difference;
            Largest=Max(Largest,Max(Abs(Value.R),Max(Abs(Value.U),Abs(Value.F))));
        }
        if(Largest<=LargestSimplexComponent){ return UpdateReducedSimplex(Simplex,ref Count,ref Direction); }
        // 決めるのは向きと内外だけなので、縮めた写しで計算し、残った点は元の値へ戻す。
        Span<SupportPoint> Original=stackalloc SupportPoint[4];
        Span<Logical.Vector3> Reduced=stackalloc Logical.Vector3[4];
        var Scale=LargestSimplexComponent/Largest;
        var Total=Count;
        for(var Index=0;Index<Total;Index++){
            Original[Index]=Simplex[Index];
            Reduced[Index]=Simplex[Index].Difference*Scale;
            Simplex[Index]=Simplex[Index] with { Difference=Reduced[Index] };
        }
        var Inside=UpdateReducedSimplex(Simplex,ref Count,ref Direction);
        for(var Kept=0;Kept<Count;Kept++){
            for(var Index=0;Index<Total;Index++){
                if(Simplex[Kept].Difference==Reduced[Index]){
                    Simplex[Kept]=Original[Index];
                    break;
                }
            }
        }
        return Inside;
    }

    private static bool UpdateReducedSimplex(Span<SupportPoint> Simplex,ref int Count,ref Logical.Vector3 Direction){
        return Count switch {
            2=>UpdateLine(Simplex,ref Count,ref Direction),
            3=>UpdateTriangle(Simplex,ref Count,ref Direction),
            4=>UpdateTetrahedron(Simplex,ref Count,ref Direction),
            _=>false,
        };
    }

    private static bool UpdateLine(Span<SupportPoint> Simplex,ref int Count,ref Logical.Vector3 Direction){
        SupportPoint A=Simplex[Count-1];
        SupportPoint B=Simplex[Count-2];
        Logical.Vector3 AO=-A.Difference;
        Logical.Vector3 AB=B.Difference-A.Difference;
        if(Logical.Vector3.Dot(AB,AO)>LogicalScalar.Zero){
            Direction=Logical.Vector3.Cross(Logical.Vector3.Cross(AB,AO),AB);
            if(Direction.LengthSquared.IsZero){ Direction=ChoosePerpendicular(AB); }
            Simplex[0]=B;
            Simplex[1]=A;
            Count=2;
        }
        else {
            Simplex[0]=A;
            Count=1;
            Direction=AO;
        }
        return false;
    }

    private static bool UpdateTriangle(Span<SupportPoint> Simplex,ref int Count,ref Logical.Vector3 Direction){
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
            }
            else {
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
        }
        else {
            Simplex[0]=B;
            Simplex[1]=C;
            Simplex[2]=A;
            Direction=-ABC;
        }
        Count=3;
        return false;
    }

    private static bool UpdateTetrahedron(Span<SupportPoint> Simplex,ref int Count,ref Logical.Vector3 Direction){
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
        if(Logical.Vector3.Dot(Normal,Opposite.Difference-A.Difference)>LogicalScalar.Zero){ Normal=-Normal; }
        return Logical.Vector3.Dot(Normal,AO)>LogicalScalar.Zero;
    }

    private static bool TryEpa(
        ShapeProxy First,ShapeProxy Second,Span<SupportPoint> Simplex,int SimplexCount,uint FeatureId,
        out PhysicsContactCandidate Contact){
        Contact=default;
        if(SimplexCount<4){ return false; }
        Span<SupportPoint> Vertices=stackalloc SupportPoint[MaximumEpaVertices];
        for(int Index=0;Index<4;Index++){ Vertices[Index]=Simplex[Index]; }
        int VertexCount=4;
        Span<EpaFace> Faces=stackalloc EpaFace[MaximumEpaFaces];
        int FaceCount=0;
        if(!TryAppendFace(Vertices,Faces,ref FaceCount,0,1,2)
            ||!TryAppendFace(Vertices,Faces,ref FaceCount,0,3,1)
            ||!TryAppendFace(Vertices,Faces,ref FaceCount,0,2,3)
            ||!TryAppendFace(Vertices,Faces,ref FaceCount,1,3,2)){ return false; }
        Span<EpaEdge> Edges=stackalloc EpaEdge[MaximumEpaFaces*3];
        for(int Iteration=0;Iteration<EpaIterations;Iteration++){
            int Closest=-1;
            for(int Index=0;Index<FaceCount;Index++){
                if(!Faces[Index].Active){ continue; }
                if(Closest<0||Faces[Index].Distance<Faces[Closest].Distance){ Closest=Index; }
            }
            if(Closest<0){ return false; }
            EpaFace Face=Faces[Closest];
            SupportPoint Point=Support(First,Second,Face.Normal);
            LogicalScalar Projection=Logical.Vector3.Dot(Point.Difference,Face.Normal);
            if(Projection-Face.Distance<=EpaTolerance||VertexCount==MaximumEpaVertices){
                Logical.Vector3 Normal=Face.Normal;
                // 面の向きは、原点を含む形の外側として決まっている。触れているだけで深さが無いときだけ、中心の並びで選ぶ。
                Logical.Vector3 CenterDelta=Second.Center-First.Center;
                if(Face.Distance<=EpaTolerance&&Logical.Vector3.Dot(Normal,CenterDelta)<LogicalScalar.Zero){ Normal=-Normal; }
                // 3 頂点の平均では、大きな形の角へ引かれて、触れた場所から遠く離れる。原点にいちばん近い点の割合で混ぜる。
                WeighFace(Vertices[Face.A].Difference,Vertices[Face.B].Difference,Vertices[Face.C].Difference,Face.Normal,Face.Distance,out var WeightB,out var WeightC);
                var WeightA=LogicalScalar.One-WeightB-WeightC;
                Logical.Vector3 Position=((Vertices[Face.A].First+Vertices[Face.A].Second)*WeightA
                    +(Vertices[Face.B].First+Vertices[Face.B].Second)*WeightB
                    +(Vertices[Face.C].First+Vertices[Face.C].Second)*WeightC)/LogicalScalar.FromInt64(2);
                Contact=new PhysicsContactCandidate(Position,Normal,Max(Face.Distance,EpaTolerance),FeatureId);
                return true;
            }
            int NewVertex=VertexCount++;
            Vertices[NewVertex]=Point;
            int EdgeCount=0;
            for(int Index=0;Index<FaceCount;Index++){
                EpaFace Candidate=Faces[Index];
                if(!Candidate.Active){ continue; }
                if(Logical.Vector3.Dot(Candidate.Normal,Point.Difference-Vertices[Candidate.A].Difference)<=EpaTolerance){ continue; }
                Faces[Index]=Candidate with { Active=false };
                AddBoundaryEdge(Edges,ref EdgeCount,Candidate.A,Candidate.B);
                AddBoundaryEdge(Edges,ref EdgeCount,Candidate.B,Candidate.C);
                AddBoundaryEdge(Edges,ref EdgeCount,Candidate.C,Candidate.A);
            }
            for(int Index=0;Index<EdgeCount;Index++){
                if(FaceCount==Faces.Length||!TryAppendFace(Vertices,Faces,ref FaceCount,Edges[Index].A,Edges[Index].B,NewVertex)){ return false; }
            }
        }
        return false;
    }

    /// <summary>面へ下ろした原点の足を、3 頂点の割合で表す。足が面の外へ丸めで出たら、面の中へ収める。</summary>
    private static void WeighFace(Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,Logical.Vector3 Normal,LogicalScalar Distance,out LogicalScalar WeightB,out LogicalScalar WeightC){
        var Foot=Normal*Distance;
        var Area=Logical.Vector3.Dot(Normal,Logical.Vector3.Cross(B-A,C-A));
        if(Area.IsZero){
            WeightB=WeightC=LogicalScalar.FromRatio(1,3);
            return;
        }
        WeightB=Clamp(Logical.Vector3.Dot(Normal,Logical.Vector3.Cross(Foot-A,C-A))/Area,LogicalScalar.Zero,LogicalScalar.One);
        WeightC=Clamp(Logical.Vector3.Dot(Normal,Logical.Vector3.Cross(B-A,Foot-A))/Area,LogicalScalar.Zero,LogicalScalar.One-WeightB);
    }

    private static bool TryAppendFace(Span<SupportPoint> Vertices,Span<EpaFace> Faces,ref int Count,int A,int B,int C){
        Logical.Vector3 AB=Vertices[B].Difference-Vertices[A].Difference;
        Logical.Vector3 AC=Vertices[C].Difference-Vertices[A].Difference;
        Logical.Vector3 Normal=Logical.Vector3.Cross(AB,AC);
        if(!Normal.TryNormalize(out Normal)){ return false; }
        LogicalScalar Distance=Logical.Vector3.Dot(Normal,Vertices[A].Difference);
        if(Distance<LogicalScalar.Zero){
            (B,C)=(C,B);
            Normal=-Normal;
            Distance=-Distance;
        }
        Faces[Count++]=new EpaFace(A,B,C,Normal,Distance,true);
        return true;
    }

    private static void AddBoundaryEdge(Span<EpaEdge> Edges,ref int Count,int A,int B){
        for(int Index=0;Index<Count;Index++){
            if(Edges[Index].A==B&&Edges[Index].B==A){
                Edges[Index]=Edges[--Count];
                return;
            }
        }
        if(Count<Edges.Length){ Edges[Count++]=new EpaEdge(A,B); }
    }

    private static SupportPoint Support(ShapeProxy First,ShapeProxy Second,Logical.Vector3 Direction){
        Logical.Vector3 FirstPoint=First.Support(Direction);
        Logical.Vector3 SecondPoint=Second.Support(-Direction);
        return new SupportPoint(FirstPoint-SecondPoint,FirstPoint,SecondPoint);
    }

    private static bool TryTransformBoundsToLocal(
        in PhysicsAabb Bounds,Logical.Vector3 Position,LogicalQuaternion Rotation,out PhysicsAabb Local){
        LogicalQuaternion Inverse=Rotation.Conjugate();
        Span<Logical.Vector3> Corners=stackalloc Logical.Vector3[8];
        int Index=0;
        for(int R=0;R<2;R++){
            for(int U=0;U<2;U++){
                for(int F=0;F<2;F++){
                    Logical.Vector3 Point=new(
                        R==0?Bounds.Min.R:Bounds.Max.R,
                        U==0?Bounds.Min.U:Bounds.Max.U,
                        F==0?Bounds.Min.F:Bounds.Max.F);
                    if(!Inverse.TryRotate(Point-Position,out Corners[Index++])){ Local=default;return false; }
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
        Logical.Vector3 Axis=Abs(Value.R)<=Abs(Value.U)&&Abs(Value.R)<=Abs(Value.F)
            ?Logical.Vector3.UnitR:Abs(Value.U)<=Abs(Value.F)?Logical.Vector3.UnitU:Logical.Vector3.UnitF;
        Logical.Vector3 Result=Logical.Vector3.Cross(Value,Axis);
        return Result.LengthSquared.IsZero?Logical.Vector3.UnitR:Result;
    }

    private static LogicalScalar Abs(LogicalScalar Value)=>Value<LogicalScalar.Zero?-Value:Value;
    private static LogicalScalar Min(LogicalScalar Left,LogicalScalar Right)=>Left<Right?Left:Right;
    private static LogicalScalar Max(LogicalScalar Left,LogicalScalar Right)=>Left>Right?Left:Right;
    private static LogicalScalar Clamp(LogicalScalar Value,LogicalScalar Minimum,LogicalScalar Maximum)=>
        Value<Minimum?Minimum:Value>Maximum?Maximum:Value;

    private readonly struct ShapeProxy {
        private readonly Collider Collider;
        private readonly LogicalQuaternion Rotation;
        private readonly PhysicsShapeAsset? Asset;
        private readonly Logical.Vector3 TriangleA;
        private readonly Logical.Vector3 TriangleB;
        private readonly Logical.Vector3 TriangleC;
        private readonly Logical.Vector3 TriangleNormal;
        private readonly bool IsTriangle;

        public ShapeProxy(in PhysicsCollisionShape Shape){
            this.Collider=Shape.Collider;
            this.Rotation=Shape.Rotation;
            if(!Shape.Rotation.TryRotate(Shape.Collider.Center,out Logical.Vector3 RotatedCenter)){ throw new OverflowException(); }
            this.Center=Shape.Position+RotatedCenter;
            this.Asset=Shape.Asset;
            this.TriangleA=default;
            this.TriangleB=default;
            this.TriangleC=default;
            this.TriangleNormal=default;
            this.IsTriangle=false;
        }

        public ShapeProxy(
            Logical.Vector3 Position,LogicalQuaternion Rotation,
            Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C){
            this.Collider=default;
            this.Center=Position;
            this.Rotation=Rotation;
            this.Asset=null;
            this.TriangleA=A;
            this.TriangleB=B;
            this.TriangleC=C;
            // A を見る側に指定すると、頂点の順で決まる向きのまま単位法線になる。大きい三角形でも桁あふれしない。
            Logical.Vector3 Unit=FaceToward(A,B,C,A);
            this.TriangleNormal=Unit==Logical.Vector3.Zero?Logical.Vector3.UnitU:Unit;
            this.IsTriangle=true;
        }

        public Logical.Vector3 Center { get; }

        public Logical.Vector3 Support(Logical.Vector3 Direction){
            LogicalQuaternion Inverse=this.Rotation.Conjugate();
            if(!Inverse.TryRotate(Direction,out Logical.Vector3 LocalDirection)){ throw new OverflowException(); }
            Logical.Vector3 Local;
            if(this.IsTriangle){
                LogicalScalar ADot=Logical.Vector3.Dot(this.TriangleA,LocalDirection);
                LogicalScalar BDot=Logical.Vector3.Dot(this.TriangleB,LocalDirection);
                LogicalScalar CDot=Logical.Vector3.Dot(this.TriangleC,LocalDirection);
                Local=ADot>=BDot&&ADot>=CDot?this.TriangleA:BDot>=CDot?this.TriangleB:this.TriangleC;
                Local+=this.TriangleNormal*(Logical.Vector3.Dot(this.TriangleNormal,LocalDirection)>=LogicalScalar.Zero?TriangleHalfThickness:-TriangleHalfThickness);
            }
            else {
                Local=this.Collider.Shape switch {
                    ColliderShape.Box=>new Logical.Vector3(
                        LocalDirection.R>=LogicalScalar.Zero?this.Collider.HalfExtents.R:-this.Collider.HalfExtents.R,
                        LocalDirection.U>=LogicalScalar.Zero?this.Collider.HalfExtents.U:-this.Collider.HalfExtents.U,
                        LocalDirection.F>=LogicalScalar.Zero?this.Collider.HalfExtents.F:-this.Collider.HalfExtents.F),
                    ColliderShape.Sphere=>NormalizeOrAxis(LocalDirection)*this.Collider.Radius,
                    ColliderShape.Capsule=>new Logical.Vector3(
                        LogicalScalar.Zero,
                        LocalDirection.U>=LogicalScalar.Zero?this.Collider.HalfHeight:-this.Collider.HalfHeight,
                        LogicalScalar.Zero)+NormalizeOrAxis(LocalDirection)*this.Collider.Radius,
                    ColliderShape.ConvexAsset when this.Asset is { Kind:PhysicsShapeAssetKind.Convex } Asset=>Asset.Support(LocalDirection),
                    ColliderShape.StaticTriangleMesh when this.Asset is { } Mesh=>Mesh.Support(LocalDirection),
                    ColliderShape.Compound when this.Asset is { Kind:PhysicsShapeAssetKind.Compound } Compound=>Compound.Support(LocalDirection),
                    _=>throw new InvalidOperationException("The collider is not support-mapped."),
                };
                Local+=this.Collider.Center;
            }
            if(!this.Rotation.TryRotate(Local,out Logical.Vector3 Rotated)){ throw new OverflowException(); }
            return this.Center+Rotated;
        }

        private static Logical.Vector3 NormalizeOrAxis(Logical.Vector3 Value)=>Value.TryNormalize(out Logical.Vector3 Unit)?Unit:Logical.Vector3.UnitR;
    }
}
