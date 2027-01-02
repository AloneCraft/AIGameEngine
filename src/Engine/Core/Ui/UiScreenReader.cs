using System.Text.Json;
using AIGameEngine.Core;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Ui;
/// <summary><c>.cgeui</c> の JSON を部品の木に直し、書き間違いを全部集める。</summary>
internal sealed class UiScreenReader(UiProblems Problems){
    private const string Children="children";
    private static readonly UiKind[]Every=[.. Enum.GetValues<UiKind>().Where(static Kind=>Kind is >UiKind.Unknown and <UiKind.Title)];
    private static readonly UiKind[]Pressable=[UiKind.Item,UiKind.Toggle,UiKind.Slider,UiKind.Menu,UiKind.Text];
    /// <summary>項目と、それを書ける種類。</summary>
    private static readonly Dictionary<string,UiKind[]>Entries=new(){
        ["schema"]=[UiKind.Screen],["kind"]=Every,["name"]=Every,[Children]=[UiKind.Screen,UiKind.Menu,UiKind.Group],
        ["text"]=[UiKind.Menu,UiKind.Item,UiKind.Toggle,UiKind.Slider,UiKind.Text,UiKind.Value,UiKind.Gauge],
        ["help"]=Pressable,["icon"]=[UiKind.Item,UiKind.Toggle,UiKind.Slider,UiKind.Menu],["access"]=Pressable,["enabled"]=Pressable,
        ["value"]=[UiKind.Item,UiKind.Value,UiKind.Gauge,UiKind.Toggle,UiKind.Slider],["max"]=[UiKind.Gauge,UiKind.Slider],
        ["min"]=[UiKind.Slider],["step"]=[UiKind.Slider],["unit"]=[UiKind.Item,UiKind.Value,UiKind.Gauge,UiKind.Slider],
        ["source"]=[UiKind.Image],["visible"]=Every,
        ["repeat"]=[UiKind.Item,UiKind.Group,UiKind.Value,UiKind.Gauge,UiKind.Image],["sort"]=[UiKind.Item,UiKind.Group,UiKind.Value,UiKind.Gauge,UiKind.Image],
        ["action"]=[UiKind.Item,UiKind.Toggle,UiKind.Slider,UiKind.Text],["reveal"]=[UiKind.Text],["pause"]=[UiKind.Screen],["cancel"]=[UiKind.Screen],
    };
    private static readonly Dictionary<UiKind,string[]>Required=new(){
        [UiKind.Item]=["text","action"],[UiKind.Toggle]=["text","value","action"],[UiKind.Slider]=["text","value","min","max","step","action"],
        [UiKind.Text]=["text"],[UiKind.Value]=["value"],[UiKind.Gauge]=["value","max"],[UiKind.Image]=["source"],
    };
    /// <summary>見え方の言葉。画面ファイルに書いてあったら、見た目ファイルへ案内する。</summary>
    private static readonly HashSet<string>LookWords=[.. UiLookTable.Words.Except(UiLookTable.PartsOf(UiKind.Item)),"position","background","border","margin","rotation","visibleRows","fontSize","style","animation"];
    private readonly Dictionary<string,SourceLocation>Names=new(StringComparer.Ordinal);

    internal UiPart Read(UiJsonNode Json){
        var Root=this.ReadPart(Json,null,UiKind.Screen,false);
        this.CheckPlacement(Root);
        return Root;
    }

    private UiPart ReadPart(UiJsonNode Json,UiPart?Parent,UiKind Expected,bool InRow){
        var Kind=this.ReadKind(Json,Parent,Expected);
        var Location=Json.Location;
        if(Json.Find("kind") is {}Written){Location=Written.Location;}
        var Name=this.ReadName(Json);
        InRow|=Json.Find("repeat") is not null;
        var Values=new Dictionary<string,UiJsonNode>(StringComparer.Ordinal);
        foreach(var Member in Json.Members){
            if(Member.Name is not ("kind" or "name" or Children or "schema")&&this.IsKnownHere(Member,Kind,Json,Parent)&&this.IsRight(Member.Name,Member.Value,Kind,InRow)){
                Values.Add(Member.Name,Member.Value);
            }else if(Member.Name is Children or "schema"){
                this.IsKnownHere(Member,Kind,Json,Parent);
            }
        }
        this.CheckRequired(Json,Kind,Parent,Location);
        this.CheckRange(Values);
        var Result=new UiPart(Kind,Name,Location,Parent,Values);
        if(Json.Find(Children) is {}Inside&&(Kind==UiKind.Unknown||Entries[Children].Contains(Kind))){
            if(Inside.Kind==JsonValueKind.Array){
                var Parts=new List<UiPart>();
                foreach(var Item in Inside.Items){
                    if(Item.Kind==JsonValueKind.Object){Parts.Add(this.ReadPart(Item,Result,UiKind.Unknown,InRow));}
                    else{UiShape.Wrong(Item,T("部品ではない","This is not a part","Esto no es una pieza","不是部件","부품이 아닙니다"),T("{ \"kind\": \"item\", \"name\": \"名前\" } のように書く。","Write it like { \"kind\": \"item\", \"name\": \"name\" }.","Escríbelo como { \"kind\": \"item\", \"name\": \"nombre\" }.","请按 { \"kind\": \"item\", \"name\": \"名称\" } 的形式写。","{ \"kind\": \"item\", \"name\": \"이름\" }처럼 쓰세요."),Problems);}
                }
                Result.Children=Parts;
            }else{
                UiShape.Wrong(Inside,T("children は部品の並び","children is a list of parts","children es una lista de piezas","children 是部件列表","children은 부품 목록입니다"),T("[ { \"kind\": \"item\", … } ] のように書く。","Write it like [ { \"kind\": \"item\", … } ].","Escríbelo como [ { \"kind\": \"item\", … } ].","请按 [ { \"kind\": \"item\", … } ] 的形式写。","[ { \"kind\": \"item\", … } ]처럼 쓰세요."),Problems);
            }
        }
        return Result;
    }

    private UiKind ReadKind(UiJsonNode Json,UiPart?Parent,UiKind Expected){
        if(Json.Find("kind") is not {}Written){
            var Example="item";
            if(Parent is null){Example="screen";}
            Problems.Error(UiProblemKind.MissingEntry,Json.Location,T("部品の種類が無い。","The part kind is missing.","Falta el tipo de pieza.","缺少部件种类。","부품 종류가 없습니다."),T($"\"kind\": \"{Example}\" のように書く。使えるのは {string.Join(T("、",", ",", ","、",", "),UiNames.ScreenKinds)}。",$"Write it like \"kind\": \"{Example}\". Allowed: {string.Join(T("、",", ",", ","、",", "),UiNames.ScreenKinds)}.",$"Escríbelo como \"kind\": \"{Example}\". Se permite: {string.Join(T("、",", ",", ","、",", "),UiNames.ScreenKinds)}.",$"请按 \"kind\": \"{Example}\" 的形式写。可以使用：{string.Join(T("、",", ",", ","、",", "),UiNames.ScreenKinds)}。",$"\"kind\": \"{Example}\"처럼 쓰세요. 쓸 수 있는 값: {string.Join(T("、",", ",", ","、",", "),UiNames.ScreenKinds)}."));
            return Expected;
        }
        var Kind=UiNames.Kind(Written.Text);
        if(!UiNames.ScreenKinds.Contains(Written.Text)){
            Problems.Error(UiProblemKind.UnknownWord,Written.Location,T($"知らない種類 {UiShape.Shorten(Written)}。",$"Unknown kind {UiShape.Shorten(Written)}.",$"Tipo desconocido: {UiShape.Shorten(Written)}.",$"未知种类 {UiShape.Shorten(Written)}。",$"알 수 없는 종류 {UiShape.Shorten(Written)}."),UiWords.Fix(Written.Text,UiNames.ScreenKinds));
            return Expected;
        }
        if((Parent is null)!=(Kind==UiKind.Screen)){
            Problems.Error(UiProblemKind.Placement,Written.Location,T("screen は 1 つのファイルに 1 つだけ。","A file can have only one screen.","Un archivo solo puede tener un screen.","一个文件中只能有 1 个 screen。","screen은 파일 하나에 하나뿐입니다."),T("一番外側にだけ \"kind\": \"screen\" と書く。","Write \"kind\": \"screen\" only on the outermost part.","Escribe \"kind\": \"screen\" solo en la pieza más externa.","只在最外层写 \"kind\": \"screen\"。","가장 바깥에만 \"kind\": \"screen\"이라고 쓰세요."));
        }
        return Kind;
    }

    private string ReadName(UiJsonNode Json){
        if(Json.Find("name") is not {}Written){
            Problems.Error(UiProblemKind.MissingEntry,Json.Location,T("部品の名前が無い。","The part has no name.","La pieza no tiene nombre.","缺少部件名称。","부품 이름이 없습니다."),T("\"name\": \"画面の中で 1 つだけの名前\" と書く。見た目ファイルと試験が、この名前で指す。","Write \"name\": \"a name unique in the screen\". Look files and tests refer to it by this name.","Escribe \"name\": \"nombre único en la pantalla\". Los archivos de apariencia y las pruebas usan este nombre.","请写 \"name\": \"界面中唯一的名称\"。外观文件和测试用这个名称指定它。","\"name\": \"화면 안에서 하나뿐인 이름\"이라고 쓰세요. 모양 파일과 테스트가 이 이름으로 가리킵니다."));
            return "";
        }
        if(Written.Kind!=JsonValueKind.String||!UiNames.IsUsableName(Written.Text)){
            UiShape.Wrong(Written,T("名前に使えない","This cannot be used as a name","Esto no se puede usar como nombre","不能用作名称","이름으로 쓸 수 없습니다"),T("1 字以上の字を書く。/、:、#、@ と、前後の空白は使えない。","Write one or more characters. You cannot use / : # @ or leading or trailing spaces.","Escribe al menos un carácter. No se admiten / : # @ ni espacios al principio o al final.","请写 1 个以上的字符。不能使用 / : # @ 和首尾空格。","1자 이상 쓰세요. / : # @ 와 앞뒤 공백은 쓸 수 없습니다."),Problems);
            return Written.Text;
        }
        if(this.Names.TryGetValue(Written.Text,out var First)){
            Problems.Error(UiProblemKind.DuplicateName,Written.Location,T($"同じ名前「{Written.Text}」が 2 つある。",$"There are two items named \"{Written.Text}\".",$"Hay dos elementos llamados \"{Written.Text}\".",$"有 2 个同名的「{Written.Text}」。",$"같은 이름 \"{Written.Text}\"이(가) 2개 있습니다."),T($"{First.Line} 行目の物と違う名前にする。",$"Use a name different from the one on line {First.Line}.",$"Usa un nombre distinto del de la línea {First.Line}.",$"请使用与第 {First.Line} 行不同的名称。",$"{First.Line}행의 것과 다른 이름을 쓰세요."));
        }else{
            this.Names.Add(Written.Text,Written.Location);
        }
        return Written.Text;
    }

    /// <summary>その種類に書ける項目か。違えば、理由と直し方を残す。</summary>
    private bool IsKnownHere(UiJsonMember Member,UiKind Kind,UiJsonNode Json,UiPart?Parent){
        if(!Entries.TryGetValue(Member.Name,out var Kinds)){
            if(LookWords.Contains(Member.Name)){
                Problems.Error(UiProblemKind.Misplaced,Member.Location,T($"見え方の \"{Member.Name}\" は、画面ファイルには書けない。",$"The appearance entry \"{Member.Name}\" cannot be written in a screen file.",$"La entrada de apariencia \"{Member.Name}\" no se puede escribir en un archivo de pantalla.",$"外观项 \"{Member.Name}\" 不能写在界面文件中。",$"모양 항목 \"{Member.Name}\"은(는) 화면 파일에 쓸 수 없습니다."),T("見た目ファイル（.cgeuitheme）の rules に、\"種類#名前\" の鍵で書く。","Write it in the rules of the look file (.cgeuitheme) with a \"kind#name\" key.","Escríbelo en las rules del archivo de apariencia (.cgeuitheme) con una clave \"tipo#nombre\".","请在外观文件（.cgeuitheme）的 rules 中用 \"种类#名称\" 键书写。","모양 파일(.cgeuitheme)의 rules에 \"종류#이름\" 키로 쓰세요."));
            }else{
                Problems.Error(UiProblemKind.UnknownWord,Member.Location,T($"知らない項目 \"{Member.Name}\"。",$"Unknown entry \"{Member.Name}\".",$"Entrada desconocida: \"{Member.Name}\".",$"未知项 \"{Member.Name}\"。",$"알 수 없는 항목 \"{Member.Name}\"."),UiWords.Fix(Member.Name,Entries.Where(Entry=>Kind==UiKind.Unknown||Entry.Value.Contains(Kind)).Select(static Entry=>Entry.Key)));
            }
            return false;
        }
        if(Kind==UiKind.Unknown){return true;}
        if(!Kinds.Contains(Kind)){
            Problems.Error(UiProblemKind.Misplaced,Member.Location,T($"\"{Member.Name}\" は {UiNames.Of(Kind)} には書けない。",$"\"{Member.Name}\" cannot be written on {UiNames.Of(Kind)}.",$"\"{Member.Name}\" no se puede escribir en {UiNames.Of(Kind)}.",$"\"{Member.Name}\" 不能写在 {UiNames.Of(Kind)} 上。",$"\"{Member.Name}\"은(는) {UiNames.Of(Kind)}에 쓸 수 없습니다."),T($"書けるのは {string.Join(T("、",", ",", ","、",", "),Kinds.Select(UiNames.Of))}。",$"It can be written on: {string.Join(T("、",", ",", ","、",", "),Kinds.Select(UiNames.Of))}.",$"Se puede escribir en: {string.Join(T("、",", ",", ","、",", "),Kinds.Select(UiNames.Of))}.",$"可以写在：{string.Join(T("、",", ",", ","、",", "),Kinds.Select(UiNames.Of))}。",$"쓸 수 있는 곳: {string.Join(T("、",", ",", ","、",", "),Kinds.Select(UiNames.Of))}."));
            return false;
        }
        if(Kinds==Pressable||Member.Name=="icon"){
            if(Kind==UiKind.Menu&&!IsInMenu(Parent)){
                Problems.Error(UiProblemKind.Misplaced,Member.Location,T($"\"{Member.Name}\" は、一番外側の menu には書けない。",$"\"{Member.Name}\" cannot be written on the outermost menu.",$"\"{Member.Name}\" no se puede escribir en el menu más externo.",$"\"{Member.Name}\" 不能写在最外层的 menu 上。",$"\"{Member.Name}\"은(는) 가장 바깥 menu에 쓸 수 없습니다."),T("入れ子の menu だけが、押して開く行になる。","Only a nested menu becomes a row that opens when pressed.","Solo un menu anidado se convierte en una fila que se abre al pulsarla.","只有嵌套的 menu 才会成为点击打开的行。","중첩된 menu만 눌러서 여는 행이 됩니다."));
                return false;
            }
            if(Kind==UiKind.Text&&Json.Find("action") is null){
                Problems.Error(UiProblemKind.Misplaced,Member.Location,T($"\"{Member.Name}\" は、押せる部品にだけ書ける。",$"\"{Member.Name}\" can be written only on a pressable part.",$"\"{Member.Name}\" solo se puede escribir en una pieza pulsable.",$"\"{Member.Name}\" 只能写在可点击的部件上。",$"\"{Member.Name}\"은(는) 누를 수 있는 부품에만 쓸 수 있습니다."),T("text を押せるようにするなら、\"action\" も書く。","To make text pressable, also write \"action\".","Para que un text se pueda pulsar, escribe también \"action\".","要让 text 可点击，请同时写 \"action\"。","text를 누를 수 있게 하려면 \"action\"도 쓰세요."));
                return false;
            }
        }
        if(Member.Name=="sort"&&Json.Find("repeat") is null){
            Problems.Error(UiProblemKind.Misplaced,Member.Location,T("\"sort\" だけでは、並べる行が無い。","\"sort\" alone has no rows to order.","Con solo \"sort\" no hay filas que ordenar.","只有 \"sort\" 时没有可排列的行。","\"sort\"만으로는 정렬할 행이 없습니다."),T("\"repeat\": \"型の名前\" も書く。","Also write \"repeat\": \"type name\".","Escribe también \"repeat\": \"nombre del tipo\".","请同时写 \"repeat\": \"类型名称\"。","\"repeat\": \"타입 이름\"도 쓰세요."));
            return false;
        }
        return true;
    }
    private static bool IsInMenu(UiPart?Parent)=>Parent is not null&&Parent.Ancestors.Prepend(Parent).Any(static Owner=>Owner.Kind==UiKind.Menu);

    private void CheckRequired(UiJsonNode Json,UiKind Kind,UiPart?Parent,SourceLocation Location){
        var Names=Required.GetValueOrDefault(Kind,[]);
        if(Kind==UiKind.Menu&&IsInMenu(Parent)){Names=["text"];}
        foreach(var Name in Names){
            if(Json.Find(Name) is null){Problems.Error(UiProblemKind.MissingEntry,Location,T($"{UiNames.Of(Kind)} に要る \"{Name}\" が無い。",$"{UiNames.Of(Kind)} requires \"{Name}\", which is missing.",$"{UiNames.Of(Kind)} necesita \"{Name}\" y falta.",$"缺少 {UiNames.Of(Kind)} 所需的 \"{Name}\"。",$"{UiNames.Of(Kind)}에 필요한 \"{Name}\"이(가) 없습니다."),T($"\"{Name}\" を書く。",$"Write \"{Name}\".",$"Escribe \"{Name}\".",$"请写 \"{Name}\"。",$"\"{Name}\"을(를) 쓰세요."));}
        }
    }

    private void CheckRange(Dictionary<string,UiJsonNode>Values){
        if(Values.TryGetValue("min",out var Least)&&Values.TryGetValue("max",out var Most)&&Most.Number<=Least.Number){
            UiShape.Wrong(Most,T("上限が下限より大きくない","The maximum is not greater than the minimum","El máximo no es mayor que el mínimo","上限不大于下限","상한이 하한보다 크지 않습니다"),T("max は min より大きい数にする。","Make max greater than min.","Haz max mayor que min.","max 应大于 min。","max는 min보다 큰 수로 하세요."),Problems);
            Values.Remove("max");
        }
    }

    private bool IsRight(string Name,UiJsonNode Json,UiKind Kind,bool InRow){
        switch(Name){
            case "text" or "help":return this.IsText(Json,InRow);
            case "icon":return this.IsIcon(Json);
            case "access":
                if(Json.Kind==JsonValueKind.String&&Json.Text.Length==1&&char.IsAsciiLetterOrDigit(Json.Text[0])){return true;}
                UiShape.Wrong(Json,T("選ぶための字ではない","This is not a character for selection","Esto no es un carácter de selección","不是用于选择的字符","선택용 문자가 아닙니다"),T("A から Z か、0 から 9 の 1 文字を書く。","Write a single character from A to Z or 0 to 9.","Escribe un solo carácter de la A a la Z o del 0 al 9.","请写 A 到 Z 或 0 到 9 中的 1 个字符。","A에서 Z 또는 0에서 9 중 1글자를 쓰세요."),Problems);
                return false;
            case "unit":return this.IsWord(Json,T("単位の名前","a unit name","un nombre de unidad","单位名称","단위 이름"),T("\"money\" のように、見た目ファイルの units にある名前を書く。","Write a name from units in the look file, such as \"money\".","Escribe un nombre de units del archivo de apariencia, como \"money\".","请写外观文件 units 中的名称，例如 \"money\"。","\"money\"처럼 모양 파일의 units에 있는 이름을 쓰세요."));
            case "enabled" or "visible":return this.IsFlagOrValue(Json,InRow);
            case "value" when Kind==UiKind.Toggle:return this.IsFlagOrValue(Json,InRow);
            case "value" when Kind is UiKind.Item or UiKind.Value:return this.IsShownValue(Json,InRow);
            case "value" or "max" or "min":return this.IsNumberOrValue(Json,InRow,false);
            case "step":return this.IsNumberOrValue(Json,InRow,true);
            case "pause":
                if(UiShape.IsFlag(Json)){return true;}
                UiShape.Wrong(Json,T("入り切りではない","This is not an on/off value","Esto no es un valor de activado o desactivado","不是开关值","켜기/끄기 값이 아닙니다"),T("true か false を書く。","Write true or false.","Escribe true o false.","请写 true 或 false。","true 또는 false를 쓰세요."),Problems);
                return false;
            case "reveal":
                if(Json.Number>0f&&UiShape.IsNumber(Json)){return true;}
                UiShape.Wrong(Json,T("1 字の秒数ではない","This is not a number of seconds per character","Esto no son segundos por carácter","不是每个字的秒数","1자당 초 수가 아닙니다"),T("0 より大きい秒数を書く。すぐに全部出すなら、この項目を消す。","Write a number of seconds greater than 0. To show everything at once, remove this entry.","Escribe un número de segundos mayor que 0. Para mostrarlo todo a la vez, quita esta entrada.","请写大于 0 的秒数。要一次全部显示时请删除此项。","0보다 큰 초 수를 쓰세요. 바로 전부 표시하려면 이 항목을 지우세요."),Problems);
                return false;
            case "source":
                if(Json.Kind==JsonValueKind.String&&Json.Text.StartsWith('{')){return this.IsOneValue(Json,InRow);}
                return UiShape.IsPath(Json,UiShape.Images,false,Problems);
            case "repeat":
                if(Json.Kind==JsonValueKind.String&&UiTemplate.IsIdentifier(Json.Text)){return true;}
                UiShape.Wrong(Json,T("繰り返す型ではない","This is not a type to repeat","Esto no es un tipo para repetir","不是要重复的类型","반복할 타입이 아닙니다"),T("{ } を付けずに、型の名前だけを書く。例：\"道具\"。","Write only the type name, without { }. Example: \"道具\".","Escribe solo el nombre del tipo, sin { }. Ejemplo: \"道具\".","不加 { }，只写类型名称。例：\"道具\"。","{ } 없이 타입 이름만 쓰세요. 예: \"道具\"."),Problems);
                return false;
            case "sort":
                if(Json.Kind==JsonValueKind.String&&UiTemplate.Parse(Json.Text,out _) is [{Type:UiTemplatePart.Row,Member.Length:>0}]){return true;}
                UiShape.Wrong(Json,T("並べる値ではない","This is not a value to sort by","Esto no es un valor para ordenar","不是用于排序的值","정렬할 값이 아닙니다"),T("\"{行.項目}\" と書く。","Write \"{行.項目}\".","Escribe \"{行.項目}\".","请写 \"{行.項目}\"。","\"{行.項目}\"이라고 쓰세요."),Problems);
                return false;
            case "action" or "cancel":return this.IsAction(Json,Kind,InRow);
            default:return true;
        }
    }
    private bool IsText(UiJsonNode Json,bool InRow){
        if(Json.Kind!=JsonValueKind.String){
            UiShape.Wrong(Json,T("字ではない","This is not text","Esto no es texto","不是文字","글자가 아닙니다"),T("\"\" で囲んだ字を書く。","Write text inside \"\".","Escribe el texto entre \"\".","请写用 \"\" 括起的文字。","\"\"로 감싼 글자를 쓰세요."),Problems);
            return false;
        }
        return this.ParseValues(Json,InRow) is not null;
    }
    private bool IsWord(UiJsonNode Json,string What,string Fix){
        if(Json.Kind==JsonValueKind.String&&UiNames.IsUsableName(Json.Text)){return true;}
        UiShape.Wrong(Json,T(What+"ではない",$"Not {What}",$"No es {What}",$"不是{What}",$"{What}이(가) 아닙니다"),Fix,Problems);
        return false;
    }
    private bool IsIcon(UiJsonNode Json){
        if(!this.IsWord(Json,T("印の名前","an icon name","un nombre de icono","图标名称","아이콘 이름"),T("\"save\" のように、見た目ファイルの icons にある名前を書く。","Write a name from icons in the look file, such as \"save\".","Escribe un nombre de icons del archivo de apariencia, como \"save\".","请写外观文件 icons 中的名称，例如 \"save\"。","\"save\"처럼 모양 파일의 icons에 있는 이름을 쓰세요."))){return false;}
        if(!UiLookTable.MadeIcons.Contains(Json.Text)){return true;}
        UiShape.Wrong(Json,T("エンジンが使う印の名前","This is an icon name used by the engine","Es un nombre de icono que usa el motor","这是引擎使用的图标名称","엔진이 사용하는 아이콘 이름입니다"),T("別の名前にする。","Use another name.","Usa otro nombre.","请使用其他名称。","다른 이름을 쓰세요."),Problems);
        return false;
    }
    private bool IsFlagOrValue(UiJsonNode Json,bool InRow){
        if(UiShape.IsFlag(Json)){return true;}
        if(Json.Kind==JsonValueKind.String&&Json.Text.StartsWith('{')){return this.IsOneValue(Json,InRow);}
        UiShape.Wrong(Json,T("入り切りではない","This is not an on/off value","Esto no es un valor de activado o desactivado","不是开关值","켜기/끄기 값이 아닙니다"),T("true か false、または \"{型.項目}\" を書く。","Write true, false or \"{型.項目}\".","Escribe true, false o \"{型.項目}\".","请写 true、false 或 \"{型.項目}\"。","true, false 또는 \"{型.項目}\"을 쓰세요."),Problems);
        return false;
    }
    private bool IsNumberOrValue(UiJsonNode Json,bool InRow,bool Positive){
        if(UiShape.IsNumber(Json)){
            if(!Positive||Json.Number>0f){return true;}
            UiShape.Wrong(Json,T("動く量にならない","This is not a step amount","Esto no es un incremento","不是步进量","변화량이 아닙니다"),T("0 より大きい数を書く。","Write a number greater than 0.","Escribe un número mayor que 0.","请写大于 0 的数。","0보다 큰 수를 쓰세요."),Problems);
            return false;
        }
        if(Json.Kind==JsonValueKind.String&&Json.Text.StartsWith('{')){return this.IsOneValue(Json,InRow);}
        UiShape.Wrong(Json,T("数ではない","This is not a number","Esto no es un número","不是数值","수가 아닙니다"),T("\"\" で囲まない数か、\"{型.項目}\" を書く。","Write a number without \"\", or \"{型.項目}\".","Escribe un número sin \"\" o \"{型.項目}\".","请写不带 \"\" 的数，或 \"{型.項目}\"。","\"\"로 감싸지 않은 수나 \"{型.項目}\"을 쓰세요."),Problems);
        return false;
    }
    /// <summary>字として見せる値。<c>{勇者.体力}/{勇者.最大体力}</c> のようなつなぎも書ける。</summary>
    private bool IsShownValue(UiJsonNode Json,bool InRow){
        if(Json.Kind!=JsonValueKind.String||!Json.Text.Contains('{')){return this.IsNumberOrValue(Json,InRow,false);}
        return this.ParseValues(Json,InRow) is not null;
    }
    private bool IsOneValue(UiJsonNode Json,bool InRow){
        if(this.ParseValues(Json,InRow) is not {}Parts){return false;}
        if(Parts.Count==1){return true;}
        UiShape.Wrong(Json,T("ここには値を 1 つだけ書ける","Only one value can be written here","Aquí solo se puede escribir un valor","这里只能写 1 个值","여기에는 값을 하나만 쓸 수 있습니다"),T("\"{型.項目}\" と書く。計算や条件は、C# で済ませた値を読む。","Write \"{型.項目}\". Read values already calculated or decided in C#.","Escribe \"{型.項目}\". Lee valores ya calculados o decididos en C#.","请写 \"{型.項目}\"。计算和条件请读取在 C# 中处理好的值。","\"{型.項目}\"이라고 쓰세요. 계산과 조건은 C#에서 끝낸 값을 읽습니다."),Problems);
        return false;
    }
    private IReadOnlyList<UiTemplatePart>?ParseValues(UiJsonNode Json,bool InRow){
        if(UiTemplate.Parse(Json.Text,out var Reason) is not {}Parts){
            UiShape.Wrong(Json,Reason.TrimEnd('。','.'),T("値は \"{型.項目}\" と書き、} で閉じて終える。式は書けない。","Write values as \"{型.項目}\" and close with }. Expressions are not allowed.","Escribe los valores como \"{型.項目}\" y ciérralos con }. No se admiten expresiones.","值写成 \"{型.項目}\" 并用 } 结束。不能写表达式。","값은 \"{型.項目}\"이라고 쓰고 }로 닫으세요. 식은 쓸 수 없습니다."),Problems);
            return null;
        }
        if(Parts.Any(static Part=>Part is {Type:UiTemplatePart.Row,Member:""})){
            UiShape.Wrong(Json,T("{行} は Entity なので、字や数にできない","{行} is an Entity, so it cannot be used as text or a number","{行} es un Entity, así que no puede ser texto ni número","{行} 是 Entity，不能作为文字或数值","{行}은 Entity이므로 글자나 수로 쓸 수 없습니다"),T("\"{行.項目}\" と書く。{行} は action で渡す時にだけ使う。","Write \"{行.項目}\". Use {行} only when passing it in action.","Escribe \"{行.項目}\". {行} solo se usa al pasarlo en action.","请写 \"{行.項目}\"。{行} 只在 action 中传递时使用。","\"{行.項目}\"이라고 쓰세요. {行}은 action으로 넘길 때만 씁니다."),Problems);
            return null;
        }
        if(!InRow&&Parts.Any(static Part=>Part.Type==UiTemplatePart.Row)){
            this.RowOutside(Json);
            return null;
        }
        return Parts;
    }
    private void RowOutside(UiJsonNode Json)=>UiShape.Wrong(Json,T("{行} を使えるのは、繰り返しの中だけ","{行} can be used only inside a repeat","{行} solo se puede usar dentro de una repetición","{行} 只能在重复内使用","{行}은 반복 안에서만 쓸 수 있습니다"),T("この部品か、入れている group に \"repeat\": \"型の名前\" を書く。","Write \"repeat\": \"type name\" on this part or the group containing it.","Escribe \"repeat\": \"nombre del tipo\" en esta pieza o en el group que la contiene.","请在此部件或包含它的 group 上写 \"repeat\": \"类型名称\"。","이 부품이나 담고 있는 group에 \"repeat\": \"타입 이름\"을 쓰세요."),Problems);

    private bool IsAction(UiJsonNode Json,UiKind Kind,bool InRow){
        var Fix=T("C# で宣言したイベントの名前を \"保存する\" と書くか、{ \"event\": \"使う\", \"道具\": \"{行}\" } と書く。","Write the name of an event declared in C# as \"保存する\", or write { \"event\": \"使う\", \"道具\": \"{行}\" }.","Escribe el nombre de un evento declarado en C# como \"保存する\", o { \"event\": \"使う\", \"道具\": \"{行}\" }.","请把 C# 中声明的事件名称写成 \"保存する\"，或写 { \"event\": \"使う\", \"道具\": \"{行}\" }。","C#에서 선언한 이벤트 이름을 \"保存する\"처럼 쓰거나 { \"event\": \"使う\", \"道具\": \"{行}\" }라고 쓰세요.");
        if(Json.Kind==JsonValueKind.String&&UiTemplate.IsIdentifier(Json.Text)){return true;}
        if(Json.Kind!=JsonValueKind.Object){
            UiShape.Wrong(Json,T("知らせの書き方が違う","The notification is written incorrectly","El aviso está mal escrito","通知的写法不对","알림 작성 방식이 다릅니다"),Fix,Problems);
            return false;
        }
        var Right=true;
        if(Json.Find("event") is not {}Event){
            Problems.Error(UiProblemKind.MissingEntry,Json.Location,T("出すイベントが無い。","The event to send is missing.","Falta el evento que se envía.","缺少要发出的事件。","보낼 이벤트가 없습니다."),T("\"event\": \"イベントの名前\" を書く。","Write \"event\": \"event name\".","Escribe \"event\": \"nombre del evento\".","请写 \"event\": \"事件名称\"。","\"event\": \"이벤트 이름\"을 쓰세요."));
            Right=false;
        }else if(Event.Kind!=JsonValueKind.String||!UiTemplate.IsIdentifier(Event.Text)){
            UiShape.Wrong(Event,T("イベントの名前ではない","This is not an event name","Esto no es un nombre de evento","不是事件名称","이벤트 이름이 아닙니다"),Fix,Problems);
            Right=false;
        }
        foreach(var Member in Json.Members.Where(static Member=>Member.Name!="event")){
            if(!UiTemplate.IsIdentifier(Member.Name)){
                Problems.Error(UiProblemKind.WrongValue,Member.Location,T($"\"{Member.Name}\" は、イベントの項目の名前にならない。",$"\"{Member.Name}\" cannot be the name of an event member.",$"\"{Member.Name}\" no puede ser el nombre de un miembro de evento.",$"\"{Member.Name}\" 不能作为事件的项目名称。",$"\"{Member.Name}\"은(는) 이벤트 항목 이름이 될 수 없습니다."),T("C# のイベントに書いた項目の名前を書く。","Write the name of a member written in the C# event.","Escribe el nombre de un miembro del evento de C#.","请写 C# 事件中已写的项目名称。","C# 이벤트에 쓴 항목 이름을 쓰세요."));
                Right=false;
            }else if(Member.Name=="値"&&Kind is UiKind.Toggle or UiKind.Slider){
                Problems.Error(UiProblemKind.WrongValue,Member.Location,T("\"値\" には、エンジンが新しい値を入れる。","The engine puts the new value in \"値\".","El motor pone el valor nuevo en \"値\".","\"値\" 由引擎填入新值。","\"値\"에는 엔진이 새 값을 넣습니다."),T("この項目を消す。","Remove this entry.","Quita esta entrada.","请删除此项。","이 항목을 지우세요."));
                Right=false;
            }else if(!this.IsPassed(Member.Value,InRow)){
                Right=false;
            }
        }
        return Right;
    }
    /// <summary>イベントへ渡す値。<c>{行}</c> は、ここにだけ書ける。</summary>
    private bool IsPassed(UiJsonNode Json,bool InRow){
        if(UiShape.IsNumber(Json)||UiShape.IsFlag(Json)){return true;}
        if(Json.Kind==JsonValueKind.String){
            if(!Json.Text.Contains('{')&&!Json.Text.Contains('}')){return true;}
            if(Json.Text!="{"+UiTemplatePart.Row+"}"){return this.IsOneValue(Json,InRow);}
            if(InRow){return true;}
            this.RowOutside(Json);
            return false;
        }
        UiShape.Wrong(Json,T("イベントへ渡せない","This cannot be passed to an event","Esto no se puede pasar a un evento","不能传给事件","이벤트로 넘길 수 없습니다"),T("数、字、true、false、\"{型.項目}\"、\"{行}\" のどれかを書く。","Write a number, text, true, false, \"{型.項目}\" or \"{行}\".","Escribe un número, texto, true, false, \"{型.項目}\" o \"{行}\".","请写数、文字、true、false、\"{型.項目}\"、\"{行}\" 之一。","수, 글자, true, false, \"{型.項目}\", \"{行}\" 중 하나를 쓰세요."),Problems);
        return false;
    }

    private void CheckPlacement(UiPart Root){
        var Parts=Root.All.ToArray();
        var Outer=Parts.Where(static Part=>Part.IsOuterMenu).ToArray();
        foreach(var Second in Outer.Skip(1)){
            Problems.Error(UiProblemKind.Placement,Second.Location,T($"一番外側の menu が 2 つある（{Outer[0].Location.Line} 行目と、ここ）。",$"There are two outermost menus (line {Outer[0].Location.Line} and here).",$"Hay dos menu externos (línea {Outer[0].Location.Line} y este).",$"最外层的 menu 有 2 个（第 {Outer[0].Location.Line} 行和这里）。",$"가장 바깥 menu가 2개 있습니다({Outer[0].Location.Line}행과 여기)."),T("一番外側の menu は 1 つにし、ほかはその中に入れる。","Keep only one outermost menu and put the others inside it.","Deja un solo menu externo y mete los demás dentro.","最外层只保留 1 个 menu，其他放在它里面。","가장 바깥 menu는 하나만 두고 나머지는 그 안에 넣으세요."));
        }
        foreach(var Second in Parts.Where(static Part=>Part.Values.ContainsKey("reveal")).Skip(1)){
            Problems.Error(UiProblemKind.Placement,Second.Values["reveal"].Location,T("reveal のある text が 2 つある。","There are two text parts with reveal.","Hay dos text con reveal.","带 reveal 的 text 有 2 个。","reveal이 있는 text가 2개 있습니다."),T("1 つの画面に 1 つまでにする。","Use at most one per screen.","Usa como máximo uno por pantalla.","每个界面最多 1 个。","화면 하나에 1개까지만 두세요."));
        }
        var Access=new Dictionary<(UiPart?,char),UiPart>();
        foreach(var Part in Parts){
            var Menu=Part.Ancestors.FirstOrDefault(static Owner=>Owner.Kind==UiKind.Menu);
            if(Outer.Length>0&&Menu is null&&Part.IsPressable){
                Problems.Error(UiProblemKind.Placement,Part.Location,T($"「{Part.Name}」は押せるのに、メニューの外にある。",$"\"{Part.Name}\" is pressable but outside the menu.",$"\"{Part.Name}\" se puede pulsar pero está fuera del menu.",$"「{Part.Name}」可点击，但在菜单之外。",$"\"{Part.Name}\"은(는) 누를 수 있지만 메뉴 밖에 있습니다."),T($"「{Outer[0].Name}」のメニューの中へ移す。押せない物にするなら、action を消した text にする。",$"Move it into the menu \"{Outer[0].Name}\". To make it not pressable, change it to a text without action.",$"Muévelo dentro del menú \"{Outer[0].Name}\". Para que no se pueda pulsar, conviértelo en un text sin action.",$"请移到「{Outer[0].Name}」菜单中。若不需要点击，请改为去掉 action 的 text。",$"\"{Outer[0].Name}\" 메뉴 안으로 옮기세요. 누를 수 없게 하려면 action을 지운 text로 바꾸세요."));
            }
            var Repeated=Part.Ancestors.FirstOrDefault(static Owner=>Owner.Values.ContainsKey("repeat"));
            if(Repeated is not null){
                this.CheckRepeated(Part);
            }
            if(!Part.Values.TryGetValue("access",out var Key)){continue;}
            if(Repeated is not null||Part.Values.ContainsKey("repeat")){
                Problems.Error(UiProblemKind.DuplicateAccess,Key.Location,T("繰り返しの行は、全部が同じ access になる。","All rows of a repeat would have the same access.","Todas las filas repetidas tendrían el mismo access.","重复的行会全部使用同一个 access。","반복 행은 모두 같은 access가 됩니다."),T("repeat の中の access を消す。","Remove access inside repeat.","Quita access dentro de repeat.","请删除 repeat 中的 access。","repeat 안의 access를 지우세요."));
            }else if(!Access.TryAdd((Menu,char.ToUpperInvariant(Key.Text[0])),Part)){
                var First=Access[(Menu,char.ToUpperInvariant(Key.Text[0]))];
                Problems.Error(UiProblemKind.DuplicateAccess,Key.Location,T($"access の \"{Key.Text}\" が、同じメニューの「{First.Name}」（{First.Location.Line} 行目）と重なる。",$"The access \"{Key.Text}\" duplicates that of \"{First.Name}\" (line {First.Location.Line}) in the same menu.",$"El access \"{Key.Text}\" repite el de \"{First.Name}\" (línea {First.Location.Line}) en el mismo menú.",$"access 的 \"{Key.Text}\" 与同一菜单中的「{First.Name}」（第 {First.Location.Line} 行）重复。",$"access \"{Key.Text}\"이(가) 같은 메뉴의 \"{First.Name}\"({First.Location.Line}행)과 겹칩니다."),T("別の字にする。大文字と小文字は区別しない。","Use a different character. Case is ignored.","Usa otro carácter. No se distingue mayúsculas de minúsculas.","请改用其他字符。不区分大小写。","다른 문자를 쓰세요. 대소문자는 구별하지 않습니다."));
            }
        }
    }
    private void CheckRepeated(UiPart Part){
        if(Part.Kind==UiKind.Menu){
            Problems.Error(UiProblemKind.Placement,Part.Location,T("repeat の中に menu は置けない。","A menu cannot be placed inside repeat.","No se puede poner un menu dentro de repeat.","repeat 中不能放 menu。","repeat 안에는 menu를 둘 수 없습니다."),T("menu を repeat の外へ出す。","Move the menu outside repeat.","Saca el menu de repeat.","请把 menu 移到 repeat 外。","menu를 repeat 밖으로 빼세요."));
        }
        if(Part.Values.TryGetValue("repeat",out var Again)){
            Problems.Error(UiProblemKind.Placement,Again.Location,T("repeat の中に、別の repeat は置けない。","Another repeat cannot be placed inside repeat.","No se puede poner otro repeat dentro de repeat.","repeat 中不能再放 repeat。","repeat 안에 다른 repeat를 둘 수 없습니다."),T("内側の repeat を消す。","Remove the inner repeat.","Quita el repeat interior.","请删除内层的 repeat。","안쪽 repeat를 지우세요."));
        }
        if(Part.Values.TryGetValue("reveal",out var Reveal)){
            Problems.Error(UiProblemKind.Placement,Reveal.Location,T("repeat の中では、reveal のある text が行の数だけ出る。","Inside repeat, a text with reveal appears once per row.","Dentro de repeat, un text con reveal aparece una vez por fila.","在 repeat 中，带 reveal 的 text 会按行数出现。","repeat 안에서는 reveal이 있는 text가 행 수만큼 나옵니다."),T("reveal を消すか、text を repeat の外へ出す。","Remove reveal, or move the text outside repeat.","Quita reveal o saca el text de repeat.","请删除 reveal，或把 text 移到 repeat 外。","reveal을 지우거나 text를 repeat 밖으로 빼세요."));
        }
    }
}
