using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

public static partial class SceneEditing{
    /// <summary>
    /// 道具で作った物を置く。同じ名前の物があれば増やさず、渡した項目だけを書き換える。場所、ほかの項目、ほかの部品、ほかの子は残す。
    /// </summary>
    /// <param name="OwnerId">この物の子に置く。null なら一番上に置く。</param>
    /// <param name="WithdrawnTypes">もう要らない部品の型。あれば取り除く。</param>
    /// <param name="WithdrawnChildren">もう作らない子の名前。あれば取り除く。</param>
    public static (string Text,string Id) MergeNode(Document Doc,SceneGeneratedNode Made,string? OwnerId=null,
        IReadOnlyList<string>? WithdrawnTypes=null,IReadOnlyList<string>? WithdrawnChildren=null){
        ArgumentNullException.ThrowIfNull(Made);
        var Scene=Parse(Doc);
        var Owner=Scene["root"]!.AsObject();
        if(OwnerId!=null){
            Owner=Walk(Owner).Select(static Entry=>Entry.Node).FirstOrDefault(Node=>(string?)Node["id"]==OwnerId)
                ??throw new InvalidOperationException(T("置く先の物が、シーンに見つかりません。","The object to place under was not found in the scene.","No se encontró en la escena el objeto de destino.","场景中找不到放置目标对象。","놓을 대상이 씬에 없습니다."));
        }
        var Node=Merge(ChildrenOf(Owner),Made);
        if(WithdrawnTypes!=null&&Node["components"] is JsonArray Components){
            foreach(var Part in Components.OfType<JsonObject>().Where(Part=>WithdrawnTypes.Contains((string?)Part["type"])).ToArray()){Components.Remove(Part);}
        }
        foreach(var Gone in WithdrawnChildren??[]){
            if(ChildNamed(ChildrenOf(Node),Gone) is {} Child){ChildrenOf(Node).Remove(Child);}
        }
        return (Format(Scene),(string)Node["id"]!);
    }

    private static JsonObject Merge(JsonArray Siblings,SceneGeneratedNode Made){
        var Node=ChildNamed(Siblings,Made.Name);
        if(Node==null){
            Node=NewNode(Made.Name);
            Node["components"]=new JsonArray();
            Siblings.Add((JsonNode)Node);
        }
        if(Node["components"] is not JsonArray Components){Node["components"]=Components=[];}
        MergeComponents(Components,Made.Components);
        foreach(var Child in Made.Children){Merge(ChildrenOf(Node),Child);}
        return Node;
    }

    private static void MergeComponents(JsonArray Components,IReadOnlyList<JsonObject> Made){
        foreach(var Part in Made){
            var Type=(string?)Part["type"];
            var Old=Components.OfType<JsonObject>().FirstOrDefault(Entry=>(string?)Entry["type"]==Type);
            if(Old==null){
                Components.Add(Part.DeepClone());
                continue;
            }
            if(Type==TransformType){continue;}
            if(Old["members"] is not JsonObject Members){Old["members"]=Members=new();}
            foreach(var (Name,Value) in Part["members"]?.AsObject()??[]){Members[Name]=Value?.DeepClone();}
        }
    }
}
