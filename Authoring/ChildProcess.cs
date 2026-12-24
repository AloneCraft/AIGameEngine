using System.ComponentModel;
using System.Diagnostics;

namespace AIGameEngine.Authoring;

/// <summary>起動した子プロセスの後始末。</summary>
public static class ChildProcess{
    /// <summary>
    /// 中止の合図が来たら、合図を出したスレッドの上で、子プロセスをその子ごと止める。
    /// 待っている処理の続きで止めると、Studio の窓を閉じたときに、続きが動く前に Studio が終わって子プロセスが残る。
    /// </summary>
    public static CancellationTokenRegistration KillWith(this Process Child,CancellationToken Token)=>Token.Register(()=>{
        try{if(!Child.HasExited){Child.Kill(true);}}
        catch(Exception Error)when(Error is InvalidOperationException or Win32Exception or AggregateException){Trace.WriteLine(Error.Message);}
    });
}
