using System.Text;
using System.Text.Json;

namespace AIGameEngine.Studio;

internal enum JsonTokenKind{String,Number,Literal,Punctuation,Comment}
internal readonly record struct JsonToken(int Start,int Length,JsonTokenKind Kind){
    internal int End=>this.Start+this.Length;
}
/// <summary>構文の誤り。<see cref="Line"/> と <see cref="Column"/> は 1 から数える。</summary>
internal sealed record JsonProblem(int Offset,int Line,int Column,string Message);

/// <summary>コード欄の JSON を、書きかけでも読めるように区切る。</summary>
internal static class JsonText{
    internal static List<JsonToken>Tokens(string Text){
        var Result=new List<JsonToken>();
        for(var Index=0;Index<Text.Length;){
            var Value=Text[Index];
            var End=Index+1;
            if(char.IsWhiteSpace(Value)){Index=End;continue;}
            JsonTokenKind Kind;
            if(Value=='"'){
                Kind=JsonTokenKind.String;
                // 閉じていない文字列は、行の終わりまで。
                while(End<Text.Length&&Text[End]is not('"'or'\n'or'\r')){
                    if(Text[End]=='\\'&&End+1<Text.Length){End++;}
                    End++;
                }
                if(End<Text.Length&&Text[End]=='"'){End++;}
            }else if(Value=='/'&&End<Text.Length&&Text[End]=='/'){
                Kind=JsonTokenKind.Comment;
                while(End<Text.Length&&Text[End]is not('\n'or'\r')){End++;}
            }else if(Value=='/'&&End<Text.Length&&Text[End]=='*'){
                Kind=JsonTokenKind.Comment;
                var Close=Text.IndexOf("*/",Index+2,StringComparison.Ordinal);
                End=Close<0?Text.Length:Close+2;
            }else if("{}[]:,".Contains(Value)){
                Kind=JsonTokenKind.Punctuation;
            }else{
                Kind=char.IsDigit(Value)||Value=='-'?JsonTokenKind.Number:JsonTokenKind.Literal;
                while(End<Text.Length&&!char.IsWhiteSpace(Text[End])&&!"{}[]:,\"/".Contains(Text[End])){End++;}
            }
            Result.Add(new(Index,End-Index,Kind));
            Index=End;
        }
        return Result;
    }

    internal static bool IsClosed(string Text,JsonToken Token){
        if(Token.Length<2||Text[Token.End-1]!='"'){return false;}
        var Slashes=0;
        for(var Index=Token.End-2;Index>Token.Start&&Text[Index]=='\\';Index--){Slashes++;}
        return Slashes%2==0;
    }

    /// <summary>文字列の中身。打ち消しを読めないときは、書いてあるとおりに返す。</summary>
    internal static string Unquote(string Text,JsonToken Token){
        var Closed=IsClosed(Text,Token);
        var Raw=Text[(Token.Start+1)..(Closed?Token.End-1:Token.End)];
        if(!Closed||!Raw.Contains('\\')){return Raw;}
        try{return JsonSerializer.Deserialize<string>(Text[Token.Start..Token.End])??Raw;}
        catch(JsonException){return Raw;}
    }

    /// <summary>最初の構文の誤り。なければ null。注釈は許す。</summary>
    internal static JsonProblem?Check(string Text){
        var Bytes=Encoding.UTF8.GetBytes(Text);
        var Reader=new Utf8JsonReader(Bytes,new JsonReaderOptions{CommentHandling=JsonCommentHandling.Skip,MaxDepth=512});
        try{
            while(Reader.Read()){}
            return null;
        }catch(JsonException Error){
            var Line=(int)(Error.LineNumber??0);
            var Start=0;
            for(var Seen=0;Seen<Line;Seen++){
                var Next=Text.IndexOf('\n',Start);
                if(Next<0){break;}
                Start=Next+1;
            }
            var Column=0;
            var Used=0L;
            while(Start+Column<Text.Length&&Used<(Error.BytePositionInLine??0)){
                var Wide=char.IsSurrogatePair(Text,Start+Column)?2:1;
                Used+=Encoding.UTF8.GetByteCount(Text.AsSpan(Start+Column,Wide));
                Column+=Wide;
            }
            var Message=Error.Message;
            var Cut=Message.IndexOf(" LineNumber:",StringComparison.Ordinal);
            if(Cut>0){Message=Message[..Cut];}
            return new(Start+Column,Line+1,Column+1,Message);
        }
    }
}
