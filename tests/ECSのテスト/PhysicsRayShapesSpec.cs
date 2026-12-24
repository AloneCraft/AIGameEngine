using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Entities.Tests;
public sealed class PhysicsRayShapesSpec{
    private static readonly LogicalScalar Tolerance=LogicalScalar.FromRatio(1,10000);
    private static readonly LogicalQuaternion Eighth=new(0,LogicalScalar.FromSingle(0.38268343f),0,LogicalScalar.FromSingle(0.92387953f));
    private static List<PhysicsRayHit> Cast(Collider Shape,Logical.Vector3 Position,LogicalQuaternion Rotation,Logical.Vector3 Origin,Logical.Vector3 Direction,PhysicsShapeAsset? Asset=null){
        var World=new DeterministicPhysicsWorld();
        if(Asset is not null){ World.Shapes.Add(Asset); }
        var Entity=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Entity,1,Shape,null,Position,Rotation,default)));
        var Hits=new List<PhysicsRayHit>();
        Assert.Equal(PhysicsQueryStatus.Success,World.Raycast(new(Origin,Direction,100),PhysicsLayerMask.All,Hits).Status);
        return Hits;
    }
    private static void Near(LogicalScalar Expected,LogicalScalar Actual)=>Assert.True(Expected-Actual<Tolerance&&Actual-Expected<Tolerance,$"{Expected} と {Actual}");
    [Theory]
    [InlineData(0)]
    [InlineData(1000000)]
    public void Raycast(int Far){
        var Base=new Logical.Vector3(Far,0,Far);
        {
            //45 度回した箱：囲む箱の角を通る線は当たらず、角へ向かう線は角の場所で当たる
            var Box=new Collider{ HalfExtents=new(1,1,1) };
            Assert.Empty(Cast(Box,Base,Eighth,Base+new Logical.Vector3(LogicalScalar.FromRatio(13,10),5,LogicalScalar.FromRatio(13,10)),new(0,-1,0)));
            var Hit=Assert.Single(Cast(Box,Base,Eighth,Base+new Logical.Vector3(LogicalScalar.FromRatio(1,2),0,-5),new(0,0,1)));
            Near(LogicalScalar.FromSingle(5-1.41421356f+0.5f),Hit.Distance);
            Near(LogicalScalar.FromSingle(0.70710678f),Hit.Normal.R);
            Near(LogicalScalar.FromSingle(-0.70710678f),Hit.Normal.F);
        }
        {
            //球：囲む箱の角を通る線は当たらない
            var Sphere=new Collider{ Shape=ColliderShape.Sphere,Radius=1 };
            Assert.Empty(Cast(Sphere,Base,LogicalQuaternion.Identity,Base+new Logical.Vector3(LogicalScalar.FromRatio(9,10),LogicalScalar.FromRatio(9,10),-5),new(0,0,1)));
            var Hit=Assert.Single(Cast(Sphere,Base,LogicalQuaternion.Identity,Base+new Logical.Vector3(LogicalScalar.FromRatio(6,10),0,-5),new(0,0,1)));
            Near(LogicalScalar.FromRatio(42,10),Hit.Distance);
            Near(LogicalScalar.FromRatio(-8,10),Hit.Normal.F);
        }
        {
            //カプセル：横の面と、上の丸い所
            var Capsule=new Collider{ Shape=ColliderShape.Capsule,Radius=1,HalfHeight=2 };
            Near(4,Assert.Single(Cast(Capsule,Base,LogicalQuaternion.Identity,Base+new Logical.Vector3(0,1,-5),new(0,0,1))).Distance);
            Near(LogicalScalar.FromRatio(42,10),Assert.Single(Cast(Capsule,Base,LogicalQuaternion.Identity,Base+new Logical.Vector3(0,LogicalScalar.FromRatio(26,10),-5),new(0,0,1))).Distance);
            Near(2,Assert.Single(Cast(Capsule,Base,LogicalQuaternion.Identity,Base+new Logical.Vector3(0,5,0),new(0,-1,0))).Distance);
            Assert.Empty(Cast(Capsule,Base,LogicalQuaternion.Identity,Base+new Logical.Vector3(LogicalScalar.FromRatio(9,10),LogicalScalar.FromRatio(29,10),-5),new(0,0,1)));
        }
        {
            //凸の形：斜めの面より外は、囲む箱の中でも当たらない。中から出る線は、距離 0 で当たる
            Logical.Vector3[] Points=[new(-1,-1,-1),new(1,-1,-1),new(-1,1,-1),new(-1,-1,1)];
            var Asset=PhysicsShapeAsset.CreateConvexPolyhedron("wedge",Points,[0,2,1,0,1,3,0,3,2,1,2,3]);
            var Wedge=new Collider{ Shape=ColliderShape.ConvexAsset,Asset="wedge" };
            Assert.Empty(Cast(Wedge,Base,LogicalQuaternion.Identity,Base+new Logical.Vector3(LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(1,2),-5),new(0,0,1),Asset));
            Near(4,Assert.Single(Cast(Wedge,Base,LogicalQuaternion.Identity,Base+new Logical.Vector3(LogicalScalar.FromRatio(-1,2),LogicalScalar.FromRatio(-1,2),-5),new(0,0,1),Asset)).Distance);
            var Whole=PhysicsShapeAsset.CreateCompound("pair",[Asset]);
            Near(4,Assert.Single(Cast(new(){ Shape=ColliderShape.Compound,Asset="pair" },Base,LogicalQuaternion.Identity,Base+new Logical.Vector3(LogicalScalar.FromRatio(-1,2),LogicalScalar.FromRatio(-1,2),-5),new(0,0,1),Whole)).Distance);
            Assert.True(Assert.Single(Cast(Wedge,Base,LogicalQuaternion.Identity,Base+new Logical.Vector3(LogicalScalar.FromRatio(-9,10),LogicalScalar.FromRatio(-9,10),LogicalScalar.FromRatio(-9,10)),new(0,0,1),Asset)).Distance.IsZero);
        }
        {
            //線の後ろにある物と、届かない所にある物には当たらない
            var Box=new Collider();
            Assert.Empty(Cast(Box,Base,LogicalQuaternion.Identity,Base+new Logical.Vector3(0,0,5),new(0,0,1)));
            Assert.Empty(Cast(Box,Base,LogicalQuaternion.Identity,Base+new Logical.Vector3(0,0,-200),new(0,0,1)));
        }
    }
}
