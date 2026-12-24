using CSharpGameEngine.Contracts;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Entities.Tests;

public sealed class LargeTriangleSpec {
    [Fact]
    public void ShapesRestOnTheSurfaceOfHugeTriangles(){
        var Tolerance=LogicalScalar.FromRatio(1,100);
        var Half=LogicalScalar.FromRatio(1,2);
        // 静止した中心の高さ。箱と球は 0.5、カプセルは 1。
        foreach(var (Shape,Rest) in new[]{(ColliderShape.Box,Half),(ColliderShape.Sphere,Half),(ColliderShape.Capsule,LogicalScalar.One)}){
            foreach(var Size in new long[]{1_000,10_000,50_000,1_000_000}){
                var World=new DeterministicPhysicsWorld(1);
                var Edge=LogicalScalar.FromInt64(Size/2);
                World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("g",[new(-Edge,0,-Edge),new(-Edge,0,Edge),new(Edge,0,-Edge),new(Edge,0,Edge)],[0,1,2,2,1,3]));
                World.Upsert(new(new Entity(1,1),1,new Collider { Shape=ColliderShape.StaticTriangleMesh,Asset="g" },null,default,LogicalQuaternion.Identity,default));
                World.Upsert(new(new Entity(2,1),2,new Collider { Shape=Shape },new RigidBody { Mass=1,GravityFactor=1 },new(3,2,1),LogicalQuaternion.Identity,default));
                for(var Tick=1UL;Tick<=120;Tick++){ World.Step(Tick); }
                Assert.True(World.TryGetBodyState(new Entity(2,1),out var State));
                var Error=State.Position.U-Rest;
                Assert.True(Error<Tolerance&&Error>-Tolerance,$"{Shape} {Size}: {State.Position.U}");
                World.ReleaseWorkers();
            }
        }
    }

    [Fact]
    public void FallingShapesOnHugeTerrainDoNotOverflow(){
        foreach(var Size in new long[]{10_000,100_000,10_000_000}){
            for(var Seed=0;Seed<20;Seed++){
                var Random=new Random(Seed);
                var World=new DeterministicPhysicsWorld(1);
                var Edge=LogicalScalar.FromInt64(Size);
                List<Logical.Vector3>Vertices=[];
                List<int>Indices=[];
                for(var R=0;R<=4;R++){
                    for(var F=0;F<=4;F++){ Vertices.Add(new((R-2)*Edge,R==2&&F==2?0:Random.Next(0,2)/LogicalScalar.FromInt64(4),(F-2)*Edge)); }
                }
                for(var R=0;R<4;R++){
                    for(var F=0;F<4;F++){
                        var Corner=R*5+F;
                        Indices.AddRange([Corner,Corner+1,Corner+5,Corner+1,Corner+6,Corner+5]);
                    }
                }
                World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("g",Vertices,Indices));
                World.Upsert(new(new Entity(1,1),1,new Collider { Shape=ColliderShape.StaticTriangleMesh,Asset="g" },null,default,LogicalQuaternion.Identity,default));
                for(var Id=2;Id<8;Id++){
                    var Shape=(Id%3) switch { 0=>ColliderShape.Sphere,1=>ColliderShape.Capsule,_=>ColliderShape.Box };
                    World.Upsert(new(new Entity(Id,1),(ulong)Id,new Collider { Shape=Shape },new RigidBody { Mass=1,GravityFactor=1,Ccd=(PhysicsCcdMode)Random.Next(3) },
                        new(Random.Next(-5,6),Random.Next(1,4),Random.Next(-5,6)),LogicalQuaternion.Identity,new PhysicsVelocity { Linear=new(Random.Next(-3,4),-Random.Next(0,30),Random.Next(-3,4)) }));
                }
                for(var Tick=1UL;Tick<=40;Tick++){ World.Step(Tick); }
                World.ReleaseWorkers();
            }
        }
    }
}
