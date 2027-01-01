namespace AIGameEngine.Authoring.Dcc;

/// <summary>近づくと開く扉の C#。ゲームの Source に書き出し、どのダンジョンの扉も一緒に使う。</summary>
internal static class DccDungeonDoorSource{
    internal const string RelativePath="Source/Dcc/DungeonDoor.cs";
    internal const string ComponentType="DccTools.DungeonDoor";
    internal const string Code="""
        using System.Collections.Generic;
        using AIGameEngine.Contracts;
        using AIGameEngine.Entities;
        using AIGameEngine.Runtime.Character;
        using AIGameEngine.Runtime.Physics;
        using AIGameEngine.Runtime.Windows;
        namespace DccTools;
        /// <summary>キャラクターが近づくと、向こう側へ開く扉。離れると閉まる。</summary>
        public struct DungeonDoor(){
            /// <summary>蝶番から見た、扉の板の真ん中（m）。</summary>
            public Logical.Vector3 Middle;
            /// <summary>板の真ん中から、この距離に入ると開く（m）。</summary>
            public LogicalScalar Reach=LogicalScalar.FromInt64(2);
            /// <summary>開ききるまでの秒。</summary>
            public LogicalScalar Seconds=LogicalScalar.FromRatio(1,2);
        }
        public struct DungeonDoorState:IRuntimeComponent<DungeonDoor>{
            public bool Started;
            /// <summary>閉じているときの、蝶番の場所と向き。</summary>
            public Logical.Vector3 Hinge;
            public Logical.Vector3 Right;
            public Logical.Vector3 Forward;
            public LogicalQuaternion Closed;
            /// <summary>0 が閉じた状態、1 が開ききった状態。</summary>
            public LogicalScalar Opened;
            public LogicalScalar Side;
        }
        [SystemPhase(SystemPhase.FixedSimulation)]
        internal struct DungeonDoorMotion:ISystem{
            private List<Logical.Vector3> Visitors;
            private ulong Tick;
            public void Update(Entity Entity,in CharacterMotionState Character,ref State State){
                this.Visitors??=[];
                if(this.Tick!=State.FixedTick){
                    this.Tick=State.FixedTick;
                    this.Visitors.Clear();
                }
                if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var World)==FixedTransformResolveStatus.Success){
                    this.Visitors.Add(World.Logical.Translation);
                }
            }
            public void Update(Entity Entity,in DungeonDoor Door,ref DungeonDoorState Memory,IPhysicsHost Host,ref State State){
                if(State.ExecutionMode!=EngineExecutionMode.Runtime){return;}
                if(!Memory.Started){
                    // 剛体が物理に登録されるまで待つ。
                    if(!Host.Physics.Active.World.TryGetBodyState(Entity,out var Body)
                        ||!Body.Rotation.TryRotate(Logical.Vector3.UnitR,out var Right)||!Body.Rotation.TryRotate(Logical.Vector3.UnitF,out var Forward)){return;}
                    Memory=new(){Started=true,Hinge=Body.Position,Right=Right,Forward=Forward,Closed=Body.Rotation};
                }
                var Near=false;
                foreach(var Visitor in this.Visitors??[]){
                    var Offset=Visitor-Memory.Hinge;
                    var R=Logical.Vector3.Dot(Offset,Memory.Right)-Door.Middle.R;
                    var F=Logical.Vector3.Dot(Offset,Memory.Forward)-Door.Middle.F;
                    if(R*R+F*F>Door.Reach*Door.Reach||Offset.U<-Door.Reach||Offset.U>Door.Reach*LogicalScalar.FromInt64(2)){continue;}
                    Near=true;
                    // 開く向きは、閉じているときに来た側で決める。
                    if(Memory.Opened==LogicalScalar.Zero){
                        Memory.Side=LogicalScalar.One;
                        if(R*Door.Middle.F-F*Door.Middle.R>LogicalScalar.Zero){Memory.Side=-LogicalScalar.One;}
                    }
                    break;
                }
                var Before=Memory.Opened;
                var Step=LogicalScalar.One/(Door.Seconds*LogicalScalar.FromInt64(State.FixedTickRate));
                if(Near){
                    Memory.Opened=Before+Step;
                    if(Memory.Opened>LogicalScalar.One){Memory.Opened=LogicalScalar.One;}
                }else{
                    Memory.Opened=Before-Step;
                    if(Memory.Opened<LogicalScalar.Zero){Memory.Opened=LogicalScalar.Zero;}
                }
                if(Memory.Opened==Before){return;}
                // 1/4 回転まで開く。
                if(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,Memory.Side*Memory.Opened*LogicalScalar.FromRatio(355,226),out var Turn)
                    &&LogicalQuaternion.TryMultiply(Memory.Closed,Turn,out var Rotation)){
                    Host.Physics.Active.Commands.SetKinematicTarget(State.FixedTick,1,(uint)Entity.Index,Entity,Memory.Hinge,Rotation);
                }
            }
        }

        """;
}
