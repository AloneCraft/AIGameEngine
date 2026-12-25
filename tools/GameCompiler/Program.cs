using System.Diagnostics;
using AIGameEngine.Compiler;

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
var (Check,Stop)=(Task.CompletedTask,new CancellationTokenSource());
void Reply(CompileReply Value,byte[] Assembly,byte[] Symbols){lock(Gate){CompilerWire.Write(To,Value,Assembly,Symbols);}}
static WireDiagnostic[] Wire(IEnumerable<GameDiagnostic> Found)=>[..Found.Select(Item=>new WireDiagnostic(Item.Id,Item.IsError,Item.Message,Item.Path,Item.Line,Item.Column))];

while(await CompilerWire.Read<CompileRequest>(From) is { } Request){
    // 新しい頼みが来たら、前の版の検査は要らない。
    Stop.Cancel();
    await Check;
    Stop.Dispose();
    Stop=new();
    var Clock=Stopwatch.StartNew();
    // 人が待つ間だけ普通の優先度にし、先回りと裏の検査では編集とゲームの表示を優先する。
    if(Request.Ahead){Self.PriorityClass=ProcessPriorityClass.BelowNormal;}
    else{Self.PriorityClass=ProcessPriorityClass.Normal;}
    try{
        var Result=Server.Compile(Request,CancellationToken.None);
        Reply(new(Request.Id,CompileStage.Built,Result.Succeeded,Wire(Result.Diagnostics),"",(int)Clock.ElapsedMilliseconds,Result.Assembly.Length,Result.Symbols.Length),Result.Assembly,Result.Symbols);
        Check=Result.Succeeded?CheckLater(Request,Result.Assembly,Stop.Token):Rest(Stop.Token);
    }catch(Exception Error)when(Error is not OutOfMemoryException){
        // 途中まで替えた状態を使い続けない。次は最初から作る。
        Server.Dispose();
        Reply(new(Request.Id,CompileStage.Built,false,[],(Error as AggregateException)?.InnerExceptions[0].Message??Error.Message,(int)Clock.ElapsedMilliseconds,0,0),[],[]);
        Check=Task.CompletedTask;
    }
}
Stop.Cancel();
await Check;
return 0;

async Task CheckLater(CompileRequest Request,byte[] Assembly,CancellationToken Token){
    var Id=Request.Id;
    try{
        // 次の頼みを待たせないように、標準入力を読む側とは別に進める。
        await Task.Yield();
        if(Request.References.Length>0&&!Request.Unsaved.Keys.Any(static Name=>Name.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))){
            var New=false;
            if(!Server.TypesWritten){
                Reply(new(Id,CompileStage.ReadingTypes,true,[],"",0,0,0),[],[]);
                var Work=Task.Run(()=>GameTypes.Write(Assembly,Request.References,Path.Combine(Request.Directory,".cge","scene.schema.json"),Server.SourcesUnchanged));
                // 止まったスレッドは外から止められないので、プロセスごと終わる。相手が起動し直す。
                if(await Task.WhenAny(Work,Task.Delay(TypesLimit))!=Work){Self.Kill();}
                try{New=await Work;}
                catch(Exception Error)when(Error is not OutOfMemoryException){
                    Reply(new(Id,CompileStage.Types,false,[],Error.Message,0,0,0),[],[]);
                    throw;
                }
                Server.TypesWritten=true;
            }
            Reply(new(Id,CompileStage.Types,New,[],"",0,0,0),[],[]);
        }
    }catch(Exception Error)when(Error is not OutOfMemoryException){Console.Error.WriteLine(Error.Message);}
    try{
        // 続けて編集している間は始めない。
        await Task.Delay(700,Token);
        Self.PriorityClass=ProcessPriorityClass.BelowNormal;
        var Clock=Stopwatch.StartNew();
        var Found=await Task.Run(()=>Server.Check(Token),Token);
        Reply(new(Id,CompileStage.Checked,!Found.Any(Item=>Item.IsError),Wire(Found),"",(int)Clock.ElapsedMilliseconds,0,0),[],[]);
    }catch(OperationCanceledException){return;}
    catch(Exception Error)when(Error is not OutOfMemoryException){
        // 検査は助言なので、失敗しても、作ったアセンブリは使える。
        Reply(new(Id,CompileStage.Checked,false,[],Error.Message,0,0,0),[],[]);
    }
    await Rest(Token);
}
// 手が空いたら、使い終わった記憶を OS へ返す。
static async Task Rest(CancellationToken Token){
    try{await Task.Delay(3000,Token);}catch(OperationCanceledException){return;}
    GC.Collect(2,GCCollectionMode.Aggressive,blocking:true,compacting:true);
}
