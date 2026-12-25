using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace CSharpGameEngine.Numerics;

/// <summary>ビルドプロファイルから独立した固定小数点の値と演算。</summary>
public readonly record struct FixedScalar<TFormat>(TFormat Raw):
    IScalarMath<FixedScalar<TFormat>>,ICoordinateEncoding<FixedScalar<TFormat>>,
    IAdditionOperators<FixedScalar<TFormat>,FixedScalar<TFormat>,FixedScalar<TFormat>>,
    ISubtractionOperators<FixedScalar<TFormat>,FixedScalar<TFormat>,FixedScalar<TFormat>>,
    IMultiplyOperators<FixedScalar<TFormat>,FixedScalar<TFormat>,FixedScalar<TFormat>>,
    IDivisionOperators<FixedScalar<TFormat>,FixedScalar<TFormat>,FixedScalar<TFormat>>
    where TFormat:unmanaged,IFixedCoordinateFormat<TFormat> {
    private enum Operation { Add,Subtract,Multiply,Divide }
    private static readonly int Words=CheckFormat();
    public TFormat Raw { get; }=Raw;
    public static int FractionalBits=>TFormat.FractionalBits;
    public static int TotalBits=>Words*64;
    public static FixedScalar<TFormat> Zero=>default;
    public static FixedScalar<TFormat> One=>FromInt64(1);
    public static bool IsFinite(FixedScalar<TFormat> Value)=>true;
    public static int FixedFractionBits=>FractionalBits;

    public static WideFixedInteger ReadFixedInteger(FixedScalar<TFormat> Value){
        Span<ulong> Source=stackalloc ulong[Words];
        Value.Raw.CopyWords(Source);
        Span<byte> Bytes=stackalloc byte[Words*8];
        for(int Index=0;Index<Words;Index++){BinaryPrimitives.WriteUInt64LittleEndian(Bytes[(Index*8)..],Source[Index]);}
        return WideFixedInteger.ReadLittleEndian(Bytes);
    }

    public static bool TryCreateFixedInteger(WideFixedInteger Integer,out FixedScalar<TFormat> Value){
        Value=default;
        Span<byte> Bytes=stackalloc byte[Words*8];
        if(!Integer.TryWriteLittleEndian(Bytes)){return false;}
        Span<ulong> Output=stackalloc ulong[Words];
        for(int Index=0;Index<Words;Index++){Output[Index]=BinaryPrimitives.ReadUInt64LittleEndian(Bytes[(Index*8)..]);}
        Value=new(TFormat.FromWords(Output));
        return true;
    }

    public static FixedScalar<TFormat> FromInt64(long Value){
        Span<ulong> Source=stackalloc ulong[1]{unchecked((ulong)Value)};
        Span<ulong> Output=stackalloc ulong[Words];
        return FixedArithmetic.TryRescale(Source,0,FractionalBits,Output)
            ?new(TFormat.FromWords(Output)):throw new OverflowException();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryAdd(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right,out FixedScalar<TFormat> Result){
        // 閉じた値型の具体化で分岐を解決する。型が一致する場合に限り、同じ格納形式の参照へ読み替える。
        if(typeof(TFormat)==typeof(Q32_32)){
            var Success=Q32_32.TryAdd(Narrow(Left),Narrow(Right),out var Narrowed);
            Result=Widen(Narrowed);
            return Success;
        }
        if(typeof(TFormat)==typeof(Q96_96)){return TryAddThreeWords(Left,Right,out Result);}
        return TryBinary(Left,Right,Operation.Add,out Result);
    }

    private static bool TryAddThreeWords(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right,out FixedScalar<TFormat> Result){
        var RawLeft=Left.Raw;
        var RawRight=Right.Raw;
        var A=Unsafe.As<TFormat,Q96_96>(ref RawLeft);
        var B=Unsafe.As<TFormat,Q96_96>(ref RawRight);
        var Low=(UInt128)A.Low+B.Low;
        var Middle=(UInt128)A.Middle+B.Middle+(Low>>64);
        long High=unchecked(A.High+B.High+(long)(Middle>>64));
        if((A.High^B.High)>=0&&(A.High^High)<0){
            Result=default;
            return false;
        }
        var Sum=new Q96_96(unchecked((ulong)Low),unchecked((ulong)Middle),High);
        Result=new(Unsafe.As<Q96_96,TFormat>(ref Sum));
        return true;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TrySubtract(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right,out FixedScalar<TFormat> Result){
        if(typeof(TFormat)==typeof(Q32_32)){
            var Success=Q32_32.TrySubtract(Narrow(Left),Narrow(Right),out var Narrowed);
            Result=Widen(Narrowed);
            return Success;
        }
        return TryBinary(Left,Right,Operation.Subtract,out Result);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryMultiply(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right,out FixedScalar<TFormat> Result){
        if(typeof(TFormat)==typeof(Q32_32)){
            var Success=Q32_32.TryMultiply(Narrow(Left),Narrow(Right),out var Narrowed);
            Result=Widen(Narrowed);
            return Success;
        }
        return TryBinary(Left,Right,Operation.Multiply,out Result);
    }
    public static bool TryDivide(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right,out FixedScalar<TFormat> Result){
        if(typeof(TFormat)==typeof(Q32_32)){
            var Success=Q32_32.TryDivide(Narrow(Left),Narrow(Right),out var Narrowed);
            Result=Widen(Narrowed);
            return Success;
        }
        return TryBinary(Left,Right,Operation.Divide,out Result);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FixedScalar<TFormat> operator +(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right)=>
        TryAdd(Left,Right,out var Result)?Result:throw new OverflowException();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FixedScalar<TFormat> operator -(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right)=>
        TrySubtract(Left,Right,out var Result)?Result:throw new OverflowException();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FixedScalar<TFormat> operator *(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right)=>
        TryMultiply(Left,Right,out var Result)?Result:throw new OverflowException();

    public static FixedScalar<TFormat> operator /(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right){
        if(TryDivide(Left,Right,out var Result)){return Result;}
        if(Compare(Right,Zero)==0){throw new DivideByZeroException();}
        throw new OverflowException();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FixedScalar<TFormat> operator -(FixedScalar<TFormat> Value)=>Zero-Value;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator <(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right)=>Compare(Left,Right)<0;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator >(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right)=>Compare(Left,Right)>0;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator <=(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right)=>Compare(Left,Right)<=0;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool operator >=(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right)=>Compare(Left,Right)>=0;

    /// <summary><typeparamref name="TFormat"/> が <see cref="Q32_32"/> の時だけ呼ぶ。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long Narrow(FixedScalar<TFormat> Value)=>Unsafe.BitCast<TFormat,long>(Value.Raw);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static FixedScalar<TFormat> Widen(long Value)=>new(Unsafe.BitCast<long,TFormat>(Value));

    private static bool TryBinary(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right,Operation Op,out FixedScalar<TFormat> Result){
        Result=default;
        Span<ulong> A=stackalloc ulong[Words];Left.Raw.CopyWords(A);
        Span<ulong> B=stackalloc ulong[Words];Right.Raw.CopyWords(B);
        Span<ulong> Output=stackalloc ulong[Words];
        var Success=Op switch{
            Operation.Add=>FixedArithmetic.TryAdd(A,B,Output),
            Operation.Subtract=>FixedArithmetic.TrySubtract(A,B,Output),
            Operation.Multiply=>FixedArithmetic.TryMultiply(A,B,FractionalBits,Output),
            _=>FixedArithmetic.TryDivide(A,B,FractionalBits,Output),
        };
        if(!Success){return false;}
        Result=new(TFormat.FromWords(Output));
        return true;
    }

    public static bool TrySquareRoot(FixedScalar<TFormat> Value,out FixedScalar<TFormat> Result){
        Result=default;
        Span<ulong> Source=stackalloc ulong[Words];Value.Raw.CopyWords(Source);
        Span<ulong> Output=stackalloc ulong[Words];
        if(!FixedArithmetic.TrySquareRoot(Source,FractionalBits,Output)){return false;}
        Result=new(TFormat.FromWords(Output));
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Compare(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right){
        if(typeof(TFormat)==typeof(Q32_32)){return Narrow(Left).CompareTo(Narrow(Right));}
        return CompareWords(Left,Right);
    }

    private static int CompareWords(FixedScalar<TFormat> Left,FixedScalar<TFormat> Right){
        Span<ulong> A=stackalloc ulong[Words];Left.Raw.CopyWords(A);
        Span<ulong> B=stackalloc ulong[Words];Right.Raw.CopyWords(B);
        var High=unchecked((long)A[^1]).CompareTo(unchecked((long)B[^1]));
        if(High!=0){return High;}
        for(var Index=Words-2;Index>=0;Index--){
            var Comparison=A[Index].CompareTo(B[Index]);
            if(Comparison!=0){return Comparison;}
        }
        return 0;
    }

    public static bool TryEncode(FixedScalar<TFormat> Value,out byte[] Bytes){
        Span<ulong> Source=stackalloc ulong[Words];Value.Raw.CopyWords(Source);
        Span<byte> RawBytes=stackalloc byte[Words*8];
        for(var Index=0;Index<Words;Index++){
            BinaryPrimitives.WriteUInt64LittleEndian(RawBytes[(Index*8)..],Source[Index]);
        }
        Bytes=NumericValueCodec.WriteFixed(RawBytes,FractionalBits);
        return true;
    }

    public static bool TryDecode(ReadOnlySpan<byte> Bytes,out FixedScalar<TFormat> Value){
        Value=default;
        Span<byte> RawBytes=stackalloc byte[Words*8];
        if(!NumericValueCodec.TryReadFixed(Bytes,FractionalBits,RawBytes)){return false;}
        Span<ulong> Output=stackalloc ulong[Words];
        for(var Index=0;Index<Words;Index++){Output[Index]=BinaryPrimitives.ReadUInt64LittleEndian(RawBytes[(Index*8)..]);}
        Value=new(TFormat.FromWords(Output));
        return true;
    }

    private static int CheckFormat(){
        var WordCount=TFormat.WordCount;
        if(WordCount is <1 or >3||FractionalBits<0||FractionalBits>WordCount*64-2){
            throw new NotSupportedException("The fixed format requires one to three words with room for the sign and the value one.");
        }
        return WordCount;
    }

}
