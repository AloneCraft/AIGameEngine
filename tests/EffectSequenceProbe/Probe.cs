using System.Numerics;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Behaviour;
using CSharpGameEngine.Runtime.Windows;
namespace EffectSequenceProbe;
/// <summary>効果を置く場所。</summary>
public struct ProbeOrigin { }
public struct ProbeRuntime:IRuntimeComponent<ProbeOrigin> {
    public bool Done;
}
/// <summary>シーケンサーが動かす物から出る火花。</summary>
[Effect(Capacity=2048)]
public struct Sparks() {
    public float Rate=500f;
    public uint Seed=7u;
    public struct Spark {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
    }
    [EffectBirth(PerSecond=nameof(Rate))]
    public static void Spray(ref Spark Spark,in EffectFrame Frame,ref EffectRandom Random){
        Spark.Position=Frame.Origin;
        Spark.Velocity=new(Random.Signed(),Random.Range(3f,5f),Random.Signed());
        Spark.Life=Random.Range(0.4f,0.9f);
    }
    public static void Fall(ref Spark Spark,in EffectFrame Frame){
        Motion.Fall(ref Spark.Velocity,9.8f,Frame.Step);
        Motion.Move(ref Spark.Position,Spark.Velocity,Frame.Step);
    }
    [EffectDraw]
    public static EffectSprite Draw(in Spark Spark)=>new(Spark.Position,0.05f,new Vector3(400f,8000f,400f));
}
/// <summary>
/// 環境変数 <c>EFFECT_SEQUENCE</c> で、時間割の流し方を選ぶ。数は時刻（1/60 秒）で、書いた順に行く。先頭の <c>+</c> は、そこまで流すこと、<c>=</c> は、そこへ飛ぶこと。
/// どれも、最後の時刻で止まる。書かなかったときは、1 度先まで流し、戻して、途中まで流し直す。
/// </summary>
internal static class ProbeMode {
    internal static readonly string[]Steps=(Environment.GetEnvironmentVariable("EFFECT_SEQUENCE")??"+90 =45 +60").Split(' ',StringSplitOptions.RemoveEmptyEntries);
    internal static LogicalScalar TimeOf(string Step)=>LogicalScalar.FromInt64(int.Parse(Step.AsSpan(1),System.Globalization.CultureInfo.InvariantCulture))/LogicalScalar.FromInt64(60);
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsBefore(typeof(SequenceStep))]
internal struct ProbeDirector:ISystem {
    /// <summary>飛んだ後に、絵が追いつくまで待つ刻み。</summary>
    private const int Rest=10;
    public void Update(ref Sequence Sequence,ref Director Runtime){
        Sequence.Playing=false;
        if(Runtime.Wait>0){
            Runtime.Wait--;
            return;
        }
        if(Runtime.Step>=ProbeMode.Steps.Length){ return; }
        var Step=ProbeMode.Steps[Runtime.Step];
        var Goal=ProbeMode.TimeOf(Step);
        if(Step[0]=='='){
            Sequence.Time=Goal;
            Runtime.Step++;
            Runtime.Wait=Rest;
            return;
        }
        // 60 分の 1 秒は割り切れないので、少し手前から着いたとみなす。
        if(Sequence.Time+LogicalScalar.FromSingle(0.001f)>=Goal){
            Runtime.Step++;
            Runtime.Wait=Rest;
            return;
        }
        Sequence.Playing=true;
    }
}
/// <summary>時間割を流す役の、今の番。</summary>
public struct Director {
    internal int Step;
    internal int Wait;
}
internal struct ProbeSetup:ISystem {
    private const string Timeline="Assets/Timeline.json";
    public void Spawn(ref Sequence Sequence,ref SequenceRuntime Runtime,ref Director Director){ }
    public void Spawn(ref Transform Transform,ref SequenceTarget Target,ref Smoke Smoke,ref EffectClock Clock){ }
    public void Spawn(ref Transform Transform,ref SequenceTarget Target,ref Sparks Sparks,ref EffectClock Clock){ }
    public void Spawn(ref Transform Transform,ref SmokeSource Source){ }
    public void Update(in Transform Transform,in ProbeOrigin Origin,ref ProbeRuntime Runtime,ref State State){
        if(Runtime.Done){ return; }
        Runtime.Done=true;
        if(ProbeMode.Steps.Length==0){ return; }
        var File=ContentRoot.Resolve(Timeline);
        if(!System.IO.File.Exists(File)){
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            using var From=typeof(ProbeSetup).Assembly.GetManifestResourceStream("Timeline.json")!;
            using var To=System.IO.File.Create(File);
            From.CopyTo(To);
        }
        static LogicalScalar Of(float Value)=>LogicalScalar.FromSingle(Value);
        static Transform At(in Transform From,float R,float U,float F){
            var Result=From;
            Result.Position+=new Logical.Vector3(Of(R),Of(U),Of(F));
            return Result;
        }
        var World=State.World;
        World.CreateDeferred(At(in Transform,-1f,1.5f,0.5f),new SequenceTarget{ Name="炎" },new Smoke{ Size=new(2f,3f,2f),Resolution=32,FireBrightness=3000f,Embers=120f,EmberBrightness=1000f,Seed=5u },new EffectClock());
        World.CreateDeferred(At(in Transform,-1f,0.4f,0.5f),new SmokeSource{ Smoke=4f,Heat=6f });
        World.CreateDeferred(At(in Transform,0f,0f,0f),new SequenceTarget{ Name="火花" },new Sparks(),new EffectClock());
        World.CreateDeferred(new Sequence{ Asset=Timeline,Playing=false },new SequenceRuntime(),new Director());
    }
}
