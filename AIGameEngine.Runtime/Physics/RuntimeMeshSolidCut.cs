namespace AIGameEngine.Runtime.Physics;
/// <summary>切断平面の両側に残った、外面と衝突形状を持つ連結した破片。</summary>
public sealed record MeshSolidCut(IReadOnlyList<PlaneCutPiece>Negative,IReadOnlyList<PlaneCutPiece>Positive,int SectionCount){
    internal FractureMesh SourceBoundary{get;init;}=null!;
    internal int[][]SourceTriangles{get;init;}=[];
}
public static class RuntimeMeshSolidCut{
    private const int MaximumCellsPerPiece=64;
    private static readonly LogicalScalar PlaneTolerance=LogicalScalar.FromRatio(1,10_000);
    internal static bool TryFindImpactInterior(IReadOnlyList<Logical.Vector3>Vertices,IReadOnlyList<int>Indices,
        Logical.Vector3 Contact,Logical.Vector3 Inward,LogicalScalar Penetration,out Logical.Vector3 Point){
        Point=default;
        var Reach=Penetration+LogicalScalar.FromRatio(1,100);
        var EdgeTolerance=LogicalScalar.FromRatio(1,1_000_000);
        LogicalScalar?Entry=null;
        List<LogicalScalar>Exits=[];
        for(var Index=0;Index<Indices.Count;Index+=3){
            var A=Vertices[Indices[Index]];
            var AB=Vertices[Indices[Index+1]]-A;
            var AC=Vertices[Indices[Index+2]]-A;
            var Across=Logical.Vector3.Cross(Inward,AC);
            var Determinant=Logical.Vector3.Dot(AB,Across);
            if(Determinant.IsZero){continue;}
            var Offset=Contact-A;
            var U=Logical.Vector3.Dot(Offset,Across)/Determinant;
            if(U<-EdgeTolerance||U>LogicalScalar.One+EdgeTolerance){continue;}
            var Q=Logical.Vector3.Cross(Offset,AB);
            var V=Logical.Vector3.Dot(Inward,Q)/Determinant;
            if(V<-EdgeTolerance||U+V>LogicalScalar.One+EdgeTolerance){continue;}
            var Distance=Logical.Vector3.Dot(AC,Q)/Determinant;
            // With outward winding, positive determinants enter the solid.
            if(Determinant>LogicalScalar.Zero){
                var Gap=Abs(Distance);
                if(Gap<=Reach&&(Entry is not{}Previous||Gap<Abs(Previous)||Gap==Abs(Previous)&&Distance<Previous)){
                    Entry=Distance;
                }
            }else{
                Exits.Add(Distance);
            }
        }
        if(Entry is not{}Start){return false;}
        LogicalScalar?Exit=null;
        foreach(var Candidate in Exits){
            if(Candidate-Start>PlaneTolerance&&(Exit is not{}Previous||Candidate<Previous)){Exit=Candidate;}
        }
        if(Exit is not{}End){return false;}
        Point=Contact+Inward*((Start+End)/2);
        return true;
    }
    private static LogicalScalar Abs(LogicalScalar Value){
        if(Value<LogicalScalar.Zero){
            return-Value;
        }else{
            return Value;
        }
    }
    /// <summary>三角形で囲まれた形状を切り、各片の重心、質量、衝突形状を作る。</summary>
    public static bool TryCut(PhysicsShapeAsset Source,string CutId,Logical.Vector3 Point,Logical.Vector3 Normal,
        LogicalScalar Density,out MeshSolidCut?Result,out string Error)=>
        TryCut(Source,null,CutId,Point,Normal,Density,out Result,out Error);
    internal static bool TryCut(PhysicsShapeAsset Source,FractureMesh?SourceMesh,string CutId,Logical.Vector3 Point,
        Logical.Vector3 Normal,LogicalScalar Density,out MeshSolidCut?Result,out string Error,Logical.Vector3 Origin=default){
        Result=null;
        Error="CUT016: A nonempty cut identifier, positive density and nonzero plane normal are required.";
        if(string.IsNullOrWhiteSpace(CutId)||Density<=LogicalScalar.Zero){return false;}
        try{
            MeshSurfaceCut?Surface;
            if(SourceMesh is null){
                if(!RuntimeMeshSurfaceCut.TrySplit(Source,Point,Normal,Origin,out Surface,out Error)){return false;}
            }else if(!Normal.TryNormalize(out var Unit)||
                !RuntimeMeshSurfaceCut.Split(SourceMesh,Point,Unit,out Surface,out Error)){return false;}
            var Negative=new PlaneCutPiece[Surface!.Negative.Count];
            var Positive=new PlaneCutPiece[Surface.Positive.Count];
            if(!BuildPieces(Surface.Negative,Negative,0)||!BuildPieces(Surface.Positive,Positive,Negative.Length)){
                Error="CUT017: A closed convex partition could not be built within the runtime cell limit.";
                return false;
            }
            Result=new(Negative,Positive,Surface.SectionCount){
                SourceBoundary=Surface.SourceBoundary,SourceTriangles=[..Surface.NegativeSources,..Surface.PositiveSources]};
            Error=string.Empty;
            return true;
            bool BuildPieces(IReadOnlyList<FractureMesh>Meshes,PlaneCutPiece[]Pieces,int Offset){
                for(var Index=0;Index<Meshes.Count;Index++){
                    if(!TryBuildPiece(Meshes[Index],CutId,Index+Offset,Density,out var Piece)){return false;}
                    Pieces[Index]=Piece;
                }
                return true;
            }
        }catch(Exception Exception)when(Exception is OverflowException or ArgumentException or InvalidOperationException){
            Error="CUT017: "+Exception.Message;
            return false;
        }
    }
    private static bool TryBuildPiece(FractureMesh Source,string CutId,int Index,LogicalScalar Density,out PlaneCutPiece Piece){
        Piece=null!;
        var Anchor=Source.Vertices[0];
        var SixVolume=LogicalScalar.Zero;
        var WeightedCenter=Logical.Vector3.Zero;
        for(var I=0;I<Source.Indices.Count;I+=3){
            var A=Source.Vertices[Source.Indices[I]]-Anchor;
            var B=Source.Vertices[Source.Indices[I+1]]-Anchor;
            var C=Source.Vertices[Source.Indices[I+2]]-Anchor;
            var Contribution=Logical.Vector3.Dot(A,Logical.Vector3.Cross(B,C));
            SixVolume+=Contribution;
            WeightedCenter+=(A+B+C)*Contribution;
        }
        if(SixVolume<=LogicalScalar.Zero){return false;}
        var Center=Anchor+WeightedCenter/(4*SixVolume);
        var Mass=SixVolume/LogicalScalar.FromInt64(6)*Density;
        if(Mass<=LogicalScalar.Zero){return false;}
        var Mesh=new FractureMesh(Source.Vertices.Select(Vertex=>Vertex-Center).ToArray(),Source.Indices,Source.Slots);
        var Id=FormattableString.Invariant($"{CutId}.fragment.{Index:D4}");
        if(!TryBuildCollision(Id,Mesh,out var Collision)){return false;}
        Piece=new(new(Index,Id,Center,Mass),Mesh,Collision);
        return true;
    }
    private static bool TryBuildCollision(string Id,FractureMesh Mesh,out PhysicsShapeAsset Collision){
        Collision=null!;
        List<PhysicsShapeAsset>Shapes=[];
        Queue<FractureMesh>Pending=new();
        Pending.Enqueue(Mesh);
        while(Pending.TryDequeue(out var Cell)){
            if(!TrySplitCell(Cell,out var Convex,out var Split)){return false;}
            if(Convex){
                string ShapeId;
                if(Shapes.Count==0&&Pending.Count==0){
                    ShapeId=Id;
                }else{
                    ShapeId=FormattableString.Invariant($"{Id}.cell.{Shapes.Count:D4}");
                }
                Shapes.Add(PhysicsShapeAsset.CreateConvexPolyhedron(ShapeId,Cell.Vertices,Cell.Indices));
                continue;
            }
            if(Shapes.Count+Pending.Count+Split!.Negative.Count+Split.Positive.Count>MaximumCellsPerPiece){return false;}
            foreach(var Subcell in Split.Negative){Pending.Enqueue(Subcell);}
            foreach(var Subcell in Split.Positive){Pending.Enqueue(Subcell);}
        }
        if(Shapes.Count==1){
            Collision=Shapes[0];
        }else{
            Collision=PhysicsShapeAsset.CreateCompound(Id,Shapes);
        }
        return true;
    }
    private static bool TrySplitCell(FractureMesh Mesh,out bool Convex,out MeshSurfaceCut?Split){
        Convex=true;
        Split=null;
        List<(Logical.Vector3 Normal,LogicalScalar Distance)>Tried=[];
        for(var I=0;I<Mesh.Indices.Count;I+=3){
            var A=Mesh.Vertices[Mesh.Indices[I]];
            var B=Mesh.Vertices[Mesh.Indices[I+1]];
            var C=Mesh.Vertices[Mesh.Indices[I+2]];
            if(!Logical.Vector3.Cross(B-A,C-A).TryNormalize(out var Normal)){return false;}
            var Above=false;
            var Below=false;
            foreach(var Vertex in Mesh.Vertices){
                var Offset=Logical.Vector3.Dot(Vertex-A,Normal);
                Above|=Offset>PlaneTolerance;
                Below|=Offset<-PlaneTolerance;
                if(Above&&Below){break;}
            }
            if(!Above){continue;}
            Convex=false;
            if(!Below){continue;}
            var Distance=Logical.Vector3.Dot(A,Normal);
            if(Tried.Any(Plane=>Plane.Normal==Normal&&Plane.Distance==Distance)){continue;}
            Tried.Add((Normal,Distance));
            if(RuntimeMeshSurfaceCut.Split(Mesh,A,Normal,out Split,out _)){return true;}
        }
        return Convex;
    }
}
