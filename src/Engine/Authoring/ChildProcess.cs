using System.ComponentModel;
using System.Diagnostics;

namespace AIGameEngine.Authoring;

/// <summary>起動した子プロセスの後始末。</summary>
public static class ChildProcess{
    /// <summary>
    /// 中止の合図が来たら、合図を出したスレッドの上で、子プロセスをその子ごと止める。
    /// 待っている処理の続きで止めると、Studio の窓を閉じたときに、続きが動く前に Studio が終わって子プロセスが残る。
    /// </summary>
    public static CancellationTokenRegistration KillWith(this Process Child,CancellationToken Token)=>Token.Register(()=>Stop(Child));
    /// <summary>
    /// 子プロセスを起動し、<see cref="KillWith"/> と同じ止め方を登録する。裏のスレッドで起動するときに使う。
    /// 起動の途中に中止の合図が来たら、合図を出したスレッドは起動が済むのを待って止める。別々に行うと、登録の前に Studio が終わって子プロセスが残る。
    /// </summary>
    public static Process Start(ProcessStartInfo Info,CancellationToken Token,out CancellationTokenRegistration Stopping)=>
        Start(()=>Process.Start(Info)??throw new IOException(Info.FileName+" を起動できません。"),Token,out Stopping);
    /// <param name="Launch">起動して返す。試験で、起動の途中に中止を届けるために分けてある。</param>
    internal static Process Start(Func<Process> Launch,CancellationToken Token,out CancellationTokenRegistration Stopping){
        var Gate=new Lock();
        Process? Child=null;
        Stopping=Token.Register(()=>{
            lock(Gate){
                if(Child!=null){Stop(Child);}
            }
        });
        try{
            lock(Gate){
                Token.ThrowIfCancellationRequested();
                return Child=Launch();
            }
        }catch{
            Stopping.Dispose();
            throw;
        }
    }
    private static void Stop(Process Child){
        try{if(!Child.HasExited){Child.Kill(true);}}
        catch(Exception Error)when(Error is InvalidOperationException or Win32Exception or AggregateException){Trace.WriteLine(Error.Message);}
    }
}
