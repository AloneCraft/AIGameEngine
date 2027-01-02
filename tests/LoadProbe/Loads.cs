using AIGameEngine.Core;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Character;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Runtime.Windows;
namespace LoadProbe;
public enum LoadKind{
    /// <summary>積んだ箱が崩れて、止まるまで。</summary>
    BoxPile,
    /// <summary>並んだ壁へ、重い玉を順番に落とす。</summary>
    FallingBalls,
    /// <summary>歩き回り、ぶつかり合う人。</summary>
    Crowd,
}
/// <summary>始まったときに、置いた場所の周りに物を並べる。</summary>
public struct Load{
    public LoadKind Kind;
    public int Count;
}
public struct LoadState:IRuntimeComponent<Load>{
    public bool Placed;
}
/// <summary>歩く向きを決める番号。</summary>
public struct Walker{
    public int Number;
    public int Ticks;
}
internal struct Place:ISystem{
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref Collider Collider,ref RigidBody Body,ref PhysicsRotation Rotation,ref PhysicsVelocity Velocity){}
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref CharacterMotion Motion,ref CharacterMotionState Moving,ref MoveIntent Intent,ref Walker Walker){}
    public void Update(ref Transform Transform,in Load Load,ref LoadState Runtime,ref State State){
        if(Runtime.Placed){return;}
        Runtime.Placed=true;
        var Half=LogicalScalar.FromRatio(1,2);
        for(var Index=0;Index<Load.Count;Index++){
            var At=Transform;
            switch(Load.Kind){
                case LoadKind.BoxPile:
                    //10 列 × 10 列の段を、少しずつずらして重ねる
                    var Level=Index/100;
                    At.Position+=new Logical.Vector3(Index%10*LogicalScalar.FromRatio(11,10)+Level%3*LogicalScalar.FromRatio(1,5),Half+Level*LogicalScalar.FromRatio(11,10),Index/10%10*LogicalScalar.FromRatio(11,10));
                    State.World.CreateDeferred(At,new PrimitiveMesh{Type=PrimitiveType.Box},new Collider{Shape=ColliderShape.Box,HalfExtents=new(Half,Half,Half)},
                        new RigidBody{Mass=10},new PhysicsRotation{Value=LogicalQuaternion.Identity},new PhysicsVelocity());
                    break;
                case LoadKind.FallingBalls:
                    //高さを変えて、壁に当たる時刻をずらす
                    At.Position+=new Logical.Vector3(Index%8*4,6+Index/8*12+Index%8,Index%2*Half);
                    State.World.CreateDeferred(At,new PrimitiveMesh{Type=PrimitiveType.Sphere},new Collider{Shape=ColliderShape.Sphere,Radius=Half},
                        new RigidBody{Mass=800},new PhysicsRotation{Value=LogicalQuaternion.Identity},new PhysicsVelocity());
                    break;
                default:
                    At.Position+=new Logical.Vector3(Index%20*LogicalScalar.FromRatio(3,2),1,Index/20*LogicalScalar.FromRatio(3,2));
                    State.World.CreateDeferred(At,new PrimitiveMesh{Type=PrimitiveType.Capsule},new CharacterMotion(),new CharacterMotionState(),new MoveIntent(),new Walker{Number=Index});
                    break;
            }
        }
    }
}
/// <summary>90 ティックごとに向きを変える。向きは番号だけで決まるので、毎回同じ動きになる。</summary>
[SystemPhase(SystemPhase.FrameInput)]
internal struct Wander:ISystem{
    public void Update(ref Walker Walker,ref MoveIntent Intent){
        var Turn=(Walker.Number*7+Walker.Ticks++/90*3)%8;
        Intent.Direction=new Logical.Vector3(Turn is 0 or 1 or 7?1:Turn is 3 or 4 or 5?-1:0,0,Turn is 1 or 2 or 3?1:Turn is 5 or 6 or 7?-1:0);
    }
}
