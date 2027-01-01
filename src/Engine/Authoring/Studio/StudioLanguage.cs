namespace AIGameEngine.Authoring;

/// <summary>Studio の表示言語。</summary>
/// <param name="Code">C# のコメントの <c>xml:lang</c> と同じ名前。</param>
/// <param name="OwnName">その言語自身の呼び名。</param>
/// <param name="Names">各言語で書いた呼び名。<see cref="All"/> の順に並ぶ。</param>
public sealed record StudioLanguage(string Code,string OwnName,IReadOnlyList<string> Names){
    public static readonly IReadOnlyList<StudioLanguage> All=[
        new("ja","日本語",["日本語","Japanese","japonés","日语","일본어"]),
        new("en","English",["英語","English","inglés","英语","영어"]),
        new("es","Español",["スペイン語","Spanish","español","西班牙语","스페인어"]),
        new("zh","中文",["中国語","Chinese","chino","中文","중국어"]),
        new("ko","한국어",["韓国語","Korean","coreano","韩语","한국어"]),
    ];
    /// <summary>知らない名前と未設定は日本語。</summary>
    public static StudioLanguage Of(string? Code)=>All.FirstOrDefault(Item=>Item.Code==Code)??All[0];
    /// <summary>
    /// 画面の文は、<see cref="All"/> の順に <c>¦</c> で区切って、その場に並べて書く（<c>保存¦Save¦Guardar¦保存¦저장</c>）。この言語の分を返す。
    /// 区切りのない文と、数がそろわない文は、そのまま返す。
    /// </summary>
    public string Pick(string Text){
        var Parts=Text.Split('¦');
        if(Parts.Length!=All.Count){return Text;}
        var At=0;
        while(All[At].Code!=this.Code){At++;}
        return Parts[At];
    }
    /// <summary><paramref name="Display"/> の言語で書いた呼び名。</summary>
    public string NameIn(StudioLanguage Display){
        var At=0;
        while(All[At].Code!=Display.Code){At++;}
        return this.Names[At];
    }
}
