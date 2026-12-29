using System.Runtime.CompilerServices;
using CSharpGameEngine.Numerics;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;
namespace CSharpGameEngine.Runtime.Physics;
/// <summary>物の近くの狭い範囲を、小数 32 ビットの固定小数点で計算する道具。論理座標との受け渡しも、ここで行う。</summary>
internal static class Fixed64Math {
    internal static readonly Fixed64 Unit=Of(1L<<32);
    internal static readonly Fixed64 OneHalf=Of(1L<<31);
    /// <summary>生の値から作る。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]internal static Fixed64 Of(long Raw)=>new(new(Raw));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]internal static Fixed64 Whole(int Value)=>Of((long)Value<<32);
    internal static bool TryNarrow(LogicalScalar Value,out Fixed64 Result){
        var Success=Value.TryToScaledInt64(32,out var Bits);
        Result=Of(Bits);
        return Success;
    }
    /// <exception cref="OverflowException">64 ビットに収まらない。</exception>
    internal static Fixed64 Narrow(LogicalScalar Value){
        if(!TryNarrow(Value,out var Result)){ throw new OverflowException(); }
        return Result;
    }
    internal static LogicalScalar Widen(Fixed64 Value){
        if(!LogicalScalar.TryFromScaledInt64(Value.Raw.Value,32,out var Result)){
            throw new OverflowException();
        }
        return Result;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]internal static Fixed64 Min(Fixed64 Left,Fixed64 Right)=>Of(Math.Min(Left.Raw.Value,Right.Raw.Value));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]internal static Fixed64 Max(Fixed64 Left,Fixed64 Right)=>Of(Math.Max(Left.Raw.Value,Right.Raw.Value));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]internal static Fixed64 Abs(Fixed64 Value)=>Of(checked(Math.Abs(Value.Raw.Value)));
}
/// <summary>物の重心から見た場所か向き。</summary>
internal readonly record struct Fixed64Vector(Fixed64 R,Fixed64 U,Fixed64 F) {
    internal static Fixed64Vector Narrow(Logical.Vector3 Value)=>new(Fixed64Math.Narrow(Value.R),Fixed64Math.Narrow(Value.U),Fixed64Math.Narrow(Value.F));
    internal Logical.Vector3 Widen()=>new(Fixed64Math.Widen(this.R),Fixed64Math.Widen(this.U),Fixed64Math.Widen(this.F));
    public static Fixed64Vector operator+(Fixed64Vector Left,Fixed64Vector Right)=>new(Left.R+Right.R,Left.U+Right.U,Left.F+Right.F);
    public static Fixed64Vector operator-(Fixed64Vector Left,Fixed64Vector Right)=>new(Left.R-Right.R,Left.U-Right.U,Left.F-Right.F);
    public static Fixed64Vector operator*(Fixed64Vector Value,Fixed64 Scale)=>new(Value.R*Scale,Value.U*Scale,Value.F*Scale);
    internal Fixed64 Dot(Fixed64Vector Other)=>this.R*Other.R+this.U*Other.U+this.F*Other.F;
    /// <summary>成分ごとの大きさ。</summary>
    internal Fixed64Vector Size=>new(Fixed64Math.Abs(this.R),Fixed64Math.Abs(this.U),Fixed64Math.Abs(this.F));
}
/// <summary>剛体の向き。それぞれ、物の +R、+U、+F が世界で向く先。</summary>
internal readonly record struct Fixed64Axes(Fixed64Vector R,Fixed64Vector U,Fixed64Vector F) {
    /// <param name="Rotation">長さが 1 の四元数。</param>
    internal static Fixed64Axes Narrow(LogicalQuaternion Rotation){
        var (R,U,F,W)=(Fixed64Math.Narrow(Rotation.R),Fixed64Math.Narrow(Rotation.U),Fixed64Math.Narrow(Rotation.F),Fixed64Math.Narrow(Rotation.W));
        var (RR,UU,FF)=(Twice(R*R),Twice(U*U),Twice(F*F));
        var (RU,RF,UF)=(Twice(R*U),Twice(R*F),Twice(U*F));
        var (WR,WU,WF)=(Twice(W*R),Twice(W*U),Twice(W*F));
        var Unit=Fixed64Math.Unit;
        return new(new(Unit-UU-FF,RU+WF,RF-WU),new(RU-WF,Unit-RR-FF,UF+WR),new(RF+WU,UF-WR,Unit-RR-UU));
        static Fixed64 Twice(Fixed64 Value)=>Value+Value;
    }
    internal Fixed64Vector Rotate(Fixed64Vector Value)=>this.R*Value.R+this.U*Value.U+this.F*Value.F;
}
