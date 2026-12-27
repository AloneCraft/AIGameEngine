using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>形を動かす問い合わせと、球以外の連続衝突判定。正しい答えは、図形の式から手で求めた距離。</summary>
public sealed class PhysicsShapeCastSpec{
    private static readonly LogicalScalar Tolerance=LogicalScalar.FromRatio(1,1000);
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);
    private static readonly LogicalQuaternion Eighth=new(0,LogicalScalar.FromSingle(0.38268343f),0,LogicalScalar.FromSingle(0.92387953f));
    private static LogicalScalar N(double Value)=>LogicalScalar.FromRatio((long)Math.Round(Value*1_000_000),1_000_000);
    private static Logical.Vector3 V(double R,double U,double F)=>new(N(R),N(U),N(F));
    private static Collider Box(double R,double U,double F)=>new(){ Shape=ColliderShape.Box,HalfExtents=V(R,U,F) };
    private static Collider Slippery(Collider Shape){
        Shape.Material=new(){ Friction=LogicalScalar.Zero };
        return Shape;
    }
    private static Collider Ball(double Radius)=>new(){ Shape=ColliderShape.Sphere,Radius=N(Radius) };
    private static Collider Pill(double Radius,double HalfHeight)=>new(){ Shape=ColliderShape.Capsule,Radius=N(Radius),HalfHeight=N(HalfHeight) };
    private static void Near(double Expected,LogicalScalar Actual)=>
        Assert.True(N(Expected)-Actual<Tolerance&&Actual-N(Expected)<Tolerance,$"{Expected} と {Actual}");

    private static DeterministicPhysicsWorld World(int Workers=1){
        var World=new DeterministicPhysicsWorld(Workers);
        var Points=new Logical.Vector3[]{new(-1,-1,-1),new(1,-1,-1),new(-1,1,-1),new(-1,-1,1)};
        var Wedge=PhysicsShapeAsset.CreateConvexPolyhedron("wedge",Points,[0,2,1,0,1,3,0,3,2,1,2,3]);
        World.Shapes.Add(Wedge);
        World.Shapes.Add(PhysicsShapeAsset.CreateCompound("pair",[Wedge]));
        World.Shapes.Add(PhysicsShapeAsset.CreateStaticTriangleMesh("floor",
            [new(-10,0,-10),new(10,0,-10),new(10,0,10),new(-10,0,10)],[0,2,1,0,3,2]));
        return World;
    }
    private static Entity Fixed(DeterministicPhysicsWorld World,int Id,Collider Shape,Logical.Vector3 Position,LogicalQuaternion? Rotation=null){
        var Entity=new Entity(Id,1);
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Entity,(ulong)Id,Shape,null,Position,Rotation??LogicalQuaternion.Identity,default)));
        return Entity;
    }
    private static Entity Moving(DeterministicPhysicsWorld World,int Id,Collider Shape,Logical.Vector3 Position,Logical.Vector3 Velocity,
        PhysicsCcdMode Ccd=PhysicsCcdMode.ContinuousDynamic,int Gravity=0){
        var Entity=new Entity(Id,1);
        var Body=new RigidBody{ MotionType=PhysicsMotionType.Dynamic,Mass=1,GravityFactor=Gravity,AllowSleep=false,Ccd=Ccd };
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(Entity,(ulong)Id,Shape,Body,Position,LogicalQuaternion.Identity,
            new PhysicsVelocity{ Linear=Velocity })));
        return Entity;
    }
    private static List<PhysicsSweepHit> Cast(DeterministicPhysicsWorld World,Collider Shape,Logical.Vector3 Origin,Logical.Vector3 Direction,int Distance=100){
        List<PhysicsSweepHit> Hits=[];
        Assert.Equal(PhysicsQueryStatus.Success,World.Sweep(Shape,Origin,Direction,Distance,PhysicsLayerMask.All,Hits).Status);
        return Hits;
    }
    private static PhysicsBodyState State(DeterministicPhysicsWorld World,Entity Entity){
        Assert.True(World.TryGetBodyState(Entity,out var Result));
        return Result;
    }

    [Theory,Trait("Category","Unit")]
    [InlineData(0)]
    [InlineData(1000000)]
    public void SweepUsesTheWholeShape(int Far){
        var Base=new Logical.Vector3(Far,0,Far);
        {
            //球の端だけが箱の角に当たる。中心の線は外れる
            var Scene=World();
            Fixed(Scene,1,Box(1,1,1),Base);
            var Hit=Assert.Single(Cast(Scene,Ball(0.5),Base+V(1.3,0,-5),V(0,0,1)));
            Near(5-1-0.4,Hit.Distance);
            Near(0.6,Hit.Normal.R);
            Near(-0.8,Hit.Normal.F);
            Near(1,Hit.Point.R-Base.R);
            Near(-1,Hit.Point.F-Base.F);
            Assert.Empty(Cast(Scene,Ball(0.5),Base+V(1.51,0,-5),V(0,0,1)));
        }
        {
            //箱の端だけが球に当たる。大きさが軸ごとに違っても、進む向きの幅を使う
            var Scene=World();
            Fixed(Scene,1,Ball(1),Base);
            Near(5-1-0.25,Assert.Single(Cast(Scene,Box(2,0.25,0.25),Base+V(0,0,-5),V(0,0,1))).Distance);
            Near(5-0.25-0.8,Assert.Single(Cast(Scene,Box(2,0.25,0.25),Base+V(2.6,0,-5),V(0,0,1))).Distance);
            Assert.Empty(Cast(Scene,Box(2,0.25,0.25),Base+V(3.01,0,-5),V(0,0,1)));
        }
        {
            //45 度回した箱の囲む箱の角は、何もない
            var Scene=World();
            Fixed(Scene,1,Box(1,1,1),Base,Eighth);
            Assert.Empty(Cast(Scene,Ball(0.1),Base+V(1.3,5,1.3),V(0,-1,0)));
            Near(5-1.41421356-0.5,Assert.Single(Cast(Scene,Ball(0.5),Base+V(0,0,-5),V(0,0,1))).Distance);
        }
        {
            //カプセル、凸の形、まとめた形を動かす
            var Scene=World();
            Fixed(Scene,1,Box(1,1,1),Base);
            Near(5-1-0.4,Assert.Single(Cast(Scene,Pill(0.5,1),Base+V(0,2.3,-5),V(0,0,1))).Distance);
            Near(5-1-1,Assert.Single(Cast(Scene,new(){ Shape=ColliderShape.ConvexAsset,Asset="wedge" },Base+V(0,0,-5),V(0,0,1))).Distance);
            Near(5-1-1,Assert.Single(Cast(Scene,new(){ Shape=ColliderShape.Compound,Asset="pair" },Base+V(0,0,-5),V(0,0,1))).Distance);
        }
        {
            //三角形の地面。球の中心が端の外でも、半径が届けば当たる
            var Scene=World();
            Fixed(Scene,1,new(){ Shape=ColliderShape.StaticTriangleMesh,Asset="floor" },Base);
            Near(5-0.4005,Assert.Single(Cast(Scene,Ball(0.5),Base+V(10.3,5,0),V(0,-1,0))).Distance);
            Near(5-0.5005,Assert.Single(Cast(Scene,Box(0.5,0.5,0.5),Base+V(10.3,5,0),V(0,-1,0))).Distance);
            Assert.Empty(Cast(Scene,Box(0.5,0.5,0.5),Base+V(10.6,5,0),V(0,-1,0)));
        }
        {
            //始めから重なる物は距離 0。触れているだけで離れる向きなら当たらない
            var Scene=World();
            Fixed(Scene,1,Box(1,1,1),Base);
            Assert.True(Assert.Single(Cast(Scene,Ball(0.5),Base+V(0,1.2,0),V(0,1,0))).Distance.IsZero);
            Assert.Empty(Cast(Scene,Ball(0.5),Base+V(0,1.5,0),V(0,1,0)));
            Assert.Empty(Cast(Scene,Ball(0.5),Base+V(0,1.5,0),V(0,0,1)));
            Assert.Empty(Cast(Scene,Ball(0.5),Base+V(0,3,0),V(0,-1,0),1));
        }
        {
            //近い順。形の置き場所のずれ（Center）も使う
            var Scene=World();
            Fixed(Scene,1,Box(1,1,1),Base+V(0,0,6));
            Fixed(Scene,2,Box(1,1,1),Base);
            var Shape=Ball(0.5);
            Shape.Center=V(0,0,-1);
            var Hits=Cast(Scene,Shape,Base+V(0,0,-5),V(0,0,1));
            Assert.Equal([2UL,1UL],Hits.Select(static Hit=>Hit.StableId));
            Near(5+1-1-0.5,Hits[0].Distance);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void CcdStopsEveryShapeAtTheSurface(){
        foreach(var Shape in new[]{ Box(0.1,0.1,0.1),Pill(0.1,0.1),new Collider{ Shape=ColliderShape.ConvexAsset,Asset="wedge" } }){
            //1 ティックで薄い壁を通り越す速さ
            var Scene=World();
            Fixed(Scene,1,Box(5,5,0.02),V(0,0,3));
            var Bullet=Moving(Scene,2,Shape,V(0,0,0),V(0,0,600),PhysicsCcdMode.ContinuousStatic);
            Scene.Step(1);
            Assert.True(State(Scene,Bullet).Position.F<N(3),$"{Shape.Shape} が壁を抜けた");
        }
        foreach(var Mode in new[]{ PhysicsCcdMode.ContinuousStatic,PhysicsCcdMode.ContinuousDynamic }){
            //傾いた壁の囲む箱の角を通る物は、止まらない
            var Scene=World();
            Fixed(Scene,1,Box(1,1,1),V(0,0,0),Eighth);
            var Bullet=Moving(Scene,2,Box(0.05,0.05,0.05),V(1.2,0,1.2)+V(-3,0,3),V(360,0,-360),Mode);
            Scene.Step(1);
            Near(1.2+3,State(Scene,Bullet).Position.R);
        }
        foreach(var Shape in new[]{ Box(0.1,0.1,0.1),Pill(0.1,0.1) }){
            //速い物どうしが、すれ違わずにぶつかる
            var Scene=World();
            var Left=Moving(Scene,1,Shape,V(-3,0,0),V(300,0,0));
            var Right=Moving(Scene,2,Shape,V(3,0,0),V(-300,0,0));
            Scene.Step(1);
            Assert.True(State(Scene,Left).Position.R<State(Scene,Right).Position.R,$"{Shape.Shape} がすれ違った");
            Assert.True(State(Scene,Left).Velocity.Linear.R<N(1));
        }
        {
            //トリガーは通り抜ける
            var Scene=World();
            var Zone=Box(1,1,1);
            Zone.IsTrigger=true;
            Fixed(Scene,1,Zone,V(0,0,2));
            var Bullet=Moving(Scene,2,Box(0.1,0.1,0.1),V(0,0,0),V(0,0,300));
            Scene.Step(1);
            Near(5,State(Scene,Bullet).Position.F);
        }
    }

    [Theory,Trait("Category","Unit")]
    [InlineData(PhysicsCcdMode.ContinuousStatic)]
    [InlineData(PhysicsCcdMode.ContinuousDynamic)]
    public void CcdLetsRestingBodiesSlide(PhysicsCcdMode Mode){
        foreach(var Mesh in new[]{ false,true }){
            foreach(var Shape in new[]{ Box(0.5,0.5,0.5),Pill(0.5,0.25),Ball(0.5) }){
                //摩擦のない地面に置いた物が、そのまま滑る。三角形の継ぎ目でも引っかからない
                var Scene=World();
                if(Mesh){
                    Fixed(Scene,1,Slippery(new(){ Shape=ColliderShape.StaticTriangleMesh,Asset="floor" }),V(0,0,0));
                }else{
                    Fixed(Scene,1,Slippery(Box(10,0.5,10)),V(0,-0.5,0));
                }
                var Height=Shape.Shape==ColliderShape.Capsule?0.75:0.5;
                var Body=Moving(Scene,2,Slippery(Shape),V(-4,Height,-3),V(6,0,4.5),Mode,1);
                for(var Tick=1UL;Tick<=60;Tick++){ Scene.Step(Tick); }
                var End=State(Scene,Body).Position;
                Assert.True(End.R>N(1.8)&&End.F>N(1.3)&&End.U>N(Height-0.05),$"{Shape.Shape} 三角形={Mesh} が {End}");
            }
        }
    }

    [Fact,Trait("Category","Unit")]
    public void CcdMatchesAcrossWorkers(){
        static List<string> Run(int Workers){
            var Scene=World(Workers);
            Fixed(Scene,1,new(){ Shape=ColliderShape.StaticTriangleMesh,Asset="floor" },V(0,0,0));
            Fixed(Scene,2,Box(0.02,3,10),V(4,3,0));
            List<Entity> Bodies=[];
            for(var Index=0;Index<48;Index++){
                Collider Shape=(Index%3) switch{ 0=>Box(0.2,0.3,0.25),1=>Pill(0.2,0.2),_=>Ball(0.25) };
                Bodies.Add(Moving(Scene,10+Index,Shape,V(-6+Index%6*1.1,1+Index/6*0.9,Index%4*0.5),V(20-Index%5*9,-3,Index%3-1),
                    Index%4==0?PhysicsCcdMode.Discrete:PhysicsCcdMode.ContinuousDynamic,1));
            }
            List<string> Result=[];
            for(var Tick=1UL;Tick<=90;Tick++){
                Scene.Step(Tick);
                foreach(var Body in Bodies){ Result.Add(State(Scene,Body).ToString()); }
            }
            Scene.ReleaseWorkers();
            return Result;
        }
        var Expected=Run(1);
        Assert.Equal(Expected,Run(1));
        foreach(var Workers in new[]{ 8,20 }){ Assert.Equal(Expected,Run(Workers)); }
    }
}
