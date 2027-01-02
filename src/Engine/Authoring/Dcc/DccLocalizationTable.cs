using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Ui;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccLocalizationEngine{
    private static readonly JsonSerializerOptions Pretty=new(){WriteIndented=true,NewLine="\n",Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};

    /// <summary>ゲームの <see cref="TextTable"/> が読む表。基準の言語を 1 つ目に書く。文の無い所は書かず、ゲームは基準の言語の文を使う。</summary>
    public static string ExportTable(DccLocalizationRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Root=new JsonObject();
        foreach(var Locale in Recipe.SupportedLocales.OrderByDescending(Name=>string.Equals(Name,Recipe.DefaultLocale,StringComparison.OrdinalIgnoreCase))){
            var Texts=new JsonObject();
            foreach(var Entry in Recipe.Entries){
                if(Entry.Translations.TryGetValue(Locale,out var Text)&&!string.IsNullOrEmpty(Text)){Texts[Entry.Key]=Text;}
            }
            Root[Locale]=Texts;
        }
        return Root.ToJsonString(Pretty)+"\n";
    }

    /// <summary>ゲームの表を、編集データに取り込む。同じ名前の言葉は文だけを入れ替え、幅などの指定は残す。</summary>
    public static void ImportTable(DccLocalizationRecipe Recipe,string Json){
        ArgumentNullException.ThrowIfNull(Recipe);
        TextTable.Parse(Encoding.UTF8.GetBytes(Json));
        using var Document=JsonDocument.Parse(Json);
        foreach(var Language in Document.RootElement.EnumerateObject()){
            if(!Recipe.SupportedLocales.Contains(Language.Name,StringComparer.OrdinalIgnoreCase)){AddLocale(Recipe,Language.Name);}
            foreach(var Text in Language.Value.EnumerateObject()){
                var Entry=Recipe.Entries.FirstOrDefault(Entry=>Entry.Key==Text.Name)??Add(Recipe,Text.Name);
                Entry.Translations[Language.Name]=Text.Value.GetString()!;
                Entry.Originals.Remove(Language.Name);
            }
        }
    }
    /// <summary>ゲームの表だけから、編集データを作る。</summary>
    public static DccLocalizationRecipe FromTable(string Name,string Json){
        var Languages=TextTable.Parse(Encoding.UTF8.GetBytes(Json)).Languages;
        if(Languages.Count==0){throw new InvalidOperationException(T("表に言語が 1 つもありません。","The table has no languages.","La tabla no tiene ningún idioma.","表格中一种语言也没有。","표에 언어가 하나도 없습니다."));}
        var Recipe=new DccLocalizationRecipe{Name=Name,DefaultLocale=Languages[0],SupportedLocales=[]};
        ImportTable(Recipe,Json);
        return Recipe;
    }

    /// <summary>ゲームの字体で測る物差し。字がそろう字体が無ければ <see langword="null"/>。</summary>
    internal static Func<string,float>? MeasureWith(DccLocalizationRecipe Recipe,DccUiHudFiles Files,out string MissingLetters){
        MissingLetters="";
        var Letters=string.Concat(Recipe.Entries.SelectMany(static Entry=>Entry.Translations.Values)).ReplaceLineEndings("");
        string Font;
        try{Font=Files.ChooseFont("",Letters);}
        catch(InvalidOperationException){return null;}
        MissingLetters=Files.MissingLetters(Font,Letters);
        var Own=MissingLetters;
        // 字体に無い字は「?」で出るので、その文の幅は、おおよその幅にする。
        return Text=>{
            if(Text.Any(Own.Contains)){return EstimateTextWidthPx(Text,Recipe.FontSizePx);}
            return Files.Measure.Text(Font,Text,Recipe.FontSizePx).X;
        };
    }

    /// <summary>遊ぶ言語を決める物をシーンに置く。シーンに 1 つだけなので、もうあれば何もしない。</summary>
    internal static (string Text,string Id) PlaceLanguage(Document Scene,string Language){
        const string Type="AIGameEngine.Runtime.Windows.TextLanguage";
        foreach(var (Id,Types) in SceneEditing.ComponentTypes(Scene)){
            if(Types.Contains(Type)){return (Scene.Text,Id);}
        }
        return SceneEditing.PlaceNode(Scene,new(ToolNames.Language.Text,[SceneEditing.GeneratedComponent(Type,new(){["Language"]=Language})],[]));
    }
}
