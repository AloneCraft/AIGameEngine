using System.Numerics;
using CSharpGameEngine.Runtime.Deformable;
namespace CSharpGameEngine.Tests;
/// <summary>
/// 点の多い布を、粗い面の計算で動かす場合の試験。合否は、描く細かい面で調べる。
/// 貫いている組と、体に入った深さは、実装とは別の総当たりの計算で数える。
/// </summary>
public class ClothProxySpec {
    private const float Leg=0.07f;
    private const int Budget=500;
    private static readonly ClothSettings Settings=new(Pinned:0.1f,Looseness:1f,Stiffness:1f,BendStiffness:0.1f,Damping:2f,Gravity:1f,Thickness:0.008f,SelfContact:true,BodyScale:1f,SimulationPoints:Budget);
    private static readonly Vector3 Down=new(0f,-9.8f,0f);
    [Fact]public void SimulatesFewerPointsThanItShows(){
        var Cloth=new CharacterCloth([Skirt(Settings,96,32)],[]);
        Assert.Equal(96*32,Cloth.PointCount);
        Assert.InRange(Cloth.SimulationPointCount,Budget/2,Budget);
    }
    [Fact]public void DenseSkirtStaysOutsideTheLegsAndItself(){
        var Part=Skirt(Settings,80,30);
        var Run=Swing([Part],120);
        Assert.InRange(Run.Cloth.SimulationPointCount,1,Budget);
        Assert.True(Run.Rigid>0.03f,$"脚がスカートに入る場面になっていない（{Run.Rigid} m）。");
        Assert.True(Run.Deepest<0.012f,$"脚がスカートに {Run.Deepest} m 入った。");
        Assert.Equal(0,Run.Crossings);
        // 骨に付いただけの形から離れて、布として動いている。
        Assert.True(Run.Loose>0.02f,$"布が揺れていない（{Run.Loose} m）。");
        // 粗い面との対応が崩れると、辺が長く伸びる。このスカートは脚の骨の付き方が急に変わるので、粗くしなくても約 2.6 倍まで伸びる。
        Assert.True(Run.Stretch<3f,$"辺が {Run.Stretch} 倍に伸びた。");
    }
    [Fact]public void TwoDenseLayersDoNotPassThroughEachOther(){
        var Outer=Skirt(Settings,72,26);
        var Inner=Skirt(Settings,56,20,Radius:-0.025f);
        var Run=Swing([Outer,Inner],120);
        Assert.InRange(Run.Cloth.SimulationPointCount,1,Budget*2);
        Assert.True(Run.Rigid>0.03f);
        Assert.True(Run.Deepest<0.012f,$"脚がスカートに {Run.Deepest} m 入った。");
        Assert.Equal(0,Run.Crossings);
    }
    [Fact]public void SleeveAndSmallRibbonKeepTheirShape(){
        var Small=Settings with { SimulationPoints=120,Thickness=0.002f };
        var Sleeve=Tube(Settings with { SimulationPoints=250 },48,40);
        var Ribbon=Sheet(Small,14,60,0.08f,0.35f,new(0.6f,1.4f,0f));
        var Cloth=new CharacterCloth([Sleeve,Ribbon],[]);
        Assert.InRange(Cloth.SimulationPointCount,1,370);
        var (Triangles,Edges)=Surface([Sleeve,Ribbon],Cloth);
        // 細長い布は、貫きがあってはならない。袖は激しく振る筒なので、鋭く折れた所の浅い食い合いは許し、深さを調べる。
        var RibbonStart=Cloth.PointOfVertex(1,0);
        var (RibbonTriangles,RibbonEdges)=(Triangles.Where(Point=>Point>=RibbonStart).ToArray(),Edges.Where(Point=>Point>=RibbonStart).ToArray());
        var Crossings=0;var Deepest=0f;
        for(var Frame=0;Frame<90;Frame++){
            var Turn=Matrix4x4.CreateRotationZ(MathF.Sin(Frame/45f*MathF.Tau)*0.7f);
            Cloth.Advance([Turn,Turn,Turn],Matrix4x4.Identity,Down,1f/60f);
            if(Frame%15==14){
                var Places=Cloth.Positions.ToArray();
                Crossings=Math.Max(Crossings,Crossing.Count(Places,RibbonTriangles,RibbonEdges));
                Deepest=MathF.Max(Deepest,CrossingDepth(Places,Triangles,Edges));
            }
        }
        Assert.Equal(0,Crossings);
        Assert.True(Deepest<0.012f,$"布が {Deepest} m 食い合った。");
        foreach(var Value in Cloth.Positions){ Assert.InRange(Value.Length(),0f,3f); }
    }
    [Fact]public void NoLoosenessKeepsTheDetailedSkinnedShape(){
        var Still=Settings with { Looseness=0f,SelfContact=false,SimulationPoints=200 };
        var Part=Skirt(Still,64,24,Fold:0.012f);
        var Cloth=new CharacterCloth([Part],[]);
        var Pose=Pose3(0.8f);
        for(var Frame=0;Frame<30;Frame++){ Cloth.Advance(Pose,Matrix4x4.Identity,Down,1f/60f); }
        Assert.InRange(Cloth.SimulationPointCount,1,200);
        for(var Vertex=0;Vertex<Part.Positions.Count;Vertex++){
            Assert.True(Vector3.Distance(Cloth.Positions[Cloth.PointOfVertex(0,Vertex)],Skin(Part,Vertex,Pose))<1e-3f);
        }
    }
    [Fact]public void FoldsSurviveTheCoarseSimulation(){
        // 1 周に 8 本のひだがある。粗い面には表せなくても、描く面には残る。
        const int Around=96,Rows=30;
        var Part=Skirt(Settings with { SimulationPoints=250,Pinned=0.15f },Around,Rows,Fold:0.012f);
        var Cloth=new CharacterCloth([Part],[]);
        for(var Frame=0;Frame<90;Frame++){ Cloth.Advance(Pose3(0f),Matrix4x4.Identity,Down,1f/60f); }
        var Places=new Vector3[Part.Positions.Count];var Normals=new Vector3[Places.Length];var Tangents=new Vector4[Places.Length];
        Cloth.Write(0,Places,Normals,Tangents);
        foreach(var Row in (ReadOnlySpan<int>)[Rows/3,Rows/2,Rows*3/4]){
            var Ring=Enumerable.Range(0,Around).Select(Step=>Places[Row*(Around+1)+Step]).ToArray();
            var Centre=Ring.Aggregate(Vector3.Zero,static(Sum,Value)=>Sum+Value)/Around;
            // 8 回の波の大きさだけを取り出す。
            var Wave=Vector2.Zero;
            for(var Step=0;Step<Around;Step++){
                var Angle=Step*MathF.Tau/Around;
                var Radius=new Vector2(Ring[Step].X-Centre.X,Ring[Step].Z-Centre.Z).Length();
                Wave+=new Vector2(MathF.Cos(8f*Angle),MathF.Sin(8f*Angle))*Radius;
            }
            // 重力で下がるとひだは深くなる（粗くしない場合は 2～3.5 cm）。消えることと、とがることを調べる。
            Assert.InRange(Wave.Length()*2f/Around,0.012f*0.6f,0.012f*3f);
        }
        foreach(var Normal in Normals){ Assert.InRange(Normal.Length(),0.99f,1.01f); }
        {
            //粗い面では表せない、1 周に 24 本の細かいしわ。隣の点との出入りが、元と同じ形で残る。
            var Fine=Skirt(Settings with { SimulationPoints=250,Pinned=0.15f },Around,Rows,Fold:0.004f,Waves:24);
            var Rippled=new CharacterCloth([Fine],[]);
            for(var Frame=0;Frame<90;Frame++){ Rippled.Advance(Pose3(0f),Matrix4x4.Identity,Down,1f/60f); }
            foreach(var Row in (ReadOnlySpan<int>)[Rows/3,Rows/2,Rows*3/4]){
                var Was=Roughness(Step=>Fine.Positions[Row*(Around+1)+Step],Around);
                var Is=Roughness(Step=>Rippled.Positions[Rippled.PointOfVertex(0,Row*(Around+1)+Step)],Around);
                Assert.True(Was.Zip(Is,static(A,B)=>A*B).Sum()/Was.Sum(static A=>A*A)>0.5f,$"{Row} 段目の細かいしわが消えた。");
            }
        }
    }
    /// <summary>1 周の点ごとの、中心からの距離が、両隣の平均から出る量。</summary>
    private static float[]Roughness(Func<int,Vector3>At,int Around){
        var Ring=Enumerable.Range(0,Around).Select(At).ToArray();
        var Centre=Ring.Aggregate(Vector3.Zero,static(Sum,Value)=>Sum+Value)/Around;
        var Radius=Ring.Select(Value=>new Vector2(Value.X-Centre.X,Value.Z-Centre.Z).Length()).ToArray();
        return [..Enumerable.Range(0,Around).Select(Step=>Radius[Step]-(Radius[(Step+Around-1)%Around]+Radius[(Step+1)%Around])*0.5f)];
    }
    [Fact]public void PinnedPointsFollowTheBodyExactly(){
        var Part=Skirt(Settings,80,30);
        var Cloth=new CharacterCloth([Part],[]);
        var Pose=Pose3(0.6f);
        for(var Frame=0;Frame<30;Frame++){ Cloth.Advance(Pose,Matrix4x4.Identity,Down,1f/60f); }
        var Pinned=0;
        for(var Vertex=0;Vertex<Part.Positions.Count;Vertex++){
            var Point=Cloth.PointOfVertex(0,Vertex);
            if(!Cloth.IsPinned(Point)){ continue; }
            Pinned++;
            Assert.True(Vector3.Distance(Cloth.Positions[Point],Skin(Part,Vertex,Pose))<1e-4f);
        }
        Assert.InRange(Pinned,80,80*6);
        Assert.InRange(Cloth.SimulationPointCount,1,Budget);
    }
    [Fact]public void PartsUnderTheLimitAreUnchanged(){
        var Limited=new CharacterCloth([Skirt(Settings,32,14)],Legs());
        var Free=new CharacterCloth([Skirt(Settings with { SimulationPoints=0 },32,14)],Legs());
        for(var Frame=0;Frame<60;Frame++){
            var Pose=Pose3(MathF.Sin(Frame*0.1f));
            Limited.Advance(Pose,Matrix4x4.Identity,Down,1f/60f);
            Free.Advance(Pose,Matrix4x4.Identity,Down,1f/60f);
        }
        Assert.Equal(32*14,Limited.SimulationPointCount);
        Assert.Equal(Free.Positions.ToArray(),Limited.Positions.ToArray());
    }
    /// <summary>貫いている辺と三角形の組の、食い込みの深さ（辺の端から面までの短い方）の最大。</summary>
    private static float CrossingDepth(Vector3[]Places,int[]Triangles,int[]Edges){
        var Deepest=0f;
        for(var Edge=0;Edge<Edges.Length;Edge+=2){
            int[]One=[Edges[Edge],Edges[Edge+1]];
            if(Crossing.Count(Places,Triangles,One)==0){ continue; }
            for(var Triangle=0;Triangle<Triangles.Length;Triangle+=3){
                int[]Face=[Triangles[Triangle],Triangles[Triangle+1],Triangles[Triangle+2]];
                if(Crossing.Count(Places,Face,One)==0){ continue; }
                var Normal=Vector3.Normalize(Vector3.Cross(Places[Face[1]]-Places[Face[0]],Places[Face[2]]-Places[Face[0]]));
                Deepest=MathF.Max(Deepest,MathF.Min(MathF.Abs(Vector3.Dot(Places[One[0]]-Places[Face[0]],Normal)),MathF.Abs(Vector3.Dot(Places[One[1]]-Places[Face[0]],Normal))));
            }
        }
        return Deepest;
    }
    private readonly record struct Result(CharacterCloth Cloth,float Deepest,float Rigid,float Loose,float Stretch,int Crossings);
    /// <summary>脚を前後に振って、描く面を調べる。</summary>
    private static Result Swing(ClothPart[]Parts,int Frames){
        var Body=Legs();
        var Cloth=new CharacterCloth(Parts,Body);
        var (Triangles,Edges)=Surface(Parts,Cloth);
        var Rest=new Vector3[Cloth.PointCount];
        for(var Part=0;Part<Parts.Length;Part++){
            for(var Vertex=0;Vertex<Parts[Part].Positions.Count;Vertex++){ Rest[Cloth.PointOfVertex(Part,Vertex)]=Parts[Part].Positions[Vertex]; }
        }
        var Skinned=new Vector3[Cloth.PointCount];
        var Deepest=0f;var Rigid=0f;var Loose=0f;var Stretch=0f;var Crossings=0;
        for(var Frame=0;Frame<Frames;Frame++){
            var Pose=Pose3(MathF.Sin(Frame/60f*MathF.Tau)*1.1f);
            Cloth.Advance(Pose,Matrix4x4.Identity,Down,1f/60f);
            for(var Part=0;Part<Parts.Length;Part++){
                for(var Vertex=0;Vertex<Parts[Part].Positions.Count;Vertex++){ Skinned[Cloth.PointOfVertex(Part,Vertex)]=Skin(Parts[Part],Vertex,Pose); }
            }
            var Places=Cloth.Positions.ToArray();
            Deepest=MathF.Max(Deepest,Depth(Places,Triangles,Body,Pose));
            Rigid=MathF.Max(Rigid,Depth(Skinned,Triangles,Body,Pose));
            for(var Point=0;Point<Places.Length;Point++){ Loose=MathF.Max(Loose,Vector3.Distance(Places[Point],Skinned[Point])); }
            for(var Edge=0;Edge<Edges.Length;Edge+=2){
                Stretch=MathF.Max(Stretch,Vector3.Distance(Places[Edges[Edge]],Places[Edges[Edge+1]])/Vector3.Distance(Rest[Edges[Edge]],Rest[Edges[Edge+1]]));
            }
            if(Frame%20==19){ Crossings=Math.Max(Crossings,Crossing.Count(Places,Triangles,Edges)); }
        }
        return new(Cloth,Deepest,Rigid,Loose,Stretch,Crossings);
    }
    private static Capsule[]Legs()=>[new(new(-0.09f,0.86f,0f),new(-0.09f,0.3f,0f),Leg,1),new(new(0.09f,0.86f,0f),new(0.09f,0.3f,0f),Leg,2)];
    /// <summary>腰の骨（0）と、左右の脚の骨（1、2）。脚は股の位置を中心に、前後へ振る。</summary>
    private static Matrix4x4[]Pose3(float Swing){
        static Matrix4x4 Turn(float X,float Angle){
            var Pivot=new Vector3(X,0.9f,0f);
            return Matrix4x4.CreateTranslation(-Pivot)*Matrix4x4.CreateRotationX(Angle)*Matrix4x4.CreateTranslation(Pivot);
        }
        return [Matrix4x4.Identity,Turn(-0.09f,Swing),Turn(0.09f,-Swing)];
    }
    /// <summary>高さ 1 m の腰から、0.55 m の高さまで広がるスカート。<paramref name="Fold"/> は、1 周に <paramref name="Waves"/> 本あるひだの深さ。</summary>
    private static ClothPart Skirt(ClothSettings Settings,int Around,int Rows,float Radius=0f,float Fold=0f,int Waves=8){
        List<Vector3>Positions=[];List<Vector3>Normals=[];List<Vector4>Tangents=[];List<ushort>Joints=[];List<float>Weights=[];List<int>Indices=[];
        for(var Row=0;Row<Rows;Row++){
            var Fraction=Row/(float)(Rows-1);
            for(var Step=0;Step<=Around;Step++){
                var Angle=(Step%Around)*MathF.Tau/Around;
                var Wide=0.18f+0.14f*Fraction+Radius+Fold*MathF.Cos(Waves*Angle);
                Positions.Add(new(MathF.Cos(Angle)*Wide,1f-0.45f*Fraction,MathF.Sin(Angle)*Wide));
                Normals.Add(new(MathF.Cos(Angle),0f,MathF.Sin(Angle)));
                Tangents.Add(new(-MathF.Sin(Angle),0f,MathF.Cos(Angle),1f));
                var Follow=Fraction*0.3f;
                var Side=MathF.Cos(Angle)<0f?(ushort)1:(ushort)2;
                for(var Slot=0;Slot<8;Slot++){
                    Joints.Add(Slot==1?Side:(ushort)0);
                    Weights.Add(Slot==0?1f-Follow:Slot==1?Follow:0f);
                }
            }
        }
        Grid(Indices,Around+1,Rows);
        return new(Positions,Normals,Tangents,Indices,Joints,Weights,Settings);
    }
    /// <summary>肩の高さで横へ伸びる袖。付け根の側を骨に付ける。</summary>
    private static ClothPart Tube(ClothSettings Settings,int Around,int Rows){
        List<Vector3>Positions=[];List<Vector3>Normals=[];List<Vector4>Tangents=[];List<int>Indices=[];
        for(var Row=0;Row<Rows;Row++){
            var Fraction=Row/(float)(Rows-1);
            for(var Step=0;Step<=Around;Step++){
                var Angle=(Step%Around)*MathF.Tau/Around;
                var Wide=0.05f+0.05f*Fraction;
                Positions.Add(new(-0.2f-0.4f*Fraction,1.3f+MathF.Cos(Angle)*Wide,MathF.Sin(Angle)*Wide));
                Normals.Add(new(0f,MathF.Cos(Angle),MathF.Sin(Angle)));
                Tangents.Add(new(-1f,0f,0f,1f));
            }
        }
        Grid(Indices,Around+1,Rows);
        return Rigid(Positions,Normals,Tangents,Indices,Settings,new Vector3(-0.2f,1.3f,0f));
    }
    /// <summary>上の端を骨に付けた、細長い平らな布。</summary>
    private static ClothPart Sheet(ClothSettings Settings,int Columns,int Rows,float Width,float Height,Vector3 Top){
        List<Vector3>Positions=[];List<Vector3>Normals=[];List<Vector4>Tangents=[];List<int>Indices=[];
        for(var Row=0;Row<Rows;Row++){
            for(var Column=0;Column<Columns;Column++){
                Positions.Add(Top+new Vector3((Column/(float)(Columns-1)-0.5f)*Width,-Row/(float)(Rows-1)*Height,0f));
                Normals.Add(Vector3.UnitZ);
                Tangents.Add(new(1f,0f,0f,1f));
            }
        }
        Grid(Indices,Columns,Rows);
        return Rigid(Positions,Normals,Tangents,Indices,Settings,null);
    }
    private static ClothPart Rigid(List<Vector3>Positions,List<Vector3>Normals,List<Vector4>Tangents,List<int>Indices,ClothSettings Settings,Vector3?PinPlace){
        var Joints=new ushort[Positions.Count*8];
        var Weights=new float[Positions.Count*8];
        for(var Vertex=0;Vertex<Positions.Count;Vertex++){ Weights[Vertex*8]=1f; }
        return new(Positions,Normals,Tangents,Indices,Joints,Weights,Settings,PinPlace);
    }
    private static void Grid(List<int>Indices,int Columns,int Rows){
        for(var Row=0;Row<Rows-1;Row++){
            for(var Column=0;Column<Columns-1;Column++){
                var A=Row*Columns+Column;
                Indices.AddRange([A,A+1,A+Columns,A+1,A+Columns+1,A+Columns]);
            }
        }
    }
    private static Vector3 Skin(ClothPart Part,int Vertex,Matrix4x4[]Pose){
        var Result=Vector3.Zero;
        for(var Slot=0;Slot<8;Slot++){
            var Weight=Part.Weights[Vertex*8+Slot];
            if(Weight>0f){ Result+=Vector3.Transform(Part.Positions[Vertex],Pose[Part.Joints[Vertex*8+Slot]])*Weight; }
        }
        return Result;
    }
    /// <summary>描く点の番号で表した三角形と辺。</summary>
    private static (int[]Triangles,int[]Edges) Surface(ClothPart[]Parts,CharacterCloth Cloth){
        List<int>Triangles=[];List<int>Edges=[];
        HashSet<(int,int)>Seen=[];
        for(var Part=0;Part<Parts.Length;Part++){
            var Indices=Parts[Part].Indices;
            for(var Index=0;Index<Indices.Count;Index+=3){
                var A=Cloth.PointOfVertex(Part,Indices[Index]);var B=Cloth.PointOfVertex(Part,Indices[Index+1]);var C=Cloth.PointOfVertex(Part,Indices[Index+2]);
                if(A==B||B==C||C==A){ continue; }
                Triangles.Add(A);Triangles.Add(B);Triangles.Add(C);
                foreach(var (P,Q) in (ReadOnlySpan<(int,int)>)[(A,B),(B,C),(C,A)]){
                    if(Seen.Add((Math.Min(P,Q),Math.Max(P,Q)))){ Edges.Add(P);Edges.Add(Q); }
                }
            }
        }
        return ([..Triangles],[..Edges]);
    }
    /// <summary>布の面（頂点、辺の中点、三角形の中心）が、体の丸い棒に入った最も深い値。</summary>
    private static float Depth(Vector3[]Places,int[]Triangles,Capsule[]Body,Matrix4x4[]Pose){
        var Deepest=0f;
        foreach(var Capsule in Body){
            var Start=Vector3.Transform(Capsule.Start,Pose[Capsule.Joint]);
            var Along=Vector3.Transform(Capsule.End,Pose[Capsule.Joint])-Start;
            void Measure(Vector3 Point){
                var Near=Start+Along*Math.Clamp(Vector3.Dot(Point-Start,Along)/Along.LengthSquared(),0f,1f);
                Deepest=MathF.Max(Deepest,Capsule.Radius-Vector3.Distance(Point,Near));
            }
            for(var Index=0;Index<Triangles.Length;Index+=3){
                var A=Places[Triangles[Index]];var B=Places[Triangles[Index+1]];var C=Places[Triangles[Index+2]];
                Measure(A);Measure(B);Measure(C);
                Measure((A+B)*0.5f);Measure((B+C)*0.5f);Measure((C+A)*0.5f);
                Measure((A+B+C)/3f);
            }
        }
        return Deepest;
    }
}
