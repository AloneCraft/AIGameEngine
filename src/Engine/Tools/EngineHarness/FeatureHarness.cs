using System.Text.Json;

namespace AIGameEngine.EngineHarness;

internal sealed record FreezeChange(string Utc,string Mode,string Reason,string[] ChangedFiles);
/// <summary>固定した検査の指紋。<paramref name="History"/> には、固定し直した理由を古い順に残す。</summary>
internal sealed record FreezeRecord(string Mode,SortedDictionary<string,string> Files,FreezeChange[] History);
internal sealed record MutantResult(string Id,string Breaks,bool Caught,string Reason,CheckResult[] Checks);
internal sealed record RunRecord(
    string Feature,string Kind,string Utc,bool Passed,bool Frozen,bool SourcesUnchanged,string SourceFingerprint,
    string Reason,CheckResult[] Checks,MutantResult[] Mutants,string Evidence);
internal sealed record AcceptedRecord(string Utc,string SourceFingerprint,string FreezeFingerprint,string[] Checks,string[] Mutants);

internal sealed class FeatureHarness(Repository Repository){
    private const int AdviceAfter=3;
    private const string AdviceText="同じ検査が続けて不合格です。直し方を変える前に、原因の候補を二つ以上挙げ、どちらかを区別できる小さな実験をしてください。";
    private static readonly JsonSerializerOptions Compact=new(FeatureFiles.Json){WriteIndented=false};

    internal object New(string Name){
        FeatureFiles.ValidateName(Name);
        var PathName=Repository.TicketPath(Name);
        if(File.Exists(PathName)){throw new HarnessException("機能票は既にあります: "+PathName);}
        FeatureFiles.Write(PathName,new FeatureTicket(Name,"",[],[],[],[new("作者に決めてもらうこと")],[],["src"],["tests/変更する試験"],[
            new("build",1,"ビルドが通る",["dotnet","build","tests/対象/対象.csproj","--nologo","-m:8"]),
            new("behavior",2,"期待どおりに動く",["dotnet","test","tests/対象/対象.csproj","--no-build","--nologo","--filter","FullyQualifiedName~対象","--logger","trx;LogFileName={trx}"],MinTests:1,StartsFailing:true)
        ]));
        FeatureFiles.Write(Repository.MutantsPath(Name),Array.Empty<FeatureMutant>());
        return new{Ticket=PathName,Mutants=Repository.MutantsPath(Name)};
    }

    internal object List(){
        var Folder=Path.Combine(Repository.Root,"features");
        if(!Directory.Exists(Folder)){return Array.Empty<object>();}
        return Directory.EnumerateFiles(Folder,"feature.json",SearchOption.AllDirectories).Select(Item=>{
            var Name=Path.GetFileName(Path.GetDirectoryName(Item))!;
            try{
                var Ticket=Repository.Ticket(Name);
                return new{Name,Ticket.Purpose,State=this.State(Name,Ticket)};
            }catch(HarnessException Error){
                return new{Name,Purpose="",State="機能票が不正: "+Error.Message};
            }
        }).ToArray();
    }

    internal async Task<object> Context(string Name,CancellationToken Token){
        var Ticket=Repository.Ticket(Name);
        var Log=await this.Git(["log","-8","--format=%h %ad %s","--date=short","--",..Ticket.Sources],Token);
        var Status=await this.Git(["status","--short","--",..Ticket.Sources,..Ticket.Frozen],Token);
        return new{
            Ticket,State=this.State(Name,Ticket),
            Unanswered=Unanswered(Ticket),
            Sources=Repository.Expand(Ticket.Sources.Where(Repository.Exists)).Select(Item=>new{Path=Item,Lines=File.ReadLines(Repository.Resolve(Item)).Count()}),
            // 新しい機能では、実装や検査のファイルがまだないことがある。
            NotCreated=Ticket.Sources.Concat(Ticket.Frozen).Where(Item=>!Repository.Exists(Item)),
            MissingDocuments=Ticket.Documents.Where(Item=>!File.Exists(Repository.Resolve(Item))),
            RecentCommits=Log,UncommittedChanges=Status,
            LastRun=this.Runs(Name).FirstOrDefault(),
            Mutants=Repository.Mutants(Name,Ticket).Select(Item=>new{Item.Id,Item.Breaks,Item.CaughtBy})
        };
    }

    /// <summary>
    /// 検査の版を固定する。まだ作っていない機能では、検査が不合格になることを先に確かめる。
    /// 既にある機能では、全検査の合格と、壊した実装を見つけられることを確かめる。
    /// </summary>
    internal async Task<(object Result,bool Ok)> Freeze(string Name,bool Existing,string? Reason,CancellationToken Token){
        var Ticket=Repository.Ticket(Name);
        using var Lock=this.Lock(Name);
        var Open=Unanswered(Ticket);
        if(Open.Length>0){throw new HarnessException("作者の答えがない項目があります: "+string.Join(" / ",Open));}
        FreezeRecord? Before=null;
        if(File.Exists(Repository.FreezePath(Name))){
            Before=FeatureFiles.Read<FreezeRecord>(Repository.FreezePath(Name));
            if(string.IsNullOrWhiteSpace(Reason)){throw new HarnessException("検査は固定済みです。変える場合は --reason で理由を残し、作者に変更を見せてください。");}
        }
        var Files=this.FrozenFiles(Name,Ticket);
        var Evidence=this.NewEvidence(Name,"freeze");
        var Results=new List<CheckResult>();
        MutantResult[] Mutants=[];
        var Problems=new List<string>();
        if(Existing){
            Results.AddRange(await CheckRunner.Run(Ticket.Checks,Repository.Root,Evidence,Token));
            if(Results.Any(Item=>Item.State!=CheckState.Passed)){
                Problems.Add("既にある機能として固定するには、全検査の合格が必要です。");
            }else{
                Mutants=await this.RunMutants(Name,Ticket,Evidence,Token);
                Problems.AddRange(MutantProblems(Ticket,Mutants));
            }
        }else{
            var Starting=Ticket.Checks.Where(Check=>Check.StartsFailing).ToArray();
            if(Starting.Length==0){throw new HarnessException("startsFailing の検査がありません。既にある機能なら --existing を付けてください。");}
            Results.AddRange(await CheckRunner.Run(Ticket.Checks.Where(Check=>Check.Stage==FeatureFiles.BuildStage),Repository.Root,Evidence,Token));
            if(Results.Any(Item=>Item.State!=CheckState.Passed)){
                Problems.Add("先にビルドを通してください。ビルドの失敗は、検査が働く証拠になりません。");
            }else{
                foreach(var Check in Starting){
                    var Result=await CheckRunner.RunOne(Check,Repository.Root,Evidence,Token);
                    Results.Add(Result);
                    if(Result.State==CheckState.Passed){
                        Problems.Add(Check.Id+" は実装前なのに合格しました。検査が何も調べていないおそれがあります。");
                    }else if(!Result.Judged){
                        Problems.Add(Check.Id+" は試験や測定まで進んでいません。"+Result.Reason);
                    }
                }
            }
        }
        if(!Same(Files,this.FrozenFiles(Name,Ticket))){Problems.Add("確認中に検査のファイルが変わりました。");}
        var Mode="new";
        if(Existing){Mode="existing";}
        var Changed=Files.Keys.ToArray();
        if(Before!=null){Changed=Difference(Before.Files,Files);}
        if(Problems.Count==0){
            FreezeChange[] Past=[];
            if(Before!=null){Past=Before.History;}
            FeatureFiles.Write(Repository.FreezePath(Name),new FreezeRecord(Mode,Files,[..Past,new(Now(),Mode,Reason??"最初の固定",Changed)]));
        }
        return (new{Frozen=Problems.Count==0,Mode,Problems,ChangedFiles=Changed,Checks=Results,Mutants,Evidence},Problems.Count==0);
    }

    internal async Task<RunRecord> Check(string Name,int Stage,CancellationToken Token){
        var Ticket=Repository.Ticket(Name);
        if(Stage is <FeatureFiles.BuildStage or >FeatureFiles.LastStage){throw new HarnessException("--stage は 1～8 です。");}
        using var Lock=this.Lock(Name);
        var Selected=Ticket.Checks.Where(Check=>Check.Stage<=Stage).ToArray();
        var Evidence=this.NewEvidence(Name,"check");
        var Changed=this.FreezeDifference(Name,Ticket);
        if(Changed is {Length:>0}){return this.Record(Refused(Name,"check",Selected,Changed,Evidence));}
        var Before=Repository.Fingerprint(Ticket.Sources);
        var Results=await CheckRunner.Run(Selected,Repository.Root,Evidence,Token);
        var Unchanged=Before==Repository.Fingerprint(Ticket.Sources);
        var Reason="";
        if(Changed==null){Reason="検査はまだ固定されていません。この結果は合格の証拠になりません。";}
        if(!Unchanged){Reason+="実行中に実装のファイルが変わりました。もう一度行ってください。";}
        var Passed=Unchanged&&Results.All(Item=>Item.State==CheckState.Passed);
        return this.Record(new(Name,"check",Now(),Passed,Changed!=null,Unchanged,Before,Reason,this.WithHistory(Name,Results),[],Evidence));
    }

    internal async Task<(object Result,bool Ok)> Mutate(string Name,CancellationToken Token){
        var Ticket=Repository.Ticket(Name);
        using var Lock=this.Lock(Name);
        var Evidence=this.NewEvidence(Name,"mutate");
        var Mutants=await this.RunMutants(Name,Ticket,Evidence,Token);
        var Problems=MutantProblems(Ticket,Mutants);
        return (new{Problems,Mutants,Evidence},Problems.Length==0);
    }

    /// <summary>過去の結果には頼らず、今の版ですべてを行い直して合否を決める。</summary>
    internal async Task<RunRecord> Accept(string Name,CancellationToken Token){
        var Ticket=Repository.Ticket(Name);
        using var Lock=this.Lock(Name);
        var Evidence=this.NewEvidence(Name,"accept");
        var Open=Unanswered(Ticket);
        if(Open.Length>0){throw new HarnessException("作者の答えがない項目があります: "+string.Join(" / ",Open));}
        var Changed=this.FreezeDifference(Name,Ticket)??throw new HarnessException("検査が固定されていません。freeze "+Name+" を先に行ってください。");
        if(Changed.Length>0){return this.Record(Refused(Name,"accept",Ticket.Checks,Changed,Evidence));}
        var Problems=new List<string>();
        Problems.AddRange(Ticket.Documents.Where(Item=>!File.Exists(Repository.Resolve(Item))).Select(Item=>"文書がありません: "+Item));
        var Before=Repository.Fingerprint(Ticket.Sources);
        var Results=await CheckRunner.Run(Ticket.Checks,Repository.Root,Evidence,Token);
        MutantResult[] Mutants=[];
        if(Results.All(Item=>Item.State==CheckState.Passed)){
            Mutants=await this.RunMutants(Name,Ticket,Evidence,Token);
            Problems.AddRange(MutantProblems(Ticket,Mutants));
        }else{
            Problems.Add("合格していない検査があります。壊した実装の試験は未実行です。");
        }
        var Unchanged=Before==Repository.Fingerprint(Ticket.Sources)&&this.FreezeDifference(Name,Ticket) is {Length:0};
        if(!Unchanged){Problems.Add("実行中に実装か検査のファイルが変わりました。もう一度行ってください。");}
        var Passed=Problems.Count==0;
        if(Passed){
            FeatureFiles.Write(Repository.AcceptedPath(Name),new AcceptedRecord(Now(),Before,EngineHarness.Repository.FileHash(Repository.FreezePath(Name)),
                Results.Select(Item=>Item.Id).ToArray(),Mutants.Select(Item=>Item.Id).ToArray()));
        }
        return this.Record(new(Name,"accept",Now(),Passed,true,Unchanged,Before,string.Join(" ",Problems),this.WithHistory(Name,Results),Mutants,Evidence));
    }

    private async Task<MutantResult[]> RunMutants(string Name,FeatureTicket Ticket,string Evidence,CancellationToken Token){
        var Mutants=Repository.Mutants(Name,Ticket);
        if(Mutants.Length==0){return [];}
        var Copy=new WorkspaceCopy(Repository,Name);
        await Copy.Synchronize(Token);
        var Used=Mutants.SelectMany(Item=>Item.CaughtBy).ToHashSet();
        var Builds=Ticket.Checks.Where(Check=>Check.Stage==FeatureFiles.BuildStage).ToArray();
        // 壊す前から不合格なら、壊したせいで落ちたとは言えない。
        var Baseline=await CheckRunner.Run([..Builds,..Ticket.Checks.Where(Check=>Used.Contains(Check.Id))],Copy.Root,Path.Combine(Evidence,"baseline"),Token);
        var Bad=Baseline.FirstOrDefault(Item=>Item.State!=CheckState.Passed);
        if(Bad!=null){
            throw new HarnessException("複製した場所では、壊す前から "+Bad.Id+" が合格しません。"+Bad.Reason+"\n記録: "+Path.Combine(Evidence,"baseline")+"\n"+string.Join('\n',Bad.LogTail??[]));
        }
        var Results=new List<MutantResult>();
        foreach(var Mutant in Mutants){
            Results.Add(await Copy.Break(Mutant,async()=>{
                var Folder=Path.Combine(Evidence,"mutant-"+Results.Count);
                var Catching=Ticket.Checks.Where(Check=>Mutant.CaughtBy.Contains(Check.Id)).ToArray();
                var Needed=Builds.Where(Check=>Catching.Any(Item=>Item.Needs==null||Item.Needs.Contains(Check.Id)));
                var Build=await CheckRunner.Run(Needed,Copy.Root,Folder,Token);
                if(Build.Any(Item=>Item.State!=CheckState.Passed)){
                    return new MutantResult(Mutant.Id,Mutant.Breaks,false,"壊した版のビルドが通りません。ビルドできる壊し方に変えてください。",Build);
                }
                var Checks=new List<CheckResult>();
                foreach(var Check in Catching){
                    Checks.Add(await CheckRunner.RunOne(Check,Copy.Root,Folder,Token));
                }
                var Missed=Checks.Where(Item=>Item.State!=CheckState.Failed||!Item.Judged).Select(Item=>Item.Id).ToArray();
                var Reason="";
                if(Missed.Length>0){Reason="見つけられなかった検査: "+string.Join("、",Missed);}
                return new MutantResult(Mutant.Id,Mutant.Breaks,Missed.Length==0,Reason,[..Build,..Checks]);
            }));
        }
        return Results.ToArray();
    }

    private static string[] MutantProblems(FeatureTicket Ticket,MutantResult[] Results){
        var Problems=Results.Where(Item=>!Item.Caught).Select(Item=>"壊した実装 "+Item.Id+" を見つけられません。"+Item.Reason).ToList();
        var Proven=Results.Where(Item=>Item.Caught).SelectMany(Item=>Item.Checks).Where(Item=>Item.State==CheckState.Failed).Select(Item=>Item.Id).ToHashSet();
        var Unproven=Ticket.Checks.Where(Check=>Check.Stage!=FeatureFiles.BuildStage&&!Proven.Contains(Check.Id)).Select(Check=>Check.Id).ToArray();
        if(Unproven.Length>0){Problems.Add("壊した実装を一つも見つけていない検査があります: "+string.Join("、",Unproven)+"。mutants.json に壊し方を加えてください。");}
        return Problems.ToArray();
    }

    private static RunRecord Refused(string Name,string Kind,FeatureCheck[] Checks,string[] Changed,string Evidence)=>new(
        Name,Kind,Now(),false,false,true,"","固定した検査が変わっています: "+string.Join("、",Changed)+"。元に戻すか、freeze --reason で理由を残してください。",
        Checks.Select(Item=>new CheckResult(Item.Id,Item.Stage,CheckState.NotRun,"固定した検査が変わっています。")).ToArray(),[],Evidence);

    /// <summary>未固定なら null、固定したままなら空、変わっていれば変わったファイル。</summary>
    private string[]? FreezeDifference(string Name,FeatureTicket Ticket){
        if(!File.Exists(Repository.FreezePath(Name))){return null;}
        return Difference(FeatureFiles.Read<FreezeRecord>(Repository.FreezePath(Name)).Files,this.FrozenFiles(Name,Ticket));
    }

    private SortedDictionary<string,string> FrozenFiles(string Name,FeatureTicket Ticket)=>
        Repository.Fingerprints([..Ticket.Frozen,"features/"+Name+"/feature.json"]);

    private static string[] Difference(SortedDictionary<string,string> Before,SortedDictionary<string,string> After)=>
        Before.Keys.Union(After.Keys).Where(Item=>Before.GetValueOrDefault(Item)!=After.GetValueOrDefault(Item)).Order(StringComparer.Ordinal).ToArray();
    private static bool Same(SortedDictionary<string,string> Before,SortedDictionary<string,string> After)=>Difference(Before,After).Length==0;
    private static string[] Unanswered(FeatureTicket Ticket)=>
        Ticket.NeedsAuthor.Where(Item=>string.IsNullOrWhiteSpace(Item.Answer)).Select(Item=>Item.Question).ToArray();

    private string State(string Name,FeatureTicket Ticket){
        string[]? Changed;
        try{
            Changed=this.FreezeDifference(Name,Ticket);
        }catch(HarnessException Error){
            return "検査のファイルを確認できません: "+Error.Message;
        }
        if(Changed==null){return "下書き";}
        if(Changed.Length>0){return "固定した検査が変わっている";}
        if(!File.Exists(Repository.AcceptedPath(Name))){return "検査を固定済み";}
        var Accepted=FeatureFiles.Read<AcceptedRecord>(Repository.AcceptedPath(Name));
        if(Accepted.SourceFingerprint==Repository.Fingerprint(Ticket.Sources)&&Accepted.FreezeFingerprint==EngineHarness.Repository.FileHash(Repository.FreezePath(Name))){return "合格";}
        return "合格後に変更あり";
    }

    private CheckResult[] WithHistory(string Name,CheckResult[] Results){
        var Past=this.Runs(Name).ToArray();
        return Results.Select(Result=>{
            if(Result.State!=CheckState.Failed){return Result;}
            var Count=1+Past.Select(Run=>Run.Checks.FirstOrDefault(Item=>Item.Id==Result.Id)?.State)
                .Where(State=>State is CheckState.Passed or CheckState.Failed).TakeWhile(State=>State==CheckState.Failed).Count();
            string? Advice=null;
            if(Count>=AdviceAfter){Advice=AdviceText;}
            return Result with{FailuresInRow=Count,Advice=Advice};
        }).ToArray();
    }

    /// <summary>check と accept の記録を新しい順に返す。</summary>
    private IEnumerable<RunRecord> Runs(string Name){
        var Folder=Repository.EvidenceDirectory(Name);
        if(!Directory.Exists(Folder)){return [];}
        return Directory.EnumerateDirectories(Folder).OrderDescending(StringComparer.Ordinal).Select(Item=>Path.Combine(Item,"result.json"))
            .Where(File.Exists).Take(20).Select(FeatureFiles.Read<RunRecord>);
    }

    private RunRecord Record(RunRecord Run){
        FeatureFiles.Write(Path.Combine(Run.Evidence,"result.json"),Run);
        return Run;
    }

    private string NewEvidence(string Name,string Kind){
        var Folder=Path.Combine(Repository.EvidenceDirectory(Name),DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+"-"+Kind);
        Directory.CreateDirectory(Folder);
        return Folder;
    }

    /// <summary>同じ機能の検査を二つ同時に行うと、ビルドの出力と複製が混ざる。</summary>
    private FileStream Lock(string Name){
        Directory.CreateDirectory(Repository.EvidenceDirectory(Name));
        try{
            return new(Path.Combine(Repository.EvidenceDirectory(Name),".lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }catch(IOException){
            throw new HarnessException(Name+" は別の実行が使っています。終わってからもう一度行ってください。");
        }
    }

    private async Task<string[]> Git(string[] Arguments,CancellationToken Token){
        var Result=await ProcessRunner.Run(["git","-c","core.quotepath=false",..Arguments],Repository.Root,TimeSpan.FromSeconds(30),Token);
        return Result.Output.Split('\n',StringSplitOptions.RemoveEmptyEntries);
    }

    private static string Now()=>DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
    internal static string ToJson(object Value)=>JsonSerializer.Serialize(Value,Compact);
}
