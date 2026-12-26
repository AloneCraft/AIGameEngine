using System.Numerics;
using CSharpGameEngine.Effects;

// tools/UnrealImport が、粒の素材を取り込むときにゲームへ写す。ゲームに合わせて書き換えてよい。
namespace UnrealParticles;

/// <summary>UE の放出元の動きをする、光を足す粒。長さは m、+Y が上。大きさ、色、濃さは、寿命の間の曲線をそのまま持つ。</summary>
[Effect(Capacity=1<<16)]
public struct UnrealGlow() {
    /// <summary>1 秒に出す数。</summary>
    public float Rate;
    /// <summary>置いたときにまとめて出す数。</summary>
    public int Burst;
    public uint Seed;
    public float Life=1f;
    /// <summary>寿命のばらつき（割合、短くなる向き）。</summary>
    public float LifeJitter;
    public float Speed;
    public float SpeedJitter;
    /// <summary>横への広がり。0 ならまっすぐ、1 なら 45 度の円すい。</summary>
    public float Spread;
    /// <summary>四方へ散る割合。</summary>
    public float Scatter;
    /// <summary>出る範囲の、半分の大きさ。</summary>
    public Vector3 Area;
    public bool RoundArea;
    public float Gravity;
    public float Drag;
    public float Turbulence;
    public float TurbulenceDetail=0.7f;
    public float Attraction;
    public float Vortex;
    /// <summary>さし渡し（m）。</summary>
    public OverLife Size=0.1f;
    /// <summary>光る粒では輝度（nit）、煙では反射率。</summary>
    public OverLife3 Color=Vector3.One;
    public OverLife Opacity=1f;

    public struct Grain {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
        /// <summary>曲線の下と上の間の、どこを取るか。</summary>
        public float Share;
    }

    [EffectBirth(PerSecond=nameof(Rate))]
    public static void Spray(ref Grain Grain,in UnrealGlow Emitter,in EffectFrame Frame,ref EffectRandom Random)=>Start(ref Grain,in Emitter,in Frame,ref Random);
    [EffectBirth(Count=nameof(Burst))]
    public static void Pop(ref Grain Grain,in UnrealGlow Emitter,in EffectFrame Frame,ref EffectRandom Random)=>Start(ref Grain,in Emitter,in Frame,ref Random);
    private static void Start(ref Grain Grain,in UnrealGlow Emitter,in EffectFrame Frame,ref EffectRandom Random){
        var Late=Random.Unit()*Frame.Step;
        var Angle=Random.Unit()*MathF.Tau;
        var Out=MathF.Sqrt(Random.Unit())*Emitter.Spread;
        var Straight=Vector3.Normalize(new Vector3(MathF.Cos(Angle)*Out,1f,MathF.Sin(Angle)*Out));
        var Direction=Vector3.Lerp(Straight,Random.OnSphere(),Emitter.Scatter);
        var Place=Random.InBox();
        if(Emitter.RoundArea){ Place=Random.InSphere(); }
        Grain.Velocity=Frame.Turn(Direction)*(Emitter.Speed*(1f+Emitter.SpeedJitter*Random.Signed()));
        Grain.Position=Frame.At(Place*Emitter.Area)+Grain.Velocity*Late;
        Grain.Age=Late;
        Grain.Life=MathF.Max(Emitter.Life*(1f-Emitter.LifeJitter*Random.Unit()),0.01f);
        Grain.Share=Random.Unit();
    }
    public static void Move(ref Grain Grain,in UnrealGlow Emitter,in EffectFrame Frame){
        Motion.Fall(ref Grain.Velocity,Emitter.Gravity,Frame.Step);
        Motion.Attract(ref Grain.Velocity,Grain.Position,Frame.Origin,Emitter.Attraction,Frame.Step);
        Motion.Orbit(ref Grain.Velocity,Grain.Position,Frame.Origin,Emitter.Vortex,Frame.Step);
        Motion.Drag(ref Grain.Velocity,Motion.Turbulence(Grain.Position,Emitter.TurbulenceDetail,Frame.Time*0.3f)*Emitter.Turbulence,Emitter.Drag,Frame.Step);
        Motion.Move(ref Grain.Position,Grain.Velocity,Frame.Step);
    }
    [EffectDraw]
    public static EffectSprite Draw(in Grain Grain,in UnrealGlow Emitter){
        var Part=Grain.Age/Grain.Life;
        return new(Grain.Position,Emitter.Size.At(Part,Grain.Share),Emitter.Color.At(Part,Grain.Share),Math.Clamp(Emitter.Opacity.At(Part,Grain.Share),0f,1f));
    }
}
