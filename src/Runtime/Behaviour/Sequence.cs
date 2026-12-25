using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Lighting;
using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Runtime.Behaviour;
/// <summary>
/// 決めた時刻に、決めた物を動かす（シーケンサー）。場面の演出、昇降機、機械の繰り返しの動きに使う。
/// 時間割は JSON のファイル（<c>Assets/…</c>）に書き、動かす物は <see cref="SequenceTarget"/> の名前で選ぶ。固定ティックで進むので、いつ流しても同じ結果になる。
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
[SceneComponentOrder(SceneComponentCategory.Gameplay,41)]
public struct Sequence() {
    public string Asset="";
    public bool Playing=true;
    public bool Loop=false;
    /// <summary>今の時刻（秒）。書き換えると、その時刻へ飛ぶ。</summary>
    public LogicalScalar Time=LogicalScalar.Zero;
    /// <summary>1 が元の速さ。負なら逆に流す。</summary>
    public LogicalScalar Speed=LogicalScalar.One;
}
/// <summary><see cref="Sequence"/> の時間割から選べるようにする名前。同じ名前の物は、いっしょに動く。</summary>
[SceneComponentOrder(SceneComponentCategory.Gameplay,42)]
public struct SequenceTarget() {
    public string Name="";
}
public struct SequenceRuntime:IRuntimeComponent<Sequence> {
    internal SequenceAsset?Asset;
    internal string?Loaded;
    internal LogicalScalar Shown;
    internal bool Started;
    /// <summary>このティックで通り過ぎた event の名前。無ければ <see langword="null"/>。</summary>
    public string[]?Events;
    /// <summary>このティックで端まで進んで止まったか。</summary>
    public bool Finished;
    public string?Error;
}
/// <summary>このティックに、時間割が決めた値。</summary>
[Authoring.EngineService]
public sealed class SequenceStage {
    private readonly Dictionary<(string,SequenceProperty),SequenceValue>Values=[];
    private ulong Tick=ulong.MaxValue;
    internal void Begin(ulong Now){
        if(this.Tick==Now){ return; }
        this.Tick=Now;
        this.Values.Clear();
    }
    internal void Set(string Node,SequenceProperty Property,SequenceValue Value)=>this.Values[(Node,Property)]=Value;
    internal bool TryGet(ulong Now,string?Node,SequenceProperty Property,out SequenceValue Value){
        Value=default;
        return this.Tick==Now&&this.Values.TryGetValue((Node??string.Empty,Property),out Value);
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct SequenceStep:ISystem {
    public void Update(ref Sequence Sequence,ref SequenceRuntime Runtime,SequenceStage Stage,in State State){
        Runtime.Events=null;
        Runtime.Finished=false;
        if(!string.Equals(Runtime.Loaded,Sequence.Asset,StringComparison.Ordinal)){
            Runtime.Loaded=Sequence.Asset;
            Runtime.Asset=null;
            Runtime.Error=null;
            Runtime.Started=false;
            try{ Runtime.Asset=SequenceAsset.Parse(File.ReadAllText(ContentRoot.Resolve(Sequence.Asset))); }
            catch(Exception Failure) when(Failure is InvalidDataException or IOException or ArgumentException or UnauthorizedAccessException){
                Runtime.Error=Failure.Message;
                Console.Error.WriteLine($"CGE-SEQUENCE {Sequence.Asset}: {Failure.Message}");
            }
        }
        if(Runtime.Asset is not { } Asset){ return; }
        // 止まっている間は、物をほかの System に任せる。時刻を書き換えられたときだけ、その時刻の形を出す。
        if(!Sequence.Playing&&Runtime.Started&&Runtime.Shown==Sequence.Time){ return; }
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
                    if(To<LogicalScalar.Zero||To>Asset.Length){ To=LogicalScalar.Zero; }
                    Asset.Collect(Forward?LogicalScalar.Zero:Asset.Length,To,Forward,Events);
                }else{
                    To=Forward?Asset.Length:LogicalScalar.Zero;
                    Sequence.Playing=false;
                    Runtime.Finished=true;
                }
            }else{
                Asset.Collect(From,To,First,Events);
            }
            Sequence.Time=To;
        }
        Runtime.Started=true;
        Runtime.Shown=Sequence.Time;
        if(Events is { Count:>0 }){ Runtime.Events=[.. Events]; }
        Stage.Begin(State.FixedTick);
        Asset.Evaluate(Sequence.Time,Stage.Set);
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SequenceStep))]
[RunsAfter(typeof(RootMotionStep))]
[RunsAfter(typeof(MotionMatchingStep))]
internal struct SequenceApply:ISystem {
    private static readonly LogicalScalar Turn=LogicalScalar.FromSingle(MathF.Tau);
    public void Update(ref Transform Transform,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(Stage.TryGet(State.FixedTick,Target.Name,SequenceProperty.Position,out var Position)){ Transform.Position=Position.Number; }
        if(Stage.TryGet(State.FixedTick,Target.Name,SequenceProperty.Scale,out var Scale)){ Transform.Scale=Scale.Number; }
        if(Stage.TryGet(State.FixedTick,Target.Name,SequenceProperty.Rotation,out var Rotation)&&LogicalQuaternion.TryFromEulerRuf(Rotation.Number*Turn,out var Turned)){ Transform.Rotation=Turned; }
    }
    public void Update(ref MeshVisibility Visibility,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(Stage.TryGet(State.FixedTick,Target.Name,SequenceProperty.Visible,out var Value)){ Visibility.VisibleToCamera=Visibility.CastsShadow=!Value.Number.R.IsZero; }
    }
    public void Update(ref PrimitiveMaterial Material,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(Stage.TryGet(State.FixedTick,Target.Name,SequenceProperty.Color,out var Color)&&Color.Number.TryToSingle(out System.Numerics.Vector3 Base)){ (Material.ColorR,Material.ColorG,Material.ColorB)=(Base.X,Base.Y,Base.Z); }
        if(Stage.TryGet(State.FixedTick,Target.Name,SequenceProperty.Emissive,out var Glow)&&Glow.Number.TryToSingle(out System.Numerics.Vector3 Light)){ (Material.EmissiveR,Material.EmissiveG,Material.EmissiveB)=(Light.X,Light.Y,Light.Z); }
    }
    public void Update(ref PointLight Light,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(TryNumber(Stage,in State,in Target,SequenceProperty.Light,out var Value)){ Light.Flux=new(MathF.Max(0f,Value)); }
        if(Stage.TryGet(State.FixedTick,Target.Name,SequenceProperty.Color,out var Color)&&Color.Number.TryToSingle(out System.Numerics.Vector3 Base)){ Light.Color=new(Base.X,Base.Y,Base.Z); }
    }
    public void Update(ref SpotLight Light,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(TryNumber(Stage,in State,in Target,SequenceProperty.Light,out var Value)){ Light.Flux=new(MathF.Max(0f,Value)); }
        if(Stage.TryGet(State.FixedTick,Target.Name,SequenceProperty.Color,out var Color)&&Color.Number.TryToSingle(out System.Numerics.Vector3 Base)){ Light.Color=new(Base.X,Base.Y,Base.Z); }
    }
    public void Update(ref Camera Camera,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(TryNumber(Stage,in State,in Target,SequenceProperty.Fov,out var Value)&&Value is >0f and <0.5f){ Camera.FovYRadians=Value*MathF.Tau; }
        if(Stage.TryGet(State.FixedTick,string.Empty,SequenceProperty.Camera,out var Chosen)){ Camera.Active=string.Equals(Chosen.Text,Target.Name,StringComparison.Ordinal); }
    }
    public void Update(ref AnimationPlayer Player,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(Stage.TryGet(State.FixedTick,Target.Name,SequenceProperty.Clip,out var Clip)&&!string.Equals(Player.Clip,Clip.Text,StringComparison.Ordinal)){ Player.Clip=Clip.Text!;Player.Time=0f; }
    }
    public void Update(ref MorphWeight Morph,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(TryNumber(Stage,in State,in Target,SequenceProperty.Morph,out var Value)){ Morph.Weight=Value; }
    }
    public void Update(ref Effects.EffectClock Clock,in SequenceTarget Target,SequenceStage Stage,in State State){
        if(Stage.TryGet(State.FixedTick,Target.Name,SequenceProperty.Effect,out var Value)){ Clock.Time=Value.Number.R; }
    }
    private static bool TryNumber(SequenceStage Stage,in State State,in SequenceTarget Target,SequenceProperty Property,out float Value){
        Value=0f;
        return Stage.TryGet(State.FixedTick,Target.Name,Property,out var Found)&&Found.Number.R.TryToSingle(out Value);
    }
}
