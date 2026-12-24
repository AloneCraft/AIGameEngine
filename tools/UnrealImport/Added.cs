using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport;
/// <summary>図の「部品を足す」節が使うひな形。1 つずつを、根と部品 1 個だけの小さな場面にする。</summary>
internal sealed class Added(Source Source,Convert Convert){
    /// <summary>「場所:ひな形の名前」から、場面のクラスと部品の種類へ。</summary>
    internal SortedDictionary<string,(string Scene,string Kind)> Scenes { get; }=new(StringComparer.Ordinal);
    internal void Write(string Package){
        using var Document=JsonDocument.Parse(File.ReadAllText(Source.File(Package,".templates.json")));
        foreach(var Row in Document.RootElement.EnumerateObject()){
            if(Row.Value.GetString() is not { } Text||UnrealText.Parse(Text).Children.FirstOrDefault() is not { } Object){ continue; }
            var Part=this.Read(Row.Name,Object);
            var Key=Package+":"+Row.Name;
            var Pieces=Convert.Of(Part,Key);
            var Scene=Source.Root+".ひな形."+Source.NameOf(Package)+"_"+UnrealImport.Source.Identifier(Row.Name);
            var Root=new JsonObject{ ["id"]=UnrealImport.Source.Id(Key+":根"),["name"]=Row.Name,["components"]=new JsonArray(new JsonObject{ ["type"]=Convert.TransformType,["members"]=new JsonObject() }),
                ["children"]=new JsonArray(new JsonObject{ ["id"]=UnrealImport.Source.Id(Key),["name"]="部品",["components"]=Pieces.ToJson(),["children"]=new JsonArray() }) };
            Differences.WriteScene(Source,"ひな形",Scene,Root,null);
            this.Scenes[Key]=(Scene,Part.Class);
        }
    }
    /// <summary>ひな形には、書き出しの道具が調べた値が付いていないので、書いてある文字から読む。</summary>
    private Part Read(string Name,UnrealObject Object){
        double Number(string Key,double Fallback)=>UnrealText.Number(Object.Get(Key),Fallback);
        var Class=Object.Class[(Object.Class.LastIndexOf('.')+1)..];
        var Mesh=UnrealText.Reference(Object.Get("StaticMesh"));
        JsonElement? Light=null;
        JsonElement? Text=null;
        if(Class.EndsWith("LightComponent",StringComparison.Ordinal)){
            Light=Element(new(){ ["intensity"]=Number("Intensity",5000),["color"]=Color(Object.Get("LightColor"),true),["shadows"]=UnrealText.Bool(Object.Get("CastShadows"),true),
                ["attenuation_radius"]=Number("AttenuationRadius",1000),["inner_cone_angle"]=Number("InnerConeAngle",0),["outer_cone_angle"]=Number("OuterConeAngle",44),
                ["source_width"]=Number("SourceWidth",64),["source_height"]=Number("SourceHeight",64),["intensity_units"]=(Object.Get("IntensityUnits")??"Unitless").ToUpperInvariant(),
                ["temperature"]=Number("Temperature",6500),["use_temperature"]=UnrealText.Bool(Object.Get("bUseTemperature"),false) });
        }
        if(Class=="TextRenderComponent"){
            Text=Element(new(){ ["value"]=Code.Graph.LocalizedText(Object.Get("Text")??"\"Text\""),["size"]=Number("WorldSize",26),["color"]=Color(Object.Get("TextRenderColor"),false) });
        }
        var Result=new Part{ Name=Name,Class=Class,ClassPath=Object.Class,HasPlace=true,Mesh=Mesh,Materials=this.Materials(Object,Mesh),Light=Light,Text=Text };
        Result.Take(Object);
        return Result;
    }
    private static JsonElement Element(JsonObject Values)=>JsonDocument.Parse(Values.ToJsonString()).RootElement.Clone();
    private static JsonArray Color(string? Value,bool Light){
        var Values=UnrealText.Struct(Value);
        return [.. new[]{ "R","G","B","A" }.Select(Name=>{
            var Byte=UnrealText.Number(Values.GetValueOrDefault(Name),255);
            if(Light){ Byte=Space.Linear(Byte); }
            return (JsonNode)Byte;
        })];
    }
    private string?[] Materials(UnrealObject Object,string? Mesh){
        var Result=new List<string?>();
        var Info=Source.File(UnrealImport.Source.Package(Mesh??""),".mesh.json");
        if(Mesh is not null&&File.Exists(Info)){
            using var Document=JsonDocument.Parse(File.ReadAllText(Info));
            Result.AddRange(Document.RootElement.GetProperty("slots").EnumerateArray().Select(static Item=>Item.GetProperty("material").GetString()));
        }
        const string Head="OverrideMaterials(";
        foreach(var (Name,Value) in Object.Properties){
            if(!Name.StartsWith(Head,StringComparison.Ordinal)||UnrealText.Reference(Value) is not { } Path){ continue; }
            var Slot=int.Parse(Name.AsSpan(Head.Length,Name.Length-Head.Length-1),CultureInfo.InvariantCulture);
            while(Result.Count<=Slot){ Result.Add(null); }
            Result[Slot]=Path;
        }
        return [.. Result];
    }
}
