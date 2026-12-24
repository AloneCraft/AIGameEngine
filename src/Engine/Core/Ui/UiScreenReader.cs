using System.Text.Json;
using CSharpGameEngine.Core;
namespace CSharpGameEngine.Ui;
/// <summary><c>.cgeui</c> の JSON を部品の木に直し、書き間違いを全部集める。</summary>
internal sealed class UiScreenReader(UiProblems Problems) {
    private const string Children="children";
    private static readonly UiKind[]Every=[.. Enum.GetValues<UiKind>().Where(static Kind=>Kind is >UiKind.Unknown and <UiKind.Title)];
    private static readonly UiKind[]Pressable=[UiKind.Item,UiKind.Toggle,UiKind.Slider,UiKind.Menu,UiKind.Text];
    /// <summary>項目と、それを書ける種類。</summary>
    private static readonly Dictionary<string,UiKind[]>Entries=new() {
        ["schema"]=[UiKind.Screen],["kind"]=Every,["name"]=Every,[Children]=[UiKind.Screen,UiKind.Menu,UiKind.Group],
        ["text"]=[UiKind.Menu,UiKind.Item,UiKind.Toggle,UiKind.Slider,UiKind.Text,UiKind.Value,UiKind.Gauge],
        ["help"]=Pressable,["icon"]=[UiKind.Item,UiKind.Toggle,UiKind.Slider,UiKind.Menu],["access"]=Pressable,["enabled"]=Pressable,
        ["value"]=[UiKind.Item,UiKind.Value,UiKind.Gauge,UiKind.Toggle,UiKind.Slider],["max"]=[UiKind.Gauge,UiKind.Slider],
        ["min"]=[UiKind.Slider],["step"]=[UiKind.Slider],["unit"]=[UiKind.Item,UiKind.Value,UiKind.Gauge,UiKind.Slider],
        ["source"]=[UiKind.Image],["visible"]=Every,
        ["repeat"]=[UiKind.Item,UiKind.Group,UiKind.Value,UiKind.Gauge,UiKind.Image],["sort"]=[UiKind.Item,UiKind.Group,UiKind.Value,UiKind.Gauge,UiKind.Image],
        ["action"]=[UiKind.Item,UiKind.Toggle,UiKind.Slider,UiKind.Text],["reveal"]=[UiKind.Text],["pause"]=[UiKind.Screen],["cancel"]=[UiKind.Screen],
    };
    private static readonly Dictionary<UiKind,string[]>Required=new() {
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
        if(Json.Find("kind") is { }Written){ Location=Written.Location; }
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
        if(Json.Find(Children) is { }Inside&&(Kind==UiKind.Unknown||Entries[Children].Contains(Kind))){
            if(Inside.Kind==JsonValueKind.Array){
                var Parts=new List<UiPart>();
                foreach(var Item in Inside.Items){
                    if(Item.Kind==JsonValueKind.Object){ Parts.Add(this.ReadPart(Item,Result,UiKind.Unknown,InRow)); }
                    else { UiShape.Wrong(Item,"部品ではない","{ \"kind\": \"item\", \"name\": \"名前\" } のように書く。",Problems); }
                }
                Result.Children=Parts;
            }else{
                UiShape.Wrong(Inside,"children は部品の並び","[ { \"kind\": \"item\", … } ] のように書く。",Problems);
            }
        }
        return Result;
    }

    private UiKind ReadKind(UiJsonNode Json,UiPart?Parent,UiKind Expected){
        if(Json.Find("kind") is not { }Written){
            var Example="item";
            if(Parent is null){ Example="screen"; }
            Problems.Error(UiProblemKind.MissingEntry,Json.Location,"部品の種類が無い。",$"\"kind\": \"{Example}\" のように書く。使えるのは {string.Join("、",UiNames.ScreenKinds)}。");
            return Expected;
        }
        var Kind=UiNames.Kind(Written.Text);
        if(!UiNames.ScreenKinds.Contains(Written.Text)){
            Problems.Error(UiProblemKind.UnknownWord,Written.Location,$"知らない種類 {UiShape.Shorten(Written)}。",UiWords.Fix(Written.Text,UiNames.ScreenKinds));
            return Expected;
        }
        if((Parent is null)!=(Kind==UiKind.Screen)){
            Problems.Error(UiProblemKind.Placement,Written.Location,"screen は 1 つのファイルに 1 つだけ。","一番外側にだけ \"kind\": \"screen\" と書く。");
        }
        return Kind;
    }

    private string ReadName(UiJsonNode Json){
        if(Json.Find("name") is not { }Written){
            Problems.Error(UiProblemKind.MissingEntry,Json.Location,"部品の名前が無い。","\"name\": \"画面の中で 1 つだけの名前\" と書く。見た目ファイルと試験が、この名前で指す。");
            return "";
        }
        if(Written.Kind!=JsonValueKind.String||!UiNames.IsUsableName(Written.Text)){
            UiShape.Wrong(Written,"名前に使えない","1 字以上の字を書く。/、:、#、@ と、前後の空白は使えない。",Problems);
            return Written.Text;
        }
        if(this.Names.TryGetValue(Written.Text,out var First)){
            Problems.Error(UiProblemKind.DuplicateName,Written.Location,$"同じ名前「{Written.Text}」が 2 つある。",$"{First.Line} 行目の物と違う名前にする。");
        }else{
            this.Names.Add(Written.Text,Written.Location);
        }
        return Written.Text;
    }

    /// <summary>その種類に書ける項目か。違えば、理由と直し方を残す。</summary>
    private bool IsKnownHere(UiJsonMember Member,UiKind Kind,UiJsonNode Json,UiPart?Parent){
        if(!Entries.TryGetValue(Member.Name,out var Kinds)){
            if(LookWords.Contains(Member.Name)){
                Problems.Error(UiProblemKind.Misplaced,Member.Location,$"見え方の \"{Member.Name}\" は、画面ファイルには書けない。","見た目ファイル（.cgeuitheme）の rules に、\"種類#名前\" の鍵で書く。");
            }else{
                Problems.Error(UiProblemKind.UnknownWord,Member.Location,$"知らない項目 \"{Member.Name}\"。",UiWords.Fix(Member.Name,Entries.Where(Entry=>Kind==UiKind.Unknown||Entry.Value.Contains(Kind)).Select(static Entry=>Entry.Key)));
            }
            return false;
        }
        if(Kind==UiKind.Unknown){ return true; }
        if(!Kinds.Contains(Kind)){
            Problems.Error(UiProblemKind.Misplaced,Member.Location,$"\"{Member.Name}\" は {UiNames.Of(Kind)} には書けない。",$"書けるのは {string.Join("、",Kinds.Select(UiNames.Of))}。");
            return false;
        }
        if(Kinds==Pressable||Member.Name=="icon"){
            if(Kind==UiKind.Menu&&!IsInMenu(Parent)){
                Problems.Error(UiProblemKind.Misplaced,Member.Location,$"\"{Member.Name}\" は、一番外側の menu には書けない。","入れ子の menu だけが、押して開く行になる。");
                return false;
            }
            if(Kind==UiKind.Text&&Json.Find("action") is null){
                Problems.Error(UiProblemKind.Misplaced,Member.Location,$"\"{Member.Name}\" は、押せる部品にだけ書ける。","text を押せるようにするなら、\"action\" も書く。");
                return false;
            }
        }
        if(Member.Name=="sort"&&Json.Find("repeat") is null){
            Problems.Error(UiProblemKind.Misplaced,Member.Location,"\"sort\" だけでは、並べる行が無い。","\"repeat\": \"型の名前\" も書く。");
            return false;
        }
        return true;
    }
    private static bool IsInMenu(UiPart?Parent)=>Parent is not null&&Parent.Ancestors.Prepend(Parent).Any(static Owner=>Owner.Kind==UiKind.Menu);

    private void CheckRequired(UiJsonNode Json,UiKind Kind,UiPart?Parent,SourceLocation Location){
        var Names=Required.GetValueOrDefault(Kind,[]);
        if(Kind==UiKind.Menu&&IsInMenu(Parent)){ Names=["text"]; }
        foreach(var Name in Names){
            if(Json.Find(Name) is null){ Problems.Error(UiProblemKind.MissingEntry,Location,$"{UiNames.Of(Kind)} に要る \"{Name}\" が無い。",$"\"{Name}\" を書く。"); }
        }
    }

    private void CheckRange(Dictionary<string,UiJsonNode>Values){
        if(Values.TryGetValue("min",out var Least)&&Values.TryGetValue("max",out var Most)&&Most.Number<=Least.Number){
            UiShape.Wrong(Most,"上限が下限より大きくない","max は min より大きい数にする。",Problems);
            Values.Remove("max");
        }
    }

    private bool IsRight(string Name,UiJsonNode Json,UiKind Kind,bool InRow){
        switch(Name){
            case "text" or "help":return this.IsText(Json,InRow);
            case "icon":return this.IsIcon(Json);
            case "access":
                if(Json.Kind==JsonValueKind.String&&Json.Text.Length==1&&char.IsAsciiLetterOrDigit(Json.Text[0])){ return true; }
                UiShape.Wrong(Json,"選ぶための字ではない","A から Z か、0 から 9 の 1 文字を書く。",Problems);
                return false;
            case "unit":return this.IsWord(Json,"単位の名前","\"money\" のように、見た目ファイルの units にある名前を書く。");
            case "enabled" or "visible":return this.IsFlagOrValue(Json,InRow);
            case "value" when Kind==UiKind.Toggle:return this.IsFlagOrValue(Json,InRow);
            case "value" when Kind is UiKind.Item or UiKind.Value:return this.IsShownValue(Json,InRow);
            case "value" or "max" or "min":return this.IsNumberOrValue(Json,InRow,false);
            case "step":return this.IsNumberOrValue(Json,InRow,true);
            case "pause":
                if(UiShape.IsFlag(Json)){ return true; }
                UiShape.Wrong(Json,"入り切りではない","true か false を書く。",Problems);
                return false;
            case "reveal":
                if(Json.Number>0f&&UiShape.IsNumber(Json)){ return true; }
                UiShape.Wrong(Json,"1 字の秒数ではない","0 より大きい秒数を書く。すぐに全部出すなら、この項目を消す。",Problems);
                return false;
            case "source":
                if(Json.Kind==JsonValueKind.String&&Json.Text.StartsWith('{')){ return this.IsOneValue(Json,InRow); }
                return UiShape.IsPath(Json,UiShape.Images,false,Problems);
            case "repeat":
                if(Json.Kind==JsonValueKind.String&&UiTemplate.IsIdentifier(Json.Text)){ return true; }
                UiShape.Wrong(Json,"繰り返す型ではない","{ } を付けずに、型の名前だけを書く。例：\"道具\"。",Problems);
                return false;
            case "sort":
                if(Json.Kind==JsonValueKind.String&&UiTemplate.Parse(Json.Text,out _) is [{ Type:UiTemplatePart.Row,Member.Length:>0 }]){ return true; }
                UiShape.Wrong(Json,"並べる値ではない","\"{行.項目}\" と書く。",Problems);
                return false;
            case "action" or "cancel":return this.IsAction(Json,Kind,InRow);
            default:return true;
        }
    }
    private bool IsText(UiJsonNode Json,bool InRow){
        if(Json.Kind!=JsonValueKind.String){
            UiShape.Wrong(Json,"字ではない","\"\" で囲んだ字を書く。",Problems);
            return false;
        }
        return this.ParseValues(Json,InRow) is not null;
    }
    private bool IsWord(UiJsonNode Json,string What,string Fix){
        if(Json.Kind==JsonValueKind.String&&UiNames.IsUsableName(Json.Text)){ return true; }
        UiShape.Wrong(Json,What+"ではない",Fix,Problems);
        return false;
    }
    private bool IsIcon(UiJsonNode Json){
        if(!this.IsWord(Json,"印の名前","\"save\" のように、見た目ファイルの icons にある名前を書く。")){ return false; }
        if(!UiLookTable.MadeIcons.Contains(Json.Text)){ return true; }
        UiShape.Wrong(Json,"エンジンが使う印の名前","別の名前にする。",Problems);
        return false;
    }
    private bool IsFlagOrValue(UiJsonNode Json,bool InRow){
        if(UiShape.IsFlag(Json)){ return true; }
        if(Json.Kind==JsonValueKind.String&&Json.Text.StartsWith('{')){ return this.IsOneValue(Json,InRow); }
        UiShape.Wrong(Json,"入り切りではない","true か false、または \"{型.項目}\" を書く。",Problems);
        return false;
    }
    private bool IsNumberOrValue(UiJsonNode Json,bool InRow,bool Positive){
        if(UiShape.IsNumber(Json)){
            if(!Positive||Json.Number>0f){ return true; }
            UiShape.Wrong(Json,"動く量にならない","0 より大きい数を書く。",Problems);
            return false;
        }
        if(Json.Kind==JsonValueKind.String&&Json.Text.StartsWith('{')){ return this.IsOneValue(Json,InRow); }
        UiShape.Wrong(Json,"数ではない","\"\" で囲まない数か、\"{型.項目}\" を書く。",Problems);
        return false;
    }
    /// <summary>字として見せる値。<c>{勇者.体力}/{勇者.最大体力}</c> のようなつなぎも書ける。</summary>
    private bool IsShownValue(UiJsonNode Json,bool InRow){
        if(Json.Kind!=JsonValueKind.String||!Json.Text.Contains('{')){ return this.IsNumberOrValue(Json,InRow,false); }
        return this.ParseValues(Json,InRow) is not null;
    }
    private bool IsOneValue(UiJsonNode Json,bool InRow){
        if(this.ParseValues(Json,InRow) is not { }Parts){ return false; }
        if(Parts.Count==1){ return true; }
        UiShape.Wrong(Json,"ここには値を 1 つだけ書ける","\"{型.項目}\" と書く。計算や条件は、C# で済ませた値を読む。",Problems);
        return false;
    }
    private IReadOnlyList<UiTemplatePart>?ParseValues(UiJsonNode Json,bool InRow){
        if(UiTemplate.Parse(Json.Text,out var Reason) is not { }Parts){
            UiShape.Wrong(Json,Reason.TrimEnd('。'),"値は \"{型.項目}\" と書き、} で閉じて終える。式は書けない。",Problems);
            return null;
        }
        if(Parts.Any(static Part=>Part is { Type:UiTemplatePart.Row,Member:"" })){
            UiShape.Wrong(Json,"{行} は Entity なので、字や数にできない","\"{行.項目}\" と書く。{行} は action で渡す時にだけ使う。",Problems);
            return null;
        }
        if(!InRow&&Parts.Any(static Part=>Part.Type==UiTemplatePart.Row)){
            this.RowOutside(Json);
            return null;
        }
        return Parts;
    }
    private void RowOutside(UiJsonNode Json)=>UiShape.Wrong(Json,"{行} を使えるのは、繰り返しの中だけ","この部品か、入れている group に \"repeat\": \"型の名前\" を書く。",Problems);

    private bool IsAction(UiJsonNode Json,UiKind Kind,bool InRow){
        const string Fix="C# で宣言したイベントの名前を \"保存する\" と書くか、{ \"event\": \"使う\", \"道具\": \"{行}\" } と書く。";
        if(Json.Kind==JsonValueKind.String&&UiTemplate.IsIdentifier(Json.Text)){ return true; }
        if(Json.Kind!=JsonValueKind.Object){
            UiShape.Wrong(Json,"知らせの書き方が違う",Fix,Problems);
            return false;
        }
        var Right=true;
        if(Json.Find("event") is not { }Event){
            Problems.Error(UiProblemKind.MissingEntry,Json.Location,"出すイベントが無い。","\"event\": \"イベントの名前\" を書く。");
            Right=false;
        }else if(Event.Kind!=JsonValueKind.String||!UiTemplate.IsIdentifier(Event.Text)){
            UiShape.Wrong(Event,"イベントの名前ではない",Fix,Problems);
            Right=false;
        }
        foreach(var Member in Json.Members.Where(static Member=>Member.Name!="event")){
            if(!UiTemplate.IsIdentifier(Member.Name)){
                Problems.Error(UiProblemKind.WrongValue,Member.Location,$"\"{Member.Name}\" は、イベントの項目の名前にならない。","C# のイベントに書いた項目の名前を書く。");
                Right=false;
            }else if(Member.Name=="値"&&Kind is UiKind.Toggle or UiKind.Slider){
                Problems.Error(UiProblemKind.WrongValue,Member.Location,"\"値\" には、エンジンが新しい値を入れる。","この項目を消す。");
                Right=false;
            }else if(!this.IsPassed(Member.Value,InRow)){
                Right=false;
            }
        }
        return Right;
    }
    /// <summary>イベントへ渡す値。<c>{行}</c> は、ここにだけ書ける。</summary>
    private bool IsPassed(UiJsonNode Json,bool InRow){
        if(UiShape.IsNumber(Json)||UiShape.IsFlag(Json)){ return true; }
        if(Json.Kind==JsonValueKind.String){
            if(!Json.Text.Contains('{')&&!Json.Text.Contains('}')){ return true; }
            if(Json.Text!="{"+UiTemplatePart.Row+"}"){ return this.IsOneValue(Json,InRow); }
            if(InRow){ return true; }
            this.RowOutside(Json);
            return false;
        }
        UiShape.Wrong(Json,"イベントへ渡せない","数、字、true、false、\"{型.項目}\"、\"{行}\" のどれかを書く。",Problems);
        return false;
    }

    private void CheckPlacement(UiPart Root){
        var Parts=Root.All.ToArray();
        var Outer=Parts.Where(static Part=>Part.IsOuterMenu).ToArray();
        foreach(var Second in Outer.Skip(1)){
            Problems.Error(UiProblemKind.Placement,Second.Location,$"一番外側の menu が 2 つある（{Outer[0].Location.Line} 行目と、ここ）。","一番外側の menu は 1 つにし、ほかはその中に入れる。");
        }
        foreach(var Second in Parts.Where(static Part=>Part.Values.ContainsKey("reveal")).Skip(1)){
            Problems.Error(UiProblemKind.Placement,Second.Values["reveal"].Location,"reveal のある text が 2 つある。","1 つの画面に 1 つまでにする。");
        }
        var Access=new Dictionary<(UiPart?,char),UiPart>();
        foreach(var Part in Parts){
            var Menu=Part.Ancestors.FirstOrDefault(static Owner=>Owner.Kind==UiKind.Menu);
            if(Outer.Length>0&&Menu is null&&Part.IsPressable){
                Problems.Error(UiProblemKind.Placement,Part.Location,$"「{Part.Name}」は押せるのに、メニューの外にある。",$"「{Outer[0].Name}」のメニューの中へ移す。押せない物にするなら、action を消した text にする。");
            }
            var Repeated=Part.Ancestors.FirstOrDefault(static Owner=>Owner.Values.ContainsKey("repeat"));
            if(Repeated is not null){
                this.CheckRepeated(Part);
            }
            if(!Part.Values.TryGetValue("access",out var Key)){ continue; }
            if(Repeated is not null||Part.Values.ContainsKey("repeat")){
                Problems.Error(UiProblemKind.DuplicateAccess,Key.Location,"繰り返しの行は、全部が同じ access になる。","repeat の中の access を消す。");
            }else if(!Access.TryAdd((Menu,char.ToUpperInvariant(Key.Text[0])),Part)){
                var First=Access[(Menu,char.ToUpperInvariant(Key.Text[0]))];
                Problems.Error(UiProblemKind.DuplicateAccess,Key.Location,$"access の \"{Key.Text}\" が、同じメニューの「{First.Name}」（{First.Location.Line} 行目）と重なる。","別の字にする。大文字と小文字は区別しない。");
            }
        }
    }
    private void CheckRepeated(UiPart Part){
        if(Part.Kind==UiKind.Menu){
            Problems.Error(UiProblemKind.Placement,Part.Location,"repeat の中に menu は置けない。","menu を repeat の外へ出す。");
        }
        if(Part.Values.TryGetValue("repeat",out var Again)){
            Problems.Error(UiProblemKind.Placement,Again.Location,"repeat の中に、別の repeat は置けない。","内側の repeat を消す。");
        }
        if(Part.Values.TryGetValue("reveal",out var Reveal)){
            Problems.Error(UiProblemKind.Placement,Reveal.Location,"repeat の中では、reveal のある text が行の数だけ出る。","reveal を消すか、text を repeat の外へ出す。");
        }
    }
}
