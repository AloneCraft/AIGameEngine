using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Kernels;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>寿命の間に変わる値。CPU の答え、GPU の答え、点を変えたときの動きを調べる。</summary>
public sealed class EffectCurvesSpec {
    public static TheoryData<KernelLanguage>Languages=>EffectScheduleSpec.Languages;
    private static EffectWork Only(List<EffectWork>Works)=>Assert.Single(Works,static Work=>Work.Program.Name.EndsWith(".Flare",StringComparison.Ordinal));

    [Fact]public void At(){
        {
            //数 1 つなら、寿命によらず同じ
            OverLife Value=0.25f;
            Assert.Equal(0.25f,Value.At(0f));
            Assert.Equal(0.25f,Value.At(0.6f,1f));
        }
        {
            //点の間は直線で結び、外では端の値になる
            var Value=new OverLife{ Keys="0.25 1, 0.75 3" };
            Assert.Equal(1f,Value.At(-1f));
            Assert.Equal(1f,Value.At(0.1f));
            Assert.Equal(2f,Value.At(0.5f),5);
            Assert.Equal(2.5f,Value.At(0.625f),5);
            Assert.Equal(3f,Value.At(9f));
        }
        {
            //粒ごとの乱数で、2 つの曲線の間のどこかになる
            var Value=new OverLife{ Keys="0 0, 1 2",High="0 10, 1 4" };
            Assert.Equal(1f,Value.At(0.5f,0f),5);
            Assert.Equal(7f,Value.At(0.5f,1f),5);
            Assert.Equal(2.5f,Value.At(0.5f,0.25f),5);
            Assert.Equal(3f,OverLife.Between(2f,6f).At(0.9f,0.25f),5);
        }
        {
            //同じ時刻に点を 2 つ書くと、段になる
            var Value=new OverLife{ Keys="0 1, 0.5 1, 0.5 5, 1 5" };
            Assert.Equal(1f,Value.At(0.484f));
            Assert.Equal(5f,Value.At(0.5f));
        }
        {
            //色は、数 3 つを一緒に変える
            var Value=new OverLife3{ Keys="0 1 0 8, 1 0 4 8" };
            Assert.Equal(new Vector3(0.75f,1f,8f),Value.At(0.25f));
            OverLife3 Constant=new Vector3(1f,2f,3f);
            Assert.Equal(new Vector3(1f,2f,3f),Constant.At(0.3f));
            Assert.Equal(new Vector3(2f,2f,2f),OverLife3.Between(Vector3.One,new(3f)).At(0f,0.5f));
        }
        {
            //書かなければ 0
            Assert.Equal(0f,default(OverLife).At(0.5f));
            Assert.Equal(Vector3.Zero,default(OverLife3).At(0.5f));
        }
    }

    [Theory]
    [InlineData("0 1, x 2","'x' is not a number")]
    [InlineData("0 1, 1","each key needs 2 numbers")]
    [InlineData("0 1 2 3","each key needs 2 numbers")]
    [InlineData("0.5 1, 0.2 3","cannot go back")]
    [InlineData("0 1, 2 3","must be 0 to 1")]
    [InlineData("0 1, 1 NaN","'NaN' is not a number")]
    public void At_ReportsMistakes(string Keys,string Reason){
        //読めない曲線は、どこが悪いかを伝える
        var Error=Assert.Throws<FormatException>(()=>new OverLife{ Keys=Keys }.At(0f));
        Assert.Contains(Reason,Error.Message);
        Assert.Contains(Keys,Error.Message);
    }

    private const string Curves="public OverLife Size;public OverLife3 Tint;\n";
    private const string Row="public struct Row{ public Vector3 Position;public float Age;public float Life; }\n";
    private const string Birth="[EffectBirth(PerSecond=nameof(Rate))]\npublic static void Born(ref Row Row)=>Row.Life=1f;\n";
    [Theory]
    [InlineData("粒が曲線を持つ",Curves+"public struct Row{ public float Age;public float Life;public OverLife Kept; }\n"+Birth,"KERNEL007:public struct Row{ public float Age;public float Life;public OverLife Kept; }")]
    [InlineData("曲線の文字を読む",Curves+Row+Birth+"public static void Move(ref Row Row,in Fx Fx){ if(Fx.Size.Keys==null){ Row.Age=1f; } }","KERNEL002:public static void Move(ref Row Row,in Fx Fx){ if(Fx.Size.Keys==null){ Row.Age=1f; } }")]
    [InlineData("段の中で曲線を作る",Curves+Row+Birth+"public static void Move(ref Row Row){ Row.Age=new OverLife().At(0.5f); }","KERNEL001:public static void Move(ref Row Row){ Row.Age=new OverLife().At(0.5f); }")]
    [InlineData("生まれる段のない効果で使う",Curves+Row+"public static void Move(ref Row Row,in Fx Fx)=>Row.Age=Fx.Size.At(0.5f);","KERNEL007:public static void Move(ref Row Row,in Fx Fx)=>Row.Age=Fx.Size.At(0.5f);")]
    public void Translate_ReportsMistakes(string Name,string Body,string Wanted){
        var Result=KernelTranslatorSpec.Translate(Body,256,"EffectCurves.cs");
        Assert.True(Result.Program==null,Name);
        Assert.Equal([Wanted],Result.Problems.Distinct());
    }

    private static readonly OverLife Wave=new(){ Keys="0 0, 0.1 4, 0.35 1, 0.6 3, 1 0",High="0 8, 1 2" };
    private static Flare Create()=>new(){
        Seed=21u,Size=new(){ Keys="0 0.01, 0.3 0.2, 1 0" },Color=new(){ Keys="0 1 0.5 0.1, 0.5 0.2 0.9 0.3, 1 0 0 0" },
        Heat=new(){ IsHot=true,Push=Wave,Scale=0.5f }
    };
    private static void AssertSame(CpuFlare Cpu,Particle[]Found,int Owner){
        var Wanted=Cpu.Alive.OrderBy(static Item=>Item.Serial).ToArray();
        var Mine=Found.Where(Item=>Item.Owner==Owner).ToArray();
        Assert.Equal(Wanted.Select(static Item=>Item.Serial),Mine.Select(static Item=>Item.Serial));
        for(var Index=0;Index<Wanted.Length;Index++){
            var Values=MemoryMarshal.Cast<Flare.Spark,float>(MemoryMarshal.CreateReadOnlySpan(ref Wanted[Index].Value,1));
            for(var Word=0;Word<Values.Length;Word++){ Assert.True(MathF.Abs(Values[Word]-Mine[Index].Float(Word))<=0.001f*MathF.Max(1f,MathF.Abs(Values[Word])),$"粒 {Wanted[Index].Serial} の語 {Word}: CPU は {Values[Word]}、GPU は {Mine[Index].Float(Word)}"); }
        }
    }

    [Theory,MemberData(nameof(Languages))]public void Advance(KernelLanguage Language){
        {
            //曲線の途中の値が、CPU と GPU で合う。動いている間に点の数と形を変えても、同じ計算のまま、すぐ新しい値になる
            var Stage=new Stage();
            var Flare=Create();
            var Entity=Stage.Add(new Transform(),Flare);
            var Cpu=new CpuFlare{ Seed=21u,Effect=Flare };
            using var Gpu=EffectGpu.Start(FlareEffect.Program,Language);
            for(var Tick=0;Tick<60;Tick++){
                if(Tick==30){
                    Flare.Heat=new(){ IsHot=false,Push=new(){ Keys="0 7, 0.05 1, 0.1 6, 0.15 2, 0.2 5, 0.3 5, 0.4 0, 0.9 9, 1 3" },Scale=1f };
                    Flare.Color=new Vector3(0.25f,0.5f,0.75f);
                    Assert.True(Stage.World.TrySetComponent(Entity,Flare));
                    Cpu.Effect=Flare;
                }
                Gpu.Advance(Only(Stage.Frame()));
                Cpu.Advance();
                if(Tick is 29 or 31 or 59){ AssertSame(Cpu,Gpu.Particles(),0); }
            }
            Assert.InRange(Cpu.Alive.Count,80,250);
            Assert.True(Cpu.Alive.Select(static Item=>Item.Value.Push).Distinct().Count()>50);
        }
        {
            //描く板の大きさも、同じ曲線の値になる。刻みが止まっている間に変えた曲線も、すぐ絵に出る
            var Stage=new Stage();
            var Flare=Create();
            var Entity=Stage.Add(new Transform(),Flare);
            using var Gpu=EffectGpu.Start(FlareEffect.Program,Language);
            for(var Tick=0;Tick<20;Tick++){ Gpu.Advance(Only(Stage.Frame())); }
            void Check(OverLife Size){
                var Work=Only(Stage.Frame(120));
                Assert.Empty(Work.Ticks);
                Gpu.Advance(Work);
                // 描く値は、最後の 2 刻みの真ん中の歳で決まる。
                var Wanted=Gpu.Particles().Select(static Item=>MemoryMarshal.Cast<uint,Flare.Spark>(Item.Words)[0]).Select(Item=>{
                    var Age=Item.Age;
                    if(Age>0f){ Age-=0.5f/60f; }
                    return Size.At(Age/Item.Life,Item.Spread);
                }).Order().ToArray();
                var Found=Gpu.Draw(Work).Select(static Item=>Item.Value.Size).Order().ToArray();
                Assert.InRange(Wanted.Length,50,150);
                Assert.Equal(Wanted.Length,Found.Length);
                for(var Index=0;Index<Wanted.Length;Index++){ Assert.InRange(Found[Index],Wanted[Index]-0.0005f,Wanted[Index]+0.0005f); }
            }
            Check(Flare.Size);
            Gpu.Advance(Only(Stage.Frame(120)));
            Flare.Size=new(){ Keys="0 3, 0.5 1, 1 2",High="0 9, 1 4" };
            Assert.True(Stage.World.TrySetComponent(Entity,Flare));
            Check(Flare.Size);
        }
        {
            //置いた物ごとに違う曲線が、混ざらない
            var Stage=new Stage();
            var Alone=new CpuFlare[12];
            for(var Index=0;Index<Alone.Length;Index++){
                var Flare=Create();
                Flare.Seed=1u+(uint)Index;
                Flare.Heat.Push=new(){ Keys=$"0 {Index}, 1 {Index*3}" };
                Stage.Add(new Transform(),Flare);
                Alone[Index]=new(){ Seed=Flare.Seed,Effect=Flare };
            }
            using var Gpu=EffectGpu.Start(FlareEffect.Program,Language);
            EffectWork Work=null!;
            for(var Tick=0;Tick<15;Tick++){
                Work=Only(Stage.Frame());
                Gpu.Advance(Work);
                foreach(var One in Alone){ One.Advance(); }
            }
            var Found=Gpu.Particles();
            for(var Row=0;Row<Alone.Length;Row++){ AssertSame(Alone.Single(One=>One.Seed==Work.Rows[Row*Work.Program.RowWords+1]),Found,Row); }
        }
    }

    [Fact]public void SharedTables(){
        //同じ曲線は、置いた物がいくつあっても、GPU へ 1 度だけ送る
        static int Words(int Count){
            var Stage=new Stage();
            for(var Index=0;Index<Count;Index++){ Stage.Add(new Transform(),Create()); }
            var Work=Only(Stage.Frame());
            var Tick=Assert.Single(Work.Ticks);
            Assert.Equal(Work.Rows.Length-Work.RowCount*Work.Program.RowWords,Tick.Given.Length-Tick.TablesAt);
            return Tick.Given.Length-Tick.TablesAt;
        }
        Assert.Equal(2*65*(1+1+3),Words(1));
        Assert.Equal(Words(1),Words(100));
    }
}

internal sealed class CpuFlare:CpuParticles<Flare.Spark> {
    internal required Flare Effect { get; set; }
    private float Owed;
    protected override ref float AgeOf(ref Flare.Spark Value)=>ref Value.Age;
    protected override float LifeOf(in Flare.Spark Value)=>Value.Life;
    protected override void Update(ref Flare.Spark Value,ref EffectRandom Random)=>Flare.Move(ref Value,this.Effect,this.Frame);
    protected override void Bear(){
        this.Owed+=this.Effect.Rate;
        var Whole=(int)(this.Owed/60f);
        this.Owed-=Whole*60f;
        this.Add(Whole,(ref Flare.Spark Value,ref EffectRandom Random,uint _)=>Flare.Born(ref Value,this.Frame,ref Random));
    }
}
internal sealed partial class Stage {
    internal Entity Add(in Transform Transform,in Flare Flare)=>this.World.Create(Transform,Flare);
}
/// <summary>置ける組を、生成器に知らせる。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct FlareSpawner:ISystem {
    public void Update(in Flare Flare){ }
    public void Spawn(ref Transform Transform,ref Flare Flare){ }
}
