using static AIGameEngine.Contracts.UiText;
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
        if(string.IsNullOrEmpty(Level)){throw new InvalidOperationException(T($"CGE_AUTOMATION_LEVEL_AT だけが指定されています。読み込むシーンを CGE_AUTOMATION_LEVEL に書いてください。選べるシーン: {List(Levels)}",$"Only CGE_AUTOMATION_LEVEL_AT is specified. Write the scene to load in CGE_AUTOMATION_LEVEL. Available scenes: {List(Levels)}",$"Solo se indicó CGE_AUTOMATION_LEVEL_AT. Escriba en CGE_AUTOMATION_LEVEL la escena que se cargará. Escenas disponibles: {List(Levels)}",$"只指定了 CGE_AUTOMATION_LEVEL_AT。请在 CGE_AUTOMATION_LEVEL 中写入要读取的场景。可选场景: {List(Levels)}",$"CGE_AUTOMATION_LEVEL_AT만 지정되었습니다. 읽어 올 씬을 CGE_AUTOMATION_LEVEL에 쓰세요. 선택할 수 있는 씬: {List(Levels)}"));}
        if(!Levels.Contains(Level)){throw new InvalidOperationException(T($"CGE_AUTOMATION_LEVEL の「{Level}」は、選べるシーンにありません。選べるシーン: {List(Levels)}",$"\"{Level}\" in CGE_AUTOMATION_LEVEL is not one of the available scenes. Available scenes: {List(Levels)}",$"«{Level}» de CGE_AUTOMATION_LEVEL no está entre las escenas disponibles. Escenas disponibles: {List(Levels)}",$"CGE_AUTOMATION_LEVEL 的“{Level}”不在可选场景中。可选场景: {List(Levels)}",$"CGE_AUTOMATION_LEVEL의 \"{Level}\"은(는) 선택할 수 있는 씬에 없습니다. 선택할 수 있는 씬: {List(Levels)}"));}
        if(string.IsNullOrEmpty(At)){throw new InvalidOperationException(T($"CGE_AUTOMATION_LEVEL を使うときは、読み込む場所を CGE_AUTOMATION_LEVEL_AT に書いてください。起動時に読み込むシーン: {List(Startup)}",$"When using CGE_AUTOMATION_LEVEL, write where to load it in CGE_AUTOMATION_LEVEL_AT. Scenes loaded at startup: {List(Startup)}",$"Al usar CGE_AUTOMATION_LEVEL, escriba en CGE_AUTOMATION_LEVEL_AT dónde cargarla. Escenas que se cargan al inicio: {List(Startup)}",$"使用 CGE_AUTOMATION_LEVEL 时，请在 CGE_AUTOMATION_LEVEL_AT 中写入读取位置。启动时读取的场景: {List(Startup)}",$"CGE_AUTOMATION_LEVEL을 사용할 때는 읽어 올 위치를 CGE_AUTOMATION_LEVEL_AT에 쓰세요. 시작할 때 읽는 씬: {List(Startup)}"));}
        if(!Startup.Contains(At)){throw new InvalidOperationException(T($"CGE_AUTOMATION_LEVEL_AT の「{At}」は、起動時に読み込むシーンにありません。起動時に読み込むシーン: {List(Startup)}",$"\"{At}\" in CGE_AUTOMATION_LEVEL_AT is not one of the scenes loaded at startup. Scenes loaded at startup: {List(Startup)}",$"«{At}» de CGE_AUTOMATION_LEVEL_AT no está entre las escenas que se cargan al inicio. Escenas que se cargan al inicio: {List(Startup)}",$"CGE_AUTOMATION_LEVEL_AT 的“{At}”不在启动时读取的场景中。启动时读取的场景: {List(Startup)}",$"CGE_AUTOMATION_LEVEL_AT의 \"{At}\"은(는) 시작할 때 읽는 씬에 없습니다. 시작할 때 읽는 씬: {List(Startup)}"));}
        if(At==Scene){return Level;}
        return null;
    }
    private static string List(ReadOnlySpan<string>Names){
        if(Names.IsEmpty){return T("なし","none","ninguna","无","없음");}
        return string.Join("、",Names.ToArray());
    }
}
