using System.Diagnostics;
using AIGameEngine.Compiler;

// ブラウザー版 Studio へ渡す束を一度だけ作る。
if(args is ["--browser-kit",..var Kit]){return KitWriter.Run(Kit);}
// 編集中のゲームを、メモリの中でコンパイルし続けるプロセス。標準入力から頼みを受け、標準出力へ返す。相手が閉じたら終わる。
using var To=Console.OpenStandardOutput();
using var From=Console.OpenStandardInput();
// 生成器などが標準出力へ書いても、やり取りを壊さないようにする。
Console.SetOut(Console.Error);
using var Self=Process.GetCurrentProcess();
using var Server=new CompilerServer();
var Gate=new object();
// 部品の既定値を読む時間の上限。作者の C# を動かすので、終わらないことがある。
var TypesLimit=TimeSpan.FromSeconds(15);
// 「実行」用の版を渡した後、始まる所のゲームにコアを譲る時間。コアが多ければ、並べて動かせるので譲らない。
var StartsIn=TimeSpan.FromSeconds(4);
var FewCores=Environment.ProcessorCount<=4;
var Lent=0L;
var (Check,Stop)=(Task.CompletedTask,new CancellationTokenSource());
void Reply(CompileReply Value,params byte[][] Blobs){lock(Gate){CompilerWire.Write(To,Value with {Lengths=[..Blobs.Select(static Blob=>Blob.Length)]},Blobs);}}
static WireDiagnostic[] Wire(IEnumerable<GameDiagnostic> Found)=>[..Found.Select(Item=>new WireDiagnostic(Item.Id,Item.IsError,Item.Message,Item.Path,Item.Line,Item.Column))];

List<CompileRequest> Asked=[];
var Reading=CompilerWire.Read<CompileRequest>(From);
while(await Next() is { } Request){
    // 新しい頼みが来たら、前の版の検査は要らない。
    Stop.Cancel();
    await Check;
    Stop.Dispose();
    Stop=new();
    // 3D 画面用の全体のコンパイルは、ゲームの起動の数倍の CPU 時間を使う。コアが少ないと、押した人が待つ時間がその分だけ延びる。
    if(!Request.Quick&&Lent!=0&&StartsIn-Stopwatch.GetElapsedTime(Lent) is {Ticks:>0} Left){
        if(await Task.WhenAny(Task.Delay(Left),Reading)==Reading){
            // 新しい頼みが来た。どちらを先にするかを決め直す。
            Asked.Insert(0,Request);
            continue;
        }
    }
    var Clock=Stopwatch.StartNew();
    // 人が待つ間だけ普通の優先度にし、先回りと裏の検査では編集とゲームの表示を優先する。
    if(Request.Ahead){Self.PriorityClass=ProcessPriorityClass.BelowNormal;}
    else{Self.PriorityClass=ProcessPriorityClass.Normal;}
    try{
        if(await Compile(Request) is not { } Result){
            // 急ぐ頼みに譲った。その後で、最初から行う。
            Asked.Insert(0,Request);
            continue;
        }
        var Built=new CompileReply(Request.Id,CompileStage.Built,Result.Succeeded,Wire(Result.Diagnostics),"",(int)Clock.ElapsedMilliseconds);
        if(Result.Delta is { } Delta){Reply(Built,Result.Assembly,Result.Symbols,Delta.Metadata,Delta.Code,Delta.Symbols);}
        else{Reply(Built,Result.Assembly,Result.Symbols);}
        if(FewCores&&Request.Quick&&Result.Succeeded){Lent=Stopwatch.GetTimestamp();}
        // 急ぐ版は、動かすためだけのもの。検査と型の一覧は、相手が続けて頼む、急がない版で行う。
        if(Result.Succeeded&&!Request.Quick){Check=CheckLater(Request,Result.Assembly,Stop.Token);}
        else{Check=Rest(Stop.Token);}
    }catch(Exception Error)when(Error is not OutOfMemoryException){
        // 途中まで替えた状態を使い続けない。次は最初から作る。
        Server.Dispose();
        Reply(new(Request.Id,CompileStage.Built,false,[],(Error as AggregateException)?.InnerExceptions[0].Message??Error.Message,(int)Clock.ElapsedMilliseconds));
        Check=Task.CompletedTask;
    }
}
Stop.Cancel();
await Check;
return 0;

// 次に行う頼み。急ぐものがあれば、届いた順より先にする。相手が閉じたら null。
async Task<CompileRequest?> Next(){
    if(Asked.Count==0||Reading.IsCompleted){
        do{
            if(await Reading is not { } Got){return null;}
            Asked.Add(Got);
            Reading=CompilerWire.Read<CompileRequest>(From);
        }while(Reading.IsCompleted);
        // 急がない頼みは 1 つずつ来る。2 つあれば、前のものは相手がもう待っていない。
        var Last=Asked.FindLastIndex(static Item=>!Item.Quick);
        for(var Old=Last-1;Old>=0;Old--){
            if(!Asked[Old].Quick){Asked.RemoveAt(Old);}
        }
    }
    var Index=Math.Max(0,Asked.FindIndex(static Item=>Item.Quick));
    var Found=Asked[Index];
    Asked.RemoveAt(Index);
    return Found;
}
// 途中で急ぐ頼みが届いたら、やめて null を返す。
async Task<GameCompileResult?> Compile(CompileRequest Request){
    using var Yield=new CancellationTokenSource();
    var Work=Task.Run(()=>Server.Compile(Request,Yield.Token));
    while(!Request.Quick&&await Task.WhenAny(Work,Reading)==Reading&&!Work.IsCompleted){
        // 相手が閉じたら、作っても渡せない。
        if(await Reading is not { } Got){
            Yield.Cancel();
            break;
        }
        Asked.Add(Got);
        Reading=CompilerWire.Read<CompileRequest>(From);
        // 比べる元がまだなければ、譲っても速くならない。
        if(Got.Quick&&Server.CanDiffer){
            Yield.Cancel();
            break;
        }
    }
    try{return await Work;}
    catch(OperationCanceledException)when(Yield.IsCancellationRequested){return null;}
}
async Task CheckLater(CompileRequest Request,byte[] Assembly,CancellationToken Token){
    var Id=Request.Id;
    try{
        // 次の頼みを待たせないように、標準入力を読む側とは別に進める。
        await Task.Yield();
        if(Request.References.Length>0&&!Request.Unsaved.Keys.Any(static Name=>Name.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))){
            var New=false;
            if(!Server.TypesWritten){
                Reply(new(Id,CompileStage.ReadingTypes,true,[],"",0));
                var Work=Task.Run(()=>GameTypes.Write(Assembly,Request.References,Path.Combine(Request.Directory,".cge","scene.schema.json"),Server.SourcesUnchanged));
                // 止まったスレッドは外から止められないので、プロセスごと終わる。相手が起動し直す。
                if(await Task.WhenAny(Work,Task.Delay(TypesLimit))!=Work){Self.Kill();}
                try{New=await Work;}
                catch(Exception Error)when(Error is not OutOfMemoryException){
                    Reply(new(Id,CompileStage.Types,false,[],Error.Message,0));
                    throw;
                }
                Server.TypesWritten=true;
            }
            Reply(new(Id,CompileStage.Types,New,[],"",0));
        }
    }catch(Exception Error)when(Error is not OutOfMemoryException){Console.Error.WriteLine(Error.Message);}
    try{
        Server.Ready();
        // 続けて編集している間は始めない。
        await Task.Delay(700,Token);
        Self.PriorityClass=ProcessPriorityClass.BelowNormal;
        var Clock=Stopwatch.StartNew();
        var Found=await Task.Run(()=>Server.Check(Token),Token);
        Reply(new(Id,CompileStage.Checked,!Found.Any(Item=>Item.IsError),Wire(Found),"",(int)Clock.ElapsedMilliseconds));
    }catch(OperationCanceledException){return;}
    catch(Exception Error)when(Error is not OutOfMemoryException){
        // 検査は助言なので、失敗しても、作ったアセンブリは使える。
        Reply(new(Id,CompileStage.Checked,false,[],Error.Message,0));
    }
    await Rest(Token);
}
// 手が空いたら、使い終わった記憶を OS へ返す。
static async Task Rest(CancellationToken Token){
    try{await Task.Delay(3000,Token);}catch(OperationCanceledException){return;}
    GC.Collect(2,GCCollectionMode.Aggressive,blocking:true,compacting:true);
}
