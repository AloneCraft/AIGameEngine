using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using CSharpGameEngine.Contracts;

namespace CSharpGameEngine.Content;

/// <summary>
/// 検査が済んだ素材の中身。素材は中身から作った名前で保存するので、同じ中身を何度も読み直して検査しなくてよい。
/// 印は配列に付け、配列が使われなくなれば一緒に消える。検査済みの配列は書き換えない。
/// </summary>
internal static class VerifiedEnvelopes {
    /// <summary>
    /// 使い終わった中身も残しておく量（バイト）を、プロセスの始めに <see cref="AppContext"/> で決める名前。同じ素材を何度も読み直す編集用のプロセスが使う。
    /// </summary>
    internal const string KeptBytesName="CSharpGameEngine.KeptContentBytes";
    internal sealed record Verified(Hash256 Address,ContentArtifact Artifact){
        /// <summary>書き直しても同じバイト列になることを確かめた。</summary>
        internal volatile bool Canonical;
    }
    private readonly record struct Known(long Length,DateTime Written,WeakReference<byte[]> Bytes);

    private static readonly ConditionalWeakTable<byte[],Verified>Marks=[];
    private static readonly ConcurrentDictionary<string,Known>Files=new(StringComparer.Ordinal);
    private static readonly Lock Gate=new();
    private static readonly LinkedList<byte[]>Kept=[];
    private static readonly Dictionary<byte[],LinkedListNode<byte[]>>Places=[];
    private static readonly long MostKept=AppContext.GetData(KeptBytesName) is long Bytes?Bytes:0;
    /// <summary>ファイルの中身、取り出した本体、読み込んだ結果の 3 つが残る。</summary>
    private const long Copies=3;
    private static long KeptBytes;

    internal static Verified? Find(ReadOnlyMemory<byte>Bytes)=>
        MemoryMarshal.TryGetArray(Bytes,out var Part)&&Part.Array is { } Whole&&Part.Offset==0&&Part.Count==Whole.Length&&Marks.TryGetValue(Whole,out var Found)?Found:null;

    /// <summary>中身を検査して読む。検査済みの中身なら、前の結果を返す。</summary>
    internal static bool TryRead(ReadOnlyMemory<byte>Bytes,out Verified? Result,out ContentArtifactError Error){
        Error=ContentArtifactError.None;
        Result=Find(Bytes);
        if(Result is not null){ return true; }
        if(!ContentArtifactCodec.TryRead(Bytes.Span,out var Artifact,out Error)||Artifact is null){ return false; }
        Result=new(AddressOf(Bytes),Artifact);
        return true;
    }

    internal static Hash256 AddressOf(ReadOnlyMemory<byte>Bytes)=>Find(Bytes)?.Address??Hash256.FromBytes(SHA256.HashData(Bytes.Span));

    /// <summary>前に検査したときからファイルが変わっていなければ、その中身。</summary>
    internal static byte[]? FindFile(FileInfo File){
        if(!Files.TryGetValue(File.FullName,out var Found)||!Found.Bytes.TryGetTarget(out var Bytes)
            ||Found.Length!=File.Length||Found.Written!=File.LastWriteTimeUtc){ return null; }
        Keep(Bytes);
        return Bytes;
    }
    internal static void Add(FileInfo File,byte[]Bytes,Verified Result){
        Marks.AddOrUpdate(Bytes,Result);
        Files[File.FullName]=new(File.Length,File.LastWriteTimeUtc,new(Bytes));
        Keep(Bytes);
    }
    /// <summary>最後に使ったものとして残す。1 つで上限の半分を超えるものは残さない。ほかの中身をすべて追い出してしまうためである。</summary>
    private static void Keep(byte[]Bytes){
        if(Copies*Bytes.Length>MostKept/2){ return; }
        lock(Gate){
            if(Places.Remove(Bytes,out var Place)){ Kept.Remove(Place); }
            else { KeptBytes+=Copies*Bytes.Length; }
            Places.Add(Bytes,Kept.AddLast(Bytes));
            while(KeptBytes>MostKept&&Kept.First is { }Oldest){
                Kept.RemoveFirst();
                Places.Remove(Oldest.Value);
                KeptBytes-=Copies*Oldest.Value.Length;
            }
        }
    }
}
