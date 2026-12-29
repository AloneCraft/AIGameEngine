using System.Text.Json;
using CSharpGameEngine.Core;
namespace CSharpGameEngine.Ui;
/// <summary>飾りの場所。<paramref name="Children"/> は、中に飾りを入れていれば、その項目の場所。</summary>
internal readonly record struct UiDecorPlace(SourceLocation Location,SourceLocation?Children);
/// <summary>鍵 1 つの中身を、値までの道と値の組に平らにした物。</summary>
internal sealed class UiLookValues {
    internal readonly Dictionary<string,UiLookValue>Values=new(StringComparer.Ordinal);
    /// <summary>飾りまでの道と、その場所。</summary>
    internal readonly Dictionary<string,UiDecorPlace>Decors=new(StringComparer.Ordinal);
    /// <summary>同じ道の値は <paramref name="Stronger"/> で置き換える。</summary>
    internal void Merge(UiLookValues Stronger){
        foreach(var (Path,Value) in Stronger.Values){ this.Values[Path]=Value; }
        foreach(var (Path,Place) in Stronger.Decors){
            var Children=Place.Children;
            if(Children is null&&this.Decors.TryGetValue(Path,out var Before)){ Children=Before.Children; }
            this.Decors[Path]=new(Place.Location,Children);
        }
    }
    /// <summary>飾りの名前。道の最後の部分。</summary>
    internal static string NameOf(string Path)=>Path[(Path.LastIndexOf('.')+1)..];
    /// <summary>この飾りを直接入れている飾りの道。一番外側なら空。</summary>
    internal static string OwnerOf(string Path){
        const string Between=".children.";
        var At=Path.LastIndexOf(Between,StringComparison.Ordinal);
        if(At<0){ return ""; }
        return Path[..At];
    }
}
/// <summary>見た目ファイルの値を、<see cref="UiLookTable"/> に従って調べる。<c>$名前</c> は、ここで値に直す。</summary>
/// <param name="Names"><c>values</c> の名前と値。書き間違いのある値は <see langword="null"/>。</param>
internal sealed class UiLookReader(IReadOnlyDictionary<string,UiJsonNode?>Names,UiProblems Problems) {
    private const string EveryOpen="open";
    /// <summary>使っている素材の道。名前を付けてあれば、その名前を決めた所の物。</summary>
    internal readonly HashSet<UiJsonNode>Files=[];

    /// <summary>項目の集まりを読む。</summary>
    /// <param name="Where">間違いの文に出す、書いてある所の名前。</param>
    /// <param name="Selector">鍵に状態が付くかで、書ける物が変わる。<c>rules</c> の外では <see langword="null"/>。</param>
    internal void Read(UiJsonNode Json,UiLookEntry[]Members,string Where,string Prefix,UiSelector?Selector,UiLookValues Into){
        if(!UiShape.IsObject(Json,Problems)){ return; }
        foreach(var Member in Json.Members){
            if(UiLookTable.Find(Members,Member.Name) is not { }Entry){
                this.Unknown(Member,Members,Where);
                continue;
            }
            if(Selector is { }Key&&!this.IsRightState(Member,Entry,Key)){ continue; }
            var Path=Prefix+Member.Name;
            switch(Entry.Shape){
                case UiLookShape.Inside:break;
                case UiLookShape.Group:this.Read(Member.Value,Entry.Members!,$"{Where} の {Member.Name}",Path+".",Selector,Into);break;
                case UiLookShape.Decors:
                    if(Member.Name=="children"){ this.ReadDecors(Member.Value,UiLookTable.Child,"children",Path+".",Into); }
                    else { this.ReadDecors(Member.Value,UiLookTable.Decor,"decor",Path+".",Into); }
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
        if(!UiShape.IsObject(Json,Problems)){ return; }
        foreach(var Member in Json.Members){
            var Name=Member.Name;
            if(!UiNames.IsUsableName(Name)||Name.Contains('.')){
                Problems.Error(UiProblemKind.WrongValue,Member.Location,$"飾りの名前「{Name}」に使えない字がある。","1 字以上の字を書く。.、/、:、#、@ と、前後の空白は使えない。時間割が \"decor.名前\" で指すため。");
                Name=Name.Replace('.','_');
            }
            SourceLocation?Children=null;
            foreach(var Inner in Member.Value.Members){
                if(Inner.Name=="children"){ Children=Inner.Location; }
            }
            Into.Decors[Prefix+Name]=new(Member.Location,Children);
            if(Member.Value.Find("points") is not null&&Member.Value.Find("source") is { }Source){
                Problems.Error(UiProblemKind.WrongValue,Source.Location,$"飾り「{Name}」に、points と source の両方がある。","どちらか 1 つにする。重ねたい時は、飾りを 2 つに分けて order を付ける。");
            }
            this.Read(Member.Value,Members,Where,Prefix+Name+".",null,Into);
        }
    }

    private bool IsRightState(UiJsonMember Member,UiLookEntry Entry,UiSelector Key){
        if(Key.State!=UiStates.None&&(Entry.Is(UiLookRules.NoState)||Entry.Shape==UiLookShape.Inside)){
            var Move=$"状態の無い鍵 \"{Key with { State=UiStates.None }}\" に書く。";
            if(Member.Name is not ("low" or "inside")){ Move+="動きの途中で、並びと押せる場所を変えないため。"; }
            Problems.Error(UiProblemKind.WrongState,Member.Location,$"\"{Member.Name}\" は、状態の付いた鍵には書けない。",Move);
            return false;
        }
        if(Key.State==UiStates.None&&Entry.Is(UiLookRules.StateOnly)){
            var Fix=$"\"{UiNames.Of(Key.Kind)}:closed\" のような、状態の付いた鍵に書く。";
            if(Entry.Shape==UiLookShape.Pair){ Fix+="いつもずらしておくなら \"x\" と \"y\" を使う。"; }
            Problems.Error(UiProblemKind.WrongState,Member.Location,$"\"{Member.Name}\" は、状態の無い鍵には書けない。",Fix);
            return false;
        }
        return true;
    }

    private void Unknown(UiJsonMember Member,UiLookEntry[]Members,string Where){
        var Known=UiLookTable.Places.Where(Place=>UiLookTable.Find(Place.Members,Member.Name) is not null).Select(static Place=>Place.Where).ToArray();
        // 部品に書いた物が、中の部品にだけ書ける物なら、その場所を教える。
        var Inner=Array.Find(Members,Entry=>Entry.Members is { }Own&&UiLookTable.Find(Own,Member.Name) is not null);
        var Fix="";
        if(Member.Name=="show"){ Fix="この項目を消す。押せる種類と、それを入れる物は隠せない。使えなくするのは、画面ファイルの enabled と visible。"; }
        else if(Inner is not null){ Fix=$"\"{Inner.Name}\" の中に書く。"; }
        else if(ReferenceEquals(Members,UiLookTable.Child)&&Known.Length>0){ Fix="一番外側の飾りに書く。中の飾りは、入れた飾りの場所と層に従う。"; }
        else if(Known.Length>0){ Fix=$"書けるのは {string.Join("、",Known)}。"; }
        if(Fix.Length>0){ Problems.Error(UiProblemKind.Misplaced,Member.Location,$"\"{Member.Name}\" は {Where} には書けない。",Fix); }
        else { this.UnknownWord(Member.Location,Member.Name,$"{Where} の知らない項目",Members.Select(static Entry=>Entry.Name)); }
    }
    internal void UnknownWord(SourceLocation Location,string Word,string What,IEnumerable<string>Known)=>Problems.Error(UiProblemKind.UnknownWord,Location,$"{What} \"{Word}\"。",UiWords.Fix(Word,Known));

    /// <summary>値を調べ、<c>$名前</c> を直した物を返す。書き間違いなら <see langword="null"/>。</summary>
    internal UiJsonNode?Value(UiJsonNode Json,UiLookEntry Entry){
        switch(Entry.Shape){
            case UiLookShape.Points:return this.Points(Json,Entry);
            case UiLookShape.Parts:return this.Parts(Json,Entry);
            case UiLookShape.Pair:return this.Items(Json,Entry with { Shape=UiLookShape.Number });
            case UiLookShape.Padding when Json.Kind==JsonValueKind.Array:return this.Items(Json,Entry with { Shape=UiLookShape.Number },true);
            case UiLookShape.Number when Json.Kind==JsonValueKind.Array&&Entry.Is(UiLookRules.PerRow):{
                if(Json.Items.Count>0){ return this.All(Json,Item=>this.One(Item,Entry)); }
                UiShape.Wrong(Json,"行ごとの並びが空","[0, 38, -14] のように、数を 1 つ以上書く。",Problems);
                return null;
            }
            default:return this.One(Json,Entry);
        }
    }
    /// <summary><c>[横, 縦]</c>。余白は <c>[左, 上, 右, 下]</c> も書ける。</summary>
    private UiJsonNode?Items(UiJsonNode Json,UiLookEntry Entry,bool HasFour=false){
        if(Json.Kind==JsonValueKind.Array&&(Json.Items.Count==2||(HasFour&&Json.Items.Count==4))){ return this.All(Json,Item=>this.One(Item,Entry)); }
        var Fix="[横, 縦] の 2 つの数を書く。";
        if(HasFour){ Fix="[横, 縦] か [左, 上, 右, 下] の数を書く。"; }
        UiShape.Wrong(Json,$"\"{Entry.Name}\" の値の形が違う",Fix,Problems);
        return null;
    }
    private UiJsonNode?All(UiJsonNode Json,Func<UiJsonNode,UiJsonNode?>Check){
        var Items=Json.Items.Select(Check).ToArray();
        if(Array.TrueForAll(Items,static Item=>Item is not null)){ return new(Json.Kind,Json.Location,Items:Items!); }
        return null;
    }
    private UiJsonNode?One(UiJsonNode Json,UiLookEntry Entry){
        if(Json.Kind==JsonValueKind.Object&&!Entry.Is(UiLookRules.Fixed)&&Entry.Shape is not (UiLookShape.Flag or UiLookShape.Integer)){ return this.Changing(Json,Entry); }
        return this.Fixed(Json,Entry);
    }

    private static string RangeOf(UiLookEntry Entry){
        var What="数";
        if(Entry.Shape==UiLookShape.Integer){ What="整数"; }
        if(float.IsFinite(Entry.Most)){ return $"{Entry.Least} から {Entry.Most} の{What}"; }
        if(Entry.Is(UiLookRules.AboveLeast)){ return $"{Entry.Least} より大きい{What}"; }
        if(float.IsFinite(Entry.Least)){ return $"{Entry.Least} 以上の{What}"; }
        return What;
    }
    private static bool IsInRange(float Number,UiLookEntry Entry)=>float.IsFinite(Number)&&Number>=Entry.Least&&Number<=Entry.Most&&(!Entry.Is(UiLookRules.AboveLeast)||Number>Entry.Least);

    /// <summary>乱数でない、1 つの値。</summary>
    private UiJsonNode?Fixed(UiJsonNode Json,UiLookEntry Entry){
        var Written=Json;
        if(Json.Kind==JsonValueKind.String&&Json.Text.StartsWith('$')){
            if(!Names.TryGetValue(Json.Text[1..],out var Named)){
                Problems.Error(UiProblemKind.UnknownName,Json.Location,$"values に「{Json.Text[1..]}」が無い。",UiWords.Fix(Json.Text,Names.Keys.Select(static Name=>"$"+Name)));
                return null;
            }
            if(Named is null){ return null; }
            Written=Named;
            Json=new(Named.Kind,Json.Location,Named.Text);
        }
        var What=$"\"{Entry.Name}\" の値が違う";
        switch(Entry.Shape){
            case UiLookShape.Color:
                if(IsColor(Json)){ return Json; }
                UiShape.Wrong(Json,What,ColorFix,Problems);
                return null;
            case UiLookShape.Font:
                if(!UiShape.IsPath(Json,[Fonts],true,Problems)){ return null; }
                this.Files.Add(Written);
                return Json;
            case UiLookShape.Image:
                if(!UiShape.IsPath(Json,UiShape.Images,false,Problems)){ return null; }
                this.Files.Add(Written);
                return Json;
            case UiLookShape.Flag:
                if(UiShape.IsFlag(Json)){ return Json; }
                UiShape.Wrong(Json,What,"true か false を書く。",Problems);
                return null;
            case UiLookShape.Word:
                if(Json.Kind==JsonValueKind.String){
                    if(Entry.Words!.Contains(Json.Text)){ return Json; }
                    this.UnknownWord(Json.Location,Json.Text,$"{Entry.Name} の知らない値",Entry.Words!);
                }else{
                    UiShape.Wrong(Json,What,$"使えるのは {string.Join("、",Entry.Words!)}。",Problems);
                }
                return null;
            case UiLookShape.Length when Json is { Kind:JsonValueKind.String,Text:"full" }:return Json;
        }
        if(IsInRange(Json.Number,Entry)&&(Entry.Shape!=UiLookShape.Integer||int.TryParse(Json.Text,out _))){ return Json; }
        var Fix=RangeOf(Entry);
        if(Entry.Shape==UiLookShape.Length){ Fix+="か、\"full\" "; }
        if(Entry.Shape==UiLookShape.Padding){ Fix+="か、[横, 縦] か、[左, 上, 右, 下] "; }
        UiShape.Wrong(Json,What,Fix+"を書く。",Problems);
        return null;
    }
    internal const string Fonts=".cgefont";
    internal const string ColorFix="\"#RRGGBB\" か \"#RRGGBBAA\" と書く。例：\"#E60012\"。";
    internal static bool IsColor(UiJsonNode Json)=>Json.Kind==JsonValueKind.String&&Json.Text.Length is 7 or 9&&Json.Text[0]=='#'&&Json.Text.Skip(1).All(char.IsAsciiHexDigit);

    /// <summary><c>random</c>、<c>pick</c>、<c>cycle</c>。</summary>
    private UiJsonNode?Changing(UiJsonNode Json,UiLookEntry Entry){
        const string Example="{ \"random\": [-9, 9] }、{ \"pick\": [ … ] }、{ \"cycle\": [ … ], \"every\": 0.5 } のどれか 1 つの形で書く。";
        var Right=true;
        foreach(var Member in Json.Members.Where(static Member=>Member.Name is not ("random" or "pick" or "cycle" or "every"))){
            this.UnknownWord(Member.Location,Member.Name,"乱数の知らない項目",["random","pick","cycle","every"]);
            Right=false;
        }
        var Ways=Json.Members.Where(static Member=>Member.Name is "random" or "pick" or "cycle").ToArray();
        if(Ways.Length!=1){
            if(Right){ UiShape.Wrong(Json,$"\"{Entry.Name}\" の値の形が違う",Example,Problems); }
            return null;
        }
        var Way=Ways[0];
        var Values=this.Candidates(Way,Entry);
        var Every=Json.Find("every");
        if(Entry.Is(UiLookRules.NoEvery)&&(Every is not null||Way.Name=="cycle")){
            var Fix="every を消す。";
            if(Way.Name=="cycle"){ Fix+="cycle は pick に替える。"; }
            Problems.Error(UiProblemKind.WrongEvery,(Every??Way.Value).Location,$"\"{Entry.Name}\" を時間で変えると、並びか押せる場所が動く。",Fix+"揺らすなら、decor、letters、時間割を使う。");
            return null;
        }
        if(Every is null&&Way.Name=="cycle"){
            Problems.Error(UiProblemKind.MissingEntry,Way.Location,"cycle は、いつ次へ進むかが要る。","\"every\": 秒数 も書く。");
            return null;
        }
        if(Every is not null&&!(Every.Kind==JsonValueKind.String&&Every.Text==EveryOpen)&&!(UiShape.IsNumber(Every)&&Every.Number>0f)){
            UiShape.Wrong(Every,"いつ引き直すかの書き方が違う",$"0 より大きい秒数か、\"{EveryOpen}\" を書く。引き直さないなら every を消す。",Problems);
            return null;
        }
        if(!Right||Values is null){ return null; }
        return new(JsonValueKind.Object,Json.Location,Members:[.. Json.Members.Select(Member=>{
            if(Member==Way){ return Member with { Value=Values }; }
            return Member;
        })]);
    }
    private UiJsonNode?Candidates(UiJsonMember Way,UiLookEntry Entry){
        var Json=Way.Value;
        if(Way.Name=="random"){
            if(Entry.Shape is not (UiLookShape.Number or UiLookShape.Length or UiLookShape.Padding)){
                UiShape.Wrong(Json,$"\"{Entry.Name}\" は数ではないので、範囲から選べない","\"pick\": [ … ] で候補から選ぶ。",Problems);
                return null;
            }
            if(Json.Kind==JsonValueKind.Array&&Json.Items.Count==2&&this.All(Json,Item=>this.Fixed(Item,Entry with { Shape=UiLookShape.Number })) is { }Range){
                if(Range.Items[0].Number<=Range.Items[1].Number){ return Range; }
            }else if(Json.Kind==JsonValueKind.Array&&Json.Items.Count==2){
                return null;
            }
            UiShape.Wrong(Json,"乱数の範囲の書き方が違う","[小さい方, 大きい方] の順に、2 つの数を書く。",Problems);
            return null;
        }
        if(Json.Kind==JsonValueKind.Array&&Json.Items.Count>0){ return this.All(Json,Item=>this.Fixed(Item,Entry)); }
        UiShape.Wrong(Json,"候補の書き方が違う","[ ] の中に、候補を 1 つ以上書く。",Problems);
        return null;
    }

    private UiJsonNode?Points(UiJsonNode Json,UiLookEntry Entry){
        if(Json.Kind!=JsonValueKind.Array||Json.Items.Count<3){
            UiShape.Wrong(Json,$"\"{Entry.Name}\" は多角形","[[0, 0], [1, 0], [0, 1]] のように、[横, 縦] の点を 3 つ以上書く。",Problems);
            return null;
        }
        // 点の多い形では行が離れるので、壊れている点か数そのものの場所を指す。
        var Broken=new List<UiJsonNode>();
        foreach(var Point in Json.Items){
            if(Point.Kind!=JsonValueKind.Array||Point.Items.Count!=2){ Broken.Add(Point); }
            else { Broken.AddRange(Point.Items.Where(static Number=>!UiShape.IsNumber(Number))); }
        }
        foreach(var Item in Broken){ UiShape.Wrong(Item,$"\"{Entry.Name}\" の点の書き方が違う","点は、2 つの数で [横, 縦] と書く。",Problems); }
        if(Broken.Count>0){ return null; }
        if(!Entry.Is(UiLookRules.Convex)||IsConvex(Json.Items)){ return Json; }
        UiShape.Wrong(Json,"切り抜く形にへこみがあるか、線が交わっている","へこみの無い形にする。複雑な形は、切り抜きを 2 つの飾りに分ける。",Problems);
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
            if(Cross*Turn<0f){ return false; }
            if(Cross!=0f){ Turn=Cross; }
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
            if(Item.Kind==JsonValueKind.Array&&!Nested){ return Item.Items.Select(Inner=>Check(Inner,true)).ToArray().All(static Right=>Right); }
            if(Item.Kind!=JsonValueKind.String){
                UiShape.Wrong(Item,"parts の並びの形が違う","並びの中の並びは 2 段までにし、部品の名前を書く。例：[\"icon\", [\"label\", \"help\"], \"value\"]。",Problems);
                return false;
            }
            if(Item.Text==UiLookTable.Loss&&Entry.Words!.Contains(UiLookTable.Bar)){
                UiShape.Wrong(Item,"loss は並べる部品ではない","parts には書かず、\"loss\": { … } の指定だけを書く。bar と同じ場所に出る。",Problems);
                return false;
            }
            if(!Entry.Words!.Contains(Item.Text)){
                this.UnknownWord(Item.Location,Item.Text,"知らない中の部品",Entry.Words!);
                return false;
            }
            if(Seen.Add(Item.Text)){ return true; }
            UiShape.Wrong(Item,"同じ中の部品が 2 回ある","1 回だけ書く。",Problems);
            return false;
        }
        if(Json.Kind==JsonValueKind.Array&&Json.Items.Count>0){
            if(Json.Items.Select(Item=>Check(Item,false)).ToArray().All(static Right=>Right)){ return Json; }
            return null;
        }
        UiShape.Wrong(Json,"parts は、出す部品の並び","[\"label\"] のように、1 つ以上の名前を書く。",Problems);
        return null;
    }
    /// <summary>並びの中の名前を、中の並びも合わせて全部返す。</summary>
    internal static IEnumerable<string>NamesIn(UiJsonNode Parts)=>Parts.Items.SelectMany(static Item=>{
        if(Item.Kind==JsonValueKind.Array){ return NamesIn(Item); }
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
        if(State is null||Selector.Kind==UiKind.Unknown){ return Right; }
        var Known=UiNames.States.Where(Item=>UiNames.Of(Item)==State).ToArray();
        if(Known.Length==0){
            var Usable=UiLookTable.StatesOf(Selector.Kind);
            this.UnknownWord(Location,State,"知らない状態",UiNames.States.Where(Item=>(Usable&Item)!=0).Select(UiNames.Of));
            return false;
        }
        Selector=Selector with { State=Known[0] };
        if((UiLookTable.StatesOf(Selector.Kind)&Known[0])!=0){ return Right; }
        var Allowed=UiLookTable.StatesOf(Selector.Kind);
        Problems.Error(UiProblemKind.Misplaced,Location,$"{UiNames.Of(Selector.Kind)} は {State} にならない。",$"{UiNames.Of(Selector.Kind)} に付くのは {string.Join("、",UiNames.States.Where(Item=>(Allowed&Item)!=0).Select(UiNames.Of))}。");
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
            this.UnknownWord(Location,Word,"知らない種類",UiNames.LookKinds);
            if(UiWords.Near(Word,UiNames.LookKinds) is { }Near){ Selector=Selector with { Kind=UiNames.Kind(Near) }; }
            return false;
        }
        if(Level is null&&Name is null){ return true; }
        void Wrong(string What,string Fix)=>Problems.Error(UiProblemKind.WrongValue,Location,$"鍵 \"{Text}\" の形が違う。{What}",Fix);
        if(Selector.Kind is UiKind.Screen or >=UiKind.Title){
            Problems.Error(UiProblemKind.Misplaced,Location,$"{Word} は画面に 1 つだけなので、段も名前も付かない。",$"\"{Word}\" と書く。");
            return false;
        }
        if(Name is not null){
            var Plain=Name;
            if(Plain.Contains('@')){ Plain=Plain[..Plain.IndexOf('@')]; }
            if(Level is not null||Plain!=Name){
                Wrong("段と名前は、一緒に書けない。",$"\"{Word}#{Plain}\" と書く。名前だけで 1 つに決まる。");
                return false;
            }
            if(!UiNames.IsUsableName(Name)){
                Wrong("# の後に名前が無いか、名前に使えない字がある。",$"\"{Word}#名前\" の形で書く。");
                return false;
            }
            Selector=Selector with { Name=Name };
            return true;
        }
        if(Level is "1" or "2"){
            Selector=Selector with { Level=Level[0]-'0' };
            return true;
        }
        Wrong("段は 1 か 2 だけ。",$"最初の段なら \"{Word}@1\"、2 段目から下の全部なら \"{Word}@2\" と書く。");
        return false;
    }
}
