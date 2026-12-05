using System.Text.Json;
using System.Text.Json.Nodes;
namespace AIGameEngine.Authoring;
public sealed record SceneEntry(string Id,string?Parent,string Name);
public sealed record SceneMemberEdit(string Component,string Member,JsonNode?Before,JsonNode?After);
public static partial class SceneEditing{
    private const string StaticMeshType="AIGameEngine.Runtime.Windows.StaticMesh";
    private const string StaticMeshColliderType="AIGameEngine.Runtime.Physics.StaticMeshCollider";
    private const string PrimitiveColliderType="AIGameEngine.Runtime.Physics.Collider";
    public static(string Text,string Id)AddGeneratedBox(Document Doc,string Name,GeometryBoxRule Size,decimal R,decimal U,decimal F){
        if(Size.R<=0||Size.U<=0||Size.F<=0){throw new ArgumentOutOfRangeException(nameof(Size),"寸法は正の値が必要です。");}
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Children=(Root["children"]??=new JsonArray()).AsArray();
        var Id=Guid.NewGuid().ToString();
        var Shape=new JsonObject{
            ["id"]=Guid.NewGuid().ToString(),["name"]="Box Geometry",["children"]=new JsonArray(),
            ["components"]=new JsonArray(
                Component("AIGameEngine.Entities.Transform",new(){
                    ["Scale"]=new JsonObject{["R"]=Size.R,["U"]=Size.U,["F"]=Size.F}
                }),
                Component("AIGameEngine.Runtime.Windows.PrimitiveMesh",new(){["Type"]="Box"}))
        };
        Children.Add((JsonNode)new JsonObject{
            ["id"]=Id,["name"]=Name,["children"]=new JsonArray(Shape),
            ["components"]=new JsonArray(Component("AIGameEngine.Entities.Transform",new(){
                ["Position"]=new JsonObject{["R"]=R,["U"]=U,["F"]=F}
            }))
        });
        return(Format(Scene),Id);
    }
    public static string ApplyImportedAsset(Document Doc,string Id,Func<string,string>Resolve,bool Animation,string AnimationSlot="Idle"){
        if(Animation&&!ComponentForms.LocomotionSlots.Any(Slot=>Slot.Member==AnimationSlot)){
            throw new ArgumentException("不明なアニメーション設定欄です。",nameof(AnimationSlot));
        }
        var Scene=Parse(Doc);
        var Node=Find(Scene,Id);
        var Components=(Node["components"]as JsonArray??[]).OfType<JsonObject>().ToArray();
        var Mesh=Components.FirstOrDefault(C=>(string?)C["type"]=="AIGameEngine.Runtime.Animation.SkeletalMesh"||
            (!Animation&&(string?)C["type"]=="AIGameEngine.Runtime.Windows.StaticMesh"));
        if((string?)Mesh?["members"]?["AssetPath"]is not{Length:>0}Path){
            string 選んだ値;
            if(Animation){
                選んだ値="選択中の Entity にスケルタルメッシュが必要です。";
            }else{
                選んだ値="選択中の Entity にメッシュが必要です。";
            }
            throw new InvalidOperationException(選んだ値);
        }
        if(Animation){
            var Motion=Components.FirstOrDefault(C=>(string?)C["type"]==ComponentForms.LocomotionType);
            if(Motion==null){
                var Clip=Resolve(Path);
                var Members=new JsonObject();
                foreach(var Slot in ComponentForms.LocomotionSlots.Where(Slot=>Slot.Required)){
                    Members[Slot.Member]=Clip;
                }
                Members[AnimationSlot]=Clip;
                Node["components"]!.AsArray().Add((JsonNode)Component(ComponentForms.LocomotionType,Members));
            }else{
                if(Motion["members"]is not JsonObject MotionMembers){
                    throw new InvalidOperationException("この Entity のアニメーション設定を読み取れません。");
                }
                MotionMembers[AnimationSlot]=Resolve(Path);
            }
        }else{Mesh!["members"]!["AssetPath"]=Resolve(Path);}
        return Format(Scene);
    }
    public static(string Text,string Id)AddImportedMesh(Document Doc,string Name,string AssetPath,bool HasSkin,
        decimal Right,decimal Up,decimal Forward){
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Children=(Root["children"]??=new JsonArray()).AsArray();
        var Id=Guid.NewGuid().ToString();
        string 選んだ値;
        if(HasSkin){
            選んだ値="AIGameEngine.Runtime.Animation.SkeletalMesh";
        }else{
            選んだ値="AIGameEngine.Runtime.Windows.StaticMesh";
        }
        Children.Add((JsonNode)new JsonObject{
            ["id"]=Id,["name"]=Name,["children"]=new JsonArray(),
            ["components"]=new JsonArray(
                Component("AIGameEngine.Entities.Transform",new(){
                    ["Position"]=new JsonObject{["R"]=Right,["U"]=Up,["F"]=Forward}
                }),
                Component(選んだ値,
                    new(){["AssetPath"]=AssetPath}))
        });
        return(Format(Scene),Id);
    }
    public static(string Text,string Id)AddFloor(Document Doc){
        return AddBox(Doc,"Floor",-0.1m,4m,0.2m,4m);
    }
    public static(string Text,string Id)AddWall(Document Doc,decimal Right=0,decimal Up=0,decimal Forward=0){
        return AddBox(Doc,"Wall",Up+1m,4m,2m,0.25m,WithCollider:true,PositionR:Right,PositionF:Forward);
    }
    private static(string Text,string Id)AddBox(Document Doc,string Name,decimal Height,decimal Right,decimal Up,decimal Forward,bool WithCollider=false,decimal PositionR=0,decimal PositionF=0){
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Children=(Root["children"]??=new JsonArray()).AsArray();
        var Id=Guid.NewGuid().ToString();
        var Components=new JsonArray(
                Component("AIGameEngine.Entities.Transform",new(){
                    ["Position"]=new JsonObject{["R"]=PositionR,["U"]=Height,["F"]=PositionF},
                    ["Scale"]=new JsonObject{["R"]=Right,["U"]=Up,["F"]=Forward}
                }),
                Component("AIGameEngine.Runtime.Windows.PrimitiveMesh",new(){["Type"]="Box"}));
        if(WithCollider){
            Components.Add((JsonNode)Component(PrimitiveColliderType,new(){
                ["Shape"]="Box",["IsTrigger"]=false,
                ["HalfExtents"]=new JsonObject{["R"]=Right/2,["U"]=Up/2,["F"]=Forward/2}
            }));
        }
        Children.Add((JsonNode)new JsonObject{
            ["id"]=Id,["name"]=Name,["components"]=Components,
            ["children"]=new JsonArray()
        });
        return(Format(Scene),Id);
    }
    public static(string Text,string Id)AddParticleBurst(Document Doc){
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Children=(Root["children"]??=new JsonArray()).AsArray();
        var Id=Guid.NewGuid().ToString();
        Children.Add((JsonNode)new JsonObject{
            ["id"]=Id,
            ["name"]="Particle Burst",
            ["components"]=new JsonArray(
                Component("AIGameEngine.Entities.Transform",new(){
                    ["Position"]=new JsonObject{["R"]=0,["U"]=1,["F"]=0}
                }),
                Component(ComponentForms.ParticleBurstType,new(){["Count"]=8,["Speed"]=2,["StartScale"]=0.15})),
            ["children"]=new JsonArray()
        });
        return(Format(Scene),Id);
    }
    public static string AddBoxCollider(Document Doc,string Id){
        var Scene=Parse(Doc);
        var Node=Find(Scene,Id);
        var Components=(Node["components"]??=new JsonArray()).AsArray();
        if(Components.OfType<JsonObject>().Any(C=>(string?)C["type"]is PrimitiveColliderType or StaticMeshColliderType)){
            throw new InvalidOperationException("このノードには衝突形状がすでにあります。");
        }
        Components.Add((JsonNode)Component(PrimitiveColliderType,new(){
            ["Shape"]="Box",
            ["HalfExtents"]=new JsonObject{["R"]=0.5,["U"]=0.5,["F"]=0.5},
            ["IsTrigger"]=false
        }));
        return Format(Scene);
    }
    public static bool CanSetCollisionMesh(JsonObject Node)=>Node["components"]is JsonArray Components
        &&Components.OfType<JsonObject>().Any(C=>(string?)C["type"]==StaticMeshType
            &&(string?)C["members"]?["AssetPath"]is{Length:>0})
        &&!Components.OfType<JsonObject>().Any(C=>(string?)C["type"]==PrimitiveColliderType);
    public static JsonObject?StaticMeshColliderMembers(JsonObject Node)=>
        (Node["components"]as JsonArray)?.OfType<JsonObject>()
            .FirstOrDefault(C=>(string?)C["type"]==StaticMeshColliderType)?["members"]as JsonObject;
    public static bool IsCollisionMeshAssetPath(string PathName)=>PathName.StartsWith("Assets/",StringComparison.Ordinal)
        &&!PathName.Split('/').Any(Segment=>Segment is""or"."or".."
            ||Segment.IndexOfAny(['\\',':','<','>','"','|','?','*'])>=0||Segment.Any(char.IsControl))
        &&(PathName.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)||PathName.EndsWith(".gltf",StringComparison.OrdinalIgnoreCase));
    public static string SetCollisionMesh(Document Doc,string Id,string AssetPath){
        if(AssetPath!=""&&!IsCollisionMeshAssetPath(AssetPath)){
            throw new InvalidDataException("Assets 以下にある GLB または glTF を指定してください。");
        }
        var Scene=Parse(Doc);
        var Node=Find(Scene,Id);
        if(!CanSetCollisionMesh(Node)){throw new InvalidOperationException("静的メッシュがあり、ボックスなどの Collider がない Entity を選んでください。");}
        var Components=Node["components"]!.AsArray();
        if(AssetPath!=""&&AssetPath!=ImpactFractureModelPath(Node)&&
            Components.OfType<JsonObject>().Any(Part=>(string?)Part["type"]==ImpactFractureType)){
            throw new InvalidOperationException("衝突破壊を使うモデルでは、表示と同じメッシュを衝突形状に指定してください。");
        }
        var Collider=Components.OfType<JsonObject>().FirstOrDefault(C=>(string?)C["type"]==StaticMeshColliderType);
        if(Collider==null){
            if(AssetPath==""){throw new InvalidOperationException("描画メッシュを使うには、先に衝突メッシュを設定してください。");}
            Components.Add((JsonNode)Component(StaticMeshColliderType,new(){["CollisionMeshPath"]=AssetPath}));
        }else{
            (Collider["members"]??=new JsonObject())["CollisionMeshPath"]=AssetPath;
        }
        return Format(Scene);
    }
    private static JsonObject Component(string Type,JsonObject Members)=>new(){["type"]=Type,["members"]=Members};
    private static string Format(JsonObject Scene)=>Scene.ToJsonString(new JsonSerializerOptions{WriteIndented=true})+Environment.NewLine;
    internal static IEnumerable<(JsonObject Node,string?Parent)>Walk(JsonObject Node,string?Parent=null){
        yield return(Node,Parent);
        if(Node["children"]is JsonArray Children){
            string?Id;
            if(Node["id"]is JsonValue Value&&Value.TryGetValue<string>(out var Key)){
                Id=Key;
            }else{
                Id=null;
            }
            foreach(var Child in Children.OfType<JsonObject>()){
                foreach(var Entry in Walk(Child,Id)){yield return Entry;}
            }
        }
    }
    private static JsonObject Parse(Document Doc){
        if(JsonNode.Parse(Doc.Text)is not JsonObject Scene||Scene["root"]is not JsonObject){throw new InvalidDataException("有効なシーンが必要です。");}
        return Scene;
    }
    public static SceneEntry[]Outline(Document Doc)=>Walk(Parse(Doc)["root"]!.AsObject())
        .Select(e=>new SceneEntry((string)e.Node["id"]!,e.Parent,(string?)e.Node["name"]??"")).ToArray();
    public static void ValidateEntityIds(Document Doc){
        var Ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var(Node,_)in Walk(Parse(Doc)["root"]!.AsObject())){
            if(Node["id"]is not JsonValue Value||!Value.TryGetValue<string>(out var Id)||string.IsNullOrWhiteSpace(Id)){
                throw new InvalidDataException(Doc.Path+" に有効な Entity ID がないノードがあります。");
            }
            if(!Ids.Add(Id)){throw new InvalidDataException(Doc.Path+" で Entity ID が重複しています。 "+Id);}
        }
    }
    public static JsonObject Inspect(Document Doc,string Id){
        return Find(Parse(Doc),Id);
    }
    public static string SetTransform(Document Doc,string Id,string Member,JsonElement Value){
        if(Member is not("Position"or"Rotation"or"Scale")){throw new ArgumentException("不明な Transform プロパティです。",nameof(Member));}
        var Scene=Parse(Doc);
        var Transform=Find(Scene,Id)["components"]!.AsArray().OfType<JsonObject>()
            .Single(C=>(string?)C["type"]=="AIGameEngine.Entities.Transform");
        var Members=(Transform["members"]??=new JsonObject()).AsObject();
        Members[Member]=JsonNode.Parse(Value.GetRawText());
        return Format(Scene);
    }
    /// <summary>
    /// コンポーネントのメンバーを変更する。現在の値が <see cref="SceneMemberEdit.Before"/> と異なれば <see cref="IOException"/> を投げる。
    /// シーンに書かれていないメンバーは値が null とみなし、<c>Before</c> が null なら追加する（部品の既定値を上書きする場合）。
    /// </summary>
    public static string EditMembers(Document Doc,string Id,IEnumerable<SceneMemberEdit>Edits){
        var Scene=Parse(Doc);
        var Components=Find(Scene,Id)["components"]!.AsArray().OfType<JsonObject>().ToDictionary(C=>C["type"]!.GetValue<string>());
        foreach(var Edit in Edits){
            if(!Components.TryGetValue(Edit.Component,out var C)){
                throw new IOException(Edit.Component+"."+Edit.Member+" はシーン編集で変更されています。");
            }
            var Members=C["members"]as JsonObject;
            if(Members==null&&C["members"]==null){
                Members=new JsonObject();
                C["members"]=Members;
            }
            JsonNode?Value=null;
            var Present=Members!=null&&Members.TryGetPropertyValue(Edit.Member,out Value);
            if(Members==null||!JsonNode.DeepEquals(Value,Edit.Before)){
                throw new IOException(Edit.Component+"."+Edit.Member+" はシーン編集で変更されています。");
            }
            if(!Present&&Edit.After==null){continue;}
            if(Edit.Component==ComponentForms.LocomotionType){
                ComponentForms.LocomotionPlaybackFields.FirstOrDefault(Field=>Field.Member==Edit.Member)?.Validate(Edit.After);
            }
            if(Edit.Component==ImpactFractureType&&Edit.Member=="BreakDepth"&&Edit.After is not null&&
                (Edit.After is not JsonValue Depth||!Depth.TryGetValue<int>(out var Steps)||Steps<1||Steps>MaximumImpactBreakDepth)){
                throw new InvalidDataException($"破壊段数は1から{MaximumImpactBreakDepth}の整数を入力してください。");
            }
            Members[Edit.Member]=Edit.After?.DeepClone();
        }
        return Format(Scene);
    }
    private static JsonObject Find(JsonObject Scene,string Id)=>Walk(Scene["root"]!.AsObject()).Single(e=>(string?)e.Node["id"]==Id).Node;
}
