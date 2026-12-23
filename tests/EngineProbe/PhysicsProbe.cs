using System.Globalization;
using System.Text.Json.Nodes;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;

namespace AIGameEngine.EngineProbe;

internal static class PhysicsProbe{
    private const int TickRate=60;

    /// <summary>
    /// 自由落下を、エンジンの計算を使わない十進数の式と比べる。
    /// 1 ティックごとに速度を先に更新する方式では、n ティック後の落下は g・dt²・n(n+1)/2 になる。
    /// </summary>
    internal static JsonObject FreeFall(){
        const int Ticks=120;
        var World=new DeterministicPhysicsWorld(1);
        var Body=new Entity(1,1);
        Require(World.Upsert(new(Body,1,new Collider{Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,2)},
            new RigidBody{Mass=1},new(0,1000,0),LogicalQuaternion.Identity,PhysicsVelocity.Zero)));
        var Largest=0m;
        for(var Tick=1;Tick<=Ticks;Tick++){
            World.Step((ulong)Tick);
            var Expected=1000m-9.80665m*Tick*(Tick+1)/2m/(TickRate*TickRate);
            Largest=Math.Max(Largest,Math.Abs(Height(World,Body)-Expected));
        }
        return new(){["ticks"]=Ticks,["maxHeightErrorMetres"]=(double)Largest,["fallenMetres"]=(double)(1000m-Height(World,Body))};
    }

    /// <summary>離れた場所で積んだ箱を落とし、1 本と 8 本のスレッドで、毎ティックの状態を比べる。</summary>
    internal static JsonObject WorkerCount(){
        const int Ticks=180;
        const int Piles=48;
        var Single=BoxPiles(1,Piles);
        var Many=BoxPiles(8,Piles);
        var FirstDifference=0;
        var MaximumContacts=0;
        for(var Tick=1;Tick<=Ticks;Tick++){
            Single.Step((ulong)Tick);
            Many.Step((ulong)Tick);
            MaximumContacts=Math.Max(MaximumContacts,Single.Events.Count(Item=>Item.Type is PhysicsEventType.ContactBegin or PhysicsEventType.ContactPersist));
            if(FirstDifference==0&&(Single.ComputeStateHash()!=Many.ComputeStateHash()||!Single.Events.SequenceEqual(Many.Events))){FirstDifference=Tick;}
        }
        return new(){["ticks"]=Ticks,["bodies"]=Single.BodyCount,["maxContacts"]=MaximumContacts,["firstDifferentTick"]=FirstDifference};
    }

    private static DeterministicPhysicsWorld BoxPiles(int Workers,int Piles){
        var World=new DeterministicPhysicsWorld(Workers);
        var Half=LogicalScalar.FromRatio(1,2);
        var Id=1;
        Require(World.Upsert(PhysicsBodyDescription.CreateStaticBox(new Entity(Id++,1),new(0,-1,0),new(200,1,200))));
        for(var Pile=0;Pile<Piles;Pile++){
            for(var Level=0;Level<2;Level++){
                var Position=new Logical.Vector3(Pile%8*4,LogicalScalar.FromRatio(3,4)+LogicalScalar.FromRatio(5*Level,4),Pile/8*4+LogicalScalar.FromRatio(Level,8));
                Require(World.Upsert(PhysicsBodyDescription.CreateDynamicBox(new Entity(Id++,1),Position,new(Half,Half,Half),1)));
            }
        }
        return World;
    }

    private static decimal Height(DeterministicPhysicsWorld World,Entity Body){
        if(!World.TryGetBodyState(Body,out var State)){throw new InvalidOperationException("剛体の状態を読めません。");}
        var Text=State.Position.U.ToString();
        // decimal が持てるのは約 28 桁なので、余る下の桁は切り捨てる。
        return decimal.Parse(Text[..Math.Min(Text.Length,26)],CultureInfo.InvariantCulture);
    }

    private static void Require(PhysicsUpdateStatus Status){
        if(Status!=PhysicsUpdateStatus.Success){throw new InvalidOperationException("剛体を登録できません: "+Status);}
    }
}
