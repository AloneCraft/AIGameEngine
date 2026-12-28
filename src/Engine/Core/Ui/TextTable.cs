using System.Text.Json;

namespace CSharpGameEngine.Ui;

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
            if(Document.RootElement.ValueKind!=JsonValueKind.Object){throw new FormatException("文の表は、言語の名前を並べた形で書く。");}
            foreach(var Language in Document.RootElement.EnumerateObject()){
                if(Language.Value.ValueKind!=JsonValueKind.Object){throw new FormatException($"言語 {Language.Name} の中は、名前と文の組で書く。");}
                var Texts=new Dictionary<string,string>(StringComparer.Ordinal);
                foreach(var Entry in Language.Value.EnumerateObject()){
                    if(Entry.Value.ValueKind!=JsonValueKind.String){throw new FormatException($"{Language.Name} の {Entry.Name} が文字でない。");}
                    Texts[Entry.Name]=Entry.Value.GetString()!;
                }
                if(Values.TryAdd(Language.Name,Texts)){Order.Add(Language.Name);}
            }
        }catch(JsonException Error){
            throw new FormatException("文の表が JSON として読めない。",Error);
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
