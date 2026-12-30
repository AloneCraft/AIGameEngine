using System.Collections.Immutable;
using System.Reflection;
using AIGameEngine.Cooking;
using AIGameEngine.Interchange;
namespace AIGameEngine.Cook.Cli;
internal sealed class ImporterHost:IDisposable{
    private readonly PluginModuleLoadContext? Context;
    private ImporterHost(PluginModuleLoadContext? Context,ImmutableArray<IAssetImporter>Importers,ImmutableArray<IModelProcessor>Processors){
        this.Context=Context;this.Importers=Importers;this.Processors=Processors;
    }
    internal ImmutableArray<IAssetImporter>Importers{get;}
    internal ImmutableArray<IModelProcessor>Processors{get;}
    internal static ImporterHost Load(string ModulePath){
        var Full=Path.GetFullPath(ModulePath);
        if(!File.Exists(Full)){throw new FileNotFoundException("Import module not found.",Full);}
        // 4 プロジェクト統合後は Engine.dll がホスト自身の既定コンテキストにあるため、二重ロードしない。
        var AlreadyLoaded=string.Equals(Path.GetFileNameWithoutExtension(Full),"Engine",StringComparison.OrdinalIgnoreCase)
            ?AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(A=>string.Equals(A.GetName().Name,"Engine",StringComparison.OrdinalIgnoreCase)):null;
        PluginModuleLoadContext? Context=AlreadyLoaded is null?new PluginModuleLoadContext(Full):null;
        try{
            var Assembly=AlreadyLoaded??Context!.LoadFromAssemblyPath(Full);
            var Importers=ImmutableArray.CreateBuilder<IAssetImporter>();
            var Processors=ImmutableArray.CreateBuilder<IModelProcessor>();
            foreach(var Type in Assembly.GetExportedTypes().OrderBy(Type=>Type.FullName,StringComparer.Ordinal)){
                if(Type.IsAbstract||Type.IsInterface||Type.ContainsGenericParameters){continue;}
                if(!typeof(IAssetImporter).IsAssignableFrom(Type)&&!typeof(IModelProcessor).IsAssignableFrom(Type)){continue;}
                if(Type.GetConstructor(Type.EmptyTypes) is null){throw new InvalidDataException($"IMP002: {Type.FullName} requires a public parameterless constructor.");}
                var Instance=Activator.CreateInstance(Type)!;
                if(Instance is IAssetImporter Importer){Validate(Importer.Descriptor);Importers.Add(Importer);}
                if(Instance is IModelProcessor Processor){
                    var Descriptor=Processor.Descriptor;
                    if(string.IsNullOrWhiteSpace(Descriptor.Identity)||Descriptor.Version<1||!Enum.IsDefined(Descriptor.Stage)||!Enum.IsDefined(Descriptor.Isolation)||Descriptor.Options.IsDefault){throw new InvalidDataException("IMP002: invalid processor descriptor.");}
                    Processors.Add(Processor);
                }
            }
            if(Importers.Select(Importer=>Importer.Descriptor.Identity).Distinct(StringComparer.Ordinal).Count()!=Importers.Count||Processors.Select(Processor=>Processor.Descriptor.Identity).Distinct(StringComparer.Ordinal).Count()!=Processors.Count){
                throw new InvalidDataException("IMP002: duplicate importer/processor identity in module.");
            }
            foreach(var Importer in Importers){_=ImportOptions.Resolve(Importer.Descriptor,Processors.Select(Processor=>Processor.Descriptor),new Dictionary<string,string>());}
            return new(Context,Importers.ToImmutable(),Processors.ToImmutable());
        }catch{Context?.Unload();throw;}
    }
    internal IAssetImporter Select(string Identity,string Extension)=>this.Importers.SingleOrDefault(Importer=>Importer.Descriptor.Identity==Identity&&Importer.Descriptor.Extensions.Contains(Extension,StringComparer.OrdinalIgnoreCase))
        ??throw new InvalidDataException($"IMP002: module does not register '{Identity}' for '{Extension}'.");
    internal async ValueTask<InterchangeDocument?>ImportAsync(string Identity,ImportRequest Request,IImportContext Context,CancellationToken CancellationToken){
        var Importer=this.Select(Identity,Path.GetExtension(Request.SourcePath));
        _=ImportOptions.Resolve(Importer.Descriptor,this.Processors.Select(Processor=>Processor.Descriptor),Request.Options);
        CancellationToken.ThrowIfCancellationRequested();
        var Result=await Importer.ImportAsync(Request,Context,CancellationToken);
        if(Result.Document is not{}Document){return null;}
        Document=Document with{Provenance=Document.Provenance with{SourceUri=Request.SourceUri,ImporterIdentity=Identity,Provider=Importer.Descriptor.Provider}};
        Document=ModelImportPipeline.ApplyDeclaredLicense(Document,Request.Options);
        Document=await this.ProcessAsync(Document,ModelProcessorStage.SourceSpace,Context,CancellationToken);
        var Normalized=ModelImportPipeline.Normalize(Document);
        foreach(var Diagnostic in Normalized.Diagnostics){Context.Report(Diagnostic);}
        if(Normalized.Document is null){return null;}
        Document=await this.ProcessAsync(Normalized.Document,ModelProcessorStage.AfterNormalize,Context,CancellationToken);
        Document=await this.ProcessAsync(Document,ModelProcessorStage.BeforeWrite,Context,CancellationToken);
        var Validation=ModelImportPipeline.ValidateEngine(Document);
        foreach(var Diagnostic in Validation){Context.Report(Diagnostic);}
        return Validation.Any(D=>D.Severity==ImportSeverity.Error)?null:Document;
    }
    private async ValueTask<InterchangeDocument>ProcessAsync(InterchangeDocument Document,ModelProcessorStage Stage,IProcessContext Context,CancellationToken CancellationToken){
        foreach(var Processor in this.Processors.Where(Processor=>Processor.Descriptor.Stage==Stage).OrderBy(Processor=>Processor.Descriptor.Order).ThenBy(Processor=>Processor.Descriptor.Identity,StringComparer.Ordinal)){
            CancellationToken.ThrowIfCancellationRequested();
            if(Processor.AppliesTo(Document,Context)){Document=await Processor.ProcessAsync(Document,Context,CancellationToken);}
        }
        return Document;
    }
    private static void Validate(ImporterDescriptor Descriptor){
        if(string.IsNullOrWhiteSpace(Descriptor.Identity)||Descriptor.Version<1||Descriptor.Extensions.IsDefaultOrEmpty||Descriptor.Extensions.Any(Extension=>string.IsNullOrEmpty(Extension)||Extension.Length<2||Extension[0]!='.'||Extension!=Extension.ToLowerInvariant())||Descriptor.Extensions.Distinct(StringComparer.Ordinal).Count()!=Descriptor.Extensions.Length||Descriptor.Options.IsDefault||!Enum.IsDefined(Descriptor.Isolation)||!Enum.IsDefined(Descriptor.Determinism)||Descriptor.Options.Select(Option=>Option.Name).Distinct(StringComparer.Ordinal).Count()!=Descriptor.Options.Length){
            throw new InvalidDataException("IMP002: invalid importer descriptor.");
        }
    }
    public void Dispose()=>this.Context?.Unload();
}
