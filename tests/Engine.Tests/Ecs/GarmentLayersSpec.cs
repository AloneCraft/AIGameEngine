using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Rendering;
using Xunit;
namespace GarmentLayersTests;
file static class Crossing{
    /// <summary>片方の布の辺が、もう片方の布の面を突き抜けている数。</summary>
    internal static int Count(ReadOnlySpan<Vector3>A,int[]TrianglesA,ReadOnlySpan<Vector3>B,int[]TrianglesB)=>Pierced(A,TrianglesA,B,TrianglesB)+Pierced(B,TrianglesB,A,TrianglesA);
    private static int Pierced(ReadOnlySpan<Vector3>Lines,int[]LineTriangles,ReadOnlySpan<Vector3>Faces,int[]FaceTriangles){
        var Count=0;
        for(var Corner=0;Corner<LineTriangles.Length;Corner++){
            var Next=Corner+1;
            if(Next%3==0){Next-=3;}
            var (From,To)=(Lines[LineTriangles[Corner]],Lines[LineTriangles[Next]]);
            var (Least,Most)=(Vector3.Min(From,To),Vector3.Max(From,To));
            for(var Face=0;Face<FaceTriangles.Length;Face+=3){
                // 離れた組は、数えるまでもない。
                var Away=Faces[FaceTriangles[Face]];
                if(Away.X<Least.X-0.3f||Away.Y<Least.Y-0.3f||Away.Z<Least.Z-0.3f||Away.X>Most.X+0.3f||Away.Y>Most.Y+0.3f||Away.Z>Most.Z+0.3f){continue;}
                if(Hits(From,To,Faces[FaceTriangles[Face]],Faces[FaceTriangles[Face+1]],Faces[FaceTriangles[Face+2]])){Count++;}
            }
        }
        return Count;
    }
    private static bool Hits(Vector3 From,Vector3 To,Vector3 A,Vector3 B,Vector3 C){
        var Normal=Vector3.Cross(B-A,C-A);
        var (Start,End)=(Vector3.Dot(From-A,Normal),Vector3.Dot(To-A,Normal));
        if(Start*End>=0f){return false;}
        var At=Vector3.Lerp(From,To,Start/(Start-End));
        return Vector3.Dot(Vector3.Cross(B-A,At-A),Normal)>=0f&&Vector3.Dot(Vector3.Cross(C-B,At-B),Normal)>=0f&&Vector3.Dot(Vector3.Cross(A-C,At-C),Normal)>=0f;
    }
}
public sealed class GarmentSimulation{
    private static ClothGarment Sheet(int Side,float Size,float Height,bool Pinned,Vector3 Normal){
        var Points=new GarmentPoint[Side*Side];
        for(var Index=0;Index<Points.Length;Index++){
            var Mass=0.01f;
            if(Pinned){Mass=0f;}
            Points[Index]=new(new((Index%Side/(Side-1f)-0.5f)*Size,Height,(Index/Side/(Side-1f)-0.5f)*Size),Normal,(0,0,0,0),Vector4.UnitX,Mass,100f,0f,0f,0f);
        }
        List<int>Triangles=[];
        for(var Row=0;Row<Side-1;Row++){
            for(var Column=0;Column<Side-1;Column++){
                var A=Row*Side+Column;
                Triangles.AddRange([A,A+Side,A+1,A+1,A+Side,A+Side+1]);
            }
        }
        var Vertex=new GarmentVertex(0,new(0.25f,0.25f,0.01f),new(0.25f,0.25f,0.02f),new(0.2f,0.25f,0.01f),1f,new(0.5f,0.25f));
        return new(){Joints=["root"],Settings=new(){Thickness=0.02f,Drag=0f,Lift=0f},Points=Points,Triangles=[..Triangles],Vertices=[Vertex,Vertex,Vertex],Indices=[0,1,2]};
    }
    private static float Lowest(AIGameEngine.Rendering.GarmentSimulation Cloth){
        var Least=float.MaxValue;
        foreach(var Point in Cloth.Points){Least=MathF.Min(Least,Point.Y);}
        return Least;
    }
    [Fact,Trait("Category","Unit")]public void Advance(){
        var Still=Matrix4x4.Identity;
        {
            //内側の布の上に落ちた布は、隙間を空けて乗る。内側の布を渡さなければ、通り抜ける
            foreach(var Layered in new[]{true,false}){
                var Inner=new AIGameEngine.Rendering.GarmentSimulation(Sheet(9,1f,0f,true,Vector3.UnitY));
                var Outer=new AIGameEngine.Rendering.GarmentSimulation(Sheet(7,0.6f,0.1f,false,Vector3.UnitY));
                AIGameEngine.Rendering.GarmentSimulation[]Inside=[];
                if(Layered){Inside=[Inner];}
                for(var Tick=0;Tick<60;Tick++){
                    Inner.Advance([Still],in Still,1f/60f,new(0f,-9.81f,0f),Vector3.Zero,[]);
                    Outer.Advance([Still],in Still,1f/60f,new(0f,-9.81f,0f),Vector3.Zero,[],Inside);
                }
                if(Layered){Assert.InRange(Lowest(Outer),0.019f,0.03f);}else{Assert.True(Lowest(Outer)<-1f);}
            }
        }
        {
            //粗い布が、細かい布の角に刺さらない
            var Inner=new AIGameEngine.Rendering.GarmentSimulation(Sheet(17,0.3f,0f,true,Vector3.UnitY));
            var Outer=new AIGameEngine.Rendering.GarmentSimulation(Sheet(2,1f,0.1f,false,Vector3.UnitY));
            for(var Tick=0;Tick<30;Tick++){
                Inner.Advance([Still],in Still,1f/60f,new(0f,-9.81f,0f),Vector3.Zero,[]);
                Outer.Advance([Still],in Still,1f/60f,new(0f,-9.81f,0f),Vector3.Zero,[],[Inner]);
            }
            Assert.Equal(0,Crossing.Count(Outer.Points,Outer.Triangles,Inner.Points,Inner.Triangles));
            Assert.True(Lowest(Outer)>-0.5f);
        }
        {
            //重なった形から始めても、速さを付けずに外へ出る
            var Inner=new AIGameEngine.Rendering.GarmentSimulation(Sheet(9,1f,0f,true,Vector3.UnitY));
            var Outer=new AIGameEngine.Rendering.GarmentSimulation(Sheet(7,0.6f,-0.05f,false,Vector3.UnitY));
            Inner.Advance([Still],in Still,0f,Vector3.Zero,Vector3.Zero,[]);
            for(var Tick=0;Tick<10;Tick++){
                Outer.Advance([Still],in Still,1f/60f,Vector3.Zero,Vector3.Zero,[],[Inner]);
                Assert.InRange(Lowest(Outer),0.019f,0.021f);
            }
        }
        {
            //外側は、素材の法線の向きで決まる
            var Inner=new AIGameEngine.Rendering.GarmentSimulation(Sheet(9,1f,0f,true,-Vector3.UnitY));
            var Outer=new AIGameEngine.Rendering.GarmentSimulation(Sheet(7,0.6f,0.01f,false,-Vector3.UnitY));
            Inner.Advance([Still],in Still,0f,Vector3.Zero,Vector3.Zero,[]);
            Outer.Advance([Still],in Still,1f/60f,Vector3.Zero,Vector3.Zero,[],[Inner]);
            Assert.InRange(Lowest(Outer),-0.021f,-0.019f);
        }
    }
}
public sealed class DccCharacterFigure{
    /// <summary>待つ、歩く、走る間、マントと腰の布がほとんど交わらない。速く揺れて布が折れ曲がる一瞬だけは残るので、数えたコマの 5 % までを認める。直す前は 20 % から 90 % のコマで交わった。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData(DccMotionStateKind.Idle,0f,60)]
    [InlineData(DccMotionStateKind.Walk,1.5f,60)]
    [InlineData(DccMotionStateKind.Run,4f,60)]
    [InlineData(DccMotionStateKind.Run,4f,30)]
    [InlineData(DccMotionStateKind.Run,7f,60)]
    public void Advance(DccMotionStateKind Kind,float Speed,int Rate){
        var Figure=new AIGameEngine.Authoring.Dcc.DccCharacterFigure(DccAssetBridge.ReadCharacter(".",""));
        Figure.Dress(DccCharacterLookRecipe.CreateDefault(),static _=>throw new InvalidOperationException());
        var (Bad,Worst)=(0,0);
        for(var Tick=0;Tick<Rate*4;Tick++){
            Figure.Advance(DccLocomotionPreviewSession.EvaluatePose(Kind,Tick/(float)Rate),1f/Rate,Speed);
            if(Tick%2!=0){continue;}
            var Worn=Figure.Garments.ToArray();
            var Now=Crossing.Count(Worn[0].Points,Worn[0].Triangles,Worn[1].Points,Worn[1].Triangles);
            if(Now>0){(Bad,Worst)=(Bad+1,Math.Max(Worst,Now));}
        }
        Assert.True(Bad<=Rate*2*0.05,$"{Rate*2} コマ中 {Bad} コマ、最大 {Worst} か所");
    }
}
