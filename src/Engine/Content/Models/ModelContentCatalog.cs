using System.Collections.Immutable;
using System.Text.Json;
using AIGameEngine.Contracts;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Content.Models;
/// <summary>
/// モデルの目録の、置き場所と読み書き。元のファイルごとに 1 つの目録へ分け、全体のファイルには、その番地の一覧だけを書く。
/// 動いているゲームは、開くモデルの分だけを読む。全部が 1 つのファイルに入った、分ける前の目録も読める。
/// </summary>
public static class ModelContentCatalog{
    public const string FileName="content-index.json";
    /// <summary>元のファイルごとの目録を置くフォルダー。ファイルの名前は、中身の番地にする。</summary>
    internal const string PartFolder="index";
    private const string Schema="cge-content-index/2";
    /// <summary>目録の全部を読む。</summary>
    public static async Task<ModelContentIndex>ReadAsync(string IndexPath,CancellationToken CancellationToken=default){
        var Bytes=await ReadFileAsync(IndexPath,CancellationToken).ConfigureAwait(false);
        if(!IsCatalog(Bytes)){return ModelContentIndex.Read(Bytes);}
        var Entries=ImmutableArray.CreateBuilder<ModelContentEntry>();
        foreach(var Source in ReadCatalog(Bytes)){Entries.AddRange((await ReadPartAsync(IndexPath,Source,CancellationToken).ConfigureAwait(false)).Entries);}
        return new(Entries.ToImmutable());
    }
    /// <summary>元のファイル 1 個の分だけを読む。そのファイルが目録に無ければ、空の目録を返す。分ける前の目録なら、全部を返す。</summary>
    public static async Task<ModelContentIndex>ReadSourceAsync(string IndexPath,string SourceUri,CancellationToken CancellationToken=default){
        var Bytes=await ReadFileAsync(IndexPath,CancellationToken).ConfigureAwait(false);
        if(!IsCatalog(Bytes)){return ModelContentIndex.Read(Bytes);}
        var Source=ReadCatalog(Bytes).FirstOrDefault(Source=>Source.SourceUri==SourceUri);
        return Source is null?new([]):await ReadPartAsync(IndexPath,Source,CancellationToken).ConfigureAwait(false);
    }
    /// <summary>変わった分だけを書き、目録を作るファイルの全部の場所を返す。一覧は最後に置き換えるので、途中で止まっても、前の目録を読める。</summary>
    public static async Task<ImmutableArray<string>>WriteAsync(string IndexPath,ModelContentIndex Index,CancellationToken CancellationToken=default){
        var Root=Path.GetDirectoryName(Path.GetFullPath(IndexPath))!;
        var Files=ImmutableArray.CreateBuilder<string>();
        var Sources=ImmutableArray.CreateBuilder<CatalogSource>();
        foreach(var (SourceUri,Address,Bytes) in Split(Index)){
            var PartPath=PartPathOf(Root,Address);
            await ReplaceAsync(PartPath,Bytes,CancellationToken).ConfigureAwait(false);
            Files.Add(PartPath);
            Sources.Add(new(SourceUri,Address.ToString()));
        }
        var Catalog=Encode(new(Schema,Sources.ToImmutable()));
        ModelContentIndex.Require(T("モデルの目録の一覧のバイト数","number of bytes of the model catalog list","bytes de la lista del catálogo de modelos","模型目录列表的字节数","모델 목록 일람의 바이트 수"),Catalog.Length,ModelContentIndex.MaximumBytes);
        await ReplaceAsync(Path.GetFullPath(IndexPath),Catalog,CancellationToken).ConfigureAwait(false);
        Files.Add(Path.GetFullPath(IndexPath));
        return Files.ToImmutable();
    }
    /// <summary>この目録を分けて書いたときの、ファイルの番地。</summary>
    internal static IEnumerable<string>PartAddresses(ModelContentIndex Index)=>Split(Index).Select(static Part=>Part.Address.ToString());
    private static IEnumerable<(string SourceUri,Hash256 Address,byte[]Bytes)>Split(ModelContentIndex Index){
        // 目録の項目は、元のファイルの順に並んでいる。
        foreach(var Group in Index.Entries.GroupBy(static Entry=>Entry.SourceUri,StringComparer.Ordinal)){
            var Bytes=new ModelContentIndex(Group).Write();
            yield return (Group.Key,Hash256.Compute(Bytes),Bytes);
        }
    }
    private static async Task<ModelContentIndex>ReadPartAsync(string IndexPath,CatalogSource Source,CancellationToken CancellationToken){
        var Address=Hash256.Parse(Source.Address);
        var Bytes=await ReadFileAsync(PartPathOf(Path.GetDirectoryName(Path.GetFullPath(IndexPath))!,Address),CancellationToken).ConfigureAwait(false);
        if(Hash256.Compute(Bytes)!=Address){throw new InvalidDataException("Content index part differs from its address: "+Source.SourceUri);}
        var Part=ModelContentIndex.Read(Bytes);
        if(Part.Entries.Any(Entry=>Entry.SourceUri!=Source.SourceUri)){throw new InvalidDataException("Content index part belongs to another source: "+Source.SourceUri);}
        return Part;
    }
    private static ImmutableArray<CatalogSource>ReadCatalog(byte[]Bytes){
        try{
            var Document=JsonSerializer.Deserialize(Bytes,ModelContentIndexJsonContext.Default.CatalogDocument)!;
            var Sources=Document.Sources;
            for(var Index=0;Index<Sources.Length;Index++){
                if(!Hash256.TryParse(Sources[Index].Address,out var Address)||!Address.IsValid){throw new InvalidDataException("Invalid content index part address.");}
                if(Index!=0&&string.CompareOrdinal(Sources[Index-1].SourceUri,Sources[Index].SourceUri)>=0){throw new InvalidDataException("Content index sources are duplicated or out of order.");}
            }
            if(!Bytes.AsSpan().SequenceEqual(Encode(Document))){throw new InvalidDataException("Noncanonical content index.");}
            return Sources;
        }catch(Exception Error)when(Error is JsonException or NullReferenceException or InvalidOperationException){throw new InvalidDataException("Invalid content index.",Error);}
    }
    /// <summary>先頭の版の名前だけを見て、分けた目録の一覧かを調べる。</summary>
    private static bool IsCatalog(byte[]Bytes){
        try{
            var Reader=new Utf8JsonReader(Bytes);
            return Reader.Read()&&Reader.TokenType==JsonTokenType.StartObject&&Reader.Read()&&Reader.TokenType==JsonTokenType.PropertyName&&Reader.ValueTextEquals("Schema")&&Reader.Read()
                &&Reader.TokenType==JsonTokenType.String&&Reader.ValueTextEquals(Schema);
        }catch(JsonException Error){throw new InvalidDataException("Invalid content index.",Error);}
    }
    private static byte[]Encode(CatalogDocument Document)=>JsonSerializer.SerializeToUtf8Bytes(Document,ModelContentIndexJsonContext.Default.CatalogDocument);
    private static string PartPathOf(string Root,Hash256 Address)=>Path.Combine(Root,PartFolder,Address+".json");
    private static async Task<byte[]>ReadFileAsync(string PathValue,CancellationToken CancellationToken){
        ModelContentIndex.Require(T("モデルの目録のバイト数","number of bytes of the model catalog","bytes del catálogo de modelos","模型目录的字节数","모델 목록의 바이트 수"),new FileInfo(PathValue).Length,ModelContentIndex.MaximumBytes);
        CancellationToken.ThrowIfCancellationRequested();
        // ブラウザーでは、描画のスレッドが、メモリの中のファイルを読む。待つと止まるので、その場で読む。
        return OperatingSystem.IsBrowser()?File.ReadAllBytes(PathValue):await File.ReadAllBytesAsync(PathValue,CancellationToken).ConfigureAwait(false);
    }
    private static async Task ReplaceAsync(string PathValue,byte[]Bytes,CancellationToken CancellationToken){
        if(new FileInfo(PathValue) is{Exists:true}Info&&Info.Length==Bytes.Length&&(await File.ReadAllBytesAsync(PathValue,CancellationToken).ConfigureAwait(false)).AsSpan().SequenceEqual(Bytes)){return;}
        Directory.CreateDirectory(Path.GetDirectoryName(PathValue)!);
        var Temporary=PathValue+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            await File.WriteAllBytesAsync(Temporary,Bytes,CancellationToken).ConfigureAwait(false);
            CancellationToken.ThrowIfCancellationRequested();
            File.Move(Temporary,PathValue,true);
        }finally{if(File.Exists(Temporary)){File.Delete(Temporary);}}
    }
    internal sealed record CatalogDocument(string Schema,ImmutableArray<CatalogSource>Sources);
    internal sealed record CatalogSource(string SourceUri,string Address);
}
