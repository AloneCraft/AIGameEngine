using System.Collections.Immutable;
using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace AIGameEngine.Compiler;

/// <summary>普通のビルドがコンパイラーへ渡したものと同じ入力。ファイルの場所は、名前としてだけ使う。</summary>
public sealed record GameCompileSettings(
    string AssemblyName,CSharpParseOptions Parse,CSharpCompilationOptions Options,EmitOptions Emit,
    ImmutableArray<MetadataReference> References,ImmutableArray<ISourceGenerator> Generators,ImmutableArray<DiagnosticAnalyzer> Analyzers,
    AnalyzerConfigSet Configuration,ImmutableArray<ResourceDescription> Resources);

/// <summary>1 件の知らせ。行と桁は 1 から数える。場所がなければ <paramref name="Path"/> は空。</summary>
public sealed record GameDiagnostic(string Id,bool IsError,string Message,string Path,int Line,int Column) {
    /// <summary>普通のビルドのログと同じ形。</summary>
    public override string ToString(){
        var Kind=this.IsError?"error":"warning";
        if(this.Path.Length==0){return $"{Kind} {this.Id}: {this.Message}";}
        return $"{this.Path}({this.Line},{this.Column}): {Kind} {this.Id}: {this.Message}";
    }
    internal static GameDiagnostic From(Diagnostic Found){
        var At=Found.Location.GetMappedLineSpan();
        if(!At.IsValid){At=Found.Location.GetLineSpan();}
        return new(Found.Id,Found.Severity==DiagnosticSeverity.Error,Found.GetMessage(System.Globalization.CultureInfo.InvariantCulture),
            At.Path??"",At.StartLinePosition.Line+1,At.StartLinePosition.Character+1);
    }
}

/// <summary>作ったアセンブリ。失敗したときは <see cref="Assembly"/> が空で、理由は <see cref="Diagnostics"/> にある。</summary>
public sealed record GameCompileResult(byte[] Assembly,byte[] Symbols,ImmutableArray<GameDiagnostic> Diagnostics,TimeSpan Generated,TimeSpan Emitted) {
    public bool Succeeded=>this.Assembly.Length>0;
    /// <summary><see cref="Assembly"/> に当てる違い。null なら、<see cref="Assembly"/> がそのまま今の版。</summary>
    public GameDelta? Delta{get;init;}
}

/// <summary>
/// ゲームのコンパイルを、前の状態を残したまま繰り返す。変わった文字だけを読み直し、生成器も変わった分だけ動かす。
/// 入力は文字とバイト列だけで、ファイルにもプロセスにも触れない。ブラウザーの中でも同じものを使うためである。
/// 呼び出しは 1 つのスレッドから順に行う。<see cref="Analyze"/> だけは、続きのコンパイルと並んで動いてよい。
/// </summary>
public sealed class IncrementalGameCompiler {
    private readonly GameCompileSettings Settings;
    /// <summary>
    /// null の検査は警告を出すだけで、作るものを変えない。書き出しの時間の 4 割を占めるので、<see cref="Analyze"/> に回す。
    /// </summary>
    private readonly CSharpParseOptions QuickParse;
    private readonly ConfigOptions Configuration;
    private Dictionary<string,SyntaxTree> Trees=new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string,MemoryText> Texts=new(StringComparer.OrdinalIgnoreCase);
    private CSharpCompilation Compilation;
    private GeneratorDriver Driver;
    /// <summary>最後に作った版の、生成したコードまで含む全体。解析器を後から動かすために残す。</summary>
    private CSharpCompilation? Complete;
    /// <summary>最後に全体を書き出した版。</summary>
    private GameBase? Base;
    /// <summary><see cref="Adopt"/> で受け取った版。</summary>
    private GameBase? Adopted;

    public IncrementalGameCompiler(GameCompileSettings Settings){
        this.Settings=Settings;
        this.QuickParse=Settings.Parse.WithFeatures(Settings.Parse.Features.Append(new("run-nullable-analysis","never")));
        this.Configuration=new(Settings.Configuration);
        this.Compilation=CSharpCompilation.Create(Settings.AssemblyName,[],Settings.References,
            Settings.Options.WithSyntaxTreeOptionsProvider(new SyntaxOptions(Settings.Configuration)));
        this.Driver=CSharpGeneratorDriver.Create(Settings.Generators,[],this.QuickParse,this.Configuration);
    }
    private SyntaxTree ParseText(string Path,SourceText Text)=>CSharpSyntaxTree.ParseText(Text,this.QuickParse,Path);

    /// <summary>
    /// 入力のファイルの一覧を決める。前からあるファイルは中身を読み直さない（<see cref="SetSource"/> と <see cref="SetAdditional"/> で替える）。
    /// 並びは普通のビルドと同じにする。生成器の出力が、並びで変わることがあるためである。
    /// </summary>
    public void SetFiles(IReadOnlyList<string> Sources,IReadOnlyList<string> Additional,Func<string,SourceText> Read){
        var Made=new SyntaxTree[Sources.Count];
        Parallel.For(0,Made.Length,Index=>Made[Index]=this.Trees.TryGetValue(Sources[Index],out var Old)?Old:this.ParseText(Sources[Index],Read(Sources[Index])));
        this.Trees=Made.ToDictionary(Tree=>Tree.FilePath,StringComparer.OrdinalIgnoreCase);
        this.Compilation=this.Compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(Made);
        var Texts=Additional.Select(Path=>this.Texts.TryGetValue(Path,out var Old)?Old:new MemoryText(Path,()=>Read(Path))).ToImmutableArray();
        this.Texts=Texts.ToDictionary(Text=>Text.Path,StringComparer.OrdinalIgnoreCase);
        this.Driver=this.Driver.ReplaceAdditionalTexts(ImmutableArray<AdditionalText>.CastUp(Texts));
    }
    /// <summary>C# のファイルの中身を替える。同じなら何もせず、偽を返す。</summary>
    public bool SetSource(string Path,SourceText Text){
        var Old=this.Trees[Path];
        if(Old.GetText().ContentEquals(Text)){return false;}
        var Next=this.ParseText(Path,Text);
        this.Trees[Path]=Next;
        this.Compilation=this.Compilation.ReplaceSyntaxTree(Old,Next);
        return true;
    }
    /// <summary>
    /// シーンや素材の一覧など、生成器が見るファイルの中身を替える。
    /// 絵や音は名前だけを使うので、生成器が中身を求めるまで <paramref name="Text"/> を呼ばない。
    /// </summary>
    public bool SetAdditional(string Path,Func<SourceText> Text){
        var Old=this.Texts[Path];
        // 一度も読まれていない中身は、結果に関わらない。
        if(!Old.WasRead){
            Old.Forget(Text);
            return false;
        }
        var Next=new MemoryText(Path,Text);
        if(Old.GetText().ContentEquals(Next.GetText())){return false;}
        this.Driver=this.Driver.ReplaceAdditionalText(Old,Next);
        this.Texts[Path]=Next;
        return true;
    }

    /// <summary>今の入力からアセンブリを作る。警告を探すだけの検査は行わない（<see cref="Analyze"/>）。</summary>
    /// <param name="Quick">動かす直前の版。メソッドの中身だけが変わったなら、最後に全体を書き出した版と、それとの違いを返す。</param>
    public GameCompileResult Compile(CancellationToken Token=default,bool Quick=false){
        var Clock=Stopwatch.StartNew();
        this.Complete=null;
        // 文法の誤りがあれば作れない。生成器を動かす前に返す。
        var Broken=Report(this.Compilation.SyntaxTrees.Where(Tree=>Tree.GetRoot(Token).ContainsDiagnostics).SelectMany(Tree=>Tree.GetDiagnostics(Token)));
        if(Broken.Any(Item=>Item.IsError)){return new([],[],Broken,Clock.Elapsed,TimeSpan.Zero);}
        this.Driver=this.Driver.RunGeneratorsAndUpdateCompilation(this.Compilation,out var Whole,out var FromGenerators,Token);
        this.Complete=(CSharpCompilation)Whole;
        var Generated=Clock.Elapsed;
        if(Quick&&!FromGenerators.Any(Item=>Item.Severity==DiagnosticSeverity.Error)){
            foreach(var From in new[]{this.Base,this.Adopted}.OfType<GameBase>().Distinct()){
                if(From.Difference(this.Complete,Tree=>this.Trees.ContainsKey(Tree.FilePath),Token) is var (Delta,Difference)){
                    if(Delta is null){return new([],[],Report(FromGenerators.Concat(Difference.Diagnostics)),Generated,Clock.Elapsed-Generated);}
                    return new(From.Assembly,From.Symbols,Report(FromGenerators.Concat(Difference.Diagnostics)),Generated,Clock.Elapsed-Generated){Delta=Delta};
                }
            }
        }
        using var Assembly=new MemoryStream();
        using var Symbols=new MemoryStream();
        var Done=Whole.Emit(Assembly,Symbols,manifestResources:this.Settings.Resources,options:this.Settings.Emit,cancellationToken:Token);
        var Found=Report(FromGenerators.Concat(Done.Diagnostics));
        // 生成器のエラーは Emit の成否に入らないので、合わせて判断する。
        if(!Done.Success||Found.Any(Item=>Item.IsError)){return new([],[],Found,Generated,Clock.Elapsed-Generated);}
        if(this.Base!=this.Adopted){this.Base?.Dispose();}
        this.Base=null;
        var (Bytes,Lines)=(Assembly.ToArray(),Symbols.ToArray());
        // 最適化した dll には、.NET が違いを当てさせない。
        if(this.Settings.Options.OptimizationLevel==OptimizationLevel.Debug){this.Base=new(this.Complete,Bytes,Lines);}
        return new(Bytes,Lines,Found,Generated,Clock.Elapsed-Generated);
    }

    /// <summary>
    /// 今の入力から前に作った dll を、最後に全体を書き出した版とする。全体を書き出さずに、次から違いだけを作れる。
    /// 後で全体を書き出しても残すので、元に戻す編集は、いつも違いだけで作れる。
    /// 同じ設定と、同じ名前の同じ入力から作った dll でなければならない。
    /// </summary>
    public ImmutableArray<GameDiagnostic> Adopt(byte[] Assembly,CancellationToken Token=default){
        this.Driver=this.Driver.RunGeneratorsAndUpdateCompilation(this.Compilation,out var Whole,out var FromGenerators,Token);
        this.Complete=(CSharpCompilation)Whole;
        this.Base?.Dispose();
        this.Adopted?.Dispose();
        this.Base=this.Adopted=new(this.Complete,Assembly,[]);
        return Report(FromGenerators);
    }

    /// <summary>違いの書き出しに使う表を、先に作る。</summary>
    public void Ready()=>this.Base?.Ready();
    /// <summary>全体を一度は書き出した。</summary>
    public bool CanDiffer=>this.Base!=null;

    /// <summary>
    /// 最後に作った版を、普通のビルドと同じ警告と解析器で調べる。時間がかかるので、動かし始めた後に裏で行う。
    /// 終わると、その版のための記憶を手放す。途中でやめたら、もう一度頼める。
    /// </summary>
    public async Task<ImmutableArray<GameDiagnostic>> Analyze(CancellationToken Token=default){
        if(Interlocked.Exchange(ref this.Complete,null) is not { } Quick){return [];}
        try{return await this.Analyze(Quick,Token).ConfigureAwait(false);}
        catch(OperationCanceledException){
            Interlocked.CompareExchange(ref this.Complete,Quick,null);
            throw;
        }
    }
    private async Task<ImmutableArray<GameDiagnostic>> Analyze(CSharpCompilation Quick,CancellationToken Token){
        // 構文木の中身は共有されるので、読み方だけを普通のビルドのものへ戻しても、記憶はほとんど増えない。
        var Full=Quick.RemoveAllSyntaxTrees().AddSyntaxTrees(Quick.SyntaxTrees.Select(Tree=>Tree.WithRootAndOptions(Tree.GetRoot(Token),this.Settings.Parse)));
        if(this.Settings.Analyzers.IsEmpty){return Report(Full.GetDiagnostics(Token));}
        var Options=new CompilationWithAnalyzersOptions(new AnalyzerOptions([..this.Texts.Values],this.Configuration),
            onAnalyzerException:null,concurrentAnalysis:true,logAnalyzerExecutionTime:false);
        var Found=await Full.WithAnalyzers(this.Settings.Analyzers,Options).GetAllDiagnosticsAsync(Token).ConfigureAwait(false);
        return Report(Found.Where(Item=>!Item.IsSuppressed));
    }
    /// <summary>生成器が作ったファイルの名前と中身。普通のビルドと同じかを確かめるために使う。</summary>
    public IEnumerable<KeyValuePair<string,string>> GeneratedSources()=>
        this.Driver.GetRunResult().Results.SelectMany(Result=>Result.GeneratedSources.IsDefault?[]:Result.GeneratedSources)
            .Select(Source=>KeyValuePair.Create(Source.HintName,Source.SourceText.ToString()));

    private static ImmutableArray<GameDiagnostic> Report(IEnumerable<Diagnostic> Found)=>
        [..Found.Where(Item=>Item.Severity>=DiagnosticSeverity.Warning).Select(GameDiagnostic.From).Distinct().OrderByDescending(Item=>Item.IsError)];

    private sealed class MemoryText(string Path,Func<SourceText> Text):AdditionalText {
        private volatile Lazy<SourceText> Content=new(Text);
        internal bool WasRead=>this.Content.IsValueCreated;
        internal void Forget(Func<SourceText> Text){if(!this.WasRead){this.Content=new(Text);}}
        public override string Path{get;}=Path;
        public override SourceText GetText(CancellationToken Token=default)=>this.Content.Value;
    }
    /// <summary>.editorconfig と、ビルドが生成器へ渡す値。</summary>
    private sealed class ConfigOptions(AnalyzerConfigSet Set):AnalyzerConfigOptionsProvider {
        public override AnalyzerConfigOptions GlobalOptions{get;}=new Values(Set.GlobalConfigOptions.AnalyzerOptions);
        public override AnalyzerConfigOptions GetOptions(SyntaxTree Tree)=>new Values(Set.GetOptionsForSourcePath(Tree.FilePath).AnalyzerOptions);
        public override AnalyzerConfigOptions GetOptions(AdditionalText Text)=>new Values(Set.GetOptionsForSourcePath(Text.Path).AnalyzerOptions);
        private sealed class Values(ImmutableDictionary<string,string> Items):AnalyzerConfigOptions {
            public override IEnumerable<string> Keys=>Items.Keys;
            public override bool TryGetValue(string Key,[System.Diagnostics.CodeAnalysis.NotNullWhen(true)]out string? Value)=>Items.TryGetValue(Key,out Value);
        }
    }
    /// <summary>.editorconfig が決める、診断の重さ。</summary>
    private sealed class SyntaxOptions(AnalyzerConfigSet Set):SyntaxTreeOptionsProvider {
        public override GeneratedKind IsGenerated(SyntaxTree Tree,CancellationToken Token){
            if(!Set.GetOptionsForSourcePath(Tree.FilePath).AnalyzerOptions.TryGetValue("generated_code",out var Value)){return GeneratedKind.Unknown;}
            return Value.Equals("true",StringComparison.OrdinalIgnoreCase)?GeneratedKind.MarkedGenerated:GeneratedKind.NotGenerated;
        }
        public override bool TryGetDiagnosticValue(SyntaxTree Tree,string Id,CancellationToken Token,out ReportDiagnostic Severity)=>
            Set.GetOptionsForSourcePath(Tree.FilePath).TreeOptions.TryGetValue(Id,out Severity);
        public override bool TryGetGlobalDiagnosticValue(string Id,CancellationToken Token,out ReportDiagnostic Severity)=>
            Set.GlobalConfigOptions.TreeOptions.TryGetValue(Id,out Severity);
    }
}
