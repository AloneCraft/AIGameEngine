using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AIGameEngine.Cge.ShaderGraph.Hlsl;
using AIGameEngine.Contracts.ShaderArtifacts;
using AIGameEngine.Contracts.ShaderGraph;
namespace AIGameEngine.Cge.ShaderGraph;
[System.Runtime.Versioning.SupportedOSPlatform("windows6.1")]
internal static class ShaderGraphCli{
    public static int Run(string[]Arguments){
        try{
            if(Arguments.Length==0){
                WriteUsage();
                return 2;
            }
            return Arguments[0]switch{
                "validate"=>Validate(Arguments),
                "build"=>Build(Arguments),
                "build-batch"=>BuildBatch(Arguments),
                "build-compute"=>BuildCompute(Arguments),
                "build-compute-batch"=>BuildComputeBatch(Arguments),
                "build-distance-fields"=>BuildDistanceFields(Arguments),
                "dump-hlsl"=>DumpHlsl(Arguments),
                "publish"=>Publish(Arguments),
                "publish-batch"=>PublishBatch(Arguments),
                "extract-subgraph-internal"=>ExtractSubgraphInternal(Arguments),
                "migrate-internal"=>MigrateInternal(Arguments),
                _=>UnknownCommand(Arguments[0]),
            };
        }catch(Exception Exception){
            // MSBuild の Exec は標準形式の 1 行だけをエラーとして一覧表示し、残りの出力は MSB3073 のメッセージとして表示する。
            // 読み取り不能または存在しないファイルは作成者が修正する必要があるため、その行だけを示す。それ以外はトレースを維持する。
            string 選んだ値;
            if(Arguments.Length>1){
                選んだ値=Arguments[1]+": ";
            }else{
                選んだ値=string.Empty;
            }
            Console.Error.WriteLine(選んだ値+"error: "+Exception.Message);
            if(Exception is not(JsonException or InvalidDataException or IOException or UnauthorizedAccessException)){
                Console.Error.WriteLine(Exception);
            }
            return 1;
        }
    }
    /// <summary>グラフ上の位置でビルドがエラーまたは警告として表示する、MSBuild 標準形式のグラフ診断。</summary>
    private static string BuildMessage(string GraphPath,ShaderGraphDiagnostic Diagnostic){
        string 選んだ値;
        if(Diagnostic.Severity==ShaderGraphDiagnosticSeverity.Error){
            選んだ値="error";
        }else{
            選んだ値="warning";
        }
        string 選んだ値2;
        if(Diagnostic.NodeId is{}NodeId){
            選んだ値2=$" [node {NodeId}]";
        }else{
            選んだ値2=string.Empty;
        }
        return$"{GraphPath}: {選んだ値} {Diagnostic.Code}: {Diagnostic.Message}"
        +選んだ値2;
    }
    private static int BuildCompute(string[]Arguments){
        if(Arguments.Length<3||Arguments.Length>4){
            WriteUsage();
            return 2;
        }
        string 前の値=Path.GetFullPath(Arguments[1]);
        string 前の値2=Path.GetFullPath(Arguments[2]);
        string 選んだ値;
        if(Arguments.Length==4){
            選んだ値=Arguments[3];
        }else{
            選んだ値="Release";
        }
        return BuildComputeArtifact(前の値,前の値2,選んだ値);
    }
    private static int BuildBatch(string[]Arguments)=>BuildBatch(Arguments,Compute:false);
    private static int BuildComputeBatch(string[]Arguments)=>BuildBatch(Arguments,Compute:true);
    private static int BuildBatch(string[]Arguments,bool Compute){
        if(Arguments.Length!=4){
            WriteUsage();
            return 2;
        }
        var Sources=File.ReadAllLines(Arguments[1]).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var OutputDirectory=Path.GetFullPath(Arguments[2]);
        var Outputs=Sources.Select(Source=>Path.Combine(OutputDirectory,Path.GetFileNameWithoutExtension(Source)+".cgeshaderartifact")).ToArray();
        if(Outputs.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Outputs.Length){
            throw new InvalidDataException("Shaders must have distinct filenames within the same output directory.");
        }
        var Status=new int[Sources.Length];
        var FileWorkers=Math.Max(1,Math.Min(Sources.Length,ShaderWorkerCount));
        var EntryWorkers=ShaderWorkerCount/FileWorkers;
        Parallel.For(0,Sources.Length,new ParallelOptions{MaxDegreeOfParallelism=FileWorkers},Index=>{
            if(Compute){
                Status[Index]=BuildComputeArtifact(Sources[Index],Outputs[Index],Arguments[3]);
            }else{
                Status[Index]=BuildGraphArtifact(Sources[Index],Outputs[Index],Path.ChangeExtension(Outputs[Index],"generated.hlsl"),Arguments[3],EntryWorkers);
            }
        });
        if(Status.Any(Code=>Code!=0)){
            return 1;
        }else{
            return 0;
        }
    }
    private static int BuildComputeArtifact(string SourcePath,string ArtifactPath,string Configuration){
        byte[]SourceBytes=File.ReadAllBytes(SourcePath);
        string SourceHash=Convert.ToHexString(SHA256.HashData(SourceBytes));
        const ShaderArtifactTargetKind Target=ShaderArtifactTargetKind.Compute;
        return BuildArtifact(ArtifactPath,Target,SourceHash,SourceHash,SourcePath,SourceBytes,Configuration);
    }
    /// <summary>
    /// ADR-0078/M0110：1 つの glTF のメッシュ距離場をビルド時に作成する。シェーダー成果物と同様にゲーム開始前にジオメトリを準備するが、ライティングはベイクしない。インポーター順にメッシュ 1 つにつき 1 エントリを作る。スキニングのみで描画されるメッシュには距離場を作らない。同じファイルがある場合は変更しない。
    /// </summary>
    private static int BuildDistanceFields(string[]Arguments){
        if(Arguments.Length!=4){
            WriteUsage();
            return 2;
        }
        string SourcePath=Arguments[2].Replace('\\','/');
        string OutputPath=Path.GetFullPath(Arguments[3]);
        using var Scene=AIGameEngine.Engine.Content.Models.ModelAssetBundle.OpenAsync(Arguments[1],SourcePath).GetAwaiter().GetResult();
        var Rigid=Scene.Model.Nodes.Where(Node=>Node.SkinIndex<0&&Node.MeshIndex>=0).Select(Node=>Node.MeshIndex).ToHashSet();
        var Skinned=Scene.Model.Nodes.Where(Node=>Node.SkinIndex>=0&&Node.MeshIndex>=0).Select(Node=>Node.MeshIndex).Where(Index=>!Rigid.Contains(Index)).ToHashSet();
        IReadOnlyList<(AIGameEngine.Contracts.Hash256 MeshHash,AIGameEngine.Engine.Rendering.MeshDistanceField?Field)>Previous=[];
        if(File.Exists(OutputPath)){_=AIGameEngine.Engine.Rendering.MeshDistanceFieldCodec.TryRead(File.ReadAllBytes(OutputPath),out Previous,out _);}
        List<(AIGameEngine.Contracts.Hash256 MeshHash,AIGameEngine.Engine.Rendering.MeshDistanceField?Field)>Entries=[];
        var Fields=0;
        for(var Index=0;Index<Scene.Meshes.Length;Index++){
            var Mesh=Scene.Meshes[Index];
            var Hash=AIGameEngine.Engine.Rendering.MeshDistanceField.ComputeMeshHash(Mesh.Positions,Mesh.Indices);
            AIGameEngine.Engine.Rendering.MeshDistanceField?Field=null;
            if(!Skinned.Contains(Index)){
                try{
                    if(Index<Previous.Count&&Previous[Index].MeshHash==Hash&&Previous[Index].Field is{}Cached){
                        Field=Cached;
                    }else{
                        Field=AIGameEngine.Engine.Rendering.MeshDistanceFieldBuilder.Build(Mesh.Positions,Mesh.Indices);
                    }
                }catch(ArgumentException Error){
                    Console.Error.WriteLine($"{SourcePath}: error MSDF002: mesh {Index}: {Error.Message}");
                    return 1;
                }
            }
            if(Field is not null){Fields++;}
            Entries.Add((Hash,Field));
        }
        WriteAtomicBytes(OutputPath,AIGameEngine.Engine.Rendering.MeshDistanceFieldCodec.Write(Entries));
        Console.WriteLine($"built {OutputPath} {Fields}/{Scene.Meshes.Length} meshes");
        return 0;
    }
    private static int Validate(string[]Arguments){
        if(Arguments.Length!=2){
            WriteUsage();
            return 2;
        }
        var Resolved=ShaderGraphDependencyComposition.Resolve(Arguments[1]);
        var Document=Resolved.Composed;
        var Validation=ShaderGraphValidator.Validate(Document);
        foreach(var Diagnostic in Validation.Diagnostics){
            Console.Error.WriteLine(BuildMessage(Path.GetFullPath(Arguments[1]),Diagnostic));
        }
        if(!Validation.IsValid){
            return 1;
        }
        _=ExportDocument(Document);
        Console.WriteLine($"valid {Resolved.SemanticHash} dependencies={Resolved.DependencyHash}");
        return 0;
    }
    private static int Build(string[]Arguments){
        if(Arguments.Length<3||Arguments.Length>5){
            WriteUsage();
            return 2;
        }
        var GraphPath=Path.GetFullPath(Arguments[1]);
        var ArtifactPath=Path.GetFullPath(Arguments[2]);
        string HlslPath;
        if(Arguments.Length>=4){
            HlslPath=Path.GetFullPath(Arguments[3]);
        }else{
            HlslPath=Path.ChangeExtension(ArtifactPath,"generated.hlsl");
        }
        string 選んだ値2;
        if(Arguments.Length==5){
            選んだ値2=Arguments[4];
        }else{
            選んだ値2="Release";
        }
        return BuildGraphArtifact(GraphPath,ArtifactPath,HlslPath,選んだ値2,ShaderWorkerCount);
    }
    private static int BuildGraphArtifact(string GraphPath,string ArtifactPath,string HlslPath,string Configuration,int EntryWorkers){
        if(string.Equals(Path.GetExtension(GraphPath),".cgesubgraph",StringComparison.OrdinalIgnoreCase)){
            Console.Error.WriteLine("Subgraph assets are validated but do not produce root shader artifacts. Use validate instead of build.");
            return 1;
        }
        var Resolved=ShaderGraphDependencyComposition.Resolve(GraphPath);
        var Document=Resolved.Composed;
        var Validation=ShaderGraphValidator.Validate(Document);
        if(!Validation.IsValid){
            foreach(var Diagnostic in Validation.Diagnostics){
                Console.Error.WriteLine(BuildMessage(GraphPath,Diagnostic));
            }
            return 1;
        }
        var Export=ExportDocument(Document);
        var Target=MapTarget(Document.Target.Kind);
        var Source=ComposeTargetSource(Target,Export.Hlsl);
        WriteAtomicText(HlslPath,Source);
        WriteAtomicText(HlslPath+".map.json",JsonSerializer.Serialize(Export.SourceMap,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase}));
        return BuildArtifact(ArtifactPath,Target,Resolved.SemanticHash,Resolved.DependencyHash,HlslPath,
            Encoding.UTF8.GetBytes(Source),Configuration,Export.SourceMap,EntryWorkers);
    }
    private const string CompilerName="AIGameEngine.Cge.ShaderGraph";
    private const string DxcVersion="1.9.2607.13";
    private const string CompilerRecipe="1.3.0";
    private static readonly Lazy<string>NativeCompilerFingerprint=new(GetNativeCompilerFingerprint);
    private static int ShaderWorkerCount=>Math.Min(4,Environment.ProcessorCount);
    private static int BuildArtifact(string ArtifactPath,ShaderArtifactTargetKind Target,string SemanticHash,string DependencyHash,
        string SourcePath,byte[]Source,string Configuration,ShaderGraphSourceMap?SourceMap=null,int EntryWorkers=1){
        bool Debug=string.Equals(Configuration,"Debug",StringComparison.OrdinalIgnoreCase);
        var Abi=ShaderArtifactAbi.GetHash(Target);
        var SourceHash=Convert.ToHexString(SHA256.HashData(Source));
        // Release では翻訳単位名を揃え、同じコードに別のファイル名が付いても DXIL を共有する。
        var SourceName=Path.GetFileName(SourcePath);
        string CompilerSourceName;
        if(Debug){
            CompilerSourceName=SourceName;
        }else{
            CompilerSourceName="CgeShader.hlsl";
        }
        var Identity=HashText($"{CompilerRecipe}:{DxcVersion}:{NativeCompilerFingerprint.Value}:{Debug}:{CompilerSourceName}:{SourceHash}");
        var Provenance=new ShaderCompilerProvenance(CompilerName,CompilerRecipe+"-"+Identity,DxcVersion);
        var Contracts=ShaderArtifactAbi.GetEntries(Target);
        var Existing=ReadReusableArtifact(ArtifactPath,Target,Abi,Provenance,Contracts);
        if(Existing is not null&&HasCurrentGraph(Existing)){
            Console.WriteLine($"up-to-date {ArtifactPath} {DependencyHash}");
            return 0;
        }
        var CacheDirectory=Environment.GetEnvironmentVariable("CGE_SHADER_CACHE_DIRECTORY");
        if(string.IsNullOrWhiteSpace(CacheDirectory)){
            return CompileAndWrite(null);
        }
        // Graph identity belongs to the published artifact. DXC only sees the generated source and compile inputs.
        var CacheKey=HashText($"compiled:{Target}:{Abi}:{Identity}");
        var CachePath=Path.Combine(Path.GetFullPath(CacheDirectory),CacheKey+".cgeshaderartifact");
        // Concurrent builds for different outputs can request the same cache entry.
        using var CacheLock=new Mutex(false,"Local\\CgeShader-"+HashText(CachePath.ToUpperInvariant()));
        try{CacheLock.WaitOne();}catch(AbandonedMutexException){ /* A terminated writer released ownership. Validate the completed file again. */ }
        try{
            var Cached=ReadReusableArtifact(CachePath,Target,Abi,Provenance,Contracts);
            if(Cached is not null){
                var SameGraph=HasCurrentGraph(Cached);
                Cached.SemanticHash=SemanticHash;
                Cached.DependencyHash=DependencyHash;
                if(!WriteArtifact(Cached,null)){return 1;}
                string 選んだ値3;
                if(SameGraph){
                    選んだ値3="cache-hit";
                }else{
                    選んだ値3="bytecode-cache-hit";
                }
                Console.WriteLine($"{選んだ値3} {ArtifactPath} {DependencyHash}");
                return 0;
            }
            return CompileAndWrite(CachePath);
        }finally{
            CacheLock.ReleaseMutex();
        }
        bool HasCurrentGraph(ShaderArtifactDocument Artifact)=>
            Artifact.SemanticHash==SemanticHash&&Artifact.DependencyHash==DependencyHash;
        int CompileAndWrite(string?CacheOutput){
            var Results=new HlslCompileResult[Contracts.Count];
            var Workers=Math.Min(Contracts.Count,EntryWorkers);
            if(Workers==1){
                for(var Index=0;Index<Contracts.Count;Index++){CompileEntry(Index);}
            }else{
                Parallel.For(0,Contracts.Count,new ParallelOptions{MaxDegreeOfParallelism=Workers},CompileEntry);
            }
            void CompileEntry(int Index){
                var Contract=Contracts[Index];
                Results[Index]=HlslCompiler.Compile(new HlslCompileRequest{
                    FilePath=SourcePath,
                    EntryPoint=Contract.LogicalName,
                    TargetProfile=Contract.Profile,
                    EnableDebugInfo=Debug,
                },Source,CompilerSourceName);
            }
            var Entries=new List<ShaderArtifactEntry>(Contracts.Count);
            for(var Index=0;Index<Contracts.Count;Index++){
                var Contract=Contracts[Index];
                var Compile=Results[Index];
                foreach(var Diagnostic in Compile.Diagnostics){
                    var Mapping=SourceMap?.Entries.FirstOrDefault(Entry=>Diagnostic.Line>=Entry.StartLine&&Diagnostic.Line<=Entry.EndLine);
                    string 選んだ値4;
                    if(Mapping is null){
                        選んだ値4=Diagnostic.ToString();
                    }else{
                        選んだ値4=$"{Diagnostic} [node {Mapping.NodeId}]";
                    }
                    Console.Error.WriteLine(選んだ値4);
                }
                if(!Compile.Success){continue;}
                var Reflection=JsonSerializer.SerializeToUtf8Bytes(new{
                    entry=Contract.LogicalName,
                    profile=Contract.Profile,
                    stage=Contract.Stage.ToString(),
                    abi=Abi,
                });
                Entries.Add(new ShaderArtifactEntry{
                    LogicalName=Contract.LogicalName,
                    Profile=Contract.Profile,
                    Stage=Contract.Stage,
                    Dxil=Compile.Bytecode,
                    Reflection=Reflection,
                    PsoKey=ComputePsoKey(Compile.Bytecode,Abi,Contract.LogicalName),
                });
            }
            if(Entries.Count!=Contracts.Count){return 1;}
            var Artifact=new ShaderArtifactDocument{
                Target=Target,
                AbiHash=Abi,
                SemanticHash=SemanticHash,
                DependencyHash=DependencyHash,
                CompilerProvenance=Provenance,
                Entries=Entries,
            };
            if(!WriteArtifact(Artifact,CacheOutput)){return 1;}
            Console.WriteLine($"built {ArtifactPath} {DependencyHash} entries={Contracts.Count} workers={Workers}");
            return 0;
        }
        bool WriteArtifact(ShaderArtifactDocument Artifact,string?CacheOutput){
            using var Buffer=new MemoryStream();
            ShaderArtifactSerializer.Write(Buffer,in Artifact,out var Error);
            if(!string.IsNullOrEmpty(Error)){
                Console.Error.WriteLine(Error);
                return false;
            }
            var Bytes=Buffer.ToArray();
            if(CacheOutput is not null){WriteAtomicBytes(CacheOutput,Bytes);}
            WriteAtomicBytes(ArtifactPath,Bytes);
            return true;
        }
    }
    private static ShaderArtifactDocument?ReadReusableArtifact(string ArtifactPath,ShaderArtifactTargetKind Target,string Abi,
        ShaderCompilerProvenance Provenance,IReadOnlyList<ShaderArtifactEntryContract>Contracts){
        if(!File.Exists(ArtifactPath)){return null;}
        try{
            using var Stream=new FileStream(ArtifactPath,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            if(!ShaderArtifactSerializer.TryRead(Stream,Target,Abi,out var Artifact,out _)||Artifact is null){return null;}
            if(Artifact.CompilerProvenance.CompilerName==Provenance.CompilerName
                &&Artifact.CompilerProvenance.CompilerVersion==Provenance.CompilerVersion
                &&Artifact.CompilerProvenance.DxcVersion==Provenance.DxcVersion
                &&Artifact.Entries.Count==Contracts.Count
                &&Contracts.All(Contract=>Artifact.Entries.Any(Entry=>Entry.LogicalName==Contract.LogicalName&&Entry.Profile==Contract.Profile&&Entry.Stage==Contract.Stage&&Entry.Dxil.Length>0))){
                return Artifact;
            }else{
                return null;
            }
        }catch(IOException){return null;}
    }
    private static string GetNativeCompilerFingerprint(){
        using var Compiler=File.OpenRead(Path.Combine(AppContext.BaseDirectory,"dxcompiler.dll"));
        using var Validator=File.OpenRead(Path.Combine(AppContext.BaseDirectory,"dxil.dll"));
        return Convert.ToHexString(SHA256.HashData(Compiler))+Convert.ToHexString(SHA256.HashData(Validator));
    }
    private static string HashText(string Value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Value)));
    private static int DumpHlsl(string[]Arguments){
        if(Arguments.Length<2||Arguments.Length>3){
            WriteUsage();
            return 2;
        }
        var Resolved=ShaderGraphDependencyComposition.Resolve(Arguments[1]);
        var Target=MapTarget(Resolved.Composed.Target.Kind);
        var Source=ComposeTargetSource(Target,ExportDocument(Resolved.Composed).Hlsl);
        if(Arguments.Length==3){
            WriteAtomicText(Path.GetFullPath(Arguments[2]),Source);
        }else{
            Console.Write(Source);
        }
        return 0;
    }
    private static string ComposeTargetSource(ShaderArtifactTargetKind Target,string Source){
        if(Target==ShaderArtifactTargetKind.Stage){
            return StagePresentationShaderSource.SceneEncoding+"\n"+Source+StagePresentationShaderSource.Source;
        }else{
            return Source;
        }
    }
    private static int ExtractSubgraphInternal(string[]Arguments){
        if(Arguments.Length!=5){
            WriteUsage();
            return 2;
        }
        var RootPath=Path.GetFullPath(Arguments[1]);
        var OutputPath=Path.GetFullPath(Arguments[2]);
        var Indices=ParseIndices(Arguments[4]);
        var Root=ReadGraph(RootPath);
        var RelativePath=Path.GetRelativePath(Path.GetDirectoryName(RootPath)!,OutputPath);
        var Updated=ShaderGraphDependencyComposition.ExtractSyntaxDeclarations(Root,Indices,Arguments[3],RelativePath,out var Dependency);
        WriteAtomicText(OutputPath,ShaderGraphCanonicalization.ToCanonicalJson(Dependency));
        WriteAtomicText(RootPath,ShaderGraphCanonicalization.ToCanonicalJson(Updated));
        Console.WriteLine($"extracted {Arguments[3]} declarations={string.Join(',',Indices.OrderBy(Index=>Index))} -> {OutputPath}");
        return 0;
    }
    private static HashSet<int>ParseIndices(string Value){
        var Result=new HashSet<int>();
        foreach(var Part in Value.Split(',',StringSplitOptions.RemoveEmptyEntries)){
            var Range=Part.Split('-');
            if(Range.Length==1&&int.TryParse(Range[0],out var Index)){
                Result.Add(Index);
            }else if(Range.Length==2&&int.TryParse(Range[0],out var Start)&&int.TryParse(Range[1],out var End)&&Start<=End){
                for(var Current=Start;Current<=End;Current++){Result.Add(Current);}
            }else{
                throw new InvalidDataException($"Invalid declaration range: {Part}");
            }
        }
        return Result;
    }
    private static int Publish(string[]Arguments){
        if(Arguments.Length!=3){
            WriteUsage();
            return 2;
        }
        PublishArtifact(Path.GetFullPath(Arguments[1]),Path.GetFullPath(Arguments[2]));
        return 0;
    }
    private static int PublishBatch(string[]Arguments){
        if(Arguments.Length!=3){
            WriteUsage();
            return 2;
        }
        var OutputDirectory=Path.GetFullPath(Arguments[2]);
        foreach(var Source in File.ReadLines(Arguments[1])){
            PublishArtifact(Path.GetFullPath(Source),Path.Combine(OutputDirectory,Path.GetFileName(Source)));
        }
        return 0;
    }
    private static void PublishArtifact(string SourcePath,string OutputPath){
        WriteAtomicBytes(OutputPath,File.ReadAllBytes(SourcePath));
        Console.WriteLine($"published {OutputPath}");
    }
    private static int MigrateInternal(string[]Arguments){
        if(Arguments.Length!=4||!Enum.TryParse<ShaderGraphTargetKind>(Arguments[2],true,out var Target)||!Enum.IsDefined(Target)){
            WriteUsage();
            return 2;
        }
        var SourcePath=Path.GetFullPath(Arguments[1]);
        var OutputPath=Path.GetFullPath(Arguments[3]);
        var Source=File.ReadAllText(SourcePath);
        var Document=HlslSyntaxGraphConverter.Import(Source,SourcePath,Target);
        var Validation=ShaderGraphValidator.Validate(Document);
        if(!Validation.IsValid){
            throw new InvalidDataException(string.Join(Environment.NewLine,Validation.Diagnostics.Select(Diagnostic=>Diagnostic.Message)));
        }
        WriteAtomicText(OutputPath,ShaderGraphCanonicalization.ToCanonicalJson(Document));
        Console.WriteLine($"migrated {OutputPath} nodes={Document.Subgraphs.Sum(Subgraph=>Subgraph.Nodes.Count)}");
        return 0;
    }
    private static ShaderGraphDocument ReadGraph(string PathValue){
        var FullPath=Path.GetFullPath(PathValue);
        var Document=ShaderGraphCanonicalization.FromJson(File.ReadAllText(FullPath));
        return Document??throw new InvalidDataException($"Shader Graph '{FullPath}' is empty.");
    }
    private static HlslSyntaxGraphExportResult ExportDocument(ShaderGraphDocument Document){
        var Root=Document.Subgraphs.Single(Subgraph=>Subgraph.Id==Document.RootSubgraphId);
        if(Root.Nodes.Any(Node=>Node.GetArgumentValue(HlslSyntaxGraphContract.ClrTypeArgument)=="UnityShaderParser.HLSL.TranslationUnitNode")){
            return HlslSyntaxGraphConverter.ExportWithSourceMap(Document);
        }
        var Result=ShaderGraphEmitter.Emit(Document);
        if(!Result.Success){
            throw new InvalidDataException(string.Join(Environment.NewLine,Result.Diagnostics.Select(Diagnostic=>Diagnostic.Message)));
        }
        return new HlslSyntaxGraphExportResult{Hlsl=Result.Hlsl,SourceMap=Result.SourceMap};
    }
    private static ShaderArtifactTargetKind MapTarget(ShaderGraphTargetKind Target){
        return Target switch{
            ShaderGraphTargetKind.Stage=>ShaderArtifactTargetKind.Stage,
            _=>throw new ArgumentOutOfRangeException(nameof(Target)),
        };
    }
    private static string ComputePsoKey(byte[]Dxil,string AbiHash,string EntryName){
        using var Hash=SHA256.Create();
        var Metadata=Encoding.UTF8.GetBytes(AbiHash+":"+EntryName);
        var Bytes=new byte[Dxil.Length+Metadata.Length];
        Buffer.BlockCopy(Dxil,0,Bytes,0,Dxil.Length);
        Buffer.BlockCopy(Metadata,0,Bytes,Dxil.Length,Metadata.Length);
        return Convert.ToHexString(Hash.ComputeHash(Bytes));
    }
    private static void WriteAtomicText(string OutputPath,string TextValue){
        WriteAtomicBytes(OutputPath,new UTF8Encoding(false).GetBytes(TextValue));
    }
    private static void WriteAtomicBytes(string OutputPath,byte[]Bytes){
        var DirectoryPath=Path.GetDirectoryName(OutputPath);
        if(!string.IsNullOrEmpty(DirectoryPath)){
            Directory.CreateDirectory(DirectoryPath);
        }
        if(File.Exists(OutputPath)&&File.ReadAllBytes(OutputPath).AsSpan().SequenceEqual(Bytes)){
            return;
        }
        var TemporaryPath=OutputPath+".tmp."+Guid.NewGuid().ToString("N");
        try{
            File.WriteAllBytes(TemporaryPath,Bytes);
            File.Move(TemporaryPath,OutputPath,true);
        }finally{
            if(File.Exists(TemporaryPath)){
                File.Delete(TemporaryPath);
            }
        }
    }
    private static int UnknownCommand(string Command){
        Console.Error.WriteLine($"Unknown command: {Command}");
        WriteUsage();
        return 2;
    }
    private static void WriteUsage(){
        Console.Error.WriteLine("validate <graph>");
        Console.Error.WriteLine("build <graph> <artifact> [generated-hlsl] [Debug|Release]");
        Console.Error.WriteLine("build-batch <source-list> <output-directory> <Debug|Release>");
        Console.Error.WriteLine("build-compute <hlsl> <artifact> [Debug|Release]");
        Console.Error.WriteLine("build-compute-batch <source-list> <output-directory> <Debug|Release>");
        Console.Error.WriteLine("build-distance-fields <model-content-directory> <source-uri> <output.cgesdf>");
        Console.Error.WriteLine("dump-hlsl <graph> [output]");
        Console.Error.WriteLine("publish <artifact> <output>");
        Console.Error.WriteLine("publish-batch <artifact-list> <output-directory>");
        Console.Error.WriteLine("extract-subgraph-internal <root-graph> <subgraph> <name> <indices>");
        Console.Error.WriteLine("migrate-internal <hlsl> <Stage> <graph>");
    }
}
