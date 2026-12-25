using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Kernels;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>箱の中を流れる煙と炎。</summary>
public sealed class SmokeSpec {
    public static TheoryData<KernelLanguage>Languages=>[KernelLanguage.Hlsl,KernelLanguage.Wgsl,KernelLanguage.Glsl];
    private const float Step=1f/60f;
    /// <summary>速さ、壁、濃さ、熱さ、圧力、湧き出し。</summary>
    private static readonly (int Words,int Swaps)[]Values=[(3,2),(1,0),(1,1),(1,1),(1,0),(1,0)];
    private static readonly Vector3 Size=new(1.5f,2.5f,1.5f);
    private static readonly SmokeSource Fire=new(){ Radius=0.3f,Smoke=4f,Heat=6f,Speed=1.5f };
    private static readonly Vector3 Below=new(0f,-0.8f,0f);
    private static readonly Vector3 Sun=Vector3.Normalize(new(0.4f,0.8f,-0.3f));

    /// <summary>煙の箱と出口を置いて動かす。</summary>
    private sealed class Room:IDisposable {
        internal Stage Stage { get; }=new();
        internal EffectGpu Gpu { get; }
        internal EffectWork Work { get; private set; }=null!;
        internal Entity Box { get; }
        internal int Ticks { get; private set; }
        internal Room(in Smoke Smoke,KernelLanguage Language=KernelLanguage.Hlsl,bool HasFire=true){
            Sky.Sun=new(Sun,50000f);
            this.Box=this.Stage.Add(new(){ Position=Logical.Vector3.Zero },Smoke);
            if(HasFire){ this.Stage.Add(new(){ Position=new(Below.X,Below.Y,Below.Z) },Fire); }
            this.Gpu=EffectGpu.Start(SmokeEffect.Program,Language);
        }
        internal void Run(int Frames,int FramesPerSecond=60){
            for(var Frame=0;Frame<Frames;Frame++){
                foreach(var Work in this.Stage.Frame(FramesPerSecond)){
                    this.Gpu.Advance(Work);
                    if(Work.Ticks.Length==0){ continue; }
                    this.Work=Work;
                    this.Ticks+=Work.Ticks.Length;
                }
            }
        }
        internal float[]Read(int Which)=>VolumeGpu.Real(this.Gpu,this.Work,0,Values,Which,this.Ticks);
        internal Vector3[]Flow()=>MemoryMarshal.Cast<float,Vector3>(this.Read(0)).ToArray();
        internal EffectBox Shape(){
            var Fog=this.Work.Fogs[0];
            return new(Fog.Box.CountR,Fog.Box.CountU,Fog.Box.CountF,Vector3.Zero,Fog.Size/new Vector3(Fog.Box.CountR,Fog.Box.CountU,Fog.Box.CountF));
        }
        public void Dispose(){
            this.Gpu.Dispose();
            Sky.Sun=null;
        }
    }

    private sealed class CpuSmoke:CpuParticles<Smoke.Ember> {
        internal required Smoke Effect { get; init; }
        internal required CpuVolume<Smoke.Air>Air { get; init; }
        internal required Around Around { get; init; }
        private T Collect<T>(Func<EffectScene,EffectNear,uint[]>Gather,Func<EffectTable,T>Make){
            var Scene=new EffectScene();
            Scene.Begin(this.Around,this.Tick-1u,60);
            foreach(var Item in this.Around.Winds){ Scene.Add(in Item); }
            var Outlet=new SmokeOutlet(new(Below.X,Below.Y,Below.Z),Fire.Radius,Fire.Smoke,Fire.Heat,Vector3.UnitY*Fire.Speed);
            Scene.Put(in Outlet);
            var Light=new EffectSun(Sun,50000f);
            Scene.Put(in Light);
            return Make(new(Gather(Scene,new(default,this.Frame,this.Effect.Reach))));
        }
        protected override ref float AgeOf(ref Smoke.Ember Value)=>ref Value.Age;
        protected override float LifeOf(in Smoke.Ember Value)=>Value.Life;
        protected override void Update(ref Smoke.Ember Value,ref EffectRandom Random)=>Smoke.Ride(ref Value,this.Air.Around,this.Frame);
        protected override void Finish(List<(uint Serial,Smoke.Ember Value)>Particles){
            var (Effect,Frame,Around)=(this.Effect,this.Frame,this.Air.Around);
            foreach(ref var Cell in this.Air.Cells.AsSpan()){ Cell.Added=0; }
            foreach(var (_,Value) in Particles){ Smoke.Trail(Value,ref Around,Effect,Frame); }
            var Sources=this.Collect(static (Scene,Near)=>SmokeSources.Gather(Scene,in Near,[]),static Table=>new SmokeSources(Table));
            var Scene=this.Collect(static (Scene,Near)=>SceneSurface.Gather(Scene,in Near,[]),static Table=>new SceneSurface(Table));
            var Wind=this.Collect(static (Scene,Near)=>Effects.Wind.Gather(Scene,in Near,[]),static Table=>new Wind(Table));
            this.Air.Run((ref Smoke.Air Cell,in EffectVolume<Smoke.Air>Before,in EffectCell Here)=>Smoke.Carry(ref Cell,Before,Here,Effect,Frame,Sources,Scene,Wind));
            this.Air.Run((ref Smoke.Air Cell,in EffectVolume<Smoke.Air>Before,in EffectCell Here)=>Smoke.Curl(ref Cell,Before,Here,Effect,Frame));
            this.Air.Run(Smoke.Measure);
            this.Air.RunCheckerboard(Smoke.Relax,40);
            this.Air.Run(Smoke.Settle);
        }
        internal EffectFog[]Show(){
            var Light=this.Collect(static (Scene,Near)=>SunLight.Gather(Scene,in Near,[]),static Table=>new SunLight(Table));
            var Effect=this.Effect;
            return this.Air.Show((in Smoke.Air Cell,in EffectVolume<Smoke.Air>Around,in EffectCell Here)=>Smoke.Shown(Cell,Around,Here,Effect,Light));
        }
        protected override void Bear(){
            var Effect=this.Effect;
            var Sources=this.Collect(static (Scene,Near)=>SmokeSources.Gather(Scene,in Near,[]),static Table=>new SmokeSources(Table));
            this.Add((int)Effect.Embers/60,(ref Smoke.Ember Value,ref EffectRandom Random,uint _)=>Smoke.Spark(ref Value,Effect,Sources,ref Random));
        }
    }
    private static float Largest(IEnumerable<float>Items)=>Items.Max(MathF.Abs);
    private static void AssertNear(float[]Wanted,float[]Found,float Share,string Name){
        Assert.Equal(Wanted.Length,Found.Length);
        var Most=Largest(Wanted);
        var Worst=0;
        for(var Index=0;Index<Wanted.Length;Index++){
            Assert.True(float.IsFinite(Found[Index]),$"{Name} の {Index} が {Found[Index]}");
            if(MathF.Abs(Wanted[Index]-Found[Index])>MathF.Abs(Wanted[Worst]-Found[Worst])){ Worst=Index; }
        }
        Assert.True(Most>0f&&MathF.Abs(Wanted[Worst]-Found[Worst])<=Most*Share,$"{Name} の {Worst}: {Wanted[Worst]} のはずが {Found[Worst]}（いちばん大きい値は {Most}）");
    }

    [Theory,MemberData(nameof(Languages))]public void Advance(KernelLanguage Language){
        //出口、物、風、火の粉が全部ある箱で、GPU の目と粒が、同じ C# を CPU で動かした答えと合う
        var Around=new Around();
        Around.Pieces.Add(EffectPiece.Box(new(0.35f,0.1f,0f),new(0.3f,0.2f,0.4f),Quaternion.CreateFromYawPitchRoll(0.3f,0.1f,0.2f),new(-0.5f,0f,0f)));
        Around.Winds.Add(new(WindShape.Everywhere,Logical.Vector3.Zero,Vector3.UnitX,1f,0f,0.3f,2f));
        Tests.Stage.Surround(Around);
        try{
            var Smoke=new Smoke{ Size=Size,Resolution=16,Embers=240f,Seed=8u };
            using var Room=new Room(in Smoke,Language);
            var Cpu=new CpuSmoke{ Seed=8u,Effect=Smoke,Around=Around,Air=new(EffectBox.Of(Vector3.Zero,Size,16,520_000)!.Value) };
            for(var Tick=1;Tick<=24;Tick++){
                Room.Run(1);
                Cpu.Advance();
                if(Tick is not(1 or 2 or 24)){ continue; }
                var Cells=Cpu.Air.Cells;
                AssertNear([..Cells.SelectMany(static Cell=>new[]{ Cell.Flow.X,Cell.Flow.Y,Cell.Flow.Z })],Room.Read(0),0.004f,"速さ");
                AssertNear([..Cells.Select(static Cell=>Cell.Wall)],Room.Read(1),0.002f,"壁");
                AssertNear([..Cells.Select(static Cell=>Cell.Density)],Room.Read(2),0.004f,"濃さ");
                AssertNear([..Cells.Select(static Cell=>Cell.Heat)],Room.Read(3),0.004f,"熱さ");
                AssertNear([..Cells.Select(static Cell=>Cell.Pressure)],Room.Read(4),0.01f,"圧力");
            }
            var Embers=Room.Gpu.Particles();
            var Wanted=Cpu.Alive.OrderBy(static Item=>Item.Serial).ToArray();
            Assert.Equal(Wanted.Select(static Item=>Item.Serial),Embers.Select(static Item=>Item.Serial));
            Assert.InRange(Embers.Length,40,100);
            foreach(var (Cpu2,Gpu) in Wanted.Zip(Embers)){ Assert.True(Vector3.Distance(Cpu2.Value.Position,MemoryMarshal.Cast<uint,Smoke.Ember>(Gpu.Words)[0].Position)<0.004f); }
            Assert.Contains(Cpu.Air.Cells,static Cell=>Cell.Added>0);
            Assert.Contains(Cpu.Air.Cells,static Cell=>Cell.Wall==1f);
            //描く煙
            var Fog=VolumeGpu.Fog(Room.Gpu,Room.Work);
            var Shown=Cpu.Show();
            AssertNear([..Shown.Select(static Item=>Item.Density)],[..Fog.Select(static Item=>Item.X)],0.005f,"描く濃さ");
            AssertNear([..Shown.Select(static Item=>Item.Light)],[..Fog.Select(static Item=>Item.Z)],0.02f,"光");
            Assert.InRange(Shown.Min(static Item=>Item.Light),0f,0.8f);
        }finally{ Tests.Stage.Surround(null); }
    }

    private static unsafe GasReference Reference(EffectBox Box,in Smoke Smoke){
        var Values=new GasReference.Settings{
            SizeAndStep=new(Box.Size,Step),Motion=new(Smoke.Buoyancy,Smoke.SmokeWeight,Smoke.Swirl,Smoke.Fading),Look=new(Smoke.Color,Smoke.Thickness),
            Fire=new(Smoke.FireBrightness,Smoke.Cooling,0f,0f),Sun=new(Sun,0f),
            First=new(){ PositionAndRadius=new(Below/Box.Size+new Vector3(0.5f),Fire.Radius/Box.Size.Y),Amounts=new(Fire.Smoke,Fire.Heat,0f,0f),Velocity=new(0f,Fire.Speed,0f,0f) }
        };
        (Values.Cells[0],Values.Cells[1],Values.Cells[2],Values.Cells[3])=((uint)Box.CountR,(uint)Box.CountU,(uint)Box.CountF,1u);
        return new(Values);
    }
    /// <summary>目ごとの湧き出し。床は空気を通さず、ほかの面では外と同じ流れが続く。端の目は、式が決めごとで変わるので数えない。</summary>
    private static float[]Spread(EffectBox Box,Vector3[]Flow){
        var Result=new List<float>();
        Vector3 At(int R,int U,int F)=>Flow[R+Box.CountR*(U+Box.CountU*F)];
        for(var F=1;F<Box.CountF-1;F++){
            for(var U=1;U<Box.CountU-1;U++){
                for(var R=1;R<Box.CountR-1;R++){
                    Result.Add((At(R+1,U,F).X-At(R-1,U,F).X)/(2f*Box.Meters.X)+(At(R,U+1,F).Y-At(R,U-1,F).Y)/(2f*Box.Meters.Y)+(At(R,U,F+1).Z-At(R,U,F-1).Z)/(2f*Box.Meters.Z));
                }
            }
        }
        return [..Result];
    }
    private static float Rms(IEnumerable<float>Items)=>MathF.Sqrt(Items.Average(static Item=>Item*Item));

    [Fact]public void SameAsGasVolume(){
        //前からある GasVolume のシェーダーと、同じ設定で 1 秒動かす。目ごとの速さ、煙、熱、光が合い、残った湧き出しも増えない
        var Smoke=new Smoke{ Size=Size,Resolution=40,Embers=0f };
        using var Room=new Room(in Smoke);
        Room.Run(1);
        var Box=Room.Shape();
        Assert.Equal((24,40,24),(Box.CountR,Box.CountU,Box.CountF));
        using var Old=Reference(Box,in Smoke);
        Old.Advance();
        for(var Tick=2;Tick<=60;Tick++){
            Room.Run(1);
            Old.Advance();
        }
        var Flow=Room.Flow();
        Assert.InRange(Flow.Max(static Item=>Item.Length()),1f,20f);
        var OldFlow=Old.Flow();
        var Apart=Rms(Flow.Zip(OldFlow,static (New,Old)=>Vector3.Distance(New,Old)))/Rms(OldFlow.Select(static Item=>Item.Length()));
        Assert.True(Apart<0.01f,$"速さの差は {Apart:P2}");
        var Gas=Old.Gas();
        var Smokes=Rms(Room.Read(2).Zip(Gas,static (New,Old)=>New-Old.X))/Rms(Gas.Select(static Item=>Item.X));
        Assert.True(Smokes<0.01f,$"煙の差は {Smokes:P2}");
        var Heats=Rms(Room.Read(3).Zip(Gas,static (New,Old)=>New-Old.Y))/Rms(Gas.Select(static Item=>Item.Y));
        Assert.True(Heats<0.01f,$"熱の差は {Heats:P2}");
        var Light=Rms(VolumeGpu.Fog(Room.Gpu,Room.Work).Zip(Old.Shown(),static (New,Old)=>New.Z-Old.Z));
        Assert.True(Light<0.01f,$"光の差は {Light}");
        //圧力を解いた後の湧き出し
        var (Left,OldLeft)=(Rms(Spread(Box,Flow)),Rms(Spread(Box,OldFlow)));
        Assert.True(Left<=OldLeft*1.01f,$"残った湧き出しは {Left}、前は {OldLeft}");
    }
    [Fact]public void Settle(){
        //GPU が圧力を解いた後の湧き出しが、CPU で解いた答えと合い、解く前より減っている
        var Smoke=new Smoke{ Size=Size,Resolution=16,Embers=0f };
        using var Room=new Room(in Smoke);
        var Cpu=new CpuSmoke{ Seed=1u,Effect=Smoke,Around=new(),Air=new(EffectBox.Of(Vector3.Zero,Size,16,520_000)!.Value) };
        for(var Tick=0;Tick<40;Tick++){
            Room.Run(1);
            Cpu.Advance();
        }
        var Box=Cpu.Air.Box;
        var Wanted=Rms(Spread(Box,[..Cpu.Air.Cells.Select(static Cell=>Cell.Flow)]));
        var Found=Rms(Spread(Box,Room.Flow()));
        Assert.InRange(Found,Wanted*0.99f,Wanted*1.01f);
        //湧き出しは、圧力を解く前に求めて残してある
        var Before=Rms(Room.Read(5));
        Assert.True(Found<Before*0.8f,$"解く前は {Before}、解いた後は {Found}");
    }
    [Fact]public void FrameRates(){
        //30、60、120 fps で、同じ時刻の空気、煙の合計、火の粉が 1 ビットも違わない
        static (float[]Flow,float[]Density,uint[][]Embers)Run(int FramesPerSecond){
            var Smoke=new Smoke{ Size=Size,Resolution=20,Seed=4u };
            using var Room=new Room(in Smoke);
            Room.Run(60*FramesPerSecond/60,FramesPerSecond);
            Assert.Equal(60,Room.Ticks);
            return (Room.Read(0),Room.Read(2),[..Room.Gpu.Particles().Select(static Item=>Item.Words)]);
        }
        var Runs=new[]{ 30,60,120 }.AsParallel().AsOrdered().Select(Run).ToArray();
        Assert.True(Runs[1].Density.Sum()>10f&&Runs[1].Embers.Length>10);
        Assert.All(Runs,Item=>{
            Assert.Equal(Runs[1].Flow,Item.Flow);
            Assert.Equal(Runs[1].Density,Item.Density);
            Assert.Equal(Runs[1].Embers,Item.Embers);
        });
    }
    [Fact]public void Move(){
        //箱を動かしても、出た煙は世界の同じ場所に残る。1 刻みにちょうど 1 目ずつ動かし、目の間を補う誤差を入れない
        const float Stride=0.0625f;
        static Vector3 Middle(bool Moves){
            var Smoke=new Smoke{ Size=new(4f,2.5f,1.5f),Resolution=64,Embers=0f,Fading=0f };
            using var Room=new Room(in Smoke);
            Room.Run(20);
            for(var Tick=1;Tick<=20;Tick++){
                if(Moves){ Room.Stage.Move(Room.Box,new Logical.Vector3(Tick*Stride,0f,0f)); }
                Room.Run(1);
            }
            var Box=Room.Shape();
            var Density=Room.Read(2);
            var Sum=Vector3.Zero;
            var Center=Vector3.Zero;
            if(Moves){ Center.X=20*Stride; }
            for(var Index=0;Index<Density.Length;Index++){ Sum+=(Center+Box.Cell(Index%Box.CountR,Index/Box.CountR%Box.CountU,Index/(Box.CountR*Box.CountU)).Place)*Density[Index]; }
            return Sum/Density.Sum();
        }
        var (Still,Moved)=(Middle(false),Middle(true));
        Assert.True(Vector3.Distance(Still,Moved)<0.01f,$"止まった箱では {Still}、動いた箱では {Moved}");
    }
    [Fact]public void Embers(){
        {
            //火の粉は、上がる空気に乗る。空気がなければ、出た所に残る
            float Height(bool HasBuoyancy){
                var Smoke=new Smoke{ Size=Size,Resolution=20,Embers=120f,Seed=6u,Buoyancy=0f };
                if(HasBuoyancy){ Smoke.Buoyancy=9f; }
                using var Room=new Room(in Smoke);
                Room.Run(60);
                return Room.Gpu.Particles().Average(static Item=>MemoryMarshal.Cast<uint,Smoke.Ember>(Item.Words)[0].Position.Y);
            }
            Assert.True(Height(true)>Height(false)+0.2f);
        }
        {
            //火の粉が残した煙は、足した量の合計になる
            var Smoke=new Smoke{ Size=Size,Resolution=20,Embers=600f,Seed=6u,Fading=0f };
            float Total(float Left){
                using var Room=new Room(Smoke with{ EmberSmoke=Left });
                Room.Run(10);
                return Room.Read(2).Sum();
            }
            var (Without,With)=(Total(0f),Total(6f));
            Assert.InRange(With-Without,1f,50f);
        }
    }
}
