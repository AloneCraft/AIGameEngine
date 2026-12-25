using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Effects;
namespace EffectPortableProbe;
// 絵を環境どうしで比べるので、どの効果も、少したつと動かなくなる。

/// <summary>輪に並んだ赤い光。状態を持たないので、GPU の計算機能がない機材でも出る。</summary>
[Effect(Capacity=256)]
public struct Beacon() {
    public int Count=60;
    public float Life=0.5f;
    public float Radius=1.2f;
    public struct Light {
        public Vector3 Position;
    }
    [EffectLoop(Count=nameof(Count),Life=nameof(Life))]
    public static Light Ring(float Age,uint Serial,in Beacon Beacon,in EffectFrame Frame){
        Light Light;
        var Turn=(Serial%(uint)Beacon.Count)*MathF.Tau/Beacon.Count;
        Light.Position=Frame.At(new(MathF.Cos(Turn)*Beacon.Radius,MathF.Sin(Turn)*Beacon.Radius,0f));
        return Light;
    }
    [EffectDraw]
    public static EffectSprite Draw(in Light Light)=>new(Light.Position,0.25f,new(4000f,100f,100f));
}
/// <summary>置いたときに散らばり、床に落ちて止まる緑の光。粒の値を GPU に残して進める。</summary>
[Effect(Capacity=1024)]
public struct Embers() {
    public int Count=300;
    public struct Ember {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
    }
    [EffectBirth(Count=nameof(Count))]
    public static void Throw(ref Ember Ember,in EffectFrame Frame,ref EffectRandom Random){
        Ember.Position=Frame.Origin;
        Ember.Velocity=new(Random.Signed()*3f,Random.Range(2f,4f),Random.Signed()*2f);
        Ember.Life=1e6f;
    }
    public static void Move(ref Ember Ember,in EffectFrame Frame){
        Motion.Fall(ref Ember.Velocity,9.8f,Frame.Step);
        Motion.Move(ref Ember.Position,Ember.Velocity,Frame.Step);
        // 置いた所は、床から 1 m。
        if(Ember.Position.Y<Frame.Origin.Y-0.9f){
            Ember.Position.Y=Frame.Origin.Y-0.9f;
            Ember.Velocity=default;
        }
    }
    [EffectDraw]
    public static EffectSprite Draw(in Ember Ember)=>new(Ember.Position,0.15f,new(100f,3000f,100f));
}
/// <summary>その場に浮く、青い煙。奥から並べて描く。</summary>
[Effect(Capacity=512)]
public struct Veil() {
    public int Count=120;
    public struct Puff {
        public Vector3 Position;
        public float Age;
        public float Life;
        public float Angle;
    }
    [EffectBirth(Count=nameof(Count))]
    public static void Hang(ref Puff Puff,in EffectFrame Frame,ref EffectRandom Random){
        Puff.Position=Frame.At(Random.InSphere());
        Puff.Life=1e6f;
        Puff.Angle=Random.Unit()*MathF.Tau;
    }
    [EffectDraw(Look=EffectLook.Smoke)]
    public static EffectSprite Draw(in Puff Puff)=>new(Puff.Position,0.6f,new(0.05f,0.1f,0.9f),0.4f){ Angle=Puff.Angle };
}
