namespace AIGameEngine.Runtime.Physics;
/// <summary>切断で生じた一片。メッシュと衝突形状は Fragment の重心を原点とする。</summary>
public sealed record PlaneCutPiece(FractureFragment Fragment,FractureMesh Mesh,PhysicsShapeAsset Collision);
/// <summary>平面の負側と正側に残る二つの閉じた破片。刃の厚みはゼロ。</summary>
public sealed record PlaneCutResult(PlaneCutPiece Negative,PlaneCutPiece Positive,LogicalScalar CutArea);
public static partial class PrefractureCooker{
    /// <summary>
    /// 閉じた凸メッシュを実行中に与えられた平面で切る。点と法線は元メッシュのローカル座標。
    /// 平面が内部を横切らない場合は破片を作らず、元の形状は変更しない。
    /// </summary>
    public static bool TryCutConvex(PhysicsShapeAsset Source,string CutId,Logical.Vector3 Point,Logical.Vector3 Normal,
        LogicalScalar Density,out PlaneCutResult?Result,out string Error)=>
        TryCutConvex(Source,CutId,Point,Normal,Density,out Result,out Error,null);
    internal static bool TryCutConvex(PhysicsShapeAsset Source,string CutId,Logical.Vector3 Point,Logical.Vector3 Normal,
        LogicalScalar Density,out PlaneCutResult?Result,out string Error,FractureMesh?SourceMesh){
        ArgumentNullException.ThrowIfNull(Source);
        Result=null;
        if(Source.Kind is not(PhysicsShapeAssetKind.StaticTriangleMesh or PhysicsShapeAssetKind.Convex)){
            Error="CUT001: The source must be a closed convex triangle mesh or a convex polyhedron with faces.";
            return false;
        }
        try{
            if(!TryBuildSourcePolyhedron(Source,out var Faces,out _,out Error)){return false;}
            if(SourceMesh is not null){PreserveInteriorFaces(Faces,SourceMesh);}
            return TryCutFaces(Faces,CutId,Point,Normal,Density,out Result,out Error);
        }catch(Exception Exception)when(Exception is OverflowException or ArgumentException or InvalidOperationException){
            Error=$"CUT004: {Exception.Message}";
            return false;
        }
    }
    private static void PreserveInteriorFaces(List<PolygonFace>Faces,FractureMesh Source){
        for(int Triangle=0;Triangle<Source.Slots.Count;Triangle++){
            if(Source.Slots[Triangle]!=FractureMesh.InteriorSlot){continue;}
            var A=Source.Vertices[Source.Indices[Triangle*3]];
            var B=Source.Vertices[Source.Indices[Triangle*3+1]];
            var C=Source.Vertices[Source.Indices[Triangle*3+2]];
            if(!Logical.Vector3.Cross(B-A,C-A).TryNormalize(out var Normal)){continue;}
            // Earlier cuts are supporting planes. Rebuilding the convex shape can triangulate
            // them differently, so identify the whole face by its plane.
            foreach(var Face in Faces){
                if(!Face.IsInterior&&Face.Vertices.All(Vertex=>Abs(Logical.Vector3.Dot(Normal,Vertex-A))<=GeometryTolerance)){
                    Face.IsInterior=true;
                }
            }
        }
    }
    internal static bool TryCutBox(Logical.Vector3 HalfExtents,string CutId,Logical.Vector3 Point,Logical.Vector3 Normal,
        LogicalScalar Density,out PlaneCutResult?Result,out string Error)=>
        TryCutFaces(CreateBoundsFaces(new(-HalfExtents,HalfExtents)),CutId,Point,Normal,Density,out Result,out Error);
    private static bool TryCutFaces(List<PolygonFace>Faces,string CutId,Logical.Vector3 Point,Logical.Vector3 Normal,
        LogicalScalar Density,out PlaneCutResult?Result,out string Error){
        Result=null;
        if(string.IsNullOrWhiteSpace(CutId)||Density<=LogicalScalar.Zero||!Normal.TryNormalize(out var Unit)){
            Error="CUT002: A cut identifier, positive density and nonzero plane normal are required.";
            return false;
        }
        var Distance=Logical.Vector3.Dot(Unit,Point);
        var Negative=Faces.Select(Face=>Face.Clone()).ToList();
        if(!Clip(Negative,new ClipPlane(Unit,Distance,1),out var NegativeArea)||
            !Clip(Faces,new ClipPlane(-Unit,-Distance,0),out var PositiveArea)||
            NegativeArea<=MinimumBondArea||PositiveArea<=MinimumBondArea){
            Error="CUT003: The plane must cross the interior and create two representable fragments.";
            return false;
        }
        LogicalScalar Larger;
        if(NegativeArea>PositiveArea){
            Larger=NegativeArea;
        }else{
            Larger=PositiveArea;
        }
        if(Abs(NegativeArea-PositiveArea)>Larger/LogicalScalar.FromInt64(1000)+GeometryToleranceSquared){
            Error="CUT003: The two sides do not agree on the area of the cut.";
            return false;
        }
        if(!TryBuildCell(CutId,0,Negative,Density,out var Below,out Error)||
            !TryBuildCell(CutId,1,Faces,Density,out var Above,out Error)){
            return false;
        }
        LogicalScalar 選んだ値;
        if(NegativeArea<PositiveArea){
            選んだ値=NegativeArea;
        }else{
            選んだ値=PositiveArea;
        }
        Result=new(new(Below.Fragment,Below.Mesh,Below.Collision),new(Above.Fragment,Above.Mesh,Above.Collision),
            選んだ値);
        return true;
    }
}
