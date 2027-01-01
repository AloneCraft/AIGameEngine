using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

/// <summary>道具が作り直す物。保存するたびに、同じ名前の物の中身を入れ替える。</summary>
public sealed record SceneGeneratedNode(string Name,IReadOnlyList<JsonObject> Components,IReadOnlyList<SceneGeneratedNode> Children);

public static partial class SceneEditing{
    private const string StaticMeshType="AIGameEngine.Runtime.Windows.StaticMesh";
    private const string StaticMeshColliderType="AIGameEngine.Runtime.Physics.StaticMeshCollider";

    /// <summary>
    /// 道具で作ったモデルを、歩ける当たり付きで置く。同じモデルを既に置いてあれば、増やさずにその物を更新し、場所と名前は残す。
    /// </summary>
    /// <param name="Generated">モデルの子として置く物。同じ名前の子は中身を入れ替える。ほかの子には触らない。</param>
    /// <param name="Withdrawn">もう作らなくなった子の名前。あれば取り除く。</param>
    /// <param name="At">初めて置く時の場所。既に置いてあれば、場所は動かさない。</param>
    public static (string Text,string Id) PlaceGenerated(Document Doc,string Name,string AssetPath,
        IReadOnlyList<SceneGeneratedNode>? Generated=null,IReadOnlyList<string>? Withdrawn=null,(decimal R,decimal U,decimal F) At=default){
        ArgumentException.ThrowIfNullOrWhiteSpace(Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(AssetPath);
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Owner=Walk(Root).Select(static Entry=>Entry.Node).FirstOrDefault(Node=>(Node["components"] as JsonArray??[]).OfType<JsonObject>()
            .Any(Part=>(string?)Part["type"]==StaticMeshType&&(string?)Part["members"]?["AssetPath"]==AssetPath));
        if(Owner==null){
            Owner=NewNode(Name);
            Owner["components"]=new JsonArray(TransformComponent(At.R,At.U,At.F),Component(StaticMeshType,new(){["AssetPath"]=AssetPath}));
            ChildrenOf(Root).Add((JsonNode)Owner);
        }
        var Components=Owner["components"]!.AsArray();
        if(!Components.OfType<JsonObject>().Any(Part=>(string?)Part["type"] is "AIGameEngine.Runtime.Physics.Collider" or StaticMeshColliderType)){
            Components.Add((JsonNode)Component(StaticMeshColliderType,new()));
        }
        var Children=ChildrenOf(Owner);
        foreach(var Gone in Withdrawn??[]){
            if(ChildNamed(Children,Gone) is {} Node){Children.Remove(Node);}
        }
        foreach(var Made in Generated??[]){WriteGenerated(Children,Made);}
        return (Format(Scene),(string)Owner["id"]!);
    }

    /// <summary>
    /// 道具で作った物を、シーンの一番上に置く。同じ名前の物があれば増やさずに更新し、場所と、ほかの部品は残す。
    /// </summary>
    public static (string Text,string Id) PlaceNode(Document Doc,SceneGeneratedNode Made){
        ArgumentNullException.ThrowIfNull(Made);
        var Scene=Parse(Doc);
        var Siblings=ChildrenOf(Scene["root"]!.AsObject());
        if(ChildNamed(Siblings,Made.Name) is {} Old&&Old["components"] is JsonArray Components){
            var Types=Made.Components.Select(static Part=>(string?)Part["type"]).ToHashSet(StringComparer.Ordinal);
            var Kept=Components.OfType<JsonObject>().Where(Part=>(string?)Part["type"]==TransformType||!Types.Contains((string?)Part["type"])).ToArray();
            var HasPlace=Kept.Any(static Part=>(string?)Part["type"]==TransformType);
            Made=Made with{Components=[..Kept,..Made.Components.Where(Part=>!HasPlace||(string?)Part["type"]!=TransformType)]};
        }
        WriteGenerated(Siblings,Made);
        return (Format(Scene),(string)ChildNamed(Siblings,Made.Name)!["id"]!);
    }

    /// <summary>位置の部品。回転は +U のまわりの回転数（1 で 1 周）。</summary>
    public static JsonObject TransformComponent(decimal R,decimal U,decimal F,decimal Turn=0,decimal Scale=1){
        var Members=new JsonObject{["Position"]=new JsonObject{["R"]=R,["U"]=U,["F"]=F}};
        if(Turn!=0){Members["Rotation"]=new JsonObject{["EulerRuf"]=new JsonObject{["R"]=0,["U"]=Turn,["F"]=0}};}
        if(Scale!=1){Members["Scale"]=new JsonObject{["R"]=Scale,["U"]=Scale,["F"]=Scale};}
        return Component(TransformType,Members);
    }

    public static JsonObject GeneratedComponent(string Type,JsonObject Members)=>Component(Type,Members);

    private static JsonObject? ChildNamed(JsonArray Children,string Name)=>Children.OfType<JsonObject>().FirstOrDefault(Node=>(string?)Node["name"]==Name);

    /// <summary>ほかの物からの参照が切れないよう、同じ名前の物の ID を引き継ぐ。</summary>
    private static void WriteGenerated(JsonArray Siblings,SceneGeneratedNode Made){
        var Node=ChildNamed(Siblings,Made.Name);
        if(Node==null){
            Node=NewNode(Made.Name);
            Siblings.Add((JsonNode)Node);
        }
        Node["components"]=new JsonArray([..Made.Components.Select(static Part=>Part.DeepClone())]);
        var Names=Made.Children.Select(static Child=>Child.Name).ToHashSet(StringComparer.Ordinal);
        var Children=ChildrenOf(Node);
        for(var Index=Children.Count-1;Index>=0;Index--){
            if(!Names.Contains((string?)Children[Index]?["name"]??"")){Children.RemoveAt(Index);}
        }
        foreach(var Child in Made.Children){WriteGenerated(Children,Child);}
    }
}
