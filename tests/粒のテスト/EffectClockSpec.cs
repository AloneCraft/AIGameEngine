using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Kernels;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>時刻を外から決めた効果が、戻しても進めても、初めに通ったときと同じ粒と絵になることを確かめる。</summary>
public sealed class EffectClockSpec {
    public static TheoryData<KernelLanguage>Languages=>[KernelLanguage.Hlsl,KernelLanguage.Wgsl,KernelLanguage.Glsl];
    public static TheoryData<PortableDevice>Devices=>[PortableDevice.Browser,PortableDevice.Android];
    private static readonly Transform Here=new(){ Position=new(1f,1f,5f) };

    /// <summary>時計の付いた効果 1 つを、決めた時刻まで動かす。</summary>
    private sealed class Film:IDisposable {
        internal readonly Stage Stage=new();
        internal readonly Entity Entity;
        private readonly KernelLanguage Language;
        private EffectGpu?Gpu;
        private EffectWork?Last;
        internal int MostTicks { get; private set; }
        internal int Kept=>this.Gpu!.KeptCount;
        internal Film(Func<Stage,Entity>Add,KernelLanguage Language=KernelLanguage.Hlsl){
            this.Language=Language;
            this.Entity=Add(this.Stage);
        }
        /// <summary>時刻を合わせて、1 フレーム進める。</summary>
        internal EffectWork Frame(int Tick,uint Take=0u){
            this.Stage.Turn(this.Entity,Tick,Take);
            this.Last=Assert.Single(this.Stage.Frame(),static Work=>Work.Owner is not null);
            this.MostTicks=Math.Max(this.MostTicks,this.Last.Ticks.Length);
            this.Gpu??=EffectGpu.Start(this.Last.Program,this.Language);
            this.Gpu.Advance(this.Last);
            return this.Last;
        }
        /// <summary>時刻を合わせて、追いつくまで待つ。</summary>
        internal void GoTo(int Tick,uint Take=0u){
            do{ this.Frame(Tick,Take); }while(this.Last!.Ticks.Length>0);
        }
        internal void Play(int From,int To){
            for(var Tick=From;Tick<=To;Tick++){ this.Frame(Tick); }
        }
        internal uint[][]Particles()=>[..this.Gpu!.Particles().Select(static Item=>Item.Words)];
        /// <summary>描く板を、書いてあるビットのまま返す。刻みの間を補わないように、もう 1 フレーム止めてから見る。</summary>
        internal uint[]Picture(int Tick){
            var Work=this.Frame(Tick);
            Assert.Empty(Work.Ticks);
            Assert.Equal(1f,Work.Alpha);
            return this.Again(Work);
        }
        /// <summary>もう進めた仕事を描く。製品と同じく、置いてある物がなければ、何も描かない。</summary>
        internal uint[]Again(EffectWork Work){
            if(!Enumerable.Range(0,Work.RowCount).Any(Row=>Work.Rows[Row*Work.Program.RowWords]!=0u)){ return []; }
            return this.Draw(Work);
        }
        private uint[]Draw(EffectWork Work)=>[..MemoryMarshal.Cast<Sprite,uint>(this.Gpu!.Draw(Work,new(0f,0f,-4f)))];
        public void Dispose()=>this.Gpu?.Dispose();
    }

    /// <summary>続けて進めたときの、決めた時刻ごとの粒と絵を取り、いろいろな順に行き来して比べる。</summary>
    private static void AssertReturns(Func<Stage,Entity>Add,KernelLanguage Language,int First,int Second,int Last){
        using var Straight=new Film(Add,Language);
        Straight.Play(1,First);
        var (FirstParticles,FirstPicture)=(Straight.Particles(),Straight.Picture(First));
        Straight.Play(First+1,Second);
        var (SecondParticles,SecondPicture)=(Straight.Particles(),Straight.Picture(Second));
        Straight.Play(Second+1,Last);
        var (LastParticles,LastPicture)=(Straight.Particles(),Straight.Picture(Last));
        Assert.NotEmpty(FirstPicture);
        Assert.NotEqual(FirstPicture,SecondPicture);
        Assert.NotEqual(SecondPicture,LastPicture);
        void AssertAt(Film Film,int Tick,uint[][]Particles,uint[]Picture){
            Assert.Equal(Particles,Film.Particles());
            Assert.Equal(Picture,Film.Picture(Tick));
        }
        {
            //戻して、1 刻みずつ進め直す。記録のない先まで続けても、同じになる
            using var Film=new Film(Add,Language);
            Film.Play(1,Second);
            Film.GoTo(First);
            AssertAt(Film,First,FirstParticles,FirstPicture);
            Film.Play(First+1,Second);
            AssertAt(Film,Second,SecondParticles,SecondPicture);
            Film.Play(Second+1,Last);
            AssertAt(Film,Last,LastParticles,LastPicture);
        }
        {
            //何度も行き来する。始めより前では、何も出ない
            Straight.GoTo(First);
            AssertAt(Straight,First,FirstParticles,FirstPicture);
            Straight.GoTo(Last);
            AssertAt(Straight,Last,LastParticles,LastPicture);
            Straight.GoTo(0);
            Assert.Empty(Straight.Picture(0));
            Straight.GoTo(Second);
            AssertAt(Straight,Second,SecondParticles,SecondPicture);
        }
    }

    [Theory,MemberData(nameof(Languages))]public void Time(KernelLanguage Language){
        {
            //時計を付けても、続けて進めれば、付けないときと同じ粒になる
            using var Film=new Film(static Stage=>Stage.Add(in Here,new Fountain{ Seed=77u },new EffectClock()),Language);
            var Plain=new Stage();
            Plain.Add(in Here,new Fountain{ Seed=77u });
            using var Gpu=EffectGpu.Start(FountainEffect.Program,Language);
            for(var Tick=1;Tick<=40;Tick++){
                Film.Frame(Tick);
                Gpu.Advance(Assert.Single(Plain.Frame()));
            }
            Assert.Equal(Gpu.Particles().Select(static Item=>Item.Words),Film.Particles());
        }
        {
            //続けて生まれ、まとめて生まれ、寿命で消える粒
            AssertReturns(static Stage=>Stage.Add(in Here,new Fountain{ Seed=77u,Rate=333f },new EffectClock()),Language,21,50,71);
        }
    }
    [Theory,MemberData(nameof(Languages))]public void Boxes(KernelLanguage Language){
        {
            //立体の格子の値も、粒と一緒に戻る
            AssertReturns(static Stage=>Stage.Add(in Here,new Steam{ Seed=3u },new EffectClock()),Language,18,25,37);
        }
        {
            //押し合う水
            AssertReturns(static Stage=>Stage.Add(in Here,new Liquid{ Size=new(0.8f),Resolution=16,DropSize=0.04f,Filling=400,FillAt=new(0f,0.1f,0f),FillSize=new(0.3f),Pouring=0f,Seed=8u },new EffectClock()),Language,17,20,34);
        }
    }

    [Fact]public void Events(){
        //出来事から生まれた粒は、戻した所からもう一度進めても、初めと同じ刻みに生まれる
        using var Film=new Film(static Stage=>{
            Stage.Add(new Striker{ Every=7ul,Place=new(1f,0f,4f),Normal=Vector3.UnitY,Power=2f });
            return Stage.Add(in Here,new Puff(),new Breeze{ Speed=new(1f,0f,0.5f) },new EffectClock());
        });
        var Wanted=new List<uint[]>();
        for(var Tick=1;Tick<=40;Tick++){
            Film.Frame(Tick);
            Wanted.Add(Film.Picture(Tick));
        }
        Assert.NotEmpty(Wanted[19]);
        Film.GoTo(20);
        for(var Tick=20;Tick<=40;Tick++){
            Film.Frame(Tick);
            Assert.Equal(Wanted[Tick-1],Film.Picture(Tick));
        }
    }
    [Fact]public void Moving(){
        //動く物から出た粒も、物が今どこにいるかによらず、その時刻の場所に戻る
        using var Film=new Film(static Stage=>Stage.Add(in Here,new Fountain{ Seed=5u },new EffectClock()));
        var Wanted=new List<uint[]>();
        for(var Tick=1;Tick<=40;Tick++){
            Film.Stage.Move(Film.Entity,new(1f+Tick*0.125f,1f,5f));
            Film.Frame(Tick);
            Wanted.Add(Film.Picture(Tick));
        }
        foreach(var Tick in new[]{ 12,39,1,40,16,17 }){
            Film.GoTo(Tick);
            Assert.Equal(Wanted[Tick-1],Film.Picture(Tick));
        }
    }
    [Fact]public void Take(){
        //撮り直すと、今の値で始めから進め直す
        static Fountain Of(float Gravity)=>new(){ Seed=9u,Gravity=Gravity };
        static uint[]Straight(float Gravity){
            using var Film=new Film(Stage=>Stage.Add(in Here,Of(Gravity),new EffectClock()));
            Film.Play(1,30);
            return Film.Picture(30);
        }
        using var Film=new Film(static Stage=>Stage.Add(in Here,Of(9.8f),new EffectClock()));
        Film.Play(1,30);
        Assert.True(Film.Stage.World.TrySetComponent(Film.Entity,Of(2f)));
        Film.GoTo(20);
        Film.GoTo(30);
        Assert.Equal(Straight(9.8f),Film.Picture(30));
        Film.GoTo(30,1u);
        Film.Stage.Turn(Film.Entity,30,1u);
        var Again=Assert.Single(Film.Stage.Frame());
        Assert.Empty(Again.Ticks);
        Assert.Equal(Straight(2f),Film.Again(Again));
    }
    [Fact]public void Long(){
        //長く進めても、写しの数は増え続けない。どこへ飛んでも、1 フレームに進める刻みには上限がある
        static Entity Add(Stage Stage)=>Stage.Add(in Here,new Fountain{ Seed=5u,Rate=60f },new EffectClock());
        using var Film=new Film(Add);
        using var Straight=new Film(Add);
        Straight.Play(1,700);
        var Wanted=Straight.Picture(700);
        //まだ通っていない所へ、いきなり飛ぶ
        Film.GoTo(1500);
        Assert.InRange(Film.Kept,8,32);
        Assert.Equal(64,Film.MostTicks);
        Film.GoTo(700);
        Assert.Equal(Wanted,Film.Picture(700));
        Film.GoTo(3);
        Film.GoTo(700);
        Assert.Equal(Wanted,Film.Picture(700));
        Assert.Equal(64,Film.MostTicks);
    }
    [Fact]public void Still(){
        //状態を持たない粒は、刻みを進めずに、時刻だけで決まる
        var Stage=new Stage();
        var Entity=Stage.Add(in Here,new Fireflies{ Seed=4u },new EffectClock());
        uint[]Rows(int Tick){
            Stage.Turn(Entity,Tick);
            var Work=Assert.Single(Stage.Frame());
            Assert.Empty(Work.Ticks);
            return Work.Rows;
        }
        var Wanted=Enumerable.Range(1,20).Select(Rows).ToArray();
        Assert.NotEqual(Wanted[3],Wanted[9]);
        foreach(var Tick in new[]{ 4,20,1,10 }){ Assert.Equal(Wanted[Tick-1],Rows(Tick)); }
        Stage.Turn(Entity,0);
        Assert.Equal(0,Assert.Single(Stage.Frame()).Born);
    }
    [Fact]public void Apart(){
        //時計の付いた物を戻しても、同じ種類の、ほかの物の粒は進み続ける。消した物の置き場は、残らない
        var Stage=new Stage();
        var Clocked=Stage.Add(in Here,new Fountain{ Seed=1u },new EffectClock());
        Stage.Add(in Here,new Fountain{ Seed=2u });
        for(var Tick=1;Tick<=20;Tick++){
            Stage.Turn(Clocked,Tick);
            Assert.Equal(2,Stage.Frame().Count);
        }
        Stage.Turn(Clocked,5);
        var Works=Stage.Frame();
        Assert.Equal(21ul,Assert.Single(Assert.Single(Works,static Work=>Work.Owner is null).Ticks).Number);
        Assert.Equal(EffectTick.Start,Assert.Single(Works,static Work=>Work.Owner is not null).Ticks[0].ReturnTo);
        Stage.Remove(Clocked);
        Assert.Null(Assert.Single(Stage.Frame()).Owner);
    }

    [Theory,MemberData(nameof(Devices))]public void Portable(PortableDevice Device){
        //ブラウザーと Android でも、戻して進めた絵は、続けて進めた絵と 1 ビットも違わない
        PortableAnswer Run(params int[]Ticks){
            var Stage=new Stage();
            var Clocked=Stage.Add(in Here,new Fountain{ Seed=77u,Size=0.4f },new EffectClock());
            object Owner=new();
            var Frames=Ticks.Select(Tick=>{
                Stage.Turn(Clocked,Tick);
                var Work=PortableRun.For(Device,Assert.Single(Stage.Frame()));
                // 効果を持ち運び版の物に替えると、持ち主が外れるので、付け直す。
                return ((EffectBatch?)new([new(){ Program=Work.Program,Owner=Owner,Ticks=Work.Ticks,Rows=Work.Rows,RowCount=Work.RowCount,Alpha=Work.Alpha,Centers=Work.Centers }],null),PortableScene.Look(1e-3f));
            }).ToArray();
            return PortableRun.Run(Device,new(64,Vector3.Zero),Frames);
        }
        var Wanted=Run([..Enumerable.Range(1,40),40]);
        var Found=Run([..Enumerable.Range(1,40),20,20,..Enumerable.Range(21,20),40]);
        var Sprites=Assert.Single(Wanted.Shown).Sprites();
        Assert.InRange(Sprites.Length,300,700);
        Assert.Equal(Sprites,Assert.Single(Found.Shown).Sprites());
        Assert.Equal(Wanted.Image,Found.Image);
        Assert.NotEqual(Run([..Enumerable.Range(1,40),20,20]).Image,Wanted.Image);
    }
}
