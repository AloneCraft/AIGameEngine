using System.Text;
using System.Text.RegularExpressions;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// AI の会話に書かれた文から、道具への指示を読み取る。
/// <para>
/// 文の中の言葉を 1 つ残らず理解できたときだけ、道具への指示とみなす。分からない言葉が 1 つでもあれば、
/// 普通の依頼として AI に渡す。頼まれたことの一部だけをして、残りを黙って捨てることがない。
/// </para>
/// </summary>
internal static partial class DccAiRequestParser{
    internal static IReadOnlyList<DccAiParsedCommand> Parse(string Prompt){
        if(string.IsNullOrWhiteSpace(Prompt)){return [];}
        var Text=Prompt.Trim();
        if(Text.StartsWith("/dcc",StringComparison.OrdinalIgnoreCase)&&(Text.Length==4||char.IsWhiteSpace(Text[4]))){return [ParseSlash(Text[4..].Trim())];}
        if(HistoryKind(Text) is {} Kind){return [new(Kind,"history","")];}
        var Break=Text.IndexOfAny(['\r','\n']);
        if(Break<0){return ParseSentence(Text);}
        // 2 行目からは、会話の台本だけを受け取る。
        var Body=Text[Break..].Trim();
        var First=ParseSentence(Text[..Break].TrimEnd());
        if(First.Length!=1||First[0].Kind!=DccAiCommandKind.DialogueCutscene||!Body.Split('\n').All(static Line=>Line.Trim() is ""||Line.IndexOfAny([':','：'])>0)){return [];}
        return [First[0] with{Options=new Dictionary<string,string>(First[0].Options??new Dictionary<string,string>()){["lines"]=Body}}];
    }

    /// <summary>履歴の操作は、文の全体がそれだけのときに限る。「ジャンプをやり直して」は AI への依頼。</summary>
    private static DccAiCommandKind? HistoryKind(string Text){
        var Bare=Politeness().Replace(Spaces().Replace(Text.Normalize(NormalizationForm.FormKC).ToLowerInvariant(),""),"");
        return Bare switch{
            "元に戻して" or "元に戻す" or "元にもどして" or "ひとつ戻して" or "一つ戻して" or "1つ戻して" or "アンドゥ" or "アンドゥして" or "直前を取り消して" or "undo" or "undolast"
                or "deshacer" or "deshaz" or "deshazlo" or "撤销" or "撤消" or "请撤销" or "撤销上一步" or "실행취소" or "실행취소해" or "되돌려" or "되돌리기"=>DccAiCommandKind.Undo,
            "やり直して" or "やり直す" or "やりなおして" or "リドゥ" or "リドゥして" or "redo" or "redolast"
                or "rehacer" or "rehaz" or "rehazlo" or "重做" or "请重做" or "다시실행" or "다시실행해"=>DccAiCommandKind.Redo,
            "ai案を取り消して" or "ai案を取り消す" or "ai案を取消" or "aiの変更を戻して" or "aiの変更を元に戻して" or "aiの変更を取り消して" or "undoai" or "undo-ai"
                or "deshaceloscambiosdelaia" or "deshazloscambiosdelaia" or "撤销ai的修改" or "撤销ai修改" or "撤销ai方案" or "ai변경취소" or "ai변경을되돌려" or "ai의변경을취소해" or "ai안을취소해"=>DccAiCommandKind.UndoAi,
            _=>null
        };
    }

    private static DccAiParsedCommand Problem(DccAiCommandKind Kind,string Message)=>new(Kind,"","",Problem:Message);

    /// <summary><c>/dcc 機能 名前 種類 指定=値</c>。分からない所は、理由を付けて返す。</summary>
    private static DccAiParsedCommand ParseSlash(string Text){
        var Parts=SlashPart().Matches(Text).Select(static Match=>Match.Value).ToArray();
        if(Parts.Length==0||Parts[0].ToLowerInvariant() is "help" or "?" or "一覧" or "lista" or "列表" or "목록"){return new(DccAiCommandKind.Help,"","");}
        switch(Parts[0].ToLowerInvariant()){
            case "undo":return new(DccAiCommandKind.Undo,"history","");
            case "redo":return new(DccAiCommandKind.Redo,"history","");
            case "undo-ai":
            case "undoai":return new(DccAiCommandKind.UndoAi,"history","");
        }
        if(DccAiFeature.BySlash(Parts[0]) is not {} Feature){
            return Problem(DccAiCommandKind.Help,T($"「/dcc {Parts[0]}」はありません。使える機能: {string.Join("、",DccAiFeature.All.Select(static Entry=>Entry.Slash[0]))}。詳しくは /dcc help と書いてください。",$"There is no “/dcc {Parts[0]}”. Available features: {string.Join(", ",DccAiFeature.All.Select(static Entry=>Entry.Slash[0]))}. Type /dcc help for details.",$"No existe «/dcc {Parts[0]}». Funciones disponibles: {string.Join(", ",DccAiFeature.All.Select(static Entry=>Entry.Slash[0]))}. Escribe /dcc help para más detalles.",$"没有“/dcc {Parts[0]}”。可用功能: {string.Join("、",DccAiFeature.All.Select(static Entry=>Entry.Slash[0]))}。详情请输入 /dcc help。",$"‘/dcc {Parts[0]}’은(는) 없습니다. 사용할 수 있는 기능: {string.Join(", ",DccAiFeature.All.Select(static Entry=>Entry.Slash[0]))}. 자세한 내용은 /dcc help를 입력하세요."));
        }
        string? Name=null;
        var Variant=SlashDefault(Parts[0].ToLowerInvariant(),Feature);
        var HasVariant=false;
        var Place=Feature.PlacesByDefault;
        var Options=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var Part in Parts.Skip(1)){
            var Equal=Part.IndexOf('=',StringComparison.Ordinal);
            if(Equal>0){
                var (Key,Value)=(Part[..Equal].ToLowerInvariant(),Unquote(Part[(Equal+1)..]));
                if(Key=="place"&&Feature.CanPlace){
                    if(Value.ToLowerInvariant() is not("yes" or "no" or "true" or "false")){return Problem(Feature.Kind,T($"place は yes か no で指定してください。指定された値: {Value}",$"Specify yes or no for place. Given: {Value}",$"Indica yes o no en place. Valor indicado: {Value}",$"place 请指定 yes 或 no。指定的值: {Value}",$"place는 yes 또는 no로 지정하세요. 지정한 값: {Value}"));}
                    Place=Value.ToLowerInvariant() is "yes" or "true";
                    continue;
                }
                if(!Feature.Options.Contains(Key)){return Problem(Feature.Kind,T($"「{Key}=」は、{Feature.Label}では使えません。{Feature.Help()}",$"“{Key}=” cannot be used with {Feature.Label}. {Feature.Help()}",$"«{Key}=» no se puede usar en {Feature.Label}. {Feature.Help()}",$"“{Key}=”不能用于{Feature.Label}。{Feature.Help()}",$"‘{Key}=’은(는) {Feature.Label}에서 쓸 수 없습니다. {Feature.Help()}"));}
                Options[Key]=Value;
            }else if(HexColor().IsMatch(Part)&&Feature.Options.Contains("color")){Options["color"]=Part;}
            else if(Bpm().Match(Part) is {Success:true} Speed&&Speed.Length==Part.Length&&Feature.Options.Contains("bpm")){Options["bpm"]=Speed.Groups[1].Value;}
            else if(Name==null){Name=Unquote(Part);}
            else if(!HasVariant&&Feature.VariantOf(Unquote(Part)) is {} Known){(Variant,HasVariant)=(Known,true);}
            else if(!HasVariant&&Feature.Options.Contains("goal")){(Variant,HasVariant)=(Unquote(Part),true);}
            else if(!Feature.ReadsRequest){return Problem(Feature.Kind,T($"「{Part}」は分かりません。{Feature.Help()}",$"“{Part}” is not understood. {Feature.Help()}",$"No se entiende «{Part}». {Feature.Help()}",$"无法识别“{Part}”。{Feature.Help()}",$"‘{Part}’을(를) 알 수 없습니다. {Feature.Help()}"));}
        }
        if(Options.Remove("goal",out var Goal)){Variant=Goal;}
        return new(Feature.Kind,Name??SlashName(Feature,Variant),Variant,Place,Options.GetValueOrDefault("color"),Options);
    }

    /// <summary>昔からある別名は、名前が指す種類を既定にする。</summary>
    private static string SlashDefault(string Word,DccAiFeature Feature)=>Word switch{
        "destruction"=>"stone_shatter",
        "fluid"=>"water_splash",
        "9slice"=>"nineslice",
        _=>Feature.DefaultVariant
    };

    /// <summary>名前がない書き出しは、今開いている演出が相手。ほかは、種類から名前を作る。</summary>
    private static string SlashName(DccAiFeature Feature,string Variant)=>Feature.Kind==DccAiCommandKind.TimelineExport?"":DefaultName(Feature,Variant);

    private static string DefaultName(DccAiFeature Feature,string Variant)=>"ai_"+(Variant.Length>0?Variant.ToLowerInvariant():Feature.Slash[0])+(Feature.Suffix.Length==0||Variant.Length==0?"":Feature.Suffix);

    private static string Unquote(string Text){
        if(Text.Length>=2&&(Text[0],Text[^1]) is ('「','」') or ('『','』') or ('"','"')){return Text[1..^1].Trim();}
        return Text;
    }

    [GeneratedRegex("(?:[a-zA-Z]+=)?(?:「[^「」]*」|『[^『』]*』|\"[^\"]*\")|\\S+")]
    private static partial Regex SlashPart();

    [GeneratedRegex(@"\G#?[0-9a-fA-F]{6}(?![0-9a-zA-Z_])")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"\G(\d{1,4})\s*bpm",RegexOptions.IgnoreCase)]
    private static partial Regex Bpm();

    [GeneratedRegex(@"(?:ください|下さい|くれますか|くれる|お願いします|お願い|ね|よ|porfavor|please|吧|주세요|줘)*[。.!?]*$")]
    private static partial Regex Politeness();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
