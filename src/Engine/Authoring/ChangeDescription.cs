using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

public static class ChangeDescription{
    public static bool IsScene(string Path)=>Path.EndsWith(".json",StringComparison.OrdinalIgnoreCase)
        &&Path.Replace((char)92,'/').Split('/').SkipLast(1).Contains("Scenes",StringComparer.OrdinalIgnoreCase);

    public static string Describe(Document Before,string After){
        var Old=Before.Text.ReplaceLineEndings("\n").Split('\n');
        var New=After.ReplaceLineEndings("\n").Split('\n');
        int Start=0;
        while(Start<Old.Length&&Start<New.Length&&Old[Start]==New[Start]){Start++;}
        int End=0;
        while(End<Old.Length-Start&&End<New.Length-Start&&Old[^(End+1)]==New[^(End+1)]){End++;}
        return string.Join("\n",new[]{Before.Path}
            .Concat(DescribeSceneChanges(Before,After))
            .Append(T("差分 · ","Diff · line ","Diferencia · línea ","差异 · 第 ","차이 · ")+(Start+1)+T(" 行目","",""," 行","번째 줄"))
            .Concat(Old.Skip(Start).Take(Old.Length-Start-End).Select(Line=>"− "+Line))
            .Concat(New.Skip(Start).Take(New.Length-Start-End).Select(Line=>"+ "+Line)));
    }

    private static IEnumerable<string> DescribeSceneChanges(Document Before,string After){
        if(Before.Revision=="new"||!IsScene(Before.Path)){yield break;}
        var Old=ReadSceneNodes(Before.Text);
        var New=ReadSceneNodes(After);
        foreach(var (Id,Previous) in Old){
            var Name=NodeName(Previous.Node,Id);
            if(!New.TryGetValue(Id,out var Next)){yield return Name+T(" を削除"," removed"," eliminado"," 已删除"," 삭제");continue;}
            var NextName=NodeName(Next.Node,Id);
            if(Name!=NextName){yield return Name+T(" · 名前  "," · name  "," · nombre  "," · 名称  "," · 이름  ")+Name+" → "+NextName;}
            if(Previous.Parent!=Next.Parent){
                yield return NextName+T(" · 親ノード  "," · parent node  "," · nodo padre  "," · 父节点  "," · 부모 노드  ")+ParentName(Old,Previous.Parent)+" → "+ParentName(New,Next.Parent);
            }
            foreach(var Diff in DescribeComponentChanges(NextName,Previous.Node,Next.Node)){yield return Diff;}
        }
        foreach(var (Id,Next) in New){
            if(!Old.ContainsKey(Id)){yield return NodeName(Next.Node,Id)+T(" を追加"," added"," añadido"," 已添加"," 추가");}
        }
    }

    private static string NodeName(JsonObject Node,string Id)=>
        Node["name"] is JsonValue Value&&Value.TryGetValue<string>(out var Name)?Name:Id;

    private static string ParentName(Dictionary<string,(JsonObject Node,string? Parent)> Nodes,string? Id)=>
        Id==null?T("親なし","no parent","sin padre","无父节点","부모 없음"):Nodes.TryGetValue(Id,out var Parent)?NodeName(Parent.Node,Id):Id;

    private static Dictionary<string,(JsonObject Node,string? Parent)> ReadSceneNodes(string Text){
        var Nodes=new Dictionary<string,(JsonObject Node,string? Parent)>(StringComparer.Ordinal);
        try{
            if(JsonNode.Parse(Text) is JsonObject Scene&&Scene["root"] is JsonObject Root){
                foreach(var (Node,Parent) in SceneEditing.Walk(Root)){
                    if(Node["id"] is JsonValue Value&&Value.TryGetValue<string>(out var Id)){
                        Nodes.TryAdd(Id,(Node,Parent));
                    }
                }
            }
        }catch(System.Text.Json.JsonException){Nodes.Clear();}
        return Nodes;
    }

    private static IEnumerable<string> DescribeComponentChanges(string Name,JsonObject Before,JsonObject After){
        static IEnumerable<JsonObject> Components(JsonObject Node)=>(Node["components"] as JsonArray??[]).OfType<JsonObject>();
        var Old=Components(Before).Where(C=>C["type"]!=null).ToLookup(C=>C["type"]!.ToString());
        var New=Components(After).Where(C=>C["type"]!=null).ToLookup(C=>C["type"]!.ToString());
        foreach(var Type in Old.Select(G=>G.Key).Union(New.Select(G=>G.Key))){
            var Label=Name+" · "+Type.Split('.').Last();
            if(!Old.Contains(Type)){yield return Label+T(" を追加"," added"," añadido"," 已添加"," 추가");continue;}
            if(!New.Contains(Type)){yield return Label+T(" を削除"," removed"," eliminado"," 已删除"," 삭제");continue;}
            var Previous=Old[Type].First()["members"] as JsonObject??new JsonObject();
            var Next=New[Type].First()["members"] as JsonObject??new JsonObject();
            foreach(var Key in Previous.Select(M=>M.Key).Union(Next.Select(M=>M.Key))){
                if(!JsonNode.DeepEquals(Previous[Key],Next[Key])){
                    yield return Label+"."+Key+"  "+(Previous[Key]?.ToJsonString()??T("未設定","not set","sin definir","未设置","미설정"))+" → "+(Next[Key]?.ToJsonString()??T("未設定","not set","sin definir","未设置","미설정"));
                }
            }
        }
    }
}
