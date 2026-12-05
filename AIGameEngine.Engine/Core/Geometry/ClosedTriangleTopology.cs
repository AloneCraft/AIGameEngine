namespace AIGameEngine.Engine.Core.Geometry;
/// <summary>位置が同じ頂点を統合した表面が、単一の閉じた連結成分か確かめる。</summary>
public static class ClosedTriangleTopology{
    private struct EdgeUse{
        internal int Count,Orientation,FirstTriangle,SecondTriangle;
    }
    public static bool TryValidate(int VertexCount,IReadOnlyList<int>Indices,Func<int,int,int,bool>HasArea,out string Error){
        if(VertexCount<4||Indices.Count<12||Indices.Count%3!=0){
            Error="a closed triangulated volume requires at least four vertices and four triangles";
            return false;
        }
        Dictionary<(int First,int Second),EdgeUse>Edges=[];
        var Referenced=new bool[VertexCount];
        for(var Index=0;Index<Indices.Count;Index+=3){
            var A=Indices[Index];var B=Indices[Index+1];var C=Indices[Index+2];
            var Triangle=Index/3;
            if((uint)A>=(uint)VertexCount||(uint)B>=(uint)VertexCount||(uint)C>=(uint)VertexCount){
                Error=$"triangle {Triangle} references an unknown vertex";
                return false;
            }
            if(A==B||B==C||C==A){
                Error=$"triangle {Triangle} is degenerate ({A},{B},{C})";
                return false;
            }
            if(!HasArea(A,B,C)){
                Error=$"triangle {Triangle} has zero area";
                return false;
            }
            Referenced[A]=Referenced[B]=Referenced[C]=true;
            AddEdge(A,B,Triangle);
            AddEdge(B,C,Triangle);
            AddEdge(C,A,Triangle);
        }
        for(var Index=0;Index<Referenced.Length;Index++){
            if(Referenced[Index]){continue;}
            Error=$"vertex {Index} is not referenced";
            return false;
        }
        var Parents=Enumerable.Range(0,Indices.Count/3).ToArray();
        foreach(var(Edge,Use)in Edges){
            if(Use.Count!=2){
                Error=$"edge ({Edge.First},{Edge.Second}) is shared {Use.Count} time(s)";
                return false;
            }
            if(Use.Orientation!=0){
                Error=$"edge ({Edge.First},{Edge.Second}) has inconsistent winding";
                return false;
            }
            Parents[Find(Use.SecondTriangle)]=Find(Use.FirstTriangle);
        }
        var Root=Find(Parents[0]);
        for(var Triangle=1;Triangle<Parents.Length;Triangle++){
            if(Find(Triangle)==Root){continue;}
            Error=$"triangle {Triangle} belongs to a disconnected shell";
            return false;
        }
        Error="";
        return true;
        void AddEdge(int From,int To,int Triangle){
            (int,int)Key;
            if(From<To){
                Key=(From,To);
            }else{
                Key=(To,From);
            }
            Edges.TryGetValue(Key,out var Use);
            if(Use.Count==0){Use.FirstTriangle=Triangle;}else if(Use.Count==1){Use.SecondTriangle=Triangle;}
            Use.Count++;
            if(From<To){
                Use.Orientation+=1;
            }else{
                Use.Orientation+=-1;
            }
            Edges[Key]=Use;
        }
        int Find(int Index){
            while(Parents[Index]!=Index){
                Parents[Index]=Parents[Parents[Index]];
                Index=Parents[Index];
            }
            return Index;
        }
    }
}
