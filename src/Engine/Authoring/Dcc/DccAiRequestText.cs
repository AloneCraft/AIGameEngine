using System.Globalization;
using System.Text.RegularExpressions;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>検査と最適化の頼みごとの文から、対象と、変えてよいかを読む。書いていないことは、しない方に読む。</summary>
public static partial class DccAiRequestText{
    private static readonly string[] Refusals=["しないで","せず","さず","さない","えない","ないで","だけ調べ","調べるだけ","検査だけ","確認だけ","確かめるだけ","見るだけ","don't","without"];

    /// <summary>切れた参照を直すように、はっきり頼んでいるか。</summary>
    public static bool AsksRepair(string Text)=>Asks(Text,"修復し","直して","直す","つなぎ直","repair","fix");

    /// <summary>調整の案を出すように頼んでいるか。</summary>
    public static bool AsksTune(string Text)=>Asks(Text,"調整","適正","tune");

    /// <summary>ゲームのデータへ書き戻すように、はっきり頼んでいるか。</summary>
    public static bool AsksWriteBack(string Text)=>Asks(Text,"書き戻","write back");

    /// <summary>シーンの中の物も替えるように、はっきり頼んでいるか。</summary>
    public static bool AsksSwap(string Text)=>Asks(Text,"差し替え","置き換え","差しかえ","replace","swap");

    private static bool Asks(string Text,params ReadOnlySpan<string> Words){
        ArgumentNullException.ThrowIfNull(Text);
        if(Refusals.Any(Word=>Text.Contains(Word,StringComparison.OrdinalIgnoreCase))){return false;}
        foreach(var Word in Words){
            if(Text.Contains(Word,StringComparison.OrdinalIgnoreCase)){return true;}
        }
        return false;
    }

    /// <summary>残す三角形の割合。「30%」か「半分」がなければ、半分。</summary>
    public static float Ratio(string Text){
        var Found=PercentRegex().Match(Text);
        if(!Found.Success){return 0.5f;}
        return Math.Clamp(float.Parse(Found.Groups[1].Value,CultureInfo.InvariantCulture)/100f,0.02f,1f);
    }

    /// <summary>目標の速さ。「30fps」のような書き方がなければ 60。</summary>
    public static int TargetFps(string Text){
        var Found=SpeedRegex().Match(Text);
        if(!Found.Success){return 60;}
        return Math.Clamp(int.Parse(Found.Groups[1].Value,CultureInfo.InvariantCulture),10,360);
    }

    /// <summary>保存した編集データのうち、文に名前が出てくる物。なければ空。</summary>
    public static string RecipeName(string GameDirectory,string Folder,string Suffix,string Text)=>
        DccRecipeFiles.List(GameDirectory,Folder,Suffix).Where(Entry=>Text.Contains(Entry.Name,StringComparison.OrdinalIgnoreCase)).MaxBy(static Entry=>Entry.Name.Length)?.Name??"";

    [GeneratedRegex(@"(\d{1,3})\s*(?:%|％|パーセント)")]
    private static partial Regex PercentRegex();

    [GeneratedRegex(@"(\d{2,3})\s*fps",RegexOptions.IgnoreCase)]
    private static partial Regex SpeedRegex();
}
