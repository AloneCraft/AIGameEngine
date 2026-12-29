using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace CSharpGameEngine.Entities;

/// <summary>
/// 変更番号の列。行ごとの番号に加えて、チャンクごとに「最後に変わった番号」を持つ。
/// システムの間で取った番号と比べると、チャンクの番号が新しくなければ、中の行もすべて新しくない。そのため行を見ずに飛ばせる。
/// システムの実行中に <c>SetComponentEnabled</c> などを呼ぶと、行の番号がチャンクの番号より新しくなることはある。どちらもそのシステムより前の境界より新しいので、結果は変わらない。
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ChangeVersionColumn {
    private readonly ChunkList<ChangeVersion>Rows=new();
    private ChangeVersion[]Chunks=[];

    public void EnsureCapacity(int RequiredCount){
        this.Rows.EnsureCapacity(RequiredCount);
        var Required=(RequiredCount+ChunkLayout.Size-1)>>ChunkLayout.Shift;
        if(Required>this.Chunks.Length){ Array.Resize(ref this.Chunks,Math.Max(Required,this.Chunks.Length*2)); }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ChangeVersion GetUnchecked(int Index)=>this.Rows.GetRefUnchecked(Index);

    /// <summary>行を書き換えたことを記録する。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkUnchecked(int Index,ChangeVersion Version){
        this.Rows.GetRefUnchecked(Index)=Version;
        // 同じチャンクを複数のスレッドが受け持つ。毎行書くと、同じキャッシュ行を取り合って並列にした効果が消える。
        ref var Chunk=ref this.Chunks[Index>>ChunkLayout.Shift];
        if(Chunk.Value!=Version.Value){ Chunk=Version; }
    }

    /// <summary>削除で空いた行へ別の行を移す。移った行の方が新しければ、移った先のチャンクの番号も進める。新しさは <paramref name="Latest"/> からの古さで比べるので、番号が一巡しても取り違えない。</summary>
    public void MoveUnchecked(int From,int To,ChangeVersion Latest){
        var Version=this.Rows.GetRefUnchecked(From);
        this.Rows.GetRefUnchecked(To)=Version;
        ref var Chunk=ref this.Chunks[To>>ChunkLayout.Shift];
        if(unchecked(Latest.Value-Version.Value)<unchecked(Latest.Value-Chunk.Value)){ Chunk=Version; }
    }

    /// <summary>2 つの行を入れ替える。どちらのチャンクも、入ってきた行より古くならない。</summary>
    public void SwapUnchecked(int First,int Second,ChangeVersion Latest){
        var Version=this.Rows.GetRefUnchecked(First);
        this.MoveUnchecked(Second,First,Latest);
        this.Rows.GetRefUnchecked(Second)=Version;
        this.MoveUnchecked(Second,Second,Latest);
    }

    public bool IsChunkNewerThan(int Chunk,ChangeVersion Since)=>this.Chunks[Chunk].IsNewerThan(Since);
}
