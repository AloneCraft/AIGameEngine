using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <summary>物と部品の追加、削除、複製、付け替え。画面の操作だけで場面を作るために使う。</summary>
public static partial class SceneEditing{
    private const string TransformType="AIGameEngine.Entities.Transform";

    /// <summary>位置だけを持つ、空の場面を作る。</summary>
    public static string NewScene(string Namespace,string ClassName){
        ArgumentException.ThrowIfNullOrWhiteSpace(Namespace);
        ArgumentException.ThrowIfNullOrWhiteSpace(ClassName);
        return Format(new JsonObject{
            ["$schema"]="../.cge/scene.schema.json",
            ["schemaVersion"]=3,
            ["namespace"]=Namespace,
            ["className"]=ClassName,
            ["root"]=NewNode(ClassName)
        });
    }

    public static (string Text,string Id) AddNode(Document Doc,string ParentId,string Name){
        ArgumentException.ThrowIfNullOrWhiteSpace(Name);
        var Scene=Parse(Doc);
        var Node=NewNode(Name);
        ChildrenOf(Find(Scene,ParentId)).Add((JsonNode)Node);
        return (Format(Scene),(string)Node["id"]!);
    }

    /// <summary>物を、子ごと取り除く。一番上の物は取り除けない。</summary>
    public static string RemoveNode(Document Doc,string Id){
        var Scene=Parse(Doc);
        var Node=Find(Scene,Id);
        if(Node.Parent is not JsonArray Siblings){throw new InvalidOperationException(T("一番上の物は削除できません。","The root object cannot be deleted.","No se puede borrar el objeto raíz.","无法删除最顶层对象。","맨 위 항목은 삭제할 수 없습니다."));}
        Siblings.Remove(Node);
        return Format(Scene);
    }

    /// <summary>物を子ごと複製し、同じ親の下の直後へ置く。複製の中を指す参照は、複製した側へ付け替える。</summary>
    public static (string Text,string Id) DuplicateNode(Document Doc,string Id){
        var Scene=Parse(Doc);
        var Node=Find(Scene,Id);
        if(Node.Parent is not JsonArray Siblings){throw new InvalidOperationException(T("一番上の物は複製できません。","The root object cannot be duplicated.","No se puede duplicar el objeto raíz.","无法复制最顶层对象。","맨 위 항목은 복제할 수 없습니다."));}
        var Copy=Node.DeepClone().AsObject();
        var Ids=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var (Item,_) in Walk(Copy)){
            var Old=(string)Item["id"]!;
            Ids[Old]=Guid.NewGuid().ToString();
            Item["id"]=Ids[Old];
        }
        foreach(var (Item,_) in Walk(Copy)){
            if(Item["components"] is JsonArray Components){Repoint(Components,Ids);}
        }
        Siblings.Insert(Siblings.IndexOf(Node)+1,(JsonNode)Copy);
        return (Format(Scene),(string)Copy["id"]!);
    }

    /// <summary>物を、別の物の子へ移す。自分や自分の子の下へは移せない。</summary>
    public static string MoveNode(Document Doc,string Id,string ParentId){
        var Scene=Parse(Doc);
        var Node=Find(Scene,Id);
        if(Node.Parent is not JsonArray Siblings){throw new InvalidOperationException(T("一番上の物は移せません。","The root object cannot be moved.","No se puede mover el objeto raíz.","无法移动最顶层对象。","맨 위 항목은 옮길 수 없습니다."));}
        if(Walk(Node).Any(Entry=>(string?)Entry.Node["id"]==ParentId)){
            throw new InvalidOperationException(T("自分や自分の子の下へは移せません。","Cannot move it under itself or its children.","No se puede mover dentro de sí mismo o de sus hijos.","无法移到自身或其子级之下。","자신이나 자식 아래로는 옮길 수 없습니다."));
        }
        var Parent=Find(Scene,ParentId);
        Siblings.Remove(Node);
        ChildrenOf(Parent).Add((JsonNode)Node);
        return Format(Scene);
    }

    /// <summary>部品を足す。値は書かず、C# の既定値を使う。同じ部品は 1 つの物に 1 つだけ。</summary>
    public static string AddComponent(Document Doc,string Id,string Type){
        ArgumentException.ThrowIfNullOrWhiteSpace(Type);
        var Scene=Parse(Doc);
        var Node=Find(Scene,Id);
        var Components=(Node["components"]??=new JsonArray()).AsArray();
        if(Components.OfType<JsonObject>().Any(C=>(string?)C["type"]==Type)){
            throw new InvalidOperationException(T("この物には、その部品がすでにあります。","This object already has that component.","Este objeto ya tiene ese componente.","此对象已有该组件。","이것에는 그 부품이 이미 있습니다."));
        }
        Components.Add((JsonNode)Component(Type,new()));
        return Format(Scene);
    }

    /// <summary>部品を外す。位置の部品も外せる。まとめ役の物は位置を持たなくてよい。</summary>
    public static string RemoveComponent(Document Doc,string Id,string Type){
        var Scene=Parse(Doc);
        var Components=Find(Scene,Id)["components"] as JsonArray;
        var Target=Components?.OfType<JsonObject>().FirstOrDefault(C=>(string?)C["type"]==Type)
            ??throw new InvalidOperationException(T("この物には、その部品がありません。","This object does not have that component.","Este objeto no tiene ese componente.","此对象没有该组件。","이것에는 그 부품이 없습니다."));
        Components!.Remove(Target);
        return Format(Scene);
    }

    /// <summary>ゲームの開始時に読み込む順を指定する。null なら指定を消す。</summary>
    public static string SetStartupOrder(Document Doc,int? Order){
        var Scene=Parse(Doc);
        if(Order is {} Value){Scene["startupOrder"]=Value;}
        else{Scene.Remove("startupOrder");}
        return Format(Scene);
    }

    private static JsonObject NewNode(string Name)=>new(){
        ["id"]=Guid.NewGuid().ToString(),
        ["name"]=Name,
        ["components"]=new JsonArray(Component(TransformType,new())),
        ["children"]=new JsonArray()
    };
    private static JsonArray ChildrenOf(JsonObject Node)=>(Node["children"]??=new JsonArray()).AsArray();
    private static void Repoint(JsonNode Value,IReadOnlyDictionary<string,string> Ids){
        if(Value is JsonObject Object){
            foreach(var Key in Object.Select(Pair=>Pair.Key).ToArray()){
                if(Object[Key] is JsonValue Text&&Text.TryGetValue<string>(out var Old)&&Ids.TryGetValue(Old,out var New)){
                    Object[Key]=New;
                }else{
                    if(Object[Key] is {} Child){Repoint(Child,Ids);}
                }
            }
        }else{
            if(Value is JsonArray Array){
                for(var Index=0;Index<Array.Count;Index++){
                    if(Array[Index] is JsonValue Text&&Text.TryGetValue<string>(out var Old)&&Ids.TryGetValue(Old,out var New)){
                        Array[Index]=New;
                    }else{
                        if(Array[Index] is {} Child){Repoint(Child,Ids);}
                    }
                }
            }
        }
    }
}
