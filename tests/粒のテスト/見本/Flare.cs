using System.Numerics;
using CSharpGameEngine.Effects;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>寿命の間に、大きさ、色、広がる速さが曲線で変わる炎。曲線の点は、置いた物ごとに違ってよい。</summary>
[Effect(Capacity=2048)]
public struct Flare() {
    public float Rate=300f;
    public uint Seed;
    public OverLife Size=0.05f;
    public OverLife3 Color=new Vector3(4000f,1800f,500f);
    /// <summary>曲線と、ほかの値が混ざった struct。</summary>
    public Burn Heat;

    public struct Burn {
        public bool IsHot;
        public OverLife Push;
        public float Scale;
    }
    public struct Spark {
        public Vector3 Position;
        public float Age;
        public float Life;
        public float Spread;
        /// <summary>曲線から読んだ値。試験が、CPU の答えと比べる。</summary>
        public float Push;
        public Vector3 Tint;
    }

    [EffectBirth(PerSecond=nameof(Rate))]
    public static void Born(ref Spark Spark,in EffectFrame Frame,ref EffectRandom Random){
        Spark.Position=Frame.Origin+Random.InSphere();
        Spark.Life=Random.Range(0.2f,0.7f);
        Spark.Spread=Random.Unit();
    }
    public static void Move(ref Spark Spark,in Flare Flare,in EffectFrame Frame){
        var Life=Spark.Age/Spark.Life;
        Spark.Push=Flare.Heat.Push.At(Life,Spark.Spread)*Flare.Heat.Scale;
        if(Flare.Heat.IsHot){ Spark.Push+=1f; }
        Spark.Tint=Flare.Color.At(Life);
        Spark.Position.Y+=Spark.Push*Frame.Step;
    }
    [EffectDraw]
    public static EffectSprite Draw(in Spark Spark,in Flare Flare)=>new(Spark.Position,Flare.Size.At(Spark.Age/Spark.Life,Spark.Spread),Spark.Tint);
}
