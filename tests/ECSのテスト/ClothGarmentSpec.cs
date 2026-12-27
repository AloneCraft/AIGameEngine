using System.Numerics;
using CSharpGameEngine.Rendering;
using Xunit;
namespace ClothGarmentTests;
/// <summary>縦横に並べた布の見本。上の端の行を関節 0 に留める。</summary>
file static class Sample {
    internal static CSharpGameEngine.Rendering.ClothGarment Sheet(int Side,float Size,GarmentSettings Settings,bool Pinned=true,float Reach=100f,GarmentCollider[]?Colliders=null){
        var Points=new GarmentPoint[Side*Side];
        for(var Row=0;Row<Side;Row++){
            for(var Column=0;Column<Side;Column++){
                var Mass=0.01f;
                if(Pinned&&Row==0){ Mass=0f; }
                Points[Row*Side+Column]=new(new(Column*Size/(Side-1),0f,Row*Size/(Side-1)),Vector3.UnitY,(0,0,0,0),Vector4.UnitX,Mass,Reach,0f,0f,0f);
            }
        }
        List<int>Triangles=[];
        for(var Row=0;Row<Side-1;Row++){
            for(var Column=0;Column<Side-1;Column++){
                var A=Row*Side+Column;
                Triangles.AddRange([A,A+Side,A+1,A+1,A+Side,A+Side+1]);
            }
        }
        var Vertex=new GarmentVertex(0,new(0.25f,0.25f,0.01f),new(0.25f,0.25f,0.02f),new(0.2f,0.25f,0.01f),1f,new(0.5f,0.25f));
        return new(){ Joints=["root"],Settings=Settings,Points=Points,Triangles=[..Triangles],Vertices=[Vertex,Vertex,Vertex],Indices=[0,1,2],Colliders=Colliders??[] };
    }
}
public sealed class ClothGarment {
    [Fact,Trait("Category","Unit")]public void Problem(){
        {
            //正しい布には、誤りが無い
            Assert.Null(Sample.Sheet(3,1f,new()).Problem());
        }
        {
            //無い点・無い関節・無い三角形を指す物は、誤りになる
            var Good=Sample.Sheet(3,1f,new());
            var Point=Good.Points[0] with{ Joints=(0,0,0,1) };
            foreach(var Bad in (CSharpGameEngine.Rendering.ClothGarment[])[
                new(){ Joints=Good.Joints,Points=Good.Points,Triangles=[0,1,9],Vertices=Good.Vertices,Indices=Good.Indices },
                new(){ Joints=Good.Joints,Points=[Point,..Good.Points[1..]],Triangles=Good.Triangles,Vertices=Good.Vertices,Indices=Good.Indices },
                new(){ Joints=Good.Joints,Points=Good.Points,Triangles=Good.Triangles,Vertices=[Good.Vertices[0] with{ Triangle=8 }],Indices=[0,0,0] },
                new(){ Joints=Good.Joints,Reference=1,Points=Good.Points,Triangles=Good.Triangles,Vertices=Good.Vertices,Indices=Good.Indices },
            ]){ Assert.NotNull(Bad.Problem()); }
        }
    }
    [Fact,Trait("Category","Unit")]public void Parse(){
        var Shape=new GarmentCollider(0,Vector3.One,Vector3.UnitX,0.5f,0.25f,new(1f,2f,3f),Quaternion.CreateFromAxisAngle(Vector3.UnitY,0.5f));
        var Settings=new GarmentSettings { Edge=0.5f,Bend=0.25f,SelfThickness=0.02f,Iterations=4 };
        var Bytes=Sample.Sheet(3,1f,Settings,Colliders:[Shape]).ToBytes();
        {
            //書いた物を読むと、同じ布に戻る
            var Written=Sample.Sheet(3,1f,Settings,Colliders:[Shape]);
            var Read=CSharpGameEngine.Rendering.ClothGarment.Parse(Bytes);
            Assert.Equal(Written.Joints,Read.Joints);
            Assert.Equal(Written.Settings,Read.Settings);
            Assert.Equal(Written.Points,Read.Points);
            Assert.Equal(Written.Triangles,Read.Triangles);
            Assert.Equal(Written.Vertices,Read.Vertices);
            Assert.Equal(Written.Indices,Read.Indices);
            Assert.Equal(Written.Colliders,Read.Colliders);
        }
        {
            //どこで切れていても、読めない物として断る
            for(var Length=0;Length<Bytes.Length;Length+=7){ Assert.Throws<FormatException>(()=>CSharpGameEngine.Rendering.ClothGarment.Parse(Bytes[..Length])); }
            Assert.Throws<FormatException>(()=>CSharpGameEngine.Rendering.ClothGarment.Parse([1,..Bytes[1..]]));
        }
    }
    [Fact,Trait("Category","Unit")]public void On(){
        {
            //法線が場所で違っても、表し方から元の場所へ戻る
            var (A,B,C)=(new Vector3(0f,0f,0f),new Vector3(1f,0f,0.2f),new Vector3(0.1f,0.1f,1f));
            var Up=-Vector3.Normalize(Vector3.Cross(B-A,C-A));
            var (NormalA,NormalB,NormalC)=(Vector3.Normalize(Up+new Vector3(0.2f,0f,0f)),Vector3.Normalize(Up+new Vector3(0f,0f,-0.3f)),Up);
            foreach(var Point in (Vector3[])[new(0.3f,0.1f,0.3f),new(0.3f,-0.1f,0.3f),new(1.2f,0.05f,0.1f)]){
                var Place=CSharpGameEngine.Rendering.ClothGarment.On(Point,A,B,C,NormalA,NormalB,NormalC);
                Assert.True(Vector3.Distance(Point,CSharpGameEngine.Rendering.ClothGarment.At(Place,A,B,C,NormalA,NormalB,NormalC))<1e-3f);
            }
        }
    }
}
public sealed class GarmentSimulation {
    private static readonly Vector3 Gravity=new(0f,-9.8f,0f);
    private static void Run(CSharpGameEngine.Rendering.GarmentSimulation Cloth,float Seconds,Vector3 Wind=default,float Frame=1f/60f,Func<int,Matrix4x4>?Pose=null,GarmentBody[]?Bodies=null){
        for(var Index=0;Index<Seconds/Frame;Index++){
            var Joint=Matrix4x4.Identity;
            if(Pose is not null){ Joint=Pose(Index); }
            Cloth.Advance([Joint],Matrix4x4.Identity,Frame,Gravity,Wind,Bodies??[]);
        }
    }
    private static Vector3 Centre(CSharpGameEngine.Rendering.GarmentSimulation Cloth){
        var Sum=Vector3.Zero;
        foreach(var Point in Cloth.Points){ Sum+=Point; }
        return Sum/Cloth.Points.Length;
    }
    [Fact,Trait("Category","Unit")]public void Advance(){
        {
            //片側を留めた布は、伸びずに垂れ下がる
            var Cloth=new CSharpGameEngine.Rendering.GarmentSimulation(Sample.Sheet(9,1f,new(){ Bend=0.1f,Damping=0.05f,Iterations=8 }));
            Run(Cloth,6f);
            var Lowest=Cloth.Points[80];
            Assert.InRange(Lowest.Y,-1.03f,-0.93f);
            Assert.InRange(Lowest.Z,-0.15f,0.15f);
            Assert.Equal(new Vector3(0f,0f,0f),Cloth.Points[0]);
        }
        {
            //フレームの長さが違っても、落ち着く形はほぼ同じ
            var (Slow,Fast)=(new CSharpGameEngine.Rendering.GarmentSimulation(Sample.Sheet(7,1f,new(){ Damping=0.1f,Iterations=4 })),new CSharpGameEngine.Rendering.GarmentSimulation(Sample.Sheet(7,1f,new(){ Damping=0.1f,Iterations=4 })));
            Run(Slow,8f,Frame:1f/30f);
            Run(Fast,8f,Frame:1f/144f);
            Assert.True(Vector3.Distance(Centre(Slow),Centre(Fast))<0.05f,$"{Centre(Slow)} {Centre(Fast)}");
        }
        {
            //揺れだけを静める減衰は、全体の落ち方を変えずに、伸びた布が縮みすぎて跳ね返るのを止める
            static (float Fallen,float Narrowest,float Width) Drop(float LocalDamping){
                var Asset=Sample.Sheet(7,1f,new(){ Edge=0.2f,Bend=0f,Area=0f,Damping=0f,Drag=0f,Lift=0f,LocalDamping=LocalDamping },Pinned:false);
                var Cloth=new CSharpGameEngine.Rendering.GarmentSimulation(Asset);
                float Width()=>Cloth.Points[6].X-Cloth.Points[0].X;
                // 横へ 1.3 倍に伸ばした形から放す。
                Cloth.Advance([Matrix4x4.CreateScale(1.3f,1f,1f)],Matrix4x4.Identity,1f/60f,Gravity,default,[]);
                var Narrowest=Width();
                for(var Frame=0;Frame<120;Frame++){
                    Run(Cloth,1f/60f);
                    Narrowest=MathF.Min(Narrowest,Width());
                }
                return (Centre(Cloth).Y,Narrowest,Width());
            }
            var (Free,Calm)=(Drop(0f),Drop(0.1f));
            Assert.True(MathF.Abs(Free.Fallen-Calm.Fallen)<0.01f,$"{Free} {Calm}");
            Assert.True(Free.Narrowest<0.85f,$"{Free} {Calm}");
            Assert.True(Calm.Narrowest>0.99f&&Calm.Width<1.1f,$"{Free} {Calm}");
        }
        {
            //離れてよい距離を超えない。0 の点は体に付いたまま
            var Asset=Sample.Sheet(5,1f,new(),Pinned:false,Reach:0.1f);
            Asset.Points[12]=Asset.Points[12] with{ Reach=0f };
            var Cloth=new CSharpGameEngine.Rendering.GarmentSimulation(Asset);
            Run(Cloth,2f);
            for(var Index=0;Index<25;Index++){ Assert.True(Vector3.Distance(Cloth.Points[Index],Asset.Points[Index].Position)<=0.1001f); }
            Assert.True(Vector3.Distance(Cloth.Points[12],Asset.Points[12].Position)<1e-4f);
        }
        {
            //内側から押し返す球より、体の内側へは入らない
            var Asset=Sample.Sheet(5,1f,new(),Pinned:false,Reach:1f);
            for(var Index=0;Index<25;Index++){ Asset.Points[Index]=Asset.Points[Index] with{ BackDistance=0.05f,BackRadius=10f }; }
            var Cloth=new CSharpGameEngine.Rendering.GarmentSimulation(Asset);
            Run(Cloth,2f);
            foreach(var Point in Cloth.Points){ Assert.InRange(Point.Y,-0.06f,-0.04f); }
        }
        {
            //丸い棒と箱の上に落ちた布は、隙間を空けて乗る
            foreach(var Shape in (GarmentCollider[])[new(0,new(-1f,-0.5f,0.5f),new(2f,-0.5f,0.5f),0.2f,0.2f,Vector3.Zero,Quaternion.Identity),new(0,new(0.5f,-0.5f,0.5f),Vector3.Zero,0f,0f,new(0.3f,0.2f,0.3f),Quaternion.Identity)]){
                var Cloth=new CSharpGameEngine.Rendering.GarmentSimulation(Sample.Sheet(9,1f,new(){ Thickness=0.02f,Iterations=4 },Pinned:false,Colliders:[Shape]));
                Run(Cloth,2f);
                Assert.InRange(Cloth.Points[40].Y,-0.285f,-0.27f);
            }
        }
        {
            //外の丸い物も、布を押しのける
            var Cloth=new CSharpGameEngine.Rendering.GarmentSimulation(Sample.Sheet(9,1f,new(){ Thickness=0.02f,Iterations=4 },Pinned:false));
            Run(Cloth,2f,Bodies:[new(new(-1f,-0.5f,0.5f),new(2f,-0.5f,0.5f),0.2f,Vector3.Zero)]);
            Assert.InRange(Cloth.Points[40].Y,-0.285f,-0.27f);
        }
        {
            //風は、布を風下へ押す。風が無ければ、横へは動かない
            var (Calm,Windy)=(new CSharpGameEngine.Rendering.GarmentSimulation(Sample.Sheet(9,1f,new(){ Drag=1f,Lift=0.5f,Damping=0.05f,Iterations=4 })),new CSharpGameEngine.Rendering.GarmentSimulation(Sample.Sheet(9,1f,new(){ Drag=1f,Lift=0.5f,Damping=0.05f,Iterations=4 })));
            Run(Calm,5f);
            Run(Windy,5f,new(0f,0f,-3f));
            Assert.True(Centre(Windy).Z<Centre(Calm).Z-0.1f,$"{Centre(Windy)} {Centre(Calm)}");
        }
        {
            //布どうしが当たる布は、2 つに折れても重ならない
            var Settings=new GarmentSettings { Thickness=0.02f,SelfThickness=0.05f,Bend=0.01f,Damping=0.05f,LinearLag=1f,AngularLag=1f,Iterations=6 };
            GarmentCollider Floor=new(1,new(0f,-0.3f,0f),Vector3.Zero,0f,0f,new(5f,0.2f,5f),Quaternion.Identity);
            float Closest(GarmentSettings Settings){
                var Sheet=Sample.Sheet(13,1f,Settings);
                // 床は、留めた端とは別の骨に付ける。
                var Cloth=new CSharpGameEngine.Rendering.GarmentSimulation(new(){ Joints=["root","floor"],Settings=Settings,Points=Sheet.Points,Triangles=Sheet.Triangles,Vertices=Sheet.Vertices,Indices=Sheet.Indices,Colliders=[Floor] });
                // 留めた端を持ち上げて反対側まで運び、床の上で折り返す。
                for(var Index=0;Index<480;Index++){
                    var Along=Math.Min(Index/240f,1f);
                    Cloth.Advance([Matrix4x4.CreateTranslation(0f,0.3f*MathF.Sin(Along*MathF.PI),0.8f*Along),Matrix4x4.Identity],Matrix4x4.Identity,1f/60f,Gravity,Vector3.Zero,[]);
                }
                var Least=float.MaxValue;
                for(var A=0;A<169;A++){
                    for(var B=0;B<169;B++){
                        if(Math.Abs(A/13-B/13)<4){ continue; }
                        Least=MathF.Min(Least,Vector3.Distance(Cloth.Points[A],Cloth.Points[B]));
                    }
                }
                return Least;
            }
            var (With,Without)=(Closest(Settings),Closest(Settings with{ SelfThickness=0f }));
            Assert.True(With>0.03f&&With>Without,$"{With} {Without}");
        }
        {
            //体が急に動くと、布は遅れて付いてくる。遅れを 0 にすると一緒に動く
            float Behind(float Lag){
                var Cloth=new CSharpGameEngine.Rendering.GarmentSimulation(Sample.Sheet(5,1f,new(){ LinearLag=Lag,AngularLag=Lag,Damping=0f,Iterations=4 }));
                Run(Cloth,1f/60f);
                var Before=Cloth.Points[22];
                // 体の座標で見ると、世界に残る物は後ろへ動く。
                Cloth.Advance([Matrix4x4.Identity],Matrix4x4.CreateTranslation(-0.1f,0f,0f),1f/60f,Vector3.Zero,Vector3.Zero,[]);
                return Before.X-Cloth.Points[22].X;
            }
            Assert.InRange(Behind(0f),-0.02f,0.02f);
            Assert.True(Behind(1f)>0.03f,$"{Behind(1f)}");
        }
        {
            //長さ 0 の時間では動かず、壊れた値も出ない
            var Cloth=new CSharpGameEngine.Rendering.GarmentSimulation(Sample.Sheet(5,1f,new()));
            Run(Cloth,0.5f);
            var Before=Centre(Cloth);
            Cloth.Advance([Matrix4x4.Identity],Matrix4x4.Identity,0f,Gravity,Vector3.Zero,[]);
            Assert.Equal(Before,Centre(Cloth));
            Assert.All(Cloth.Vertices,static Vertex=>Assert.True(float.IsFinite(Vertex.Position.LengthSquared()+Vertex.Normal.LengthSquared()+Vertex.Tangent.LengthSquared())));
        }
        {
            //見せる形は、体に付いた布の上の決めた場所にある
            var Cloth=new CSharpGameEngine.Rendering.GarmentSimulation(Sample.Sheet(3,1f,new()));
            Assert.True(Vector3.Distance(new(0.25f,0.01f,0.125f),Cloth.Vertices[0].Position)<1e-5f,$"{Cloth.Vertices[0].Position}");
            Assert.True(Vector3.Distance(Vector3.UnitY,Cloth.Vertices[0].Normal)<1e-4f);
        }
    }
}
