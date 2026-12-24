using System.Text.Json;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport;
/// <summary>Blueprint 1 つ。部品の木を場面 1 つに直す。親の Blueprint があれば、その場面を受け継ぎ、違う所だけを書く。</summary>
internal sealed class Blueprint{
    internal required string Package { get; init; }
    internal required string Scene { get; init; }
    internal Blueprint? Base { get; init; }
    internal required string RootName { get; init; }
    internal required string RootId { get; init; }
    /// <summary>歩く体の、歩き方の部品。</summary>
    internal Part? Movement { get; init; }
    /// <summary>自分の部品と、受け継いだ部品のすべて。値は、この Blueprint での値。</summary>
    internal Dictionary<string,Part> Parts { get; }=new(StringComparer.Ordinal);
    /// <summary>この場面の中での、部品ごとの物の id。</summary>
    internal Dictionary<string,string> Ids { get; }=new(StringComparer.Ordinal);
    internal Dictionary<string,Pieces> Pieces { get; }=new(StringComparer.Ordinal);
    /// <summary>根から <paramref name="Name"/> までの間に、<paramref name="Names"/> のどれかがあるか。</summary>
    internal bool IsUnder(string Name,HashSet<string> Names){
        for(var Parent=this.Parts[Name].Parent;Parent is not null&&this.Parts.TryGetValue(Parent,out var Part);Parent=Part.Parent){
            if(Names.Contains(Parent)){ return true; }
        }
        return false;
    }
}
internal sealed class Blueprints(Source Source,Convert Convert,Code.Conversion Code){
    private readonly Dictionary<string,Blueprint?> Loaded=new(StringComparer.Ordinal);
    internal Widgets Screens { get; }=new(Source);
    internal IEnumerable<Blueprint> All=>this.Loaded.Values.Where(static Item=>Item is not null)!;
    /// <summary>クラスの場所（<c>/Game/A/BP.BP_C</c>）から。場面にする部品が無い物や、書き出しに無い物は null。</summary>
    internal Blueprint? Find(string? ClassPath){
        if(ClassPath is null||ClassPath.StartsWith("/Script/",StringComparison.Ordinal)){ return null; }
        var Package=Source.Package(ClassPath);
        if(this.Loaded.TryGetValue(Package,out var Known)){ return Known; }
        this.Loaded.Add(Package,null);
        var File_=Source.File(Package,".parts.json");
        var Written="{\"components\":[]}";
        if(File.Exists(File_)){ Written=File.ReadAllText(File_); } else if(!Code.HasScene(Package)){ return null; }
        using var Document=JsonDocument.Parse(Written);
        var Parts=new List<Part>();
        var Moves=Code.Calls(Package,"SetSimulatePhysics");
        Part? Movement=null;
        foreach(var Row in Document.RootElement.GetProperty("components").EnumerateArray()){
            var Part=UnrealImport.Part.Read(Row);
            if(Part.Class=="CharacterMovementComponent"){
                Part.Take(UnrealText.Parse(Row.GetProperty("values").GetString()!).Children.FirstOrDefault());
                Movement=Part;
            }
            if(!Part.HasPlace){ continue; }
            Part.Take(UnrealText.Parse(Row.GetProperty("values").GetString()!).Children.FirstOrDefault());
            Part.MayMove=Moves;
            Parts.Add(Part);
        }
        if(Code.HasScene(Package)&&this.Screens.Read(Package) is { } Cards){ Parts=Cards; }
        if(Parts.Count==0){
            // 部品の無い物も、図は動く。
            if(!Code.HasScene(Package)){ return null; }
            Parts.Add(new(){ Name="DefaultSceneRoot",Class="SceneComponent",ClassPath="/Script/Engine.SceneComponent",HasPlace=true });
        }
        string? Parent=null;
        if(Document.RootElement.TryGetProperty("parent",out var ParentValue)&&ParentValue.ValueKind==JsonValueKind.String){ Parent=ParentValue.GetString(); }
        var Base=this.Find(Parent);
        var Root=Parts.Find(static Item=>Item.Parent is null)??Parts[0];
        if(Base?.Movement is { } Walked){
            Movement??=Walked;
            Movement.Inherit(Walked);
        }
        // 根が違う Blueprint は、受け継がずに自分だけで書く。
        if(Base is not null&&Base.RootName!=Root.Name){ Base=null; }
        var Result=new Blueprint{ Package=Package,Scene=Source.Root+".部品."+Source.NameOf(Package),Base=Base,RootName=Root.Name,RootId=UnrealImport.Source.Id(Package),Movement=Movement };
        foreach(var Part in Parts){
            // UE は、根の部品の場所と向きを使わず、置いた場所を使う。
            if(Part==Root){ Part.Relative=Place.Identity with { Sx=Part.Relative.Sx,Sy=Part.Relative.Sy,Sz=Part.Relative.Sz }; } else if(Part.Parent is null||!Parts.Exists(Item=>Item.Name==Part.Parent)){ Part.Parent=Root.Name; }
            if(Base is not null&&Base.Parts.TryGetValue(Part.Name,out var Inherited)){ Part.Inherit(Inherited); }
        }
        Part.MarkWalker(Movement,Root,Parts);
        foreach(var Part in Parts){
            Result.Parts[Part.Name]=Part;
            Result.Pieces[Part.Name]=Convert.Of(Part,Package+":"+Part.Name);
            var Id=UnrealImport.Source.Id(Package+":"+Part.Name);
            if(Part==Root){ Id=""; } else if(Base is not null&&Base.Ids.TryGetValue(Part.Name,out var Inner)){ Id=Result.RootId+"/"+Inner; }
            Result.Ids[Part.Name]=Id;
        }
        foreach(var Part in Parts.Where(Joints.Is)){
            var (First,Second)=Joints.Ends(Part);
            var Mass=double.PositiveInfinity;
            foreach(var End in new[]{ First,Second }){
                if(End is not { } Tied||!Result.Pieces.TryGetValue(Tied.Part,out var Body)){ continue; }
                Joints.Mark(Source,Body,Tied);
                if(Joints.MassOf(Body) is > 0 and var Own){ Mass=Math.Min(Mass,Own); }
            }
            Joints.Write(Source,Part,Result.Pieces[Part.Name],First,Second,Mass);
        }
        this.Loaded[Package]=Result;
        return Result;
    }
    /// <summary>乗り移れる体（Pawn）なら、目の高さなど。</summary>
    private static IEnumerable<(string,JsonObject)> Pawn(Source Source,IEnumerable<UnrealObject?> Layers){
        var Written=Layers.ToArray();
        string? Value(string Name)=>Written.Select(Item=>Item?.Get(Name)).FirstOrDefault(static Item=>Item is not null);
        if(Value("BaseEyeHeight") is not { } Eye){ yield break; }
        yield return (Source.Root+".UE.UE体",new(){ ["目の高さ"]=Place.Round(UnrealText.Number(Eye,64)),["向きを合わせる"]=UnrealText.Bool(Value("bUseControllerRotationYaw"),false),
            ["操られる"]=(Value("AutoPossessPlayer")??"Disabled")=="Player0" });
    }
    /// <summary>場面のファイルを書く。</summary>
    internal void Write(Blueprint Item){
        var Layers=Code.Defaults(Item.Package).ToArray();
        if(Item.Base is not null){ Layers=[.. Layers.Take(1)]; }
        var Mark=new JsonObject{ ["クラス"]=Item.Package,["タグ"]=Convert.Tags(Layers,"Tags") };
        if(Code.Defaults(Item.Package).FirstOrDefault()?.Get("AutoReceiveInput")=="Player0"){ Mark["入力を受ける"]=true; }
        (string,JsonObject)[] Extra=[(Source.Root+".UE.UE物",Mark),.. Pawn(Source,Code.Defaults(Item.Package)),.. Code.Components(Item.Package,Layers,Item.Base is null,true)];
        var Root=new JsonObject{ ["id"]=Item.RootId,["name"]=Item.Scene[(Item.Scene.LastIndexOf('.')+1)..] };
        var Children=new Dictionary<string,List<string>>(StringComparer.Ordinal);
        foreach(var Part in Item.Parts.Values){
            if(Part.Name==Item.RootName||Item.Base is not null&&Item.Base.Parts.ContainsKey(Part.Name)){ continue; }
            if(!Children.TryGetValue(Part.Parent!,out var List)){ Children.Add(Part.Parent!,List=[]); }
            List.Add(Part.Name);
        }
        JsonObject Node(string Name){
            var Result=new JsonObject{ ["id"]=Item.Ids[Name],["name"]=Name };
            if(this.Find(Item.Parts[Name].Nested) is { } Inside){ Result["scene"]=Inside.Scene; }
            Result["components"]=Item.Pieces[Name].ToJson();
            Result["children"]=ChildrenOf(Name);
            return Result;
        }
        JsonArray ChildrenOf(string Name){
            if(!Children.TryGetValue(Name,out var List)){ return []; }
            return [.. List.Select(Child=>(JsonNode)Node(Child))];
        }
        if(Item.Base is { } Base){
            Root["scene"]=Base.Scene;
            var Changed=Differences.Between(Base.Pieces[Item.RootName],Item.Pieces[Item.RootName],out var Removed);
            foreach(var (Type,Members) in Extra){ Changed.Add(new JsonObject{ ["type"]=Type,["members"]=Members }); }
            Root["components"]=Changed;
            if(Removed.Count>0){ Root["removeComponents"]=Removed; }
            Root["overrides"]=Differences.Overrides(Base,Item.Pieces,Name=>Item.Parts.ContainsKey(Name),Name=>{
                if(Name==Base.RootName){ return []; }
                return ChildrenOf(Name);
            });
        } else {
            var Components=Item.Pieces[Item.RootName].ToJson();
            foreach(var (Type,Members) in Extra){ Components.Add(new JsonObject{ ["type"]=Type,["members"]=Members }); }
            Root["components"]=Components;
        }
        Root["children"]=ChildrenOf(Item.RootName);
        Differences.WriteScene(Source,"部品",Item.Scene,Root,null);
    }
}
/// <summary>受け継いだ場面との違いを書く。</summary>
internal static class Differences{
    internal static JsonArray Between(Pieces Before,Pieces After,out JsonArray Removed){
        var Changed=new JsonArray();
        Removed=[];
        foreach(var (Type,Members) in After.Items){
            var Old=Before.Items.Find(Item=>Item.Type==Type);
            if(Old.Type is not null&&JsonNode.DeepEquals(Old.Members,Members)){ continue; }
            var Written=(JsonObject)Members.DeepClone();
            if(Old.Type is not null){
                // 書いた値だけが変わるので、同じ値は省く。無くなった値があるときは、部品ごと置き換える必要がある。
                foreach(var (Name,Value) in Old.Members){
                    if(Members.ContainsKey(Name)&&JsonNode.DeepEquals(Value,Members[Name])){ Written.Remove(Name); }
                }
            }
            Changed.Add(new JsonObject{ ["type"]=Type,["members"]=Written });
        }
        foreach(var (Type,_) in Before.Items){
            if(!After.Items.Exists(Item=>Item.Type==Type)){ Removed.Add(Type); }
        }
        return Changed;
    }
    internal static JsonArray Overrides(Blueprint Base,Dictionary<string,Pieces> Pieces,Func<string,bool> Exists,Func<string,JsonArray> Children){
        var Result=new JsonArray();
        var Gone=Base.Parts.Keys.Where(Name=>!Exists(Name)).ToHashSet(StringComparer.Ordinal);
        foreach(var Name in Base.Parts.Keys){
            if(Name==Base.RootName||Base.IsUnder(Name,Gone)){ continue; }
            if(Gone.Contains(Name)){
                Result.Add(new JsonObject{ ["node"]=Base.Ids[Name],["removed"]=true });
                continue;
            }
            var Changed=Between(Base.Pieces[Name],Pieces[Name],out var Removed);
            var Added=Children(Name);
            if(Changed.Count==0&&Removed.Count==0&&Added.Count==0){ continue; }
            var Entry=new JsonObject{ ["node"]=Base.Ids[Name] };
            if(Changed.Count>0){ Entry["components"]=Changed; }
            if(Removed.Count>0){ Entry["removeComponents"]=Removed; }
            if(Added.Count>0){ Entry["children"]=Added; }
            Result.Add(Entry);
        }
        return Result;
    }
    internal static void WriteScene(Source Source,string Folder,string Scene,JsonObject Root,int? Startup){
        var Dot=Scene.LastIndexOf('.');
        var Document=new JsonObject{ ["$schema"]="../../.cge/scene.schema.json",["schemaVersion"]=3,["namespace"]=Scene[..Dot],["className"]=Scene[(Dot+1)..] };
        if(Startup is { } Order){ Document["startupOrder"]=Order; }
        Document["root"]=Root;
        UnrealImport.Source.Write(Path.Combine(Source.Game,"Scenes",Folder,Scene[(Dot+1)..]+".json"),Document);
    }
}
