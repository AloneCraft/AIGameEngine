using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AIGameEngine.Core;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Ui;
/// <summary>JSON の項目 1 つ。<paramref name="Location"/> は名前の場所。</summary>
public sealed record UiJsonMember(string Name,SourceLocation Location,UiJsonNode Value){
    /// <summary>名前の引用符の、ファイルの先頭からのバイトの位置。</summary>
    public int Start{get;init;}
}
/// <summary>
/// 行と列を覚えている JSON の値。<c>JsonDocument</c> は場所を持たず、同じ鍵の 2 回目も黙って受け入れるので使わない。
/// </summary>
public sealed class UiJsonNode{
    internal UiJsonNode(JsonValueKind Kind,SourceLocation Location,string Text="",IReadOnlyList<UiJsonMember>?Members=null,IReadOnlyList<UiJsonNode>?Items=null){
        this.Kind=Kind;
        this.Location=Location;
        this.Text=Text;
        this.Members=Members??[];
        this.Items=Items??[];
    }
    public JsonValueKind Kind{get;}
    /// <summary>値の字の始まりと終わり（次の位置）。ファイルの先頭からのバイトの位置で、BOM も数える。</summary>
    public int Start{get;private set;}
    public int End{get;private set;}
    public SourceLocation Location{get;}
    /// <summary>字の中身。数なら、ファイルに書いてあるとおりの字。</summary>
    public string Text{get;}
    public IReadOnlyList<UiJsonMember>Members{get;}
    public IReadOnlyList<UiJsonNode>Items{get;}
    /// <summary>数の値。数でなければ <see cref="float.NaN"/>。</summary>
    public float Number{
        get{
            if(this.Kind!=JsonValueKind.Number){return float.NaN;}
            return float.Parse(this.Text,NumberStyles.Float,CultureInfo.InvariantCulture);
        }
    }
    public UiJsonNode?Find(string Name){
        foreach(var Member in this.Members){
            if(Member.Name==Name){return Member.Value;}
        }
        return null;
    }
    /// <summary>空白の無い JSON。</summary>
    public string ToJson()=>this.Kind switch{
        JsonValueKind.Object=>"{"+string.Join(",",this.Members.Select(static Member=>Quoted(Member.Name)+":"+Member.Value.ToJson()))+"}",
        JsonValueKind.Array=>"["+string.Join(",",this.Items.Select(static Item=>Item.ToJson()))+"]",
        JsonValueKind.String=>Quoted(this.Text),
        JsonValueKind.Number=>this.Text,
        JsonValueKind.True=>"true",
        JsonValueKind.False=>"false",
        _=>"null",
    };
    /// <remarks><c>JsonSerializer</c> は使わない。ブラウザー版の、使わない部分を削る処理が誤りにするため。</remarks>
    private static string Quoted(string Text)=>"\""+JsonEncodedText.Encode(Text,JavaScriptEncoder.UnsafeRelaxedJsonEscaping)+"\"";
    public override string ToString()=>this.ToJson();
    /// <summary>読めなければ <see langword="null"/> を返し、理由を <paramref name="Problems"/> に残す。</summary>
    public static UiJsonNode?Parse(ReadOnlyMemory<byte>Utf8,string File,UiProblems Problems){
        var Skipped=0;
        if(Utf8.Span.StartsWith(Encoding.UTF8.Preamble)){Skipped=Encoding.UTF8.Preamble.Length;Utf8=Utf8[Skipped..];}
        var Lines=new UiJsonLines(Utf8,File);
        if(Lines.FirstBrokenByte() is {}Broken){
            Problems.Error(UiProblemKind.BrokenJson,Lines.At(Broken),T("UTF-8 として読めない字がある。","There are characters that cannot be read as UTF-8.","Hay caracteres que no se leen como UTF-8.","有无法按 UTF-8 读取的字符。","UTF-8로 읽을 수 없는 글자가 있다."),T("文字コードを UTF-8 にして保存し直す。","Save again with UTF-8 encoding.","Vuelva a guardar con codificación UTF-8.","请改用 UTF-8 编码重新保存。","문자 코드를 UTF-8로 해서 다시 저장한다."));
            return null;
        }
        var Reader=new Utf8JsonReader(Utf8.Span);
        try{
            Reader.Read();
            var Result=Read(ref Reader,Lines,Problems,Skipped);
            Reader.Read();
            return Result;
        }catch(JsonException Error){
            var At=Lines.At((int)(Error.LineNumber??0L),(int)(Error.BytePositionInLine??0L));
            Problems.Error(UiProblemKind.BrokenJson,At,T("JSON として読めない。","Cannot be read as JSON.","No se puede leer como JSON.","无法作为 JSON 读取。","JSON으로 읽을 수 없다."),T("この場所か直前の、コンマ、引用符、閉じかっこを確かめる。注釈と、最後の要素の後のコンマは書けない。","Check commas, quotes and closing brackets here or just before. Comments and a comma after the last element are not allowed.","Revise comas, comillas y cierres aquí o justo antes. No se admiten comentarios ni coma tras el último elemento.","请检查此处或之前的逗号、引号和右括号。不能写注释，也不能在最后一个元素后加逗号。","이 위치나 직전의 쉼표, 따옴표, 닫는 괄호를 확인한다. 주석과 마지막 요소 뒤의 쉼표는 쓸 수 없다."));
        }catch(InvalidOperationException){
            // 組になっていない \uD800 などは、字へ直す時に見つかる。
            Problems.Error(UiProblemKind.BrokenJson,Lines.At((int)Reader.TokenStartIndex),T("字に直せない \\u の指定がある。","There is a \\u escape that cannot become a character.","Hay un \\u que no se puede convertir en carácter.","有无法转换为字符的 \\u 指定。","글자로 바꿀 수 없는 \\u 지정이 있다."),T("字をそのまま書く。","Write the character directly.","Escriba el carácter directamente.","请直接写该字符。","글자를 그대로 쓴다."));
        }
        return null;
    }
    private static UiJsonNode Read(ref Utf8JsonReader Reader,UiJsonLines Lines,UiProblems Problems,int Skipped){
        var Start=Skipped+(int)Reader.TokenStartIndex;
        var Result=ReadValue(ref Reader,Lines,Problems,Skipped);
        Result.Start=Start;
        Result.End=Skipped+(int)Reader.BytesConsumed;
        return Result;
    }
    private static UiJsonNode ReadValue(ref Utf8JsonReader Reader,UiJsonLines Lines,UiProblems Problems,int Skipped){
        var At=Lines.At((int)Reader.TokenStartIndex);
        switch(Reader.TokenType){
            case JsonTokenType.StartObject:{
                var Members=new List<UiJsonMember>();
                var Seen=new Dictionary<string,SourceLocation>(StringComparer.Ordinal);
                while(Reader.Read()&&Reader.TokenType!=JsonTokenType.EndObject){
                    var Name=Reader.GetString()!;
                    var NameStart=(int)Reader.TokenStartIndex;
                    var NameAt=Lines.At(NameStart);
                    Reader.Read();
                    var Value=Read(ref Reader,Lines,Problems,Skipped);
                    if(Seen.TryGetValue(Name,out var First)){
                        Problems.Error(UiProblemKind.DuplicateKey,NameAt,T($"同じ鍵 \"{Name}\" が 2 回ある。",$"The same key \"{Name}\" appears twice.",$"La misma clave \"{Name}\" aparece dos veces.",$"同一个键 \"{Name}\" 出现了 2 次。",$"같은 키 \"{Name}\"이(가) 2번 있다."),T($"{First.Line} 行目の物と 1 つにまとめる。",$"Merge it with the one on line {First.Line}.",$"Únalo con el de la línea {First.Line}.",$"请与第 {First.Line} 行合并。",$"{First.Line}번째 줄의 것과 하나로 합친다."));
                    }else{
                        Seen.Add(Name,NameAt);
                        Members.Add(new(Name,NameAt,Value){Start=Skipped+NameStart});
                    }
                }
                return new(JsonValueKind.Object,At,Members:Members);
            }
            case JsonTokenType.StartArray:{
                var Items=new List<UiJsonNode>();
                while(Reader.Read()&&Reader.TokenType!=JsonTokenType.EndArray){Items.Add(Read(ref Reader,Lines,Problems,Skipped));}
                return new(JsonValueKind.Array,At,Items:Items);
            }
            case JsonTokenType.String:return new(JsonValueKind.String,At,Reader.GetString()!);
            case JsonTokenType.Number:return new(JsonValueKind.Number,At,Encoding.UTF8.GetString(Reader.ValueSpan));
            case JsonTokenType.True:return new(JsonValueKind.True,At);
            case JsonTokenType.False:return new(JsonValueKind.False,At);
            default:return new(JsonValueKind.Null,At);
        }
    }
}
/// <summary>バイトの位置から、行と列（どちらも 1 から）を求める。</summary>
internal sealed class UiJsonLines{
    private readonly ReadOnlyMemory<byte>Utf8;
    private readonly string File;
    private readonly List<int>Starts=[0];
    internal UiJsonLines(ReadOnlyMemory<byte>Utf8,string File){
        this.Utf8=Utf8;
        this.File=File;
        var Bytes=Utf8.Span;
        for(var Index=0;Index<Bytes.Length;Index++){
            if(Bytes[Index]==(byte)'\n'){this.Starts.Add(Index+1);}
        }
    }
    internal SourceLocation At(int Offset){
        var Line=this.Starts.BinarySearch(Offset);
        if(Line<0){Line=~Line-1;}
        return this.At(Line,Offset-this.Starts[Line]);
    }
    internal SourceLocation At(int Line,int BytesInLine){
        Line=Math.Min(Line,this.Starts.Count-1);
        var Start=this.Starts[Line];
        var Length=Math.Min(BytesInLine,this.Utf8.Length-Start);
        return new(this.File,Line+1,Encoding.UTF8.GetCharCount(this.Utf8.Span.Slice(Start,Length))+1);
    }
    internal int?FirstBrokenByte(){
        var Bytes=this.Utf8.Span;
        if(System.Text.Unicode.Utf8.IsValid(Bytes)){return null;}
        var Offset=0;
        while(Rune.DecodeFromUtf8(Bytes[Offset..],out _,out var Consumed)==System.Buffers.OperationStatus.Done){Offset+=Consumed;}
        return Offset;
    }
}
