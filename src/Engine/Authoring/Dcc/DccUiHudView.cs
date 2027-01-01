using System.Globalization;
using System.Numerics;
using System.Text;
using AIGameEngine.Ui;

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
            catch(FormatException){Result.Add($"{What}の色「{Written}」は、#RRGGBB か #RRGGBBAA で書いてください。");}
        }
        Color(Recipe.AccentHex,"強調");
        Color(Recipe.PanelHex,"面");
        Color(Recipe.LowHex,"残り少ない目盛り");
        if(Recipe.BackgroundHex.Length>0){Color(Recipe.BackgroundHex,"背景");}
        if(Recipe.OpenEvent.Length>0&&!IsEventName(Recipe.OpenEvent)){Result.Add($"開く合図「{Recipe.OpenEvent}」は、C# の名前にできません。字、数字、「_」だけで書いてください。");}
        if(Recipe.Elements.Count==0){Result.Add("部品が 1 つもありません。");}
        foreach(var Element in Recipe.Elements){
            var Where=$"部品「{Element.Name}」";
            if(!UiNames.IsUsableName(Element.Name)){
                Result.Add($"{Where}の名前には、空、「/」「:」「#」「@」、前後の空白を使えません。");
                continue;
            }
            if(!Names.Add(DccUiHudSource.Identifier(Element.Name))){Result.Add($"{Where}と同じ名前の部品があります。別の名前にしてください。");}
            if(!DccUiElementDef.Kinds.Contains(Element.Kind)){Result.Add($"{Where}の種類「{Element.Kind}」はありません。");}
            if(!DccUiElementDef.Places.Contains(Element.Place)){Result.Add($"{Where}の基準の場所「{Element.Place}」はありません。");}
            if(!(Element.Width>0f&&Element.Height>0f)||!float.IsFinite(Element.Width+Element.Height+Element.X+Element.Y)){Result.Add($"{Where}の大きさは、0 より大きくしてください。");}
            if(Element.Kind==DccUiElementDef.Image){
                if(!Files.Exists(Element.Source)){Result.Add($"{Where}の絵「{Element.Source}」がゲームにありません。");}
                continue;
            }
            if(!(Element.TextSize>0f)){Result.Add($"{Where}の字の大きさは、0 より大きくしてください。");}
            Color(Element.TextHex,Where+"の字");
            if(Element.FillHex.Length>0&&Element.FillHex!=DccUiElementDef.NoFill){Color(Element.FillHex,Where+"の面");}
            if(Element.Kind!=DccUiElementDef.Gauge&&Element.Text.Length==0){Result.Add($"{Where}の文字が空です。");}
            if(Element.TextKey.Length>0&&Recipe.TextTable.Length==0){Result.Add($"{Where}は言葉の表から文を引きますが、言葉の表を選んでいません。");}
            if(Element.Kind==DccUiElementDef.Item&&!IsEventName(Element.ActionEvent)){Result.Add($"{Where}の合図「{Element.ActionEvent}」は、C# の名前にできません。字、数字、「_」だけで書いてください。");}
            if(Element.Kind==DccUiElementDef.Gauge){
                foreach(var Written in new[]{Element.Value,Element.Maximum}){
                    if(!Written.StartsWith('{')&&!float.TryParse(Written,NumberStyles.Float,CultureInfo.InvariantCulture,out _)){Result.Add($"{Where}の値「{Written}」は、数か {{型.項目}} で書いてください。");}
                }
            }
        }
        // 合図は 1 つずつ C# のファイルになる。Windows では、大文字と小文字だけが違う名前は同じファイルになる。
        foreach(var Same in DccUiHudSource.Events(Recipe).GroupBy(static Event=>Event,StringComparer.OrdinalIgnoreCase).Where(static Group=>Group.Count()>1)){
            Result.Add($"合図「{string.Join("」と「",Same)}」は、大文字と小文字だけが違います。別の名前にしてください。");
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
            if(Box.Place.X<Edge.X||Box.Place.Y<Edge.Y||End.X>Canvas.X-Edge.X||End.Y>Canvas.Y-Edge.Y){Issues.Add($"「{Element.Name}」が画面の端に近すぎるか、はみ出しています。");}
            if(Overflows(Box,Box.Place,End)){Issues.Add($"「{Element.Name}」の字が枠からはみ出しています。");}
            if(Element.Kind!=DccUiElementDef.Item){continue;}
            if(Box.Size.X<Smallest||Box.Size.Y<Smallest){Issues.Add($"「{Element.Name}」は小さくて指で押しにくい大きさです。縦も横も {Smallest:0} 以上にしてください。");}
            foreach(var Other in Press){
                if(Box.Place.X<Other.Place.X+Other.Size.X&&Other.Place.X<End.X&&Box.Place.Y<Other.Place.Y+Other.Size.Y&&Other.Place.Y<End.Y){Issues.Add($"「{Other.Name}」と「{Element.Name}」の押す場所が重なっています。");}
            }
            Press.Add((Element.Name,Box.Place,Box.Size));
        }
        if(Recipe.TextTable.Length>0&&ReadTable(Recipe,Files)==null){Issues.Add($"言葉の表「{Recipe.TextTable}」を読めません。");}
        LettersOf(Recipe,Files,out var FromTable);
        if(Files.MissingLetters(Made.Font,FromTable) is {Length:>0} Missing){Issues.Add($"言葉の表の字のうち、字体に無い物があります：{Missing[..Math.Min(Missing.Length,20)]}");}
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
