using System.Numerics;
using CSharpGameEngine.Effects;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>床や物に当たってはね返る破片。形を置いて描く。</summary>
[Effect(Capacity=1024)]
public struct Rubble() {
    public int First=200;
    public float Bounce=0.5f;
    public float Friction=0.2f;
    public float Reach=4f;
    public uint Seed;

    public struct Chip {
        public Vector3 Position;
        public Vector3 Velocity;
        public Vector3 Axis;
        public float Age;
        public float Life;
        /// <summary>当たった回数。</summary>
        public int Hits;
    }
    [EffectBirth(Count=nameof(First))]
    public static void Break(ref Chip Chip,in EffectFrame Frame,ref EffectRandom Random){
        Chip.Position=Frame.Origin+Random.InBox()*0.5f;
        Chip.Velocity=Random.OnSphere()*Random.Range(1f,4f);
        Chip.Axis=Random.OnSphere();
        Chip.Life=5f;
    }
    public static void Move(ref Chip Chip,in Rubble Rubble,in SceneSurface Scene,in EffectFrame Frame){
        Motion.Fall(ref Chip.Velocity,9.8f,Frame.Step);
        Motion.Move(ref Chip.Position,Chip.Velocity,Frame.Step);
        if(Motion.Collide(ref Chip.Position,ref Chip.Velocity,Scene,0.05f,Rubble.Bounce,Rubble.Friction)){ Chip.Hits++; }
    }
    [EffectDraw(Mesh="Cube")]
    public static EffectMesh Draw(in Chip Chip){
        var Mesh=new EffectMesh(Chip.Position,0.1f,new(0.6f,0.5f,0.4f));
        Mesh.Turn=EffectMesh.Around(Chip.Axis,Chip.Age*4f);
        return Mesh;
    }
}

/// <summary>風に流れる木の葉。形の表面から出る。</summary>
[Effect(Capacity=2048)]
public struct Leaves() {
    public float Rate=600f;
    public float Reach=20f;
    public uint Seed;

    public struct Leaf {
        public Vector3 Position;
        public Vector3 Velocity;
        public Vector3 Normal;
        public float Age;
        public float Life;
    }
    [EffectBirth(PerSecond=nameof(Rate))]
    public static void Shed(ref Leaf Leaf,in MeshSurface Tree,ref EffectRandom Random){
        var Spot=Tree.Pick(ref Random);
        Leaf.Position=Spot.Position;
        Leaf.Normal=Spot.Normal;
        Leaf.Velocity=Spot.Normal*0.2f;
        Leaf.Life=Random.Range(0.5f,1f);
    }
    public static void Blow(ref Leaf Leaf,in Wind Wind,in EffectFrame Frame){
        Motion.Drag(ref Leaf.Velocity,Wind.At(Leaf.Position),4f,Frame.Step);
        Motion.Move(ref Leaf.Position,Leaf.Velocity,Frame.Step);
    }
    [EffectDraw]
    public static EffectSprite Draw(in Leaf Leaf)=>new(Leaf.Position,0.05f,Vector3.One*(200f+100f*Leaf.Normal.Y));
}

/// <summary>滝の下から上がり、水面に落ちて消えるしぶき。</summary>
[Effect(Capacity=2048)]
public struct Spray() {
    public float Rate=900f;
    public float Reach=10f;
    public uint Seed;

    public struct Drop {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
        public float Height;
    }
    [EffectBirth(PerSecond=nameof(Rate))]
    public static void Rise(ref Drop Drop,in WaterField Water,ref EffectRandom Random){
        var Fall=Water.Fall(ref Random);
        Drop.Position=Fall.Position+new Vector3(Random.Signed(),0f,Random.Signed())*0.2f;
        Drop.Velocity=new Vector3(Fall.Velocity.X,-Fall.Velocity.Y*0.4f,Fall.Velocity.Z)+Random.OnSphere()*0.5f;
        Drop.Height=Fall.Drop;
        if(Fall.Drop>0f){ Drop.Life=2f; }
    }
    public static void Move(ref Drop Drop,in WaterField Water,in EffectFrame Frame){
        Motion.Fall(ref Drop.Velocity,9.8f,Frame.Step);
        Motion.Move(ref Drop.Position,Drop.Velocity,Frame.Step);
        var Below=Water.At(Drop.Position);
        if(Below.Depth>0f&&Drop.Position.Y<Below.Height){ Drop.Life=0f; }
    }
    [EffectDraw]
    public static EffectSprite Draw(in Drop Drop)=>new(Drop.Position,0.04f,new(500f));
}

/// <summary>飛んだ跡に残る帯。1 つの物から 3 本出る。</summary>
[Effect(Capacity=1024)]
public struct Comet() {
    public float Rate=180f;
    public uint Seed;

    public struct Dot {
        public Vector3 Position;
        public float Age;
        public float Life;
        public uint Line;
        public uint Number;
    }
    [EffectBirth(PerSecond=nameof(Rate))]
    public static void Leave(ref Dot Dot,in EffectFrame Frame,uint Serial){
        Dot.Line=Serial%3u;
        Dot.Number=Serial;
        Dot.Position=Frame.Origin+new Vector3(0f,Dot.Line,0f);
        Dot.Life=0.5f;
    }
    [EffectDraw]
    public static EffectRibbon Draw(in Dot Dot){
        var Ribbon=new EffectRibbon(Dot.Position,0.2f,new(Dot.Number,1f,1f),1f-Dot.Age/Dot.Life);
        Ribbon.Line=Dot.Line;
        return Ribbon;
    }
}

/// <summary>止まった立方体。絵を、光線から計算した値と比べるために使う。</summary>
[Effect(Capacity=16)]
public struct Block() {
    public int Count=1;
    public float Life=1f;
    public float Size=1f;
    public Vector3 Color=Vector3.One;
    public float Glow;

    public struct Piece { public Vector3 Position; }
    [EffectLoop(Count=nameof(Count),Life=nameof(Life))]
    public static Piece Put(float Age,in EffectFrame Frame){
        Piece Piece;
        Piece.Position=Frame.Origin;
        return Piece;
    }
    [EffectDraw(Mesh="Cube")]
    public static EffectMesh Draw(in Piece Piece,in Block Block)=>new(Piece.Position,Block.Size,Block.Color){ Glow=Block.Glow };
}

/// <summary>右へまっすぐ伸びた、止まった帯。赤は、始まりから 1 m ごとに 1 ずつ増える。</summary>
[Effect(Capacity=16)]
public struct Rail() {
    public int Count=5;

    public struct Dot {
        public Vector3 Position;
        public float Age;
        public float Life;
        public float Along;
    }
    [EffectBirth(Count=nameof(Count))]
    public static void Lay(ref Dot Dot,in EffectFrame Frame,uint Serial){
        Dot.Along=Serial;
        Dot.Position=Frame.Origin+new Vector3(Dot.Along,0f,0f);
        Dot.Life=1e6f;
    }
    [EffectDraw]
    public static EffectRibbon Draw(in Dot Dot)=>new(Dot.Position,1f,new(Dot.Along+1f,1f,0.5f));
}
