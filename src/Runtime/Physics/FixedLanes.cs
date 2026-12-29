using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
namespace CSharpGameEngine.Runtime.Physics;
/// <summary>
/// 小数 32 ビットの固定小数点の生の値を、<see cref="Count"/> 個まとめて計算する。
/// 同じ計算を 1 度だけ書き、<see cref="OneLane"/> と <see cref="FourLanes"/> のどちらで動かしても、最後の 1 ビットまで同じ答えになる。
/// あふれは調べないので、呼ぶ側が値の範囲を守る。
/// </summary>
internal interface IFixedLanes<TSelf> where TSelf:struct,IFixedLanes<TSelf> {
    static abstract int Count { get; }
    static abstract TSelf All(long Value);
    static abstract TSelf Read(ref long First,int Index);
    /// <summary><paramref name="Choice"/> が正の所は <paramref name="Positive"/>、ほかは <paramref name="Other"/>。</summary>
    static abstract TSelf Choose(TSelf Choice,TSelf Positive,TSelf Other);
    static abstract TSelf operator +(TSelf Left,TSelf Right);
    static abstract TSelf operator -(TSelf Left,TSelf Right);
    static abstract TSelf operator |(TSelf Left,TSelf Right);
    static abstract TSelf Max(TSelf Left,TSelf Right);
    static abstract TSelf Min(TSelf Left,TSelf Right);
    static abstract TSelf Abs(TSelf Value);
    /// <summary>掛けて、0 へ向けて丸める。<paramref name="Right"/> は 0 以上。</summary>
    static abstract TSelf Multiply(TSelf Left,TSelf Right);
    /// <summary>2 の 64 乗を割った値（1 小さいことがある）。<paramref name="Value"/> は 2 以上。</summary>
    static abstract TSelf Inverse(TSelf Value);
    static abstract TSelf ShiftRight(TSelf Value,int Bits);
    /// <summary>どれかのビットが立っているか。</summary>
    bool Any { get; }
    void Write(ref long First,int Index);
}
internal readonly struct OneLane(long Value):IFixedLanes<OneLane> {
    private readonly long Value=Value;
    public static int Count=>1;
    public static OneLane All(long Value)=>new(Value);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]public static OneLane Read(ref long First,int Index)=>new(Unsafe.Add(ref First,Index));
    public static OneLane Choose(OneLane Choice,OneLane Positive,OneLane Other){
        if(Choice.Value>0){ return Positive; }
        return Other;
    }
    public static OneLane operator +(OneLane Left,OneLane Right)=>new(Left.Value+Right.Value);
    public static OneLane operator -(OneLane Left,OneLane Right)=>new(Left.Value-Right.Value);
    public static OneLane operator |(OneLane Left,OneLane Right)=>new(Left.Value|Right.Value);
    public static OneLane Max(OneLane Left,OneLane Right)=>new(Math.Max(Left.Value,Right.Value));
    public static OneLane Min(OneLane Left,OneLane Right)=>new(Math.Min(Left.Value,Right.Value));
    public static OneLane Abs(OneLane Value)=>new(Math.Abs(Value.Value));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]public static OneLane Multiply(OneLane Left,OneLane Right){
        var Sign=Left.Value>>63;
        var High=Math.BigMul((ulong)((Left.Value^Sign)-Sign),(ulong)Right.Value,out var Low);
        return new(((long)((High<<32)|(Low>>32))^Sign)-Sign);
    }
    public static OneLane Inverse(OneLane Value)=>new((long)(ulong.MaxValue/(ulong)Value.Value));
    public static OneLane ShiftRight(OneLane Value,int Bits)=>new(Value.Value>>Bits);
    public bool Any=>this.Value!=0;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]public void Write(ref long First,int Index)=>Unsafe.Add(ref First,Index)=this.Value;
}
/// <summary><see cref="Avx2"/> が使える機械だけで使う。</summary>
internal readonly struct FourLanes(Vector256<long>Value):IFixedLanes<FourLanes> {
    private readonly Vector256<long>Value=Value;
    public static int Count=>4;
    public static FourLanes All(long Value)=>new(Vector256.Create(Value));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]public static FourLanes Read(ref long First,int Index)=>new(Vector256.LoadUnsafe(ref First,(nuint)Index));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]public static FourLanes Choose(FourLanes Choice,FourLanes Positive,FourLanes Other)=>new(Vector256.ConditionalSelect(Vector256.GreaterThan(Choice.Value,Vector256<long>.Zero),Positive.Value,Other.Value));
    public static FourLanes operator +(FourLanes Left,FourLanes Right)=>new(Left.Value+Right.Value);
    public static FourLanes operator -(FourLanes Left,FourLanes Right)=>new(Left.Value-Right.Value);
    public static FourLanes operator |(FourLanes Left,FourLanes Right)=>new(Left.Value|Right.Value);
    public static FourLanes Max(FourLanes Left,FourLanes Right)=>new(Vector256.Max(Left.Value,Right.Value));
    public static FourLanes Min(FourLanes Left,FourLanes Right)=>new(Vector256.Min(Left.Value,Right.Value));
    public static FourLanes Abs(FourLanes Value)=>new(Vector256.Abs(Value.Value));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]public static FourLanes Multiply(FourLanes Left,FourLanes Right){
        // 32 ビットずつに分け、筆算と同じ形で足す。
        var Sign=Vector256.GreaterThan(Vector256<long>.Zero,Left.Value);
        var Size=((Left.Value^Sign)-Sign).AsUInt32();
        var By=Right.Value.AsUInt32();
        var SizeHigh=Vector256.ShiftRightLogical(Size.AsUInt64(),32).AsUInt32();
        var ByHigh=Vector256.ShiftRightLogical(By.AsUInt64(),32).AsUInt32();
        var Result=Vector256.ShiftLeft(Avx2.Multiply(SizeHigh,ByHigh),32)+Avx2.Multiply(SizeHigh,By)+Avx2.Multiply(Size,ByHigh)+Vector256.ShiftRightLogical(Avx2.Multiply(Size,By),32);
        return new((Result.AsInt64()^Sign)-Sign);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]public static FourLanes Inverse(FourLanes Value)=>new(Vector256.Create(
        ulong.MaxValue/(ulong)Value.Value.GetElement(0),ulong.MaxValue/(ulong)Value.Value.GetElement(1),ulong.MaxValue/(ulong)Value.Value.GetElement(2),ulong.MaxValue/(ulong)Value.Value.GetElement(3)).AsInt64());
    public static FourLanes ShiftRight(FourLanes Value,int Bits)=>new(Vector256.ShiftRightArithmetic(Value.Value,Bits));
    public bool Any=>this.Value!=Vector256<long>.Zero;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]public void Write(ref long First,int Index)=>this.Value.StoreUnsafe(ref First,(nuint)Index);
}
