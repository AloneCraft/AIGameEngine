using System.Numerics;

namespace CSharpGameEngine.Recipes;

/// <summary>場所から決まる、なめらかな乱れ。石の表面や、地面のうねりに使う。同じ種と場所からは、いつも同じ値になる。</summary>
public static class ShapeNoise {
    /// <summary>おおよそ -1 から 1 の値。1 m ごとに山と谷が入れ替わる。</summary>
    public static float At(Vector3 Place,uint Seed=0u){
        var Low=new Vector3(MathF.Floor(Place.X),MathF.Floor(Place.Y),MathF.Floor(Place.Z));
        var Part=Place-Low;
        // 2 度まで微分しても、つなぎ目が出ない補い方。
        var Smooth=Part*Part*Part*(Part*(Part*6f-new Vector3(15f))+new Vector3(10f));
        var Sum=0f;
        for(var Corner=0;Corner<8;Corner++){
            var Side=new Vector3(Corner&1,Corner>>1&1,Corner>>2);
            var Weight=Vector3.One-Smooth+Side*(Smooth*2f-Vector3.One);
            Sum+=Weight.X*Weight.Y*Weight.Z*Vector3.Dot(Slope(Low+Side,Seed),Part-Side);
        }
        return Sum*1.5f;
    }
    /// <summary>細かい乱れを重ねた値。</summary>
    /// <param name="Layers">重ねる数。1 つ増えるごとに、細かさが 2 倍、強さが半分になる。</param>
    public static float Rough(Vector3 Place,int Layers,uint Seed=0u){
        var Sum=0f;
        var Strength=1f;
        for(var Layer=0;Layer<Layers;Layer++){
            // 重ねる層の山と谷が、同じ場所にそろわないようにずらす。
            Sum+=At(Place+new Vector3(Layer*17.3f,Layer*-9.1f,Layer*5.7f),Seed+(uint)Layer)*Strength;
            Place*=2f;
            Strength*=0.5f;
        }
        return Sum;
    }
    private static Vector3 Slope(Vector3 Corner,uint Seed){
        var Random=new Effects.EffectRandom(Seed^unchecked((uint)(int)Corner.X*73856093u),unchecked((uint)(int)Corner.Y*19349663u^(uint)(int)Corner.Z*83492791u));
        return Random.OnSphere();
    }
}
