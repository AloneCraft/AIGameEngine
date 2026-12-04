using System.Numerics;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Runtime.Windows;
internal static partial class RuntimeCutVisualGeometry{
    private readonly record struct MappedTriangle(int Part,Vertex A,Vertex B,Vertex C);
    private readonly record struct PositionCell(long R,long U,long F);
    internal static bool TryBuildSolid(IReadOnlyList<CutVisualPart>Source,FractureMesh Boundary,
        IReadOnlyList<PlaneCutPiece>Pieces,IReadOnlyList<int[]>Sources,Logical.Vector3 ColliderCenter,
        StageMaterialCreateInfo CapMaterial,out CutVisualPart[][]Visuals,out string Error){
        Visuals=[];
        Error="CUT018: Each rendered triangle must match one outward triangle of the closed collider.";
        if(Source.Count==0||!ColliderCenter.TryToSingle(out var Center)){return false;}
        var Positions=new Vector3[Boundary.Vertices.Count];
        var Min=new Vector3(float.PositiveInfinity);
        var Max=new Vector3(float.NegativeInfinity);
        for(var Index=0;Index<Positions.Length;Index++){
            if(!Boundary.Vertices[Index].TryToSingle(out var Position)){return false;}
            Positions[Index]=Position;
            Min=Vector3.Min(Min,Position);Max=Vector3.Max(Max,Position);
        }
        var Extent=Max-Min;
        var Tolerance=MathF.Max(2e-6f,MathF.Max(Extent.X,MathF.Max(Extent.Y,Extent.Z))*2e-5f);
        try{
            if(!TryMapTriangles(Source,Boundary,Positions,Center,Tolerance,out var Map)){return false;}
            var Output=new CutVisualPart[Pieces.Count][];
            for(var Index=0;Index<Pieces.Count;Index++){
                if(!TryBuildSolidPiece(Source,Map,Pieces[Index],Sources[Index],CapMaterial,out Output[Index])){return false;}
            }
            Visuals=Output;
            Error="";
            return true;
        }catch(OverflowException){
            return false;
        }
    }
    private static bool TryMapTriangles(IReadOnlyList<CutVisualPart>Visuals,FractureMesh Boundary,
        Vector3[]Positions,Vector3 Center,float Tolerance,out MappedTriangle[]Map){
        var Mapping=new MappedTriangle[Boundary.Indices.Count/3];
        Map=Mapping;
        Dictionary<Vector3,int>Exact=new(Positions.Length);
        Dictionary<PositionCell,List<int>>Cells=[];
        for(var Index=0;Index<Positions.Length;Index++){
            var Position=Positions[Index];
            if(!Exact.TryAdd(Position,Index)){return false;}
            var Cell=ToCell(Position);
            if(!Cells.TryGetValue(Cell,out var List)){Cells.Add(Cell,List=[]);}
            List.Add(Index);
        }
        Dictionary<(int,int,int),int>Targets=new(Mapping.Length);
        for(var Triangle=0;Triangle<Mapping.Length;Triangle++){
            var Offset=Triangle*3;
            if(!Targets.TryAdd(Cycle(Boundary.Indices[Offset],Boundary.Indices[Offset+1],Boundary.Indices[Offset+2]),Triangle)){
                return false;
            }
        }
        Span<Vertex>Vertices=stackalloc Vertex[3];
        for(var PartIndex=0;PartIndex<Visuals.Count;PartIndex++){
            var Part=Visuals[PartIndex];
            if(!TryGetVisualTransform(Part,out var NormalMatrix,out var Mirror)){return false;}
            for(var Offset=0;Offset<Part.Mesh.Indices.Count;Offset+=3){
                if(!TryReadVisualTriangle(Part,Offset,Center,NormalMatrix,Mirror,Vertices)){return false;}
                var A=FindPosition(Vertices[0].Position);
                var B=FindPosition(Vertices[1].Position);
                var C=FindPosition(Vertices[2].Position);
                if(A<0||B<0||C<0||!Targets.Remove(Cycle(A,B,C),out var Target)){return false;}
                Mapping[Target]=new(PartIndex,Vertices[0],Vertices[1],Vertices[2]);
            }
        }
        return Targets.Count==0;
        PositionCell ToCell(Vector3 Value)=>new(checked((long)MathF.Floor(Value.X/Tolerance)),
            checked((long)MathF.Floor(Value.Y/Tolerance)),checked((long)MathF.Floor(Value.Z/Tolerance)));
        int FindPosition(Vector3 Position){
            if(Exact.TryGetValue(Position,out var Match)){return Match;}
            var Cell=ToCell(Position);
            var Best=-1;
            var BestDistance=Tolerance*Tolerance;
            var Ambiguous=false;
            for(var R=-1;R<=1;R++){
                for(var U=-1;U<=1;U++){
                    for(var F=-1;F<=1;F++){
                        if(!Cells.TryGetValue(new(Cell.R+R,Cell.U+U,Cell.F+F),out var Candidates)){continue;}
                        foreach(var Candidate in Candidates){
                            var Distance=Vector3.DistanceSquared(Position,Positions[Candidate]);
                            if(Distance>BestDistance){continue;}
                            if(Distance==BestDistance&&Best>=0){Ambiguous=true;}else{Best=Candidate;BestDistance=Distance;Ambiguous=false;}
                        }
                    }
                }
            }
            if(Ambiguous){
                return-1;
            }else{
                return Best;
            }
        }
    }
    private static(int,int,int)Cycle(int A,int B,int C){
        if(A<=B&&A<=C){
            return(A,B,C);
        }else if(B<=C){
            return(B,C,A);
        }else{
            return(C,A,B);
        }
    }
    private static bool TryBuildSolidPiece(IReadOnlyList<CutVisualPart>Visuals,MappedTriangle[]Map,PlaneCutPiece Piece,
        int[]Sources,StageMaterialCreateInfo CapMaterial,out CutVisualPart[]Parts){
        Parts=[];
        if(!Piece.Fragment.LocalCenter.TryToSingle(out var Center)){return false;}
        var Mesh=Piece.Mesh;
        var LocalPositions=new Vector3[Mesh.Vertices.Count];
        for(var Index=0;Index<LocalPositions.Length;Index++){
            if(!Mesh.Vertices[Index].TryToSingle(out LocalPositions[Index])){return false;}
        }
        var Outputs=new MeshOutput?[Visuals.Count];
        var Cap=new MeshOutput();
        for(var Triangle=0;Triangle<Sources.Length;Triangle++){
            var Index=Triangle*3;
            var A=LocalPositions[Mesh.Indices[Index]];
            var B=LocalPositions[Mesh.Indices[Index+1]];
            var C=LocalPositions[Mesh.Indices[Index+2]];
            if(Sources[Triangle]>=0){
                var Source=Map[Sources[Triangle]];
                var EdgeB=Source.B.Position-Source.A.Position;
                var EdgeC=Source.C.Position-Source.A.Position;
                var Cross=Vector3.Cross(EdgeB,EdgeC);
                var Denominator=Cross.LengthSquared();
                if(Denominator<=0||!float.IsFinite(Denominator)){return false;}
                (Outputs[Source.Part]??=new()).Add(Interpolate(A),Interpolate(B),Interpolate(C));
                Vertex Interpolate(Vector3 Local){
                    var FromA=Local+Center-Source.A.Position;
                    var V=Vector3.Dot(Vector3.Cross(FromA,EdgeC),Cross)/Denominator;
                    var W=Vector3.Dot(Vector3.Cross(EdgeB,FromA),Cross)/Denominator;
                    var U=1-V-W;
                    return new(Local,Source.A.Normal*U+Source.B.Normal*V+Source.C.Normal*W,
                        Source.A.Tangent*U+Source.B.Tangent*V+Source.C.Tangent*W,
                        Source.A.Uv*U+Source.B.Uv*V+Source.C.Uv*W);
                }
            }else{
                var Normal=Normalize(Vector3.Cross(B-A,C-A),Vector3.UnitY);
                var Tangent=TangentOf(Normal);
                var Across=Vector3.Cross(Normal,Tangent);
                Cap.Add(Corner(A),Corner(B),Corner(C));
                Vertex Corner(Vector3 Local)=>new(Local,Normal,new(Tangent,1),
                    new(Vector3.Dot(Local+Center,Tangent),Vector3.Dot(Local+Center,Across)));
            }
        }
        List<CutVisualPart>Result=[];
        for(var Index=0;Index<Outputs.Length;Index++){
            if(Outputs[Index]is{}Output){Result.Add(new(Output.ToMesh(),Visuals[Index].Material,Matrix4x4.Identity));}
        }
        if(Cap.Count>0){Result.Add(new(Cap.ToMesh(),CapMaterial,Matrix4x4.Identity));}
        Parts=Result.ToArray();
        return Parts.Length>0;
    }
}
