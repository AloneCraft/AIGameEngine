namespace AIGameEngine.Runtime.Physics;
/// <summary>切断前のメッシュの座標枠にある閉じた破片。各片には新しい断面の三角形が含まれる。</summary>
public sealed record MeshSurfaceCut(IReadOnlyList<FractureMesh>Negative,IReadOnlyList<FractureMesh>Positive,int SectionCount){
    internal FractureMesh SourceBoundary{get;init;}=null!;
    internal int[][]NegativeSources{get;init;}=[];
    internal int[][]PositiveSources{get;init;}=[];
}
/// <summary>閉じた三角形メッシュを、実行時に指定した平面で切断する。</summary>
public static class RuntimeMeshSurfaceCut{
    private readonly record struct Triangle(int A,int B,int C,byte Slot,int Source);
    private readonly record struct Edge(int From,int To,int FirstTriangle,int SecondTriangle=-1);
    private readonly record struct Point2(LogicalScalar X,LogicalScalar Y);
    /// <summary>輪郭が交差・接触しない切断の表面形状を作る。入れ子の輪郭は診断を返す。</summary>
    public static bool TrySplit(PhysicsShapeAsset Source,Logical.Vector3 Point,Logical.Vector3 Normal,
        out MeshSurfaceCut?Result,out string Error)=>TrySplit(Source,Point,Normal,default,out Result,out Error);
    internal static bool TrySplit(PhysicsShapeAsset Source,Logical.Vector3 Point,Logical.Vector3 Normal,
        Logical.Vector3 Origin,out MeshSurfaceCut?Result,out string Error){
        ArgumentNullException.ThrowIfNull(Source);
        Result=null;
        Error="CUT010: An indexed triangle mesh and a nonzero plane normal are required.";
        if(Source.Kind is not(PhysicsShapeAssetKind.Convex or PhysicsShapeAssetKind.StaticTriangleMesh)||
            Source.Indices.Count<12){return false;}
        try{
            if(!Normal.TryNormalize(out var Unit)){return false;}
            List<Logical.Vector3>Vertices=[];
            Dictionary<Logical.Vector3,int>ByPosition=[];
            var Indices=new int[Source.Indices.Count];
            for(var Index=0;Index<Indices.Length;Index++){
                var Position=Source.Vertices[Source.Indices[Index]]-Origin;
                if(!ByPosition.TryGetValue(Position,out var Mapped)){
                    Mapped=Vertices.Count;
                    ByPosition.Add(Position,Mapped);
                    Vertices.Add(Position);
                }
                Indices[Index]=Mapped;
            }
            return Split(new FractureMesh(Vertices,Indices),Point,Unit,out Result,out Error);
        }catch(OverflowException){
            Error="CUT010: The cut exceeds the logical coordinate range.";
            return false;
        }catch(ArgumentException Exception){
            Error="CUT010: "+Exception.Message;
            return false;
        }
    }
    internal static bool Split(FractureMesh Original,Logical.Vector3 Point,Logical.Vector3 Unit,
        out MeshSurfaceCut?Result,out string Error){
        Result=null;
        if(!Original.TryGetTopologyError(out var TopologyError)||Original.SignedVolume()<=LogicalScalar.Zero){
            Error="CUT011: The source must be an outward-oriented closed shell. "+TopologyError;
            return false;
        }
        List<Logical.Vector3>Vertices=new(Original.Vertices);
        Dictionary<Logical.Vector3,int>ByPosition=new(Vertices.Count);
        for(var Index=0;Index<Vertices.Count;Index++){ByPosition.Add(Vertices[Index],Index);}
        var SourceIndices=Original.Indices;
        var Distances=Vertices.Select(Vertex=>Logical.Vector3.Dot(Vertex-Point,Unit)).ToArray();
        Error="CUT012: The plane does not cross the interior of the solid.";
        if(!Distances.Any(Value=>Value<LogicalScalar.Zero)||!Distances.Any(Value=>Value>LogicalScalar.Zero)){return false;}
        Dictionary<(int,int),int>Intersections=[];
        List<Triangle>Negative=[],Positive=[];
        Span<int>Corners=stackalloc int[3];
        Span<int>Polygon=stackalloc int[4];
        for(var Index=0;Index<SourceIndices.Count;Index+=3){
            var A=SourceIndices[Index];
            var B=SourceIndices[Index+1];
            var C=SourceIndices[Index+2];
            var Slot=Original.Slots[Index/3];
            if(Distances[A].IsZero&&Distances[B].IsZero&&Distances[C].IsZero){
                var Face=Logical.Vector3.Cross(Vertices[B]-Vertices[A],Vertices[C]-Vertices[A]);
                List<Triangle>Interior;
                if(Logical.Vector3.Dot(Face,Unit)>LogicalScalar.Zero){
                    Interior=Negative;
                }else{
                    Interior=Positive;
                }
                Interior.Add(new(A,B,C,Slot,Index/3));
                continue;
            }
            Corners[0]=A;Corners[1]=B;Corners[2]=C;
            Clip(Corners,Polygon,Negative,false,Slot,Index/3);
            Clip(Corners,Polygon,Positive,true,Slot,Index/3);
        }
        Error="CUT013: The cut does not form matching closed section contours.";
        if(!TryBuildEdges(Negative,out var NegativeEdges)||!TryBuildEdges(Positive,out var PositiveEdges)){return false;}
        var Boundary=NegativeEdges.Values.Where(Edge=>Edge.SecondTriangle<0).ToArray();
        if(Boundary.Length==0||Boundary.Length!=PositiveEdges.Values.Count(Edge=>Edge.SecondTriangle<0)){return false;}
        SortedDictionary<int,int>Next=[];
        foreach(var Edge in Boundary){
            if(!OnPlane(Edge.From)||!OnPlane(Edge.To)||
                !PositiveEdges.TryGetValue(Key(Edge.From,Edge.To),out var Other)||Other.SecondTriangle>=0||
                Edge.From!=Other.To||!Next.TryAdd(Edge.To,Edge.From)){return false;}
        }
        List<int[]>Loops=[];
        while(Next.Count>0){
            var Start=Next.First().Key;
            List<int>Loop=[];
            var Current=Start;
            do{
                Loop.Add(Current);
                if(!Next.Remove(Current,out Current)){return false;}
            }while(Current!=Start);
            if(Loop.Count<3){return false;}
            Loops.Add(Loop.ToArray());
        }
        var Drop=DominantAxis(Unit);
        var SurfacePoints=Vertices.Select(Vertex=>Project(Vertex-Point,Drop)).ToArray();
        Error="CUT014: Section contours intersect, touch, contain a hole or cannot be triangulated.";
        if(!SeparateContours(Loops,SurfacePoints)){return false;}
        int Orientation;
        if(Component(Unit,Drop)>LogicalScalar.Zero){
            Orientation=1;
        }else{
            Orientation=-1;
        }
        foreach(var Loop in Loops){
            if(!Triangulate(Loop,SurfacePoints,Orientation,Negative,Positive)){return false;}
        }
        Error="CUT015: The cut did not produce closed fragments with positive volumes.";
        if(!TryBuildFragments(Negative,Vertices,out var Below,out var BelowSources)||
            !TryBuildFragments(Positive,Vertices,out var Above,out var AboveSources)){return false;}
        Result=new(Below,Above,Loops.Count){SourceBoundary=Original,NegativeSources=BelowSources,PositiveSources=AboveSources};
        Error=string.Empty;
        return true;
        bool OnPlane(int Index)=>Index>=Distances.Length||Distances[Index].IsZero;
        void Clip(ReadOnlySpan<int>Triangle,Span<int>Output,List<Triangle>Side,bool KeepPositive,byte Slot,int Source){
            var Count=0;
            var Previous=Triangle[^1];
            foreach(var Current in Triangle){
                var Before=Distances[Previous];
                var After=Distances[Current];
                if(Before<LogicalScalar.Zero&&After>LogicalScalar.Zero||Before>LogicalScalar.Zero&&After<LogicalScalar.Zero){
                    var Pair=Key(Previous,Current);
                    if(!Intersections.TryGetValue(Pair,out var Crossing)){
                        var Start=Vertices[Pair.Item1];
                        var End=Vertices[Pair.Item2];
                        var StartDistance=Distances[Pair.Item1];
                        var Position=Start+(End-Start)*(StartDistance/(StartDistance-Distances[Pair.Item2]));
                        if(!ByPosition.TryGetValue(Position,out Crossing)){
                            Crossing=Vertices.Count;
                            Vertices.Add(Position);
                            ByPosition.Add(Position,Crossing);
                        }
                        Intersections.Add(Pair,Crossing);
                    }
                    Output[Count++]=Crossing;
                }
                bool 選んだ真偽値か;
                if(KeepPositive){
                    選んだ真偽値か=After>=LogicalScalar.Zero;
                }else{
                    選んだ真偽値か=After<=LogicalScalar.Zero;
                }
                if(選んだ真偽値か){Output[Count++]=Current;}
                Previous=Current;
            }
            for(var Index=1;Index+1<Count;Index++){Side.Add(new(Output[0],Output[Index],Output[Index+1],Slot,Source));}
        }
    }
    private static(int,int)Key(int A,int B){
        if(A<B){
            return(A,B);
        }else{
            return(B,A);
        }
    }
    private static bool TryBuildEdges(IReadOnlyList<Triangle>Triangles,out Dictionary<(int,int),Edge>Result){
        Dictionary<(int,int),Edge>Edges=[];
        Result=Edges;
        for(var Index=0;Index<Triangles.Count;Index++){
            var T=Triangles[Index];
            if(!Add(T.A,T.B,Index)||!Add(T.B,T.C,Index)||!Add(T.C,T.A,Index)){return false;}
        }
        return true;
        bool Add(int From,int To,int Index){
            if(From==To){return false;}
            var Pair=Key(From,To);
            if(!Edges.TryGetValue(Pair,out var Existing)){
                Edges.Add(Pair,new(From,To,Index));
                return true;
            }
            if(Existing.From==From||Existing.SecondTriangle>=0){return false;}
            Edges[Pair]=Existing with{SecondTriangle=Index};
            return true;
        }
    }
    private static bool TryBuildFragments(IReadOnlyList<Triangle>Triangles,IReadOnlyList<Logical.Vector3>Vertices,
        out FractureMesh[]Pieces,out int[][]TriangleSources){
        Pieces=[];TriangleSources=[];
        if(!TryBuildEdges(Triangles,out var Edges)||Edges.Values.Any(Edge=>Edge.SecondTriangle<0)){return false;}
        var Parents=Enumerable.Range(0,Triangles.Count).ToArray();
        foreach(var Edge in Edges.Values){Parents[Find(Edge.SecondTriangle)]=Find(Edge.FirstTriangle);}
        List<FractureMesh>Meshes=[];
        List<int[]>Sources=[];
        foreach(var Component in Enumerable.Range(0,Triangles.Count).GroupBy(Find)){
            List<Logical.Vector3>Points=[];
            List<int>Indices=[];
            List<byte>Slots=[];
            List<int>SourceIndices=[];
            Dictionary<int,int>LocalIndices=[];
            foreach(var Index in Component){
                var T=Triangles[Index];
                Indices.Add(Map(T.A));Indices.Add(Map(T.B));Indices.Add(Map(T.C));
                Slots.Add(T.Slot);
                SourceIndices.Add(T.Source);
            }
            var Mesh=new FractureMesh(Points,Indices,Slots);
            if(!Mesh.IsClosedManifold()||Mesh.SignedVolume()<=LogicalScalar.Zero){return false;}
            Meshes.Add(Mesh);
            Sources.Add(SourceIndices.ToArray());
            int Map(int Index){
                if(LocalIndices.TryGetValue(Index,out var Local)){return Local;}
                Local=Points.Count;
                LocalIndices.Add(Index,Local);
                Points.Add(Vertices[Index]);
                return Local;
            }
        }
        Pieces=Meshes.ToArray();
        TriangleSources=Sources.ToArray();
        return Pieces.Length>0;
        int Find(int Index){
            while(Parents[Index]!=Index){
                Parents[Index]=Parents[Parents[Index]];
                Index=Parents[Index];
            }
            return Index;
        }
    }
    private static bool Triangulate(int[]Loop,Point2[]Points,int Orientation,List<Triangle>Negative,List<Triangle>Positive){
        List<int>Ring=new(Loop);
        while(Ring.Count>3){
            var EarFound=false;
            for(var Index=0;Index<Ring.Count;Index++){
                var A=Ring[(Index+Ring.Count-1)%Ring.Count];
                var B=Ring[Index];
                var C=Ring[(Index+1)%Ring.Count];
                if(Turn(Points[A],Points[B],Points[C])*Orientation<=LogicalScalar.Zero){continue;}
                if(Ring.Any(Vertex=>Vertex!=A&&Vertex!=B&&Vertex!=C&&
                    InsideTriangle(Points[Vertex],Points[A],Points[B],Points[C],Orientation))){continue;}
                AddCap(A,B,C);
                Ring.RemoveAt(Index);
                EarFound=true;
                break;
            }
            if(!EarFound){return false;}
        }
        if(Turn(Points[Ring[0]],Points[Ring[1]],Points[Ring[2]])*Orientation<=LogicalScalar.Zero){return false;}
        AddCap(Ring[0],Ring[1],Ring[2]);
        return true;
        void AddCap(int A,int B,int C){
            Negative.Add(new(A,B,C,FractureMesh.InteriorSlot,-1));
            Positive.Add(new(C,B,A,FractureMesh.InteriorSlot,-1));
        }
    }
    private static bool SeparateContours(IReadOnlyList<int[]>Loops,Point2[]Points){
        for(var First=0;First<Loops.Count;First++){
            var A=Loops[First];
            for(var Second=First;Second<Loops.Count;Second++){
                var B=Loops[Second];
                for(var EdgeA=0;EdgeA<A.Length;EdgeA++){
                    var NextA=(EdgeA+1)%A.Length;
                    if(Points[A[EdgeA]]==Points[A[NextA]]){return false;}
                    var 最初の辺B=0;
                    if(First==Second){
                        最初の辺B=EdgeA+1;
                    }
                    for(var EdgeB=最初の辺B;EdgeB<B.Length;EdgeB++){
                        var NextB=(EdgeB+1)%B.Length;
                        if(First==Second&&(NextA==EdgeB||NextB==EdgeA)){continue;}
                        if(Intersects(Points[A[EdgeA]],Points[A[NextA]],Points[B[EdgeB]],Points[B[NextB]])){return false;}
                    }
                }
                if(First!=Second&&(InPolygon(Points[A[0]],B,Points)||InPolygon(Points[B[0]],A,Points))){return false;}
            }
        }
        return true;
    }
    private static bool InPolygon(Point2 Point,int[]Ring,Point2[]Points){
        var Inside=false;
        for(var I=0;I<Ring.Length;I++){
            var A=Points[Ring[I]];
            var B=Points[Ring[(I+1)%Ring.Length]];
            if((A.Y>Point.Y)!=(B.Y>Point.Y)&&((Turn(A,B,Point)>LogicalScalar.Zero)==(B.Y>A.Y))){Inside=!Inside;}
        }
        return Inside;
    }
    private static bool Intersects(Point2 A,Point2 B,Point2 C,Point2 D){
        var ABC=Turn(A,B,C);
        var ABD=Turn(A,B,D);
        var CDA=Turn(C,D,A);
        var CDB=Turn(C,D,B);
        if(ABC.IsZero&&Between(A,B,C)||ABD.IsZero&&Between(A,B,D)||
            CDA.IsZero&&Between(C,D,A)||CDB.IsZero&&Between(C,D,B)){return true;}
        return!ABC.IsZero&&!ABD.IsZero&&!CDA.IsZero&&!CDB.IsZero&&
            (ABC>LogicalScalar.Zero)!=(ABD>LogicalScalar.Zero)&&(CDA>LogicalScalar.Zero)!=(CDB>LogicalScalar.Zero);
    }
    private static bool Between(Point2 A,Point2 B,Point2 P)=>
        (A.X<=P.X&&P.X<=B.X||B.X<=P.X&&P.X<=A.X)&&(A.Y<=P.Y&&P.Y<=B.Y||B.Y<=P.Y&&P.Y<=A.Y);
    private static bool InsideTriangle(Point2 P,Point2 A,Point2 B,Point2 C,int Orientation)=>
        Turn(A,B,P)*Orientation>=LogicalScalar.Zero&&Turn(B,C,P)*Orientation>=LogicalScalar.Zero&&
        Turn(C,A,P)*Orientation>=LogicalScalar.Zero;
    private static LogicalScalar Turn(Point2 A,Point2 B,Point2 C)=>(B.X-A.X)*(C.Y-A.Y)-(B.Y-A.Y)*(C.X-A.X);
    private static int DominantAxis(Logical.Vector3 Normal){
        var R=Absolute(Normal.R);
        var U=Absolute(Normal.U);
        var F=Absolute(Normal.F);
        if(R>=U&&R>=F){
            return 0;
        }else if(U>=F){
            return 1;
        }else{
            return 2;
        }
    }
    private static LogicalScalar Absolute(LogicalScalar Value){
        if(Value<LogicalScalar.Zero){
            return-Value;
        }else{
            return Value;
        }
    }
    private static LogicalScalar Component(Logical.Vector3 Value,int Axis)=>Axis switch{0=>Value.R,1=>Value.U,_=>Value.F};
    private static Point2 Project(Logical.Vector3 Value,int Drop)=>Drop switch{0=>new(Value.U,Value.F),1=>new(Value.F,Value.R),_=>new(Value.R,Value.U)};
}
