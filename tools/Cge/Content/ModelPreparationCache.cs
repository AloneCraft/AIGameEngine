using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CSharpGameEngine.Content;
using CSharpGameEngine.Contracts;
namespace CSharpGameEngine.ContentCompiler;
/// <summary>
/// 入力も道具も変わらないモデルの準備を、次の組み立てで使い回す。記録には保管庫の中身の番地だけを残す。
/// 保管庫から中身が消えていれば、使い回さずに準備をやり直す。
/// </summary>
internal sealed class ModelPreparationCache(ContentAddressedStore Store,string DirectoryPath,IEnumerable<string>ToolPaths) {
    private const int MaximumBytes=16*1024*1024;
    private sealed record Row(string Uri,string Name,ContentArtifactKind Kind,string Hash,string Address,int Bytes,string[]Dependencies);
    private sealed record Record(string Key,Row[]Rows);
    private readonly Lazy<Hash256>Tools=new(()=>HashTools(ToolPaths));
    internal async Task<PreparedModelSource?>FindAsync(AssetId AssetId,string SourceUri,Hash256 SourceHash,Hash256 OptionsHash,string ImporterIdentity,CancellationToken CancellationToken){
        var PathValue=this.PathOf(AssetId);
        if(!File.Exists(PathValue)||new FileInfo(PathValue).Length>MaximumBytes){ return null; }
        try {
            var Saved=JsonSerializer.Deserialize<Record>(await File.ReadAllBytesAsync(PathValue,CancellationToken));
            if(Saved?.Rows is not{ Length:>0 }Rows||Saved.Key!=this.KeyOf(SourceUri,SourceHash,OptionsHash,ImporterIdentity)){ return null; }
            var Artifacts=ImmutableArray.CreateBuilder<PreparedModelArtifact>(Rows.Length);
            foreach(var Item in Rows){
                var Key=AssetUri.Parse(Item.Uri).Key;
                var Address=Hash256.Parse(Item.Address);
                if(Key.AssetId!=AssetId||!Store.Contains(Address)){ return null; }
                Artifacts.Add(new(Key,Item.Kind,Item.Name,[],new(Key,Hash256.Parse(Item.Hash)),Address,[..Item.Dependencies.Select(static Text=>AssetUri.Parse(Text).Key)],Item.Bytes));
            }
            return ModelArtifactPreparation.Stored(Store,AssetId,SourceUri,Artifacts.MoveToImmutable(),SourceHash,OptionsHash,ModelArtifactPreparation.CurrentToolVersion,ImporterIdentity);
        }catch(Exception Error)when(Error is JsonException or ArgumentException or FormatException){ return null; }
    }
    /// <summary>保管庫へ書き終えた準備を記録する。</summary>
    internal async Task<PreparedModelSource>SaveAsync(PreparedModelSource Source,CancellationToken CancellationToken){
        var Node=Source.Nodes[0];
        var Saved=new Record(this.KeyOf(Source.SourceUri,Node.SourceHash,Node.OptionsHash,Node.ImporterIdentity),[..Source.Artifacts.Select(static Item=>new Row(
            new AssetUri(Item.Key).ToString(),Item.Name,Item.Kind,Item.Reference.ContentHash.ToString(),Item.Address.ToString(),Item.EnvelopeBytes,[..Item.Dependencies.Select(static Key=>new AssetUri(Key).ToString())]))]);
        Directory.CreateDirectory(DirectoryPath);
        var Destination=this.PathOf(Source.AssetId);
        var Temporary=Destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            await File.WriteAllBytesAsync(Temporary,JsonSerializer.SerializeToUtf8Bytes(Saved),CancellationToken);
            File.Move(Temporary,Destination,true);
        } finally { if(File.Exists(Temporary)){ File.Delete(Temporary); } }
        return Source;
    }
    private string PathOf(AssetId AssetId)=>Path.Combine(DirectoryPath,AssetId+".json");
    private string KeyOf(string SourceUri,Hash256 SourceHash,Hash256 OptionsHash,string ImporterIdentity)=>
        Hash256.Compute(Encoding.UTF8.GetBytes(string.Join('\n',"cge-prepared/1",ModelArtifactPreparation.CurrentToolVersion,this.Tools.Value,SourceUri,SourceHash,OptionsHash,ImporterIdentity))).ToString();
    /// <summary>準備に使う道具と、それが読む部品のどれかが変われば、値が変わる。</summary>
    private static Hash256 HashTools(IEnumerable<string>ToolPaths){
        using var Text=new MemoryStream();
        var Folders=ToolPaths.Select(static Item=>Path.GetDirectoryName(Path.GetFullPath(Item))!).Append(AppContext.BaseDirectory).Select(Path.TrimEndingDirectorySeparator)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
        foreach(var Folder in Folders){
            foreach(var Library in Directory.EnumerateFiles(Folder,"*.dll").Order(StringComparer.OrdinalIgnoreCase)){
                Text.Write(Encoding.UTF8.GetBytes(Path.GetFileName(Library)+"\n"));
                using var Stream=File.OpenRead(Library);
                Text.Write(SHA256.HashData(Stream));
            }
        }
        return Hash256.Compute(Text.ToArray());
    }
}
