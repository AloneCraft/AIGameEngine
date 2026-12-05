using System.Collections.Immutable;
using System.Text;
using AIGameEngine.Engine.Content;
using AIGameEngine.Engine.Content.Models;
using AIGameEngine.Contracts;
using AIGameEngine.Cooking;
namespace AIGameEngine.Cge.Content;
public sealed class ModelProjectCompiler(string ProjectDirectory,string CookToolPath,IEnumerable<(string ModulePath,bool ProjectModule)>Modules,string ContentDirectory,string?ResourcesModule=null,string?TemplateRoot=null){
    private static readonly StableId ImplicitAssetNamespace=StableId.Parse("b00b52c8-1e3e-56ed-8f47-c4569aa8ad73");
    private readonly string ProjectDirectory=Path.GetFullPath(ProjectDirectory);
    private readonly string CookToolPath=Path.GetFullPath(CookToolPath);
    private readonly(string ModulePath,bool ProjectModule)[]Modules=[..Modules];
    private readonly string ContentDirectory=Path.GetFullPath(ContentDirectory);
    private readonly string?ResourcesModule=完全なパス(ResourcesModule);
    private static string?完全なパス(string?パス){
        if(パス is null){
            return null;
        }else{
            return Path.GetFullPath(パス);
        }
    }
    public Task<ModelContentCompileResult>CompileAsync(IEnumerable<string>SourcePaths,IReadOnlyDictionary<string,string>?GlobalOptions=null,bool Verify=false,CancellationToken CancellationToken=default){
        // Mutex は取得したスレッドで解放する必要がある。非同期コンパイルの継続が別スレッドへ移っても
        // 所有スレッドが変わらないよう、待機と解放を同じワーカースレッドに置く。
        string 選んだ値;
        if(OperatingSystem.IsWindows()){
            選んだ値=this.ContentDirectory.ToUpperInvariant();
        }else{
            選んだ値=this.ContentDirectory;
        }
        var Identity=Hash256.Compute(Encoding.UTF8.GetBytes(選んだ値));
        return Task.Run(()=>{
            CancellationToken.ThrowIfCancellationRequested();
            using var Gate=new Mutex(false,"CSharpGameEngine.Models."+Identity);
            var Acquired=false;
            try{
                try{Acquired=WaitHandle.WaitAny([Gate,CancellationToken.WaitHandle])==0;}catch(AbandonedMutexException){Acquired=true;}
                CancellationToken.ThrowIfCancellationRequested();
                return this.CompileExclusiveAsync(SourcePaths,GlobalOptions,Verify,CancellationToken).GetAwaiter().GetResult();
            }finally{
                if(Acquired){Gate.ReleaseMutex();}
            }
        },CancellationToken);
    }
    private async Task<ModelContentCompileResult>CompileExclusiveAsync(IEnumerable<string>SourcePaths,IReadOnlyDictionary<string,string>?GlobalOptions,bool Verify,CancellationToken CancellationToken){
        var Cache=Path.Combine(this.ProjectDirectory,"obj","cge-content");Directory.CreateDirectory(Cache);
        var OutputIdentity=Hash256.Compute(Encoding.UTF8.GetBytes(this.ContentDirectory));
        using var Gate=new FileStream(Path.Combine(Cache,"models-"+OutputIdentity+".lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var IndexPath=Path.Combine(this.ContentDirectory,"content-index.json");
        ModelContentIndex Previous;
        if(File.Exists(IndexPath)){
            Previous=ModelContentIndex.Read(await File.ReadAllBytesAsync(IndexPath,CancellationToken));
        }else{
            Previous=new ModelContentIndex([]);
        }
        string RootOf(string Source){
            if(!string.IsNullOrEmpty(TemplateRoot)&&Path.GetFullPath(Source).StartsWith(Path.Combine(Path.GetFullPath(TemplateRoot),"Assets")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)){return TemplateRoot;}
            return this.ProjectDirectory;
        }
        var Paths=SourcePaths.Select(PathValue=>ModelImportClient.Resolve(RootOf(PathValue),PathValue)).ToArray();
        if(Paths.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Paths.Length){throw new InvalidDataException("IMP010: a model source occurs more than once in the project input set.");}
        var Sources=Paths.Select(FullSource=>{
            var SourceRoot=RootOf(FullSource);
            var SourceUri=Path.GetRelativePath(SourceRoot,FullSource).Replace('\\','/').Normalize(NormalizationForm.FormC);
            return(FullSource,SourceRoot,SourceUri);
        }).GroupBy(Source=>Source.SourceUri,StringComparer.OrdinalIgnoreCase)
            .Select(Group=>{
                // The project's authored model overrides the template model at the same logical path.
                var ProjectModels=Group.Where(Source=>Source.SourceRoot==this.ProjectDirectory).ToArray();
                var TemplateModels=Group.Where(Source=>Source.SourceRoot!=this.ProjectDirectory).ToArray();
                if(ProjectModels.Length>1||TemplateModels.Length>1){throw new InvalidDataException("IMP010: duplicate model source URI within the same asset folder.");}
                (string FullSource,string SourceRoot,string SourceUri)Selected;
                if(ProjectModels.Length==1){
                    Selected=ProjectModels[0];
                }else{
                    Selected=TemplateModels[0];
                }
                (string FullSource,string SourceRoot,string SourceUri)Fallback;
                if(ProjectModels.Length==1&&TemplateModels.Length==1){
                    Fallback=TemplateModels[0];
                }else{
                    Fallback=default;
                }
                return(Selected.FullSource,Selected.SourceRoot,Selected.SourceUri,TemplateSource:Fallback.FullSource,TemplateUri:Fallback.SourceUri);
            }).OrderBy(Source=>Source.FullSource,StringComparer.Ordinal).ToArray();
        ImporterRegistry?Registry;
        if(Sources.Length==0){
            Registry=null;
        }else{
            Registry=await ImporterRegistry.DiscoverAsync(this.CookToolPath,this.Modules,Path.Combine(Cache,"registry"),CancellationToken);
        }
        var Diagnostics=new List<ImportDiagnostic>();
        var Inputs=new List<ModelCompileInput>();
        foreach(var(FullSource,SourceRoot,SourceUri,TemplateSource,TemplateUri)in Sources){
            var AuthoredMetadataPath=ModelImportClient.Resolve(SourceRoot,SourceUri+".meta");
            var UseTemplateMetadata=TemplateSource!=null&&!File.Exists(AuthoredMetadataPath);
            string MetadataPath;
            if(UseTemplateMetadata){
                MetadataPath=TemplateSource+".meta";
            }else{
                MetadataPath=AuthoredMetadataPath;
            }
            var Asset=new AssetId(StableId.FromName(ImplicitAssetNamespace,SourceUri));
            var Options=new SortedDictionary<string,string>(StringComparer.Ordinal);
            if(GlobalOptions is not null){foreach(var Pair in GlobalOptions){Options.Add(Pair.Key,Pair.Value);}}
            string?Identity=null;Hash256?MetadataHash=null;string?PlanError=null;
            if(File.Exists(MetadataPath)){
                try{
                    string 選んだ値2;
                    if(UseTemplateMetadata){
                        選んだ値2=TemplateSource!;
                    }else{
                        選んだ値2=FullSource;
                    }
                    string 選んだ値;
                    if(UseTemplateMetadata){
                        選んだ値=TemplateUri!;
                    }else{
                        選んだ値=SourceUri;
                    }
                    var Read=await ModelSourceMetadata.ReadAsync(選んだ値2,選んだ値,CancellationToken);
                    var Metadata=Read.Metadata;MetadataHash=Read.Hash;
                    Asset=Metadata.AssetId;Identity=Metadata.Importer;
                    foreach(var Pair in Metadata.Options){if(!Options.ContainsKey(Pair.Key)){Options.Add(Pair.Key,Pair.Value);}}
                }catch(Exception Error)when(Error is IOException or InvalidDataException or ArgumentException){
                    PlanError=Error.Message;
                    var Last=Previous.Entries.FirstOrDefault(Entry=>Entry.SourceUri==SourceUri);
                    if(Last is not null){Asset=AssetId.Parse(Last.Asset);}
                }
            }
            var CapturedAsset=Asset;var CapturedIdentity=Identity;var CapturedError=PlanError;var CapturedHash=MetadataHash;
            Inputs.Add(new(CapturedAsset,SourceUri,async Token=>{
                if(CapturedError is not null){throw new InvalidDataException(CapturedError);}
                var Extension=Path.GetExtension(FullSource);
                var Selected=CapturedIdentity;
                if(Selected is null){
                    var Candidates=Registry!.Candidates(Extension);
                    if(Candidates.Count!=1){string 選んだ値3;
                    if(Candidates.Count==0){
                        選んだ値3="IMP002: no importer is registered for this model.";
                    }else{
                        選んだ値3="IMP003: select a model importer in metadata.";
                    }
                    throw new InvalidDataException(選んだ値3);}
                    Selected=Candidates[0].Identity;
                    Diagnostics.Add(new(ImportSeverity.Warning,"IMP001","cge.content",ImportPhase.Read,$"Using implicit AssetId {CapturedAsset}; stable metadata is absent.",new(SourceUri)));
                }
                var Registration=Registry!.Resolve(Selected,Extension);
                var Imported=await new ModelImportClient(this.CookToolPath,Path.Combine(Cache,"ir-cache")).ImportAsync(Registration,CapturedAsset,SourceRoot,SourceUri,Options,Verify,Token);
                Diagnostics.AddRange(Imported.Diagnostics);
                if(Imported.Document is null){throw new InvalidDataException("IMP101: model import failed.");}
                var Resolved=ImportOptions.Resolve(Registration.Descriptor,Registration.Processors,Options);
                var OptionsHash=Hash256.Compute(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(Resolved));
                var Resources=await new ModelResourceClient(this.CookToolPath,this.ResourcesModule??Registration.ModulePath,SourceRoot,Cache).PrepareAsync(CapturedAsset,Imported.Document,Imported.SourceHash,OptionsHash,ModelArtifactPreparation.CurrentToolVersion,Verify,Token);
                if(UseTemplateMetadata&&File.Exists(AuthoredMetadataPath)||!await ModelSourceMetadata.UnchangedAsync(MetadataPath,CapturedHash,Token)){
                    throw new InvalidDataException("IMP901: model metadata changed during preparation.");
                }
                return ModelArtifactPreparation.Prepare(CapturedAsset,Imported.Document,Imported.SourceHash,OptionsHash,ModelArtifactPreparation.CurrentToolVersion,Resources,Resolved.TryGetValue(Cooking.ImportOptions.VirtualGeometryEnabled,out var VirtualGeometry)&&VirtualGeometry=="true");
            }));
        }
        var Result=await new ModelContentCompiler(new ContentAddressedStore(this.ContentDirectory),Path.Combine(Cache,"model-state-"+OutputIdentity+".json"),IndexPath).CompileAsync(Inputs,CancellationToken);
        return Result with{Diagnostics=[..Diagnostics,..Result.Diagnostics]};
    }
}
