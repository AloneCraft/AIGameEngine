using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AIGameEngine.Compiler.Hlsl;
using AIGameEngine.ShaderArtifacts;
using AIGameEngine.ShaderGraph;
namespace AIGameEngine.ShaderGraph.Cli;
[System.Runtime.Versioning.SupportedOSPlatform("windows6.1")]
internal static class ShaderGraphCli{
    public static int Run(string[]Arguments){
        try{
            if(Arguments.Length==0){
                WriteUsage();
                return 2;
            }
            return Arguments[0] switch{
                "validate"=>Validate(Arguments),
                "build"=>Build(Arguments),
                "build-compute"=>BuildCompute(Arguments),
                "build-programs"=>MaterialProgramBuild.Run(Arguments),
                "build-computes"=>ComputeProgramBuild.Run(Arguments),
                "build-effects"=>EffectBuild.Run(Arguments),
                "build-distance-fields"=>BuildDistanceFields(Arguments),
                "dump-hlsl"=>DumpHlsl(Arguments),
                "publish"=>Publish(Arguments),
                "extract-subgraph-internal"=>ExtractSubgraphInternal(Arguments),
                "migrate-internal"=>MigrateInternal(Arguments),
                _=>UnknownCommand(Arguments[0]),
            };
        }catch(global::System.Exception Exception)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Exception)){
            // MSBuild の Exec は標準形式の 1 行だけをエラーとして一覧表示し、残りの出力は MSB3073 のメッセージとして表示する。
            // 読み取り不能または存在しないファイルは作成者が修正する必要があるため、その行だけを示す。それ以外はトレースを維持する。
            Console.Error.WriteLine((Arguments.Length>1?Arguments[1]+": ":string.Empty)+"error: "+Exception.Message);
            if(Exception is not (JsonException or InvalidDataException or IOException or UnauthorizedAccessException)){
                Console.Error.WriteLine(Exception);
            }
            return 1;
        }
    }
    /// <summary>グラフ上の位置でビルドがエラーまたは警告として表示する、MSBuild 標準形式のグラフ診断。</summary>
    private static string BuildMessage(string GraphPath,ShaderGraphDiagnostic Diagnostic)=>
        $"{GraphPath}: {(Diagnostic.Severity==ShaderGraphDiagnosticSeverity.Error?"error":"warning")} {Diagnostic.Code}: {Diagnostic.Message}"
        +(Diagnostic.NodeId is {}NodeId?$" [node {NodeId}]":string.Empty);
    private static int BuildCompute(string[]Arguments){
        if(Arguments.Length<3||Arguments.Length>4){
            WriteUsage();
            return 2;
        }
        string SourcePath=Path.GetFullPath(Arguments[1]);
        string ArtifactPath=Path.GetFullPath(Arguments[2]);
        string Configuration=Arguments.Length==4?Arguments[3]:"Release";
        byte[]SourceBytes=File.ReadAllBytes(SourcePath);
        string SourceHash=Convert.ToHexString(SHA256.HashData(SourceBytes));
        string DependencyHash=HlslDependencies.Hash(SourcePath);
        const ShaderArtifactTargetKind Target=ShaderArtifactTargetKind.Compute;
        var Contracts=ShaderArtifactAbi.GetComputeEntries(Encoding.UTF8.GetString(SourceBytes));
        string CompilerVersion="1.1.0-"+(string.Equals(Configuration,"Debug",StringComparison.OrdinalIgnoreCase)?"Debug":"Release");
        if(CanReuseArtifact(ArtifactPath,Target,SourceHash,DependencyHash,CompilerVersion,Contracts)){
            Console.WriteLine($"up-to-date {ArtifactPath} {SourceHash}");
            return 0;
        }
        List<ShaderArtifactEntry>Entries=[];
        foreach(var Contract in Contracts){
            var Compile=HlslCompiler.Compile(new HlslCompileRequest{
                FilePath=SourcePath,
                EntryPoint=Contract.LogicalName,
                TargetProfile=Contract.Profile,
                EnableDebugInfo=string.Equals(Configuration,"Debug",StringComparison.OrdinalIgnoreCase),
            });
            foreach(var Diagnostic in Compile.Diagnostics){Console.Error.WriteLine(Diagnostic);}
            if(!Compile.Success){return 1;}
            byte[]Reflection=JsonSerializer.SerializeToUtf8Bytes(new{
                entry=Contract.LogicalName,
                profile=Contract.Profile,
                stage=Contract.Stage.ToString(),
                abi=ShaderArtifactAbi.GetHash(Target),
            });
            Entries.Add(new ShaderArtifactEntry{
                LogicalName=Contract.LogicalName,
                Profile=Contract.Profile,
                Stage=Contract.Stage,
                Dxil=Compile.Bytecode,
                Reflection=Reflection,
                PsoKey=ComputePsoKey(Compile.Bytecode,ShaderArtifactAbi.GetHash(Target),Contract.LogicalName),
            });
        }
        ShaderArtifactDocument Artifact=new(){
            Target=Target,
            AbiHash=ShaderArtifactAbi.GetHash(Target),
            SemanticHash=SourceHash,
            DependencyHash=DependencyHash,
            CompilerProvenance=Provenance(CompilerVersion),
            Entries=Entries,
        };
        using MemoryStream Buffer=new();
        ShaderArtifactSerializer.Write(Buffer,in Artifact,out string Error);
        if(!string.IsNullOrEmpty(Error)){
            Console.Error.WriteLine(Error);
            return 1;
        }
        WriteAtomicBytes(ArtifactPath,Buffer.ToArray());
        Console.WriteLine($"built {ArtifactPath} {SourceHash}");
        return 0;
    }
    /// <summary>
    /// ADR-0078/M0110：1 つの glTF のメッシュ距離場をビルド時に作成する。シェーダー成果物と同様にゲーム開始前にジオメトリを準備するが、ライティングはベイクしない。インポーター順にメッシュ 1 つにつき 1 エントリを作る。スキニングのみで描画されるメッシュには距離場を作らない。同じファイルがある場合は変更しない。
    /// </summary>
    /// <summary>一覧の 1 行は「形のファイル|成果物のファイル」。形ごとに起動し直さず、1 回でまとめて作る。</summary>
    private static int BuildDistanceFields(string[]Arguments){
        if(Arguments.Length==4){
            return BuildDistanceField(Arguments[1],Arguments[2],Arguments[3]);
        }
        if(Arguments.Length!=3){
            WriteUsage();
            return 2;
        }
        var Failed=0;
        Parallel.ForEach(File.ReadAllLines(Arguments[2]).Where(static Line=>Line.Length>0).Select(static Line=>Line.Split('|')),
            new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount/2,1,8)},Job=>{
            try{
                if(BuildDistanceField(Arguments[1],Job[0],Job[1])!=0){_=Interlocked.Increment(ref Failed);}
            }catch(Exception Error) when(Error is InvalidDataException or IOException or UnauthorizedAccessException or JsonException){
                Console.Error.WriteLine($"{Job[0]}: error MSDF001: {Error.Message}");
                _=Interlocked.Increment(ref Failed);
            }
        });
        return Failed==0?0:1;
    }
    private static int BuildDistanceField(string ContentDirectory,string Source,string Output){
        string SourcePath=Source.Replace('\\','/');
        string OutputPath=Path.GetFullPath(Output);
        using var Scene=AIGameEngine.Content.Models.ModelAssetBundle.OpenAsync(ContentDirectory,SourcePath).GetAwaiter().GetResult();
        var Rigid=Scene.Model.Nodes.Where(Node=>Node.SkinIndex<0&&Node.MeshIndex>=0).Select(Node=>Node.MeshIndex).ToHashSet();
        var Skinned=Scene.Model.Nodes.Where(Node=>Node.SkinIndex>=0&&Node.MeshIndex>=0).Select(Node=>Node.MeshIndex).Where(Index=>!Rigid.Contains(Index)).ToHashSet();
        IReadOnlyList<(AIGameEngine.Contracts.Hash256 MeshHash,AIGameEngine.Rendering.MeshDistanceField?Field)>Previous=[];
        if(File.Exists(OutputPath)){_=AIGameEngine.Rendering.MeshDistanceFieldCodec.TryRead(File.ReadAllBytes(OutputPath),out Previous,out _);}
        List<(AIGameEngine.Contracts.Hash256 MeshHash,AIGameEngine.Rendering.MeshDistanceField?Field)>Entries=[];
        var Fields=0;
        for(var Index=0;Index<Scene.Meshes.Length;Index++){
            var Mesh=Scene.Meshes[Index];
            var Hash=AIGameEngine.Rendering.MeshDistanceField.ComputeMeshHash(Mesh.Positions,Mesh.Indices);
            AIGameEngine.Rendering.MeshDistanceField?Field=null;
            if(!Skinned.Contains(Index)){
                try{
                    Field=Index<Previous.Count&&Previous[Index].MeshHash==Hash&&Previous[Index].Field is{}Cached?Cached:AIGameEngine.Rendering.MeshDistanceFieldBuilder.Build(Mesh.Positions,Mesh.Indices);
                }catch(ArgumentException Error){
                    Console.Error.WriteLine($"{SourcePath}: error MSDF002: mesh {Index}: {Error.Message}");
                    return 1;
                }
            }
            if(Field is not null){Fields++;}
            Entries.Add((Hash,Field));
        }
        WriteAtomicBytes(OutputPath,AIGameEngine.Rendering.MeshDistanceFieldCodec.Write(Entries));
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
        if(string.Equals(Path.GetExtension(GraphPath),".cgesubgraph",StringComparison.OrdinalIgnoreCase)){
            Console.Error.WriteLine("Subgraph assets are validated but do not produce root shader artifacts. Use validate instead of build.");
            return 1;
        }
        var ArtifactPath=Path.GetFullPath(Arguments[2]);
        var HlslPath=Arguments.Length>=4?Path.GetFullPath(Arguments[3]):Path.ChangeExtension(ArtifactPath,"generated.hlsl");
        var Configuration=Arguments.Length==5?Arguments[4]:"Release";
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
        var CompilerVersion="1.1.0-"+(string.Equals(Configuration,"Debug",StringComparison.OrdinalIgnoreCase)?"Debug":"Release");
        if(CanReuseArtifact(ArtifactPath,Target,Resolved.SemanticHash,Resolved.DependencyHash,CompilerVersion)){
            Console.WriteLine($"up-to-date {ArtifactPath} {Resolved.DependencyHash}");
            return 0;
        }
        var Entries=new List<ShaderArtifactEntry>();
        foreach(var Contract in ShaderArtifactAbi.GetEntries(Target)){
            var Compile=HlslCompiler.Compile(new HlslCompileRequest{
                FilePath=HlslPath,
                EntryPoint=Contract.LogicalName,
                TargetProfile=Contract.Profile,
                EnableDebugInfo=string.Equals(Configuration,"Debug",StringComparison.OrdinalIgnoreCase),
            });
            foreach(var Diagnostic in Compile.Diagnostics){
                var Mapping=Export.SourceMap.Entries.FirstOrDefault(Entry=>Diagnostic.Line>=Entry.StartLine&&Diagnostic.Line<=Entry.EndLine);
                Console.Error.WriteLine(Mapping is null?Diagnostic.ToString():$"{Diagnostic} [node {Mapping.NodeId}]");
            }
            if(!Compile.Success){
                return 1;
            }
            var Reflection=JsonSerializer.SerializeToUtf8Bytes(new{
                entry=Contract.LogicalName,
                profile=Contract.Profile,
                stage=Contract.Stage.ToString(),
                abi=ShaderArtifactAbi.GetHash(Target),
            });
            Entries.Add(new ShaderArtifactEntry{
                LogicalName=Contract.LogicalName,
                Profile=Contract.Profile,
                Stage=Contract.Stage,
                Dxil=Compile.Bytecode,
                Reflection=Reflection,
                PsoKey=ComputePsoKey(Compile.Bytecode,ShaderArtifactAbi.GetHash(Target),Contract.LogicalName),
            });
        }
        var SemanticHash=Resolved.SemanticHash;
        var Artifact=new ShaderArtifactDocument{
            Target=Target,
            AbiHash=ShaderArtifactAbi.GetHash(Target),
            SemanticHash=SemanticHash,
            DependencyHash=Resolved.DependencyHash,
            CompilerProvenance=Provenance(CompilerVersion),
            Entries=Entries,
        };
        using var Buffer=new MemoryStream();
        ShaderArtifactSerializer.Write(Buffer,in Artifact,out var Error);
        if(!string.IsNullOrEmpty(Error)){
            Console.Error.WriteLine(Error);
            return 1;
        }
        WriteAtomicBytes(ArtifactPath,Buffer.ToArray());
        Console.WriteLine($"built {ArtifactPath} {SemanticHash}");
        return 0;
    }
    /// <summary>成果物に書く、作った道具の印。書く側と <see cref="CanReuseArtifact"/> が同じ値を使うように、ここだけで決める。</summary>
    internal static ShaderCompilerProvenance Provenance(string CompilerVersion)=>new("AIGameEngine.ShaderGraph.Cli",CompilerVersion,"1.9.2607.13");
    internal static bool CanReuseArtifact(string ArtifactPath,ShaderArtifactTargetKind Target,string SemanticHash,string DependencyHash,string CompilerVersion,IReadOnlyList<ShaderArtifactEntryContract>?Entries=null){
        if(!File.Exists(ArtifactPath)){return false;}
        try{
            using var Stream=File.OpenRead(ArtifactPath);
            if(!ShaderArtifactSerializer.TryRead(Stream,Target,ShaderArtifactAbi.GetHash(Target),out var Artifact,out _)||Artifact is null){return false;}
            var Contracts=Entries??ShaderArtifactAbi.GetEntries(Target);
            var Expected=Provenance(CompilerVersion);
            return Artifact.SemanticHash==SemanticHash
                &&Artifact.DependencyHash==DependencyHash
                &&Artifact.CompilerProvenance.CompilerName==Expected.CompilerName
                &&Artifact.CompilerProvenance.CompilerVersion==Expected.CompilerVersion
                &&Artifact.CompilerProvenance.DxcVersion==Expected.DxcVersion
                &&Artifact.Entries.Count==Contracts.Count
                &&Contracts.All(Contract=>Artifact.Entries.Any(Entry=>Entry.LogicalName==Contract.LogicalName&&Entry.Profile==Contract.Profile&&Entry.Stage==Contract.Stage&&Entry.Dxil.Length>0));
        }catch(IOException){return false;}
    }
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
    private static string ComposeTargetSource(ShaderArtifactTargetKind Target,string Source)=>
        Target==ShaderArtifactTargetKind.Stage
            ?StagePresentationShaderSource.SceneEncoding+"\n"+Source+StagePresentationShaderSource.Source
            :Source;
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
        var SourcePath=Path.GetFullPath(Arguments[1]);
        var OutputPath=Path.GetFullPath(Arguments[2]);
        WriteAtomicBytes(OutputPath,File.ReadAllBytes(SourcePath));
        Console.WriteLine($"published {OutputPath}");
        return 0;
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
    internal static string ComputePsoKey(byte[]Dxil,string AbiHash,string EntryName){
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
    internal static void WriteAtomicBytes(string OutputPath,byte[]Bytes){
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
        Console.Error.WriteLine("build-compute <hlsl> <artifact> [Debug|Release]");
        Console.Error.WriteLine("build-programs <stage-hlsl> <list> [Debug|Release]");
        Console.Error.WriteLine("build-computes <list> [Debug|Release]");
        Console.Error.WriteLine("build-effects <game assembly> <output directory> [Debug|Release]");
        Console.Error.WriteLine("build-distance-fields <model-content-directory> <source-uri> <output.cgesdf>");
        Console.Error.WriteLine("build-distance-fields <model-content-directory> <list>");
        Console.Error.WriteLine("dump-hlsl <graph> [output]");
        Console.Error.WriteLine("publish <artifact> <output>");
        Console.Error.WriteLine("extract-subgraph-internal <root-graph> <subgraph> <name> <indices>");
        Console.Error.WriteLine("migrate-internal <hlsl> <Stage> <graph>");
    }
}
