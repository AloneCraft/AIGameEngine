using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>大勢を動かす仕組み（MassEntity）の、車線・体・出し方を、C# の表に直す。</summary>
internal sealed class Crowds(Names Names,Action<string> Miss){
    private readonly SortedDictionary<string,UnrealObject> Agents=new(StringComparer.Ordinal);
    private readonly SortedDictionary<string,string> Lanes=new(StringComparer.Ordinal);
    private readonly SortedDictionary<string,string> Spawners=new(StringComparer.Ordinal);
    internal void Add(string Package,string File_)=>this.Agents[Package]=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
    /// <summary>置いた車線（ZoneGraphData）。UE が計算し終えた形を、そのまま使う。</summary>
    internal void AddLanes(string Package,UnrealObject Data){
        var Storage=UnrealText.Struct(Data.Get("ZoneStorage"));
        var Points=Rows(Storage,"LanePoints").Select(this.Vector).ToArray();
        var Tangents=Rows(Storage,"LaneTangentVectors").Select(this.Vector).ToArray();
        var Lengths=Rows(Storage,"LanePointProgressions").Select(static Item=>Names.Number(UnrealText.Number(Item,0))).ToArray();
        var Links=Rows(Storage,"LaneLinks").Select(static Item=>{
            var Values=UnrealText.Struct(Item);
            return "("+Whole(Values,"DestLaneIndex")+","+Names.Quote(Values.GetValueOrDefault("Type",""))+","+Whole(Values,"Flags")+")";
        }).ToArray();
        var Text=new StringBuilder("[\n");
        foreach(var Item in Rows(Storage,"Lanes")){
            var Values=UnrealText.Struct(Item);
            var Range=Between(Values,"Points");
            Text.Append("            new(").Append(Names.Number(UnrealText.Number(Values.GetValueOrDefault("Width"),0))).Append(',').Append(Mask(Values.GetValueOrDefault("Tags")))
                .Append(",[").Append(string.Join(",",Points[Range])).Append("],[").Append(string.Join(",",Tangents[Range])).Append("],[").Append(string.Join(",",Lengths[Range]))
                .Append("],[").Append(string.Join(",",Links[Between(Values,"Links")])).Append("]),\n");
        }
        if(this.Lanes.ContainsKey(Package)){Miss(T("大勢の車線：1 つのマップに 2 つ以上","Crowd lanes: two or more in one map","Carriles de multitud: dos o más en un mismo mapa","人群车道：一个地图中有两个以上","군중 차선: 한 맵에 2개 이상"));}
        this.Lanes[Package]=Text.Append("        ]").ToString();
    }
    /// <summary>大勢を出す物（MassSpawner）に付ける値。</summary>
    internal JsonObject SpawnerOf(string Package,string Name,UnrealObject Item){
        var Agents_=new List<string>();
        foreach(var (_,Row) in Item.Rows("EntityTypes")){
            var Values=UnrealText.Struct(Row);
            var Agent=Source.Package(UnrealText.Reference(Values.GetValueOrDefault("EntityConfig"))??"");
            if(!this.Agents.ContainsKey(Agent)){
                Miss(T("大勢の体：","Crowd body: ","Cuerpo de la multitud: ","人群角色：","군중의 몸: ")+Agent);
                continue;
            }
            Agents_.Add("("+Names.Quote(Agent)+","+Names.Number(UnrealText.Number(Values.GetValueOrDefault("Proportion"),1))+")");
        }
        var Text=new StringBuilder("new(").Append(Names.Quote(Package)).Append(',').Append(((int)UnrealText.Number(Item.Get("Count"),0)).ToString(CultureInfo.InvariantCulture)).Append(',')
            .Append(Flag(UnrealText.Bool(Item.Get("bAutoSpawnOnBeginPlay"),true))).Append(",[").Append(string.Join(",",Agents_)).Append("]){ ");
        var Ways=Item.Rows("SpawnDataGenerators").Select(static Row=>UnrealText.Struct(Row.Text).GetValueOrDefault("GeneratorInstance")).ToArray();
        if(Ways.Length>1){Miss(T("大勢を出す場所の決め方：2 つ以上","Crowd spawn location method: two or more","Método de ubicación de aparición de la multitud: dos o más","人群生成位置的决定方式：两个以上","군중 생성 위치 결정 방식: 2개 이상"));}
        if(Ways.Length>0&&Ways[0] is {} Way&&Item.Children.LastOrDefault(Child=>Child.Name==UnrealText.Reference(Way)) is {} Found){
            if(Way.Contains("MassEntityZoneGraphSpawnPointsGenerator",StringComparison.Ordinal)){
                Text.Append("沿って=new(").Append(Filter(Found.Get("TagFilter"))).Append(',').Append(Names.Number(UnrealText.Number(Found.Get("MinGap"),100))).Append(',').Append(Names.Number(UnrealText.Number(Found.Get("MaxGap"),300))).Append("),");
            }else if(UnrealText.Struct(Found.Get("EQSRequest")).GetValueOrDefault("QueryTemplate") is {} Query){
                Text.Append("問い=").Append(Names.Quote(Source.Package(UnrealText.Reference(Query)??""))).Append(',');
            }else{Miss(T("大勢を出す場所の決め方：","Crowd spawn location method: ","Método de ubicación de aparición de la multitud: ","人群生成位置的决定方式：","군중 생성 위치 결정 방식: ")+Way);}
        }
        this.Spawners[Package+":"+Name]=Text.Append('}').ToString();
        return new(){["鍵"]=Package+":"+Name};
    }
    internal void Write(StringBuilder Text){
        void Table(string Type,string Name,IEnumerable<KeyValuePair<string,string>> Items){
            Text.Append("    internal static readonly Dictionary<string,").Append(Type).Append("> ").Append(Name).Append("=new(StringComparer.Ordinal){\n");
            foreach(var (Key,Value) in Items){Text.Append("        [").Append(Names.Quote(Key)).Append("]=").Append(Value).Append(",\n");}
            Text.Append("    };\n");
        }
        Text.Append("internal static class 群衆の表{\n");
        Table("車線[]","網",this.Lanes);
        Table("群衆の体","体",this.Agents.Keys.Select(Key=>KeyValuePair.Create(Key,this.Agent(Key))));
        Table("群衆の口","口",this.Spawners);
        Text.Append("}\n");
    }
    /// <summary>印の選び方（ZoneGraphTagFilter）。</summary>
    internal static string Filter(string? Text){
        var Values=UnrealText.Struct(Text);
        return "new("+Mask(Values.GetValueOrDefault("AnyTags"))+","+Mask(Values.GetValueOrDefault("AllTags"))+","+Mask(Values.GetValueOrDefault("NotTags"))+")";
    }
    private static string Mask(string? Text)=>((long)UnrealText.Number(UnrealText.Struct(Text).GetValueOrDefault("Mask"),0)).ToString(CultureInfo.InvariantCulture);
    private static string Whole(Dictionary<string,string> Values,string Name)=>((int)UnrealText.Number(Values.GetValueOrDefault(Name),0)).ToString(CultureInfo.InvariantCulture);
    private static string Flag(bool Value){
        if(Value){return "true";}
        return "false";
    }
    private static IEnumerable<string> Rows(Dictionary<string,string> Values,string Name)=>UnrealText.Struct(Values.GetValueOrDefault(Name)).Values;
    private static Range Between(Dictionary<string,string> Values,string Name)=>(int)UnrealText.Number(Values.GetValueOrDefault(Name+"Begin"),0)..(int)UnrealText.Number(Values.GetValueOrDefault(Name+"End"),0);
    private string Vector(string Text)=>Names.Literal(new("struct","/Script/CoreUObject.Vector"),Text);
    /// <summary>親から順に並べた、体の働き（Trait）。子に同じ種類があれば、子の物に替わる。</summary>
    private Dictionary<string,UnrealObject> Traits(string Package,int Depth=0){
        if(Depth>8||!this.Agents.TryGetValue(Package,out var Root)){return [];}
        var Config=UnrealText.Struct(Root.Get("Config"));
        var Result=new Dictionary<string,UnrealObject>(StringComparer.Ordinal);
        if(UnrealText.Reference(Config.GetValueOrDefault("Parent")) is {} Parent){Result=this.Traits(Source.Package(Parent),Depth+1);}
        foreach(var Item in UnrealText.Struct(Config.GetValueOrDefault("Traits")).Values){
            var Class=UnrealText.Unquote(Item);
            var Quote=Class.IndexOf('\'');
            if(Quote<0){continue;}
            var Name=Class[(Quote+1)..^1];
            Class=Class[(Class.LastIndexOf('.',Quote)+1)..Quote];
            Result[Class]=Root.Children.LastOrDefault(Child=>Child.Name==Name)??new(){Kind="Object",Name=Name};
        }
        return Result;
    }
    private string Agent(string Package){
        var Traits=this.Traits(Package);
        var Text=new StringBuilder("new(){ ");
        string Asset(string? Reference){
            var Path=UnrealText.Reference(Reference)??"";
            Names.Assets.Add(Source.Package(Path));
            return Names.Quote(Path);
        }
        void Member(string Name,string Value)=>Text.Append(Name).Append('=').Append(Value).Append(',');
        if(Traits.TryGetValue("MassDebugVisualizationTrait",out var Plain)&&UnrealText.Struct(Plain.Get("DebugShape")) is {} Shape&&Shape.ContainsKey("Mesh")){
            Member("形",Asset(Shape["Mesh"]));
            if(Shape.TryGetValue("MaterialOverride",out var Over)){Member("材質",Asset(Over));}
            Member("見える遠さ",Names.Number(UnrealText.Number(Shape.GetValueOrDefault("VisualFarCullDistance"),0)));
        }
        if(Traits.TryGetValue("MassCrowdVisualizationTrait",out var Looks)){this.Look(Looks,Asset,Member);}
        if(Traits.TryGetValue("MassStateTreeTrait",out var Mind)){Member("木",Names.Quote(Source.Package(UnrealText.Reference(Mind.Get("StateTree"))??"")));}
        if(Traits.ContainsKey("MassSteeringTrait")&&Traits.ContainsKey("MassMovementTrait")){Member("動く","true");}
        if(Traits.TryGetValue("MassZoneGraphNavigationTrait",out var Way)){
            var Values=UnrealText.Struct(Way.Get("NavigationParameters"));
            Member("車線の選び",Filter(Values.GetValueOrDefault("LaneFilter")));
            Member("探す半径",Names.Number(UnrealText.Number(Values.GetValueOrDefault("QueryRadius"),500)));
        }
        return Text.Append('}').ToString();
    }
    /// <summary>遠さごとの見せ方。近い方から続く「生んだ物」の段を、クラスの姿で見せる。</summary>
    private void Look(UnrealObject Trait,Func<string?,string> Asset,Action<string,string> Member){
        if(UnrealText.Struct(UnrealText.Struct(Trait.Get("StaticMeshInstanceDesc")).GetValueOrDefault("Meshes")).Values.FirstOrDefault() is {} First){
            var Mesh=UnrealText.Struct(First);
            Member("形",Asset(Mesh.GetValueOrDefault("Mesh")));
            if(UnrealText.Struct(Mesh.GetValueOrDefault("MaterialOverrides")).Values.FirstOrDefault() is {} Over){Member("材質",Asset(Over));}
        }
        var Kinds=UnrealText.Struct(Trait.Get("Params"));
        var Distances=UnrealText.Struct(Trait.Get("LODParams"));
        string[] Default=["HighResSpawnedActor","LowResSpawnedActor","StaticMeshInstance","None"];
        double[] Starts=[0,1000,5000,10000];
        double[] Most=[10,20,500,int.MaxValue];
        string Kind(int Level)=>Kinds.GetValueOrDefault("LODRepresentation["+Level.ToString(CultureInfo.InvariantCulture)+"]",Default[Level]);
        double Start(int Level)=>UnrealText.Number(Distances.GetValueOrDefault("VisibleLODDistance["+Level.ToString(CultureInfo.InvariantCulture)+"]"),Starts[Level]);
        var (Near,Sum)=(0,0.0);
        while(Near<3&&Kind(Near).EndsWith("SpawnedActor",StringComparison.Ordinal)){
            Sum+=UnrealText.Number(Distances.GetValueOrDefault("LODMaxCount["+Near.ToString(CultureInfo.InvariantCulture)+"]"),Most[Near]);
            Near++;
        }
        if(Near>0&&Trait.Get("HighResTemplateActor") is {} Body){
            if(Trait.Get("LowResTemplateActor") is {} Low&&Low!=Body){Miss(T("大勢の体：近くと遠くで違うクラス","Crowd body: different classes near and far","Cuerpo de la multitud: clases distintas de cerca y de lejos","人群角色：近处和远处使用不同的类","군중의 몸: 가까이와 멀리에서 클래스가 다름"));}
            Member("人",Names.Quote(UnrealText.Reference(Body)??""));
            Member("人の遠さ",Names.Number(Start(Near)));
            Member("人の数",((int)Sum).ToString(CultureInfo.InvariantCulture));
        }
        for(var Level=Near;Level<4;Level++){
            if(Kind(Level)!="None"){continue;}
            Member("見える遠さ",Names.Number(Start(Level)));
            break;
        }
    }
}
