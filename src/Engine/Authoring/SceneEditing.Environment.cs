using System.Numerics;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

/// <summary>シーンの太陽（夜は月）。</summary>
/// <param name="AzimuthDegrees">光の来る方角。F を 0、R を 90 とする。</param>
/// <param name="Illuminance">露出 EV 0 のときの照度（lux）。シーンの露出に合わせて掛け直す。</param>
public sealed record SceneSun(float AzimuthDegrees,float ElevationDegrees,Vector3 Color,float Illuminance);

/// <summary>シーンの空気の様子のうち、変える所だけを入れる。null の所は、シーンの今の値を残す。</summary>
public sealed record SceneEnvironment{
    public SceneSun? Sun{get;init;}
    /// <summary>ExponentialHeightFog の濃さ。</summary>
    public float? FogDensity{get;init;}
    /// <summary>VolumetricCloud の覆う割合。</summary>
    public float? CloudCoverage{get;init;}
    public float? BloomIntensity{get;init;}
    /// <summary>標準の明るさから、何段明るくするか（EV）。</summary>
    public float? ExposureEv{get;init;}
}

public static partial class SceneEditing{
    private const string SkyAtmosphereType="AIGameEngine.Runtime.Lighting.SkyAtmosphere";
    private const string SkyLightType="AIGameEngine.Runtime.Lighting.SkyLight";
    private const string HeightFogType="AIGameEngine.Runtime.Lighting.ExponentialHeightFog";
    private const string CloudType="AIGameEngine.Runtime.Lighting.VolumetricCloud";
    private const string DirectionalLightType="AIGameEngine.Runtime.Lighting.DirectionalLight";

    /// <summary>シーンの一番上に、この名前で置いた物の部品の写し。なければ null。</summary>
    public static JsonObject? PlacedComponent(Document Doc,string NodeName,string Type)=>
        (ChildNamed(ChildrenOf(Parse(Doc)["root"]!.AsObject()),NodeName)?["components"] as JsonArray)?.OfType<JsonObject>()
            .FirstOrDefault(Part=>(string?)Part["type"]==Type)?.DeepClone().AsObject();

    /// <summary>シーンの一番上に、この名前で置いた物を取り除く。なければ、元の文字をそのまま返す。</summary>
    public static string RemovePlaced(Document Doc,string NodeName,string Type){
        var Scene=Parse(Doc);
        var Siblings=ChildrenOf(Scene["root"]!.AsObject());
        if(ChildNamed(Siblings,NodeName) is not {} Node||PartOf(Node,Type)==null){return Doc.Text;}
        Siblings.Remove(Node);
        return Format(Scene);
    }

    /// <summary>
    /// シーンの太陽・空・霧・雲・露出を変える。既にある部品は変える欄だけを書き換え、ない部品は足す。続けて呼んでも増えない。
    /// </summary>
    /// <returns>変えたシーンと、太陽（太陽を変えないときは一番上の物）の ID。</returns>
    public static (string Text,string Id) SetEnvironment(Document Doc,SceneEnvironment Change){
        ArgumentNullException.ThrowIfNull(Change);
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Shown=(string)Root["id"]!;
        var Post=FirstPart(Root,PostProcessType);
        if(Change.BloomIntensity!=null||Change.ExposureEv!=null){Post??=AddPart(Root,PostProcessType);}
        var Ev=SceneEv(Post);
        if(Change.Sun is {} Sun){
            if(FirstPart(Root,SkyAtmosphereType)==null){AddPart(Root,SkyAtmosphereType);}
            if(FirstPart(Root,SkyLightType)==null){AddPart(Root,SkyLightType);}
            Shown=SetSun(Root,Sun,Ev);
        }
        if(Change.FogDensity is {} Fog){(FirstPart(Root,HeightFogType)??AddPart(Root,HeightFogType))["FogDensity"]=Rounded(Fog);}
        if(Change.CloudCoverage is {} Cloud){(FirstPart(Root,CloudType)??AddPart(Root,CloudType))["Coverage"]=Rounded(Cloud);}
        if(Change.BloomIntensity is {} Bloom){Post!["BloomIntensity"]=Rounded(Bloom);}
        if(Change.ExposureEv is {} Exposure){
            // 明るさを自動で合わせると、夜も昼と同じ明るさに戻ってしまう。範囲を 1 点にして、決めた明るさを保つ。
            if((string?)Post!["ExposureMethod"]=="Legacy"){Post["ExposureMethod"]="Manual";}
            (Post["MinEv100"],Post["MaxEv100"])=(Rounded(Ev),Rounded(Ev));
            Post["ExposureCompensation"]=Rounded(1+Exposure);
        }
        return (Format(Scene),Shown);
    }

    /// <summary>シーンの露出の真ん中（EV100）。</summary>
    private static float SceneEv(JsonObject? Post){
        if(Post==null||(string?)Post["ExposureMethod"]=="Legacy"){return 0;}
        var Least=(float?)Post["MinEv100"]??0;
        if((string?)Post["ExposureMethod"] is null or "Manual"){return Least;}
        return (Least+MathF.Max(Least,(float?)Post["MaxEv100"]??0))/2;
    }

    /// <summary>いちばん明るい平行光源を太陽とみなす。なければ作る。</summary>
    private static string SetSun(JsonObject Root,SceneSun Sun,float Ev){
        JsonObject? Node=null;
        var Around=Quaternion.Identity;
        var Brightest=-1f;
        void Visit(JsonObject At,Quaternion Parent){
            var Turned=Quaternion.Concatenate(TurnOf(At),Parent);
            if(PartOf(At,DirectionalLightType) is {} Light){
                var Lux=(float?)Light["Illuminance"]?["Lux"]??6;
                if(Lux>Brightest){(Node,Around,Brightest)=(At,Parent,Lux);}
            }
            foreach(var Child in (At["children"] as JsonArray??[]).OfType<JsonObject>()){Visit(Child,Turned);}
        }
        Visit(Root,Quaternion.Identity);
        if(Node==null){
            Node=NewNode("Sun");
            Node["components"]=new JsonArray(TransformComponent(0,10,0),Component(DirectionalLightType,new()),
                Component("AIGameEngine.Runtime.Lighting.LightShadow",new()));
            ChildrenOf(Root).Add((JsonNode)Node);
        }
        var Members=PartOf(Node,DirectionalLightType)!;
        Members["Color"]=new JsonObject{["R"]=Rounded(Sun.Color.X),["G"]=Rounded(Sun.Color.Y),["B"]=Rounded(Sun.Color.Z)};
        var Illuminance=Members["Illuminance"] as JsonObject??new JsonObject();
        Illuminance["Lux"]=Rounded(Sun.Illuminance*MathF.Pow(2,Ev));
        Members["Illuminance"]??=Illuminance;
        // 平行光源は、自分の -F の向きから光が来る。R で高さ、U で方角を決める。
        var Turns=new[]{Sun.ElevationDegrees/360f,(Sun.AzimuthDegrees/360f+0.5f)%1f,0f};
        var Place=PartOf(Node,TransformType)??AddPart(Node,TransformType);
        if(Around.IsIdentity){
            Place["Rotation"]=new JsonObject{["EulerRuf"]=new JsonObject{["R"]=Rounded(Turns[0],6),["U"]=Rounded(Turns[1],6),["F"]=0}};
        }else{
            var Wanted=Quaternion.CreateFromYawPitchRoll(Turns[1]*MathF.Tau,Turns[0]*MathF.Tau,0);
            var Local=Quaternion.Normalize(Quaternion.Concatenate(Wanted,Quaternion.Inverse(Around)));
            Place["Rotation"]=RotationValue.Write(RotationValue.Read(new JsonObject{["R"]=Local.X,["U"]=Local.Y,["F"]=Local.Z,["W"]=Local.W}));
        }
        return (string)Node["id"]!;
    }

    private static Quaternion TurnOf(JsonObject Node){
        var Value=PartOf(Node,TransformType)?["Rotation"];
        if(Value==null){return Quaternion.Identity;}
        var Turns=RotationValue.Read(Value).Select(static Part=>float.Parse(Part,System.Globalization.CultureInfo.InvariantCulture)*MathF.Tau).ToArray();
        return Quaternion.CreateFromYawPitchRoll(Turns[1],Turns[0],Turns[2]);
    }
    private static JsonObject? FirstPart(JsonObject Root,string Type)=>Walk(Root).Select(Entry=>PartOf(Entry.Node,Type)).FirstOrDefault(static Part=>Part!=null);
    internal static JsonObject? PartOf(JsonObject Node,string Type){
        var Part=(Node["components"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(Part=>(string?)Part["type"]==Type);
        return Part==null?null:(Part["members"]??=new JsonObject()).AsObject();
    }
    private static JsonObject AddPart(JsonObject Node,string Type){
        var Part=Component(Type,new());
        (Node["components"]??=new JsonArray()).AsArray().Add((JsonNode)Part);
        return Part["members"]!.AsObject();
    }
    private static decimal Rounded(float Value,int Digits=4)=>Math.Round((decimal)Value,Digits);
}
