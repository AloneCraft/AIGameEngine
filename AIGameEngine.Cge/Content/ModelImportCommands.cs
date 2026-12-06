using System.Text.Json;
using AIGameEngine.Contracts;
using AIGameEngine.Engine.Content;
using AIGameEngine.Engine.Core;
using AIGameEngine.Cooking.Interchange;
namespace AIGameEngine.Cge.Content;
internal static class ModelImportCommands{
    private static readonly StableId ImplicitAssetNamespace=StableId.Parse("b00b52c8-1e3e-56ed-8f47-c4569aa8ad73");
    internal static async Task<int?>TryRunAsync(string[]Arguments,CancellationToken CancellationToken){
        if(Arguments.Length!=0&&Arguments[0]=="compile-project"){return await ModelProjectCommands.RunAsync(Arguments,CancellationToken);}
        if(Arguments.Length==0||Arguments[0]is not("compile"or"import-ir"or"inspect"or"explain")){return null;}
        try{
            if(Arguments.Length<2){throw new ArgumentException("A source or CGEX file is required.");}
            if(Arguments[0]=="inspect"){
                if(Arguments.Length!=2){throw new ArgumentException("inspect takes one CGEX path.");}
                var Info=new FileInfo(Arguments[1]);
                if(Info.Length>InterchangeCodec.DefaultMaximumBytes){throw new InvalidDataException("IMP803: interchange file exceeds its bound.");}
                var Document=InterchangeCodec.Read(await File.ReadAllBytesAsync(Arguments[1],CancellationToken));
                Console.WriteLine(JsonSerializer.Serialize(new{
                    Schema="cge-import-summary/1",Document.SchemaVersion,Document.Space,Document.Provenance.SourceUri,
                    Meshes=Document.Meshes.Length,Materials=Document.Materials.Length,Nodes=Document.Nodes.Length,Skeletons=Document.Skeletons.Length,
                    Clips=Document.Clips.Take(256).Select(Clip=>new{Clip.Name,Clip.StartSeconds,Clip.EndSeconds}),Truncated=Document.Clips.Length>256
                }));
                return 0;
            }
            var Project=Directory.GetCurrentDirectory();
            string?Cook=null;
            string?Output=null;
            string?Identity=null;
            string?Asset=null;
            string?ResourcesModule=null;
            var Modules=new List<(string ModulePath,bool ProjectModule)>();
            var Options=new SortedDictionary<string,string>(StringComparer.Ordinal);
            var Verify=false;
            for(var Index=2;Index<Arguments.Length;Index++){
                switch(Arguments[Index]){
                    case"--project"when Index+1<Arguments.Length:Project=Arguments[++Index];break;
                    case"--cook"when Index+1<Arguments.Length:Cook=Arguments[++Index];break;
                    case"--module"when Index+1<Arguments.Length:Modules.Add((Arguments[++Index],true));break;
                    case"--out"when Index+1<Arguments.Length:Output=Arguments[++Index];break;
                    case"--importer"when Index+1<Arguments.Length:Identity=Arguments[++Index];break;
                    case"--asset"when Index+1<Arguments.Length:Asset=Arguments[++Index];break;
                    case"--resources-module"when Index+1<Arguments.Length:ResourcesModule=Arguments[++Index];break;
                    case"--verify":Verify=true;break;
                    case"--option"when Index+1<Arguments.Length:
                        var Pair=Arguments[++Index];
                        var Separator=Pair.IndexOf('=');
                        if(Separator<1||!Options.TryAdd(Pair[..Separator],Pair[(Separator+1)..])){throw new ArgumentException("--option requires a unique name=value pair.");}
                        break;
                    default:throw new ArgumentException("Unknown or incomplete option: "+Arguments[Index]);
                }
            }
            if(Cook is null||Modules.Count==0){throw new ArgumentException("--cook <AIGameEngine.Cge.dll> and --module <module.dll> are required.");}
            Project=Path.GetFullPath(Project);
            var Cache=Path.Combine(Project,"obj","cge-content");
            var Registry=await ImporterRegistry.DiscoverAsync(Cook,Modules,Path.Combine(Cache,"registry"),CancellationToken);
            var Extension=Path.GetExtension(Arguments[1]);
            var Candidates=Registry.Candidates(Extension);
            if(Arguments[0]=="explain"){
                Console.WriteLine(JsonSerializer.Serialize(new{Schema="cge-import-explain/1",Candidates,Sniff="NotEvaluated",SourceMetadata="NotInspected",PinnedImporter=Identity}));
                return 0;
            }
            if(Output is null){throw new ArgumentException("import-ir requires --out <file.cgex>.");}
            var FullSource=ModelImportClient.Resolve(Project,Arguments[1]);
            var SourceUri=Path.GetRelativePath(Project,FullSource).Replace('\\','/');
            var MetadataPath=ModelImportClient.Resolve(Project,SourceUri+".meta");
            Hash256?MetadataHash=null;
            if(File.Exists(MetadataPath)){
                var Read=await ModelSourceMetadata.ReadAsync(FullSource,SourceUri,CancellationToken);var Metadata=Read.Metadata;
                if(Metadata.SourceUri!=SourceUri||(Identity is not null&&Identity!=Metadata.Importer)||(Asset is not null&&Asset!=Metadata.AssetId.ToString())){throw new InvalidDataException("IMP007: explicit importer/identity or project-relative source URI disagrees with metadata.");}
                MetadataHash=Read.Hash;
                Identity=Metadata.Importer;Asset=Metadata.AssetId.ToString();
                foreach(var Option in Metadata.Options){if(!Options.ContainsKey(Option.Key)){Options.Add(Option.Key,Option.Value);}}
            }
            if(Identity is null){
                if(Candidates.Count==0){throw new InvalidDataException("IMP002: no importer is registered for this source extension.");}
                if(Candidates.Count!=1){throw new InvalidDataException("IMP003: choose a registered importer explicitly with --importer.");}
                Identity=Candidates[0].Identity;
            }
            AssetId AssetId;
            if(Asset is null){
                AssetId=new AssetId(StableId.FromName(ImplicitAssetNamespace,SourceUri.Normalize(System.Text.NormalizationForm.FormC)));
            }else{
                AssetId=Contracts.AssetId.Parse(Asset);
            }
            if(Asset is null){Console.Error.WriteLine($"{SourceUri}: warning IMP001: using implicit AssetId {AssetId}; explicit metadata integration is pending.");}
            var Registration=Registry.Resolve(Identity,Extension);
            var Result=await new ModelImportClient(Cook,Path.Combine(Cache,"ir-cache")).ImportAsync(Registration,AssetId,Project,Arguments[1],Options,Verify,CancellationToken);
            foreach(var Diagnostic in Result.Diagnostics){Console.Error.WriteLine(Diagnostic);}
            if(Result.Document is null){return 1;}
            if(!await ModelSourceMetadata.UnchangedAsync(MetadataPath,MetadataHash,CancellationToken)){throw new InvalidDataException("IMP901: metadata changed during import; output was not published.");}
            if(Arguments[0]=="compile"){
                var ContentRoot=Path.GetFullPath(Output);
                if(File.Exists(ContentRoot)){throw new InvalidDataException("IMP006: compile output must be a directory.");}
                var Resolved=Cooking.ImportOptions.Resolve(Registration.Descriptor,Registration.Processors,Options);
                var OptionsHash=Hash256.Compute(JsonSerializer.SerializeToUtf8Bytes(Resolved));
                var Resources=await new ModelResourceClient(Cook,ResourcesModule??Registration.ModulePath,Project,Cache).PrepareAsync(AssetId,Result.Document,Result.SourceHash,OptionsHash,ModelArtifactPreparation.CurrentToolVersion,Verify,CancellationToken);
                if(!await ModelSourceMetadata.UnchangedAsync(MetadataPath,MetadataHash,CancellationToken)){throw new InvalidDataException("IMP901: metadata changed during material preparation; output was not published.");}
                var Prepared=ModelArtifactPreparation.Prepare(AssetId,Result.Document,Result.SourceHash,OptionsHash,ModelArtifactPreparation.CurrentToolVersion,Resources,Resolved.TryGetValue(Cooking.ImportOptions.VirtualGeometryEnabled,out var VirtualGeometry)&&VirtualGeometry=="true");
                var Compiled=await new ModelContentCompiler(new ContentAddressedStore(ContentRoot),Path.Combine(Cache,"model-state.json"),Path.Combine(ContentRoot,"content-index.json")).CompileAsync([new(AssetId,SourceUri,_=>Task.FromResult(Prepared))],CancellationToken);
                foreach(var Diagnostic in Compiled.Diagnostics){Console.Error.WriteLine(Diagnostic);}
                Console.WriteLine(JsonSerializer.Serialize(new{Schema="cge-model-compile/1",Compiled.Succeeded,Entries=Compiled.Index.Entries.Length,Rebuilt=Compiled.Compilation?.Rebuilt.Length,Reused=Compiled.Compilation?.Reused.Length}));
                if(Compiled.Succeeded){
                    return 0;
                }else{
                    return 1;
                }
            }
            var Destination=Path.GetFullPath(Output);
            if(string.Equals(Destination,FullSource,StringComparison.OrdinalIgnoreCase)){throw new InvalidDataException("IMP006: output cannot replace its source.");}
            Directory.CreateDirectory(Path.GetDirectoryName(Destination)!);
            var Temporary=Destination+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{await File.WriteAllBytesAsync(Temporary,InterchangeCodec.Write(Result.Document),CancellationToken);CancellationToken.ThrowIfCancellationRequested();File.Move(Temporary,Destination,true);}finally{if(File.Exists(Temporary)){File.Delete(Temporary);}}
            Console.WriteLine(JsonSerializer.Serialize(new{Schema="cge-import-result/1",Output=Destination,Result.Reused,SourceHash=Result.SourceHash.ToString(),AssetId=AssetId.ToString()}));
            return 0;
        }catch(OperationCanceledException){Console.Error.WriteLine("IMP802: import cancelled.");return 1;}catch(Exception Error)when(Error is IOException or InvalidDataException or ArgumentException or JsonException or UnauthorizedAccessException){Console.Error.WriteLine(Error.Message);return 1;}
    }
}
