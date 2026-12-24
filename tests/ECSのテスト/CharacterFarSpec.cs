using CSharpGameEngine.Contracts;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Entities.Tests;

public sealed class CharacterFarSpec {
    [Fact]
    public void TheCharacterFindsTheFloorTheSameWayFarFromTheOrigin(){
        var Big=LogicalScalar.MaxValue-1000;
        // 0.35 のような 2 進数で割り切れない値も、割り切れる値も使う。どちらも、置いた場所で結果を変えない。
        var Written=new CharacterMotion {
            CapsuleRadius=LogicalScalar.ParseInvariant("0.35"),CapsuleHalfHeight=LogicalScalar.ParseInvariant("0.9"),StepHeight=LogicalScalar.ParseInvariant("0.45"),
            MinAnalogWalkSpeed=LogicalScalar.ParseInvariant("0.2"),AirControl=LogicalScalar.ParseInvariant("0.35"),MaxSlopeDegrees=LogicalScalar.ParseInvariant("44.765083"),
        };
        var Exact=new CharacterMotion { CapsuleRadius=LogicalScalar.FromRatio(3,8),CapsuleHalfHeight=LogicalScalar.FromRatio(7,8),StepHeight=LogicalScalar.FromRatio(1,2) };
        foreach(var Settings in new[]{Written,Exact,new CharacterMotion()}){
            var Origin=Walk(Logical.Vector3.Zero,Settings);
            foreach(var Far in new LogicalScalar[]{Big,-Big,1_000_000,-1_000_000,7,-7}){
                Assert.Equal(Origin,Walk(new(Far,Far,Far),Settings));
            }
        }
    }

    private static List<(CharacterMotionMode,Logical.Vector3)>Walk(Logical.Vector3 Offset,CharacterMotion Settings){
        var World=new DeterministicPhysicsWorld(1);
        World.Upsert(new(new Entity(1,1),1,new Collider { Shape=ColliderShape.Box,HalfExtents=new(40,1,40) },null,Offset+new Logical.Vector3(0,-1,0),LogicalQuaternion.Identity,default));
        World.Upsert(new(new Entity(2,1),2,new Collider { Shape=ColliderShape.Sphere,Radius=1 },null,Offset+new Logical.Vector3(3,0,0),LogicalQuaternion.Identity,default));
        var Motor=new CharacterMotor(World);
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
