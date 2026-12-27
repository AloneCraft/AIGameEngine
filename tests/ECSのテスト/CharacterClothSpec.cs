using System.Numerics;
using CSharpGameEngine.Runtime.Deformable;
namespace CSharpGameEngine.Tests;
/// <summary>
/// 骨の付いたキャラクターの布の試験。腰と 2 本の脚と、腰から下がるスカートを式で作る。
/// 貫いている組と、体に入った深さは、実装とは別の総当たりの計算で数える。
/// </summary>
public class CharacterClothSpec {
    private const int Around=32;
    private const int Down=14;
    private const float Leg=0.07f;
    private static readonly ClothSettings Settings=new(Pinned:0.1f,Looseness:1f,Stiffness:1f,BendStiffness:0.1f,Damping:2f,Gravity:1f,Thickness:0.008f,SelfContact:true,BodyScale:1f);
    [Fact]public void PinnedTopFollowsTheBody(){
        var Cloth=new CharacterCloth([Skirt(Settings)],[]);
        var Pose=Pose3(0f,new(0.3f,0f,0f));
        for(var Frame=0;Frame<30;Frame++){ Cloth.Advance(Pose,Matrix4x4.Identity,new(0f,-9.8f,0f),1f/60f); }
        var Pinned=0;
        for(var Vertex=0;Vertex<Around;Vertex++){
            var Point=Cloth.PointOfVertex(0,Vertex);
            if(!Cloth.IsPinned(Point)){ continue; }
            Pinned++;
            Assert.True(Vector3.Distance(Cloth.Positions[Point],Skirt(Settings).Positions[Vertex]+new Vector3(0.3f,0f,0f))<1e-4f);
        }
        Assert.Equal(Around,Pinned);
        Assert.InRange(Enumerable.Range(0,Cloth.PointCount).Count(Cloth.IsPinned),Around,Around*3);
    }
    [Fact]public void SeamVerticesStayTogether(){
        // 貼り位置の継ぎ目で 2 つに分かれた頂点は、同じ場所のまま動く。
        var Part=Skirt(Settings);
        var Cloth=new CharacterCloth([Part],[]);
        Assert.Equal(Around*Down,Cloth.PointCount);
        for(var Frame=0;Frame<60;Frame++){ Cloth.Advance(Pose3(MathF.Sin(Frame*0.1f),default),Matrix4x4.Identity,new(0f,-9.8f,0f),1f/60f); }
        var Places=new Vector3[Part.Positions.Count];var Normals=new Vector3[Places.Length];var Tangents=new Vector4[Places.Length];
        Cloth.Write(0,Places,Normals,Tangents);
        for(var Row=0;Row<Down;Row++){
            Assert.Equal(Places[Row*(Around+1)],Places[Row*(Around+1)+Around]);
        }
        foreach(var Normal in Normals){ Assert.InRange(Normal.Length(),0.99f,1.01f); }
    }
    [Fact]public void NoLoosenessKeepsTheSkinnedShape(){
        var Still=Settings with { Looseness=0f,SelfContact=false };
        var Part=Skirt(Still);
        var Cloth=new CharacterCloth([Part],[]);
        var Pose=Pose3(0.8f,new(0f,0f,0.2f));
        for(var Frame=0;Frame<30;Frame++){ Cloth.Advance(Pose,Matrix4x4.Identity,new(0f,-9.8f,0f),1f/60f); }
        for(var Vertex=0;Vertex<Part.Positions.Count;Vertex++){
            Assert.True(Vector3.Distance(Cloth.Positions[Cloth.PointOfVertex(0,Vertex)],Skin(Part,Vertex,Pose))<1e-3f);
        }
    }
    [Fact]public void SwingingLegsStayUnderTheSkirt(){
        var Part=Skirt(Settings);
        var (Body,Joints)=(LegCapsules(),3);
        var Cloth=new CharacterCloth([Part],Body);
        var (Triangles,Edges)=Surface(Part,Cloth);
        var Deepest=0f;var Rigid=0f;var Crossings=0;
        var Places=new Vector3[Cloth.PointCount];
        for(var Frame=0;Frame<180;Frame++){
            var Pose=Pose3(MathF.Sin(Frame/60f*MathF.Tau)*1.1f,default);
            Assert.Equal(Joints,Pose.Length);
            Cloth.Advance(Pose,Matrix4x4.Identity,new(0f,-9.8f,0f),1f/60f);
            Cloth.Positions.CopyTo(Places);
            Deepest=MathF.Max(Deepest,Depth(Places,Cloth,Body,Pose));
            // 布にしないで骨に付けただけなら、どれだけ体に入るか。
            var Skinned=new Vector3[Cloth.PointCount];
            for(var Vertex=0;Vertex<Part.Positions.Count;Vertex++){ Skinned[Cloth.PointOfVertex(0,Vertex)]=Skin(Part,Vertex,Pose); }
            Rigid=MathF.Max(Rigid,Depth(Skinned,Cloth,Body,Pose));
            if(Frame%6==0){ Crossings=Math.Max(Crossings,Crossing.Count(Places,Triangles,Edges)); }
        }
        Assert.True(Rigid>0.03f,$"脚がスカートに入る場面になっていない（{Rigid} m）。");
        Assert.True(Deepest<0.012f,$"脚がスカートに {Deepest} m 入った。");
        Assert.Equal(0,Crossings);
    }
    [Fact]public void MovingAndTeleportingStaysFinite(){
        var Part=Skirt(Settings);
        var Cloth=new CharacterCloth([Part],LegCapsules());
        var Rest=Pose3(0f,default);
        for(var Frame=0;Frame<30;Frame++){ Cloth.Advance(Rest,Matrix4x4.CreateTranslation(-0.05f,0f,0f),new(0f,-9.8f,0f),1f/60f); }
        // 歩いている間は、裾が遅れて付いてくる。
        var Hem=Cloth.PointOfVertex(0,(Down-1)*(Around+1));
        Assert.True(Cloth.Positions[Hem].X<Part.Positions[(Down-1)*(Around+1)].X-0.005f);
        for(var Frame=0;Frame<60;Frame++){ Cloth.Advance(Pose3(0f,new(5f,0f,0f)),Matrix4x4.Identity,new(0f,-9.8f,0f),1f/60f); }
        foreach(var Value in Cloth.Positions){ Assert.InRange(Vector3.Distance(Value,new(5f,0.7f,0f)),0f,1f); }
    }
    [Fact]public void FastArmSwingDoesNotPassThroughTheSleeve(){
        // 肩の高さの筒（袖）の片端を骨に付け、骨を原点の周りに速く振る。袖の先は毎秒約 4 m で動く。
        const int Ring=17,Rows=15;
        List<Vector3>Positions=[];List<Vector3>Normals=[];List<Vector4>Tangents=[];List<int>Indices=[];
        for(var Row=0;Row<Rows;Row++){
            var Fraction=Row/(float)(Rows-1);
            for(var Step=0;Step<=Ring;Step++){
                var Angle=(Step%Ring)*MathF.Tau/Ring;
                var Wide=0.05f+0.05f*Fraction;
                Positions.Add(new(-0.2f-0.4f*Fraction,1.3f+MathF.Cos(Angle)*Wide,MathF.Sin(Angle)*Wide));
                Normals.Add(new(0f,MathF.Cos(Angle),MathF.Sin(Angle)));
                Tangents.Add(new(-1f,0f,0f,1f));
            }
        }
        for(var Row=0;Row<Rows-1;Row++){
            for(var Step=0;Step<Ring;Step++){
                var A=Row*(Ring+1)+Step;
                Indices.AddRange([A,A+1,A+Ring+1,A+1,A+Ring+2,A+Ring+1]);
            }
        }
        var Joints=new ushort[Positions.Count*8];
        var Weights=new float[Positions.Count*8];
        for(var Vertex=0;Vertex<Positions.Count;Vertex++){ Weights[Vertex*8]=1f; }
        var Part=new ClothPart(Positions,Normals,Tangents,Indices,Joints,Weights,Settings,new Vector3(-0.2f,1.3f,0f));
        var Cloth=new CharacterCloth([Part],[]);
        var (Triangles,Edges)=Surface(Part,Cloth);
        var Crossings=0;
        for(var Frame=0;Frame<180;Frame++){
            Cloth.Advance([Matrix4x4.CreateRotationZ(MathF.Sin(Frame/45f*MathF.Tau)*0.7f)],Matrix4x4.Identity,new(0f,-9.8f,0f),1f/60f);
            if(Frame%15==14){ Crossings=Math.Max(Crossings,Crossing.Count(Cloth.Positions.ToArray(),Triangles,Edges)); }
        }
        Assert.Equal(0,Crossings);
    }
    [Fact]public void BodyThicknessIsMeasuredFromTheMesh(){
        // 半径 9 cm の筒を、1 本の骨に付ける。
        List<Vector3>Positions=[];List<ushort>Joints=[];List<float>Weights=[];
        for(var Row=0;Row<=20;Row++){
            for(var Step=0;Step<16;Step++){
                var Angle=Step*MathF.Tau/16f;
                Positions.Add(new(MathF.Cos(Angle)*0.09f,1f-Row*0.02f,MathF.Sin(Angle)*0.09f));
                for(var Slot=0;Slot<8;Slot++){ Joints.Add(0);Weights.Add(Slot==0?1f:0f); }
            }
        }
        var Made=BodyCapsules.Fit(Positions,Joints,Weights,[-1,0],[new(0f,1f,0f),new(0f,0.6f,0f)]);
        var Capsule=Assert.Single(Made);
        Assert.Equal(0,Capsule.Joint);
        Assert.InRange(Capsule.Radius,0.08f,0.1f);
        Assert.InRange(MathF.Min(Capsule.Start.Y,Capsule.End.Y),0.55f,0.65f);
        Assert.InRange(MathF.Max(Capsule.Start.Y,Capsule.End.Y),0.95f,1.05f);
    }
    /// <summary>腰の骨（0）と、左右の脚の骨（1、2）。脚は股の位置を中心に、前後へ振る。</summary>
    private static Matrix4x4[]Pose3(float Swing,Vector3 Move){
        Matrix4x4 Turn(float X,float Angle){
            var Pivot=new Vector3(X,0.9f,0f);
            return Matrix4x4.CreateTranslation(-Pivot)*Matrix4x4.CreateRotationX(Angle)*Matrix4x4.CreateTranslation(Pivot+Move);
        }
        return [Matrix4x4.CreateTranslation(Move),Turn(-0.09f,Swing),Turn(0.09f,-Swing)];
    }
    private static Capsule[]LegCapsules()=>[new(new(-0.09f,0.86f,0f),new(-0.09f,0.3f,0f),Leg,1),new(new(0.09f,0.86f,0f),new(0.09f,0.3f,0f),Leg,2)];
    /// <summary>高さ 1 m の腰から、0.55 m の高さまで広がるスカート。貼り位置の継ぎ目があるので、1 周の最後の頂点は最初と同じ場所にある。</summary>
    private static ClothPart Skirt(ClothSettings Settings){
        List<Vector3>Positions=[];List<Vector3>Normals=[];List<Vector4>Tangents=[];List<ushort>Joints=[];List<float>Weights=[];List<int>Indices=[];
        for(var Row=0;Row<Down;Row++){
            var Fraction=Row/(float)(Down-1);
            var Radius=0.18f+0.14f*Fraction;
            for(var Step=0;Step<=Around;Step++){
                var Angle=(Step%Around)*MathF.Tau/Around;
                Positions.Add(new(MathF.Cos(Angle)*Radius,1f-0.45f*Fraction,MathF.Sin(Angle)*Radius));
                Normals.Add(new(MathF.Cos(Angle),0f,MathF.Sin(Angle)));
                Tangents.Add(new(-MathF.Sin(Angle),0f,MathF.Cos(Angle),1f));
                // 下へ行くほど、近い側の脚の骨に付いて動く。
                var Follow=Fraction*0.3f;
                var Side=MathF.Cos(Angle)<0f?(ushort)1:(ushort)2;
                for(var Slot=0;Slot<8;Slot++){
                    Joints.Add(Slot==1?Side:(ushort)0);
                    Weights.Add(Slot==0?1f-Follow:Slot==1?Follow:0f);
                }
            }
        }
        for(var Row=0;Row<Down-1;Row++){
            for(var Step=0;Step<Around;Step++){
                var A=Row*(Around+1)+Step;
                Indices.AddRange([A,A+1,A+Around+1,A+1,A+Around+2,A+Around+1]);
            }
        }
        return new(Positions,Normals,Tangents,Indices,Joints,Weights,Settings);
    }
    private static Vector3 Skin(ClothPart Part,int Vertex,Matrix4x4[]Pose){
        var Result=Vector3.Zero;
        for(var Slot=0;Slot<8;Slot++){
            var Weight=Part.Weights[Vertex*8+Slot];
            if(Weight>0f){ Result+=Vector3.Transform(Part.Positions[Vertex],Pose[Part.Joints[Vertex*8+Slot]])*Weight; }
        }
        return Result;
    }
    private static (int[]Triangles,int[]Edges) Surface(ClothPart Part,CharacterCloth Cloth){
        int[]Triangles=[..Part.Indices.Select(Vertex=>Cloth.PointOfVertex(0,Vertex))];
        HashSet<(int,int)>Seen=[];List<int>Edges=[];
        for(var Index=0;Index<Triangles.Length;Index+=3){
            foreach(var (A,B) in (ReadOnlySpan<(int,int)>)[(0,1),(1,2),(2,0)]){
                var P=Triangles[Index+A];var Q=Triangles[Index+B];
                if(Seen.Add((Math.Min(P,Q),Math.Max(P,Q)))){ Edges.Add(P);Edges.Add(Q); }
            }
        }
        return (Triangles,[..Edges]);
    }
    /// <summary>布の面（頂点、辺の中点、三角形の中心）が、体の丸い棒に入った最も深い値。</summary>
    private static float Depth(Vector3[]Places,CharacterCloth Cloth,Capsule[]Body,Matrix4x4[]Pose){
        var Part=Skirt(Settings);
        var Deepest=0f;
        foreach(var Capsule in Body){
            var Start=Vector3.Transform(Capsule.Start,Pose[Capsule.Joint]);
            var Along=Vector3.Transform(Capsule.End,Pose[Capsule.Joint])-Start;
            void Measure(Vector3 Point){
                var Near=Start+Along*Math.Clamp(Vector3.Dot(Point-Start,Along)/Along.LengthSquared(),0f,1f);
                Deepest=MathF.Max(Deepest,Capsule.Radius-Vector3.Distance(Point,Near));
            }
            for(var Index=0;Index<Part.Indices.Count;Index+=3){
                var A=Places[Cloth.PointOfVertex(0,Part.Indices[Index])];
                var B=Places[Cloth.PointOfVertex(0,Part.Indices[Index+1])];
                var C=Places[Cloth.PointOfVertex(0,Part.Indices[Index+2])];
                Measure(A);Measure(B);Measure(C);
                Measure((A+B)*0.5f);Measure((B+C)*0.5f);Measure((C+A)*0.5f);
                Measure((A+B+C)/3f);
            }
        }
        return Deepest;
    }
}
