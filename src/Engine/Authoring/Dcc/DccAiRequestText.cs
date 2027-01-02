using System.Globalization;
using System.Text.RegularExpressions;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>検査と最適化の頼みごとの文から、対象と、変えてよいかを読む。書いていないことは、しない方に読む。</summary>
public static partial class DccAiRequestText{
    private static readonly string[] Refusals=["しないで","せず","さず","さない","えない","ないで","だけ調べ","調べるだけ","検査だけ","確認だけ","確かめるだけ","見るだけ","don't","without",
        "do not"," no lo "," no las "," no los "," no la "," no el "," no repar"," no arregl"," no cambi"," no modifi"," no sustituy"," no reempla"," no escrib"," no ajust"," sin cambiar"," sin reparar"," sin modificar"," sin tocar"," sin escribir"," sin sustituir"," solo revis"," solo comprueb",
        "不要","不用","别修","别改","别动","只检查","只查看","仅检查","只看","하지 마","하지마","하지 말","지 마세요","지마세요","지 마라","지 말고","지 말아","지 않","않게","만 검사","만 확인","검사만","확인만"];

    /// <summary>切れた参照を直すように、はっきり頼んでいるか。</summary>
    public static bool AsksRepair(string Text)=>Asks(Text,"修復し","直して","直す","つなぎ直","repair","fix"," repara"," repáral"," arregl"," corrige"," corregir","修复","修好","고쳐","고치","수정해","복구해","수리해","다시 연결");

    /// <summary>調整の案を出すように頼んでいるか。</summary>
    public static bool AsksTune(string Text)=>Asks(Text,"調整","適正","tune"," ajusta"," ajústa"," equilibra","调整","调优","조정해","조정하","적정");

    /// <summary>ゲームのデータへ書き戻すように、はっきり頼んでいるか。</summary>
    public static bool AsksWriteBack(string Text)=>Asks(Text,"書き戻","write back"," reescrib"," escribe de vuelta"," vuelve a escribir"," guarda en los datos","写回","되써","다시 써","반영해");

    /// <summary>シーンの中の物も替えるように、はっきり頼んでいるか。</summary>
    public static bool AsksSwap(string Text)=>Asks(Text,"差し替え","置き換え","差しかえ","replace","swap"," sustituy"," sustituir"," reemplaz","替换","换掉","换成","교체","바꿔 넣","대체해");

    private static bool Asks(string Text,params ReadOnlySpan<string> Words){
        ArgumentNullException.ThrowIfNull(Text);
        // 空白で始まる言葉は、語の頭だけに当てる。「prepara」の中の「repara」は拾わない。
        var Padded=" "+Text;
        if(Refusals.Any(Word=>Padded.Contains(Word,StringComparison.OrdinalIgnoreCase))){return false;}
        foreach(var Word in Words){
            if(Padded.Contains(Word,StringComparison.OrdinalIgnoreCase)){return true;}
        }
        return false;
    }

    /// <summary>残す三角形の割合。「30%」か「半分」がなければ、半分。</summary>
    public static float Ratio(string Text){
        var Found=PercentRegex().Match(Text);
        if(!Found.Success){return 0.5f;}
        return Math.Clamp(float.Parse(Found.Groups["n"].Value,CultureInfo.InvariantCulture)/100f,0.02f,1f);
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

    [GeneratedRegex(@"(?:百分之\s*(?<n>\d{1,3})|(?<n>\d{1,3})\s*(?:%|％|パーセント|퍼센트|por ciento|percent))")]
    private static partial Regex PercentRegex();

    [GeneratedRegex(@"(\d{2,3})\s*(?:fps|帧|프레임|fotogramas)",RegexOptions.IgnoreCase)]
    private static partial Regex SpeedRegex();
}
