using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Kernels;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>ゲームと同じ生成器、ECS、計算の順番で効果を動かし、GPU の置き場にできた粒を調べる。</summary>
public sealed class EffectScheduleSpec {
    public static TheoryData<KernelLanguage>Languages=>[KernelLanguage.Hlsl,KernelLanguage.Wgsl,KernelLanguage.Glsl];

    private static Transform At(Logical.Vector3 Place)=>new(){ Position=Place };
    private static EffectWork Only(List<EffectWork>Works,string Name)=>Assert.Single(Works,Work=>Work.Program.Name.EndsWith("."+Name,StringComparison.Ordinal));

    private static T As<T>(Particle Particle) where T:unmanaged=>MemoryMarshal.Cast<uint,T>(Particle.Words)[0];

    /// <summary>GPU の粒が CPU の答えと、数も番号も同じで、値も近いことを確かめる。</summary>
    private static void AssertSame<T>(CpuParticles<T>Expected,Particle[]Actual,int Owner,float Tolerance) where T:unmanaged {
        var Wanted=Expected.Alive.OrderBy(static Item=>Item.Serial).ToArray();
        var Mine=Actual.Where(Item=>Item.Owner==Owner).ToArray();
        Assert.Equal(Wanted.Select(static Item=>Item.Serial),Mine.Select(static Item=>Item.Serial));
        for(var Index=0;Index<Wanted.Length;Index++){
            var Values=MemoryMarshal.Cast<T,float>(MemoryMarshal.CreateReadOnlySpan(ref Wanted[Index].Value,1));
            for(var Word=0;Word<Values.Length;Word++){
                var Found=Mine[Index].Float(Word);
                Assert.True(MathF.Abs(Values[Word]-Found)<=Tolerance*MathF.Max(1f,MathF.Abs(Values[Word])),$"粒 {Wanted[Index].Serial} の語 {Word}: CPU は {Values[Word]}、GPU は {Found}");
            }
        }
    }

    [Theory,MemberData(nameof(Languages))]public void Advance(KernelLanguage Language){
        {
            //続けて生まれ、置いたときにまとめて生まれ、寿命で消える
            var Stage=new Stage();
            var Fountain=new Fountain{ Seed=77u };
            Stage.Add(At(Logical.Vector3.Zero),Fountain);
            var Cpu=new CpuFountain{ Seed=77u,Effect=Fountain };
            using var Gpu=EffectGpu.Start(FountainEffect.Program,Language);
            for(var Tick=1;Tick<=90;Tick++){
                Gpu.Advance(Only(Stage.Frame(),"Fountain"));
                Cpu.Advance();
                if(Tick is 1 or 2 or 30 or 90){ AssertSame(Cpu,Gpu.Particles(),0,0.002f); }
            }
            Assert.InRange(Cpu.Alive.Count,300,900);
            Assert.Equal(0u,Gpu.Dropped());
        }
        {
            //出来事から生まれ、格子で混み具合を数え、ほかの部品の風に流れる
            var Stage=new Stage();
            var Puff=new Puff();
            var Breeze=new Breeze{ Speed=new(1f,0f,0.5f) };
            var Striker=new Striker{ Every=7ul,Place=new(1f,0f,0f),Normal=Vector3.UnitY,Power=2f };
            var Entity=Stage.Add(At(new(1f,1f,1f)),Puff,Breeze);
            Stage.Add(Striker);
            var Cpu=new CpuPuff{ Seed=SeedOf(Entity),Effect=Puff,Breeze=Breeze };
            using var Gpu=EffectGpu.Start(PuffEffect.Program,Language);
            for(var Tick=0;Tick<40;Tick++){
                if(Tick%7==0){ Cpu.Hits.Add(new(){ Place=new(0f,-1f,-1f),Normal=Striker.Normal,Power=Striker.Power }); }
                Gpu.Advance(Only(Stage.Frame(),"Puff"));
                Cpu.Advance();
            }
            Assert.InRange(Cpu.Alive.Count,100,360);
            AssertSame(Cpu,Gpu.Particles(),0,0.002f);
        }
    }
    private static uint SeedOf(Entity Entity)=>((uint)Entity.Index*2654435761u^(uint)Entity.Generation)|1u;

    /// <summary>同じ場面を、描画の速さだけを変えて、同じ時刻まで動かす。</summary>
    private static (Particle[]Fountain,Particle[]Puff)RunAt(int FramesPerSecond,int Ticks){
        var Stage=new Stage();
        Stage.Add(At(Logical.Vector3.Zero),new Fountain{ Seed=5u,Rate=333f });
        Stage.Add(At(Logical.Vector3.Zero),new Puff(),new Breeze{ Speed=Vector3.UnitX });
        Stage.Add(new Striker{ Every=5ul,Normal=Vector3.UnitY,Power=1f });
        using var Fountain=EffectGpu.Start(FountainEffect.Program,KernelLanguage.Hlsl);
        using var Puff=EffectGpu.Start(PuffEffect.Program,KernelLanguage.Hlsl);
        for(var Frame=0;Frame<Ticks*FramesPerSecond/60;Frame++){
            var Works=Stage.Frame(FramesPerSecond);
            // 120 fps の最初のフレームでは、まだ 1 刻みも進んでいない。
            if(Frame==0&&Works.Count==0){ continue; }
            foreach(var Work in Works){ Assert.InRange(Work.Ticks.Length,60/FramesPerSecond,(60+FramesPerSecond-1)/FramesPerSecond); }
            Fountain.Advance(Only(Works,"Fountain"));
            Puff.Advance(Only(Works,"Puff"));
        }
        return (Fountain.Particles(),Puff.Particles());
    }
    [Fact]public void FrameRates(){
        //30、60、120 fps で、同じ時刻の粒が 1 ビットも違わない
        var Runs=new[]{ 30,60,120 }.AsParallel().AsOrdered().Select(static Rate=>RunAt(Rate,48)).ToArray();
        Assert.InRange(Runs[1].Fountain.Length,100,1000);
        Assert.InRange(Runs[1].Puff.Length,100,1000);
        foreach(var Run in Runs){
            Assert.Equal(Runs[1].Fountain.Select(static Item=>Item.Words),Run.Fountain.Select(static Item=>Item.Words));
            Assert.Equal(Runs[1].Puff.Select(static Item=>Item.Words),Run.Puff.Select(static Item=>Item.Words));
        }
    }

    [Fact]public void FarFromOrigin(){
        //原点から 4000 億 km 離れても、粒も描く板も、原点に置いたときと 1 ビットも違わない
        static (Particle[]Particles,Sprite[]Sprites,Particle[]Dust)Run(Logical.Vector3 Center){
            var Stage=new Stage{ Camera=Center+new Logical.Vector3(3f,1f,-5f) };
            var Moving=Stage.Add(At(Center+new Logical.Vector3(0.25f,0.5f,0.125f)),new Fountain{ Seed=9u });
            Stage.Add(At(Center),new Puff(),new Breeze());
            Stage.Add(new Striker{ Every=9ul,Place=Center+new Logical.Vector3(0.375f,0f,0.0625f),Normal=Vector3.UnitY,Power=1f });
            using var Fountain=EffectGpu.Start(FountainEffect.Program,KernelLanguage.Hlsl);
            using var Puff=EffectGpu.Start(PuffEffect.Program,KernelLanguage.Hlsl);
            Sprite[]Sprites=[];
            for(var Frame=0;Frame<20;Frame++){
                //固定点から少しずつ離れても、差は固定小数点のまま取る
                Stage.Move(Moving,Center+new Logical.Vector3(0.25f+Frame*0.03125f,0.5f,0.125f));
                var Works=Stage.Frame();
                Fountain.Advance(Only(Works,"Fountain"));
                Puff.Advance(Only(Works,"Puff"));
                if(Frame==19){ Sprites=Fountain.Draw(Only(Works,"Fountain")); }
            }
            return (Fountain.Particles(),Sprites,Puff.Particles());
        }
        var Near=Run(Logical.Vector3.Zero);
        var Distance=LogicalScalar.FromInt64(400_000_000_000_000L);
        var Far=Run(new(Distance,-Distance,Distance));
        Assert.InRange(Near.Particles.Length,200,1000);
        Assert.InRange(Near.Dust.Length,60,1000);
        Assert.Equal(Near.Particles.Select(static Item=>Item.Words),Far.Particles.Select(static Item=>Item.Words));
        Assert.Equal(Near.Dust.Select(static Item=>Item.Words),Far.Dust.Select(static Item=>Item.Words));
        Assert.Equal(Near.Sprites.Select(static Item=>Item.Value),Far.Sprites.Select(static Item=>Item.Value));
        //板の場所は、カメラから測ってある
        var Middle=Near.Sprites.Aggregate(Vector3.Zero,static (Sum,Item)=>Sum+Item.Value.Position)/Near.Sprites.Length;
        Assert.InRange((Middle-new Vector3(-2.75f,0f,5.125f)).Length(),0f,1.5f);
    }

    [Theory,MemberData(nameof(Languages))]public void ManyPlaces(KernelLanguage Language){
        //100 か所に置いた効果が、それぞれの値、場所、乱数で動き、互いに混ざらない
        const int Count=100;
        var Stage=new Stage();
        var Alone=new CpuFountain[Count];
        for(var Index=0;Index<Count;Index++){
            var Fountain=new Fountain{ Seed=1u+(uint)Index*7u,Rate=30f+Index,First=5,Gravity=Index*0.2f,Size=0.01f*Index };
            Stage.Add(At(new(Index,Index*2,-Index)),Fountain);
            Alone[Index]=new(){ Seed=Fountain.Seed,Effect=Fountain };
        }
        using var Gpu=EffectGpu.Start(FountainEffect.Program,Language);
        List<EffectWork>Works=[];
        for(var Tick=0;Tick<24;Tick++){
            Works=Stage.Frame();
            Gpu.Advance(Only(Works,"Fountain"));
            foreach(var One in Alone){ One.Advance(); }
        }
        var Particles=Gpu.Particles();
        Assert.Equal(Alone.Sum(static One=>One.Alive.Count),Particles.Length);
        var Work=Only(Works,"Fountain");
        Assert.Equal(Count,Work.RowCount);
        // 行の番号は ECS が並べた順なので、行に書かれた種から、どの効果かを探す。
        for(var Row=0;Row<Count;Row++){
            var Seed=Work.Rows[Row*Work.Program.RowWords+1];
            AssertSame(Alone.Single(One=>One.Seed==Seed),Particles,Row,0.002f);
        }
    }

    [Theory,MemberData(nameof(Languages))]public void Draw(KernelLanguage Language){
        {
            //光る粒は、最後の 2 刻みの間を補って描く。生まれたばかりの粒は補わない
            var Stage=new Stage{ Camera=new(1f,2f,3f) };
            var Fountain=new Fountain{ Seed=3u,Rate=1200f };
            Stage.Add(At(new(5f,0f,0f)),Fountain);
            var Cpu=new CpuFountain{ Seed=3u,Effect=Fountain };
            using var Gpu=EffectGpu.Start(FountainEffect.Program,Language);
            Dictionary<uint,Fountain.Spark>Before=[];
            for(var Tick=0;Tick<12;Tick++){
                Before=Cpu.Alive.ToDictionary(static Item=>Item.Serial,static Item=>Item.Value);
                Gpu.Advance(Only(Stage.Frame(),"Fountain"));
                Cpu.Advance();
            }
            // 120 fps の次の 1 フレームでは、刻みは進まず、真ん中を描く。
            var Work=Only(Stage.Frame(120),"Fountain");
            Assert.Empty(Work.Ticks);
            Assert.Equal(0.5f,Work.Alpha,3);
            Gpu.Advance(Work);
            var Wanted=Cpu.Alive.Select(Item=>{
                var Value=Item.Value;
                if(Before.TryGetValue(Item.Serial,out var Old)){
                    Value.Position=Vector3.Lerp(Old.Position,Value.Position,0.5f);
                    Value.Velocity=Vector3.Lerp(Old.Velocity,Value.Velocity,0.5f);
                    Value.Age=(Old.Age+Value.Age)*0.5f;
                }
                var Sprite=Fountain_Draw(Value,Fountain);
                Sprite.Position+=new Vector3(4f,-2f,-3f);
                return Sprite;
            }).OrderBy(static Item=>Item.Position.X).ToArray();
            var Found=Gpu.Draw(Work).Select(static Item=>Item.Value).OrderBy(static Item=>Item.Position.X).ToArray();
            Assert.Equal(Wanted.Length,Found.Length);
            for(var Index=0;Index<Wanted.Length;Index++){
                Assert.InRange((Wanted[Index].Position-Found[Index].Position).Length(),0f,0.002f);
                Assert.InRange((Wanted[Index].Stretch-Found[Index].Stretch).Length(),0f,0.002f);
                Assert.Equal(Wanted[Index].Size,Found[Index].Size,3);
                Assert.InRange((Wanted[Index].Color-Found[Index].Color).Length(),0f,4f);
                Assert.Equal(Wanted[Index].Opacity,Found[Index].Opacity,2);
            }
        }
        {
            //煙は、置いた物ごとに、カメラから遠い順に並ぶ。どの粒も 1 回だけ出る
            var Stage=new Stage();
            for(var Index=0;Index<3;Index++){ Stage.Add(At(new(Index*3f,0f,0f)),new Puff{ PerHit=150 },new Breeze()); }
            Stage.Add(new Striker{ Every=6ul,Normal=new(0f,1f,0f),Power=3f });
            using var Gpu=EffectGpu.Start(PuffEffect.Program,Language);
            List<EffectWork>Works=[];
            for(var Tick=0;Tick<20;Tick++){
                Works=Stage.Frame();
                Gpu.Advance(Only(Works,"Puff"));
            }
            var Work=Only(Works,"Puff");
            var Camera=new Vector3(0.2f,0.1f,-0.3f);
            var Sprites=Gpu.Draw(Work,Camera);
            var Particles=Gpu.Particles();
            Assert.InRange(Particles.Length,900,2048);
            Assert.Equal(Particles.Length,Sprites.Length);
            var Start=0;
            foreach(var Group in Particles.GroupBy(static Item=>Item.Owner).OrderBy(static Group=>Group.Key)){
                var Mine=Sprites.AsSpan(Start,Group.Count()).ToArray().Select(Item=>(Item.Value.Position-Camera).Length()).ToArray();
                Start+=Mine.Length;
                // 鍵は対数の距離の 16 ビットなので、隣どうしは 0.1% まで前後してよい。
                for(var Index=1;Index<Mine.Length;Index++){ Assert.True(Mine[Index]<=Mine[Index-1]*1.001f+0.001f,$"{Index} 番目が、前の物より遠い: {Mine[Index-1]} → {Mine[Index]}"); }
                Assert.True(Mine[0]>Mine[^1]*1.5f);
                Assert.Equal(Mine.Length,Sprites.Skip(Start-Mine.Length).Take(Mine.Length).Select(static Item=>Item.Value.Position).Distinct().Count());
            }
        }
    }
    private static EffectSprite Fountain_Draw(in Fountain.Spark Spark,in Fountain Fountain)=>Tests.Fountain.Draw(in Spark,in Fountain);

    [Fact]public void Capacity(){
        {
            //いっぱいになったら、大切な物の粒から生まれ、生まれなかった数が分かる
            var Stage=new Stage();
            Stage.Add(At(Logical.Vector3.Zero),new Fountain{ Seed=1u,First=3000,Rate=0f,Importance=0f });
            Stage.Add(At(Logical.Vector3.Zero),new Fountain{ Seed=2u,First=3000,Rate=0f,Importance=5f });
            using var Gpu=EffectGpu.Start(FountainEffect.Program,KernelLanguage.Hlsl);
            var Work=Only(Stage.Frame(),"Fountain");
            Gpu.Advance(Work);
            var Particles=Gpu.Particles();
            Assert.Equal(4096,Particles.Length);
            uint SeedAt(int Row)=>Work.Rows[Row*Work.Program.RowWords+1];
            Assert.Equal(3000,Particles.Count(Item=>SeedAt(Item.Owner)==2u));
            Gpu.Advance(Only(Stage.Frame(),"Fountain"));
            Assert.Equal(4096,Gpu.Particles().Length);
        }
        {
            //空きがない間に生まれるはずだった数を数える
            var Stage=new Stage();
            Stage.Add(At(Logical.Vector3.Zero),new Fountain{ Seed=1u,First=4000,Rate=6000f });
            using var Gpu=EffectGpu.Start(FountainEffect.Program,KernelLanguage.Hlsl);
            for(var Tick=0;Tick<3;Tick++){ Gpu.Advance(Only(Stage.Frame(),"Fountain")); }
            Assert.Equal(4096,Gpu.Particles().Length);
            Assert.InRange(Gpu.Dropped(),200u,204u);
        }
    }

    [Fact]public void Groups(){
        //置き場の大きさによらず、生きている粒の数だけ計算を呼ぶ
        var Stage=new Stage();
        Stage.Add(At(Logical.Vector3.Zero),new Fountain{ Seed=77u });
        using var Gpu=EffectGpu.Start(FountainEffect.Program,KernelLanguage.Hlsl);
        var Before=0;
        for(var Tick=1;Tick<=40;Tick++){
            var Work=Only(Stage.Frame(),"Fountain");
            Gpu.Advance(Work);
            Assert.Equal((uint)(Before+Work.Ticks[0].Born+(int)EffectKernels.Block-1)/EffectKernels.Block,Gpu.UpdateGroups());
            Before=Gpu.Particles().Length;
        }
        Assert.InRange(Gpu.UpdateGroups(),2u,(uint)FountainEffect.Program.Capacity/EffectKernels.Block-1u);
    }
    [Fact]public void Remove(){
        //消した物の粒だけが消え、同じ種類の後から置いた物に引き継がれない
        var Stage=new Stage();
        var First=Stage.Add(At(Logical.Vector3.Zero),new Fountain{ Seed=1u });
        Stage.Add(At(Logical.Vector3.Zero),new Fountain{ Seed=2u });
        using var Gpu=EffectGpu.Start(FountainEffect.Program,KernelLanguage.Hlsl);
        for(var Tick=0;Tick<10;Tick++){ Gpu.Advance(Only(Stage.Frame(),"Fountain")); }
        Assert.Equal(400,Gpu.Particles().Length);
        Stage.Remove(First);
        Stage.Add(At(Logical.Vector3.Zero),new Fountain{ Seed=3u,First=0,Rate=60f });
        EffectWork Work=null!;
        for(var Tick=0;Tick<3;Tick++){
            Work=Only(Stage.Frame(),"Fountain");
            Gpu.Advance(Work);
        }
        var Counts=Gpu.Particles().GroupBy(Item=>Work.Rows[Item.Owner*Work.Program.RowWords+1]).ToDictionary(static Group=>Group.Key,static Group=>Group.Count());
        Assert.DoesNotContain(1u,Counts.Keys);
        Assert.Equal(230,Counts[2u]);
        Assert.InRange(Counts[3u],2,3);
    }

    [Fact]public void LongestGap(){
        static Particle[]After(int Missed,bool Restart){
            var Stage=new Stage();
            Stage.Add(At(Logical.Vector3.Zero),new Fountain{ Seed=1u,First=0,Rate=600f });
            using var Gpu=EffectGpu.Start(FountainEffect.Program,KernelLanguage.Hlsl);
            for(var Tick=0;Tick<20;Tick++){ Gpu.Advance(Only(Stage.Frame(),"Fountain")); }
            Assert.Equal(200,Gpu.Particles().Length);
            if(Restart){
                Stage=new();
                Stage.Add(At(Logical.Vector3.Zero),new Fountain{ Seed=1u,First=0,Rate=600f });
            }
            for(var Tick=0;Tick<Missed;Tick++){ Stage.Frame(); }
            Gpu.Advance(Only(Stage.Frame(),"Fountain"));
            return Gpu.Particles();
        }
        {
            //描く側が短く止まっただけなら、残りの粒は続く
            Assert.Equal(210,After(15,false).Length);
        }
        {
            //長く止まっていたら、残った粒を捨てて始め直す
            Assert.Equal(10,After(16,false).Length);
        }
        {
            //世界を作り直したら、前の世界の粒は残らない
            Assert.Equal(10,After(0,true).Length);
        }
    }
}
