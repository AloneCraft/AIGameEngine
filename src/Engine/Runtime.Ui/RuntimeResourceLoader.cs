using System.Reflection;

namespace AIGameEngine.Runtime.Windows;

/// <summary>dll に埋め込んだ素材を読む。</summary>
public static class RuntimeResourceLoader{
    /// <summary>
    /// 素材を埋め込んだ、ゲームの dll。ブラウザーと Android では、ゲームの生成コードが読み込まれたときに入る。
    /// どちらも入口の dll（<see cref="Assembly.GetEntryAssembly"/>）が無いので、これが無いとゲームの素材が見つからない。
    /// </summary>
    public static Assembly?Game{get;set;}
    /// <summary>ゲームの dll、入口の dll、エンジンの dll の順に探す。無ければ null。</summary>
    public static Stream?OpenEmbedded(string LogicalName){
        if(Game?.GetManifestResourceStream(LogicalName) is {} Found){return Found;}
        if(Assembly.GetEntryAssembly()?.GetManifestResourceStream(LogicalName) is {} Entry){return Entry;}
        return typeof(RuntimeResourceLoader).Assembly.GetManifestResourceStream(LogicalName);
    }
}
