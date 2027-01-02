using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>外の変換プログラム ffmpeg を動かす。入っていないのか、失敗したのかを分けて知らせる。</summary>
internal static class DccFfmpeg{
    internal static string NotInstalled=>T("ffmpeg が見つかりません。ffmpeg を入れて PATH に加えると使えます","ffmpeg was not found. Install ffmpeg and add it to PATH","No se encontró ffmpeg. Instale ffmpeg y añádalo a PATH","找不到 ffmpeg。请安装 ffmpeg 并加入 PATH","ffmpeg를 찾을 수 없습니다. ffmpeg를 설치하고 PATH에 추가하세요");

    /// <param name="ReadOutput">標準出力を受け取る処理。省くと読み捨てる。</param>
    /// <returns>うまくいけば null。だめなら理由。</returns>
    internal static string? Run(IEnumerable<string> Arguments,TimeSpan Limit,Action<Stream>? ReadOutput=null,CancellationToken Stop=default,string Program="ffmpeg"){
        var Info=new ProcessStartInfo(Program){RedirectStandardError=true,RedirectStandardOutput=true,UseShellExecute=false,CreateNoWindow=true,StandardErrorEncoding=Encoding.UTF8};
        foreach(var Argument in Arguments){Info.ArgumentList.Add(Argument);}
        Process Running;
        try{
            Running=Process.Start(Info)??throw new InvalidOperationException(T("ffmpeg を起動できませんでした。","Could not start ffmpeg.","No se pudo iniciar ffmpeg.","无法启动 ffmpeg。","ffmpeg를 시작하지 못했습니다."));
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
                return T($"ffmpeg が {Limit.TotalSeconds:0} 秒たっても終わらないため、止めました",$"ffmpeg did not finish after {Limit.TotalSeconds:0} seconds, so it was stopped",$"ffmpeg no terminó tras {Limit.TotalSeconds:0} segundos, así que se detuvo",$"ffmpeg 运行 {Limit.TotalSeconds:0} 秒仍未结束，已停止",$"ffmpeg가 {Limit.TotalSeconds:0}초가 지나도 끝나지 않아 중지했습니다");
            }
            Output.GetAwaiter().GetResult();
            var Text=Errors.GetAwaiter().GetResult();
            if(Running.ExitCode==0){return null;}
            var Tail=string.Join(" / ",Text.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).TakeLast(3));
            return T($"ffmpeg が失敗しました（終了コード {Running.ExitCode}）。{Tail}",$"ffmpeg failed (exit code {Running.ExitCode}). {Tail}",$"ffmpeg falló (código de salida {Running.ExitCode}). {Tail}",$"ffmpeg 失败（退出代码 {Running.ExitCode}）。{Tail}",$"ffmpeg가 실패했습니다(종료 코드 {Running.ExitCode}). {Tail}");
        }
    }
}
