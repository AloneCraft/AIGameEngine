using System.Numerics;
using CSharpGameEngine.Effects;
namespace EffectProbe;
/// <summary>噴き出す粒の動き。<see cref="CSharpGameEngine.Runtime.Windows.GpuParticles"/> と同じ式で書き、絵と時間を比べる。</summary>
internal static class Jet {
    internal static Vector3 Start(in EffectFrame Frame,Vector3 Area,ref EffectRandom Random)=>Frame.At(Random.InBox()*Area);
    internal static Vector3 Velocity(in EffectFrame Frame,float Speed,float Spread,ref EffectRandom Random){
        var Angle=Random.Unit()*MathF.Tau;
        var Out=MathF.Sqrt(Random.Unit())*Spread;
        var Direction=Vector3.Normalize(Frame.Up+(Frame.Right*MathF.Cos(Angle)+Frame.Forward*MathF.Sin(Angle))*Out);
        return Direction*(Speed*(1f+0.3f*Random.Signed()));
    }
    internal static void Blow(ref Vector3 Velocity,Vector3 Position,float Gravity,float Drag,float Turbulence,in EffectFrame Frame){
        Motion.Fall(ref Velocity,Gravity,Frame.Step);
        Motion.Drag(ref Velocity,Motion.Turbulence(Position,0.7f,Frame.Time*0.3f)*Turbulence,Drag,Frame.Step);
    }
    /// <summary>薄く始まり、終わりの 2 割で消える。</summary>
    internal static float Fade(float Part){
        var Left=Math.Clamp((1f-Part)/0.2f,0f,1f);
        return MathF.Min(Part/0.05f,1f)*(Left*Left*(3f-2f*Left));
    }
}
/// <summary>光る粒の噴水。</summary>
[Effect(Capacity=1<<18)]
public struct Sparks() {
    public float Rate=8000f;
    public float Gravity=3f;
    public float Turbulence=1f;
    public uint Seed;
    public struct Spark {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
        public float Scale;
    }
    [EffectBirth(PerSecond=nameof(Rate))]
    public static void Spray(ref Spark Spark,in EffectFrame Frame,ref EffectRandom Random){
        var Late=Random.Unit()*Frame.Step;
        Spark.Velocity=Jet.Velocity(in Frame,4f,0.4f,ref Random);
        Spark.Position=Jet.Start(in Frame,new(0.2f,0f,0.2f),ref Random)+Spark.Velocity*Late;
        Spark.Age=Late;
        Spark.Life=2f*(1f-0.4f*Random.Unit());
        Spark.Scale=Random.Range(0.75f,1.25f);
    }
    public static void Move(ref Spark Spark,in Sparks Sparks,in EffectFrame Frame){
        Jet.Blow(ref Spark.Velocity,Spark.Position,Sparks.Gravity,0.5f,Sparks.Turbulence,in Frame);
        Motion.Move(ref Spark.Position,Spark.Velocity,Frame.Step);
    }
    [EffectDraw]
    public static EffectSprite Draw(in Spark Spark){
        var Part=Spark.Age/Spark.Life;
        var Color=Vector3.Lerp(new(4000f,2400f,800f),new(4000f,600f,120f),Part);
        return new(Spark.Position,float.Lerp(0.05f,0.02f,Part)*Spark.Scale,Color,Jet.Fade(Part)){ Stretch=Spark.Velocity*0.02f };
    }
}
/// <summary>光を受けて立ちのぼる煙。奥から順に描く。</summary>
[Effect(Capacity=1<<16)]
public struct Smoke() {
    public float Rate=250f;
    public float Turbulence=0.6f;
    public uint Seed;
    public struct Puff {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
        public float Scale;
        public float Angle;
        public float Turn;
    }
    [EffectBirth(PerSecond=nameof(Rate))]
    public static void Rise(ref Puff Puff,in EffectFrame Frame,ref EffectRandom Random){
        var Late=Random.Unit()*Frame.Step;
        Puff.Velocity=Jet.Velocity(in Frame,1f,0.4f,ref Random);
        Puff.Position=Jet.Start(in Frame,new(0.3f,0f,0.3f),ref Random)+Puff.Velocity*Late;
        Puff.Age=Late;
        Puff.Life=2f*(1f-0.4f*Random.Unit());
        Puff.Scale=Random.Range(0.75f,1.25f);
        Puff.Angle=Random.Unit()*MathF.Tau;
        Puff.Turn=Random.Unit()-0.5f;
    }
    public static void Move(ref Puff Puff,in Smoke Smoke,in EffectFrame Frame){
        Jet.Blow(ref Puff.Velocity,Puff.Position,-0.8f,1f,Smoke.Turbulence,in Frame);
        Motion.Move(ref Puff.Position,Puff.Velocity,Frame.Step);
    }
    [EffectDraw(Look=EffectLook.Smoke)]
    public static EffectSprite Draw(in Puff Puff){
        var Part=Puff.Age/Puff.Life;
        return new(Puff.Position,float.Lerp(0.3f,1f,Part)*Puff.Scale,new Vector3(0.5f),0.5f*Jet.Fade(Part)){ Angle=Puff.Angle+Puff.Turn*Puff.Age };
    }
}
