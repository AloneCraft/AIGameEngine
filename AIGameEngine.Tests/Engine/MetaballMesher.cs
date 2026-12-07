using System.Numerics;
using AIGameEngine.Engine.Core.Geometry;
namespace AIGameEngine.Tests;
using AIGameEngine.Engine;
public sealed class MetaballMesher{
    [Theory,Trait("Category","Unit")][InlineData(0.4f,1)][InlineData(1.3f,2)]public void TheSurfaceIsClosedAndCombinesAccordingToEmitterSeparation(float Distance,int ExpectedParts){
        var Mesh=Engine.Core.Geometry.MetaballMesher.Build([new(new(-Distance,0,0),1,1),new(new(Distance,0,0),1,1)],.3f,32);
        Assert.NotEmpty(Mesh.Indices);
        var Adjacent=new List<int>[Mesh.Positions.Length];
        for(int Index=0;Index<Adjacent.Length;Index++){Adjacent[Index]=[];}
        Dictionary<(int,int),int>Edges=[];
        for(int I=0;I<Mesh.Indices.Length;I+=3){
            int A=(int)Mesh.Indices[I],B=(int)Mesh.Indices[I+1],C=(int)Mesh.Indices[I+2];
            RecordEdge(A,B);RecordEdge(B,C);RecordEdge(C,A);
            var Face=Vector3.Cross(Mesh.Positions[B]-Mesh.Positions[A],Mesh.Positions[C]-Mesh.Positions[A]);
            Assert.True(Vector3.Dot(Face,Mesh.Normals[A]+Mesh.Normals[B]+Mesh.Normals[C])>0);
        }
        Assert.All(Edges.Values,Count=>Assert.Equal(2,Count));
        HashSet<int>Visited=[];
        var Parts=0;
        for(int Vertex=0;Vertex<Adjacent.Length;Vertex++){
            if(Adjacent[Vertex].Count==0||!Visited.Add(Vertex)){continue;}
            Parts++;
            Stack<int>Pending=new([Vertex]);
            while(Pending.TryPop(out int Current)){
                foreach(int Neighbor in Adjacent[Current]){
                    if(Visited.Add(Neighbor)){Pending.Push(Neighbor);}
                }
            }
        }
        Assert.Equal(ExpectedParts,Parts);
        void RecordEdge(int A,int B){
            Adjacent[A].Add(B);
            Adjacent[B].Add(A);
            (int,int)Key;
            if(A<B){
                Key=(A,B);
            }else{
                Key=(B,A);
            }
            Edges[Key]=Edges.GetValueOrDefault(Key)+1;
        }
    }
    [Fact,Trait("Category","Unit")]public void ThresholdAboveThePeakAndEmptyInputProduceNoSurface(){
        Assert.Empty(Engine.Core.Geometry.MetaballMesher.Build([new(Vector3.Zero,1,1)],2,24).Indices);
        Assert.Empty(Engine.Core.Geometry.MetaballMesher.Build([],0.5f,24).Indices);
    }
}
