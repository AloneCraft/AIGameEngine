using AIGameEngine.Entities;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
public sealed partial class DeterministicPhysicsWorld{
    [Fact,Trait("Category","Unit")]public void DifferentImpactPositionsProduceDifferentPlanesAndMirroredFractures(){
        var Left=BreakAt(-1);
        var Right=BreakAt(1);
        Assert.True(Left.Cut.Negative.Fragment.Mass>Left.Cut.Positive.Fragment.Mass);
        Assert.True(Right.Cut.Negative.Fragment.Mass>Right.Cut.Positive.Fragment.Mass);
        Assert.True(Left.Normal.R<LogicalScalar.Zero&&Right.Normal.R>LogicalScalar.Zero);
        Assert.Equal(Left.Cut.Positive.Fragment.Mass,Right.Cut.Positive.Fragment.Mass);
        Assert.True(Left.Cut.Positive.Fragment.LocalCenter.R<LogicalScalar.Zero);
        Assert.True(Right.Cut.Positive.Fragment.LocalCenter.R>LogicalScalar.Zero);
        static(PlaneCutResult Cut,Logical.Vector3 Normal)BreakAt(int Side){
            var World=new Runtime.Physics.DeterministicPhysicsWorld();
            var Wall=new Entity(1,1);
            var Center=new Logical.Vector3(100,100,100);
            var Half=LogicalScalar.FromRatio(1,2);
            Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(PhysicsBodyDescription.CreateStaticBox(Wall,Center,new(2,1,Half))));
            Assert.True(World.TryBuildImpactCutPlane(Wall,Center+new Logical.Vector3(Side,0,-Half),-Logical.Vector3.UnitF,out var Point,out var Normal));
            Assert.True(World.TryCutConvexBody(Wall,new(2,1),new(3,1),Point,Normal,1,out var Cut,out var Error),Error);
            return(Cut!,Normal);
        }
    }
    [Fact,Trait("Category","Unit")]public void ImpactSeparationAddsNoNetMomentumAndMovesThePartsApart(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Wall=new Entity(1,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(PhysicsBodyDescription.CreateStaticBox(Wall,default,new(1,1,1))));
        Assert.True(World.TryPrepareBodyCut(Wall,"impact",new(LogicalScalar.FromRatio(1,2),0,0),Logical.Vector3.UnitR,
            1,out var Cut,out var Error,SeparationImpulse:16),Error);
        var Left=Cut.Negative.Velocity.Linear;
        var Right=Cut.Positive.Velocity.Linear;
        Assert.Equal(Logical.Vector3.Zero,Left*Cut.Negative.RigidBody!.Value.Mass+Right*Cut.Positive.RigidBody!.Value.Mass);
        Assert.Equal(new Logical.Vector3(2,0,0),Right-Left);
    }
    [Fact,Trait("Category","Unit")]public void RecutKeepsAnEarlierCutSurfaceInTheInteriorMaterialSlot(){
        Assert.True(PrefractureCooker.TryCutBox(new(1,1,1),"first",default,Logical.Vector3.UnitR,1,out var First,out var Error),Error);
        var Source=First!.Positive;
        Assert.True(PrefractureCooker.TryCutConvex(Source.Collision,"second",default,Logical.Vector3.UnitF,1,
            out var Second,out Error,Source.Mesh),Error);
        foreach(var Piece in new[]{Second!.Negative,Second.Positive}){
            var Mesh=Piece.Mesh;
            var OldFace=0;
            var NewFace=0;
            for(var Triangle=0;Triangle<Mesh.Slots.Count;Triangle++){
                var A=Mesh.Vertices[Mesh.Indices[Triangle*3]];
                var B=Mesh.Vertices[Mesh.Indices[Triangle*3+1]];
                var C=Mesh.Vertices[Mesh.Indices[Triangle*3+2]];
                var SourceSide=-LogicalScalar.FromRatio(1,2)-Piece.Fragment.LocalCenter.R;
                var CutSide=-Piece.Fragment.LocalCenter.F;
                if(A.R==SourceSide&&B.R==SourceSide&&C.R==SourceSide){
                    Assert.Equal(FractureMesh.InteriorSlot,Mesh.Slots[Triangle]);
                    OldFace++;
                }else if(A.F==CutSide&&B.F==CutSide&&C.F==CutSide){
                    Assert.Equal(FractureMesh.InteriorSlot,Mesh.Slots[Triangle]);
                    NewFace++;
                }else{
                    Assert.Equal(FractureMesh.OuterSlot,Mesh.Slots[Triangle]);
                }
            }
            Assert.Equal(2,OldFace);
            Assert.Equal(2,NewFace);
        }
    }
    [Fact,Trait("Category","Unit")]public void SplitBoxProducesCappedBodiesThatCollideAndCanBeCutAgain(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Source=new Entity(1,1);
        var Negative=new Entity(2,1);
        var Positive=new Entity(3,1);
        var Floor=new Entity(4,1);
        var Center=new Logical.Vector3(0,3,0);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(PhysicsBodyDescription.CreateStaticBox(Source,Center,new(1,1,1))));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(PhysicsBodyDescription.CreateStaticBox(Floor,new(0,-1,0),new(10,1,10))));
        Assert.True(World.TryCutConvexBody(Source,Negative,Positive,Center,Logical.Vector3.UnitR,1,out var Cut,out var Error),Error);
        Assert.False(World.TryGetBodyState(Source,out _));
        Assert.Equal(3,World.BodyCount);
        Assert.Equal(LogicalScalar.FromInt64(4),Cut!.CutArea);
        Assert.Contains(FractureMesh.InteriorSlot,Cut.Negative.Mesh.Slots);
        Assert.Contains(FractureMesh.InteriorSlot,Cut.Positive.Mesh.Slots);
        Assert.True(World.TryGetBodyState(Negative,out var Left));
        Assert.True(World.TryGetBodyState(Positive,out var Right));
        var Half=LogicalScalar.FromRatio(1,2);
        Assert.Equal(new Logical.Vector3(-Half,3,0),Left.Position);
        Assert.Equal(new Logical.Vector3(Half,3,0),Right.Position);
        var Contacted=new HashSet<Entity>();
        for(ulong Tick=1;Tick<=200;Tick++){
            World.Step(Tick,64);
            foreach(var Contact in World.Events.Where(Event=>Event.Type==PhysicsEventType.ContactBegin)){
                if(Contact.First==Floor){Contacted.Add(Contact.Second);}
                if(Contact.Second==Floor){Contacted.Add(Contact.First);}
            }
        }
        Assert.Contains(Negative,Contacted);
        Assert.Contains(Positive,Contacted);
        Assert.True(World.TryGetBodyState(Positive,out var Settled));
        Assert.True(Settled.Position.U>=LogicalScalar.FromRatio(9,10)&&Settled.Position.U<=LogicalScalar.FromRatio(11,10));
        Assert.True(World.TryCutConvexBody(Positive,new(5,1),new(6,1),Settled.Position,Logical.Vector3.UnitF,1,out _,out Error),Error);
        Assert.False(World.TryGetBodyState(Positive,out _));
        Assert.Equal(4,World.BodyCount);
    }
    [Fact,Trait("Category","Unit")]public void TangentCutOrOccupiedDestinationPreservesTheSourceAndShapeCatalog(){
        var World=new Runtime.Physics.DeterministicPhysicsWorld();
        var Source=new Entity(1,1);
        var Occupied=new Entity(2,1);
        var Body=PhysicsBodyDescription.CreateDynamicBox(Source,new(5,3,2),new(1,1,1),7)with{
            Velocity=new PhysicsVelocity{Linear=new(1,0,2),Angular=new(0,0,1)}
        };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(Body));
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(PhysicsBodyDescription.CreateStaticBox(Occupied,default,new(1,1,1))));
        Assert.True(World.TryGetBodyState(Source,out var Before));
        Assert.False(World.TryCutConvexBody(Source,new(3,1),new(4,1),new(6,3,2),Logical.Vector3.UnitR,1,out var Failed,out _));
        Assert.Null(Failed);
        Assert.False(World.TryCutConvexBody(Source,Occupied,new(4,1),Body.Position,Logical.Vector3.UnitR,1,out Failed,out _));
        Assert.Null(Failed);
        Assert.True(World.TryGetBodyState(Source,out var After));
        Assert.Equal(Before,After);
        Assert.Equal(2,World.BodyCount);
        Assert.Equal(0,World.Shapes.Count);
        Assert.True(World.TryCutConvexBody(Source,new(3,1),new(4,1),Body.Position,Logical.Vector3.UnitR,1,out _,out var Error),Error);
        Assert.True(World.TryGetBodyState(new(4,1),out var Fragment));
        Assert.Equal(Body.Velocity.Linear+Logical.Vector3.Cross(Body.Velocity.Angular,Fragment.Position-Body.Position),Fragment.Velocity.Linear);
        Assert.Equal(Body.Velocity.Angular,Fragment.Velocity.Angular);
    }
}
