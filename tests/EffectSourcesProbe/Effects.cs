using System.Numerics;
using CSharpGameEngine.Effects;
namespace EffectSourcesProbe;
// Chips、Rail、Block は、環境どうしで絵を比べるので、少したつと動かなくなる。

/// <summary>場面の形に当たって、はね返り、止まる破片。</summary>
[Effect(Capacity=1024)]
public struct Chips() {
    public int Count=150;
    public float Reach=4f;
    public uint Seed=1u;
    public struct Chip {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
    }
    [EffectBirth(Count=nameof(Count))]
    public static void Drop(ref Chip Chip,in EffectFrame Frame,ref EffectRandom Random){
        Chip.Position=Frame.At(new(Random.Signed()*0.5f,0.6f+Random.Unit(),Random.Signed()*0.4f));
        Chip.Velocity=new(0f,-1f,0f);
        Chip.Life=1e6f;
    }
    public static void Move(ref Chip Chip,in SceneSurface Scene,in EffectFrame Frame){
        Motion.Fall(ref Chip.Velocity,9.8f,Frame.Step);
        Motion.Move(ref Chip.Position,Chip.Velocity,Frame.Step);
        Motion.Collide(ref Chip.Position,ref Chip.Velocity,Scene,0.05f,0.4f,0.5f);
    }
    [EffectDraw(Mesh="Cube")]
    public static EffectMesh Draw(in Chip Chip)=>new(Chip.Position,0.1f,new(0.9f,0.25f,0.05f)){ Glow=600f };
}
/// <summary>まっすぐな帯。</summary>
[Effect(Capacity=64)]
public struct Rail() {
    public int Count=31;
    public struct Dot {
        public Vector3 Position;
        public float Age;
        public float Life;
    }
    [EffectBirth(Count=nameof(Count))]
    public static void Lay(ref Dot Dot,in EffectFrame Frame,uint Serial){
        Dot.Position=Frame.At(new(Serial*0.1f-1.5f,0f,0f));
        Dot.Life=1e6f;
    }
    [EffectDraw]
    public static EffectRibbon Draw(in Dot Dot)=>new(Dot.Position,0.3f,new(100f,3000f,100f));
}
/// <summary>止まった立方体。同じ場所に置いた普通の物と、絵を比べる。</summary>
[Effect(Capacity=16)]
public struct Block() {
    public int Count=1;
    public float Life=1f;
    public struct Piece { public Vector3 Position; }
    [EffectLoop(Count=nameof(Count),Life=nameof(Life))]
    public static Piece Put(float Age,in EffectFrame Frame){
        Piece Piece;
        Piece.Position=Frame.Origin;
        return Piece;
    }
    [EffectDraw(Mesh="Cube")]
    public static EffectMesh Draw(in Piece Piece)=>new(Piece.Position,0.8f,new(0.1f,0.3f,0.9f));
}
/// <summary>形の表面から出て、風に流れる光。</summary>
[Effect(Capacity=8192)]
public struct Pollen() {
    public float Rate=2000f;
    public float Reach=20f;
    public uint Seed=2u;
    public struct Grain {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
    }
    [EffectBirth(PerSecond=nameof(Rate))]
    public static void Leave(ref Grain Grain,in MeshSurface Body,ref EffectRandom Random){
        var Spot=Body.Pick(ref Random);
        Grain.Position=Spot.Position;
        Grain.Velocity=Spot.Normal*0.1f;
        Grain.Life=Random.Range(0.6f,1f);
    }
    public static void Blow(ref Grain Grain,in Wind Wind,in EffectFrame Frame){
        Motion.Drag(ref Grain.Velocity,Wind.At(Grain.Position),5f,Frame.Step);
        Motion.Move(ref Grain.Position,Grain.Velocity,Frame.Step);
    }
    [EffectDraw]
    public static EffectSprite Draw(in Grain Grain)=>new(Grain.Position,0.05f,new(3000f,3000f,600f),1f-Grain.Age/Grain.Life);
}
/// <summary>滝の下から上がるしぶき。</summary>
[Effect(Capacity=8192)]
public struct Spray() {
    public float Rate=3000f;
    public float Reach=8f;
    public uint Seed=3u;
    public struct Drop {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
    }
    [EffectBirth(PerSecond=nameof(Rate))]
    public static void Rise(ref Drop Drop,in WaterField Water,ref EffectRandom Random){
        var Fall=Water.Fall(ref Random);
        Drop.Position=Fall.Position+new Vector3(Random.Signed(),0f,Random.Signed())*0.1f;
        Drop.Velocity=new Vector3(0f,-Fall.Velocity.Y*0.3f,0f)+Random.OnSphere()*0.4f;
        if(Fall.Drop>0f){ Drop.Life=2f; }
    }
    public static void Move(ref Drop Drop,in WaterField Water,in EffectFrame Frame){
        Motion.Fall(ref Drop.Velocity,9.8f,Frame.Step);
        Motion.Move(ref Drop.Position,Drop.Velocity,Frame.Step);
        var Below=Water.At(Drop.Position);
        if(Below.Depth>0f&&Drop.Position.Y<Below.Height){ Drop.Life=0f; }
    }
    [EffectDraw]
    public static EffectSprite Draw(in Drop Drop)=>new(Drop.Position,0.05f,new(1500f,2200f,3000f));
}
