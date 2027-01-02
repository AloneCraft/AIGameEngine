using System.Numerics;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>骨付きのキャラクターと、その動き・表情・衣装・揺れ物を、標準の部品でシーンに置く。</summary>
public static class DccCharacterScene{
    private const string MeshType="AIGameEngine.Runtime.Animation.SkeletalMesh";
    private const string MaterialsType="AIGameEngine.Runtime.Windows.MeshMaterials";
    private const string HairType="AIGameEngine.Runtime.Windows.Hair";
    private const string OwnMaterial="_clothes.material.json";

    /// <summary>骨付きのモデルだけを置く。</summary>
    public static (string Text,string Id) PlaceModel(Document Doc,string ModelPath)=>Put(Doc,ModelPath,[],[],[],[]);

    /// <summary>動きを付ける。同じモデルの物がシーンにあれば、その物に付ける。</summary>
    public static (string Text,string Id) PlaceMotion(Document Doc,DccLocomotionGraph Graph,string ModelPath,string MotionPath,float StrideScale){
        ArgumentNullException.ThrowIfNull(Graph);
        var Actions=new JsonObject{
            ["Motions"]=MotionPath,["Ground"]=Graph.GroundMaterialTag,["FootstepVolume"]=Number(Graph.FootstepVolume),
            ["WalkSpeed"]=Number(DccLocomotionPreviewSession.NaturalSpeed(DccMotionStateKind.Walk)*StrideScale),["RunSpeed"]=Number(DccLocomotionPreviewSession.NaturalSpeed(DccMotionStateKind.Run)*StrideScale)
        };
        foreach(var From in Enum.GetValues<DccMotionStateKind>()){
            foreach(var To in Enum.GetValues<DccMotionStateKind>()){
                if(From!=To){Actions[$"{From}To{To}"]=Number(Graph.GetBlendDuration(From,To));}
            }
        }
        return Put(Doc,ModelPath,[
            SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Animation.AnimationPlayer",new(){["Clip"]=MotionPath+":Idle"}),
            SceneEditing.GeneratedComponent("GameCharacters.CharacterActions",Actions)
        ],[],["AIGameEngine.Runtime.Animation.Locomotion"],[]);
    }

    /// <summary>表情、衣装、髪、布を付ける。使わない物は取り除く。</summary>
    public static (string Text,string Id) PlaceLook(Document Doc,DccCharacterLookRecipe Recipe,DccCharacterModel Model,DccLookFiles Files){
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Files);
        var Body=DccBodyMeasure.Of(Model);
        var Outfit=Recipe.Outfit;
        var Face=Recipe.Expression;
        var Parts=new List<JsonObject>{SceneEditing.GeneratedComponent("GameCharacters.CharacterExpression",new(){
            ["Joy"]=Number(Face.Joy),["Anger"]=Number(Face.Anger),["Sad"]=Number(Face.Sad),["Surprise"]=Number(Face.Surprise),["Blink"]=Number(Face.Blink),["MouthOpen"]=Number(Face.MouthOpen),["AutoBlink"]=Recipe.AutoBlink
        })};
        var Gone=new List<string>();
        var Children=new List<SceneGeneratedNode>();
        foreach(var Expression in DccSampleBody.Expressions){
            var Name=ToolNames.Expression.With(Expression);
            if(Recipe.MorphOf(Expression,Model.MorphNames) is not {} Morph){
                Gone.Add(Name);
                continue;
            }
            Children.Add(new(Name,[SceneEditing.TransformComponent(0,0,0),SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Windows.MorphWeight",new(){["Name"]=Morph}),
                SceneEditing.GeneratedComponent("GameCharacters.ExpressionMorph",new(){["Face"]=Expression})],[]));
        }
        Carry(ToolNames.Headgear.Text,"Head",Files.Headgear);
        Carry(ToolNames.Weapon.Text,"RightHand",Files.Weapon);
        Cloth(ToolNames.Cape.Text,"Cape",Files.Cape,Outfit.PrimaryHex,Layer:1);
        Cloth(ToolNames.Skirt.Text,"Skirt",Files.Skirt,Outfit.AccentHex,Layer:0);
        if(Files.Hair!=null&&Recipe.Chain("Hair") is {} Chain){
            var Place=SceneEditing.TransformComponent(0,0,0);
            Place["members"]!["Position"]=Position(Body.HeadCenter);
            var Hair=DccHairShape.Settings(Chain,Files.Hair);
            Children.Add(Attached(ToolNames.Hair.Text,"Head",new(ToolNames.Strands.Text,[Place,SceneEditing.GeneratedComponent(HairType,new(){
                ["Asset"]=Hair.Asset,["Strands"]=Hair.Strands,["Guides"]=Hair.Guides,["RootWidth"]=Number(Hair.RootWidth),["TipWidth"]=Number(Hair.TipWidth),
                ["Stiffness"]=Number(Hair.Stiffness),["Damping"]=Number(Hair.Damping),["Curl"]=Number(Hair.Curl),["Gravity"]=Number(Hair.Gravity)
            }),Colored(Recipe.HairHex,0.5f)],[])));
        }else{
            Gone.Add(ToolNames.Hair.Text);
        }
        var Withdrawn=new List<string>();
        if(Files.ClothesMaterial!=null){
            Parts.Add(SceneEditing.GeneratedComponent(MaterialsType,new(){["Paths"]=string.Join('|',Model.Parts.Select(Part=>Part.Material==Recipe.ClothesMaterial?Files.ClothesMaterial:""))}));
        }else if(Find(Doc,Files.Model).Node is {} Node&&Member(Node,MaterialsType,"Paths")?.Contains(OwnMaterial,StringComparison.Ordinal)==true){
            // 前にこの道具が塗った色だけを外す。
            Withdrawn.Add(MaterialsType);
        }
        return Put(Doc,Files.Model,Parts,Children,Withdrawn,Gone);

        void Carry(string Name,string Joint,string? Asset){
            if(Asset==null){
                Gone.Add(Name);
                return;
            }
            var Place=SceneEditing.TransformComponent(0,0,0);
            Place["members"]!["Position"]=Position(Body.JointAt(Joint));
            Children.Add(Attached(Name,Joint,new(ToolNames.Shape.Text,[Place,SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Windows.StaticMesh",new(){["AssetPath"]=Asset})],[])));
        }
        void Cloth(string Name,string ChainName,string? Asset,string Hex,int Layer){
            if(Asset==null||Recipe.Chain(ChainName)==null){
                Gone.Add(Name);
                return;
            }
            Children.Add(new(Name,[SceneEditing.TransformComponent(0,0,0),SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Windows.SkinnedCloth",new(){["Asset"]=Asset,["Layer"]=Layer}),Colored(Hex,0.85f)],[]));
        }
    }

    public static string ClothesMaterialPath(string Stem)=>$"Assets/Characters/{Stem}{OwnMaterial}";

    private static SceneGeneratedNode Attached(string Name,string Joint,SceneGeneratedNode Held)=>new(Name,[
        SceneEditing.TransformComponent(0,0,0),
        SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Animation.JointAttachment",new(){["Joint"]=Joint,["KeepBindPlace"]=true})
    ],[Held]);

    private static JsonObject Colored(string Hex,float Roughness){
        var Color=DccOutfitShapes.ReadColor(Hex);
        return SceneEditing.GeneratedComponent("AIGameEngine.Runtime.Windows.PrimitiveMaterial",new(){["ColorR"]=Number(Color.X),["ColorG"]=Number(Color.Y),["ColorB"]=Number(Color.Z),["Roughness"]=Number(Roughness)});
    }

    private static decimal Number(float Value)=>Math.Round((decimal)Value,5);
    private static JsonObject Position(Vector3 Value)=>new(){["R"]=Number(Value.X),["U"]=Number(Value.Y),["F"]=Number(Value.Z)};

    private static (string Text,string Id) Put(Document Doc,string ModelPath,IReadOnlyList<JsonObject> Parts,IReadOnlyList<SceneGeneratedNode> Children,IReadOnlyList<string> WithdrawnTypes,IReadOnlyList<string> WithdrawnChildren){
        ArgumentException.ThrowIfNullOrWhiteSpace(ModelPath);
        var (Node,Owner)=Find(Doc,ModelPath);
        var Name=(string?)Node?["name"]??ToolNames.Character.With(Path.GetFileNameWithoutExtension(ModelPath));
        return SceneEditing.MergeNode(Doc,new(Name,[SceneEditing.TransformComponent(0,0,0),SceneEditing.GeneratedComponent(MeshType,new(){["AssetPath"]=ModelPath}),..Parts],Children),
            (string?)Owner?["id"],WithdrawnTypes,WithdrawnChildren);
    }

    /// <summary>このモデルを使っている物と、その親を探す。親が一番上なら null。</summary>
    private static (JsonObject? Node,JsonObject? Owner) Find(Document Doc,string ModelPath){
        ArgumentNullException.ThrowIfNull(Doc);
        return Search(JsonNode.Parse(Doc.Text)?["root"] as JsonObject,Top:true);

        (JsonObject? Node,JsonObject? Owner) Search(JsonObject? From,bool Top){
            foreach(var Child in (From?["children"] as JsonArray??[]).OfType<JsonObject>()){
                if(Member(Child,MeshType,"AssetPath")==ModelPath){return (Child,Top?null:From);}
                if(Search(Child,Top:false) is {Node:not null} Found){return Found;}
            }
            return (null,null);
        }
    }

    private static string? Member(JsonObject Node,string Type,string Name)=>
        (string?)(Node["components"] as JsonArray??[]).OfType<JsonObject>().FirstOrDefault(Part=>(string?)Part["type"]==Type)?["members"]?[Name];
}
