using System.Buffers.Binary;
using System.Text.Json;

namespace AIGameEngine.Compiler;

/// <summary>
/// 常駐コンパイラーへの頼み。<see cref="CommandLine"/> は、普通のビルドがコンパイラーへ渡す引数を書いたファイル。
/// <see cref="Unsaved"/> は、保存していない編集。ファイルの中身の代わりに使う。
/// <see cref="References"/> は、ビルドしたゲームのフォルダー。部品の既定値を読むときに、参照する dll をここから探す。空なら、部品の型の一覧を書かない。
/// <see cref="ResourcesFrom"/> は、埋め込んだ素材を引き継ぐ dll。ブラウザー版は素材を dll に入れるためである。空なら引き継がない。
/// <see cref="Ahead"/> は、人が待っていない先回りの頼み。低い優先度で行う。
/// <see cref="Quick"/> は、動かす直前の頼み。ほかの頼みに割り込み、メソッドの中身だけが変わったなら、前の版との違いだけを返す。割り込まれた頼みは、後で最初から行う。
/// </summary>
internal sealed record CompileRequest(int Id,string CommandLine,string Directory,string References,string ResourcesFrom,Dictionary<string,string> Unsaved,bool Ahead,bool Quick=false);

/// <summary>返事の種類。1 つの頼みに、<see cref="Built"/> を 1 つ返し、作れたときは、残りの知らせも後から送る。</summary>
internal enum CompileStage {
    /// <summary>作ったアセンブリか、作れなかった理由。</summary>
    Built,
    /// <summary>作者の C# を動かして、部品の既定値を読み始める。次の <see cref="Types"/> までに止まったら、原因はその C# にある。</summary>
    ReadingTypes,
    /// <summary>部品の型の一覧（<c>.cge/scene.schema.json</c>）が、この版のものになった。中身が変わったなら Succeeded が真。書かなかったときは Failure に理由がある。</summary>
    Types,
    /// <summary>作った版を、普通のビルドと同じ検査にかけ始める。急がないので、相手がこのプロセスの優先度を下げる。</summary>
    Checking,
    /// <summary>作った版を、普通のビルドと同じ検査にかけた結果。</summary>
    Checked,
}

internal sealed record CompileReply(int Id,CompileStage Stage,bool Succeeded,WireDiagnostic[] Diagnostics,string Failure,int Milliseconds,params int[] Lengths);

internal sealed record WireDiagnostic(string Id,bool IsError,string Message,string Path,int Line,int Column) {
    /// <summary>普通のビルドのログと同じ形。</summary>
    public override string ToString(){
        var Kind=this.IsError?"error":"warning";
        if(this.Path.Length==0){return $"{Kind} {this.Id}: {this.Message}";}
        return $"{this.Path}({this.Line},{this.Column}): {Kind} {this.Id}: {this.Message}";
    }
}

/// <summary>標準入出力の上の、長さ付きのやり取り。ファイルは使わない。</summary>
internal static class CompilerWire {
    internal static void Write<T>(Stream To,T Value,params ReadOnlySpan<byte[]> Blobs){
        var Text=JsonSerializer.SerializeToUtf8Bytes(Value);
        Span<byte> Length=stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(Length,Text.Length);
        To.Write(Length);
        To.Write(Text);
        foreach(var Blob in Blobs){To.Write(Blob);}
        To.Flush();
    }
    /// <summary>相手が閉じたら null を返す。</summary>
    internal static async Task<T?> Read<T>(Stream From) where T:class {
        var Length=new byte[4];
        if(await From.ReadAtLeastAsync(Length,4,throwOnEndOfStream:false).ConfigureAwait(false)<4){return null;}
        return JsonSerializer.Deserialize<T>(await ReadBytes(From,BinaryPrimitives.ReadInt32LittleEndian(Length)).ConfigureAwait(false));
    }
    internal static async Task<byte[]> ReadBytes(Stream From,int Length){
        var Bytes=new byte[Length];
        await From.ReadExactlyAsync(Bytes).ConfigureAwait(false);
        return Bytes;
    }
}
