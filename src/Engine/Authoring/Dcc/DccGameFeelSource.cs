using System.Globalization;
using System.Text;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 手触りのレシピから、ゲームが使う C# を書き出す。動きの式は <see cref="DccGameFeelSimulator"/> と同じにする。
/// 仕組みは <see cref="SharedFile"/> に 1 つだけ置き、設定ごとのファイルには値だけを書く。
/// </summary>
public static class DccGameFeelSource{
    public const string SharedFile="Source/Feel/GameFeel.cs";

    public static string FileName(string Stem)=>$"Source/Feel/{Stem}Feel.cs";
    /// <summary>設定の値を持つ型。</summary>
    public static string TypeName(string Name){
        var Stem=DccVfxSource.TypeStem(Name);
        return Stem.EndsWith("Feel",StringComparison.Ordinal)?Stem:Stem+"Feel";
    }
    /// <summary>ゲームのコードから呼ぶ 1 行。</summary>
    public static string CallLine(string Name)=>$"Feel.Send({TypeName(Name)}.Hit);";

    public static string Write(DccGameFeelRecipe Recipe,string SoundPath){
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentException.ThrowIfNullOrWhiteSpace(SoundPath);
        var Limits=DccGameFeelSimulator.Limited(Recipe);
        var Text=new StringBuilder(SettingCode);
        Text.Replace("$T$",TypeName(Recipe.Name)).Replace("$Sound$",SoundPath);
        Text.Replace("$Stop$",Number(Limits.StopSeconds)).Replace("$SlowScale$",Number(Limits.SlowScale)).Replace("$Slow$",Number(Limits.SlowSeconds));
        Text.Replace("$Shake$",Number(Recipe.ShakeAmplitudeMeters)).Replace("$Hertz$",Number(Recipe.ShakeFrequencyHz)).Replace("$ShakeSeconds$",Number(Limits.ShakeSeconds));
        Text.Replace("$Flash$",Number(Math.Clamp(Recipe.HitFlashIntensity,0f,1f))).Replace("$Lag$",Number(Limits.LagSeconds)).Replace("$Seed$",Number(Recipe.Seed));
        return Text.ToString().ReplaceLineEndings("\n");
    }
    private static string Number(float Value)=>Value.ToString("0.####",CultureInfo.InvariantCulture)+"f";

    private const string SettingCode="""
        using AIGameEngine.Entities;

        /// <summary>手触りの設定。System の引数に <c>in EventWriter&lt;FeelHit&gt; Feel</c> を足し、<c>Feel.Send($T$.Hit);</c> と書く。</summary>
        public static class $T${
            public static readonly FeelHit Hit=new(){
                StopSeconds=$Stop$,
                SlowScale=$SlowScale$,
                SlowSeconds=$Slow$,
                ShakeMetres=$Shake$,
                ShakeHertz=$Hertz$,
                ShakeSeconds=$ShakeSeconds$,
                ShakeStart=$Seed$,
                Flash=$Flash$,
                CameraLagSeconds=$Lag$,
                Sound="$Sound$"
            };
        }
        /// <summary>シーンの物に付けると、コードを書かずに手触りを試せる。</summary>
        public struct $T$Player(){
            /// <summary>ゲームが始まってから、最初に出すまでの秒。</summary>
            public float FirstSeconds=1f;
            /// <summary>繰り返す間隔（秒）。0 なら 1 度だけ出す。</summary>
            public float RepeatSeconds=0f;
        }
        public struct $T$PlayerState:IRuntimeComponent<$T$Player>{
            public float Waited;
            public bool Started;
        }
        [SystemPhase(SystemPhase.FixedSimulation)]
        public struct $T$Repeat:ISystem{
            public void Update(in $T$Player Player,ref $T$PlayerState Runtime,in EventWriter<FeelHit> Feel,in State State){
                if(State.ExecutionMode!=EngineExecutionMode.Runtime||Runtime.Started&&Player.RepeatSeconds<=0f){return;}
                Runtime.Waited+=State.FixedDeltaSeconds;
                var Until=Player.FirstSeconds;
                if(Runtime.Started){Until=Player.RepeatSeconds;}
                if(Runtime.Waited<Until){return;}
                Runtime.Waited=0f;
                Runtime.Started=true;
                Feel.Send($T$.Hit);
            }
        }

        """;

    public const string SharedCode="""
        using System.Numerics;
        using AIGameEngine.Authoring;
        using AIGameEngine.Entities;
        using AIGameEngine.Numerics;
        using AIGameEngine.Runtime.Character;
        using AIGameEngine.Runtime.Windows;

        /// <summary>
        /// 送ると、その時から、止め・ゆっくり・揺れ・光り・カメラの遅れ・音が 1 度だけ出る。続けて送ると、後の物に替わる。
        /// 設定は同じフォルダーの「…Feel.cs」にある。
        /// </summary>
        public struct FeelHit():IEvent{
            /// <summary>ゲームの時間を止める秒。</summary>
            public float StopSeconds=0f;
            /// <summary>止めた後の、時間の進む速さ。1 で普通。</summary>
            public float SlowScale=1f;
            public float SlowSeconds=0f;
            /// <summary>画面の揺れの大きさ（m）、速さ（Hz）、長さ（秒）、始まりの位相。</summary>
            public float ShakeMetres=0f;
            public float ShakeHertz=0f;
            public float ShakeSeconds=0f;
            public float ShakeStart=0f;
            /// <summary>画面を白く光らせる強さ（0〜1）。</summary>
            public float Flash=0f;
            /// <summary>カメラ（OrbitCamera）が、追う相手から遅れる秒。終わりへ向けて 0 に戻る。</summary>
            public float CameraLagSeconds=0f;
            public string? Sound=null;
        }

        /// <summary>今出ている手触り。ゲームから今の様子を読むときは、System の引数に <c>GameFeel Feel</c> と書く。</summary>
        [EngineService]
        public sealed class GameFeel{
            private const float FlashSeconds=10f/60f;
            private FeelHit Hit;
            private float Elapsed=float.PositiveInfinity;
            /// <summary>ゆっくりの間に、次の刻みまでためた分。</summary>
            internal float Waiting;
            /// <summary>時間を止めているのが、この仕組みか。</summary>
            internal bool Holds;
            internal readonly Dictionary<Entity,LogicalScalar> Lags=[];
            internal readonly Dictionary<Entity,Logical.Vector3> Places=[];

            private float EndSeconds=>MathF.Max(MathF.Max(this.Hit.StopSeconds+this.Hit.SlowSeconds,this.Hit.ShakeSeconds),FlashSeconds);
            public bool IsPlaying=>this.Elapsed<=this.EndSeconds;
            /// <summary>今の時間の速さ。0 は止まっている。</summary>
            public float TimeScale{
                get{
                    // 送られたコマは、もう動いた後。次のコマから数えて、決めたコマ数だけ止める。
                    if(this.Elapsed<=this.Hit.StopSeconds+0.002f&&this.Hit.StopSeconds>0f){return 0f;}
                    if(this.Elapsed<=this.Hit.StopSeconds+this.Hit.SlowSeconds+0.002f&&this.Hit.SlowSeconds>0f){return this.Hit.SlowScale;}
                    return 1f;
                }
            }
            /// <summary>カメラから見た、右と上への揺れ（m）。</summary>
            public Vector2 Shake{
                get{
                    if(this.Elapsed>=this.Hit.ShakeSeconds){return default;}
                    var Left=1f-this.Elapsed/this.Hit.ShakeSeconds;
                    var Size=Left*Left*this.Hit.ShakeMetres;
                    var Turn=this.Elapsed*this.Hit.ShakeHertz*MathF.Tau;
                    return new(MathF.Sin(Turn+this.Hit.ShakeStart)*Size,MathF.Cos(Turn*1.37f+this.Hit.ShakeStart)*Size*0.75f);
                }
            }
            /// <summary>画面を白く光らせる濃さ（0〜1）。</summary>
            public float Flash=>this.Hit.Flash*MathF.Max(0f,1f-MathF.Min(this.Elapsed,FlashSeconds)/FlashSeconds);
            /// <summary>カメラの、今の遅れ（秒）。</summary>
            public float CameraLag=>this.Hit.CameraLagSeconds*MathF.Max(0f,1f-MathF.Min(this.Elapsed,this.EndSeconds)/this.EndSeconds);

            internal void Start(in FeelHit Next){
                this.Hit=Next;
                this.Elapsed=0f;
                this.Waiting=0f;
            }
            internal void Advance(float Seconds)=>this.Elapsed+=Seconds;
        }

        /// <summary>止めと、ゆっくり。時計を止め、ゆっくりの間は、たまった分だけ 1 刻みずつ進める。</summary>
        [SystemPhase(SystemPhase.FrameInput)]
        public struct FeelTime:IWorldSystem{
            public void Update(GameFeel Feel,ref State State){
                if(State.ExecutionMode!=EngineExecutionMode.Runtime){return;}
                // ほかの仕組み（一時停止の画面など）が止めている間は、触らずに待つ。
                if(!Feel.Holds&&(!Feel.IsPlaying||State.PlaybackState!=SimulationPlaybackState.Running)){return;}
                var Seconds=Math.Clamp(State.FrameDeltaSeconds,0f,0.1f);
                Feel.Advance(Seconds);
                var Scale=Feel.TimeScale;
                if(Scale>=1f){
                    if(Feel.Holds){State.ResumeSimulation();}
                    Feel.Holds=false;
                    return;
                }
                Feel.Holds=true;
                State.PauseSimulation();
                State.FrameDeltaSeconds*=Scale;
                Feel.Waiting+=Seconds*Scale*State.FixedTickRate;
                for(;Feel.Waiting>=1f;Feel.Waiting-=1f){State.StepSimulation();}
            }
        }
        [SystemPhase(SystemPhase.Presentation)]
        [RunsBefore(typeof(OrbitCameraUpdate))]
        public struct FeelStart:ISystem{
            public void Update(in FeelHit Hit,GameFeel Feel,Audio Audio){
                Feel.Start(in Hit);
                if(!string.IsNullOrEmpty(Hit.Sound)){Audio.PlayLocal(new SoundAsset(Hit.Sound));}
            }
            /// <summary>このコマの間だけ、追うカメラを遅らせる。<see cref="FeelShake"/> が元に戻す。</summary>
            public void Update(Entity Entity,ref OrbitCamera Arm,GameFeel Feel){
                var Lag=Feel.CameraLag;
                if(!(Lag>0.001f)){return;}
                Feel.Lags[Entity]=Arm.Lag;
                if(Arm.Lag.TryToSingle(out var Own)&&Own>0f){Lag+=1f/Own;}
                Arm.Lag=LogicalScalar.FromSingle(1f/Lag);
            }
        }
        /// <summary>画面の揺れ。自分でカメラを動かす System には <c>[RunsBefore(typeof(FeelShake))]</c> を付ける。</summary>
        [SystemPhase(SystemPhase.Presentation)]
        [RunsAfter(typeof(OrbitCameraUpdate))]
        [RunsBefore(typeof(CameraOriginSync))]
        public struct FeelShake:ISystem{
            public void Update(Entity Entity,ref OrbitCamera Arm,GameFeel Feel){
                if(Feel.Lags.Remove(Entity,out var Own)){Arm.Lag=Own;}
            }
            public void Update(Entity Entity,ref Transform Transform,in Camera Camera,GameFeel Feel,in State State){
                var Shake=Feel.Shake;
                if(!Camera.Active||Shake==default||State.ExecutionMode!=EngineExecutionMode.Runtime){return;}
                if(!Transform.Rotation.TryRotate(new Logical.Vector3(LogicalScalar.FromSingle(Shake.X),LogicalScalar.FromSingle(Shake.Y),0),out var Away)){return;}
                Feel.Places[Entity]=Transform.Position;
                Transform.Position+=Away;
            }
        }
        [SystemPhase(SystemPhase.Presentation)]
        [RunsAfter(typeof(FeelStart))]
        [RunsBefore(typeof(ScreenUiSubmit))]
        public struct FeelFlash:IWorldSystem{
            public void Update(GameFeel Feel,EngineHost Host){
                var Alpha=Feel.Flash;
                if(!(Alpha>0f)){return;}
                // どの形の画面でも隅まで届くように、真ん中から大きく広げる。
                Host.Ui.Add(new ScreenImage{Anchor=ScreenAnchor.Center,Pivot=ScreenAnchor.Center,Width=8000f,Height=8000f,ColorR=1f,ColorG=1f,ColorB=1f,ColorA=Alpha,Layer=9000});
            }
        }
        /// <summary>絵に写した後で、カメラを元の場所へ戻す。</summary>
        [SystemPhase(SystemPhase.Presentation)]
        [RunsAfter(typeof(CameraOriginSync))]
        public struct FeelShakeEnd:ISystem{
            public void Update(Entity Entity,ref Transform Transform,in Camera Camera,GameFeel Feel){
                if(Feel.Places.Remove(Entity,out var Place)){Transform.Position=Place;}
            }
        }

        """;
}
