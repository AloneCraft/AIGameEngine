using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace CSharpGameEngine.Entities;

/// <summary>SoA列を分ける単位。すべての列で同じ。</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ChunkLayout {
    public const int Shift=12;
    public const int Size=1<<Shift;
}

/// <summary>SoA列の物理ストレージ。論理長は所有者が管理する。</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ChunkList<T>{
    private const int ChunkShift=ChunkLayout.Shift;
    private const int ChunkSize=ChunkLayout.Size;
    private const int ChunkMask=ChunkSize-1;

    private T[][]Chunks=[];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void EnsureCapacity(int RequiredCount){
        Debug.Assert(RequiredCount>=0,"RequiredCount must be non-negative.");
        if(RequiredCount==0){
            return;
        }
        var ChunkIndex=(RequiredCount-1)>>ChunkShift;
        if(ChunkIndex>=this.Chunks.Length){
            int Length;
            if(this.Chunks.Length==0){
                Length=1;
            }else{
                Length=this.Chunks.Length;
            }
            while(Length<=ChunkIndex){
                Length<<=1;
            }
            Array.Resize(ref this.Chunks,Length);
        }
        if(this.Chunks[ChunkIndex]is null){
            this.Chunks[ChunkIndex]=new T[ChunkSize];
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref T GetRefUnchecked(int Index){
        return ref this.Chunks[Index>>ChunkShift][Index&ChunkMask];
    }

    public void SwapUnchecked(int First,int Second)=>
        (this.GetRefUnchecked(First),this.GetRefUnchecked(Second))=(this.GetRefUnchecked(Second),this.GetRefUnchecked(First));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearAtUnchecked(int Index){
        if(RuntimeHelpers.IsReferenceOrContainsReferences<T>()){
            this.GetRefUnchecked(Index)=default!;
        }
    }
}

/// <summary>位置表・構造変更キュー用の論理長を持つ内部バッファ。</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ChunkBuffer<T>{
    private readonly ChunkList<T>Items=new();

    public int Count { get;private set; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(T Item){
        var Index=this.Count;
        this.Items.EnsureCapacity(Index+1);
        this.Items.GetRefUnchecked(Index)=Item;
        this.Count=Index+1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref T GetRefUnchecked(int Index){
        Debug.Assert((uint)Index<(uint)this.Count,"Buffer index must be within Count.");
        return ref this.Items.GetRefUnchecked(Index);
    }

    public void Clear(){
        if(RuntimeHelpers.IsReferenceOrContainsReferences<T>()){
            for(var Index=0;Index<this.Count;Index++){
                this.Items.ClearAtUnchecked(Index);
            }
        }
        this.Count=0;
    }

    public bool TryRemoveLast(out T Item){
        if(this.Count==0){ Item=default!;return false; }
        var Index=--this.Count;
        Item=this.Items.GetRefUnchecked(Index);
        this.Items.ClearAtUnchecked(Index);
        return true;
    }
}
