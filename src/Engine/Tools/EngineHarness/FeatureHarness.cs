using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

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
    private static string AdviceText=>T("同じ検査が続けて不合格です。直し方を変える前に、原因の候補を二つ以上挙げ、どちらかを区別できる小さな実験をしてください。","The same check keeps failing. Before changing the fix, list two or more possible causes and run a small experiment that tells them apart.","La misma comprobación sigue fallando. Antes de cambiar de arreglo, plantee dos o más causas posibles y haga un experimento pequeño que permita distinguirlas.","同一项检查连续不合格。在改变修法之前，请列出两个以上的可能原因，并做一个能区分它们的小实验。","같은 검사가 계속 불합격입니다. 고치는 방법을 바꾸기 전에 원인 후보를 둘 이상 들고 이를 가릴 수 있는 작은 실험을 하세요.");
    private static readonly JsonSerializerOptions Compact=new(FeatureFiles.Json){WriteIndented=false};

    internal object New(string Name){
        FeatureFiles.ValidateName(Name);
        var PathName=Repository.TicketPath(Name);
        if(File.Exists(PathName)){throw new HarnessException(T("機能票は既にあります: ","The feature ticket already exists: ","La ficha de la función ya existe: ","功能票已存在：","기능 티켓이 이미 있습니다: ")+PathName);}
        FeatureFiles.Write(PathName,new FeatureTicket(Name,"",[],[],[],[new(T("作者に決めてもらうこと","Something for the author to decide","Algo que debe decidir el autor","需要作者决定的事项","작성자가 정해야 할 사항"))],[],["src"],[T("tests/変更する試験","tests/tests-to-change","tests/pruebas-a-cambiar","tests/要更改的测试","tests/변경할시험")],[
            new("build",1,T("ビルドが通る","It builds","Compila","构建通过","빌드가 통과함"),["dotnet","build",T("tests/対象/対象.csproj","tests/target/target.csproj","tests/objetivo/objetivo.csproj","tests/目标/目标.csproj","tests/대상/대상.csproj"),"--nologo","-m:8"]),
            new("behavior",2,T("期待どおりに動く","It works as expected","Funciona como se espera","按预期运行","기대대로 동작함"),["dotnet","test",T("tests/対象/対象.csproj","tests/target/target.csproj","tests/objetivo/objetivo.csproj","tests/目标/目标.csproj","tests/대상/대상.csproj"),"--no-build","--nologo","--filter",T("FullyQualifiedName~対象","FullyQualifiedName~target","FullyQualifiedName~objetivo","FullyQualifiedName~目标","FullyQualifiedName~대상"),"--logger","trx;LogFileName={trx}"],MinTests:1,StartsFailing:true)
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
                return new{Name,Purpose="",State=T("機能票が不正: ","Invalid feature ticket: ","Ficha de función no válida: ","功能票无效：","잘못된 기능 티켓: ")+Error.Message};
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
        if(Open.Length>0){throw new HarnessException(T("作者の答えがない項目があります: ","There are items the author has not answered: ","Hay puntos sin respuesta del autor: ","有作者尚未回答的项目：","작성자의 답이 없는 항목이 있습니다: ")+string.Join(" / ",Open));}
        FreezeRecord? Before=null;
        if(File.Exists(Repository.FreezePath(Name))){
            Before=FeatureFiles.Read<FreezeRecord>(Repository.FreezePath(Name));
            if(string.IsNullOrWhiteSpace(Reason)){throw new HarnessException(T("検査は固定済みです。変える場合は --reason で理由を残し、作者に変更を見せてください。","The checks are already frozen. To change them, record the reason with --reason and show the change to the author.","Las comprobaciones ya están fijadas. Para cambiarlas, indique el motivo con --reason y muestre el cambio al autor.","检查已固定。如需更改，请用 --reason 记录理由，并把改动给作者看。","검사는 이미 고정되었습니다. 바꾸려면 --reason으로 이유를 남기고 작성자에게 변경을 보여 주세요."));}
        }
        var Files=this.FrozenFiles(Name,Ticket);
        var Evidence=this.NewEvidence(Name,"freeze");
        var Results=new List<CheckResult>();
        MutantResult[] Mutants=[];
        var Problems=new List<string>();
        if(Existing){
            Results.AddRange(await CheckRunner.Run(Ticket.Checks,Repository.Root,Evidence,Token));
            if(Results.Any(Item=>Item.State!=CheckState.Passed)){
                Problems.Add(T("既にある機能として固定するには、全検査の合格が必要です。","To freeze something as an existing feature, all checks must pass.","Para fijarlo como función existente deben pasar todas las comprobaciones.","要作为既有功能固定，需要全部检查通过。","이미 있는 기능으로 고정하려면 모든 검사가 통과해야 합니다."));
            }else{
                Mutants=await this.RunMutants(Name,Ticket,Evidence,Token);
                Problems.AddRange(MutantProblems(Ticket,Mutants));
            }
        }else{
            var Starting=Ticket.Checks.Where(Check=>Check.StartsFailing).ToArray();
            if(Starting.Length==0){throw new HarnessException(T("startsFailing の検査がありません。既にある機能なら --existing を付けてください。","There is no startsFailing check. Add --existing for an existing feature.","No hay ninguna comprobación con startsFailing. Si la función ya existe, añada --existing.","没有 startsFailing 的检查。若是既有功能请加 --existing。","startsFailing 검사가 없습니다. 이미 있는 기능이면 --existing을 붙이세요."));}
            Results.AddRange(await CheckRunner.Run(Ticket.Checks.Where(Check=>Check.Stage==FeatureFiles.BuildStage),Repository.Root,Evidence,Token));
            if(Results.Any(Item=>Item.State!=CheckState.Passed)){
                Problems.Add(T("先にビルドを通してください。ビルドの失敗は、検査が働く証拠になりません。","Make the build pass first. A build failure is not evidence that the checks work.","Primero haga que compile. Un fallo de compilación no demuestra que las comprobaciones funcionen.","请先让构建通过。构建失败不能证明检查有效。","먼저 빌드를 통과시키세요. 빌드 실패는 검사가 작동한다는 증거가 아닙니다."));
            }else{
                foreach(var Check in Starting){
                    var Result=await CheckRunner.RunOne(Check,Repository.Root,Evidence,Token);
                    Results.Add(Result);
                    if(Result.State==CheckState.Passed){
                        Problems.Add(Check.Id+T(" は実装前なのに合格しました。検査が何も調べていないおそれがあります。"," passed before implementation. The check may not be examining anything."," pasó antes de implementar. Quizá la comprobación no examine nada."," 在实现之前就通过了。该检查可能什么都没有检查。","은(는) 구현 전인데 통과했습니다. 검사가 아무것도 확인하지 않을 수 있습니다."));
                    }else if(!Result.Judged){
                        Problems.Add(Check.Id+T(" は試験や測定まで進んでいません。"," did not reach the tests or measurements. "," no llegó a las pruebas ni a las mediciones. "," 未进行到测试或测量。","은(는) 시험이나 측정까지 가지 못했습니다. ")+Result.Reason);
                    }
                }
            }
        }
        if(!Same(Files,this.FrozenFiles(Name,Ticket))){Problems.Add(T("確認中に検査のファイルが変わりました。","The check files changed during verification.","Los archivos de las comprobaciones cambiaron durante la verificación.","确认过程中检查文件发生了变化。","확인 중에 검사 파일이 바뀌었습니다."));}
        var Mode="new";
        if(Existing){Mode="existing";}
        var Changed=Files.Keys.ToArray();
        if(Before!=null){Changed=Difference(Before.Files,Files);}
        if(Problems.Count==0){
            FreezeChange[] Past=[];
            if(Before!=null){Past=Before.History;}
            FeatureFiles.Write(Repository.FreezePath(Name),new FreezeRecord(Mode,Files,[..Past,new(Now(),Mode,Reason??T("最初の固定","Initial freeze","Primera fijación","首次固定","최초 고정"),Changed)]));
        }
        return (new{Frozen=Problems.Count==0,Mode,Problems,ChangedFiles=Changed,Checks=Results,Mutants,Evidence},Problems.Count==0);
    }

    internal async Task<RunRecord> Check(string Name,int Stage,CancellationToken Token){
        var Ticket=Repository.Ticket(Name);
        if(Stage is <FeatureFiles.BuildStage or >FeatureFiles.LastStage){throw new HarnessException(T("--stage は 1～8 です。","--stage must be 1 to 8.","--stage debe estar entre 1 y 8.","--stage 须为 1～8。","--stage는 1~8입니다."));}
        using var Lock=this.Lock(Name);
        var Selected=Ticket.Checks.Where(Check=>Check.Stage<=Stage).ToArray();
        var Evidence=this.NewEvidence(Name,"check");
        var Changed=this.FreezeDifference(Name,Ticket);
        if(Changed is {Length:>0}){return this.Record(Refused(Name,"check",Selected,Changed,Evidence));}
        var Before=Repository.Fingerprint(Ticket.Sources);
        var Results=await CheckRunner.Run(Selected,Repository.Root,Evidence,Token);
        var Unchanged=Before==Repository.Fingerprint(Ticket.Sources);
        var Reason="";
        if(Changed==null){Reason=T("検査はまだ固定されていません。この結果は合格の証拠になりません。","The checks are not frozen yet. This result is not evidence of passing.","Las comprobaciones aún no están fijadas. Este resultado no demuestra que se apruebe.","检查尚未固定。该结果不能作为合格证据。","검사가 아직 고정되지 않았습니다. 이 결과는 합격의 증거가 되지 않습니다.");}
        if(!Unchanged){Reason+=T("実行中に実装のファイルが変わりました。もう一度行ってください。","The implementation files changed during the run. Run it again.","Los archivos de la implementación cambiaron durante la ejecución. Repítala.","运行期间实现文件发生了变化。请重新运行。","실행 중에 구현 파일이 바뀌었습니다. 다시 실행하세요.");}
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
        if(Open.Length>0){throw new HarnessException(T("作者の答えがない項目があります: ","There are items the author has not answered: ","Hay puntos sin respuesta del autor: ","有作者尚未回答的项目：","작성자의 답이 없는 항목이 있습니다: ")+string.Join(" / ",Open));}
        var Changed=this.FreezeDifference(Name,Ticket)??throw new HarnessException(T("検査が固定されていません。freeze ","The checks are not frozen. Run freeze ","Las comprobaciones no están fijadas. Ejecute primero freeze ","检查尚未固定。请先执行 freeze ","검사가 고정되지 않았습니다. 먼저 freeze ")+Name+T(" を先に行ってください。"," first.",".","。","을(를) 실행하세요."));
        if(Changed.Length>0){return this.Record(Refused(Name,"accept",Ticket.Checks,Changed,Evidence));}
        var Problems=new List<string>();
        Problems.AddRange(Ticket.Documents.Where(Item=>!File.Exists(Repository.Resolve(Item))).Select(Item=>T("文書がありません: ","Missing document: ","Falta el documento: ","缺少文档：","문서가 없습니다: ")+Item));
        var Before=Repository.Fingerprint(Ticket.Sources);
        var Results=await CheckRunner.Run(Ticket.Checks,Repository.Root,Evidence,Token);
        MutantResult[] Mutants=[];
        if(Results.All(Item=>Item.State==CheckState.Passed)){
            Mutants=await this.RunMutants(Name,Ticket,Evidence,Token);
            Problems.AddRange(MutantProblems(Ticket,Mutants));
        }else{
            Problems.Add(T("合格していない検査があります。壊した実装の試験は未実行です。","Some checks have not passed. The broken-implementation tests were not run.","Hay comprobaciones no aprobadas. No se ejecutaron las pruebas con implementaciones rotas.","有检查未通过。未执行破坏实现的测试。","통과하지 않은 검사가 있습니다. 깨뜨린 구현 시험은 실행하지 않았습니다."));
        }
        var Unchanged=Before==Repository.Fingerprint(Ticket.Sources)&&this.FreezeDifference(Name,Ticket) is {Length:0};
        if(!Unchanged){Problems.Add(T("実行中に実装か検査のファイルが変わりました。もう一度行ってください。","The implementation or check files changed during the run. Run it again.","Los archivos de implementación o de comprobación cambiaron durante la ejecución. Repítala.","运行期间实现或检查文件发生了变化。请重新运行。","실행 중에 구현 또는 검사 파일이 바뀌었습니다. 다시 실행하세요."));}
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
            throw new HarnessException(T("複製した場所では、壊す前から ","In the copy, ","En la copia, ","在复制出的位置，破坏前 ","복제한 곳에서는 깨뜨리기 전부터 ")+Bad.Id+T(" が合格しません。"," fails even before anything is broken. "," no pasa ni antes de romper nada. "," 就无法通过。","이(가) 통과하지 않습니다. ")+Bad.Reason+T("\n記録: ","\nLog: ","\nRegistro: ","\n记录：","\n기록: ")+Path.Combine(Evidence,"baseline")+"\n"+string.Join('\n',Bad.LogTail??[]));
        }
        var Results=new List<MutantResult>();
        foreach(var Mutant in Mutants){
            Results.Add(await Copy.Break(Mutant,async()=>{
                var Folder=Path.Combine(Evidence,"mutant-"+Results.Count);
                var Catching=Ticket.Checks.Where(Check=>Mutant.CaughtBy.Contains(Check.Id)).ToArray();
                var Needed=Builds.Where(Check=>Catching.Any(Item=>Item.Needs==null||Item.Needs.Contains(Check.Id)));
                var Build=await CheckRunner.Run(Needed,Copy.Root,Folder,Token);
                if(Build.Any(Item=>Item.State!=CheckState.Passed)){
                    return new MutantResult(Mutant.Id,Mutant.Breaks,false,T("壊した版のビルドが通りません。ビルドできる壊し方に変えてください。","The broken version does not build. Change the breakage to one that builds.","La versión rota no compila. Cámbiela por una rotura que compile.","破坏版本无法构建。请改成能构建的破坏方式。","깨뜨린 버전이 빌드되지 않습니다. 빌드되는 방식으로 바꾸세요."),Build);
                }
                var Checks=new List<CheckResult>();
                foreach(var Check in Catching){
                    Checks.Add(await CheckRunner.RunOne(Check,Copy.Root,Folder,Token));
                }
                var Missed=Checks.Where(Item=>Item.State!=CheckState.Failed||!Item.Judged).Select(Item=>Item.Id).ToArray();
                var Reason="";
                if(Missed.Length>0){Reason=T("見つけられなかった検査: ","Checks that did not detect it: ","Comprobaciones que no lo detectaron: ","未能发现的检查：","찾지 못한 검사: ")+string.Join(T("、",", ",", ","、",", "),Missed);}
                return new MutantResult(Mutant.Id,Mutant.Breaks,Missed.Length==0,Reason,[..Build,..Checks]);
            }));
        }
        return Results.ToArray();
    }

    private static string[] MutantProblems(FeatureTicket Ticket,MutantResult[] Results){
        var Problems=Results.Where(Item=>!Item.Caught).Select(Item=>T("壊した実装 ","Broken implementation ","La implementación rota ","无法发现破坏的实现 ","깨뜨린 구현 ")+Item.Id+T(" を見つけられません。"," was not detected. "," no se detecta. ","。","을(를) 찾지 못합니다. ")+Item.Reason).ToList();
        var Proven=Results.Where(Item=>Item.Caught).SelectMany(Item=>Item.Checks).Where(Item=>Item.State==CheckState.Failed).Select(Item=>Item.Id).ToHashSet();
        var Unproven=Ticket.Checks.Where(Check=>Check.Stage!=FeatureFiles.BuildStage&&!Proven.Contains(Check.Id)).Select(Check=>Check.Id).ToArray();
        if(Unproven.Length>0){Problems.Add(T("壊した実装を一つも見つけていない検査があります: ","Some checks have never detected any broken implementation: ","Hay comprobaciones que no han detectado ninguna implementación rota: ","有从未发现过任何破坏实现的检查：","깨뜨린 구현을 하나도 찾지 못한 검사가 있습니다: ")+string.Join(T("、",", ",", ","、",", "),Unproven)+T("。mutants.json に壊し方を加えてください。",". Add ways of breaking to mutants.json.",". Añada roturas a mutants.json.","。请在 mutants.json 中添加破坏方式。",". mutants.json에 깨뜨리는 방법을 추가하세요."));}
        return Problems.ToArray();
    }

    private static RunRecord Refused(string Name,string Kind,FeatureCheck[] Checks,string[] Changed,string Evidence)=>new(
        Name,Kind,Now(),false,false,true,"",T("固定した検査が変わっています: ","Frozen checks have changed: ","Han cambiado comprobaciones fijadas: ","固定的检查发生了变化：","고정한 검사가 바뀌었습니다: ")+string.Join(T("、",", ",", ","、",", "),Changed)+T("。元に戻すか、freeze --reason で理由を残してください。",". Revert them, or record the reason with freeze --reason.",". Reviértalas o deje el motivo con freeze --reason.","。请还原，或用 freeze --reason 记录理由。",". 되돌리거나 freeze --reason으로 이유를 남기세요."),
        Checks.Select(Item=>new CheckResult(Item.Id,Item.Stage,CheckState.NotRun,T("固定した検査が変わっています。","Frozen checks have changed.","Han cambiado comprobaciones fijadas.","固定的检查发生了变化。","고정한 검사가 바뀌었습니다."))).ToArray(),[],Evidence);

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
            return T("検査のファイルを確認できません: ","Cannot check the check files: ","No se pueden revisar los archivos de comprobación: ","无法确认检查文件：","검사 파일을 확인할 수 없습니다: ")+Error.Message;
        }
        if(Changed==null){return T("下書き","Draft","Borrador","草稿","초안");}
        if(Changed.Length>0){return T("固定した検査が変わっている","Frozen checks have changed","Comprobaciones fijadas modificadas","固定的检查已变化","고정한 검사가 바뀜");}
        if(!File.Exists(Repository.AcceptedPath(Name))){return T("検査を固定済み","Checks frozen","Comprobaciones fijadas","检查已固定","검사 고정됨");}
        var Accepted=FeatureFiles.Read<AcceptedRecord>(Repository.AcceptedPath(Name));
        if(Accepted.SourceFingerprint==Repository.Fingerprint(Ticket.Sources)&&Accepted.FreezeFingerprint==EngineHarness.Repository.FileHash(Repository.FreezePath(Name))){return T("合格","Passed","Aprobado","合格","합격");}
        return T("合格後に変更あり","Changed after passing","Modificado tras aprobar","合格后有改动","합격 후 변경 있음");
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
            throw new HarnessException(Name+T(" は別の実行が使っています。終わってからもう一度行ってください。"," is in use by another run. Try again after it finishes."," está en uso por otra ejecución. Repita cuando termine."," 正被另一个运行使用。请在其结束后再试。","은(는) 다른 실행이 사용 중입니다. 끝난 뒤 다시 하세요."));
        }
    }

    private async Task<string[]> Git(string[] Arguments,CancellationToken Token){
        var Result=await ProcessRunner.Run(["git","-c","core.quotepath=false",..Arguments],Repository.Root,TimeSpan.FromSeconds(30),Token);
        return Result.Output.Split('\n',StringSplitOptions.RemoveEmptyEntries);
    }

    private static string Now()=>DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
    internal static string ToJson(object Value)=>JsonSerializer.Serialize(Value,Compact);
}
