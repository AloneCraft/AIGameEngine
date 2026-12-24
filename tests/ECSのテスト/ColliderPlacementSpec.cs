using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>動かない当たりが、置き方（位置・回転・拡大）と親の置き方に従うこと。</summary>
public sealed class ColliderPlacementSpec {
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);
    [Fact]public void TryScale(){
        {
            // 箱：半分の寸法と中心に拡大が掛かる。裏返しでは中心だけ符号が変わる。
            var Box=new Collider { Shape=ColliderShape.Box,HalfExtents=new(Half,Half,Half),Center=new(1,0,0) };
            Assert.True(ColliderPlacement.TryScale(ref Box,new(-4,Half,8)));
            Assert.Equal(new Logical.Vector3(2,LogicalScalar.FromRatio(1,4),4),Box.HalfExtents);
            Assert.Equal(new Logical.Vector3(-4,0,0),Box.Center);
        }
        {
            // 球：縦横が同じ拡大だけを受け付ける。
            var Sphere=new Collider { Shape=ColliderShape.Sphere,Radius=Half };
            Assert.False(ColliderPlacement.TryScale(ref Sphere,new(1,2,1)));
            Assert.True(ColliderPlacement.TryScale(ref Sphere,new(4,4,4)));
            Assert.Equal((LogicalScalar)2,Sphere.Radius);
        }
        {
            // カプセル：高さ全体（半球を含む）が、縦の拡大に従う。
            var Capsule=new Collider { Shape=ColliderShape.Capsule,Radius=Half,HalfHeight=Half };
            Assert.True(ColliderPlacement.TryScale(ref Capsule,new(1,3,1)));
            Assert.Equal(Half,Capsule.Radius);
            Assert.Equal(LogicalScalar.FromRatio(5,2),Capsule.HalfHeight);
            Assert.False(ColliderPlacement.TryScale(ref Capsule,new(1,1,2)));
        }
        {
            // 大きさ 0 の当たりは作れない。素材で決まる形は、拡大できない。
            var Box=new Collider { Shape=ColliderShape.Box };
            Assert.False(ColliderPlacement.TryScale(ref Box,new(1,0,1)));
            var Mesh=new Collider { Shape=ColliderShape.StaticTriangleMesh,Asset="tile" };
            Assert.True(ColliderPlacement.TryScale(ref Mesh,Logical.Vector3.One));
            Assert.False(ColliderPlacement.TryScale(ref Mesh,new(2,2,2)));
        }
    }
    [Fact]public void TryNest(){
        // +U まわりに半回転する親。
        var HalfTurn=new LogicalQuaternion(0,1,0,0);
        {
            // 親の拡大、回転、移動の順に効く。
            var Child=new Transform { Position=new(1,2,3),Scale=new(1,5,1) };
            Assert.True(ColliderPlacement.TryNest(ref Child,new Transform { Position=new(10,0,0),Rotation=HalfTurn,Scale=new(2,2,2) }));
            Assert.Equal(new Logical.Vector3(8,4,-6),Child.Position);
            Assert.Equal(new Logical.Vector3(2,10,2),Child.Scale);
            Assert.Equal(HalfTurn,Child.Rotation);
        }
        {
            // 縦横の違う拡大の親の中で回っている物は、斜めにゆがむので受け付けない。
            var Turned=new Transform { Rotation=new LogicalQuaternion(0,LogicalScalar.FromRatio(3,5),0,LogicalScalar.FromRatio(4,5)) };
            Assert.False(ColliderPlacement.TryNest(ref Turned,new Transform { Scale=new(1,1,2) }));
            var Straight=new Transform { Scale=new(3,1,1) };
            Assert.True(ColliderPlacement.TryNest(ref Straight,new Transform { Scale=new(1,1,2) }));
            Assert.Equal(new Logical.Vector3(3,1,2),Straight.Scale);
        }
    }
    [Fact]public void TryLocalize(){
        // 親の中の置き方 → 世界 → 親の中、と往復して元に戻る。
        var HalfTurn=new LogicalQuaternion(0,1,0,0);
        foreach(var Outer in new[]{new Transform(),new Transform { Position=new(5,6,7) },new Transform { Position=new(5,6,7),Rotation=HalfTurn },new Transform { Position=new(5,6,7),Rotation=HalfTurn,Scale=new(2,2,2) }}){
            var World=new Transform { Position=new(1,2,3),Rotation=HalfTurn };
            Assert.True(ColliderPlacement.TryNest(ref World,in Outer));
            Assert.True(ColliderPlacement.TryLocalize(World.Position,World.Rotation,in Outer,out var Position,out var Rotation));
            Assert.Equal(new Logical.Vector3(1,2,3),Position);
            Assert.Equal(HalfTurn,Rotation);
        }
    }

    /// <summary>大きな床に置いたカプセルが、自分の真下で支えられる。向きと床の大きさによらない。</summary>
    [Theory]
    [InlineData(0.0,1)][InlineData(90.0,2)][InlineData(30.0,1)]
    public void ACapsuleTouchesALargeFloorBelowItself(double Degrees,int Count){
        foreach(var FloorFirst in new[]{true,false}){
            foreach(var Half in new[]{1,30,5000}){
                var World=new DeterministicPhysicsWorld();
                var Angle=Degrees*Math.PI/180;
                LogicalScalar S(double Value)=>LogicalScalar.FromSingle((float)Value);
                Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,S(Angle),out var Turn));
                // 芯の長さ 0.6、半径 0.1。いちばん低い所を 1 cm だけ沈める。
                var Height=0.3*Math.Cos(Angle)+0.09;
                var Floor=new PhysicsBodyDescription(new(FloorFirst?1:2,1),FloorFirst?1UL:2UL,new Collider { HalfExtents=new(S(Half),S(Half),S(Half)) },null,new(0,S(-Half),0),LogicalQuaternion.Identity,default);
                var Capsule=new PhysicsBodyDescription(new(FloorFirst?2:1,1),FloorFirst?2UL:1UL,new Collider { Shape=ColliderShape.Capsule,Radius=S(0.1),HalfHeight=S(0.3) },
                    new RigidBody { Mass=1,GravityFactor=0 },new(S(0.25),S(Height),S(-0.4)),Turn,default);
                Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Floor));
                Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Capsule));
                World.Step(1);
                var Manifolds=new List<PhysicsContactManifold>();
                World.CollectContactManifolds(Manifolds);
                var Manifold=Assert.Single(Manifolds);
                var Touching=Manifold.Points.Where(Point=>Point.Penetration>0).ToList();
                Assert.Equal(Count,Touching.Count);
                foreach(var Point in Touching){
                    Assert.True(Point.Position.TryToSingle(out System.Numerics.Vector3 At));
                    Assert.True(Point.Normal.TryToSingle(out System.Numerics.Vector3 Normal));
                    Assert.True(Point.Penetration.TryToSingle(out var Depth));
                    // 傾けた向きは +R の端が上がるので、低い端は芯の中心から R に ±0.3 sin。
                    var Lean=Math.Abs(At.X-0.25);
                    Assert.InRange(Lean,0.3*Math.Sin(Angle)-0.002,0.3*Math.Sin(Angle)+0.002);
                    Assert.InRange(At.Y,-0.002,0.002);
                    Assert.InRange(At.Z,-0.401,-0.399);
                    Assert.InRange(Depth,0.009,0.011);
                    Assert.InRange(Math.Abs(Normal.Y),0.9999,1.0001);
                    Assert.True(FloorFirst?Normal.Y>0:Normal.Y<0);
                }
            }
        }
    }
}
