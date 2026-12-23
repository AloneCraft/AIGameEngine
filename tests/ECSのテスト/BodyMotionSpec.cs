using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>剛体の移動を分けても、1 本で動かしたときと同じ結果になること。</summary>
[Collection(nameof(RowSchedulerSpec))]
public sealed class BodyMotionSpec {
    [Fact,Trait("Category","Unit")]
    public void MatchesTheSingleThread(){
        //速く飛ぶ物、連続の当たり判定をする物、位置が桁あふれする物が混ざる。状態、出来事、問い合わせの結果がすべて同じ
        var Expected=Run(new(1));
        foreach(var Workers in new[]{8,20}){ Assert.Equal(Expected,Run(new(Workers))); }
        Assert.Equal(Expected,Run(new()));
        Assert.Contains(Expected,static Line=>Line.Contains("Fault",StringComparison.Ordinal));
    }

    private static List<string>Run(DeterministicPhysicsWorld World){
        var Half=LogicalScalar.FromRatio(1,2);
        var Box=new Collider { Shape=ColliderShape.Box,HalfExtents=new(Half,Half,Half) };
        Add(World,1,new Collider { Shape=ColliderShape.Box,HalfExtents=new(200,1,200) },null,new(0,-1,0),default,default);
        Add(World,2,new Collider { Shape=ColliderShape.Box,HalfExtents=new(1,4,40) },null,new(30,4,0),default,default);
        for(var Index=0;Index<200;Index++){
            var Velocity=new Logical.Vector3((Index%7-3)*LogicalScalar.FromInt64(9),Index%3,(Index%5-2)*LogicalScalar.FromInt64(4));
            Add(World,10+Index,Box,1+Index%3,new((Index%20-10)*2,1+Index%4,(Index/20-5)*2),Velocity,
                Index%11==0?PhysicsCcdMode.ContinuousStatic:PhysicsCcdMode.Discrete);
        }
        //次の位置が数値の範囲を超える物。位置の更新で失敗として扱う
        Add(World,110_000,Box,1,new(0,LogicalScalar.MaxValue-2,0),new(0,LogicalScalar.FromInt64(1000),0),default);
        List<string>Result=[];
        List<PhysicsOverlapHit>Hits=[];
        for(var Tick=1UL;Tick<=60;Tick++){
            World.Step(Tick);
            Result.Add(World.ComputeStateHash().ToString("x16"));
            Result.AddRange(World.Events.ToArray().Select(static Event=>Event.ToString()));
            //探索木を通した結果
            Hits.Clear();
            World.Overlap(new PhysicsAabb(new(-12,0,-12),new(12,4,12)),PhysicsLayerMask.All,Hits);
            Result.Add(string.Join(",",Hits.Select(static Hit=>Hit.Entity.ToString())));
        }
        World.ReleaseWorkers();
        return Result;
    }

    private static void Add(DeterministicPhysicsWorld World,int Id,Collider Collider,int?Mass,Logical.Vector3 Position,Logical.Vector3 Velocity,PhysicsCcdMode Ccd)=>
        Assert.Equal(PhysicsUpdateStatus.Success,World.Upsert(new(new Entity(Id,1),(ulong)Id,Collider,
            Mass is { }Value?new RigidBody { MotionType=PhysicsMotionType.Dynamic,Mass=Value,GravityFactor=1,Ccd=Ccd }:null,Position,LogicalQuaternion.Identity,
            new PhysicsVelocity { Linear=Velocity })));
}
