using System.Text.Json.Nodes;
namespace AIGameEngine.Authoring;
public static partial class SceneEditing{
    private const string Gameplay="AIGameEngine.Runtime.Components.Gameplay.";
    public const string DoorSwitchType=Gameplay+"DoorSwitch";
    public const string SlidingDoorType=Gameplay+"SlidingDoor";
    public const string DoorExitType=Gameplay+"DoorExit";
    public static(string Text,string Id)AddSwitchCourse(Document Doc,decimal Right,decimal Up,decimal Forward){
        var Scene=Parse(Doc);
        var DoorId=Guid.NewGuid().ToString("D");
        var Panel=Node("Door panel",[
            TransformAt(0,0,0,2.6m,2.2m,.24m),
            Component(PrimitiveMeshType,new(){["Type"]="Box"})
        ]);
        var Door=Node("Door",[
            TransformAt(0,1.1m,0),Box(1.3m,1.1m,.12m,false),
            Component(SlidingDoorType,new(){
                ["Clip"]="Lift",["TravelMeters"]=2.4m,["DurationTicks"]=60,["PassagePercent"]=85
            })
        ],[Panel]);
        Door["id"]=DoorId;
        Panel["components"]!.AsArray().Add((JsonNode)Component(Gameplay+"SlidingDoorPanel",new()));
        var Switch=Node("Switch",[
            TransformAt(0,.75m,-2),
            Box(1.15m,1.25m,1.1m,true),
            Component(DoorSwitchType,new(){["TargetNodeId"]=DoorId,["Activation"]="Interact",["SoundPath"]=""})
        ],[Node("Switch marker",[
            TransformAt(0,-.5m,0,.3m,.5m,.3m),Component(PrimitiveMeshType,new(){["Type"]="Box"})
        ])]);
        var Exit=Node("Exit",[
            TransformAt(0,.75m,2),Box(1.15m,1.25m,1.1m,true),
            Component(DoorExitType,new(){["TargetNodeId"]=DoorId}),
            Component(Gameplay+"InteractionHud",new()),
            Component("AIGameEngine.Runtime.Windows.ScreenText",new(){["Size"]=25,["OffsetX"]=20,["OffsetY"]=24,["Visible"]=false})
        ]);
        var Course=Node("Switch and door",[
            TransformAt(Right,Up,Forward)
        ],[Switch,Door,Exit]);
        var Root=Scene["root"]!.AsObject();
        (Root["children"]??=new JsonArray()).AsArray().Add((JsonNode)Course);
        return(Format(Scene),(string)Course["id"]!);
        static JsonObject Point(decimal R,decimal U,decimal F)=>new(){["R"]=R,["U"]=U,["F"]=F};
        static JsonObject TransformAt(decimal R,decimal U,decimal F,decimal Sr=1,decimal Su=1,decimal Sf=1)=>
            Component(TransformType,new(){["Position"]=Point(R,U,F),["Scale"]=Point(Sr,Su,Sf)});
        static JsonObject Box(decimal R,decimal U,decimal F,bool Trigger)=>
            Component(PrimitiveColliderType,new(){
                ["Shape"]="Box",["HalfExtents"]=Point(R,U,F),["IsTrigger"]=Trigger,["FollowTransformHierarchy"]=true
            });
        static JsonObject Node(string Name,JsonNode[]Components,JsonNode[]?Children=null)=>new(){
            ["id"]=Guid.NewGuid().ToString("D"),["name"]=Name,["components"]=new JsonArray(Components),
            ["children"]=new JsonArray(Children??[])
        };
    }
    public static string?DoorTargetId(JsonObject Node)=>(string?)DoorLink(Node)?["members"]?["TargetNodeId"];
    public static bool HasDoorLink(JsonObject Node)=>DoorLink(Node)!=null;
    public static SceneEntry[]DoorTargets(Document Doc){
        var Scene=Parse(Doc);
        var Paths=new Dictionary<string,string>(StringComparer.Ordinal);
        var Choices=new List<SceneEntry>();
        foreach(var(Node,Parent)in Walk(Scene["root"]!.AsObject())){
            var Id=(string)Node["id"]!;
            var Name=(string?)Node["name"]??Id;
            string Label;
            if(Parent!=null&&Paths.TryGetValue(Parent,out var Path)){
                Label=Path+" / "+Name;
            }else{
                Label=Name;
            }
            Paths[Id]=Label;
            if(Node["components"]is JsonArray Components&&Components.OfType<JsonObject>()
                .Any(Entry=>(string?)Entry["type"]==SlidingDoorType)&&Guid.TryParse(Id,out _)){
                Choices.Add(new(Id,Parent,Label+" · "+Id[..8]));
            }
        }
        return Choices.ToArray();
    }
    public static string SetDoorTarget(Document Doc,string OwnerId,string TargetId){
        if(!DoorTargets(Doc).Any(Door=>Door.Id==TargetId)){
            throw new InvalidOperationException("同じシーンにある扉を選択してください。");
        }
        var Scene=Parse(Doc);
        var Owner=Find(Scene,OwnerId);
        var Link=DoorLink(Owner)??throw new InvalidOperationException("スイッチまたは出口を選択してください。");
        (Link["members"]??=new JsonObject())["TargetNodeId"]=TargetId;
        return Format(Scene);
    }
    private static JsonObject?DoorLink(JsonObject Node)=>(Node["components"]as JsonArray)?.OfType<JsonObject>()
        .FirstOrDefault(Entry=>(string?)Entry["type"]is DoorSwitchType or DoorExitType);
}
