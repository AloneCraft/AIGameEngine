using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring;

internal sealed record 試遊条件(int Frames,string Input,ReportExpectation[] Expect,float CursorX=0.5f,float CursorY=0.5f,string Adapter=Playtest.Hardware);
public sealed record ReportExpectation(string Path,JsonElement Value,string Op="eq");
public sealed record ScenarioCheck(ReportExpectation Expected,JsonNode? Actual,bool Passed);
public sealed record ScenarioResult(bool Passed,string Evidence,string Screenshot,bool SourcesUnchanged,ScenarioCheck[] Checks);

internal static class 試遊{
    internal static async Task<ScenarioResult> 実行(GameWorkspace Workspace,string Game,試遊条件 Scenario,CancellationToken Token){
        if(Scenario.Expect.Length==0||Scenario.Expect.Any(C=>C==null||string.IsNullOrWhiteSpace(C.Path)
            ||C.Path.Split('.').Any(string.IsNullOrEmpty)||C.Op is not ("eq" or "ge" or "le")
            ||C.Op!="eq"&&C.Value.ValueKind!=JsonValueKind.Number)){
            throw new InvalidDataException(T("expect には 1 件以上の比較条件が必要です。数値には ge、le も使えます。","expect needs at least one comparison condition. ge and le are also available for numbers.","expect necesita al menos una condición. Para números también se admiten ge y le.","expect 至少需要 1 个比较条件。数值也可用 ge、le。","expect에는 비교 조건이 1개 이상 필요합니다. 숫자에는 ge, le도 쓸 수 있습니다."));
        }
        foreach(var Entry in Scenario.Input.Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)){
            var Parts=Entry.Split('@');
            var Interval=Parts.Last().Split('-');
            if(Parts.Length!=2||string.IsNullOrWhiteSpace(Parts[0])||Interval.Length!=2
                ||!int.TryParse(Interval[0],out var Start)||!int.TryParse(Interval[1],out var End)
                ||Start<0||Start>=End||End>Scenario.Frames){
                throw new InvalidDataException(T("入力は再生区間内で指定してください。例 MouseLeft@1-2","Specify inputs within the playback range. Example: MouseLeft@1-2","Indique las entradas dentro del intervalo de reproducción. Ejemplo: MouseLeft@1-2","输入请指定在播放区间内。例：MouseLeft@1-2","입력은 재생 구간 안에서 지정하세요. 예: MouseLeft@1-2"));
            }
        }
        var Before=版一覧(Workspace,Game);
        var Run=await Playtest.Run(Workspace,Game,Scenario.Frames,Scenario.Input,Scenario.CursorX,Scenario.CursorY,Scenario.Adapter,Token);
        var Unchanged=Before.SequenceEqual(版一覧(Workspace,Game));
        var Report=JsonNode.Parse(Run.Report.GetRawText())!.AsObject();
        Report["focusHorizontalDistance"]=水平変位(Report["focusPositions"]);
        var Checks=Scenario.Expect.Select(C=>比較(Report,C)).ToArray();
        var Evidence=Path.Combine(Path.GetDirectoryName(Run.Screenshot)!,"result.json");
        var Result=new ScenarioResult(Unchanged&&Checks.All(C=>C.Passed),Evidence,Run.Screenshot,Unchanged,Checks);
        File.WriteAllText(Evidence,JsonSerializer.Serialize(new{Game,Scenario,Sources=Before,Result},GameDevelopment.Json));
        return Result;
    }

    // 企画書はゲームに入らないので、試遊の間に作者が直しても結果は有効のままにする。
    internal static Dictionary<string,string> 版一覧(GameWorkspace Workspace,string Game)=>
        Workspace.Inspect(Game).Files.Where(Path=>!GameWorkspace.IsPlanning(Path)).ToDictionary(Path=>Path,Path=>Workspace.Read(Game,Path).Revision);

    // カメラの親の水平変位。描画レポートの観測値だけを扱い、ECS の論理座標には書き戻さない。
    private static double? 水平変位(JsonNode? Positions){
        if(Positions is not JsonArray{Count:>=2} Samples||Samples[0] is not JsonArray{Count:3} A
            ||Samples[^1] is not JsonArray{Count:3} B){return null;}
        return double.Hypot(B[0]!.GetValue<double>()-A[0]!.GetValue<double>(),B[2]!.GetValue<double>()-A[2]!.GetValue<double>());
    }

    private static ScenarioCheck 比較(JsonObject Report,ReportExpectation Check){
        JsonNode? Current=Report;
        foreach(var Part in Check.Path.Split('.')){
            if(Current is JsonObject Obj&&Obj.TryGetPropertyValue(Part,out var Value)){
                Current=Value;
            }else if(Current is JsonArray Array&&int.TryParse(Part,NumberStyles.None,CultureInfo.InvariantCulture,out var Index)&&Index<Array.Count){
                Current=Array[Index];
            }else{
                return new(Check,null,false);
            }
        }
        if(Check.Op=="eq"){return new(Check,Current,JsonNode.DeepEquals(Current,JsonNode.Parse(Check.Value.GetRawText())));}
        if(Current is not JsonValue Number||!Number.TryGetValue<double>(out var Actual)){return new(Check,Current,false);}
        var Expected=Check.Value.GetDouble();
        return new(Check,Current,Check.Op=="ge"?Actual>=Expected:Actual<=Expected);
    }
}
