using System.Globalization;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport;
/// <summary>
/// 決まりに従って形を並べる図（PCG）。UE が並べた結果は、置いた物の形としてマップに入っている。
/// ここで書くのは、ゲームの途中で並べ直すための図だけ。計算はゲーム側の <c>手続き配置.cs</c> がする。
/// </summary>
internal sealed class Placements(Source Source,Convert Convert,Materials Materials){
    internal const string File_=".手続き.json";
    private readonly HashSet<string> Done=new(StringComparer.Ordinal);
    /// <summary>ゲーム側が計算できる節と、書き出す項目。</summary>
    private static readonly Dictionary<string,(string Kind,string[] Members)> Known=new(StringComparer.Ordinal){
        ["PCGCreatePointsGridSettings"]=("格子",["GridExtents","CellSize","PointPosition"]),
        ["PCGCreatePointsSphereSettings"]=("球",["SphereGeneration","PointOrientation","Origin","Radius","GeodesicSubdivisions","Theta","Phi","LatitudinalStartAngle","LatitudinalEndAngle","LongitudinalStartAngle","LongitudinalEndAngle"]),
        ["PCGTransformPointsSettings"]=("変える",["OffsetMin","OffsetMax","bAbsoluteOffset","RotationMin","RotationMax","bAbsoluteRotation","ScaleMin","ScaleMax","bAbsoluteScale","bUniformScale","bRecomputeSeed"]),
        ["PCGDifferenceSettings"]=("引く",[]),
        ["PCGCollapseSettings"]=("点にする",[]),
        ["PCGDataFromActorSettings"]=("置いた物",[]),
        ["PCGGetActorPropertySettings"]=("値を読む",["PropertyName"]),
        ["PCGStaticMeshSpawnerSettings"]=("形を置く",[]),
        ["PCGGraphInputOutputSettings"]=("",[]),
    };
    internal void Write(Part Part,Pieces Result){
        var Graph="";
        if(UnrealText.Reference(Part.Value("Graph")) is { } Written){ Graph=UnrealImport.Source.Package(Written); }
        if(Graph.Length>0&&this.Done.Add(Graph)&&File.Exists(Source.File(Graph,".t3d"))&&this.Read(Graph) is { } Nodes){ UnrealImport.Source.Write(Source.AssetFile(UnrealImport.Source.Asset(Graph,File_)),Nodes); }
        Result.Add(Source.Root+".UE.UE手続き配置",new(){ ["図"]=Graph,["種"]=(int)Part.Number("Seed",42),["実行中"]=Part.Value("GenerationTrigger")=="GenerateAtRuntime" });
    }
    /// <summary>計算できない節を含む図は null。並べ直しが要るときに、ゲームが「未対応」と知らせる。</summary>
    private JsonArray? Read(string Graph){
        var Root=UnrealText.Parse(UnrealText.ReadFile(Source.File(Graph,".t3d"))).Children[0];
        var Nodes=Root.Children.Where(static Item=>Item.Class.EndsWith(".PCGNode",StringComparison.Ordinal)).ToDictionary(static Item=>Item.Name,StringComparer.Ordinal);
        var Result=new JsonArray();
        var Order=new HashSet<string>(StringComparer.Ordinal);
        var Whole=true;
        void Visit(UnrealObject Node){
            if(!Order.Add(Node.Name)){ return; }
            var Inputs=new JsonObject();
            foreach(var Pin in Node.Children.Where(static Item=>Item.Class.EndsWith(".PCGPin",StringComparison.Ordinal))){
                var From=new JsonArray();
                foreach(var (_,Text) in Pin.Rows("Edges")){
                    if(Before(Text) is { } Name&&Nodes.TryGetValue(Name,out var Giver)){
                        Visit(Giver);
                        From.Add(Name);
                    }
                }
                if(From.Count>0){ Inputs[Label(Pin)]=From; }
            }
            var Settings=SettingsOf(Root,Node);
            var Kind=Settings?.Class[(Settings.Class.LastIndexOf('.')+1)..]??"";
            if(Settings is null||!Known.TryGetValue(Kind,out var Row)){
                Whole=false;
                return;
            }
            if(Row.Kind.Length==0){ return; }
            var Values=new JsonObject{ ["種"]=(int)(uint)(long)UnrealText.Number(Settings.Get("Seed"),0xC35A9631) };
            foreach(var Name in Row.Members){
                if(Settings.Get(Name) is { } Text){ Values[Name]=Value(Text); }
            }
            if(Row.Kind=="形を置く"&&!this.Shape(Settings,Values)){ Whole=false; }
            if(Row.Kind=="置いた物"){
                var Selector=UnrealText.Struct(Settings.Get("ActorSelector"));
                if(Selector.GetValueOrDefault("ActorFilter")!="AllWorldActors"||UnrealText.Unquote(Selector.GetValueOrDefault("ActorSelectionTag")??"") is not { Length:>0 } Tag){ Whole=false; } else { Values["タグ"]=Tag; }
            }
            Result.Add(new JsonObject{ ["名前"]=Node.Name,["種類"]=Row.Kind,["入り口"]=Inputs,["値"]=Values });
        }
        foreach(var Node in Nodes.Values){ Visit(Node); }
        if(!Whole){ return null; }
        return Result;
    }
    /// <summary>この口へ入る線なら、出す側の節の名前。線は出す側の口の中にあり、受ける側だけが「節.口.線」と外から指す。</summary>
    private static string? Before(string Edge){
        if(UnrealText.Reference(Edge) is not { } Path){ return null; }
        var Steps=Path[(Path.LastIndexOf(':')+1)..].Split('.');
        if(Steps.Length!=3){ return null; }
        return Steps[0];
    }
    private static string Label(UnrealObject Pin)=>UnrealText.Unquote(UnrealText.Struct(Pin.Get("Properties")).GetValueOrDefault("Label")??"");
    private static UnrealObject? SettingsOf(UnrealObject Root,UnrealObject Node){
        if(UnrealText.Reference(Node.Get("SettingsInterface")) is not { } Path){ return null; }
        var Name=Path[(Path.LastIndexOfAny(['.',':'])+1)..];
        return Node.Children.Find(Item=>Item.Name==Name)??Root.Children.Find(Item=>Item.Name==Name);
    }
    /// <summary>置く形と材質。形が 1 つだけの物に限る。</summary>
    private bool Shape(UnrealObject Settings,JsonObject Values){
        var Rows=Settings.All().SelectMany(static Item=>Item.Rows("MeshEntries")).ToArray();
        if(Rows.Length!=1){ return false; }
        var Descriptor=UnrealText.Struct(UnrealText.Struct(Rows[0].Text).GetValueOrDefault("Descriptor"));
        if(Convert.Model(UnrealText.Reference(Descriptor.GetValueOrDefault("StaticMesh"))) is not { } Asset){ return false; }
        Values["形"]=Asset;
        Values["材質"]=string.Join('|',UnrealText.Struct(Descriptor.GetValueOrDefault("OverrideMaterials")).Values.Select(Item=>Materials.Import(UnrealText.Reference(Item))));
        return true;
    }
    private static JsonNode Value(string Text){
        if(Text is "True" or "False"){ return Text=="True"; }
        if(!Text.StartsWith('(')){
            if(double.TryParse(Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var Number)){ return Place.Round(Number); }
            return UnrealText.Unquote(Text);
        }
        var Row=UnrealText.Struct(Text);
        string[] Names=["X","Y","Z"];
        if(Row.ContainsKey("Pitch")||Row.ContainsKey("Yaw")||Row.ContainsKey("Roll")){ Names=["Pitch","Yaw","Roll"]; }
        return new JsonArray([.. Names.Select(Name=>(JsonNode)Place.Round(UnrealText.Number(Row.GetValueOrDefault(Name),0)))]);
    }
}
