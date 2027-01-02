using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>マップ 1 つを、場面 1 つに直す。Blueprint の物は、その場面を置いて、違う所だけを書く。</summary>
internal sealed class Maps(Source Source,Convert Convert,Blueprints Blueprints,Templates Templates,Code.Conversion Code,Sequences Sequences){
    /// <summary>エディターや世界の管理だけに使う物。</summary>
    private static readonly HashSet<string> Silent=new(StringComparer.Ordinal){
        "Brush","WorldSettings","GPULightmassSettingsActor","GameplayDebuggerPlayerManager","MassVisualizer","AbstractNavData","BuoyancyManager","LightmassImportanceVolume",
        "WorldDataLayers","WorldPartitionMiniMap","DefaultPhysicsVolume","NavigationData","RecastNavMesh","PrecomputedVisibilityVolume","CameraBlockingVolume","NavMeshBoundsVolume",
        "DocumentationActor","GroupActor","ZoneShape","ZoneGraphData",
        // 編集画面に線だけが見える。
        "BrushShape",
    };
    /// <summary>見えなくても、図が場所を使う物。</summary>
    private static readonly HashSet<string> Aimed=new(StringComparer.Ordinal){"PlayerStart","TargetPoint","TriggerBox","TriggerSphere","TriggerCapsule","TriggerVolume","CameraActor","CineCameraActor","NiagaraActor","Emitter","AmbientSound","LevelSequenceActor"};
    private sealed class Actor{
        internal required string Name{get;init;}
        internal required string Label{get;init;}
        internal required string Class{get;init;}
        internal string? Parent{get;init;}
        internal required Place World{get;init;}
        internal List<Part> Parts{get;}=[];
        internal UnrealObject? Values{get;init;}
        internal string RootName{get;set;}="";
        internal List<Actor> Children{get;}=[];
        /// <summary>部品ごとの、場面に書く中身。</summary>
        internal Dictionary<string,Pieces> Pieces{get;}=new(StringComparer.Ordinal);
    }
    /// <summary>マップごとの、始めの目の場所。見比べる絵を撮るときにも使う。</summary>
    internal readonly record struct View(string Name,string Scene,string Package,Place Start,int Actors);
    /// <summary>今のマップの組（データレイヤー）。素材の場所から、「マップの中での名前=始めの状態」へ。</summary>
    private Dictionary<string,string> Layers=[];
    private static Dictionary<string,string> LayersIn(IEnumerable<UnrealObject> Actors)=>Actors.Where(static Item=>Item.Class.EndsWith(".WorldDataLayers",StringComparison.Ordinal))
        .SelectMany(static Item=>Item.Children).Where(static Item=>Item.Get("DataLayerAsset") is not null)
        .ToDictionary(static Item=>UnrealImport.Source.Package(UnrealText.Reference(Item.Get("DataLayerAsset"))??""),static Item=>Item.Name+"="+(Item.Get("InitialRuntimeState")??"Unloaded"),StringComparer.Ordinal);
    private string LayersOf(UnrealObject Actor)=>string.Join(';',Actor.Rows("DataLayerAssets").Select(Item=>this.Layers.GetValueOrDefault(UnrealImport.Source.Package(UnrealText.Unquote(Item.Text)))).Where(static Item=>Item is not null));
    internal View Write(string Package){
        var Scene=Source.Root+".場面."+Source.NameOf(Package);
        var Text=UnrealText.Parse(UnrealText.ReadFile(Source.File(Package,".t3d")));
        var Objects=new Dictionary<string,UnrealObject>(StringComparer.Ordinal);
        foreach(var Item in Text.All().Where(static Item=>Item.Kind=="Actor")){Objects.TryAdd(Item.Name,Item);}
        this.Layers=LayersIn(Objects.Values);
        // 分けて読み込む地形の区画は、マップの文字の書き出しに入らないので、別に書き出してある。
        if(File.Exists(Source.File(Package,".ground.t3d"))){
            foreach(var Item in UnrealText.Parse(UnrealText.ReadFile(Source.File(Package,".ground.t3d"))).Children){Objects.TryAdd(Item.Name,Item);}
        }
        using var Document=JsonDocument.Parse(File.ReadAllText(Source.File(Package,".map.json")));
        var Actors=new List<Actor>();
        var Spawns=new List<Actor>();
        foreach(var Row in Document.RootElement.EnumerateArray()){
            // 中のマップの物は、そのマップ自身の場面に書く。
            if(!Row.GetProperty("level").GetString()!.StartsWith(Package+".",StringComparison.Ordinal)){continue;}
            Actors.Add(this.Read(Row,Objects));
            if(!Actors[^1].Class.EndsWith(".LevelSequenceActor",StringComparison.Ordinal)||UnrealImport.Sequences.AssetOf(Actors[^1].Values) is not {} Sequence){continue;}
            foreach(var (Key,Template) in Sequences.Spawned(Sequence).ToArray()){
                var Name=Actors[^1].Name+"/"+Key;
                Objects[Name]=Template;
                Spawns.Add(this.Read(UnrealImport.Sequences.Row(Name,Template),Objects));
            }
        }
        Actors.AddRange(Spawns);
        var ByName=new Dictionary<string,Actor>(StringComparer.Ordinal);
        foreach(var Item in Actors){ByName.TryAdd(Item.Name,Item);}
        var Top=new List<Actor>();
        foreach(var Item in Actors){
            if(Item.Parent is {} Parent&&ByName.TryGetValue(Parent,out var Holder)&&Holder!=Item){Holder.Children.Add(Item);}else{Top.Add(Item);}
        }
        // 引き寄せられる体は、骨ごとの剛体を後から使う。
        foreach(var Name in Actors.SelectMany(static Item=>Item.Parts).Where(UnrealImport.Code.Pulls.Is).SelectMany(UnrealImport.Code.Pulls.Targets).ToHashSet(StringComparer.Ordinal)){
            foreach(var Part in ByName.GetValueOrDefault(Name)?.Parts??[]){(Part.MayMove,Part.MayLimp)=(true,true);}
        }
        // どこでも効く後処理は、中だけで効く後処理の下に重なる。
        this.Everywhere=[.. Actors.Where(static Item=>Item.Class.EndsWith(".PostProcessVolume",StringComparison.Ordinal)&&Item.Values is {} Values&&UnrealText.Bool(Values.Get("bEnabled"),true)&&UnrealText.Bool(Values.Get("bUnbound"),false))
            .Select(static Item=>(UnrealText.Number(Item.Values!.Get("Priority"),0),Item.Values.Get("Settings"))).OrderBy(static Item=>Item.Item1)];
        foreach(var Item in Actors.Where(static Item=>Item.Class.EndsWith(".ZoneGraphData",StringComparison.Ordinal)&&Item.Values is not null)){Code.Crowds.AddLanes(Package,Item.Values!);}
        foreach(var Item in Top){this.Prepare(Package,Item,Place.Identity);}
        foreach(var Item in Actors){this.Connect(Item,ByName);}
        var Children=new JsonArray();
        // UE は、後処理の設定が無い場所でも、明るさを自動で合わせる。
        Children.Add(new JsonObject{["id"]=UnrealImport.Source.Id(Package+":既定の露出"),["name"]="既定の露出",["components"]=new JsonArray(
            Component("AIGameEngine.Runtime.Lighting.PostProcessVolume",UnrealImport.Convert.PostProcess([],true,-1000,0,[1,1,1],Source))),["children"]=new JsonArray()});
        foreach(var Item in Top){
            if(this.Node(Package,Item,Place.Identity) is {} Node){Children.Add(Node);}
            if(Walkable(Package,Item) is {} Area){Children.Add(Area);}
        }
        var Root=new JsonObject{["id"]=UnrealImport.Source.Id(Package),["name"]=Scene[(Scene.LastIndexOf('.')+1)..],["components"]=new JsonArray(
            Component(UnrealImport.Convert.TransformType,[]),Component("AIGameEngine.Runtime.Lighting.GlobalDistanceField",[]),Component(Source.Root+".マップの根",this.Rules(Package,Actors)),Component(Source.Root+".UE.UE物",new(){["名前"]="レベル",["クラス"]=Package+UnrealImport.Code.Conversion.LevelSuffix,["置いた物"]=true})),["children"]=Children};
        foreach(var (Name,Members) in Code.Components(Package+UnrealImport.Code.Conversion.LevelSuffix,[.. Code.Defaults(Package+UnrealImport.Code.Conversion.LevelSuffix)],true,true)){((JsonArray)Root["components"]!).Add(Component(Name,Members));}
        Differences.WriteScene(Source,"場面",Scene,Root,null);
        var Start=Actors.Find(static Item=>Item.Class.EndsWith(".PlayerStart",StringComparison.Ordinal))?.World??new Place(0,0,200,0,0,0,1,1,1,1);
        return new(Scene[(Scene.LastIndexOf('.')+1)..],Scene,Package,Start,Actors.Count);
    }
    /// <summary>歩ける所を調べる範囲。歩ける所の地図は、組み立てのときに作る。</summary>
    private static JsonObject? Walkable(string Package,Actor Item){
        if(!Item.Class.EndsWith(".NavMeshBoundsVolume",StringComparison.Ordinal)){return null;}
        if(Item.Parts.Find(static Part=>Part.Class=="BrushComponent") is not {} Brush||Collision.BrushBox(Brush) is not var (Low,High)){return null;}
        var At=Brush.World;
        var (X,Y,Z)=At.Rotate((Low[0]+High[0])*50*At.Sx,(Low[1]+High[1])*50*At.Sy,(Low[2]+High[2])*50*At.Sz);
        JsonNode Half(int Axis,double Size)=>Place.Round((High[Axis]-Low[Axis])*0.5*Math.Abs(Size));
        return new(){["id"]=UnrealImport.Source.Id(Package+":"+Item.Name),["name"]=Item.Label,["components"]=new JsonArray(
            Component(UnrealImport.Convert.TransformType,new Place(At.X+X,At.Y+Y,At.Z+Z,At.Qx,At.Qy,At.Qz,At.Qw,1,1,1).ToTransform()),
            Component("AIGameEngine.Navigation.NavMeshBounds",new(){["Id"]=Package[(Package.LastIndexOf('/')+1)..],
                ["HalfExtents"]=new JsonObject{["R"]=Half(0,At.Sx),["U"]=Half(2,At.Sz),["F"]=Half(1,At.Sy)}})),["children"]=new JsonArray()};
    }
    /// <summary>マップの決まり（GameMode）と、それが決める体・操る人・画面のクラス。</summary>
    private JsonObject Rules(string Package,List<Actor> Actors){
        var Result=new JsonObject{["名前"]=Source.NameOf(Package)};
        this.Streams(Package,Actors,Result);
        if(!File.Exists(Source.File(Package,".world.json"))){return Result;}
        using var Document=JsonDocument.Parse(File.ReadAllText(Source.File(Package,".world.json")));
        if(Document.RootElement.GetProperty("gameMode").GetString() is not {Length:>0} Class){return Result;}
        Result["決まり"]=Class;
        var Layers=Code.Defaults(UnrealImport.Source.Package(Class)).ToArray();
        foreach(var (Name,Member) in new[]{("DefaultPawnClass","体"),("PlayerControllerClass","操る人"),("HUDClass","画面")}){
            var Value=Layers.Select(Item=>Item?.Get(Name)).FirstOrDefault(static Item=>Item is not null);
            if(UnrealText.Reference(Value) is {} Found){Result[Member]=Found;}
        }
        return Result;
    }
    /// <summary>出し入れする中のマップと、入ると出す箱。</summary>
    private void Streams(string Package,List<Actor> Actors,JsonObject Result){
        if(!File.Exists(Source.File(Package,".stream.json"))){return;}
        static string Join(params double[] Values)=>string.Join(',',Values.Select(static Value=>Value.ToString("0.######",System.Globalization.CultureInfo.InvariantCulture)));
        using var Document=JsonDocument.Parse(File.ReadAllText(Source.File(Package,".stream.json")));
        var Levels=new List<string>();
        foreach(var Row in Document.RootElement.EnumerateArray()){
            var At=Place.Read(Row.GetProperty("world"));
            var Start="0";
            if(Row.GetProperty("loaded").GetBoolean()&&Row.GetProperty("visible").GetBoolean()){Start="1";}
            Levels.Add(Source.NameOf(Row.GetProperty("map").GetString()!)+";"+Start+";"+Join(At.X,At.Y,At.Z,At.Qx,At.Qy,At.Qz,At.Qw));
        }
        var Boxes=new List<string>();
        foreach(var Item in Actors.Where(static Item=>Item.Class.EndsWith(".LevelStreamingVolume",StringComparison.Ordinal))){
            var Names=Item.Values?.Properties.Where(static Pair=>Pair.Key.StartsWith("StreamingLevelNames(",StringComparison.Ordinal)).Select(Pair=>Source.NameOf(UnrealText.Unquote(Pair.Value))).ToArray()??[];
            if(Names.Length==0||Item.Parts.Find(static Part=>Part.Class=="BrushComponent") is not {} Brush||Collision.BrushBox(Brush) is not var (Low,High)){continue;}
            var At=Brush.World;
            var Half=new double[3];
            for(var Axis=0;Axis<3;Axis++){Half[Axis]=(High[Axis]-Low[Axis])*0.5;}
            var (X,Y,Z)=At.Rotate((Low[0]+High[0])*0.5*At.Sx,(Low[1]+High[1])*0.5*At.Sy,(Low[2]+High[2])*0.5*At.Sz);
            // 角の長さは m で読んである。
            Boxes.Add(string.Join(',',Names)+";"+Join(At.X+X*100,At.Y+Y*100,At.Z+Z*100,At.Qx,At.Qy,At.Qz,At.Qw,Half[0]*Math.Abs(At.Sx)*100,Half[1]*Math.Abs(At.Sy)*100,Half[2]*Math.Abs(At.Sz)*100));
        }
        if(Levels.Count>0){Result["中のマップ"]=string.Join('|',Levels);}
        if(Boxes.Count>0){Result["中のマップの箱"]=string.Join('|',Boxes);}
    }
    private static JsonObject Component(string Type,JsonObject Members)=>new(){["type"]=Type,["members"]=Members};
    private Actor Read(JsonElement Row,Dictionary<string,UnrealObject> Objects){
        var Name=Row.GetProperty("name").GetString()!;
        Objects.TryGetValue(Name,out var Values);
        var Result=new Actor{Name=Name,Label=Row.GetProperty("label").GetString()!,Class=Row.GetProperty("class").GetString()!,
            Parent=Row.GetProperty("parent").GetString(),World=Place.Read(Row.GetProperty("world")),Values=Values};
        var Hidden=UnrealText.Bool(Values?.Get("bHidden"),false);
        var Movement=Blueprints.Find(Result.Class)?.Movement;
        var Placers=new List<Part>();
        foreach(var Item in Row.GetProperty("components").EnumerateArray()){
            var Part=UnrealImport.Part.Read(Item);
            if(Part.Class=="CharacterMovementComponent"){
                foreach(var Template in Templates.Of(Values?.Children.Find(Object=>Object.Name==Part.Name)?.Archetype)){Part.Take(Template);}
                Part.Take(Values?.Children.Find(Object=>Object.Name==Part.Name));
                if(Movement is not null){Part.Inherit(Movement);}
                Movement=Part;
            }
            if(Part.Class=="PCGComponent"){
                Placers.Add(Part);
                continue;
            }
            if(!Part.HasPlace){continue;}
            var Own=Values?.Children.Find(Object=>Object.Name==Part.Name);
            if(Blueprints.Find(Result.Class)?.Parts.GetValueOrDefault(Part.Name) is {} Origin){Part.Inherit(Origin);}
            foreach(var Template in Templates.Of(Own?.Archetype)){Part.Take(Template);}
            Part.Take(Own);
            Part.Owner=Values;
            if(Hidden){Part.Visible=false;}
            Result.Parts.Add(Part);
        }
        var Root=Part.RootOf(Result.Parts,Values);
        if(Root is null){return Result;}
        Result.RootName=Root.Name;
        Root.Parent=null;
        // 形を並べる部品は場所を持たないので、根と同じ所に置く。
        foreach(var Found in Placers){
            var Placer=new Part{Name=Found.Name,Class=Found.Class,ClassPath=Found.ClassPath,HasPlace=true,World=Root.World,Parent=Root.Name};
            var Own=Values?.Children.Find(Object=>Object.Name==Placer.Name);
            if(Blueprints.Find(Result.Class)?.Parts.GetValueOrDefault(Placer.Name) is {} Origin){Placer.Inherit(Origin);}
            foreach(var Template in Templates.Of(Own?.Archetype)){Placer.Take(Template);}
            Placer.Take(Own);
            Result.Parts.Add(Placer);
        }
        Part.MarkWalker(Movement,Root,Result.Parts);
        var ByName=new Dictionary<string,Part>(StringComparer.Ordinal);
        foreach(var Part in Result.Parts){ByName.TryAdd(Part.Name,Part);}
        foreach(var Part in Result.Parts){
            if(Part==Root){continue;}
            if(Part.Parent is null||!ByName.ContainsKey(Part.Parent)){Part.Parent=Root.Name;}
            Part.Relative=Part.World.RelativeTo(ByName[Part.Parent].World);
        }
        return Result;
    }
    /// <summary>親から見た置き方を決め、部品の中身を作る。関節は別の物の部品も見るので、書く前に全部の物を作っておく。</summary>
    private void Prepare(string Package,Actor Item,Place Holder){
        if(Silent.Contains(Item.Class[(Item.Class.LastIndexOf('.')+1)..])){return;}
        var World=Item.World;
        if(Item.Parts.Find(Part=>Part.Name==Item.RootName) is {} Root){
            World=Root.World;
            Root.Relative=World.RelativeTo(Holder);
        }
        foreach(var Part in Item.Parts){
            if(!Item.Pieces.ContainsKey(Part.Name)){Item.Pieces.Add(Part.Name,Convert.Of(Part,Package+":"+Item.Name+":"+Part.Name));}
        }
        if(Item.Parts.Find(UnrealImport.Code.Pulls.Is) is {} Puller&&Code.Pulls.Members(Puller) is {} Pull&&Item.Pieces.TryGetValue(Item.RootName,out var Holding)){Holding.Add(Source.Root+".UE.UE引き寄せの始め",Pull);}
        foreach(var Child in Item.Children){this.Prepare(Package,Child,World);}
    }
    private void Connect(Actor Item,Dictionary<string,Actor> ByName){
        foreach(var Part in Item.Parts.Where(Joints.Is)){
            if(!Item.Pieces.TryGetValue(Part.Name,out var Own)){continue;}
            var Mass=double.PositiveInfinity;
            Joints.End? Resolve(Joints.End? End){
                if(End is not {} Known){return null;}
                var Holder=Item;
                if(Known.Actor.Length>0&&!ByName.TryGetValue(Known.Actor,out Holder)){
                    Source.Miss(T("関節：つなぎ先が見つからない物","Joints: connected object not found","Articulaciones: no se encuentra el objeto conectado","关节：找不到连接对象","조인트: 연결 대상을 찾을 수 없는 것"));
                    return null;
                }
                if(Known.Part.Length==0){Known=Known with{Part=Holder.RootName};}
                if(Holder==Item){Known=Known with{Actor=""};}
                if(!Holder.Pieces.TryGetValue(Known.Part,out var Body)){
                    Source.Miss(T("関節：つなぎ先が見つからない物","Joints: connected object not found","Articulaciones: no se encuentra el objeto conectado","关节：找不到连接对象","조인트: 연결 대상을 찾을 수 없는 것"));
                    return null;
                }
                Joints.Mark(Source,Body,Known);
                if(Joints.MassOf(Body) is >0 and var Weight){Mass=Math.Min(Mass,Weight);}
                return Known;
            }
            var (First,Second)=Joints.Ends(Part);
            Joints.Write(Source,Part,Own,Resolve(First),Resolve(Second),Mass);
        }
    }
    private JsonObject? Node(string Package,Actor Item,Place Holder){
        var Class=Item.Class[(Item.Class.LastIndexOf('.')+1)..];
        if(Silent.Contains(Class)){return null;}
        var Key=Package+":"+Item.Name;
        var Id=UnrealImport.Source.Id(Key);
        var Result=new JsonObject{["id"]=Id,["name"]=Item.Label};
        var Root=Item.Parts.Find(Part=>Part.Name==Item.RootName);
        var World=Item.World;
        if(Root is not null){World=Root.World;}
        var Attached=new JsonArray();
        foreach(var Child in Item.Children){
            if(this.Node(Package,Child,World) is {} Node){Attached.Add(Node);}
        }
        if(Root is null){
            if(Attached.Count==0){return null;}
            Result["components"]=new JsonArray(Component(UnrealImport.Convert.TransformType,World.RelativeTo(Holder).ToTransform()));
            Result["children"]=Attached;
            return Result;
        }
        // 図のある物は、見えない部品も図が使う。
        var Type=Source.Package(Item.Class);
        var Coded=Code.Has(Type);
        if(!Coded){Type=Item.Class;}
        var Pieces=Item.Pieces;
        var Placed=new HashSet<string>(StringComparer.Ordinal);
        var Children=new Dictionary<string,List<Part>>(StringComparer.Ordinal);
        var Base=Blueprints.Find(Item.Class);
        if(Base is not null&&Base.RootName!=Root.Name){
            Source.Miss(T("根の部品が Blueprint と違うので、部品を直に書いた物","Objects whose root component differs from the Blueprint, written as components directly","Objetos cuyo componente raíz difiere del Blueprint y se escribieron componente por componente","根组件与 Blueprint 不同、直接写出组件的对象","루트 컴포넌트가 Blueprint와 달라 컴포넌트를 직접 기록한 것"));
            Base=null;
        }
        foreach(var Part in Item.Parts){
            if(!Placed.Add(Part.Name)){continue;}
            if(Part==Root||Base is not null&&Base.Parts.ContainsKey(Part.Name)){continue;}
            if(!Children.TryGetValue(Part.Parent!,out var List)){Children.Add(Part.Parent!,List=[]);}
            List.Add(Part);
        }
        JsonArray ChildrenOf(string Name){
            var Nodes=new JsonArray();
            if(!Children.TryGetValue(Name,out var List)){return Nodes;}
            foreach(var Part in List){
                var Under=ChildrenOf(Part.Name);
                foreach(var Extra in Pieces[Part.Name].UnderNodes(UnrealImport.Source.Id(Key+":"+Part.Name))){Under.Add(Extra);}
                // 何も描かず、子も無い物は、エディターの印なので置かない。
                if(Under.Count==0&&Pieces[Part.Name].Bare&&!Coded){continue;}
                Nodes.Add(new JsonObject{["id"]=UnrealImport.Source.Id(Key+":"+Part.Name),["name"]=Part.Name,["components"]=Pieces[Part.Name].ToJson(),["children"]=Under});
            }
            return Nodes;
        }
        if(Class is "PostProcessVolume"){this.PostProcess(Item,Pieces[Root.Name]);}
        if(Class is "MassSpawner"&&Item.Values is not null){Pieces[Root.Name].Add(Source.Root+".UE.UE群衆の口",Code.Crowds.SpawnerOf(Package,Item.Name,Item.Values));}
        if(Class is "ControlRigControlActor"&&Item.Values is not null&&Code.ControlShapes.Of(Item.Values) is {} Handles){Pieces[Root.Name].Add(Source.Root+".UE.UE操りの印",Handles);}
        if(Class is "NavLinkProxy"&&Item.Values is not null){Convert.Passages(Item.Values,Pieces[Root.Name]);}
        var Inside=ChildrenOf(Root.Name);
        if(Base is null){
            foreach(var Extra in Pieces[Root.Name].UnderNodes(Key)){Inside.Add(Extra);}
        }
        if(Base is null&&Inside.Count==0&&Attached.Count==0&&Pieces[Root.Name].Bare&&!Coded&&!Aimed.Contains(Class)){
            if(Class is not("StaticMeshActor" or "InstancedFoliageActor" or "TextRenderActor" or "Note" or "Actor")){Source.Miss(T("置いた物：","Placed actor: ","Actor colocado: ","放置的对象：","배치한 액터: ")+Class);}
            return null;
        }
        if(Base is not null){
            Result["scene"]=Base.Scene;
            Result["components"]=Differences.Between(Base.Pieces[Root.Name],Pieces[Root.Name],out var Removed);
            if(Removed.Count>0){Result["removeComponents"]=Removed;}
            var Overrides=Differences.Overrides(Base,Pieces,Pieces.ContainsKey,Name=>{
                if(Name==Base.RootName){return [];}
                return ChildrenOf(Name);
            });
            if(Overrides.Count>0){Result["overrides"]=Overrides;}
        }else{
            Result["components"]=Pieces[Root.Name].ToJson();
        }
        // 図から見える名前と、図の変数の、置いた物での値。
        var Written=(JsonArray)Result["components"]!;
        UnrealObject?[] Layers=[Item.Values];
        if(Base is null){Layers=[Item.Values,.. Code.Defaults(Type)];}
        var Mark=new JsonObject{["名前"]=Item.Name,["クラス"]=Type,["置いた物"]=!Code.Builds(Type)||Item.Parts.Exists(static Part=>Part.Name.StartsWith("NODE_Add",StringComparison.Ordinal))};
        if((Base is null||Inherited.Has(Item.Values,"Tags"))&&Convert.Tags([Item.Values,.. Code.Defaults(Type)]) is {} Tags){Mark["タグ"]=Tags;}
        if(Item.Values is not null&&this.LayersOf(Item.Values) is {Length:>0} Grouped){Mark["層"]=Grouped;}
        if(Item.Values?.Get("AutoReceiveInput") is {} Receives){Mark["入力を受ける"]=Receives=="Player0";}
        Written.Add(Component(Source.Root+".UE.UE物",Mark));
        if(Item.Values?.Get("AutoPossessPlayer")=="Player0"){Written.Add(Component(Source.Root+".UE.UE体",new(){["操られる"]=true}));}
        if(Class=="LevelSequenceActor"&&UnrealImport.Sequences.AssetOf(Item.Values) is {} Sequence){
            var Settings=UnrealText.Struct(Item.Values!.Get("PlaybackSettings"));
            var Members=new JsonObject{["素材"]=Sequence,["自動"]=UnrealText.Bool(Settings.GetValueOrDefault("bAutoPlay"),false),
                ["回数"]=(int)UnrealText.Number(UnrealText.Struct(Settings.GetValueOrDefault("LoopCount")).GetValueOrDefault("Value"),0),["終わり方"]=Settings.GetValueOrDefault("FinishCompletionStateOverride")??""};
            if(UnrealText.Bool(Item.Values.Get("bOverrideInstanceData"),false)&&UnrealText.Reference(Item.Values.Children.Find(static Child=>Child.Name=="InstanceData")?.Get("TransformOriginActor")) is {} Origin){Members["基準"]=Origin[(Origin.LastIndexOf('.')+1)..];}
            Written.Add(Component(Source.Root+".UE.UE時間割",Members));
            foreach(var (Name,Values) in Code.Components(Sequence+UnrealImport.Code.Conversion.DirectorSuffix,[],true,true)){Written.Add(Component(Name,Values));}
        }
        foreach(var (Name,Members) in Code.Components(Type,Layers,Base is null,false)){Written.Add(Component(Name,Members));}
        foreach(var Node in Attached.ToArray()){
            Attached.Remove(Node);
            Inside.Add(Node);
        }
        Result["children"]=Inside;
        return Result;
    }
    private (double Priority,string? Settings)[] Everywhere=[];
    private void PostProcess(Actor Item,Pieces Root){
        var Values=Item.Values;
        if(Values is null||!UnrealText.Bool(Values.Get("bEnabled"),true)){return;}
        var Builder=Values.Children.Find(static Child=>Child.Class.EndsWith("CubeBuilder",StringComparison.Ordinal));
        var (Order,Unbound)=(UnrealText.Number(Values.Get("Priority"),0),UnrealText.Bool(Values.Get("bUnbound"),false));
        double Side(string Name)=>UnrealText.Number(Builder?.Get(Name),200)*0.005;
        Root.Add("AIGameEngine.Runtime.Lighting.PostProcessVolume",UnrealImport.Convert.PostProcess(
            this.Everywhere.Where(Below=>Below.Priority<Order||!Unbound&&Below.Priority==Order).Select(static Below=>Below.Settings).Append(Values.Get("Settings")),Unbound,Order,
            UnrealText.Number(Values.Get("BlendRadius"),100),[Side("X"),Side("Z"),Side("Y")],Source,Convert.MaterialImport));
    }
}
