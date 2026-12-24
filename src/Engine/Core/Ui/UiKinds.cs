namespace CSharpGameEngine.Ui;
/// <summary>部品の種類。<see cref="Title"/> から後は、エンジンが作る部品。</summary>
public enum UiKind:byte {
    /// <summary>書き間違いで、種類が分からない部品。</summary>
    Unknown,
    Screen,Menu,Item,Toggle,Slider,Group,Text,Value,Gauge,Image,
    Title,HelpLine,Back,Cursor,
}
/// <summary>見た目を変える状態。値が大きいほど、重ねる時に強い。</summary>
[Flags]
public enum UiStates:byte {
    None=0,Low=1,On=2,Open=4,Hover=8,Selected=16,Pressed=32,Disabled=64,Closed=128,
}
/// <summary>種類と状態の名前。どちらもファイルには、先頭を小文字にして書く。</summary>
internal static class UiNames {
    /// <summary>画面ファイルに書ける種類。</summary>
    internal static readonly string[]ScreenKinds=[.. Enum.GetValues<UiKind>().Where(static Kind=>Kind is >UiKind.Unknown and <UiKind.Title).Select(Of)];
    /// <summary>見た目ファイルの鍵に書ける種類。</summary>
    internal static readonly string[]LookKinds=[.. Enum.GetValues<UiKind>().Where(static Kind=>Kind!=UiKind.Unknown).Select(Of)];
    internal static readonly UiStates[]States=[.. Enum.GetValues<UiStates>().Where(static State=>State!=UiStates.None)];
    internal static string Of(UiKind Kind)=>Lower(Kind.ToString());
    internal static string Of(UiStates State)=>Lower(State.ToString());
    internal static UiKind Kind(string Word)=>Enum.GetValues<UiKind>().FirstOrDefault(Kind=>Kind!=UiKind.Unknown&&Of(Kind)==Word);
    /// <summary>名前に使えない字。選び方（<c>種類#名前:状態</c>）と、階層の区切り（<c>/</c>）に使うため。</summary>
    internal static bool IsUsableName(string Name)=>Name.Length>0&&Name==Name.Trim()&&Name.IndexOfAny(['/',':','#','@'])<0&&!Name.Any(char.IsControl);
    private static string Lower(string Name)=>char.ToLowerInvariant(Name[0])+Name[1..];
}
/// <summary>書き間違いに近い言葉を探す。</summary>
internal static class UiWords {
    private const int MostShown=20;
    /// <summary>ほかの道具で使う言葉と、ここでの言葉。綴りが遠いので、表で持つ。</summary>
    private static readonly Dictionary<string,string>Synonyms=new(StringComparer.OrdinalIgnoreCase) {
        ["button"]="item",["checkbox"]="toggle",["label"]="text",["bar"]="gauge",["img"]="image",["picture"]="image",["list"]="menu",["panel"]="group",
        ["background"]="fill",["background-color"]="fill",["backgroundColor"]="fill",["border"]="line",["stroke"]="outline",["fontSize"]="size",["font-size"]="size",
        ["letterSpacing"]="spacing",["letter-spacing"]="spacing",["margin"]="gap",["rotation"]="tilt",["rotate"]="tilt",["angle"]="tilt",["direction"]="layout",
        ["position"]="place",["anchor"]="place",["offset"]="shift",["alpha"]="opacity",["visible"]="show",["horizontal"]="row",["vertical"]="column",
        ["title"]="text",["caption"]="text",["onClick"]="action",["click"]="action",["event"]="action",["hotkey"]="access",["shortcut"]="access",
        ["focus"]="selected",["focused"]="selected",["active"]="pressed",["checked"]="on",["duration"]="time",["easing"]="ease",["polygon"]="points",
    };
    /// <summary>直し方の文。近い言葉があればそれを、無ければ使える言葉を全部書く。</summary>
    internal static string Fix(string Word,IEnumerable<string>Known){
        var Words=Known.Distinct().ToArray();
        if(Near(Word,Words) is { }Found){ return $"\"{Found}\" と書く。"; }
        if(Words.Length==0){ return "使える名前は、まだ 1 つも無い。"; }
        // 名前の多い画面でも読める長さに切る。似ている順に出すので、狙いの名前は先に来る。
        var Shown=Words.AsEnumerable();
        var Rest="";
        if(Words.Length>MostShown){
            Shown=Words.OrderBy(Candidate=>Distance(Word,Candidate)).Take(MostShown);
            Rest=$" など {Words.Length} 個";
        }
        return $"使えるのは {string.Join("、",Shown.Select(static Item=>$"\"{Item}\""))}{Rest}。";
    }
    internal static string?Near(string Word,IReadOnlyCollection<string>Known){
        if(Synonyms.TryGetValue(Word,out var Same)&&Known.Contains(Same)){ return Same; }
        string?Best=null;
        var Least=int.MaxValue;
        foreach(var Candidate in Known){
            var Far=Distance(Word.ToLowerInvariant(),Candidate.ToLowerInvariant());
            // 3 字に 1 字までの違いを「近い」とする。2 字までの言葉は、1 字違うだけで別の言葉なので、近いとはしない。
            if(Far<=Math.Max(Word.Length,Candidate.Length)/3&&Math.Min(Word.Length,Candidate.Length)>2&&Far<Least){
                Least=Far;
                Best=Candidate;
            }
        }
        return Best;
    }
    /// <summary>1 字の追加、削除、置き換え、隣との入れ替えを 1 と数えた、2 つの言葉の遠さ。</summary>
    private static int Distance(string Left,string Right){
        var Table=new int[Left.Length+1,Right.Length+1];
        for(var Row=0;Row<=Left.Length;Row++){ Table[Row,0]=Row; }
        for(var Column=0;Column<=Right.Length;Column++){ Table[0,Column]=Column; }
        for(var Row=1;Row<=Left.Length;Row++){
            for(var Column=1;Column<=Right.Length;Column++){
                var Change=1;
                if(Left[Row-1]==Right[Column-1]){ Change=0; }
                var Least=Math.Min(Math.Min(Table[Row-1,Column],Table[Row,Column-1])+1,Table[Row-1,Column-1]+Change);
                if(Row>1&&Column>1&&Left[Row-1]==Right[Column-2]&&Left[Row-2]==Right[Column-1]){ Least=Math.Min(Least,Table[Row-2,Column-2]+1); }
                Table[Row,Column]=Least;
            }
        }
        return Table[Left.Length,Right.Length];
    }
}
