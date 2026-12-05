using System.Text.Json.Nodes;
namespace AIGameEngine.Authoring;
public static partial class SceneEditing{
    public static bool IsPartPath(string PathName)=>PathName.StartsWith("Parts/",StringComparison.OrdinalIgnoreCase)
        &&PathName.EndsWith(".part.json",StringComparison.OrdinalIgnoreCase);
    public static string CapturePart(Document Scene,string Id){
        var Node=Inspect(Scene,Id);
        if(Node.Parent is not JsonArray){
            throw new InvalidDataException("シーンのルートより下の Entity を選んでください。");
        }
        bool Hierarchy=Node["children"]is JsonArray{Count:>0};
        var Part=CaptureNode(Node,Hierarchy);
        if(Hierarchy){
            Part["version"]=2;
        }else{
            Part["version"]=1;
        }
        ValidatePart(Part);
        return Format(Part);
    }
    private static JsonObject CaptureNode(JsonObject Node,bool Hierarchy){
        var Part=new JsonObject{
            ["name"]=Node["name"]?.DeepClone(),
            ["components"]=Node["components"]?.DeepClone()??new JsonArray()
        };
        if(Hierarchy){
            Part["id"]=Node["id"]?.DeepClone();
            var Children=new JsonArray();
            foreach(var Child in(Node["children"]as JsonArray??[]).OfType<JsonObject>()){
                Children.Add((JsonNode)CaptureNode(Child,true));
            }
            Part["children"]=Children;
        }
        return Part;
    }
    public static string PartName(Document Part)=>(string)ReadPart(Part)["name"]!;
    public static(string Text,string Id)PlacePart(Document Scene,Document Part){
        var Data=ReadPart(Part);
        var Level=Parse(Scene);
        var Root=Level["root"]!.AsObject();
        var Ids=Walk(Data).Where(Entry=>Entry.Node["id"]!=null).ToDictionary(
            Entry=>(string)Entry.Node["id"]!,_=>Guid.NewGuid().ToString("D"),StringComparer.Ordinal);
        var Instance=Instantiate(Data,Ids);
        (Root["children"]??=new JsonArray()).AsArray().Add((JsonNode)Instance);
        return(Format(Level),(string)Instance["id"]!);
    }
    private static JsonObject Instantiate(JsonObject Data,IReadOnlyDictionary<string,string>Ids){
        var Children=new JsonArray();
        foreach(var Child in(Data["children"]as JsonArray??[]).OfType<JsonObject>()){
            Children.Add((JsonNode)Instantiate(Child,Ids));
        }
        var Components=Data["components"]!.DeepClone().AsArray();
        foreach(var Component in Components.OfType<JsonObject>()){
            if(Component["members"]is JsonObject Members&&Members["TargetNodeId"]is JsonValue Target){
                Members["TargetNodeId"]=Ids[Target.GetValue<string>()];
            }
        }
        string Id;
        if((string?)Data["id"]is{}OldId){
            Id=Ids[OldId];
        }else{
            Id=Guid.NewGuid().ToString("D");
        }
        return new JsonObject{["id"]=Id,["name"]=Data["name"]!.DeepClone(),["components"]=Components,["children"]=Children};
    }
    private static JsonObject ReadPart(Document Part){
        if(JsonNode.Parse(Part.Text)is not JsonObject Data){throw new InvalidDataException("有効な部品ファイルが必要です。");}
        ValidatePart(Data);
        return Data;
    }
    private static void ValidatePart(JsonObject Part){
        if(Part["version"]is not JsonValue Version||!Version.TryGetValue<int>(out var Value)||Value is not(1 or 2)){
            throw new InvalidDataException("未知の部品バージョンです。");
        }
        var Ids=new HashSet<string>(StringComparer.Ordinal);
        List<(string Owner,string Target)>References=[];
        ValidatePartNode(Part,Value==2,Ids,References);
        foreach(var(Owner,Target)in References){
            if(!Ids.Contains(Target)){
                throw new InvalidDataException($"{Owner}: TargetNodeId が部品の外を参照しています。 {Target}");
            }
        }
    }
    private static bool ValidatePartNode(JsonObject Part,bool AllowChildren,HashSet<string>Ids,
        List<(string Owner,string Target)>References){
        if(Part["name"]is not JsonValue Name||!Name.TryGetValue<string>(out var Text)||string.IsNullOrWhiteSpace(Text)||
            Part["components"]is not JsonArray Components){
            throw new InvalidDataException("部品ファイルの形式を確認してください。");
        }
        if(Part["id"]is{}Id&&(Id is not JsonValue Key||!Key.TryGetValue<string>(out var LocalId)
            ||string.IsNullOrWhiteSpace(LocalId)||!Ids.Add(LocalId))){
            throw new InvalidDataException($"{Text}: 部品に無効または重複した Entity ID があります。");
        }
        bool HasSpatialChild=false;
        if(Part["children"]is not null){
            if(!AllowChildren||Part["children"]is not JsonArray Children){throw new InvalidDataException("部品の子の形式を確認してください。");}
            foreach(var Child in Children){
                if(Child is not JsonObject Node){throw new InvalidDataException("部品の子は Entity で指定してください。");}
                HasSpatialChild|=ValidatePartNode(Node,true,Ids,References);
            }
        }
        var Types=new HashSet<string>(StringComparer.Ordinal);
        foreach(var Entry in Components){
            if(Entry is not JsonObject Component||Component["type"]is not JsonValue Type||
                !Type.TryGetValue<string>(out var TypeName)||string.IsNullOrWhiteSpace(TypeName)||!Types.Add(TypeName)||
                Component["members"]is not(null or JsonObject)){
                throw new InvalidDataException("部品のコンポーネントの形式を確認してください。");
            }
            if(Component["members"]is JsonObject Members&&Members.TryGetPropertyValue("TargetNodeId",out var Member)){
                if(!AllowChildren||Member is not JsonValue Target||!Target.TryGetValue<string>(out var TargetId)
                    ||string.IsNullOrWhiteSpace(TargetId)){
                    throw new InvalidDataException($"{Text}: 部品内の有効な TargetNodeId が必要です。");
                }
                References.Add((Text,TargetId));
            }
        }
        bool Spatial=Types.Contains("AIGameEngine.Entities.Transform");
        if(HasSpatialChild&&!Spatial){
            throw new InvalidDataException($"{Text}: 空間を持つ子 Entity の親には Transform が必要です。");
        }
        return Spatial;
    }
}
