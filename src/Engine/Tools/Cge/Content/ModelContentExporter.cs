using System.Collections.Immutable;
using AIGameEngine.Content;
using AIGameEngine.Content.Models;
using AIGameEngine.Contracts;
namespace AIGameEngine.ContentCompiler;
public static class ModelContentExporter{
    public static async Task<ImmutableArray<string>>ExportAsync(string SourceDirectory,string DestinationDirectory,CancellationToken CancellationToken=default){
        var Index=await ModelContentCatalog.ReadAsync(Path.Combine(Path.GetFullPath(SourceDirectory),ModelContentCatalog.FileName),CancellationToken);
        var Source=new ContentAddressedStore(SourceDirectory);
        var Roots=Index.Entries.Where(static Entry=>Entry.Kind==ContentArtifactKind.Model).Select(Reference).ToArray();
        var Files=ImmutableArray<string>.Empty;
        if(Index.Entries.Length!=0){
            var Manifest=await ShippingContentManifestBuilder.BuildAsync(new ModelArtifactReader(Source,Index),Index,Roots,CancellationToken);
            if(Manifest.Entries.Length!=Index.Entries.Length){throw new InvalidDataException("Model export index contains artifacts outside its exact root dependency closure.");}
            Files=await Source.ExportAsync(Manifest.Entries.Select(static Entry=>new PublishedContentArtifact(Entry.Reference,Entry.Address)),DestinationDirectory,CancellationToken);
        }
        return Files.AddRange(await ModelContentCatalog.WriteAsync(Path.Combine(Path.GetFullPath(DestinationDirectory),ModelContentCatalog.FileName),Index,CancellationToken));
    }
    private static AssetArtifactReference Reference(ModelContentEntry Entry){
        _=AssetUri.TryParse(Entry.Uri,out var Uri,out _);return new(Uri.Key,Hash256.Parse(Entry.Hash));
    }
}
