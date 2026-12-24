using System.Text;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>すべての Blueprint を C# に直す。親・マクロ・自作の構造体は、たがいに使うので、先に全部読んでから書く。</summary>
internal sealed class Conversion{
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
    /// <summary>まだ用意していない関数などと、使っている数。</summary>
    internal SortedDictionary<string,int> Lacking { get; }=new(StringComparer.Ordinal);
    internal SortedDictionary<string,string> Shapes { get; private set; }=[];
    internal int Count=>this.All.Count;
    internal Conversion(Source Source){
        this.Source=Source;
        this.Library=Library.Read(Path.Combine(Source.Game,"画面","UE"));
        this.Names=new(this.Library);
        foreach(var File_ in Directory.EnumerateFiles(Source.From,"*.t3d",SearchOption.AllDirectories).Order(StringComparer.Ordinal)){
            var Path_="/"+Path.GetRelativePath(Source.From,File_)[..^4].Replace('\\','/');
            switch(ClassOf(File_)){
                case "/Script/Engine.Blueprint":
                case "/Script/UMGEditor.WidgetBlueprint":
                case "/Script/Engine.AnimBlueprint":this.Add(Path_,File_,Source.NameOf(Path_));break;
                case "/Script/Engine.LevelScriptBlueprint":{
                    var Map=Path_[..^".level".Length];
                    this.Add(Map+LevelSuffix,File_,Source.NameOf(Map)+"のレベル");
                    break;
                }
                case "/Script/LevelSequence.LevelSequence":this.Add(Path_+DirectorSuffix,File_,Source.NameOf(Path_)+"の進行役");break;
                case "/Script/CoreUObject.UserDefinedStruct":this.AddStruct(Path_,File_);break;
                case "/Script/Engine.UserDefinedEnum":this.AddEnum(Path_,File_);break;
            }
        }
        foreach(var Item in this.All.Values){ Item.Parent=this.All.GetValueOrDefault(Source.Package(Item.ParentPath)); }
        foreach(var Item in this.All.Values){ Item.ReadGraphs(this.Macro,this.Miss); }
    }
    /// <summary>1 行目の Class だけを読む。</summary>
    internal static string ClassOf(string File_){
        var Bytes=new byte[600];
        using var Stream=File.OpenRead(File_);
        var Length=Stream.ReadAtLeast(Bytes,Bytes.Length,false);
        var Text=Encoding.UTF8.GetString(Bytes,0,Length);
        if(Length>1&&Bytes[0]==0xFF&&Bytes[1]==0xFE){ Text=Encoding.Unicode.GetString(Bytes,2,Length-2&~1); }
        const string Start="Begin Object Class=";
        if(!Text.StartsWith(Start,StringComparison.Ordinal)){ return ""; }
        var End=Text.IndexOf(' ',Start.Length);
        if(End<0){ return ""; }
        return Text[Start.Length..End];
    }
    private void Miss(string What){
        this.Lacking.TryGetValue(What,out var Count);
        this.Lacking[What]=Count+1;
    }
    private void Add(string Package,string File_,string Name){
        var Item=BlueprintCode.Load(this.Source,Package,File_,Name);
        // エディターの中だけで動く道具は、ゲームに入れない。
        if(Item is null||Item.ParentPath.StartsWith("/Script/Blutility",StringComparison.Ordinal)||Item.ParentPath.Contains("Editor",StringComparison.Ordinal)){ return; }
        this.All[Package]=Item;
    }
    private void AddStruct(string Package,string File_){
        var Root=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
        var Members=new List<(string,GraphType,string)>();
        foreach(var (Key,Value) in Root.All().SelectMany(static Item=>Item.Properties)){
            if(!Key.StartsWith("VariablesDescriptions(",StringComparison.Ordinal)){ continue; }
            var Row=UnrealText.Struct(Value);
            string Get(string Name)=>UnrealText.Unquote(Row.GetValueOrDefault(Name,""));
            GraphType? Second=null;
            var Container=Get("ContainerType");
            if(Container.Length==0){ Container="None"; }
            if(Container=="Map"&&UnrealText.Struct(Row.GetValueOrDefault("PinValueType")) is { Count:>0 } Values){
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
            if(Parts.Count==2){ Rows.Add((UnrealText.Unquote(Parts[0]),Graph.LocalizedText(Parts[1].Trim()))); }
        }
        this.Enums[Package]=Rows;
    }
    private UnrealObject? Macro(string Path_){
        var Colon=Path_.LastIndexOf(':');
        if(Colon<0){ return null; }
        var Package=Source.Package(Path_[..Colon]);
        if(this.All.TryGetValue(Package,out var Known)&&Known.Macros.TryGetValue(Path_[(Colon+1)..],out var Own)){ return Own; }
        if(!this.MacroLibraries.TryGetValue(Package,out var Found)){
            this.MacroLibraries.Add(Package,Found=new(StringComparer.Ordinal));
            var File_=this.Source.File(Package,".t3d");
            if(File.Exists(File_)){
                foreach(var Item in UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0].Children){ Found.TryAdd(Item.Name,Item); }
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
            Source.Write(Path.Combine(Folder,Name+".g.cs"),Text);
        }
        var Emitter=new Emitter(this.All,this.Library,this.Names,this.Miss){ RootName=this.Source.Root };
        foreach(var Item in this.All.Values.OrderBy(static Item=>Item.Name,StringComparer.Ordinal)){ Save(Item.Name,Emitter.Write(Item)); }
        this.Shapes=Emitter.Shapes;
        Save("自作の型",this.WriteTypes());
        Save("クラスの表",this.WriteClasses(Scenes));
        Save("変数の置き場",this.WriteStorage());
        Save("ひな形の表",this.WriteAdded(Added));
        foreach(var Old in Directory.EnumerateFiles(Folder,"*.g.cs")){
            // 粒子の表は、粒子を取り込むときだけ書き直す。範囲を絞って取り込んだときは、前の物を残す。
            if(!Written.Contains(Path.GetFileName(Old))&&Path.GetFileName(Old)!="粒子の表.g.cs"){ File.Delete(Old); }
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
                if(Kind==Names.Unknown){ continue; }
                Text.Append("    public ").Append(Kind).Append(' ').Append(Names.Identifier(Member)).Append('=').Append(this.Names.Literal(Type,Default)).Append(";\n");
            }
            Text.Append("}\n");
        }
        Text.Append("internal static class 自作の列挙{\n    internal static readonly Dictionary<string,(string 名,string 表示)[]> 全部=new(){\n");
        foreach(var (Package,Rows) in this.Enums){
            Text.Append("        [").Append(Names.Quote(Package)).Append("]=[").Append(string.Join(",",Rows.Select(static Row=>"("+Names.Quote(Row.Name)+","+Names.Quote(Row.Shown)+")"))).Append("],\n");
        }
        return Text.Append("    };\n}\n").ToString();
    }
    /// <summary>図の値が指している素材。</summary>
    internal IEnumerable<string> Assets=>this.Names.Assets;
    /// <summary>場面を持つクラスか。関数だけの集まりと、呼び方だけの約束（インターフェイス）と、マップに直に書いた図は、置く物ではない。</summary>
    internal bool HasScene(string Package)=>this.All.TryGetValue(Package,out var Code)&&!Code.Interface&&!Package.EndsWith(LevelSuffix,StringComparison.Ordinal)&&!Package.EndsWith(DirectorSuffix,StringComparison.Ordinal)&&!Code.Chain().Last().ParentPath.EndsWith("FunctionLibrary",StringComparison.Ordinal);
    /// <summary>図のどこかで、この名前の関数を呼ぶか。</summary>
    internal bool Calls(string Package,string Function)=>this.All.TryGetValue(Package,out var Code)&&Code.Events.Concat(Code.Functions).SelectMany(static Item=>Item.Nodes).Any(Node=>Node.Kind=="K2Node_CallFunction"&&Node.Member("FunctionReference").Name==Function);
    internal IEnumerable<string> Scenes=>this.All.Keys.Where(this.HasScene);
    internal bool Has(string Package)=>this.All.ContainsKey(Package);
    /// <summary>クラスの場所から、動きを作る関数へ。</summary>
    /// <param name="Scenes">場面のある Blueprint の、UE の場所から場面のクラスへ。</param>
    private string WriteClasses(Dictionary<string,string> Scenes){
        var Text=this.Header().Append("internal static class クラスの表{\n    internal static readonly Dictionary<string,クラス> 全部=new(){\n");
        foreach(var (Package,Item) in this.All.OrderBy(static Item=>Item.Key,StringComparer.Ordinal)){
            if(Item.Interface){ continue; }
            var Parent=Source.Package(Item.ParentPath);
            if(Item.Parent is null){ Parent=Item.ParentPath; }
            var Place="null";
            if(Scenes.TryGetValue(Package,out var Scene)){ Place="static 世=>global::"+Scene+".Instantiate(ref 世.World)"; }
            Text.Append("        [").Append(Names.Quote(Package)).Append("]=new(").Append(Names.Quote(Parent)).Append(",static (世,物)=>new ").Append(Item.Name).Append("の動き(世,物),").Append(Place).Append("),\n");
        }
        return Text.Append("    };\n}\n").ToString();
    }
    /// <summary>どの場面にも無いクラスの変数も、世界に置けるように、組み合わせを宣言する。</summary>
    private string WriteStorage(){
        var Text=this.Header().Append("using CSharpGameEngine.Entities;\ninternal struct 変数の置き場:ISystem{\n");
        foreach(var Item in this.All.Values.Where(static Item=>!Item.Interface).OrderBy(static Item=>Item.Name,StringComparer.Ordinal)){ Text.Append("    public void Spawn(ref ").Append(Item.Name).Append(" 変数){ }\n"); }
        return Text.Append("}\n").ToString();
    }
    private string WriteAdded(SortedDictionary<string,(string Scene,string Kind)> Added){
        var Text=this.Header().Append("internal static class ひな形の表{\n    internal static readonly Dictionary<string,ひな形> 全部=new(){\n");
        foreach(var (Key,(Scene,Kind)) in Added){
            Text.Append("        [").Append(Names.Quote(Key)).Append("]=new(static (世,主,置き方)=>世.足す<global::").Append(Scene).Append(">(主,置き方,\"\",").Append(Names.Quote(Kind)).Append(")),\n");
        }
        return Text.Append("    };\n}\n").ToString();
    }
    /// <summary>この Blueprint 自身の既定値から、親の既定値へ。</summary>
    internal IEnumerable<UnrealObject?> Defaults(string Package){
        if(!this.All.TryGetValue(Package,out var Code)){ return []; }
        return Code.Chain().Select(static Item=>Item.Defaults);
    }
    /// <summary>場面の根に付ける、変数の部品。親の変数は、親の部品に書く。</summary>
    /// <param name="Layers">値を持つ物。先に書いた物が勝つ。</param>
    /// <param name="Everything">受け継ぐ場面が無いので、値の無い部品も付ける。</param>
    internal IEnumerable<(string Type,JsonObject Members)> Components(string Package,IReadOnlyList<UnrealObject?> Layers,bool Everything,bool Own){
        if(!this.All.TryGetValue(Package,out var Code)||Code.Interface){ yield break; }
        foreach(var Owner in Code.Chain()){
            var Members=new JsonObject();
            foreach(var Variable in Owner.Variables){
                if(Owner.Components.Contains(Variable.Raw)||this.Names.Type(Variable.Type)==Names.Unknown){ continue; }
                var Written=Layers.Where(static Item=>Item is not null).Select(Item=>Text(Item!,Variable)).FirstOrDefault(static Item=>Item is not null);
                if(Written is null||this.Names.Json(Variable.Type,Written) is not { } Json){ continue; }
                var Name=Variable.Name.TrimStart('@');
                if(Name==Owner.Name){ Name+="_"; }
                Members[Name]=Json;
            }
            if(Everything||Own&&Owner==Code||Members.Count>0){ yield return (this.Source.Root+".変換."+Owner.Name,Members); }
        }
    }
    /// <summary>並びは「名前(番号)=値」の行に分かれている。</summary>
    private static string? Text(UnrealObject Values,Variable Variable){
        if(Values.Get(Variable.Raw) is { } Single){ return Single; }
        var Rows=Values.Properties.Where(Item=>Item.Key.StartsWith(Variable.Raw+"(",StringComparison.Ordinal)).Select(static Item=>Item.Value).ToArray();
        if(Rows.Length==0){ return null; }
        return "("+string.Join(",",Rows)+")";
    }
}
