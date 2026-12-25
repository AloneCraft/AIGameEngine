using System.Numerics;
using CSharpGameEngine.Effects;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>噴き上がって落ちる火花。続けて生まれ、床ではね返る。</summary>
[Effect(Capacity=4096)]
public struct Fountain() {
    public float Rate=600f;
    public int First=100;
    public float Gravity=9.8f;
    public float Drag=0.4f;
    public float Turbulence=1.5f;
    public float Size=0.05f;
    public uint Seed;
    public float Importance;

    public struct Spark {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
        /// <summary>生まれたときに決める、明るさのばらつき。</summary>
        public float Shade;
    }

    [EffectBirth(PerSecond=nameof(Rate))]
    public static void Spray(ref Spark Spark,in Fountain Fountain,in EffectFrame Frame,ref EffectRandom Random){
        Spark.Position=Frame.At(new(Random.Signed()*0.1f,0f,Random.Signed()*0.1f));
        Spark.Velocity=Frame.Turn(new(Random.Signed(),Random.Range(4f,6f),Random.Signed()));
        Spark.Life=Random.Range(0.4f,1.2f);
        Spark.Shade=Random.Range(0.5f,1f);
    }
    [EffectBirth(Count=nameof(First))]
    public static void Pop(ref Spark Spark,in EffectFrame Frame,ref EffectRandom Random){
        Spark.Position=Frame.Origin+Random.InSphere()*0.5f;
        Spark.Velocity=Random.OnSphere()*Random.Range(1f,3f);
        Spark.Life=0.8f;
        Spark.Shade=1f;
    }
    public static void Forces(ref Spark Spark,in Fountain Fountain,in EffectFrame Frame){
        Motion.Fall(ref Spark.Velocity,Fountain.Gravity,Frame.Step);
        Motion.Drag(ref Spark.Velocity,Motion.Turbulence(Spark.Position,0.7f,Frame.Time)*Fountain.Turbulence,Fountain.Drag,Frame.Step);
    }
    public static void Move(ref Spark Spark,in EffectFrame Frame,ref EffectRandom Random){
        Motion.Move(ref Spark.Position,Spark.Velocity,Frame.Step);
        if(Spark.Position.Y<Frame.Origin.Y-0.5f){
            Spark.Position.Y=Frame.Origin.Y-0.5f;
            Spark.Velocity=new(Spark.Velocity.X+Random.Signed()*0.5f,-Spark.Velocity.Y*0.4f,Spark.Velocity.Z);
        }
    }
    [EffectDraw]
    public static EffectSprite Draw(in Spark Spark,in Fountain Fountain){
        var Left=1f-Spark.Age/Spark.Life;
        var Sprite=new EffectSprite(Spark.Position,Fountain.Size*Left,new Vector3(4000f,1800f,500f)*Spark.Shade,Left);
        Sprite.Stretch=Spark.Velocity*0.01f;
        return Sprite;
    }
}
