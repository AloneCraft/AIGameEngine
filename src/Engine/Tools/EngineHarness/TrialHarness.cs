using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.EngineHarness;

/// <summary>ハーネスの手順を外してもよいかを、同じ依頼を手順ありとなしで行って比べる。AI は起動しない。</summary>
internal sealed partial class TrialHarness(Repository Repository){
    private const string Folder="trials";
    private static string Worse=>T("低下","declined","empeora","下降","저하");
    private static string Even=>T("低下なし","no decline","sin empeorar","无下降","저하 없음");
    private static string Unclear=>T("判定できない","undetermined","no determinable","无法判定","판정 불가");
    private static string Short=>T("足りない","not enough","insuficiente","不足","부족");
    private static readonly TimeSpan GitLimit=TimeSpan.FromMinutes(2);

    [GeneratedRegex("^[0-9a-f]{8}$")]
    private static partial Regex IdPattern();

    internal object List(){
        var Settings=this.Settings();
        var Requests=this.Requests().Select(this.Read).ToArray();
        return new{
            Settings.Runs,
            Requests=Requests.Select(Item=>new{Item.Id,Item.Purpose,Checks=Item.Checks.Select(Check=>Check.Id).Append(FeatureFiles.Scope),Records=this.Records(Item.Id).Length}),
            Procedures=Settings.Procedures.Select(Item=>new{Item.Id,Item.Covers,Item.Requests})
        };
    }

    /// <summary>依頼を始めの状態にした複製を作る。ありとなしは、少ないほうを選び、画面には出さない。</summary>
    internal async Task<object> Start(string Request,string ProcedureId,string? Ai,string? Work,CancellationToken Token){
        var Settings=this.Settings();
        var Procedure=Find(Settings,ProcedureId);
        var Trial=this.Read(Request);
        if(!Procedure.Requests.Contains(Request)){throw new HarnessException(ProcedureId+T(" の requests に "," requests does not include ",": requests no incluye "," 的 requests 中没有 ","의 requests에 ")+Request+T(" がありません。"," .",".","。","이(가) 없습니다."));}
        if(string.IsNullOrWhiteSpace(Ai)){throw new HarnessException(T("--ai で、使う AI とその版の名前を指定してください。","Use --ai to name the AI used and its version.","Indique con --ai la IA usada y su versión.","请用 --ai 指定所用 AI 及其版本名称。","--ai로 사용하는 AI와 그 버전 이름을 지정하세요."));}
        Work=Path.GetFullPath(Work??Path.Combine(Path.GetTempPath(),"aige-trials"));
        //中に作ると、AI が上のフォルダーの指示と、採点を読んでしまう
        if((Work+Path.DirectorySeparatorChar).StartsWith(Repository.Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)){throw new HarnessException(T("--work はリポジトリの外を指定してください。","--work must be outside the repository.","--work debe estar fuera del repositorio.","--work 请指定在仓库之外。","--work는 저장소 밖을 지정하세요."));}
        var Id=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
        var Place=Path.Combine(Work,Id);
        try{
            var Copy=new WorkspaceCopy(Repository,Place,Hidden(Settings));
            await Copy.Synchronize(Token);
            File.Delete(Path.Combine(Place,"copied.json"));
            var Layer=new Layer(Copy.Root,Repository.Resolve(Folder+"/"+Request));
            Layer.Apply(Trial.Start);
            var Definition=this.Definition(Request);
            var Version=Repository.TextHash(string.Join('\n',Repository.Combine(new Repository(Copy.Root).Everything()),Definition,JsonSerializer.Serialize(Procedure,FeatureFiles.Json)));
            var With=this.Choose(Request,ProcedureId,Ai,Version);
            if(!With){Layer.Apply(new([],Procedure.Remove));}
            foreach(var Command in new string[][]{["init","-q"],["add","-A"],["commit","-q","--no-verify","-m","開始"]}){
                var Result=await ProcessRunner.Run(["git","-c","core.autocrlf=false","-c","commit.gpgsign=false","-c","user.name=trial","-c","user.email=trial@example.invalid",..Command],Copy.Root,GitLimit,Token);
                if(Result.ExitCode!=0){throw new HarnessException(T("複製を Git に登録できません。","Could not register the copy with Git. ","No se pudo registrar la copia en Git. ","无法将复制内容登记到 Git。","복제본을 Git에 등록할 수 없습니다. ")+Result.Output);}
            }
            var Run=new TrialRun(Id,Request,ProcedureId,With,Ai,Version,Definition,Now(),Copy.Root,new Repository(Copy.Root).Everything());
            FeatureFiles.Write(this.RunPath(Id),Run);
            var Text=Path.Combine(this.Evidence(Id),"request.md");
            await File.WriteAllTextAsync(Text,string.Join('\n',Trial.Request)+"\n",Token);
            return new{Id,Work=Copy.Root,Request=Text,Next=T("work を作業フォルダーにした新しい会話で request の文だけを頼み、終わったら trial finish ","In a new conversation whose working folder is work, ask only for the text of request, and run trial finish ","En una conversación nueva con work como carpeta de trabajo, pida solo el texto de request y, al terminar, ejecute trial finish ","在以 work 为工作文件夹的新对话中只提出 request 的内容，结束后执行 trial finish ","work를 작업 폴더로 한 새 대화에서 request 글만 부탁하고, 끝나면 trial finish ")+Id+T(" を行う。"," when done.",".","。","을(를) 실행하세요.")};
        }catch{
            Delete(Place);
            throw;
        }
    }

    /// <summary>複製を採点して記録し、変えたファイルを残して複製を片付ける。</summary>
    internal async Task<object> Finish(string Id,CancellationToken Token){
        var Run=this.Run(Id);
        if(File.Exists(this.RecordPath(Run.Request,Id))){throw new HarnessException(Id+T(" は採点済みです。"," has already been scored."," ya está puntuado."," 已评分。","은(는) 이미 채점했습니다."));}
        if(!Directory.Exists(Run.Work)){throw new HarnessException(T("複製がありません: ","The copy does not exist: ","No existe la copia: ","没有复制内容：","복제본이 없습니다: ")+Run.Work);}
        var Trial=this.Read(Run.Request);
        if(this.Definition(Run.Request)!=Run.Definition){throw new HarnessException(T("渡した後に、依頼か採点の中身が変わりました。元に戻すか、始めからやり直してください。","The request or scoring changed after it was handed over. Revert it or start again from the beginning.","La petición o la puntuación cambiaron tras entregarlas. Reviértalas o empiece de nuevo.","交付之后请求或评分内容发生了变化。请还原，或从头开始。","넘긴 뒤에 의뢰나 채점 내용이 바뀌었습니다. 되돌리거나 처음부터 다시 하세요."));}
        var Evidence=this.Evidence(Id);
        var (Checks,Changed,Outside)=await this.Grade(Trial,Run.Work,Run.Files,Evidence,Token);
        foreach(var Item in Changed.Where(Item=>File.Exists(Path.Combine(Run.Work,Item)))){
            var Target=Path.Combine(Evidence,"changed",Item);
            Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
            File.Copy(Path.Combine(Run.Work,Item),Target,true);
        }
        var Scores=Checks.Select(Check=>new TrialScore(Check.Id,Check.State==CheckState.Passed,Check.Reason,Check.Failures??[])).ToArray();
        var Passed=Scores.All(Score=>Score.Passed);
        FeatureFiles.Write(this.RecordPath(Run.Request,Id),new TrialRecord(Id,Run.Request,Run.Procedure,Run.With,Run.Ai,Run.Version,Run.StartedUtc,Now(),Passed,Scores,Changed,Outside));
        string? Left=null;
        try{
            Delete(Path.GetDirectoryName(Run.Work)!);
        }catch(Exception Error) when(Error is IOException or UnauthorizedAccessException){
            //AI が起動したものが、まだファイルを使っていることがある
            Left=Run.Work;
        }
        return new{Id,Passed,Checks=Scores,Changed,Outside,Evidence,Left,Next=T("作者が直した回数を trial note ","Write how many times the author corrected it with trial note ","Anote cuántas veces corrigió el autor con trial note ","用 trial note ","작성자가 고친 횟수를 trial note ")+Id+T(" --fixes N で書く。直さなければ 0。"," --fixes N. Use 0 if not corrected."," --fixes N. Si no corrigió, 0."," --fixes N 记录作者修改的次数。未修改则填 0。"," --fixes N으로 적으세요. 고치지 않았으면 0.")};
    }

    internal object Note(string Id,Dictionary<string,string> Options){
        var Run=this.Run(Id);
        var PathName=this.RecordPath(Run.Request,Id);
        if(!File.Exists(PathName)){throw new HarnessException(T("先に trial finish ","Score it first with trial finish ","Puntúelo primero con trial finish ","请先用 trial finish ","먼저 trial finish ")+Id+T(" で採点してください。",".","."," 评分。","(으)로 채점하세요."));}
        var Values=Options.Where(Item=>Item.Key!="--engine").ToDictionary();
        if(Values.Count==0){throw new HarnessException(T("--fixes、--defects、--minutes、--cost、--text のどれかを指定してください。","Specify one of --fixes, --defects, --minutes, --cost or --text.","Indique --fixes, --defects, --minutes, --cost o --text.","请指定 --fixes、--defects、--minutes、--cost、--text 之一。","--fixes, --defects, --minutes, --cost, --text 중 하나를 지정하세요."));}
        int? Count(string Name,int? Old){
            if(!Values.TryGetValue(Name,out var Text)){return Old;}
            if(!int.TryParse(Text,NumberStyles.None,CultureInfo.InvariantCulture,out var Value)){throw new HarnessException(Name+T(" は 0 以上の整数です。"," must be an integer of 0 or more."," debe ser un entero de 0 o más."," 须为 0 以上的整数。","은(는) 0 이상의 정수입니다."));}
            return Value;
        }
        double? Number(string Name,double? Old){
            if(!Values.TryGetValue(Name,out var Text)){return Old;}
            if(!double.TryParse(Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var Value)||!double.IsFinite(Value)){throw new HarnessException(Name+T(" は 0 以上の数です。"," must be a number of 0 or more."," debe ser un número de 0 o más."," 须为 0 以上的数。","은(는) 0 이상의 수입니다."));}
            return Value;
        }
        var Record=FeatureFiles.Read<TrialRecord>(PathName);
        Record=Record with{Fixes=Count("--fixes",Record.Fixes),Defects=Count("--defects",Record.Defects),Minutes=Number("--minutes",Record.Minutes),Cost=Number("--cost",Record.Cost),Note=Values.GetValueOrDefault("--text",Record.Note!)};
        FeatureFiles.Write(PathName,Record);
        return new{Id,Record.Fixes,Record.Defects,Record.Minutes,Record.Cost,Record.Note};
    }

    internal object Report(string ProcedureId){
        var Settings=this.Settings();
        var Procedure=Find(Settings,ProcedureId);
        var Records=Procedure.Requests.SelectMany(this.Records).Where(Item=>Item.Procedure==ProcedureId).OrderBy(Item=>Item.StartedUtc,StringComparer.Ordinal).ThenBy(Item=>Item.FinishedUtc,StringComparer.Ordinal).ToArray();
        var Results=Records.GroupBy(Item=>Item.Ai).Select(Group=>{
            var Requests=Procedure.Requests.Select(Request=>Compare(Request,Group.Where(Item=>Item.Request==Request).ToArray(),Settings.Runs)).ToArray();
            var Verdict=Short;
            if(Requests.Any(Item=>Item.Verdict==Worse)){
                Verdict=T("残す","keep","conservar","保留","남김");
            }else if(Requests.All(Item=>Item.Verdict==Even)){
                Verdict=T("外す候補","removal candidate","candidato a quitar","可考虑删除","제거 후보");
            }
            return new{Ai=Group.Key,Verdict,Requests};
        }).ToArray();
        return new{Procedure.Id,Procedure.Covers,Settings.Runs,Results,Limit=T("外す候補は、この回数では低下が見えなかったという意味で、低下しない証明ではない。外すかどうかは作者が決める。","A removal candidate means no decline was seen in this number of runs, not a proof that there is none. The author decides whether to remove it.","Candidato a quitar significa que con estas repeticiones no se vio empeoramiento, no que quede probado. El autor decide si se quita.","“可考虑删除”只表示在该次数内未观察到下降，并非证明不会下降。是否删除由作者决定。","제거 후보는 이 횟수에서는 저하가 보이지 않았다는 뜻이며 저하가 없다는 증명이 아닙니다. 뺄지는 작성자가 정합니다.")};
    }

    /// <summary>採点を、何もしない場合と見本で試す。正解だけが合格し、どの検査も一度は落ちることを確かめる。</summary>
    internal async Task<(object Result,bool Ok)> Verify(string Request,CancellationToken Token){
        var Trial=this.Read(Request);
        var Samples=FeatureFiles.Read<TrialSample[]>(Repository.Resolve($"{Folder}/{Request}/samples.json"));
        var Place=Repository.CopyDirectory("trial-"+Request);
        var Dirty=Path.Combine(Place,"dirty");
        //前の回が途中で止まっていたら、残った変更と見分けられないので作り直す
        if(File.Exists(Dirty)){Delete(Place);}
        var Copy=new WorkspaceCopy(Repository,Place,Hidden(this.Settings()));
        await Copy.Synchronize(Token);
        await File.WriteAllTextAsync(Dirty,"",Token);
        var From=Repository.Resolve(Folder+"/"+Request);
        var Start=new Layer(Copy.Root,From);
        Start.Apply(Trial.Start);
        var Files=new Repository(Copy.Root).Everything();
        var Evidence=Path.Combine(Repository.Root,".artifacts",Folder,"verify-"+Request);
        var Results=new List<object>();
        var Problems=new List<string>();
        var Caught=new HashSet<string>();
        foreach(var Sample in Samples.Prepend(null)){
            var Name=Sample?.Id??"unchanged";
            var Layer=new Layer(Copy.Root,From);
            if(Sample!=null){Layer.Apply(Sample.Change);}
            var (Checks,Changed,_)=await this.Grade(Trial,Copy.Root,Files,Path.Combine(Evidence,Name),Token);
            Layer.Undo();
            var Failed=Checks.Where(Check=>Check.State!=CheckState.Passed).ToArray();
            Caught.UnionWith(Failed.Select(Check=>Check.Id));
            foreach(var Check in Failed.Where(Check=>!Check.Judged)){Problems.Add(T($"{Name} で、{Check.Id} が判定まで進みませんでした。{Check.Reason}",$"In {Name}, {Check.Id} did not reach a verdict. {Check.Reason}",$"En {Name}, {Check.Id} no llegó a un veredicto. {Check.Reason}",$"{Name} 中 {Check.Id} 未进行到判定。{Check.Reason}",$"{Name}에서 {Check.Id}이(가) 판정까지 가지 못했습니다. {Check.Reason}"));}
            if(Sample==null){
                if(Failed.Length==0){Problems.Add(T("何もしなくても合格します。","It passes even when nothing is done.","Pasa aunque no se haga nada.","什么都不做也能通过。","아무것도 하지 않아도 통과합니다."));}
            }else if(!Failed.Select(Check=>Check.Id).ToHashSet().SetEquals(Sample.Fails)){
                Problems.Add(T($"{Name} で落ちた検査は [{string.Join(T("、",", ",", ","、",", "),Failed.Select(Check=>Check.Id))}] で、決めた [{string.Join(T("、",", ",", ","、",", "),Sample.Fails)}] と違います。",$"The checks that failed in {Name} are [{string.Join(T("、",", ",", ","、",", "),Failed.Select(Check=>Check.Id))}], which differs from the decided [{string.Join(T("、",", ",", ","、",", "),Sample.Fails)}].",$"Las comprobaciones que fallaron en {Name} son [{string.Join(T("、",", ",", ","、",", "),Failed.Select(Check=>Check.Id))}], distintas de las decididas [{string.Join(T("、",", ",", ","、",", "),Sample.Fails)}].",$"{Name} 中未通过的检查为 [{string.Join(T("、",", ",", ","、",", "),Failed.Select(Check=>Check.Id))}]，与设定的 [{string.Join(T("、",", ",", ","、",", "),Sample.Fails)}] 不同。",$"{Name}에서 떨어진 검사는 [{string.Join(T("、",", ",", ","、",", "),Failed.Select(Check=>Check.Id))}]로, 정한 [{string.Join(T("、",", ",", ","、",", "),Sample.Fails)}]와 다릅니다."));
            }
            Results.Add(new{Id=Name,Note=Sample?.Note??T("何もしない","Do nothing","Sin hacer nada","什么都不做","아무것도 안 함"),Changed,Failed=Failed.Select(Check=>new{Check.Id,Check.Reason,Check.Failures,Check.Log})});
        }
        Start.Undo();
        File.Delete(Dirty);
        if(Samples.All(Sample=>Sample.Fails.Length>0)){Problems.Add(T("正解の見本がありません。","There is no correct sample.","No hay ninguna muestra correcta.","没有正确的样例。","정답 견본이 없습니다."));}
        foreach(var Missed in Trial.Checks.Select(Check=>Check.Id).Append(FeatureFiles.Scope).Where(Check=>!Caught.Contains(Check))){Problems.Add(T("どの見本でも落ちない検査です: ","This check fails on no sample: ","Comprobación que ninguna muestra hace fallar: ","没有任何样例能使其不通过的检查：","어느 견본에서도 떨어지지 않는 검사입니다: ")+Missed);}
        return (new{Request,Problems,Samples=Results},Problems.Count==0);
    }

    /// <summary>一つ落ちても残りを行う。何が苦手かを、検査ごとに数えるため。</summary>
    private async Task<(CheckResult[] Checks,string[] Changed,string[] Outside)> Grade(Trial Trial,string Root,SortedDictionary<string,string> Before,string Evidence,CancellationToken Token){
        var After=new Repository(Root).Everything();
        var Changed=Before.Keys.Union(After.Keys).Where(Item=>Before.GetValueOrDefault(Item)!=After.GetValueOrDefault(Item)).Order(StringComparer.Ordinal).ToArray();
        var Outside=Changed.Where(Item=>!Trial.Allowed.Any(Place=>Place==Item||Place.EndsWith('/')&&Repository.Covers(Place,Item))).ToArray();
        var Layer=new Layer(Root,Repository.Resolve(Folder+"/"+Trial.Id));
        var Results=new List<CheckResult>();
        try{
            Layer.Apply(new(Trial.Grading,[]));
            foreach(var Check in Trial.Checks){Results.Add(await CheckRunner.RunOne(Check,Root,Evidence,Token));}
        }finally{Layer.Undo();}
        if(Results.FirstOrDefault(Result=>Result.State==CheckState.Blocked) is {} Blocked){throw new HarnessException(Blocked.Id+T(" を採点できません。"," cannot be scored. "," no se puede puntuar. "," 无法评分。","을(를) 채점할 수 없습니다. ")+Blocked.Reason);}
        var (State,Reason)=(CheckState.Passed,"");
        if(Outside.Length>0){(State,Reason)=(CheckState.Failed,T("変えてよい範囲の外の ","","Cambiaron ","超出允许更改范围的 ","변경 가능 범위 밖의 ")+Outside.Length+T(" 件が変わりました。"," items outside the allowed change scope were changed."," elementos fuera del ámbito que se puede cambiar."," 项发生了变化。","건이 바뀌었습니다."));}
        Results.Add(new(FeatureFiles.Scope,2,State,Reason,true,Failures:Outside));
        return ([..Results],Changed,Outside);
    }

    private sealed record Side(int Runs,int Passed,SortedDictionary<string,int> Failed,double? Fixes,double? Defects,double? Minutes,double? Cost);
    private sealed record Comparison(string Request,string Verdict,Side With,Side Without,int Pending,int Excluded);

    /// <param name="Records">一つの AI の記録。始めた順。</param>
    private static Comparison Compare(string Request,TrialRecord[] Records,int Needed){
        var Same=Records.Where(Item=>Item.Version==Records[^1].Version).ToArray();
        //作者が直した回数がない記録は、まだ比べられない
        var Ready=Same.Where(Item=>Item.Fixes!=null).ToArray();
        var (With,Without)=(Sum(Ready.Where(Item=>Item.With)),Sum(Ready.Where(Item=>!Item.With)));
        var Verdict=Even;
        if(With.Runs<Needed||Without.Runs<Needed){
            Verdict=Short;
        }else if(Rate(Without.Passed,Without)<Rate(With.Passed,With)||Without.Failed.Any(Item=>Rate(Item.Value,Without)>Rate(With.Failed.GetValueOrDefault(Item.Key),With))||Without.Fixes>With.Fixes||Without.Defects>With.Defects){
            //回数が少ないので、迷ったら残す側に倒す
            Verdict=Worse;
        }else if(Without.Passed==0){
            Verdict=Unclear;
        }
        return new(Request,Verdict,With,Without,Same.Length-Ready.Length,Records.Length-Same.Length);
    }

    private static double Rate(int Count,Side Side)=>(double)Count/Side.Runs;

    private static Side Sum(IEnumerable<TrialRecord> Records){
        var Items=Records.ToArray();
        var Failed=new SortedDictionary<string,int>(StringComparer.Ordinal);
        foreach(var Check in Items.SelectMany(Item=>Item.Checks).Where(Check=>!Check.Passed)){Failed[Check.Id]=Failed.GetValueOrDefault(Check.Id)+1;}
        double? Mean(Func<TrialRecord,double?> Value){
            //一部の記録にしかない数は、平均にすると偏る
            if(Items.Length==0||Items.Any(Item=>Value(Item)==null)){return null;}
            return Math.Round(Items.Average(Item=>Value(Item)!.Value),2);
        }
        return new(Items.Length,Items.Count(Item=>Item.Passed),Failed,Mean(Item=>Item.Fixes),Mean(Item=>Item.Defects),Mean(Item=>Item.Minutes),Mean(Item=>Item.Cost));
    }

    private bool Choose(string Request,string Procedure,string Ai,string Version){
        var Done=this.Records(Request).Where(Item=>(Item.Procedure,Item.Ai,Item.Version)==(Procedure,Ai,Version)).Select(Item=>(Item.Id,Item.With));
        var Conditions=Done.Concat(this.Open().Where(Item=>(Item.Request,Item.Procedure,Item.Ai,Item.Version)==(Request,Procedure,Ai,Version)).Select(Item=>(Item.Id,Item.With))).DistinctBy(Item=>Item.Id).ToArray();
        var With=Conditions.Count(Item=>Item.With);
        var Without=Conditions.Length-With;
        if(With!=Without){return With<Without;}
        return RandomNumberGenerator.GetInt32(2)==0;
    }

    /// <summary>渡したまま、まだ採点していない試し。複製を消したものは数えない。</summary>
    private IEnumerable<TrialRun> Open(){
        var Root=Path.Combine(Repository.Root,".artifacts",Folder);
        if(!Directory.Exists(Root)){return [];}
        return Directory.GetDirectories(Root).Select(Item=>Path.Combine(Item,"run.json")).Where(File.Exists).Select(FeatureFiles.Read<TrialRun>).Where(Item=>Directory.Exists(Item.Work));
    }

    private TrialSettings Settings(){
        var PathName=Repository.Resolve(Folder+"/settings.json");
        if(!File.Exists(PathName)){throw new HarnessException(T("trials/settings.json がありません。","trials/settings.json does not exist.","No existe trials/settings.json.","没有 trials/settings.json。","trials/settings.json이 없습니다."));}
        var Settings=FeatureFiles.Read<TrialSettings>(PathName);
        FeatureFiles.Validate(Settings);
        var Requests=this.Requests();
        foreach(var Procedure in Settings.Procedures){
            foreach(var Missing in Procedure.Requests.Except(Requests)){throw new HarnessException(Procedure.Id+T(" の依頼がありません: "," has a missing request: ",": falta la petición: "," 缺少请求：","의 의뢰가 없습니다: ")+Missing);}
            //手順の文章が変わったら、比べる前に気づけるようにする
            foreach(var Group in Procedure.Remove.GroupBy(Edit=>Edit.File)){
                if(!Repository.Exists(Group.Key)){throw new HarnessException(Procedure.Id+T(" の対象がありません: "," target does not exist: ",": no existe el destino: "," 的对象不存在：","의 대상이 없습니다: ")+Group.Key);}
                var Text=File.ReadAllText(Repository.Resolve(Group.Key));
                foreach(var Edit in Group){Text=WorkspaceCopy.ReplaceOnce(Text,Edit.Find,Edit.Replace,Procedure.Id,Edit.File);}
            }
        }
        foreach(var Item in Settings.Hide){
            if(!Repository.Exists(Item)){throw new HarnessException(T("hide の対象がありません: ","hide target does not exist: ","No existe el destino de hide: ","hide 的对象不存在：","hide의 대상이 없습니다: ")+Item);}
        }
        return Settings;
    }

    private static string[] Hidden(TrialSettings Settings)=>[Folder,..Settings.Hide];

    private static TrialProcedure Find(TrialSettings Settings,string Id)=>Settings.Procedures.FirstOrDefault(Item=>Item.Id==Id)??throw new HarnessException(T("手順がありません: ","Procedure not found: ","No existe el procedimiento: ","没有步骤：","절차가 없습니다: ")+Id);

    private string[] Requests(){
        var Root=Repository.Resolve(Folder);
        if(!Directory.Exists(Root)){return [];}
        return Directory.GetDirectories(Root).Where(Item=>File.Exists(Path.Combine(Item,"trial.json"))).Select(Item=>Path.GetFileName(Item)).Order(StringComparer.Ordinal).ToArray();
    }

    private Trial Read(string Name){
        FeatureFiles.ValidateName(Name);
        var PathName=Repository.Resolve($"{Folder}/{Name}/trial.json");
        if(!File.Exists(PathName)){throw new HarnessException(T("依頼がありません: ","Request not found: ","No existe la petición: ","没有请求：","의뢰가 없습니다: ")+Name);}
        var Trial=FeatureFiles.Read<Trial>(PathName);
        FeatureFiles.Validate(Trial,Name);
        foreach(var Item in Trial.Start.Files.Concat(Trial.Grading)){
            Repository.Resolve(Item.File);
            if(!Repository.Exists($"{Folder}/{Name}/{Item.From}")){throw new HarnessException(Name+T(" のファイルがありません: "," file is missing: ",": falta el archivo: "," 缺少文件：","의 파일이 없습니다: ")+Item.From);}
        }
        return Trial;
    }

    /// <summary>依頼、始めの状態、採点の版。見本は AI の結果に関係しないので含めない。</summary>
    private string Definition(string Request){
        var Root=$"{Folder}/{Request}";
        var Trial=this.Read(Request);
        //ほかの依頼と共有するものと、ゲームの今の試験も、採点の一部になる
        var Used=Trial.Start.Files.Concat(Trial.Grading).Select(Item=>Root+"/"+Item.From);
        return Repository.Combine(Repository.Fingerprints([Root,..Used]).Where(Item=>Item.Key!=Root+"/samples.json"&&!Item.Key.StartsWith(Root+"/samples/",StringComparison.Ordinal)));
    }

    private TrialRecord[] Records(string Request){
        var Root=Repository.Resolve($"{Folder}/records/{Request}");
        if(!Directory.Exists(Root)){return [];}
        return Directory.GetFiles(Root,"*.json").Select(FeatureFiles.Read<TrialRecord>).ToArray();
    }

    private TrialRun Run(string Id){
        if(!IdPattern().IsMatch(Id)||!File.Exists(this.RunPath(Id))){throw new HarnessException(T("試しがありません: ","Trial not found: ","No existe el intento: ","没有试验：","시도가 없습니다: ")+Id);}
        return FeatureFiles.Read<TrialRun>(this.RunPath(Id));
    }

    private string Evidence(string Id)=>Path.Combine(Repository.Root,".artifacts",Folder,Id);
    private string RunPath(string Id)=>Path.Combine(this.Evidence(Id),"run.json");
    private string RecordPath(string Request,string Id)=>Path.Combine(Repository.Root,Folder,"records",Request,Id+".json");

    /// <summary>自分が作った複製を消す。リンクの先には触れない。</summary>
    private static void Delete(string Place){
        if(!Directory.Exists(Place)){return;}
        //Git が作るファイルは読み取り専用で、Windows ではそのまま消せない
        foreach(var Item in Directory.EnumerateFiles(Place,"*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint})){File.SetAttributes(Item,FileAttributes.Normal);}
        Directory.Delete(Place,true);
    }

    private static string Now()=>DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ",CultureInfo.InvariantCulture);

    /// <summary>複製に重ねる変更。元の中身を覚えておき、後から重ねたものから順に戻せる。</summary>
    private sealed class Layer(string Root,string From){
        private readonly Repository Copy=new(Root);
        private readonly Dictionary<string,byte[]?> Saved=[];

        internal void Apply(TrialChange Change){
            foreach(var Item in Change.Files){this.Write(Item.File,File.ReadAllBytes(Path.Combine(From,Item.From)));}
            foreach(var Edit in Change.Edits){
                var Full=this.Copy.Resolve(Edit.File);
                if(!File.Exists(Full)){throw new HarnessException(T("書き換える対象がありません: ","The file to rewrite does not exist: ","No existe el archivo que hay que reescribir: ","没有要改写的对象：","고칠 대상이 없습니다: ")+Edit.File);}
                this.Write(Edit.File,new System.Text.UTF8Encoding(false).GetBytes(WorkspaceCopy.ReplaceOnce(File.ReadAllText(Full),Edit.Find,Edit.Replace,T("書き換え","rewrite","reescritura","改写","고치기"),Edit.File)));
            }
        }

        internal void Undo(){
            foreach(var (Full,Bytes) in this.Saved){
                if(Bytes==null){
                    File.Delete(Full);
                }else{
                    File.WriteAllBytes(Full,Bytes);
                }
            }
            this.Saved.Clear();
        }

        private void Write(string Relative,byte[] Bytes){
            var Full=this.Copy.Resolve(Relative);
            byte[]? Before=null;
            if(File.Exists(Full)){Before=File.ReadAllBytes(Full);}
            this.Saved.TryAdd(Full,Before);
            Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
            File.WriteAllBytes(Full,Bytes);
        }
    }
}
