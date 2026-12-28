namespace CSharpGameEngine.Ui;
/// <summary>見た目ファイルの値の形。</summary>
internal enum UiLookShape:byte {
    /// <summary>項目の集まり。中の項目は <see cref="UiLookEntry.Members"/>。</summary>
    Group,
    /// <summary>名前を付けた飾りの集まり。</summary>
    Decors,
    /// <summary>入れ物の中だけに当てる鍵の集まり。</summary>
    Inside,
    Number,Integer,
    /// <summary>数か <c>"full"</c>。</summary>
    Length,
    /// <summary>数か、<c>[横, 縦]</c> か、<c>[左, 上, 右, 下]</c>。</summary>
    Padding,
    /// <summary><c>[横, 縦]</c>。</summary>
    Pair,
    Color,Font,Image,Word,Flag,Points,Parts,
}
[Flags]
internal enum UiLookRules:byte {
    None=0,
    /// <summary>並べる計算に使うので、状態の差には書けない。</summary>
    NoState=1,
    /// <summary>状態の差にだけ書ける。</summary>
    StateOnly=2,
    /// <summary>押せる場所が時間で動かないように、<c>every</c> を書けない。</summary>
    NoEvery=4,
    /// <summary>行ごとの並び <c>[0, 38, -14]</c> も書ける。</summary>
    PerRow=8,
    /// <summary><c>random</c>、<c>pick</c>、<c>cycle</c> を書けない。</summary>
    Fixed=16,
    /// <summary>へこみの無い多角形だけ。</summary>
    Convex=32,
    /// <summary>下限と同じ値は書けない。</summary>
    AboveLeast=64,
}
/// <summary>書ける項目 1 つ。</summary>
internal sealed record UiLookEntry(string Name,UiLookShape Shape,UiLookRules Rules=UiLookRules.None,float Least=float.NegativeInfinity,float Most=float.PositiveInfinity,string[]?Words=null,UiLookEntry[]?Members=null) {
    internal bool Is(UiLookRules Rule)=>(this.Rules&Rule)!=0;
}
/// <summary>見た目ファイルに書ける物の表。設計書「書ける値」と「部品の中」を写した物で、読み込みと検査はここだけを見る。</summary>
internal static class UiLookTable {
    internal const string Icon="icon",Label="label",Access="access",Shortcut="shortcut",Value="value",Help="help",Arrow="arrow",Bar="bar",Loss="loss";
    /// <summary>一覧の前と後ろに、送ると見える行がある時の印。</summary>
    internal const string Before="before",After="after";
    /// <summary>エンジンが絵を持つ印。見た目が <c>icons</c> で替えられる。</summary>
    internal static readonly string[]MadeIcons=["back","cursor",Arrow,Before,After];
    private const UiLookRules Layout=UiLookRules.NoState|UiLookRules.NoEvery;
    internal static readonly string[]Eases=["linear","smooth","in","out","step"];

    private static UiLookEntry Number(string Name,UiLookRules Rules=UiLookRules.None,float Least=float.NegativeInfinity,float Most=float.PositiveInfinity)=>new(Name,UiLookShape.Number,Rules,Least,Most);
    private static UiLookEntry Word(string Name,UiLookRules Rules,params string[]Words)=>new(Name,UiLookShape.Word,Rules,Words:Words);
    private static UiLookEntry Group(string Name,UiLookRules Rules,params UiLookEntry[]Members)=>new(Name,UiLookShape.Group,Rules,Members:Members);
    private static UiLookEntry Motion(UiLookRules Rules)=>Group("motion",Rules,Number("time",UiLookRules.Fixed,0f),Word("ease",UiLookRules.Fixed,Eases),Number("delay",UiLookRules.Fixed,0f),Number("each",UiLookRules.Fixed,0f));

    private static readonly UiLookEntry Fill=new("fill",UiLookShape.Color),Opacity=Number("opacity",UiLookRules.None,0f,1f),Face=Group("face",UiLookRules.None,new UiLookEntry("source",UiLookShape.Image),Number("slice",UiLookRules.Fixed,0f));
    private static readonly UiLookEntry Points=new("points",UiLookShape.Points),Source=new("source",UiLookShape.Image),Show=new("show",UiLookShape.Flag),Shift=new("shift",UiLookShape.Pair);
    private static readonly UiLookEntry Width=new("width",UiLookShape.Length,Layout,0f),Height=new("height",UiLookShape.Length,Layout,0f),Padding=new("padding",UiLookShape.Padding,Layout,0f),Grow=Number("grow",Layout|UiLookRules.Fixed,0f);
    private static readonly UiLookEntry Line=Group("line",UiLookRules.None,new UiLookEntry("color",UiLookShape.Color),Number("width",UiLookRules.None,0f));
    private static readonly UiLookEntry Place=Word("place",UiLookRules.NoState|UiLookRules.Fixed,"top-left","top","top-right","left","center","right","bottom-left","bottom","bottom-right");

    private static readonly UiLookEntry[]Letter=[new("font",UiLookShape.Font),Number("tilt"),Number("y"),Number("scale",UiLookRules.None,0f),Word("look",UiLookRules.None,"plain","box","inverted")];
    /// <summary>字の色と形。部品に書くと、中の字の部品の全部に効く。</summary>
    private static readonly UiLookEntry[]Letters=[
        new("font",UiLookShape.Font,UiLookRules.NoEvery),Number("size",UiLookRules.NoEvery|UiLookRules.AboveLeast,0f),Number("lineHeight",UiLookRules.NoEvery|UiLookRules.AboveLeast,0f),new("color",UiLookShape.Color),
        Group("outline",UiLookRules.None,new UiLookEntry("color",UiLookShape.Color),Number("width",UiLookRules.None,0f)),
    ];
    private static readonly UiLookEntry[]TextOnly=[Number("spacing",UiLookRules.NoEvery),Group("letters",UiLookRules.None,[.. Letter,Motion(UiLookRules.None)])];
    private static readonly UiLookEntry[]Moved=[Number("x",UiLookRules.PerRow),Number("y",UiLookRules.PerRow),Number("tilt",UiLookRules.PerRow),Number("scale",UiLookRules.PerRow,0f)];
    /// <summary>部品の置き方。押せる場所を決めるので、<c>every</c> を書けない。</summary>
    private static readonly UiLookEntry[]Placed=[.. Moved.Select(static Entry=>Entry with { Rules=Entry.Rules|UiLookRules.NoEvery })];
    private static readonly UiLookEntry[]Surface=[Fill,Line,Face,Opacity,Shift with { Rules=UiLookRules.StateOnly }];

    private static readonly UiLookEntry[]Closed=[Fill,Points,Opacity,Shift,Number("tilt"),Number("scale",UiLookRules.None,0f)];
    /// <summary>メニューごとに変えられる、画面全体の飾りの値。</summary>
    internal static readonly UiLookEntry[]View=[
        Points,Source,Fill,Opacity,Shift,Number("tilt"),Number("scale",UiLookRules.None,0f),
        Group("frames",UiLookRules.None,new UiLookEntry("columns",UiLookShape.Integer,UiLookRules.Fixed,1f),new UiLookEntry("count",UiLookShape.Integer,UiLookRules.Fixed,1f),Number("rate",UiLookRules.Fixed|UiLookRules.AboveLeast,0f),new UiLookEntry("loop",UiLookShape.Flag)),
        new("clip",UiLookShape.Points,UiLookRules.Convex),Number("jitter"),Motion(UiLookRules.None),
    ];
    /// <summary>飾りの中に入れた飾り。</summary>
    internal static readonly UiLookEntry[]Child=[.. View,new("order",UiLookShape.Integer,UiLookRules.Fixed),new("children",UiLookShape.Decors),Group("closed",UiLookRules.None,Closed)];
    internal static readonly UiLookEntry[]Decor=[.. Child,Word("layer",UiLookRules.Fixed,"back","front")];
    internal static readonly UiLookEntry[]Scene=[.. Decor,Place];
    internal static readonly UiLookEntry[]WordLetter=Letter;
    internal static readonly UiLookEntry Backdrop=Group("backdrop",UiLookRules.None,Number("saturation",UiLookRules.Fixed,0f),new UiLookEntry("tint",UiLookShape.Color,UiLookRules.Fixed),Number("opacity",UiLookRules.Fixed,0f,1f));

    private static readonly UiLookEntry[]Box=[Place,Width,Height,Padding,Grow,.. Placed,.. Surface,Points,Motion(UiLookRules.StateOnly),new("decor",UiLookShape.Decors)];
    private static readonly UiLookEntry[]Row=[Number("gap",Layout,0f),Word("align",UiLookRules.NoState|UiLookRules.Fixed,"start","center","end","stretch")];
    private static readonly UiLookEntry[]List=[.. Row,Word("layout",UiLookRules.NoState|UiLookRules.Fixed,"row","column")];
    private static readonly UiLookEntry Rows=new("rows",UiLookShape.Integer,UiLookRules.NoState|UiLookRules.Fixed,1f),Inside=new("inside",UiLookShape.Inside);
    private static readonly UiLookEntry[]PartBox=[Width,Height,Padding,Grow,.. Moved,.. Surface,Show,Motion(UiLookRules.StateOnly)];

    private static UiLookEntry Part(string Name)=>Name switch {
        Icon or Arrow=>Group(Name,UiLookRules.None,PartBox),
        Bar=>Group(Name,UiLookRules.None,Fill,Face,Width,Height,Motion(UiLookRules.None)),
        Loss=>Group(Name,UiLookRules.None,Fill,Face,Height,Motion(UiLookRules.None)),
        _=>Group(Name,UiLookRules.None,[.. PartBox,.. Letters,.. TextOnly]),
    };
    private static UiLookEntry[]WithParts(params string[]Names)=>[.. Box,.. Row,.. Letters,new("parts",UiLookShape.Parts,UiLookRules.Fixed,Words:[.. Names.Where(static Name=>Name!=Loss)]),.. Names.Select(Part)];

    internal static readonly Dictionary<UiKind,UiLookEntry[]>Kinds=new() {
        [UiKind.Screen]=[.. Box,.. List,Rows],
        [UiKind.Menu]=[.. Box,.. List,Rows,Word("submenu",UiLookRules.NoState|UiLookRules.Fixed,"below","beside","over","replace"),Inside],
        [UiKind.Item]=WithParts(Icon,Label,Access,Shortcut,Value,Help,Arrow),
        [UiKind.Toggle]=WithParts(Icon,Label,Access,Value,Help),
        [UiKind.Slider]=WithParts(Icon,Label,Access,Bar,Value,Help),
        [UiKind.Group]=[.. Box,.. List,Show,Inside],
        [UiKind.Text]=[.. Box,.. Letters,.. TextOnly,Show],
        [UiKind.Value]=[.. WithParts(Label,Value),Show],
        [UiKind.Gauge]=[.. WithParts(Label,Bar,Value,Loss),Show,Number("low",UiLookRules.NoState|UiLookRules.Fixed,0f,1f)],
        [UiKind.Image]=[.. Box,Show],
        [UiKind.Title]=[.. Box,.. Letters,.. TextOnly,Show],
        [UiKind.HelpLine]=[.. Box,.. Letters,.. TextOnly,Show],
        [UiKind.Back]=[.. Box,.. Letters,.. TextOnly,Show],
        [UiKind.Cursor]=[Width,Height,.. Placed,.. Surface,Show,Motion(UiLookRules.None),new("decor",UiLookShape.Decors)],
    };
    /// <summary>書かなければ出す、中の部品。</summary>
    internal static readonly string[]DefaultParts=[Label,Bar,Value];
    /// <summary>時間割で動かせる値。</summary>
    internal static readonly string[]TrackValues=["shift","tilt","scale","opacity","color","fill","points"];
    /// <summary>項目の集まりと、間違いの文に出す場所の名前。</summary>
    internal static readonly (string Where,UiLookEntry[]Members)[]Places=[.. Kinds.Select(static Pair=>(UiNames.Of(Pair.Key),Pair.Value)),("scene",Scene),("decor",Decor),("views",View)];
    /// <summary>見え方の言葉の全部。</summary>
    internal static IEnumerable<string>Words=>Places.SelectMany(static Where=>Where.Members).Select(static Entry=>Entry.Name).Distinct();

    /// <summary>その種類に付く状態。</summary>
    internal static UiStates StatesOf(UiKind Kind)=>UiStates.Closed|(Kind switch {
        UiKind.Menu=>UiStates.Open,
        UiKind.Item=>UiStates.Open|UiStates.Hover|UiStates.Selected|UiStates.Pressed|UiStates.Disabled,
        UiKind.Toggle=>UiStates.On|UiStates.Hover|UiStates.Selected|UiStates.Pressed|UiStates.Disabled,
        UiKind.Slider or UiKind.Text=>UiStates.Hover|UiStates.Selected|UiStates.Pressed|UiStates.Disabled,
        UiKind.Gauge=>UiStates.Low,
        UiKind.Back=>UiStates.Hover|UiStates.Pressed,
        _=>UiStates.None,
    });
    /// <summary>その種類で起きる、時間割のきっかけ。</summary>
    internal static string[]TriggersOf(UiKind Kind)=>Kind switch {
        UiKind.Item=>["opened","closed","hover","pressed","selected","activated","changed"],
        UiKind.Toggle=>["opened","closed","hover","pressed","selected","activated","changed"],
        UiKind.Text=>["opened","closed","hover","pressed","selected","activated"],
        UiKind.Slider=>["opened","closed","hover","pressed","selected","changed"],
        UiKind.Value or UiKind.Gauge=>["opened","closed","changed"],
        UiKind.Back=>["opened","closed","hover","pressed","activated"],
        _=>["opened","closed"],
    };
    /// <summary>中の部品のうち、字を出す物。字が部品に直接付く種類では空。</summary>
    internal static IEnumerable<string>TextParts(UiKind Kind)=>PartsOf(Kind).Where(static Name=>Name is not (Icon or Arrow or Bar or Loss));
    /// <summary>並べられる中の部品。</summary>
    internal static string[]PartsOf(UiKind Kind)=>Find(Kinds.GetValueOrDefault(Kind,[]),"parts")?.Words??[];
    internal static UiLookEntry?Find(UiLookEntry[]Members,string Name)=>Array.Find(Members,Entry=>Entry.Name==Name);
}
