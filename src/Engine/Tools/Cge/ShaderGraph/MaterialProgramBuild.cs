using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using AIGameEngine.Compiler.Hlsl;
using AIGameEngine.ShaderArtifacts;
namespace AIGameEngine.ShaderGraph.Cli;
/// <summary>
/// 材質の計算（<see cref="MaterialProgramDocument"/>）を、Stage のシェーダーにつないで翻訳する。
/// 一覧の 1 行は「計算のファイル|成果物のファイル」。中身、Stage のシェーダー、入口の一覧が変わっていない物は飛ばす。
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows6.1")]
internal static class MaterialProgramBuild{
    private const string CompilerVersion="1.0.0";
    internal static int Run(string[]Arguments){
        if(Arguments.Length is <3 or >4){
            Console.Error.WriteLine("build-programs <stage-hlsl> <list> [Debug|Release]");
            return 2;
        }
        var Stage=File.ReadAllText(Arguments[1]);
        var Debug=Arguments.Length==4&&string.Equals(Arguments[3],"Debug",StringComparison.OrdinalIgnoreCase);
        var Jobs=File.ReadAllLines(Arguments[2]).Where(static Line=>Line.Length>0).Select(static Line=>Line.Split('|')).ToArray();
        var Errors=new ConcurrentBag<string>();
        var Built=0;
        Parallel.ForEach(Jobs,new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount/2,1,8)},Job=>{
            try{
                if(Build(Job[0],Path.GetFullPath(Job[1]),Stage,Debug,Errors)){_=Interlocked.Increment(ref Built);}
            }catch(Exception Error) when(Error is IOException or UnauthorizedAccessException or InvalidDataException){
                Errors.Add($"{Path.GetFullPath(Job[0])}: error CGEP001: {Error.Message}");
            }
        });
        foreach(var Error in Errors.Order(StringComparer.Ordinal)){Console.Error.WriteLine(Error);}
        Console.WriteLine($"material programs: {Jobs.Length} total, {Built} built");
        return Errors.IsEmpty?0:1;
    }
    private static bool Build(string SourcePath,string ArtifactPath,string Stage,bool Debug,ConcurrentBag<string>Errors){
        var Text=File.ReadAllText(SourcePath);
        var Document=MaterialProgramDocument.Parse(Text);
        var Source=Document.Compose(Stage,MaterialProgramDocument.Expand(Text,File.ReadAllText));
        var Version=CompilerVersion+(Debug?"-Debug":"-Release");
        var Hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Source)));
        var Abi=ShaderArtifactAbi.GetHash(ShaderArtifactTargetKind.MaterialProgram);
        if(IsCurrent(ArtifactPath,Abi,Hash,Version,Document.Entries().Select(static Contract=>Contract.LogicalName))){return false;}
        _=Directory.CreateDirectory(Path.GetDirectoryName(ArtifactPath)!);
        // シェーダーの翻訳器は、英数字のほかの文字があるファイル名を読めない。素材の名前は使わない。
        var HlslPath=Path.Combine(Path.GetDirectoryName(ArtifactPath)!,Guid.NewGuid().ToString("N")+".hlsl");
        List<ShaderArtifactEntry>Entries=[];
        try{
            File.WriteAllText(HlslPath,Source,new UTF8Encoding(false));
            foreach(var Contract in Document.Entries()){
                List<HlslDefine>Defines=[];
                if(Contract.Stage==ShaderArtifactEntryStage.Vertex){Defines.Add(new("PROGRAM_VERTEX","1"));}
                if(Contract.LogicalName.Contains("Shadow",StringComparison.Ordinal)){Defines.Add(new("PROGRAM_SHADOW","1"));}
                if(Contract.LogicalName.Contains("Motion",StringComparison.Ordinal)){Defines.Add(new("PROGRAM_MOTION","1"));}
                if(Contract.LogicalName.Contains("Card",StringComparison.Ordinal)){Defines.Add(new("PROGRAM_CARD","1"));}
                if(Contract.LogicalName.Contains("Canvas",StringComparison.Ordinal)){Defines.Add(new("PROGRAM_CANVAS","1"));}
                var Result=HlslCompiler.Compile(new HlslCompileRequest{FilePath=HlslPath,EntryPoint=Contract.LogicalName,TargetProfile=Contract.Profile,Defines=Defines,EnableDebugInfo=Debug});
                if(!Result.Success){
                    foreach(var Diagnostic in Result.Diagnostics.Where(static Diagnostic=>Diagnostic.Severity==HlslDiagnosticSeverity.Error).Take(8)){
                        Errors.Add($"{Path.GetFullPath(SourcePath)}({Diagnostic.Line},{Diagnostic.Column}): error CGEP002: {Contract.LogicalName}: {Diagnostic.Message} [{Diagnostic.FileName}]");
                    }
                    return false;
                }
                Entries.Add(new ShaderArtifactEntry{LogicalName=Contract.LogicalName,Profile=Contract.Profile,Stage=Contract.Stage,Dxil=Result.Bytecode,Reflection=[1],
                    PsoKey=ShaderGraphCli.ComputePsoKey(Result.Bytecode,Abi,Contract.LogicalName)});
            }
        }finally{
            File.Delete(HlslPath);
        }
        ShaderArtifactDocument Artifact=new(){Target=ShaderArtifactTargetKind.MaterialProgram,AbiHash=Abi,SemanticHash=Hash,DependencyHash=Hash,
            CompilerProvenance=new ShaderCompilerProvenance("AIGameEngine.ShaderGraph.Cli",Version,"1.9.2607.13"),Entries=Entries};
        using var Buffer=new MemoryStream();
        ShaderArtifactSerializer.Write(Buffer,in Artifact,out var Error);
        if(!string.IsNullOrEmpty(Error)){throw new InvalidDataException(Error);}
        ShaderGraphCli.WriteAtomicBytes(ArtifactPath,Buffer.ToArray());
        return true;
    }
    private static bool IsCurrent(string ArtifactPath,string Abi,string Hash,string Version,IEnumerable<string>EntryNames){
        if(!File.Exists(ArtifactPath)){return false;}
        using var Stream=File.OpenRead(ArtifactPath);
        return ShaderArtifactSerializer.TryRead(Stream,ShaderArtifactTargetKind.MaterialProgram,Abi,out var Artifact,out _)&&Artifact is not null
            &&Artifact.SemanticHash==Hash&&Artifact.CompilerProvenance.CompilerVersion==Version
            &&Artifact.Entries.Select(static Entry=>Entry.LogicalName).Order(StringComparer.Ordinal).SequenceEqual(EntryNames.Order(StringComparer.Ordinal));
    }
}
