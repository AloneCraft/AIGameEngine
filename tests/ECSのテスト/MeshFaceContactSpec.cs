using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Entities.Tests;

public sealed class MeshFaceContactSpec {
    [Fact]
    public void MovingAcrossASlopeRefreshesEndpointProjectionsForItsVertices(){
        var Slope=PhysicsShapeAsset.CreateStaticTriangleMesh("slope",[new(-8,0,-8),new(8,4,-8),new(0,2,8)],[0,1,2]);
        var Mesh=new PhysicsCollisionShape(new Collider { Shape=ColliderShape.StaticTriangleMesh },default,LogicalQuaternion.Identity,Slope);
        var Half=LogicalScalar.FromRatio(1,2);
        var Capsule=new Collider { Shape=ColliderShape.Capsule,Radius=Half,HalfHeight=Half };
        var Reused=new PhysicsNarrowPhase();
        List<PhysicsContactCandidate> Expected=[],Actual=[];
        (int Right,int Forward,int ClearanceEighths)[] Samples=[(0,0,2),(0,0,1),(2,0,2),(2,-2,2),(-2,-2,2),(0,0,2)];
        foreach(var (Right,Forward,ClearanceEighths) in Samples){
            var FloorHeight=LogicalScalar.FromRatio(Right+8,4);
            var Center=new Logical.Vector3(Right,FloorHeight+Half+LogicalScalar.FromRatio(ClearanceEighths,8),Forward);
            var Query=new PhysicsCollisionShape(Capsule,Center,LogicalQuaternion.Identity,null);
            Expected.Clear();
            Actual.Clear();
            new PhysicsNarrowPhase().CollectMeshContacts(Query,Mesh,Expected);
            Reused.CollectMeshContacts(Query,Mesh,Actual);
            var ExpectedContact=Assert.Single(Expected);
            var ActualContact=Assert.Single(Actual);
            Assert.Equal(ExpectedContact,ActualContact);
        }
    }

    [Fact]
    public void CapsuleQueriesOnOneFaceTrackSegmentLengthAndOrientation(){
        var Floor=PhysicsShapeAsset.CreateStaticTriangleMesh("floor",[new(-2,0,-2),new(2,0,-2),new(0,0,2)],[0,1,2]);
        var Mesh=new PhysicsCollisionShape(new Collider { Shape=ColliderShape.StaticTriangleMesh },default,LogicalQuaternion.Identity,Floor);
        var Half=LogicalScalar.FromRatio(1,2);
        var Tilt=LogicalQuaternion.FromEulerRuf(new(0,0,LogicalMath.Pi*Half));
        var Reused=new PhysicsNarrowPhase();
        List<PhysicsContactCandidate> Expected=[],Actual=[];
        foreach(var Rotation in new[]{LogicalQuaternion.Identity,Tilt,LogicalQuaternion.Identity}){
            foreach(var Length in new[]{Half,LogicalScalar.Zero,Half*Half}){
                var Capsule=new Collider { Shape=ColliderShape.Capsule,Radius=Half,HalfHeight=Length };
                var Query=new PhysicsCollisionShape(Capsule,new(1,Half*Half,0),Rotation,null);
                Expected.Clear();
                Actual.Clear();
                new PhysicsNarrowPhase().CollectMeshContacts(Query,Mesh,Expected);
                Reused.CollectMeshContacts(Query,Mesh,Actual);
                Assert.Equal(Assert.Single(Expected),Assert.Single(Actual));
            }
        }
    }
}
