using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

public static partial class SceneEditing{
    /// <summary>
    /// 部品の項目のうち、渡した物だけを書き換える。部品がなければ足す。ほかの項目と、ほかの部品には触らない。
    /// </summary>
    public static string MergeMembers(Document Doc,string Id,string Type,JsonObject Members){
        ArgumentException.ThrowIfNullOrWhiteSpace(Type);
        ArgumentNullException.ThrowIfNull(Members);
        var Scene=Parse(Doc);
        Merge(Find(Scene,Id),Type,Members);
        return Format(Scene);
    }

    /// <summary>そのモデルを、シーンの一番上に置いてある場所。置いていないか、別の物の下にあれば null。</summary>
    public static (decimal R,decimal U,decimal F)? PlaceOf(Document Doc,string AssetPath){
        var Root=Parse(Doc)["root"]!.AsObject();
        var Node=ChildrenOf(Root).OfType<JsonObject>().FirstOrDefault(Node=>(string?)MembersOf(Node,StaticMeshType)?["AssetPath"]==AssetPath);
        if(Node==null){return null;}
        var Place=MembersOf(Node,TransformType)?["Position"];
        decimal Along(string Axis)=>(decimal?)Place?[Axis]??0m;
        return (Along("R"),Along("U"),Along("F"));
    }

    /// <summary>部品の項目をすべて入れ替える。部品がなければ足す。ほかの部品には触らない。</summary>
    public static string ReplaceMembers(Document Doc,string Id,string Type,JsonObject Members){
        ArgumentException.ThrowIfNullOrWhiteSpace(Type);
        ArgumentNullException.ThrowIfNull(Members);
        var Scene=Parse(Doc);
        var Node=Find(Scene,Id);
        Merge(Node,Type,Members,Replace:true);
        return Format(Scene);
    }

    /// <summary>
    /// 道具で作った物を置く。<paramref name="IsSame"/> に当たる物が既にあれば増やさず、<paramref name="Updated"/> が返す項目だけを書き換えて、
    /// 場所、大きさ、人が変えたほかの値を残す。なければ <paramref name="Made"/> をシーンの一番上に足す。
    /// </summary>
    public static (string Text,string Id) PlaceOrMerge(Document Doc,Func<JsonObject,bool> IsSame,SceneGeneratedNode Made,Func<JsonObject,IReadOnlyList<JsonObject>> Updated){
        ArgumentNullException.ThrowIfNull(IsSame);
        ArgumentNullException.ThrowIfNull(Made);
        ArgumentNullException.ThrowIfNull(Updated);
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Node=Walk(Root).Select(static Entry=>Entry.Node).FirstOrDefault(IsSame);
        if(Node==null){
            Node=NewNode(Made.Name);
            Node["components"]=new JsonArray([..Made.Components.Select(static Part=>Part.DeepClone())]);
            ChildrenOf(Root).Add((JsonNode)Node);
        }else{
            foreach(var Part in Updated(Node)){Merge(Node,(string)Part["type"]!,Part["members"]!.AsObject());}
        }
        return (Format(Scene),(string)Node["id"]!);
    }

    /// <summary>シーンの物の部品のうち、<paramref name="Type"/> の項目。なければ null。</summary>
    public static JsonObject? MembersOf(JsonObject Node,string Type){
        ArgumentNullException.ThrowIfNull(Node);
        var Part=(Node["components"] as JsonArray??[]).OfType<JsonObject>().FirstOrDefault(Entry=>(string?)Entry["type"]==Type);
        if(Part==null){return null;}
        // 値のない部品でも、返した入れ物への書き込みがシーンに残るようにする。
        return (Part["members"]??=new JsonObject()).AsObject();
    }

    private static void Merge(JsonObject Node,string Type,JsonObject Members,bool Replace=false){
        if(Node["components"] is not JsonArray Components){
            Components=[];
            Node["components"]=Components;
        }
        var Part=Components.OfType<JsonObject>().FirstOrDefault(Entry=>(string?)Entry["type"]==Type);
        if(Part==null){
            Components.Add((JsonNode)Component(Type,Members.DeepClone().AsObject()));
            return;
        }
        if(Replace||Part["members"] is not JsonObject Written){
            Written=[];
            Part["members"]=Written;
        }
        foreach(var (Name,Value) in Members){Written[Name]=Value?.DeepClone();}
    }
}
