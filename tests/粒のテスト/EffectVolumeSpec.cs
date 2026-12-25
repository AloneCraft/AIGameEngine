using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Kernels;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>効果が持つ立体の格子。</summary>
public sealed class EffectVolumeSpec {
    public static TheoryData<KernelLanguage>Languages=>[KernelLanguage.Hlsl,KernelLanguage.Wgsl,KernelLanguage.Glsl];
    private static Transform At(float X,float Y,float Z)=>new(){ Position=new(X,Y,Z) };
    private static EffectWork Only(List<EffectWork>Works)=>Assert.Single(Works);

    /// <summary>目の値の、語の数と、1 刻みに入れ替わる回数。</summary>
    private static readonly (int Words,int Swaps)[]CupValues=[(2,1),(1,5),(1,5)];
    private sealed class CpuSteam:CpuParticles<Steam.Drop> {
        internal required Steam Effect { get; init; }
        internal CpuVolume<Steam.Cup>?Volume { get; set; }
        /// <summary>箱がまだなければ、どの値も 0 の格子を読む。</summary>
        private EffectVolume<Steam.Cup>Around=>(this.Volume??new(EffectBox.Of(this.Origin,this.Effect.Size,this.Effect.Resolution,512)!.Value)).Around;
        protected override ref float AgeOf(ref Steam.Drop Value)=>ref Value.Age;
        protected override float LifeOf(in Steam.Drop Value)=>Value.Life;
        protected override void Update(ref Steam.Drop Value,ref EffectRandom Random)=>Steam.Feel(ref Value,this.Around,this.Effect,this.Frame);
        protected override void Finish(List<(uint Serial,Steam.Drop Value)>Particles){
            var Volume=this.Volume??=new(EffectBox.Of(this.Origin,this.Effect.Size,this.Effect.Resolution,512)!.Value);
            Volume.Box=Volume.Box with{ Moved=this.Origin-Volume.Box.Center,Center=this.Origin };
            var Around=Volume.Around;
            foreach(ref var Cell in Volume.Cells.AsSpan()){ (Cell.Crowd,Cell.Sum)=(0,0u); }
            foreach(var (Serial,Value) in Particles){ Steam.Pour(Value,ref Around,Serial); }
            var Frame=this.Frame;
            Volume.Run((ref Steam.Cup Cell,in EffectVolume<Steam.Cup>Before,in EffectCell Here)=>Steam.Gather(ref Cell,Before,Here,Frame));
            Volume.Run(Steam.Blur,4);
            Around=Volume.Around;
            for(var Index=0;Index<Particles.Count;Index++){
                var (Serial,Value)=Particles[Index];
                Steam.Crowd(ref Value,Around);
                Particles[Index]=(Serial,Value);
            }
        }
        protected override void Bear(){
            if(this.Tick==1u){ this.Add(this.Effect.Drops,(ref Steam.Drop Value,ref EffectRandom Random,uint _)=>Steam.Fall(ref Value,this.Frame,ref Random)); }
        }
    }
    private static void AssertNear(IEnumerable<float>Wanted,IEnumerable<float>Found,float Tolerance,string Name){
        var Index=0;
        foreach(var (Cpu,Gpu) in Wanted.Zip(Found,static (Left,Right)=>(Left,Right))){
            Assert.True(MathF.Abs(Cpu-Gpu)<=Tolerance*MathF.Max(1f,MathF.Abs(Cpu)),$"{Name} の {Index}: CPU は {Cpu}、GPU は {Gpu}");
            Index++;
        }
        Assert.True(Index>0,Name+" が空です");
    }

    [Fact]public void Box(){
        {
            //いちばん長い辺を Resolution に分け、ほかの辺は、ほぼ立方体の目になる数に分ける
            var Box=EffectBox.Of(Vector3.Zero,new(3f,6f,1.5f),64,500_000)!.Value;
            Assert.Equal((32,64,16),(Box.CountR,Box.CountU,Box.CountF));
            Assert.True(Vector3.Distance(Box.Size,new(3f,6f,1.5f))<1e-5f);
            //どの数でも、割り算の誤差で減らない
            Assert.All(Enumerable.Range(4,200),static Number=>Assert.Equal(Number,EffectBox.Of(Vector3.Zero,new(4f,2f,3f),Number,int.MaxValue)!.Value.CountR));
        }
        {
            //上限を超える箱は粗くし、細長い箱も上限に収める。大きさのない箱は作らない
            foreach(var Size in new Vector3[]{ new(3f,5f,3f),new(100f,0.1f,0.1f),new(1f,1f,1f),new(50f,50f,0.01f) }){
                var Box=EffectBox.Of(Vector3.Zero,Size,1000,20_000)!.Value;
                Assert.InRange(Box.Count,64,20_000);
                Assert.True(Vector3.Distance(Box.Size,Size)<Size.Length()*1e-5f);
            }
            Assert.InRange(EffectBox.Of(Vector3.Zero,Vector3.One,1000,20_000)!.Value.Count,15_000,20_000);
            Assert.Null(EffectBox.Of(Vector3.Zero,new(1f,0f,1f),8,1000));
            Assert.Null(EffectBox.Of(Vector3.Zero,new(1f,float.NaN,1f),8,1000));
        }
    }
    [Fact]public void Read(){
        //CPU の側の読み方。番号と場所のどちらでも、箱の外は端の値になる
        var Box=EffectBox.Of(new(1f,2f,3f),new(4f,4f,4f),4,64)!.Value;
        var Around=new EffectVolume<Steam.Cup>(Box,[..Enumerable.Range(0,64).Select(Index=>new Steam.Cup{ Crowd=Index,Level=Index%4 })]);
        Assert.Equal((21,3,60),(Around[1,1,1].Crowd,Around[9,-1,0].Crowd,Around[-5,9,9].Crowd));
        Assert.Equal((1.25f,0),(Around.At(new(0.75f,2f,3f)).Level,Around.At(new(0.75f,2f,3f)).Crowd));
        Assert.Equal((0f,3f),(Around.At(new(-50f,0f,0f)).Level,Around.At(new(50f,0f,0f)).Level));
        Assert.True(Around.Contains(new(-0.99f,2f,3f))&&!Around.Contains(new(-1.01f,2f,3f)));
        var Cell=Around.CellAt(new(-0.5f,2.5f,99f));
        Assert.Equal((0,2,3),(Cell.R,Cell.U,Cell.F));
        Assert.Equal(new Vector3(-0.5f,2.5f,4.5f),Cell.Place);
    }

    [Theory,MemberData(nameof(Languages))]public void Advance(KernelLanguage Language){
        //粒が足し、格子の段が隣を読んで書き、くり返し、粒が読む。どの段でも、GPU の目と粒が CPU と同じ
        var Steam=new Steam{ Seed=31u };
        var Stage=new Stage();
        var Entity=Stage.Add(At(0f,0f,0f),Steam);
        var Cpu=new CpuSteam{ Seed=31u,Effect=Steam };
        using var Gpu=EffectGpu.Start(SteamEffect.Program,Language);
        for(var Tick=1;Tick<=13;Tick++){
            //途中で物が動いても、CPU と同じ場所を読む
            if(Tick==6){
                Stage.Move(Entity,new Logical.Vector3(0.5f,0.25f,0f));
                Cpu.Origin=new(0.5f,0.25f,0f);
            }
            var Work=Only(Stage.Frame());
            Gpu.Advance(Work);
            Cpu.Advance();
            if(Tick is not(1 or 2 or 5 or 6 or 12 or 13)){ continue; }
            var Cells=Cpu.Volume!.Cells;
            Assert.Equal(Cells.Select(static Cell=>Cell.Crowd),VolumeGpu.Sums(Gpu,Work,0,0));
            Assert.Equal(Cells.Select(static Cell=>(int)Cell.Sum),VolumeGpu.Sums(Gpu,Work,0,1));
            AssertNear(Cells.SelectMany(static Cell=>new[]{ Cell.Pair.X,Cell.Pair.Y }),VolumeGpu.Real(Gpu,Work,0,CupValues,0,Tick),1e-5f,"Pair");
            AssertNear(Cells.Select(static Cell=>Cell.Level),VolumeGpu.Real(Gpu,Work,0,CupValues,1,Tick),2e-4f,"Level");
            AssertNear(Cells.Select(static Cell=>Cell.Turns),VolumeGpu.Real(Gpu,Work,0,CupValues,2,Tick),0f,"Turns");
            // 粒が生まれるのは最初の刻みの終わりなので、足し始めるのは 2 つめの刻みからになる。
            if(Tick>1){
                Assert.Contains(Cells,static Cell=>Cell.Crowd<0);
                Assert.Contains(Cells,static Cell=>Cell.Crowd>0);
            }
            var Drops=Gpu.Particles().Select(static Item=>MemoryMarshal.Cast<uint,Steam.Drop>(Item.Words)[0]).ToArray();
            var Wanted=Cpu.Alive.OrderBy(static Item=>Item.Serial).Select(static Item=>Item.Value).ToArray();
            Assert.Equal(Wanted.Length,Drops.Length);
            Assert.Equal(Wanted.Select(static Item=>(Item.Crowd,Item.Inside)),Drops.Select(static Item=>(Item.Crowd,Item.Inside)));
            AssertNear(Wanted.Select(static Item=>Item.Felt),Drops.Select(static Item=>Item.Felt),2e-4f,"Felt");
            if(Tick>1){ Assert.Contains(Wanted,static Item=>Item.Inside==0); }
            //描く煙
            var Fog=VolumeGpu.Fog(Gpu,Work);
            var Shown=Cpu.Volume.Show(static (in Steam.Cup Cell,in EffectVolume<Steam.Cup>_,in EffectCell Here)=>Steam.Shown(Cell,Here));
            AssertNear(Shown.Select(static Item=>Item.Density),Fog.Select(static Item=>Item.X),0.002f,"Density");
            AssertNear(Shown.Select(static Item=>Item.Heat),Fog.Select(static Item=>Item.Y),0.002f,"Heat");
            AssertNear(Shown.Select(static Item=>Item.Light),Fog.Select(static Item=>Item.Z),0.002f,"Light");
        }
    }

    [Theory,MemberData(nameof(Languages))]public void ManyBoxes(KernelLanguage Language){
        //箱は、決まった数まで割り当てる。どの箱も、1 つだけ置いたときと同じになる
        var Stage=new Stage();
        var Placed=Enumerable.Range(0,5).Select(Index=>{
            var Steam=new Steam{ Seed=50u+(uint)Index,Resolution=8-Index,Drops=20+Index };
            return (Steam,Entity:Stage.Add(At(Index*10f,Index,0f),Steam));
        }).ToArray();
        using var Gpu=EffectGpu.Start(SteamEffect.Program,Language);
        EffectWork Work=null!;
        void Run(int Ticks){
            for(var Tick=0;Tick<Ticks;Tick++){ Gpu.Advance(Work=Only(Stage.Frame())); }
        }
        // 目の数は置いた物ごとに違うので、箱の持ち主が分かる。
        int SlotOf(int Which)=>Work.Ticks[^1].Boxes.Single(Item=>Item.CountR==8-Which).Slot;
        void AssertAlone(int Which,int Ticks){
            var Cpu=new CpuSteam{ Seed=Placed[Which].Steam.Seed,Effect=Placed[Which].Steam };
            for(var Tick=0;Tick<Ticks;Tick++){ Cpu.Advance(); }
            AssertNear(Cpu.Volume!.Cells.Select(static Cell=>Cell.Level),VolumeGpu.Real(Gpu,Work,SlotOf(Which),CupValues,1,Ticks),2e-4f,$"置いた物 {Which} の Level");
        }
        int[]Owners()=>[..Work.Ticks[^1].Boxes.Select(static Box=>8-Box.CountR).Order()];
        Run(5);
        Assert.Equal([0,1,2],Work.Ticks[^1].Boxes.Select(static Box=>Box.Slot).Order());
        var First=Owners();
        Assert.Equal(3,First.Distinct().Count());
        foreach(var Which in First){ AssertAlone(Which,5); }
        //箱のない物の粒は、0 を読み、どこにも足さない
        var Rows=Work.Ticks[^1].Boxes.Select(static Box=>Box.Row).ToArray();
        var Outside=Gpu.Particles().Where(Item=>!Rows.Contains(Item.Owner)).Select(static Item=>MemoryMarshal.Cast<uint,Steam.Drop>(Item.Words)[0]).ToArray();
        Assert.Equal(Placed.Index().Where(Item=>!First.Contains(Item.Index)).Sum(static Item=>Item.Item.Steam.Drops),Outside.Length);
        Assert.All(Outside,static Drop=>Assert.Equal((0f,0,0),(Drop.Felt,Drop.Crowd,Drop.Inside)));
        //消えた物の箱は、次に待っている物が、空の状態から使う
        Stage.Remove(Placed[First[1]].Entity);
        Run(3);
        Assert.Equal([0,1,2],Work.Ticks[^1].Boxes.Select(static Box=>Box.Slot).Order());
        var Next=Owners();
        Assert.Equal([First[0],First[2]],Next.Intersect(First));
        AssertAlone(First[0],8);
        AssertAlone(First[2],8);
        var Late=Assert.Single(Next.Except(First));
        Assert.All(VolumeGpu.Real(Gpu,Work,SlotOf(Late),CupValues,2,8),static Turns=>Assert.Equal(10f,Turns));
        // 置き場が空くのは、消えた次の刻みなので、新しい箱は 2 刻み分しか進んでいない。前の持ち主の値が残っていれば、同じ粒の数でも合計が違う。
        var Fresh=new CpuSteam{ Seed=Placed[Late].Steam.Seed,Effect=Placed[Late].Steam };
        for(var Tick=0;Tick<8;Tick++){
            if(Tick==6){ Fresh.Volume=null; }
            Fresh.Advance();
        }
        AssertNear(Fresh.Volume!.Cells.Select(static Cell=>Cell.Level),VolumeGpu.Real(Gpu,Work,SlotOf(Late),CupValues,1,8),2e-4f,"後から使う箱の Level");
    }
    [Fact]public void FrameRates(){
        //30、60、120 fps で、同じ時刻の格子と粒が 1 ビットも違わない
        static (float[]Level,uint[][]Drops)Run(int FramesPerSecond){
            var Stage=new Stage();
            Stage.Add(At(0f,0f,0f),new Steam{ Seed=3u });
            using var Gpu=EffectGpu.Start(SteamEffect.Program,KernelLanguage.Hlsl);
            EffectWork?Last=null;
            for(var Frame=0;Frame<24*FramesPerSecond/60;Frame++){
                foreach(var Work in Stage.Frame(FramesPerSecond)){
                    Gpu.Advance(Work);
                    if(Work.Ticks.Length>0){ Last=Work; }
                }
            }
            return (VolumeGpu.Real(Gpu,Last!,0,CupValues,1,24),[..Gpu.Particles().Select(static Item=>Item.Words)]);
        }
        var Runs=new[]{ 30,60,120 }.AsParallel().AsOrdered().Select(Run).ToArray();
        Assert.All(Runs,Item=>{
            Assert.Equal(Runs[1].Level,Item.Level);
            Assert.Equal(Runs[1].Drops,Item.Drops);
        });
        Assert.NotEqual(0f,Runs[1].Level.Max());
    }
    [Fact]public void FarFromOrigin(){
        //原点から 4000 億 km 離れても、格子は 1 ビットも違わない
        static float[]Run(Logical.Vector3 Center){
            var Stage=new Stage{ Camera=Center };
            var Entity=Stage.Add(new Transform{ Position=Center },new Steam{ Seed=3u });
            using var Gpu=EffectGpu.Start(SteamEffect.Program,KernelLanguage.Hlsl);
            EffectWork Work=null!;
            for(var Tick=0;Tick<10;Tick++){
                Stage.Move(Entity,Center+new Logical.Vector3(Tick*0.0625f,0f,0f));
                Gpu.Advance(Work=Only(Stage.Frame()));
            }
            return VolumeGpu.Real(Gpu,Work,0,CupValues,1,10);
        }
        var Distance=LogicalScalar.FromInt64(400_000_000_000_000L);
        Assert.Equal(Run(Logical.Vector3.Zero),Run(new(Distance,-Distance,Distance)));
    }
    [Fact]public void Translate_Errors(){
        //書き方の間違いは、理由を付けてビルドのときに知らせる
        static string Errors(string Volume,string Stages,string Extra=""){
            var Text=$$"""
                using System.Numerics;
                using CSharpGameEngine.Effects;
                [Effect]public struct Bad() {
                    public Vector3 Size=Vector3.One;public int Resolution=8;public float Glow;{{Extra}}
                    {{Volume}}
                    public struct Dot { public Vector3 Position;public float Age;public float Life; }
                    {{Stages}}
                }
                """;
            return KernelProblems.Of(Text,"Bad");
        }
        const string Good="[EffectVolume(Size=nameof(Size),Resolution=nameof(Resolution))]public struct Air{ public float Heat;public int Sum; }";
        const string Birth="[EffectBirth(Count=nameof(Resolution))]public static void Add(ref Dot Dot)=>Dot.Life=1f;";
        const string Fill="public static void Fill(ref Air Air)=>Air.Heat=1f;";
        const string Show="[EffectDraw]public static EffectFog Show(in Air Air)=>new(Air.Heat);";
        Assert.Equal("",Errors(Good,Fill+Show));
        Assert.Equal("",Errors(Good,Fill+Show+Birth));
        Assert.Contains("KERNEL008",Errors(Good.Replace("public int Sum;","public bool Sum;"),Fill+Show));
        Assert.Contains("KERNEL008",Errors(Good.Replace("Size=nameof(Size),",""),Fill+Show));
        Assert.Contains("'Glow'",Errors(Good.Replace("nameof(Size)","nameof(Glow)"),Fill+Show));
        Assert.Contains("KERNEL008",Errors(Good.Replace("nameof(Resolution)","nameof(Resolution),Cells=200_000_000"),Fill+Show));
        Assert.Contains("sums that particles add",Errors(Good,"public static void Fill(ref Air Air)=>Air.Sum=1;"+Show));
        Assert.Contains("EffectVolume",Errors(Good,"public static void Fill(ref Air Air,ref EffectVolume<Air>Around)=>Air.Heat=1f;"+Show));
        Assert.Contains("one particle or one cell",Errors(Good,"public static void Both(ref Air Air,ref Dot Dot)=>Air.Heat=1f;"+Birth+Show));
        Assert.Contains("[EffectBirth]",Errors(Good,"public static void Move(ref Dot Dot)=>Dot.Life=1f;"+Fill+Show));
        Assert.Contains("[EffectRepeat]",Errors(Good,"[EffectRepeat(500)]"+Fill+Show));
        Assert.Contains("[EffectRepeat]",Errors(Good,"[EffectRepeat(5)]public static void Move(ref Dot Dot)=>Dot.Age=1f;"+Birth+Show));
        Assert.Contains("EffectFog",Errors(Good,Fill+"[EffectDraw]public static EffectSprite Show(in Air Air)=>default;"));
        Assert.Contains("EffectFog",Errors(Good,Fill+Birth+"[EffectDraw]public static EffectFog Show(in Dot Dot)=>default;"));
        Assert.Contains("Color",Errors(Good,Fill+Show.Replace("[EffectDraw]","[EffectDraw(Color=nameof(Glow))]")));
        Assert.Contains("[EffectLoop]",Errors(Good,Fill+Show+"[EffectLoop(Count=nameof(Resolution),Life=nameof(Glow))]public static Dot Put(float Age)=>default;"));
        Assert.Contains("with 'ref' to add",Errors(Good,Birth+"public static void Put(ref Dot Dot,in EffectVolume<Air>Around)=>Around.Add(0,0,0,default);"+Show));
        Assert.Contains("read it with 'in'",Errors(Good,Birth+"public static void Put(ref Dot Dot,ref EffectVolume<Air>Around)=>Dot.Age=Around[0,0,0].Heat;"+Show));
    }

    private const int Side=64;
    /// <summary>線形の色が、対数で書いた色の粗さの中で同じ。</summary>
    private static void AssertColor(Vector3 Wanted,Vector4 Found,string Name){
        for(var Channel=0;Channel<3;Channel++){ Assert.True(Found[Channel]>=Wanted[Channel]*0.93f-0.003f&&Found[Channel]<=Wanted[Channel]*1.07f+0.003f,$"{Name}: {Wanted} のはずが {Found}"); }
    }
    public static TheoryData<PortableDevice>Devices=>[PortableDevice.Browser,PortableDevice.Android];
    [Theory,MemberData(nameof(Devices))]public void Draw(PortableDevice Device){
        //ブラウザーと Android の煙。真ん中を通る光線は、箱を 2 m 通る。壁があれば、その手前だけになる
        var Back=new Vector3(0.5f,0.02f,2f);
        Vector4 Middle(Slab Slab,Vector3 Place,PortableScene Scene,int X=Side/2,int Y=Side/2){
            var Stage=new Stage();
            Stage.Add(At(Place.X,Place.Y,Place.Z),Slab);
            Stage.Frame();
            var Batch=new EffectBatch([..Stage.Frame().Select(Work=>PortableRun.For(Device,Work))],null);
            return PortableRun.Run(Device,Scene,(Batch,PortableScene.Look(2f))).Image[Y*Side+X];
        }
        static float Smooth(float Part){
            Part=Math.Clamp(Part,0f,1f);
            return Part*Part*(3f-2f*Part);
        }
        // 光線は、箱の手前と奥の面の縁の薄くなる所も通るので、式でも同じ所を薄くして足す。
        static float Depth(float First,float Last,float From){
            const int Steps=4000;
            var Sum=0f;
            for(var Index=0;Index<Steps;Index++){
                var Z=First+(Last-First)*(Index+0.5f)/Steps;
                Sum+=Smooth(MathF.Min((Z-From)/2f,1f-(Z-From)/2f)/0.12f)*(Last-First)/Steps;
            }
            return Sum;
        }
        var Ambient=new Vector3(0.1f,0.2f,0.3f);
        {
            //煙が後ろを隠し、まわりの光を返す
            var Passes=MathF.Exp(-0.7f*Depth(3f,5f,3f));
            var Slab=new Slab{ Thickness=0.7f,Color=new(0.9f,0.5f,0.1f) };
            AssertColor(Back*Passes+Slab.Color*Ambient*(0.35f*(1f-Passes)),Middle(Slab,new(0f,0f,4f),new(Side,Back)),"煙");
            //箱から外れた画素は変わらない
            AssertColor(Back,Middle(Slab,new(0f,0f,4f),new(Side,Back),X:2),"箱の外");
            //手前の面までの距離は、壁の距離で切る
            var Half=MathF.Exp(-0.7f*Depth(3f,4f,3f));
            AssertColor(Back*Half+Slab.Color*Ambient*(0.35f*(1f-Half)),Middle(Slab,new(0f,0f,4f),new(Side,Back,4f,4f)),"壁");
            AssertColor(Back,Middle(Slab,new(0f,0f,4f),new(Side,Back,2f,2f)),"壁の向こう");
            //カメラが箱の中にいる
            var Inside=MathF.Exp(-0.7f*Depth(0f,1f,-1f));
            AssertColor(Back*Inside+Slab.Color*Ambient*(0.35f*(1f-Inside)),Middle(Slab,new(0f,0f,0f),new(Side,Back)),"箱の中");
        }
        {
            //炎は、煙がなくても光る
            var Lit=Middle(new(){ Thickness=0f,Heat=1f,Fire=1.5f },new(0f,0f,4f),new(Side,Vector3.Zero));
            var Sum=Vector3.Zero;
            const int Steps=4000;
            for(var Index=0;Index<Steps;Index++){
                // 縁では熱さも下がり、熱さの 2 乗で暗く、赤くなる。
                var Hot=Smooth(MathF.Min((Index+0.5f)/Steps,1f-(Index+0.5f)/Steps)/0.12f);
                Sum+=Vector3.Lerp(new(1f,0.13f,0.01f),new(1f,0.55f,0.18f),Smooth((Hot-0.15f)/0.65f))*(Hot*Hot*2f/Steps);
            }
            AssertColor(Sum*(1.5f*2f),Lit,"炎");
        }
    }
}
