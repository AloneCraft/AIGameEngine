using System.Runtime.InteropServices;

namespace AIGameEngine.Studio;

/// <summary>利用者が使っている窓から入力を奪わずに、窓を作って出す。</summary>
internal static partial class QuietWindow{
    private const int Training=5,Activating=5,Focusing=9;
    private delegate nint HookWork(int Code,nint First,nint Second);

    /// <summary>
    /// Uno は、窓の大きさを決めるときも、<c>AppWindow.Show(false)</c> でも、窓を前に出す。
    /// <paramref name="Work"/> の間だけ、このスレッドの窓が前に出るのを断る。窓を作る所から囲む。
    /// </summary>
    internal static void Run(Action Work){
        if(!OperatingSystem.IsWindows()){
            Work();
            return;
        }
        HookWork Refuse=static(Code,First,Second)=>{
            if(Code is Activating or Focusing){return 1;}
            return CallNextHookEx(0,Code,First,Second);
        };
        var Hook=SetWindowsHookEx(Training,Marshal.GetFunctionPointerForDelegate(Refuse),0,GetCurrentThreadId());
        try{Work();}
        finally{
            if(Hook!=0){UnhookWindowsHookEx(Hook);}
            GC.KeepAlive(Refuse);
        }
    }

    [LibraryImport("user32.dll",EntryPoint="SetWindowsHookExW")]private static partial nint SetWindowsHookEx(int Kind,nint Work,nint Module,uint Thread);
    [LibraryImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool UnhookWindowsHookEx(nint Hook);
    [LibraryImport("user32.dll")]private static partial nint CallNextHookEx(nint Hook,int Code,nint First,nint Second);
    [LibraryImport("kernel32.dll")]private static partial uint GetCurrentThreadId();
}
