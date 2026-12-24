using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CSharpGameEngine.SceneAnalysis.Json;
namespace CSharpGameEngine.SceneSchema.Cli;
/// <summary>
/// 部品の C# の既定値を Scene JSON Schema の <c>default</c> に書く。既定値は「<c>new(1f,1f,1f)</c>」のような式で書かれ、
/// 参照 DLL の中にもあるため、ソースからは読めない。ビルドした DLL で部品を 1 つ作り、できた値を読む。
/// 読めない部品と値には <c>default</c> を付けず、スキーマのほかの内容は変えない。
/// </summary>
internal static class SceneSchemaDefaults {
    private const string Reference="#/definitions/";
    private const string TypeKey="type:";
    private const int MaximumDepth=8;
    internal static string Add(string AssemblyPath,string Schema)=>Add(File.ReadAllBytes(AssemblyPath),Path.GetDirectoryName(Path.GetFullPath(AssemblyPath))!,Schema);
    /// <param name="Assembly">ゲームの DLL の中身。ファイルになっていなくてもよい。</param>
    /// <param name="References">参照する DLL があるフォルダー。</param>
    internal static string Add(byte[]Assembly,string References,string Schema){
        if(JsonNode.Parse(Schema) is not JsonObject Document||Document["definitions"] is not JsonObject Definitions||
            Definitions["component"]?["properties"]?["type"]?["enum"] is not JsonArray Names){ return Schema; }
        var Context=new GameContext(References);
        try {
            var Game=Context.LoadFromStream(new MemoryStream(Assembly,writable:false));
            var Assemblies=Game.GetReferencedAssemblies().Select(Context.TryLoad).Prepend(Game).OfType<Assembly>().ToArray();
            foreach(var Name in Names.Select(static Item=>(string)Item!)){
                try {
                    var Type=Assemblies.Select(Assembly=>Assembly.GetType(Name,throwOnError:false)).FirstOrDefault(static Found=>Found is not null);
                    if(Type is null||Definitions[TypeKey+Name]?["properties"] is not JsonObject Properties){ continue; }
                    var Component=Activator.CreateInstance(Type)!;
                    foreach(var Pair in Properties){
                        if(Pair.Value is JsonObject Member&&Read(Component,Pair.Key,Member,Definitions,0) is { }Value){ Member["default"]=Value; }
                    }
                } catch(Exception Error) when(Error is TargetInvocationException or MemberAccessException or TypeLoadException or IOException or BadImageFormatException){
                    Console.WriteLine($"CGE-SCENE-SCHEMA default-unavailable component={Name} reason={(Error.InnerException??Error).Message}");
                }
            }
        } finally { Context.Unload(); }
        return Document.ToJsonString(new JsonSerializerOptions{ WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping })+"\n";
    }
    private static JsonNode?Read(object Owner,string Key,JsonObject Member,JsonObject Definitions,int Depth){
        var Name=(string?)Member["x-member"]??Key;
        const BindingFlags Public=BindingFlags.Public|BindingFlags.Instance;
        var Type=Owner.GetType();
        var Value=Type.GetField(Name,Public) is { }Field?Field.GetValue(Owner):Type.GetProperty(Name,Public)?.GetValue(Owner);
        SceneAngleUnit?Angle=(string?)Member["x-angle"] switch { "radians"=>SceneAngleUnit.Radians,"degrees"=>SceneAngleUnit.Degrees,_=>null };
        return Value is null?null:Convert(Value,Angle,Member,Definitions,Depth);
    }
    private static JsonNode?Convert(object Value,SceneAngleUnit?Angle,JsonObject Schema,JsonObject Definitions,int Depth){
        switch(Value){
            case bool Flag:return JsonValue.Create(Flag);
            case string Text:return JsonValue.Create(Text);
            case Enum Choice:return Enum.IsDefined(Choice.GetType(),Choice)?JsonValue.Create(Choice.ToString()):null;
        }
        var Code=Type.GetTypeCode(Value.GetType());
        if(Code is >=TypeCode.SByte and <=TypeCode.Decimal){
            var Written=((IFormattable)Value).ToString(null,CultureInfo.InvariantCulture);
            if(!SceneJsonReader.IsNumber(Written)){ return null; }
            if(Angle is { }Unit){
                if(Code==TypeCode.Single){ Written=SceneJsonAngles.FormatTurns((float)Value,Unit); }
                else if(Code==TypeCode.Double){ Written=DoubleTurns(Value,Unit); }
                else{ return null; }
            }
            return JsonNode.Parse(Written);
        }
        if(Schema["anyOf"] is JsonArray Options){
            if(Options.OfType<JsonObject>().Any(static Option=>(string?)Option["type"]=="number")){ return Scalar(Value,Angle); }
            Schema=Options.OfType<JsonObject>().FirstOrDefault(static Option=>Option["$ref"] is not null)??Schema;
        }
        if(Depth>=MaximumDepth||(string?)Schema["$ref"] is not { }Target||Definitions[Target[Reference.Length..]]?["properties"] is not JsonObject{ Count:>0 }Properties){ return null; }
        var Result=new JsonObject();
        foreach(var Pair in Properties){
            // 1 つでも読めない値があれば、欠けた既定値を出さずに「不明」にする。
            if(Pair.Value is not JsonObject Member||Read(Value,Pair.Key,Member,Definitions,Depth+1) is not { }Part){ return null; }
            Result[Pair.Key]=Part;
        }
        return Result;
    }
    // 数値ポリシー（NUM001）では、C# の値と JSON の文字の変換を明示的な境界として扱う。
    [CSharpGameEngine.Contracts.ExternalNumericAdapter]
    private static string DoubleTurns(object Value,SceneAngleUnit Unit)=>SceneJsonAngles.FormatTurns((double)Value,Unit);
    /// <summary>固定小数点の値。C# で <c>0.35f</c> と書いた既定値は、長い十進表記にせず 0.35 に戻す。</summary>
    private static JsonNode?Scalar(object Value,SceneAngleUnit?Angle){
        var Type=Value.GetType();
        var Exact=Type.GetMethod("ToStringInvariant",BindingFlags.Public|BindingFlags.Instance,[])?.Invoke(Value,null) as string??Value.ToString();
        if(Exact is null||!SceneJsonReader.IsNumber(Exact)||!float.TryParse(Exact,NumberStyles.Float,CultureInfo.InvariantCulture,out var Single)||!float.IsFinite(Single)){ return null; }
        if(Angle is { }Unit){ return JsonNode.Parse(SceneJsonAngles.FormatTurns(Single,Unit)); }
        var FromSingle=Type.GetMethod("op_Implicit",BindingFlags.Public|BindingFlags.Static,[typeof(float)]);
        if(FromSingle is not null&&Value.Equals(FromSingle.Invoke(null,[Single]))){ return JsonNode.Parse(Single.ToString("R",CultureInfo.InvariantCulture)); }
        return JsonNode.Parse(Exact);
    }
    /// <summary>ゲームの DLL を、このツールが使う同名の DLL と混ぜずに読む。メモリへ写すので、読んでいる間もビルドで置き換えられる。</summary>
    private sealed class GameContext(string Directory):AssemblyLoadContext("CSharpGameEngine.SceneSchemaDefaults",isCollectible:true) {
        protected override Assembly?Load(AssemblyName Name){
            var Candidate=Path.Combine(Directory,Name.Name+".dll");
            return File.Exists(Candidate)?this.LoadFromStream(new MemoryStream(File.ReadAllBytes(Candidate),writable:false)):null;
        }
        internal Assembly?TryLoad(AssemblyName Name)=>this.Load(Name);
    }
}
