using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Rendering;
using Xunit;
namespace GarmentLayersTests;
file static class Crossing{
    /// <summary>片方の形の辺が、もう片方の形の面を突き抜けている数。</summary>
    internal static int Count(ReadOnlySpan<Vector3>A,int[]TrianglesA,ReadOnlySpan<Vector3>B,int[]TrianglesB)=>Pierced(A,TrianglesA,B,TrianglesB)+Pierced(B,TrianglesB,A,TrianglesA);
    private static int Pierced(ReadOnlySpan<Vector3>Lines,int[]LineTriangles,ReadOnlySpan<Vector3>Faces,int[]FaceTriangles){
        var Count=0;
        var (Lows,Highs)=(new Vector3[FaceTriangles.Length/3],new Vector3[FaceTriangles.Length/3]);
        for(var Face=0;Face<Lows.Length;Face++){
            var (A,B,C)=(Faces[FaceTriangles[Face*3]],Faces[FaceTriangles[Face*3+1]],Faces[FaceTriangles[Face*3+2]]);
            (Lows[Face],Highs[Face])=(Vector3.Min(A,Vector3.Min(B,C)),Vector3.Max(A,Vector3.Max(B,C)));
        }
        for(var Corner=0;Corner<LineTriangles.Length;Corner++){
            var Next=Corner+1;
            if(Next%3==0){Next-=3;}
            var (From,To)=(Lines[LineTriangles[Corner]],Lines[LineTriangles[Next]]);
            var (Least,Most)=(Vector3.Min(From,To),Vector3.Max(From,To));
            for(var Face=0;Face<Lows.Length;Face++){
                // 離れた組は、数えるまでもない。
                var (Low,High)=(Lows[Face],Highs[Face]);
                if(High.X<Least.X||High.Y<Least.Y||High.Z<Least.Z||Low.X>Most.X||Low.Y>Most.Y||Low.Z>Most.Z){continue;}
                if(Hits(From,To,Faces[FaceTriangles[Face*3]],Faces[FaceTriangles[Face*3+1]],Faces[FaceTriangles[Face*3+2]])){Count++;}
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
    private static ClothGarment Sheet(int Side,float Size,float Height,bool Pinned,Vector3 Normal,params GarmentCollider[]Colliders){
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
        return new(){Joints=["root","rod"],Colliders=Colliders,Settings=new(){Thickness=0.02f,Drag=0f,Lift=0f},Points=Points,Triangles=[..Triangles],Vertices=[Vertex,Vertex,Vertex],Indices=[0,1,2]};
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
                    Inner.Advance([Still,Still],in Still,1f/60f,new(0f,-9.81f,0f),Vector3.Zero,[]);
                    Outer.Advance([Still,Still],in Still,1f/60f,new(0f,-9.81f,0f),Vector3.Zero,[],Inside);
                }
                if(Layered){Assert.InRange(Lowest(Outer),0.019f,0.03f);}else{Assert.True(Lowest(Outer)<-1f);}
            }
        }
        {
            //粗い布が、細かい布の角に刺さらない
            var Inner=new AIGameEngine.Rendering.GarmentSimulation(Sheet(17,0.3f,0f,true,Vector3.UnitY));
            var Outer=new AIGameEngine.Rendering.GarmentSimulation(Sheet(2,1f,0.1f,false,Vector3.UnitY));
            for(var Tick=0;Tick<30;Tick++){
                Inner.Advance([Still,Still],in Still,1f/60f,new(0f,-9.81f,0f),Vector3.Zero,[]);
                Outer.Advance([Still,Still],in Still,1f/60f,new(0f,-9.81f,0f),Vector3.Zero,[],[Inner]);
            }
            Assert.Equal(0,Crossing.Count(Outer.Points,Outer.Triangles,Inner.Points,Inner.Triangles));
            Assert.True(Lowest(Outer)>-0.5f);
        }
        {
            //重なった形から始めても、速さを付けずに外へ出る
            var Inner=new AIGameEngine.Rendering.GarmentSimulation(Sheet(9,1f,0f,true,Vector3.UnitY));
            var Outer=new AIGameEngine.Rendering.GarmentSimulation(Sheet(7,0.6f,-0.05f,false,Vector3.UnitY));
            Inner.Advance([Still,Still],in Still,0f,Vector3.Zero,Vector3.Zero,[]);
            for(var Tick=0;Tick<10;Tick++){
                Outer.Advance([Still,Still],in Still,1f/60f,Vector3.Zero,Vector3.Zero,[],[Inner]);
                Assert.InRange(Lowest(Outer),0.019f,0.021f);
            }
        }
        {
            //外側は、素材の法線の向きで決まる
            var Inner=new AIGameEngine.Rendering.GarmentSimulation(Sheet(9,1f,0f,true,-Vector3.UnitY));
            var Outer=new AIGameEngine.Rendering.GarmentSimulation(Sheet(7,0.6f,0.01f,false,-Vector3.UnitY));
            Inner.Advance([Still,Still],in Still,0f,Vector3.Zero,Vector3.Zero,[]);
            Outer.Advance([Still,Still],in Still,1f/60f,Vector3.Zero,Vector3.Zero,[],[Inner]);
            Assert.InRange(Lowest(Outer),-0.021f,-0.019f);
        }
        {
            //体の形が 1 フレームで布の向こう側まで動いても、布を飛び越えずに押していく
            foreach(var Box in new[]{false,true}){
                var Rod=new GarmentCollider(1,new(-1f,-0.1f,0f),new(1f,-0.1f,0f),0.05f,0.05f,Vector3.Zero,Quaternion.Identity);
                if(Box){Rod=new(1,new(0f,-0.1f,0f),Vector3.Zero,0f,0f,new(1f,0.05f,0.05f),Quaternion.Identity);}
                var Cloth=new AIGameEngine.Rendering.GarmentSimulation(Sheet(9,0.6f,0f,false,Vector3.UnitY,Rod));
                Cloth.Advance([Still,Still],in Still,1f/30f,Vector3.Zero,Vector3.Zero,[]);
                Cloth.Advance([Still,Matrix4x4.CreateTranslation(0f,0.16f,0f)],in Still,1f/30f,Vector3.Zero,Vector3.Zero,[]);
                // 真ん中の列の点。形の上の端は 0.11 m。
                Assert.InRange(Cloth.Points[40].Y,0.11f,0.2f);
            }
        }
    }
}
public sealed class DccCharacterFigure{
    /// <summary>待つ、歩く、走る間、腰の布が、マントとも脚ともほとんど交わらない。速く揺れて布が折れ曲がる一瞬だけは残るので、数えたコマの 5 % までを認める。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData(DccMotionStateKind.Idle,0f,60)]
    [InlineData(DccMotionStateKind.Walk,1.5f,60)]
    [InlineData(DccMotionStateKind.Run,4f,60)]
    [InlineData(DccMotionStateKind.Run,4f,30)]
    [InlineData(DccMotionStateKind.Run,7f,60)]
    [InlineData(DccMotionStateKind.Run,7f,30)]
    [InlineData(DccMotionStateKind.Run,4f,20)]
    public void Advance(DccMotionStateKind Kind,float Speed,int Rate){
        var Model=DccAssetBridge.ReadCharacter(".","");
        var Figure=new AIGameEngine.Authoring.Dcc.DccCharacterFigure(Model);
        Figure.Dress(DccCharacterLookRecipe.CreateDefault(),static _=>throw new InvalidOperationException());
        var Poser=new DccCharacterPoser(Model.Skeleton!);
        var Legs=LegsOf(Model);
        var (Layers,Knees)=(0,0);
        for(var Tick=0;Tick<Rate*4;Tick++){
            var Pose=DccLocomotionPreviewSession.EvaluatePose(Kind,Tick/(float)Rate);
            Figure.Advance(Pose,1f/Rate,Speed);
            if(Tick%2!=0){continue;}
            var Worn=Figure.Garments.ToArray();
            if(Crossing.Count(Worn[0].Points,Worn[0].Triangles,Worn[1].Points,Worn[1].Triangles)>0){Layers++;}
            Poser.Solve(Pose);
            var Palette=Model.Skeleton!.Palette(Model.Skeleton.ToModel(Poser.Translations,Poser.Rotations));
            if(Legs.Sum(Leg=>Crossing.Count(Worn[0].Points,Worn[0].Triangles,Posed(Leg.Part,Palette),Leg.Triangles))>0){Knees++;}
        }
        Assert.True(Math.Max(Layers,Knees)<=Rate*2*0.05,$"{Rate*2} コマ中、マントと {Layers} コマ、脚と {Knees} コマ");
    }
    /// <summary>ももとすねに付いて動く面だけを集める。</summary>
    private static (DccCharacterPart Part,int[]Triangles)[] LegsOf(DccCharacterModel Model){
        int[]Joints=[..new[]{"LeftUpperLeg","RightUpperLeg","LeftLowerLeg","RightLowerLeg"}.Select(Model.Skeleton!.IndexOf)];
        return [..Model.Parts.Where(static Part=>Part.Weights.Length>0).Select(Part=>{
            bool OnLeg(int Vertex){
                var Main=Vertex*4;
                for(var Slot=Main+1;Slot<Vertex*4+4;Slot++){
                    if(Part.Weights[Slot]>Part.Weights[Main]){Main=Slot;}
                }
                return Joints.Contains(Part.Joints[Main]);
            }
            return (Part,Triangles:Part.Indices.Chunk(3).Where(Face=>OnLeg(Face[0])).SelectMany(static Face=>Face).ToArray());
        }).Where(static Leg=>Leg.Triangles.Length>0)];
    }
    private static Vector3[] Posed(DccCharacterPart Part,Matrix4x4[]Palette){
        var Places=new Vector3[Part.Positions.Length];
        for(var Slot=0;Slot<Part.Weights.Length;Slot++){Places[Slot/4]+=Vector3.Transform(Part.Positions[Slot/4],Palette[Part.Joints[Slot]])*Part.Weights[Slot];}
        return Places;
    }
}
