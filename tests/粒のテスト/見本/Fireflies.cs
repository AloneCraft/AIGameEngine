using System.Numerics;
using CSharpGameEngine.Effects;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>漂う光。状態を持たない粒なので、番号と時刻だけから作る。</summary>
[Effect(Capacity=1024)]
public struct Fireflies() {
    public int Count=300;
    public float Life=2.5f;
    public float Reach=1.5f;
    public OverLife Size=new(){ Keys="0 0, 0.2 0.05, 1 0.01" };
    public Logical.Vector3 Toward;
    public uint Seed;
    public float Importance;

    public struct Fly {
        public Vector3 Position;
        public float Part;
        public float Lift;
    }
    [EffectLoop(Count=nameof(Count),Life=nameof(Life))]
    public static Fly Wander(float Age,uint Serial,in Fireflies Fireflies,in EffectFrame Frame,ref EffectRandom Random){
        Fly Fly;
        Fly.Part=Age/Fireflies.Life;
        Fly.Lift=Random.Range(0.2f,0.8f);
        var Turn=Random.Unit()*MathF.Tau+Age*(1f+(Serial&1u));
        var Reach=Fireflies.Reach*MathF.Sqrt(Random.Unit());
        Fly.Position=Frame.At(new(MathF.Cos(Turn)*Reach,Fly.Lift*Age,MathF.Sin(Turn)*Reach));
        Fly.Position+=(Frame.Local(Fireflies.Toward)-Fly.Position)*(Fly.Part*0.25f);
        return Fly;
    }
    [EffectDraw]
    public static EffectSprite Glow(in Fly Fly,in Fireflies Fireflies,ref EffectRandom Random)=>
        new(Fly.Position,Fireflies.Size.At(Fly.Part),new(200f,400f,50f*Random.Unit()),1f-Fly.Part){ Stretch=new(0f,Fly.Lift*0.1f,0f) };
}

/// <summary>低く流れる霧。状態を持たない粒でも、奥を隠すなら奥から並べる。</summary>
[Effect(Capacity=2048)]
public struct Mist() {
    public float Count=250.9f;
    public float Life=1.25f;

    public struct Wisp {
        public Vector3 Position;
        public float Part;
        public float Angle;
    }
    [EffectLoop(Count=nameof(Count),Life=nameof(Life))]
    public static Wisp Flow(float Age,in Mist Mist,in EffectFrame Frame,ref EffectRandom Random){
        Wisp Wisp;
        Wisp.Part=Age/Mist.Life;
        Wisp.Angle=Random.Unit()*MathF.Tau;
        Wisp.Position=Frame.At(Random.InBox()*new Vector3(2f,0.3f,2f)+new Vector3(Age,0f,0f));
        return Wisp;
    }
    [EffectDraw(Look=EffectLook.Smoke)]
    public static EffectSprite Draw(in Wisp Wisp)=>new(Wisp.Position,0.3f+Wisp.Part,new Vector3(0.7f),Wisp.Part*(1f-Wisp.Part)*2f){ Angle=Wisp.Angle };
}

/// <summary>止まった光。絵の明るさを、式から計算した値と比べるために使う。</summary>
[Effect(Capacity=16)]
public struct Lamp() {
    public int Count=1;
    public float Life=1f;
    public float Size=1f;
    public Vector3 Color=Vector3.One;

    public struct Bulb { public Vector3 Position; }
    [EffectLoop(Count=nameof(Count),Life=nameof(Life))]
    public static Bulb Hang(float Age,in EffectFrame Frame){
        Bulb Bulb;
        Bulb.Position=Frame.Origin;
        return Bulb;
    }
    [EffectDraw]
    public static EffectSprite Draw(in Bulb Bulb,in Lamp Lamp)=>new(Bulb.Position,Lamp.Size,Lamp.Color);
}

/// <summary>止まった煙。奥の物を隠す。</summary>
[Effect(Capacity=16)]
public struct Cloud() {
    public int Count=1;
    public float Life=1f;
    public float Size=1f;
    public Vector3 Color=Vector3.One;
    public float Opacity=1f;

    public struct Puff { public Vector3 Position; }
    [EffectLoop(Count=nameof(Count),Life=nameof(Life))]
    public static Puff Hang(float Age,in EffectFrame Frame){
        Puff Puff;
        Puff.Position=Frame.Origin;
        return Puff;
    }
    [EffectDraw(Look=EffectLook.Smoke)]
    public static EffectSprite Draw(in Puff Puff,in Cloud Cloud)=>new(Puff.Position,Cloud.Size,Cloud.Color,Cloud.Opacity);
}
