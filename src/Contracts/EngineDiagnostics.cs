using System;

namespace AIGameEngine.Contracts;

/// <summary>
/// エンジンおよびプラグイン共通の診断出力シンク。
/// 既定では標準エラー出力へ書き出すが、ホストやテストから購読先を差し替えられる。
/// </summary>
public static class EngineDiagnostics {
    private static Action<string,string>?Sink;

    public static void SetSink(Action<string,string>?Handler)=>Sink=Handler;

    public static void Report(string Category,string Message){
        var Handler=Sink;
        if(Handler is not null){
            Handler(Category,Message);
            return;
        }
        Console.Error.WriteLine(Category+" "+Message);
    }
}
