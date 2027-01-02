using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Animation;
using AIGameEngine.Runtime.Lighting;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Runtime.Behaviour;
/// <summary>
/// 決めた時刻に、決めた物を動かす（シーケンサー）。場面の演出、昇降機、機械の繰り返しの動きに使う。
/// 時間割は JSON のファイル（<c>Assets/…</c>）に書き、動かす物は <see cref="SequenceTarget"/> の名前で選ぶ。固定ティックで進むので、いつ流しても同じ結果になる。
/// 同じ時間割を何か所にも置いて、それぞれ別の物を動かすときは、子に <see cref="SequenceRole"/> を付けて相手を決める。
/// <code>
/// {"length":8,"tracks":[
///   {"node":"台","property":"position","keys":[{"t":0,"v":[0,0,0]},{"t":3,"v":[0,2,0],"ease":"smooth"}]},
///   {"node":"台","property":"rotation","keys":[{"t":0,"v":[0,0,0]},{"t":8,"v":[0,1,0]}]},
///   {"property":"camera","keys":[{"t":0,"text":"引き"},{"t":4,"text":"寄り"}]},
///   {"property":"event","keys":[{"t":3,"text":"着いた"}]}]}
/// </code>
/// <c>property</c> は position（親から見た m）、rotation（R・U・F の軸の回転数）、scale、color、emissive、light（明るさ。lm）、fov（回転数）、morph、visible、clip、camera、event、effect（視覚効果の時刻。秒。<see cref="Effects.EffectClock"/> に書く）。
/// <c>ease</c> は、その点へ向かう間の進み方：linear（既定）、smooth（なめらかに発進して止まる）、in、out、step（着くまで変わらない）。
/// </summary>
/// <name ja="シーケンス" en="Sequence" es="Secuencia" zh="序列" ko="시퀀스"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,41)]
public struct Sequence(){
    /// <name ja="時間割" en="Timeline asset" es="Asset de línea de tiempo" zh="时间轴资产" ko="타임라인 애셋"/>
    public string Asset="";
    /// <name ja="再生中" en="Playing" es="Reproduciendo" zh="播放中" ko="재생 중"/>
    public bool Playing=true;
    /// <name ja="ループ" en="Loop" es="Bucle" zh="循环" ko="루프"/>
    public bool Loop=false;
    /// <summary>今の時刻（秒）。書き換えると、その時刻へ飛ぶ。</summary>
    /// <name ja="再生時刻" en="Time" es="Tiempo" zh="时间" ko="시간"/>
    /// <summary xml:lang="en">Current time (seconds). Writing it jumps to that time.</summary>
    /// <summary xml:lang="es">Tiempo actual (segundos). Al cambiarlo salta a ese instante.</summary>
    /// <summary xml:lang="zh">当前时刻（秒）。改写后跳到该时刻。</summary>
    /// <summary xml:lang="ko">현재 시각(초). 바꾸면 그 시각으로 건너뜁니다.</summary>
    public LogicalScalar Time=LogicalScalar.Zero;
    /// <summary>1 が元の速さ。負なら逆に流す。</summary>
    /// <name ja="再生速度" en="Play rate" es="Velocidad de reproducción" zh="播放速率" ko="재생 속도"/>
    /// <summary xml:lang="en">1 is the original speed. Negative plays backwards.</summary>
    /// <summary xml:lang="es">1 es la velocidad original. Un valor negativo va hacia atrás.</summary>
    /// <summary xml:lang="zh">1 为原速。负数则倒放。</summary>
    /// <summary xml:lang="ko">1이 원래 속도. 음수면 거꾸로 재생합니다.</summary>
    public LogicalScalar Speed=LogicalScalar.One;
}
/// <summary><see cref="Sequence"/> の時間割から選べるようにする名前。<see cref="SequenceRole"/> で相手を決めていない役では、同じ名前の物がいっしょに動く。</summary>
/// <name ja="シーケンスの対象" en="Sequence target" es="Objetivo de secuencia" zh="序列目标" ko="시퀀스 대상"/>
[SceneComponentOrder(SceneComponentCategory.Gameplay,42)]
public struct SequenceTarget(){
    /// <name ja="名前" en="Name" es="Nombre" zh="名称" ko="이름"/>
    public string Name="";
}
public struct SequenceRuntime:IRuntimeComponent<Sequence>{
    internal SequenceAsset?Asset;
    internal string?Loaded;
    internal LogicalScalar Shown;
    internal bool Started;
    /// <summary>前のティックの終わりに、流れていたか。</summary>
    internal bool Running;
    /// <summary>このティックで、初めから流し始めたか。</summary>
    internal bool Began;
    /// <summary>このティックで、物に値を出すか。</summary>
    internal bool Shows;
    /// <summary>このティックで通り過ぎた event の名前。無ければ <see langword="null"/>。</summary>
    public string[]?Events;
    /// <summary>このティックで端まで進んで止まったか。</summary>
    public bool Finished;
    public string?Error;
}
[SystemPhase(SystemPhase.FixedSimulation)]
public struct SequenceStep:ISystem{
    public void Update(ref Sequence Sequence,ref SequenceRuntime Runtime,in State State){
        Runtime.Events=null;
        Runtime.Finished=false;
        Runtime.Shows=false;
        var Ran=Runtime.Running;
        Runtime.Running=Sequence.Playing;
        if(!string.Equals(Runtime.Loaded,Sequence.Asset,StringComparison.Ordinal)){
            Runtime.Loaded=Sequence.Asset;
            Runtime.Asset=null;
            Runtime.Error=null;
            Runtime.Started=false;
            Ran=false;
            try{Runtime.Asset=SequenceAsset.Parse(File.ReadAllText(ContentRoot.Resolve(Sequence.Asset)));}
            catch(Exception Failure) when(Failure is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException){
                Runtime.Error=Failure.Message;
                Console.Error.WriteLine($"CGE-SEQUENCE {Sequence.Asset}: {Failure.Message}");
            }
        }
        if(Runtime.Asset is not {} Asset){return;}
        // 止まっている間は、物をほかの System に任せる。時刻を書き換えられたときだけ、その時刻の形を出す。
        if(!Sequence.Playing&&Runtime.Started&&Runtime.Shown==Sequence.Time){return;}
        Runtime.Began=Sequence.Playing&&!Ran&&Sequence.Time.IsZero;
        List<string>?Events=null;
        if(Sequence.Playing){
            var From=Sequence.Time;
            var To=From+Sequence.Speed/LogicalScalar.FromInt64(State.FixedTickRate);
            var First=!Runtime.Started||Runtime.Shown!=From;
            Events=[];
            if(To>=Asset.Length||To<LogicalScalar.Zero){
                var Forward=To>=Asset.Length;
                Asset.Collect(From,Forward?Asset.Length:LogicalScalar.Zero,First,Events);
                if(Sequence.Loop){
                    To=Forward?To-Asset.Length:To+Asset.Length;
                    // 1 ティックで 1 周より多く進むほど速いときは、端に合わせる。
                    if(To<LogicalScalar.Zero||To>Asset.Length){To=LogicalScalar.Zero;}
                    Asset.Collect(Forward?LogicalScalar.Zero:Asset.Length,To,Forward,Events);
                }else{
                    To=Forward?Asset.Length:LogicalScalar.Zero;
                    Sequence.Playing=Runtime.Running=false;
                    Runtime.Finished=true;
                }
            }else{
                Asset.Collect(From,To,First,Events);
            }
            Sequence.Time=To;
        }
        Runtime.Started=true;
        Runtime.Shown=Sequence.Time;
        if(Events is {Count:>0}){Runtime.Events=[.. Events];}
        Runtime.Shows=true;
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SequenceShow))]
[RunsAfter(typeof(RootMotionStep))]
[RunsAfter(typeof(MotionMatchingStep))]
public struct SequenceApply:ISystem{
    public void Update(Entity Entity,ref Transform Transform,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(Stage.TryGet(State.FixedTick,Entity,Target.Name,SequenceProperty.Position,out var Position)){Transform.Position=Position.Number;}
        if(Stage.TryGet(State.FixedTick,Entity,Target.Name,SequenceProperty.Scale,out var Scale)){Transform.Scale=Scale.Number;}
        if(Stage.TryGetTurn(State.FixedTick,Entity,Target.Name,out var Turn)){Transform.Rotation=Turn;}
    }
    public void Update(Entity Entity,ref MeshVisibility Visibility,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(Stage.TryGet(State.FixedTick,Entity,Target.Name,SequenceProperty.Visible,out var Value)){Visibility.VisibleToCamera=Visibility.CastsShadow=!Value.Number.R.IsZero;}
    }
    public void Update(Entity Entity,ref PrimitiveMaterial Material,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(Stage.TryGet(State.FixedTick,Entity,Target.Name,SequenceProperty.Color,out var Color)&&Color.Number.TryToSingle(out System.Numerics.Vector3 Base)){(Material.ColorR,Material.ColorG,Material.ColorB)=(Base.X,Base.Y,Base.Z);}
        if(Stage.TryGet(State.FixedTick,Entity,Target.Name,SequenceProperty.Emissive,out var Glow)&&Glow.Number.TryToSingle(out System.Numerics.Vector3 Light)){(Material.EmissiveR,Material.EmissiveG,Material.EmissiveB)=(Light.X,Light.Y,Light.Z);}
    }
    public void Update(Entity Entity,ref PointLight Light,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(TryNumber(Stage,in State,Entity,in Target,SequenceProperty.Light,out var Value)){Light.Flux=new(MathF.Max(0f,Value));}
        if(Stage.TryGet(State.FixedTick,Entity,Target.Name,SequenceProperty.Color,out var Color)&&Color.Number.TryToSingle(out System.Numerics.Vector3 Base)){Light.Color=new(Base.X,Base.Y,Base.Z);}
    }
    public void Update(Entity Entity,ref SpotLight Light,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(TryNumber(Stage,in State,Entity,in Target,SequenceProperty.Light,out var Value)){Light.Flux=new(MathF.Max(0f,Value));}
        if(Stage.TryGet(State.FixedTick,Entity,Target.Name,SequenceProperty.Color,out var Color)&&Color.Number.TryToSingle(out System.Numerics.Vector3 Base)){Light.Color=new(Base.X,Base.Y,Base.Z);}
    }
    public void Update(Entity Entity,ref Camera Camera,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(TryNumber(Stage,in State,Entity,in Target,SequenceProperty.Fov,out var Value)&&Value is >0f and <0.5f){Camera.FovYRadians=Value*MathF.Tau;}
        if(Stage.TryGetCamera(State.FixedTick,Entity,Target.Name,out var Chosen)){Camera.Active=Chosen;}
    }
    public void Update(Entity Entity,ref AnimationPlayer Player,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(Stage.TryGet(State.FixedTick,Entity,Target.Name,SequenceProperty.Clip,out var Clip)&&!string.Equals(Player.Clip,Clip.Text,StringComparison.Ordinal)){Player.Clip=Clip.Text!;Player.Time=0f;}
    }
    public void Update(Entity Entity,ref MorphWeight Morph,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(TryNumber(Stage,in State,Entity,in Target,SequenceProperty.Morph,out var Value)){Morph.Weight=Value;}
    }
    public void Update(Entity Entity,ref Effects.EffectClock Clock,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(Stage.TryGet(State.FixedTick,Entity,Target.Name,SequenceProperty.Effect,out var Value)){Clock.Time=Value.Number.R;}
    }
    private static bool TryNumber(SequenceStage Stage,in State State,Entity Entity,in SequenceTarget Target,SequenceProperty Property,out float Value){
        Value=0f;
        return Stage.TryGet(State.FixedTick,Entity,Target.Name,Property,out var Found)&&Found.Number.R.TryToSingle(out Value);
    }
}
