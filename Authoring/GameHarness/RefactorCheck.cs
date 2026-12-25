using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace AIGameEngine.Authoring;

/// <summary>整理の前の記録を取れたか。取れなければ理由が <see cref="Problems"/> に入り、記録は残さない。</summary>
public sealed record RefactorStart(bool Ready,string[] Problems,int Tests,int Scenarios,string[] Unverified);
/// <summary>整理の前後の違い。Stage は build、tests、test-files、playtest。</summary>
public sealed record RefactorDifference(string Stage,string Target,string? Before,string? After,string Message);
/// <summary><see cref="Same"/> は、比べたものがすべて同じだったこと。比べていないものは <see cref="Unverified"/>、毎回変わるので比べない項目は <see cref="Unstable"/> に入る。</summary>
public sealed record RefactorResult(bool Same,RefactorDifference[] Differences,int Omitted,string[] ChangedSources,int Tests,int Scenarios,string[] Unverified,string[] Unstable,RefactorCoverage Coverage);

/// <param name="Build">auto は、Windows の上なら Windows 版を作り、ほかでは作らない。none は作らない。</param>
internal sealed record 整理条件(string Build="auto",試遊条件[]? Scenarios=null);
/// <param name="Cases">試験の名前と結果。同じ名前が続くことがある。</param>
/// <param name="Lines">ゲームのファイルごとの、試験が通った行。記録できなければ null。</param>
internal sealed record 試験結果(string[] Cases,string? Failure,Dictionary<string,通った行>? Lines=null);
/// <param name="Report">試遊の記録。動かせなかったときは error に理由だけを入れる。</param>
/// <param name="Image">画像の版。動かせなかったときは空。</param>
internal sealed record 試遊結果(bool Passed,JsonNode Report,string Image);
/// <summary>実際に動かす部分。</summary>
internal sealed record 動かし方(Func<string,Task<BuildResult>> Build,Func<string,Task<試験結果>> Test,Func<試遊条件,Task<試遊結果>> Play){
    internal static 動かし方 本物(GameWorkspace Workspace,string Game,CancellationToken Token)=>new(
        Target=>Workspace.Recompile(Game,Token,Target),
        Project=>ゲームの試験.動かす(Workspace.GameDirectory(Game),Project,Token),
        Scenario=>試遊する(Workspace,Game,Scenario,Token));

    private static async Task<試遊結果> 試遊する(GameWorkspace Workspace,string Game,試遊条件 Scenario,CancellationToken Token){
        try{
            var Played=await 試遊.実行(Workspace,Game,Scenario,Token);
            var Report=JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(Path.GetDirectoryName(Played.Screenshot)!,"report.json"),Token))!;
            return new(Played.Passed,Report,Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(Played.Screenshot,Token))));
        }catch(Exception Error)when(Error is IOException or InvalidOperationException or InvalidDataException){
            //ゲームが途中で落ちた場合も、整理の結果として返す
            return new(false,new JsonObject{["error"]=Error.Message},"");
        }
    }
}

/// <summary>ゲームのフォルダーにある、dotnet test で動く試験。</summary>
internal static class ゲームの試験{
    private static readonly TimeSpan Limit=TimeSpan.FromMinutes(10);

    /// <summary>試験のプロジェクトと、試験の形でないので動かせないプロジェクト。</summary>
    internal static (string[] Tests,string[] Others) 探す(string Root,string Game){
        var Projects=ファイル(Root,"").Where(Item=>Item.EndsWith(".csproj",StringComparison.OrdinalIgnoreCase)&&Item!=Game+".csproj").ToArray();
        //直下のプロジェクトは、どのファイルが試験の側かをフォルダーで分けられない
        var Tests=Projects.Where(Item=>Item.Contains('/')&&File.ReadAllText(Path.Combine(Root,Item)).Contains("Microsoft.NET.Test.Sdk",StringComparison.OrdinalIgnoreCase)).ToArray();
        return (Tests,[..Projects.Except(Tests)]);
    }

    /// <summary>試験のプロジェクトのフォルダーにあるファイルの版。答えの表などのデータも含む。</summary>
    internal static Dictionary<string,string> 版一覧(string Root,IEnumerable<string> Projects){
        var Found=new Dictionary<string,string>();
        foreach(var Project in Projects){
            foreach(var Item in ファイル(Root,Path.GetDirectoryName(Project)!)){
                Found[Item]=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Root,Item))));
            }
        }
        return Found;
    }

    private static IEnumerable<string> ファイル(string Root,string Folder){
        var Start=new DirectoryInfo(Path.Combine(Root,Folder));
        if(!Start.Exists){yield break;}
        foreach(var Item in Start.EnumerateFileSystemInfos().OrderBy(Item=>Item.Name,StringComparer.Ordinal)){
            if(Item.Attributes.HasFlag(FileAttributes.ReparsePoint)||Item.Name.StartsWith('.')){continue;}
            var Relative=Path.Combine(Folder,Item.Name).Replace('\\','/');
            if(Item is FileInfo){
                yield return Relative;
            }else if(Item.Name is not ("bin" or "obj" or "TestResults")){
                foreach(var Inner in ファイル(Root,Relative)){yield return Inner;}
            }
        }
    }

    internal static async Task<試験結果> 動かす(string Root,string Project,CancellationToken Token){
        var Results=Directory.CreateDirectory(Path.Combine(Root,".cge","refactor",Guid.NewGuid().ToString("N"))).FullName;
        try{
            var PathName=Path.Combine(Root,Project);
            var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Path.GetDirectoryName(PathName)!,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            Info.Environment["DOTNET_CLI_FORCE_UTF8_ENCODING"]="1";
            foreach(var Arg in new[]{"test",PathName,"--nologo","-nodeReuse:false","--logger","trx;LogFilePrefix=result","--results-directory",Results,"--collect","Code Coverage;Format=cobertura"}){Info.ArgumentList.Add(Arg);}
            using var Child=Process.Start(Info)??throw new IOException("dotnet を起動できません。");
            using var Ending=CancellationTokenSource.CreateLinkedTokenSource(Token);
            Ending.CancelAfter(Limit);
            using var Stopping=Child.KillWith(Ending.Token);
            var (Out,Error)=(Child.StandardOutput.ReadToEndAsync(CancellationToken.None),Child.StandardError.ReadToEndAsync(CancellationToken.None));
            try{
                await Child.WaitForExitAsync(Ending.Token);
            }catch(OperationCanceledException){
                if(!Child.HasExited){Child.Kill(true);}
                await Child.WaitForExitAsync(CancellationToken.None);
                Token.ThrowIfCancellationRequested();
                return new([],$"{Limit.TotalMinutes} 分たっても終わりませんでした。");
            }
            //この道具は Microsoft.NET.Test.Sdk に付いてくる。使えない環境では試験だけが動き、記録は残らない
            var Lines=整理の範囲.読む(Root,Directory.GetFiles(Results,"*.cobertura.xml",SearchOption.AllDirectories));
            var Cases=Directory.GetFiles(Results,"*.trx").Order(StringComparer.Ordinal).SelectMany(読む).ToArray();
            //落ちた試験があるための終了コードは、試験ごとの結果で示す
            if(Child.ExitCode!=0&&!Cases.Any(Case=>Case.EndsWith("\tFailed",StringComparison.Ordinal))){return new(Cases,要点(await Out+await Error));}
            return new(Cases,null,Lines);
        }finally{Directory.Delete(Results,true);}
    }

    private static IEnumerable<string> 読む(string PathName)=>XDocument.Load(PathName).Descendants().Where(Item=>Item.Name.LocalName=="UnitTestResult")
        .Select(Item=>(string?)Item.Attribute("testName")+"\t"+(string?)Item.Attribute("outcome"));

    private static string 要点(string Output){
        var Lines=Output.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        var Errors=Lines.Where(Line=>Line.Contains("error",StringComparison.OrdinalIgnoreCase)).Take(5).ToArray();
        if(Errors.Length==0){Errors=Lines.TakeLast(5).ToArray();}
        return string.Join('\n',Errors);
    }
}

internal static class 整理の確認{
    private const int 示す数=100,文字数=300,示す行=50;
    private const string 画像="image";
    private static readonly JsonSerializerOptions 書き方=new(GameDevelopment.Json){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};

    /// <param name="Files">試験の側のファイルの版。</param>
    /// <param name="Tests">試験のプロジェクトごとの、名前と結果。</param>
    /// <param name="Code">試験の側を除いた C# の本文。</param>
    /// <param name="Lines">試験が通った行。記録できなければ null。</param>
    private sealed record 記録(string Build,試遊条件[] Scenarios,Dictionary<string,string> Sources,Dictionary<string,string> Files,
        Dictionary<string,int> Warnings,Dictionary<string,string[]> Tests,試遊の記録[] Plays,Dictionary<string,string> Code,Dictionary<string,通った行>? Lines);
    /// <param name="Unstable">同じ入力で 2 回動かして違ったので、比べない項目。</param>
    private sealed record 試遊の記録(JsonNode Report,string Image,string[] Unstable);
    /// <summary>試遊の記録の、一つの違い。値がない側は null。</summary>
    private sealed record 値の違い(string Path,string? Before,string? After);

    internal static async Task<RefactorStart> 始める(GameWorkspace Workspace,string Game,整理条件 Request,動かし方 Tools){
        if(Request.Build is not ("auto" or "none" or "Windows" or "Android" or "Browser")){
            throw new ArgumentException("build は auto、none、Windows、Android、Browser から選んでください。");
        }
        var Root=Workspace.GameDirectory(Game);
        var Target=Request.Build;
        if(Target=="auto"){
            if(OperatingSystem.IsWindows()){Target="Windows";}else{Target="none";}
        }
        var Scenarios=Request.Scenarios??[];
        var Sources=試遊.版一覧(Workspace,Game);
        //前の整理の記録と比べてしまわないように、先に消す
        Directory.CreateDirectory(Path.GetDirectoryName(保存先(Root))!);
        File.Delete(保存先(Root));
        var (Projects,Others)=ゲームの試験.探す(Root,Game);
        var Unverified=比べないもの(Target,Projects,Others,Scenarios);
        RefactorStart Stop(params string[] Problems)=>new(false,Problems,0,0,Unverified);
        if(Target=="none"&&Projects.Length==0&&Scenarios.Length==0){
            return Stop("比べるものがありません。整理の前に、今の動きを固定する試験か試遊の条件を用意してください。");
        }
        var Files=ゲームの試験.版一覧(Root,Projects);
        var Warnings=new Dictionary<string,int>();
        if(Target!="none"){
            var Built=await Tools.Build(Target);
            if(Built.ExitCode!=0){return Stop("ビルドが通りません。"+誤り(Built));}
            Warnings=警告(Built,Root);
        }
        var Tests=new Dictionary<string,string[]>();
        var Covered=new List<Dictionary<string,通った行>?>();
        var Problems=new List<string>();
        foreach(var Project in Projects){
            var Result=await Tools.Test(Project);
            Tests[Project]=Result.Cases;
            Covered.Add(Result.Lines);
            var Failed=Result.Cases.Where(Case=>Case.EndsWith("\tFailed",StringComparison.Ordinal)).Select(名前).ToArray();
            if(Result.Failure!=null){
                Problems.Add($"{Project} を動かせません。{Result.Failure}");
            }else if(Failed.Length>0){
                Problems.Add($"{Project} の {Failed.Length} 件が、整理の前から不合格です。{string.Join('、',Failed.Take(10))}");
            }else if(!Result.Cases.Any(Case=>Case.EndsWith("\tPassed",StringComparison.Ordinal))){
                Problems.Add($"{Project} に、合格した試験が 1 件もありません。");
            }
        }
        if(Problems.Count>0){return Stop([..Problems]);}
        var Code=本文(Workspace,Game,Sources,Files);
        var Plays=new List<試遊の記録>();
        for(var At=0;At<Scenarios.Length;At++){
            var First=await Tools.Play(Scenarios[At]);
            if(!First.Passed){return Stop(試遊名(At)+"が、整理の前から条件に合いません。"+理由(First));}
            var Second=await Tools.Play(Scenarios[At]);
            if(!Second.Passed){return Stop(試遊名(At)+"の 2 回目が条件に合いません。結果が毎回変わる試遊では比べられません。"+理由(Second));}
            var Unstable=値を比べる(First,Second,[]).Select(Item=>Item.Path);
            Plays.Add(new(First.Report,First.Image,[..Unstable]));
        }
        if(!同じ版(Sources,試遊.版一覧(Workspace,Game))||!同じ版(Files,ゲームの試験.版一覧(Root,Projects))){
            return Stop("記録を取る間にソースが変わりました。編集を止めて、もう一度始めてください。");
        }
        var Text=JsonSerializer.Serialize(new 記録(Target,Scenarios,Sources,Files,Warnings,Tests,[..Plays],Code,通った範囲(Covered)),書き方);
        await File.WriteAllTextAsync(保存先(Root),Text);
        return new(true,[],Tests.Values.Sum(Cases=>Cases.Length),Plays.Count,Unverified);
    }

    internal static async Task<RefactorResult> 比べる(GameWorkspace Workspace,string Game,動かし方 Tools){
        var Root=Workspace.GameDirectory(Game);
        if(!File.Exists(保存先(Root))){throw new InvalidOperationException("整理の前の記録がありません。コードを変える前に refactor-start で記録してください。");}
        記録 Before;
        try{
            Before=JsonSerializer.Deserialize<記録>(await File.ReadAllTextAsync(保存先(Root)),書き方)!;
        }catch(JsonException Error){
            throw new InvalidOperationException("整理の前の記録を読めません。整理の前のコードに戻し、refactor-start で記録を取り直してください。",Error);
        }
        var (Projects,Others)=ゲームの試験.探す(Root,Game);
        //整理の間に足した試験のプロジェクトも、試験の側の変更として示す
        var All=Before.Tests.Keys.Union(Projects).ToArray();
        var Sources=試遊.版一覧(Workspace,Game);
        var Files=ゲームの試験.版一覧(Root,All);
        var Code=本文(Workspace,Game,Sources,Files);
        var Covered=new List<Dictionary<string,通った行>?>();
        var Found=new List<RefactorDifference>();
        foreach(var Name in 変わった(Before.Files,Files)){
            Found.Add(new("test-files",Name,Before.Files.GetValueOrDefault(Name),Files.GetValueOrDefault(Name),
                "整理の間に試験の側が変わったので、同じ試験で比べたことになりません。試験を足すなら、整理の前に足して記録を取り直してください。"));
        }
        if(await ビルドを比べる(Before,Root,Tools,Found)){
            foreach(var (Project,Cases) in Before.Tests){
                var Result=await Tools.Test(Project);
                Covered.Add(Result.Lines);
                試験を比べる(Project,Cases,Result,Found);
            }
            for(var At=0;At<Before.Plays.Length;At++){await 試遊を比べる(試遊名(At),Before.Scenarios[At],Before.Plays[At],Tools,Found);}
        }
        if(!同じ版(Sources,試遊.版一覧(Workspace,Game))||!同じ版(Files,ゲームの試験.版一覧(Root,All))){
            throw new IOException("比べる間にソースが変わりました。編集を止めて、もう一度比べてください。");
        }
        var Shown=Found.Take(示す数).ToArray();
        var Unstable=Before.Plays.SelectMany((Play,At)=>Play.Unstable.Select(Item=>試遊名(At)+": "+まとめた名前(Item))).Distinct().ToArray();
        return new(Found.Count==0,Shown,Found.Count-Shown.Length,変わった(Before.Sources,Sources),Before.Tests.Values.Sum(Cases=>Cases.Length),Before.Plays.Length,
            比べないもの(Before.Build,[..Before.Tests.Keys],Others,Before.Scenarios),Unstable,範囲(Before,Code,通った範囲(Covered)));
    }

    /// <summary>すべての試験で記録できたときだけ、通った行を合わせる。一つでも欠けると、通っていないとは言えない。</summary>
    private static Dictionary<string,通った行>? 通った範囲(List<Dictionary<string,通った行>?> Tests){
        if(Tests.Count==0||Tests.Contains(null)){return null;}
        return 整理の範囲.合わせる(Tests.OfType<Dictionary<string,通った行>>());
    }

    private static RefactorCoverage 範囲(記録 Before,Dictionary<string,string> Code,Dictionary<string,通った行>? Lines){
        if(Before.Lines==null||Lines==null){return new(false,[],0);}
        var Found=整理の範囲.調べる(Before.Code,Code,Before.Lines,Lines);
        var Shown=Found.Take(示す行).ToArray();
        return new(true,Shown,Found.Length-Shown.Length);
    }

    private static Dictionary<string,string> 本文(GameWorkspace Workspace,string Game,Dictionary<string,string> Sources,Dictionary<string,string> Files)=>
        Sources.Keys.Where(Name=>Name.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)&&!Files.ContainsKey(Name)).ToDictionary(Name=>Name,Name=>Workspace.Read(Game,Name).Text);

    private static async Task<bool> ビルドを比べる(記録 Before,string Root,動かし方 Tools,List<RefactorDifference> Found){
        if(Before.Build=="none"){return true;}
        var Built=await Tools.Build(Before.Build);
        if(Built.ExitCode!=0){
            Found.Add(new("build",Before.Build,null,null,"ビルドが通らないので、試験と試遊は動かしていません。"+誤り(Built)));
            return false;
        }
        foreach(var (Code,Count) in 警告(Built,Root)){
            var Old=Before.Warnings.GetValueOrDefault(Code);
            if(Count>Old){Found.Add(new("build",Code,Old.ToString(),Count.ToString(),"警告が増えました。"+Built.Diagnostics.First(Item=>Item.Code==Code).Message));}
        }
        return true;
    }

    private static void 試験を比べる(string Project,string[] Cases,試験結果 Result,List<RefactorDifference> Found){
        if(Result.Failure!=null){
            Found.Add(new("tests",Project,null,null,"試験を動かせません。"+Result.Failure));
            return;
        }
        var (Old,New)=(結果(Cases),結果(Result.Cases));
        foreach(var Name in Old.Keys.Union(New.Keys)){
            var (Was,Now)=(Old.GetValueOrDefault(Name),New.GetValueOrDefault(Name));
            if(Was==Now){continue;}
            var Message="試験の結果が変わりました。";
            if(Was==null){Message="整理の前にはなかった試験です。";}
            if(Now==null){Message="整理の前にあった試験がありません。";}
            Found.Add(new("tests",Project+": "+Name,Was,Now,Message));
        }
    }

    private static async Task 試遊を比べる(string Name,試遊条件 Scenario,試遊の記録 Before,動かし方 Tools,List<RefactorDifference> Found){
        var Seen=new HashSet<string>();
        //整理の後に毎回変わるようになった項目も見つけるため、前と同じ回数だけ動かす
        for(var Time=0;Time<2;Time++){
            var After=await Tools.Play(Scenario);
            if(!After.Passed&&Seen.Add("")){Found.Add(new("playtest",Name,null,null,"試遊の条件に合わなくなりました。"+理由(After)));}
            if(After.Image==""){return;}
            foreach(var Item in 値を比べる(new(true,Before.Report,Before.Image),After,Before.Unstable)){
                if(Seen.Add(Item.Path)){Found.Add(new("playtest",Name+": "+Item.Path,短く(Item.Before),短く(Item.After),"同じ入力の試遊の結果が変わりました。"));}
            }
        }
    }

    private static List<値の違い> 値を比べる(試遊結果 Before,試遊結果 After,string[] Unstable){
        var Ignored=Unstable.ToHashSet();
        var Found=new List<値の違い>();
        void Visit(string PathName,JsonNode? Old,JsonNode? New){
            if(Ignored.Contains(PathName)){return;}
            string Child(string Name){
                if(PathName==""){return Name;}
                return PathName+"."+Name;
            }
            if(Old is JsonObject A&&New is JsonObject B){
                foreach(var Name in A.Select(Item=>Item.Key).Union(B.Select(Item=>Item.Key))){
                    var (InOld,InNew)=(A.TryGetPropertyValue(Name,out var X),B.TryGetPropertyValue(Name,out var Y));
                    if(InOld&&InNew){
                        Visit(Child(Name),X,Y);
                    }else if(!Ignored.Contains(Child(Name))){
                        Found.Add(new(Child(Name),中身(InOld,X),中身(InNew,Y)));
                    }
                }
            }else if(Old is JsonArray C&&New is JsonArray D&&C.Count==D.Count){
                for(var At=0;At<C.Count;At++){Visit(Child(At.ToString()),C[At],D[At]);}
            }else if(!JsonNode.DeepEquals(Old,New)){
                //数の違う配列は、どれが増えたかを決められないので、まとめて一つの違いにする
                Found.Add(new(PathName,中身(true,Old),中身(true,New)));
            }
        }
        Visit("",Before.Report,After.Report);
        if(Before.Image!=After.Image&&!Ignored.Contains(画像)){Found.Add(new(画像,Before.Image,After.Image));}
        return Found;
    }

    private static string? 中身(bool Exists,JsonNode? Value){
        if(!Exists){return null;}
        return Value?.ToJsonString(書き方)??"null";
    }

    private static string? 短く(string? Text){
        if(Text==null||Text.Length<=文字数){return Text;}
        return Text[..文字数]+"…";
    }

    //同じ警告は、参照の組み合わせごとに繰り返し書き出される。整理で行と名前は変わるので、種類ごとの数で比べる
    private static Dictionary<string,int> 警告(BuildResult Built,string Root)=>Built.Diagnostics
        .Where(Item=>Item.Severity=="warning"&&ゲームの中(Root,Item.File)).DistinctBy(Item=>(Item.File,Item.Line,Item.Column,Item.Code))
        .GroupBy(Item=>Item.Code).ToDictionary(Group=>Group.Key,Group=>Group.Count());

    private static bool ゲームの中(string Root,string File){
        var Relative=Path.GetRelativePath(Root,Path.Combine(Root,File));
        return !Relative.StartsWith("..",StringComparison.Ordinal)&&!Path.IsPathRooted(Relative);
    }

    private static string 誤り(BuildResult Built){
        var Errors=Built.Diagnostics.Where(Item=>Item.Severity=="error").Take(5).Select(Item=>$"{Path.GetFileName(Item.File)}({Item.Line}) {Item.Code}: {Item.Message}").ToArray();
        if(Errors.Length==0){Errors=Built.Output.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).TakeLast(5).ToArray();}
        return string.Join('\n',Errors);
    }

    private static string 理由(試遊結果 Result){
        if(Result.Image!=""){return "";}
        return (string?)Result.Report["error"]??"";
    }

    private static string[] 比べないもの(string Build,string[] Projects,string[] Others,試遊条件[] Scenarios){
        var Found=new List<string>();
        if(Build=="none"){Found.Add("ゲーム本体のビルド");}
        if(Projects.Length==0){Found.Add("試験（ゲームに dotnet test で動く試験がない）");}
        if(Scenarios.Length==0){Found.Add("試遊（条件を渡していない）");}
        Found.AddRange(Others.Select(Item=>$"{Item}（試験の形でないので動かしていない）"));
        return [..Found];
    }

    /// <summary>試験の名前ごとの結果。同じ名前が続くものは、順番によらない一つの並びにする。</summary>
    private static Dictionary<string,string> 結果(string[] Cases)=>Cases.GroupBy(名前)
        .ToDictionary(Group=>Group.Key,Group=>string.Join(',',Group.Select(Case=>Case[(Case.LastIndexOf('\t')+1)..]).Order(StringComparer.Ordinal)));
    private static string 名前(string Case)=>Case[..Case.LastIndexOf('\t')];
    private static string 試遊名(int At)=>$"試遊 {At+1}";
    /// <summary>フレームごとの値のように番号だけが違う項目を、一つの名前で示す。</summary>
    private static string まとめた名前(string PathName)=>string.Join('.',PathName.Split('.').Select(Part=>{
        if(Part.All(char.IsAsciiDigit)){return "*";}
        return Part;
    }));
    private static string 保存先(string Root)=>Path.Combine(Root,".cge","refactor","before.json");
    private static bool 同じ版(Dictionary<string,string> A,Dictionary<string,string> B)=>変わった(A,B).Length==0;
    private static string[] 変わった(Dictionary<string,string> A,Dictionary<string,string> B)=>
        [..A.Keys.Union(B.Keys).Where(Name=>A.GetValueOrDefault(Name)!=B.GetValueOrDefault(Name)).Order(StringComparer.Ordinal)];
}
