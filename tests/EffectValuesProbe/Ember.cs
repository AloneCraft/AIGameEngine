using System.Numerics;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Entities;
namespace EffectValuesProbe;
/// <summary>立ちのぼる火の粉。寿命の間の大きさと色は、場面に書いた曲線で決まる。</summary>
[Effect(Capacity=1<<14)]
public struct Ember() {
    public float Rate=600f;
    public float Rise=1.5f;
    public OverLife Size=0.05f;
    public OverLife3 Color=new Vector3(3000f);
    public struct Spark {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
        public float Share;
    }
    [EffectBirth(PerSecond=nameof(Rate))]
    public static void Born(ref Spark Spark,in Ember Ember,in EffectFrame Frame,ref EffectRandom Random){
        Spark.Position=Frame.At(Random.InBox()*new Vector3(1f,0.1f,0.1f));
        Spark.Velocity=Frame.Up*(Ember.Rise*Random.Range(0.8f,1.2f));
        Spark.Life=Random.Range(0.4f,0.8f);
        Spark.Share=Random.Unit();
    }
    public static void Move(ref Spark Spark,in EffectFrame Frame)=>Motion.Move(ref Spark.Position,Spark.Velocity,Frame.Step);
    [EffectDraw]
    public static EffectSprite Draw(in Spark Spark,in Ember Ember){
        var Part=Spark.Age/Spark.Life;
        return new(Spark.Position,Ember.Size.At(Part,Spark.Share),Ember.Color.At(Part),1f);
    }
}
