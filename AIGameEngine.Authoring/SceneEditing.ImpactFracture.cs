using System.Globalization;
using System.Text.Json.Nodes;
namespace AIGameEngine.Authoring;
public static partial class SceneEditing{
    public const string ImpactFractureType="AIGameEngine.Destruction.ImpactFracture";
    public const int MaximumImpactBreakDepth=3;
    private const string PrimitiveMeshType="AIGameEngine.Runtime.Windows.PrimitiveMesh";
    public static bool CanAddImpactFracture(JsonObject Node,JsonObject Root)=>
        !ReadComponents(Root).Any(Part=>(string?)Part["type"]==TransformType)&&CanAddImpactFracture(Node,ReadComponents(Node));
    public static string?ImpactFractureModelPath(JsonObject Node)=>
        (string?)ReadComponents(Node).FirstOrDefault(Part=>(string?)Part["type"]==StaticMeshType)?["members"]?["AssetPath"];
    public static string AddImpactFracture(Document Doc,string Id){
        var Scene=Parse(Doc);
        var Node=Find(Scene,Id);
        var Root=Scene["root"]!.AsObject();
        if(Root["children"]is not JsonArray Children||!Children.Any(Child=>ReferenceEquals(Child,Node))||
            !CanAddImpactFracture(Node,Root)){
            throw new InvalidOperationException("ルート直下の静的な箱か、表示と同じ衝突メッシュを使う閉じたモデルを選んでください。");
        }
        var Components=Node["components"]!.AsArray();
        if(ImpactFractureModelPath(Node)is not null&&
            !Components.OfType<JsonObject>().Any(Part=>(string?)Part["type"]==StaticMeshColliderType)){
            Components.Add((JsonNode)Component(StaticMeshColliderType,new(){["CollisionMeshPath"]=""}));
        }
        Components.Add((JsonNode)Component(ImpactFractureType,ImpactFractureDefaults()));
        return Format(Scene);
    }
    public static JsonObject ImpactFractureDefaults()=>new(){
        ["MinimumImpulse"]=500,["Density"]=700,
        ["OuterColorR"]=.6f,["OuterColorG"]=.6f,["OuterColorB"]=.6f,
        ["InteriorColorR"]=.62f,["InteriorColorG"]=.21f,["InteriorColorB"]=.09f
    };
    private static JsonObject[]ReadComponents(JsonObject Node)=>(Node["components"]as JsonArray??[]).OfType<JsonObject>().ToArray();
    private static bool CanAddImpactFracture(JsonObject Node,JsonObject[]Components){
        if(Node["children"]is JsonArray{Count:>0}||Components.Any(C=>(string?)C["type"]is
            ImpactFractureType or"AIGameEngine.Destruction.Destructible"or"AIGameEngine.Runtime.Physics.RigidBody")){
            return false;
        }
        JsonObject?Part(string Type)=>Components.FirstOrDefault(C=>(string?)C["type"]==Type);
        var Transform=Part(TransformType);
        if(Transform is null){return false;}
        var Members=Transform["members"];
        if(Part(StaticMeshType)is{}StaticMesh){
            var Model=(string?)StaticMesh["members"]?["AssetPath"];
            var Collision=(string?)Part(StaticMeshColliderType)?["members"]?["CollisionMeshPath"];
            if(Model is null||!IsCollisionMeshAssetPath(Model)||Part(PrimitiveColliderType)is not null||
                !string.IsNullOrEmpty(Collision)&&Collision!=Model){return false;}
            var Scale=Members?["Scale"];
            var R=AxisNumber(Scale,"R",1);
            var U=AxisNumber(Scale,"U",1);
            var F=AxisNumber(Scale,"F",1);
            return R is not(null or 0)&&U is not(null or 0)&&F is not(null or 0)&&!((R<0)^(U<0)^(F<0));
        }
        var Collider=Part(PrimitiveColliderType)?["members"];
        if((string?)Part(PrimitiveMeshType)?["members"]?["Type"]!="Box"||
            (string?)Collider?["Shape"]!="Box"||(bool?)Collider?["IsTrigger"]==true){
            return false;
        }
        if(Members?["Rotation"]is{}Rotation&&
            (Rotation["EulerRuf"]is not JsonObject Euler||new[]{"R","U","F"}.Any(Axis=>AxisNumber(Euler,Axis,0)!=0))){
            return false;
        }
        foreach(var Axis in new[]{"R","U","F"}){
            var Half=AxisNumber(Collider?["HalfExtents"],Axis,.5m);
            if(Half is not>0||AxisNumber(Collider?["Center"],Axis,0)!=0||
                AxisNumber(Members?["Scale"],Axis,1)/2!=Half){return false;}
        }
        return true;
    }
    private static decimal?AxisNumber(JsonNode?Vector,string Axis,decimal Default){
        if(Vector is null){return Default;}
        if(Vector is not JsonObject Object){return null;}
        if(Object[Axis]is not{}Value){
            return Default;
        }else if(decimal.TryParse(Value.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var Number)){
            return Number;
        }else{
            return null;
        }
    }
}
