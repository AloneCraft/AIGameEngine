using System.Numerics;
using CSharpGameEngine.Effects;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>立体の格子の、読み方と書き方を全部使う見本。</summary>
[Effect(Capacity=256)]
public struct Steam() {
    public int Drops=40;
    public Vector3 Size=new(4f,2f,3f);
    public int Resolution=8;
    public float Drift=0.5f;
    public uint Seed;

    public struct Drop {
        public Vector3 Position;
        public float Age;
        public float Life;
        /// <summary>前の刻みの格子から読んだ値。</summary>
        public float Felt;
        public int Crowd;
        public int Inside;
    }
    [EffectVolume(Size=nameof(Size),Resolution=nameof(Resolution),Cells=512,Boxes=3)]
    public struct Cup {
        public int Crowd;
        public Vector2 Pair;
        public uint Sum;
        public float Level;
        /// <summary>くり返した回数。目を丸ごと読む段があるので、隣から読む値として扱われる。</summary>
        public float Turns;
    }
    [EffectBirth(Count=nameof(Drops))]
    public static void Fall(ref Drop Drop,in EffectFrame Frame,ref EffectRandom Random){
        Drop.Position=Frame.Origin+Random.InBox()*new Vector3(4.4f,2.2f,3.3f);
        Drop.Life=1e6f;
    }
    public static void Feel(ref Drop Drop,in EffectVolume<Cup>Around,in Steam Steam,in EffectFrame Frame){
        var Here=Around.CellAt(Drop.Position);
        Drop.Felt=Around.At(Drop.Position).Level+Around[Here.R,Here.U,Here.F].Pair.Y;
        Drop.Inside=0;
        if(Around.Contains(Drop.Position)){ Drop.Inside=1; }
        Drop.Position.X+=Steam.Drift*Frame.Step;
    }
    public static void Pour(in Drop Drop,ref EffectVolume<Cup>Around,uint Serial){
        var Here=Around.CellAt(Drop.Position);
        Around.Add(Here.R,Here.U,Here.F,new(){ Crowd=-3,Sum=Serial });
        // 箱の外へ足した値は、捨てられる。
        Around.Add(Here.R+1,Here.U,Here.F,new(){ Crowd=1 });
    }
    /// <summary>粒が足した合計を、隣の目の分も合わせて読む。</summary>
    public static void Gather(ref Cup Cell,in EffectVolume<Cup>Before,in EffectCell Here,in EffectFrame Frame){
        var Left=Before[Here.R-1,Here.U,Here.F];
        Cell.Level+=(Cell.Crowd+Left.Crowd)*0.25f+Cell.Sum*0.01f+Left.Level*0.125f+Vector3.Distance(Here.Past,Frame.Origin)*0.1f;
        Cell.Pair=new(Left.Pair.Y+1f,Here.R+Here.U*10f+Here.F*100f);
        Cell.Turns=0f;
    }
    /// <summary>隣との平均に近づける。</summary>
    [EffectRepeat(4)]
    public static void Blur(ref Cup Cell,in EffectVolume<Cup>Around,in EffectCell Here){
        Cell.Level=Cell.Level*0.5f+(Around[Here.R-1,Here.U,Here.F].Level+Around[Here.R+1,Here.U,Here.F].Level
            +Around[Here.R,Here.U-1,Here.F].Level+Around[Here.R,Here.U+1,Here.F].Level
            +Around[Here.R,Here.U,Here.F-1].Level+Around[Here.R,Here.U,Here.F+1].Level)*(0.5f/6f);
        Cell.Turns+=Here.Turn+1f;
    }
    public static void Crowd(ref Drop Drop,in EffectVolume<Cup>Around){
        var Here=Around.CellAt(Drop.Position);
        Drop.Crowd=Around[Here.R,Here.U,Here.F].Crowd;
    }
    [EffectDraw]
    public static EffectFog Shown(in Cup Cell,in EffectCell Here)=>new(Cell.Level,Here.R*0.125f,Cell.Turns*0.1f);
    /// <summary>どの値も色にする。読まれない値は、置き場に残らない。</summary>
    [EffectDraw]
    public static EffectSprite Draw(in Drop Drop)=>new(Drop.Position,0.1f,new Vector3(Drop.Felt,Drop.Crowd,Drop.Inside));
}

/// <summary>粒のない、止まった煙の箱。絵を、式から計算した値と比べるために使う。</summary>
[Effect]
public struct Slab() {
    public Vector3 Size=new(2f,2f,2f);
    public int Resolution=8;
    public float Thickness=1f;
    public float Heat;
    public Vector3 Color=Vector3.One;
    public float Fire;

    [EffectVolume(Size=nameof(Size),Resolution=nameof(Resolution),Cells=4096,Boxes=4)]
    public struct Cell { public float Density; }
    public static void Fill(ref Cell Cell,in Slab Slab)=>Cell.Density=Slab.Thickness;
    [EffectDraw(Color=nameof(Color),Fire=nameof(Fire))]
    public static EffectFog Shown(in Cell Cell,in Slab Slab)=>new(Cell.Density,Slab.Heat,0f);
}
