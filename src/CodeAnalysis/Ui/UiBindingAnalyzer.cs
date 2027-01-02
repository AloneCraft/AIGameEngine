using System.Collections.Immutable;
using AIGameEngine.SceneAnalysis.Json;
using AIGameEngine.Ui;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.CodeAnalysis;
/// <summary>
/// 画面ファイルに書いた型、項目、イベントの名前を C# と比べる。
/// 画面ファイルだけを見て分かる間違い（知らない言葉、置き方など）は、ビルドで動かす <c>cge ui check</c> が調べる。ここでは、読めない所を黙って飛ばす。
/// </summary>
internal sealed class UiBindingAnalyzer{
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
        if(Screens.IsEmpty||Compilation.GetTypeByMetadataName("AIGameEngine.Runtime.Windows.UiScreens") is null){return UiBindingModel.Empty;}
        var DrawType=Compilation.GetTypeByMetadataName("AIGameEngine.Runtime.Windows.UiScreenDraw");
        var IsDrawn=DrawType is not null&&!ExternalSystemCollector.IsSimulationOnly(GlobalOptions)&&ExternalSystemCollector.IsAssemblyEnabled(Compilation,DrawType.ContainingAssembly,GlobalOptions);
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
        if(Part.Kind!=SceneJsonKind.Object){return;}
        var Kind=Part.Get("kind")?.Text??"";
        if(Part.Get("repeat") is {Kind:SceneJsonKind.String}Repeat){Row=this.Component(Repeat,Repeat.Text!);}
        foreach(var Member in Part.Properties){
            var Value=Member.Value;
            switch(Member.Name){
                case "text" or "help":this.Read(Value,Row,ShowAsText,IsShown);break;
                case "value" when Kind is "item" or "value":this.Read(Value,Row,ShowAsText,IsShown);break;
                case "value" when Kind=="toggle":this.Read(Value,Row,T("toggle の値にする","set the toggle value","usar como valor del toggle","用作 toggle 的值","toggle 값으로 쓸"),static Shape=>Shape==UiValueShape.Flag);break;
                case "value" or "max" or "min" or "step":this.Read(Value,Row,UsedFor(Member.Name),UiValueShapes.IsNumber);break;
                case "enabled" or "visible":this.Read(Value,Row,UsedFor(Member.Name),static Shape=>Shape==UiValueShape.Flag);break;
                case "source":this.Read(Value,Row,T("絵のファイルに使う","be used as an image file","usar como archivo de imagen","用作图片文件","그림 파일에 쓸"),static Shape=>Shape==UiValueShape.Words);break;
                case "sort":this.Read(Value,Row,T("並べる順に使う","be used as the sort order","usar para ordenar","用于排序","정렬 순서에 쓸"),IsShown);break;
                case "action" or "cancel":this.ReadEvent(Value,Kind,Row);break;
                case "children":
                    foreach(var Child in Value.Items){this.ReadPart(Child,Row);}
                    break;
            }
        }
    }
    private static string ShowAsText=>T("字に出す","be shown as text","mostrar como texto","显示为文字","글자로 표시할");
    private static string UsedFor(string Member)=>T(Member+" に使う","be used for "+Member,"usar para "+Member,"用于 "+Member,Member+"에 쓸");
    private static bool IsShown(UiValueShape Shape)=>UiValueShapes.IsNumber(Shape)||Shape==UiValueShape.Words;
    private void Read(SceneJsonValue Value,INamedTypeSymbol?Row,string Use,Func<UiValueShape,bool>IsRight){
        // 「@」で始まる字は、言葉の表の名前。
        if(Value is not {Kind:SceneJsonKind.String,Text:{}Text}||Text.StartsWith("@",StringComparison.Ordinal)){return;}
        foreach(var Run in UiTemplate.Parse(Text,out _)??[]){
            if(!Run.IsBinding||Run.Member.Length==0){continue;}
            if(this.Member(Value,Run,Row) is not {}Found){continue;}
            var Shape=UiValueShapes.Of(Found);
            if(!IsRight(Shape)){this.Wrong(UiBindingDiagnostics.WrongValue,Value,T($"{{{Run.Type}.{Run.Member}}} は {Found.ToDisplayString()} なので、{Use}ことはできない。{FixOf(Shape,Use)}",$"{{{Run.Type}.{Run.Member}}} is {Found.ToDisplayString()}, so it cannot {Use}. {FixOf(Shape,Use)}",$"{{{Run.Type}.{Run.Member}}} es {Found.ToDisplayString()}, así que no se puede {Use}. {FixOf(Shape,Use)}",$"{{{Run.Type}.{Run.Member}}} 是 {Found.ToDisplayString()}，因此不能{Use}。{FixOf(Shape,Use)}",$"{{{Run.Type}.{Run.Member}}}은(는) {Found.ToDisplayString()}이므로 {Use} 수 없습니다. {FixOf(Shape,Use)}"));}
        }
    }
    private static string FixOf(UiValueShape Shape,string Use){
        if(Use==ShowAsText&&Shape is UiValueShape.None or UiValueShape.Flag or UiValueShape.Entity){return T("字にした string の項目を C# に作り、それを読む。","Create a string property in C# that holds the text, and read that.","Cree en C# una propiedad string con el texto y lea esa.","请在 C# 中创建存放文字结果的 string 项目，并读取它。","글자로 만든 string 항목을 C#에 만들고 그것을 읽으세요.");}
        return T("条件や計算は、C# で済ませた項目を読む。","Read a property where C# has already done the condition or calculation.","Lea una propiedad en la que C# ya haya resuelto la condición o el cálculo.","请读取已在 C# 中完成条件判断或计算的项目。","조건이나 계산은 C#에서 마친 항목을 읽으세요.");
    }

    /// <summary>コンポーネントの型。見つからなければ、理由を残して <see langword="null"/>。</summary>
    private INamedTypeSymbol?Component(SceneJsonValue Place,string Name){
        if(this.Types.Component(Name,out var Reason) is not {}Type){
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
        if(Run.Type!=RowWord){Owner=this.Component(Place,Run.Type);}
        if(Owner is null){return null;}
        var Members=UiBindingTypes.Readable(Owner).ToArray();
        foreach(var (Name,Type) in Members){
            if(Name==Run.Member){return Type;}
        }
        this.Wrong(UiBindingDiagnostics.WrongValue,Place,T($"{Owner.Name} に、読める項目 {Run.Member} が無い。{UiWords.Fix(Run.Member,Members.Select(static Item=>Item.Name))}",$"{Owner.Name} has no readable member {Run.Member}. {UiWords.Fix(Run.Member,Members.Select(static Item=>Item.Name))}",$"{Owner.Name} no tiene ningún miembro legible {Run.Member}. {UiWords.Fix(Run.Member,Members.Select(static Item=>Item.Name))}",$"{Owner.Name} 中没有可读取的项目 {Run.Member}。{UiWords.Fix(Run.Member,Members.Select(static Item=>Item.Name))}",$"{Owner.Name}에 읽을 수 있는 항목 {Run.Member}이(가) 없습니다. {UiWords.Fix(Run.Member,Members.Select(static Item=>Item.Name))}"));
        return null;
    }

    // ---- 知らせ ----

    private void ReadEvent(SceneJsonValue Written,string Kind,INamedTypeSymbol?Row){
        var Named=Written;
        if(Written.Kind==SceneJsonKind.Object&&Written.Get("event") is {}Inside){Named=Inside;}
        if(Named is not {Kind:SceneJsonKind.String,Text:{}Name}){return;}
        if(this.Types.Event(Name,out var Reason) is not {}Type){
            this.Wrong(UiBindingDiagnostics.WrongEvent,Named,Reason);
            return;
        }
        if(!this.Events.ContainsKey(Name)){this.Events.Add(Name,(Type,this.At(Named)));}
        var (Arguments,Settable,_)=UiBindingTypes.Needed(Type);
        var Needed=Arguments.Concat(Settable).ToArray();
        var IsChanged=Kind is "toggle" or "slider";
        foreach(var (Item,ItemType) in Needed){
            var Shape=UiValueShapes.Of(ItemType);
            if(Shape==UiValueShape.None){
                this.Wrong(UiBindingDiagnostics.WrongEvent,Named,T($"イベント {Name} の項目 {Item} は {ItemType.ToDisplayString()} なので、画面から渡せない。渡せるのは、数、字、bool、Entity。",$"Member {Item} of event {Name} is {ItemType.ToDisplayString()}, so it cannot be passed from the screen. Numbers, text, bool and Entity can be passed.",$"El miembro {Item} del evento {Name} es {ItemType.ToDisplayString()}, así que no se puede pasar desde la pantalla. Se pueden pasar números, texto, bool y Entity.",$"事件 {Name} 的项目 {Item} 是 {ItemType.ToDisplayString()}，无法从界面传递。可传递的是数值、文字、bool、Entity。",$"이벤트 {Name}의 항목 {Item}은(는) {ItemType.ToDisplayString()}이므로 화면에서 넘길 수 없습니다. 넘길 수 있는 것은 숫자, 글자, bool, Entity입니다."));
            }else if(IsChanged&&Item==NewValue){
                if(Kind=="toggle"&&Shape!=UiValueShape.Flag){this.Wrong(UiBindingDiagnostics.WrongEvent,Named,T($"toggle の新しい値は true か false なので、イベント {Name} の項目 {NewValue} を bool にする。",$"The new value of a toggle is true or false, so make member {NewValue} of event {Name} a bool.",$"El nuevo valor de un toggle es true o false: haga bool el miembro {NewValue} del evento {Name}.",$"toggle 的新值为 true 或 false，请将事件 {Name} 的项目 {NewValue} 设为 bool。",$"toggle의 새 값은 true나 false이므로 이벤트 {Name}의 항목 {NewValue}을(를) bool로 하세요."));}
                if(Kind=="slider"&&Shape is not (UiValueShape.Single or UiValueShape.Logical)){this.Wrong(UiBindingDiagnostics.WrongEvent,Named,T($"slider の新しい値は小数にもなるので、イベント {Name} の項目 {NewValue} を float か LogicalScalar にする。",$"The new value of a slider can be fractional, so make member {NewValue} of event {Name} a float or LogicalScalar.",$"El nuevo valor de un slider puede ser decimal: haga float o LogicalScalar el miembro {NewValue} del evento {Name}.",$"slider 的新值可能是小数，请将事件 {Name} 的项目 {NewValue} 设为 float 或 LogicalScalar。",$"slider의 새 값은 소수가 될 수 있으므로 이벤트 {Name}의 항목 {NewValue}을(를) float나 LogicalScalar로 하세요."));}
            }else if(Written.Kind!=SceneJsonKind.Object||Written.Get(Item) is not {}Value){
                this.Wrong(UiBindingDiagnostics.WrongEvent,Named,T($"イベント {Name} の項目 {Item} に渡す値が無い。{{ \"event\": \"{Name}\", \"{Item}\": … }} のように書く。",$"There is no value to pass to member {Item} of event {Name}. Write it like {{ \"event\": \"{Name}\", \"{Item}\": … }}.",$"No hay valor para el miembro {Item} del evento {Name}. Escríbalo así: {{ \"event\": \"{Name}\", \"{Item}\": … }}.",$"事件 {Name} 的项目 {Item} 没有要传递的值。请按 {{ \"event\": \"{Name}\", \"{Item}\": … }} 的形式书写。",$"이벤트 {Name}의 항목 {Item}에 넘길 값이 없습니다. {{ \"event\": \"{Name}\", \"{Item}\": … }}처럼 쓰세요."));
            }else{
                this.Pass(Value,Name,Item,ItemType,Shape,Row);
            }
        }
        if(IsChanged&&Needed.All(static Item=>Item.Name!=NewValue)){
            this.Wrong(UiBindingDiagnostics.WrongEvent,Named,T($"{Kind} は新しい値を {NewValue} という項目で渡すが、イベント {Name} に無い。C# のイベントに {NewValue} を足す。",$"{Kind} passes the new value in a member named {NewValue}, but event {Name} has none. Add {NewValue} to the C# event.",$"{Kind} pasa el nuevo valor en un miembro llamado {NewValue}, pero el evento {Name} no lo tiene. Añada {NewValue} al evento de C#.",$"{Kind} 通过名为 {NewValue} 的项目传递新值，但事件 {Name} 中没有。请在 C# 事件中添加 {NewValue}。",$"{Kind}은(는) 새 값을 {NewValue}(이)라는 항목으로 넘기지만 이벤트 {Name}에 없습니다. C# 이벤트에 {NewValue}을(를) 추가하세요."));
        }
        foreach(var Member in Written.Properties){
            if(Member.Name=="event"||Needed.Any(Item=>Item.Name==Member.Name)){continue;}
            this.Wrong(UiBindingDiagnostics.WrongEvent,Member.Value,T($"イベント {Name} に、項目 {Member.Name} が無い。{UiWords.Fix(Member.Name,Needed.Select(static Item=>Item.Name))}",$"Event {Name} has no member {Member.Name}. {UiWords.Fix(Member.Name,Needed.Select(static Item=>Item.Name))}",$"El evento {Name} no tiene el miembro {Member.Name}. {UiWords.Fix(Member.Name,Needed.Select(static Item=>Item.Name))}",$"事件 {Name} 中没有项目 {Member.Name}。{UiWords.Fix(Member.Name,Needed.Select(static Item=>Item.Name))}",$"이벤트 {Name}에 항목 {Member.Name}이(가) 없습니다. {UiWords.Fix(Member.Name,Needed.Select(static Item=>Item.Name))}"));
        }
    }
    private void Pass(SceneJsonValue Value,string Event,string Item,ITypeSymbol ItemType,UiValueShape Shape,INamedTypeSymbol?Row){
        var Given=UiValueShape.None;
        var Shown=this.Text.ToString(TextSpan.FromBounds(Value.Start,Value.End));
        switch(Value.Kind){
            case SceneJsonKind.True or SceneJsonKind.False:Given=UiValueShape.Flag;break;
            case SceneJsonKind.Number:
                Given=UiValueShape.Single;
                if(Shape==UiValueShape.Whole&&UiValueShapes.Holds(ItemType.SpecialType,Value.Text!)){Given=UiValueShape.Whole;}
                break;
            case SceneJsonKind.String:
                Given=UiValueShape.Words;
                if(Value.Text=="{"+RowWord+"}"){Given=UiValueShape.Entity;}
                else if(UiTemplate.Parse(Value.Text!,out _) is {Count:1}Runs&&Runs[0].IsBinding){
                    if(this.Member(Value,Runs[0],Row) is not {}Found){return;}
                    Given=UiValueShapes.Of(Found);
                }
                break;
            default:return;
        }
        if(UiValueShapes.CanPass(Given,Shape)){return;}
        this.Wrong(UiBindingDiagnostics.WrongEvent,Value,T($"イベント {Event} の項目 {Item} は {ItemType.ToDisplayString()}（{UiValueShapes.NameOf(Shape)}）なので、{Shown} は渡せない。",$"Member {Item} of event {Event} is {ItemType.ToDisplayString()} ({UiValueShapes.NameOf(Shape)}), so {Shown} cannot be passed.",$"El miembro {Item} del evento {Event} es {ItemType.ToDisplayString()} ({UiValueShapes.NameOf(Shape)}), así que no se puede pasar {Shown}.",$"事件 {Event} 的项目 {Item} 是 {ItemType.ToDisplayString()}（{UiValueShapes.NameOf(Shape)}），因此无法传递 {Shown}。",$"이벤트 {Event}의 항목 {Item}은(는) {ItemType.ToDisplayString()}({UiValueShapes.NameOf(Shape)})이므로 {Shown}은(는) 넘길 수 없습니다."));
    }
}
