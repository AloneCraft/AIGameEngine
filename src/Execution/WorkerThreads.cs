using System.Globalization;

namespace CSharpGameEngine.Execution;

/// <summary>
/// ゲームの計算に使うスレッドの数の設定。起動時に 1 度だけ読む。どの値でも計算の結果は変わらない。
/// ゲームのプロジェクトの <c>CgeWorkerThreads</c> に書き、試験のときは環境変数で上書きする。
/// </summary>
public static class WorkerThreads {
    /// <summary>プロジェクトの設定を上書きする環境変数。</summary>
    public const string Variable="CGE_WORKER_THREADS";
    /// <summary>プロジェクトの設定が入る、実行時の構成の名前（runtimeconfig.json）。</summary>
    public const string ConfigurationName="CSharpGameEngine.WorkerThreads";
    public const string Automatic="Auto";
    /// <summary>指定できる最大の数。</summary>
    public const int Maximum=1024;

    /// <summary>使うスレッドの数。ゲームのスレッドも 1 本に数える。</summary>
    public static int Count{get;}=Resolve(Environment.GetEnvironmentVariable(Variable),AppContext.GetData(ConfigurationName) as string,ProcessorCores.CountUsable);

    internal static int Resolve(string?Override,string?Configured,Func<int>PhysicalCores){
        var Value=string.IsNullOrWhiteSpace(Override)?Configured:Override;
        // ブラウザーではスレッドを作れない。
        if(OperatingSystem.IsBrowser()){ return 1; }
        if(string.IsNullOrWhiteSpace(Value)||Value.Trim().Equals(Automatic,StringComparison.OrdinalIgnoreCase)){ return Math.Clamp(PhysicalCores(),1,Maximum); }
        if(int.TryParse(Value,NumberStyles.None,CultureInfo.InvariantCulture,out var Count)&&Count is >=1 and <=Maximum){ return Count; }
        throw new InvalidOperationException($"The worker thread count '{Value}' is not valid. Use {Automatic} or a number from 1 to {Maximum} in CgeWorkerThreads or {Variable}.");
    }
}
