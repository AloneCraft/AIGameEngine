using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CSharpGameEngine.Effects;

/// <summary>格子の目 1 つの値。<c>int</c> と <c>uint</c> だけを持てる。足す順番で結果が変わらないようにするためである。</summary>
/// <param name="Count">目の数。</param>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class EffectCellsAttribute(int Count):Attribute {
    public int Count { get; }=Count;
}

/// <summary>
/// 粒と粒が値を渡し合う格子。段の引数が <c>ref</c> なら足し、<c>in</c> なら読む。
/// 範囲の外へ足した値は捨て、範囲の外は 0 と読む。CPU と GPU で同じ決まりにする。
/// </summary>
public readonly struct EffectGrid<T> where T:unmanaged {
    private readonly T[]Values;

    public EffectGrid(int Count){
        if(RuntimeHelpers.IsReferenceOrContainsReferences<T>()||Unsafe.SizeOf<T>()%sizeof(int)!=0){
            throw new ArgumentException($"{typeof(T)} must hold only int and uint values.",nameof(T));
        }
        this.Values=new T[Count];
    }

    public T this[int At] {
        get {
            if((uint)At<(uint)this.Values.Length){ return this.Values[At]; }
            return default;
        }
    }

    /// <summary>値の 1 つずつを足す。複数のスレッドから同時に呼べる。</summary>
    public void Add(int At,T Value){
        if((uint)At>=(uint)this.Values.Length){ return; }
        var Sums=MemoryMarshal.Cast<T,int>(this.Values.AsSpan(At,1));
        var Parts=MemoryMarshal.Cast<T,int>(MemoryMarshal.CreateReadOnlySpan(ref Value,1));
        for(var Index=0;Index<Parts.Length;Index++){ Interlocked.Add(ref Sums[Index],Parts[Index]); }
    }

    public void Clear()=>this.Values.AsSpan().Clear();
}
