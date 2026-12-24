using System.Text.Json;
namespace AIGameEngine.UnrealImport;
/// <summary>部品のひな形。マップに置いた部品には、ひな形と違う値しか書かれていないので、先にこちらを読む。</summary>
internal sealed class Templates(Source Source){
    private const string Suffix="_GEN_VARIABLE";
    private readonly Dictionary<string,Dictionary<string,UnrealObject>> Loaded=new(StringComparer.Ordinal);
    /// <param name="Archetype"><c>/Script/Engine.X'/Game/A/BP.BP_C:名前'</c> の形。</param>
    internal IEnumerable<UnrealObject> Of(string? Archetype){
        var Path=UnrealText.Reference(Archetype);
        if(Path is null||Path.StartsWith("/Script/",StringComparison.Ordinal)){ yield break; }
        var At=Path.IndexOf(':');
        if(At<0){ yield break; }
        var Name=Path[(At+1)..];
        if(Name.EndsWith(Suffix,StringComparison.Ordinal)){ Name=Name[..^Suffix.Length]; }
        if(this.Load(Source.Package(Path)).TryGetValue(Name,out var Found)){ yield return Found; }
    }
    private Dictionary<string,UnrealObject> Load(string Package){
        if(this.Loaded.TryGetValue(Package,out var Known)){ return Known; }
        var Result=new Dictionary<string,UnrealObject>(StringComparer.Ordinal);
        this.Loaded.Add(Package,Result);
        void Add(string Name,string? Text){
            if(Text is not null&&UnrealText.Parse(Text).Children.FirstOrDefault() is { } Object){ Result[Name]=Object; }
        }
        var Parts=Source.File(Package,".parts.json");
        if(File.Exists(Parts)){
            using var Document=JsonDocument.Parse(File.ReadAllText(Parts));
            foreach(var Row in Document.RootElement.GetProperty("components").EnumerateArray()){ Add(Row.GetProperty("name").GetString()!,Row.GetProperty("values").GetString()); }
        }
        var Added=Source.File(Package,".templates.json");
        if(File.Exists(Added)){
            using var Document=JsonDocument.Parse(File.ReadAllText(Added));
            foreach(var Row in Document.RootElement.EnumerateObject()){ Add(Row.Name,Row.Value.GetString()); }
        }
        return Result;
    }
}
