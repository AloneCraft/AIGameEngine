using System.Collections.Concurrent;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using CSharpGameEngine.Compiler.Hlsl;
using CSharpGameEngine.ShaderArtifacts;
namespace CSharpGameEngine.ShaderGraph.Cli;
/// <summary>
/// ゲームの DLL に生成器が入れた、効果の計算（HLSL の定数）を翻訳する。成果物の名前は計算の中身から決まるので、同じ名前があれば飛ばす。
/// 使わなくなった成果物は、出力のフォルダーから消す。
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows6.1")]
internal static class EffectBuild {
    private const string Namespace="CSharpGameEngine.Generated";
    private const string TypeName="CgeEffectShaders";
    private const string Extension=".cgeshaderartifact";
    private const int KeyLength=32;
    internal static int Run(string[]Arguments){
        if(Arguments.Length is <3 or >4){
            Console.Error.WriteLine("build-effects <game assembly> <output directory> [Debug|Release]");
            return 2;
        }
        var Folder=Path.GetFullPath(Arguments[2]);
        var Debug=Arguments.Length==4&&string.Equals(Arguments[3],"Debug",StringComparison.OrdinalIgnoreCase);
        var Kernels=Read(Arguments[1]);
        if(Kernels.Count>0){ _=Directory.CreateDirectory(Folder); }
        var Errors=new ConcurrentBag<string>();
        var Built=0;
        Parallel.ForEach(Kernels,new ParallelOptions{ MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount/2,1,8) },Kernel=>{
            if(Build(Kernel.Value.Name,Kernel.Key,Kernel.Value.Hlsl,Folder,Debug,Errors)){ _=Interlocked.Increment(ref Built); }
        });
        if(Directory.Exists(Folder)){
            foreach(var Old in Directory.EnumerateFiles(Folder,"*"+Extension)){
                if(!Kernels.ContainsKey(Path.GetFileNameWithoutExtension(Old))){ File.Delete(Old); }
            }
        }
        foreach(var Error in Errors.Order(StringComparer.Ordinal)){ Console.Error.WriteLine(Error); }
        Console.WriteLine($"effects: {Kernels.Count} total, {Built} built");
        return Errors.IsEmpty?0:1;
    }
    /// <summary>定数の名前は「効果の名前_番号_中身から決まる名前」。同じ中身の計算は 1 つにまとまる。</summary>
    internal static SortedDictionary<string,(string Name,string Hlsl)>Read(string AssemblyPath){
        SortedDictionary<string,(string Name,string Hlsl)>Found=new(StringComparer.Ordinal);
        using var Stream=File.OpenRead(AssemblyPath);
        using var Pe=new PEReader(Stream);
        if(!Pe.HasMetadata){ return Found; }
        var Reader=Pe.GetMetadataReader();
        foreach(var TypeHandle in Reader.TypeDefinitions){
            var Type=Reader.GetTypeDefinition(TypeHandle);
            if(Reader.GetString(Type.Name)!=TypeName||Reader.GetString(Type.Namespace)!=Namespace){ continue; }
            foreach(var FieldHandle in Type.GetFields()){
                var Field=Reader.GetFieldDefinition(FieldHandle);
                if(Field.GetDefaultValue().IsNil){ continue; }
                var Name=Reader.GetString(Field.Name);
                var Blob=Reader.GetBlobReader(Reader.GetConstant(Field.GetDefaultValue()).Value);
                Found[Name[^KeyLength..]]=(Name[..^(KeyLength+1)],Blob.ReadUTF16(Blob.Length));
            }
        }
        return Found;
    }
    private static bool Build(string Name,string Key,string Hlsl,string Folder,bool Debug,ConcurrentBag<string>Errors){
        const ShaderArtifactTargetKind Target=ShaderArtifactTargetKind.Compute;
        var ArtifactPath=Path.Combine(Folder,Key+Extension);
        var Version="1.0.0"+(Debug?"-Debug":"-Release");
        if(ShaderGraphCli.CanReuseArtifact(ArtifactPath,Target,Key,Key,Version)){ return false; }
        var HlslPath=Path.Combine(Folder,Key+".hlsl");
        File.WriteAllText(HlslPath,Hlsl,new UTF8Encoding(false));
        HlslCompileResult Result;
        try{
            Result=HlslCompiler.Compile(new HlslCompileRequest{ FilePath=HlslPath,EntryPoint="main",TargetProfile="cs_6_0",EnableDebugInfo=Debug });
        } finally {
            File.Delete(HlslPath);
        }
        if(!Result.Success){
            foreach(var Diagnostic in Result.Diagnostics.Where(static Diagnostic=>Diagnostic.Severity==HlslDiagnosticSeverity.Error).Take(4)){
                Errors.Add($"error CGEF001: {Name}: {Diagnostic.Message} (generated HLSL line {Diagnostic.Line})");
            }
            return false;
        }
        var Contract=ShaderArtifactAbi.GetEntries(Target)[0];
        var Abi=ShaderArtifactAbi.GetHash(Target);
        ShaderArtifactDocument Artifact=new(){ Target=Target,AbiHash=Abi,SemanticHash=Key,DependencyHash=Key,
            CompilerProvenance=new ShaderCompilerProvenance("CSharpGameEngine.ShaderGraph.Cli",Version,"1.9.2607.13"),
            Entries=[new ShaderArtifactEntry{ LogicalName=Contract.LogicalName,Profile=Contract.Profile,Stage=Contract.Stage,Dxil=Result.Bytecode,Reflection=[1],PsoKey=ShaderGraphCli.ComputePsoKey(Result.Bytecode,Abi,Contract.LogicalName) }] };
        using var Buffer=new MemoryStream();
        ShaderArtifactSerializer.Write(Buffer,in Artifact,out var Error);
        if(!string.IsNullOrEmpty(Error)){
            Errors.Add($"error CGEF002: {Name}: {Error}");
            return false;
        }
        ShaderGraphCli.WriteAtomicBytes(ArtifactPath,Buffer.ToArray());
        return true;
    }
}
