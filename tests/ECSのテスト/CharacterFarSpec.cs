using CSharpGameEngine.Contracts;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Entities.Tests;

public sealed class CharacterFarSpec {
    [Fact]
    public void TheCharacterFindsTheFloorTheSameWayFarFromTheOrigin(){
        var Big=LogicalScalar.MaxValue-1000;
        var Origin=Walk(Logical.Vector3.Zero);
        foreach(var Offset in new Logical.Vector3[]{new(Big,Big,Big),new(-Big,-Big,-Big)}){
            Assert.Equal(Origin,Walk(Offset));
        }
    }

    private static List<(CharacterMotionMode,Logical.Vector3)>Walk(Logical.Vector3 Offset){
        var World=new DeterministicPhysicsWorld(1);
        World.Upsert(new(new Entity(1,1),1,new Collider { Shape=ColliderShape.Box,HalfExtents=new(40,1,40) },null,Offset+new Logical.Vector3(0,-1,0),LogicalQuaternion.Identity,default));
        World.Upsert(new(new Entity(2,1),2,new Collider { Shape=ColliderShape.Sphere,Radius=1 },null,Offset+new Logical.Vector3(3,0,0),LogicalQuaternion.Identity,default));
        var Motor=new CharacterMotor(World);
        var Settings=new CharacterMotion();
        var Position=Offset+new Logical.Vector3(0,2,0);
        var State=new CharacterMotionState { Mode=CharacterMotionMode.Falling };
        var Input=new MoveIntent { Direction=new(1,0,0) };
        var Delta=LogicalScalar.One/LogicalScalar.FromInt64(60);
        List<(CharacterMotionMode,Logical.Vector3)>Log=[];
        for(var Tick=0;Tick<180;Tick++){
            Motor.Step(Settings,ref Position,ref State,ref Input,Delta);
            Log.Add((State.Mode,Position-Offset));
        }
        World.ReleaseWorkers();
        return Log;
    }
}
