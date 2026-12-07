using AIGameEngine.Runtime.Physics;
using AIGameEngine.Entities;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed class RuntimeMeshSurfaceCut{
    [Fact,Trait("Category","Unit")]public void ASectionThroughBothArmsProducesTwoSeparateFragmentsAndLeavesTheGapOpen(){
        var Source=Extrude([(0,0),(1,0),(2,0),(0,1),(2,1),(0,2),(2,2)]);
        var Section=new Logical.Vector3(0,0,LogicalScalar.FromRatio(3,2));
        Assert.False(PrefractureCooker.TryCutConvex(Source,"compound-section",Section,Logical.Vector3.UnitF,1,out _,out _));
        Assert.True(Runtime.Physics.RuntimeMeshSurfaceCut.TrySplit(Source,Section,Logical.Vector3.UnitF,out var Cut,out var Reason),Reason);
        Assert.Equal(2,Cut!.SectionCount);
        var Bridge=Assert.Single(Cut.Negative);
        Assert.Equal(LogicalScalar.FromInt64(4),Bridge.SignedVolume());
        Assert.Equal(2,Cut.Positive.Count);
        Assert.All(Cut.Positive,Piece=>Assert.Equal(LogicalScalar.FromRatio(3,2),Piece.SignedVolume()));
        Assert.All(Cut.Positive.Append(Bridge),Piece=>Assert.True(Piece.IsClosedManifold()));
        Assert.Equal(LogicalScalar.FromInt64(2),ProjectedCapArea(Bridge,Logical.Vector3.UnitF));
        foreach(var Piece in Cut.Positive){
            Assert.Equal(LogicalScalar.One,ProjectedCapArea(Piece,-Logical.Vector3.UnitF));
            Assert.True(Piece.Vertices.All(Vertex=>Vertex.R<=LogicalScalar.One)||
                Piece.Vertices.All(Vertex=>Vertex.R>=LogicalScalar.FromInt64(2)));
        }
        Assert.True(Runtime.Physics.RuntimeMeshSurfaceCut.TrySplit(Source,Section,-Logical.Vector3.UnitF,out var Reversed,out Reason),Reason);
        Assert.Equal(2,Reversed!.Negative.Count);
        Assert.Single(Reversed.Positive);
        Assert.Equal(2,Reversed.SectionCount);
    }
    [Fact,Trait("Category","Unit")]public void AConcaveSectionIsClosedWithoutFillingItsMissingCorner(){
        var Source=Extrude([(0,0),(1,0),(0,1)]);
        var Mid=new Logical.Vector3(0,LogicalScalar.FromRatio(1,2),0);
        Assert.True(Runtime.Physics.RuntimeMeshSurfaceCut.TrySplit(Source,Mid,Logical.Vector3.UnitU,out var Cut,out var Reason),Reason);
        Assert.Equal(1,Cut!.SectionCount);
        var Below=Assert.Single(Cut.Negative);
        var Above=Assert.Single(Cut.Positive);
        Assert.True(Below.IsClosedManifold());
        Assert.True(Above.IsClosedManifold());
        Assert.Equal(LogicalScalar.FromRatio(3,2),Below.SignedVolume());
        Assert.Equal(LogicalScalar.FromRatio(3,2),Above.SignedVolume());
        Assert.Equal(LogicalScalar.FromInt64(3),ProjectedCapArea(Below,Logical.Vector3.UnitU));
        Assert.Equal(LogicalScalar.FromInt64(3),ProjectedCapArea(Above,-Logical.Vector3.UnitU));
    }
    [Fact,Trait("Category","Unit")]public void ASectionThroughExistingVerticesKeepsBothSidesClosed(){
        var Source=Extrude([(0,0),(1,0),(2,0)]);
        var Point=new Logical.Vector3(1,0,0);
        Assert.True(Runtime.Physics.RuntimeMeshSurfaceCut.TrySplit(Source,Point,Logical.Vector3.UnitR,out var Cut,out var Reason),Reason);
        Assert.Single(Cut!.Negative);
        Assert.Single(Cut.Positive);
        Assert.Equal(LogicalScalar.One,Cut.Negative[0].SignedVolume());
        Assert.Equal(LogicalScalar.FromInt64(2),Cut.Positive[0].SignedVolume());
        Assert.Equal(LogicalScalar.One,ProjectedCapArea(Cut.Negative[0],Logical.Vector3.UnitR));
    }
    [Fact,Trait("Category","Unit")]public void AnObliqueSectionConservesTheVolumeOfAConcaveSolid(){
        var Source=Extrude([(0,0),(1,0),(0,1)]);
        var Point=new Logical.Vector3(0,LogicalScalar.FromRatio(1,2),0);
        var Normal=new Logical.Vector3(0,1,LogicalScalar.FromRatio(1,8));
        Assert.True(Runtime.Physics.RuntimeMeshSurfaceCut.TrySplit(Source,Point,Normal,out var Cut,out var Reason),Reason);
        var Below=Assert.Single(Cut!.Negative);
        var Above=Assert.Single(Cut.Positive);
        var Tolerance=LogicalScalar.FromRatio(1,1_000_000);
        var Difference=Below.SignedVolume()+Above.SignedVolume()-LogicalScalar.FromInt64(3);
        Assert.True(Difference>=-Tolerance&&Difference<=Tolerance);
        Assert.True(Below.IsClosedManifold());
        Assert.True(Above.IsClosedManifold());
    }
    [Fact,Trait("Category","Unit")]public void ConcaveCollisionUsesCellsAndLeavesTheSpaceBetweenTheArmsTraversable(){
        var Source=Extrude([(0,0),(1,0),(2,0),(0,1),(2,1),(0,2),(2,2)]);
        var Section=new Logical.Vector3(0,0,LogicalScalar.FromRatio(3,2));
        Assert.True(RuntimeMeshSolidCut.TryCut(Source,"collision",Section,Logical.Vector3.UnitF,2,out var Cut,out var Reason),Reason);
        var Bridge=Assert.Single(Cut!.Negative);
        Assert.Equal(PhysicsShapeAssetKind.Compound,Bridge.Collision.Kind);
        Assert.Equal(LogicalScalar.FromInt64(8),Bridge.Fragment.Mass);
        Assert.Equal(LogicalScalar.FromRatio(3,2),Bridge.Fragment.LocalCenter.R);
        Assert.Equal(LogicalScalar.FromRatio(1,2),Bridge.Fragment.LocalCenter.U);
        Assert.Equal(LogicalScalar.FromRatio(11,16),Bridge.Fragment.LocalCenter.F);
        Assert.All(Cut.Positive,Piece=>Assert.Equal(PhysicsShapeAssetKind.Convex,Piece.Collision.Kind));
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Entity=new Entity(1,1);
        World.Shapes.Add(Bridge.Collision);
        var Collider=new Collider{Shape=ColliderShape.Compound,Asset=Bridge.Collision.Id};
        var Body=new PhysicsBodyDescription(Entity,1,Collider,new RigidBody{Mass=Bridge.Fragment.Mass},
            Bridge.Fragment.LocalCenter,LogicalQuaternion.Identity,PhysicsVelocity.Zero);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Body));
        var Sphere=new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,8)};
        List<PhysicsShapeContact>Contacts=[];
        var Gap=new Logical.Vector3(LogicalScalar.FromRatio(3,2),LogicalScalar.FromRatio(1,2),LogicalScalar.FromRatio(5,4));
        Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(Sphere,Gap,LogicalQuaternion.Identity,PhysicsLayerMask.All,Contacts).Status);
        Assert.Empty(Contacts);
        var Arm=Gap with{R=LogicalScalar.FromRatio(15,16)};
        Assert.Equal(PhysicsQueryStatus.Success,World.CollectContacts(Sphere,Arm,LogicalQuaternion.Identity,PhysicsLayerMask.All,Contacts).Status);
        Assert.Contains(Contacts,Contact=>Contact.Entity==Entity);
    }
    [Fact,Trait("Category","Unit")]public void OppositeImpactsUseTheStruckArmsAndDoNotAddNetMomentum(){
        var Source=Extrude([(0,0),(1,0),(2,0),(0,1),(2,1),(0,2),(2,2)]);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        World.Shapes.Add(Source);
        var Entity=new Entity(1,1);
        var Collider=new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=Source.Id};
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Entity,1,Collider,null,default,LogicalQuaternion.Identity,default)));
        var U=LogicalScalar.FromRatio(1,2);
        var F=LogicalScalar.FromRatio(3,2);
        Assert.False(World.TryBuildSolidImpactCutPlane(Entity,new(F,U,3),Logical.Vector3.UnitF,0,null,out _,out _,out _));
        var Left=Impact(new(0,U,F),-Logical.Vector3.UnitR);
        var Right=Impact(new(3,U,F),Logical.Vector3.UnitR);
        Assert.Equal(new Logical.Vector3(U,U,F),Left.Point);
        Assert.Equal(new Logical.Vector3(LogicalScalar.FromRatio(5,2),U,F),Right.Point);
        var Tolerance=LogicalScalar.FromRatio(1,1_000_000);
        Assert.True(Left.OutsideCenter+Right.OutsideCenter-3<Tolerance&&Left.OutsideCenter+Right.OutsideCenter-3>-Tolerance);
        (Logical.Vector3 Point,LogicalScalar OutsideCenter)Impact(Logical.Vector3 Contact,Logical.Vector3 Outward){
            Assert.True(World.TryBuildSolidImpactCutPlane(Entity,Contact,Outward,0,null,out var Point,out var Tilted,out var Normal));
            if(!World.TryPrepareSolidBodyCut(Entity,"impact",Point,Tilted,1,null,out var Cut,out _,16)){
                Assert.True(World.TryPrepareSolidBodyCut(Entity,"impact",Point,Normal,1,null,out Cut,out var Reason,16),Reason);
            }
            var Momentum=Logical.Vector3.Zero;
            foreach(var Body in Cut.Bodies){Momentum+=Body.Velocity.Linear*Body.RigidBody!.Value.Mass;}
            Assert.True(Momentum.LengthSquared<=LogicalScalar.FromRatio(1,1_000_000_000));
            Assert.Equal(LogicalScalar.FromInt64(7),Cut.Bodies.Aggregate(LogicalScalar.Zero,(Total,Body)=>Total+Body.RigidBody!.Value.Mass));
            var Outer=Assert.Single(Cut.Bodies.Skip(Cut.NegativeCount));
            Assert.True(Outer.Position.R<LogicalScalar.One||Outer.Position.R>LogicalScalar.FromInt64(2));
            return(Point,Outer.Position.R);
        }
    }
    [Fact,Trait("Category","Unit")]public void PlacedMeshCutSubtractsTheLogicalOriginBeforeCalculatingTheFragments(){
        var Local=Extrude([(0,0),(1,0),(0,1)]);
        var Origin=new Logical.Vector3(LogicalScalar.FromInt64(1L<<45),0,-LogicalScalar.FromInt64(1L<<45));
        var Placed=PhysicsShapeAsset.CreateStaticTriangleMesh("far",Local.Vertices.Select(Vertex=>Vertex+Origin).ToArray(),Local.Indices);
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        World.Shapes.Add(Placed);
        var Entity=new Entity(1,1);
        var Collider=new Collider{Shape=ColliderShape.StaticTriangleMesh,Asset=Placed.Id};
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Entity,1,Collider,null,default,LogicalQuaternion.Identity,default)));
        var Point=new Logical.Vector3(0,LogicalScalar.FromRatio(1,2),0);
        Assert.True(RuntimeMeshSolidCut.TryCut(Local,"local",Point,Logical.Vector3.UnitU,1,out var Near,out var Reason),Reason);
        Assert.True(World.TryPrepareSolidBodyCut(Entity,"far",Point+Origin,Logical.Vector3.UnitU,1,null,
            out var Far,out Reason,GeometryOrigin:Origin),Reason);
        PlaneCutPiece[]Nearby=[..Near!.Negative,..Near.Positive];
        Assert.Equal(Nearby.Length,Far.Pieces.Length);
        for(var Index=0;Index<Nearby.Length;Index++){
            Assert.Equal(Nearby[Index].Mesh.Vertices,Far.Pieces[Index].Mesh.Vertices);
            Assert.Equal(Origin+Nearby[Index].Fragment.LocalCenter,Far.Bodies[Index].Position);
        }
    }
    [Fact,Trait("Category","Unit")]public void TangentOpenAndNestedSectionsFailWithoutProducingFragments(){
        var Solid=Extrude([(0,0)]);
        Assert.False(Runtime.Physics.RuntimeMeshSurfaceCut.TrySplit(Solid,default,Logical.Vector3.UnitU,out var Result,out var Reason));
        Assert.Null(Result);
        Assert.StartsWith("CUT012:",Reason);
        var Open=PhysicsShapeAsset.CreateStaticTriangleMesh("open",Solid.Vertices,Solid.Indices.Skip(3).ToArray());
        Assert.False(Runtime.Physics.RuntimeMeshSurfaceCut.TrySplit(Open,new(0,LogicalScalar.FromRatio(1,2),0),Logical.Vector3.UnitU,out Result,out Reason));
        Assert.Null(Result);
        Assert.StartsWith("CUT011:",Reason);
        var Ring=Extrude([(0,0),(1,0),(2,0),(0,1),(2,1),(0,2),(1,2),(2,2)]);
        Assert.False(Runtime.Physics.RuntimeMeshSurfaceCut.TrySplit(Ring,new(0,LogicalScalar.FromRatio(1,2),0),Logical.Vector3.UnitU,out Result,out Reason));
        Assert.Null(Result);
        Assert.StartsWith("CUT014:",Reason);
    }
    private static LogicalScalar ProjectedCapArea(FractureMesh Piece,Logical.Vector3 Normal){
        var Area=LogicalScalar.Zero;
        for(var Triangle=0;Triangle<Piece.Slots.Count;Triangle++){
            if(Piece.Slots[Triangle]!=FractureMesh.InteriorSlot){continue;}
            var A=Piece.Vertices[Piece.Indices[Triangle*3]];
            var B=Piece.Vertices[Piece.Indices[Triangle*3+1]];
            var C=Piece.Vertices[Piece.Indices[Triangle*3+2]];
            var TwiceArea=Logical.Vector3.Dot(Logical.Vector3.Cross(B-A,C-A),Normal);
            Assert.True(TwiceArea>LogicalScalar.Zero);
            Area+=TwiceArea;
        }
        return Area/LogicalScalar.FromInt64(2);
    }
    internal static PhysicsShapeAsset Extrude((int R,int F)[]Cells){
        var Used=Cells.ToHashSet();
        List<Logical.Vector3>Vertices=[];
        List<int>Indices=[];
        foreach(var(R,F)in Cells){
            Face(new(R,0,F),new(R+1,0,F),new(R+1,0,F+1),new(R,0,F+1));
            Face(new(R,1,F),new(R,1,F+1),new(R+1,1,F+1),new(R+1,1,F));
            if(!Used.Contains((R-1,F))){Face(new(R,0,F),new(R,0,F+1),new(R,1,F+1),new(R,1,F));}
            if(!Used.Contains((R+1,F))){Face(new(R+1,0,F),new(R+1,1,F),new(R+1,1,F+1),new(R+1,0,F+1));}
            if(!Used.Contains((R,F-1))){Face(new(R,0,F),new(R,1,F),new(R+1,1,F),new(R+1,0,F));}
            if(!Used.Contains((R,F+1))){Face(new(R,0,F+1),new(R+1,0,F+1),new(R+1,1,F+1),new(R,1,F+1));}
        }
        return PhysicsShapeAsset.CreateStaticTriangleMesh("extruded-footprint",Vertices,Indices);
        void Face(Logical.Vector3 A,Logical.Vector3 B,Logical.Vector3 C,Logical.Vector3 D){
            var First=Vertices.Count;
            Vertices.AddRange([A,B,C,D]);
            Indices.AddRange([First,First+1,First+2,First,First+2,First+3]);
        }
    }
}
