using System.Numerics;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>何かが当たった所。</summary>
public struct Hit:IEvent {
    public Logical.Vector3 Place;
    public Vector3 Normal;
    public float Power;
}

/// <summary>この効果が置かれた所の風。ほかの部品も、段が読める。</summary>
public struct Breeze {
    public Vector3 Speed;
}

/// <summary>当たった所から上がる土けむり。奥から順に描き、混んでいる所では濃くなる。</summary>
[Effect(Capacity=2048)]
public struct Puff() {
    public int PerHit=60;
    public float Rise=0.6f;

    public struct Dust {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
        public float Crowd;
        public uint Kind;
    }
    [EffectCells(16*16*16)]
    public struct Load { public int Amount; }

    [EffectBirth(Count=nameof(PerHit))]
    public static void Burst(ref Dust Dust,in Hit Hit,in EffectFrame Frame,ref EffectRandom Random,uint Serial){
        Dust.Position=Frame.Local(Hit.Place)+Random.InBox()*0.2f;
        Dust.Velocity=(Hit.Normal+Random.OnSphere()*0.5f)*Hit.Power;
        Dust.Life=Random.Range(0.3f,0.9f);
        Dust.Kind=Serial&3u;
    }
    public static void Drift(ref Dust Dust,in Puff Puff,in Breeze Breeze,in EffectFrame Frame){
        Motion.Drag(ref Dust.Velocity,Breeze.Speed+new Vector3(0f,Puff.Rise,0f),3f,Frame.Step);
        Motion.Move(ref Dust.Position,Dust.Velocity,Frame.Step);
    }
    public static void Count(in Dust Dust,ref EffectGrid<Load>Grid)=>Grid.Add(Cell(Dust.Position),new Load{ Amount=1 });
    public static void Press(ref Dust Dust,in EffectGrid<Load>Grid)=>Dust.Crowd=Grid[Cell(Dust.Position)].Amount;
    [EffectDraw(Look=EffectLook.Smoke)]
    public static EffectSprite Draw(in Dust Dust){
        var Rate=Dust.Age/Dust.Life;
        return new(Dust.Position,0.1f+0.3f*Rate,new Vector3(0.5f+0.1f*Dust.Kind),MathF.Min(Dust.Crowd*0.1f,1f)*(1f-Rate));
    }
    private static int Cell(Vector3 Position){
        var X=Math.Clamp((int)MathF.Floor(Position.X*4f)+8,0,15);
        var Y=Math.Clamp((int)MathF.Floor(Position.Y*4f)+8,0,15);
        var Z=Math.Clamp((int)MathF.Floor(Position.Z*4f)+8,0,15);
        return X+16*(Y+16*Z);
    }
}
