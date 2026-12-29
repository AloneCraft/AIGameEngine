using System.Globalization;
using System.Text.Json;
using CSharpGameEngine.Core;
namespace CSharpGameEngine.Ui;
/// <summary>土台と自分を 1 つにまとめた、見た目ファイルの中身。</summary>
internal sealed class UiLookSheet {
    internal sealed record Rule(SourceLocation Location,UiLookValues Body);
    /// <summary>手で決めた字。</summary>
    /// <param name="For">書いてあれば、対象の字。</param>
    /// <param name="Shown">書いてあれば、対象の字の代わりに出す字。</param>
    /// <param name="Letters">先頭から 1 字ずつの値。<c>rules</c> の <c>letters</c> と同じ道で持つ。</param>
    internal sealed record Word(SourceLocation Location,UiJsonNode?For,UiJsonNode?Shown,IReadOnlyList<UiLookValues>Letters);
    private static readonly string[]TopWords=["schema","base","seed","values","icons","units","rules","scene","views","backdrop","words","clips"];

    /// <summary>乱数の種。書いていなければ 0。</summary>
    internal int Seed { get;private set; }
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
    internal bool HasBrokenKey { get;private set; }

    private readonly UiProblems Problems;
    private readonly UiLookReader Reader;
    private UiLookSheet(IReadOnlyDictionary<string,UiJsonNode?>Names,UiProblems Problems){
        this.Problems=Problems;
        this.Reader=new(Names,Problems);
    }

    internal static UiLookSheet Read(UiJsonNode Json,Func<string,ReadOnlyMemory<byte>?>ReadBase,UiProblems Problems){
        CheckTop(Json,Problems);
        var Sources=new List<UiJsonNode>();
        if(BaseOf(Json,ReadBase,Problems) is { }Base){ Sources.Add(Base); }
        Sources.Add(Json);
        var Result=new UiLookSheet(ReadNames(Sources,Problems),Problems);
        foreach(var Source in Sources){
            if(Source.Find("seed") is { }Seed&&int.TryParse(Seed.Text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var Number)){ Result.Seed=Number; }
            if(Source.Find("rules") is { }Rules){ Result.ReadRules(Rules); }
            if(Source.Find("scene") is { }Scene){ Result.ReadScene(Scene); }
            if(Source.Find("backdrop") is { }Backdrop){
                var Own=new UiLookValues();
                Result.Reader.Read(Backdrop,UiLookTable.Backdrop.Members!,"backdrop","",null,Own);
                Result.Backdrop.Merge(Own);
            }
        }
        // views と clips は、まとめた後の飾りの名前を指すので、最後に読む。
        foreach(var Source in Sources){
            if(Source.Find("views") is { }Views){ Result.ReadViews(Views); }
        }
        foreach(var Icon in Together(Sources,"icons",Problems)){
            Result.Icons[Icon.Name]="";
            if(!UiShape.IsPath(Icon.Value,UiShape.Images,false,Problems)){ continue; }
            Result.Icons[Icon.Name]=Icon.Value.Text;
            Result.Reader.Files.Add(Icon.Value);
        }
        foreach(var Unit in Together(Sources,"units",Problems)){ Result.ReadUnit(Unit); }
        foreach(var Word in Together(Sources,"words",Problems)){ Result.ReadWord(Word); }
        foreach(var Clip in Together(Sources,"clips",Problems)){ Result.ReadClip(Clip); }
        Result.CheckDecors();
        return Result;
    }

    private static void CheckTop(UiJsonNode Json,UiProblems Problems){
        foreach(var Member in Json.Members.Where(static Member=>!TopWords.Contains(Member.Name))){
            Problems.Error(UiProblemKind.UnknownWord,Member.Location,$"見た目ファイルの知らない項目 \"{Member.Name}\"。",UiWords.Fix(Member.Name,TopWords));
        }
        if(Json.Find("seed") is { }Seed&&(Seed.Kind!=JsonValueKind.Number||!int.TryParse(Seed.Text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out _))){
            UiShape.Wrong(Seed,"\"seed\" の値が違う","\"\" で囲まない整数を書く。",Problems);
        }
    }

    private static UiJsonNode?BaseOf(UiJsonNode Json,Func<string,ReadOnlyMemory<byte>?>ReadBase,UiProblems Problems){
        if(Json.Find("base") is not { }Written||!UiShape.IsPath(Written,[UiLook.Extension],false,Problems)){ return null; }
        if(ReadBase(Written.Text) is not { }Bytes){
            Problems.Error(UiProblemKind.MissingFile,Written.Location,$"土台のファイル \"{Written.Text}\" が無い。",$"{UiShape.AssetsFolder} から始まる道を確かめる。{UiShape.AssetsFolder} は、ゲームのフォルダーの中の物。");
            return null;
        }
        if(UiJsonNode.Parse(Bytes,Written.Text,Problems) is not { }Base){ return null; }
        void Wrong(string What,string Fix)=>Problems.Error(UiProblemKind.WrongBase,Written.Location,What,Fix);
        if(UiLook.OldAt(Base) is not null){
            Wrong($"土台のファイル \"{Written.Text}\" の形式が違う。{UiLook.OldMessage}",UiLook.OldFix);
            return null;
        }
        if(Base.Find("schema") is not { Kind:JsonValueKind.String,Text:UiLook.Schema }){
            Wrong("土台のファイルの形式が違う。",$"土台は、schema が {UiLook.Schema} の見た目ファイルにする。");
            return null;
        }
        if(Base.Find("base") is not null){
            Wrong("土台が、さらに別の土台を持っている。","土台は 1 つだけにする。土台の中の base を消すか、元の土台を直接指す。");
            return null;
        }
        CheckTop(Base,Problems);
        return Base;
    }

    /// <summary>同じ名前の物を、自分の物で丸ごと置き換えて並べる。</summary>
    private static List<UiJsonMember>Together(List<UiJsonNode>Sources,string Section,UiProblems Problems){
        var Result=new Dictionary<string,UiJsonMember>(StringComparer.Ordinal);
        foreach(var Source in Sources){
            if(Source.Find(Section) is not { }Written||!UiShape.IsObject(Written,Problems)){ continue; }
            foreach(var Member in Written.Members){ Result[Member.Name]=Member; }
        }
        return [.. Result.Values];
    }

    private static Dictionary<string,UiJsonNode?>ReadNames(List<UiJsonNode>Sources,UiProblems Problems){
        var Result=new Dictionary<string,UiJsonNode?>(StringComparer.Ordinal);
        foreach(var Member in Together(Sources,"values",Problems)){
            var Value=Member.Value;
            var Right=UiShape.IsNumber(Value)||UiLookReader.IsColor(Value);
            if(!Right&&Value.Kind==JsonValueKind.String&&Value.Text.StartsWith('$')){
                UiShape.Wrong(Value,"values の中で、別の名前は使えない","$ の付いた名前ではなく、色、寸法、字体を直接書く。",Problems);
            }else if(!Right&&Value.Kind==JsonValueKind.String&&Value.Text.EndsWith(UiLookReader.Fonts,StringComparison.OrdinalIgnoreCase)){
                Right=UiShape.IsPath(Value,[UiLookReader.Fonts],true,Problems);
            }else if(!Right){
                UiShape.Wrong(Value,"名前を付けられるのは、色、寸法、字体だけ","色は \"#RRGGBB\"、寸法は数、字体は \"Assets/Fonts/名前.cgefont\" と書く。",Problems);
            }
            Result.Add(Member.Name,null);
            if(Right){ Result[Member.Name]=Value; }
        }
        return Result;
    }

    private void ReadRules(UiJsonNode Json){
        if(!UiShape.IsObject(Json,this.Problems)){ return; }
        foreach(var Member in Json.Members){
            var Right=this.Reader.Selector(Member.Name,Member.Location,out var Key);
            this.ReadRule(null,Key,Right,Member);
            if(Key.Kind is not (UiKind.Menu or UiKind.Group)||Key.State!=UiStates.None||Member.Value.Find("inside") is not { }Inside||!UiShape.IsObject(Inside,this.Problems)){ continue; }
            foreach(var Inner in Inside.Members){
                var InnerRight=this.Reader.Selector(Inner.Name,Inner.Location,out var InnerKey);
                if(InnerKey.Kind is UiKind.Menu or UiKind.Screen or >=UiKind.Title){
                    this.Problems.Error(UiProblemKind.Misplaced,Inner.Location,$"inside の中に {UiNames.Of(InnerKey.Kind)} の鍵は書けない。","書けるのは item、toggle、slider、group、text、value、gauge、image。入れ子のメニューを開く行は item、開いた中身は外側の rules の \"menu#名前\" で指す。");
                    continue;
                }
                this.ReadRule(Key,InnerKey,Right&&InnerRight,Inner);
            }
        }
    }
    private void ReadRule(UiSelector?Container,UiSelector Key,bool Right,UiJsonMember Member){
        if(!Right){ this.HasBrokenKey=true; }
        if(Key.Kind==UiKind.Unknown){ return; }
        var Members=UiLookTable.Kinds[Key.Kind];
        if(Container is not null){ Members=[.. Members.Where(static Entry=>Entry.Shape!=UiLookShape.Inside)]; }
        var Body=new UiLookValues();
        this.Reader.Read(Member.Value,Members,UiNames.Of(Key.Kind),"",Key,Body);
        this.CheckSliderParts(Key,Body);
        if(!Right){ return; }
        if(this.Rules.TryGetValue((Container,Key),out var Before)){
            foreach(var Path in Body.Values.Keys){
                if(Before.Body.Values.TryGetValue(Path,out var Old)){ this.Beaten.Add(((Container,Key),Path,Old)); }
            }
            Before.Body.Merge(Body);
            this.Rules[(Container,Key)]=new(Member.Location,Before.Body);
        }else{
            this.Rules.Add((Container,Key),new(Member.Location,Body));
        }
    }
    private void CheckSliderParts(UiSelector Key,UiLookValues Body){
        if(Key.Kind!=UiKind.Slider||!Body.Values.TryGetValue("parts",out var Parts)||!Parts.IsValid||UiLookReader.NamesIn(Parts.Json).Contains(UiLookTable.Bar)){ return; }
        UiShape.Wrong(Parts.Json,"slider の parts に bar が無い","\"bar\" を入れる。無いと、マウスと指で値を変えられない。",this.Problems);
    }

    private void ReadScene(UiJsonNode Json){
        var Own=new UiLookValues();
        this.Reader.ReadDecors(Json,UiLookTable.Scene,"scene","",Own);
        var Seen=new Dictionary<string,(string Path,SourceLocation Location)>(StringComparer.Ordinal);
        foreach(var (Path,Place) in this.Scene.Decors){ Seen[UiLookValues.NameOf(Path)]=(Path,Place.Location); }
        foreach(var (Path,Place) in Own.Decors){
            if(!Seen.TryGetValue(UiLookValues.NameOf(Path),out var First)){
                Seen.Add(UiLookValues.NameOf(Path),(Path,Place.Location));
            }else if(First.Path!=Path){
                this.Problems.Error(UiProblemKind.DuplicateName,Place.Location,$"scene の中に、同じ名前「{UiLookValues.NameOf(Path)}」が 2 つある。",$"{First.Location.Line} 行目の物と違う名前にする。views が名前だけで指すため。");
            }
        }
        foreach(var Path in Own.Values.Keys){
            if(this.Scene.Values.TryGetValue(Path,out var Old)){ this.Beaten.Add((null,Path,Old)); }
        }
        this.Scene.Merge(Own);
    }

    private void ReadViews(UiJsonNode Json){
        if(!UiShape.IsObject(Json,this.Problems)){ return; }
        var Names=this.Scene.Decors.Keys.Select(UiLookValues.NameOf).ToArray();
        foreach(var Menu in Json.Members){
            this.ViewMenus[Menu.Name]=Menu.Location;
            if(!UiShape.IsObject(Menu.Value,this.Problems)){ continue; }
            foreach(var Decor in Menu.Value.Members){
                if(!Names.Contains(Decor.Name)){
                    this.Problems.Error(UiProblemKind.UnknownName,Decor.Location,$"scene に、飾り「{Decor.Name}」が無い。",UiWords.Fix(Decor.Name,Names));
                    continue;
                }
                var Own=new UiLookValues();
                this.Reader.Read(Decor.Value,UiLookTable.View,"views","",null,Own);
                if(!this.Views.TryAdd((Menu.Name,Decor.Name),Own)){ this.Views[(Menu.Name,Decor.Name)].Merge(Own); }
            }
        }
    }

    private void ReadUnit(UiJsonMember Unit){
        this.Units[Unit.Name]="";
        if(Unit.Value.Kind==JsonValueKind.String&&Unit.Value.Text.Contains("{0}")&&Unit.Value.Text.Replace("{0}","").IndexOfAny(['{','}'])<0){
            this.Units[Unit.Name]=Unit.Value.Text;
        }else{
            UiShape.Wrong(Unit.Value,"単位の書き方が違う","値の入る所を {0} と書く。例：\"¥{0}\"。",this.Problems);
        }
    }

    private void ReadWord(UiJsonMember Word){
        this.Words[Word.Name]=new(Word.Location,null,null,[]);
        if(!UiShape.IsObject(Word.Value,this.Problems)){ return; }
        foreach(var Member in Word.Value.Members){
            if(Member.Name is not ("for" or "text" or "letters")){ this.Reader.UnknownWord(Member.Location,Member.Name,"words の知らない項目",["for","text","letters"]); }
            else if(Member.Name!="letters"&&(Member.Value.Kind!=JsonValueKind.String||Member.Value.Text.Length==0)){ UiShape.Wrong(Member.Value,"字ではない","\"\" で囲んだ、1 字以上の字を書く。",this.Problems); }
        }
        var For=Word.Value.Find("for");
        if(For is null){
            this.Problems.Error(UiProblemKind.MissingEntry,Word.Location,$"「{Word.Name}」の、対象の字が無い。","\"for\": \"画面に出る字\" を書く。字が変わった時に、古い指定を当てないため。");
        }
        var Own=new List<UiLookValues>();
        if(For is { Kind:JsonValueKind.String }){ this.Words[Word.Name]=new(Word.Location,For,Word.Value.Find("text"),Own); }
        if(Word.Value.Find("letters") is not { }Letters){ return; }
        if(Letters.Kind!=JsonValueKind.Array){
            UiShape.Wrong(Letters,"letters は、先頭から 1 字ずつの並び","[ { \"tilt\": -6 }, { \"look\": \"inverted\" } ] のように書く。",this.Problems);
            return;
        }
        foreach(var Letter in Letters.Items.Where(Item=>UiShape.IsObject(Item,this.Problems))){
            var Values=new UiLookValues();
            Own.Add(Values);
            foreach(var Member in Letter.Members){
                if(UiLookTable.Find(UiLookTable.WordLetter,Member.Name) is not { }Entry){
                    this.Reader.UnknownWord(Member.Location,Member.Name,"1 字の指定の知らない項目",UiLookTable.WordLetter.Select(static Item=>Item.Name));
                }else if(this.Reader.Value(Member.Value,Entry) is { }Value){
                    Values.Values["letters."+Member.Name]=new(Value,Member.Location);
                }
            }
        }
        if((Word.Value.Find("text")??For) is { Kind:JsonValueKind.String }Shown){
            var Count=new StringInfo(Shown.Text).LengthInTextElements;
            if(Letters.Items.Count>Count){ this.Problems.Error(UiProblemKind.WrongValue,Letters.Location,$"出す字は {Count} 字なのに、letters が {Letters.Items.Count} 個ある。",$"{Count} 字までにする。"); }
        }
    }

    private void ReadClip(UiJsonMember Clip){
        if(!UiShape.IsObject(Clip.Value,this.Problems)){ return; }
        foreach(var Member in Clip.Value.Members.Where(static Member=>Member.Name is not ("on" or "length" or "sound" or "tracks"))){
            this.Reader.UnknownWord(Member.Location,Member.Name,"clips の知らない項目",["on","length","sound","tracks"]);
        }
        void Missing(string Name,string Fix)=>this.Problems.Error(UiProblemKind.MissingEntry,Clip.Location,$"時間割「{Clip.Name}」に \"{Name}\" が無い。",Fix);
        var Kind=UiKind.Unknown;
        (UiSelector Selector,UiTriggers Trigger)?Start=null;
        if(Clip.Value.Find("on") is { }On){
            Start=this.ReadTrigger(On);
            Kind=Start?.Selector.Kind??UiKind.Unknown;
        }else{
            Missing("on","\"on\": \"item:selected\" のように、きっかけを書く。");
        }
        var Length=float.NaN;
        if(Clip.Value.Find("length") is not { }Written){ Missing("length","\"length\": 秒数 を書く。"); }
        else if(UiShape.IsNumber(Written)&&Written.Number>0f){ Length=Written.Number; }
        else { UiShape.Wrong(Written,"時間割の長さが違う","0 より大きい秒数を書く。",this.Problems); }
        var Sound=Clip.Value.Find("sound");
        var SoundFile="";
        if(Sound is not null&&UiShape.IsPath(Sound,[".wav"],false,this.Problems)){
            this.Reader.Files.Add(Sound);
            SoundFile=Sound.Text;
        }
        var Moves=new List<UiTrack>();
        var Tracks=Clip.Value.Find("tracks");
        if(Tracks is not null&&Tracks.Kind!=JsonValueKind.Array){
            UiShape.Wrong(Tracks,"tracks は、動かす値の並び","[ { \"property\": \"scale\", \"keys\": [[0, 2], [0.1, 1]] } ] のように書く。",this.Problems);
        }else if(Sound is null&&(Tracks is null||Tracks.Items.Count==0)){
            Missing("tracks","\"tracks\" か \"sound\" のどちらかを書く。");
        }else if(Tracks is not null){
            foreach(var Track in Tracks.Items.Where(Item=>UiShape.IsObject(Item,this.Problems))){
                if(this.ReadTrack(Track,Kind,Length,Clip.Name+"."+Moves.Count) is { }Move){ Moves.Add(Move); }
            }
        }
        if(Start is { }Found&&float.IsFinite(Length)){ this.Clips.Add(new(Clip.Name,Clip.Value.Find("on")!.Location,Found.Selector,Found.Trigger,Length,SoundFile,Moves)); }
    }
    /// <summary><c>rules</c> と同じ選び方に、状態の代わりにきっかけの名前を付けた物。</summary>
    private (UiSelector Selector,UiTriggers Trigger)?ReadTrigger(UiJsonNode On){
        const string Example="\"item:selected\" のように、選び方の後に : ときっかけの名前を付ける。";
        var Colon=On.Text.IndexOf(':');
        if(On.Kind!=JsonValueKind.String||Colon<0){
            UiShape.Wrong(On,"きっかけの書き方が違う",Example,this.Problems);
            return null;
        }
        if(!this.Reader.Selector(On.Text[..Colon],On.Location,out var Selector)){ return null; }
        var Trigger=On.Text[(Colon+1)..];
        var Usable=UiLookTable.TriggersOf(Selector.Kind);
        if(Usable.Contains(Trigger)){ return (Selector,Enum.Parse<UiTriggers>(Trigger,true)); }
        if(UiLookTable.TriggersOf(UiKind.Item).Contains(Trigger)){
            this.Problems.Error(UiProblemKind.Misplaced,On.Location,$"{UiNames.Of(Selector.Kind)} では、{Trigger} のきっかけは起きない。",$"{UiNames.Of(Selector.Kind)} で起きるのは {string.Join("、",Usable)}。");
        }else{
            this.Reader.UnknownWord(On.Location,Trigger,"知らないきっかけ",Usable);
        }
        return null;
    }

    /// <param name="Name">乱数に混ぜる名前。</param>
    private UiTrack?ReadTrack(UiJsonNode Track,UiKind Kind,float Length,string Name){
        foreach(var Member in Track.Members.Where(static Member=>Member.Name is not ("target" or "property" or "keys" or "ease"))){
            this.Reader.UnknownWord(Member.Location,Member.Name,"tracks の知らない項目",["target","property","keys","ease"]);
        }
        var Curve="linear";
        if(Track.Find("ease") is { }Ease){ Curve=this.Reader.Value(Ease,new("ease",UiLookShape.Word,UiLookRules.Fixed,Words:UiLookTable.Eases))?.Text??Curve; }
        var Members=UiLookTable.Kinds.GetValueOrDefault(Kind);
        if(Track.Find("target") is { }Target&&Members is not null){ Members=this.MembersOf(Target,Kind,Members); }
        if(Track.Find("property") is not { }Property){
            this.Problems.Error(UiProblemKind.MissingEntry,Track.Location,"動かす値の名前が無い。",$"\"property\" を書く。使えるのは {string.Join("、",UiLookTable.TrackValues)}。");
            return null;
        }
        if(!UiLookTable.TrackValues.Contains(Property.Text)){
            this.Reader.UnknownWord(Property.Location,Property.Text,"時間割で動かせない値",UiLookTable.TrackValues);
            return null;
        }
        if(Members is not null&&UiLookTable.Find(Members,Property.Text) is null){
            this.Problems.Error(UiProblemKind.Misplaced,Property.Location,$"この相手に \"{Property.Text}\" は無い。",$"動かせるのは {string.Join("、",UiLookTable.TrackValues.Where(Name=>UiLookTable.Find(Members,Name) is not null))}。");
            return null;
        }
        if(Track.Find("keys") is not { }Keys){
            this.Problems.Error(UiProblemKind.MissingEntry,Track.Location,"時刻と値の組が無い。","\"keys\": [[0, 値], [0.1, 値]] を書く。");
            return null;
        }
        if(this.ReadKeys(Keys,Property.Text,Length) is not { }Read){ return null; }
        return new(Track.Find("target")?.Text??"",Property.Text,Curve,Read,Name+"."+Property.Text);
    }
    /// <summary>相手に書ける項目。相手が見つからなければ <see langword="null"/>。</summary>
    private UiLookEntry[]?MembersOf(UiJsonNode Target,UiKind Kind,UiLookEntry[]Members){
        var Decors=this.Rules.Where(Pair=>Pair.Key.Selector.Kind==Kind).SelectMany(static Pair=>Pair.Value.Body.Decors.Keys).Distinct().ToArray();
        if(Decors.Contains(Target.Text)){ return UiLookTable.Decor; }
        var Parts=UiLookTable.PartsOf(Kind);
        if(Kind==UiKind.Gauge){ Parts=[.. Parts,UiLookTable.Loss]; }
        if(Parts.Contains(Target.Text)){ return UiLookTable.Find(Members,Target.Text)!.Members; }
        this.Problems.Error(UiProblemKind.UnknownName,Target.Location,$"{UiNames.Of(Kind)} の中に、相手 {UiShape.Shorten(Target)} が無い。",UiWords.Fix(Target.Text,[.. Parts,.. Decors])+"部品そのものを動かすなら target を消す。");
        return null;
    }
    /// <returns>時刻と値の組。書き間違いがあれば <see langword="null"/>。</returns>
    private List<(float Time,UiJsonNode?Value)>?ReadKeys(UiJsonNode Keys,string Property,float Length){
        var (Entry,End,EndText)=Property switch {
            "shift"=>(new UiLookEntry("shift",UiLookShape.Pair),"[0,0]","[0, 0]"),
            "tilt"=>(new("tilt",UiLookShape.Number),"0","0"),
            "scale"=>(new("scale",UiLookShape.Number,Least:0f),"1","1"),
            "opacity"=>(new("opacity",UiLookShape.Number,Least:0f),"1","1"),
            "points"=>(new("points",UiLookShape.Points),"null","null"),
            _=>(new UiLookEntry(Property,UiLookShape.Color),"null","null"),
        };
        if(Keys.Kind!=JsonValueKind.Array||Keys.Items.Count==0){
            UiShape.Wrong(Keys,"keys は、時刻と値の組の並び","[[0, 値], [0.1, 値]] のように書く。",this.Problems);
            return null;
        }
        var Before=-1f;
        var Right=true;
        var Result=new List<(float Time,UiJsonNode?Value)>();
        foreach(var Key in Keys.Items){
            if(Key.Kind!=JsonValueKind.Array||Key.Items.Count!=2||!UiShape.IsNumber(Key.Items[0])||Key.Items[0].Number<0f){
                UiShape.Wrong(Key,"時刻と値の組の形が違う","[時刻, 値] と書く。時刻は 0 以上の秒数。",this.Problems);
                Right=false;
                continue;
            }
            var Time=Key.Items[0].Number;
            if(Time<=Before){
                UiShape.Wrong(Key,"時刻の順が違う","時刻の早い順に並べる。同じ時刻は 1 回だけ書く。",this.Problems);
                Right=false;
            }else if(Time>Length){
                UiShape.Wrong(Key,$"時間割の長さ {Length} 秒より後の時刻","length までの時刻にするか、length を長くする。",this.Problems);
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
        if(!Right){ return null; }
        var Last=Keys.Items[^1].Items[1];
        var IsBack=Last.ToJson()==End||(End!="null"&&Last.Number==End[0]-'0')||(Entry.Shape==UiLookShape.Pair&&Last.Items.Count==2&&Last.Items.All(static Item=>Item.Number==0f));
        if(!IsBack){
            this.Problems.Error(UiProblemKind.ClipEnd,Last.Location,$"\"{Property}\" の最後の値 {UiShape.Shorten(Last)} では、終わった時に値が飛ぶ。",$"最後の値を {EndText} にする。");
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
        foreach(var Kind in this.Rules.GroupBy(static Pair=>Pair.Key.Selector.Kind)){ this.CheckDecors([.. Kind.Select(static Pair=>Pair.Value.Body)]); }
    }
    private void CheckDecors(UiLookValues[]Bodies){
        foreach(var Group in Bodies.SelectMany(static Body=>Body.Decors).GroupBy(static Pair=>Pair.Key)){
            var Path=Group.Key;
            UiLookValue?Find(string Name)=>Bodies.Select(Body=>Body.Values.GetValueOrDefault(Path+"."+Name)).FirstOrDefault(static Value=>Value is not null);
            var Place=Group.First().Value;
            var Children=Group.Select(static Pair=>Pair.Value.Children).FirstOrDefault(static Item=>Item is not null);
            var Points=Find("points");
            var Source=Find("source");
            if(Children is { }At&&Find("clip") is null){
                this.Problems.Error(UiProblemKind.MissingEntry,At,"children は、切り抜きの中に入れる飾り。","\"clip\": [[横, 縦], …] で、切り抜く形を書く。");
            }
            if(Points is null&&Source is null&&Children is null){
                this.Problems.Error(UiProblemKind.MissingEntry,Place.Location,$"飾り「{UiLookValues.NameOf(Path)}」に、描く物が無い。","\"points\"（多角形）か \"source\"（絵）を書く。");
                continue;
            }
            if(Points is null&&Find("jitter") is { }Jitter){
                this.Problems.Error(UiProblemKind.Misplaced,Jitter.Location,"jitter は、多角形の角を揺らす。","絵ではなく \"points\" の飾りに書く。");
            }
            var Frames=Bodies.SelectMany(static Body=>Body.Values).Where(Pair=>Pair.Key.StartsWith(Path+".frames.",StringComparison.Ordinal)).ToArray();
            if(Frames.Length==0){ continue; }
            if(Source is null){
                this.Problems.Error(UiProblemKind.Misplaced,Frames[0].Value.Location,"frames は、1 枚に並べた連番の絵の切り方。","多角形ではなく \"source\" の飾りに書く。");
            }
            foreach(var Name in (string[])["columns","count","rate"]){
                if(Find("frames."+Name) is null){ this.Problems.Error(UiProblemKind.MissingEntry,Frames[0].Value.Location,$"frames に \"{Name}\" が無い。",$"\"{Name}\" を書く。要るのは columns（横の枚数）、count（全部の枚数）、rate（1 秒の枚数）。"); }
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
                if(!WrittenLayer.IsValid){ continue; }
                Layer=WrittenLayer.Json.Text;
            }
            if(Values.TryGetValue(Path+".order",out var WrittenOrder)){
                if(!WrittenOrder.IsValid){ continue; }
                Order=int.Parse(WrittenOrder.Json.Text,CultureInfo.InvariantCulture);
                Location=WrittenOrder.Location;
            }
            if(!Seen.TryAdd((UiLookValues.OwnerOf(Path),Layer,Order),Path)){
                Problems.Error(UiProblemKind.DuplicateOrder,Location,$"飾り「{UiLookValues.NameOf(Path)}」と「{UiLookValues.NameOf(Seen[(UiLookValues.OwnerOf(Path),Layer,Order)])}」の、描く順がどちらも {Order}。","\"order\" に、同じ層の中で違う整数を書く。大きいほど手前になる。");
            }
        }
    }
}
