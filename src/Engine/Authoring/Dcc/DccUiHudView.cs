using System.Globalization;
using System.Numerics;
using System.Text;
using AIGameEngine.Ui;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>編集中の画面を、ゲームと同じ計算で並べた結果。場所は、見た目ファイルと同じ単位。</summary>
internal sealed record DccUiHudView(Vector2 Canvas,IReadOnlyList<UiDraw> Draws,IReadOnlyDictionary<string,(Vector2 Place,Vector2 Size)> Boxes,IReadOnlyList<string> Issues);

public static partial class DccUiHudEngine{
    /// <summary>画面の端に空けておく割合。</summary>
    private const float EdgeShare=0.04f;
    /// <summary>押す部品の、縦と横の一番小さい長さ。</summary>
    internal const float SmallestPress=64f;

    /// <summary>書き出す 2 つのファイル、選んだ字体、見つけた間違い。</summary>
    internal sealed record Export(string Screen,string Look,string Font,UiScreenDocument? Document,UiLook? Style,IReadOnlyList<string> Errors);

    /// <summary>画面に出す字の全部。言葉の表から引く文は、表にある全部の言語を入れる。</summary>
    private static string LettersOf(DccUiHudRecipe Recipe,DccUiHudFiles Files,out string FromTable){
        var Own=new StringBuilder(" 0123456789.-—");
        foreach(var Element in Recipe.Elements){Own.Append(Element.Text);}
        var Others=new StringBuilder();
        if(ReadTable(Recipe,Files) is {} Table){
            foreach(var Language in Table.Languages){
                foreach(var Element in Recipe.Elements){
                    if(Element.TextKey.Length>0){Others.Append(Table.Get(Language,Element.TextKey));}
                }
            }
        }
        FromTable=Others.ToString();
        return Own.Replace("\n","").ToString();
    }
    private static TextTable? ReadTable(DccUiHudRecipe Recipe,DccUiHudFiles Files){
        if(Recipe.TextTable.Length==0||Files.Read(Recipe.TextTable) is not {} Bytes){return null;}
        try{return TextTable.Parse(Bytes);}
        catch(FormatException){return null;}
    }

    /// <summary>書き出して、ゲームのビルドと同じ検査にかける。</summary>
    internal static Export Compile(DccUiHudRecipe Recipe,DccUiHudFiles Files,Paths Served){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Errors=Mistakes(Recipe,Files);
        if(Errors.Count>0){return new("","","",null,null,Errors);}
        var Letters=LettersOf(Recipe,Files,out var FromTable);
        var Font=Files.ChooseFont(Recipe.FontPath,Letters);
        // 言葉の表の字まで全部そろう字体があれば、そちらを使う。
        if(Recipe.FontPath.Length==0&&FromTable.Length>0&&Files.MissingLetters(Font,FromTable).Length>0){
            var Wider=Files.ChooseFont("",Letters+FromTable);
            if(Files.MissingLetters(Wider,Letters).Length==0&&Files.MissingLetters(Wider,FromTable).Length<Files.MissingLetters(Font,FromTable).Length){Font=Wider;}
        }
        var Screen=ExportCgeUiJson(Recipe);
        var Look=ExportCgeUiThemeJson(Recipe,Font,Served);
        var Problems=new UiProblems();
        var Document=UiScreenDocument.Read(Encoding.UTF8.GetBytes(Screen),Served.Screen,Problems);
        var Style=UiLook.Read(Encoding.UTF8.GetBytes(Look),Served.Look,static _=>null,Problems);
        if(Document!=null&&Style!=null){UiLookCheck.Check(Style,[Document],new WithSounds(Files,Served),Problems);}
        return new(Screen,Look,Font,Document,Style,[..Problems.Items.Where(static Item=>Item.Severity==Core.DiagnosticSeverity.Error).Select(static Item=>Item.Message+" "+Item.Fix)]);
    }
    /// <summary>操作音はこれから書くので、もうある物として調べる。</summary>
    private sealed class WithSounds(DccUiHudFiles Files,Paths Served):IUiAssets{
        public bool Exists(string Path_)=>Path_==Served.Confirm||Path_==Served.Cancel||Files.Exists(Path_);
        public UiFontFacts? Font(string Path_)=>Files.Font(Path_);
    }

    /// <summary>ゲームのファイルにする前に分かる間違い。</summary>
    private static List<string> Mistakes(DccUiHudRecipe Recipe,DccUiHudFiles Files){
        var Result=new List<string>();
        var Names=new HashSet<string>(StringComparer.Ordinal);
        void Color(string Written,string What){
            try{UiColor.Parse(Written);}
            catch(FormatException){Result.Add(T($"{What}の色「{Written}」は、#RRGGBB か #RRGGBBAA で書いてください。",$"{What}: write the color “{Written}” as #RRGGBB or #RRGGBBAA.",$"{What}: escriba el color «{Written}» como #RRGGBB o #RRGGBBAA.",$"{What}的颜色“{Written}”请用 #RRGGBB 或 #RRGGBBAA 书写。",$"{What}의 색 ‘{Written}’은(는) #RRGGBB 또는 #RRGGBBAA로 쓰세요."));}
        }
        Color(Recipe.AccentHex,T("強調","Accent","Acento","强调","강조"));
        Color(Recipe.PanelHex,T("面","Panel","Panel","面板","면"));
        Color(Recipe.LowHex,T("残り少ない目盛り","Low gauge","Medidor bajo","所剩无几的量表","얼마 남지 않은 게이지"));
        if(Recipe.BackgroundHex.Length>0){Color(Recipe.BackgroundHex,T("背景","Background","Fondo","背景","배경"));}
        if(Recipe.OpenEvent.Length>0&&!IsEventName(Recipe.OpenEvent)){Result.Add(T($"開く合図「{Recipe.OpenEvent}」は、C# の名前にできません。字、数字、「_」だけで書いてください。",$"The open signal “{Recipe.OpenEvent}” cannot be a C# name. Use only letters, digits and “_”.",$"La señal de apertura «{Recipe.OpenEvent}» no puede ser un nombre de C#. Use solo letras, dígitos y «_».",$"打开信号“{Recipe.OpenEvent}”不能用作 C# 名称。只能使用字母、数字和“_”。",$"여는 신호 ‘{Recipe.OpenEvent}’은(는) C# 이름으로 쓸 수 없습니다. 글자, 숫자, ‘_’만 사용하세요."));}
        if(Recipe.Elements.Count==0){Result.Add(T("部品が 1 つもありません。","There are no parts.","No hay ningún elemento.","没有任何部件。","부품이 하나도 없습니다."));}
        foreach(var Element in Recipe.Elements){
            var Where=T($"部品「{Element.Name}」",$"Part “{Element.Name}”",$"Elemento «{Element.Name}»",$"部件“{Element.Name}”",$"부품 ‘{Element.Name}’");
            if(!UiNames.IsUsableName(Element.Name)){
                Result.Add(T($"{Where}の名前には、空、「/」「:」「#」「@」、前後の空白を使えません。",$"{Where}: the name cannot be empty, contain “/” “:” “#” “@”, or have surrounding spaces.",$"{Where}: el nombre no puede estar vacío, contener «/» «:» «#» «@» ni tener espacios alrededor.",$"{Where}的名称不能为空，不能含“/”“:”“#”“@”或前后空格。",$"{Where}의 이름에는 빈 값, ‘/’ ‘:’ ‘#’ ‘@’, 앞뒤 공백을 쓸 수 없습니다."));
                continue;
            }
            if(!Names.Add(DccUiHudSource.Identifier(Element.Name))){Result.Add(T($"{Where}と同じ名前の部品があります。別の名前にしてください。",$"{Where}: another part has the same name. Use a different name.",$"{Where}: hay otro elemento con el mismo nombre. Use otro nombre.",$"{Where}存在同名部件。请换一个名称。",$"{Where}와(과) 같은 이름의 부품이 있습니다. 다른 이름을 쓰세요."));}
            if(!DccUiElementDef.Kinds.Contains(Element.Kind)){Result.Add(T($"{Where}の種類「{Element.Kind}」はありません。",$"{Where}: there is no kind “{Element.Kind}”.",$"{Where}: no existe el tipo «{Element.Kind}».",$"{Where}的种类“{Element.Kind}”不存在。",$"{Where}의 종류 ‘{Element.Kind}’은(는) 없습니다."));}
            if(!DccUiElementDef.Places.Contains(Element.Place)){Result.Add(T($"{Where}の基準の場所「{Element.Place}」はありません。",$"{Where}: there is no anchor place “{Element.Place}”.",$"{Where}: no existe la posición de referencia «{Element.Place}».",$"{Where}的基准位置“{Element.Place}”不存在。",$"{Where}의 기준 위치 ‘{Element.Place}’은(는) 없습니다."));}
            if(!(Element.Width>0f&&Element.Height>0f)||!float.IsFinite(Element.Width+Element.Height+Element.X+Element.Y)){Result.Add(T($"{Where}の大きさは、0 より大きくしてください。",$"{Where}: the size must be greater than 0.",$"{Where}: el tamaño debe ser mayor que 0.",$"{Where}的大小须大于 0。",$"{Where}의 크기는 0보다 커야 합니다."));}
            if(Element.Kind==DccUiElementDef.Image){
                if(!Files.Exists(Element.Source)){Result.Add(T($"{Where}の絵「{Element.Source}」がゲームにありません。",$"{Where}: the picture “{Element.Source}” is not in the game.",$"{Where}: la imagen «{Element.Source}» no está en el juego.",$"游戏中没有{Where}的图“{Element.Source}”。",$"{Where}의 그림 ‘{Element.Source}’이(가) 게임에 없습니다."));}
                continue;
            }
            if(!(Element.TextSize>0f)){Result.Add(T($"{Where}の字の大きさは、0 より大きくしてください。",$"{Where}: the text size must be greater than 0.",$"{Where}: el tamaño del texto debe ser mayor que 0.",$"{Where}的文字大小须大于 0。",$"{Where}의 글자 크기는 0보다 커야 합니다."));}
            Color(Element.TextHex,Where+T("の字"," text"," (texto)","的文字"," 글자"));
            if(Element.FillHex.Length>0&&Element.FillHex!=DccUiElementDef.NoFill){Color(Element.FillHex,Where+T("の面"," fill"," (fondo)","的面"," 면"));}
            if(Element.Kind!=DccUiElementDef.Gauge&&Element.Text.Length==0){Result.Add(T($"{Where}の文字が空です。",$"{Where}: the text is empty.",$"{Where}: el texto está vacío.",$"{Where}的文字为空。",$"{Where}의 글자가 비어 있습니다."));}
            if(Element.TextKey.Length>0&&Recipe.TextTable.Length==0){Result.Add(T($"{Where}は言葉の表から文を引きますが、言葉の表を選んでいません。",$"{Where} takes its text from a word table, but no table is selected.",$"{Where} toma el texto de una tabla de palabras, pero no hay ninguna elegida.",$"{Where}从文本表取文字，但未选择文本表。",$"{Where}은(는) 단어 표에서 글을 가져오지만 단어 표를 고르지 않았습니다."));}
            if(Element.Kind==DccUiElementDef.Item&&!IsEventName(Element.ActionEvent)){Result.Add(T($"{Where}の合図「{Element.ActionEvent}」は、C# の名前にできません。字、数字、「_」だけで書いてください。",$"{Where}: the signal “{Element.ActionEvent}” cannot be a C# name. Use only letters, digits and “_”.",$"{Where}: la señal «{Element.ActionEvent}» no puede ser un nombre de C#. Use solo letras, dígitos y «_».",$"{Where}的信号“{Element.ActionEvent}”不能用作 C# 名称。只能使用字母、数字和“_”。",$"{Where}의 신호 ‘{Element.ActionEvent}’은(는) C# 이름으로 쓸 수 없습니다. 글자, 숫자, ‘_’만 사용하세요."));}
            if(Element.Kind==DccUiElementDef.Gauge){
                foreach(var Written in new[]{Element.Value,Element.Maximum}){
                    if(!Written.StartsWith('{')&&!float.TryParse(Written,NumberStyles.Float,CultureInfo.InvariantCulture,out _)){Result.Add(T($"{Where}の値「{Written}」は、数か {{型.項目}} で書いてください。",$"{Where}: write the value “{Written}” as a number or {{Type.Member}}.",$"{Where}: escriba el valor «{Written}» como número o {{Tipo.Miembro}}.",$"{Where}的值“{Written}”请写成数字或 {{类型.项目}}。",$"{Where}의 값 ‘{Written}’은(는) 숫자나 {{타입.항목}}으로 쓰세요."));}
                }
            }
        }
        // 合図は 1 つずつ C# のファイルになる。Windows では、大文字と小文字だけが違う名前は同じファイルになる。
        foreach(var Same in DccUiHudSource.Events(Recipe).GroupBy(static Event=>Event,StringComparer.OrdinalIgnoreCase).Where(static Group=>Group.Count()>1)){
            Result.Add(T($"合図「{string.Join(T("」と「","” and “","» y «","”和“","’와 ‘"),Same)}」は、大文字と小文字だけが違います。別の名前にしてください。",$"The signals “{string.Join(T("」と「","” and “","» y «","”和“","’와 ‘"),Same)}” differ only in letter case. Use different names.",$"Las señales «{string.Join(T("」と「","” and “","» y «","”和“","’와 ‘"),Same)}» solo difieren en mayúsculas y minúsculas. Use nombres distintos.",$"信号“{string.Join(T("」と「","” and “","» y «","”和“","’와 ‘"),Same)}”仅大小写不同。请换一个名称。",$"신호 ‘{string.Join(T("」と「","” and “","» y «","”和“","’와 ‘"),Same)}’은(는) 대소문자만 다릅니다. 다른 이름을 쓰세요."));
        }
        return Result;
    }
    private static bool IsEventName(string Text)=>Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(Text)
        &&Microsoft.CodeAnalysis.CSharp.SyntaxFacts.GetKeywordKind(Text)==Microsoft.CodeAnalysis.CSharp.SyntaxKind.None;

    /// <summary>編集中の画面を、ゲームと同じ並べ方と描き方で作る。</summary>
    internal static DccUiHudView View(DccUiHudRecipe Recipe,DccUiHudFiles Files,bool IsPortrait,string Language=""){
        var Canvas=Files.Canvas;
        // ドット絵の画面は、端末を縦にしても点の数が変わらない。
        if(IsPortrait&&!Files.IsPixelScreen){Canvas=new(Canvas.Y,Canvas.X);}
        var Smallest=SmallestPress*MathF.Min(Canvas.X,Canvas.Y)/1080f;
        var Made=Compile(Recipe,Files,PathsOf(Recipe));
        if(Made.Document==null||Made.Style==null||Made.Errors.Count>0){return new(Canvas,[],new Dictionary<string,(Vector2,Vector2)>(),Made.Errors);}
        var Menu=new UiMenu(Made.Document,Made.Style);
        Menu.Refresh(new EditedValues(Recipe,ReadTable(Recipe,Files),Language));
        // 選んだ姿では縁取りが変わる。編集の絵は、ふだんの姿にする。
        var At=Menu.Settle(new("",""));
        var Layout=UiMenuLayout.Create(Menu,At,Canvas,Files.Measure);
        var Draws=new List<UiDraw>();
        UiMenuPainter.Paint(Menu,At with{Selected=""},Layout,"","",Files.Measure,Draws);
        var Boxes=new Dictionary<string,(Vector2 Place,Vector2 Size)>(StringComparer.Ordinal);
        var Issues=new List<string>();
        var Press=new List<(string Name,Vector2 Place,Vector2 Size)>();
        foreach(var Element in Recipe.Elements){
            if(Layout.Row(FrameName(Element)) is not {} Box){continue;}
            Boxes[Element.Name]=(Box.Place,Box.Size);
            var Edge=Canvas*EdgeShare;
            var End=Box.Place+Box.Size;
            if(Box.Place.X<Edge.X||Box.Place.Y<Edge.Y||End.X>Canvas.X-Edge.X||End.Y>Canvas.Y-Edge.Y){Issues.Add(T($"「{Element.Name}」が画面の端に近すぎるか、はみ出しています。",$"“{Element.Name}” is too close to the screen edge or extends past it.",$"«{Element.Name}» está demasiado cerca del borde de la pantalla o se sale.",$"“{Element.Name}”离画面边缘太近或超出画面。",$"‘{Element.Name}’이(가) 화면 가장자리에 너무 가깝거나 벗어났습니다."));}
            if(Overflows(Box,Box.Place,End)){Issues.Add(T($"「{Element.Name}」の字が枠からはみ出しています。",$"The text of “{Element.Name}” extends past its frame.",$"El texto de «{Element.Name}» se sale del marco.",$"“{Element.Name}”的文字超出了框。",$"‘{Element.Name}’의 글자가 틀을 벗어났습니다."));}
            if(Element.Kind!=DccUiElementDef.Item){continue;}
            if(Box.Size.X<Smallest||Box.Size.Y<Smallest){Issues.Add(T($"「{Element.Name}」は小さくて指で押しにくい大きさです。縦も横も {Smallest:0} 以上にしてください。",$"“{Element.Name}” is too small to tap easily. Make both width and height at least {Smallest:0}.",$"«{Element.Name}» es demasiado pequeño para tocarlo. Ancho y alto deben ser al menos {Smallest:0}.",$"“{Element.Name}”太小，手指难以点按。宽高请至少为 {Smallest:0}。",$"‘{Element.Name}’은(는) 작아서 손가락으로 누르기 어렵습니다. 가로세로 모두 {Smallest:0} 이상으로 하세요."));}
            foreach(var Other in Press){
                if(Box.Place.X<Other.Place.X+Other.Size.X&&Other.Place.X<End.X&&Box.Place.Y<Other.Place.Y+Other.Size.Y&&Other.Place.Y<End.Y){Issues.Add(T($"「{Other.Name}」と「{Element.Name}」の押す場所が重なっています。",$"The tap areas of “{Other.Name}” and “{Element.Name}” overlap.",$"Las zonas pulsables de «{Other.Name}» y «{Element.Name}» se superponen.",$"“{Other.Name}”与“{Element.Name}”的点按区域重叠。",$"‘{Other.Name}’과(와) ‘{Element.Name}’의 누르는 영역이 겹칩니다."));}
            }
            Press.Add((Element.Name,Box.Place,Box.Size));
        }
        if(Recipe.TextTable.Length>0&&ReadTable(Recipe,Files)==null){Issues.Add(T($"言葉の表「{Recipe.TextTable}」を読めません。",$"Cannot read the word table “{Recipe.TextTable}”.",$"No se puede leer la tabla de palabras «{Recipe.TextTable}».",$"无法读取文本表“{Recipe.TextTable}”。",$"단어 표 ‘{Recipe.TextTable}’을(를) 읽을 수 없습니다."));}
        LettersOf(Recipe,Files,out var FromTable);
        if(Files.MissingLetters(Made.Font,FromTable) is {Length:>0} Missing){Issues.Add(T($"言葉の表の字のうち、字体に無い物があります：{Missing[..Math.Min(Missing.Length,20)]}",$"Some characters in the word table are missing from the font: {Missing[..Math.Min(Missing.Length,20)]}",$"Faltan en la fuente algunos caracteres de la tabla de palabras: {Missing[..Math.Min(Missing.Length,20)]}",$"文本表中有字体缺少的字符：{Missing[..Math.Min(Missing.Length,20)]}",$"단어 표의 글자 중 글꼴에 없는 것이 있습니다: {Missing[..Math.Min(Missing.Length,20)]}"));}
        return new(Canvas,Draws,Boxes,Issues);
    }
    private static bool Overflows(UiBox Box,Vector2 Start,Vector2 End){
        foreach(var Child in Box.Children){
            if(Child.Text.Length>1&&(Child.Place.X<Start.X-1f||Child.Place.Y<Start.Y-1f||Child.Place.X+Child.Size.X>End.X+1f||Child.Place.Y+Child.Size.Y>End.Y+1f)){return true;}
            if(Overflows(Child,Start,End)){return true;}
        }
        return false;
    }

    /// <summary>ゲームを動かさずに見せる値。書き出す部品の初めの値と、言葉の表の文。</summary>
    private sealed class EditedValues(DccUiHudRecipe Recipe,TextTable? Table,string Language):IUiValues{
        public IReadOnlyList<UiRow>? RowsOf(string Type)=>[];
        public UiValue Read(string Type,string Member,UiRow? Row){
            if(Type!=DccUiHudSource.ValuesType(Recipe)){return UiValue.Whole(60);}
            foreach(var Element in Recipe.Elements){
                var Name=DccUiHudSource.Identifier(Element.Name);
                if(Member==Name){return Number(Element.Value);}
                if(Member==Name+"Max"){return Number(Element.Maximum);}
                if(Member==DccUiHudSource.TextMember(Element)){
                    if(Table==null){return UiValue.Words(Element.Text);}
                    return UiValue.Words(Table.Get(Language,Element.TextKey));
                }
            }
            return UiValue.None;
        }
        private static UiValue Number(string Written){
            if(float.TryParse(Written,NumberStyles.Float,CultureInfo.InvariantCulture,out var Value)){return UiValue.Fraction(Value);}
            return UiValue.Whole(60);
        }
    }
}
