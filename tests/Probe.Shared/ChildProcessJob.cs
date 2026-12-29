using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

/// <summary>
/// 入れた子プロセスを、この試験と一緒に終わらせる Windows のジョブ。
/// 試験が強制終了されると後始末のコードは動かないが、ジョブを閉じるのは Windows なので、子プロセスは残らない。
/// </summary>
internal sealed class ChildProcessJob:IDisposable {
    private const int ExtendedLimitInformation=9;
    private const uint KillOnJobClose=0x2000;
    private readonly SafeFileHandle Handle;

    internal ChildProcessJob(){
        // 子プロセスに引き継がれるハンドルにすると、試験が終わってもジョブが閉じない。属性を渡さず、引き継がせない。
        this.Handle=CreateJobObject(0,null);
        if(this.Handle.IsInvalid){throw new Win32Exception();}
        var Limits=new ExtendedLimits{Basic=new(){Flags=KillOnJobClose}};
        if(!SetInformationJobObject(this.Handle,ExtendedLimitInformation,ref Limits,Marshal.SizeOf<ExtendedLimits>())){
            var Error=new Win32Exception();
            this.Handle.Dispose();
            throw Error;
        }
    }
    internal void Add(Process Child){
        if(!AssignProcessToJobObject(this.Handle,Child.SafeHandle)){throw new Win32Exception();}
    }
    public void Dispose()=>this.Handle.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits{
        internal long ProcessTime,JobTime;
        internal uint Flags;
        internal nuint MinimumWorkingSet,MaximumWorkingSet;
        internal uint ActiveProcesses;
        internal nuint Affinity;
        internal uint PriorityClass,SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits{
        internal BasicLimits Basic;
        internal ulong ReadOperations,WriteOperations,OtherOperations,ReadBytes,WriteBytes,OtherBytes;
        internal nuint ProcessMemory,JobMemory,PeakProcessMemory,PeakJobMemory;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,EntryPoint="CreateJobObjectW",SetLastError=true)] private static extern SafeFileHandle CreateJobObject(nint Attributes,string? Name);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool SetInformationJobObject(SafeFileHandle Job,int Kind,ref ExtendedLimits Limits,int Size);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool AssignProcessToJobObject(SafeFileHandle Job,SafeProcessHandle Child);
}
