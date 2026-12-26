using System.Text;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>物や骨を引き寄せる決まりを、マップの始めに作る部品（PhysicsControlInitializerComponent）の値。</summary>
internal sealed class Pulls(Names Names){
    private const string Script="/Script/PhysicsControl.";
    internal static bool Is(Part Part)=>Part.Class=="PhysicsControlInitializerComponent";
    /// <summary>引き寄せる相手の、マップでの名前。</summary>
    internal static IEnumerable<string> Targets(Part Part){
        var Written=new List<Dictionary<string,string>>{ UnrealText.Struct(Part.Value("InitialCharacterControls")) };
        foreach(var Name in new[]{ "InitialControls","InitialBodyModifiers" }){ Written.AddRange(Pairs(Part,Name).Select(static Item=>UnrealText.Struct(Item.Value))); }
        foreach(var Row in Written){
            foreach(var Name in new[]{ "CharacterActor","ParentActor","ChildActor","Actor" }){
                if(UnrealText.Reference(Row.GetValueOrDefault(Name)) is { } Found){ yield return Names.ObjectName(Found); }
            }
        }
    }
    /// <summary>場面に書く値。始めに作る物が無ければ null。</summary>
    internal JsonObject? Members(Part Part){
        if(!UnrealText.Bool(Part.Value("bCreateControlsAtBeginPlay"),true)){ return null; }
        var Result=new JsonObject();
        if(Part.Value("InitialCharacterControls") is { } Whole&&Names.Json(new("struct",Script+"InitialCharacterControls"),Whole) is { } Body){ Result["体の全部"]=Body; }
        this.Rows(Part,"InitialControls","InitialPhysicsControl","力",Result);
        this.Rows(Part,"InitialBodyModifiers","InitialBodyModifier","体",Result);
        if(Result.Count==0){ return null; }
        return Result;
    }
    private void Rows(Part Part,string Name,string Type,string Member,JsonObject Result){
        var Written=new JsonArray();
        foreach(var (Key,Value) in Pairs(Part,Name)){
            if(Names.Json(new("struct",Script+Type),Value) is not JsonObject Row){ continue; }
            Row["Name"]=Key;
            Written.Add(Row);
        }
        if(Written.Count>0){ Result[Member]=Written; }
    }
    /// <summary>名前から値を引く表は、<c>(("名前", (値)),("名前", (値)))</c> の形で書かれる。</summary>
    private static IEnumerable<(string Key,string Value)> Pairs(Part Part,string Name)=>Pairs(Part.Value(Name));
    private static IEnumerable<(string Key,string Value)> Pairs(string? Text){
        foreach(var Row in UnrealText.Struct(Text).Values){
            var Both=UnrealText.Struct(Row).Values.ToArray();
            if(Both.Length==2){ yield return (UnrealText.Unquote(Both[0]),Both[1]); }
        }
    }
    // 決まりをまとめた素材（PhysicsControlAsset）。
    private readonly SortedDictionary<string,string> Files=new(StringComparer.Ordinal);
    internal void Add(string Package,string File_)=>this.Files[Package]=File_;
    internal void Write(StringBuilder Text){
        Text.Append("internal static class 引き寄せの表{\n    internal static readonly Dictionary<string,引き寄せの素材> 全部=new(StringComparer.Ordinal){\n");
        foreach(var (Package,File_) in this.Files){
            var Asset=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
            var Sets=UnrealText.Struct(Asset.Get("AdditionalSets"));
            var First=Asset.Properties.Where(static Item=>Item.Key.StartsWith("InitialControlAndModifierUpdates(",StringComparison.Ordinal)).Select(static Item=>Item.Value);
            Text.Append("        [").Append(Names.Quote(Package)).Append("]=new(){\n            ").Append(this.Setup(UnrealText.Struct(Asset.Get("CharacterSetupData")))).Append(",\n            ").Append(this.Groups(Sets))
                .Append(",\n            始め=[").Append(string.Join(',',First.Select(this.Change))).Append("],\n            型=new(StringComparer.OrdinalIgnoreCase){\n");
            foreach(var (Name,Value) in Pairs(Asset.Get("Profiles"))){ Text.Append("                [").Append(Names.Quote(Name)).Append("]=").Append(this.Change(Value)).Append(",\n"); }
            Text.Append("            },\n        },\n");
        }
        Text.Append("    };\n}\n");
    }
    private string One(string Type,string? Value)=>Names.Literal(new("struct",Script+Type),Value??"");
    private string Change(string Value)=>this.One("PhysicsControlControlAndModifierUpdates",Value);
    private string Setup(Dictionary<string,string> Row)=>"手足=["+string.Join(',',UnrealText.Struct(Row.GetValueOrDefault("LimbSetupData")).Values.Select(Item=>this.One("PhysicsControlLimbSetupData",Item)))+"],世界の値="+this.One("PhysicsControlData",Row.GetValueOrDefault("DefaultWorldSpaceControlData"))
        +",親の値="+this.One("PhysicsControlData",Row.GetValueOrDefault("DefaultParentSpaceControlData"))+",体の値="+this.One("PhysicsControlModifierData",Row.GetValueOrDefault("DefaultBodyModifierData"));
    private string Groups(Dictionary<string,string> Sets){
        string Rows(string Name)=>"["+string.Join(',',UnrealText.Struct(Sets.GetValueOrDefault(Name)).Values.Select(UnrealText.Struct).Select(static Row=>"("+Names.Quote(UnrealText.Unquote(Row.GetValueOrDefault("SetName","")))+",["+string.Join(',',UnrealText.Struct(Row.GetValueOrDefault("Names")).Values.Select(static Item=>Names.Quote(UnrealText.Unquote(Item))))+"])"))+"]";
        return "力の組="+Rows("ControlSetUpdates")+",体の組="+Rows("ModifierSetUpdates");
    }
    /// <summary>節に直に書いた決まり。</summary>
    internal string Inline(Dictionary<string,string> Node)=>"new(){ "+this.Setup(UnrealText.Struct(Node.GetValueOrDefault("CharacterSetupData")))+","+this.Groups(UnrealText.Struct(Node.GetValueOrDefault("AdditionalSets")))+" }";
}
