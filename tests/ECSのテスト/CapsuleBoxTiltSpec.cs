using CSharpGameEngine.Contracts;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Entities.Tests;

public sealed class CapsuleBoxTiltSpec {
    /// <summary>箱の面とほとんど平行な軸は、最後の桁だけ傾くことがある。その傾きで割ると表せる範囲を超えるが、まっすぐなときと同じ接触になる。</summary>
    [Fact]
    public void AlmostParallelCapsulesTouchTheBoxLikeParallelOnes(){
        var Tiny=LogicalScalar.FromRatio(1,1L<<60)/4;
        foreach(var Way in new[]{Tiny,-Tiny}){
            foreach(var Rotation in new LogicalQuaternion[]{new(Way,0,0,1),new(0,0,Way,1),new(1,Way,0,0),new(0,Way,1,0)}){
                // 床に立つ場合と、床に寝て面に沿う場合
                foreach(var Lying in new[]{false,true}){
                    var Straight=LogicalQuaternion.Identity;
                    if(Lying){Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitR,LogicalMath.Pi/2,out Straight));}
                    Assert.True(LogicalQuaternion.TryMultiply(Rotation,Straight,out var Tilted));
                    var Height=Lying?LogicalScalar.FromRatio(34,100):LogicalScalar.FromRatio(89,100);
                    var Expected=Touch(Straight,Height);
                    var Actual=Touch(Tilted,Height);
                    var Difference=Expected.Penetration-Actual.Penetration;
                    Assert.True(Difference*Difference<LogicalScalar.FromRatio(1,1_000_000_000),$"{Rotation}");
                    Assert.True((Expected.Normal-Actual.Normal).LengthSquared<LogicalScalar.FromRatio(1,1_000_000_000),$"{Rotation}");
                }
            }
        }
    }

    private static PhysicsShapeContact Touch(LogicalQuaternion Rotation,LogicalScalar Height){
        var World=new DeterministicPhysicsWorld(1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(new Entity(1,1),1,new Collider { HalfExtents=new(50,1,50) },null,new(0,-1,0),LogicalQuaternion.Identity,default)));
        var Capsule=new Collider { Shape=ColliderShape.Capsule,Radius=LogicalScalar.FromRatio(35,100),HalfHeight=LogicalScalar.FromRatio(55,100) };
        List<PhysicsShapeContact>Contacts=[];
        Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(Capsule,new(3,Height,2),Rotation,PhysicsLayerMask.All,Contacts).Status);
        World.ReleaseWorkers();
        return Assert.Single(Contacts);
    }
}
