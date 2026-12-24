using CSharpGameEngine.Entities;
namespace CSharpGameEngine.Runtime.Physics;
public sealed partial class DeterministicPhysicsWorld {
    /// <summary>剛体に掛かる重力の大きさ（m/s²）。水が押し返す力も、同じ値から求める。</summary>
    internal static LogicalScalar GravityStrength=>-Gravity.U;
    /// <summary>水に浮かべる計算に使う、動く剛体の今の状態。</summary>
    internal bool TryGetFloating(Entity Entity,out FloatingBody Result){
        Result=default;
        if(!this.StableIdByEntity.TryGetValue(Entity,out var StableId)||!this.Bodies.TryGetValue(StableId,out var Body)||!IsDynamic(Body)||Body.RigidBody is not{ } RigidBody){ return false; }
        Result=new(Entity,StableId,Body.Collider,Body.Asset,Body.Position,Body.Rotation,Body.Velocity,RigidBody.Mass,RigidBody.GravityFactor,Body.IsSleeping);
        return true;
    }
}
