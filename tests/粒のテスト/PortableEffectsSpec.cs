using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>ブラウザーと Android の実行役を、製品のファイルのまま動かし、CPU の答えと比べる。</summary>
public sealed class PortableEffectsSpec {
    private const int Side=64;
    public static TheoryData<PortableDevice>Devices=>[PortableDevice.Browser,PortableDevice.Android];
    public static TheoryData<PortableDevice>AllDevices=>[..Enum.GetValues<PortableDevice>()];

    private static Transform At(float X,float Y,float Z)=>new(){ Position=new(X,Y,Z) };
    private static void AssertSame<T>(CpuParticles<T>Cpu,Particle[]Found) where T:unmanaged {
        var Wanted=Cpu.Alive.OrderBy(static Item=>Item.Serial).ToArray();
        Assert.Equal(Wanted.Select(static Item=>Item.Serial),Found.Select(static Item=>Item.Serial));
        for(var Index=0;Index<Wanted.Length;Index++){
            var Values=MemoryMarshal.Cast<T,float>(MemoryMarshal.CreateReadOnlySpan(ref Wanted[Index].Value,1));
            for(var Word=0;Word<Values.Length;Word++){ Assert.True(MathF.Abs(Values[Word]-Found[Index].Float(Word))<=0.002f*MathF.Max(1f,MathF.Abs(Values[Word])),$"粒 {Wanted[Index].Serial} の語 {Word}: CPU は {Values[Word]}、GPU は {Found[Index].Float(Word)}"); }
        }
    }

    [Theory,MemberData(nameof(Devices))]public void Record(PortableDevice Device){
        {
            //続けて生まれ、床ではね返り、寿命で消える
            var Stage=new Stage();
            var Fountain=new Fountain{ Seed=77u };
            Stage.Add(At(0f,0f,0f),Fountain);
            var Cpu=new CpuFountain{ Seed=77u,Effect=Fountain };
            var Works=Enumerable.Range(0,60).Select(_=>{
                Cpu.Advance();
                return PortableRun.For(Device,Assert.Single(Stage.Frame()));
            }).ToArray();
            var Shown=Assert.Single(PortableRun.Run(Device,new(8,Vector3.Zero),[..Works.Select(static Work=>((EffectBatch?)new([Work],null),PortableScene.Look()))]).Shown);
            Assert.InRange(Cpu.Alive.Count,300,700);
            AssertSame(Cpu,PortableRun.Particles(Works[0].Program,Works,Shown.Data));
            Assert.Equal(Cpu.Alive.Count,Shown.Sprites().Length);
        }
        {
            //出来事から生まれ、格子で混み具合を数え、奥から並べて描く
            var Stage=new Stage();
            var Puff=new Puff();
            var Breeze=new Breeze{ Speed=new(1f,0f,0.5f) };
            var Entity=Stage.Add(At(1f,1f,5f),Puff,Breeze);
            Stage.Add(new Striker{ Every=7ul,Place=new(1f,0f,4f),Normal=Vector3.UnitY,Power=2f });
            var Cpu=new CpuPuff{ Seed=((uint)Entity.Index*2654435761u^(uint)Entity.Generation)|1u,Effect=Puff,Breeze=Breeze };
            var Works=Enumerable.Range(0,40).Select(Tick=>{
                if(Tick%7==0){ Cpu.Hits.Add(new(){ Place=new(0f,-1f,-1f),Normal=Vector3.UnitY,Power=2f }); }
                Cpu.Advance();
                return PortableRun.For(Device,Assert.Single(Stage.Frame()));
            }).ToArray();
            var Shown=PortableRun.Run(Device,new(8,Vector3.Zero),[..Works.Select(static Work=>((EffectBatch?)new([Work],null),PortableScene.Look()))]).Shown;
            Assert.InRange(Cpu.Alive.Count,100,360);
            AssertSame(Cpu,PortableRun.Particles(Works[0].Program,Works,Shown[0].Data));
            var Sprites=Shown[0].Sprites();
            Assert.Equal(Cpu.Alive.Count,Sprites.Length);
            for(var Index=1;Index<Sprites.Length;Index++){ Assert.True(Sprites[Index].Position.Length()<=Sprites[Index-1].Position.Length()+0.005f); }
        }
    }

    private static EffectBatch Of(PortableDevice Device,Stage Stage,int FramesPerSecond=60)=>new([..Stage.Frame(FramesPerSecond).Select(Work=>PortableRun.For(Device,Work))],null);
    /// <summary>場面の色が書かれるときの、いちばん粗い刻み（RGBA8 の対数）に合わせた、比べ方の幅。</summary>
    private static void AssertNear(Vector3 Wanted,Vector4 Found){
        for(var Channel=0;Channel<3;Channel++){ Assert.InRange(Found[Channel],Wanted[Channel]*0.93f-0.002f,Wanted[Channel]*1.07f+0.002f); }
    }
    /// <summary>画素の真ん中を通る光線が、+Z の先の距離 <paramref name="Z"/> の板に当たる所。</summary>
    private static Vector2 On(int X,int Y,float Z)=>new((X+0.5f)/Side*2f*Z-Z,Z-(Y+0.5f)/Side*2f*Z);
    /// <summary>描き方の式を、試験の側で書いた物。</summary>
    private static float GlowAt(Vector2 Place,float Size,float Z){
        var Falloff=MathF.Max(1f-(Place/(Size*0.5f)).LengthSquared(),0f);
        return Falloff*Falloff*Math.Clamp(new Vector3(Place,Z).Length()/Size*2f-0.3f,0f,1f);
    }

    [Theory,MemberData(nameof(AllDevices))]public void Draw(PortableDevice Device){
        var Back=new Vector3(0.5f,0.02f,2f);
        {
            //光は、対数で書いた場面の色に、線形で足される。壁の向こうの粒は出ない
            var Stage=new Stage();
            Stage.Add(At(0f,0f,4f),new Lamp{ Size=6f,Color=new(3f,1f,0.25f) });
            Stage.Frame();
            var Image=PortableRun.Run(Device,new(Side,Back,Left:2f),(Of(Device,Stage),PortableScene.Look(2f))).Image;
            var Lit=0;
            for(var Index=0;Index<Image.Length;Index++){
                var (X,Y)=(Index%Side,Index/Side);
                var Share=0f;
                if(X>=Side/2){ Share=GlowAt(On(X,Y,4f),6f,4f)*2f; }
                AssertNear(Back+new Vector3(3f,1f,0.25f)*Share,Image[Index]);
                if(Share>0.1f){ Lit++; }
            }
            Assert.InRange(Lit,300,1500);
        }
        {
            //粒が 1 つもなければ、絵は 1 ビットも変わらない
            var Empty=PortableRun.Run(Device,new(Side,Back),(null,PortableScene.Look())).Image;
            var Stage=new Stage();
            Stage.Add(At(0f,0f,-4f),new Lamp());
            Stage.Frame();
            Assert.Equal(Empty,PortableRun.Run(Device,new(Side,Back),(Of(Device,Stage),PortableScene.Look())).Image);
        }
        {
            //手前の煙が、奥の光を隠す。奥の煙は、手前の光を隠さない
            Vector4 Middle(float Cloud,float Lamp){
                var Stage=new Stage();
                Stage.Add(At(0f,0f,Cloud),new Cloud{ Size=10f,Color=Vector3.Zero });
                Stage.Add(At(0f,0f,Lamp),new Lamp{ Size=4f,Color=new(5f) });
                Stage.Frame();
                var Batch=Of(Device,Stage);
                Assert.Equal(2,Batch.Works.Length);
                return PortableRun.Run(Device,new(Side,Back),(Batch,PortableScene.Look())).Image[Side/2*Side+Side/2];
            }
            var Hidden=Middle(10f,20f);
            var Seen=Middle(20f,10f);
            // 煙の濃さは模様で変わるので、差だけを見る。
            Assert.InRange(Seen.X-Hidden.X,3.5f,5.5f);
            Assert.InRange(Hidden.X,0f,1.5f);
            Assert.True(Hidden.Z<Back.Z*0.6f,"煙が、後ろの場面を暗くしていない");
        }
        {
            //効果を消すと、置き場を捨て、元の絵に戻る。置き直せば、また出る
            var Stage=new Stage();
            var Entity=Stage.Add(At(0f,0f,4f),new Lamp{ Size=6f,Color=new(3f) });
            Stage.Frame();
            var First=Of(Device,Stage);
            Stage.Remove(Entity);
            var Gone=Of(Device,Stage);
            var Look=PortableScene.Look();
            var Plain=PortableRun.Run(Device,new(Side,Back),(null,Look)).Image;
            Assert.Equal(Plain,PortableRun.Run(Device,new(Side,Back),(First,Look),(Gone,Look),(null,Look)).Image);
            var Lit=PortableRun.Run(Device,new(Side,Back),(First,Look)).Image;
            Assert.NotEqual(Plain,Lit);
            Assert.Equal(Lit,PortableRun.Run(Device,new(Side,Back),(First,Look),(null,Look),(First,Look)).Image);
        }
    }
    [Fact]public void Draw_WithoutCompute(){
        //計算機能がないと、状態を持つ粒だけを省き、ほかは出す
        var Stage=new Stage();
        Stage.Add(At(0f,0f,4f),new Fountain());
        Stage.Add(At(0f,0f,4f),new Lamp{ Size=6f });
        Stage.Frame();
        var Answer=PortableRun.Run(PortableDevice.OldAndroid,new(Side,Vector3.One),(Of(PortableDevice.OldAndroid,Stage),PortableScene.Look()));
        Assert.Equal(1f,Assert.Single(Answer.Shown).Sprites(1)[0].Color.X);
        Assert.True(Answer.Image[Side/2*Side+Side/2].X>1.7f);
    }
}
