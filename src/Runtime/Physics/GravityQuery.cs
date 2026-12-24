using System.Numerics;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Runtime.Physics;

/// <summary>
/// 「この場所の重力」を答える、ただ一つの入口。重力の値と向きはここだけに書き、使う側は必ずここへ聞く。
/// 使う側ごとに値がわずかに違うのは、入口を一つにする前の動きを保つため。値をそろえると動きが変わる。
/// </summary>
internal static class GravityQuery{
    /// <summary>剛体、キャラクター、浮力が受ける加速度（m/s²）。<paramref name="Position"/> は、受ける物の場所。</summary>
    internal static Logical.Vector3 At(in Logical.Vector3 Position)=>default;

    /// <summary>作者が強さを決めた粒子の加速度。向きだけを、その場所の重力に合わせる。</summary>
    internal static Logical.Vector3 Toward(in Logical.Vector3 Position,LogicalScalar Strength)=>default;

    /// <summary>乗り物の静止の荷重を決める強さ（m/s²）。</summary>
    internal static LogicalScalar RestingStrength=>default;

    /// <summary>布と髪の、見た目だけの計算に使う加速度（m/s²）。物理へは戻さない。</summary>
    internal static Vector3 Visual=>default;

    /// <summary>作者が強さを決めた、見た目だけの粒子の加速度。</summary>
    internal static Vector3 VisualToward(float Strength)=>default;

    /// <summary>座標枠の間の回転 <paramref name="Rotation"/> で、重力の向きが変わらないか。</summary>
    internal static bool KeepsDirection(in LogicalQuaternion Rotation)=>default;
}
