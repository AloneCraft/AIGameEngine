using System.Text;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 言葉 1 つ（名前、使う所、言語ごとの文、出す所の幅）。幅は、短い辺を 1080 とした画面での値。
/// </summary>
public sealed class DccLocaleEntry{
    public const string Button="UiButton",Title="UiTitle",Subtitle="DialogueSubtitle";
    public static readonly string[] Contexts=[Button,Title,Subtitle];

    public required string Key{get;set;}
    public string Context{get;set;}=Button;
    public int MaxWidthPxDesktop{get;set;}=520;
    public int MaxWidthPxMobile{get;set;}=520;
    public Dictionary<string,string> Translations{get;set;}=new(StringComparer.OrdinalIgnoreCase);
    /// <summary>短くした文の、元の文。いつでも戻せるように残す。</summary>
    public Dictionary<string,string> Originals{get;set;}=new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// 言葉の表の編集データ。ゲームが読む表（<c>Assets/Text/名前.json</c>）は、ここから書き出す。
/// </summary>
public sealed class DccLocalizationRecipe{
    public const string Folder="Assets/Text",Suffix=".locale.json";

    public required string Name{get;set;}
    public string DefaultLocale{get;set;}="ja";
    public List<string> SupportedLocales{get;set;}=["ja","en","zh","ko"];
    public float FontSizePx{get;set;}=36f;
    public List<DccLocaleEntry> Entries{get;set;}=[];

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccLocalizationRecipe);

    public static DccLocalizationRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccLocalizationRecipe);
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.Name)){throw new InvalidDataException(T("言葉の編集データに名前がありません。","The text edit data has no name.","Los datos de edición de textos no tienen nombre.","文本编辑数据没有名称。","문구 편집 데이터에 이름이 없습니다."));}
        // 読み込むと、大文字と小文字を分ける辞書になる。ゲームの読み手と同じ、分けない辞書に直す。
        foreach(var Entry in Recipe.Entries){
            Entry.Translations=new(Entry.Translations,StringComparer.OrdinalIgnoreCase);
            Entry.Originals=new(Entry.Originals,StringComparer.OrdinalIgnoreCase);
        }
        return Recipe;
    }

    public static DccLocalizationRecipe CreateDefault(string Name="GameStrings"){
        return new DccLocalizationRecipe{
            Name=string.IsNullOrWhiteSpace(Name)?"GameStrings":Name.Trim(),
            DefaultLocale="ja",
            SupportedLocales=["ja","en","zh","ko"],
            FontSizePx=36f,
            Entries=[
                new DccLocaleEntry{
                    Key="ui.title.start",Context=DccLocaleEntry.Button,MaxWidthPxDesktop=520,MaxWidthPxMobile=520,
                    Translations=new(StringComparer.OrdinalIgnoreCase){
                        ["ja"]="冒険をはじめる",
                        ["en"]="Start New Adventure",
                        ["zh"]="开始新的冒险",
                        ["ko"]="새로운 모험 시작"
                    }
                },
                new DccLocaleEntry{
                    Key="ui.title.settings",Context=DccLocaleEntry.Button,MaxWidthPxDesktop=520,MaxWidthPxMobile=520,
                    Translations=new(StringComparer.OrdinalIgnoreCase){
                        ["ja"]="オプション設定",
                        ["en"]="System Settings",
                        ["zh"]="系统设置",
                        ["ko"]="환경 설정"
                    }
                },
                new DccLocaleEntry{
                    Key="ui.hud.quest",Context=DccLocaleEntry.Title,MaxWidthPxDesktop=880,MaxWidthPxMobile=880,
                    Translations=new(StringComparer.OrdinalIgnoreCase){
                        ["ja"]="古代神殿の封印を解け",
                        ["en"]="Break the Ancient Temple Seal Before Nightfall",
                        ["zh"]="解开古代神殿的封印",
                        ["ko"]="고대 신전의 봉인을 해제하라"
                    }
                },
                new DccLocaleEntry{
                    Key="dlg.sage.intro",Context=DccLocaleEntry.Subtitle,MaxWidthPxDesktop=1600,MaxWidthPxMobile=960,
                    Translations=new(StringComparer.OrdinalIgnoreCase){
                        ["ja"]="ようこそ旅人よ。この森の奥に眠る光の結晶を探すのだ。",
                        ["en"]="Welcome, traveler. Seek the crystal of light hidden deep within this forest.",
                        ["zh"]="欢迎你，旅人。去寻找沉睡在这片森林深处的光之结晶吧。",
                        ["ko"]="어서 오게나, 여행자여. 이 숲 깊은 곳에 잠든 빛의 결정을 찾게."
                    }
                }
            ]
        };
    }
}

public sealed record DccLocaleOverflowIssue(
    string Key,
    string Locale,
    string TargetDevice,
    float EstimatedWidthPx,
    int MaxWidthPx,
    string Text,
    string SuggestedShortText);

public sealed record DccSubtitleTiming(string Key,string Locale,float DurationSeconds,int Ticks60Hz);

public sealed record DccLocalizationAuditReport(
    int TotalEntries,
    int MissingTranslationCount,
    IReadOnlyList<DccLocaleOverflowIssue> OverflowIssues,
    IReadOnlyList<DccSubtitleTiming> SubtitleTimings,
    bool Passed,
    string Summary);

/// <summary>言葉の編集、ゲームが読む表の書き出し、枠からはみ出す文の検査。</summary>
public static partial class DccLocalizationEngine{
    /// <summary>字体が分からないときの、おおよその幅。</summary>
    public static float EstimateTextWidthPx(string Text,float FontSizePx){
        if(string.IsNullOrEmpty(Text)){return 0f;}
        var Units=0f;
        foreach(var Ch in Text){
            if(Ch>=0x3000&&Ch<=0x9FFF||Ch>=0xAC00&&Ch<=0xD7AF||Ch>=0xFF00&&Ch<=0xFFEF){
                Units+=1.0f; // 全角・CJK
            }else if(char.IsWhiteSpace(Ch)){
                Units+=0.32f;
            }else if(char.IsUpper(Ch)){
                Units+=0.66f;
            }else{
                Units+=0.56f;
            }
        }
        return Units*Math.Max(10f,FontSizePx);
    }

    /// <param name="Width">ゲームの字体で測った幅。無ければ、おおよその幅で調べる。</param>
    public static DccLocalizationAuditReport Audit(DccLocalizationRecipe Recipe,Func<string,float>? Width=null){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Measure=Width??(Text=>EstimateTextWidthPx(Text,Recipe.FontSizePx));
        var Issues=new List<DccLocaleOverflowIssue>();
        var Timings=new List<DccSubtitleTiming>();
        var Missing=0;
        foreach(var Entry in Recipe.Entries){
            foreach(var Locale in Recipe.SupportedLocales){
                if(!Entry.Translations.TryGetValue(Locale,out var Text)||string.IsNullOrWhiteSpace(Text)){
                    Missing++;
                    continue;
                }
                var Est=Measure(Text);
                // 字幕は折り返して出すので、幅では調べない。
                if(Entry.Context!=DccLocaleEntry.Subtitle){
                    foreach(var (Device,Limit) in new[]{(T("PC の横長","PC landscape","PC horizontal","PC 横屏","PC 가로 화면"),Entry.MaxWidthPxDesktop),(T("スマホの縦長","Phone portrait","Móvil vertical","手机竖屏","스마트폰 세로 화면"),Entry.MaxWidthPxMobile)}){
                        if(Est>Limit){Issues.Add(new(Entry.Key,Locale,Device,Est,Limit,Text,SuggestShort(Text,Limit,Measure)));}
                    }
                    continue;
                }
                var CharsPerSec=Locale.StartsWith("en",StringComparison.OrdinalIgnoreCase)?15.0f:6.5f;
                var Sec=Math.Clamp(Text.Length/CharsPerSec+0.6f,1.5f,12.0f);
                Timings.Add(new(Entry.Key,Locale,Sec,(int)MathF.Ceiling(Sec*60f)));
            }
        }
        var Passed=Missing==0&&Issues.Count==0;
        var How=T("ゲームの字体で測定","measured with the game font","medido con la fuente del juego","按游戏字体测量","게임 글꼴로 측정");
        if(Width==null){How=T("おおよその幅","approximate width","ancho aproximado","大致宽度","대략적인 너비");}
        var Summary=T($"言葉 {Recipe.Entries.Count} 個 × {Recipe.SupportedLocales.Count} 言語 · 文の無い所 {Missing} 件 · 枠からはみ出す文 {Issues.Count} 件（{How}）",$"{Recipe.Entries.Count} texts × {Recipe.SupportedLocales.Count} languages · {Missing} missing · {Issues.Count} texts overflow the frame ({How})",$"{Recipe.Entries.Count} textos × {Recipe.SupportedLocales.Count} idiomas · {Missing} sin texto · {Issues.Count} textos se salen del marco ({How})",$"文本 {Recipe.Entries.Count} 个 × {Recipe.SupportedLocales.Count} 种语言 · 缺失 {Missing} 处 · 超出边框 {Issues.Count} 处（{How}）",$"문구 {Recipe.Entries.Count}개 × {Recipe.SupportedLocales.Count}개 언어 · 누락 {Missing}건 · 틀을 벗어나는 문구 {Issues.Count}건({How})");
        return new DccLocalizationAuditReport(Recipe.Entries.Count,Missing,Issues,Timings,Passed,Summary);
    }

    /// <summary>枠に入る長さの候補。言葉の切れ目で切り、意味が変わらないかは人が確かめる。</summary>
    private static string SuggestShort(string Text,int Limit,Func<string,float> Measure){
        var Count=Text.Length;
        while(Count>1&&Measure(Text[..Count].TrimEnd()+"…")>Limit){Count--;}
        if(Count>0&&Count<Text.Length&&char.IsHighSurrogate(Text[Count-1])){Count--;}
        var Space=Text.LastIndexOf(' ',Math.Min(Count,Text.Length-1));
        if(Space>Count/2){Count=Space;}
        return Text[..Count].TrimEnd()+"…";
    }

    /// <summary>短くした文に替える。元の文は残し、<see cref="Restore"/> で戻せる。</summary>
    public static void Shorten(DccLocalizationRecipe Recipe,string Key,string Locale,string Text){
        var Entry=Find(Recipe,Key);
        if(string.IsNullOrWhiteSpace(Text)){throw new InvalidOperationException(T("短くした文が空です。","The shortened text is empty.","El texto abreviado está vacío.","缩短后的文本为空。","줄인 문장이 비어 있습니다."));}
        if(Entry.Translations.TryGetValue(Locale,out var Before)){Entry.Originals.TryAdd(Locale,Before);}
        Entry.Translations[Locale]=Text;
    }
    public static bool Restore(DccLocalizationRecipe Recipe,string Key,string Locale){
        var Entry=Find(Recipe,Key);
        if(!Entry.Originals.Remove(Locale,out var Before)){return false;}
        Entry.Translations[Locale]=Before;
        return true;
    }

    private static DccLocaleEntry Find(DccLocalizationRecipe Recipe,string Key)=>Recipe.Entries.FirstOrDefault(Entry=>Entry.Key==Key)
        ??throw new InvalidOperationException(T($"言葉「{Key}」がありません。",$"There is no text “{Key}”.",$"No existe el texto “{Key}”.",$"没有文本“{Key}”。",$"문구 '{Key}'이(가) 없습니다."));
    private static string CheckedKey(DccLocalizationRecipe Recipe,string Key){
        var Name=(Key??"").Trim();
        if(Name.Length==0){throw new InvalidOperationException(T("言葉の名前を入力してください。","Enter a name for the text.","Escribe el nombre del texto.","请输入文本名称。","문구 이름을 입력하세요."));}
        if(Recipe.Entries.Any(Entry=>Entry.Key==Name)){throw new InvalidOperationException(T($"「{Name}」という名前の言葉が、もうあります。",$"A text named “{Name}” already exists.",$"Ya existe un texto llamado “{Name}”.",$"名为“{Name}”的文本已存在。",$"'{Name}'(이)라는 이름의 문구가 이미 있습니다."));}
        return Name;
    }
    public static DccLocaleEntry Add(DccLocalizationRecipe Recipe,string Key){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Made=new DccLocaleEntry{Key=CheckedKey(Recipe,Key)};
        Recipe.Entries.Add(Made);
        return Made;
    }
    public static void Rename(DccLocalizationRecipe Recipe,string Key,string Next){
        var Entry=Find(Recipe,Key);
        if(Key!=Next?.Trim()){Entry.Key=CheckedKey(Recipe,Next!);}
    }
    public static void Remove(DccLocalizationRecipe Recipe,string Key)=>Recipe.Entries.Remove(Find(Recipe,Key));
    public static void AddLocale(DccLocalizationRecipe Recipe,string Locale){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Name=(Locale??"").Trim();
        if(Name.Length==0||!Name.All(static Letter=>char.IsAsciiLetterOrDigit(Letter)||Letter=='-')){throw new InvalidOperationException(T("言語は ja、en、en-GB のように書いてください。","Write languages like ja, en, en-GB.","Escribe los idiomas como ja, en, en-GB.","语言请按 ja、en、en-GB 的格式填写。","언어는 ja, en, en-GB처럼 적으세요."));}
        if(Recipe.SupportedLocales.Contains(Name,StringComparer.OrdinalIgnoreCase)){throw new InvalidOperationException(T($"言語「{Name}」は、もうあります。",$"The language “{Name}” already exists.",$"El idioma “{Name}” ya existe.",$"语言“{Name}”已存在。",$"언어 '{Name}'은(는) 이미 있습니다."));}
        Recipe.SupportedLocales.Add(Name);
    }
    public static void RemoveLocale(DccLocalizationRecipe Recipe,string Locale){
        ArgumentNullException.ThrowIfNull(Recipe);
        if(string.Equals(Recipe.DefaultLocale,Locale,StringComparison.OrdinalIgnoreCase)){throw new InvalidOperationException(T($"「{Locale}」は、文が無いときに使う言語なので消せません。先に、ほかの言語を基準にしてください。",$"“{Locale}” is the fallback language for missing text, so it cannot be removed. Make another language the base first.",$"“{Locale}” es el idioma que se usa cuando falta texto y no se puede borrar. Primero haz que otro idioma sea la base.",$"“{Locale}”是缺少文本时使用的语言，无法删除。请先将其他语言设为基准。",$"'{Locale}'은(는) 문장이 없을 때 쓰는 언어라 삭제할 수 없습니다. 먼저 다른 언어를 기준으로 하세요."));}
        Recipe.SupportedLocales.RemoveAll(Name=>string.Equals(Name,Locale,StringComparison.OrdinalIgnoreCase));
        foreach(var Entry in Recipe.Entries){
            Entry.Translations.Remove(Locale);
            Entry.Originals.Remove(Locale);
        }
    }

    public static string ExportCsv(DccLocalizationRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Sb=new StringBuilder();
        Sb.Append("key,context,maxDesktopPx,maxMobilePx");
        foreach(var Loc in Recipe.SupportedLocales){Sb.Append(',').Append(Loc);}
        Sb.AppendLine();
        foreach(var E in Recipe.Entries){
            Sb.Append(EscapeCsv(E.Key)).Append(',')
              .Append(EscapeCsv(E.Context)).Append(',')
              .Append(E.MaxWidthPxDesktop).Append(',')
              .Append(E.MaxWidthPxMobile);
            foreach(var Loc in Recipe.SupportedLocales){
                E.Translations.TryGetValue(Loc,out var Val);
                Sb.Append(',').Append(EscapeCsv(Val??""));
            }
            Sb.AppendLine();
        }
        return Sb.ToString();
    }

    private static string EscapeCsv(string Value){
        if(Value.Contains(',')||Value.Contains('"')||Value.Contains('\n')){
            return "\""+Value.Replace("\"","\"\"")+"\"";
        }
        return Value;
    }
}
