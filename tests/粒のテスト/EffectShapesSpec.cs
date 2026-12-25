using System.Numerics;
using CSharpGameEngine.Kernels;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>帯と、粒に置く形。</summary>
public sealed class EffectShapesSpec {
    public static TheoryData<KernelLanguage>Languages=>[KernelLanguage.Hlsl,KernelLanguage.Wgsl,KernelLanguage.Glsl];

    [Fact]public void Of(){
        foreach(var Name in new[]{ "Cube","Sphere" }){
            //一番長い辺が 1 で、閉じていて、面も法線も外を向く
            var Shape=EffectShapes.Of(Name,null)!;
            var Corners=Enumerable.Range(0,Shape.Corners).Select(Index=>(Place:new Vector3(Shape.Points.AsSpan(Index*6,3)),Normal:new Vector3(Shape.Points.AsSpan(Index*6+3,3)))).ToArray();
            Assert.Equal(0,Corners.Length%3);
            Assert.InRange(Corners.Max(static Item=>Item.Place.Y),0.47f,0.5001f);
            var Volume=0f;
            var Sum=Vector3.Zero;
            foreach(var Face in Corners.Chunk(3)){
                var Across=Vector3.Cross(Face[1].Place-Face[0].Place,Face[2].Place-Face[0].Place);
                Assert.True(Vector3.Dot(Across,Face[0].Place)>0f);
                foreach(var Corner in Face){
                    Assert.InRange(Corner.Normal.Length(),0.999f,1.001f);
                    Assert.True(Vector3.Dot(Corner.Normal,Across)>0f);
                }
                Volume+=Vector3.Dot(Face[0].Place,Across)/6f;
                Sum+=Across;
            }
            Assert.True(Sum.Length()<1e-4f);
            var Wanted=1f;
            if(Name=="Sphere"){ Wanted=MathF.PI/6f; }
            Assert.InRange(Volume,Wanted*0.85f,Wanted*1.001f);
        }
        Assert.Null(EffectShapes.Of("Models/None.glb",new Around()));
    }

    [Theory,MemberData(nameof(Languages))]public void JoinRibbons(KernelLanguage Language){
        //物ごと、線ごとに、生まれた順につながる。線の終わりと、ほかの物の間はつながらない
        var Stage=new Stage();
        var Movers=new[]{ 0,1 }.Select(Index=>Stage.Add(new(){ Position=new(0f,0f,Index*50f) },new Comet{ Seed=1u+(uint)Index })).ToArray();
        using var Gpu=EffectGpu.Start(CometEffect.Program,Language);
        EffectWork?Work=null;
        for(var Tick=0;Tick<20;Tick++){
            foreach(var (Mover,Index) in Movers.Select(static (Item,Index)=>(Item,Index))){ Stage.Move(Mover,new(Tick*0.25f,0f,Index*50f)); }
            Work=Assert.Single(Stage.Frame());
            Gpu.Advance(Work);
        }
        var Dots=Gpu.DrawAll(Work!);
        Assert.Equal(2*3*20,Dots.Length);
        var Lines=0;
        for(var Index=0;Index<Dots.Length;Index++){
            var Dot=Dots[Index];
            var Joined=Dot[11];
            Assert.True(Joined is 0f or 1f);
            var Along=new Vector3(Dot[8],Dot[9],Dot[10]);
            Assert.True(Along.X>0f&&Along.Y==0f&&Along.Z==0f,$"{Index}: {Along}");
            if(Joined==0f){
                Lines++;
                continue;
            }
            var Next=Dots[Index+1];
            //色の赤に、生まれた番号を入れてある
            Assert.Equal(3f,Next[4]-Dot[4]);
            Assert.InRange(Next[0]-Dot[0],0.249f,0.251f);
            Assert.Equal(Dot[1],Next[1]);
            Assert.InRange(MathF.Abs(Next[2]-Dot[2]),0f,0.001f);
        }
        Assert.Equal(6,Lines);
        Assert.Equal((uint)Dots.Length,Gpu.QuadCount);
    }

    [Theory,MemberData(nameof(Languages))]public void MeasureMesh(KernelLanguage Language){
        //粒の数だけ、形の頂点を描く
        var Stage=new Stage();
        Stage.Add(new(){ Position=Logical.Vector3.Zero },new Rubble{ Seed=1u,First=37 });
        using var Gpu=EffectGpu.Start(RubbleEffect.Program,Language);
        var Work=Assert.Single(Stage.Frame());
        Gpu.Advance(Work);
        var Chips=Gpu.DrawAll(Work);
        Assert.Equal(37,Chips.Length);
        Assert.Equal(new[]{ 36u,37u,0u,0u },Gpu.MeshCall);
        foreach(var Chip in Chips){
            Assert.Equal(0.1f,Chip[3]);
            Assert.InRange(new Vector4(Chip.AsSpan(8,4)).Length(),0.999f,1.001f);
        }
    }

    private const int Side=64;
    private static readonly Vector3 Back=new(0.5f,0.02f,2f);
    private static EffectBatch Taken(PortableDevice Device,Stage Stage)=>new([..Stage.Frame().Select(Work=>PortableRun.For(Device,Work))],null);
    private static void AssertNear(Vector3 Wanted,Vector4 Found,string Place){
        for(var Channel=0;Channel<3;Channel++){ Assert.True(MathF.Abs(Found[Channel]-Wanted[Channel])<=Wanted[Channel]*0.07f+0.002f,$"{Place}: 答えは {Wanted}、絵は {Found}"); }
    }
    /// <summary>原点から向き (X,Y,1) へ出た光線が、箱に入る距離（Z）と面の向き。当たらなければ、距離は無限。</summary>
    /// <param name="Room">面の端までの、いちばん近い距離。画素の真ん中が端に近い所は、比べない。</param>
    private static (float Z,Vector3 Normal,float Room)Enter(float X,float Y,Vector3 Center,float Half){
        var Line=new Vector3(X,Y,1f);
        var (Near,Far,Axis)=(0f,float.PositiveInfinity,0);
        for(var Index=0;Index<3;Index++){
            var (One,Two)=((Center[Index]-Half)/Line[Index],(Center[Index]+Half)/Line[Index]);
            if(MathF.Min(One,Two)>Near){ (Near,Axis)=(MathF.Min(One,Two),Index); }
            Far=MathF.Min(Far,MathF.Max(One,Two));
        }
        var Normal=Vector3.Zero;
        Normal[Axis]=-MathF.Sign(Line[Axis]);
        if(Near>=Far){ return (float.PositiveInfinity,Normal,Near-Far); }
        return (Near,Normal,Far-Near);
    }

    [Theory,InlineData(PortableDevice.Browser),InlineData(PortableDevice.Android),InlineData(PortableDevice.OldAndroid)]public void Mesh(PortableDevice Device){
        //立方体の面ごとに、太陽と環境の光を受ける。壁の向こうは出ない。奥の光は隠れ、手前の光は重なる
        var Stage=new Stage();
        Stage.Add(new(){ Position=new(1f,-2.5f,5f) },new Block{ Size=2f,Color=new(0.8f,0.5f,0.2f),Glow=0.1f });
        Stage.Add(new(){ Position=new(1f,-1f,12f) },new Lamp{ Size=2f,Color=new(9f) });
        Stage.Frame();
        var Image=PortableRun.Run(Device,new(Side,Back,Left:2f),(Taken(Device,Stage),PortableScene.Look(2f))).Image;
        var (Tops,Fronts)=(0,0);
        for(var Index=0;Index<Image.Length;Index++){
            var (X,Y)=((Index%Side+0.5f)/Side*2f-1f,1f-(Index/Side+0.5f)/Side*2f);
            var (Z,Normal,Room)=Enter(X,Y,new(1f,-2.5f,5f),1f);
            var Lamp=Vector2.Distance(new(X*12f,Y*12f),new(1f,-1f));
            var Wanted=Back;
            if(float.IsFinite(Z)&&X>0f){
                Wanted=new Vector3(0.8f,0.5f,0.2f)*(new Vector3(0.1f,0.2f,0.3f)+new Vector3(1f,0.5f,0.25f)*MathF.Max(Normal.Y,0f))+new Vector3(0.8f,0.5f,0.2f)*0.2f;
            }else if(Lamp<1.1f){ continue; }
            if(Room<0.2f||MathF.Abs(X)<0.02f){ continue; }
            AssertNear(Wanted,Image[Index],$"({X},{Y})");
            if(X>0f&&float.IsFinite(Z)){
                if(Normal.Y>0f){ Tops++; }else if(Normal.Z<0f){ Fronts++; }
            }
        }
        Assert.InRange(Tops,30,400);
        Assert.InRange(Fronts,100,600);
        //光は、立方体の前に置けば見える
        var Front=new Stage();
        Front.Add(new(){ Position=new(0f,0f,6f) },new Block{ Size=4f,Color=new(0.5f) });
        Front.Add(new(){ Position=new(0f,0f,3f) },new Lamp{ Size=2f,Color=new(5f) });
        Front.Frame();
        Assert.InRange(PortableRun.Run(Device,new(Side,Back),(Taken(Device,Front),PortableScene.Look())).Image[Side/2*Side+Side/2].X,4f,5.2f);
    }

    [Theory,InlineData(PortableDevice.Browser),InlineData(PortableDevice.Android)]public void Ribbon(PortableDevice Device){
        //点の間は切れ目がなく、色はなめらかに変わる。端の外と壁の向こうには出ない
        var Stage=new Stage();
        Stage.Add(new(){ Position=new(-2f,0.5f,4f) },new Rail());
        var Image=PortableRun.Run(Device,new(Side,Back,Left:2f),(Taken(Device,Stage),PortableScene.Look(2f))).Image;
        var Lit=0;
        for(var Index=0;Index<Image.Length;Index++){
            var (X,Y)=(((Index%Side+0.5f)/Side*2f-1f)*4f,(1f-(Index/Side+0.5f)/Side*2f)*4f);
            var Wanted=Back;
            // 幅は視線にも直角なので、見上げる分だけ、板は手前と奥に傾く。
            var Toward=Vector3.Normalize(new(0f,0.5f,4f));
            var Up=Vector3.Cross(Toward,Vector3.UnitX);
            var Along=(0.5f*4f-4f*Y)/(Up.Z*Y-Up.Y*4f)/0.5f;
            var Falloff=1f-Along*Along;
            var At=X*(0.5f*Along*Up.Z+4f)/4f;
            // 縁の近くは、板の端の画素より細かい丸めで変わるので、比べない。
            if(MathF.Abs(Falloff-0.15f)<0.25f){ continue; }
            if(MathF.Abs(At)>1.95f&&MathF.Abs(At)<2.05f||MathF.Abs(X)<0.1f){ continue; }
            if(Falloff>0f&&At<2f&&X>0f){
                Wanted+=new Vector3(At+3f,1f,0.5f)*(2f*Falloff*Falloff);
                Lit++;
            }
            AssertNear(Wanted,Image[Index],$"({X},{Y})");
        }
        Assert.InRange(Lit,60,200);
    }
    [Fact]public void Ribbon_WithoutCompute(){
        //計算機能がないと、つなぐ計算ができないので、帯は出さない
        var Stage=new Stage();
        Stage.Add(new(){ Position=new(-2f,0f,4f) },new Rail());
        Assert.Empty(PortableRun.Run(PortableDevice.OldAndroid,new(8,Vector3.One),(Taken(PortableDevice.OldAndroid,Stage),PortableScene.Look())).Shown);
    }
}
