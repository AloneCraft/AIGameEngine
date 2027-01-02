using System.Globalization;
using System.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.EngineHarness;

internal static class Program{
    internal static async Task<int> RunMain(string[] Args){
        Console.OutputEncoding=new UTF8Encoding(false);
        using var Cancellation=new CancellationTokenSource();
        Console.CancelKeyPress+=(_,Event)=>{Event.Cancel=true;Cancellation.Cancel();};
        return await Run(Args,Console.Out,Cancellation.Token);
    }

    /// <summary>JSON を一つ書き、合格は 0、不合格は 1、入力の誤りは 2、中断は 130 を返す。</summary>
    internal static async Task<int> Run(string[] Args,TextWriter Output,CancellationToken Token){
        var Command=Args.FirstOrDefault()??"help";
        int Write(object Result,bool Ok=true){
            Output.WriteLine(FeatureHarness.ToJson(new{Ok,Command,Result}));
            if(Ok){return 0;}
            return 1;
        }
        try{
            var (Words,Options)=Parse(Args);
            if(Words is [] or ["help"]){
                return Write(new{
                    Commands=new[]{"list","new FEATURE","context FEATURE","freeze FEATURE [--existing] [--reason TEXT]",
                        "check FEATURE [--stage 1～8]","mutate FEATURE","accept FEATURE",
                        "trial list","trial verify REQUEST","trial start REQUEST PROCEDURE --ai LABEL [--work PATH]","trial finish ID",
                        "trial note ID [--fixes N] [--defects N] [--minutes N] [--cost N] [--text TEXT]","trial report PROCEDURE"},
                    Options="[--engine PATH]",
                    Guide="Document/機能開発ハーネス/機能票と検査/lv2.md"
                });
            }
            Repository Root;
            if(Options.TryGetValue("--engine",out var Engine)){
                Root=Repository.Find(Engine);
            }else{
                Root=Repository.Find(Environment.CurrentDirectory);
            }
            var Harness=new FeatureHarness(Root);
            switch(Words){
                case ["list"]:
                    return Write(Harness.List());
                case ["new",var Name]:
                    return Write(Harness.New(Name));
                case ["context",var Name]:
                    return Write(await Harness.Context(Name,Token));
                case ["freeze",var Name]:{
                    var (Result,Ok)=await Harness.Freeze(Name,Options.ContainsKey("--existing"),Options.GetValueOrDefault("--reason"),Token);
                    return Write(Result,Ok);
                }
                case ["check",var Name]:{
                    var Run=await Harness.Check(Name,int.Parse(Options.GetValueOrDefault("--stage","8"),CultureInfo.InvariantCulture),Token);
                    return Write(Run,Run.Passed);
                }
                case ["mutate",var Name]:{
                    var (Result,Ok)=await Harness.Mutate(Name,Token);
                    return Write(Result,Ok);
                }
                case ["accept",var Name]:{
                    var Run=await Harness.Accept(Name,Token);
                    return Write(Run,Run.Passed);
                }
                case ["trial",..]:{
                    var (Result,Ok)=await Trial(new(Root),Words[1..],Options,Token);
                    return Write(Result,Ok);
                }
                default:
                    throw new HarnessException(T("コマンドと引数は help で確認できます。","Check the commands and arguments with help.","Consulte los comandos y argumentos con help.","请用 help 查看命令和参数。","명령과 인수는 help로 확인할 수 있습니다."));
            }
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            Output.WriteLine(FeatureHarness.ToJson(new{Ok=false,Command,Error=Error.GetType().Name,Error.Message}));
            if(Error is OperationCanceledException){return 130;}
            return 2;
        }
    }

    private static async Task<(object Result,bool Ok)> Trial(TrialHarness Harness,string[] Words,Dictionary<string,string> Options,CancellationToken Token)=>Words switch{
        ["list"]=>(Harness.List(),true),
        ["verify",var Request]=>await Harness.Verify(Request,Token),
        ["start",var Request,var Procedure]=>(await Harness.Start(Request,Procedure,Options.GetValueOrDefault("--ai"),Options.GetValueOrDefault("--work"),Token),true),
        ["finish",var Id]=>(await Harness.Finish(Id,Token),true),
        ["note",var Id]=>(Harness.Note(Id,Options),true),
        ["report",var Procedure]=>(Harness.Report(Procedure),true),
        _=>throw new HarnessException(T("コマンドと引数は help で確認できます。","Check the commands and arguments with help.","Consulte los comandos y argumentos con help.","请用 help 查看命令和参数。","명령과 인수는 help로 확인할 수 있습니다."))
    };

    private static (string[] Words,Dictionary<string,string> Options) Parse(string[] Args){
        var Words=new List<string>();
        var Options=new Dictionary<string,string>();
        for(var Index=0;Index<Args.Length;Index++){
            var Item=Args[Index];
            if(!Item.StartsWith("--",StringComparison.Ordinal)){
                Words.Add(Item);
                continue;
            }
            var Value="";
            if(Item is "--engine" or "--stage" or "--reason" or "--ai" or "--work" or "--fixes" or "--defects" or "--minutes" or "--cost" or "--text"){
                if(++Index==Args.Length||string.IsNullOrWhiteSpace(Args[Index])){throw new HarnessException(Item+T(" の値がありません。"," has no value."," no tiene valor."," 没有值。","의 값이 없습니다."));}
                Value=Args[Index];
            }else if(Item!="--existing"){
                throw new HarnessException(T("使えない指定です: ","Option not allowed: ","Opción no válida: ","无法使用的参数：","사용할 수 없는 지정입니다: ")+Item);
            }
            if(!Options.TryAdd(Item,Value)){throw new HarnessException(Item+T(" が重複しています。"," is duplicated."," está repetido."," 重复了。","이(가) 중복됩니다."));}
        }
        var Allowed=Words switch{
            ["freeze",..]=>new[]{"--engine","--existing","--reason"},
            ["check",..]=>["--engine","--stage"],
            ["trial","start",..]=>["--engine","--ai","--work"],
            ["trial","note",..]=>["--engine","--fixes","--defects","--minutes","--cost","--text"],
            _=>["--engine"]
        };
        var Extra=Options.Keys.Except(Allowed).ToArray();
        if(Extra.Length>0){throw new HarnessException(T("このコマンドでは使えない指定です: ","This command does not accept these options: ","Este comando no admite estas opciones: ","该命令不能使用这些参数：","이 명령에서는 사용할 수 없는 지정입니다: ")+string.Join(" ",Extra));}
        return (Words.ToArray(),Options);
    }
}
