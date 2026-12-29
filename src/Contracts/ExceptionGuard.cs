using System;

namespace AIGameEngine.Contracts;

/// <summary>
/// 回復不能な致命的例外を判定し、広範な catch 句による握りつぶしを防ぐ共通ガード。
/// </summary>
public static class ExceptionGuard {
    public static bool IsFatal(Exception Error){
        if(Error is OutOfMemoryException){ return true; }
        if(Error is StackOverflowException){ return true; }
        if(Error is AccessViolationException){ return true; }
        if(Error is AppDomainUnloadedException){ return true; }
        if(Error is BadImageFormatException){ return true; }
        if(Error is CannotUnloadAppDomainException){ return true; }
        if(Error is InvalidProgramException){ return true; }
        return false;
    }
}
