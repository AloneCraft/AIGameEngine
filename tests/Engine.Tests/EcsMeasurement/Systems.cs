using AIGameEngine.Runtime.Simulation;

namespace AIGameEngine.Entities.Measurement;

/// <summary>軽い計算を大量の行にかける。3 つ続けて同じ構成を回る。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct FallSystem:ISystem{
    public void Update(ref MeasureVelocity MeasureVelocity){
        MeasureVelocity.U-=LogicalScalar.FromRatio(981,6000);
        if(MeasureVelocity.U<LogicalScalar.FromInt64(-50)){MeasureVelocity.U=LogicalScalar.FromInt64(50);}
    }
}

[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(FallSystem))]
internal struct MoveSystem:ISystem{
    public void Update(ref MeasurePosition MeasurePosition,in MeasureVelocity MeasureVelocity){
        var Step=LogicalScalar.FromRatio(1,60);
        MeasurePosition.R+=MeasureVelocity.R*Step;
        MeasurePosition.U+=MeasureVelocity.U*Step;
        MeasurePosition.F+=MeasureVelocity.F*Step;
    }
}

[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(MoveSystem))]
internal struct AgeSystem:ISystem{
    public void Update(ref Age Age)=>Age.Ticks++;
}

[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(AgeSystem))]
internal struct HeatSystem:ISystem{
    public void Update(ref Heat Heat,in Charge Charge)=>Heat.Value+=Charge.Value*LogicalScalar.FromRatio(1,128);
    public void Update(ref Heat Heat,ref Hunger Hunger){
        Heat.Value-=LogicalScalar.FromRatio(1,512);
        Hunger.Value=(Hunger.Value+7)%1009;
    }
}

[SystemPhase(SystemPhase.PhysicsSimulation)]
internal struct ChargeSystem:ISystem{
    public void Update(ref Charge Charge,in Heat Heat)=>Charge.Value=(Charge.Value-Heat.Value)*LogicalScalar.FromRatio(1,2);
    public void Update(ref Charge Charge,ref Score Score){
        Score.Value++;
        Charge.Value+=LogicalScalar.FromRatio(1,64);
    }
}

[SystemPhase(SystemPhase.PostPhysics)]
internal struct ScoreSystem:ISystem{
    public void Update(ref Score Score,in Hunger Hunger)=>Score.Value+=Hunger.Value;
    public void Update(ref Score Score,in Hunger Hunger,in Charge Charge,in Heat Heat)=>Score.Value+=Charge.Value>Heat.Value?1:2;
    public void Update(ref Score Score,in Age Age,in Hunger Hunger)=>Score.Value^=Age.Ticks+Hunger.Value;
}

/// <summary>生まれて消える物。イベント、削除、作成、構成の移動、有効と無効の切り替えを全部使う。</summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(HeatSystem))]
internal struct LifeSystem:ISystem{
    public void Spawn(ref MeasurePosition MeasurePosition,ref MeasureVelocity MeasureVelocity,ref Life Life,ref Stunned Stunned){}

    public void Update(Entity Entity,ref Life Life,in MeasurePosition MeasurePosition,in MeasureVelocity MeasureVelocity,in EventWriter<Expired> Expired,ref State State){
        if(--Life.Remaining<=0){
            Expired.Send(new(Entity,Life.Births));
        }else if((Entity.Index+(int)State.FixedTick)%97==0){
            State.World.SetComponentEnabled(Entity,EcsComponentType.MeasureVelocity,!State.World.IsComponentEnabled(Entity,EcsComponentType.MeasureVelocity));
            State.World.MoveArchetype(Entity,MeasurePosition,MeasureVelocity,Life,new Stunned{Remaining=5+Entity.Index%7},ref State);
        }
    }
}

[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(LifeSystem))]
internal struct ExpireSystem:ISystem{
    public void Update(in Expired Expired,ref State State){
        State.World.DestroyDeferred(Expired.Entity);
        var Seed=Expired.Entity.Index*31+Expired.Births;
        var Next=State.World.CreateDeferred(new MeasurePosition{R=LogicalScalar.FromInt64(Seed%1000)},
            new MeasureVelocity{R=LogicalScalar.FromRatio(Seed%13,8),U=LogicalScalar.FromInt64(Seed%29)},
            new Life{Remaining=20+Seed%180,Births=Expired.Births+1});
        if(Seed%5==0){State.World.CreateDeferred(new MeasurePosition(),new Parent{Value=Next},new Offset{U=LogicalScalar.One},new Life{Remaining=20+Seed%60});}
    }
}

/// <summary>親に付いた物は、イベントを使わずに自分で消える。</summary>
[SystemPhase(SystemPhase.FixedSimulation),RunsAfter(typeof(LifeSystem))]
internal struct ChildLifeSystem:ISystem{
    public void Update(Entity Entity,ref Life Life,in Offset Offset,ref State State){
        if(--Life.Remaining<=0){State.World.DestroyDeferred(Entity);}
    }
}

/// <summary>無効になった速度を、しばらくして有効へ戻す。</summary>
[SystemPhase(SystemPhase.PhysicsSimulation),RunsBefore(typeof(StunSystem))]
internal struct WakeSystem:ISystem{
    public void Update(Entity Entity,in Life Life,ref State State){
        if((Entity.Index+(int)State.FixedTick)%31==0){State.World.SetComponentEnabled(Entity,EcsComponentType.MeasureVelocity,true);}
    }
}

[SystemPhase(SystemPhase.PhysicsSimulation)]
internal struct StunSystem:ISystem{
    public void Update(Entity Entity,ref Stunned Stunned,in MeasurePosition MeasurePosition,in MeasureVelocity MeasureVelocity,in Life Life,ref State State){
        if(--Stunned.Remaining<=0){State.World.MoveArchetype(Entity,MeasurePosition,MeasureVelocity,Life,ref State);}
    }
}

[SystemPhase(SystemPhase.PostPhysics)]
internal struct FollowSystem:ISystem{
    public void Update(ref Offset Offset,in Parent<MeasurePosition> Parent){
        Offset.R=Parent.Value.R+LogicalScalar.One;
        Offset.U=Parent.Value.U;
        Offset.F=Parent.Value.F;
    }
}

/// <summary>時刻と、ほかの Entity の位置を読む。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
internal struct ChaseSystem:ISystem{
    public void Update(ref Chase Chase,in State State){
        if(!State.World.TryGetComponent(Chase.Target,out MeasurePosition Target)){return;}
        var Step=LogicalScalar.FromRatio(4,State.FixedTickRate);
        Chase.R+=(Target.R-Chase.R)*Step;
        Chase.U+=(Target.U-Chase.U)*Step;
        Chase.F+=(Target.F-Chase.F)*Step;
    }
}

/// <summary>測定するシーンが使う構成を宣言する。</summary>
internal struct MeasurementShapes:ISystem{
    public void Spawn(ref MeasurePosition MeasurePosition,ref MeasureVelocity MeasureVelocity,ref Age Age){}
    public void Spawn(ref MeasurePosition MeasurePosition,ref MeasureVelocity MeasureVelocity,ref Life Life){}
    public void Spawn(ref MeasurePosition MeasurePosition,ref Parent Parent,ref Offset Offset,ref Life Life){}
    public void Spawn(ref Heat Heat,ref Charge Charge,ref Hunger Hunger,ref Score Score,ref Age Age){}
    public void Spawn(ref Heat Heat,ref Charge Charge,ref Hunger Hunger,ref Score Score){}
    public void Spawn(ref Heat Heat,ref Charge Charge,ref Score Score,ref Age Age){}
    public void Spawn(ref Heat Heat,ref Hunger Hunger,ref Score Score){}
    public void Spawn(ref Heat Heat,ref Charge Charge,ref MeasureVelocity MeasureVelocity){}
    public void Spawn(ref MeasurePosition MeasurePosition,ref MeasureVelocity MeasureVelocity,ref Heat Heat,ref Charge Charge,ref Hunger Hunger,ref Score Score,ref Age Age){}
}
