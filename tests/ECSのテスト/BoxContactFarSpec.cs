using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>原点から遠い所でも、接触点の中点が桁あふれしないこと。</summary>
public sealed class BoxContactFarSpec {
    [Fact,Trait("Category","Unit")]
    public void EdgesTouchAtTheSameRelativePointFarFromTheOrigin(){
        //辺と辺が触れる向きの 2 つの箱。上の箱は R 軸まわり、下の箱は F 軸まわりに傾ける
        var Sin=LogicalScalar.FromRatio(382683,1_000_000);
        var Cos=LogicalScalar.FromRatio(923880,1_000_000);
        var Near=Contact(Logical.Vector3.Zero);
        //2 つの箱の座標の和が、数値の範囲を超える位置
        var Offset=LogicalScalar.MaxValue-10;
        foreach(var Far in new Logical.Vector3[]{new(Offset,0,0),new(0,Offset,0),new(0,0,-Offset)}){
            var Moved=Contact(Far);
            Assert.Equal(Near.FeatureId,Moved.FeatureId);
            //中点の丸めは、最後の桁が違ってよい
            Assert.True((Moved.GetPosition(0)-Far-Near.GetPosition(0)).LengthSquared<=LogicalScalar.FromRatio(1,1_000_000_000_000),
                $"{Far.R},{Far.U},{Far.F} でずれた");
        }

        PhysicsContactCandidate Contact(Logical.Vector3 At){
            var Box=new Collider { Shape=ColliderShape.Box,HalfExtents=new(LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2)) };
            var First=new PhysicsCollisionShape(Box,At,new(0,0,Sin,Cos),null);
            var Second=new PhysicsCollisionShape(Box,At+new Logical.Vector3(0,LogicalScalar.FromRatio(14,10),0),new(Sin,0,0,Cos),null);
            List<PhysicsContactCandidate>Contacts=[];
            Assert.True(new PhysicsNarrowPhase().TryCreateContacts(First,Second,Contacts));
            Assert.True(Contacts[0].FeatureId>=6,$"辺どうしの接触ではない {Contacts[0].FeatureId}");
            return Contacts[0];
        }
    }

    [Fact,Trait("Category","Unit")]
    public void EveryShapePairTouchesTheSameWayFarFromTheOrigin(){
        Logical.Vector3[]Tetra=[new(-1,0,-1),new(1,0,-1),new(0,0,1),new(0,1,0)];
        var Hull=PhysicsShapeAsset.CreateConvex("hull",Tetra);
        var Poly=PhysicsShapeAsset.CreateConvexPolyhedron("poly",Tetra,[0,1,2,0,3,1,1,3,2,2,3,0]);
        var Compound=PhysicsShapeAsset.CreateCompound("compound",[Hull]);
        var Mesh=PhysicsShapeAsset.CreateStaticTriangleMesh("mesh",[new(-9,0,-9),new(9,0,-9),new(0,0,9)],[0,2,1]);
        var Half=LogicalScalar.FromRatio(1,2);
        (Collider Collider,PhysicsShapeAsset?Asset)[]Shapes=[
            (new Collider { Shape=ColliderShape.Box,HalfExtents=new(Half,Half,Half) },null),
            (new Collider { Shape=ColliderShape.Sphere,Radius=Half },null),
            (new Collider { Shape=ColliderShape.Capsule,Radius=Half,HalfHeight=Half },null),
            (new Collider { Shape=ColliderShape.ConvexAsset },Hull),
            (new Collider { Shape=ColliderShape.ConvexAsset },Poly),
            (new Collider { Shape=ColliderShape.Compound },Compound),
        ];
        (Collider Collider,PhysicsShapeAsset?Asset)Ground=(new Collider { Shape=ColliderShape.StaticTriangleMesh },Mesh);
        var Big=LogicalScalar.MaxValue-1000;
        Logical.Vector3[]Offsets=[new(Big,Big,Big),new(-Big,-Big,-Big),new(Big,0,0),new(0,Big,0),new(0,0,-Big)];
        foreach(var First in Shapes){
            foreach(var Second in Shapes.Append(Ground)){
                var Near=Contacts(First,Second,Logical.Vector3.Zero);
                foreach(var Offset in Offsets){
                    var Far=Contacts(First,Second,Offset);
                    var Pair=$"{First.Collider.Shape} と {Second.Collider.Shape}";
                    Assert.True(Near.Count==Far.Count,$"{Pair}: 接触の数 {Near.Count} と {Far.Count}");
                    for(var Index=0;Index<Near.Count;Index++){
                        Assert.True((Far[Index].GetPosition(0)-Offset-Near[Index].GetPosition(0)).LengthSquared<=LogicalScalar.FromRatio(1,1_000_000),$"{Pair}: 接触点がずれた");
                    }
                }
            }
        }

        static List<PhysicsContactCandidate>Contacts((Collider Collider,PhysicsShapeAsset?Asset)First,(Collider Collider,PhysicsShapeAsset?Asset)Second,Logical.Vector3 At){
            var Gap=new Logical.Vector3(LogicalScalar.FromRatio(1,10),LogicalScalar.FromRatio(3,10),LogicalScalar.FromRatio(1,10));
            //地形は下に、ほかの形は少し上に重ねる
            var SecondAt=Second.Collider.Shape==ColliderShape.StaticTriangleMesh?At-Gap:At+Gap;
            List<PhysicsContactCandidate>Result=[];
            new PhysicsNarrowPhase().TryCreateContacts(new(First.Collider,At,LogicalQuaternion.Identity,First.Asset),new(Second.Collider,SecondAt,LogicalQuaternion.Identity,Second.Asset),Result);
            return Result;
        }
    }
}
