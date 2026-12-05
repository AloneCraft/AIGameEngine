using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Engine.Rendering;
namespace AIGameEngine.Authoring;
public static partial class SceneEditing{
    private const string LightingNamespace="AIGameEngine.Runtime.Lighting.";
    public const string SunPositionType=LightingNamespace+"SunPosition";
    public static JsonObject?EnvironmentEditorDefaults(string Type)=>Type switch{
        SunPositionType=>new(){
            ["Mode"]="Manual",["AzimuthDegrees"]=0,["ElevationDegrees"]=45,
            ["Year"]=2026,["Month"]=6,["Day"]=21,["LocalHour"]=12,["UtcOffsetMinutes"]=0,
            ["LatitudeDegrees"]=0,["LongitudeDegrees"]=0,["NorthDegrees"]=0,
        },
        LightingNamespace+"SkyAtmosphere"=>new(){["BottomRadiusKm"]=6360,["AtmosphereHeightKm"]=60,
            ["RayleighScatteringScale"]=.0331,["MieScatteringScale"]=.003996,["SunDiskAngleDegrees"]=.5357},
        LightingNamespace+"VolumetricCloud"=>new(){["LayerBottomAltitudeKm"]=5,["LayerHeightKm"]=10,
            ["Density"]=.008,["Coverage"]=-.2,["WindSpeedMetersPerSecond"]=10,["WindDirectionDegrees"]=45},
        LightingNamespace+"SkyLight"=>new(){["Intensity"]=1,["LowerHemisphereR"]=0,["LowerHemisphereG"]=0,["LowerHemisphereB"]=0},
        LightingNamespace+"ExponentialHeightFog"=>new(){["FogDensity"]=.02,["FogHeightFalloff"]=.2,["FogHeight"]=0,["FogMaxOpacity"]=1},
        _=>null,
    };
    public static bool TryReadSunAngles(JsonNode?Members,out SolarAngles Angles){
        Angles=new((float?)Members?["AzimuthDegrees"]??0,(float?)Members?["ElevationDegrees"]??45);
        return((string?)Members?["Mode"]??"Manual")switch{
            "Manual"=>Angles.IsValid,
            "Geographic"=>SolarPosition.TryCalculate((int?)Members?["Year"]??2026,(int?)Members?["Month"]??6,
                (int?)Members?["Day"]??21,(float?)Members?["LocalHour"]??12,(int?)Members?["UtcOffsetMinutes"]??0,
                (float?)Members?["LatitudeDegrees"]??0,(float?)Members?["LongitudeDegrees"]??0,
                (float?)Members?["NorthDegrees"]??0,out Angles),
            _=>false,
        };
    }
    public static(string Text,string Id)AddSunAndSky(Document Doc,string?SelectedId=null){
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Nodes=Walk(Root).ToArray();
        var HasSun=Nodes.Select(Entry=>Entry.Node).FirstOrDefault(Node=>Has(Node,SunPositionType));
        var Selected=Nodes.Select(Entry=>Entry.Node).FirstOrDefault(Node=>(string?)Node["id"]==SelectedId);
        var Light=HasSun;
        if(Light==null){
            if(Selected!=null&&Has(Selected,"DirectionalLight")){
                Light=Selected;
            }else{
                Light=Nodes.Select(Entry=>Entry.Node).FirstOrDefault(Node=>Has(Node,"DirectionalLight"));
            }
        }
        if(Light==null){
            Light=AddNode("太陽");
            Components(Light).Add((JsonNode)Component("AIGameEngine.Entities.Transform",new()));
            Components(Light).Add((JsonNode)Component(LightingNamespace+"DirectionalLight",new(){
                ["Illuminance"]=new JsonObject{["Lux"]=6},
            }));
            Components(Light).Add((JsonNode)Component(LightingNamespace+"LightShadow",new()));
            var Sun=EnvironmentEditorDefaults(SunPositionType)!;
            Sun["AzimuthDegrees"]=135;
            Components(Light).Add((JsonNode)Component(SunPositionType,Sun));
        }else if(HasSun==null){
            var Angles=SolarAngles.FromDirection(Vector3.Transform(-Vector3.UnitZ,WorldRotation(Light)));
            var Sun=EnvironmentEditorDefaults(SunPositionType)!;
            Sun["AzimuthDegrees"]=Angles.AzimuthDegrees;
            Sun["ElevationDegrees"]=Angles.ElevationDegrees;
            Components(Light).Add((JsonNode)Component(SunPositionType,Sun));
        }
        foreach(var(Type,Name)in new[]{
            ("SkyAtmosphere","空の大気"),("VolumetricCloud","ボリュメトリッククラウド"),
            ("SkyLight","スカイライト"),("ExponentialHeightFog","指数式高さフォグ"),
        }){
            if(Nodes.Any(Entry=>Has(Entry.Node,Type))){continue;}
            Components(AddNode(Name)).Add((JsonNode)Component(LightingNamespace+Type,EnvironmentEditorDefaults(LightingNamespace+Type)!));
        }
        var Id=(string)Light["id"]!;
        var Text=Format(Scene);
        string 選んだ値;
        if(JsonNode.DeepEquals(Scene,Parse(Doc))){
            選んだ値=Doc.Text;
        }else{
            選んだ値=Text;
        }
        return(選んだ値,Id);
        JsonObject AddNode(string Name){
            var Node=new JsonObject{["id"]=Guid.NewGuid().ToString("D"),["name"]=Name,["components"]=new JsonArray(),["children"]=new JsonArray()};
            (Root["children"]??=new JsonArray()).AsArray().Add((JsonNode)Node);
            return Node;
        }
        static JsonArray Components(JsonObject Node)=>(Node["components"]??=new JsonArray()).AsArray();
        static bool Has(JsonObject Node,string Type)=>
            Node["components"]is JsonArray Items&&Items.OfType<JsonObject>().Any(Item=>{string?前の値=(string?)Item["type"];
            string 選んだ値2;
            if(Type==SunPositionType){
                選んだ値2=Type;
            }else{
                選んだ値2=LightingNamespace+Type;
            }
            return 前の値==
                選んだ値2;});
        static Quaternion WorldRotation(JsonObject Node){
            var Value=(Node["components"]as JsonArray)?.OfType<JsonObject>()
                .FirstOrDefault(Item=>(string?)Item["type"]=="AIGameEngine.Entities.Transform")?["members"]?["Rotation"];
            var Local=Quaternion.Identity;
            if(Value?["EulerRuf"]is{}Euler){
                var Radians=ReadAxes(Euler)*MathF.Tau;
                Local=Quaternion.CreateFromYawPitchRoll(Radians.Y,Radians.X,Radians.Z);
            }else if(Value is JsonObject Rotation){
                Local=Quaternion.Normalize(new Quaternion(ReadAxes(Rotation),(float?)Rotation["W"]??1));
            }
            if(Node.Parent?.Parent is JsonObject Parent){
                return Quaternion.Normalize(WorldRotation(Parent)*Local);
            }else{
                return Local;
            }
        }
        static Vector3 ReadAxes(JsonNode Node)=>new((float?)Node["R"]??0,(float?)Node["U"]??0,(float?)Node["F"]??0);
    }
}
