using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Kernels;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>粒どうしが押し合う水。</summary>
public sealed class LiquidSpec {
    public static TheoryData<KernelLanguage>Languages=>[KernelLanguage.Hlsl,KernelLanguage.Wgsl,KernelLanguage.Glsl];
    private const int Grain=4096;
    /// <summary>速さ、物の速さ、物までの距離、水の量、入れる広さ、水か、圧力、湧き出し。</summary>
    private static readonly (int Words,int Swaps)[]Values=[(3,1),(3,0),(1,0),(1,0),(1,0),(1,0),(1,0),(1,0)];
    private static readonly LiquidSource Tap=new(){ Radius=0.06f,Speed=-1f };

    /// <summary>底の高さが <paramref name="Floor"/> の、上の開いた器。横幅は、内側の寸法で決める。</summary>
    internal static Around Vessel(Vector2 Inside,float Floor,float Turn=0f){
        const float Half=0.15f;
        const float Tall=0.6f;
        var Around=new Around();
        var Facing=Quaternion.CreateFromAxisAngle(Vector3.UnitY,Turn);
        void Add(Vector3 Center,Vector3 Size)=>Around.Pieces.Add(EffectPiece.Box(Vector3.Transform(Center,Facing),Size,Facing,Vector3.Zero));
        Add(new(0f,Floor-Half,0f),new(Inside.X*0.5f+Half*2f,Half,Inside.Y*0.5f+Half*2f));
        foreach(var Side in new[]{ -1f,1f }){
            Add(new(Side*(Inside.X*0.5f+Half),Floor+Tall,0f),new(Half,Tall,Inside.Y*0.5f+Half*2f));
            Add(new(0f,Floor+Tall,Side*(Inside.Y*0.5f+Half)),new(Inside.X*0.5f+Half*2f,Tall,Half));
        }
        return Around;
    }

    /// <summary>水の箱を置いて動かす。</summary>
    internal sealed class Tank:IDisposable {
        internal Stage Stage { get; }=new();
        internal EffectGpu Gpu { get; }
        internal EffectWork Work { get; private set; }=null!;
        internal int Ticks { get; private set; }
        internal Entity Tap { get; }
        internal Tank(in Liquid Liquid,Around Around,KernelLanguage Language=KernelLanguage.Hlsl){
            Stage.Surround(Around);
            this.Stage.Add(new(){ Position=Logical.Vector3.Zero },Liquid);
            if(Liquid.Pouring>0f){ this.Tap=this.Stage.Add(new(){ Position=new(0f,0.3f,0f) },LiquidSpec.Tap); }
            this.Gpu=EffectGpu.Start(LiquidEffect.Program,Language);
        }
        internal void Run(int Frames){
            for(var Frame=0;Frame<Frames;Frame++){
                foreach(var Work in this.Stage.Frame(60)){
                    this.Gpu.Advance(Work);
                    if(Work.Ticks.Length==0){ continue; }
                    this.Work=Work;
                    this.Ticks+=Work.Ticks.Length;
                }
            }
        }
        internal float[]Read(int Which)=>VolumeGpu.Real(this.Gpu,this.Work,0,Values,Which,this.Ticks);
        internal int[]Sums(int Which)=>VolumeGpu.Sums(this.Gpu,this.Work,0,Which);
        internal Liquid.Drop[]Drops()=>[..this.Gpu.Particles().Select(static Item=>MemoryMarshal.Cast<uint,Liquid.Drop>(Item.Words)[0])];
        public void Dispose(){
            this.Gpu.Dispose();
            Stage.Surround(null);
        }
    }
    /// <summary>器の内側の列ごとに、水の量が半分になる高さを探して、平均する。</summary>
    internal static float Height(Tank Tank,in Liquid Liquid,Vector2 Inside,float Floor,float Turn=0f){
        var Box=EffectBox.Of(Vector3.Zero,Liquid.Size,Liquid.Resolution,262_144)!.Value;
        var (Fill,Room)=(Tank.Read(3),Tank.Read(4));
        var Back=Quaternion.CreateFromAxisAngle(Vector3.UnitY,-Turn);
        var Sum=0f;
        var Count=0;
        for(var F=0;F<Box.CountF;F++){
            for(var R=0;R<Box.CountR;R++){
                var Place=Vector3.Transform(Box.Cell(R,0,F).Place,Back);
                if(MathF.Abs(Place.X)>Inside.X*0.5f-Box.Meters.X||MathF.Abs(Place.Z)>Inside.Y*0.5f-Box.Meters.Z){ continue; }
                float Share(int U){
                    var At=R+Box.CountR*(U+Box.CountU*F);
                    return Fill[At]/MathF.Max(Room[At],0.05f);
                }
                Count++;
                for(var U=Box.CountU-1;U>0;U--){
                    var (Above,Under)=(Share(U),Share(U-1));
                    if(Under<0.5f){ continue; }
                    Sum+=Box.Cell(R,U-1,F).Place.Y+(Under-0.5f)/MathF.Max(Under-Above,1e-6f)*Box.Meters.Y-Floor;
                    break;
                }
            }
        }
        Assert.True(Count>20);
        return Sum/Count;
    }

    private sealed class CpuLiquid:CpuParticles<Liquid.Drop> {
        internal required Liquid Effect { get; init; }
        internal required CpuVolume<Liquid.Pool>Pool { get; init; }
        internal required Around Around { get; init; }
        private T Collect<T>(Func<EffectScene,EffectNear,uint[]>Gather,Func<EffectTable,T>Make){
            var Scene=new EffectScene();
            Scene.Begin(this.Around,this.Tick-1u,60);
            var Outlet=new LiquidOutlet(new(0f,0.3f,0f),Tap.Radius,Vector3.UnitY*Tap.Speed);
            Scene.Put(in Outlet);
            return Make(new(Gather(Scene,new(default,this.Frame,this.Effect.Reach))));
        }
        protected override ref float AgeOf(ref Liquid.Drop Value)=>ref Value.Age;
        protected override float LifeOf(in Liquid.Drop Value)=>Value.Life;
        protected override void Update(ref Liquid.Drop Value,ref EffectRandom Random){ }
        protected override void Finish(List<(uint Serial,Liquid.Drop Value)>Particles){
            var (Effect,Frame,Around)=(this.Effect,this.Frame,this.Pool.Around);
            foreach(ref var Cell in this.Pool.Cells.AsSpan()){ (Cell.WeightR,Cell.WeightU,Cell.WeightF,Cell.PushR,Cell.PushU,Cell.PushF,Cell.Drops)=(0,0,0,0,0,0,0); }
            foreach(var (_,Value) in Particles){ Liquid.Give(Value,ref Around); }
            var Scene=this.Collect(static (Scene,Near)=>SceneSurface.Gather(Scene,in Near,[]),static Table=>new SceneSurface(Table));
            this.Pool.Run((ref Liquid.Pool Cell,in EffectVolume<Liquid.Pool>_,in EffectCell Here)=>Liquid.Blend(ref Cell,Here,Effect,Frame,Scene));
            this.Pool.Run((ref Liquid.Pool Cell,in EffectVolume<Liquid.Pool>Before,in EffectCell Here)=>Liquid.Measure(ref Cell,Before,Here,Effect,Frame));
            this.Pool.RunCheckerboard(Liquid.Relax,40);
            this.Pool.Run(Liquid.Settle);
            Around=this.Pool.Around;
            for(var Index=0;Index<Particles.Count;Index++){
                var (Serial,Value)=Particles[Index];
                Liquid.Take(ref Value,Around,Effect,Frame,Scene);
                Particles[Index]=(Serial,Value);
            }
        }
        protected override void Bear(){
            var (Effect,Frame)=(this.Effect,this.Frame);
            if(this.Tick==1u){ this.Add(Effect.Filling,(ref Liquid.Drop Value,ref EffectRandom Random,uint Serial)=>Liquid.Fill(ref Value,Effect,Frame,Serial,ref Random)); }
            var Sources=this.Collect(static (Scene,Near)=>LiquidSources.Gather(Scene,in Near,[]),static Table=>new LiquidSources(Table));
            this.Add((int)Effect.Pouring/60,(ref Liquid.Drop Value,ref EffectRandom Random,uint _)=>Liquid.Pour(ref Value,Frame,Sources,ref Random));
        }
    }
    /// <param name="Rounding">目ごとに、丸めの違いとして余計に許す差。</param>
    private static void AssertNear(float[]Wanted,float[]Found,float Share,string Name,Func<int,float>?Rounding=null){
        Assert.Equal(Wanted.Length,Found.Length);
        var Most=Wanted.Max(MathF.Abs);
        float Over(int Index){
            var Away=MathF.Abs(Wanted[Index]-Found[Index]);
            if(Rounding!=null){ Away-=Rounding(Index); }
            return Away;
        }
        var Worst=Enumerable.Range(0,Wanted.Length).MaxBy(Over);
        Assert.True(Most>0f&&Over(Worst)<=Most*Share,$"{Name} の {Worst}: {Wanted[Worst]} のはずが {Found[Worst]}（いちばん大きい値は {Most}）");
    }

    [Theory,MemberData(nameof(Languages))]public void Advance(KernelLanguage Language){
        //器に入れた水へ注ぐ。GPU の目と粒が、同じ C# を CPU で動かした答えと合う
        var Inside=new Vector2(0.5f,0.4f);
        var Around=Vessel(Inside,-0.31f,0.3f);
        var Liquid=new Liquid{ Size=new(0.8f),Resolution=16,DropSize=0.025f,Filling=2000,FillAt=new(0f,-0.3f,0f),FillSize=Inside*0.8f,Pouring=1200f,Seed=8u };
        using var Tank=new Tank(in Liquid,Around,Language);
        var Cpu=new CpuLiquid{ Seed=8u,Effect=Liquid,Around=Around,Pool=new(EffectBox.Of(Vector3.Zero,Liquid.Size,16,262_144)!.Value) };
        for(var Tick=1;Tick<=8;Tick++){
            Tank.Run(1);
            Cpu.Advance();
            if(Tick is not(2 or 8)){ continue; }
            var Cells=Cpu.Pool.Cells;
            AssertNear([..Cells.Select(static Cell=>Cell.Gap)],Tank.Read(2),0.002f,"物までの距離");
            AssertNear([..Cells.Select(static Cell=>Cell.Fill)],Tank.Read(3),0.01f,"水の量");
            AssertNear([..Cells.Select(static Cell=>Cell.Room)],Tank.Read(4),0.002f,"入れる広さ");
            //速さは、整数に丸めた勢い ÷ 重さ。GPU と CPU で丸めが 1 違うだけで、粒のごく一部しか届かない軽い面の速さは大きく変わる。その分だけ余計に許す
            var Speeds=Cells.SelectMany(static Cell=>new[]{ Cell.Flow.X,Cell.Flow.Y,Cell.Flow.Z }).ToArray();
            var Weights=Cells.SelectMany(static Cell=>new[]{ Cell.WeightR,Cell.WeightU,Cell.WeightF }).ToArray();
            AssertNear(Speeds,Tank.Read(0),0.02f,"速さ",Index=>(1f+MathF.Abs(Speeds[Index]))/Math.Max(Weights[Index],1)*Math.Sign(Weights[Index]));
        }
        var Wanted=Cpu.Alive.OrderBy(static Item=>Item.Serial).Select(static Item=>Item.Value).ToArray();
        var Found=Tank.Drops();
        Assert.Equal(2000+20*8,Found.Length);
        Assert.Equal(Wanted.Length,Found.Length);
        for(var Index=0;Index<Wanted.Length;Index++){ Assert.True(Vector3.Distance(Wanted[Index].Position,Found[Index].Position)<0.004f); }
    }
    [Theory,MemberData(nameof(Languages))]public void Give(KernelLanguage Language){
        //粒が面へ足した重さの合計は、粒の重さの合計と完全に合う。粒は、どれも箱の端から 1 目より離れている
        var Inside=new Vector2(0.5f,0.4f);
        var Liquid=new Liquid{ Size=new(0.8f),Resolution=16,DropSize=0.02f,Filling=5000,FillAt=new(0f,-0.3f,0f),FillSize=Inside*0.9f,Pouring=0f,Seed=3u };
        using var Tank=new Tank(in Liquid,Vessel(Inside,-0.31f),Language);
        for(var Turn=0;Turn<4;Turn++){
            Tank.Run(10);
            Assert.Equal(5000,Tank.Drops().Length);
            for(var Which=0;Which<3;Which++){ Assert.Equal(5000L*Grain,Tank.Sums(Which).Sum(static Item=>(long)Item)); }
            Assert.Equal(5000,Tank.Sums(6).Sum());
        }
    }

    private static void AssertInside(Liquid.Drop[]Drops,Vector2 Inside,float Floor,float Turn){
        const float Slack=0.001f;
        var Back=Quaternion.CreateFromAxisAngle(Vector3.UnitY,-Turn);
        foreach(var Drop in Drops){
            var Place=Vector3.Transform(Drop.Position,Back);
            Assert.True(MathF.Abs(Place.X)<=Inside.X*0.5f+Slack&&MathF.Abs(Place.Z)<=Inside.Y*0.5f+Slack&&Place.Y>=Floor-Slack,$"器の外にある粒: {Place}");
        }
    }

    public static TheoryData<float,float>Vessels=>new(){ { -0.35f,0f },{ -0.334f,0f },{ -0.34f,0.5f } };
    [Theory,MemberData(nameof(Vessels))]public void Settle(float Floor,float Turn){
        //入れた水は、落ち着いた後も体積を保つ。底が目の境目に合わない器でも、斜めに置いた器でも同じ
        var Inside=new Vector2(0.5f,0.4f);
        const int Count=3000;
        var Liquid=new Liquid{ Size=new(0.8f),Resolution=24,DropSize=0.02f,Filling=Count,FillAt=new(0f,Floor+0.02f,0f),FillSize=new(0.34f,0.26f),Pouring=0f,Seed=5u };
        using var Tank=new Tank(in Liquid,Vessel(Inside,Floor,Turn));
        Tank.Run(360);
        var Drops=Tank.Drops();
        //はねて縁を越える水は、ごくわずか。残りは、壁にも底にも入り込まない
        Assert.InRange(Drops.Length,Count*99/100,Count);
        AssertInside(Drops,Inside,Floor,Turn);
        var Wanted=Drops.Length*0.02f*0.02f*0.02f/(Inside.X*Inside.Y);
        var Found=Height(Tank,in Liquid,Inside,Floor,Turn);
        Assert.True(MathF.Abs(Found/Wanted-1f)<0.05f,$"高さは {Found}、体積の式では {Wanted}");
        //水面は平らで、水は静まっている
        var Speed=Drops.Average(static Item=>Item.Velocity.Length());
        Assert.True(Speed<0.1f,$"平均の速さは {Speed}");
    }
    [Fact]public void Pour(){
        //注いだ水も、体積の式どおりの高さになる。箱の外へは漏れない
        var Inside=new Vector2(0.5f,0.4f);
        const float Floor=-0.34f;
        var Liquid=new Liquid{ Size=new(0.8f),Resolution=24,DropSize=0.02f,Pouring=3000f,Seed=5u };
        using var Tank=new Tank(in Liquid,Vessel(Inside,Floor));
        Tank.Run(150);
        Tank.Stage.Remove(Tank.Tap);
        Tank.Run(240);
        var Drops=Tank.Drops();
        Assert.InRange(Drops.Length,7425,7500);
        AssertInside(Drops,Inside,Floor,0f);
        var Wanted=Drops.Length*0.02f*0.02f*0.02f/(Inside.X*Inside.Y);
        var Found=Height(Tank,in Liquid,Inside,Floor);
        Assert.True(MathF.Abs(Found/Wanted-1f)<0.05f,$"高さは {Found}、体積の式では {Wanted}");
    }

    public static TheoryData<PortableDevice>Devices=>[PortableDevice.Browser,PortableDevice.Android];
    [Theory,MemberData(nameof(Devices))]public void Draw(PortableDevice Device){
        //ブラウザーと Android の水。真ん中を通る光線は、水面にまっすぐ当たる。光は水面に沿う向きから来るので、まわりの光だけが見える
        const int Side=64;
        var (Back,Ambient)=(new Vector3(0.5f,0.02f,2f),new Vector3(0.1f,0.2f,0.3f));
        var Color=new Vector3(0.9f,0.5f,0.1f);
        void Check(string Name,Vector3 Wanted,float Level,float Away,float Wall=float.PositiveInfinity){
            var Stage=new Stage();
            Stage.Add(new(){ Position=new(0f,0f,LogicalScalar.FromSingle(Away)) },new Tub{ Level=Level,Color=Color,Murk=0.7f });
            Stage.Frame();
            var Batch=new EffectBatch([..Stage.Frame().Select(Work=>PortableRun.For(Device,Work))],null);
            var Found=PortableRun.Run(Device,new(Side,Back,Wall,Wall),(Batch,PortableScene.Look(2f))).Image[Side/2*Side+Side/2];
            for(var Channel=0;Channel<3;Channel++){ Assert.True(MathF.Abs(Found[Channel]-Wanted[Channel])<=Wanted[Channel]*0.07f+0.003f,$"{Name}: {Wanted} のはずが {Found}"); }
        }
        Vector3 Water(float Depth,float Mirror){
            var Passes=MathF.Exp(-0.7f*Depth);
            return (Back*Passes+Color*Ambient*(1f-Passes))*(1f-Mirror)+Ambient*Mirror;
        }
        Check("水",Water(1.5f,0.02f),-0.5f,4f);
        Check("水のない箱",Back,2f,4f);
        Check("水の中の壁",Water(0.5f,0.02f),-0.5f,4f,4f);
        Check("水の手前の壁",Back,-0.5f,4f,3.3f);
        //カメラが水の中にいる
        Check("水の中",Water(1f,0f),-2f,0f);
        {
            //黒い水の前では、水面に映る光だけが見える。まっすぐ見ると、まわりの光の 2 % が返る
            var Bright=new Vector3(10f,20f,30f);
            var Stage=new Stage();
            Stage.Add(new(){ Position=new(0f,0f,LogicalScalar.FromSingle(4f)) },new Tub{ Level=-0.5f,Color=Vector3.Zero,Murk=20f });
            Stage.Frame();
            var Batch=new EffectBatch([..Stage.Frame().Select(Work=>PortableRun.For(Device,Work))],null);
            var Found=PortableRun.Run(Device,new(Side,Back),(Batch,PortableScene.Look(2f) with{ Ambient=Bright })).Image[Side/2*Side+Side/2];
            for(var Channel=0;Channel<3;Channel++){ Assert.InRange(Found[Channel],Bright[Channel]*0.02f*0.93f,Bright[Channel]*0.02f*1.07f); }
        }
    }
}
