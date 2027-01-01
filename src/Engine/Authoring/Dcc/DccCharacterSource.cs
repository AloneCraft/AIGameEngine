namespace AIGameEngine.Authoring.Dcc;

/// <summary>キャラクターの動きと表情を、ゲームから 1 行で切り替えるための C#。どの作品でも同じ中身。</summary>
public static class DccCharacterSource{
    public const string SourcePath="Source/Characters/GameCharacters.cs";

    public static string SourceCode()=>"""
        using AIGameEngine.Authoring;
        using AIGameEngine.Entities;
        using AIGameEngine.Runtime.Animation;
        using AIGameEngine.Runtime.Windows;
        namespace GameCharacters;

        public enum CharacterAction{Idle,Walk,Run,Attack}
        /// <summary>足音の種類。</summary>
        public enum CharacterGround{Stone,Metal,Grass}
        public enum CharacterFace{Joy,Anger,Sad,Surprise,Blink,MouthOpen}

        /// <summary>
        /// キャラクターの動き。動いた速さに合わせて、待機・歩き・走りを自動で選ぶ。攻撃は、ゲームの System から次の 1 行で始める。
        /// <code>public void Update(ref CharacterActions Actions){ Actions.Action=CharacterAction.Attack; }</code>
        /// 攻撃が当たる瞬間には、<c>AnimationNotified</c> の <c>AttackHit</c> が届く。
        /// </summary>
        public struct CharacterActions(){
            public CharacterAction Action=CharacterAction.Idle;
            /// <summary>動いた速さから、待機・歩き・走りを選ぶ。false なら、Action に入れた動きを続ける。</summary>
            public bool FollowMovement=true;
            /// <summary>4 つの動きが入ったファイル。</summary>
            public string Motions="";
            /// <summary>足もとの種類。床が変わったら、ゲームから変える。</summary>
            public CharacterGround Ground=CharacterGround.Stone;
            public float FootstepVolume=0.6f;
            /// <summary>足が滑らない、歩きと走りの速さ（m/s）。</summary>
            public float WalkSpeed=1.8f;
            public float RunSpeed=4.2f;
            /// <summary>動きを切り替える時間（秒）。</summary>
            public float IdleToWalk=0.18f;
            public float IdleToRun=0.18f;
            public float IdleToAttack=0.18f;
            public float WalkToIdle=0.18f;
            public float WalkToRun=0.18f;
            public float WalkToAttack=0.18f;
            public float RunToIdle=0.18f;
            public float RunToWalk=0.18f;
            public float RunToAttack=0.18f;
            public float AttackToIdle=0.18f;
            public float AttackToWalk=0.18f;
            public float AttackToRun=0.18f;

            internal readonly float BlendOf(CharacterAction From,CharacterAction To)=>(From,To) switch{
                (CharacterAction.Idle,CharacterAction.Walk)=>this.IdleToWalk,
                (CharacterAction.Idle,CharacterAction.Run)=>this.IdleToRun,
                (CharacterAction.Idle,CharacterAction.Attack)=>this.IdleToAttack,
                (CharacterAction.Walk,CharacterAction.Idle)=>this.WalkToIdle,
                (CharacterAction.Walk,CharacterAction.Run)=>this.WalkToRun,
                (CharacterAction.Walk,CharacterAction.Attack)=>this.WalkToAttack,
                (CharacterAction.Run,CharacterAction.Idle)=>this.RunToIdle,
                (CharacterAction.Run,CharacterAction.Walk)=>this.RunToWalk,
                (CharacterAction.Run,CharacterAction.Attack)=>this.RunToAttack,
                (CharacterAction.Attack,CharacterAction.Walk)=>this.AttackToWalk,
                (CharacterAction.Attack,CharacterAction.Run)=>this.AttackToRun,
                _=>this.AttackToIdle
            };
        }
        public struct CharacterActionsRuntime:IRuntimeComponent<CharacterActions>{
            internal CharacterAction Shown;
            internal string?Motions;
            internal Logical.Vector3 Last;
            internal bool Placed;
            internal float Speed;
        }

        [SystemPhase(SystemPhase.Presentation)]
        [RunsBefore(typeof(AnimationPlayerUpdate))]
        internal struct CharacterActionChoose:ISystem{
            public void Update(Entity Entity,ref CharacterActions Actions,ref CharacterActionsRuntime Now,ref AnimationPlayer Player,in AnimationPlayerRuntime Playing,ref State State){
                Measure(Entity,ref Now,ref State,Actions.RunSpeed*2f);
                if(Actions.Action==CharacterAction.Attack&&Now.Shown==CharacterAction.Attack&&Playing.Finished){Actions.Action=CharacterAction.Idle;}
                if(Actions.FollowMovement&&Actions.Action!=CharacterAction.Attack){
                    // 境目で行ったり来たりしないよう、今の動きを少し続きやすくする。
                    var Running=(Actions.WalkSpeed+Actions.RunSpeed)*(Now.Shown==CharacterAction.Run?0.45f:0.55f);
                    var Walking=Actions.WalkSpeed*(Now.Shown==CharacterAction.Idle?0.15f:0.08f);
                    Actions.Action=Now.Speed>Running?CharacterAction.Run:Now.Speed>Walking?CharacterAction.Walk:CharacterAction.Idle;
                }
                if(Now.Motions!=Actions.Motions||Now.Shown!=Actions.Action){
                    Player.BlendSeconds=Actions.BlendOf(Now.Shown,Actions.Action);
                    Player.Clip=Actions.Motions+":"+Actions.Action;
                    Player.Loop=Actions.Action!=CharacterAction.Attack;
                    Now.Motions=Actions.Motions;
                    Now.Shown=Actions.Action;
                }
                Player.Speed=1f;
                if(!Actions.FollowMovement){return;}
                if(Now.Shown==CharacterAction.Walk){Player.Speed=Math.Clamp(Now.Speed/Math.Max(0.1f,Actions.WalkSpeed),0.5f,1.8f);}
                if(Now.Shown==CharacterAction.Run){Player.Speed=Math.Clamp(Now.Speed/Math.Max(0.1f,Actions.RunSpeed),0.6f,1.8f);}
            }

            /// <summary>前のフレームからの水平の動きを、速さにならす。</summary>
            private static void Measure(Entity Entity,ref CharacterActionsRuntime Now,ref State State,float Fastest){
                var Delta=State.FrameDeltaSeconds;
                if(!(Delta>0f)||WorldTransform.TryResolveWorld(Entity,State.World,out var World)!=FixedTransformResolveStatus.Success){return;}
                var Here=new Logical.Vector3(World.M41,World.M42,World.M43);
                if(Now.Placed&&(Here-Now.Last).TryToSingle(out var Step)){
                    Step.Y=0f;
                    Now.Speed+=(Math.Min(Step.Length()/Delta,Fastest)-Now.Speed)*Math.Clamp(Delta*12f,0f,1f);
                }
                Now.Last=Here;
                Now.Placed=true;
            }
        }

        /// <summary>足が地面に付いたときに、足音を鳴らす。</summary>
        [SystemPhase(SystemPhase.PostPhysics)]
        internal struct CharacterFootstepSound:ISystem{
            public void Update(in AnimationNotified Event,Audio Audio,ref State State){
                if(Event.Name!="Footstep"||!State.World.TryGetComponent(Event.Source,out CharacterActions Actions)){return;}
                var Sound=Actions.Ground switch{
                    CharacterGround.Metal=>"Assets/Audio/Footsteps/Metal.wav",
                    CharacterGround.Grass=>"Assets/Audio/Footsteps/Grass.wav",
                    _=>"Assets/Audio/Footsteps/Stone.wav"
                };
                Audio.Play(new SoundAsset(Sound),Event.Source,Math.Clamp(Actions.FootstepVolume,0f,1f));
            }
        }

        /// <summary>
        /// キャラクターの表情。0 で普通の顔、1 でいっぱい。ゲームの System から、次の 1 行で変える。
        /// <code>public void Update(ref CharacterExpression Face){ Face.Joy=1f; }</code>
        /// </summary>
        public struct CharacterExpression(){
            public float Joy=0f;
            public float Anger=0f;
            public float Sad=0f;
            public float Surprise=0f;
            public float Blink=0f;
            public float MouthOpen=0f;
            /// <summary>ときどき、まばたきする。</summary>
            public bool AutoBlink=true;
            /// <summary>表情が移る時間（秒）。</summary>
            public float FadeSeconds=0.12f;
        }
        public struct CharacterExpressionRuntime:IRuntimeComponent<CharacterExpression>{
            internal CharacterExpression Wanted;
            internal float Clock;
            internal float Closed;
        }
        /// <summary><see cref="CharacterExpression"/> の子に、<see cref="MorphWeight"/> と一緒に付ける。</summary>
        public struct ExpressionMorph(){
            public CharacterFace Face=CharacterFace.Joy;
        }

        /// <summary>この順に動く。まばたきの時刻を進めてから、差分の強さを変える。</summary>
        [SystemPhase(SystemPhase.Presentation)]
        [RunsBefore(typeof(MorphCollect))]
        internal struct CharacterExpressionApply:ISystem{
            private const float Every=3.6f;
            public void Update(Entity Entity,in CharacterExpression Face,ref CharacterExpressionRuntime Now,ref State State){
                Now.Wanted=Face;
                Now.Clock+=State.FrameDeltaSeconds;
                // 大勢いても、いっせいに目を閉じない。
                var Share=(Now.Clock+Entity.Index*0.83f)%Every;
                Now.Closed=Face.AutoBlink?Math.Max(0f,1f-Math.Abs(Share-Every+0.1f)/0.08f):0f;
            }
            public void Update(ref MorphWeight Morph,in ExpressionMorph Mark,in Parent<CharacterExpressionRuntime> Owner,ref State State){
                var Face=Owner.Value.Wanted;
                if(Mark.Face==CharacterFace.Blink){
                    Morph.Weight=Math.Max(Face.Blink,Owner.Value.Closed);
                    return;
                }
                var Target=Mark.Face switch{
                    CharacterFace.Joy=>Face.Joy,
                    CharacterFace.Anger=>Face.Anger,
                    CharacterFace.Sad=>Face.Sad,
                    CharacterFace.Surprise=>Face.Surprise,
                    _=>Face.MouthOpen
                };
                var Step=Math.Clamp(State.FrameDeltaSeconds/Math.Max(0.01f,Face.FadeSeconds),0f,1f);
                Morph.Weight+=Math.Clamp(Target-Morph.Weight,-Step,Step);
            }
        }
        """+"\n";
}
