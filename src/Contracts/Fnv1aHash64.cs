using System;

namespace AIGameEngine.Contracts;

/// <summary>
/// エンジン全体で共有する 64 ビット FNV-1a ハッシュ計算ユーティリティ。
/// </summary>
public static class Fnv1aHash64 {
    public const ulong OffsetBasis=14695981039346656037UL;
    public const ulong Prime=1099511628211UL;

    public static ulong AddByte(ulong Hash,byte Value){
        unchecked{
            Hash^=Value;
            return Hash*Prime;
        }
    }

    public static ulong AddChar(ulong Hash,char Value){
        unchecked{
            Hash^=Value;
            return Hash*Prime;
        }
    }

    public static ulong AddInt32(ulong Hash,int Value)=>AddUInt32(Hash,(uint)Value);

    public static ulong AddUInt32(ulong Hash,uint Value){
        unchecked{
            Hash^=Value;
            return Hash*Prime;
        }
    }

    public static ulong AddInt64(ulong Hash,long Value)=>AddUInt64(Hash,(ulong)Value);

    public static ulong AddUInt64(ulong Hash,ulong Value){
        unchecked{
            Hash^=Value;
            return Hash*Prime;
        }
    }

    public static ulong AddString(ulong Hash,string? Value){
        if(string.IsNullOrEmpty(Value)){ return Hash; }
        for(var Index=0;Index<Value!.Length;Index++){
            Hash=AddChar(Hash,Value[Index]);
        }
        return Hash;
    }

    public static ulong ComputeString(string? Value)=>AddString(OffsetBasis,Value);
}
