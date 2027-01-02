using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.EngineHarness;

/// <summary>機能票。実装の前に、目的と合格条件を決める。</summary>
internal sealed record FeatureTicket(
    string Feature,string Purpose,string[] OutOfScope,string[] Invariants,string[] Oracle,AuthorDecision[] NeedsAuthor,
    string[] Documents,string[] Sources,string[] Frozen,FeatureCheck[] Checks);

/// <summary>作者が決めること。<paramref name="Answer"/> が空の間は検査を固定できない。</summary>
internal sealed record AuthorDecision(string Question,string Answer="");

/// <summary>
/// 検査。<paramref name="Run"/> はシェルを通さずに起動する。<c>{trx}</c> と <c>{measure}</c> は結果ファイルのパスに置き換える。
/// <paramref name="Needs"/> は、この検査が使う段 1 の検査。壊した実装を試すときに、ほかのビルドを省く。省略時は全部を使う。
/// </summary>
internal sealed record FeatureCheck(
    string Id,int Stage,string Purpose,string[] Run,int TimeoutSeconds=600,int MinTests=0,
    Expectation[]? Expect=null,string[]? Requires=null,string[]? Needs=null,bool StartsFailing=false);

internal sealed record Expectation(string Measure,JsonElement Value,string Op="eq");

/// <summary>わざと壊した実装。<paramref name="CaughtBy"/> の検査がすべて不合格になることを確かめる。</summary>
internal sealed record FeatureMutant(string Id,string Breaks,string File,string Find,string Replace,string[] CaughtBy);

internal sealed class HarnessException(string Message):Exception(Message);

internal static partial class FeatureFiles{
    internal const int BuildStage=1;
    internal const int LastStage=8;
    internal static readonly JsonSerializerOptions Json=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations=true,
        RespectRequiredConstructorParameters=true,
        AllowDuplicateProperties=false,
        WriteIndented=true,
        Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters={new JsonStringEnumConverter()}
    };

    [GeneratedRegex(@"^[a-z0-9]+(?:[.-][a-z0-9]+)*$")]
    private static partial Regex NamePattern();

    internal static void ValidateName(string Name){
        if(!NamePattern().IsMatch(Name)){
            throw new HarnessException(T("名前には英小文字と数字を使い、区切りは . か - にしてください。例 physics.hinge","Use lowercase letters and digits in the name, separated by . or -. Example: physics.hinge","Use minúsculas y dígitos en el nombre, separados por . o -. Ejemplo: physics.hinge","名称请使用小写英文字母和数字，用 . 或 - 分隔。例 physics.hinge","이름에는 영어 소문자와 숫자를 쓰고 . 또는 -로 구분하세요. 예: physics.hinge"));
        }
    }

    internal static T Read<T>(string FullPath){
        try{
            return JsonSerializer.Deserialize<T>(File.ReadAllText(FullPath),Json)??throw new HarnessException(FullPath+AIGameEngine.Contracts.UiText.T(" が空です。"," is empty."," está vacío."," 是空的。","이(가) 비어 있습니다."));
        }catch(JsonException Error){
            throw new HarnessException(FullPath+AIGameEngine.Contracts.UiText.T(" を読めません。"," cannot be read. "," no se puede leer. "," 无法读取。","을(를) 읽을 수 없습니다. ")+Error.Message);
        }
    }

    /// <summary>途中で止まっても、壊れたファイルを残さない。</summary>
    internal static void Write(string FullPath,object Value){
        Directory.CreateDirectory(Path.GetDirectoryName(FullPath)!);
        var Temporary=FullPath+".tmp";
        File.WriteAllText(Temporary,JsonSerializer.Serialize(Value,Json).ReplaceLineEndings("\n")+"\n");
        File.Move(Temporary,FullPath,true);
    }

    internal static void Validate(FeatureTicket Ticket,string Name){
        var Problems=new List<string>();
        if(Ticket.Feature!=Name){Problems.Add(T("feature がフォルダー名と一致しません。","feature does not match the folder name.","feature no coincide con el nombre de la carpeta.","feature 与文件夹名称不一致。","feature가 폴더 이름과 일치하지 않습니다."));}
        if(string.IsNullOrWhiteSpace(Ticket.Purpose)){Problems.Add(T("purpose が空です。","purpose is empty.","purpose está vacío.","purpose 为空。","purpose가 비어 있습니다."));}
        RequireTexts(Problems,"invariants",Ticket.Invariants);
        RequireTexts(Problems,"oracle",Ticket.Oracle);
        RequireTexts(Problems,"sources",Ticket.Sources);
        RequireTexts(Problems,"frozen",Ticket.Frozen);
        if(Ticket.NeedsAuthor.Any(Item=>Item==null||string.IsNullOrWhiteSpace(Item.Question))){Problems.Add(T("needsAuthor の question が空です。","A question in needsAuthor is empty.","Una question de needsAuthor está vacía.","needsAuthor 的 question 为空。","needsAuthor의 question이 비어 있습니다."));}
        if(Ticket.Checks.Any(Check=>Check==null)){
            Problems.Add(T("checks に null があります。","checks contains null.","checks contiene null.","checks 中有 null。","checks에 null이 있습니다."));
        }else{
            if(Ticket.Checks.All(Check=>Check.Stage!=BuildStage)){Problems.Add(T("stage 1（ビルド）の検査が必要です。","A stage 1 (build) check is required.","Se necesita una comprobación de stage 1 (compilación).","需要 stage 1（构建）的检查。","stage 1(빌드) 검사가 필요합니다."));}
            if(Ticket.Checks.All(Check=>Check.Stage==BuildStage)){Problems.Add(T("stage 2 以降の検査が必要です。","A check of stage 2 or later is required.","Se necesita una comprobación de stage 2 o posterior.","需要 stage 2 及以后的检查。","stage 2 이후의 검사가 필요합니다."));}
            ValidateChecks(Problems,Ticket.Checks);
        }
        Throw(Problems);
    }

    private static void ValidateChecks(List<string> Problems,FeatureCheck[] Checks){
        var Ids=new HashSet<string>();
        var Builds=Checks.Where(Check=>Check.Stage==BuildStage).Select(Check=>Check.Id).ToHashSet();
        foreach(var Check in Checks){
            if(Check.Needs is {} Needs&&(Check.Stage==BuildStage||Needs.Length==0||Needs.Any(Id=>!Builds.Contains(Id)))){Problems.Add(Check.Id+T(" の needs には段 1 の検査の id を指定してください。"," needs must name the id of a stage 1 check.",": en needs indique el id de una comprobación de la etapa 1."," 的 needs 请指定第 1 阶段检查的 id。","의 needs에는 1단계 검사의 id를 지정하세요."));}
            if(string.IsNullOrWhiteSpace(Check.Id)||!NamePattern().IsMatch(Check.Id)||!Ids.Add(Check.Id)){
                Problems.Add(T("検査の id が不正か、重複しています: ","A check id is invalid or duplicated: ","Un id de comprobación no es válido o está repetido: ","检查的 id 无效或重复：","검사 id가 잘못되었거나 중복됩니다: ")+Check.Id);
            }
            if(Check.Stage is <BuildStage or >LastStage){Problems.Add(Check.Id+T(" の stage は 1～8 です。"," stage must be 1 to 8.",": stage debe estar entre 1 y 8."," 的 stage 须为 1～8。","의 stage는 1~8입니다."));}
            if(string.IsNullOrWhiteSpace(Check.Purpose)){Problems.Add(Check.Id+T(" の purpose が空です。"," purpose is empty.",": purpose está vacío."," 的 purpose 为空。","의 purpose가 비어 있습니다."));}
            if(Check.Run.Length==0||Check.Run.Any(string.IsNullOrWhiteSpace)){Problems.Add(Check.Id+T(" の run が空です。"," run is empty.",": run está vacío."," 的 run 为空。","의 run이 비어 있습니다."));}
            if(Check.TimeoutSeconds is <1 or >7200){Problems.Add(Check.Id+T(" の timeoutSeconds は 1～7200 です。"," timeoutSeconds must be 1 to 7200.",": timeoutSeconds debe estar entre 1 y 7200."," 的 timeoutSeconds 须为 1～7200。","의 timeoutSeconds는 1~7200입니다."));}
            if(Check.MinTests<0){Problems.Add(Check.Id+T(" の minTests は 0 以上です。"," minTests must be 0 or more.",": minTests debe ser 0 o más."," 的 minTests 须为 0 以上。","의 minTests는 0 이상입니다."));}
            var Expect=Check.Expect??[];
            if(Check.MinTests>0!=Uses(Check,"{trx}")){Problems.Add(Check.Id+T(" では minTests と {trx} を組で指定してください。",": specify minTests and {trx} together.",": indique minTests y {trx} a la vez.","：minTests 和 {trx} 须成对指定。","에서는 minTests와 {trx}를 함께 지정하세요."));}
            if(Expect.Length>0!=Uses(Check,"{measure}")){Problems.Add(Check.Id+T(" では expect と {measure} を組で指定してください。",": specify expect and {measure} together.",": indique expect y {measure} a la vez.","：expect 和 {measure} 须成对指定。","에서는 expect와 {measure}를 함께 지정하세요."));}
            // 終了コードだけでは、何も調べずに終わった場合と区別できない。
            if(Check.Stage!=BuildStage&&Check.MinTests==0&&Expect.Length==0){Problems.Add(Check.Id+T(" には minTests か expect が必要です。"," needs minTests or expect."," necesita minTests o expect."," 需要 minTests 或 expect。","에는 minTests나 expect가 필요합니다."));}
            if(Check.Stage==BuildStage&&Check.StartsFailing){Problems.Add(Check.Id+T(" はビルドの検査なので startsFailing を使えません。"," is a build check, so startsFailing cannot be used."," es una comprobación de compilación; no se puede usar startsFailing."," 是构建检查，不能使用 startsFailing。","은(는) 빌드 검사이므로 startsFailing을 쓸 수 없습니다."));}
            foreach(var Item in Expect){
                if(Item==null||string.IsNullOrWhiteSpace(Item.Measure)||Item.Op is not ("eq" or "ge" or "le")
                    ||Item.Op!="eq"&&Item.Value.ValueKind!=JsonValueKind.Number){
                    Problems.Add(Check.Id+T(" の expect が不正です。op は eq、ge、le で、ge と le の value は数値です。"," expect is invalid. op is eq, ge or le, and value for ge and le is a number.",": expect no es válido. op es eq, ge o le; con ge y le, value es un número."," 的 expect 无效。op 为 eq、ge、le，ge 和 le 的 value 须为数值。","의 expect가 잘못되었습니다. op는 eq, ge, le이며 ge와 le의 value는 숫자입니다."));
                }
            }
        }
    }

    internal static void Validate(FeatureMutant[] Mutants,FeatureTicket Ticket,IReadOnlyCollection<string> FrozenFiles){
        var Problems=new List<string>();
        var Ids=new HashSet<string>();
        var Judging=Ticket.Checks.Where(Check=>Check.Stage!=BuildStage).Select(Check=>Check.Id).ToHashSet();
        foreach(var Mutant in Mutants){
            if(Mutant==null){
                Problems.Add(T("mutants に null があります。","mutants contains null.","mutants contiene null.","mutants 中有 null。","mutants에 null이 있습니다."));
                continue;
            }
            if(string.IsNullOrWhiteSpace(Mutant.Id)||!Ids.Add(Mutant.Id)){Problems.Add(T("壊し方の id が空か、重複しています: ","A breakage id is empty or duplicated: ","Un id de rotura está vacío o repetido: ","破坏方式的 id 为空或重复：","깨뜨리기 id가 비었거나 중복됩니다: ")+Mutant.Id);}
            if(string.IsNullOrWhiteSpace(Mutant.Breaks)){Problems.Add(Mutant.Id+T(" の breaks（何が壊れるか）が空です。"," breaks (what gets broken) is empty.",": breaks (qué se rompe) está vacío."," 的 breaks（破坏了什么）为空。","의 breaks(무엇이 깨지는가)가 비어 있습니다."));}
            if(string.IsNullOrEmpty(Mutant.Find)||Mutant.Find==Mutant.Replace){Problems.Add(Mutant.Id+T(" の find と replace を確認してください。",": check find and replace.",": revise find y replace.","：请确认 find 和 replace。","의 find와 replace를 확인하세요."));}
            if(Mutant.CaughtBy.Length==0||Mutant.CaughtBy.Any(Id=>!Judging.Contains(Id))){
                Problems.Add(Mutant.Id+T(" の caughtBy には stage 2 以降の検査の id を指定してください。"," caughtBy must name the id of a check of stage 2 or later.",": en caughtBy indique el id de una comprobación de stage 2 o posterior."," 的 caughtBy 请指定 stage 2 及以后的检查 id。","의 caughtBy에는 stage 2 이후 검사의 id를 지정하세요."));
            }
            if(FrozenFiles.Contains(Mutant.File.Replace('\\','/'),StringComparer.OrdinalIgnoreCase)){Problems.Add(Mutant.Id+T(" は検査のファイルを壊しています。実装の側を壊してください。"," breaks a check file. Break the implementation instead."," rompe un archivo de comprobación. Rompa la implementación."," 破坏的是检查文件。请破坏实现一侧。","은(는) 검사 파일을 깨뜨립니다. 구현 쪽을 깨뜨리세요."));}
        }
        Throw(Problems);
    }

    private static bool Uses(FeatureCheck Check,string Token)=>Check.Run.Any(Part=>Part.Contains(Token,StringComparison.Ordinal));
    private static void RequireTexts(List<string> Problems,string Name,string[] Values){
        if(Values.Length==0||Values.Any(string.IsNullOrWhiteSpace)){Problems.Add(Name+T(" には空でない項目が 1 件以上必要です。"," needs at least one non-empty item."," necesita al menos un elemento no vacío."," 至少需要 1 个非空项目。","에는 비어 있지 않은 항목이 1개 이상 필요합니다."));}
    }
    private static void Throw(List<string> Problems){
        if(Problems.Count>0){throw new HarnessException(string.Join("\n",Problems));}
    }
}
