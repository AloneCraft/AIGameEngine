using System.Text;
using System.Text.Json;
using AIGameEngine.Core;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Ui;
/// <summary>
/// 画面と見た目の組の検査。見た目にだけある名前は見た目ファイルの行を、見た目に足りない物は画面ファイルの行を指す。
/// </summary>
public static class UiLookCheck{
    /// <summary>字体の幅が分からない時に使う、標準の焼き方の幅。大きさ 64 の字に対して 8 点。</summary>
    private const float StandardSpread=8f/64f;
    private const float DefaultSize=26f;
    /// <param name="Screens">この見た目を当てる画面。どの画面にも無い名前だけを誤りにするので、使う画面を全部渡す。</param>
    /// <param name="Assets">素材の検査をしない時は <see langword="null"/>。</param>
    /// <param name="Others">この見た目を当てるか分からない画面。名前を探す時だけ見る。</param>
    public static void Check(UiLook Look,IReadOnlyList<UiScreenDocument>Screens,IUiAssets?Assets,UiProblems Problems,IReadOnlyList<UiScreenDocument>?Others=null){
        if(Assets is not null){CheckFiles(Look,Assets,Problems);}
        if(Screens.Count==0){return;}
        CheckNames(Look,[.. Screens.Concat(Others??[]).SelectMany(static Screen=>Screen.Parts)],Problems);
        foreach(var Screen in Screens){new Pair(Look,Screen,Assets,Problems).Check();}
    }

    private static void CheckFiles(UiLook Look,IUiAssets Assets,UiProblems Problems){
        foreach(var File in Look.Written.Files){
            // エンジンに付いてくる字体は、ゲームのビルドで初めてゲームのフォルダーに入る。
            if(File.Text.StartsWith(UiShape.AssetsFolder,StringComparison.Ordinal)&&!Assets.Exists(File.Text)){
                Problems.Error(UiProblemKind.MissingFile,File.Location,T($"ファイル \"{File.Text}\" が無い。",$"File \"{File.Text}\" does not exist.",$"No existe el archivo \"{File.Text}\".",$"文件 \"{File.Text}\" 不存在。",$"파일 \"{File.Text}\"이(가) 없다."),T($"{UiShape.AssetsFolder} から始まる道と、大文字、小文字を確かめる。",$"Check the path starting from {UiShape.AssetsFolder} and the letter case.",$"Revise la ruta desde {UiShape.AssetsFolder} y las mayúsculas.",$"请检查以 {UiShape.AssetsFolder} 开头的路径和大小写。",$"{UiShape.AssetsFolder}부터 시작하는 경로와 대소문자를 확인한다."));
            }else if(File.Text.EndsWith(UiLookReader.Fonts,StringComparison.OrdinalIgnoreCase)&&File.Text.StartsWith(UiShape.AssetsFolder,StringComparison.Ordinal)&&Assets.Font(File.Text) is null){
                Problems.Error(UiProblemKind.WrongValue,File.Location,T($"字体 \"{File.Text}\" の中身を読めない。",$"Cannot read the font \"{File.Text}\".",$"No se puede leer la fuente \"{File.Text}\".",$"无法读取字体 \"{File.Text}\" 的内容。",$"글꼴 \"{File.Text}\"의 내용을 읽을 수 없다."),T("Cge font で焼き直す。","Bake it again with Cge font.","Vuelva a generarla con Cge font.","请用 Cge font 重新烘焙。","Cge font로 다시 굽는다."));
            }
        }
    }

    /// <summary>鍵で指せる形。入れ子のメニューは、行（item）と中身（menu）の 2 つになる。</summary>
    private static IEnumerable<string>KeysOf(UiPart Part){
        if(Part.Kind==UiKind.Unknown||Part.Name.Length==0){yield break;}
        if(Part is {Kind:UiKind.Menu,IsOuterMenu:false}){yield return "item#"+Part.Name;}
        yield return UiNames.Of(Part.Kind)+"#"+Part.Name;
    }

    private static void CheckNames(UiLook Look,UiPart[]Parts,UiProblems Problems){
        var Keys=Parts.SelectMany(KeysOf).ToHashSet(StringComparer.Ordinal);
        var Broken=Parts.Where(static Part=>Part.Kind==UiKind.Unknown).Select(static Part=>Part.Name).ToHashSet(StringComparer.Ordinal);
        void Check(UiSelector Selector,SourceLocation Location){
            if(Selector.Name.Length==0||Broken.Contains(Selector.Name)){return;}
            var Key=UiNames.Of(Selector.Kind)+"#"+Selector.Name;
            if(Keys.Contains(Key)){return;}
            var Same=Keys.Where(Item=>Item.EndsWith("#"+Selector.Name,StringComparison.Ordinal)).ToArray();
            if(Same.Length>0){
                Problems.Error(UiProblemKind.UnknownName,Location,T($"「{Selector.Name}」は {UiNames.Of(Selector.Kind)} ではない。",$"“{Selector.Name}” is not a {UiNames.Of(Selector.Kind)}.",$"«{Selector.Name}» no es {UiNames.Of(Selector.Kind)}.",$"“{Selector.Name}”不是{UiNames.Of(Selector.Kind)}。",$"‘{Selector.Name}’은(는) {UiNames.Of(Selector.Kind)}이(가) 아니다."),T($"\"{string.Join(T("\" か \"","\" or \"","\" o \"","\" 或 \"","\" 또는 \""),Same)}\" と書く。",$"Write \"{string.Join(T("\" か \"","\" or \"","\" o \"","\" 或 \"","\" 또는 \""),Same)}\".",$"Escriba \"{string.Join(T("\" か \"","\" or \"","\" o \"","\" 或 \"","\" 또는 \""),Same)}\".",$"请写成 \"{string.Join(T("\" か \"","\" or \"","\" o \"","\" 或 \"","\" 또는 \""),Same)}\"。",$"\"{string.Join(T("\" か \"","\" or \"","\" o \"","\" 或 \"","\" 또는 \""),Same)}\"(으)로 쓴다."));
                return;
            }
            var Prefix=UiNames.Of(Selector.Kind)+"#";
            Problems.Error(UiProblemKind.UnknownName,Location,T($"「{Selector.Name}」という {UiNames.Of(Selector.Kind)} は、渡した画面のどれにも無い。",$"There is no {UiNames.Of(Selector.Kind)} called “{Selector.Name}” in any given screen.",$"En ninguna pantalla dada existe {UiNames.Of(Selector.Kind)} «{Selector.Name}».",$"提供的画面中没有名为“{Selector.Name}”的{UiNames.Of(Selector.Kind)}。",$"‘{Selector.Name}’(이)라는 {UiNames.Of(Selector.Kind)}은(는) 넘긴 화면 어디에도 없다."),NameFix(Selector.Name,Keys.Where(Item=>Item.StartsWith(Prefix,StringComparison.Ordinal)).Select(Item=>Item[Prefix.Length..]),Prefix));
        }
        foreach(var ((Container,Selector),Rule) in Look.Written.Rules){
            if(Container is {}Outer){Check(Outer,Rule.Location);}
            Check(Selector,Rule.Location);
        }
        foreach(var Clip in Look.Written.Clips){Check(Clip.On,Clip.Location);}
        foreach(var (Menu,Location) in Look.Written.ViewMenus){
            if(!Keys.Contains("menu#"+Menu)&&!Broken.Contains(Menu)){
                Problems.Error(UiProblemKind.UnknownName,Location,T($"「{Menu}」というメニューは、渡した画面のどれにも無い。",$"There is no menu called “{Menu}” in any given screen.",$"En ninguna pantalla dada existe el menú «{Menu}».",$"提供的画面中没有名为“{Menu}”的菜单。",$"‘{Menu}’(이)라는 메뉴는 넘긴 화면 어디에도 없다."),NameFix(Menu,Parts.Where(static Part=>Part.Kind==UiKind.Menu).Select(static Part=>Part.Name),""));
            }
        }
        foreach(var (Name,Word) in Look.Written.Words){
            var Same=Parts.Where(Part=>Part.Name==Name).ToArray();
            if(Same.Length==0){
                Problems.Error(UiProblemKind.UnknownName,Word.Location,T($"「{Name}」という部品は、渡した画面のどれにも無い。",$"There is no part called “{Name}” in any given screen.",$"En ninguna pantalla dada existe la pieza «{Name}».",$"提供的画面中没有名为“{Name}”的部件。",$"‘{Name}’(이)라는 부품은 넘긴 화면 어디에도 없다."),NameFix(Name,Parts.Where(HasWords).Select(static Part=>Part.Name),""));
            }else if(Array.TrueForAll(Same,static Part=>Part.Kind!=UiKind.Unknown&&!HasWords(Part))){
                Problems.Error(UiProblemKind.UnknownName,Word.Location,T($"「{Name}」は {UiNames.Of(Same[0].Kind)} なので、字を持たない。",$"“{Name}” is a {UiNames.Of(Same[0].Kind)}, so it has no text.",$"«{Name}» es {UiNames.Of(Same[0].Kind)}, así que no tiene texto.",$"“{Name}”是{UiNames.Of(Same[0].Kind)}，没有文字。",$"‘{Name}’은(는) {UiNames.Of(Same[0].Kind)}(이)라 글자가 없다."),T("字のある部品の名前を書く。","Write the name of a part that has text.","Escriba el nombre de una pieza con texto.","请写有文字的部件名称。","글자가 있는 부품 이름을 쓴다."));
            }else if(Word.For is {}For&&Same.Select(static Part=>LiteralOf(Part)).ToArray() is var Texts&&Array.TrueForAll(Texts,Text=>Text is not null&&Text!=For.Text)){
                Problems.Warning(UiProblemKind.Unused,Word.Location,T($"「{Name}」の字は「{Texts[0]}」なので、「{For.Text}」への指定は使われない。",$"The text of “{Name}” is “{Texts[0]}”, so the setting for “{For.Text}” is not used.",$"El texto de «{Name}» es «{Texts[0]}», así que el ajuste para «{For.Text}» no se usa.",$"“{Name}”的文字是“{Texts[0]}”，因此针对“{For.Text}”的指定不会使用。",$"‘{Name}’의 글자는 ‘{Texts[0]}’(이)라서 ‘{For.Text}’에 대한 지정은 쓰이지 않는다."),T($"\"for\": \"{Texts[0]}\" と書く。",$"Write \"for\": \"{Texts[0]}\".",$"Escriba \"for\": \"{Texts[0]}\".",$"请写成 \"for\": \"{Texts[0]}\"。",$"\"for\": \"{Texts[0]}\"(으)로 쓴다."));
            }
        }
    }
    private static string NameFix(string Name,IEnumerable<string>Known,string Prefix){
        var Names=Known.Distinct().ToArray();
        if(UiWords.Near(Name,Names) is {}Near){Names=[Near];}
        else if(Names.Length>0){return UiWords.Fix(Prefix+Name,Names.Select(Item=>Prefix+Item));}
        if(Names.Length==0){return T("渡した画面に、同じ種類の部品が 1 つも無い。使う画面を全部渡しているかを確かめる。","The given screens have no part of the same kind. Check that all screens in use were passed.","En las pantallas dadas no hay piezas del mismo tipo. Compruebe que se pasaron todas.","提供的画面中没有同类部件。请确认已传入所有使用的画面。","넘긴 화면에 같은 종류의 부품이 하나도 없다. 쓰는 화면을 모두 넘겼는지 확인한다.");}
        return T($"\"{Prefix}{Names[0]}\" と書く。",$"Write \"{Prefix}{Names[0]}\".",$"Escriba \"{Prefix}{Names[0]}\".",$"请写成 \"{Prefix}{Names[0]}\"。",$"\"{Prefix}{Names[0]}\"(으)로 쓴다.");
    }
    /// <summary>手で字を決められる部品か。一番外側のメニューの字は <c>title</c> が出すので、入らない。</summary>
    private static bool HasWords(UiPart Part)=>Part.Kind is UiKind.Item or UiKind.Toggle or UiKind.Slider or UiKind.Text or UiKind.Value or UiKind.Gauge||Part is {Kind:UiKind.Menu,IsOuterMenu:false};
    /// <summary>書いてあるとおりに出る字。値や言葉の表から来るなら <see langword="null"/>。</summary>
    private static string?LiteralOf(UiPart Part){
        if(!Part.Values.TryGetValue("text",out var Text)||Text.Text.StartsWith('@')||Text.Text.Contains('{')){return null;}
        return Text.Text;
    }

    /// <summary>画面 1 つと見た目 1 つ。</summary>
    private sealed class Pair{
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
            foreach(var (Key,Rule) in this.Sheet.Rules){this.StatesByRule[Rule]=Key.Selector.State;}
        }
        internal void Check(){
            this.CheckKinds();
            foreach(var Part in this.Screen.Parts.Where(static Part=>Part.Kind!=UiKind.Unknown)){
                if(Part is {Kind:UiKind.Menu,IsOuterMenu:false}){this.CheckPart(Part,UiLookTarget.Row(Part));}
                this.CheckPart(Part,UiLookTarget.Of(Part));
            }
            this.CheckMadeTexts();
        }

        /// <summary>使っている種類の鍵が、1 つはあるか。</summary>
        private void CheckKinds(){
            if(this.Sheet.HasBrokenKey){return;}
            var Written=this.Sheet.Rules.Keys.Select(static Key=>Key.Selector.Kind).ToHashSet();
            foreach(var Part in this.Screen.Parts){
                if(Part is {Kind:UiKind.Menu,IsOuterMenu:false}){Require(UiKind.Item,Part);}
                if(Part.Kind is not (UiKind.Unknown or UiKind.Screen)){Require(Part.Kind,Part);}
            }
            void Require(UiKind Kind,UiPart Part){
                if(Written.Add(Kind)){
                    this.Problems.Error(UiProblemKind.MissingRule,Part.Location,T($"{UiNames.Of(Kind)} の見え方が、{this.Look.File} に 1 つも無い。",$"{this.Look.File} has no appearance for {UiNames.Of(Kind)}.",$"{this.Look.File} no define ningún aspecto para {UiNames.Of(Kind)}.",$"{this.Look.File} 中没有 {UiNames.Of(Kind)} 的外观。",$"{UiNames.Of(Kind)}의 모양이 {this.Look.File}에 하나도 없다."),T($"rules に \"{UiNames.Of(Kind)}\": {{ … }} を書く。",$"Write \"{UiNames.Of(Kind)}\": {{ … }} in rules.",$"Escriba \"{UiNames.Of(Kind)}\": {{ … }} en rules.",$"请在 rules 中写 \"{UiNames.Of(Kind)}\": {{ … }}。",$"rules에 \"{UiNames.Of(Kind)}\": {{ … }}를 쓴다."));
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
                    if(this.Look.Resolve(Target,State).Motions.GetValueOrDefault(State)?.GetValueOrDefault("letters.motion.each") is {}Each){
                        this.Problems.Error(UiProblemKind.Misplaced,Each.Location,T($"「{Part.Name}」には、画面ファイルに reveal がある。",$"The screen file has reveal for “{Part.Name}”.",$"El archivo de pantalla tiene reveal en «{Part.Name}».",$"画面文件中“{Part.Name}”有 reveal。",$"‘{Part.Name}’에는 화면 파일에 reveal이 있다."),T("each を消す。字の出る順番と速さは、画面ファイルの reveal が決める。","Remove each. The reveal in the screen file decides the order and speed of the text.","Quite each. El orden y la velocidad del texto los decide reveal en el archivo de pantalla.","请删除 each。文字出现顺序和速度由画面文件的 reveal 决定。","each를 지운다. 글자가 나오는 순서와 속도는 화면 파일의 reveal이 정한다."));
                    }
                }
            }
            var Shown=States.SelectMany(State=>this.ShownParts(Target,this.Look.Resolve(Target,State))).ToHashSet(StringComparer.Ordinal);
            if(Shown.Contains(UiLookTable.Icon)&&Part.Values.TryGetValue("icon",out var Icon)&&!this.Sheet.Icons.ContainsKey(Icon.Text)){
                this.Problems.Error(UiProblemKind.MissingIcon,Icon.Location,T($"印 \"{Icon.Text}\" の絵が、{this.Look.File} の icons に無い。",$"The picture of icon \"{Icon.Text}\" is not in icons of {this.Look.File}.",$"La imagen del icono \"{Icon.Text}\" no está en icons de {this.Look.File}.",$"{this.Look.File} 的 icons 中没有图标 \"{Icon.Text}\" 的图。",$"아이콘 \"{Icon.Text}\"의 그림이 {this.Look.File}의 icons에 없다."),UiWords.Fix(Icon.Text,this.Sheet.Icons.Keys)+T($"新しい印なら、icons に \"{Icon.Text}\": \"Assets/….png\" を足す。",$"For a new icon, add \"{Icon.Text}\": \"Assets/….png\" to icons.",$"Para un icono nuevo, añada \"{Icon.Text}\": \"Assets/….png\" a icons.",$"若是新图标，请在 icons 中添加 \"{Icon.Text}\": \"Assets/….png\"。",$"새 아이콘이면 icons에 \"{Icon.Text}\": \"Assets/….png\"를 추가한다."));
            }
            if(Shown.Contains(UiLookTable.Value)&&Part.Values.TryGetValue("unit",out var Unit)&&!this.Sheet.Units.ContainsKey(Unit.Text)){
                this.Problems.Error(UiProblemKind.MissingUnit,Unit.Location,T($"単位 \"{Unit.Text}\" の書き方が、{this.Look.File} の units に無い。",$"The format of unit \"{Unit.Text}\" is not in units of {this.Look.File}.",$"El formato de la unidad \"{Unit.Text}\" no está en units de {this.Look.File}.",$"{this.Look.File} 的 units 中没有单位 \"{Unit.Text}\" 的写法。",$"단위 \"{Unit.Text}\"의 표기가 {this.Look.File}의 units에 없다."),UiWords.Fix(Unit.Text,this.Sheet.Units.Keys)+T($"新しい単位なら、units に \"{Unit.Text}\": \"{{0}} …\" を足す。",$"For a new unit, add \"{Unit.Text}\": \"{{0}} …\" to units.",$"Para una unidad nueva, añada \"{Unit.Text}\": \"{{0}} …\" a units.",$"若是新单位，请在 units 中添加 \"{Unit.Text}\": \"{{0}} …\"。",$"새 단위면 units에 \"{Unit.Text}\": \"{{0}} …\"를 추가한다."));
            }
            foreach(var (Name,Text) in this.TextsOf(Part,Target)){
                if(Shown.Contains(Name)){this.CheckText(Target,Name,Text);}
            }
        }

        /// <summary>押せる物を隠したり、選ぶ順と違う向きに並べたりしていないか。</summary>
        private void CheckHiding(UiPart Part,UiLookTarget Target,UiResolvedLook Usual){
            var Holds=Target.Kind==UiKind.Group&&Part.All.Any(static Inner=>Inner.IsPressable);
            if(Holds&&Usual["layout"] is {}Layout){
                this.Problems.Error(UiProblemKind.Misplaced,Layout.Location,T($"「{Part.Name}」には押せる物があるので、向きを変えられない。",$"“{Part.Name}” contains pressable items, so its direction cannot be changed.",$"«{Part.Name}» tiene elementos pulsables, así que no se puede cambiar su dirección.",$"“{Part.Name}”中有可点按项目，无法改变方向。",$"‘{Part.Name}’에는 누를 수 있는 것이 있어 방향을 바꿀 수 없다."),T("layout を消す。いつも、入っている menu と同じ向きに並ぶ。矢印キーと見た目を合わせるため。","Remove layout. Items always line up in the same direction as the containing menu, so arrow keys match what you see.","Quite layout. Siempre se alinean igual que el menu que los contiene, para que las flechas coincidan con lo visto.","请删除 layout。它始终按所在 menu 的方向排列，以使方向键与外观一致。","layout을 지운다. 항상 들어 있는 menu와 같은 방향으로 늘어선다. 방향키와 모양을 맞추기 위해서다."));
            }
            if(!Holds&&!(Target.Kind==UiKind.Text&&Part.IsPressable)){return;}
            foreach(var State in UiNames.States.Prepend(UiStates.None)){
                if(this.Look.Resolve(Target,State)["show"] is {IsValid:true,Json.Kind:JsonValueKind.False}Show){
                    this.Problems.Error(UiProblemKind.Misplaced,Show.Location,T("押せる物が隠れる。","A pressable item would be hidden.","Se ocultaría un elemento pulsable.","可点按项目会被隐藏。","누를 수 있는 것이 숨는다."),T("show を消す。押せる物と、それを入れた group は隠せない。使えなくするのは、画面ファイルの enabled と visible。","Remove show. Pressable items and groups containing them cannot be hidden. To disable them, use enabled and visible in the screen file.","Quite show. Los elementos pulsables y los grupos que los contienen no se pueden ocultar. Para desactivarlos use enabled y visible del archivo de pantalla.","请删除 show。可点按项目及包含它们的 group 不能隐藏。要禁用请用画面文件的 enabled 和 visible。","show를 지운다. 누를 수 있는 것과 그것을 넣은 group은 숨길 수 없다. 쓸 수 없게 하려면 화면 파일의 enabled와 visible을 쓴다."));
                }
            }
        }

        /// <summary>同時に出うる飾りの順が重ならないか。状態は重なるので、全部の状態を合わせて見る。</summary>
        private void CheckDecors(UiLookTarget Target){
            var Decors=new Dictionary<string,UiDecorPlace>(StringComparer.Ordinal);
            foreach(var (_,Rule) in this.Look.Matching(Target,(UiStates)byte.MaxValue).OrderBy(static Item=>Item.Strength)){
                foreach(var (Path,Place) in Rule.Body.Decors){Decors[Path]=Place;}
            }
            if(Decors.Count>1){UiLookSheet.CheckOrders(this.Look.Resolve(Target,(UiStates)byte.MaxValue).Values,Decors,this.Problems);}
        }

        /// <summary>その姿で出る、中の部品。字が直接付く種類は、空の名前 1 つ。</summary>
        private IEnumerable<string>ShownParts(UiLookTarget Target,UiResolvedLook Resolved){
            if(Resolved["show"] is {IsValid:true,Json.Kind:JsonValueKind.False}){return [];}
            var Known=UiLookTable.PartsOf(Target.Kind);
            if(Known.Length==0){return [""];}
            var Names=UiLookTable.DefaultParts.Intersect(Known);
            if(Resolved["parts"] is {IsValid:true}Written){Names=UiLookReader.NamesIn(Written.Json);}
            return Names.Where(Name=>Resolved[Name+".show"] is not {IsValid:true,Json.Kind:JsonValueKind.False});
        }

        /// <summary>中の部品と、そこに出ると今分かっている字。</summary>
        private IEnumerable<(string Name,string Text)>TextsOf(UiPart Part,UiLookTarget Target){
            string Literal(string Name){
                if(!Part.Values.TryGetValue(Name,out var Json)||Json.Kind!=JsonValueKind.String||Json.Text.StartsWith('@')){return "";}
                return string.Concat((UiTemplate.Parse(Json.Text,out _)??[]).Select(static Run=>Run.Literal));
            }
            // 手で決めた字があれば、その字が出る。元の字が値や言葉の表から来るなら、どちらも出うる。
            var Main=Literal("text");
            if(this.Sheet.Words.GetValueOrDefault(Part.Name) is {For:{}For,Shown:{}Replaced}){
                if(LiteralOf(Part) is not {}Written){Main+=Replaced.Text;}
                else if(Written==For.Text){Main=Replaced.Text;}
            }
            if(Target.Kind==UiKind.Text){
                yield return ("",Main);
                yield break;
            }
            if(UiLookTable.PartsOf(Target.Kind).Length==0){yield break;}
            yield return (UiLookTable.Label,Main);
            yield return (UiLookTable.Help,Literal("help"));
            yield return (UiLookTable.Access,Literal("access"));
            var Value=Literal("value");
            if(Part.Values.TryGetValue("unit",out var Unit)){Value+=this.Sheet.Units.GetValueOrDefault(Unit.Text,"").Replace("{0}","");}
            yield return (UiLookTable.Value,Value);
        }

        /// <summary>エンジンが作る、メニューの名前と 1 行の説明。</summary>
        private void CheckMadeTexts(){
            foreach(var (Kind,Entry) in ((UiKind,string)[])[(UiKind.Title,"text"),(UiKind.HelpLine,"help")]){
                if(!this.Sheet.Rules.Keys.Any(Key=>Key.Selector.Kind==Kind)){continue;}
                foreach(var Part in this.Screen.Parts.Where(Part=>Kind!=UiKind.Title||Part.Kind==UiKind.Menu)){
                    if(Part.Values.TryGetValue(Entry,out var Json)&&!Json.Text.StartsWith('@')&&UiTemplate.Parse(Json.Text,out _) is {}Runs){
                        this.CheckText(UiLookTarget.Made(Kind),"",string.Concat(Runs.Select(static Run=>Run.Literal)));
                    }
                }
            }
        }

        /// <summary>出す字が字体にあり、縁が字体の持つ幅に収まるか。</summary>
        private void CheckText(UiLookTarget Target,string Name,string Text){
            var Prefix="";
            if(Name.Length>0){Prefix=Name+".";}
            // 字の大きさ、縁、字体を変える状態だけを、部分集合ビット反復で網羅する。
            var Changing=UiStates.None;
            foreach(var (_,Rule) in this.Look.Matching(Target,(UiStates)byte.MaxValue)){
                if(Rule.Body.Values.Keys.Any(static Path=>Path.EndsWith("font",StringComparison.Ordinal)||Path.EndsWith("size",StringComparison.Ordinal)||Path.EndsWith("outline.width",StringComparison.Ordinal))){Changing|=this.StateOf(Rule);}
            }
            var Mask=(int)Changing;
            for(var Active=Mask;;Active=(Active-1)&Mask){
                var Resolved=this.Look.Resolve(Target,(UiStates)Active);
                var Font=Resolved[Prefix+"font"];
                if(Font is {IsValid:false}){return;}
                this.CheckGlyphs(Target,Font,Text);
                this.CheckOutline(Resolved[Prefix+"size"],Resolved[Prefix+"outline.width"],Font);
                if(Active==0){break;}
            }
        }
        private UiStates StateOf(UiLookSheet.Rule Rule)=>this.StatesByRule[Rule];

        private void CheckGlyphs(UiLookTarget Target,UiLookValue?Font,string Text){
            foreach(var Path in PathsOf(Font)){
                if(Path.StartsWith(UiShape.FontsFolder,StringComparison.Ordinal)){
                    var Location=Font?.Location??this.Look.StrongestRule(Target);
                    if(Location is {}At&&Text.EnumerateRunes().Any(IsJapanese)){
                        this.Problems.Error(UiProblemKind.MissingGlyph,At,T("エンジンに付いてくる字体で、日本語を出そうとしている。","Japanese is being shown with the font bundled with the engine.","Se intenta mostrar japonés con la fuente incluida en el motor.","正试图用引擎自带的字体显示日语。","엔진에 딸려 오는 글꼴로 일본어를 표시하려 하고 있다."),T("日本語の字がある字体を \"font\": \"Assets/Fonts/….cgefont\" と書く。","Specify a font with Japanese characters as \"font\": \"Assets/Fonts/….cgefont\".","Indique una fuente con caracteres japoneses como \"font\": \"Assets/Fonts/….cgefont\".","请将含日语字符的字体写为 \"font\": \"Assets/Fonts/….cgefont\"。","일본어 글자가 있는 글꼴을 \"font\": \"Assets/Fonts/….cgefont\"로 쓴다."));
                    }
                }else if(this.Assets?.Font(Path) is {}Facts){
                    var Missing=Text.EnumerateRunes().Where(Letter=>!Rune.IsWhiteSpace(Letter)&&!Facts.Has(Letter.Value)).Distinct().ToArray();
                    if(Missing.Length>0){
                        this.Problems.Error(UiProblemKind.MissingGlyph,Font!.Location,T($"字体 {Path} に、使う字「{string.Concat(Missing.Take(20))}」が無い。",$"Font {Path} lacks the used characters “{string.Concat(Missing.Take(20))}”.",$"La fuente {Path} no tiene los caracteres usados «{string.Concat(Missing.Take(20))}».",$"字体 {Path} 中没有所用字符“{string.Concat(Missing.Take(20))}”。",$"글꼴 {Path}에 사용하는 글자 ‘{string.Concat(Missing.Take(20))}’이(가) 없다."),T("その字も入れて字体を焼き直すか、別の字体にする。","Bake the font again including them, or use another font.","Vuelva a generar la fuente incluyéndolos o use otra.","请把这些字符加入后重新烘焙字体，或换用其他字体。","그 글자도 넣어 글꼴을 다시 굽거나 다른 글꼴을 쓴다."));
                    }
                }
            }
        }
        private static bool IsJapanese(Rune Letter)=>Letter.Value>=0x2E80;
        /// <summary>選ばれうる字体の道。書いてなければ、エンジンに付いてくる字体。</summary>
        private static IEnumerable<string>PathsOf(UiLookValue?Font)=>Font?.Json.Kind switch{
            null=>[UiShape.FontsFolder],
            JsonValueKind.String=>[Font.Json.Text],
            _=>(Font.Json.Find("pick")??Font.Json.Find("cycle"))?.Items.Select(static Item=>Item.Text).Distinct()??[],
        };

        private void CheckOutline(UiLookValue?Size,UiLookValue?Outline,UiLookValue?Font){
            if(Outline is not {IsValid:true}||Size is {IsValid:false}){return;}
            var Least=DefaultSize;
            if(Size is not null){Least=NumbersOf(Size.Json).Min();}
            var Spread=PathsOf(Font).Select(Path=>this.Assets?.Font(Path)?.Spread??StandardSpread).Min();
            var Limit=Least*Spread;
            if(NumbersOf(Outline.Json).Max()>Limit+0.0001f){
                this.Problems.Error(UiProblemKind.ThickOutline,Outline.Location,T($"縁の太さ {UiShape.Shorten(Outline.Json)} は、大きさ {Least} の字に出せる幅を超える。",$"Outline width {UiShape.Shorten(Outline.Json)} exceeds what size {Least} text can draw.",$"El grosor de borde {UiShape.Shorten(Outline.Json)} supera lo que admite el texto de tamaño {Least}.",$"描边粗细 {UiShape.Shorten(Outline.Json)} 超过了大小 {Least} 的文字可呈现的宽度。",$"테두리 굵기 {UiShape.Shorten(Outline.Json)}은(는) 크기 {Least} 글자에 낼 수 있는 폭을 넘는다."),T($"{Limit:0.##} までにする。もっと太くするなら、字体を焼く時の Spread を増やす。",$"Use at most {Limit:0.##}. For thicker outlines, increase Spread when baking the font.",$"Como máximo {Limit:0.##}. Para más grosor, aumente Spread al generar la fuente.",$"请不超过 {Limit:0.##}。要更粗请在烘焙字体时增大 Spread。",$"{Limit:0.##}까지로 한다. 더 굵게 하려면 글꼴을 구울 때의 Spread를 늘린다."));
            }
        }
        private static IEnumerable<float>NumbersOf(UiJsonNode Json){
            if(Json.Kind==JsonValueKind.Number){return [Json.Number];}
            return (Json.Find("random")??Json.Find("pick")??Json.Find("cycle"))!.Items.Select(static Item=>Item.Number);
        }
    }
}
