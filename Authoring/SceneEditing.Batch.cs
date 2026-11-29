using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace AIGameEngine.Authoring;

public sealed record SceneEditOperation(string Kind,string? Id=null,string? Parent=null,string? Name=null,
    string? Component=null,string? Member=null,string? NewId=null) {
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public JsonElement Value { get; init; }
}

public static partial class SceneEditing {
    public static string ApplyBatch(Document Document,IReadOnlyList<SceneEditOperation> Operations){
        var Scene=Parse(Document);
        var Root=Scene["root"]!.AsObject();
        foreach(var Operation in Operations){
            var Parent=Root;
            if(Operation.Parent is { } ParentId){Parent=Find(Scene,ParentId);}
            if(Operation.Kind=="create"){
                Children(Parent).Add(new JsonObject{
                    ["id"]=NewIdentity(Scene,Operation.Id),["name"]=Required(Operation.Name,"name"),
                    ["components"]=new JsonArray(),["children"]=new JsonArray()
                });
                continue;
            }
            var Node=Find(Scene,Required(Operation.Id,"id"));
            switch(Operation.Kind){
                case "duplicate":
                    var Copy=Node.DeepClone().AsObject();
                    foreach(var Entry in Walk(Copy)){Entry.Node["id"]=Guid.NewGuid().ToString("D");}
                    Copy["id"]=NewIdentity(Scene,Operation.NewId);
                    if(Operation.Name is not null){Copy["name"]=Required(Operation.Name,"name");}
                    if(Operation.Parent is null&&Node.Parent?.Parent is JsonObject CurrentParent){Parent=CurrentParent;}
                    Children(Parent).Add(Copy);
                    break;
                case "delete":
                    Detach(Node);
                    break;
                case "reparent":
                    if(Walk(Node).Any(Entry=>ReferenceEquals(Entry.Node,Parent))){
                        throw new InvalidDataException("移動先を対象ノード自身またはその子孫にはできません。");
                    }
                    Detach(Node);
                    Children(Parent).Add(Node);
                    break;
                case "add_component":
                    var Type=Required(Operation.Component,"component");
                    var Components=(Node["components"]??=new JsonArray()).AsArray();
                    if(Components.OfType<JsonObject>().Any(Item=>(string?)Item["type"]==Type)){
                        throw new InvalidDataException($"コンポーネント {Type} は追加済みです。");
                    }
                    var Members=new JsonObject();
                    if(Operation.Value.ValueKind!=JsonValueKind.Undefined){
                        Members=JsonNode.Parse(Operation.Value.GetRawText()) as JsonObject
                            ??throw new InvalidDataException("初期値にはメンバーの JSON オブジェクトを指定してください。");
                    }
                    Components.Add(Component(Type,Members));
                    break;
                case "remove_component":
                    var Removed=FindComponent(Node,Operation.Component);
                    Removed.Parent!.AsArray().Remove(Removed);
                    break;
                case "set_member":
                    var Target=FindComponent(Node,Operation.Component);
                    var Value=Operation.Value;
                    if(Value.ValueKind==JsonValueKind.Undefined){throw new InvalidDataException("value を指定してください。");}
                    SetMemberValue((Target["members"]??=new JsonObject()).AsObject(),Required(Operation.Member,"member"),Value);
                    break;
                default:
                    throw new InvalidDataException($"不明な編集操作です。{Operation.Kind}");
            }
        }
        return Format(Scene);
    }

    private static JsonObject FindComponent(JsonObject Node,string? Name){
        var Type=Required(Name,"component");
        return (Node["components"] as JsonArray)?.OfType<JsonObject>().SingleOrDefault(Item=>(string?)Item["type"]==Type)
            ??throw new InvalidDataException($"コンポーネント {Type} が見つかりません。");
    }

    private static JsonArray Children(JsonObject Node)=>(Node["children"]??=new JsonArray()).AsArray();

    private static void Detach(JsonObject Node){
        if(Node.Parent is not JsonArray Siblings){throw new InvalidDataException("シーンのルートは移動・削除できません。");}
        Siblings.Remove(Node);
    }

    private static string NewIdentity(JsonObject Scene,string? Requested){
        if(Requested is null){return Guid.NewGuid().ToString("D");}
        if(!Guid.TryParseExact(Requested,"D",out var Id)||Id==Guid.Empty){
            throw new InvalidDataException("新しい Entity ID は UUID 形式で指定してください。");
        }
        if(Walk(Scene["root"]!.AsObject()).Any(Entry=>string.Equals((string?)Entry.Node["id"],Requested,StringComparison.OrdinalIgnoreCase))){
            throw new InvalidDataException("指定した Entity ID は使用済みです。");
        }
        return Requested;
    }

    private static string Required(string? Value,string Parameter){
        if(string.IsNullOrWhiteSpace(Value)){throw new InvalidDataException($"{Parameter} を指定してください。");}
        return Value;
    }
}
