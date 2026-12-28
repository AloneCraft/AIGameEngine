using System.Numerics;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>
/// 効果の段が <c>in</c> で受ける、この刻みと置いた物の値。場所は、どれも置いた物の固定点からの差（m、世界の向き）である。
/// 粒の場所も同じ測り方なので、原点から遠くに置いても粗くならない。
/// </summary>
public struct EffectFrame {
    /// <summary>1 刻みの秒。</summary>
    public float Step;
    /// <summary>この効果を置いてからの秒。</summary>
    public float Time;
    /// <summary>置いた物の今の場所。</summary>
    public Vector3 Origin;
    /// <summary>置いた物の向き。大きさは含まない。</summary>
    public Vector3 Right;
    public Vector3 Up;
    public Vector3 Forward;
    /// <summary>固定点。GPU へは送らない。</summary>
    public Logical.Vector3 Anchor;

    /// <summary>置いた物から見た向きと長さを、世界の向きに直す。</summary>
    public readonly Vector3 Turn(Vector3 Local)=>this.Right*Local.X+this.Up*Local.Y+this.Forward*Local.Z;
    /// <summary>置いた物から見た場所を、粒の場所と同じ測り方に直す。</summary>
    public readonly Vector3 At(Vector3 Local)=>this.Origin+this.Turn(Local);
    /// <summary>世界の場所を、粒の場所と同じ測り方に直す。出来事の場所に使う。GPU へは、送る前に差を取る。</summary>
    public readonly Vector3 Local(Logical.Vector3 Place){
        if((Place-this.Anchor).TryToSingle(out var Result)){ return Result; }
        return default;
    }
}
