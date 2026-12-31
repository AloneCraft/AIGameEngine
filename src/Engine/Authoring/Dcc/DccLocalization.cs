using System.Text;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 多言語ローカライズ辞書の 1 エントリ（キー・用途・各言語テキスト・枠幅上限）。
/// </summary>
public sealed class DccLocaleEntry{
    public required string Key{get;set;}
    public string Context{get;set;}="UiButton"; // UiButton, UiTitle, DialogueSubtitle
    public int MaxWidthPxDesktop{get;set;}=220;
    public int MaxWidthPxMobile{get;set;}=160;
    public Dictionary<string,string> Translations{get;set;}=new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// 多言語ローカライズ辞書レシピ（ja / en / zh / ko 等・JSON/CSV 入出力対応）。
/// </summary>
public sealed class DccLocalizationRecipe{
    public required string Name{get;set;}
    public string DefaultLocale{get;set;}="ja";
    public List<string> SupportedLocales{get;set;}=["ja","en","zh","ko"];
    public float FontSizePx{get;set;}=16f;
    public List<DccLocaleEntry> Entries{get;set;}=[];

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccLocalizationRecipe);

    public static DccLocalizationRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccLocalizationRecipe)
            ??throw new InvalidOperationException("ローカライズレシピの読み込みに失敗しました。");
    }

    public static DccLocalizationRecipe CreateDefault(string Name="GameStrings"){
        return new DccLocalizationRecipe{
            Name=string.IsNullOrWhiteSpace(Name)?"GameStrings":Name.Trim(),
            DefaultLocale="ja",
            SupportedLocales=["ja","en","zh","ko"],
            FontSizePx=16f,
            Entries=[
                new DccLocaleEntry{
                    Key="ui.title.start",Context="UiButton",MaxWidthPxDesktop=220,MaxWidthPxMobile=156,
                    Translations=new(StringComparer.OrdinalIgnoreCase){
                        ["ja"]="冒険をはじめる",
                        ["en"]="Start New Adventure",
                        ["zh"]="开始新的冒险",
                        ["ko"]="새로운 모험 시작"
                    }
                },
                new DccLocaleEntry{
                    Key="ui.title.settings",Context="UiButton",MaxWidthPxDesktop=220,MaxWidthPxMobile=156,
                    Translations=new(StringComparer.OrdinalIgnoreCase){
                        ["ja"]="オプション設定",
                        ["en"]="System Settings",
                        ["zh"]="系统设置",
                        ["ko"]="환경 설정"
                    }
                },
                new DccLocaleEntry{
                    Key="ui.hud.quest",Context="UiTitle",MaxWidthPxDesktop=340,MaxWidthPxMobile=210,
                    Translations=new(StringComparer.OrdinalIgnoreCase){
                        ["ja"]="古代神殿の封印を解け",
                        ["en"]="Break the Ancient Temple Seal Before Nightfall",
                        ["zh"]="解开古代神殿的封印",
                        ["ko"]="고대 신전의 봉인을 해제하라"
                    }
                },
                new DccLocaleEntry{
                    Key="dlg.sage.intro",Context="DialogueSubtitle",MaxWidthPxDesktop=680,MaxWidthPxMobile=320,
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

/// <summary>
/// 多言語ローカライズ辞書の CSV 書き出し・読み込み、PC/モバイル文字あふれ自動検査、
/// ボイス尺に応じた字幕表示時間の自動再計算を行うエンジン。
/// </summary>
public static class DccLocalizationEngine{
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

    public static DccLocalizationAuditReport Audit(DccLocalizationRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Issues=new List<DccLocaleOverflowIssue>();
        var Timings=new List<DccSubtitleTiming>();
        var Missing=0;

        foreach(var Entry in Recipe.Entries){
            foreach(var Locale in Recipe.SupportedLocales){
                if(!Entry.Translations.TryGetValue(Locale,out var Text)||string.IsNullOrWhiteSpace(Text)){
                    Missing++;
                    continue;
                }
                var Est=EstimateTextWidthPx(Text,Recipe.FontSizePx);
                if(Est>Entry.MaxWidthPxDesktop){
                    Issues.Add(new(Entry.Key,Locale,"Desktop(16:9)",Est,Entry.MaxWidthPxDesktop,Text,SuggestShort(Text,Entry.MaxWidthPxDesktop,Recipe.FontSizePx)));
                }
                if(Entry.Context!="DialogueSubtitle"&&Est>Entry.MaxWidthPxMobile){
                    Issues.Add(new(Entry.Key,Locale,"Mobile(9:16)",Est,Entry.MaxWidthPxMobile,Text,SuggestShort(Text,Entry.MaxWidthPxMobile,Recipe.FontSizePx)));
                }
                if(Entry.Context=="DialogueSubtitle"){
                    var CharsPerSec=Locale.StartsWith("en",StringComparison.OrdinalIgnoreCase)?15.0f:6.5f;
                    var Sec=Math.Clamp(Text.Length/CharsPerSec+0.6f,1.5f,12.0f);
                    Timings.Add(new(Entry.Key,Locale,Sec,(int)MathF.Ceiling(Sec*60f)));
                }
            }
        }

        var Passed=Missing==0&&Issues.Count==0;
        var Summary=$"ローカライズ監査: {Recipe.Entries.Count}キー×{Recipe.SupportedLocales.Count}言語 / 欠落 {Missing}件 / 文字あふれ {Issues.Count}件 / 字幕尺算出 {Timings.Count}件 → {(Passed?"合格":"要調整")}";
        return new DccLocalizationAuditReport(Recipe.Entries.Count,Missing,Issues,Timings,Passed,Summary);
    }

    public static int AutoFixOverflows(DccLocalizationRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Fixed=0;
        foreach(var Entry in Recipe.Entries){
            if(Entry.Context=="DialogueSubtitle"){continue;}
            var Limit=Math.Min(Entry.MaxWidthPxDesktop,Entry.MaxWidthPxMobile);
            foreach(var Locale in Recipe.SupportedLocales){
                if(!Entry.Translations.TryGetValue(Locale,out var Text)||string.IsNullOrWhiteSpace(Text)){continue;}
                if(EstimateTextWidthPx(Text,Recipe.FontSizePx)>Limit){
                    Entry.Translations[Locale]=SuggestShort(Text,Limit,Recipe.FontSizePx);
                    Fixed++;
                }
            }
        }
        return Fixed;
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

    private static string SuggestShort(string Text,int MaxWidthPx,float FontSizePx){
        if(EstimateTextWidthPx(Text,FontSizePx)<=MaxWidthPx){return Text;}
        var Target=Math.Max(16f,MaxWidthPx-FontSizePx);
        var Sb=new StringBuilder();
        foreach(var Ch in Text){
            if(EstimateTextWidthPx(Sb.ToString()+Ch,FontSizePx)>Target){break;}
            Sb.Append(Ch);
        }
        return Sb.ToString().TrimEnd()+'…';
    }

    private static string EscapeCsv(string Value){
        if(Value.Contains(',')||Value.Contains('"')||Value.Contains('\n')){
            return "\""+Value.Replace("\"","\"\"")+"\"";
        }
        return Value;
    }
}
