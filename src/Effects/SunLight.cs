using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>この刻みの太陽。</summary>
/// <param name="Toward">太陽への向き。長さは 1。</param>
/// <param name="Lux">まっすぐ受けた面の明るさ（ルクス）。</param>
public readonly record struct EffectSun(Vector3 Toward,float Lux);

/// <summary>場面の太陽。いちばん明るい 平行光 を読む。</summary>
public readonly struct SunLight(EffectTable Table):IEffectSource {
    private readonly EffectTable Table=Table;

    public static uint[]Gather(EffectScene Scene,in EffectNear Near,uint[]Last){
        var Brightest=default(EffectSun);
        foreach(ref readonly var Sun in Scene.All<EffectSun>()){
            if(Sun.Lux>Brightest.Lux){ Brightest=Sun; }
        }
        if(!(Brightest.Lux>0f)){ return []; }
        var Words=new uint[4];
        var Writer=new EffectWriter(Words);
        Writer.Write(Brightest.Toward);
        Writer.Write(Brightest.Lux);
        return Words;
    }

    /// <summary>太陽への向き。太陽がなければ真上。</summary>
    public readonly Vector3 Toward(){
        if(this.Table.IsEmpty()){ return Vector3.UnitY; }
        return this.Table.Vector(0u);
    }
    /// <summary>まっすぐ受けた面の明るさ（ルクス）。</summary>
    public readonly float Lux(){
        if(this.Table.IsEmpty()){ return 0f; }
        return this.Table.Number(3u);
    }
}
