using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Kernels;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>粒がぶつかる場面の形。CPU の答えを、形ごとの別の求め方と比べ、GPU の粒を CPU の粒と比べる。</summary>
public sealed class SceneSurfaceSpec {
    public static TheoryData<KernelLanguage>Languages=>[KernelLanguage.Hlsl,KernelLanguage.Wgsl,KernelLanguage.Glsl];

    private static EffectNear Near(float Reach,Vector3 Origin=default,Logical.Vector3 Anchor=default)=>new(default,new(){ Origin=Origin,Anchor=Anchor },Reach);
    private static EffectScene SceneOf(Around Around){
        var Scene=new EffectScene();
        Scene.Begin(Around,1ul,60);
        return Scene;
    }
    private static SceneSurface Read(Around Around,EffectNear Near)=>new(new EffectTable(SceneSurface.Gather(SceneOf(Around),in Near,[])));
    private static Vector3 RandomPlace(Random Random,float Reach)=>new((Random.NextSingle()*2f-1f)*Reach,(Random.NextSingle()*2f-1f)*Reach,(Random.NextSingle()*2f-1f)*Reach);

    /// <summary>箱を 12 枚の三角形で作る。</summary>
    private static IEnumerable<EffectPiece>BoxOf(Vector3 Center,Vector3 Half,Quaternion Turn){
        var Points=EffectShapes.Of("Cube",null)!.Points;
        Vector3 At(int Index)=>Center+Vector3.Transform(new Vector3(Points[Index*6],Points[Index*6+1],Points[Index*6+2])*2f*Half,Turn);
        for(var Index=0;Index<36;Index+=3){ yield return EffectPiece.Triangle(At(Index),At(Index+1),At(Index+2)); }
    }

    [Fact]public void At(){
        var Turn=Quaternion.Normalize(new(0.3f,-0.2f,0.5f,0.8f));
        var Center=new Vector3(0.4f,-0.3f,0.2f);
        var Half=new Vector3(1f,0.6f,1.4f);
        {
            //箱、球、カプセル。箱は、6 つの面までの長さから別に求めた答えと同じ
            var Speed=new Vector3(1f,2f,3f);
            var Box=Read(new(){ Pieces={ EffectPiece.Box(Center,Half,Turn,Speed) } },Near(4f));
            var Ball=Read(new(){ Pieces={ EffectPiece.Capsule(Center,0.7f,0f,Turn,default) } },Near(4f));
            var Pill=Read(new(){ Pieces={ EffectPiece.Capsule(Center,0.5f,0.8f,Turn,default) } },Near(4f));
            var Top=Center+Vector3.Transform(new Vector3(0f,0.8f,0f),Turn);
            var Bottom=Center-Vector3.Transform(new Vector3(0f,0.8f,0f),Turn);
            var Random=new Random(1);
            var Inside=0;
            for(var Try=0;Try<4000;Try++){
                var Point=RandomPlace(Random,2.2f);
                var Local=Vector3.Transform(Point-Center,Quaternion.Conjugate(Turn));
                var Outside=(Local-Vector3.Clamp(Local,-Half,Half)).Length();
                var Depth=MathF.Min(Half.X-MathF.Abs(Local.X),MathF.Min(Half.Y-MathF.Abs(Local.Y),Half.Z-MathF.Abs(Local.Z)));
                var Wanted=Outside;
                if(Depth>0f){
                    Wanted=-Depth;
                    Inside++;
                }
                AssertNear(Wanted,Box,Point);
                AssertNear((Point-Center).Length()-0.7f,Ball,Point);
                var Along=Math.Clamp(Vector3.Dot(Point-Bottom,Top-Bottom)/(Top-Bottom).LengthSquared(),0f,1f);
                AssertNear((Point-Vector3.Lerp(Bottom,Top,Along)).Length()-0.5f,Pill,Point);
            }
            Assert.InRange(Inside,200,2000);
            Assert.Equal(Speed,Box.At(Center+Vector3.Transform(new Vector3(1.1f,0f,0f),Turn)).Velocity);
        }
        {
            //三角形だけで作った箱でも、中と外、長さ、向きが、箱と同じ。角のまわりでも裏返らない
            var Whole=new Around();
            Whole.Pieces.Add(EffectPiece.Box(Center,Half,Turn,default));
            var Skin=new Around();
            Skin.Pieces.AddRange(BoxOf(Center,Half,Turn));
            var Box=Read(Whole,Near(4f));
            var Shell=Read(Skin,Near(4f));
            var Random=new Random(2);
            var Compared=0;
            for(var Try=0;Try<4000;Try++){
                var Point=RandomPlace(Random,2.2f);
                var Wanted=Box.At(Point);
                //中へ半ますより深く入った所と、離れた所は、三角形の一覧に入らない
                if(MathF.Abs(Wanted.Distance)>0.45f){ continue; }
                Compared++;
                var Found=Shell.At(Point);
                Assert.True(MathF.Abs(Wanted.Distance-Found.Distance)<2e-4f,$"{Point}: 箱は {Wanted.Distance}、三角形は {Found.Distance}");
                if(Wanted.Distance>0.01f){ Assert.True(Vector3.Distance(Wanted.Normal,Found.Normal)<0.02f,$"{Point}: 箱は {Wanted.Normal}、三角形は {Found.Normal}"); }
            }
            Assert.InRange(Compared,500,4000);
        }
        {
            //坂になった地面。上にも下にも、面までの長さになる
            var Ground=Read(new(){ Ground=static Place=>{ Assert.True(Place.TryToSingle(out var Point));return Point.X*0.5f-1f; } },Near(4f));
            var Normal=Vector3.Normalize(new Vector3(-0.5f,1f,0f));
            foreach(var Away in new[]{ -0.3f,0f,0.3f }){
                var Found=Ground.At(new Vector3(0.7f,-0.65f,-0.4f)+Normal*Away);
                Assert.InRange(Found.Distance,Away-0.001f,Away+0.001f);
                Assert.True(Vector3.Distance(Normal,Found.Normal)<0.001f);
            }
        }
        {
            //形がない場面、範囲の外、離れた所では、近くに何もない
            Assert.True(Read(new(),Near(4f)).At(Vector3.Zero).Distance>1e6f);
            Assert.True(default(SceneSurface).At(Vector3.Zero).Distance>1e6f);
            var Box=Read(new(){ Pieces={ EffectPiece.Box(Vector3.Zero,Vector3.One,Quaternion.Identity,default) } },Near(4f));
            Assert.InRange(Box.At(new(0f,3f,0f)).Distance,0.4f,2f);
            Assert.InRange(Box.At(new(0f,300f,0f)).Distance,0.4f,300f);
        }
    }
    private static void AssertNear(float Wanted,SceneSurface Scene,Vector3 Point){
        var Found=Scene.At(Point);
        // ますの半分より遠い物は、遠いことだけが分かればよい。
        if(Wanted>0.5f){
            Assert.True(Found.Distance>=0.5f-1e-3f,$"{Point}: {Wanted} のはずが {Found.Distance}");
            return;
        }
        Assert.True(MathF.Abs(Wanted-Found.Distance)<2e-4f,$"{Point}: {Wanted} のはずが {Found.Distance}");
        Assert.InRange(Found.Normal.Length(),0.999f,1.001f);
    }

    [Fact]public void Gather(){
        var Box=EffectPiece.Box(Vector3.Zero,Vector3.One,Quaternion.Identity,default);
        {
            //変わらない場面では、前の語をそのまま使う。置いた物が少し動いても同じ
            var Around=new Around{ Pieces={ Box },Ground=static _=>-1f };
            var Scene=SceneOf(Around);
            var Here=Near(4f);
            var First=SceneSurface.Gather(Scene,in Here,[]);
            Assert.Same(First,SceneSurface.Gather(Scene,in Here,First));
            var Moved=Near(4f,new(0.1f,0.1f,0.1f));
            Assert.Same(First,SceneSurface.Gather(Scene,in Moved,First));
            Around.Pieces[0]=Box with{ A=Vector3.UnitX };
            Assert.NotSame(First,SceneSurface.Gather(Scene,in Here,First));
        }
        {
            //形が多すぎるときは、近い物を残す
            var Around=new Around();
            for(var Index=0;Index<3000;Index++){ Around.Pieces.Add(EffectPiece.Capsule(new(Index%50*0.1f-2.5f,-1f-Index/50*0.05f,0f),0.02f,0f,Quaternion.Identity,default)); }
            var Scene=Read(Around,Near(4f));
            Assert.InRange(Scene.At(new(0f,-0.95f,0f)).Distance,0f,0.06f);
        }
        {
            //遠い固定点から測っても、同じ答えになる
            var Around=new Around{ Pieces={ Box } };
            var Anchor=new Logical.Vector3(1.5f,0.25f,-2f);
            Assert.InRange(Read(Around,Near(4f,default,Anchor)).At(new(-1.5f,1f,2f)).Distance,0.2499f,0.2501f);
        }
    }

    private sealed class CpuRubble:CpuParticles<Rubble.Chip> {
        internal required Rubble Effect { get; init; }
        internal required SceneSurface Scene { get; init; }
        protected override ref float AgeOf(ref Rubble.Chip Value)=>ref Value.Age;
        protected override float LifeOf(in Rubble.Chip Value)=>Value.Life;
        protected override void Update(ref Rubble.Chip Value,ref EffectRandom Random)=>Rubble.Move(ref Value,this.Effect,this.Scene,this.Frame);
        protected override void Bear(){
            if(this.Tick==1u){ this.Add(this.Effect.First,(ref Rubble.Chip Value,ref EffectRandom Random,uint _)=>Rubble.Break(ref Value,this.Frame,ref Random)); }
        }
    }
    /// <summary>坂の地面に、箱、球、三角形でできた台を置いた場面。</summary>
    private static Around Yard(){
        var Result=new Around{ Ground=static Place=>{ Assert.True(Place.TryToSingle(out var Point));return -2f+Point.Z*0.1f; } };
        Result.Pieces.Add(EffectPiece.Box(new(1f,-1f,0f),new(0.7f,0.5f,0.7f),Quaternion.CreateFromYawPitchRoll(0.4f,0f,0.3f),default));
        Result.Pieces.Add(EffectPiece.Capsule(new(-1f,-1.2f,0.5f),0.6f,0.3f,Quaternion.Identity,default));
        Result.Pieces.AddRange(BoxOf(new(0f,-1.5f,-1f),new(0.6f,0.4f,0.5f),Quaternion.Identity));
        return Result;
    }
    [Theory,MemberData(nameof(Languages))]public void Collide(KernelLanguage Language){
        //GPU の粒が、CPU の粒と同じようにはね返り、何にもめり込まない。カメラの向きも場所も関係ない
        var Around=Yard();
        Tests.Stage.Surround(Around);
        try{
            var Rubble=new Rubble{ Seed=11u,Reach=10f };
            var Stage=new Stage{ Camera=new(0f,500f,0f) };
            Stage.Add(new(){ Position=Logical.Vector3.Zero },Rubble);
            var Scene=Read(Around,Near(Rubble.Reach));
            var Cpu=new CpuRubble{ Seed=11u,Effect=Rubble,Scene=Scene };
            using var Gpu=EffectGpu.Start(RubbleEffect.Program,Language);
            for(var Tick=1;Tick<=120;Tick++){
                Gpu.Advance(Assert.Single(Stage.Frame()));
                Cpu.Advance();
                if(Tick==20){
                    //はね返りは誤差を広げるので、初めのうちだけを細かく比べる
                    var Early=Gpu.Particles();
                    Assert.Equal(200,Early.Length);
                    for(var Index=0;Index<Early.Length;Index++){ Assert.True(Vector3.Distance(Cpu.Alive[Index].Value.Position,As(Early[Index]).Position)<0.01f,$"粒 {Index}"); }
                }
            }
            var Chips=Gpu.Particles().Select(As).ToArray();
            Assert.Equal(200,Chips.Length);
            //2 つの面に挟まれた隅では、1 刻みに片方だけを直すので、わずかに残る
            foreach(var Chip in Chips){ Assert.True(Scene.At(Chip.Position).Distance>=0.04f,$"{Chip.Position} がめり込んでいる"); }
            Assert.InRange(Chips.Count(Chip=>Scene.At(Chip.Position).Distance<0.049f),0,6);
            Assert.True(Chips.Count(static Chip=>Chip.Hits>1)>190);
            Assert.InRange(Chips.Average(static Chip=>Chip.Hits),Cpu.Alive.Average(static Item=>Item.Value.Hits)*0.95,Cpu.Alive.Average(static Item=>Item.Value.Hits)*1.05);
        }finally{ Tests.Stage.Surround(null); }
    }
    [Fact]public void CollideMoving(){
        //横へ 3 m/s、上へ 1 m/s で動く床に、止まった粒が触れる
        var Around=new Around{ Pieces={ EffectPiece.Box(new(0f,-0.5f,0f),new(5f,0.5f,5f),Quaternion.Identity,new(3f,1f,0f)) } };
        var Scene=Read(Around,Near(4f));
        {
            //こすれる床なら、床と一緒に動く
            var (Position,Velocity)=(new Vector3(0f,0.02f,0f),Vector3.Zero);
            Assert.True(Motion.Collide(ref Position,ref Velocity,Scene,0.05f,0f,1f));
            Assert.InRange(Vector3.Distance(Velocity,new(3f,1f,0f)),0f,1e-4f);
        }
        {
            //滑る床なら、押し上げられるだけで、横には動かない。はね返る割合は、床から見た速さに掛かる
            var (Position,Velocity)=(new Vector3(0f,0.02f,0f),new Vector3(0f,-1f,0f));
            Assert.True(Motion.Collide(ref Position,ref Velocity,Scene,0.05f,0.5f,0f));
            Assert.InRange(Vector3.Distance(Velocity,new(0f,2f,0f)),0f,1e-4f);
        }
    }
    private static Rubble.Chip As(Particle Particle)=>MemoryMarshal.Cast<uint,Rubble.Chip>(Particle.Words)[0];
}
