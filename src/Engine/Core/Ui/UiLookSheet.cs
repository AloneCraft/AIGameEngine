using System.Globalization;
using System.Text.Json;
using AIGameEngine.Core;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Ui;
/// <summary>土台と自分を 1 つにまとめた、見た目ファイルの中身。</summary>
internal sealed class UiLookSheet{
    internal sealed record Rule(SourceLocation Location,UiLookValues Body);
    /// <summary>手で決めた字。</summary>
    /// <param name="For">書いてあれば、対象の字。</param>
    /// <param name="Shown">書いてあれば、対象の字の代わりに出す字。</param>
    /// <param name="Letters">先頭から 1 字ずつの値。<c>rules</c> の <c>letters</c> と同じ道で持つ。</param>
    internal sealed record Word(SourceLocation Location,UiJsonNode?For,UiJsonNode?Shown,IReadOnlyList<UiLookValues>Letters);
    private static readonly string[]TopWords=["schema","base","seed","values","icons","units","rules","scene","views","backdrop","words","clips"];

    /// <summary>乱数の種。書いていなければ 0。</summary>
    internal int Seed{get;private set;}
    internal readonly Dictionary<(UiSelector?Container,UiSelector Selector),Rule>Rules=[];
    /// <summary>自分のファイルが上書きした、土台の値。出どころを見せる時にだけ使う。鍵が <see langword="null"/> なら <c>scene</c> の値。</summary>
    internal readonly List<((UiSelector?Container,UiSelector Selector)?Key,string Path,UiLookValue Value)>Beaten=[];
    internal readonly UiLookValues Scene=new();
    internal readonly UiLookValues Backdrop=new();
    /// <summary>メニューの名前と、書いてある場所。</summary>
    internal readonly Dictionary<string,SourceLocation>ViewMenus=new(StringComparer.Ordinal);
    /// <summary>メニューと飾りの名前ごとの、<c>scene</c> の差。</summary>
    internal readonly Dictionary<(string Menu,string Decor),UiLookValues>Views=[];
    /// <summary>印の名前と絵のファイル。道が違えば空。</summary>
    internal readonly Dictionary<string,string>Icons=new(StringComparer.Ordinal);
    /// <summary>単位の名前と出し方。書き方が違えば空。</summary>
    internal readonly Dictionary<string,string>Units=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,Word>Words=new(StringComparer.Ordinal);
    internal readonly List<UiClip>Clips=[];
    /// <summary>使っている素材のファイルの道と、書いてある場所。</summary>
    internal IReadOnlyCollection<UiJsonNode>Files=>this.Reader.Files;
    /// <summary>読めない鍵があった。「種類の鍵が無い」とは言い切れない。</summary>
    internal bool HasBrokenKey{get;private set;}

    private readonly UiProblems Problems;
    private readonly UiLookReader Reader;
    private UiLookSheet(IReadOnlyDictionary<string,UiJsonNode?>Names,UiProblems Problems){
        this.Problems=Problems;
        this.Reader=new(Names,Problems);
    }

    internal static UiLookSheet Read(UiJsonNode Json,Func<string,ReadOnlyMemory<byte>?>ReadBase,UiProblems Problems){
        CheckTop(Json,Problems);
        var Sources=new List<UiJsonNode>();
        if(BaseOf(Json,ReadBase,Problems) is {}Base){Sources.Add(Base);}
        Sources.Add(Json);
        var Result=new UiLookSheet(ReadNames(Sources,Problems),Problems);
        foreach(var Source in Sources){
            if(Source.Find("seed") is {}Seed&&int.TryParse(Seed.Text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var Number)){Result.Seed=Number;}
            if(Source.Find("rules") is {}Rules){Result.ReadRules(Rules);}
            if(Source.Find("scene") is {}Scene){Result.ReadScene(Scene);}
            if(Source.Find("backdrop") is {}Backdrop){
                var Own=new UiLookValues();
                Result.Reader.Read(Backdrop,UiLookTable.Backdrop.Members!,"backdrop","",null,Own);
                Result.Backdrop.Merge(Own);
            }
        }
        // views と clips は、まとめた後の飾りの名前を指すので、最後に読む。
        foreach(var Source in Sources){
            if(Source.Find("views") is {}Views){Result.ReadViews(Views);}
        }
        foreach(var Icon in Together(Sources,"icons",Problems)){
            Result.Icons[Icon.Name]="";
            if(!UiShape.IsPath(Icon.Value,UiShape.Images,false,Problems)){continue;}
            Result.Icons[Icon.Name]=Icon.Value.Text;
            Result.Reader.Files.Add(Icon.Value);
        }
        foreach(var Unit in Together(Sources,"units",Problems)){Result.ReadUnit(Unit);}
        foreach(var Word in Together(Sources,"words",Problems)){Result.ReadWord(Word);}
        foreach(var Clip in Together(Sources,"clips",Problems)){Result.ReadClip(Clip);}
        Result.CheckDecors();
        return Result;
    }

    private static void CheckTop(UiJsonNode Json,UiProblems Problems){
        foreach(var Member in Json.Members.Where(static Member=>!TopWords.Contains(Member.Name))){
            Problems.Error(UiProblemKind.UnknownWord,Member.Location,T($"見た目ファイルの知らない項目 \"{Member.Name}\"。",$"Unknown look file entry \"{Member.Name}\".",$"Entrada desconocida en el archivo de apariencia: \"{Member.Name}\".",$"外观文件的未知项 \"{Member.Name}\"。",$"모양 파일의 알 수 없는 항목 \"{Member.Name}\"."),UiWords.Fix(Member.Name,TopWords));
        }
        if(Json.Find("seed") is {}Seed&&(Seed.Kind!=JsonValueKind.Number||!int.TryParse(Seed.Text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out _))){
            UiShape.Wrong(Seed,T("\"seed\" の値が違う","The value of \"seed\" is wrong","El valor de \"seed\" es incorrecto","\"seed\" 的值不对","\"seed\" 값이 잘못되었습니다"),T("\"\" で囲まない整数を書く。","Write an integer without \"\".","Escribe un entero sin \"\".","请写不带 \"\" 的整数。","\"\"로 감싸지 않은 정수를 쓰세요."),Problems);
        }
    }

    private static UiJsonNode?BaseOf(UiJsonNode Json,Func<string,ReadOnlyMemory<byte>?>ReadBase,UiProblems Problems){
        if(Json.Find("base") is not {}Written||!UiShape.IsPath(Written,[UiLook.Extension],false,Problems)){return null;}
        if(ReadBase(Written.Text) is not {}Bytes){
            Problems.Error(UiProblemKind.MissingFile,Written.Location,T($"土台のファイル \"{Written.Text}\" が無い。",$"Base file \"{Written.Text}\" does not exist.",$"No existe el archivo base \"{Written.Text}\".",$"基础文件 \"{Written.Text}\" 不存在。",$"기본 파일 \"{Written.Text}\"이(가) 없습니다."),T($"{UiShape.AssetsFolder} から始まる道を確かめる。{UiShape.AssetsFolder} は、ゲームのフォルダーの中の物。",$"Check the path starting with {UiShape.AssetsFolder}. {UiShape.AssetsFolder} is inside the game folder.",$"Revisa la ruta que empieza por {UiShape.AssetsFolder}. {UiShape.AssetsFolder} está dentro de la carpeta del juego.",$"请确认以 {UiShape.AssetsFolder} 开头的路径。{UiShape.AssetsFolder} 位于游戏文件夹内。",$"{UiShape.AssetsFolder}(으)로 시작하는 경로를 확인하세요. {UiShape.AssetsFolder}은(는) 게임 폴더 안에 있습니다."));
            return null;
        }
        if(UiJsonNode.Parse(Bytes,Written.Text,Problems) is not {}Base){return null;}
        void Wrong(string What,string Fix)=>Problems.Error(UiProblemKind.WrongBase,Written.Location,What,Fix);
        if(UiLook.OldAt(Base) is not null){
            Wrong(T($"土台のファイル \"{Written.Text}\" の形式が違う。{UiLook.OldMessage}",$"Base file \"{Written.Text}\" has the wrong format. {UiLook.OldMessage}",$"El archivo base \"{Written.Text}\" tiene un formato incorrecto. {UiLook.OldMessage}",$"基础文件 \"{Written.Text}\" 的格式不对。{UiLook.OldMessage}",$"기본 파일 \"{Written.Text}\"의 형식이 다릅니다. {UiLook.OldMessage}"),UiLook.OldFix);
            return null;
        }
        if(Base.Find("schema") is not {Kind:JsonValueKind.String,Text:UiLook.Schema}){
            Wrong(T("土台のファイルの形式が違う。","The base file has the wrong format.","El archivo base tiene un formato incorrecto.","基础文件的格式不对。","기본 파일의 형식이 다릅니다."),T($"土台は、schema が {UiLook.Schema} の見た目ファイルにする。",$"The base must be a look file whose schema is {UiLook.Schema}.",$"La base debe ser un archivo de apariencia con schema {UiLook.Schema}.",$"基础文件必须是 schema 为 {UiLook.Schema} 的外观文件。",$"기본 파일은 schema가 {UiLook.Schema}인 모양 파일이어야 합니다."));
            return null;
        }
        if(Base.Find("base") is not null){
            Wrong(T("土台が、さらに別の土台を持っている。","The base file has another base.","El archivo base tiene a su vez otra base.","基础文件还有另一个基础文件。","기본 파일이 또 다른 기본 파일을 가지고 있습니다."),T("土台は 1 つだけにする。土台の中の base を消すか、元の土台を直接指す。","Use only one base. Remove base from the base file, or point directly to the original one.","Usa solo una base. Quita base del archivo base o apunta directamente al original.","基础文件只能有一个。请删除基础文件中的 base，或直接指向原来的基础文件。","기본 파일은 하나만 쓰세요. 기본 파일의 base를 지우거나 원래 기본 파일을 직접 가리키세요."));
            return null;
        }
        CheckTop(Base,Problems);
        return Base;
    }

    /// <summary>同じ名前の物を、自分の物で丸ごと置き換えて並べる。</summary>
    private static List<UiJsonMember>Together(List<UiJsonNode>Sources,string Section,UiProblems Problems){
        var Result=new Dictionary<string,UiJsonMember>(StringComparer.Ordinal);
        foreach(var Source in Sources){
            if(Source.Find(Section) is not {}Written||!UiShape.IsObject(Written,Problems)){continue;}
            foreach(var Member in Written.Members){Result[Member.Name]=Member;}
        }
        return [.. Result.Values];
    }

    private static Dictionary<string,UiJsonNode?>ReadNames(List<UiJsonNode>Sources,UiProblems Problems){
        var Result=new Dictionary<string,UiJsonNode?>(StringComparer.Ordinal);
        foreach(var Member in Together(Sources,"values",Problems)){
            var Value=Member.Value;
            var Right=UiShape.IsNumber(Value)||UiLookReader.IsColor(Value);
            if(!Right&&Value.Kind==JsonValueKind.String&&Value.Text.StartsWith('$')){
                UiShape.Wrong(Value,T("values の中で、別の名前は使えない","Other names cannot be used inside values","Dentro de values no se pueden usar otros nombres","values 中不能使用其他名称","values 안에서는 다른 이름을 쓸 수 없습니다"),T("$ の付いた名前ではなく、色、寸法、字体を直接書く。","Write the color, size or font directly, not a name with $.","Escribe directamente el color, la medida o la fuente, no un nombre con $.","不要写带 $ 的名称，直接写颜色、尺寸、字体。","$가 붙은 이름이 아니라 색, 치수, 글꼴을 직접 쓰세요."),Problems);
            }else if(!Right&&Value.Kind==JsonValueKind.String&&Value.Text.EndsWith(UiLookReader.Fonts,StringComparison.OrdinalIgnoreCase)){
                Right=UiShape.IsPath(Value,[UiLookReader.Fonts],true,Problems);
            }else if(!Right){
                UiShape.Wrong(Value,T("名前を付けられるのは、色、寸法、字体だけ","Only colors, sizes and fonts can be named","Solo se puede dar nombre a colores, medidas y fuentes","只能给颜色、尺寸、字体命名","이름을 붙일 수 있는 것은 색, 치수, 글꼴뿐입니다"),T("色は \"#RRGGBB\"、寸法は数、字体は \"Assets/Fonts/名前.cgefont\" と書く。","Write colors as \"#RRGGBB\", sizes as numbers and fonts as \"Assets/Fonts/name.cgefont\".","Escribe los colores como \"#RRGGBB\", las medidas como números y las fuentes como \"Assets/Fonts/nombre.cgefont\".","颜色写成 \"#RRGGBB\"，尺寸写数值，字体写成 \"Assets/Fonts/名称.cgefont\"。","색은 \"#RRGGBB\", 치수는 수, 글꼴은 \"Assets/Fonts/이름.cgefont\"로 쓰세요."),Problems);
            }
            Result.Add(Member.Name,null);
            if(Right){Result[Member.Name]=Value;}
        }
        return Result;
    }

    private void ReadRules(UiJsonNode Json){
        if(!UiShape.IsObject(Json,this.Problems)){return;}
        foreach(var Member in Json.Members){
            var Right=this.Reader.Selector(Member.Name,Member.Location,out var Key);
            this.ReadRule(null,Key,Right,Member);
            if(Key.Kind is not (UiKind.Menu or UiKind.Group)||Key.State!=UiStates.None||Member.Value.Find("inside") is not {}Inside||!UiShape.IsObject(Inside,this.Problems)){continue;}
            foreach(var Inner in Inside.Members){
                var InnerRight=this.Reader.Selector(Inner.Name,Inner.Location,out var InnerKey);
                if(InnerKey.Kind is UiKind.Menu or UiKind.Screen or >=UiKind.Title){
                    this.Problems.Error(UiProblemKind.Misplaced,Inner.Location,T($"inside の中に {UiNames.Of(InnerKey.Kind)} の鍵は書けない。",$"A {UiNames.Of(InnerKey.Kind)} key cannot be written inside inside.",$"No se puede escribir una clave {UiNames.Of(InnerKey.Kind)} dentro de inside.",$"inside 中不能写 {UiNames.Of(InnerKey.Kind)} 的键。",$"inside 안에는 {UiNames.Of(InnerKey.Kind)} 키를 쓸 수 없습니다."),T("書けるのは item、toggle、slider、group、text、value、gauge、image。入れ子のメニューを開く行は item、開いた中身は外側の rules の \"menu#名前\" で指す。","Allowed: item, toggle, slider, group, text, value, gauge and image. Point to a row that opens a submenu with item, and to its opened contents with \"menu#name\" in the outer rules.","Se admiten item, toggle, slider, group, text, value, gauge e image. La fila que abre un submenú se indica con item, y su contenido abierto con \"menu#nombre\" en las rules exteriores.","可以写 item、toggle、slider、group、text、value、gauge、image。打开子菜单的行用 item，打开后的内容在外层 rules 中用 \"menu#名称\" 指定。","쓸 수 있는 것은 item, toggle, slider, group, text, value, gauge, image입니다. 하위 메뉴를 여는 행은 item, 펼친 내용은 바깥 rules의 \"menu#이름\"으로 가리킵니다."));
                    continue;
                }
                this.ReadRule(Key,InnerKey,Right&&InnerRight,Inner);
            }
        }
    }
    private void ReadRule(UiSelector?Container,UiSelector Key,bool Right,UiJsonMember Member){
        if(!Right){this.HasBrokenKey=true;}
        if(Key.Kind==UiKind.Unknown){return;}
        var Members=UiLookTable.Kinds[Key.Kind];
        if(Container is not null){Members=[.. Members.Where(static Entry=>Entry.Shape!=UiLookShape.Inside)];}
        var Body=new UiLookValues();
        this.Reader.Read(Member.Value,Members,UiNames.Of(Key.Kind),"",Key,Body);
        this.CheckSliderParts(Key,Body);
        if(!Right){return;}
        if(this.Rules.TryGetValue((Container,Key),out var Before)){
            foreach(var Path in Body.Values.Keys){
                if(Before.Body.Values.TryGetValue(Path,out var Old)){this.Beaten.Add(((Container,Key),Path,Old));}
            }
            Before.Body.Merge(Body);
            this.Rules[(Container,Key)]=new(Member.Location,Before.Body);
        }else{
            this.Rules.Add((Container,Key),new(Member.Location,Body));
        }
    }
    private void CheckSliderParts(UiSelector Key,UiLookValues Body){
        if(Key.Kind!=UiKind.Slider||!Body.Values.TryGetValue("parts",out var Parts)||!Parts.IsValid||UiLookReader.NamesIn(Parts.Json).Contains(UiLookTable.Bar)){return;}
        UiShape.Wrong(Parts.Json,T("slider の parts に bar が無い","The parts of slider has no bar","parts de slider no tiene bar","slider 的 parts 中没有 bar","slider의 parts에 bar가 없습니다"),T("\"bar\" を入れる。無いと、マウスと指で値を変えられない。","Add \"bar\". Without it, the value cannot be changed with a mouse or finger.","Añade \"bar\". Sin ella no se puede cambiar el valor con el ratón ni con el dedo.","请加入 \"bar\"。没有它就无法用鼠标和手指改变值。","\"bar\"를 넣으세요. 없으면 마우스와 손가락으로 값을 바꿀 수 없습니다."),this.Problems);
    }

    private void ReadScene(UiJsonNode Json){
        var Own=new UiLookValues();
        this.Reader.ReadDecors(Json,UiLookTable.Scene,"scene","",Own);
        var Seen=new Dictionary<string,(string Path,SourceLocation Location)>(StringComparer.Ordinal);
        foreach(var (Path,Place) in this.Scene.Decors){Seen[UiLookValues.NameOf(Path)]=(Path,Place.Location);}
        foreach(var (Path,Place) in Own.Decors){
            if(!Seen.TryGetValue(UiLookValues.NameOf(Path),out var First)){
                Seen.Add(UiLookValues.NameOf(Path),(Path,Place.Location));
            }else if(First.Path!=Path){
                this.Problems.Error(UiProblemKind.DuplicateName,Place.Location,T($"scene の中に、同じ名前「{UiLookValues.NameOf(Path)}」が 2 つある。",$"scene has two items named \"{UiLookValues.NameOf(Path)}\".",$"scene tiene dos elementos llamados \"{UiLookValues.NameOf(Path)}\".",$"scene 中有 2 个同名的「{UiLookValues.NameOf(Path)}」。",$"scene 안에 같은 이름 \"{UiLookValues.NameOf(Path)}\"이(가) 2개 있습니다."),T($"{First.Location.Line} 行目の物と違う名前にする。views が名前だけで指すため。",$"Use a name different from the one on line {First.Location.Line}, because views refers to items by name only.",$"Usa un nombre distinto del de la línea {First.Location.Line}, porque views los identifica solo por el nombre.",$"请使用与第 {First.Location.Line} 行不同的名称，因为 views 仅凭名称指定。",$"{First.Location.Line}행의 것과 다른 이름을 쓰세요. views가 이름만으로 가리키기 때문입니다."));
            }
        }
        foreach(var Path in Own.Values.Keys){
            if(this.Scene.Values.TryGetValue(Path,out var Old)){this.Beaten.Add((null,Path,Old));}
        }
        this.Scene.Merge(Own);
    }

    private void ReadViews(UiJsonNode Json){
        if(!UiShape.IsObject(Json,this.Problems)){return;}
        var Names=this.Scene.Decors.Keys.Select(UiLookValues.NameOf).ToArray();
        foreach(var Menu in Json.Members){
            this.ViewMenus[Menu.Name]=Menu.Location;
            if(!UiShape.IsObject(Menu.Value,this.Problems)){continue;}
            foreach(var Decor in Menu.Value.Members){
                if(!Names.Contains(Decor.Name)){
                    this.Problems.Error(UiProblemKind.UnknownName,Decor.Location,T($"scene に、飾り「{Decor.Name}」が無い。",$"scene has no decoration \"{Decor.Name}\".",$"scene no tiene el adorno \"{Decor.Name}\".",$"scene 中没有装饰「{Decor.Name}」。",$"scene에 장식 \"{Decor.Name}\"이(가) 없습니다."),UiWords.Fix(Decor.Name,Names));
                    continue;
                }
                var Own=new UiLookValues();
                this.Reader.Read(Decor.Value,UiLookTable.View,"views","",null,Own);
                if(!this.Views.TryAdd((Menu.Name,Decor.Name),Own)){this.Views[(Menu.Name,Decor.Name)].Merge(Own);}
            }
        }
    }

    private void ReadUnit(UiJsonMember Unit){
        this.Units[Unit.Name]="";
        if(Unit.Value.Kind==JsonValueKind.String&&Unit.Value.Text.Contains("{0}")&&Unit.Value.Text.Replace("{0}","").IndexOfAny(['{','}'])<0){
            this.Units[Unit.Name]=Unit.Value.Text;
        }else{
            UiShape.Wrong(Unit.Value,T("単位の書き方が違う","The unit is written incorrectly","La unidad está mal escrita","单位的写法不对","단위 작성 방식이 다릅니다"),T("値の入る所を {0} と書く。例：\"¥{0}\"。","Write {0} where the value goes. Example: \"¥{0}\".","Escribe {0} donde va el valor. Ejemplo: \"¥{0}\".","在放数值的位置写 {0}。例：\"¥{0}\"。","값이 들어갈 곳에 {0}을 쓰세요. 예: \"¥{0}\"."),this.Problems);
        }
    }

    private void ReadWord(UiJsonMember Word){
        this.Words[Word.Name]=new(Word.Location,null,null,[]);
        if(!UiShape.IsObject(Word.Value,this.Problems)){return;}
        foreach(var Member in Word.Value.Members){
            if(Member.Name is not ("for" or "text" or "letters")){this.Reader.UnknownWord(Member.Location,Member.Name,T("words の知らない項目","Unknown words entry","Entrada desconocida de words","words 的未知项","words의 알 수 없는 항목"),["for","text","letters"]);}
            else if(Member.Name!="letters"&&(Member.Value.Kind!=JsonValueKind.String||Member.Value.Text.Length==0)){UiShape.Wrong(Member.Value,T("字ではない","This is not text","Esto no es texto","不是文字","글자가 아닙니다"),T("\"\" で囲んだ、1 字以上の字を書く。","Write one or more characters inside \"\".","Escribe al menos un carácter entre \"\".","请写用 \"\" 括起的 1 个以上的字符。","\"\"로 감싼 1자 이상의 글자를 쓰세요."),this.Problems);}
        }
        var For=Word.Value.Find("for");
        if(For is null){
            this.Problems.Error(UiProblemKind.MissingEntry,Word.Location,T($"「{Word.Name}」の、対象の字が無い。",$"\"{Word.Name}\" has no target text.",$"\"{Word.Name}\" no tiene texto de destino.",$"「{Word.Name}」缺少对象文字。",$"\"{Word.Name}\"의 대상 글자가 없습니다."),T("\"for\": \"画面に出る字\" を書く。字が変わった時に、古い指定を当てないため。","Write \"for\": \"text shown on screen\", so old settings are not applied after the text changes.","Escribe \"for\": \"texto que aparece en pantalla\", para no aplicar ajustes antiguos cuando cambie el texto.","请写 \"for\": \"界面上出现的文字\"，以免文字改变后仍套用旧指定。","\"for\": \"화면에 나오는 글자\"를 쓰세요. 글자가 바뀌었을 때 이전 지정을 적용하지 않기 위해서입니다."));
        }
        var Own=new List<UiLookValues>();
        if(For is {Kind:JsonValueKind.String}){this.Words[Word.Name]=new(Word.Location,For,Word.Value.Find("text"),Own);}
        if(Word.Value.Find("letters") is not {}Letters){return;}
        if(Letters.Kind!=JsonValueKind.Array){
            UiShape.Wrong(Letters,T("letters は、先頭から 1 字ずつの並び","letters is a list, one entry per character from the start","letters es una lista, una entrada por carácter desde el principio","letters 是从开头起逐字排列的列表","letters는 처음부터 1자씩의 목록입니다"),T("[ { \"tilt\": -6 }, { \"look\": \"inverted\" } ] のように書く。","Write it like [ { \"tilt\": -6 }, { \"look\": \"inverted\" } ].","Escríbelo como [ { \"tilt\": -6 }, { \"look\": \"inverted\" } ].","请按 [ { \"tilt\": -6 }, { \"look\": \"inverted\" } ] 的形式写。","[ { \"tilt\": -6 }, { \"look\": \"inverted\" } ]처럼 쓰세요."),this.Problems);
            return;
        }
        foreach(var Letter in Letters.Items.Where(Item=>UiShape.IsObject(Item,this.Problems))){
            var Values=new UiLookValues();
            Own.Add(Values);
            foreach(var Member in Letter.Members){
                if(UiLookTable.Find(UiLookTable.WordLetter,Member.Name) is not {}Entry){
                    this.Reader.UnknownWord(Member.Location,Member.Name,T("1 字の指定の知らない項目","Unknown entry for a single character","Entrada desconocida para un carácter","单字指定的未知项","1자 지정의 알 수 없는 항목"),UiLookTable.WordLetter.Select(static Item=>Item.Name));
                }else if(this.Reader.Value(Member.Value,Entry) is {}Value){
                    Values.Values["letters."+Member.Name]=new(Value,Member.Location);
                }
            }
        }
        if((Word.Value.Find("text")??For) is {Kind:JsonValueKind.String}Shown){
            var Count=new StringInfo(Shown.Text).LengthInTextElements;
            if(Letters.Items.Count>Count){this.Problems.Error(UiProblemKind.WrongValue,Letters.Location,T($"出す字は {Count} 字なのに、letters が {Letters.Items.Count} 個ある。",$"{Count} characters are shown, but letters has {Letters.Items.Count}.",$"Se muestran {Count} caracteres, pero letters tiene {Letters.Items.Count}.",$"显示 {Count} 个字，但 letters 有 {Letters.Items.Count} 个。",$"표시하는 글자는 {Count}자인데 letters가 {Letters.Items.Count}개 있습니다."),T($"{Count} 字までにする。",$"Use at most {Count}.",$"Usa como máximo {Count}.",$"请不超过 {Count} 个。",$"{Count}개까지로 하세요."));}
        }
    }

    private void ReadClip(UiJsonMember Clip){
        if(!UiShape.IsObject(Clip.Value,this.Problems)){return;}
        foreach(var Member in Clip.Value.Members.Where(static Member=>Member.Name is not ("on" or "length" or "sound" or "tracks"))){
            this.Reader.UnknownWord(Member.Location,Member.Name,T("clips の知らない項目","Unknown clips entry","Entrada desconocida de clips","clips 的未知项","clips의 알 수 없는 항목"),["on","length","sound","tracks"]);
        }
        void Missing(string Name,string Fix)=>this.Problems.Error(UiProblemKind.MissingEntry,Clip.Location,T($"時間割「{Clip.Name}」に \"{Name}\" が無い。",$"Timeline \"{Clip.Name}\" has no \"{Name}\".",$"La línea de tiempo \"{Clip.Name}\" no tiene \"{Name}\".",$"时间线「{Clip.Name}」中没有 \"{Name}\"。",$"타임라인 \"{Clip.Name}\"에 \"{Name}\"이(가) 없습니다."),Fix);
        var Kind=UiKind.Unknown;
        (UiSelector Selector,UiTriggers Trigger)?Start=null;
        if(Clip.Value.Find("on") is {}On){
            Start=this.ReadTrigger(On);
            Kind=Start?.Selector.Kind??UiKind.Unknown;
        }else{
            Missing("on",T("\"on\": \"item:selected\" のように、きっかけを書く。","Write the trigger, such as \"on\": \"item:selected\".","Escribe el disparador, como \"on\": \"item:selected\".","请像 \"on\": \"item:selected\" 这样写触发条件。","\"on\": \"item:selected\"처럼 계기를 쓰세요."));
        }
        var Length=float.NaN;
        if(Clip.Value.Find("length") is not {}Written){Missing("length",T("\"length\": 秒数 を書く。","Write \"length\": seconds.","Escribe \"length\": segundos.","请写 \"length\": 秒数。","\"length\": 초 수를 쓰세요."));}
        else if(UiShape.IsNumber(Written)&&Written.Number>0f){Length=Written.Number;}
        else{UiShape.Wrong(Written,T("時間割の長さが違う","The timeline length is wrong","La duración de la línea de tiempo es incorrecta","时间线的长度不对","타임라인 길이가 잘못되었습니다"),T("0 より大きい秒数を書く。","Write a number of seconds greater than 0.","Escribe un número de segundos mayor que 0.","请写大于 0 的秒数。","0보다 큰 초 수를 쓰세요."),this.Problems);}
        var Sound=Clip.Value.Find("sound");
        var SoundFile="";
        if(Sound is not null&&UiShape.IsPath(Sound,[".wav"],false,this.Problems)){
            this.Reader.Files.Add(Sound);
            SoundFile=Sound.Text;
        }
        var Moves=new List<UiTrack>();
        var Tracks=Clip.Value.Find("tracks");
        if(Tracks is not null&&Tracks.Kind!=JsonValueKind.Array){
            UiShape.Wrong(Tracks,T("tracks は、動かす値の並び","tracks is a list of values to animate","tracks es la lista de valores que se animan","tracks 是要变化的值的列表","tracks는 움직일 값의 목록입니다"),T("[ { \"property\": \"scale\", \"keys\": [[0, 2], [0.1, 1]] } ] のように書く。","Write it like [ { \"property\": \"scale\", \"keys\": [[0, 2], [0.1, 1]] } ].","Escríbelo como [ { \"property\": \"scale\", \"keys\": [[0, 2], [0.1, 1]] } ].","请按 [ { \"property\": \"scale\", \"keys\": [[0, 2], [0.1, 1]] } ] 的形式写。","[ { \"property\": \"scale\", \"keys\": [[0, 2], [0.1, 1]] } ]처럼 쓰세요."),this.Problems);
        }else if(Sound is null&&(Tracks is null||Tracks.Items.Count==0)){
            Missing("tracks",T("\"tracks\" か \"sound\" のどちらかを書く。","Write either \"tracks\" or \"sound\".","Escribe \"tracks\" o \"sound\".","请写 \"tracks\" 或 \"sound\"。","\"tracks\"나 \"sound\" 중 하나를 쓰세요."));
        }else if(Tracks is not null){
            foreach(var Track in Tracks.Items.Where(Item=>UiShape.IsObject(Item,this.Problems))){
                if(this.ReadTrack(Track,Kind,Length,Clip.Name+"."+Moves.Count) is {}Move){Moves.Add(Move);}
            }
        }
        if(Start is {}Found&&float.IsFinite(Length)){this.Clips.Add(new(Clip.Name,Clip.Value.Find("on")!.Location,Found.Selector,Found.Trigger,Length,SoundFile,Moves));}
    }
    /// <summary><c>rules</c> と同じ選び方に、状態の代わりにきっかけの名前を付けた物。</summary>
    private (UiSelector Selector,UiTriggers Trigger)?ReadTrigger(UiJsonNode On){
        var Example=T("\"item:selected\" のように、選び方の後に : ときっかけの名前を付ける。","Add : and the trigger name after the selector, such as \"item:selected\".","Añade : y el nombre del disparador tras el selector, como \"item:selected\".","请在选择方式后加 : 和触发条件名称，例如 \"item:selected\"。","\"item:selected\"처럼 선택 방법 뒤에 : 와 계기 이름을 붙이세요.");
        var Colon=On.Text.IndexOf(':');
        if(On.Kind!=JsonValueKind.String||Colon<0){
            UiShape.Wrong(On,T("きっかけの書き方が違う","The trigger is written incorrectly","El disparador está mal escrito","触发条件的写法不对","계기 작성 방식이 다릅니다"),Example,this.Problems);
            return null;
        }
        if(!this.Reader.Selector(On.Text[..Colon],On.Location,out var Selector)){return null;}
        var Trigger=On.Text[(Colon+1)..];
        var Usable=UiLookTable.TriggersOf(Selector.Kind);
        if(Usable.Contains(Trigger)){return (Selector,Enum.Parse<UiTriggers>(Trigger,true));}
        if(UiLookTable.TriggersOf(UiKind.Item).Contains(Trigger)){
            this.Problems.Error(UiProblemKind.Misplaced,On.Location,T($"{UiNames.Of(Selector.Kind)} では、{Trigger} のきっかけは起きない。",$"The trigger {Trigger} never happens for {UiNames.Of(Selector.Kind)}.",$"El disparador {Trigger} nunca ocurre en {UiNames.Of(Selector.Kind)}.",$"{UiNames.Of(Selector.Kind)} 不会发生 {Trigger} 触发。",$"{UiNames.Of(Selector.Kind)}에서는 {Trigger} 계기가 일어나지 않습니다."),T($"{UiNames.Of(Selector.Kind)} で起きるのは {string.Join(T("、",", ",", ","、",", "),Usable)}。",$"Triggers available for {UiNames.Of(Selector.Kind)}: {string.Join(T("、",", ",", ","、",", "),Usable)}.",$"Disparadores posibles en {UiNames.Of(Selector.Kind)}: {string.Join(T("、",", ",", ","、",", "),Usable)}.",$"{UiNames.Of(Selector.Kind)} 可发生的触发：{string.Join(T("、",", ",", ","、",", "),Usable)}。",$"{UiNames.Of(Selector.Kind)}에서 일어나는 계기: {string.Join(T("、",", ",", ","、",", "),Usable)}."));
        }else{
            this.Reader.UnknownWord(On.Location,Trigger,T("知らないきっかけ","Unknown trigger","Disparador desconocido","未知的触发条件","알 수 없는 계기"),Usable);
        }
        return null;
    }

    /// <param name="Name">乱数に混ぜる名前。</param>
    private UiTrack?ReadTrack(UiJsonNode Track,UiKind Kind,float Length,string Name){
        foreach(var Member in Track.Members.Where(static Member=>Member.Name is not ("target" or "property" or "keys" or "ease"))){
            this.Reader.UnknownWord(Member.Location,Member.Name,T("tracks の知らない項目","Unknown tracks entry","Entrada desconocida de tracks","tracks 的未知项","tracks의 알 수 없는 항목"),["target","property","keys","ease"]);
        }
        var Curve="linear";
        if(Track.Find("ease") is {}Ease){Curve=this.Reader.Value(Ease,new("ease",UiLookShape.Word,UiLookRules.Fixed,Words:UiLookTable.Eases))?.Text??Curve;}
        var Members=UiLookTable.Kinds.GetValueOrDefault(Kind);
        if(Track.Find("target") is {}Target&&Members is not null){Members=this.MembersOf(Target,Kind,Members);}
        if(Track.Find("property") is not {}Property){
            this.Problems.Error(UiProblemKind.MissingEntry,Track.Location,T("動かす値の名前が無い。","The name of the value to animate is missing.","Falta el nombre del valor que se anima.","缺少要变化的值的名称。","움직일 값의 이름이 없습니다."),T($"\"property\" を書く。使えるのは {string.Join(T("、",", ",", ","、",", "),UiLookTable.TrackValues)}。",$"Write \"property\". Allowed: {string.Join(T("、",", ",", ","、",", "),UiLookTable.TrackValues)}.",$"Escribe \"property\". Se permite: {string.Join(T("、",", ",", ","、",", "),UiLookTable.TrackValues)}.",$"请写 \"property\"。可以使用：{string.Join(T("、",", ",", ","、",", "),UiLookTable.TrackValues)}。",$"\"property\"를 쓰세요. 쓸 수 있는 값: {string.Join(T("、",", ",", ","、",", "),UiLookTable.TrackValues)}."));
            return null;
        }
        if(!UiLookTable.TrackValues.Contains(Property.Text)){
            this.Reader.UnknownWord(Property.Location,Property.Text,T("時間割で動かせない値","Value that a timeline cannot animate","Valor que una línea de tiempo no puede animar","时间线无法改变的值","타임라인으로 움직일 수 없는 값"),UiLookTable.TrackValues);
            return null;
        }
        if(Members is not null&&UiLookTable.Find(Members,Property.Text) is null){
            this.Problems.Error(UiProblemKind.Misplaced,Property.Location,T($"この相手に \"{Property.Text}\" は無い。",$"This target has no \"{Property.Text}\".",$"Este destino no tiene \"{Property.Text}\".",$"该对象没有 \"{Property.Text}\"。",$"이 대상에는 \"{Property.Text}\"이(가) 없습니다."),T($"動かせるのは {string.Join(T("、",", ",", ","、",", "),UiLookTable.TrackValues.Where(Name=>UiLookTable.Find(Members,Name) is not null))}。",$"Values that can be animated: {string.Join(T("、",", ",", ","、",", "),UiLookTable.TrackValues.Where(Name=>UiLookTable.Find(Members,Name) is not null))}.",$"Se pueden animar: {string.Join(T("、",", ",", ","、",", "),UiLookTable.TrackValues.Where(Name=>UiLookTable.Find(Members,Name) is not null))}.",$"可以改变的值：{string.Join(T("、",", ",", ","、",", "),UiLookTable.TrackValues.Where(Name=>UiLookTable.Find(Members,Name) is not null))}。",$"움직일 수 있는 값: {string.Join(T("、",", ",", ","、",", "),UiLookTable.TrackValues.Where(Name=>UiLookTable.Find(Members,Name) is not null))}."));
            return null;
        }
        if(Track.Find("keys") is not {}Keys){
            this.Problems.Error(UiProblemKind.MissingEntry,Track.Location,T("時刻と値の組が無い。","The time and value pairs are missing.","Faltan los pares de tiempo y valor.","缺少时间与值的组合。","시각과 값의 쌍이 없습니다."),T("\"keys\": [[0, 値], [0.1, 値]] を書く。","Write \"keys\": [[0, value], [0.1, value]].","Escribe \"keys\": [[0, valor], [0.1, valor]].","请写 \"keys\": [[0, 值], [0.1, 值]]。","\"keys\": [[0, 값], [0.1, 값]]을 쓰세요."));
            return null;
        }
        if(this.ReadKeys(Keys,Property.Text,Length) is not {}Read){return null;}
        return new(Track.Find("target")?.Text??"",Property.Text,Curve,Read,Name+"."+Property.Text);
    }
    /// <summary>相手に書ける項目。相手が見つからなければ <see langword="null"/>。</summary>
    private UiLookEntry[]?MembersOf(UiJsonNode Target,UiKind Kind,UiLookEntry[]Members){
        var Decors=this.Rules.Where(Pair=>Pair.Key.Selector.Kind==Kind).SelectMany(static Pair=>Pair.Value.Body.Decors.Keys).Distinct().ToArray();
        if(Decors.Contains(Target.Text)){return UiLookTable.Decor;}
        var Parts=UiLookTable.PartsOf(Kind);
        if(Kind==UiKind.Gauge){Parts=[.. Parts,UiLookTable.Loss];}
        if(Parts.Contains(Target.Text)){return UiLookTable.Find(Members,Target.Text)!.Members;}
        this.Problems.Error(UiProblemKind.UnknownName,Target.Location,T($"{UiNames.Of(Kind)} の中に、相手 {UiShape.Shorten(Target)} が無い。",$"{UiNames.Of(Kind)} has no target {UiShape.Shorten(Target)}.",$"{UiNames.Of(Kind)} no tiene el destino {UiShape.Shorten(Target)}.",$"{UiNames.Of(Kind)} 中没有对象 {UiShape.Shorten(Target)}。",$"{UiNames.Of(Kind)} 안에 대상 {UiShape.Shorten(Target)}이(가) 없습니다."),UiWords.Fix(Target.Text,[.. Parts,.. Decors])+T("部品そのものを動かすなら target を消す。"," To animate the part itself, remove target."," Para animar la propia pieza, quita target.","如果要让部件本身动，请删除 target。"," 부품 자체를 움직이려면 target을 지우세요."));
        return null;
    }
    /// <returns>時刻と値の組。書き間違いがあれば <see langword="null"/>。</returns>
    private List<(float Time,UiJsonNode?Value)>?ReadKeys(UiJsonNode Keys,string Property,float Length){
        var (Entry,End,EndText)=Property switch{
            "shift"=>(new UiLookEntry("shift",UiLookShape.Pair),"[0,0]","[0, 0]"),
            "tilt"=>(new("tilt",UiLookShape.Number),"0","0"),
            "scale"=>(new("scale",UiLookShape.Number,Least:0f),"1","1"),
            "opacity"=>(new("opacity",UiLookShape.Number,Least:0f),"1","1"),
            "points"=>(new("points",UiLookShape.Points),"null","null"),
            _=>(new UiLookEntry(Property,UiLookShape.Color),"null","null"),
        };
        if(Keys.Kind!=JsonValueKind.Array||Keys.Items.Count==0){
            UiShape.Wrong(Keys,T("keys は、時刻と値の組の並び","keys is a list of time and value pairs","keys es una lista de pares de tiempo y valor","keys 是时间与值组合的列表","keys는 시각과 값 쌍의 목록입니다"),T("[[0, 値], [0.1, 値]] のように書く。","Write it like [[0, value], [0.1, value]].","Escríbelo como [[0, valor], [0.1, valor]].","请按 [[0, 值], [0.1, 值]] 的形式写。","[[0, 값], [0.1, 값]]처럼 쓰세요."),this.Problems);
            return null;
        }
        var Before=-1f;
        var Right=true;
        var Result=new List<(float Time,UiJsonNode?Value)>();
        foreach(var Key in Keys.Items){
            if(Key.Kind!=JsonValueKind.Array||Key.Items.Count!=2||!UiShape.IsNumber(Key.Items[0])||Key.Items[0].Number<0f){
                UiShape.Wrong(Key,T("時刻と値の組の形が違う","The time and value pair has the wrong shape","El par de tiempo y valor tiene una forma incorrecta","时间与值组合的形式不对","시각과 값 쌍의 형태가 다릅니다"),T("[時刻, 値] と書く。時刻は 0 以上の秒数。","Write [time, value]. Time is a number of seconds, 0 or more.","Escribe [tiempo, valor]. El tiempo son segundos, 0 o más.","请写 [时间, 值]。时间为 0 以上的秒数。","[시각, 값]으로 쓰세요. 시각은 0 이상의 초 수입니다."),this.Problems);
                Right=false;
                continue;
            }
            var Time=Key.Items[0].Number;
            if(Time<=Before){
                UiShape.Wrong(Key,T("時刻の順が違う","The time order is wrong","El orden de los tiempos es incorrecto","时间顺序不对","시각 순서가 다릅니다"),T("時刻の早い順に並べる。同じ時刻は 1 回だけ書く。","Order by time from earliest. Write each time only once.","Ordena del tiempo más temprano al más tardío. Escribe cada tiempo una sola vez.","请按时间从早到晚排列。同一时间只写 1 次。","시각이 이른 순으로 나열하세요. 같은 시각은 한 번만 씁니다."),this.Problems);
                Right=false;
            }else if(Time>Length){
                UiShape.Wrong(Key,T($"時間割の長さ {Length} 秒より後の時刻",$"A time later than the timeline length of {Length} seconds",$"Un tiempo posterior a la duración de la línea de tiempo ({Length} segundos)",$"时间晚于时间线长度 {Length} 秒",$"타임라인 길이 {Length}초보다 뒤의 시각"),T("length までの時刻にするか、length を長くする。","Use a time up to length, or make length longer.","Usa un tiempo dentro de length o alarga length.","请改为 length 以内的时间，或加长 length。","length까지의 시각으로 하거나 length를 늘리세요."),this.Problems);
                Right=false;
            }
            Before=Time;
            // null は「時間割が無い時の値」。寄せる値にだけ書ける。
            UiJsonNode?Value=null;
            if(!(Key.Items[1].Kind==JsonValueKind.Null&&End=="null")){
                Value=this.Reader.Value(Key.Items[1],Entry);
                Right&=Value is not null;
            }
            Result.Add((Time,Value));
        }
        if(!Right){return null;}
        var Last=Keys.Items[^1].Items[1];
        var IsBack=Last.ToJson()==End||(End!="null"&&Last.Number==End[0]-'0')||(Entry.Shape==UiLookShape.Pair&&Last.Items.Count==2&&Last.Items.All(static Item=>Item.Number==0f));
        if(!IsBack){
            this.Problems.Error(UiProblemKind.ClipEnd,Last.Location,T($"\"{Property}\" の最後の値 {UiShape.Shorten(Last)} では、終わった時に値が飛ぶ。",$"With the last value {UiShape.Shorten(Last)} of \"{Property}\", the value jumps when the animation ends.",$"Con el último valor {UiShape.Shorten(Last)} de \"{Property}\", el valor salta al terminar.",$"\"{Property}\" 的最后一个值为 {UiShape.Shorten(Last)}，结束时值会跳变。",$"\"{Property}\"의 마지막 값 {UiShape.Shorten(Last)}(으)로는 끝날 때 값이 튑니다."),T($"最後の値を {EndText} にする。",$"Set the last value to {EndText}.",$"Cambia el último valor a {EndText}.",$"请把最后一个值设为 {EndText}。",$"마지막 값을 {EndText}(으)로 하세요."));
            return null;
        }
        return Result;
    }

    /// <summary>
    /// 飾りに、描く物があるかを調べる。同じ名前の飾りの値は、ほかの鍵や土台に分けて書けるので、まとめた後に見る。
    /// </summary>
    private void CheckDecors(){
        this.CheckDecors([this.Scene]);
        CheckOrders(this.Scene.Values,this.Scene.Decors,this.Problems);
        foreach(var Kind in this.Rules.GroupBy(static Pair=>Pair.Key.Selector.Kind)){this.CheckDecors([.. Kind.Select(static Pair=>Pair.Value.Body)]);}
    }
    private void CheckDecors(UiLookValues[]Bodies){
        foreach(var Group in Bodies.SelectMany(static Body=>Body.Decors).GroupBy(static Pair=>Pair.Key)){
            var Path=Group.Key;
            UiLookValue?Find(string Name)=>Bodies.Select(Body=>Body.Values.GetValueOrDefault(Path+"."+Name)).FirstOrDefault(static Value=>Value is not null);
            var Place=Group.First().Value;
            var Children=Group.Select(static Pair=>Pair.Value.Children).FirstOrDefault(static Item=>Item is not null);
            var Points=Find("points");
            var Source=Find("source");
            if(Children is {}At&&Find("clip") is null){
                this.Problems.Error(UiProblemKind.MissingEntry,At,T("children は、切り抜きの中に入れる飾り。","children holds decorations to put inside the clip.","children contiene los adornos que van dentro del recorte.","children 是放在裁剪内部的装饰。","children은 잘라낸 곳 안에 넣는 장식입니다."),T("\"clip\": [[横, 縦], …] で、切り抜く形を書く。","Write the clip shape with \"clip\": [[horizontal, vertical], …].","Escribe la forma de recorte con \"clip\": [[horizontal, vertical], …].","请用 \"clip\": [[横, 纵], …] 写裁剪形状。","\"clip\": [[가로, 세로], …]로 잘라낼 모양을 쓰세요."));
            }
            if(Points is null&&Source is null&&Children is null){
                this.Problems.Error(UiProblemKind.MissingEntry,Place.Location,T($"飾り「{UiLookValues.NameOf(Path)}」に、描く物が無い。",$"Decoration \"{UiLookValues.NameOf(Path)}\" has nothing to draw.",$"El adorno \"{UiLookValues.NameOf(Path)}\" no tiene nada que dibujar.",$"装饰「{UiLookValues.NameOf(Path)}」没有要绘制的内容。",$"장식 \"{UiLookValues.NameOf(Path)}\"에 그릴 것이 없습니다."),T("\"points\"（多角形）か \"source\"（絵）を書く。","Write \"points\" (polygon) or \"source\" (image).","Escribe \"points\" (polígono) o \"source\" (imagen).","请写 \"points\"（多边形）或 \"source\"（图片）。","\"points\"(다각형)나 \"source\"(그림)를 쓰세요."));
                continue;
            }
            if(Points is null&&Find("jitter") is {}Jitter){
                this.Problems.Error(UiProblemKind.Misplaced,Jitter.Location,T("jitter は、多角形の角を揺らす。","jitter shakes the corners of a polygon.","jitter sacude los vértices de un polígono.","jitter 用于抖动多边形的顶点。","jitter는 다각형의 꼭짓점을 흔듭니다."),T("絵ではなく \"points\" の飾りに書く。","Write it on a decoration with \"points\", not an image.","Escríbelo en un adorno con \"points\", no en una imagen.","请写在带 \"points\" 的装饰上，而不是图片上。","그림이 아니라 \"points\" 장식에 쓰세요."));
            }
            var Frames=Bodies.SelectMany(static Body=>Body.Values).Where(Pair=>Pair.Key.StartsWith(Path+".frames.",StringComparison.Ordinal)).ToArray();
            if(Frames.Length==0){continue;}
            if(Source is null){
                this.Problems.Error(UiProblemKind.Misplaced,Frames[0].Value.Location,T("frames は、1 枚に並べた連番の絵の切り方。","frames tells how to cut a sprite sheet of frames.","frames indica cómo cortar una hoja de fotogramas.","frames 是把连续帧排在一张图上时的切分方式。","frames는 한 장에 나열한 연속 그림을 자르는 방법입니다."),T("多角形ではなく \"source\" の飾りに書く。","Write it on a decoration with \"source\", not a polygon.","Escríbelo en un adorno con \"source\", no en un polígono.","请写在带 \"source\" 的装饰上，而不是多边形上。","다각형이 아니라 \"source\" 장식에 쓰세요."));
            }
            foreach(var Name in (string[])["columns","count","rate"]){
                if(Find("frames."+Name) is null){this.Problems.Error(UiProblemKind.MissingEntry,Frames[0].Value.Location,T($"frames に \"{Name}\" が無い。",$"frames has no \"{Name}\".",$"frames no tiene \"{Name}\".",$"frames 中没有 \"{Name}\"。",$"frames에 \"{Name}\"이(가) 없습니다."),T($"\"{Name}\" を書く。要るのは columns（横の枚数）、count（全部の枚数）、rate（1 秒の枚数）。",$"Write \"{Name}\". Required: columns (frames across), count (total frames), rate (frames per second).",$"Escribe \"{Name}\". Se necesitan columns (fotogramas en horizontal), count (total) y rate (por segundo).",$"请写 \"{Name}\"。需要 columns（横向帧数）、count（总帧数）、rate（每秒帧数）。",$"\"{Name}\"을(를) 쓰세요. 필요한 것은 columns(가로 장수), count(전체 장수), rate(1초당 장수)입니다."));}
            }
        }
    }
    /// <summary>同じ入れ物の、同じ層の飾りは、順が全部違うか。書かなければ、層は <c>back</c>、順は 0。</summary>
    internal static void CheckOrders(IReadOnlyDictionary<string,UiLookValue>Values,IReadOnlyDictionary<string,UiDecorPlace>Decors,UiProblems Problems){
        var Seen=new Dictionary<(string Owner,string Layer,int Order),string>();
        foreach(var (Path,Place) in Decors.OrderBy(static Pair=>Pair.Value.Location.Line).ThenBy(static Pair=>Pair.Value.Location.Column)){
            var Layer="back";
            var Order=0;
            var Location=Place.Location;
            if(Values.TryGetValue(Path+".layer",out var WrittenLayer)){
                if(!WrittenLayer.IsValid){continue;}
                Layer=WrittenLayer.Json.Text;
            }
            if(Values.TryGetValue(Path+".order",out var WrittenOrder)){
                if(!WrittenOrder.IsValid){continue;}
                Order=int.Parse(WrittenOrder.Json.Text,CultureInfo.InvariantCulture);
                Location=WrittenOrder.Location;
            }
            if(!Seen.TryAdd((UiLookValues.OwnerOf(Path),Layer,Order),Path)){
                Problems.Error(UiProblemKind.DuplicateOrder,Location,T($"飾り「{UiLookValues.NameOf(Path)}」と「{UiLookValues.NameOf(Seen[(UiLookValues.OwnerOf(Path),Layer,Order)])}」の、描く順がどちらも {Order}。",$"Decorations \"{UiLookValues.NameOf(Path)}\" and \"{UiLookValues.NameOf(Seen[(UiLookValues.OwnerOf(Path),Layer,Order)])}\" have the same draw order {Order}.",$"Los adornos \"{UiLookValues.NameOf(Path)}\" y \"{UiLookValues.NameOf(Seen[(UiLookValues.OwnerOf(Path),Layer,Order)])}\" tienen el mismo orden de dibujo {Order}.",$"装饰「{UiLookValues.NameOf(Path)}」和「{UiLookValues.NameOf(Seen[(UiLookValues.OwnerOf(Path),Layer,Order)])}」的绘制顺序都是 {Order}。",$"장식 \"{UiLookValues.NameOf(Path)}\"와(과) \"{UiLookValues.NameOf(Seen[(UiLookValues.OwnerOf(Path),Layer,Order)])}\"의 그리는 순서가 모두 {Order}입니다."),T("\"order\" に、同じ層の中で違う整数を書く。大きいほど手前になる。","Write a different integer in \"order\" within the same layer. Larger numbers are in front.","Escribe en \"order\" un entero distinto dentro de la misma capa. Cuanto mayor, más delante.","请在 \"order\" 中写同一层内不同的整数。越大越靠前。","\"order\"에 같은 층 안에서 서로 다른 정수를 쓰세요. 클수록 앞쪽입니다."));
            }
        }
    }
}
