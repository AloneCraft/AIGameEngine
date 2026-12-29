using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>すべての Blueprint を C# に直す。親・マクロ・自作の構造体は、たがいに使うので、先に全部読んでから書く。</summary>
internal sealed partial class Conversion{
    internal const string LevelSuffix=":レベル";
    /// <summary>時間割の中に書いた図（Director Blueprint）。</summary>
    internal const string DirectorSuffix=":進行役";
    private readonly Source Source;
    private readonly Library Library;
    private readonly Names Names;
    private readonly Dictionary<string,BlueprintCode> All=new(StringComparer.Ordinal);
    /// <summary>自作の列挙。UE の場所から、内部の名前と表示の名前へ。</summary>
    private readonly SortedDictionary<string,List<(string Name,string Shown)>> Enums=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Dictionary<string,UnrealObject>> MacroLibraries=new(StringComparer.Ordinal);
    internal Inputs Inputs{get;}
    internal Choosers Choosers{get;}
    internal Rigs Rigs{get;}
    internal ControlRigs ControlRigs{get;}
    private readonly Dictionary<string,UnrealObject> PoseSets=new(StringComparer.Ordinal);
    /// <summary>形ごとの、剛体を持つ骨。</summary>
    internal Bodies Bodies{get;}=new();
    internal Pulls Pulls{get;}
    internal StateTrees Trees{get;}
    internal Crowds Crowds{get;}
    internal ControlShapes ControlShapes{get;}
    /// <summary>まだ用意していない関数などと、使っている数。</summary>
    internal SortedDictionary<string,int> Lacking{get;}=new(StringComparer.Ordinal);
    internal SortedDictionary<string,string> Shapes{get;private set;}=[];
    internal int Count=>this.All.Count;
    /// <param name="Wanted">取り込む Blueprint とマップか。</param>
    internal Conversion(Source Source,Func<string,bool> Wanted){
        this.Source=Source;
        this.Library=global::AIGameEngine.UnrealImport.Code.Library.Read(Path.Combine(Source.Game,"画面","UE"));
        this.Names=new(this.Library);
        this.Inputs=new(this.Names);
        this.Pulls=new(this.Names);
        this.Choosers=new(this.Names,this.Miss);
        this.Rigs=new(this.Miss);
        this.ControlRigs=new(Source,this.Library,this.Miss);
        this.Trees=new(this.Names,this.All,this.Miss);
        this.Crowds=new(this.Names,this.Miss);
        this.ControlShapes=new(Source,this.Names,this.Miss);
        foreach(var File_ in Directory.EnumerateFiles(Source.From,"*.t3d",SearchOption.AllDirectories).Order(StringComparer.Ordinal)){
            var Path_="/"+Path.GetRelativePath(Source.From,File_)[..^4].Replace('\\','/');
            switch(ClassOf(File_)){
                case "/Script/Engine.Blueprint":
                case "/Script/UMGEditor.WidgetBlueprint":
                case "/Script/Engine.AnimBlueprint":{
                    // 名前は、取り込む範囲によらず同じにする。
                    var Name=Source.NameOf(Path_);
                    if(Wanted(Path_)){this.Add(Path_,File_,Name);}
                    break;
                }
                case "/Script/Engine.LevelScriptBlueprint":{
                    var Map=Path_[..^".level".Length];
                    if(Wanted(Map)){this.Add(Map+LevelSuffix,File_,Source.NameOf(Map)+"のレベル");}
                    break;
                }
                case "/Script/Engine.PoseAsset":this.PoseSets.Add(Path_,UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0]);break;
                case "/Script/LevelSequence.LevelSequence":{
                    var Name=Source.NameOf(Path_);
                    if(Wanted(Path_)){this.Add(Path_+DirectorSuffix,File_,Name+"の進行役");}
                    break;
                }
                case "/Script/EnhancedInput.InputAction":
                    if(Wanted(Path_)){this.Inputs.AddAction(Path_,File_);}
                    break;
                case "/Script/EnhancedInput.InputMappingContext":
                    if(Wanted(Path_)){this.Inputs.AddContext(Path_,File_);}
                    break;
                case "/Script/Chooser.ChooserTable":
                    if(Wanted(Path_)){this.Choosers.Add(Path_,File_);}
                    break;
                case "/Script/Engine.PhysicsAsset":this.Bodies.Add(Path_,File_);break;
                case "/Script/PhysicsControl.PhysicsControlAsset":
                    if(Wanted(Path_)){this.Pulls.Add(Path_,File_);}
                    break;
                case "/Script/IKRig.IKRigDefinition":
                    if(Wanted(Path_)){this.Rigs.Add(Path_,File_);}
                    break;
                case "/Script/ControlRigDeveloper.ControlRigBlueprint":{
                    var Name=Source.NameOf(Path_);
                    if(Wanted(Path_)){this.ControlRigs.Add(Path_,File_,Name);}
                    break;
                }
                case "/Script/ProxyTable.ProxyTable":
                    if(Wanted(Path_)){this.Choosers.AddProxies(Path_,File_);}
                    break;
                case "/Script/StateTreeModule.StateTree":
                    if(Wanted(Path_)){this.Trees.Add(Path_,File_);}
                    break;
                case "/Script/AIModule.EnvQuery":
                    if(Wanted(Path_)){this.Trees.AddQuery(Path_,File_);}
                    break;
                case "/Script/MassSpawner.MassEntityConfigAsset":
                    if(Wanted(Path_)){this.Crowds.Add(Path_,File_);}
                    break;
                case "/Script/CoreUObject.UserDefinedStruct":this.AddStruct(Path_,File_);break;
                case "/Script/Engine.UserDefinedEnum":this.AddEnum(Path_,File_);break;
            }
        }
        foreach(var Item in this.All.Values){Item.Parent=this.All.GetValueOrDefault(Source.Package(Item.ParentPath));}
        foreach(var Item in this.All.Values){Item.ReadGraphs(Path_=>this.Macro(Item,Path_),this.Miss);}
    }
    /// <summary>1 行目の Class だけを読む。</summary>
    internal static string ClassOf(string File_){
        var Bytes=new byte[600];
        using var Stream=File.OpenRead(File_);
        var Length=Stream.ReadAtLeast(Bytes,Bytes.Length,false);
        var Text=Encoding.UTF8.GetString(Bytes,0,Length);
        if(Length>1&&Bytes[0]==0xFF&&Bytes[1]==0xFE){Text=Encoding.Unicode.GetString(Bytes,2,Length-2&~1);}
        const string Start="Begin Object Class=";
        if(!Text.StartsWith(Start,StringComparison.Ordinal)){return "";}
        var End=Text.IndexOf(' ',Start.Length);
        if(End<0){return "";}
        return Text[Start.Length..End];
    }
    private void Miss(string What){
        this.Lacking.TryGetValue(What,out var Count);
        this.Lacking[What]=Count+1;
    }
    private void Add(string Package,string File_,string Name){
        var Item=BlueprintCode.Load(this.Source,Package,File_,Name);
        // エディターの中だけで動く道具は、ゲームに入れない。
        if(Item is null||Item.ParentPath.StartsWith("/Script/Blutility",StringComparison.Ordinal)||Item.ParentPath.Contains("Editor",StringComparison.Ordinal)){return;}
        this.All[Package]=Item;
    }
    private void AddStruct(string Package,string File_){
        var Root=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
        var Members=new List<(string,GraphType,string)>();
        foreach(var (Key,Value) in Root.All().SelectMany(static Item=>Item.Properties)){
            if(!Key.StartsWith("VariablesDescriptions(",StringComparison.Ordinal)){continue;}
            var Row=UnrealText.Struct(Value);
            string Get(string Name)=>UnrealText.Unquote(Row.GetValueOrDefault(Name,""));
            GraphType? Second=null;
            var Container=Get("ContainerType");
            if(Container.Length==0){Container="None";}
            if(Container=="Map"&&UnrealText.Struct(Row.GetValueOrDefault("PinValueType")) is {Count:>0} Values){
                Second=new(UnrealText.Unquote(Values.GetValueOrDefault("TerminalCategory","")),UnrealText.Reference(Values.GetValueOrDefault("TerminalSubCategoryObject"))??"");
            }
            Members.Add((Get("VarName"),new(Get("Category"),UnrealText.Reference(Get("SubCategoryObject"))??Get("SubCategoryObject"),Container,Second),Get("CurrentDefaultValue")));
        }
        this.Names.Structs[Package]=(this.Source.NameOf(Package),Members);
    }
    private void AddEnum(string Package,string File_){
        var Rows=new List<(string,string)>();
        foreach(var Row in UnrealText.Struct(UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0].Get("DisplayNameMap")).Values){
            var Parts=UnrealText.Split(Row.Trim()[1..^1]);
            if(Parts.Count==2){Rows.Add((UnrealText.Unquote(Parts[0]),Graph.LocalizedText(Parts[1].Trim())));}
        }
        this.Enums[Package]=Rows;
    }
    /// <param name="User">マクロを使う Blueprint。自分のマクロは、場所の無い「名前:マクロ」で書いてある。</param>
    private UnrealObject? Macro(BlueprintCode User,string Path_){
        var Colon=Path_.LastIndexOf(':');
        if(Colon<0){return null;}
        if(!Path_.Contains('/',StringComparison.Ordinal)){return User.Macros.GetValueOrDefault(Path_[(Colon+1)..]);}
        var Package=global::AIGameEngine.UnrealImport.Source.Package(Path_[..Colon]);
        if(this.All.TryGetValue(Package,out var Known)&&Known.Macros.TryGetValue(Path_[(Colon+1)..],out var Own)){return Own;}
        if(!this.MacroLibraries.TryGetValue(Package,out var Found)){
            this.MacroLibraries.Add(Package,Found=new(StringComparer.Ordinal));
            var File_=this.Source.File(Package,".t3d");
            if(File.Exists(File_)){
                foreach(var Item in UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0].Children){Found.TryAdd(Item.Name,Item);}
            }
        }
        return Found.GetValueOrDefault(Path_[(Colon+1)..]);
    }
    /// <summary>C# のファイルを全部書き、前に作って今は要らない物を消す。</summary>
    /// <param name="Added">図が足す部品のひな形の、「場所:名前」から場面のクラスと種類へ。</param>
    internal void Write(Dictionary<string,string> Scenes,SortedDictionary<string,(string Scene,string Kind)> Added){
        var Folder=Path.Combine(this.Source.Game,"画面","変換");
        var Written=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Save(string Name,string Text){
            Written.Add(Name+".g.cs");
            global::AIGameEngine.UnrealImport.Source.Write(Path.Combine(Folder,Name+".g.cs"),Text);
        }
        var Emitter=new Emitter(this.All,this.Library,this.Names,this.Miss){RootName=this.Source.Root,Choosers=this.Choosers,Rigs=this.Rigs,ControlRigs=this.ControlRigs,PoseSets=this.PoseSets,Bodies=this.Bodies,Pulls=this.Pulls};
        foreach(var Item in this.All.Values.OrderBy(static Item=>Item.Name,StringComparer.Ordinal)){
            var Text=Emitter.Write(Item);
            this.NoteDrawn(Text);
            Save(Item.Name,Text);
        }
        this.Shapes=Emitter.Shapes;
        foreach(var (Name,Text) in this.ControlRigs.Write(this.Header().ToString())){Save(Name,Text);}
        var Rigs=this.Header();
        this.ControlRigs.WriteTable(Rigs);
        Save("操りの表",Rigs.ToString());
        var Reaching=this.Header();
        this.Rigs.WriteTable(Reaching);
        Save("骨組みの表",Reaching.ToString());
        var Shaking=this.Header();
        Shakes.Write(Shaking,this.All.Values.Where(Shakes.Is).OrderBy(static Item=>Item.Package,StringComparer.Ordinal),this.Miss);
        Save("揺れの表",Shaking.ToString());
        var Parts=this.Header();
        this.Bodies.Write(Parts,this.Source,this.Names.Assets,this.Miss);
        Save("剛体の表",Parts.ToString());
        var Pulling=this.Header();
        this.Pulls.Write(Pulling);
        Save("引き寄せの表",Pulling.ToString());
        Save("自作の型",this.WriteTypes());
        Save("クラスの表",this.WriteClasses(Scenes));
        Save("変数の置き場",this.WriteStorage());
        var Keys=this.Header();
        this.Inputs.Write(Keys,this.All.Keys.Order(StringComparer.Ordinal).Select(Package=>(Package,UnrealText.Reference(this.Defaults(Package).Select(static Item=>Item?.Get("InputMapping")).FirstOrDefault(static Item=>Item is not null)))).Where(static Item=>Item.Item2 is not null).Select(static Item=>(Item.Package,global::AIGameEngine.UnrealImport.Source.Package(Item.Item2!))));
        Save("入力の表",Keys.ToString());
        var Picks=this.Header();
        this.Choosers.Write(Picks);
        Save("選び表の表",Picks.ToString());
        var Trees=this.Header();
        this.Trees.Write(Trees);
        Save("状態木の表",Trees.ToString());
        var Many=this.Header();
        this.Crowds.Write(Many);
        Save("群衆の表",Many.ToString());
        var Handles=this.Header();
        this.ControlShapes.Write(Handles);
        Save("操りの印の表",Handles.ToString());
        Save("ひな形の表",this.WriteAdded(Added));
        foreach(var Old in Directory.EnumerateFiles(Folder,"*.g.cs")){
            // 粒子の表は、粒子を取り込むときだけ書き直す。範囲を絞って取り込んだときは、前の物を残す。
            if(!Written.Contains(Path.GetFileName(Old))&&Path.GetFileName(Old) is not("粒子の表.g.cs" or Particles.ParticleSystems.TableFile)){File.Delete(Old);}
        }
    }
    private StringBuilder Header(){
        return new StringBuilder("// tools/UnrealImport が作った。手で直さない。\n#pragma warning disable\nnamespace ").Append(this.Source.Root).Append(".変換;\nusing ").Append(this.Source.Root).Append(".UE;\n");
    }
    private string WriteTypes(){
        var Text=this.Header();
        foreach(var (Name,Members) in this.Names.Structs.Values.OrderBy(static Item=>Item.Name,StringComparer.Ordinal)){
            Text.Append("public record struct ").Append(Name).Append("(){\n");
            foreach(var (Member,Type,Default) in Members){
                var Kind=this.Names.Type(Type);
                if(Kind==Names.Unknown){continue;}
                Text.Append("    public ").Append(Kind).Append(' ').Append(global::AIGameEngine.UnrealImport.Code.Names.Identifier(Member)).Append('=').Append(this.Names.Literal(Type,Default)).Append(";\n");
            }
            Text.Append("}\n");
        }
        Text.Append("internal static class 自作の列挙{\n    internal static readonly Dictionary<string,(string 名,string 表示)[]> 全部=new(){\n");
        foreach(var (Package,Rows) in this.Enums){
            Text.Append("        [").Append(global::AIGameEngine.UnrealImport.Code.Names.Quote(Package)).Append("]=[").Append(string.Join(",",Rows.Select(static Row=>"("+global::AIGameEngine.UnrealImport.Code.Names.Quote(Row.Name)+","+global::AIGameEngine.UnrealImport.Code.Names.Quote(Row.Shown)+")"))).Append("],\n");
        }
        return Text.Append("    };\n}\n").ToString();
    }
    /// <summary>図が画像へ描く材質。描く関数を使うクラスが指している素材のうち、材質の物。</summary>
    internal SortedSet<string> Drawn{get;}=new(StringComparer.Ordinal);
    [GeneratedRegex("物\\.素材\\(\"(?<path>/[^\"]+)\"\\)")]private static partial Regex AssetText();
    private void NoteDrawn(string Text){
        if(!Text.Contains(".DrawMaterialToRenderTarget(",StringComparison.Ordinal)&&!Text.Contains(".K2_DrawMaterial(",StringComparison.Ordinal)){return;}
        foreach(Match Item in AssetText().Matches(Text)){
            var Package=global::AIGameEngine.UnrealImport.Source.Package(Item.Groups["path"].Value);
            if(File.Exists(this.Source.File(Package,".material.json"))){this.Drawn.Add(Package);}
        }
    }
    /// <summary>図の値が指している素材。</summary>
    internal IEnumerable<string> Assets=>this.Names.Assets;
    /// <summary>場面を持つクラスか。関数だけの集まりと、呼び方だけの約束（インターフェイス）と、マップに直に書いた図は、置く物ではない。</summary>
    internal bool HasScene(string Package)=>this.All.TryGetValue(Package,out var Code)&&!Code.Interface&&!Package.EndsWith(LevelSuffix,StringComparison.Ordinal)&&!Package.EndsWith(DirectorSuffix,StringComparison.Ordinal)&&!Code.Chain().Last().ParentPath.EndsWith("FunctionLibrary",StringComparison.Ordinal);
    /// <summary>図のどこかで、この名前の関数を呼ぶか。</summary>
    internal bool Calls(string Package,string Function)=>this.All.TryGetValue(Package,out var Code)&&Code.Events.Concat(Code.Functions).SelectMany(static Item=>Item.Nodes).Any(Node=>Node.Kind=="K2Node_CallFunction"&&Node.Member("FunctionReference").Name==Function);
    /// <summary>構築処理の中で、部品を足すか。</summary>
    internal bool Builds(string Package)=>this.All.TryGetValue(Package,out var Code)&&Code.Functions.Where(static Item=>Item.Name=="UserConstructionScript").SelectMany(static Item=>Item.Nodes).Any(static Node=>Node.Kind=="K2Node_AddComponent");
    internal IEnumerable<string> Scenes=>this.All.Keys.Where(this.HasScene);
    internal bool Has(string Package)=>this.All.ContainsKey(Package);
    /// <summary>クラスの場所から、動きを作る関数へ。</summary>
    /// <param name="Scenes">場面のある Blueprint の、UE の場所から場面のクラスへ。</param>
    private string WriteClasses(Dictionary<string,string> Scenes){
        var Text=this.Header().Append("internal static class クラスの表{\n    internal static readonly Dictionary<string,クラス> 全部=new(){\n");
        foreach(var (Package,Item) in this.All.OrderBy(static Item=>Item.Key,StringComparer.Ordinal)){
            if(Item.Interface){continue;}
            var Parent=global::AIGameEngine.UnrealImport.Source.Package(Item.ParentPath);
            if(Item.Parent is null){Parent=Item.ParentPath;}
            var Place="null";
            if(Scenes.TryGetValue(Package,out var Scene)){Place="static 世=>global::"+Scene+".Instantiate(世.World)";}
            Text.Append("        [").Append(global::AIGameEngine.UnrealImport.Code.Names.Quote(Package)).Append("]=new(").Append(global::AIGameEngine.UnrealImport.Code.Names.Quote(Parent)).Append(",static (世,物)=>new ").Append(Item.Name).Append("の動き(世,物),").Append(Place).Append("),\n");
        }
        return Text.Append("    };\n}\n").ToString();
    }
    /// <summary>どの場面にも無いクラスの変数も、世界に置けるように、組み合わせを宣言する。</summary>
    private string WriteStorage(){
        var Text=this.Header().Append("using AIGameEngine.Entities;\ninternal struct 変数の置き場:ISystem{\n");
        foreach(var Item in this.All.Values.Where(static Item=>!Item.Interface).OrderBy(static Item=>Item.Name,StringComparer.Ordinal)){Text.Append("    public void Spawn(ref ").Append(Item.Name).Append(" 変数){ }\n");}
        return Text.Append("}\n").ToString();
    }
    private string WriteAdded(SortedDictionary<string,(string Scene,string Kind)> Added){
        var Text=this.Header().Append("internal static class ひな形の表{\n    internal static readonly Dictionary<string,ひな形> 全部=new(){\n");
        foreach(var (Key,(Scene,Kind)) in Added){
            Text.Append("        [").Append(global::AIGameEngine.UnrealImport.Code.Names.Quote(Key)).Append("]=new(static (世,主,置き方)=>世.足す<global::").Append(Scene).Append(">(主,置き方,\"\",").Append(global::AIGameEngine.UnrealImport.Code.Names.Quote(Kind)).Append(")),\n");
        }
        return Text.Append("    };\n}\n").ToString();
    }
    /// <summary>この Blueprint 自身の既定値から、親の既定値へ。</summary>
    internal IEnumerable<UnrealObject?> Defaults(string Package){
        if(!this.All.TryGetValue(Package,out var Code)){return [];}
        return Code.Chain().Select(static Item=>Item.Defaults);
    }
    /// <summary>場面の根に付ける、変数の部品。親の変数は、親の部品に書く。</summary>
    /// <param name="Layers">値を持つ物。先に書いた物が勝つ。</param>
    /// <param name="Everything">受け継ぐ場面が無いので、値の無い部品も付ける。</param>
    internal IEnumerable<(string Type,JsonObject Members)> Components(string Package,IReadOnlyList<UnrealObject?> Layers,bool Everything,bool Own){
        if(!this.All.TryGetValue(Package,out var Code)||Code.Interface){yield break;}
        foreach(var Owner in Code.Chain()){
            var Members=new JsonObject();
            foreach(var Variable in Owner.Variables){
                if(Owner.Components.Contains(Variable.Raw)||this.Names.Type(Variable.Type)==Names.Unknown){continue;}
                // 書いてあるのは、親と違う項目だけ。場面の部品は値を丸ごと持つので、親の値に重ねてから書く。
                if(!Layers.Any(Item=>Inherited.Has(Item,Variable.Raw))){continue;}
                var Written=Inherited.Read([.. Layers,.. this.Defaults(Package)],Variable.Raw)!;
                JsonNode? Json=new JsonArray();
                if(Written!="()"||Variable.Type.Container is "None" or "Map"){Json=this.Names.Json(Variable.Type,Written);}
                if(Json is null){continue;}
                var Name=Variable.Name.TrimStart('@');
                if(Name==Owner.Name){Name+="_";}
                Members[Name]=Json;
            }
            if(Everything||Own&&Owner==Code||Members.Count>0){yield return (this.Source.Root+".変換."+Owner.Name,Members);}
        }
    }
}
