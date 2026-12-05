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
    internal readonly bool HasBrowserHost=HasBrowserHost;
    internal const string AndroidHostMetadataName="AIGameEngine.Runtime.Android.AndroidGameHost";
    internal static GenerationGate FromCompilation(Compilation Compilation,CancellationToken CancellationToken){
        var RuntimeMarker=Compilation.GetTypeByMetadataName(GameSystemAnalyzer.SystemInterfaceMetadataName);
        return new GenerationGate(
            RuntimeMarker is not null&&SymbolEqualityComparer.Default.Equals(RuntimeMarker.ContainingAssembly,Compilation.Assembly),
            Compilation.Options.OutputKind,
            Compilation.GetEntryPoint(CancellationToken)is not null,
            Compilation.GetTypeByMetadataName("AIGameEngine.Numerics.World.IWorldCellActivationSink")is not null,
            Compilation.GetTypeByMetadataName("AIGameEngine.Runtime.Windows.EngineHost")is not null
                &&Compilation.GetTypeByMetadataName("AIGameEngine.Runtime.Physics.PhysicsCacheStreamWriter")is not null
                &&Compilation.GetTypeByMetadataName("AIGameEngine.Runtime.Simulation.SimulationCacheIdentity")is not null,
            Compilation.GetTypeByMetadataName("AIGameEngine.Entities.ISpawnableScene")is not null,
            Compilation.GetTypeByMetadataName(AndroidHostMetadataName)is not null,
            Compilation.GetTypeByMetadataName("AIGameEngine.Runtime.Browser.BrowserGame")is{}Browser
                &&SymbolEqualityComparer.Default.Equals(Browser.ContainingAssembly,Compilation.Assembly));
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
        unchecked{
            var Hash=17;
            int 前の値=(Hash*31);
            int 選んだ値;
            if(this.HasRuntimeMarker){
                選んだ値=1;
            }else{
                選んだ値=0;
            }
            Hash=前の値+選んだ値;
            Hash=(Hash*31)+(int)this.OutputKind;
            int 前の値2=(Hash*31);
            int 選んだ値2;
            if(this.HasUserEntryPoint){
                選んだ値2=1;
            }else{
                選んだ値2=0;
            }
            Hash=前の値2+選んだ値2;
            int 前の値3=(Hash*31);
            int 選んだ値3;
            if(this.HasWorldCellActivationContract){
                選んだ値3=1;
            }else{
                選んだ値3=0;
            }
            Hash=前の値3+選んだ値3;
            int 前の値4=(Hash*31);
            int 選んだ値4;
            if(this.HasSceneBakeContract){
                選んだ値4=1;
            }else{
                選んだ値4=0;
            }
            Hash=前の値4+選んだ値4;
            int 前の値5=(Hash*31);
            int 選んだ値5;
            if(this.HasSceneSpawnContract){
                選んだ値5=1;
            }else{
                選んだ値5=0;
            }
            Hash=前の値5+選んだ値5;
            int 前の値6=(Hash*31);
            int 選んだ値6;
            if(this.HasAndroidHost){
                選んだ値6=1;
            }else{
                選んだ値6=0;
            }
            Hash=前の値6+選んだ値6;
            int 前の値7=(Hash*31);
            int 選んだ値7;
            if(this.HasBrowserHost){
                選んだ値7=1;
            }else{
                選んだ値7=0;
            }
            Hash=前の値7+選んだ値7;
            return Hash;
        }
    }
}
