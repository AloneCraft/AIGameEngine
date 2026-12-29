using System.Text;
using System.Text.Json;
using AIGameEngine.Core;
namespace AIGameEngine.Ui;
/// <summary>
/// 画面と見た目の組の検査。見た目にだけある名前は見た目ファイルの行を、見た目に足りない物は画面ファイルの行を指す。
/// </summary>
public static class UiLookCheck {
    /// <summary>字体の幅が分からない時に使う、標準の焼き方の幅。大きさ 64 の字に対して 8 点。</summary>
    private const float StandardSpread=8f/64f;
    private const float DefaultSize=26f;
    /// <param name="Screens">この見た目を当てる画面。どの画面にも無い名前だけを誤りにするので、使う画面を全部渡す。</param>
    /// <param name="Assets">素材の検査をしない時は <see langword="null"/>。</param>
    /// <param name="Others">この見た目を当てるか分からない画面。名前を探す時だけ見る。</param>
    public static void Check(UiLook Look,IReadOnlyList<UiScreenDocument>Screens,IUiAssets?Assets,UiProblems Problems,IReadOnlyList<UiScreenDocument>?Others=null){
        if(Assets is not null){ CheckFiles(Look,Assets,Problems); }
        if(Screens.Count==0){ return; }
        CheckNames(Look,[.. Screens.Concat(Others??[]).SelectMany(static Screen=>Screen.Parts)],Problems);
        foreach(var Screen in Screens){ new Pair(Look,Screen,Assets,Problems).Check(); }
    }

    private static void CheckFiles(UiLook Look,IUiAssets Assets,UiProblems Problems){
        foreach(var File in Look.Written.Files){
            // エンジンに付いてくる字体は、ゲームのビルドで初めてゲームのフォルダーに入る。
            if(File.Text.StartsWith(UiShape.AssetsFolder,StringComparison.Ordinal)&&!Assets.Exists(File.Text)){
                Problems.Error(UiProblemKind.MissingFile,File.Location,$"ファイル \"{File.Text}\" が無い。",$"{UiShape.AssetsFolder} から始まる道と、大文字、小文字を確かめる。");
            }else if(File.Text.EndsWith(UiLookReader.Fonts,StringComparison.OrdinalIgnoreCase)&&File.Text.StartsWith(UiShape.AssetsFolder,StringComparison.Ordinal)&&Assets.Font(File.Text) is null){
                Problems.Error(UiProblemKind.WrongValue,File.Location,$"字体 \"{File.Text}\" の中身を読めない。","Cge font で焼き直す。");
            }
        }
    }

    /// <summary>鍵で指せる形。入れ子のメニューは、行（item）と中身（menu）の 2 つになる。</summary>
    private static IEnumerable<string>KeysOf(UiPart Part){
        if(Part.Kind==UiKind.Unknown||Part.Name.Length==0){ yield break; }
        if(Part is { Kind:UiKind.Menu,IsOuterMenu:false }){ yield return "item#"+Part.Name; }
        yield return UiNames.Of(Part.Kind)+"#"+Part.Name;
    }

    private static void CheckNames(UiLook Look,UiPart[]Parts,UiProblems Problems){
        var Keys=Parts.SelectMany(KeysOf).ToHashSet(StringComparer.Ordinal);
        var Broken=Parts.Where(static Part=>Part.Kind==UiKind.Unknown).Select(static Part=>Part.Name).ToHashSet(StringComparer.Ordinal);
        void Check(UiSelector Selector,SourceLocation Location){
            if(Selector.Name.Length==0||Broken.Contains(Selector.Name)){ return; }
            var Key=UiNames.Of(Selector.Kind)+"#"+Selector.Name;
            if(Keys.Contains(Key)){ return; }
            var Same=Keys.Where(Item=>Item.EndsWith("#"+Selector.Name,StringComparison.Ordinal)).ToArray();
            if(Same.Length>0){
                Problems.Error(UiProblemKind.UnknownName,Location,$"「{Selector.Name}」は {UiNames.Of(Selector.Kind)} ではない。",$"\"{string.Join("\" か \"",Same)}\" と書く。");
                return;
            }
            var Prefix=UiNames.Of(Selector.Kind)+"#";
            Problems.Error(UiProblemKind.UnknownName,Location,$"「{Selector.Name}」という {UiNames.Of(Selector.Kind)} は、渡した画面のどれにも無い。",NameFix(Selector.Name,Keys.Where(Item=>Item.StartsWith(Prefix,StringComparison.Ordinal)).Select(Item=>Item[Prefix.Length..]),Prefix));
        }
        foreach(var ((Container,Selector),Rule) in Look.Written.Rules){
            if(Container is { }Outer){ Check(Outer,Rule.Location); }
            Check(Selector,Rule.Location);
        }
        foreach(var Clip in Look.Written.Clips){ Check(Clip.On,Clip.Location); }
        foreach(var (Menu,Location) in Look.Written.ViewMenus){
            if(!Keys.Contains("menu#"+Menu)&&!Broken.Contains(Menu)){
                Problems.Error(UiProblemKind.UnknownName,Location,$"「{Menu}」というメニューは、渡した画面のどれにも無い。",NameFix(Menu,Parts.Where(static Part=>Part.Kind==UiKind.Menu).Select(static Part=>Part.Name),""));
            }
        }
        foreach(var (Name,Word) in Look.Written.Words){
            var Same=Parts.Where(Part=>Part.Name==Name).ToArray();
            if(Same.Length==0){
                Problems.Error(UiProblemKind.UnknownName,Word.Location,$"「{Name}」という部品は、渡した画面のどれにも無い。",NameFix(Name,Parts.Where(HasWords).Select(static Part=>Part.Name),""));
            }else if(Array.TrueForAll(Same,static Part=>Part.Kind!=UiKind.Unknown&&!HasWords(Part))){
                Problems.Error(UiProblemKind.UnknownName,Word.Location,$"「{Name}」は {UiNames.Of(Same[0].Kind)} なので、字を持たない。","字のある部品の名前を書く。");
            }else if(Word.For is { }For&&Same.Select(static Part=>LiteralOf(Part)).ToArray() is var Texts&&Array.TrueForAll(Texts,Text=>Text is not null&&Text!=For.Text)){
                Problems.Warning(UiProblemKind.Unused,Word.Location,$"「{Name}」の字は「{Texts[0]}」なので、「{For.Text}」への指定は使われない。",$"\"for\": \"{Texts[0]}\" と書く。");
            }
        }
    }
    private static string NameFix(string Name,IEnumerable<string>Known,string Prefix){
        var Names=Known.Distinct().ToArray();
        if(UiWords.Near(Name,Names) is { }Near){ Names=[Near]; }
        else if(Names.Length>0){ return UiWords.Fix(Prefix+Name,Names.Select(Item=>Prefix+Item)); }
        if(Names.Length==0){ return "渡した画面に、同じ種類の部品が 1 つも無い。使う画面を全部渡しているかを確かめる。"; }
        return $"\"{Prefix}{Names[0]}\" と書く。";
    }
    /// <summary>手で字を決められる部品か。一番外側のメニューの字は <c>title</c> が出すので、入らない。</summary>
    private static bool HasWords(UiPart Part)=>Part.Kind is UiKind.Item or UiKind.Toggle or UiKind.Slider or UiKind.Text or UiKind.Value or UiKind.Gauge||Part is { Kind:UiKind.Menu,IsOuterMenu:false };
    /// <summary>書いてあるとおりに出る字。値や言葉の表から来るなら <see langword="null"/>。</summary>
    private static string?LiteralOf(UiPart Part){
        if(!Part.Values.TryGetValue("text",out var Text)||Text.Text.StartsWith('@')||Text.Text.Contains('{')){ return null; }
        return Text.Text;
    }

    /// <summary>画面 1 つと見た目 1 つ。</summary>
    private sealed class Pair {
        private readonly UiLook Look;
        private readonly UiScreenDocument Screen;
        private readonly IUiAssets?Assets;
        private readonly UiProblems Problems;
        private readonly UiLookSheet Sheet;
        private readonly Dictionary<UiLookSheet.Rule,UiStates>StatesByRule;

        internal Pair(UiLook Look,UiScreenDocument Screen,IUiAssets?Assets,UiProblems Problems){
            this.Look=Look;
            this.Screen=Screen;
            this.Assets=Assets;
            this.Problems=Problems;
            this.Sheet=Look.Written;
            this.StatesByRule=new(ReferenceEqualityComparer.Instance);
            foreach(var (Key,Rule) in this.Sheet.Rules){ this.StatesByRule[Rule]=Key.Selector.State; }
        }
        internal void Check(){
            this.CheckKinds();
            foreach(var Part in this.Screen.Parts.Where(static Part=>Part.Kind!=UiKind.Unknown)){
                if(Part is { Kind:UiKind.Menu,IsOuterMenu:false }){ this.CheckPart(Part,UiLookTarget.Row(Part)); }
                this.CheckPart(Part,UiLookTarget.Of(Part));
            }
            this.CheckMadeTexts();
        }

        /// <summary>使っている種類の鍵が、1 つはあるか。</summary>
        private void CheckKinds(){
            if(this.Sheet.HasBrokenKey){ return; }
            var Written=this.Sheet.Rules.Keys.Select(static Key=>Key.Selector.Kind).ToHashSet();
            foreach(var Part in this.Screen.Parts){
                if(Part is { Kind:UiKind.Menu,IsOuterMenu:false }){ Require(UiKind.Item,Part); }
                if(Part.Kind is not (UiKind.Unknown or UiKind.Screen)){ Require(Part.Kind,Part); }
            }
            void Require(UiKind Kind,UiPart Part){
                if(Written.Add(Kind)){
                    this.Problems.Error(UiProblemKind.MissingRule,Part.Location,$"{UiNames.Of(Kind)} の見え方が、{this.Look.File} に 1 つも無い。",$"rules に \"{UiNames.Of(Kind)}\": {{ … }} を書く。");
                }
            }
        }

        private void CheckPart(UiPart Part,UiLookTarget Target){
            var States=UiNames.States.Where(State=>(UiLookTable.StatesOf(Target.Kind)&State)!=0).Prepend(UiStates.None).ToArray();
            var Usual=this.Look.Resolve(Target,UiStates.None);
            this.CheckHiding(Part,Target,Usual);
            this.CheckDecors(Target);
            if(Part.Values.ContainsKey("reveal")){
                foreach(var State in States){
                    if(this.Look.Resolve(Target,State).Motions.GetValueOrDefault(State)?.GetValueOrDefault("letters.motion.each") is { }Each){
                        this.Problems.Error(UiProblemKind.Misplaced,Each.Location,$"「{Part.Name}」には、画面ファイルに reveal がある。","each を消す。字の出る順番と速さは、画面ファイルの reveal が決める。");
                    }
                }
            }
            var Shown=States.SelectMany(State=>this.ShownParts(Target,this.Look.Resolve(Target,State))).ToHashSet(StringComparer.Ordinal);
            if(Shown.Contains(UiLookTable.Icon)&&Part.Values.TryGetValue("icon",out var Icon)&&!this.Sheet.Icons.ContainsKey(Icon.Text)){
                this.Problems.Error(UiProblemKind.MissingIcon,Icon.Location,$"印 \"{Icon.Text}\" の絵が、{this.Look.File} の icons に無い。",UiWords.Fix(Icon.Text,this.Sheet.Icons.Keys)+$"新しい印なら、icons に \"{Icon.Text}\": \"Assets/….png\" を足す。");
            }
            if(Shown.Contains(UiLookTable.Value)&&Part.Values.TryGetValue("unit",out var Unit)&&!this.Sheet.Units.ContainsKey(Unit.Text)){
                this.Problems.Error(UiProblemKind.MissingUnit,Unit.Location,$"単位 \"{Unit.Text}\" の書き方が、{this.Look.File} の units に無い。",UiWords.Fix(Unit.Text,this.Sheet.Units.Keys)+$"新しい単位なら、units に \"{Unit.Text}\": \"{{0}} …\" を足す。");
            }
            foreach(var (Name,Text) in this.TextsOf(Part,Target)){
                if(Shown.Contains(Name)){ this.CheckText(Target,Name,Text); }
            }
        }

        /// <summary>押せる物を隠したり、選ぶ順と違う向きに並べたりしていないか。</summary>
        private void CheckHiding(UiPart Part,UiLookTarget Target,UiResolvedLook Usual){
            var Holds=Target.Kind==UiKind.Group&&Part.All.Any(static Inner=>Inner.IsPressable);
            if(Holds&&Usual["layout"] is { }Layout){
                this.Problems.Error(UiProblemKind.Misplaced,Layout.Location,$"「{Part.Name}」には押せる物があるので、向きを変えられない。","layout を消す。いつも、入っている menu と同じ向きに並ぶ。矢印キーと見た目を合わせるため。");
            }
            if(!Holds&&!(Target.Kind==UiKind.Text&&Part.IsPressable)){ return; }
            foreach(var State in UiNames.States.Prepend(UiStates.None)){
                if(this.Look.Resolve(Target,State)["show"] is { IsValid:true,Json.Kind:JsonValueKind.False }Show){
                    this.Problems.Error(UiProblemKind.Misplaced,Show.Location,"押せる物が隠れる。","show を消す。押せる物と、それを入れた group は隠せない。使えなくするのは、画面ファイルの enabled と visible。");
                }
            }
        }

        /// <summary>同時に出うる飾りの順が重ならないか。状態は重なるので、全部の状態を合わせて見る。</summary>
        private void CheckDecors(UiLookTarget Target){
            var Decors=new Dictionary<string,UiDecorPlace>(StringComparer.Ordinal);
            foreach(var (_,Rule) in this.Look.Matching(Target,(UiStates)byte.MaxValue).OrderBy(static Item=>Item.Strength)){
                foreach(var (Path,Place) in Rule.Body.Decors){ Decors[Path]=Place; }
            }
            if(Decors.Count>1){ UiLookSheet.CheckOrders(this.Look.Resolve(Target,(UiStates)byte.MaxValue).Values,Decors,this.Problems); }
        }

        /// <summary>その姿で出る、中の部品。字が直接付く種類は、空の名前 1 つ。</summary>
        private IEnumerable<string>ShownParts(UiLookTarget Target,UiResolvedLook Resolved){
            if(Resolved["show"] is { IsValid:true,Json.Kind:JsonValueKind.False }){ return []; }
            var Known=UiLookTable.PartsOf(Target.Kind);
            if(Known.Length==0){ return [""]; }
            var Names=UiLookTable.DefaultParts.Intersect(Known);
            if(Resolved["parts"] is { IsValid:true }Written){ Names=UiLookReader.NamesIn(Written.Json); }
            return Names.Where(Name=>Resolved[Name+".show"] is not { IsValid:true,Json.Kind:JsonValueKind.False });
        }

        /// <summary>中の部品と、そこに出ると今分かっている字。</summary>
        private IEnumerable<(string Name,string Text)>TextsOf(UiPart Part,UiLookTarget Target){
            string Literal(string Name){
                if(!Part.Values.TryGetValue(Name,out var Json)||Json.Kind!=JsonValueKind.String||Json.Text.StartsWith('@')){ return ""; }
                return string.Concat((UiTemplate.Parse(Json.Text,out _)??[]).Select(static Run=>Run.Literal));
            }
            // 手で決めた字があれば、その字が出る。元の字が値や言葉の表から来るなら、どちらも出うる。
            var Main=Literal("text");
            if(this.Sheet.Words.GetValueOrDefault(Part.Name) is { For:{ }For,Shown:{ }Replaced }){
                if(LiteralOf(Part) is not { }Written){ Main+=Replaced.Text; }
                else if(Written==For.Text){ Main=Replaced.Text; }
            }
            if(Target.Kind==UiKind.Text){
                yield return ("",Main);
                yield break;
            }
            if(UiLookTable.PartsOf(Target.Kind).Length==0){ yield break; }
            yield return (UiLookTable.Label,Main);
            yield return (UiLookTable.Help,Literal("help"));
            yield return (UiLookTable.Access,Literal("access"));
            var Value=Literal("value");
            if(Part.Values.TryGetValue("unit",out var Unit)){ Value+=this.Sheet.Units.GetValueOrDefault(Unit.Text,"").Replace("{0}",""); }
            yield return (UiLookTable.Value,Value);
        }

        /// <summary>エンジンが作る、メニューの名前と 1 行の説明。</summary>
        private void CheckMadeTexts(){
            foreach(var (Kind,Entry) in ((UiKind,string)[])[(UiKind.Title,"text"),(UiKind.HelpLine,"help")]){
                if(!this.Sheet.Rules.Keys.Any(Key=>Key.Selector.Kind==Kind)){ continue; }
                foreach(var Part in this.Screen.Parts.Where(Part=>Kind!=UiKind.Title||Part.Kind==UiKind.Menu)){
                    if(Part.Values.TryGetValue(Entry,out var Json)&&!Json.Text.StartsWith('@')&&UiTemplate.Parse(Json.Text,out _) is { }Runs){
                        this.CheckText(UiLookTarget.Made(Kind),"",string.Concat(Runs.Select(static Run=>Run.Literal)));
                    }
                }
            }
        }

        /// <summary>出す字が字体にあり、縁が字体の持つ幅に収まるか。</summary>
        private void CheckText(UiLookTarget Target,string Name,string Text){
            var Prefix="";
            if(Name.Length>0){ Prefix=Name+"."; }
            // 字の大きさ、縁、字体を変える状態だけを、部分集合ビット反復で網羅する。
            var Changing=UiStates.None;
            foreach(var (_,Rule) in this.Look.Matching(Target,(UiStates)byte.MaxValue)){
                if(Rule.Body.Values.Keys.Any(static Path=>Path.EndsWith("font",StringComparison.Ordinal)||Path.EndsWith("size",StringComparison.Ordinal)||Path.EndsWith("outline.width",StringComparison.Ordinal))){ Changing|=this.StateOf(Rule); }
            }
            var Mask=(int)Changing;
            for(var Active=Mask;;Active=(Active-1)&Mask){
                var Resolved=this.Look.Resolve(Target,(UiStates)Active);
                var Font=Resolved[Prefix+"font"];
                if(Font is { IsValid:false }){ return; }
                this.CheckGlyphs(Target,Font,Text);
                this.CheckOutline(Resolved[Prefix+"size"],Resolved[Prefix+"outline.width"],Font);
                if(Active==0){ break; }
            }
        }
        private UiStates StateOf(UiLookSheet.Rule Rule)=>this.StatesByRule[Rule];

        private void CheckGlyphs(UiLookTarget Target,UiLookValue?Font,string Text){
            foreach(var Path in PathsOf(Font)){
                if(Path.StartsWith(UiShape.FontsFolder,StringComparison.Ordinal)){
                    var Location=Font?.Location??this.Look.StrongestRule(Target);
                    if(Location is { }At&&Text.EnumerateRunes().Any(IsJapanese)){
                        this.Problems.Error(UiProblemKind.MissingGlyph,At,"エンジンに付いてくる字体で、日本語を出そうとしている。","日本語の字がある字体を \"font\": \"Assets/Fonts/….cgefont\" と書く。");
                    }
                }else if(this.Assets?.Font(Path) is { }Facts){
                    var Missing=Text.EnumerateRunes().Where(Letter=>!Rune.IsWhiteSpace(Letter)&&!Facts.Has(Letter.Value)).Distinct().ToArray();
                    if(Missing.Length>0){
                        this.Problems.Error(UiProblemKind.MissingGlyph,Font!.Location,$"字体 {Path} に、使う字「{string.Concat(Missing.Take(20))}」が無い。","その字も入れて字体を焼き直すか、別の字体にする。");
                    }
                }
            }
        }
        private static bool IsJapanese(Rune Letter)=>Letter.Value>=0x2E80;
        /// <summary>選ばれうる字体の道。書いてなければ、エンジンに付いてくる字体。</summary>
        private static IEnumerable<string>PathsOf(UiLookValue?Font)=>Font?.Json.Kind switch {
            null=>[UiShape.FontsFolder],
            JsonValueKind.String=>[Font.Json.Text],
            _=>(Font.Json.Find("pick")??Font.Json.Find("cycle"))?.Items.Select(static Item=>Item.Text).Distinct()??[],
        };

        private void CheckOutline(UiLookValue?Size,UiLookValue?Outline,UiLookValue?Font){
            if(Outline is not { IsValid:true }||Size is { IsValid:false }){ return; }
            var Least=DefaultSize;
            if(Size is not null){ Least=NumbersOf(Size.Json).Min(); }
            var Spread=PathsOf(Font).Select(Path=>this.Assets?.Font(Path)?.Spread??StandardSpread).Min();
            var Limit=Least*Spread;
            if(NumbersOf(Outline.Json).Max()>Limit+0.0001f){
                this.Problems.Error(UiProblemKind.ThickOutline,Outline.Location,$"縁の太さ {UiShape.Shorten(Outline.Json)} は、大きさ {Least} の字に出せる幅を超える。",$"{Limit:0.##} までにする。もっと太くするなら、字体を焼く時の Spread を増やす。");
            }
        }
        private static IEnumerable<float>NumbersOf(UiJsonNode Json){
            if(Json.Kind==JsonValueKind.Number){ return [Json.Number]; }
            return (Json.Find("random")??Json.Find("pick")??Json.Find("cycle"))!.Items.Select(static Item=>Item.Number);
        }
    }
}
