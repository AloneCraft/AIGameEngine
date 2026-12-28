using System.Collections.Immutable;
using CSharpGameEngine.SceneAnalysis.Json;
using CSharpGameEngine.Ui;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
namespace CSharpGameEngine.CodeAnalysis;
/// <summary>
/// 画面ファイルに書いた型、項目、イベントの名前を C# と比べる。
/// 画面ファイルだけを見て分かる間違い（知らない言葉、置き方など）は、ビルドで動かす <c>cge ui check</c> が調べる。ここでは、読めない所を黙って飛ばす。
/// </summary>
internal sealed class UiBindingAnalyzer {
    internal const string Extension=".cgeui";
    private const string RowWord=UiTemplatePart.Row;
    private const string NewValue="値";
    private readonly UiBindingTypes Types;
    private readonly List<Diagnostic>Problems=[];
    private readonly Dictionary<string,INamedTypeSymbol>Components=new(StringComparer.Ordinal);
    private readonly Dictionary<string,(INamedTypeSymbol Type,Location Written)>Events=new(StringComparer.Ordinal);
    private string Path="";
    private SourceText Text=SourceText.From("");
    private UiBindingAnalyzer(Compilation Compilation)=>this.Types=new(Compilation);

    internal static UiBindingModel Analyze(
        ImmutableArray<(string Path,SourceText Text)>Screens,
        Compilation Compilation,
        Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions?GlobalOptions=null){
        // 画面を使えないコンパイル（道具や、画面を持たない試験）では、何もしない。
        if(Screens.IsEmpty||Compilation.GetTypeByMetadataName("CSharpGameEngine.Runtime.Windows.UiScreens") is null){ return UiBindingModel.Empty; }
        var DrawType=Compilation.GetTypeByMetadataName("CSharpGameEngine.Runtime.Windows.UiScreenDraw");
        var IsDrawn=DrawType is not null&&ExternalSystemCollector.IsAssemblyEnabled(Compilation,DrawType.ContainingAssembly,GlobalOptions);
        var Work=new UiBindingAnalyzer(Compilation);
        foreach(var (Path,Text) in Screens.OrderBy(static Screen=>Screen.Path,StringComparer.Ordinal)){
            Work.Path=Path;
            Work.Text=Text;
            try{
                Work.ReadPart(SceneJsonReader.Parse(Text.ToString()),null);
            }catch(SceneJsonException){
                // 壊れた JSON は cge ui check が知らせる。
            }
        }
        return new(
            [.. Work.Components.OrderBy(static Pair=>Pair.Key,StringComparer.Ordinal).Select(static Pair=>new UiBoundComponent(Pair.Key,FullName(Pair.Value),
                [.. UiBindingTypes.Readable(Pair.Value).Where(static Member=>UiValueShapes.Of(Member.Type)!=UiValueShape.None).Select(Bound)]))],
            [.. Work.Events.OrderBy(static Pair=>Pair.Key,StringComparer.Ordinal).Select(static Pair=>{
                var (Arguments,Settable,Repeated)=UiBindingTypes.Needed(Pair.Value.Type);
                return new UiBoundEvent(Pair.Key,FullName(Pair.Value.Type),[.. Arguments.Select(Bound)],[.. Settable.Select(Bound)],Repeated,Pair.Value.Written);
            })],
            [.. Work.Problems],
            IsDrawn);
    }
    private static string FullName(ITypeSymbol Type)=>Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    private static UiBoundMember Bound((string Name,ITypeSymbol Type)Member)=>new(Member.Name,FullName(Member.Type),UiValueShapes.Of(Member.Type));
    private void Wrong(DiagnosticDescriptor Kind,SceneJsonValue Place,string Reason)=>this.Problems.Add(Diagnostic.Create(Kind,this.At(Place),Reason));
    private Location At(SceneJsonValue Place)=>SceneJsonDslAnalyzer.Locate(this.Path,this.Text,Place.Start,Place.End);

    // ---- 部品 ----

    /// <param name="Row">繰り返しの行の中なら、その型。</param>
    private void ReadPart(SceneJsonValue Part,INamedTypeSymbol?Row){
        if(Part.Kind!=SceneJsonKind.Object){ return; }
        var Kind=Part.Get("kind")?.Text??"";
        if(Part.Get("repeat") is { Kind:SceneJsonKind.String }Repeat){ Row=this.Component(Repeat,Repeat.Text!); }
        foreach(var Member in Part.Properties){
            var Value=Member.Value;
            switch(Member.Name){
                case "text" or "help":this.Read(Value,Row,"字に出す",IsShown);break;
                case "value" when Kind is "item" or "value":this.Read(Value,Row,"字に出す",IsShown);break;
                case "value" when Kind=="toggle":this.Read(Value,Row,"toggle の値にする",static Shape=>Shape==UiValueShape.Flag);break;
                case "value" or "max" or "min" or "step":this.Read(Value,Row,Member.Name+" に使う",UiValueShapes.IsNumber);break;
                case "enabled" or "visible":this.Read(Value,Row,Member.Name+" に使う",static Shape=>Shape==UiValueShape.Flag);break;
                case "source":this.Read(Value,Row,"絵のファイルに使う",static Shape=>Shape==UiValueShape.Words);break;
                case "sort":this.Read(Value,Row,"並べる順に使う",IsShown);break;
                case "action" or "cancel":this.ReadEvent(Value,Kind,Row);break;
                case "children":
                    foreach(var Child in Value.Items){ this.ReadPart(Child,Row); }
                    break;
            }
        }
    }
    private static bool IsShown(UiValueShape Shape)=>UiValueShapes.IsNumber(Shape)||Shape==UiValueShape.Words;
    private void Read(SceneJsonValue Value,INamedTypeSymbol?Row,string Use,Func<UiValueShape,bool>IsRight){
        // 「@」で始まる字は、言葉の表の名前。
        if(Value is not { Kind:SceneJsonKind.String,Text:{ }Text }||Text.StartsWith("@",StringComparison.Ordinal)){ return; }
        foreach(var Run in UiTemplate.Parse(Text,out _)??[]){
            if(!Run.IsBinding||Run.Member.Length==0){ continue; }
            if(this.Member(Value,Run,Row) is not { }Found){ continue; }
            var Shape=UiValueShapes.Of(Found);
            if(!IsRight(Shape)){ this.Wrong(UiBindingDiagnostics.WrongValue,Value,$"{{{Run.Type}.{Run.Member}}} は {Found.ToDisplayString()} なので、{Use}ことはできない。{FixOf(Shape,Use)}"); }
        }
    }
    private static string FixOf(UiValueShape Shape,string Use){
        if(Use=="字に出す"&&Shape is UiValueShape.None or UiValueShape.Flag or UiValueShape.Entity){ return "字にした string の項目を C# に作り、それを読む。"; }
        return "条件や計算は、C# で済ませた項目を読む。";
    }

    /// <summary>コンポーネントの型。見つからなければ、理由を残して <see langword="null"/>。</summary>
    private INamedTypeSymbol?Component(SceneJsonValue Place,string Name){
        if(this.Types.Component(Name,out var Reason) is not { }Type){
            this.Wrong(UiBindingDiagnostics.WrongValue,Place,Reason);
            return null;
        }
        this.Components[Name]=Type;
        return Type;
    }
    /// <summary><c>{型.項目}</c> の、項目の型。</summary>
    private ITypeSymbol?Member(SceneJsonValue Place,UiTemplatePart Run,INamedTypeSymbol?Row){
        var Owner=Row;
        // 行の型が見つからない時は、repeat の所で知らせてある。
        if(Run.Type!=RowWord){ Owner=this.Component(Place,Run.Type); }
        if(Owner is null){ return null; }
        var Members=UiBindingTypes.Readable(Owner).ToArray();
        foreach(var (Name,Type) in Members){
            if(Name==Run.Member){ return Type; }
        }
        this.Wrong(UiBindingDiagnostics.WrongValue,Place,$"{Owner.Name} に、読める項目 {Run.Member} が無い。{UiWords.Fix(Run.Member,Members.Select(static Item=>Item.Name))}");
        return null;
    }

    // ---- 知らせ ----

    private void ReadEvent(SceneJsonValue Written,string Kind,INamedTypeSymbol?Row){
        var Named=Written;
        if(Written.Kind==SceneJsonKind.Object&&Written.Get("event") is { }Inside){ Named=Inside; }
        if(Named is not { Kind:SceneJsonKind.String,Text:{ }Name }){ return; }
        if(this.Types.Event(Name,out var Reason) is not { }Type){
            this.Wrong(UiBindingDiagnostics.WrongEvent,Named,Reason);
            return;
        }
        if(!this.Events.ContainsKey(Name)){ this.Events.Add(Name,(Type,this.At(Named))); }
        var (Arguments,Settable,_)=UiBindingTypes.Needed(Type);
        var Needed=Arguments.Concat(Settable).ToArray();
        var IsChanged=Kind is "toggle" or "slider";
        foreach(var (Item,ItemType) in Needed){
            var Shape=UiValueShapes.Of(ItemType);
            if(Shape==UiValueShape.None){
                this.Wrong(UiBindingDiagnostics.WrongEvent,Named,$"イベント {Name} の項目 {Item} は {ItemType.ToDisplayString()} なので、画面から渡せない。渡せるのは、数、字、bool、Entity。");
            }else if(IsChanged&&Item==NewValue){
                if(Kind=="toggle"&&Shape!=UiValueShape.Flag){ this.Wrong(UiBindingDiagnostics.WrongEvent,Named,$"toggle の新しい値は true か false なので、イベント {Name} の項目 {NewValue} を bool にする。"); }
                if(Kind=="slider"&&Shape is not (UiValueShape.Single or UiValueShape.Logical)){ this.Wrong(UiBindingDiagnostics.WrongEvent,Named,$"slider の新しい値は小数にもなるので、イベント {Name} の項目 {NewValue} を float か LogicalScalar にする。"); }
            }else if(Written.Kind!=SceneJsonKind.Object||Written.Get(Item) is not { }Value){
                this.Wrong(UiBindingDiagnostics.WrongEvent,Named,$"イベント {Name} の項目 {Item} に渡す値が無い。{{ \"event\": \"{Name}\", \"{Item}\": … }} のように書く。");
            }else{
                this.Pass(Value,Name,Item,ItemType,Shape,Row);
            }
        }
        if(IsChanged&&Needed.All(static Item=>Item.Name!=NewValue)){
            this.Wrong(UiBindingDiagnostics.WrongEvent,Named,$"{Kind} は新しい値を {NewValue} という項目で渡すが、イベント {Name} に無い。C# のイベントに {NewValue} を足す。");
        }
        foreach(var Member in Written.Properties){
            if(Member.Name=="event"||Needed.Any(Item=>Item.Name==Member.Name)){ continue; }
            this.Wrong(UiBindingDiagnostics.WrongEvent,Member.Value,$"イベント {Name} に、項目 {Member.Name} が無い。{UiWords.Fix(Member.Name,Needed.Select(static Item=>Item.Name))}");
        }
    }
    private void Pass(SceneJsonValue Value,string Event,string Item,ITypeSymbol ItemType,UiValueShape Shape,INamedTypeSymbol?Row){
        var Given=UiValueShape.None;
        var Shown=this.Text.ToString(TextSpan.FromBounds(Value.Start,Value.End));
        switch(Value.Kind){
            case SceneJsonKind.True or SceneJsonKind.False:Given=UiValueShape.Flag;break;
            case SceneJsonKind.Number:
                Given=UiValueShape.Single;
                if(Shape==UiValueShape.Whole&&UiValueShapes.Holds(ItemType.SpecialType,Value.Text!)){ Given=UiValueShape.Whole; }
                break;
            case SceneJsonKind.String:
                Given=UiValueShape.Words;
                if(Value.Text=="{"+RowWord+"}"){ Given=UiValueShape.Entity; }
                else if(UiTemplate.Parse(Value.Text!,out _) is { Count:1 }Runs&&Runs[0].IsBinding){
                    if(this.Member(Value,Runs[0],Row) is not { }Found){ return; }
                    Given=UiValueShapes.Of(Found);
                }
                break;
            default:return;
        }
        if(UiValueShapes.CanPass(Given,Shape)){ return; }
        this.Wrong(UiBindingDiagnostics.WrongEvent,Value,$"イベント {Event} の項目 {Item} は {ItemType.ToDisplayString()}（{UiValueShapes.NameOf(Shape)}）なので、{Shown} は渡せない。");
    }
}
