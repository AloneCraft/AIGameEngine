using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class PhysicsNarrowPhase{
    [Fact,Trait("Category","Unit")]public void RayFilterReusesDirectionWithoutReusingTheSegment(){
        var Bounds=new PhysicsAabb(new(3,-1,-1),new(4,1,1));
        var Cache=new PhysicsShapeAsset.MeshRayFilter.DirectionCache();
        var Right=Logical.Vector3.UnitR;
        var FromOrigin=new PhysicsShapeAsset.MeshRayFilter(default,Right,10,ref Cache);
        var TooShort=new PhysicsShapeAsset.MeshRayFilter(default,Right,2,ref Cache);
        var PastBounds=new PhysicsShapeAsset.MeshRayFilter(new(6,0,0),Right,10,ref Cache);
        var Reversed=new PhysicsShapeAsset.MeshRayFilter(new(6,0,0),-Right,10,ref Cache);
        Assert.True(FromOrigin.Intersects(Bounds));
        Assert.False(TooShort.Intersects(Bounds));
        Assert.False(PastBounds.Intersects(Bounds));
        Assert.True(Reversed.Intersects(Bounds));
    }
    [Fact,Trait("Category","Unit")]public void UntransformedStaticMeshUsesTheBoundsOfItsCookedVertices(){
        var Mesh=PhysicsShapeAsset.CreateStaticTriangleMesh("bounds",[new(-3,2,-5),new(7,6,-5),new(2,4,11)],[0,1,2]);
        var Collider=new Collider{Shape=ColliderShape.StaticTriangleMesh};
        var Shape=new PhysicsCollisionShape(Collider,default,LogicalQuaternion.Identity,Mesh);
        var Expected=Runtime.Physics.PhysicsNarrowPhase.CalculateBoundsUncached(Shape);
        Mesh.SupportScanCount=0;
        var NarrowPhase=new Runtime.Physics.PhysicsNarrowPhase();
        Assert.Equal(Expected,NarrowPhase.CalculateBounds(Shape));
        Assert.Equal(0,Mesh.SupportScanCount);
        var Rotation=LogicalQuaternion.FromEulerRuf(new(0,LogicalMath.Pi/4,0));
        var Moved=new PhysicsCollisionShape(Collider,new(5,8,-3),Rotation,Mesh);
        Assert.Equal(Runtime.Physics.PhysicsNarrowPhase.CalculateBoundsUncached(Moved),NarrowPhase.CalculateBounds(Moved));
        Assert.Equal(Expected,NarrowPhase.CalculateBounds(Shape));
    }
    [Fact,Trait("Category","Unit")]public void PlacedMeshKeepsTriangleOrderAndBoundsAfterFiltering(){
        var Vertices=new List<Logical.Vector3>();
        var SourceIndices=new List<int>();
        for(var Triangle=0;Triangle<6;Triangle++){
            var Right=Triangle*10;
            var Vertex=Vertices.Count;
            Vertices.AddRange([new(Right,0,0),new(Right+2,0,0),new(Right,0,2)]);
            SourceIndices.AddRange([Vertex,Vertex,Vertex,Vertex,Vertex+1,Vertex+2]);
        }
        var Source=SourceIndices.ToArray();
        var Kept=Enumerable.Range(0,18).ToArray();
        Assert.True(PhysicsShapeAsset.TryCreatePlacedTriangleMesh("placed",[ ..Vertices],Source,out var Mesh));
        var Expected=PhysicsShapeAsset.CreateStaticTriangleMesh("placed",Vertices,Kept);
        Assert.Equal(Expected.Fingerprint,Mesh.Fingerprint);
        Assert.Equal(Kept,Mesh.Indices);
        Assert.Equal(SourceIndices.ToArray(),Source);
        Assert.Equal(3,Mesh.TriangleBvhNodeCount);
        List<int>Candidates=[];
        Assert.Equal(3,Mesh.QueryTriangles(new(new(49,-1,-1),new(53,1,3)),Candidates));
        Assert.Equal([3,4,5],Candidates);
        Assert.False(PhysicsShapeAsset.TryCreatePlacedTriangleMesh("empty",[ ..Vertices],[0,0,0],out _));
        Assert.Throws<ArgumentException>(()=>PhysicsShapeAsset.CreateStaticTriangleMesh("strict",Vertices,Source));
    }
    [Fact,Trait("Category","Unit")]public void MovingAcrossASlopeRefreshesEndpointProjectionsForItsVertices(){
        var Slope=PhysicsShapeAsset.CreateStaticTriangleMesh("slope",[new(-8,0,-8),new(8,4,-8),new(0,2,8)],[0,1,2]);
        var Mesh=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.StaticTriangleMesh},default,LogicalQuaternion.Identity,Slope);
        var Half=LogicalScalar.FromRatio(1,2);
        var Capsule=new Collider{Shape=ColliderShape.Capsule,Radius=Half,HalfHeight=Half};
        var Reused=new Runtime.Physics.PhysicsNarrowPhase();
        List<PhysicsContactCandidate>Expected=[],Actual=[];
        (int Right,int Forward,int ClearanceEighths)[]Samples=[(0,0,2),(0,0,1),(2,0,2),(2,-2,2),(-2,-2,2),(0,0,2)];
        foreach(var(Right,Forward,ClearanceEighths)in Samples){
            var FloorHeight=LogicalScalar.FromRatio(Right+8,4);
            var Center=new Logical.Vector3(Right,FloorHeight+Half+LogicalScalar.FromRatio(ClearanceEighths,8),Forward);
            var Query=new PhysicsCollisionShape(Capsule,Center,LogicalQuaternion.Identity,null);
            Expected.Clear();
            Actual.Clear();
            new Runtime.Physics.PhysicsNarrowPhase().CollectMeshContacts(Query,Mesh,Expected);
            Reused.CollectMeshContacts(Query,Mesh,Actual);
            var ExpectedContact=Assert.Single(Expected);
            var ActualContact=Assert.Single(Actual);
            Assert.Equal(ExpectedContact,ActualContact);
        }
    }
    [Fact,Trait("Category","Unit")]public void VerticalFloorQueriesKeepTheNearestPointUntilHorizontalMovement(){
        var MeshAsset=PhysicsShapeAsset.CreateStaticTriangleMesh("floor",[new(-4,2,-4),new(4,2,-4),new(0,2,4)],[0,1,2]);
        var Mesh=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.StaticTriangleMesh},default,LogicalQuaternion.Identity,MeshAsset);
        var Capsule=new Collider{Shape=ColliderShape.Capsule,Radius=1,HalfHeight=1};
        var NarrowPhase=new Runtime.Physics.PhysicsNarrowPhase();
        var Quarter=LogicalScalar.FromRatio(1,4);
        List<PhysicsContactCandidate>Contacts=[];
        foreach(var(Right,Height,Forward,Touching)in new(int,LogicalScalar,int,bool)[]{
            (0,4+Quarter,0,false),(0,4-Quarter,0,true),(0,4-Quarter*2,0,true),
            (1,4-Quarter,1,true),(0,4-Quarter,0,true),
        }){
            Contacts.Clear();
            var Query=new PhysicsCollisionShape(Capsule,new(Right,Height,Forward),LogicalQuaternion.Identity,null);
            NarrowPhase.CollectMeshContacts(Query,Mesh,Contacts);
            if(!Touching){Assert.Empty(Contacts);continue;}
            var Contact=Assert.Single(Contacts);
            Assert.Equal(new Logical.Vector3(Right,2,Forward),Contact.Position);
            Assert.Equal(-Logical.Vector3.UnitU,Contact.Normal);
            Assert.Equal(4-Height+Runtime.Physics.PhysicsNarrowPhase.TriangleHalfThickness,Contact.Penetration);
        }
    }
    [Fact,Trait("Category","Unit")]public void CapsuleQueriesOnOneFaceTrackSegmentLengthAndOrientation(){
        var Floor=PhysicsShapeAsset.CreateStaticTriangleMesh("floor",[new(-2,0,-2),new(2,0,-2),new(0,0,2)],[0,1,2]);
        var Mesh=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.StaticTriangleMesh},default,LogicalQuaternion.Identity,Floor);
        var Half=LogicalScalar.FromRatio(1,2);
        var Tilt=LogicalQuaternion.FromEulerRuf(new(0,0,LogicalMath.Pi*Half));
        var Reused=new Runtime.Physics.PhysicsNarrowPhase();
        List<PhysicsContactCandidate>Expected=[],Actual=[];
        foreach(var Rotation in new[]{LogicalQuaternion.Identity,Tilt,LogicalQuaternion.Identity}){
            foreach(var Length in new[]{Half,LogicalScalar.Zero,Half*Half}){
                var Capsule=new Collider{Shape=ColliderShape.Capsule,Radius=Half,HalfHeight=Length};
                var Query=new PhysicsCollisionShape(Capsule,new(1,Half*Half,0),Rotation,null);
                Expected.Clear();
                Actual.Clear();
                new Runtime.Physics.PhysicsNarrowPhase().CollectMeshContacts(Query,Mesh,Expected);
                Reused.CollectMeshContacts(Query,Mesh,Actual);
                Assert.Equal(Assert.Single(Expected),Assert.Single(Actual));
            }
        }
    }
    [Theory,Trait("Category","Unit")][InlineData(1,3,false,1,0)][InlineData(3,1,false,1,0)][InlineData(-3,-1,false,-1,0)][InlineData(-1,-3,false,-1,0)][InlineData(-1,3,true,0,0)][InlineData(0,0,false,0,0)][InlineData(1,3,false,1,-1)]public void VerticalSegmentKeepsTheClosestPointOnTheFaceOrItsEdge(
        int StartHeight,int EndHeight,bool Crosses,int ClosestHeight,int Forward){
        var SegmentStart=new Logical.Vector3(1,StartHeight,Forward);
        var SegmentEnd=new Logical.Vector3(1,EndHeight,Forward);
        Assert.Equal(Crosses,Runtime.Physics.PhysicsNarrowPhase.ClosestSegmentTriangle(
            SegmentStart,SegmentEnd,new(0,0,0),new(4,0,0),new(0,0,4),out var OnSegment,out var OnTriangle));
        Assert.Equal(new Logical.Vector3(1,ClosestHeight,Forward),OnSegment);
        Assert.Equal(new Logical.Vector3(1,0,0),OnTriangle);
    }
    [Theory,Trait("Category","Unit")][InlineData(0)][InlineData(1_000_000)]public void CapsuleKeepsFloorContactWhenAnotherTriangleIsOutsideItsReach(int Offset){
        var Edge=LogicalScalar.FromRatio(3,4);
        var Asset=PhysicsShapeAsset.CreateStaticTriangleMesh("floor-and-corner",
            [new(Edge,0,Edge),new(2,0,Edge),new(Edge,0,2),new(-2,0,-2),new(2,0,-2),new(0,0,2)],
            [0,1,2,3,4,5]);
        var Origin=new Logical.Vector3(Offset,-Offset,Offset);
        var Mesh=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.StaticTriangleMesh},
            Origin,LogicalQuaternion.Identity,Asset);
        var Capsule=new PhysicsCollisionShape(new Collider{Shape=ColliderShape.Capsule,Radius=1,HalfHeight=1},
            Origin+new Logical.Vector3(0,LogicalScalar.FromRatio(3,2),0),LogicalQuaternion.Identity,null);
        List<PhysicsContactCandidate>Contacts=[];
        new Runtime.Physics.PhysicsNarrowPhase().CollectMeshContacts(Capsule,Mesh,Contacts);
        var Contact=Assert.Single(Contacts);
        Assert.Equal(1u,Contact.FeatureId);
        Assert.Equal(Origin,Contact.Position);
        Assert.Equal(-Logical.Vector3.UnitU,Contact.Normal);
    }
}
