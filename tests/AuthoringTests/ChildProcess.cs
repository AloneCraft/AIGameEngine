using System.Diagnostics;
using AIGameEngine.Authoring;

namespace AIGameEngine.Authoring.Tests;

public sealed class ChildProcess{
    [Fact,Trait("Category","Unit")]public async Task KillWith(){
        {
            //待っている処理が無くても、中止の合図だけで、子プロセスとその子が止まる
            using var Stop=new CancellationTokenSource();
            using var Child=Start();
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
            using var Child=Start();
            using var Stopping=Child.KillWith(Stop.Token);
            Assert.True(Child.WaitForExit(5000));
        }
        {
            //先に終わっていたときと、登録を外した後は、何も起こさない
            using var Stop=new CancellationTokenSource();
            using var Ended=Start();
            using var Stopping=Ended.KillWith(Stop.Token);
            Ended.Kill(true);
            Assert.True(Ended.WaitForExit(5000));
            using var Free=Start();
            Free.KillWith(Stop.Token).Dispose();
            Stop.Cancel();
            Assert.False(Free.WaitForExit(300));
            Free.Kill(true);
        }
    }

    /// <summary>自分の子を 1 つ持ち、1 分ほど終わらないプロセス。</summary>
    private static Process Start(){
        var Info=new ProcessStartInfo("sh"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        var Arguments=new[]{"-c","sleep 60;true"};
        if(OperatingSystem.IsWindows()){
            Info.FileName="cmd.exe";
            Arguments=["/c","ping -n 60 127.0.0.1"];
        }
        foreach(var Item in Arguments){Info.ArgumentList.Add(Item);}
        return Process.Start(Info)!;
    }
}
