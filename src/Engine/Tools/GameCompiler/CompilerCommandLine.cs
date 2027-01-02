using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Compiler;

/// <summary>
/// 普通のビルドが使うコンパイラーの引数（1 行に 1 つ）から、同じ設定の <see cref="IncrementalGameCompiler"/> を作る。
/// 生成器と解析器の dll はメモリへ写してから読む。動いている間も、ビルドで置き換えられるようにするためである。
/// </summary>
public sealed class CompilerCommandLine:IDisposable{
    private readonly CSharpCommandLineArguments Arguments;
    private readonly string Directory;
    private readonly string ResourcesFrom;
    private AnalyzerContext? Analyzers;

    /// <param name="ResourcesFrom">埋め込んだ素材を引き継ぐ dll。引き継がないなら空。</param>
    public CompilerCommandLine(IEnumerable<string> Lines,string Directory,string ResourcesFrom=""){
        (this.Directory,this.ResourcesFrom)=(Directory,ResourcesFrom);
        this.Arguments=CSharpCommandLineParser.Default.Parse(Lines.Where(Line=>Line.Length>0),Directory,sdkDirectory:null);
        var Bad=this.Arguments.Errors.FirstOrDefault(Error=>Error.Severity==DiagnosticSeverity.Error);
        if(Bad!=null){throw new InvalidDataException(T("コンパイルの設定を読めません。","Cannot read the compile settings. ","No se puede leer la configuración de compilación. ","无法读取编译设置。","컴파일 설정을 읽을 수 없습니다. ")+Bad.GetMessage());}
        this.Sources=[..this.Arguments.SourceFiles.Select(File=>File.Path).Distinct(StringComparer.OrdinalIgnoreCase)];
        this.AdditionalFiles=[..this.Arguments.AdditionalFiles.Select(File=>File.Path).Distinct(StringComparer.OrdinalIgnoreCase)];
        this.FixedInputs=[
            ..this.Arguments.MetadataReferences.Select(Item=>this.Full(Item.Reference)),
            ..this.Arguments.AnalyzerReferences.Select(Item=>this.Full(Item.FilePath)),
            ..this.Arguments.AnalyzerConfigPaths,
            ..ResourcesFrom.Length>0?[ResourcesFrom]:Array.Empty<string>(),
        ];
    }
    private string Full(string Path)=>System.IO.Path.GetFullPath(Path,this.Directory);

    public ImmutableArray<string> Sources{get;}
    public ImmutableArray<string> AdditionalFiles{get;}
    /// <summary>参照する dll、生成器、設定。どれかが変わったら、コンパイラーを作り直す。</summary>
    public ImmutableArray<string> FixedInputs{get;}

    /// <summary>設定だけを読む。ファイルの一覧は <see cref="IncrementalGameCompiler.SetFiles"/> で渡す。</summary>
    public IncrementalGameCompiler Create(){
        var References=this.Arguments.MetadataReferences.AsParallel().AsOrdered()
            .Select(MetadataReference(Item)=>MetadataReference.CreateFromImage(File.ReadAllBytes(this.Full(Item.Reference)),Item.Properties,filePath:this.Full(Item.Reference))).ToImmutableArray();
        this.Analyzers=new(this.Arguments.AnalyzerReferences.Select(Item=>this.Full(Item.FilePath)));
        var (Generators,Found)=this.Analyzers.Read();
        var Configuration=AnalyzerConfigSet.Create(this.Arguments.AnalyzerConfigPaths.Select(Path=>AnalyzerConfig.Parse(File.ReadAllText(Path),Path)).ToList());
        var Name=this.Arguments.CompilationName??Path.GetFileNameWithoutExtension(this.Arguments.OutputFileName)??throw new InvalidDataException(T("コンパイルの設定に、作る dll の名前がありません。","The compile settings have no name for the dll to create.","La configuración de compilación no indica el nombre del dll que hay que crear.","编译设置中没有要生成的 dll 名称。","컴파일 설정에 만들 dll의 이름이 없습니다."));
        // 参照用のアセンブリは、ほかのプロジェクトから使うためのものなので作らない。
        var Emit=this.Arguments.EmitOptions.WithEmitMetadataOnly(false).WithIncludePrivateMembers(true)
            .WithDebugInformationFormat(Microsoft.CodeAnalysis.Emit.DebugInformationFormat.PortablePdb).WithPdbFilePath(Name+".pdb");
        return new(new(Name,this.Arguments.ParseOptions,
            this.Arguments.CompilationOptions.WithConcurrentBuild(true)
                .WithAssemblyIdentityComparer(DesktopAssemblyIdentityComparer.Default)
                .WithSourceReferenceResolver(new SourceFileResolver([],this.Directory))
                .WithXmlReferenceResolver(new XmlFileResolver(this.Directory)),
            Emit,References,Generators,Found,Configuration,this.ResourcesFrom.Length>0?KitCompiler.KeptResources(File.ReadAllBytes(this.ResourcesFrom)):this.Arguments.ManifestResources));
    }

    /// <summary>ファイルを、コンパイラーと同じ読み方で読む。文字ではないファイルは空として渡す。</summary>
    public static SourceText ReadText(string Path){
        using var From=new FileStream(Path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        try{
            try{return SourceText.From(From,Strict,throwIfBinaryDetected:true);}
            catch(System.Text.DecoderFallbackException){
                // UTF-8 でなければ、OS の既定の文字コードで読む。日本語の Windows では Shift-JIS になる。
                From.Position=0;
                return SourceText.From(From,System.Text.CodePagesEncodingProvider.Instance.GetEncoding(0)??System.Text.Encoding.Latin1,throwIfBinaryDetected:true);
            }
        }catch(InvalidDataException){return SourceText.From("",System.Text.Encoding.UTF8);}
    }
    private static readonly System.Text.UTF8Encoding Strict=new(encoderShouldEmitUTF8Identifier:false,throwOnInvalidBytes:true);
    /// <summary>ファイルの一覧だけが替わったとき、読み込んだ生成器を引き取る。</summary>
    internal void KeepAnalyzersOf(CompilerCommandLine Old)=>(this.Analyzers,Old.Analyzers)=(Old.Analyzers,null);
    public void Dispose()=>this.Analyzers?.Unload();

    private sealed class AnalyzerContext:AssemblyLoadContext,IAnalyzerAssemblyLoader{
        private readonly string[] Paths;
        private readonly Dictionary<string,string> ByName=new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string,Assembly> Loaded=new(StringComparer.OrdinalIgnoreCase);
        internal AnalyzerContext(IEnumerable<string> Paths):base("生成器",isCollectible:true){
            this.Paths=[..Paths];
            foreach(var Path in this.Paths){this.AddDependencyLocation(Path);}
        }
        public void AddDependencyLocation(string Path)=>this.ByName.TryAdd(System.IO.Path.GetFileNameWithoutExtension(Path),Path);
        public Assembly LoadFromPath(string Path){
            lock(this.Loaded){
                if(!this.Loaded.TryGetValue(Path,out var Found)){
                    using var Bytes=new MemoryStream(File.ReadAllBytes(Path));
                    this.Loaded.Add(Path,Found=this.LoadFromStream(Bytes));
                }
                return Found;
            }
        }
        /// <summary>コンパイラー自身の型は、こちらと同じものを使わせる。別に読むと、型が合わなくなる。</summary>
        protected override Assembly? Load(AssemblyName Name){
            if(Name.Name is null or "Microsoft.CodeAnalysis" or "Microsoft.CodeAnalysis.CSharp"||!this.ByName.TryGetValue(Name.Name,out var Path)){return null;}
            return this.LoadFromPath(Path);
        }
        internal (ImmutableArray<ISourceGenerator>,ImmutableArray<DiagnosticAnalyzer>) Read(){
            var Generators=ImmutableArray.CreateBuilder<ISourceGenerator>();
            var Analyzers=ImmutableArray.CreateBuilder<DiagnosticAnalyzer>();
            foreach(var Path in this.Paths){
                var Reference=new AnalyzerFileReference(Path,this);
                // 読めない生成器を黙って飛ばすと、普通のビルドと違うゲームができる。
                Reference.AnalyzerLoadFailed+=(_,Error)=>{
                    if(Error.ErrorCode is not AnalyzerLoadFailureEventArgs.FailureErrorCode.NoAnalyzers){
                        throw new InvalidDataException(T($"生成器 {System.IO.Path.GetFileName(Path)} を読めません。{Error.Message}",$"Cannot read the generator {System.IO.Path.GetFileName(Path)}. {Error.Message}",$"No se puede leer el generador {System.IO.Path.GetFileName(Path)}. {Error.Message}",$"无法读取生成器 {System.IO.Path.GetFileName(Path)}。{Error.Message}",$"생성기 {System.IO.Path.GetFileName(Path)}을(를) 읽을 수 없습니다. {Error.Message}"),Error.Exception);
                    }
                };
                Generators.AddRange(Reference.GetGenerators(LanguageNames.CSharp));
                Analyzers.AddRange(Reference.GetAnalyzers(LanguageNames.CSharp));
            }
            return (Generators.ToImmutable(),Analyzers.ToImmutable());
        }
    }
}
