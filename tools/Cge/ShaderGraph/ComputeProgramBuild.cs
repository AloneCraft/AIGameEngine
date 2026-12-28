using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using CSharpGameEngine.Compiler.Hlsl;
using CSharpGameEngine.ShaderArtifacts;
namespace CSharpGameEngine.ShaderGraph.Cli;
/// <summary>GPU の計算（<see cref="ComputeProgramDocument"/>）を翻訳する。一覧の 1 行は「計算のファイル|成果物のファイル」。中身が変わっていない物は飛ばす。</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows6.1")]
internal static class ComputeProgramBuild {
    private const string CompilerVersion="1.0.0";
    internal static int Run(string[]Arguments){
        if(Arguments.Length is <2 or >3){
            Console.Error.WriteLine("build-computes <list> [Debug|Release]");
            return 2;
        }
        var Debug=Arguments.Length==3&&string.Equals(Arguments[2],"Debug",StringComparison.OrdinalIgnoreCase);
        var Jobs=File.ReadAllLines(Arguments[1]).Where(static Line=>Line.Length>0).Select(static Line=>Line.Split('|')).ToArray();
        ConcurrentBag<string>Errors=[];
        var Built=0;
        Parallel.ForEach(Jobs,new ParallelOptions{ MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount/2,1,8) },Job=>{
            try{
                if(Build(Job[0],Path.GetFullPath(Job[1]),Debug,Errors)){ _=Interlocked.Increment(ref Built); }
            } catch(Exception Error) when(Error is IOException or UnauthorizedAccessException or InvalidDataException){
                Errors.Add($"{Path.GetFullPath(Job[0])}: error CGEC001: {Error.Message}");
            }
        });
        foreach(var Error in Errors.Order(StringComparer.Ordinal)){ Console.Error.WriteLine(Error); }
        Console.WriteLine($"compute programs: {Jobs.Length} total, {Built} built");
        if(Errors.IsEmpty){ return 0; }
        return 1;
    }
    private static bool Build(string SourcePath,string ArtifactPath,bool Debug,ConcurrentBag<string>Errors){
        var Text=File.ReadAllText(SourcePath);
        var Document=ComputeProgramDocument.Parse(Text);
        var Source=ComputeProgramDocument.Compose(MaterialProgramDocument.Expand(Text,File.ReadAllText));
        var Version=CompilerVersion+"-Release";
        if(Debug){ Version=CompilerVersion+"-Debug"; }
        var Hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Source)));
        var Abi=ShaderArtifactAbi.GetHash(ShaderArtifactTargetKind.ComputeProgram);
        if(IsCurrent(ArtifactPath,Abi,Hash,Version)){ return false; }
        _=Directory.CreateDirectory(Path.GetDirectoryName(ArtifactPath)!);
        // シェーダーの翻訳器は、英数字のほかの文字があるファイル名を読めない。素材の名前は使わない。
        var HlslPath=Path.Combine(Path.GetDirectoryName(ArtifactPath)!,Guid.NewGuid().ToString("N")+".hlsl");
        List<ShaderArtifactEntry>Entries=[];
        try{
            File.WriteAllText(HlslPath,Source,new UTF8Encoding(false));
            foreach(var Contract in Document.Entries()){
                var Result=HlslCompiler.Compile(new HlslCompileRequest{ FilePath=HlslPath,EntryPoint=Contract.LogicalName,TargetProfile=Contract.Profile,Defines=[new("KERNEL_"+Contract.LogicalName,"1")],EnableDebugInfo=Debug });
                if(!Result.Success){
                    foreach(var Diagnostic in Result.Diagnostics.Where(static Diagnostic=>Diagnostic.Severity==HlslDiagnosticSeverity.Error).Take(8)){
                        Errors.Add($"{Path.GetFullPath(SourcePath)}({Diagnostic.Line},{Diagnostic.Column}): error CGEC002: {Contract.LogicalName}: {Diagnostic.Message} [{Diagnostic.FileName}]");
                    }
                    return false;
                }
                Entries.Add(new ShaderArtifactEntry{ LogicalName=Contract.LogicalName,Profile=Contract.Profile,Stage=Contract.Stage,Dxil=Result.Bytecode,Reflection=[1],
                    PsoKey=ShaderGraphCli.ComputePsoKey(Result.Bytecode,Abi,Contract.LogicalName) });
            }
        } finally {
            File.Delete(HlslPath);
        }
        ShaderArtifactDocument Artifact=new(){ Target=ShaderArtifactTargetKind.ComputeProgram,AbiHash=Abi,SemanticHash=Hash,DependencyHash=Hash,
            CompilerProvenance=new ShaderCompilerProvenance("CSharpGameEngine.ShaderGraph.Cli",Version,"1.9.2607.13"),Entries=Entries };
        using MemoryStream Buffer=new();
        ShaderArtifactSerializer.Write(Buffer,in Artifact,out var Error);
        if(!string.IsNullOrEmpty(Error)){ throw new InvalidDataException(Error); }
        ShaderGraphCli.WriteAtomicBytes(ArtifactPath,Buffer.ToArray());
        return true;
    }
    private static bool IsCurrent(string ArtifactPath,string Abi,string Hash,string Version){
        if(!File.Exists(ArtifactPath)){ return false; }
        using var Stream=File.OpenRead(ArtifactPath);
        return ShaderArtifactSerializer.TryRead(Stream,ShaderArtifactTargetKind.ComputeProgram,Abi,out var Artifact,out _)&&Artifact is not null
            &&Artifact.SemanticHash==Hash&&Artifact.CompilerProvenance.CompilerVersion==Version;
    }
}
