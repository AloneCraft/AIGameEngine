using System.Collections.Immutable;
using System.Text;
using CSharpGameEngine.Content;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Cooking;
namespace CSharpGameEngine.ContentCompiler;
public sealed class ModelProjectCompiler(string ProjectDirectory,string CookToolPath,IEnumerable<(string ModulePath,bool ProjectModule)>Modules,string ContentDirectory,string?ResourcesModule=null,string?TemplateRoot=null) {
    private static readonly StableId ImplicitAssetNamespace=StableId.Parse("b00b52c8-1e3e-56ed-8f47-c4569aa8ad73");
    /// <summary>ほかのビルドを待つ間に、取り消しを確かめる間隔。</summary>
    private const int GatePollMilliseconds=100;
    private readonly string ProjectDirectory=Path.GetFullPath(ProjectDirectory);
    private readonly string CookToolPath=Path.GetFullPath(CookToolPath);
    private readonly (string ModulePath,bool ProjectModule)[]Modules=[..Modules];
    private readonly string ContentDirectory=Path.GetFullPath(ContentDirectory);
    private readonly string?ResourcesModule=ResourcesModule is null?null:Path.GetFullPath(ResourcesModule);
    public Task<ModelContentCompileResult>CompileAsync(IEnumerable<string>SourcePaths,IReadOnlyDictionary<string,string>?GlobalOptions=null,bool Verify=false,CancellationToken CancellationToken=default){
        // Mutex は取得したスレッドで解放する必要がある。非同期コンパイルの継続が別スレッドへ移っても
        // 所有スレッドが変わらないよう、待機と解放を同じワーカースレッドに置く。
        var Identity=Hash256.Compute(Encoding.UTF8.GetBytes(OperatingSystem.IsWindows()?this.ContentDirectory.ToUpperInvariant():this.ContentDirectory));
        return Task.Run(()=>{
            CancellationToken.ThrowIfCancellationRequested();
            using var Gate=new Mutex(false,"CSharpGameEngine.Models."+Identity);
            var Acquired=false;
            try {
                // Windows 以外では、名前付きの Mutex を取り消しの合図と一緒には待てない。区切って待ち、合間に取り消しを確かめる。
                while(!Acquired){
                    CancellationToken.ThrowIfCancellationRequested();
                    try { Acquired=Gate.WaitOne(GatePollMilliseconds); }
                    catch(AbandonedMutexException){ Acquired=true; }
                }
                CancellationToken.ThrowIfCancellationRequested();
                return this.CompileExclusiveAsync(SourcePaths,GlobalOptions,Verify,CancellationToken).GetAwaiter().GetResult();
            } finally {
                if(Acquired){ Gate.ReleaseMutex(); }
            }
        },CancellationToken);
    }
    private async Task<ModelContentCompileResult>CompileExclusiveAsync(IEnumerable<string>SourcePaths,IReadOnlyDictionary<string,string>?GlobalOptions,bool Verify,CancellationToken CancellationToken){
        var Cache=Path.Combine(this.ProjectDirectory,"obj","cge-content");Directory.CreateDirectory(Cache);
        var OutputIdentity=Hash256.Compute(Encoding.UTF8.GetBytes(this.ContentDirectory));
        using var Gate=new FileStream(Path.Combine(Cache,"models-"+OutputIdentity+".lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var IndexPath=Path.Combine(this.ContentDirectory,"content-index.json");
        var Previous=File.Exists(IndexPath)?ModelContentIndex.Read(await File.ReadAllBytesAsync(IndexPath,CancellationToken)):new ModelContentIndex([]);
        string RootOf(string Source){
            if(!string.IsNullOrEmpty(TemplateRoot)&&Path.GetFullPath(Source).StartsWith(Path.Combine(Path.GetFullPath(TemplateRoot),"Assets")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)){return TemplateRoot;}
            return this.ProjectDirectory;
        }
        var Paths=SourcePaths.Select(PathValue=>ModelImportClient.Resolve(RootOf(PathValue),PathValue)).ToArray();
        if(Paths.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Paths.Length){ throw new InvalidDataException("IMP010: a model source occurs more than once in the project input set."); }
        var Sources=Paths.Select(FullSource=>{
            var SourceRoot=RootOf(FullSource);
            var SourceUri=Path.GetRelativePath(SourceRoot,FullSource).Replace('\\','/').Normalize(NormalizationForm.FormC);
            return (FullSource,SourceRoot,SourceUri);
        }).GroupBy(Source=>Source.SourceUri,StringComparer.OrdinalIgnoreCase)
            .Select(Group=>{
                // The project's authored model overrides the template model at the same logical path.
                var ProjectModels=Group.Where(Source=>Source.SourceRoot==this.ProjectDirectory).ToArray();
                var TemplateModels=Group.Where(Source=>Source.SourceRoot!=this.ProjectDirectory).ToArray();
                if(ProjectModels.Length>1||TemplateModels.Length>1){throw new InvalidDataException("IMP010: duplicate model source URI within the same asset folder.");}
                var Selected=ProjectModels.Length==1?ProjectModels[0]:TemplateModels[0];
                var Fallback=ProjectModels.Length==1&&TemplateModels.Length==1?TemplateModels[0]:default;
                return (Selected.FullSource,Selected.SourceRoot,Selected.SourceUri,TemplateSource:Fallback.FullSource,TemplateUri:Fallback.SourceUri);
            }).OrderBy(Source=>Source.FullSource,StringComparer.Ordinal).ToArray();
        var Registry=Sources.Length==0?null:await ImporterRegistry.DiscoverAsync(this.CookToolPath,this.Modules,Path.Combine(Cache,"registry"),CancellationToken);
        var Store=new ContentAddressedStore(this.ContentDirectory);
        var Reuse=new ModelPreparationCache(Store,Path.Combine(Cache,"prepared-"+OutputIdentity),[this.CookToolPath,..this.Modules.Select(static Module=>Module.ModulePath),..this.ResourcesModule is{ }Extra?[Extra]:Array.Empty<string>()]);
        // 準備は並列に進むので、知らせは入力ごとに分けて集め、最後に入力の順に並べる。
        var Diagnostics=new List<List<ImportDiagnostic>>();
        var Inputs=new List<ModelCompileInput>();
        foreach(var (FullSource,SourceRoot,SourceUri,TemplateSource,TemplateUri) in Sources){
            var AuthoredMetadataPath=ModelImportClient.Resolve(SourceRoot,SourceUri+".meta");
            var UseTemplateMetadata=TemplateSource!=null&&!File.Exists(AuthoredMetadataPath);
            var MetadataPath=UseTemplateMetadata?TemplateSource+".meta":AuthoredMetadataPath;
            var Asset=new AssetId(StableId.FromName(ImplicitAssetNamespace,SourceUri));
            var Options=new SortedDictionary<string,string>(StringComparer.Ordinal);
            if(GlobalOptions is not null){ foreach(var Pair in GlobalOptions){ Options.Add(Pair.Key,Pair.Value); } }
            string?Identity=null;Hash256?MetadataHash=null;string?PlanError=null;
            if(File.Exists(MetadataPath)){
                try {
                    var Read=await ModelSourceMetadata.ReadAsync(UseTemplateMetadata?TemplateSource!:FullSource,UseTemplateMetadata?TemplateUri!:SourceUri,CancellationToken);
                    var Metadata=Read.Metadata;MetadataHash=Read.Hash;
                    Asset=Metadata.AssetId;Identity=Metadata.Importer;
                    foreach(var Pair in Metadata.Options){ if(!Options.ContainsKey(Pair.Key)){ Options.Add(Pair.Key,Pair.Value); } }
                }catch(Exception Error)when(Error is IOException or InvalidDataException or ArgumentException){
                    PlanError=Error.Message;
                    var Last=Previous.Entries.FirstOrDefault(Entry=>Entry.SourceUri==SourceUri);
                    if(Last is not null){ Asset=AssetId.Parse(Last.Asset); }
                }
            }
            var CapturedAsset=Asset;var CapturedIdentity=Identity;var CapturedError=PlanError;var CapturedHash=MetadataHash;
            var Notes=new List<ImportDiagnostic>();
            Diagnostics.Add(Notes);
            Inputs.Add(new(CapturedAsset,SourceUri,async Token=>{
                if(CapturedError is not null){ throw new InvalidDataException(CapturedError); }
                var Extension=Path.GetExtension(FullSource);
                var Selected=CapturedIdentity;
                if(Selected is null){
                    var Candidates=Registry!.Candidates(Extension);
                    if(Candidates.Count!=1){ throw new InvalidDataException(Candidates.Count==0?"IMP002: no importer is registered for this model.":"IMP003: select a model importer in metadata."); }
                    Selected=Candidates[0].Identity;
                    Notes.Add(new(ImportSeverity.Warning,"IMP001","cge.content",ImportPhase.Read,$"Using implicit AssetId {CapturedAsset}; stable metadata is absent.",new(SourceUri)));
                }
                var Registration=Registry!.Resolve(Selected,Extension);
                var Resolved=ImportOptions.Resolve(Registration.Descriptor,Registration.Processors,Options);
                var OptionsHash=Hash256.Compute(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(Resolved));
                var Client=new ModelImportClient(this.CookToolPath,Path.Combine(Cache,"ir-cache"));
                if(!Verify&&await Client.FindReusableAsync(Registration,CapturedAsset,SourceRoot,SourceUri,Options,Token) is{ }Known
                    &&await Reuse.FindAsync(CapturedAsset,SourceUri,Known.SourceHash,OptionsHash,Registration.Descriptor.Identity,Token) is{ }Ready){
                    if(UseTemplateMetadata&&File.Exists(AuthoredMetadataPath)||!await ModelSourceMetadata.UnchangedAsync(MetadataPath,CapturedHash,Token)){
                        throw new InvalidDataException("IMP901: model metadata changed during preparation.");
                    }
                    Notes.AddRange(Known.Diagnostics);
                    return Ready;
                }
                var Imported=await Client.ImportAsync(Registration,CapturedAsset,SourceRoot,SourceUri,Options,Verify,Token);
                Notes.AddRange(Imported.Diagnostics);
                if(Imported.Document is null){ throw new InvalidDataException("IMP101: model import failed."); }
                var Resources=await new ModelResourceClient(this.CookToolPath,this.ResourcesModule??Registration.ModulePath,SourceRoot,Cache).PrepareAsync(CapturedAsset,Imported.Document,Imported.SourceHash,OptionsHash,ModelArtifactPreparation.CurrentToolVersion,Verify,Token);
                if(UseTemplateMetadata&&File.Exists(AuthoredMetadataPath)||!await ModelSourceMetadata.UnchangedAsync(MetadataPath,CapturedHash,Token)){
                    throw new InvalidDataException("IMP901: model metadata changed during preparation.");
                }
                var Made=ModelArtifactPreparation.Prepare(CapturedAsset,Imported.Document,Imported.SourceHash,OptionsHash,ModelArtifactPreparation.CurrentToolVersion,Resources,Resolved.TryGetValue(Cooking.ImportOptions.VirtualGeometryEnabled,out var VirtualGeometry)&&VirtualGeometry=="true");
                return await Reuse.SaveAsync(await ModelArtifactPreparation.StoreAsync(Store,Made,Token),Token);
            },new FileInfo(FullSource) is{ Exists:true }Info?Info.Length:0));
        }
        var Result=await new ModelContentCompiler(Store,Path.Combine(Cache,"model-state-"+OutputIdentity+".json"),IndexPath).CompileAsync(Inputs,CancellationToken);
        return Result with {Diagnostics=[..Diagnostics.SelectMany(static Notes=>Notes),..Result.Diagnostics]};
    }
}
