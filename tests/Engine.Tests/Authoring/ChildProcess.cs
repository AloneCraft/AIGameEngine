using System.Diagnostics;
using AIGameEngine.Authoring;

namespace AIGameEngine.Authoring.Tests;

public sealed class ChildProcess{
    [Fact,Trait("Category","Unit")]public async Task KillWith(){
        {
            //待っている処理が無くても、中止の合図だけで、子プロセスとその子が止まる
            using var Stop=new CancellationTokenSource();
            using var Child=Run();
            using var Stopping=Child.KillWith(Stop.Token);
            //出力は、書き込める側の子孫がすべて終わるまで閉じない
            var Output=Child.StandardOutput.ReadToEndAsync();
            Assert.False(Child.WaitForExit(300));
            Stop.Cancel();
            Assert.True(Child.WaitForExit(5000));
            await Output.WaitAsync(TimeSpan.FromSeconds(5));
        }
        {
            //起動する前に中止していたとき
            using var Stop=new CancellationTokenSource();
            Stop.Cancel();
            using var Child=Run();
            using var Stopping=Child.KillWith(Stop.Token);
            Assert.True(Child.WaitForExit(5000));
        }
        {
            //先に終わっていたときと、登録を外した後は、何も起こさない
            using var Stop=new CancellationTokenSource();
            using var Ended=Run();
            using var Stopping=Ended.KillWith(Stop.Token);
            Ended.Kill(true);
            Assert.True(Ended.WaitForExit(5000));
            using var Free=Run();
            Free.KillWith(Stop.Token).Dispose();
            Stop.Cancel();
            Assert.False(Free.WaitForExit(300));
            Free.Kill(true);
        }
    }

    [Fact,Trait("Category","Unit")]public async Task Start(){
        {
            //起動する前に中止していたら、起動しない
            using var Stop=new CancellationTokenSource();
            Stop.Cancel();
            Assert.Throws<OperationCanceledException>(()=>global::AIGameEngine.Authoring.ChildProcess.Start(Waiting(),Stop.Token,out _));
        }
        {
            //裏で起動している最中に中止したら、起動が済むのを待って止めてから、合図を出した側へ戻る
            using var Stop=new CancellationTokenSource();
            using var Began=new ManualResetEventSlim();
            var Launched=false;
            var Stopping=default(CancellationTokenRegistration);
            var Starting=Task.Run(()=>global::AIGameEngine.Authoring.ChildProcess.Start(()=>{
                var Made=Run();
                Began.Set();
                Thread.Sleep(500);
                Volatile.Write(ref Launched,true);
                return Made;
            },Stop.Token,out Stopping));
            Began.Wait();
            Stop.Cancel();
            var Late=!Volatile.Read(ref Launched);
            using var Child=await Starting;
            using var Registered=Stopping;
            Assert.True(Child.WaitForExit(5000));
            Assert.False(Late,"起動の途中で、中止の合図から戻りました。ここで Studio が終わると、子プロセスが残ります。");
        }
        {
            //起動した後の中止でも止まる
            using var Stop=new CancellationTokenSource();
            using var Child=global::AIGameEngine.Authoring.ChildProcess.Start(Waiting(),Stop.Token,out var Stopping);
            using var Registered=Stopping;
            Assert.False(Child.WaitForExit(300));
            Stop.Cancel();
            Assert.True(Child.WaitForExit(5000));
        }
    }

    /// <summary>自分の子を 1 つ持ち、1 分ほど終わらないプロセス。</summary>
    private static Process Run()=>Process.Start(Waiting())!;
    private static ProcessStartInfo Waiting(){
        var Info=new ProcessStartInfo("sh"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        var Arguments=new[]{"-c","sleep 60;true"};
        if(OperatingSystem.IsWindows()){
            Info.FileName="cmd.exe";
            Arguments=["/c","ping -n 60 127.0.0.1"];
        }
        foreach(var Item in Arguments){Info.ArgumentList.Add(Item);}
        return Info;
    }
}
