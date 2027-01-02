using System.Collections.Immutable;
using System.Text.Json;
using AIGameEngine.Contracts;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Content.Models;
public sealed record ModelContentEntry(string SourceUri,string Asset,string Name,ContentArtifactKind Kind,string Uri,string Hash,string Address,int EnvelopeBytes,bool LastKnownGood);
/// <summary>
/// ビルドツールとランタイムローダーで共有する、ソースセレクターから厳密なアーティファクトへのマッピング。
/// ファイルには、元のファイルごとに分けて置く（<see cref="ModelContentCatalog"/>）。
/// </summary>
public sealed class ModelContentIndex:IContentArtifactLocator{
    private const string Schema="cge-content-index/1";
    /// <summary>目録のファイル 1 個の大きさの上限。</summary>
    internal const int MaximumBytes=64*1024*1024;
    /// <summary>元のファイル 1 個から作る中身の数の上限。モデル 1 個が持てる依存先の数に、モデル自身を足した数。</summary>
    internal const int MaximumSourceEntries=65536;
    /// <summary>ゲーム全体の中身の数の上限。</summary>
    internal const int MaximumEntries=1024*1024;
    private readonly ImmutableDictionary<AssetArtifactReference,Hash256>ByReference;
    public ImmutableArray<ModelContentEntry>Entries{get;}
    public ModelContentIndex(IEnumerable<ModelContentEntry>Entries){
        var Ordered=Entries.OrderBy(E=>E.SourceUri,StringComparer.Ordinal).ThenBy(E=>E.Uri,StringComparer.Ordinal).ToImmutableArray();
        Require(T("ゲーム全体のモデルの中身","total model content of the game","contenido de modelos de todo el juego","整个游戏的模型内容","게임 전체의 모델 내용"),Ordered.Length,MaximumEntries);
        foreach(var Source in Ordered.GroupBy(static Entry=>Entry.SourceUri)){RequireSource(Source.Key,Source.Count());}
        var Builder=ImmutableDictionary.CreateBuilder<AssetArtifactReference,Hash256>();
        var Keys=new HashSet<AssetKey>();
        var Ids=new Dictionary<string,AssetId>(StringComparer.Ordinal);
        var Paths=new Dictionary<AssetId,string>();
        foreach(var Entry in Ordered){
            if(!AssetId.TryParse(Entry.Asset,out var Asset)||!AssetUri.TryParse(Entry.Uri,out var Uri,out _)||Uri.Key.AssetId!=Asset||!Hash256.TryParse(Entry.Hash,out var Hash)||!Hash.IsValid||!Hash256.TryParse(Entry.Address,out var Address)||!Address.IsValid||!ContentArtifactCodec.IsKnownKind(Entry.Kind)||Entry.EnvelopeBytes<=0||Entry.EnvelopeBytes>512*1024*1024){throw new InvalidDataException("Invalid content index identity, kind or size.");}
            if(string.IsNullOrWhiteSpace(Entry.SourceUri)||Entry.SourceUri.Contains('\\')||Entry.SourceUri.StartsWith('/')||Entry.SourceUri.Split('/').Any(P=>P is ".." or "." or "")||Entry.SourceUri.Contains(':')||Entry.SourceUri.Any(char.IsControl)||!Entry.SourceUri.IsNormalized(System.Text.NormalizationForm.FormC)){throw new InvalidDataException("Invalid content index source URI.");}
            if(!Keys.Add(Uri.Key)){throw new InvalidDataException("Duplicate content index key.");}
            if(Ids.TryGetValue(Entry.SourceUri,out var Existing)&&Existing!=Asset||Paths.TryGetValue(Asset,out var Path)&&Path!=Entry.SourceUri){throw new InvalidDataException("Conflicting source and asset identity mapping.");}
            Ids[Entry.SourceUri]=Asset;Paths[Asset]=Entry.SourceUri;
            Builder.Add(new(Uri.Key,Hash),Address);
        }
        this.Entries=Ordered;
        this.ByReference=Builder.ToImmutable();
    }
    /// <summary>数が上限を超えていれば、種類、今の数、上限を 1 つの文にして断る。</summary>
    internal static void Require(string Kind,long Count,long Maximum){
        if(Count>Maximum){throw new InvalidDataException(T(string.Create(System.Globalization.CultureInfo.InvariantCulture,$"IMP803: {Kind}が {Count:N0} で、上限の {Maximum:N0} を超えています。"),string.Create(System.Globalization.CultureInfo.InvariantCulture,$"IMP803: {Kind} is {Count:N0}, over the limit of {Maximum:N0}."),string.Create(System.Globalization.CultureInfo.InvariantCulture,$"IMP803: {Kind} es {Count:N0} y supera el límite de {Maximum:N0}."),string.Create(System.Globalization.CultureInfo.InvariantCulture,$"IMP803: {Kind}为 {Count:N0}，超过上限 {Maximum:N0}。"),string.Create(System.Globalization.CultureInfo.InvariantCulture,$"IMP803: {Kind}이(가) {Count:N0}(으)로 상한 {Maximum:N0}을(를) 넘었습니다.")));}
    }
    internal static void RequireSource(string SourceUri,long Count)=>Require(T("「","“","«","“","‘")+SourceUri+T("」から作る中身の数","” content count","»: número de contenidos","”生成的内容数量","’(으)로 만드는 내용 수"),Count,MaximumSourceEntries);
    public bool TryResolve(AssetArtifactReference Reference,out Hash256 Address)=>this.ByReference.TryGetValue(Reference,out Address);
    public AssetArtifactReference Resolve(string SourceUri,ContentArtifactKind Kind,string?Name=null){
        var Matches=this.Entries.Where(E=>E.SourceUri==SourceUri&&E.Kind==Kind&&(Name is null||E.Name==Name)).Take(2).ToArray();
        if(Matches.Length==0){throw new KeyNotFoundException("Content selector was not found: "+SourceUri);}
        if(Matches.Length!=1){throw new InvalidDataException("Content selector is ambiguous; specify its name.");}
        return new(AssetUri.Parse(Matches[0].Uri).Key,Hash256.Parse(Matches[0].Hash));
    }
    public byte[]Write(){
        var Bytes=JsonSerializer.SerializeToUtf8Bytes(new IndexDocument(Schema,this.Entries),ModelContentIndexJsonContext.Default.IndexDocument);
        Require(T("モデルの目録のバイト数","number of bytes of the model catalog","bytes del catálogo de modelos","模型目录的字节数","모델 목록의 바이트 수"),Bytes.Length,MaximumBytes);
        return Bytes;
    }
    public static ModelContentIndex Read(byte[]Bytes){
        Require(T("モデルの目録のバイト数","number of bytes of the model catalog","bytes del catálogo de modelos","模型目录的字节数","모델 목록의 바이트 수"),Bytes.Length,MaximumBytes);
        try{
            var Document=JsonSerializer.Deserialize(Bytes,ModelContentIndexJsonContext.Default.IndexDocument)??throw new InvalidDataException("Missing content index.");
            if(Document.Schema!=Schema||Document.Entries.IsDefault){throw new InvalidDataException("Unsupported content index schema.");}
            var Result=new ModelContentIndex(Document.Entries);
            if(!Bytes.AsSpan().SequenceEqual(Result.Write())){throw new InvalidDataException("Noncanonical content index.");}
            return Result;
        }catch(Exception Error) when(Error is JsonException or ArgumentException or NullReferenceException){throw new InvalidDataException("Invalid content index.",Error);}
    }
    internal sealed record IndexDocument(string Schema,ImmutableArray<ModelContentEntry>Entries);
}
