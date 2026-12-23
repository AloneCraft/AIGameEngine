using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace CSharpGameEngine.Execution;

/// <summary>プロセスが使ってよい物理コアを数える。1 つの物理コアに論理 CPU が 2 つある PC では、2 本目を動かしても計算はあまり速くならない。</summary>
internal static class ProcessorCores {
    private const int RelationProcessorCore=0;
    private const int HeaderSize=8;
    private const int GroupCountOffset=HeaderSize+22;
    private const int GroupsOffset=HeaderSize+24;
    /// <summary>GROUP_AFFINITY の大きさ（64 ビット）。印が 8 バイト、組の番号が 2 バイト、予約が 6 バイト。</summary>
    private const int GroupAffinitySize=16;

    /// <summary>構成を調べられない環境では、論理 CPU の数を返す。</summary>
    internal static int CountUsable(){
        if(OperatingSystem.IsBrowser()){ return 1; }
        var Logical=Environment.ProcessorCount;
        if(!OperatingSystem.IsWindows()||!Environment.Is64BitProcess){ return Logical; }
        var Length=0;
        GetLogicalProcessorInformationEx(RelationProcessorCore,null,ref Length);
        if(Length<=0){ return Logical; }
        var Records=new byte[Length];
        if(!GetLogicalProcessorInformationEx(RelationProcessorCore,Records,ref Length)){ return Logical; }
        var Cores=Count(Records.AsSpan(0,Length),AllowedProcessors());
        return Cores==0?Logical:Math.Min(Cores,Logical);
    }

    /// <summary>Windows が返す記録から、許された論理 CPU を 1 つでも持つ物理コアを数える。</summary>
    /// <param name="Allowed">組の番号から、使ってよい論理 CPU の印を返す。</param>
    internal static int Count(ReadOnlySpan<byte>Records,Func<int,ulong>Allowed){
        var Cores=0;
        while(Records.Length>=GroupsOffset){
            var Size=BinaryPrimitives.ReadInt32LittleEndian(Records[4..]);
            if(Size<GroupsOffset||Size>Records.Length){ break; }
            if(BinaryPrimitives.ReadInt32LittleEndian(Records)==RelationProcessorCore){
                var Groups=BinaryPrimitives.ReadUInt16LittleEndian(Records[GroupCountOffset..]);
                for(var Index=0;Index<Groups&&GroupsOffset+(Index+1)*GroupAffinitySize<=Size;Index++){
                    var Affinity=Records[(GroupsOffset+Index*GroupAffinitySize)..];
                    if((BinaryPrimitives.ReadUInt64LittleEndian(Affinity)&Allowed(BinaryPrimitives.ReadUInt16LittleEndian(Affinity[8..])))==0){ continue; }
                    Cores++;
                    break;
                }
            }
            Records=Records[Size..];
        }
        return Cores;
    }

    /// <summary>利用者や OS がプロセスに許した論理 CPU。複数の組を使うプロセスでは印を取れないので、属する組をすべて許す。</summary>
    private static Func<int,ulong>AllowedProcessors(){
        var Self=GetCurrentProcess();
        ushort Count=64;
        var Groups=new ushort[Count];
        if(!GetProcessGroupAffinity(Self,ref Count,Groups)){ return static _=>ulong.MaxValue; }
        var Own=Groups[..Count];
        if(Own.Length==1&&GetProcessAffinityMask(Self,out var Mask,out _)&&Mask!=0){ return Group=>Group==Own[0]?Mask:0; }
        return Group=>Own.Contains((ushort)Group)?ulong.MaxValue:0;
    }

    [DllImport("kernel32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(int Relation,[Out] byte[]?Buffer,ref int Length);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessGroupAffinity(nint Process,ref ushort Count,[Out] ushort[]Groups);

    [DllImport("kernel32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessAffinityMask(nint Process,out ulong Mask,out ulong SystemMask);
}
