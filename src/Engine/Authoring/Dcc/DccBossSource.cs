using System.Globalization;
using System.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// ボスの技から、ゲームが使う C# を書き出す。動きは <see cref="SharedFile"/> に 1 つだけ置き、ボスごとのファイルには技の値だけを書く。
/// 当たる所の式は <see cref="DccBossPatternEngine"/> と同じにする。
/// </summary>
public static class DccBossSource{
    public const string SharedFile="Source/Dcc/BossFight.cs";

    public static string FileName(string Stem)=>$"Source/Bosses/{Stem}Boss.cs";

    public static string Write(DccBossPatternRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        if(string.IsNullOrWhiteSpace(Recipe.Name)){throw new InvalidOperationException(T("ボスの名前を入れてください。","Enter the boss name.","Escribe el nombre del jefe.","请输入首领名称。","보스 이름을 입력하세요."));}
        if(Recipe.Phases.Count==0){throw new InvalidOperationException(T("体力の段階を 1 つ以上作ってください。","Create at least one health phase.","Crea al menos una fase de vida.","请至少创建一个生命阶段。","체력 단계를 1개 이상 만드세요."));}
        var Code=new StringBuilder("namespace DccTools;\n");
        Code.Append("internal static class ").Append(DccQuestSource.RegisterType(Recipe.Name,"Boss")).Append("{\n");
        Code.Append("    [System.Runtime.CompilerServices.ModuleInitializer]\n    internal static void Register()=>BossPatterns.Add(new(");
        Code.AppendJoin(',',[DccQuestSource.Literal(Recipe.Name),Number(Recipe.MaxHealth),Number(Recipe.SightMeters),Number(Recipe.WalkMetersPerSecond)]).Append(",[\n");
        foreach(var Phase in Recipe.Phases){
            Code.Append("        new(").AppendJoin(',',[DccQuestSource.Literal(Phase.Name),Number(Phase.HpThresholdRatio),Number(DccBossPatternEngine.SpeedOf(Phase))]).Append(",[\n");
            foreach(var Action in Phase.Actions){
                Code.Append("            new(").AppendJoin(',',[
                    DccQuestSource.Literal(Action.Name),"BossAttackKind."+Action.Kind,Number(Action.TelegraphSeconds),Number(Action.ActiveSeconds),Number(Action.RecoverySeconds),
                    Action.ProjectileCount.ToString(CultureInfo.InvariantCulture),Number(Action.ProjectileSpeed),Number(Action.RangeMeters),Number(Action.Damage),
                    Number(Action.ArcDegrees),Number(Action.NearMeters),Number(Action.FarMeters)
                ]).Append("),\n");
            }
            Code.Append("        ]),\n");
        }
        return Code.Append("    ]));\n}\n").ToString();
    }

    private static string Number(float Value){
        if(!float.IsFinite(Value)){throw new InvalidOperationException(T("数として使えない値があります。","There is a value that cannot be used as a number.","Hay un valor que no se puede usar como número.","存在不能作为数值使用的值。","수로 사용할 수 없는 값이 있습니다."));}
        return Value.ToString("0.####",CultureInfo.InvariantCulture)+"f";
    }

    public const string SharedCode="""
        using System;
        using System.Collections.Generic;
        using System.Numerics;
        using AIGameEngine.Authoring;
        using AIGameEngine.Contracts;
        using AIGameEngine.Entities;
        using AIGameEngine.Numerics;
        using AIGameEngine.Runtime.Character;
        using AIGameEngine.Runtime.Physics;
        using AIGameEngine.Runtime.Windows;
        namespace DccTools;

        public enum BossAttackKind{MeleeArc,RadialBarrage,SpiralBarrage,LaserSweep,JumpSlam}
        /// <summary>ボスの技。長さは m、時間は秒、角度は度。</summary>
        public sealed record BossAttack(string Name,BossAttackKind Kind,float Telegraph,float Active,float Recovery,int Shots,float ShotSpeed,float Range,float Damage,float Arc,float Near,float Far){
            public const float ShotRadius=0.25f;
            public const float BeamHalfWidth=0.25f;
            private const float SpiralStep=0.48f;
            public bool HasShots=>this.Kind is BossAttackKind.RadialBarrage or BossAttackKind.SpiralBarrage or BossAttackKind.JumpSlam&&this.Shots>0&&this.ShotSpeed>0f;
            /// <summary>弾が飛ぶ距離。</summary>
            public float ShotReach=>this.Kind==BossAttackKind.JumpSlam?this.Range*2f:this.Range;
            /// <summary>この距離までなら出す。跳んで落ちる技のほかは、届く距離まで。</summary>
            public float Farthest=>this.Kind==BossAttackKind.JumpSlam?this.Far:Math.Min(this.Far,this.Range);
            /// <summary>当たる時間の長さ。最後の弾が消えるまで。</summary>
            public float HitSeconds{
                get{
                    if(!this.HasShots){return this.Active;}
                    var Flight=this.ShotReach/this.ShotSpeed;
                    return this.Kind==BossAttackKind.SpiralBarrage?this.Active*(this.Shots-1)/this.Shots+Flight:Math.Max(this.Active,Flight);
                }
            }
            /// <summary>弾の場所。出る所から見て、X が右、Y が正面。飛んでいなければ false。</summary>
            public bool TryShot(int Index,float Seconds,out Vector2 Place){
                var Angle=MathF.Tau*Index/this.Shots;
                var Flown=Seconds;
                if(this.Kind==BossAttackKind.SpiralBarrage){
                    Angle=Index*SpiralStep;
                    Flown-=this.Active*Index/this.Shots;
                }
                var Distance=Flown*this.ShotSpeed;
                Place=new Vector2(MathF.Sin(Angle),MathF.Cos(Angle))*Distance;
                return Flown>=0f&&Distance<=this.ShotReach;
            }
            /// <summary>レーザーの今の向き（ラジアン、右回り）。</summary>
            public float BeamAngle(float Seconds)=>(Math.Clamp(Seconds/Math.Max(this.Active,0.001f),0f,1f)-0.5f)*this.Arc*MathF.PI/180f;
            /// <summary>その場所の人に、剣、レーザー、落下が当たるか。</summary>
            /// <param name="Aim">技の始めに相手がいた所。</param>
            public bool Touches(float Seconds,Vector2 Place,Vector2 Aim,float Radius){
                if(Seconds<0f||Seconds>this.Active){return false;}
                switch(this.Kind){
                    case BossAttackKind.MeleeArc:
                        return Place.Length()<=this.Range+Radius&&MathF.Abs(MathF.Atan2(Place.X,Place.Y))<=this.Arc*MathF.PI/360f;
                    case BossAttackKind.JumpSlam:
                        return Vector2.Distance(Place,Aim)<=this.Range+Radius;
                    case BossAttackKind.LaserSweep:
                        var (Sin,Cos)=MathF.SinCos(this.BeamAngle(Seconds));
                        var Along=Place.X*Sin+Place.Y*Cos;
                        return Along>=0f&&Along<=this.Range+Radius&&MathF.Abs(Place.X*Cos-Place.Y*Sin)<=BeamHalfWidth+Radius;
                    default:
                        return false;
                }
            }
        }
        /// <param name="Below">残りの体力の割合がこれ以下になると、この段階に入る。</param>
        /// <param name="Speed">予備動作と隙の速さ。</param>
        public sealed record BossPhase(string Name,float Below,float Speed,BossAttack[] Attacks);
        public sealed record BossPattern(string Name,float Health,float Sight,float WalkSpeed,BossPhase[] Phases);
        /// <summary>Source/Bosses のボス。</summary>
        public static class BossPatterns{
            private static readonly Dictionary<string,BossPattern> Patterns=new(StringComparer.Ordinal);
            public static void Add(BossPattern Pattern)=>Patterns[Pattern.Name]=Pattern;
            public static BossPattern? Find(string? Name)=>Patterns.GetValueOrDefault(Name??"");
        }

        // ---- ゲームから送る合図 ----
        /// <summary>ボスの体力を減らす。<see cref="Boss"/> が空なら、<see cref="Pattern"/> の名前のボスに届く。両方が空なら、全部のボスに届く。</summary>
        public struct BossDamage:IEvent{
            public Entity? Boss;
            public string? Pattern;
            public float Amount;
        }
        // ---- ボスから届く合図 ----
        /// <summary>技の予備動作が始まった。</summary>
        public struct BossAttackStarted:IEvent{
            public Entity Boss;
            public BossAttack Attack;
        }
        /// <summary>技の当たる時間が始まった。</summary>
        public struct BossAttackReleased:IEvent{
            public Entity Boss;
            public BossAttack Attack;
        }
        /// <summary>技がキャラクターに当たった。1 つの技は、同じ人に 1 回だけ当たる。</summary>
        public struct BossHit:IEvent{
            public Entity Boss;
            public Entity Target;
            public BossAttack Attack;
            public float Damage;
            public Logical.Vector3 Place;
        }
        /// <summary>技の後の隙が終わった。</summary>
        public struct BossAttackEnded:IEvent{
            public Entity Boss;
            public BossAttack Attack;
        }
        public struct BossPhaseChanged:IEvent{
            public Entity Boss;
            public BossPhase Phase;
        }
        public struct BossDefeated:IEvent{
            public Entity Boss;
            public BossPattern Pattern;
        }

        /// <summary>ボス。近くのキャラクターへ歩き、技を順に出す。CharacterMotion と MoveIntent のある物に付ける。</summary>
        public struct Boss(){
            /// <summary>技の名前。Source/Bosses のどれか。</summary>
            public string Pattern="";
            /// <summary>危ない所の印と弾を、簡単な形で出す。自分の見た目を作ったら切る。</summary>
            public bool ShowMarks=true;
        }
        public enum BossStage{Waiting,Telegraph,Active,Recovery,Defeated}
        public struct BossState:IRuntimeComponent<Boss>{
            public bool Begun;
            public float Health;
            public int Phase;
            public int Attack;
            public int NextAttack;
            public BossStage Stage;
            /// <summary>今の <see cref="Stage"/> に入ってからの秒。</summary>
            public float Seconds;
            /// <summary>出した技の数。</summary>
            public int Count;
            /// <summary>技の始めの、ボスの場所と、相手の足元の場所。</summary>
            public Logical.Vector3 From;
            public Logical.Vector3 Aim;
            /// <summary>技の向き（ラジアン、正面 F から右 R へ）。</summary>
            public float Yaw;
            internal Entity Struck0;
            internal Entity Struck1;
            internal Entity Struck2;
            internal Entity Struck3;
            internal int StruckCount;
            /// <summary>この技が、もう当たった相手か。まだなら覚える。1 つの技が当たるのは 4 人まで。</summary>
            internal bool Strike(Entity Target){
                for(var Index=0;Index<this.StruckCount;Index++){
                    if((Index switch{0=>this.Struck0,1=>this.Struck1,2=>this.Struck2,_=>this.Struck3})==Target){return false;}
                }
                switch(this.StruckCount){
                    case 0:this.Struck0=Target;break;
                    case 1:this.Struck1=Target;break;
                    case 2:this.Struck2=Target;break;
                    case 3:this.Struck3=Target;break;
                    default:return false;
                }
                this.StruckCount++;
                return true;
            }
            /// <summary>出している技。出していなければ null。</summary>
            public readonly BossAttack? Current(in Boss Boss){
                if(this.Stage is BossStage.Waiting or BossStage.Defeated||BossPatterns.Find(Boss.Pattern) is not {} Pattern){return null;}
                if(this.Phase>=Pattern.Phases.Length||this.Attack>=Pattern.Phases[this.Phase].Attacks.Length){return null;}
                return Pattern.Phases[this.Phase].Attacks[this.Attack];
            }
        }
        /// <summary>技の印や弾の 1 つ。技の段が変わると消える。</summary>
        public struct BossMark{
            public Entity Boss;
            public int Count;
            public BossStage Stage;
            public int Index;
        }

        /// <summary>届いたダメージを、次の刻みまでためる。</summary>
        [EngineService]
        public sealed class BossInbox{
            internal readonly List<BossDamage> Damages=[];
        }
        // 合図を送るコードがゲームにまだないときの警告を出さない。
        #pragma warning disable SYSGEN042
        [SystemPhase(SystemPhase.Presentation)]
        public struct BossReceive:ISystem{
            public void Update(in BossDamage Damage,BossInbox Inbox)=>Inbox.Damages.Add(Damage);
        }
        #pragma warning restore SYSGEN042
        [SystemPhase(SystemPhase.FixedSimulation)]
        public struct BossStep:ISystem{
            private readonly record struct Person(Entity Entity,Logical.Vector3 Foot,float Height,float Radius);
            private const float JumpHeight=3f;
            /// <summary>これより高さの違う相手は、別の階にいるとみなして狙わない。</summary>
            private const float SameFloor=3f;
            private List<Person> People;
            private ulong Tick;
            public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material,ref BossMark Mark){}
            public void Update(Entity Entity,in CharacterMotion Motion,in CharacterMotionState Character,ref State State){
                this.People??=[];
                if(this.Tick!=State.FixedTick){
                    this.Tick=State.FixedTick;
                    this.People.Clear();
                }
                if(State.World.TryGetComponent(Entity,out Boss _)||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out var World)!=FixedTransformResolveStatus.Success){return;}
                this.People.Add(new(Entity,World.Logical.Translation-Logical.Vector3.UnitU*Motion.CapsuleHalfHeight,Float(Motion.CapsuleHalfHeight)*2f,Float(Motion.CapsuleRadius)));
            }
            public void Update(Entity Entity,in Boss Boss,ref BossState Memory,ref Transform Transform,ref CharacterMotion Motion,ref MoveIntent Walk,BossInbox Inbox,in EventWriter<BossAttackStarted> Started,in EventWriter<BossAttackReleased> Released,in EventWriter<BossHit> Hits,in EventWriter<BossAttackEnded> Ended,in EventWriter<BossPhaseChanged> Phases,in EventWriter<BossDefeated> Defeats,ref State State){
                if(State.ExecutionMode!=EngineExecutionMode.Runtime||BossPatterns.Find(Boss.Pattern) is not {} Pattern||Pattern.Phases.Length==0){return;}
                if(!Memory.Begun){
                    Memory=new(){Begun=true,Health=Pattern.Health};
                    Motion.WalkSpeed=LogicalScalar.FromSingle(Pattern.WalkSpeed);
                    Motion.FaceMovement=false;
                }
                if(Memory.Stage==BossStage.Defeated){return;}
                foreach(var Damage in Inbox.Damages){
                    if(Damage.Boss is {} Only?Only==Entity:string.IsNullOrEmpty(Damage.Pattern)||Damage.Pattern==Pattern.Name){Memory.Health-=Damage.Amount;}
                }
                if(Memory.Health<=0f){
                    Memory.Health=0f;
                    Memory.Stage=BossStage.Defeated;
                    Walk.Stop();
                    Defeats.Send(new(){Boss=Entity,Pattern=Pattern});
                    return;
                }
                var Foot=Transform.Position-Logical.Vector3.UnitU*Motion.CapsuleHalfHeight;
                Memory.Seconds+=State.FixedDeltaSeconds;
                if(Memory.Current(Boss) is not {} Attack){
                    this.Wait(Entity,Boss,Pattern,Foot,ref Memory,ref Transform,ref Walk,Started,Phases,ref State);
                    return;
                }
                Walk.Stop();
                var Speed=Pattern.Phases[Memory.Phase].Speed;
                switch(Memory.Stage){
                    case BossStage.Telegraph:
                        var Whole=Attack.Telegraph/Speed;
                        if(Attack.Kind==BossAttackKind.JumpSlam){
                            // 予備動作の 4 割までは構え、残りで跳ぶ。
                            var Part=Math.Clamp((Memory.Seconds/Math.Max(Whole,0.001f)-0.4f)/0.6f,0f,1f);
                            if(Part>0f){
                                // 相手と重ならないよう、少し手前に降りる。衝撃の中心は、狙った所のまま。
                                var Ahead=new Vector2(MathF.Sin(Memory.Yaw),MathF.Cos(Memory.Yaw))*Math.Min(Flat(Memory.Aim-Memory.From).Length(),Float(Motion.CapsuleRadius)+0.5f);
                                var Landing=Memory.Aim-new Logical.Vector3(LogicalScalar.FromSingle(Ahead.X),LogicalScalar.Zero,LogicalScalar.FromSingle(Ahead.Y));
                                Transform.Position=Memory.From+(Landing+Logical.Vector3.UnitU*Motion.CapsuleHalfHeight-Memory.From)*LogicalScalar.FromSingle(Part)
                                    +Logical.Vector3.UnitU*LogicalScalar.FromSingle(JumpHeight*4f*Part*(1f-Part));
                            }
                        }
                        if(Memory.Seconds<Whole){return;}
                        Turn(Entity,BossStage.Active,Boss,Attack,ref Memory,ref State);
                        Released.Send(new(){Boss=Entity,Attack=Attack});
                        break;
                    case BossStage.Active:
                        this.Hit(Entity,Attack,ref Memory,Hits);
                        if(Memory.Seconds>=Attack.HitSeconds){Turn(Entity,BossStage.Recovery,Boss,Attack,ref Memory,ref State);}
                        break;
                    default:
                        if(Memory.Seconds<Attack.Recovery/Speed){return;}
                        Memory.Stage=BossStage.Waiting;
                        Memory.Seconds=0f;
                        Ended.Send(new(){Boss=Entity,Attack=Attack});
                        break;
                }
            }
            /// <summary>相手へ歩き、間合いに入ったら次の技を始める。体力の段階は、技と技の間で変える。</summary>
            private readonly void Wait(Entity Entity,in Boss Boss,BossPattern Pattern,Logical.Vector3 Foot,ref BossState Memory,ref Transform Transform,ref MoveIntent Walk,in EventWriter<BossAttackStarted> Started,in EventWriter<BossPhaseChanged> Phases,ref State State){
                var Phase=Memory.Phase;
                while(Phase+1<Pattern.Phases.Length&&Memory.Health<=Pattern.Health*Pattern.Phases[Phase+1].Below){Phase++;}
                if(Phase!=Memory.Phase){
                    Memory.Phase=Phase;
                    Memory.NextAttack=0;
                    Phases.Send(new(){Boss=Entity,Phase=Pattern.Phases[Phase]});
                }
                Person? Found=null;
                var Nearest=Pattern.Sight;
                foreach(var Person in this.People??[]){
                    var Distance=Flat(Person.Foot-Foot).Length();
                    if(Distance>Nearest||MathF.Abs(Float(Person.Foot.U-Foot.U))>SameFloor){continue;}
                    Nearest=Distance;
                    Found=Person;
                }
                if(Found is not {} Target){
                    Walk.Stop();
                    return;
                }
                var Way=Flat(Target.Foot-Foot);
                if(Way.LengthSquared()>0.0001f){Memory.Yaw=MathF.Atan2(Way.X,Way.Y);}
                Transform.Rotation=LogicalQuaternion.FromEulerRuf(Logical.Vector3.UnitU*LogicalScalar.FromSingle(Memory.Yaw));
                var Attacks=Pattern.Phases[Phase].Attacks;
                var TooFar=false;
                for(var Offset=0;Offset<Attacks.Length;Offset++){
                    var Index=(Memory.NextAttack+Offset)%Attacks.Length;
                    var Attack=Attacks[Index];
                    TooFar|=Nearest>Attack.Farthest;
                    if(Nearest<Attack.Near||Nearest>Attack.Farthest){continue;}
                    Walk.Stop();
                    Memory.Attack=Index;
                    Memory.NextAttack=(Index+1)%Attacks.Length;
                    Memory.Count++;
                    Memory.StruckCount=0;
                    Memory.From=Transform.Position;
                    Memory.Aim=Target.Foot;
                    Turn(Entity,BossStage.Telegraph,Boss,Attack,ref Memory,ref State);
                    Started.Send(new(){Boss=Entity,Attack=Attack});
                    return;
                }
                if(Pattern.WalkSpeed<=0f||Attacks.Length==0){
                    Walk.Stop();
                    return;
                }
                if(TooFar){
                    Walk.MoveTo(Target.Foot);
                    return;
                }
                // どの技も近すぎて出せないので、離れる。
                Walk.Stop();
                Walk.Direction=new(LogicalScalar.FromSingle(-MathF.Sin(Memory.Yaw)),LogicalScalar.Zero,LogicalScalar.FromSingle(-MathF.Cos(Memory.Yaw)));
            }
            private readonly void Hit(Entity Entity,BossAttack Attack,ref BossState Memory,in EventWriter<BossHit> Hits){
                var Origin=Memory.From;
                var Slam=Attack.Kind==BossAttackKind.JumpSlam;
                var Aim=Local(Memory.Aim-Origin,Memory.Yaw);
                foreach(var Person in this.People??[]){
                    var Place=Local(Person.Foot-Origin,Memory.Yaw);
                    // 弾とレーザーは、狙った相手の足元から 0.9m の高さを飛ぶ。落下の衝撃は、地面に立つ人だけに当たる。
                    var Above=0.9f-Float(Person.Foot.U-Memory.Aim.U);
                    var AtShot=Above>=-BossAttack.ShotRadius&&Above<=Person.Height+BossAttack.ShotRadius;
                    var Hit=Attack.Touches(Memory.Seconds,Place,Aim,Person.Radius)&&(Slam?Above is >0.3f and <1.9f:AtShot);
                    if(Attack.HasShots&&AtShot){
                        var Near=BossAttack.ShotRadius+Person.Radius;
                        for(var Index=0;Index<Attack.Shots&&!Hit;Index++){
                            Hit=Attack.TryShot(Index,Memory.Seconds,out var Shot)&&Vector2.DistanceSquared(Slam?Shot+Aim:Shot,Place)<=Near*Near;
                        }
                    }
                    if(Hit&&Memory.Strike(Person.Entity)){Hits.Send(new(){Boss=Entity,Target=Person.Entity,Attack=Attack,Damage=Attack.Damage,Place=Person.Foot+Logical.Vector3.UnitU*LogicalScalar.FromSingle(0.9f)});}
                }
            }
            private static void Turn(Entity Entity,BossStage Stage,in Boss Boss,BossAttack Attack,ref BossState Memory,ref State State){
                Memory.Stage=Stage;
                Memory.Seconds=0f;
                if(!Boss.ShowMarks||Stage==BossStage.Recovery){return;}
                for(var Index=0;BossMarkMove.Place(Attack,Memory,Index,out var Shape,out var Pose);Index++){
                    var Warning=Stage==BossStage.Telegraph;
                    State.World.CreateDeferred(Pose,new PrimitiveMesh{Type=Shape},new PrimitiveMaterial{ColorR=1f,ColorG=Warning?0.45f:0.08f,ColorB=0.03f,EmissiveR=4f,EmissiveG=Warning?1.6f:0.25f,EmissiveB=0.1f},new BossMark{Boss=Entity,Count=Memory.Count,Stage=Stage,Index=Index});
                }
            }
            internal static float Float(LogicalScalar Value){
                Value.TryToSingle(out var Result);
                return Result;
            }
            private static Vector2 Flat(Logical.Vector3 Offset)=>new(Float(Offset.R),Float(Offset.F));
            /// <summary>技の向きから見た場所。X が右、Y が正面。</summary>
            private static Vector2 Local(Logical.Vector3 Offset,float Yaw){
                var (Sin,Cos)=MathF.SinCos(Yaw);
                var Place=Flat(Offset);
                return new(Place.X*Cos-Place.Y*Sin,Place.X*Sin+Place.Y*Cos);
            }
        }
        [SystemPhase(SystemPhase.FixedSimulation)]
        [RunsAfter(typeof(BossStep))]
        public struct BossInboxClear:IWorldSystem{
            public void Update(BossInbox Inbox)=>Inbox.Damages.Clear();
        }
        /// <summary>印と弾を動かし、終わった技の分を消す。</summary>
        [SystemPhase(SystemPhase.FixedSimulation)]
        [RunsAfter(typeof(BossInboxClear))]
        public struct BossMarkMove:ISystem{
            public void Update(Entity Entity,in BossMark Mark,ref Transform Transform,ref State State){
                if(!State.World.IsAlive(Mark.Boss)||!State.World.TryGetComponent(Mark.Boss,out BossState Memory)||!State.World.TryGetComponent(Mark.Boss,out Boss Boss)
                    ||Memory.Count!=Mark.Count||Memory.Stage!=Mark.Stage||Memory.Current(Boss) is not {} Attack){
                    State.World.DestroyDeferred(Entity);
                    return;
                }
                if(Place(Attack,Memory,Mark.Index,out _,out var Pose)){Transform=Pose;}
            }
            /// <summary>印や弾の形と場所。その番号の物がなければ false。</summary>
            internal static bool Place(BossAttack Attack,in BossState Memory,int Index,out PrimitiveType Shape,out Transform Pose){
                Shape=PrimitiveType.Box;
                Pose=default;
                var Slam=Attack.Kind==BossAttackKind.JumpSlam;
                var Ground=new Logical.Vector3(Memory.From.R,Memory.Aim.U,Memory.From.F);
                if(Slam){Ground=Memory.Aim;}
                if(Slam&&Index==0){
                    Shape=PrimitiveType.Cylinder;
                    Pose=new(){Position=Ground+Up(0.03f),Scale=Size(Attack.Range*2f,0.01f,Attack.Range*2f)};
                    return true;
                }
                if(Slam){Index--;}
                if(Memory.Stage==BossStage.Active&&Attack.HasShots){
                    if(Index>=Attack.Shots){return false;}
                    Shape=PrimitiveType.Sphere;
                    var Flying=Attack.TryShot(Index,Memory.Seconds,out var Shot);
                    var Width=Flying?BossAttack.ShotRadius*2f:0.001f;
                    Pose=new(){Position=Ground+Along(Flying?Shot:default,Memory.Yaw)+Up(0.9f),Scale=Size(Width,Width,Width)};
                    return true;
                }
                // 予備動作では、通る所を地面の線で見せる。
                float Angle;
                var Length=Attack.Range;
                var Line=0.08f;
                var Height=0.03f;
                switch(Attack.Kind){
                    case BossAttackKind.MeleeArc:
                        if(Index>=9){return false;}
                        Angle=(Index/8f-0.5f)*Attack.Arc*MathF.PI/180f;
                        break;
                    case BossAttackKind.LaserSweep when Memory.Stage==BossStage.Active:
                        if(Index>=1){return false;}
                        Angle=Attack.BeamAngle(Memory.Seconds);
                        Line=BossAttack.BeamHalfWidth*2f;
                        Height=0.9f;
                        break;
                    case BossAttackKind.LaserSweep:
                        if(Index>=2){return false;}
                        Angle=(Index-0.5f)*Attack.Arc*MathF.PI/180f;
                        break;
                    default:
                        if(Index>=Attack.Shots||!Attack.HasShots){return false;}
                        Attack.TryShot(Index,Attack.Active+1f,out var Far);
                        Angle=MathF.Atan2(Far.X,Far.Y);
                        Length=Attack.ShotReach;
                        break;
                }
                var Middle=new Vector2(MathF.Sin(Angle),MathF.Cos(Angle))*(Length*0.5f);
                Pose=new(){
                    Position=Ground+Along(Middle,Memory.Yaw)+Up(Height),
                    Rotation=LogicalQuaternion.FromEulerRuf(Logical.Vector3.UnitU*LogicalScalar.FromSingle(Memory.Yaw+Angle)),
                    Scale=Size(Line,Height>0.5f?Line:0.02f,Length)
                };
                return true;
            }
            private static Logical.Vector3 Up(float Meters)=>Logical.Vector3.UnitU*LogicalScalar.FromSingle(Meters);
            private static Logical.Vector3 Size(float R,float U,float F)=>new(LogicalScalar.FromSingle(R),LogicalScalar.FromSingle(U),LogicalScalar.FromSingle(F));
            private static Logical.Vector3 Along(Vector2 Place,float Yaw){
                var (Sin,Cos)=MathF.SinCos(Yaw);
                return Size(Place.X*Cos+Place.Y*Sin,0f,Place.Y*Cos-Place.X*Sin);
            }
        }

        """;
}
