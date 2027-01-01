using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

/// <summary>値の種類。画面の欄の形は、これだけで決める。</summary>
public enum FieldKind{
    /// <summary>種類を読み取れない値。</summary>
    Unknown,
    Number,
    Integer,
    Boolean,
    Choice,
    Text,
    List,
    /// <summary>別の値を持つ型。</summary>
    Group,
}

/// <summary>値の型。</summary>
/// <param name="Name">C# の型名。名前空間は付けない。</param>
/// <param name="Members">型が持つ値。C# の宣言の順に並ぶ。</param>
public sealed record FieldType(FieldKind Kind,string Name,IReadOnlyList<string> Choices,IReadOnlyList<FieldMember> Members,FieldType? Item=null){
    /// <summary>名前が 1 文字の数値だけを 2〜4 個持つ型。<c>Vector3</c> や <c>LinearLightColor</c> のように 1 行に並べる。</summary>
    public bool IsRow=>this.Kind==FieldKind.Group&&this.Members.Count is >=2 and <=4&&this.Members.All(Member=>Member.Name.Length==1&&Member.Type.IsNumber);
    /// <summary>数値を 1 個だけ持つ型。<c>Illuminance</c> の <c>Lux</c> のように、名前が単位を表す。</summary>
    public bool IsUnit=>this.Kind==FieldKind.Group&&this.Members.Count==1&&this.Members[0].Type.IsNumber;
    public bool IsNumber=>this.Kind is FieldKind.Number or FieldKind.Integer;
    /// <summary>言語ごとの名前と説明。</summary>
    public LanguageText Text{get;init;}=LanguageText.None;
    /// <summary>画面に出す名前。その言語の名前がなければ API 名。</summary>
    public string NameIn(string Language)=>this.Text.Name(Language)??this.Name;
    public string? SummaryIn(string Language)=>this.Text.Summary(Language);
}

/// <summary>部品や型が持つ 1 つの値。</summary>
/// <param name="Default">C# の既定値。分からないときは null。</param>
public sealed record FieldMember(string Name,FieldType Type,string? Summary,JsonNode? Default){
    /// <summary>言語ごとの名前と説明。</summary>
    public LanguageText Text{get;init;}=LanguageText.None;
    /// <summary>画面に出す名前。その言語の名前がなければ API 名。</summary>
    public string NameIn(string Language)=>this.Text.Name(Language)??this.Name;
    public string? SummaryIn(string Language)=>this.Text.Summary(Language)??this.Summary;
}

/// <summary>C# のコメントに書いた、言語ごとの名前と説明。</summary>
public sealed record LanguageText(JsonObject? Names,JsonObject? Summaries,string? Japanese){
    public static readonly LanguageText None=new(null,null,null);
    public string? Name(string Language)=>(string?)this.Names?[Language];
    /// <summary>その言語の説明。なければ英語、次に日本語。</summary>
    public string? Summary(string Language)=>
        (Language=="ja"?this.Japanese:null)??(string?)this.Summaries?[Language]??(string?)this.Summaries?["en"]??this.Japanese;
    internal static LanguageText Of(JsonNode? Schema)=>
        new(Schema?["x-names"] as JsonObject,Schema?["x-summaries"] as JsonObject,(string?)Schema?["x-summary"]);
}

/// <summary>
/// ゲームのビルドが C# の型から作る <c>.cge/scene.schema.json</c> を読み、部品の値の名前、順序、種類、既定値を引く。
/// </summary>
public sealed class ComponentCatalog{
    public const string RelativePath=".cge/scene.schema.json";
    private const string Reference="#/definitions/";
    private const string TypeKey="type:";
    private readonly JsonObject Definitions;
    private readonly HashSet<string> Names;
    private readonly Dictionary<string,FieldType> Cache=new(StringComparer.Ordinal);
    private readonly HashSet<string> Reading=new(StringComparer.Ordinal);

    private ComponentCatalog(JsonObject Definitions,HashSet<string> Names){
        this.Definitions=Definitions;
        this.Names=Names;
    }

    /// <summary>ゲームのフォルダーから読む。まだビルドしていなければ null。</summary>
    public static ComponentCatalog? Load(string GameDirectory){
        var FileName=Path.Combine(GameDirectory,RelativePath);
        if(!File.Exists(FileName)){return null;}
        try{
            return Parse(File.ReadAllText(FileName));
        }catch(JsonException Error){
            throw new InvalidDataException(RelativePath+" を読めません。ゲームをビルドし直してください。",Error);
        }
    }

    public static ComponentCatalog Parse(string Text){
        if(JsonNode.Parse(Text)?["definitions"] is not JsonObject Definitions||
            Definitions["component"]?["properties"]?["type"]?["enum"] is not JsonArray Types){
            throw new InvalidDataException(RelativePath+" に部品の一覧がありません。");
        }
        return new(Definitions,Types.Select(Type=>(string)Type!).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>ゲームで使える部品の型名。</summary>
    public IEnumerable<string> ComponentNames=>this.Names.Order(StringComparer.Ordinal);

    /// <summary>部品の型。C# の宣言が見つからなければ null。</summary>
    public FieldType? Component(string FullName){
        if(!this.Names.Contains(FullName)){return null;}
        return this.Resolve(TypeKey+FullName);
    }

    /// <summary>
    /// 保存された値から種類を推測する。まだビルドしていないゲームと、C# から消えた値に使う。
    /// </summary>
    public static FieldType Infer(JsonNode? Value)=>Value switch{
        JsonObject Object when Object["EulerRuf"] is JsonObject=>new(FieldKind.Group,RotationValue.TypeName,[],[]),
        JsonObject Object=>new(FieldKind.Group,"",[],Object.Select(Pair=>new FieldMember(Pair.Key,Infer(Pair.Value),null,null)).ToArray()),
        JsonArray=>new(FieldKind.List,"一覧",[],[]),
        _=>Value?.GetValueKind() switch{
            JsonValueKind.Number=>new(FieldKind.Number,"数値",[],[]),
            JsonValueKind.True or JsonValueKind.False=>new(FieldKind.Boolean,"bool",[],[]),
            JsonValueKind.String=>new(FieldKind.Text,"string",[],[]),
            _=>new(FieldKind.Unknown,"",[],[]),
        },
    };

    private FieldType Resolve(string Key){
        if(this.Cache.TryGetValue(Key,out var Known)){return Known;}
        var Name=Key[(Key.LastIndexOf('.')+1)..];
        // 自分自身を含む型は、2 回目に出てきたところで展開を止める。
        if(!this.Reading.Add(Key)||this.Definitions[Key]?["properties"] is not JsonObject Properties){
            return new(FieldKind.Unknown,Name,[],[]);
        }
        var Members=Properties.Select(Pair=>new FieldMember(Pair.Key,this.Read(Pair.Value),
            (string?)Pair.Value?["x-summary"],Pair.Value?["default"]){Text=LanguageText.Of(Pair.Value)}).ToArray();
        this.Reading.Remove(Key);
        var Made=new FieldType(FieldKind.Group,Name,[],Members){Text=LanguageText.Of(this.Definitions[Key])};
        this.Cache[Key]=Made;
        return Made;
    }

    private FieldType Read(JsonNode? Schema){
        if(Schema is not JsonObject Value){return new(FieldKind.Unknown,"",[],[]);}
        if((string?)Value["$ref"] is {} Target&&Target.StartsWith(Reference,StringComparison.Ordinal)){return this.Resolve(Target[Reference.Length..]);}
        if(Value["enum"] is JsonArray Choices){
            return new(FieldKind.Choice,(string?)Value["x-type"]??"enum",Choices.Select(Choice=>(string)Choice!).ToArray(),[]);
        }
        // 数値としても書ける型（LogicalScalar など）は、数値として扱う。null を許す型は、中身の型で扱う。
        if(Value["anyOf"] is JsonArray Options){
            var Known=Options.Select(this.Read).ToArray();
            return Known.FirstOrDefault(Type=>Type.IsNumber)??Known.FirstOrDefault(Type=>Type.Kind!=FieldKind.Unknown)??new(FieldKind.Unknown,"",[],[]);
        }
        var Type=Value["type"];
        if(Type is JsonArray Several){Type=Several.FirstOrDefault(Item=>(string?)Item!="null");}
        return (string?)Type switch{
            "number"=>new(FieldKind.Number,"数値",[],[]),
            "integer"=>new(FieldKind.Integer,"整数",[],[]),
            "boolean"=>new(FieldKind.Boolean,"bool",[],[]),
            "string"=>new(FieldKind.Text,"string",[],[]),
            "array"=>new(FieldKind.List,"一覧",[],[],this.Read(Value["items"])),
            _=>new(FieldKind.Unknown,"",[],[]),
        };
    }
}
