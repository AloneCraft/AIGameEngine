using System.Text.Json;

namespace AIGameEngine.Studio;

internal sealed record JsonCandidate(string Label,string Insert,string?Detail);
/// <summary>候補と、置き換える範囲。</summary>
internal sealed record JsonCandidates(int Start,int End,IReadOnlyList<JsonCandidate>Items);

/// <summary>
/// JSON Schema（draft-07 の <c>$ref</c>、<c>allOf</c>、<c>if</c>/<c>then</c>、<c>properties</c>、<c>items</c>、<c>enum</c>）から、
/// カーソルの場所に書ける名前と値を出す。場面の <c>.cge/scene.schema.json</c> で使う。
/// </summary>
internal static class JsonCompletion{
    private sealed class Frame(bool IsObject){
        internal readonly bool IsObject=IsObject;
        internal string?Key;
        internal bool AfterColon;
        internal readonly HashSet<string>Keys=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,string>Strings=new(StringComparer.Ordinal);
    }

    internal static JsonCandidates Find(string Text,int Cursor,JsonElement Schema){
        var Tokens=JsonText.Tokens(Text);
        var Editing=-1;
        for(var Index=0;Index<Tokens.Count;Index++){
            var Token=Tokens[Index];
            if(Token.Kind==JsonTokenKind.Punctuation||Cursor<=Token.Start){continue;}
            var Open=Token.Kind!=JsonTokenKind.String||!JsonText.IsClosed(Text,Token);
            if(Cursor<Token.End||Open&&Cursor==Token.End){Editing=Index;}
        }
        var Start=Cursor;var End=Cursor;
        if(Editing>=0){
            var Token=Tokens[Editing];
            if(Token.Kind==JsonTokenKind.Comment){return new(Cursor,Cursor,[]);}
            (Start,End)=(Token.Start,Token.End);
        }

        // 後ろに書いてある名前と "type" も要るので、最後まで読み、カーソルの場所の入れ子は途中で控える。
        var Stack=new List<Frame>();
        List<(Frame Frame,string?Key,bool AfterColon)>?Path=null;
        for(var Index=0;Index<Tokens.Count;Index++){
            var Token=Tokens[Index];
            if(Path==null&&Token.Start>=Start){Path=Snapshot(Stack);}
            if(Index==Editing||Token.Kind==JsonTokenKind.Comment){continue;}
            var Top=Stack.Count==0?null:Stack[^1];
            switch(Token.Kind==JsonTokenKind.Punctuation?Text[Token.Start]:'\0'){
                case '{':Stack.Add(new(true));break;
                case '[':Stack.Add(new(false));break;
                case '}'or']':if(Top!=null){Stack.RemoveAt(Stack.Count-1);}break;
                case ':':if(Top!=null){Top.AfterColon=true;}break;
                case ',':if(Top!=null){Top.AfterColon=false;Top.Key=null;}break;
                default:
                    if(Token.Kind!=JsonTokenKind.String||Top is not{IsObject:true}){break;}
                    var Value=JsonText.Unquote(Text,Token);
                    if(!Top.AfterColon){Top.Key=Value;Top.Keys.Add(Value);}
                    else if(Top.Key!=null){Top.Strings[Top.Key]=Value;}
                    break;
            }
        }
        Path??=Snapshot(Stack);
        if(Path.Count==0){return new(Start,End,[]);}

        var Here=Path[^1];
        var Schemas=Expand([Schema],Schema,Path[0].Frame);
        for(var Level=1;Level<Path.Count;Level++){
            Schemas=Expand(Children(Schemas,Path[Level-1].Frame,Path[Level-1].Key),Schema,Path[Level].Frame);
        }
        var Items=new List<JsonCandidate>();
        var Seen=new HashSet<string>(StringComparer.Ordinal);
        if(Here.Frame.IsObject&&!Here.AfterColon){
            var Colon=Text.AsSpan(End).TrimStart().StartsWith(":")?"":": ";
            foreach(var Part in Schemas){
                if(!Part.TryGetProperty("properties",out var Properties)){continue;}
                foreach(var Property in Properties.EnumerateObject()){
                    if(Here.Frame.Keys.Contains(Property.Name)||!Seen.Add(Property.Name)){continue;}
                    Items.Add(new(Property.Name,JsonSerializer.Serialize(Property.Name,Loose)+Colon,Describe(Property.Value)));
                }
            }
        }else{
            var Targets=Here.Frame.IsObject?Children(Schemas,Here.Frame,Here.Key):Children(Schemas,Here.Frame,null);
            foreach(var Part in Expand(Targets,Schema,null)){
                if(Part.TryGetProperty("enum",out var Values)){foreach(var Value in Values.EnumerateArray()){Add(Value);}}
                if(Part.TryGetProperty("const",out var Constant)){Add(Constant);}
                if(Part.TryGetProperty("default",out var Default)){Add(Default);}
                if(Part.TryGetProperty("type",out var Type)&&Type.ValueKind==JsonValueKind.String){
                    switch(Type.GetString()){
                        case "boolean":Raw("true");Raw("false");break;
                        case "object":Raw("{}");break;
                        case "array":Raw("[]");break;
                    }
                }
            }
        }
        return new(Start,End,Items);

        void Add(JsonElement Value){
            if(Value.ValueKind==JsonValueKind.String){
                var Label=Value.GetString()!;
                var Insert=JsonSerializer.Serialize(Label,Loose);
                if(Seen.Add(Insert)){Items.Add(new(Label,Insert,null));}
            }else{
                Raw(Value.GetRawText());
            }
        }
        void Raw(string Insert){
            if(Seen.Add(Insert)){Items.Add(new(Insert,Insert,null));}
        }
    }

    private static readonly JsonSerializerOptions Loose=new(){Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};

    private static List<(Frame,string?,bool)>Snapshot(List<Frame>Stack)=>Stack.Select(Frame=>(Frame,Frame.Key,Frame.AfterColon)).ToList();

    private static string?Describe(JsonElement Schema)=>Schema.ValueKind==JsonValueKind.Object
        &&(Schema.TryGetProperty("x-summary",out var Text)||Schema.TryGetProperty("description",out Text))?Text.GetString():null;

    private static List<JsonElement>Children(List<JsonElement>Schemas,Frame Frame,string?Key){
        var Result=new List<JsonElement>();
        foreach(var Part in Schemas){
            if(!Frame.IsObject){
                if(Part.TryGetProperty("items",out var Item)){Result.Add(Item);}
            }else if(Key!=null&&Part.TryGetProperty("properties",out var Properties)&&Properties.TryGetProperty(Key,out var Property)){
                Result.Add(Property);
            }else if(Key!=null&&Part.TryGetProperty("additionalProperties",out var Rest)&&Rest.ValueKind==JsonValueKind.Object){
                Result.Add(Rest);
            }
        }
        return Result;
    }

    /// <summary><c>$ref</c> をたどり、<c>allOf</c> の条件は、その場所に書いてある文字列で選ぶ。</summary>
    private static List<JsonElement>Expand(IEnumerable<JsonElement>Schemas,JsonElement Root,Frame?Frame){
        var Result=new List<JsonElement>();
        var Pending=new Stack<JsonElement>(Schemas.Reverse());
        while(Pending.Count>0&&Result.Count<256){
            var Part=Pending.Pop();
            if(Part.ValueKind!=JsonValueKind.Object){continue;}
            if(Part.TryGetProperty("$ref",out var Reference)){
                var Name=Reference.GetString()!;
                if(Name.StartsWith("#/definitions/",StringComparison.Ordinal)&&Root.TryGetProperty("definitions",out var Definitions)
                    &&Definitions.TryGetProperty(Name["#/definitions/".Length..],out var Target)){Pending.Push(Target);}
                continue;
            }
            Result.Add(Part);
            if(!Part.TryGetProperty("allOf",out var All)){continue;}
            foreach(var Each in All.EnumerateArray()){
                if(!Each.TryGetProperty("if",out var If)){Pending.Push(Each);}
                else if(Frame!=null&&Holds(If,Frame)&&Each.TryGetProperty("then",out var Then)){Pending.Push(Then);}
            }
        }
        return Result;
    }

    private static bool Holds(JsonElement If,Frame Frame){
        if(!If.TryGetProperty("properties",out var Properties)){return false;}
        foreach(var Property in Properties.EnumerateObject()){
            if(!Property.Value.TryGetProperty("const",out var Value)||!Frame.Strings.TryGetValue(Property.Name,out var Written)||Value.GetString()!=Written){return false;}
        }
        return true;
    }
}
