using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AIGameEngine.Authoring;

namespace AIGameEngine.GameHarness;

internal static class Program{
    private static readonly JsonSerializerOptions Json=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static int 出力(string Command,object Result,bool Ok=true){
        Console.WriteLine(JsonSerializer.Serialize(new{Ok,Command,Result},Json));
        return Ok?0:1;
    }

    internal static async Task<int> RunMain(string[] Args){
        Console.OutputEncoding=new UTF8Encoding(false);
        var Command=Args.FirstOrDefault()??"help";
        using var Cancellation=new CancellationTokenSource();
        Console.CancelKeyPress+=(_,E)=>{E.Cancel=true;Cancellation.Cancel();};
        try{
            var Start=Array.FindIndex(Args,A=>A.StartsWith("--",StringComparison.Ordinal));
            if(Start<0){Start=Args.Length;}
            var Options=Args[Start..];
            var Seen=new HashSet<string>();
            for(int I=0;I<Options.Length;I+=2){
                if(Options[I] is not ("--engine" or "--games" or "--assets")||!Seen.Add(Options[I])
                    ||I+1==Options.Length||string.IsNullOrWhiteSpace(Options[I+1])||Options[I+1].StartsWith("--",StringComparison.Ordinal)){
                    throw new ArgumentException("末尾に --engine PATH、--games PATH、--assets PATH を各一度だけ指定できます。");
                }
            }
            var Words=Args[..Start];
            if(Words is [] or ["help"]){
                return 出力("help",new{
                    Commands=new[]{"list","stage-assets TEMPLATE","new GAME TEMPLATE","context GAME","read GAME PATH","node GAME SCENE ID",
                        "review GAME PLAN.json","apply GAME PLAN.json","check GAME","trace GAME","lint GAME [NEW_PLAN.json]","refactor-start GAME [REQUEST.json]","refactor-check GAME","build GAME Windows|Android|Browser","browser-kit GAME","play GAME SCENARIO.json","profile GAME [REQUEST.json]"},
                    Options="[--engine PATH] [--games PATH] [--assets PATH]",
                    Guide="Document/AIによるゲーム開発/開発ハーネス/lv2.md"
                });
            }
            var Workspace=WorkspaceOptions.Parse(Options).Open();
            var Token=Cancellation.Token;
            switch(Words){
                case ["list"]:
                    return 出力(Command,new{Workspace.Templates,Games=Workspace.Games()});
                case ["stage-assets",var Template]:
                    return 出力(Command,素材.準備(Workspace,Template));
                case ["new",var Name,var Template]:
                    return 出力(Command,Workspace.Create(Name,Template));
                case ["context" or "check",var Game]:
                    return 出力(Command,GameDevelopment.Inspect(Workspace,Game,Command=="context"));
                case ["lint",var Game,..var Rest] when Rest.Length<2:
                    var (Lint,Fixes)=GameDevelopment.Lint(Workspace,Game);
                    string? Written=null;
                    if(Rest is [var PlanPath]&&Fixes.Changes.Length>0){
                        using var Output=new FileStream(PlanPath,FileMode.CreateNew,FileAccess.Write);
                        JsonSerializer.Serialize(Output,Fixes,Json);
                        Written=Output.Name;
                    }
                    return 出力(Command,new{Lint.Clean,Lint.Counts,Lint.Violations,Lint.Omitted,Lint.Skipped,Plan=Written,Fixable=Fixes.Changes.Select(Change=>Change.Path)},Lint.Clean);
                case ["refactor-start",var Game,..var Rest] when Rest.Length<2:
                    var Conditions=JsonElement.Parse("{}");
                    if(Rest is [var ConditionsPath]){Conditions=JsonElement.Parse(File.ReadAllText(ConditionsPath));}
                    var Started=await GameDevelopment.StartRefactor(Workspace,Game,Conditions,Token);
                    return 出力(Command,Started,Started.Ready);
                case ["refactor-check",var Game]:
                    var Compared=await GameDevelopment.CheckRefactor(Workspace,Game,Token);
                    return 出力(Command,Compared,Compared.Same);
                case ["trace",var Game]:
                    var Trace=GameDevelopment.Trace(Workspace,Game);
                    return 出力(Command,Trace,Trace.Consistent);
                case ["read",var Game,var Path]:
                    return 出力(Command,Workspace.Read(Game,Path));
                case ["node",var Game,var Path,var Id]:
                    var Doc=Workspace.Read(Game,Path);
                    SceneEditing.ValidateEntityIds(Doc);
                    return 出力(Command,new{Doc.Path,Doc.Revision,Node=SceneEditing.Inspect(Doc,Id)});
                case ["review" or "apply",var Game,var Plan]:
                    return 出力(Command,GameDevelopment.Edit(Workspace,Game,JsonElement.Parse(File.ReadAllText(Plan)),Command=="apply"));
                case ["build",var Game,var Target] when Target is "Windows" or "Android" or "Browser":
                    var Build=await Workspace.Build(Game,Token,Target);
                    return 出力(Command,new{Target,Build.ExitCode,Build.Diagnostics,Build.Output},Build.ExitCode==0);
                case ["browser-kit",var Game]:
                    var Kit=await BrowserKit.Make(System.IO.Path.Combine(AppContext.BaseDirectory,"game-compiler","AIGameEngine.GameCompiler.dll"),Workspace,Game,Token);
                    return 出力(Command,new{Folder=BrowserKit.Folder(Workspace,Game),Kit.ExitCode,Kit.Diagnostics,Kit.Output},Kit.ExitCode==0);
                case ["play",var Game,var Scenario]:
                    var Result=await GameDevelopment.Play(Workspace,Game,JsonElement.Parse(File.ReadAllText(Scenario)),Token);
                    return 出力(Command,Result,Result.Passed);
                case ["profile",var Game,..var Rest] when Rest.Length<2:
                    var Request=JsonElement.Parse(Rest is [var RequestPath]?File.ReadAllText(RequestPath):"{}");
                    return 出力(Command,ProfileText.Digest(await Profiling.Run(Workspace,Game,Request,Token)));
                default:
                    throw new ArgumentException("コマンドと引数は help で確認できます。");
            }
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            var Code=Error is OperationCanceledException?130:2;
            Console.WriteLine(JsonSerializer.Serialize(new{Ok=false,Command,Error=Error.GetType().Name,Error.Message},Json));
            return Code;
        }
    }
}
