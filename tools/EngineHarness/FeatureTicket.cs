using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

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
            throw new HarnessException("名前には英小文字と数字を使い、区切りは . か - にしてください。例 physics.hinge");
        }
    }

    internal static T Read<T>(string FullPath){
        try{
            return JsonSerializer.Deserialize<T>(File.ReadAllText(FullPath),Json)??throw new HarnessException(FullPath+" が空です。");
        }catch(JsonException Error){
            throw new HarnessException(FullPath+" を読めません。"+Error.Message);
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
        if(Ticket.Feature!=Name){Problems.Add("feature がフォルダー名と一致しません。");}
        if(string.IsNullOrWhiteSpace(Ticket.Purpose)){Problems.Add("purpose が空です。");}
        RequireTexts(Problems,"invariants",Ticket.Invariants);
        RequireTexts(Problems,"oracle",Ticket.Oracle);
        RequireTexts(Problems,"sources",Ticket.Sources);
        RequireTexts(Problems,"frozen",Ticket.Frozen);
        if(Ticket.NeedsAuthor.Any(Item=>Item==null||string.IsNullOrWhiteSpace(Item.Question))){Problems.Add("needsAuthor の question が空です。");}
        if(Ticket.Checks.Any(Check=>Check==null)){
            Problems.Add("checks に null があります。");
        }else{
            if(Ticket.Checks.All(Check=>Check.Stage!=BuildStage)){Problems.Add("stage 1（ビルド）の検査が必要です。");}
            if(Ticket.Checks.All(Check=>Check.Stage==BuildStage)){Problems.Add("stage 2 以降の検査が必要です。");}
            ValidateChecks(Problems,Ticket.Checks);
        }
        Throw(Problems);
    }

    private static void ValidateChecks(List<string> Problems,FeatureCheck[] Checks){
        var Ids=new HashSet<string>();
        var Builds=Checks.Where(Check=>Check.Stage==BuildStage).Select(Check=>Check.Id).ToHashSet();
        foreach(var Check in Checks){
            if(Check.Needs is { } Needs&&(Check.Stage==BuildStage||Needs.Length==0||Needs.Any(Id=>!Builds.Contains(Id)))){Problems.Add(Check.Id+" の needs には段 1 の検査の id を指定してください。");}
            if(string.IsNullOrWhiteSpace(Check.Id)||!NamePattern().IsMatch(Check.Id)||!Ids.Add(Check.Id)){
                Problems.Add("検査の id が不正か、重複しています: "+Check.Id);
            }
            if(Check.Stage is <BuildStage or >LastStage){Problems.Add(Check.Id+" の stage は 1～8 です。");}
            if(string.IsNullOrWhiteSpace(Check.Purpose)){Problems.Add(Check.Id+" の purpose が空です。");}
            if(Check.Run.Length==0||Check.Run.Any(string.IsNullOrWhiteSpace)){Problems.Add(Check.Id+" の run が空です。");}
            if(Check.TimeoutSeconds is <1 or >7200){Problems.Add(Check.Id+" の timeoutSeconds は 1～7200 です。");}
            if(Check.MinTests<0){Problems.Add(Check.Id+" の minTests は 0 以上です。");}
            var Expect=Check.Expect??[];
            if(Check.MinTests>0!=Uses(Check,"{trx}")){Problems.Add(Check.Id+" では minTests と {trx} を組で指定してください。");}
            if(Expect.Length>0!=Uses(Check,"{measure}")){Problems.Add(Check.Id+" では expect と {measure} を組で指定してください。");}
            // 終了コードだけでは、何も調べずに終わった場合と区別できない。
            if(Check.Stage!=BuildStage&&Check.MinTests==0&&Expect.Length==0){Problems.Add(Check.Id+" には minTests か expect が必要です。");}
            if(Check.Stage==BuildStage&&Check.StartsFailing){Problems.Add(Check.Id+" はビルドの検査なので startsFailing を使えません。");}
            foreach(var Item in Expect){
                if(Item==null||string.IsNullOrWhiteSpace(Item.Measure)||Item.Op is not ("eq" or "ge" or "le")
                    ||Item.Op!="eq"&&Item.Value.ValueKind!=JsonValueKind.Number){
                    Problems.Add(Check.Id+" の expect が不正です。op は eq、ge、le で、ge と le の value は数値です。");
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
                Problems.Add("mutants に null があります。");
                continue;
            }
            if(string.IsNullOrWhiteSpace(Mutant.Id)||!Ids.Add(Mutant.Id)){Problems.Add("壊し方の id が空か、重複しています: "+Mutant.Id);}
            if(string.IsNullOrWhiteSpace(Mutant.Breaks)){Problems.Add(Mutant.Id+" の breaks（何が壊れるか）が空です。");}
            if(string.IsNullOrEmpty(Mutant.Find)||Mutant.Find==Mutant.Replace){Problems.Add(Mutant.Id+" の find と replace を確認してください。");}
            if(Mutant.CaughtBy.Length==0||Mutant.CaughtBy.Any(Id=>!Judging.Contains(Id))){
                Problems.Add(Mutant.Id+" の caughtBy には stage 2 以降の検査の id を指定してください。");
            }
            if(FrozenFiles.Contains(Mutant.File.Replace('\\','/'),StringComparer.OrdinalIgnoreCase)){Problems.Add(Mutant.Id+" は検査のファイルを壊しています。実装の側を壊してください。");}
        }
        Throw(Problems);
    }

    private static bool Uses(FeatureCheck Check,string Token)=>Check.Run.Any(Part=>Part.Contains(Token,StringComparison.Ordinal));
    private static void RequireTexts(List<string> Problems,string Name,string[] Values){
        if(Values.Length==0||Values.Any(string.IsNullOrWhiteSpace)){Problems.Add(Name+" には空でない項目が 1 件以上必要です。");}
    }
    private static void Throw(List<string> Problems){
        if(Problems.Count>0){throw new HarnessException(string.Join("\n",Problems));}
    }
}
