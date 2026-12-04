using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

public static partial class SceneEditing {
    /// <summary>表面と発生源2個を置く。位置はビューで選んだ面の点で、表面はその 1 m 上に置く。</summary>
    public static (string Text,string Id) AddMetaball(Document Doc,decimal Right=0,decimal Up=0,decimal Forward=0){
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Children=(Root["children"]??=new JsonArray()).AsArray();
        var Id=Guid.NewGuid().ToString();
        Children.Add((JsonNode)new JsonObject {
            ["id"]=Id,["name"]="Metaball",
            ["components"]=new JsonArray(
                Component("AIGameEngine.Entities.Transform",new(){["Position"]=new JsonObject{["R"]=Right,["U"]=Up+1m,["F"]=Forward}}),
                Component(ComponentForms.MetaballSurfaceType,new(){["Threshold"]=.3f,["Resolution"]=28})),
            ["children"]=new JsonArray(MetaballEmitter(-.4m),MetaballEmitter(.4m))
        });
        return (Format(Scene),Id);
    }

    public static (string Text,string Id) AddMetaballEmitter(Document Doc,string OwnerId){
        var Scene=Parse(Doc);
        var Owner=Find(Scene,OwnerId);
        if(Owner["components"] is not JsonArray Components||
            !Components.OfType<JsonObject>().Any(Value=>(string?)Value["type"]==ComponentForms.MetaballSurfaceType)){
            throw new InvalidOperationException("メタボールの表面を選択してください。");
        }
        var Emitter=MetaballEmitter(0);
        (Owner["children"]??=new JsonArray()).AsArray().Add((JsonNode)Emitter);
        return (Format(Scene),(string)Emitter["id"]!);
    }

    private static JsonObject MetaballEmitter(decimal Right)=>new() {
        ["id"]=Guid.NewGuid().ToString(),["name"]="Metaball Emitter",
        ["components"]=new JsonArray(
            Component("AIGameEngine.Entities.Transform",new(){["Position"]=new JsonObject{["R"]=Right,["U"]=0,["F"]=0}}),
            Component(ComponentForms.MetaballEmitterType,new(){["Radius"]=1,["Strength"]=1})),
        ["children"]=new JsonArray()
    };
}
