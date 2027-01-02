using AIGameEngine.Contracts;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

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
    /// <summary>選択肢ごとの、言語のコードから引く表示名。</summary>
    public IReadOnlyDictionary<string,IReadOnlyDictionary<string,string>?>? ChoiceNames{get;init;}
    /// <summary>画面に出す選択肢の名前。訳がなければ C# の名前。</summary>
    public string LabelOf(string Choice)=>ComponentCatalog.Translated(this.ChoiceNames?.GetValueOrDefault(Choice))??Choice;
    /// <summary>名前が 1 文字の数値だけを 2〜4 個持つ型。<c>Vector3</c> や <c>LinearLightColor</c> のように 1 行に並べる。</summary>
    public bool IsRow=>this.Kind==FieldKind.Group&&this.Members.Count is >=2 and <=4&&this.Members.All(Member=>Member.Name.Length==1&&Member.Type.IsNumber);
    /// <summary>数値を 1 個だけ持つ型。<c>Illuminance</c> の <c>Lux</c> のように、名前が単位を表す。</summary>
    public bool IsUnit=>this.Kind==FieldKind.Group&&this.Members.Count==1&&this.Members[0].Type.IsNumber;
    public bool IsNumber=>this.Kind is FieldKind.Number or FieldKind.Integer;
    /// <summary>型の説明コメントの <c>name</c> に書いた、言語ごとの表示名。</summary>
    public IReadOnlyDictionary<string,string>? Names{get;init;}
    /// <summary>画面に出す型の名前。</summary>
    public string Label=>ComponentCatalog.Translated(this.Names)??this.Name;
}

/// <summary>部品や型が持つ 1 つの値。</summary>
/// <param name="Default">C# の既定値。分からないときは null。</param>
public sealed record FieldMember(string Name,FieldType Type,string? Summary,JsonNode? Default){
    /// <summary>説明コメントの <c>name</c> に書いた、言語ごとの表示名。</summary>
    public IReadOnlyDictionary<string,string>? Names{get;init;}
    /// <summary>説明コメントの <c>summary xml:lang</c> に書いた、言語ごとの説明。</summary>
    public IReadOnlyDictionary<string,string>? Summaries{get;init;}
    /// <summary>画面に出す名前。訳がなければ英語、英語もなければ API の名前。</summary>
    public string Label=>ComponentCatalog.Translated(this.Names)??this.Name;
    /// <summary>画面に出す説明。訳がなければ英語、英語もなければ言語を指定していない説明。</summary>
    public string? Description=>ComponentCatalog.Pick(this.Summaries)??this.Summary;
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
            throw new InvalidDataException(RelativePath+T(" を読めません。ゲームをビルドし直してください。"," cannot be read. Rebuild the game."," no se puede leer. Vuelve a compilar el juego."," 无法读取。请重新构建游戏。","을(를) 읽을 수 없습니다. 게임을 다시 빌드하세요."),Error);
        }
    }

    public static ComponentCatalog Parse(string Text){
        if(JsonNode.Parse(Text)?["definitions"] is not JsonObject Definitions||
            Definitions["component"]?["properties"]?["type"]?["enum"] is not JsonArray Types){
            throw new InvalidDataException(RelativePath+T(" に部品の一覧がありません。"," has no component list."," no tiene lista de componentes."," 中没有部件列表。","에 부품 목록이 없습니다."));
        }
        return new(Definitions,Types.Select(Type=>(string)Type!).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>今の表示言語の表示名。API の名前で出すとき、訳がないときは null。</summary>
    internal static string? Translated(IReadOnlyDictionary<string,string>? Names)=>UiText.ApiNames?null:Pick(Names);

    /// <summary>今の表示言語の文。日本語以外で訳がなければ英語。</summary>
    internal static string? Pick(IReadOnlyDictionary<string,string>? Values){
        if(Values==null){return null;}
        if(Values.TryGetValue(UiText.Code(UiText.Current),out var Value)){return Value;}
        if(UiText.Current!=UiLanguage.Japanese&&Values.TryGetValue(UiText.Code(UiLanguage.English),out var English)){return English;}
        return null;
    }

    /// <summary>ゲームで使える部品の型名。</summary>
    public IEnumerable<string> ComponentNames=>this.Names.Order(StringComparer.Ordinal);

    /// <summary>部品の型。C# の宣言が見つからなければ null。</summary>
    public FieldType? Component(string FullName){
        if(!this.Names.Contains(FullName)){return null;}
        return this.Resolve(TypeKey+FullName);
    }

    /// <summary>型の一覧にない部品の、画面に出す名前。エンジンの部品は訳を出す。</summary>
    public static string LabelOf(string FullName)=>Translated(EngineComments.TypeNames(FullName))??FullName[(FullName.LastIndexOf('.')+1)..];

    /// <summary>型の一覧にない部品の値。種類は保存された値から推測し、エンジンの部品は訳を付ける。</summary>
    public static FieldMember Undeclared(string FullName,string Member,JsonNode? Value)=>new(Member,Infer(Value),null,null){
        Names=EngineComments.MemberNames(FullName,Member),
        Summaries=EngineComments.MemberSummaries(FullName,Member),
    };

    /// <summary>
    /// 保存された値から種類を推測する。まだビルドしていないゲームと、C# から消えた値に使う。
    /// </summary>
    public static FieldType Infer(JsonNode? Value)=>Value switch{
        JsonObject Object when Object["EulerRuf"] is JsonObject=>new(FieldKind.Group,RotationValue.TypeName,[],[]),
        JsonObject Object=>new(FieldKind.Group,"",[],Object.Select(Pair=>new FieldMember(Pair.Key,Infer(Pair.Value),null,null)).ToArray()),
        JsonArray=>new(FieldKind.List,T("一覧","List","Lista","列表","목록"),[],[]),
        _=>Value?.GetValueKind() switch{
            JsonValueKind.Number=>new(FieldKind.Number,T("数値","Number","Número","数值","숫자"),[],[]),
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
        //ゲームの型の訳は型の一覧に、エンジンの型の訳はエンジンの説明コメントにある。
        var FullName=Key.StartsWith(TypeKey,StringComparison.Ordinal)?Key[TypeKey.Length..]:Key;
        var Members=Properties.Select(Pair=>new FieldMember(Pair.Key,this.Read(Pair.Value),
            (string?)Pair.Value?["x-summary"],Pair.Value?["default"]){
            Names=Texts(Pair.Value?["x-names"])??EngineComments.MemberNames(FullName,(string?)Pair.Value?["x-member"]??Pair.Key),
            Summaries=Texts(Pair.Value?["x-summaries"])??EngineComments.MemberSummaries(FullName,(string?)Pair.Value?["x-member"]??Pair.Key),
        }).ToArray();
        this.Reading.Remove(Key);
        var Made=new FieldType(FieldKind.Group,Name,[],Members){Names=Texts(this.Definitions[Key]?["x-names"])??EngineComments.TypeNames(FullName)};
        this.Cache[Key]=Made;
        return Made;
    }

    private static IReadOnlyDictionary<string,string>? Texts(JsonNode? Value){
        if(Value is not JsonObject Object){return null;}
        return Object.ToDictionary(static Pair=>Pair.Key,static Pair=>(string)Pair.Value!,StringComparer.Ordinal);
    }

    private FieldType Read(JsonNode? Schema){
        if(Schema is not JsonObject Value){return new(FieldKind.Unknown,"",[],[]);}
        if((string?)Value["$ref"] is {} Target&&Target.StartsWith(Reference,StringComparison.Ordinal)){return this.Resolve(Target[Reference.Length..]);}
        if(Value["enum"] is JsonArray Choices){
            var Names=Choices.Select(Choice=>(string)Choice!).ToArray();
            var FullName=(string?)Value["x-full-type"];
            return new(FieldKind.Choice,(string?)Value["x-type"]??"enum",Names,[]){
                ChoiceNames=Names.ToDictionary(static Name=>Name,
                    Name=>Texts(Value["x-enum-names"]?[Name])??(FullName==null?null:EngineComments.MemberNames(FullName,Name)),StringComparer.Ordinal),
            };
        }
        // 数値としても書ける型（LogicalScalar など）は、数値として扱う。null を許す型は、中身の型で扱う。
        if(Value["anyOf"] is JsonArray Options){
            var Known=Options.Select(this.Read).ToArray();
            return Known.FirstOrDefault(Type=>Type.IsNumber)??Known.FirstOrDefault(Type=>Type.Kind!=FieldKind.Unknown)??new(FieldKind.Unknown,"",[],[]);
        }
        var Type=Value["type"];
        if(Type is JsonArray Several){Type=Several.FirstOrDefault(Item=>(string?)Item!="null");}
        return (string?)Type switch{
            "number"=>new(FieldKind.Number,T("数値","Number","Número","数值","숫자"),[],[]),
            "integer"=>new(FieldKind.Integer,T("整数","Integer","Entero","整数","정수"),[],[]),
            "boolean"=>new(FieldKind.Boolean,"bool",[],[]),
            "string"=>new(FieldKind.Text,"string",[],[]),
            "array"=>new(FieldKind.List,T("一覧","List","Lista","列表","목록"),[],[],this.Read(Value["items"])),
            _=>new(FieldKind.Unknown,"",[],[]),
        };
    }
}
