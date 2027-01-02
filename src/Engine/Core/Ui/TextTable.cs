using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Ui;

/// <summary>
/// 言語ごとの文の表。JSON で <c>{"ja":{"start":"始める"},"en":{"start":"Start"}}</c> と書く。
/// </summary>
public sealed class TextTable{
    private readonly Dictionary<string,Dictionary<string,string>>Values;
    private readonly string[]Order;
    private TextTable(string[]Order,Dictionary<string,Dictionary<string,string>>Values){
        this.Order=Order;
        this.Values=Values;
    }
    /// <summary>表にある言語。書いた順で、1 つ目が文の無い時の代わりになる。</summary>
    public IReadOnlyList<string>Languages=>this.Order;
    /// <exception cref="FormatException">JSON でないか、形が違う。</exception>
    public static TextTable Parse(ReadOnlySpan<byte>Data){
        if(Data.StartsWith((ReadOnlySpan<byte>)[0xEF,0xBB,0xBF])){Data=Data[3..];}
        var Order=new List<string>();
        var Values=new Dictionary<string,Dictionary<string,string>>(StringComparer.OrdinalIgnoreCase);
        try{
            using var Document=JsonDocument.Parse(Data.ToArray());
            if(Document.RootElement.ValueKind!=JsonValueKind.Object){throw new FormatException(T("文の表は、言語の名前を並べた形で書く。","Write the text table as a list of language names.","Escriba la tabla de textos como lista de nombres de idioma.","文本表须按语言名称排列的格式书写。","문장 표는 언어 이름을 나열한 형태로 씁니다."));}
            foreach(var Language in Document.RootElement.EnumerateObject()){
                if(Language.Value.ValueKind!=JsonValueKind.Object){throw new FormatException(T($"言語 {Language.Name} の中は、名前と文の組で書く。",$"Write pairs of name and text inside language {Language.Name}.",$"Dentro del idioma {Language.Name} escriba pares de nombre y texto.",$"语言 {Language.Name} 中须写成名称与文本的组合。",$"언어 {Language.Name} 안에는 이름과 문장의 쌍으로 씁니다."));}
                var Texts=new Dictionary<string,string>(StringComparer.Ordinal);
                foreach(var Entry in Language.Value.EnumerateObject()){
                    if(Entry.Value.ValueKind!=JsonValueKind.String){throw new FormatException(T($"{Language.Name} の {Entry.Name} が文字でない。",$"{Entry.Name} in {Language.Name} is not a string.",$"{Entry.Name} de {Language.Name} no es texto.",$"{Language.Name} 的 {Entry.Name} 不是文字。",$"{Language.Name}의 {Entry.Name}이(가) 문자가 아닙니다."));}
                    Texts[Entry.Name]=Entry.Value.GetString()!;
                }
                if(Values.TryAdd(Language.Name,Texts)){Order.Add(Language.Name);}
            }
        }catch(JsonException Error){
            throw new FormatException(T("文の表が JSON として読めない。","The text table cannot be read as JSON.","La tabla de textos no se puede leer como JSON.","无法将文本表作为 JSON 读取。","문장 표를 JSON으로 읽을 수 없습니다."),Error);
        }
        return new([..Order],Values);
    }
    /// <summary>
    /// 文を引く。<paramref name="Language"/> に無ければ地域を除いた言語（<c>en-GB</c> なら <c>en</c>）、次に先頭の言語を使う。
    /// どこにも無ければ、名前をそのまま返す。
    /// </summary>
    public string Get(string Language,string Key){
        if(this.TryGet(Language,Key,out var Text)){return Text;}
        var Dash=Language?.IndexOf('-')??-1;
        if(Dash>0&&this.TryGet(Language![..Dash],Key,out Text)){return Text;}
        if(this.Order.Length>0&&this.TryGet(this.Order[0],Key,out Text)){return Text;}
        return Key;
    }
    private bool TryGet(string?Language,string Key,out string Text){
        Text="";
        if(Language is null||!this.Values.TryGetValue(Language,out var Texts)||!Texts.TryGetValue(Key,out var Found)){return false;}
        Text=Found;
        return true;
    }
}
