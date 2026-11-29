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
        var Root=Level["root"]!.AsObject();
        var Instance=Instantiate(Data);
        (Root["children"]??=new JsonArray()).AsArray().Add((JsonNode)Instance);
        return (Format(Level),(string)Instance["id"]!);
    }

    private static JsonObject Instantiate(JsonObject Data){
        var Children=new JsonArray();
        foreach(var Child in (Data["children"] as JsonArray??[]).OfType<JsonObject>()){
            Children.Add((JsonNode)Instantiate(Child));
        }
        return new JsonObject{["id"]=Guid.NewGuid().ToString("D"),["name"]=Data["name"]!.DeepClone(),
            ["components"]=Data["components"]!.DeepClone(),["children"]=Children};
    }

    private static JsonObject ReadPart(Document Part){
        if(JsonNode.Parse(Part.Text) is not JsonObject Data){throw new InvalidDataException("有効な部品ファイルが必要です。");}
        ValidatePart(Data);
        return Data;
    }

    private static void ValidatePart(JsonObject Part){
        if(Part["version"] is not JsonValue Version||!Version.TryGetValue<int>(out var Value)||Value is not (1 or 2)){
            throw new InvalidDataException("未知の部品バージョンです。");
        }
        ValidatePartNode(Part,Value==2);
    }

    private static bool ValidatePartNode(JsonObject Part,bool AllowChildren){
        if(Part["name"] is not JsonValue Name||!Name.TryGetValue<string>(out var Text)||string.IsNullOrWhiteSpace(Text)||
            Part["components"] is not JsonArray Components){
            throw new InvalidDataException("部品ファイルの形式を確認してください。");
        }
        bool HasSpatialChild=false;
        if(Part["children"] is not null){
            if(!AllowChildren||Part["children"] is not JsonArray Children){throw new InvalidDataException("部品の子の形式を確認してください。");}
            foreach(var Child in Children){
                if(Child is not JsonObject Node){throw new InvalidDataException("部品の子は Entity で指定してください。");}
                HasSpatialChild|=ValidatePartNode(Node,true);
            }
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
        bool Spatial=Types.Contains("CSharpGameEngine.Entities.Transform");
        if(HasSpatialChild&&!Spatial){
            throw new InvalidDataException($"{Text}: 空間を持つ子 Entity の親には Transform が必要です。");
        }
        return Spatial;
    }
}
