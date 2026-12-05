using System.Text.Json.Nodes;
namespace AIGameEngine.Authoring;
public static partial class SceneEditing{
    public const string DistanceJointType="AIGameEngine.Runtime.Physics.DistanceJoint";
    private const string PhysicsBodyType="AIGameEngine.Runtime.Physics.RigidBody";
    private const string TransformType="AIGameEngine.Entities.Transform";
    public static string?DistanceJointTarget(JsonObject Node)=>
        (string?)FindDistanceJoint(Node)?["members"]?["TargetNodeId"];
    public static bool HasDistanceJoint(JsonObject Node)=>FindDistanceJoint(Node)!=null;
    public static SceneEntry[]DistanceJointTargets(Document Doc,string OwnerId){
        var Scene=Parse(Doc);
        return DistanceJointTargets(Scene,Find(Scene,OwnerId),OwnerId);
    }
    public static string SetDistanceJointTarget(Document Doc,string OwnerId,string TargetId){
        var Scene=Parse(Doc);
        var Owner=Find(Scene,OwnerId);
        if(!DistanceJointTargets(Scene,Owner,OwnerId).Any(Node=>Node.Id==TargetId)){
            throw new InvalidOperationException("同じシーン内の衝突形状を持つノードを選んでください。片方には動的な RigidBody が必要です。");
        }
        if(FindDistanceJoint(Owner)is{}Joint){
            var Members=(Joint["members"]??=new JsonObject()).AsObject();
            Members.Remove("Target");
            Members["TargetNodeId"]=TargetId;
        }else{
            Owner["components"]!.AsArray().Add((JsonNode)Component(DistanceJointType,new(){
                ["TargetNodeId"]=TargetId,
                ["RestLength"]=1,
                ["Stabilization"]=0.2m,
                ["LocalOffset"]=new JsonObject{["R"]=0,["U"]=0,["F"]=0},
                ["TargetOffset"]=new JsonObject{["R"]=0,["U"]=0,["F"]=0}
            }));
        }
        return Format(Scene);
    }
    private static SceneEntry[]DistanceJointTargets(JsonObject Scene,JsonObject Owner,string OwnerId){
        var OwnerShape=PhysicsEndpoint(Owner);
        if(OwnerShape==null){return[];}
        var Paths=new Dictionary<string,string>(StringComparer.Ordinal);
        var Entries=new List<SceneEntry>();
        foreach(var(Node,Parent)in Walk(Scene["root"]!.AsObject())){
            if((string?)Node["id"]is not{Length:>0}Id){continue;}
            var Name=(string?)Node["name"];
            string Label;
            if(string.IsNullOrWhiteSpace(Name)){
                Label=Id;
            }else{
                Label=Name;
            }
            if(Parent!=null&&Paths.TryGetValue(Parent,out var ParentPath)){Label=ParentPath+" / "+Label;}
            Paths.TryAdd(Id,Label);
            var Shape=PhysicsEndpoint(Node);
            if(Id!=OwnerId&&Guid.TryParse(Id,out var GuidId)&&GuidId!=Guid.Empty
                &&Shape.HasValue&&(OwnerShape.Value||Shape.Value)){
                Entries.Add(new(Id,Parent,Label));
            }
        }
        return Entries.ToArray();
    }
    private static JsonObject?FindDistanceJoint(JsonObject Node)=>
        (Node["components"]as JsonArray)?.OfType<JsonObject>().FirstOrDefault(C=>(string?)C["type"]==DistanceJointType);
    // null is not a supported endpoint, true is dynamic, false is a stationary collider.
    private static bool?PhysicsEndpoint(JsonObject Node){
        if(Node["components"]is not JsonArray Components){return null;}
        var Items=Components.OfType<JsonObject>().ToArray();
        if(!Items.Any(C=>(string?)C["type"]==TransformType)
            ||!Items.Any(C=>(string?)C["type"]is PrimitiveColliderType or StaticMeshColliderType)){return null;}
        var Body=Items.FirstOrDefault(C=>(string?)C["type"]==PhysicsBodyType);
        if(Body==null){return false;}
        if((string?)Body["members"]?["MotionType"]is null or"Dynamic"){
            return true;
        }else{
            return null;
        }
    }
}
