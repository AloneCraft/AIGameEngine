using System.Text.Json;
using System.Text.Json.Nodes;
namespace AIGameEngine.Authoring;
public sealed record SceneEntry(string Id,string? Parent,string Name);
/// <param name="Remove">真なら値を取り除き、C# の既定値に戻す。</param>
public sealed record SceneMemberEdit(string Component,string Member,JsonNode? Before,JsonNode? After,bool Remove=false);
public static partial class SceneEditing {
    public static (string Text,string Id) AddGeneratedBox(Document Doc,string Name,GeometryBoxRule Size,decimal R,decimal U,decimal F){
        if(Size.R<=0||Size.U<=0||Size.F<=0){throw new ArgumentOutOfRangeException(nameof(Size),"寸法は正の値が必要です。");}
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Children=(Root["children"]??=new JsonArray()).AsArray();
        var Id=Guid.NewGuid().ToString();
        var Shape=new JsonObject{
            ["id"]=Guid.NewGuid().ToString(),["name"]="Box Geometry",["children"]=new JsonArray(),
            ["components"]=new JsonArray(
                Component("CSharpGameEngine.Entities.Transform",new(){
                    ["Scale"]=new JsonObject{["R"]=Size.R,["U"]=Size.U,["F"]=Size.F}
                }),
                Component("CSharpGameEngine.Runtime.Windows.PrimitiveMesh",new(){["Type"]="Box"}))
        };
        Children.Add((JsonNode)new JsonObject{
            ["id"]=Id,["name"]=Name,["children"]=new JsonArray(Shape),
            ["components"]=new JsonArray(Component("CSharpGameEngine.Entities.Transform",new(){
                ["Position"]=new JsonObject{["R"]=R,["U"]=U,["F"]=F}
            }))
        });
        return (Format(Scene),Id);
    }

    public static string ApplyImportedAsset(Document Doc,string Id,Func<string,string> Resolve,bool Animation){
        var Scene=Parse(Doc);
        var Node=Find(Scene,Id);
        var Components=(Node["components"] as JsonArray??[]).OfType<JsonObject>().ToArray();
        var Mesh=Components.FirstOrDefault(C=>(string?)C["type"]=="CSharpGameEngine.Runtime.Animation.SkeletalMesh"||
            (!Animation&&(string?)C["type"]=="CSharpGameEngine.Runtime.Windows.StaticMesh"));
        if((string?)Mesh?["members"]?["AssetPath"] is not {Length:>0} Path){
            throw new InvalidOperationException(Animation?"選択中の Entity にスケルタルメッシュが必要です。":"選択中の Entity にメッシュが必要です。");
        }
        if(Animation){
            var Motion=Components.FirstOrDefault(C=>(string?)C["type"]=="CSharpGameEngine.Runtime.Animation.Locomotion");
            if(Motion==null){
                var Clip=Resolve(Path);
                Node["components"]!.AsArray().Add((JsonNode)Component("CSharpGameEngine.Runtime.Animation.Locomotion",new(){
                    ["Idle"]=Clip,["Walk"]=Clip,["Jog"]=Clip,["Jump"]=Clip,["Fall"]=Clip,["Land"]=Clip
                }));
            }else{
                if(Motion["members"] is not JsonObject MotionMembers||
                    new[]{"Walk","Jog","Jump","Fall","Land"}.Any(Name=>string.IsNullOrWhiteSpace((string?)MotionMembers[Name]))){
                    throw new InvalidOperationException("この Entity の Locomotion に未設定の動作があります。");
                }
                MotionMembers["Idle"]=Resolve(Path);
            }
        }else{Mesh!["members"]!["AssetPath"]=Resolve(Path);}
        return Format(Scene);
    }

    public static (string Text,string Id) AddImportedMesh(Document Doc,string Name,string AssetPath,bool HasSkin,
        decimal Right,decimal Up,decimal Forward){
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Children=(Root["children"]??=new JsonArray()).AsArray();
        var Id=Guid.NewGuid().ToString();
        Children.Add((JsonNode)new JsonObject{
            ["id"]=Id,["name"]=Name,["children"]=new JsonArray(),
            ["components"]=new JsonArray(
                Component("CSharpGameEngine.Entities.Transform",new(){
                    ["Position"]=new JsonObject{["R"]=Right,["U"]=Up,["F"]=Forward}
                }),
                Component(HasSkin?"CSharpGameEngine.Runtime.Animation.SkeletalMesh":"CSharpGameEngine.Runtime.Windows.StaticMesh",
                    new(){["AssetPath"]=AssetPath}))
        });
        return (Format(Scene),Id);
    }
    public static (string Text,string Id) AddFloor(Document Doc){
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Children=(Root["children"]??=new JsonArray()).AsArray();
        var Id=Guid.NewGuid().ToString();
        Children.Add((JsonNode)new JsonObject{
            ["id"]=Id,
            ["name"]="Floor",
            ["components"]=new JsonArray(
                Component("CSharpGameEngine.Entities.Transform",new(){
                    ["Position"]=new JsonObject{["R"]=0,["U"]=-0.1,["F"]=0},
                    ["Scale"]=new JsonObject{["R"]=4,["U"]=0.2,["F"]=4}
                }),
                Component("CSharpGameEngine.Runtime.Windows.PrimitiveMesh",new(){["Type"]="Box"})),
            ["children"]=new JsonArray()
        });
        return (Format(Scene),Id);
    }

    public static string AddBoxCollider(Document Doc,string Id){
        var Scene=Parse(Doc);
        var Node=Find(Scene,Id);
        var Components=(Node["components"]??=new JsonArray()).AsArray();
        const string Type="CSharpGameEngine.Runtime.Physics.Collider";
        if(Components.OfType<JsonObject>().Any(C=>(string?)C["type"] is Type or "CSharpGameEngine.Runtime.Physics.StaticMeshCollider")){
            throw new InvalidOperationException("このノードには衝突形状がすでにあります。");
        }
        Components.Add((JsonNode)Component(Type,new(){
            ["Shape"]="Box",
            ["HalfExtents"]=new JsonObject{["R"]=0.5,["U"]=0.5,["F"]=0.5},
            ["IsTrigger"]=false
        }));
        return Format(Scene);
    }

    private static JsonObject Component(string Type,JsonObject Members)=>new(){["type"]=Type,["members"]=Members};
    private static string Format(JsonObject Scene)=>Scene.ToJsonString(new JsonSerializerOptions{WriteIndented=true})+Environment.NewLine;
    internal static IEnumerable<(JsonObject Node,string? Parent)> Walk(JsonObject Node,string? Parent=null){
        yield return (Node,Parent);
        if(Node["children"] is JsonArray Children){
            var Id=Node["id"] is JsonValue Value&&Value.TryGetValue<string>(out var Key)?Key:null;
            foreach(var Child in Children.OfType<JsonObject>()){
                foreach(var Entry in Walk(Child,Id)){yield return Entry;}
            }
        }
    }
    private static JsonObject Parse(Document Doc){
        if(JsonNode.Parse(Doc.Text) is not JsonObject Scene||Scene["root"] is not JsonObject){throw new InvalidDataException("有効なシーンが必要です。");}
        return Scene;
    }
    public static SceneEntry[] Outline(Document Doc)=>Walk(Parse(Doc)["root"]!.AsObject())
        .Select(e=>new SceneEntry((string)e.Node["id"]!,e.Parent,(string?)e.Node["name"]??"")).ToArray();
    /// <summary>各ノードが持つ部品の C# の型名。一覧で種類を見分けるために使う。</summary>
    public static IReadOnlyDictionary<string,string[]> ComponentTypes(Document Doc)=>Walk(Parse(Doc)["root"]!.AsObject())
        .ToDictionary(e=>(string)e.Node["id"]!,e=>(e.Node["components"] as JsonArray??[]).OfType<JsonObject>()
            .Select(C=>(string?)C["type"]??"").ToArray(),StringComparer.Ordinal);
    /// <summary>物の名前を変える。物の区別と参照は <c>id</c> で行うため、名前は重複してよい。</summary>
    public static string RenameNode(Document Doc,string Id,string Name){
        if(string.IsNullOrWhiteSpace(Name)){throw new ArgumentException("名前を入力してください。",nameof(Name));}
        var Scene=Parse(Doc);
        var Node=Find(Scene,Id);
        if((string?)Node["name"]==Name){return Doc.Text;}
        Node["name"]=Name;
        return Format(Scene);
    }
    public static void ValidateEntityIds(Document Doc){
        var Ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var (Node,_) in Walk(Parse(Doc)["root"]!.AsObject())){
            if(Node["id"] is not JsonValue Value||!Value.TryGetValue<string>(out var Id)||string.IsNullOrWhiteSpace(Id)){
                throw new InvalidDataException(Doc.Path+" に有効な Entity ID がないノードがあります。");
            }
            if(!Ids.Add(Id)){throw new InvalidDataException(Doc.Path+" で Entity ID が重複しています。 "+Id);}
        }
    }
    public static JsonObject Inspect(Document Doc,string Id){
        return Find(Parse(Doc),Id);
    }
    public static string SetTransform(Document Doc,string Id,string Member,JsonElement Value){
        if(Member is not ("Position" or "Rotation" or "Scale")){throw new ArgumentException("不明な Transform プロパティです。",nameof(Member));}
        var Scene=Parse(Doc);
        const string Type="CSharpGameEngine.Entities.Transform";
        var Node=Find(Scene,Id);
        // 置いた場面では、置き方を書いていないことがある。
        if(Node["scene"]!=null&&Node["components"]==null){Node["components"]=new JsonArray();}
        var Components=Node["components"]!.AsArray();
        if(Node["scene"]!=null&&!Components.OfType<JsonObject>().Any(C=>(string?)C["type"]==Type)){Components.Add((JsonNode)Component(Type,new()));}
        var Transform=Components.OfType<JsonObject>().Single(C=>(string?)C["type"]==Type);
        var Members=(Transform["members"]??=new JsonObject()).AsObject();
        Members[Member]=JsonNode.Parse(Value.GetRawText());
        return Format(Scene);
    }
    /// <summary>
    /// コンポーネントのメンバーを変更する。現在の値が <see cref="SceneMemberEdit.Before"/> と異なれば <see cref="IOException"/> を投げる。
    /// シーンに書かれていないメンバーは値が null とみなし、<c>Before</c> が null なら追加する（部品の既定値を上書きする場合）。
    /// </summary>
    public static string EditMembers(Document Doc,string Id,IEnumerable<SceneMemberEdit> Edits){
        var Scene=Parse(Doc);
        var Components=(Find(Scene,Id)["components"] as JsonArray??[]).OfType<JsonObject>().ToDictionary(C=>C["type"]!.GetValue<string>());
        foreach(var Edit in Edits){
            if(!Components.TryGetValue(Edit.Component,out var C)){
                throw new IOException(Edit.Component+"."+Edit.Member+" はシーン編集で変更されています。");
            }
            var Members=C["members"] as JsonObject;
            if(Members==null&&C["members"]==null){
                Members=new JsonObject();
                C["members"]=Members;
            }
            JsonNode? Value=null;
            var Present=Members!=null&&Members.TryGetPropertyValue(Edit.Member,out Value);
            if(Members==null||!JsonNode.DeepEquals(Value,Edit.Before)){
                throw new IOException(Edit.Component+"."+Edit.Member+" はシーン編集で変更されています。");
            }
            if(Edit.Remove){
                Members.Remove(Edit.Member);
                continue;
            }
            if(!Present&&Edit.After==null){continue;}
            Members[Edit.Member]=Edit.After?.DeepClone();
        }
        return Format(Scene);
    }
    private static JsonObject Find(JsonObject Scene,string Id)=>Walk(Scene["root"]!.AsObject()).Single(e=>(string?)e.Node["id"]==Id).Node;
}
