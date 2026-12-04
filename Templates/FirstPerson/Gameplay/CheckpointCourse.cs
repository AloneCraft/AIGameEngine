using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Input;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;

namespace CgeFirstPerson;

public struct Checkpoint {
    public int Number;
    public string SoundPath;
}

public struct CourseExit {
    public bool Raised;
}

[InputActions]
public partial struct CourseActions {
    [Keys(Key.N),Gamepad(Pad.North)] public Button NewGame;
    [Keys(Key.L),Gamepad(Pad.West)] public Button Continue;
    [Keys(Key.K),Gamepad(Pad.East)] public Button Save;
}

[EngineService]
public sealed class CoursePlayer {
    public Entity Entity;
    public Transform Spawn;
    public bool ResetPosition;
    public bool ReachedExitThisRun;
}

[SystemPhase(SystemPhase.PostPhysics)]
internal struct LocateCoursePlayer:ISystem {
    public void Update(Entity Entity,in CharacterMotion Controller,ref Transform Pose,CoursePlayer Player){
        if(!Player.Entity.Equals(Entity)){Player.Entity=Entity;Player.Spawn=Pose;}
        if(Player.ResetPosition){Pose=Player.Spawn;Player.ResetPosition=false;}
    }
}

[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(LocateCoursePlayer))]
internal struct CollectCheckpoint:ISystem {
    public void Update(in Checkpoint Marker,in Transform Pose,in Collider Trigger,in Parent<CheckpointCourse> Parent,
        CoursePlayer Player,CourseProgressStore Store,Audio Audio,ref State State){
        if(!Trigger.IsTrigger||
            !State.World.TryGetComponent(Parent.Entity,out CheckpointCourse Course)||
            !State.World.TryGetComponent(Player.Entity,out Transform Body)||Body.Frame!=Pose.Frame){return;}
        if(!Course.TryCollect(Marker.Number,Body.Position,Pose.Position,Trigger.HalfExtents)){return;}
        if(State.World.TrySetComponent(Parent.Entity,Course)){
            if(!string.IsNullOrEmpty(Marker.SoundPath)){Audio.PlayLocal(new SoundAsset(Marker.SoundPath));}
            Store.Save(Course);
        }
    }
}

[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(CollectCheckpoint))]
internal struct OperateCourseExit:ISystem {
    public void Update(ref CourseExit Door,ref Transform Pose,in Parent<CheckpointCourse> Parent,
        CoursePlayer Player,CourseProgressStore Store,ref State State){
        if(!State.World.TryGetComponent(Parent.Entity,out CheckpointCourse Course)){return;}
        if(Door.Raised!=Course.ExitOpen){
            Pose.Position+=new Logical.Vector3(LogicalScalar.Zero,LogicalScalar.FromInt64(Course.ExitOpen?5:-5),LogicalScalar.Zero);
            Door.Raised=Course.ExitOpen;
        }
        if(!Door.Raised||Course.Finished||!State.World.TryGetComponent(Player.Entity,out Transform Body)||Body.Frame!=Pose.Frame){return;}
        if(!CheckpointCourse.Inside(Body.Position.R,Pose.Position.R+LogicalScalar.One,LogicalScalar.FromRatio(3,4))||
            !CheckpointCourse.Inside(Body.Position.F,Pose.Position.F,LogicalScalar.FromRatio(3,2))||
            !CheckpointCourse.Inside(Body.Position.U,Pose.Position.U-LogicalScalar.FromInt64(5),LogicalScalar.FromInt64(2))){return;}
        Course.Finished=true;
        if(State.World.TrySetComponent(Parent.Entity,Course)){
            Player.ReachedExitThisRun=true;
            Store.Save(Course);
        }
    }
}

[SystemPhase(SystemPhase.FrameInput)]
internal struct CourseSession:ISystem {
    private bool Started;
    private (int Mask,int Required,bool Finished,string? Error)? Displayed;
    public void Update(in CourseActions Actions,ref CheckpointCourse Course,ref ScreenText Hud,CoursePlayer Player,CourseProgressStore Store){
        if(!Started||Actions.Continue.Pressed){
            if(Store.Load(ref Course)){Player.ResetPosition=true;Player.ReachedExitThisRun=false;}
            Started=true;
        }
        if(Actions.NewGame.Pressed){
            Course.CollectedMask=0;
            Course.Finished=false;
            Player.ResetPosition=true;
            Player.ReachedExitThisRun=false;
        }
        if(Actions.Save.Pressed){Store.Save(Course);}
        var Current=(Course.CollectedMask,Course.RequiredCount,Course.Finished,Store.Error);
        if(Displayed==Current){return;}
        Displayed=Current;
        var Heading=Course.Finished?"Exit reached":Course.ExitOpen?"Exit open":"Find the checkpoints";
        var Caption=$"Checkpoints {Course.Count}/{Course.RequiredCount}\n{Heading}\nN: New   L: Continue   K: Save";
        Hud.Text=Store.Error is {} Error?Caption+"\n"+Error:Caption;
    }
}
