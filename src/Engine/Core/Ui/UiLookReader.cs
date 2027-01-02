using System.Text.Json;
using AIGameEngine.Core;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Ui;
/// <summary>飾りの場所。<paramref name="Children"/> は、中に飾りを入れていれば、その項目の場所。</summary>
internal readonly record struct UiDecorPlace(SourceLocation Location,SourceLocation?Children);
/// <summary>鍵 1 つの中身を、値までの道と値の組に平らにした物。</summary>
internal sealed class UiLookValues{
    internal readonly Dictionary<string,UiLookValue>Values=new(StringComparer.Ordinal);
    /// <summary>飾りまでの道と、その場所。</summary>
    internal readonly Dictionary<string,UiDecorPlace>Decors=new(StringComparer.Ordinal);
    /// <summary>同じ道の値は <paramref name="Stronger"/> で置き換える。</summary>
    internal void Merge(UiLookValues Stronger){
        foreach(var (Path,Value) in Stronger.Values){this.Values[Path]=Value;}
        foreach(var (Path,Place) in Stronger.Decors){
            var Children=Place.Children;
            if(Children is null&&this.Decors.TryGetValue(Path,out var Before)){Children=Before.Children;}
            this.Decors[Path]=new(Place.Location,Children);
        }
    }
    /// <summary>飾りの名前。道の最後の部分。</summary>
    internal static string NameOf(string Path)=>Path[(Path.LastIndexOf('.')+1)..];
    /// <summary>この飾りを直接入れている飾りの道。一番外側なら空。</summary>
    internal static string OwnerOf(string Path){
        const string Between=".children.";
        var At=Path.LastIndexOf(Between,StringComparison.Ordinal);
        if(At<0){return "";}
        return Path[..At];
    }
}
/// <summary>見た目ファイルの値を、<see cref="UiLookTable"/> に従って調べる。<c>$名前</c> は、ここで値に直す。</summary>
/// <param name="Names"><c>values</c> の名前と値。書き間違いのある値は <see langword="null"/>。</param>
internal sealed class UiLookReader(IReadOnlyDictionary<string,UiJsonNode?>Names,UiProblems Problems){
    private const string EveryOpen="open";
    /// <summary>使っている素材の道。名前を付けてあれば、その名前を決めた所の物。</summary>
    internal readonly HashSet<UiJsonNode>Files=[];

    /// <summary>項目の集まりを読む。</summary>
    /// <param name="Where">間違いの文に出す、書いてある所の名前。</param>
    /// <param name="Selector">鍵に状態が付くかで、書ける物が変わる。<c>rules</c> の外では <see langword="null"/>。</param>
    internal void Read(UiJsonNode Json,UiLookEntry[]Members,string Where,string Prefix,UiSelector?Selector,UiLookValues Into){
        if(!UiShape.IsObject(Json,Problems)){return;}
        foreach(var Member in Json.Members){
            if(UiLookTable.Find(Members,Member.Name) is not {}Entry){
                this.Unknown(Member,Members,Where);
                continue;
            }
            if(Selector is {}Key&&!this.IsRightState(Member,Entry,Key)){continue;}
            var Path=Prefix+Member.Name;
            switch(Entry.Shape){
                case UiLookShape.Inside:break;
                case UiLookShape.Group:this.Read(Member.Value,Entry.Members!,T($"{Where} の {Member.Name}",$"{Member.Name} of {Where}",$"{Member.Name} de {Where}",$"{Where}的 {Member.Name}",$"{Where}의 {Member.Name}"),Path+".",Selector,Into);break;
                case UiLookShape.Decors:
                    if(Member.Name=="children"){this.ReadDecors(Member.Value,UiLookTable.Child,"children",Path+".",Into);}
                    else{this.ReadDecors(Member.Value,UiLookTable.Decor,"decor",Path+".",Into);}
                    break;
                default:{
                    var Value=this.Value(Member.Value,Entry);
                    Into.Values[Path]=new(Value??Member.Value,Member.Location,Value is not null);
                    break;
                }
            }
        }
    }

    internal void ReadDecors(UiJsonNode Json,UiLookEntry[]Members,string Where,string Prefix,UiLookValues Into){
        if(!UiShape.IsObject(Json,Problems)){return;}
        foreach(var Member in Json.Members){
            var Name=Member.Name;
            if(!UiNames.IsUsableName(Name)||Name.Contains('.')){
                Problems.Error(UiProblemKind.WrongValue,Member.Location,T($"飾りの名前「{Name}」に使えない字がある。",$"The decoration name \"{Name}\" contains a character that cannot be used.",$"El nombre de adorno \"{Name}\" contiene un carácter no permitido.",$"装饰名「{Name}」包含不能使用的字符。",$"장식 이름 \"{Name}\"에 사용할 수 없는 문자가 있습니다."),T("1 字以上の字を書く。.、/、:、#、@ と、前後の空白は使えない。時間割が \"decor.名前\" で指すため。","Write one or more characters. You cannot use . / : # @ or leading or trailing spaces, because timelines refer to it as \"decor.name\".","Escribe al menos un carácter. No se admiten . / : # @ ni espacios al principio o al final, porque las líneas de tiempo lo citan como \"decor.nombre\".","请写 1 个以上的字符。不能使用 . / : # @ 和首尾空格，因为时间线用 \"decor.名称\" 指定它。","1자 이상 쓰세요. . / : # @ 와 앞뒤 공백은 쓸 수 없습니다. 타임라인이 \"decor.이름\"으로 가리키기 때문입니다."));
                Name=Name.Replace('.','_');
            }
            SourceLocation?Children=null;
            foreach(var Inner in Member.Value.Members){
                if(Inner.Name=="children"){Children=Inner.Location;}
            }
            Into.Decors[Prefix+Name]=new(Member.Location,Children);
            if(Member.Value.Find("points") is not null&&Member.Value.Find("source") is {}Source){
                Problems.Error(UiProblemKind.WrongValue,Source.Location,T($"飾り「{Name}」に、points と source の両方がある。",$"Decoration \"{Name}\" has both points and source.",$"El adorno \"{Name}\" tiene points y source a la vez.",$"装饰「{Name}」同时有 points 和 source。",$"장식 \"{Name}\"에 points와 source가 모두 있습니다."),T("どちらか 1 つにする。重ねたい時は、飾りを 2 つに分けて order を付ける。","Keep only one. To overlap them, split them into two decorations and set order.","Deja solo uno. Para superponerlos, divídelos en dos adornos y pon order.","只保留一个。要叠放时，分成两个装饰并设置 order。","하나만 남기세요. 겹치려면 장식 2개로 나누고 order를 지정하세요."));
            }
            this.Read(Member.Value,Members,Where,Prefix+Name+".",null,Into);
        }
    }

    private bool IsRightState(UiJsonMember Member,UiLookEntry Entry,UiSelector Key){
        if(Key.State!=UiStates.None&&(Entry.Is(UiLookRules.NoState)||Entry.Shape==UiLookShape.Inside)){
            var Move=T($"状態の無い鍵 \"{Key with { State=UiStates.None }}\" に書く。",$"Write it in the key without a state \"{Key with { State=UiStates.None }}\".",$"Escríbelo en la clave sin estado \"{Key with { State=UiStates.None }}\".",$"请写在不带状态的键 \"{Key with { State=UiStates.None }}\" 中。",$"상태가 없는 키 \"{Key with { State=UiStates.None }}\"에 쓰세요.");
            if(Member.Name is not ("low" or "inside")){Move+=T("動きの途中で、並びと押せる場所を変えないため。"," This keeps the layout and hit areas from changing during motion."," Así la disposición y las zonas pulsables no cambian durante el movimiento.","这样在动画过程中排列和可点击区域不会变化。"," 움직이는 중에 배치와 누를 수 있는 곳이 바뀌지 않게 하기 위해서입니다.");}
            Problems.Error(UiProblemKind.WrongState,Member.Location,T($"\"{Member.Name}\" は、状態の付いた鍵には書けない。",$"\"{Member.Name}\" cannot be written in a key with a state.",$"\"{Member.Name}\" no se puede escribir en una clave con estado.",$"\"{Member.Name}\" 不能写在带状态的键中。",$"\"{Member.Name}\"은(는) 상태가 붙은 키에 쓸 수 없습니다."),Move);
            return false;
        }
        if(Key.State==UiStates.None&&Entry.Is(UiLookRules.StateOnly)){
            var Fix=T($"\"{UiNames.Of(Key.Kind)}:closed\" のような、状態の付いた鍵に書く。",$"Write it in a key with a state, such as \"{UiNames.Of(Key.Kind)}:closed\".",$"Escríbelo en una clave con estado, como \"{UiNames.Of(Key.Kind)}:closed\".",$"请写在带状态的键中，例如 \"{UiNames.Of(Key.Kind)}:closed\"。",$"\"{UiNames.Of(Key.Kind)}:closed\"처럼 상태가 붙은 키에 쓰세요.");
            if(Entry.Shape==UiLookShape.Pair){Fix+=T("いつもずらしておくなら \"x\" と \"y\" を使う。"," To always offset it, use \"x\" and \"y\"."," Para desplazarlo siempre, usa \"x\" e \"y\".","如果要一直偏移，请使用 \"x\" 和 \"y\"。"," 항상 어긋나게 두려면 \"x\"와 \"y\"를 쓰세요.");}
            Problems.Error(UiProblemKind.WrongState,Member.Location,T($"\"{Member.Name}\" は、状態の無い鍵には書けない。",$"\"{Member.Name}\" cannot be written in a key without a state.",$"\"{Member.Name}\" no se puede escribir en una clave sin estado.",$"\"{Member.Name}\" 不能写在不带状态的键中。",$"\"{Member.Name}\"은(는) 상태가 없는 키에 쓸 수 없습니다."),Fix);
            return false;
        }
        return true;
    }

    private void Unknown(UiJsonMember Member,UiLookEntry[]Members,string Where){
        var Known=UiLookTable.Places.Where(Place=>UiLookTable.Find(Place.Members,Member.Name) is not null).Select(static Place=>Place.Where).ToArray();
        // 部品に書いた物が、中の部品にだけ書ける物なら、その場所を教える。
        var Inner=Array.Find(Members,Entry=>Entry.Members is {}Own&&UiLookTable.Find(Own,Member.Name) is not null);
        var Fix="";
        if(Member.Name=="show"){Fix=T("この項目を消す。押せる種類と、それを入れる物は隠せない。使えなくするのは、画面ファイルの enabled と visible。","Remove this entry. Pressable kinds and their containers cannot be hidden. To disable them, use enabled and visible in the screen file.","Quita esta entrada. Los tipos pulsables y sus contenedores no se pueden ocultar. Para desactivarlos, usa enabled y visible en el archivo de pantalla.","请删除此项。可点击的种类及其容器不能隐藏。要禁用时，请使用界面文件中的 enabled 和 visible。","이 항목을 지우세요. 누를 수 있는 종류와 그것을 담는 것은 숨길 수 없습니다. 쓰지 못하게 하려면 화면 파일의 enabled와 visible을 쓰세요.");}
        else if(Inner is not null){Fix=T($"\"{Inner.Name}\" の中に書く。",$"Write it inside \"{Inner.Name}\".",$"Escríbelo dentro de \"{Inner.Name}\".",$"请写在 \"{Inner.Name}\" 中。",$"\"{Inner.Name}\" 안에 쓰세요.");}
        else if(ReferenceEquals(Members,UiLookTable.Child)&&Known.Length>0){Fix=T("一番外側の飾りに書く。中の飾りは、入れた飾りの場所と層に従う。","Write it in the outermost decoration. Inner decorations follow the position and layer of their parent.","Escríbelo en el adorno más externo. Los adornos interiores siguen la posición y la capa del que los contiene.","请写在最外层的装饰上。内层装饰沿用所在装饰的位置和层。","가장 바깥 장식에 쓰세요. 안쪽 장식은 담고 있는 장식의 위치와 층을 따릅니다.");}
        else if(Known.Length>0){Fix=T($"書けるのは {string.Join(T("、",", ",", ","、",", "),Known)}。",$"It can be written in: {string.Join(T("、",", ",", ","、",", "),Known)}.",$"Se puede escribir en: {string.Join(T("、",", ",", ","、",", "),Known)}.",$"可以写在：{string.Join(T("、",", ",", ","、",", "),Known)}。",$"쓸 수 있는 곳: {string.Join(T("、",", ",", ","、",", "),Known)}.");}
        if(Fix.Length>0){Problems.Error(UiProblemKind.Misplaced,Member.Location,T($"\"{Member.Name}\" は {Where} には書けない。",$"\"{Member.Name}\" cannot be written in {Where}.",$"\"{Member.Name}\" no se puede escribir en {Where}.",$"\"{Member.Name}\" 不能写在 {Where} 中。",$"\"{Member.Name}\"은(는) {Where}에 쓸 수 없습니다."),Fix);}
        else{this.UnknownWord(Member.Location,Member.Name,T($"{Where} の知らない項目",$"Unknown entry of {Where}",$"Entrada desconocida de {Where}",$"{Where}的未知项",$"{Where}의 알 수 없는 항목"),Members.Select(static Entry=>Entry.Name));}
    }
    internal void UnknownWord(SourceLocation Location,string Word,string What,IEnumerable<string>Known)=>Problems.Error(UiProblemKind.UnknownWord,Location,T($"{What} \"{Word}\"。",$"{What}: \"{Word}\".",$"{What}: \"{Word}\".",$"{What} \"{Word}\"。",$"{What} \"{Word}\"."),UiWords.Fix(Word,Known));

    /// <summary>値を調べ、<c>$名前</c> を直した物を返す。書き間違いなら <see langword="null"/>。</summary>
    internal UiJsonNode?Value(UiJsonNode Json,UiLookEntry Entry){
        switch(Entry.Shape){
            case UiLookShape.Points:return this.Points(Json,Entry);
            case UiLookShape.Parts:return this.Parts(Json,Entry);
            case UiLookShape.Pair:return this.Items(Json,Entry with{Shape=UiLookShape.Number});
            case UiLookShape.Padding when Json.Kind==JsonValueKind.Array:return this.Items(Json,Entry with{Shape=UiLookShape.Number},true);
            case UiLookShape.Number when Json.Kind==JsonValueKind.Array&&Entry.Is(UiLookRules.PerRow):{
                if(Json.Items.Count>0){return this.All(Json,Item=>this.One(Item,Entry));}
                UiShape.Wrong(Json,T("行ごとの並びが空","The per-row list is empty","La lista por filas está vacía","按行列表为空","행별 목록이 비어 있습니다"),T("[0, 38, -14] のように、数を 1 つ以上書く。","Write one or more numbers, such as [0, 38, -14].","Escribe uno o más números, como [0, 38, -14].","请写 1 个以上的数，例如 [0, 38, -14]。","[0, 38, -14]처럼 수를 1개 이상 쓰세요."),Problems);
                return null;
            }
            default:return this.One(Json,Entry);
        }
    }
    /// <summary><c>[横, 縦]</c>。余白は <c>[左, 上, 右, 下]</c> も書ける。</summary>
    private UiJsonNode?Items(UiJsonNode Json,UiLookEntry Entry,bool HasFour=false){
        if(Json.Kind==JsonValueKind.Array&&(Json.Items.Count==2||(HasFour&&Json.Items.Count==4))){return this.All(Json,Item=>this.One(Item,Entry));}
        var Fix=T("[横, 縦] の 2 つの数を書く。","Write two numbers: [horizontal, vertical].","Escribe dos números: [horizontal, vertical].","请写 [横, 纵] 这 2 个数。","[가로, 세로] 2개의 수를 쓰세요.");
        if(HasFour){Fix=T("[横, 縦] か [左, 上, 右, 下] の数を書く。","Write the numbers as [horizontal, vertical] or [left, top, right, bottom].","Escribe los números como [horizontal, vertical] o [izquierda, arriba, derecha, abajo].","请写 [横, 纵] 或 [左, 上, 右, 下] 的数。","[가로, 세로] 또는 [왼쪽, 위, 오른쪽, 아래]의 수를 쓰세요.");}
        UiShape.Wrong(Json,T($"\"{Entry.Name}\" の値の形が違う",$"The value of \"{Entry.Name}\" has the wrong shape",$"El valor de \"{Entry.Name}\" tiene una forma incorrecta",$"\"{Entry.Name}\" 的值形式不对",$"\"{Entry.Name}\" 값의 형태가 다릅니다"),Fix,Problems);
        return null;
    }
    private UiJsonNode?All(UiJsonNode Json,Func<UiJsonNode,UiJsonNode?>Check){
        var Items=Json.Items.Select(Check).ToArray();
        if(Array.TrueForAll(Items,static Item=>Item is not null)){return new(Json.Kind,Json.Location,Items:Items!);}
        return null;
    }
    private UiJsonNode?One(UiJsonNode Json,UiLookEntry Entry){
        if(Json.Kind==JsonValueKind.Object&&!Entry.Is(UiLookRules.Fixed)&&Entry.Shape is not (UiLookShape.Flag or UiLookShape.Integer)){return this.Changing(Json,Entry);}
        return this.Fixed(Json,Entry);
    }

    private static string RangeOf(UiLookEntry Entry){
        var What=T("数","number","un número","数","수");
        if(Entry.Shape==UiLookShape.Integer){What=T("整数","integer","un entero","整数","정수");}
        if(float.IsFinite(Entry.Most)){return T($"{Entry.Least} から {Entry.Most} の{What}",$"{What} from {Entry.Least} to {Entry.Most}",$"{What} de {Entry.Least} a {Entry.Most}",$"{Entry.Least} 到 {Entry.Most} 的{What}",$"{Entry.Least}에서 {Entry.Most}까지의 {What}");}
        if(Entry.Is(UiLookRules.AboveLeast)){return T($"{Entry.Least} より大きい{What}",$"{What} greater than {Entry.Least}",$"{What} mayor que {Entry.Least}",$"大于 {Entry.Least} 的{What}",$"{Entry.Least}보다 큰 {What}");}
        if(float.IsFinite(Entry.Least)){return T($"{Entry.Least} 以上の{What}",$"{What} of at least {Entry.Least}",$"{What} mayor o igual que {Entry.Least}",$"{Entry.Least} 以上的{What}",$"{Entry.Least} 이상의 {What}");}
        return What;
    }
    private static bool IsInRange(float Number,UiLookEntry Entry)=>float.IsFinite(Number)&&Number>=Entry.Least&&Number<=Entry.Most&&(!Entry.Is(UiLookRules.AboveLeast)||Number>Entry.Least);

    /// <summary>乱数でない、1 つの値。</summary>
    private UiJsonNode?Fixed(UiJsonNode Json,UiLookEntry Entry){
        var Written=Json;
        if(Json.Kind==JsonValueKind.String&&Json.Text.StartsWith('$')){
            if(!Names.TryGetValue(Json.Text[1..],out var Named)){
                Problems.Error(UiProblemKind.UnknownName,Json.Location,T($"values に「{Json.Text[1..]}」が無い。",$"There is no \"{Json.Text[1..]}\" in values.",$"No existe \"{Json.Text[1..]}\" en values.",$"values 中没有「{Json.Text[1..]}」。",$"values에 \"{Json.Text[1..]}\"이(가) 없습니다."),UiWords.Fix(Json.Text,Names.Keys.Select(static Name=>"$"+Name)));
                return null;
            }
            if(Named is null){return null;}
            Written=Named;
            Json=new(Named.Kind,Json.Location,Named.Text);
        }
        var What=T($"\"{Entry.Name}\" の値が違う",$"The value of \"{Entry.Name}\" is wrong",$"El valor de \"{Entry.Name}\" es incorrecto",$"\"{Entry.Name}\" 的值不对",$"\"{Entry.Name}\" 값이 잘못되었습니다");
        switch(Entry.Shape){
            case UiLookShape.Color:
                if(IsColor(Json)){return Json;}
                UiShape.Wrong(Json,What,ColorFix,Problems);
                return null;
            case UiLookShape.Font:
                if(!UiShape.IsPath(Json,[Fonts],true,Problems)){return null;}
                this.Files.Add(Written);
                return Json;
            case UiLookShape.Image:
                if(!UiShape.IsPath(Json,UiShape.Images,false,Problems)){return null;}
                this.Files.Add(Written);
                return Json;
            case UiLookShape.Flag:
                if(UiShape.IsFlag(Json)){return Json;}
                UiShape.Wrong(Json,What,T("true か false を書く。","Write true or false.","Escribe true o false.","请写 true 或 false。","true 또는 false를 쓰세요."),Problems);
                return null;
            case UiLookShape.Word:
                if(Json.Kind==JsonValueKind.String){
                    if(Entry.Words!.Contains(Json.Text)){return Json;}
                    this.UnknownWord(Json.Location,Json.Text,T($"{Entry.Name} の知らない値",$"Unknown value of {Entry.Name}",$"Valor desconocido de {Entry.Name}",$"{Entry.Name} 的未知值",$"{Entry.Name}의 알 수 없는 값"),Entry.Words!);
                }else{
                    UiShape.Wrong(Json,What,T($"使えるのは {string.Join(T("、",", ",", ","、",", "),Entry.Words!)}。",$"Allowed: {string.Join(T("、",", ",", ","、",", "),Entry.Words!)}.",$"Se permite: {string.Join(T("、",", ",", ","、",", "),Entry.Words!)}.",$"可以使用：{string.Join(T("、",", ",", ","、",", "),Entry.Words!)}。",$"쓸 수 있는 값: {string.Join(T("、",", ",", ","、",", "),Entry.Words!)}."),Problems);
                }
                return null;
            case UiLookShape.Length when Json is {Kind:JsonValueKind.String,Text:"full"}:return Json;
        }
        if(IsInRange(Json.Number,Entry)&&(Entry.Shape!=UiLookShape.Integer||int.TryParse(Json.Text,out _))){return Json;}
        var Fix=RangeOf(Entry);
        if(Entry.Shape==UiLookShape.Length){Fix+=T("か、\"full\" "," or \"full\""," o \"full\"","，或 \"full\""," 또는 \"full\"");}
        if(Entry.Shape==UiLookShape.Padding){Fix+=T("か、[横, 縦] か、[左, 上, 右, 下] "," or [horizontal, vertical] or [left, top, right, bottom]"," o [horizontal, vertical] o [izquierda, arriba, derecha, abajo]","，或 [横, 纵]、[左, 上, 右, 下]"," 또는 [가로, 세로], [왼쪽, 위, 오른쪽, 아래]");}
        UiShape.Wrong(Json,What,T(Fix+"を書く。",$"Write {Fix}.",$"Escribe {Fix}.",$"请写 {Fix}。",$"{Fix}을(를) 쓰세요."),Problems);
        return null;
    }
    internal const string Fonts=".cgefont";
    internal static string ColorFix=>T("\"#RRGGBB\" か \"#RRGGBBAA\" と書く。例：\"#E60012\"。","Write \"#RRGGBB\" or \"#RRGGBBAA\". Example: \"#E60012\".","Escribe \"#RRGGBB\" o \"#RRGGBBAA\". Ejemplo: \"#E60012\".","请写 \"#RRGGBB\" 或 \"#RRGGBBAA\"。例：\"#E60012\"。","\"#RRGGBB\" 또는 \"#RRGGBBAA\"로 쓰세요. 예: \"#E60012\".");
    internal static bool IsColor(UiJsonNode Json)=>Json.Kind==JsonValueKind.String&&Json.Text.Length is 7 or 9&&Json.Text[0]=='#'&&Json.Text.Skip(1).All(char.IsAsciiHexDigit);

    /// <summary><c>random</c>、<c>pick</c>、<c>cycle</c>。</summary>
    private UiJsonNode?Changing(UiJsonNode Json,UiLookEntry Entry){
        var Example=T("{ \"random\": [-9, 9] }、{ \"pick\": [ … ] }、{ \"cycle\": [ … ], \"every\": 0.5 } のどれか 1 つの形で書く。","Use exactly one of these forms: { \"random\": [-9, 9] }, { \"pick\": [ … ] } or { \"cycle\": [ … ], \"every\": 0.5 }.","Usa una sola de estas formas: { \"random\": [-9, 9] }, { \"pick\": [ … ] } o { \"cycle\": [ … ], \"every\": 0.5 }.","请用以下形式之一：{ \"random\": [-9, 9] }、{ \"pick\": [ … ] }、{ \"cycle\": [ … ], \"every\": 0.5 }。","{ \"random\": [-9, 9] }, { \"pick\": [ … ] }, { \"cycle\": [ … ], \"every\": 0.5 } 중 하나의 형식으로 쓰세요.");
        var Right=true;
        foreach(var Member in Json.Members.Where(static Member=>Member.Name is not ("random" or "pick" or "cycle" or "every"))){
            this.UnknownWord(Member.Location,Member.Name,T("乱数の知らない項目","Unknown random entry","Entrada aleatoria desconocida","未知的随机项","알 수 없는 난수 항목"),["random","pick","cycle","every"]);
            Right=false;
        }
        var Ways=Json.Members.Where(static Member=>Member.Name is "random" or "pick" or "cycle").ToArray();
        if(Ways.Length!=1){
            if(Right){UiShape.Wrong(Json,T($"\"{Entry.Name}\" の値の形が違う",$"The value of \"{Entry.Name}\" has the wrong shape",$"El valor de \"{Entry.Name}\" tiene una forma incorrecta",$"\"{Entry.Name}\" 的值形式不对",$"\"{Entry.Name}\" 값의 형태가 다릅니다"),Example,Problems);}
            return null;
        }
        var Way=Ways[0];
        var Values=this.Candidates(Way,Entry);
        var Every=Json.Find("every");
        if(Entry.Is(UiLookRules.NoEvery)&&(Every is not null||Way.Name=="cycle")){
            var Fix=T("every を消す。","Remove every.","Quita every.","请删除 every。","every를 지우세요.");
            if(Way.Name=="cycle"){Fix+=T("cycle は pick に替える。"," Replace cycle with pick."," Cambia cycle por pick.","请把 cycle 换成 pick。"," cycle은 pick으로 바꾸세요.");}
            Problems.Error(UiProblemKind.WrongEvery,(Every??Way.Value).Location,T($"\"{Entry.Name}\" を時間で変えると、並びか押せる場所が動く。",$"Changing \"{Entry.Name}\" over time moves the layout or hit areas.",$"Cambiar \"{Entry.Name}\" con el tiempo mueve la disposición o las zonas pulsables.",$"随时间改变 \"{Entry.Name}\" 会使排列或可点击区域移动。",$"\"{Entry.Name}\"을(를) 시간에 따라 바꾸면 배치나 누를 수 있는 곳이 움직입니다."),Fix+T("揺らすなら、decor、letters、時間割を使う。"," To shake it, use decor, letters or a timeline."," Para sacudirlo, usa decor, letters o una línea de tiempo.","如需抖动，请使用 decor、letters 或时间线。"," 흔들려면 decor, letters, 타임라인을 쓰세요."));
            return null;
        }
        if(Every is null&&Way.Name=="cycle"){
            Problems.Error(UiProblemKind.MissingEntry,Way.Location,T("cycle は、いつ次へ進むかが要る。","cycle needs to know when to move to the next item.","cycle necesita saber cuándo pasar al siguiente.","cycle 需要指定何时切换到下一个。","cycle에는 언제 다음으로 넘어갈지가 필요합니다."),T("\"every\": 秒数 も書く。","Also write \"every\": seconds.","Escribe también \"every\": segundos.","请同时写 \"every\": 秒数。","\"every\": 초 수도 쓰세요."));
            return null;
        }
        if(Every is not null&&!(Every.Kind==JsonValueKind.String&&Every.Text==EveryOpen)&&!(UiShape.IsNumber(Every)&&Every.Number>0f)){
            UiShape.Wrong(Every,T("いつ引き直すかの書き方が違う","The way to write when to reroll is wrong","La forma de indicar cuándo volver a sortear es incorrecta","重新抽取时机的写法不对","다시 뽑는 시점의 작성 방식이 다릅니다"),T($"0 より大きい秒数か、\"{EveryOpen}\" を書く。引き直さないなら every を消す。",$"Write a number of seconds greater than 0, or \"{EveryOpen}\". If you do not reroll, remove every.",$"Escribe un número de segundos mayor que 0 o \"{EveryOpen}\". Si no vuelves a sortear, quita every.",$"请写大于 0 的秒数，或 \"{EveryOpen}\"。不重新抽取时请删除 every。",$"0보다 큰 초 수 또는 \"{EveryOpen}\"을(를) 쓰세요. 다시 뽑지 않으면 every를 지우세요."),Problems);
            return null;
        }
        if(!Right||Values is null){return null;}
        return new(JsonValueKind.Object,Json.Location,Members:[.. Json.Members.Select(Member=>{
            if(Member==Way){return Member with{Value=Values};}
            return Member;
        })]);
    }
    private UiJsonNode?Candidates(UiJsonMember Way,UiLookEntry Entry){
        var Json=Way.Value;
        if(Way.Name=="random"){
            if(Entry.Shape is not (UiLookShape.Number or UiLookShape.Length or UiLookShape.Padding)){
                UiShape.Wrong(Json,T($"\"{Entry.Name}\" は数ではないので、範囲から選べない",$"\"{Entry.Name}\" is not a number, so it cannot be picked from a range",$"\"{Entry.Name}\" no es un número, así que no se puede elegir de un rango",$"\"{Entry.Name}\" 不是数值，不能从范围中选取",$"\"{Entry.Name}\"은(는) 수가 아니므로 범위에서 고를 수 없습니다"),T("\"pick\": [ … ] で候補から選ぶ。","Choose from candidates with \"pick\": [ … ].","Elige entre opciones con \"pick\": [ … ].","请用 \"pick\": [ … ] 从候选中选取。","\"pick\": [ … ]로 후보에서 고르세요."),Problems);
                return null;
            }
            if(Json.Kind==JsonValueKind.Array&&Json.Items.Count==2&&this.All(Json,Item=>this.Fixed(Item,Entry with{Shape=UiLookShape.Number})) is {}Range){
                if(Range.Items[0].Number<=Range.Items[1].Number){return Range;}
            }else if(Json.Kind==JsonValueKind.Array&&Json.Items.Count==2){
                return null;
            }
            UiShape.Wrong(Json,T("乱数の範囲の書き方が違う","The random range is written incorrectly","El rango aleatorio está mal escrito","随机范围的写法不对","난수 범위의 작성 방식이 다릅니다"),T("[小さい方, 大きい方] の順に、2 つの数を書く。","Write two numbers in the order [smaller, larger].","Escribe dos números en el orden [menor, mayor].","请按 [较小值, 较大值] 的顺序写 2 个数。","[작은 쪽, 큰 쪽] 순서로 2개의 수를 쓰세요."),Problems);
            return null;
        }
        if(Json.Kind==JsonValueKind.Array&&Json.Items.Count>0){return this.All(Json,Item=>this.Fixed(Item,Entry));}
        UiShape.Wrong(Json,T("候補の書き方が違う","The candidates are written incorrectly","Las opciones están mal escritas","候选的写法不对","후보 작성 방식이 다릅니다"),T("[ ] の中に、候補を 1 つ以上書く。","Write one or more candidates inside [ ].","Escribe una o más opciones dentro de [ ].","请在 [ ] 中写 1 个以上的候选。","[ ] 안에 후보를 1개 이상 쓰세요."),Problems);
        return null;
    }

    private UiJsonNode?Points(UiJsonNode Json,UiLookEntry Entry){
        if(Json.Kind!=JsonValueKind.Array||Json.Items.Count<3){
            UiShape.Wrong(Json,T($"\"{Entry.Name}\" は多角形",$"\"{Entry.Name}\" is a polygon",$"\"{Entry.Name}\" es un polígono",$"\"{Entry.Name}\" 是多边形",$"\"{Entry.Name}\"은(는) 다각형입니다"),T("[[0, 0], [1, 0], [0, 1]] のように、[横, 縦] の点を 3 つ以上書く。","Write three or more [horizontal, vertical] points, such as [[0, 0], [1, 0], [0, 1]].","Escribe tres o más puntos [horizontal, vertical], como [[0, 0], [1, 0], [0, 1]].","请像 [[0, 0], [1, 0], [0, 1]] 这样写 3 个以上 [横, 纵] 点。","[[0, 0], [1, 0], [0, 1]]처럼 [가로, 세로] 점을 3개 이상 쓰세요."),Problems);
            return null;
        }
        // 点の多い形では行が離れるので、壊れている点か数そのものの場所を指す。
        var Broken=new List<UiJsonNode>();
        foreach(var Point in Json.Items){
            if(Point.Kind!=JsonValueKind.Array||Point.Items.Count!=2){Broken.Add(Point);}
            else{Broken.AddRange(Point.Items.Where(static Number=>!UiShape.IsNumber(Number)));}
        }
        foreach(var Item in Broken){UiShape.Wrong(Item,T($"\"{Entry.Name}\" の点の書き方が違う",$"A point of \"{Entry.Name}\" is written incorrectly",$"Un punto de \"{Entry.Name}\" está mal escrito",$"\"{Entry.Name}\" 的点写法不对",$"\"{Entry.Name}\"의 점 작성 방식이 다릅니다"),T("点は、2 つの数で [横, 縦] と書く。","Write a point as two numbers: [horizontal, vertical].","Escribe cada punto con dos números: [horizontal, vertical].","点用 2 个数写成 [横, 纵]。","점은 2개의 수로 [가로, 세로]라고 씁니다."),Problems);}
        if(Broken.Count>0){return null;}
        if(!Entry.Is(UiLookRules.Convex)||IsConvex(Json.Items)){return Json;}
        UiShape.Wrong(Json,T("切り抜く形にへこみがあるか、線が交わっている","The clip shape is concave or its lines cross","La forma de recorte es cóncava o sus líneas se cruzan","裁剪形状有凹陷或线条相交","잘라내는 모양이 오목하거나 선이 교차합니다"),T("へこみの無い形にする。複雑な形は、切り抜きを 2 つの飾りに分ける。","Use a shape without concavities. For complex shapes, split the clip into two decorations.","Usa una forma sin concavidades. Para formas complejas, divide el recorte en dos adornos.","请改为没有凹陷的形状。复杂形状请把裁剪分成两个装饰。","오목한 곳이 없는 모양으로 하세요. 복잡한 모양은 잘라내기를 장식 2개로 나누세요."),Problems);
        return null;
    }
    /// <summary>角が全部同じ向きに曲がり、1 周だけ回っているか。曲がる向きだけでは、星形の線を通してしまう。</summary>
    private static bool IsConvex(IReadOnlyList<UiJsonNode>Points){
        var Turn=0f;
        var Total=0f;
        for(var Index=0;Index<Points.Count;Index++){
            var (Ax,Ay)=Edge(Index);
            var (Bx,By)=Edge(Index+1);
            var Cross=Ax*By-Ay*Bx;
            if(Cross*Turn<0f){return false;}
            if(Cross!=0f){Turn=Cross;}
            Total+=MathF.Atan2(Cross,Ax*Bx+Ay*By);
        }
        return Turn!=0f&&MathF.Abs(Total)<MathF.Tau*1.5f;
        (float X,float Y)Edge(int Index){
            var From=Points[Index%Points.Count].Items;
            var To=Points[(Index+1)%Points.Count].Items;
            return (To[0].Number-From[0].Number,To[1].Number-From[1].Number);
        }
    }

    private UiJsonNode?Parts(UiJsonNode Json,UiLookEntry Entry){
        var Seen=new HashSet<string>(StringComparer.Ordinal);
        bool Check(UiJsonNode Item,bool Nested){
            if(Item.Kind==JsonValueKind.Array&&!Nested){return Item.Items.Select(Inner=>Check(Inner,true)).ToArray().All(static Right=>Right);}
            if(Item.Kind!=JsonValueKind.String){
                UiShape.Wrong(Item,T("parts の並びの形が違う","The parts list has the wrong shape","La lista parts tiene una forma incorrecta","parts 列表的形式不对","parts 목록의 형태가 다릅니다"),T("並びの中の並びは 2 段までにし、部品の名前を書く。例：[\"icon\", [\"label\", \"help\"], \"value\"]。","Nest lists at most two levels and write part names. Example: [\"icon\", [\"label\", \"help\"], \"value\"].","Anida como máximo dos niveles de listas y escribe nombres de piezas. Ejemplo: [\"icon\", [\"label\", \"help\"], \"value\"].","列表最多嵌套 2 层，并写部件名称。例：[\"icon\", [\"label\", \"help\"], \"value\"]。","목록 안의 목록은 2단까지 하고 부품 이름을 쓰세요. 예: [\"icon\", [\"label\", \"help\"], \"value\"]."),Problems);
                return false;
            }
            if(Item.Text==UiLookTable.Loss&&Entry.Words!.Contains(UiLookTable.Bar)){
                UiShape.Wrong(Item,T("loss は並べる部品ではない","loss is not a part to arrange","loss no es una pieza que se ordene","loss 不是可排列的部件","loss는 배치하는 부품이 아닙니다"),T("parts には書かず、\"loss\": { … } の指定だけを書く。bar と同じ場所に出る。","Do not put it in parts; write only \"loss\": { … }. It appears at the same place as bar.","No lo pongas en parts; escribe solo \"loss\": { … }. Aparece en el mismo lugar que bar.","不要写在 parts 中，只写 \"loss\": { … }。它显示在与 bar 相同的位置。","parts에는 쓰지 말고 \"loss\": { … } 지정만 쓰세요. bar와 같은 곳에 나옵니다."),Problems);
                return false;
            }
            if(!Entry.Words!.Contains(Item.Text)){
                this.UnknownWord(Item.Location,Item.Text,T("知らない中の部品","Unknown inner part","Pieza interior desconocida","未知的内部部件","알 수 없는 안쪽 부품"),Entry.Words!);
                return false;
            }
            if(Seen.Add(Item.Text)){return true;}
            UiShape.Wrong(Item,T("同じ中の部品が 2 回ある","The same inner part appears twice","La misma pieza interior aparece dos veces","同一内部部件出现了 2 次","같은 안쪽 부품이 2번 있습니다"),T("1 回だけ書く。","Write it only once.","Escríbela una sola vez.","只写 1 次。","한 번만 쓰세요."),Problems);
            return false;
        }
        if(Json.Kind==JsonValueKind.Array&&Json.Items.Count>0){
            if(Json.Items.Select(Item=>Check(Item,false)).ToArray().All(static Right=>Right)){return Json;}
            return null;
        }
        UiShape.Wrong(Json,T("parts は、出す部品の並び","parts is the list of parts to show","parts es la lista de piezas que se muestran","parts 是要显示的部件列表","parts는 표시할 부품 목록입니다"),T("[\"label\"] のように、1 つ以上の名前を書く。","Write one or more names, such as [\"label\"].","Escribe uno o más nombres, como [\"label\"].","请像 [\"label\"] 这样写 1 个以上的名称。","[\"label\"]처럼 이름을 1개 이상 쓰세요."),Problems);
        return null;
    }
    /// <summary>並びの中の名前を、中の並びも合わせて全部返す。</summary>
    internal static IEnumerable<string>NamesIn(UiJsonNode Parts)=>Parts.Items.SelectMany(static Item=>{
        if(Item.Kind==JsonValueKind.Array){return NamesIn(Item);}
        return [Item.Text];
    });

    /// <summary><c>rules</c> の鍵を読む。書き間違いなら false を返すが、分かった所までは <paramref name="Selector"/> に入れる。</summary>
    internal bool Selector(string Text,SourceLocation Location,out UiSelector Selector){
        var Head=Text;
        string?State=null;
        var Colon=Text.IndexOf(':');
        if(Colon>=0){
            Head=Text[..Colon];
            State=Text[(Colon+1)..];
        }
        var Right=this.Head(Head,Location,out Selector);
        if(State is null||Selector.Kind==UiKind.Unknown){return Right;}
        var Known=UiNames.States.Where(Item=>UiNames.Of(Item)==State).ToArray();
        if(Known.Length==0){
            var Usable=UiLookTable.StatesOf(Selector.Kind);
            this.UnknownWord(Location,State,T("知らない状態","Unknown state","Estado desconocido","未知状态","알 수 없는 상태"),UiNames.States.Where(Item=>(Usable&Item)!=0).Select(UiNames.Of));
            return false;
        }
        Selector=Selector with{State=Known[0]};
        if((UiLookTable.StatesOf(Selector.Kind)&Known[0])!=0){return Right;}
        var Allowed=UiLookTable.StatesOf(Selector.Kind);
        Problems.Error(UiProblemKind.Misplaced,Location,T($"{UiNames.Of(Selector.Kind)} は {State} にならない。",$"{UiNames.Of(Selector.Kind)} never becomes {State}.",$"{UiNames.Of(Selector.Kind)} nunca pasa a {State}.",$"{UiNames.Of(Selector.Kind)} 不会变为 {State}。",$"{UiNames.Of(Selector.Kind)}은(는) {State} 상태가 되지 않습니다."),T($"{UiNames.Of(Selector.Kind)} に付くのは {string.Join(T("、",", ",", ","、",", "),UiNames.States.Where(Item=>(Allowed&Item)!=0).Select(UiNames.Of))}。",$"States available for {UiNames.Of(Selector.Kind)}: {string.Join(T("、",", ",", ","、",", "),UiNames.States.Where(Item=>(Allowed&Item)!=0).Select(UiNames.Of))}.",$"Estados posibles de {UiNames.Of(Selector.Kind)}: {string.Join(T("、",", ",", ","、",", "),UiNames.States.Where(Item=>(Allowed&Item)!=0).Select(UiNames.Of))}.",$"{UiNames.Of(Selector.Kind)} 可有的状态：{string.Join(T("、",", ",", ","、",", "),UiNames.States.Where(Item=>(Allowed&Item)!=0).Select(UiNames.Of))}。",$"{UiNames.Of(Selector.Kind)}에 붙는 상태: {string.Join(T("、",", ",", ","、",", "),UiNames.States.Where(Item=>(Allowed&Item)!=0).Select(UiNames.Of))}."));
        return false;
    }
    /// <summary>状態を除いた、<c>種類</c>、<c>種類@段</c>、<c>種類#名前</c>。</summary>
    private bool Head(string Text,SourceLocation Location,out UiSelector Selector){
        var Word=Text;
        string?Name=null;
        var Sharp=Text.IndexOf('#');
        if(Sharp>=0){
            Word=Text[..Sharp];
            Name=Text[(Sharp+1)..];
        }
        string?Level=null;
        var At=Word.IndexOf('@');
        if(At>=0){
            Level=Word[(At+1)..];
            Word=Word[..At];
        }
        Selector=new(UiNames.Kind(Word),0,"",UiStates.None);
        if(Selector.Kind==UiKind.Unknown){
            this.UnknownWord(Location,Word,T("知らない種類","Unknown kind","Tipo desconocido","未知种类","알 수 없는 종류"),UiNames.LookKinds);
            if(UiWords.Near(Word,UiNames.LookKinds) is {}Near){Selector=Selector with{Kind=UiNames.Kind(Near)};}
            return false;
        }
        if(Level is null&&Name is null){return true;}
        void Wrong(string What,string Fix)=>Problems.Error(UiProblemKind.WrongValue,Location,T($"鍵 \"{Text}\" の形が違う。{What}",$"The key \"{Text}\" has the wrong shape. {What}",$"La clave \"{Text}\" tiene una forma incorrecta. {What}",$"键 \"{Text}\" 的形式不对。{What}",$"키 \"{Text}\"의 형태가 다릅니다. {What}"),Fix);
        if(Selector.Kind is UiKind.Screen or >=UiKind.Title){
            Problems.Error(UiProblemKind.Misplaced,Location,T($"{Word} は画面に 1 つだけなので、段も名前も付かない。",$"There is only one {Word} per screen, so it takes neither a level nor a name.",$"Solo hay un {Word} por pantalla, así que no admite nivel ni nombre.",$"{Word} 在界面中只有 1 个，因此不带层级和名称。",$"{Word}은(는) 화면에 하나뿐이므로 단이나 이름을 붙이지 않습니다."),T($"\"{Word}\" と書く。",$"Write \"{Word}\".",$"Escribe \"{Word}\".",$"请写 \"{Word}\"。",$"\"{Word}\"이라고 쓰세요."));
            return false;
        }
        if(Name is not null){
            var Plain=Name;
            if(Plain.Contains('@')){Plain=Plain[..Plain.IndexOf('@')];}
            if(Level is not null||Plain!=Name){
                Wrong(T("段と名前は、一緒に書けない。","A level and a name cannot be written together.","No se pueden escribir juntos un nivel y un nombre.","层级和名称不能同时写。","단과 이름은 함께 쓸 수 없습니다."),T($"\"{Word}#{Plain}\" と書く。名前だけで 1 つに決まる。",$"Write \"{Word}#{Plain}\". The name alone identifies it.",$"Escribe \"{Word}#{Plain}\". El nombre basta para identificarlo.",$"请写 \"{Word}#{Plain}\"。仅凭名称即可确定。",$"\"{Word}#{Plain}\"이라고 쓰세요. 이름만으로 하나로 정해집니다."));
                return false;
            }
            if(!UiNames.IsUsableName(Name)){
                Wrong(T("# の後に名前が無いか、名前に使えない字がある。","There is no name after #, or the name has a character that cannot be used.","No hay nombre después de #, o el nombre tiene un carácter no permitido.","# 后没有名称，或名称含有不能使用的字符。","# 뒤에 이름이 없거나 이름에 쓸 수 없는 문자가 있습니다."),T($"\"{Word}#名前\" の形で書く。",$"Write it as \"{Word}#name\".",$"Escríbelo como \"{Word}#nombre\".",$"请按 \"{Word}#名称\" 的形式写。",$"\"{Word}#이름\" 형식으로 쓰세요."));
                return false;
            }
            Selector=Selector with{Name=Name};
            return true;
        }
        if(Level is "1" or "2"){
            Selector=Selector with{Level=Level[0]-'0'};
            return true;
        }
        Wrong(T("段は 1 か 2 だけ。","The level can only be 1 or 2.","El nivel solo puede ser 1 o 2.","层级只能是 1 或 2。","단은 1 또는 2만 됩니다."),T($"最初の段なら \"{Word}@1\"、2 段目から下の全部なら \"{Word}@2\" と書く。",$"Write \"{Word}@1\" for the first level, or \"{Word}@2\" for the second level and below.",$"Escribe \"{Word}@1\" para el primer nivel, o \"{Word}@2\" del segundo hacia abajo.",$"第一层写 \"{Word}@1\"，第 2 层及以下写 \"{Word}@2\"。",$"첫 단은 \"{Word}@1\", 2단부터 아래 전부는 \"{Word}@2\"라고 쓰세요."));
        return false;
    }
}
