using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.EngineHarness;

internal enum CheckState{Passed,Failed,Blocked,NotRun}
internal sealed record TestCounts(int Executed,int Passed,int Failed);
internal sealed record ExpectationResult(string Measure,string Op,JsonNode? Expected,JsonNode? Actual,bool Passed);
/// <summary><paramref name="Judged"/> は、試験や測定が実際に行われ、その値で合否が決まったことを表す。停止や起動の失敗では false。</summary>
internal sealed record CheckResult(
    string Id,int Stage,CheckState State,string Reason,bool Judged=false,double Seconds=0,TestCounts? Tests=null,
    ExpectationResult[]? Expectations=null,string[]? Failures=null,string? Log=null,string[]? LogTail=null,string? Command=null,
    int FailuresInRow=0,string? Advice=null);

/// <summary>検査を段の順に行う。前の段が合格しなければ、後の段は未実行にする。</summary>
internal static partial class CheckRunner{
    private const int TailLines=25;
    private const int MaximumFailures=20;

    [GeneratedRegex(@"^.+?: error [A-Z]+\d+: .+?(?= \[[^\]]+\]\s*$|\s*$)",RegexOptions.Multiline)]
    private static partial Regex BuildErrors();

    internal static async Task<CheckResult[]> Run(IEnumerable<FeatureCheck> Checks,string Root,string Evidence,CancellationToken Token){
        var Results=new List<CheckResult>();
        var StoppedAt=0;
        foreach(var Group in Checks.GroupBy(Check=>Check.Stage).OrderBy(Group=>Group.Key)){
            foreach(var Check in Group){
                if(StoppedAt>0){
                    Results.Add(new(Check.Id,Check.Stage,CheckState.NotRun,T("段 ","Stage ","La etapa ","阶段 ","단계 ")+StoppedAt+T(" が合格していません。"," has not passed."," no se ha aprobado."," 未通过。","이(가) 통과하지 않았습니다.")));
                }else{
                    Results.Add(await RunOne(Check,Root,Evidence,Token));
                }
            }
            if(StoppedAt==0&&Results.Any(Result=>Result.State!=CheckState.Passed)){StoppedAt=Group.Key;}
        }
        return Results.ToArray();
    }

    internal static async Task<CheckResult> RunOne(FeatureCheck Check,string Root,string Evidence,CancellationToken Token){
        var Missing=(Check.Requires??[]).Append(Check.Run[0]).Distinct().Where(Name=>ProcessRunner.Find(Name)==null).ToArray();
        if(Missing.Length>0){
            return new(Check.Id,Check.Stage,CheckState.Blocked,T("必要なプログラムがありません: ","Required programs are missing: ","Faltan programas necesarios: ","缺少所需的程序：","필요한 프로그램이 없습니다: ")+string.Join(T("、",", ",", ","、",", "),Missing));
        }
        Directory.CreateDirectory(Evidence);
        var Trx=Path.Combine(Evidence,Check.Id+".trx");
        var Measure=Path.Combine(Evidence,Check.Id+".measure.json");
        // 前の実行の結果を、今回の結果と取り違えない。
        File.Delete(Trx);
        File.Delete(Measure);
        var Command=Check.Run.Select(Part=>Part.Replace("{trx}",Trx,StringComparison.Ordinal).Replace("{measure}",Measure,StringComparison.Ordinal)).ToArray();
        var Outcome=await ProcessRunner.Run(Command,Root,TimeSpan.FromSeconds(Check.TimeoutSeconds),Token);
        var Log=Path.Combine(Evidence,Check.Id+".log");
        await File.WriteAllTextAsync(Log,Outcome.Output,Token);
        var Result=Judge(Check,Outcome,Trx,Measure) with{
            Seconds=Math.Round(Outcome.Seconds,2),Log=Log,Command=string.Join(' ',Command.Select(Quote))
        };
        if(Result.State==CheckState.Passed){return Result;}
        if(Result.Failures is not {Length:>0}){
            // ビルドの失敗は、記録を開かなくても場所と理由が分かるようにする。
            Result=Result with{Failures=BuildErrors().Matches(Outcome.Output).Select(Item=>Item.Value.Trim()).Distinct().Take(MaximumFailures).ToArray()};
        }
        return Result with{LogTail=Outcome.Output.Split('\n',StringSplitOptions.RemoveEmptyEntries).TakeLast(TailLines).ToArray()};
    }

    private static CheckResult Judge(FeatureCheck Check,ProcessOutcome Outcome,string Trx,string Measure){
        CheckResult Fail(string Reason)=>new(Check.Id,Check.Stage,CheckState.Failed,Reason);
        if(Outcome.TimedOut){return Fail(Check.TimeoutSeconds+T(" 秒で終わらなかったため止めました。"," s passed without finishing, so it was stopped."," s sin terminar; se detuvo."," 秒内未结束，已停止。","초 안에 끝나지 않아 중지했습니다."));}
        TestCounts? Tests=null;
        string[] Failures=[];
        if(Check.MinTests>0){
            if(!File.Exists(Trx)){return Fail(T("試験の結果ファイルがありません（終了コード ","There is no test result file (exit code ","No hay archivo de resultados de pruebas (código de salida ","没有测试结果文件（退出代码 ","시험 결과 파일이 없습니다(종료 코드 ")+Outcome.ExitCode+T("）。",").",").","）。",")."));}
            (Tests,Failures)=ReadTests(Trx);
            if(Tests.Executed<Check.MinTests){
                return Fail(T("実行された試験は ","Only ","Se ejecutaron ","实际执行的测试为 ","실행된 시험은 ")+Tests.Executed+T(" 件で、必要な "," tests ran, fewer than the required "," pruebas, menos de las "," 项，少于所需的 ","건으로, 필요한 ")+Check.MinTests+T(" 件に足りません。","."," necesarias."," 项。","건에 못 미칩니다.")) with{Tests=Tests,Failures=Failures};
            }
        }
        ExpectationResult[] Values=[];
        if(Check.Expect is {Length:>0} Expect){
            if(!File.Exists(Measure)){return Fail(T("測定の結果ファイルがありません（終了コード ","There is no measurement result file (exit code ","No hay archivo de resultados de medición (código de salida ","没有测量结果文件（退出代码 ","측정 결과 파일이 없습니다(종료 코드 ")+Outcome.ExitCode+T("）。",").",").","）。",").")) with{Tests=Tests,Failures=Failures};}
            JsonObject Measures;
            try{
                Measures=JsonNode.Parse(File.ReadAllText(Measure))!["measures"]!.AsObject();
            }catch(Exception Error) when(Error is System.Text.Json.JsonException or NullReferenceException or InvalidOperationException){
                return Fail(T("測定の結果を読めません。","Cannot read the measurement result. ","No se puede leer el resultado de la medición. ","无法读取测量结果。","측정 결과를 읽을 수 없습니다. ")+Error.Message);
            }
            Values=Expect.Select(Item=>Compare(Measures,Item)).ToArray();
        }
        var Judged=Check.MinTests>0||Values.Length>0;
        // 測れなかった値は、不合格の証拠にもならない。
        if(Values.Any(Value=>Value.Actual==null)){Judged=false;}
        var Reasons=new List<string>();
        if(Tests is {Failed:>0}){Reasons.Add(T("試験 ","","Fallaron ","有 ","시험 ")+Tests.Failed+T(" 件が不合格です。"," tests failed."," pruebas."," 项测试未通过。","건이 불합격입니다."));}
        foreach(var Value in Values.Where(Value=>!Value.Passed)){
            if(Value.Actual==null){
                Reasons.Add(Value.Measure+T(" の測定値がありません。"," has no measured value."," no tiene valor medido."," 没有测量值。","의 측정값이 없습니다."));
            }else{
                Reasons.Add(Value.Measure+T(" は "," is "," es "," 为 ","은(는) ")+Value.Actual.ToJsonString()+T(" で、条件（",", which does not satisfy the condition (",", que no cumple la condición (","，不满足条件（","(으)로, 조건(")+Value.Op+" "+Value.Expected?.ToJsonString()+T("）を満たしません。",").",").","）。",")을 충족하지 않습니다."));
            }
        }
        if(Reasons.Count==0&&Outcome.ExitCode!=0){
            Reasons.Add(T("終了コードが ","The exit code is ","El código de salida es ","退出代码为 ","종료 코드가 ")+Outcome.ExitCode+T(" です。",".",".","。","입니다."));
            Judged=false;
        }
        var State=CheckState.Passed;
        if(Reasons.Count>0){State=CheckState.Failed;}
        return new(Check.Id,Check.Stage,State,string.Join(" ",Reasons),Judged,Tests:Tests,Expectations:Values,Failures:Failures);
    }

    private static ExpectationResult Compare(JsonObject Measures,Expectation Item){
        var Expected=JsonNode.Parse(Item.Value.GetRawText());
        Measures.TryGetPropertyValue(Item.Measure,out var Actual);
        var Passed=false;
        if(Item.Op=="eq"){
            Passed=Actual!=null&&JsonNode.DeepEquals(Actual,Expected);
        }else if(Actual is JsonValue Number&&Number.TryGetValue<double>(out var Value)){
            var Limit=Item.Value.GetDouble();
            Passed=Item.Op=="ge"&&Value>=Limit||Item.Op=="le"&&Value<=Limit;
        }
        return new(Item.Measure,Item.Op,Expected,Actual?.DeepClone(),Passed);
    }

    private static (TestCounts Counts,string[] Failures) ReadTests(string Trx){
        var Document=XDocument.Load(Trx);
        XNamespace Space="http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var Counters=Document.Descendants(Space+"Counters").Single();
        int Count(string Name)=>int.Parse(Counters.Attribute(Name)!.Value,CultureInfo.InvariantCulture);
        var Failures=Document.Descendants(Space+"UnitTestResult").Where(Item=>(string?)Item.Attribute("outcome")=="Failed")
            .Select(Item=>(string?)Item.Attribute("testName")+": "+Item.Descendants(Space+"Message").FirstOrDefault()?.Value.ReplaceLineEndings(" "))
            .Take(MaximumFailures).ToArray();
        return (new(Count("executed"),Count("passed"),Count("failed")),Failures);
    }

    private static string Quote(string Part){
        if(Part.Length>0&&!Part.Any(char.IsWhiteSpace)&&!Part.Contains(';')&&!Part.Contains('|')&&!Part.Contains('&')){return Part;}
        return "'"+Part.Replace("'","''")+"'";
    }
}
