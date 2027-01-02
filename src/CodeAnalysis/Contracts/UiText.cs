namespace AIGameEngine.Contracts;

/// <summary>画面の表示言語。並びはメニューに出す順。</summary>
public enum UiLanguage{Japanese,English,Spanish,Chinese,Korean}

/// <summary>画面の文字を、選んでいる表示言語で返す。訳は使う場所に並べて書く。API の名前は訳さない。</summary>
public static class UiText{
    private static readonly string[] Codes=["ja","en","es","zh","ko"];
    private static readonly string[] NativeNames=["日本語","English","Español","简体中文","한국어"];

    public static UiLanguage Current{get;set;}

    /// <summary>ノードと値の名前を、訳さずに API の名前（英語）で出す。リファレンスと見比べるときに使う。</summary>
    public static bool ApiNames{get;set;}

    public static string T(string Japanese,string English,string Spanish,string Chinese,string Korean){
        switch(Current){
            case UiLanguage.English:return English;
            case UiLanguage.Spanish:return Spanish;
            case UiLanguage.Chinese:return Chinese;
            case UiLanguage.Korean:return Korean;
            default:return Japanese;
        }
    }

    /// <summary>設定に残す短い名前。</summary>
    public static string Code(UiLanguage Language)=>Codes[(int)Language];

    /// <summary>知らない名前と null は日本語にする。</summary>
    public static UiLanguage Parse(string? Code)=>(UiLanguage)Math.Max(0,Array.IndexOf(Codes,Code));

    /// <summary>その言語自身の言葉で書いた名前。</summary>
    public static string NativeName(UiLanguage Language)=>NativeNames[(int)Language];

    /// <summary>今の表示言語で書いた名前。</summary>
    public static string Name(UiLanguage Language){
        switch(Language){
            case UiLanguage.English:return T("英語","English","Inglés","英语","영어");
            case UiLanguage.Spanish:return T("スペイン語","Spanish","Español","西班牙语","스페인어");
            case UiLanguage.Chinese:return T("中国語","Chinese","Chino","中文","중국어");
            case UiLanguage.Korean:return T("韓国語","Korean","Coreano","韩语","한국어");
            default:return T("日本語","Japanese","Japonés","日语","일본어");
        }
    }
}
