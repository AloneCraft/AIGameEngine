namespace AIGameEngine.EngineHarness;

/// <summary>複製の <paramref name="File"/> に、依頼のフォルダーの <paramref name="From"/> を置く。</summary>
internal sealed record TrialFile(string File,string From);
internal sealed record TrialEdit(string File,string Find,string Replace);
internal sealed record TrialChange(TrialFile[] Files,TrialEdit[] Edits);

/// <summary>同じ条件で何度も頼む依頼。</summary>
/// <param name="Request">AI に渡す文。1 行ずつ書く。</param>
/// <param name="Start">頼む前の状態に変えるもの。</param>
/// <param name="Allowed">変えてよいファイル。/ で終わるものは、その中すべて。</param>
/// <param name="Grading">採点のときだけ複製に置くもの。</param>
internal sealed record Trial(string Id,string Purpose,string[] Request,TrialChange Start,string[] Allowed,TrialFile[] Grading,FeatureCheck[] Checks);

/// <summary>採点を試す見本。<paramref name="Fails"/> は落ちるはずの検査で、空なら正解。</summary>
internal sealed record TrialSample(string Id,string Note,string[] Fails,TrialChange Change);

/// <summary>外してもよいかを調べる手順。</summary>
/// <param name="Covers">補っている AI の苦手なこと。</param>
/// <param name="Requests">判定に使う依頼。</param>
/// <param name="Remove">手順を外すための、文章の書き換え。</param>
internal sealed record TrialProcedure(string Id,string Covers,string[] Requests,TrialEdit[] Remove);

/// <param name="Runs">判定に必要な、ありとなしそれぞれの回数。</param>
/// <param name="Hide">AI に渡す複製に入れないもの。</param>
internal sealed record TrialSettings(int Runs,string[] Hide,TrialProcedure[] Procedures);

/// <summary>渡している途中の試し。リポジトリの .artifacts に置き、複製には入れない。</summary>
/// <param name="Version">手順を外す前の全ファイルと、依頼と、手順の版。同じものどうしだけを比べる。</param>
/// <param name="Definition">依頼と採点の版。</param>
/// <param name="Files">渡したときのファイルの指紋。</param>
internal sealed record TrialRun(string Id,string Request,string Procedure,bool With,string Ai,string Version,string Definition,string StartedUtc,string Work,SortedDictionary<string,string> Files);

internal sealed record TrialScore(string Id,bool Passed,string Reason,string[] Failures);
/// <param name="Fixes">作者が直した回数。</param>
/// <param name="Defects">後で見つかった不具合の数。</param>
internal sealed record TrialRecord(
    string Id,string Request,string Procedure,bool With,string Ai,string Version,string StartedUtc,string FinishedUtc,bool Passed,TrialScore[] Checks,string[] Changed,string[] Outside,
    int? Fixes=null,int? Defects=null,double? Minutes=null,double? Cost=null,string? Note=null);

internal static partial class FeatureFiles{
    /// <summary>変えてよい範囲の検査の名前。どの依頼でも、ハーネスが行う。</summary>
    internal const string Scope="scope";

    internal static void Validate(Trial Trial,string Name){
        var Problems=new List<string>();
        if(Trial.Id!=Name){Problems.Add("id がフォルダー名と一致しません。");}
        if(string.IsNullOrWhiteSpace(Trial.Purpose)){Problems.Add("purpose が空です。");}
        RequireTexts(Problems,"allowed",Trial.Allowed);
        if(!Trial.Request.Any(Line=>!string.IsNullOrWhiteSpace(Line))){Problems.Add("request が空です。");}
        if(Trial.Checks.Length==0||Trial.Checks.Any(Check=>Check==null)){
            Problems.Add("checks には検査が 1 件以上必要です。");
        }else{
            if(Trial.Checks.Any(Check=>Check.Stage==BuildStage)){Problems.Add("依頼の検査は stage 2 以降にしてください。ビルドは検査のコマンドに含めます。");}
            if(Trial.Checks.Any(Check=>Check.Id==Scope)){Problems.Add(Scope+" は、変えてよい範囲の検査に使う名前です。");}
            ValidateChecks(Problems,Trial.Checks);
        }
        Throw(Problems.Select(Problem=>Name+": "+Problem).ToList());
    }

    internal static void Validate(TrialSettings Settings){
        var Problems=new List<string>();
        if(Settings.Runs<1){Problems.Add("runs は 1 以上です。");}
        var Ids=new HashSet<string>();
        foreach(var Procedure in Settings.Procedures){
            if(!NamePattern().IsMatch(Procedure.Id)||!Ids.Add(Procedure.Id)){Problems.Add("手順の id が不正か、重複しています: "+Procedure.Id);}
            //補っていることを言えない手順は、比べても判断できない
            if(string.IsNullOrWhiteSpace(Procedure.Covers)){Problems.Add(Procedure.Id+" の covers（補っていること）が空です。");}
            if(Procedure.Requests.Length==0||Procedure.Remove.Length==0){Problems.Add(Procedure.Id+" には requests と remove が 1 件以上必要です。");}
        }
        Throw(Problems);
    }
}
