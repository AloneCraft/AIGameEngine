namespace AIGameEngine.Entities;

/// <summary>
/// 自動実行で、起動時に読み込まないシーンを選ぶ指定。生成された起動処理が、シーンを読み込む前に呼ぶ。
/// <c>CGE_AUTOMATION_LEVEL</c> は読み込むシーン、<c>CGE_AUTOMATION_LEVEL_AT</c> は読み込む場所にする起動時のシーン（どちらも名前空間つきの名前）。
/// <c>CGE_AUTOMATION_LEVEL_REPLACE</c> が 1 なら、場所にしたシーンは読み込まない。
/// </summary>
public static class AutomationLevel{
    public static bool Replaces=>Environment.GetEnvironmentVariable("CGE_AUTOMATION_LEVEL_REPLACE")=="1";
    /// <summary>起動時のシーン <paramref name="Scene"/> の場所で読み込むシーンの名前。無ければ null。指定が足りないか、名前が無ければ、例外で止める。</summary>
    /// <param name="Scene">今読み込もうとしている起動時のシーン。</param>
    /// <param name="Startup">起動時に読み込むシーンの全部。</param>
    /// <param name="Levels">起動時に読み込まないシーンの全部。</param>
    public static string?Choose(string Scene,ReadOnlySpan<string>Startup,ReadOnlySpan<string>Levels)=>
        Choose(Scene,Startup,Levels,Environment.GetEnvironmentVariable("CGE_AUTOMATION_LEVEL"),Environment.GetEnvironmentVariable("CGE_AUTOMATION_LEVEL_AT"));
    internal static string?Choose(string Scene,ReadOnlySpan<string>Startup,ReadOnlySpan<string>Levels,string?Level,string?At){
        if(string.IsNullOrEmpty(Level)&&string.IsNullOrEmpty(At)){return null;}
        if(string.IsNullOrEmpty(Level)){throw new InvalidOperationException($"CGE_AUTOMATION_LEVEL_AT だけが指定されています。読み込むシーンを CGE_AUTOMATION_LEVEL に書いてください。選べるシーン: {List(Levels)}");}
        if(!Levels.Contains(Level)){throw new InvalidOperationException($"CGE_AUTOMATION_LEVEL の「{Level}」は、選べるシーンにありません。選べるシーン: {List(Levels)}");}
        if(string.IsNullOrEmpty(At)){throw new InvalidOperationException($"CGE_AUTOMATION_LEVEL を使うときは、読み込む場所を CGE_AUTOMATION_LEVEL_AT に書いてください。起動時に読み込むシーン: {List(Startup)}");}
        if(!Startup.Contains(At)){throw new InvalidOperationException($"CGE_AUTOMATION_LEVEL_AT の「{At}」は、起動時に読み込むシーンにありません。起動時に読み込むシーン: {List(Startup)}");}
        if(At==Scene){return Level;}
        return null;
    }
    private static string List(ReadOnlySpan<string>Names){
        if(Names.IsEmpty){return "なし";}
        return string.Join("、",Names.ToArray());
    }
}
