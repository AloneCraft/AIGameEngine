using AIGameEngine.Engine.Core.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Engine.Core;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Character;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Runtime.Components.Gameplay;
public enum SwitchActivation:byte{Interact,Enter}
public enum DoorOpeningClip:byte{Lift,SlideRight}
[SceneComponentOrder(SceneComponentCategory.Gameplay,10)]
public struct DoorSwitch{
    public string TargetNodeId;
    public SwitchActivation Activation;
    public string?SoundPath;
}
[SceneComponentOrder(SceneComponentCategory.Gameplay,20)]
public struct SlidingDoor{
    public DoorOpeningClip Clip;
    public LogicalScalar TravelMeters;
    public int DurationTicks;
    public int PassagePercent;
    internal bool Requested;
    internal int ElapsedTicks;
    internal bool Passable;
    internal bool Finished;
}
[SceneComponentOrder(SceneComponentCategory.Gameplay,30)]
public struct SlidingDoorPanel{
    internal bool Initialized;
    internal Logical.Vector3 ClosedPosition;
}
[SceneComponentOrder(SceneComponentCategory.Gameplay,40)]
public struct DoorExit{
    public string TargetNodeId;
    internal bool Reached;
}
[SceneComponentOrder(SceneComponentCategory.Gameplay,50)]
public struct InteractionHud{}
[InputActions]
public partial struct InteractionActions{
    [Keys(Key.E),Gamepad(Pad.West)]public Button Interact;
}
[EngineService]
public sealed class InteractionFrame{
    internal Entity Player;
    internal Entity Switch;
    internal Entity Door;
    internal LogicalScalar Distance;
    internal bool Automatic;
    internal string?SoundPath;
}
internal static class DoorInteraction{
    internal static bool TryDoor(AIGameEngine.Entities.World World,Entity Owner,string?NodeId,out Entity Door,out SlidingDoor Settings){
        Door=default;
        Settings=default;
        return Guid.TryParse(NodeId,out var GuidId)&&World.TryResolveSceneNode(World.GetOwningScene(Owner),GuidId,out Door)
            &&World.TryGetComponent(Door,out Settings);
    }
    internal static bool Overlaps(AIGameEngine.Entities.World World,Entity Volume,Entity Player,in Collider Trigger,
        out LogicalScalar Distance){
        Distance=default;
        if(!World.IsAlive(Player)||!Trigger.IsTrigger||!BoxColliderPose.TryResolve(World,Volume,Trigger,out var Box)||
            !World.TryGetComponent(Volume,out Transform VolumeTransform)||
            RuntimeWorldTransform.TryResolveWorld(Player,World,out var Body,out var PlayerFrame)!=FixedTransformResolveStatus.Success||
            VolumeTransform.Frame!=PlayerFrame){
            return false;
        }
        var Point=Body.Logical.Translation;
        if(!LogicalScalar.TrySubtract(Point.R,Box.Center.R,out var DeltaR)
            ||!LogicalScalar.TrySubtract(Point.U,Box.Center.U,out var DeltaU)
            ||!LogicalScalar.TrySubtract(Point.F,Box.Center.F,out var DeltaF)
            ||!Box.Rotation.Conjugate().TryRotate(new(DeltaR,DeltaU,DeltaF),out var Local)){
            return false;
        }
        var(Right,Up,Forward)=Local;
        var Half=Box.Half;
        if(Right<-Half.R||Right>Half.R||Up<-Half.U||Up>Half.U||Forward<-Half.F||Forward>Half.F){return false;}
        if(Right<0){
            Distance=-Right;
        }else{
            Distance=Right;
        }
        LogicalScalar Height;
        if(Up<0){
            Height=-Up;
        }else{
            Height=Up;
        }
        LogicalScalar Depth;
        if(Forward<0){
            Depth=-Forward;
        }else{
            Depth=Forward;
        }
        if(Height>Distance){Distance=Height;}
        if(Depth>Distance){Distance=Depth;}
        return true;
    }
}
[SystemPhase(SystemPhase.FrameInput)]
internal struct ReadInteractionPlayer:ISystem{
    public void Update(Entity Entity,in CharacterMotion Motion,in MoveIntent Intent,in ViewAngles View,InteractionFrame Frame){
        Frame.Player=Entity;
        Frame.Switch=default;
        Frame.Door=default;
        Frame.Distance=default;
        Frame.SoundPath=null;
        Frame.Automatic=false;
    }
}
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(ReadInteractionPlayer))]
internal struct ResolveDoorSwitch:ISystem{
    public void Update(Entity Entity,in DoorSwitch Switch,in Collider Trigger,InteractionFrame Frame,ref State State){
        if(!DoorInteraction.Overlaps(State.World,Entity,Frame.Player,Trigger,out var Distance)||
            !DoorInteraction.TryDoor(State.World,Entity,Switch.TargetNodeId,out var Door,out var Settings)||Settings.Requested){return;}
        if(Frame.Switch.Generation!=0&&(Distance>Frame.Distance||Distance==Frame.Distance&&Entity.Index>=Frame.Switch.Index)){return;}
        Frame.Switch=Entity;
        Frame.Door=Door;
        Frame.Distance=Distance;
        Frame.Automatic=Switch.Activation==SwitchActivation.Enter;
        Frame.SoundPath=Switch.SoundPath;
    }
}
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(ResolveDoorSwitch))]
internal struct ActivateDoorSwitch:ISystem{
    public void Update(Entity Entity,ref DoorSwitch Switch,in InteractionActions Actions,InteractionFrame Frame,
        AIGameEngine.Runtime.Windows.Audio Audio,ref State State){
#if CGE_PLATFORM_ANDROID
        AIGameEngine.Runtime.Android.AndroidGameHost.PublishInteraction(Frame.Switch.Generation!=0&&!Frame.Automatic);
#endif
        if(Entity!=Frame.Switch||!(Frame.Automatic||Actions.Interact.Pressed)
            ||!State.World.TryGetComponent(Frame.Door,out SlidingDoor Door)||Door.Requested){return;}
        Door.Requested=true;
        if(State.World.TrySetComponent(Frame.Door,Door)&&!string.IsNullOrEmpty(Frame.SoundPath)){
            Audio.PlayLocal(new SoundAsset(Frame.SoundPath));
        }
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct AdvanceSlidingDoor:ISystem{
    public void Update(ref SlidingDoor Door,ref Collider Collider){
        if(!Door.Requested||Door.Finished){return;}
        var Duration=Math.Max(1,Door.DurationTicks);
        Door.ElapsedTicks++;
        if(!Door.Passable&&(long)Door.ElapsedTicks*100>=(long)Duration*Math.Clamp(Door.PassagePercent,0,100)){
            Collider.IsTrigger=true;
            Door.Passable=true;
        }
        Door.Finished=Door.ElapsedTicks>=Duration;
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(AdvanceSlidingDoor))]
internal struct MoveSlidingDoorPanel:ISystem{
    public void Update(ref SlidingDoorPanel Panel,ref Transform Pose,in Parent<SlidingDoor>Parent,ref State State){
        if(!State.World.TryGetComponent(Parent.Entity,out SlidingDoor Door)||!Door.Requested){return;}
        if(!Panel.Initialized){
            Panel.ClosedPosition=Pose.Position;
            Panel.Initialized=true;
        }
        var T=LogicalScalar.FromRatio(Door.ElapsedTicks,Math.Max(1,Door.DurationTicks));
        var Travel=Door.TravelMeters*T*T*(LogicalScalar.FromInt64(3)-LogicalScalar.FromInt64(2)*T);
        Logical128.Vector3 選んだ値;
        if(Door.Clip==DoorOpeningClip.SlideRight){
            選んだ値=Logical.Vector3.UnitR;
        }else{
            選んだ値=Logical.Vector3.UnitU;
        }
        Pose.Position=Panel.ClosedPosition+選んだ値*Travel;
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(AdvanceSlidingDoor))]
internal struct ReachDoorExit:ISystem{
    public void Update(Entity Entity,ref DoorExit Exit,in Collider Trigger,InteractionFrame Frame,ref State State){
        if(Exit.Reached||!DoorInteraction.TryDoor(State.World,Entity,Exit.TargetNodeId,out _,out var Door)||!Door.Passable){return;}
        Exit.Reached=DoorInteraction.Overlaps(State.World,Entity,Frame.Player,Trigger,out _);
    }
}
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(ActivateDoorSwitch))]
internal struct DescribeDoorSwitch:ISystem{
    public void Update(Entity Entity,ref ScreenText Text,in DoorExit Exit,in InteractionHud Hud,InteractionFrame Frame,ref State State){
#if CGE_PLATFORM_ANDROID
        const string Near="Tap Interact to use the switch";
#else
        const string Near="E / X: Use switch";
#endif
        if(!DoorInteraction.TryDoor(State.World,Entity,Exit.TargetNodeId,out var DoorEntity,out var Door)){
            Text.Visible=false;
            return;
        }
        Text.Visible=Exit.Reached||Door.Requested||Frame.Door==DoorEntity;
        if(Exit.Reached){
            Text.Text="Exit reached";
        }else if(Door.Passable){
            Text.Text="Door open: go to the exit";
        }else if(Door.Requested){
            Text.Text="Opening door...";
        }else{
            Text.Text=Near;
        }
    }
}
