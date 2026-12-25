using System.Text;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>動作（InputAction）と、キーの割り当て（InputMappingContext）を、C# の表に直す。</summary>
internal sealed class Inputs(Names Names){
    private readonly SortedDictionary<string,string> Actions=new(StringComparer.Ordinal);
    private readonly SortedDictionary<string,string> Contexts=new(StringComparer.Ordinal);
    private static UnrealObject Root(string File_)=>UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
    internal void AddAction(string Package,string File_){
        var Item=Inputs.Root(File_);
        var Triggers=Item.Properties.Where(static Entry=>Entry.Key.StartsWith("Triggers(",StringComparison.Ordinal)).Select(static Entry=>Entry.Value);
        this.Actions[Package]="new("+Names.Quote(Item.Get("ValueType")??"Boolean")+",["+string.Join(",",Triggers.Select(Reference=>this.Trigger(Item,Reference)))+"])";
    }
    internal void AddContext(string Package,string File_){
        var Item=Inputs.Root(File_);
        var Text=new StringBuilder("[");
        foreach(var Row in UnrealText.Struct(UnrealText.Struct(Item.Get("DefaultKeyMappings")).GetValueOrDefault("Mappings")).Values){
            var Values=UnrealText.Struct(Row);
            if(UnrealText.Reference(Values.GetValueOrDefault("Action")) is not { } Action){ continue; }
            Text.Append("new(").Append(Names.Quote(Source.Package(Action))).Append(',').Append(Names.Quote(Values.GetValueOrDefault("Key",""))).Append(",[")
                .Append(string.Join(",",UnrealText.Struct(Values.GetValueOrDefault("Modifiers")).Values.Select(Reference=>this.Modifier(Item,Reference)))).Append("],[")
                .Append(string.Join(",",UnrealText.Struct(Values.GetValueOrDefault("Triggers")).Values.Select(Reference=>this.Trigger(Item,Reference)))).Append("]),");
        }
        this.Contexts[Package]=Text.Append(']').ToString();
    }
    /// <summary><c>"/Script/EnhancedInput.InputTriggerHold'InputTriggerHold_1'"</c> を、クラスと中の物に分ける。</summary>
    private static (string Class,UnrealObject? Item) Inner(UnrealObject Owner,string Reference){
        var Text=UnrealText.Unquote(Reference);
        var Quote=Text.IndexOf('\'');
        if(Quote<0){ return (Text,null); }
        var Name=Text[(Quote+1)..].TrimEnd('\'');
        return (Text[..Quote],Owner.Children.Find(Item=>Item.Name==Name[(Name.LastIndexOfAny(['.',':'])+1)..]));
    }
    private string Trigger(UnrealObject Owner,string Reference){
        var (Class,Item)=Inner(Owner,Reference);
        var Kind=Class[(Class.LastIndexOf('.')+1)..].Replace("InputTrigger","",StringComparison.Ordinal);
        var Fallback=0.5;
        if(Kind=="Hold"){ Fallback=1; }
        if(Kind=="Tap"){ Fallback=0.2; }
        return "new("+Names.Quote(Kind)+","+Names.Number(UnrealText.Number(Item?.Get("HoldTimeThreshold")??Item?.Get("TapReleaseTimeThreshold"),Fallback))+","+UnrealText.Bool(Item?.Get("bIsOneShot"),false).ToString().ToLowerInvariant()+")";
    }
    private string Modifier(UnrealObject Owner,string Reference){
        var (Class,Item)=Inner(Owner,Reference);
        if(!Class.StartsWith("/Script/",StringComparison.Ordinal)){ return "new("+Names.Quote(Class)+",default)"; }
        return "new("+Names.Quote(Class[(Class.LastIndexOf('.')+1)..].Replace("InputModifier","",StringComparison.Ordinal))+","+Names.Literal(new("struct","/Script/CoreUObject.Vector"),Item?.Get("Scalar")??"(X=1,Y=1,Z=1)")+")";
    }
    /// <param name="Screens">働いている間に割り当てを使う画面と、その組。</param>
    internal void Write(StringBuilder Text,IEnumerable<(string Screen,string Context)> Screens){
        void Table(string Name,string Type,IEnumerable<KeyValuePair<string,string>> Rows){
            Text.Append("    internal static readonly Dictionary<string,").Append(Type).Append("> ").Append(Name).Append("=new(StringComparer.Ordinal){\n");
            foreach(var (Key,Value) in Rows){ Text.Append("        [").Append(Names.Quote(Key)).Append("]=").Append(Value).Append(",\n"); }
            Text.Append("    };\n");
        }
        Text.Append("internal static class 入力の表{\n");
        Table("動作","動作の形",this.Actions);
        Table("組","割り当て[]",this.Contexts);
        Table("画面","string",Screens.Select(static Item=>new KeyValuePair<string,string>(Item.Screen,Names.Quote(Item.Context))));
        Text.Append("}\n");
    }
}
