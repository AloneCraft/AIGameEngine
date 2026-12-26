using System.Numerics;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Runtime.Physics;

/// <summary>
/// 「この場所の重力」を答える、ただ一つの入口。重力の値と向きはここだけに書き、使う側は必ずここへ聞く。
/// 値は標準重力加速度の一つだけで、見た目用の単精度の値もここから作る。
/// </summary>
internal static partial class GravityQuery{
    /// <summary>標準重力加速度（m/s²）。単精度を経ると、最後のほうの桁がずれる。</summary>
    private static readonly LogicalScalar Standard=LogicalScalar.ParseInvariant("9.80665");
    private static readonly Logical.Vector3 Down=new(0,-Standard,0);
    private static readonly Vector3 VisualDown=ToVisual(Down);

    /// <summary>剛体、キャラクター、浮力が受ける加速度（m/s²）。<paramref name="Position"/> は、受ける物の場所。</summary>
    internal static Logical.Vector3 At(in Logical.Vector3 Position)=>Down;

    /// <summary>作者が強さを決めた粒子の加速度。向きだけを、その場所の重力に合わせる。</summary>
    internal static Logical.Vector3 Toward(in Logical.Vector3 Position,LogicalScalar Strength)=>new(0,-Strength,0);

    /// <summary>どこでも同じ重力の強さ（m/s²）。乗り物の静止の荷重と、水の計算に使う。</summary>
    internal static LogicalScalar RestingStrength=>Standard;

    /// <summary>布と髪の、見た目だけの計算に使う加速度（m/s²）。物理へは戻さない。</summary>
    internal static Vector3 Visual=>VisualDown;

    /// <summary>作者が強さを決めた、見た目だけの粒子の加速度。</summary>
    internal static Vector3 VisualToward(float Strength)=>new(0f,-Strength,0f);

    /// <summary>座標枠の間の回転 <paramref name="Rotation"/> で、重力の向きが変わらないか。</summary>
    internal static bool KeepsDirection(in LogicalQuaternion Rotation)=>Rotation.R.IsZero&&Rotation.F.IsZero;

    private static Vector3 ToVisual(in Logical.Vector3 Value){
        if(!Value.TryToSingle(out Vector3 Result)){throw new OverflowException();}
        return Result;
    }
}
