using System.Numerics;
using System.Runtime.CompilerServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Kernels;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>状態を持たない粒。番号と時刻だけから、いつ作っても同じ粒になる。</summary>
public sealed class EffectLoopSpec {
    /// <summary>粒を作って描く、6 つの道。</summary>
    public enum Way { Hlsl,Wgsl,Glsl,Browser,Android,OldAndroid }
    public static TheoryData<Way>Ways=>[..Enum.GetValues<Way>()];

    private static Transform At(float X,float Y,float Z)=>new(){ Position=new(X,Y,Z) };
    private static uint SeedOf(Entity Entity)=>((uint)Entity.Index*2654435761u^(uint)Entity.Generation)|1u;
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="Read")]private static extern uint[]Read(EffectGpu Gpu,int Slot);

    /// <summary>描く板を、並べた順のまま返す。</summary>
    private static EffectSprite[]Draw(Way Way,EffectWork Work){
        if(Way>=Way.Browser){
            var Device=(PortableDevice)(Way-Way.Browser);
            var Ready=PortableRun.For(Device,Work);
            var Shown=Assert.Single(PortableRun.Run(Device,new(8,Vector3.Zero),(new([Ready],null),PortableScene.Look())).Shown);
            int?Count=null;
            if(Way==Way.OldAndroid){ Count=Work.Born; }
            return Shown.Sprites(Count);
        }
        using var Gpu=EffectGpu.Start(Work.Program,(KernelLanguage)(Way-Way.Hlsl+(int)KernelLanguage.Hlsl));
        new EffectSchedule(Work.Program,IsMerged:true).Draw(Gpu,Work,Vector3.Zero);
        return new PortableShown([],Read(Gpu,5),Read(Gpu,3)).Sprites();
    }

    [Theory,MemberData(nameof(Ways))]public void Sprites(Way Way){
        {
            //違う時に置いた 2 つが、それぞれの番号と歳の粒になる。刻みの間の時刻でも合う
            var Stage=new Stage{ Camera=new(1f,2f,3f) };
            var First=new Fireflies{ Seed=5u,Toward=new(4f,0f,2f) };
            var Second=new Fireflies{ Seed=9u,Count=77,Life=0.5f,Toward=new(0f,9f,0f) };
            Stage.Add(At(3f,1f,-2f),First);
            for(var Tick=0;Tick<53;Tick++){ Stage.Frame(); }
            Stage.Add(At(-20f,0f,5f),Second);
            for(var Tick=0;Tick<47;Tick++){ Stage.Frame(); }
            var Work=Assert.Single(Stage.Frame(120));
            Assert.Equal(0.5f,Work.Alpha);
            EffectSprite[]Wanted=[
                ..CpuLoops.Sprites(300,150,100,0.5f,5u,new(2f,-1f,-5f),CpuLoops.Of(First,new(3f,1f,-2f))),
                ..CpuLoops.Sprites(77,30,47,0.5f,9u,new(-21f,-2f,2f),CpuLoops.Of(Second,new(-20f,0f,5f)))
            ];
            Assert.InRange(Wanted.Count(static Item=>Item.Size>0f),200,300);
            CpuLoops.AssertSame(Wanted,Draw(Way,Work));
        }
        {
            //奥を隠す粒は、置いた物をまたいで、奥から並ぶ。計算機能がなければ、番号の順のまま出す
            var Stage=new Stage();
            var Mist=new Mist();
            var Near=Stage.Add(At(0f,0f,6f),Mist);
            Stage.Frame();
            var Far=Stage.Add(At(0f,0f,8f),Mist);
            for(var Tick=0;Tick<199;Tick++){ Stage.Frame(); }
            var Found=Draw(Way,Assert.Single(Stage.Frame(120)));
            EffectSprite[]Wanted=[
                ..CpuLoops.Sprites(250,75,200,0.5f,SeedOf(Near),new(0f,0f,6f),CpuLoops.Of(Mist)),
                ..CpuLoops.Sprites(250,75,199,0.5f,SeedOf(Far),new(0f,0f,8f),CpuLoops.Of(Mist))
            ];
            if(Way==Way.OldAndroid){
                CpuLoops.AssertSame(Wanted,Found);
            }else{
                CpuLoops.AssertSame(Wanted,CpuLoops.Matched(Wanted,Found));
                for(var Index=1;Index<Found.Length;Index++){ Assert.True(Found[Index].Position.Length()<=Found[Index-1].Position.Length()+0.005f,$"板 {Index} が、前の板より奥にある"); }
            }
        }
    }

    [Fact]public void Loop(){
        {
            //足りないときは、大切な物の粒を先に出し、残りを分ける。粒の間隔は、出せる数で決まる
            var Stage=new Stage();
            var Plain=new Fireflies{ Seed=1u,Count=900 };
            var Loved=new Fireflies{ Seed=2u,Count=600,Importance=1f };
            Stage.Add(At(0f,0f,0f),Plain);
            Stage.Add(At(0f,0f,0f),Loved);
            for(var Tick=0;Tick<200;Tick++){ Stage.Frame(); }
            EffectSprite[]Wanted=[
                ..CpuLoops.Sprites(600,150,200,0.5f,2u,Vector3.Zero,CpuLoops.Of(Loved,Vector3.Zero)),
                ..CpuLoops.Sprites(424,150,200,0.5f,1u,Vector3.Zero,CpuLoops.Of(Plain,Vector3.Zero))
            ];
            CpuLoops.AssertSame(Wanted,Draw(Way.Hlsl,Assert.Single(Stage.Frame(120))));
        }
        {
            //数が 0 の物は、何も出さない。寿命が 1 刻みより短ければ 1 刻み、数でなければ 1 刻みにする
            var Stage=new Stage();
            Stage.Add(At(0f,0f,0f),new Fireflies{ Count=0 });
            Stage.Add(At(0f,0f,0f),new Fireflies{ Count=-5 });
            var Quick=Stage.Add(At(0f,0f,0f),new Fireflies{ Count=3,Life=0f });
            Stage.Frame();
            var Work=Assert.Single(Stage.Frame());
            Assert.Equal((1,3),(Work.Births,Work.Born));
            Assert.Equal(1u,Work.Rows[Work.BirthsAt+3]);
            Stage.Set(Quick,new Fireflies{ Count=3,Life=float.NaN });
            Work=Assert.Single(Stage.Frame());
            Assert.Equal(1u,Work.Rows[Work.BirthsAt+3]);
            Stage.Set(Quick,new Fireflies{ Count=3,Life=1e9f });
            Work=Assert.Single(Stage.Frame());
            Assert.Equal(4095u,Work.Rows[Work.BirthsAt+3]);
        }
        {
            //刻みの計算は要らない。飛ばして進めても、1 刻みずつ進めても、同じ時刻の板は 1 ビットも違わない
            EffectSprite[]RunAt(int FramesPerSecond){
                var Stage=new Stage();
                Stage.Add(At(0f,0f,0f),new Fireflies{ Seed=3u });
                List<EffectWork>Works=[];
                for(var Frame=0;Frame<FramesPerSecond;Frame++){ Works=Stage.Frame(FramesPerSecond); }
                Assert.Empty(Assert.Single(Works).Ticks);
                return Draw(Way.Hlsl,Works[0]);
            }
            Assert.Equal(RunAt(30),RunAt(120));
            Assert.Empty(FirefliesEffect.Program.Updates);
        }
    }

    private const string Row="public struct Row{ public Vector3 Position; }\n[EffectLoop(Count=nameof(Count),Life=nameof(Rate))]\n";
    private const string Good="public static Row Fly(float Age)=>new Row{ Position=new(Age) };\n";
    private const string Show="public static EffectSprite Draw(in Row Row)=>new(Row.Position,1f,Vector3.One);\n";
    public static TheoryData<string,string,string>Mistakes=>new(){
        { "数がない","public struct Row{ public Vector3 Position; }\n[EffectLoop(Life=nameof(Rate))]\n"+Good+Show,"KERNEL007:"+Good.Trim() },
        { "数でない値を指す","public struct Row{ public Vector3 Position; }\n[EffectLoop(Count=nameof(Name),Life=nameof(Rate))]\n"+Good+Show,"KERNEL007:"+Good.Trim() },
        { "歳を受けない",Row+"public static Row Fly()=>default;\n"+Show,"KERNEL007:public static Row Fly()=>default;" },
        { "粒を返さない",Row+"public static void Fly(ref Row Row,float Age){ Row.Position=new(Age); }\n"+Show,"KERNEL007:public static void Fly(ref Row Row,float Age){ Row.Position=new(Age); }" },
        { "動かす段がある",Row+Good+"public static void Move(ref Row Row){ Row.Position.X=1f; }\n"+Show,"KERNEL007:public static void Move(ref Row Row){ Row.Position.X=1f; }" },
        { "粒を返す段が 2 つある",Row+Good+"[EffectLoop(Count=nameof(Count),Life=nameof(Rate))]\npublic static Row Again(float Age)=>default;\n"+Show,"KERNEL007:public static Row Again(float Age)=>default;" }
    };
    [Theory,MemberData(nameof(Mistakes))]public void Translate_ReportsMistakes(string Name,string Body,string Wanted){
        Assert.Empty(KernelTranslatorSpec.Translate(Row+Good+Show).Problems);
        var (Program,Problems)=KernelTranslatorSpec.Translate(Body);
        Assert.True(Program==null,Name);
        Assert.Equal([Wanted],Problems.Distinct());
    }
}
