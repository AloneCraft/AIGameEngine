using Microsoft.CodeAnalysis;

namespace AIGameEngine.CodeAnalysis;

/// <summary>
/// <c>Compilation</c>から、生成の可否判定に必要な事実<b>だけ</b>を抜き出した比較可能な値(ADR-0040)。
///
/// <para>
/// 従来は最終出力段が<c>Combine(Context.CompilationProvider)</c>していたため、<c>Compilation</c>
/// インスタンスがキャッシュキーに含まれ、<b>キーストロークのたびに重い生成段が丸ごと再実行</b>されていた。
/// 実際に必要なのはここにある3つの事実だけなので、小さな値へ縮約してインクリメンタル性を取り戻す。
/// </para>
///
/// <para>
/// netstandard2.0では<c>record</c>が使えないため(<c>IsExternalInit</c>が無い)、
/// <see cref="IEquatable{T}"/>を手書きする。
/// </para>
/// </summary>
internal readonly struct GenerationGate(
    bool HasRuntimeMarker,OutputKind OutputKind,bool HasUserEntryPoint,
    bool HasWorldCellActivationContract=false,bool HasSceneBakeContract=false,bool HasSceneSpawnContract=false,
    bool HasAndroidHost=false,bool HasBrowserHost=false):IEquatable<GenerationGate>{
    /// <summary>
    /// <c>AIGameEngine.Entities.ISystem</c>がコンパイル内に実在するか。ADR-0014により1つの
    /// アナライザーパッケージへ複数のGeneratorが同居するため、このECSを使う意図が無いプロジェクトでも
    /// 参照だけで本Generatorが走る。無条件に出力すると空の<c>World</c>等が紛れ込んで実際にビルドを壊す
    /// (ADR-0032実装時に確認済みの回帰)。
    /// </summary>
    internal readonly bool HasRuntimeMarker=HasRuntimeMarker;

    internal readonly OutputKind OutputKind=OutputKind;

    /// <summary>ユーザーが<c>Program.cs</c>を持っているか。持っていればエントリポイントを生成しない(CS0017の回避)。</summary>
    internal readonly bool HasUserEntryPoint=HasUserEntryPoint;
    internal readonly bool HasWorldCellActivationContract=HasWorldCellActivationContract;
    internal readonly bool HasSceneBakeContract=HasSceneBakeContract;
    /// <summary><c>AIGameEngine.Entities.ISpawnableScene</c>がコンパイル内に実在するか。あるときだけ、根に Transform を持つ Scene へ位置つきの生成(M0105)を出す。</summary>
    internal readonly bool HasSceneSpawnContract=HasSceneSpawnContract;
    /// <summary>
    /// <c>AIGameEngine.Runtime.Android.AndroidGameHost</c>がコンパイル内に実在するか(ADR-0101)。Android の SDK はアプリを
    /// ライブラリとしてコンパイルする(OutputType を Exe から Library に変える)ので、出力の種類では実行可能かを判断できない。
    /// </summary>
    internal readonly bool HasAndroidHost=HasAndroidHost;
    /// <summary>ブラウザー用の翻訳か（<see cref="TargetsBrowser"/>）。</summary>
    internal readonly bool HasBrowserHost=HasBrowserHost;
    private const string BrowserHostMetadataName="AIGameEngine.Runtime.Browser.BrowserGame";
    internal const string AndroidHostMetadataName="AIGameEngine.Runtime.Android.AndroidGameHost";
    private const string BrowserSymbol="CGE_PLATFORM_BROWSER";
    /// <summary>ブラウザー用の翻訳か。ブラウザーの入口の型はどの環境の <c>Engine.dll</c> にもあるので、ビルドの設定（<c>AIGameEngine.Game.props</c>）が付ける記号で見分ける。</summary>
    internal static bool TargetsBrowser(Compilation Compilation)=>
        Compilation.GetTypeByMetadataName(BrowserHostMetadataName) is not null
        &&Compilation.SyntaxTrees.FirstOrDefault()?.Options.PreprocessorSymbolNames.Contains(BrowserSymbol)==true;
    internal static GenerationGate FromCompilation(Compilation Compilation,Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions?GlobalOptions,CancellationToken CancellationToken){
        var RuntimeMarker=Compilation.GetTypeByMetadataName(GameSystemAnalyzer.SystemInterfaceMetadataName);
        var SystemAssemblyAttribute=Compilation.GetTypeByMetadataName(ExternalSystemCollector.SystemAssemblyAttributeMetadataName);
        var IsMarkedLibrary=SystemAssemblyAttribute is not null&&Compilation.Assembly.GetAttributes().Any(Attribute=>
            SymbolEqualityComparer.Default.Equals(Attribute.AttributeClass,SystemAssemblyAttribute));
        var IsEntitiesLibrary=RuntimeMarker is not null
            &&SymbolEqualityComparer.Default.Equals(RuntimeMarker.ContainingAssembly,Compilation.Assembly)
            &&string.Equals(Compilation.AssemblyName,"Entities",StringComparison.Ordinal);
        string?GenerateOption=null;
        GlobalOptions?.TryGetValue("build_property.CgeGenerateEcs",out GenerateOption);
        string?EngineAssemblyOption=null;
        GlobalOptions?.TryGetValue("build_property.CgeEngineAssembly",out EngineAssemblyOption);
        string?GameProjectOption=null;
        GlobalOptions?.TryGetValue("build_property.CgeGameProject",out GameProjectOption);
        var ExplicitlyDisabled=string.Equals(GenerateOption,"false",StringComparison.OrdinalIgnoreCase);
        var ExplicitlyEnabled=string.Equals(GenerateOption,"true",StringComparison.OrdinalIgnoreCase);
        var IsNonGameEngineAssembly=string.Equals(EngineAssemblyOption,"true",StringComparison.OrdinalIgnoreCase)
            &&!string.Equals(GameProjectOption,"true",StringComparison.OrdinalIgnoreCase)
            &&!ExplicitlyEnabled;
        var HasRuntimeMarker=RuntimeMarker is not null&&!IsMarkedLibrary&&!IsEntitiesLibrary&&!ExplicitlyDisabled&&!IsNonGameEngineAssembly;
        return new GenerationGate(
            HasRuntimeMarker,
            Compilation.Options.OutputKind,
            Compilation.GetEntryPoint(CancellationToken) is not null,
            Compilation.GetTypeByMetadataName("AIGameEngine.World.IWorldCellActivationSink") is not null,
            Compilation.GetTypeByMetadataName("AIGameEngine.Runtime.Windows.EngineHost") is not null
                &&Compilation.GetTypeByMetadataName("AIGameEngine.Runtime.Physics.PhysicsCacheStreamWriter") is not null
                &&Compilation.GetTypeByMetadataName("AIGameEngine.Runtime.Simulation.SimulationCacheIdentity") is not null,
            Compilation.GetTypeByMetadataName("AIGameEngine.Entities.ISpawnableScene") is not null,
            Compilation.GetTypeByMetadataName(AndroidHostMetadataName) is not null,
            TargetsBrowser(Compilation));
    }

    public bool Equals(GenerationGate Other){
        return this.HasRuntimeMarker==Other.HasRuntimeMarker
            &&this.OutputKind==Other.OutputKind
            &&this.HasUserEntryPoint==Other.HasUserEntryPoint
            &&this.HasWorldCellActivationContract==Other.HasWorldCellActivationContract
            &&this.HasSceneBakeContract==Other.HasSceneBakeContract
            &&this.HasSceneSpawnContract==Other.HasSceneSpawnContract
            &&this.HasAndroidHost==Other.HasAndroidHost
            &&this.HasBrowserHost==Other.HasBrowserHost;
    }

    public override bool Equals(object?Obj)=>Obj is GenerationGate Other&&this.Equals(Other);

    public override int GetHashCode(){
        unchecked {
            var Hash=17;
            Hash=(Hash*31)+(this.HasRuntimeMarker?1:0);
            Hash=(Hash*31)+(int)this.OutputKind;
            Hash=(Hash*31)+(this.HasUserEntryPoint?1:0);
            Hash=(Hash*31)+(this.HasWorldCellActivationContract?1:0);
            Hash=(Hash*31)+(this.HasSceneBakeContract?1:0);
            Hash=(Hash*31)+(this.HasSceneSpawnContract?1:0);
            Hash=(Hash*31)+(this.HasAndroidHost?1:0);
            Hash=(Hash*31)+(this.HasBrowserHost?1:0);
            return Hash;
        }
    }
}
