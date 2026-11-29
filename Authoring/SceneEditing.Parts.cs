using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

public static partial class SceneEditing {
    public static bool IsPartPath(string PathName)=>PathName.StartsWith("Parts/",StringComparison.OrdinalIgnoreCase)
        &&PathName.EndsWith(".part.json",StringComparison.OrdinalIgnoreCase);

    public static string CapturePart(Document Scene,string Id){
        var Node=Inspect(Scene,Id);
        if(Node.Parent is not JsonArray||Node["children"] is JsonArray {Count:>0}){
            throw new InvalidDataException("部品には子を持たない Entity を選んでください。");
        }
        var Part=new JsonObject{
            ["version"]=1,
            ["name"]=Node["name"]?.DeepClone(),
            ["components"]=Node["components"]?.DeepClone()??new JsonArray()
        };
        ValidatePart(Part);
        return Format(Part);
    }

    public static string PartName(Document Part)=>(string)ReadPart(Part)["name"]!;

    public static (string Text,string Id) PlacePart(Document Scene,Document Part){
        var Data=ReadPart(Part);
        var Level=Parse(Scene);
        var Id=Guid.NewGuid().ToString("D");
        var Root=Level["root"]!.AsObject();
        (Root["children"]??=new JsonArray()).AsArray().Add((JsonNode)new JsonObject{
            ["id"]=Id,
            ["name"]=Data["name"]!.DeepClone(),
            ["components"]=Data["components"]!.DeepClone(),
            ["children"]=new JsonArray()
        });
        return (Format(Level),Id);
    }

    private static JsonObject ReadPart(Document Part){
        if(JsonNode.Parse(Part.Text) is not JsonObject Data){throw new InvalidDataException("有効な部品ファイルが必要です。");}
        ValidatePart(Data);
        return Data;
    }

    private static void ValidatePart(JsonObject Part){
        if(Part["version"] is not JsonValue Version||!Version.TryGetValue<int>(out var Value)||Value!=1||
            Part["name"] is not JsonValue Name||!Name.TryGetValue<string>(out var Text)||string.IsNullOrWhiteSpace(Text)||
            Part["components"] is not JsonArray Components){
            throw new InvalidDataException("部品ファイルの形式を確認してください。");
        }
        var Types=new HashSet<string>(StringComparer.Ordinal);
        foreach(var Entry in Components){
            if(Entry is not JsonObject Component||Component["type"] is not JsonValue Type||
                !Type.TryGetValue<string>(out var TypeName)||string.IsNullOrWhiteSpace(TypeName)||!Types.Add(TypeName)||
                Component["members"] is not (null or JsonObject)){
                throw new InvalidDataException("部品のコンポーネントの形式を確認してください。");
            }
            if(Component["members"] is JsonObject Members&&Members.ContainsKey("TargetNodeId")){
                throw new InvalidDataException("別の Entity を参照するコンポーネントを持つ部品は配置できません。");
            }
        }
    }
}
