using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>外の変換プログラム ffmpeg を動かす。入っていないのか、失敗したのかを分けて知らせる。</summary>
internal static class DccFfmpeg{
    internal const string NotInstalled="ffmpeg が見つかりません。ffmpeg を入れて PATH に加えると使えます";

    /// <param name="ReadOutput">標準出力を受け取る処理。省くと読み捨てる。</param>
    /// <returns>うまくいけば null。だめなら理由。</returns>
    internal static string? Run(IEnumerable<string> Arguments,TimeSpan Limit,Action<Stream>? ReadOutput=null,CancellationToken Stop=default,string Program="ffmpeg"){
        var Info=new ProcessStartInfo(Program){RedirectStandardError=true,RedirectStandardOutput=true,UseShellExecute=false,CreateNoWindow=true,StandardErrorEncoding=Encoding.UTF8};
        foreach(var Argument in Arguments){Info.ArgumentList.Add(Argument);}
        Process Running;
        try{
            Running=Process.Start(Info)??throw new InvalidOperationException("ffmpeg を起動できませんでした。");
        }catch(Win32Exception){
            return NotInstalled;
        }
        using(Running){
            // 両方の出力を読み続けないと、相手が書き込みを待って止まる。
            var Errors=Running.StandardError.ReadToEndAsync(CancellationToken.None);
            var Output=Task.Run(()=>{
                var From=Running.StandardOutput.BaseStream;
                ReadOutput?.Invoke(From);
                From.CopyTo(Stream.Null);
            },CancellationToken.None);
            using var Timer=CancellationTokenSource.CreateLinkedTokenSource(Stop);
            Timer.CancelAfter(Limit);
            try{
                Running.WaitForExitAsync(Timer.Token).GetAwaiter().GetResult();
            }catch(OperationCanceledException){
                try{Running.Kill(true);}catch(InvalidOperationException){/* ちょうど終わっていた。 */}
                Stop.ThrowIfCancellationRequested();
                return $"ffmpeg が {Limit.TotalSeconds:0} 秒たっても終わらないため、止めました";
            }
            Output.GetAwaiter().GetResult();
            var Text=Errors.GetAwaiter().GetResult();
            if(Running.ExitCode==0){return null;}
            var Tail=string.Join(" / ",Text.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).TakeLast(3));
            return $"ffmpeg が失敗しました（終了コード {Running.ExitCode}）。{Tail}";
        }
    }
}
