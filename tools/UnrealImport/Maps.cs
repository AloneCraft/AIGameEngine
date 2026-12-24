using System.Text.Json;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport;
/// <summary>マップ 1 つを、場面 1 つに直す。Blueprint の物は、その場面を置いて、違う所だけを書く。</summary>
internal sealed class Maps(Source Source,Convert Convert,Blueprints Blueprints,Templates Templates,Code.Conversion Code,Sequences Sequences){
    /// <summary>エディターや世界の管理だけに使う物。</summary>
    private static readonly HashSet<string> Silent=new(StringComparer.Ordinal){
        "Brush","WorldSettings","GPULightmassSettingsActor","GameplayDebuggerPlayerManager","MassVisualizer","AbstractNavData","BuoyancyManager","LightmassImportanceVolume",
        "WorldDataLayers","WorldPartitionMiniMap","DefaultPhysicsVolume","NavigationData","RecastNavMesh","PrecomputedVisibilityVolume","CameraBlockingVolume","NavMeshBoundsVolume",
        "DocumentationActor","GroupActor",
    };
    /// <summary>見えなくても、図が場所を使う物。</summary>
    private static readonly HashSet<string> Aimed=new(StringComparer.Ordinal){ "PlayerStart","TargetPoint","TriggerBox","TriggerSphere","TriggerCapsule","TriggerVolume","CameraActor","CineCameraActor","NiagaraActor","Emitter","AmbientSound","LevelSequenceActor" };
    private sealed class Actor{
        internal required string Name { get; init; }
        internal required string Label { get; init; }
        internal required string Class { get; init; }
        internal string? Parent { get; init; }
        internal required Place World { get; init; }
        internal List<Part> Parts { get; }=[];
        internal UnrealObject? Values { get; init; }
        internal string RootName { get; set; }="";
        internal List<Actor> Children { get; }=[];
        /// <summary>部品ごとの、場面に書く中身。</summary>
        internal Dictionary<string,Pieces> Pieces { get; }=new(StringComparer.Ordinal);
    }
    /// <summary>マップごとの、始めの目の場所。見比べる絵を撮るときにも使う。</summary>
    internal readonly record struct View(string Name,string Scene,string Package,Place Start,int Actors);
    internal View Write(string Package){
        var Scene=Source.Root+".場面."+Source.NameOf(Package);
        var Text=UnrealText.Parse(UnrealText.ReadFile(Source.File(Package,".t3d")));
        var Objects=new Dictionary<string,UnrealObject>(StringComparer.Ordinal);
        foreach(var Item in Text.All().Where(static Item=>Item.Kind=="Actor")){ Objects.TryAdd(Item.Name,Item); }
        // 分けて読み込む地形の区画は、マップの文字の書き出しに入らないので、別に書き出してある。
        if(File.Exists(Source.File(Package,".ground.t3d"))){
            foreach(var Item in UnrealText.Parse(UnrealText.ReadFile(Source.File(Package,".ground.t3d"))).Children){ Objects.TryAdd(Item.Name,Item); }
        }
        using var Document=JsonDocument.Parse(File.ReadAllText(Source.File(Package,".map.json")));
        var Actors=new List<Actor>();
        var Spawns=new List<Actor>();
        foreach(var Row in Document.RootElement.EnumerateArray()){
            Actors.Add(this.Read(Row,Objects));
            if(!Actors[^1].Class.EndsWith(".LevelSequenceActor",StringComparison.Ordinal)||UnrealImport.Sequences.AssetOf(Actors[^1].Values) is not { } Sequence){ continue; }
            foreach(var (Key,Template) in Sequences.Spawned(Sequence).ToArray()){
                var Name=Actors[^1].Name+"/"+Key;
                Objects[Name]=Template;
                Spawns.Add(this.Read(UnrealImport.Sequences.Row(Name,Template),Objects));
            }
        }
        Actors.AddRange(Spawns);
        var ByName=new Dictionary<string,Actor>(StringComparer.Ordinal);
        foreach(var Item in Actors){ ByName.TryAdd(Item.Name,Item); }
        var Top=new List<Actor>();
        foreach(var Item in Actors){
            if(Item.Parent is { } Parent&&ByName.TryGetValue(Parent,out var Holder)&&Holder!=Item){ Holder.Children.Add(Item); } else { Top.Add(Item); }
        }
        foreach(var Item in Top){ this.Prepare(Package,Item,Place.Identity); }
        foreach(var Item in Actors){ this.Connect(Item,ByName); }
        var Children=new JsonArray();
        // UE は、後処理の設定が無い場所でも、明るさを自動で合わせる。
        Children.Add(new JsonObject{ ["id"]=UnrealImport.Source.Id(Package+":既定の露出"),["name"]="既定の露出",["components"]=new JsonArray(
            Component("CSharpGameEngine.Runtime.Lighting.PostProcessVolume",UnrealImport.Convert.PostProcess(null,true,-1000,0,[1,1,1]))),["children"]=new JsonArray() });
        foreach(var Item in Top){
            if(this.Node(Package,Item,Place.Identity) is { } Node){ Children.Add(Node); }
        }
        var Root=new JsonObject{ ["id"]=UnrealImport.Source.Id(Package),["name"]=Scene[(Scene.LastIndexOf('.')+1)..],["components"]=new JsonArray(
            Component(UnrealImport.Convert.TransformType,[]),Component("CSharpGameEngine.Runtime.Lighting.GlobalDistanceField",[]),Component(Source.Root+".マップの根",this.Rules(Package)),Component(Source.Root+".UE.UE物",new(){ ["名前"]="レベル",["クラス"]=Package+UnrealImport.Code.Conversion.LevelSuffix,["置いた物"]=true })),["children"]=Children };
        foreach(var (Name,Members) in Code.Components(Package+UnrealImport.Code.Conversion.LevelSuffix,[.. Code.Defaults(Package+UnrealImport.Code.Conversion.LevelSuffix)],true,true)){ ((JsonArray)Root["components"]!).Add(Component(Name,Members)); }
        Differences.WriteScene(Source,"場面",Scene,Root,null);
        var Start=Actors.Find(static Item=>Item.Class.EndsWith(".PlayerStart",StringComparison.Ordinal))?.World??new Place(0,0,200,0,0,0,1,1,1,1);
        return new(Scene[(Scene.LastIndexOf('.')+1)..],Scene,Package,Start,Actors.Count);
    }
    /// <summary>マップの決まり（GameMode）と、それが決める体・操る人・画面のクラス。</summary>
    private JsonObject Rules(string Package){
        var Result=new JsonObject();
        if(!File.Exists(Source.File(Package,".world.json"))){ return Result; }
        using var Document=JsonDocument.Parse(File.ReadAllText(Source.File(Package,".world.json")));
        if(Document.RootElement.GetProperty("gameMode").GetString() is not { Length:>0 } Class){ return Result; }
        Result["決まり"]=Class;
        var Layers=Code.Defaults(UnrealImport.Source.Package(Class)).ToArray();
        foreach(var (Name,Member) in new[]{ ("DefaultPawnClass","体"),("PlayerControllerClass","操る人"),("HUDClass","画面") }){
            var Value=Layers.Select(Item=>Item?.Get(Name)).FirstOrDefault(static Item=>Item is not null);
            if(UnrealText.Reference(Value) is { } Found){ Result[Member]=Found; }
        }
        return Result;
    }
    private static JsonObject Component(string Type,JsonObject Members)=>new(){ ["type"]=Type,["members"]=Members };
    private Actor Read(JsonElement Row,Dictionary<string,UnrealObject> Objects){
        var Name=Row.GetProperty("name").GetString()!;
        Objects.TryGetValue(Name,out var Values);
        var Result=new Actor{ Name=Name,Label=Row.GetProperty("label").GetString()!,Class=Row.GetProperty("class").GetString()!,
            Parent=Row.GetProperty("parent").GetString(),World=Place.Read(Row.GetProperty("world")),Values=Values };
        var Hidden=UnrealText.Bool(Values?.Get("bHidden"),false);
        var Movement=Blueprints.Find(Result.Class)?.Movement;
        foreach(var Item in Row.GetProperty("components").EnumerateArray()){
            var Part=UnrealImport.Part.Read(Item);
            if(Part.Class=="CharacterMovementComponent"){
                foreach(var Template in Templates.Of(Values?.Children.Find(Object=>Object.Name==Part.Name)?.Archetype)){ Part.Take(Template); }
                Part.Take(Values?.Children.Find(Object=>Object.Name==Part.Name));
                if(Movement is not null){ Part.Inherit(Movement); }
                Movement=Part;
            }
            if(!Part.HasPlace){ continue; }
            var Own=Values?.Children.Find(Object=>Object.Name==Part.Name);
            if(Blueprints.Find(Result.Class)?.Parts.GetValueOrDefault(Part.Name) is { } Origin){ Part.Inherit(Origin); }
            foreach(var Template in Templates.Of(Own?.Archetype)){ Part.Take(Template); }
            Part.Take(Own);
            Part.Owner=Values;
            if(Hidden){ Part.Visible=false; }
            Result.Parts.Add(Part);
        }
        var Names=Result.Parts.Select(static Item=>Item.Name).ToHashSet(StringComparer.Ordinal);
        var Root=Result.Parts.Find(Item=>Item.Parent is null||!Names.Contains(Item.Parent));
        if(Root is null){ return Result; }
        Result.RootName=Root.Name;
        Root.Parent=null;
        Part.MarkWalker(Movement,Root,Result.Parts);
        var ByName=new Dictionary<string,Part>(StringComparer.Ordinal);
        foreach(var Part in Result.Parts){ ByName.TryAdd(Part.Name,Part); }
        foreach(var Part in Result.Parts){
            if(Part==Root){ continue; }
            if(Part.Parent is null||!ByName.ContainsKey(Part.Parent)){ Part.Parent=Root.Name; }
            Part.Relative=Part.World.RelativeTo(ByName[Part.Parent].World);
        }
        return Result;
    }
    /// <summary>親から見た置き方を決め、部品の中身を作る。関節は別の物の部品も見るので、書く前に全部の物を作っておく。</summary>
    private void Prepare(string Package,Actor Item,Place Holder){
        if(Silent.Contains(Item.Class[(Item.Class.LastIndexOf('.')+1)..])){ return; }
        var World=Item.World;
        if(Item.Parts.Find(Part=>Part.Name==Item.RootName) is { } Root){
            World=Root.World;
            Root.Relative=World.RelativeTo(Holder);
        }
        foreach(var Part in Item.Parts){
            if(!Item.Pieces.ContainsKey(Part.Name)){ Item.Pieces.Add(Part.Name,Convert.Of(Part,Package+":"+Item.Name+":"+Part.Name)); }
        }
        foreach(var Child in Item.Children){ this.Prepare(Package,Child,World); }
    }
    private void Connect(Actor Item,Dictionary<string,Actor> ByName){
        foreach(var Part in Item.Parts.Where(Joints.Is)){
            if(!Item.Pieces.TryGetValue(Part.Name,out var Own)){ continue; }
            var Mass=double.PositiveInfinity;
            Joints.End? Resolve(Joints.End? End){
                if(End is not { } Known){ return null; }
                var Holder=Item;
                if(Known.Actor.Length>0&&!ByName.TryGetValue(Known.Actor,out Holder)){
                    Source.Miss("関節：つなぎ先が見つからない物");
                    return null;
                }
                if(Known.Part.Length==0){ Known=Known with { Part=Holder.RootName }; }
                if(Holder==Item){ Known=Known with { Actor="" }; }
                if(!Holder.Pieces.TryGetValue(Known.Part,out var Body)){
                    Source.Miss("関節：つなぎ先が見つからない物");
                    return null;
                }
                Joints.Mark(Source,Body,Known);
                if(Joints.MassOf(Body) is > 0 and var Weight){ Mass=Math.Min(Mass,Weight); }
                return Known;
            }
            var (First,Second)=Joints.Ends(Part);
            Joints.Write(Source,Part,Own,Resolve(First),Resolve(Second),Mass);
        }
    }
    private JsonObject? Node(string Package,Actor Item,Place Holder){
        var Class=Item.Class[(Item.Class.LastIndexOf('.')+1)..];
        if(Silent.Contains(Class)){ return null; }
        var Key=Package+":"+Item.Name;
        var Id=UnrealImport.Source.Id(Key);
        var Result=new JsonObject{ ["id"]=Id,["name"]=Item.Label };
        var Root=Item.Parts.Find(Part=>Part.Name==Item.RootName);
        var World=Item.World;
        if(Root is not null){ World=Root.World; }
        var Attached=new JsonArray();
        foreach(var Child in Item.Children){
            if(this.Node(Package,Child,World) is { } Node){ Attached.Add(Node); }
        }
        if(Root is null){
            if(Attached.Count==0){ return null; }
            Result["components"]=new JsonArray(Component(UnrealImport.Convert.TransformType,World.RelativeTo(Holder).ToTransform()));
            Result["children"]=Attached;
            return Result;
        }
        // 図のある物は、見えない部品も図が使う。
        var Type=Source.Package(Item.Class);
        var Coded=Code.Has(Type);
        if(!Coded){ Type=Item.Class; }
        var Pieces=Item.Pieces;
        var Placed=new HashSet<string>(StringComparer.Ordinal);
        var Children=new Dictionary<string,List<Part>>(StringComparer.Ordinal);
        var Base=Blueprints.Find(Item.Class);
        if(Base is not null&&Base.RootName!=Root.Name){
            Source.Miss("根の部品が Blueprint と違うので、部品を直に書いた物");
            Base=null;
        }
        foreach(var Part in Item.Parts){
            if(!Placed.Add(Part.Name)){ continue; }
            if(Part==Root||Base is not null&&Base.Parts.ContainsKey(Part.Name)){ continue; }
            if(!Children.TryGetValue(Part.Parent!,out var List)){ Children.Add(Part.Parent!,List=[]); }
            List.Add(Part);
        }
        JsonArray ChildrenOf(string Name){
            var Nodes=new JsonArray();
            if(!Children.TryGetValue(Name,out var List)){ return Nodes; }
            foreach(var Part in List){
                var Under=ChildrenOf(Part.Name);
                // 何も描かず、子も無い物は、エディターの印なので置かない。
                if(Under.Count==0&&Pieces[Part.Name].Bare&&!Coded){ continue; }
                Nodes.Add(new JsonObject{ ["id"]=UnrealImport.Source.Id(Key+":"+Part.Name),["name"]=Part.Name,["components"]=Pieces[Part.Name].ToJson(),["children"]=Under });
            }
            return Nodes;
        }
        if(Class is "PostProcessVolume"){ this.PostProcess(Item,Pieces[Root.Name]); }
        var Inside=ChildrenOf(Root.Name);
        if(Base is null&&Inside.Count==0&&Attached.Count==0&&Pieces[Root.Name].Bare&&!Coded&&!Aimed.Contains(Class)){
            if(Class is not("StaticMeshActor" or "InstancedFoliageActor" or "TextRenderActor" or "Note" or "Actor")){ Source.Miss("置いた物："+Class); }
            return null;
        }
        if(Base is not null){
            Result["scene"]=Base.Scene;
            Result["components"]=Differences.Between(Base.Pieces[Root.Name],Pieces[Root.Name],out var Removed);
            if(Removed.Count>0){ Result["removeComponents"]=Removed; }
            var Overrides=Differences.Overrides(Base,Pieces,Pieces.ContainsKey,Name=>{
                if(Name==Base.RootName){ return []; }
                return ChildrenOf(Name);
            });
            if(Overrides.Count>0){ Result["overrides"]=Overrides; }
        } else {
            Result["components"]=Pieces[Root.Name].ToJson();
        }
        // 図から見える名前と、図の変数の、置いた物での値。
        var Written=(JsonArray)Result["components"]!;
        UnrealObject?[] Layers=[Item.Values];
        if(Base is null){ Layers=[Item.Values,.. Code.Defaults(Type)]; }
        var Mark=new JsonObject{ ["名前"]=Item.Name,["クラス"]=Type,["置いた物"]=true };
        if(Convert.Tags(Layers,"Tags") is { Length:>0 } Tags){ Mark["タグ"]=Tags; }
        if(Item.Values?.Get("AutoReceiveInput") is { } Receives){ Mark["入力を受ける"]=Receives=="Player0"; }
        Written.Add(Component(Source.Root+".UE.UE物",Mark));
        if(Item.Values?.Get("AutoPossessPlayer")=="Player0"){ Written.Add(Component(Source.Root+".UE.UE体",new(){ ["操られる"]=true })); }
        if(Class=="LevelSequenceActor"&&UnrealImport.Sequences.AssetOf(Item.Values) is { } Sequence){
            var Settings=UnrealText.Struct(Item.Values!.Get("PlaybackSettings"));
            var Members=new JsonObject{ ["素材"]=Sequence,["自動"]=UnrealText.Bool(Settings.GetValueOrDefault("bAutoPlay"),false),
                ["回数"]=(int)UnrealText.Number(UnrealText.Struct(Settings.GetValueOrDefault("LoopCount")).GetValueOrDefault("Value"),0),["終わり方"]=Settings.GetValueOrDefault("FinishCompletionStateOverride")??"" };
            if(UnrealText.Bool(Item.Values.Get("bOverrideInstanceData"),false)&&UnrealText.Reference(Item.Values.Children.Find(static Child=>Child.Name=="InstanceData")?.Get("TransformOriginActor")) is { } Origin){ Members["基準"]=Origin[(Origin.LastIndexOf('.')+1)..]; }
            Written.Add(Component(Source.Root+".UE.UE時間割",Members));
            foreach(var (Name,Values) in Code.Components(Sequence+UnrealImport.Code.Conversion.DirectorSuffix,[],true,true)){ Written.Add(Component(Name,Values)); }
        }
        foreach(var (Name,Members) in Code.Components(Type,Layers,Base is null,false)){ Written.Add(Component(Name,Members)); }
        foreach(var Node in Attached.ToArray()){
            Attached.Remove(Node);
            Inside.Add(Node);
        }
        Result["children"]=Inside;
        return Result;
    }
    private void PostProcess(Actor Item,Pieces Root){
        var Values=Item.Values;
        if(Values is null||!UnrealText.Bool(Values.Get("bEnabled"),true)){ return; }
        var Builder=Values.Children.Find(static Child=>Child.Class.EndsWith("CubeBuilder",StringComparison.Ordinal));
        double Side(string Name)=>UnrealText.Number(Builder?.Get(Name),200)*0.005;
        Root.Add("CSharpGameEngine.Runtime.Lighting.PostProcessVolume",UnrealImport.Convert.PostProcess(Values.Get("Settings"),UnrealText.Bool(Values.Get("bUnbound"),false),
            UnrealText.Number(Values.Get("Priority"),0),UnrealText.Number(Values.Get("BlendRadius"),100),[Side("X"),Side("Z"),Side("Y")]));
    }
}
