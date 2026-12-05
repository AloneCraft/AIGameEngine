using System.Buffers.Binary;
namespace AIGameEngine.Numerics;
internal interface IAnglePrecision{
    static abstract int FractionalBits{get;}
}
internal readonly struct FixedAnglePrecision<TFormat>:IAnglePrecision
    where TFormat:unmanaged,IFixedCoordinateFormat<TFormat>{
    // Keep extra phase precision while leaving room for a full period and all source bits.
    public static int FractionalBits=>Math.Min(252,TFormat.FractionalBits+64);
}
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
internal readonly struct LogicalAnglePrecision:IAnglePrecision{
    public static int FractionalBits=>Math.Max(32,LogicalScalar.FractionalBits);
}
#endif
/// <summary>数学関数の一時値。保存する数値型を変えず、整数部と粗い設定の作業精度を確保する。</summary>
internal readonly struct WideAngleScalar<TPrecision>(ulong Low,ulong Middle1,ulong Middle2,long High):IFixedMathScalar<WideAngleScalar<TPrecision>>
    where TPrecision:struct,IAnglePrecision{
    private readonly ulong Low=Low;
    private readonly ulong Middle1=Middle1;
    private readonly ulong Middle2=Middle2;
    private readonly long High=High;
    private static readonly int Precision=TPrecision.FractionalBits;
    public static int FractionalPrecision=>Precision;
    public bool IsZero=>(this.Low|this.Middle1|this.Middle2|unchecked((ulong)this.High))==0;
    public static WideAngleScalar<TPrecision>Zero=>default;
    public static WideAngleScalar<TPrecision>One{
        get{
            Span<ulong>Value=stackalloc ulong[4];Value.Clear();Value[Precision/64]=1UL<<(Precision%64);
            return FromDigits(Value);
        }
    }
    public static WideAngleScalar<TPrecision>MinValue=>new(0,0,0,long.MinValue);
    public static WideAngleScalar<TPrecision>ParseInvariant(string Text){
        Span<byte>Bytes=stackalloc byte[32];
        if(!NumericValueCodec.TryReadWideFixedText(Text,Precision,Bytes)){throw new FormatException();}
        return new(BinaryPrimitives.ReadUInt64LittleEndian(Bytes),BinaryPrimitives.ReadUInt64LittleEndian(Bytes[8..]),BinaryPrimitives.ReadUInt64LittleEndian(Bytes[16..]),BinaryPrimitives.ReadInt64LittleEndian(Bytes[24..]));
    }
    public static WideAngleScalar<TPrecision>FromRatio(long Numerator,long Denominator){
        Span<ulong>A=stackalloc ulong[4];Integer(Numerator,A);
        Span<ulong>B=stackalloc ulong[4];Integer(Denominator,B);
        Span<ulong>Output=stackalloc ulong[4];
        if(FixedArithmetic.TryDivide(A,B,Precision,Output)){
            return FromDigits(Output);
        }else{
            throw new OverflowException();
        }
    }
    internal static bool TryImport(ReadOnlySpan<ulong>Words,int FractionalBits,out WideAngleScalar<TPrecision>Result){
        Result=default;
        Span<ulong>Output=stackalloc ulong[4];
        if(!FixedArithmetic.TryRescale(Words,FractionalBits,Precision,Output)){return false;}
        Result=FromDigits(Output);
        return true;
    }
    internal bool TryExport(int FractionalBits,Span<ulong>Words){
        Span<ulong>Input=stackalloc ulong[4];
        this.CopyDigits(Input);
        return FixedArithmetic.TryRescale(Input,Precision,FractionalBits,Words);
    }
    public static bool TryAdd(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right,out WideAngleScalar<TPrecision>Result)=>TryBinary(Left,Right,0,out Result);
    public static bool TrySubtract(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right,out WideAngleScalar<TPrecision>Result)=>TryBinary(Left,Right,1,out Result);
    public static bool TryMultiply(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right,out WideAngleScalar<TPrecision>Result)=>TryBinary(Left,Right,2,out Result);
    public static bool TryDivide(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right,out WideAngleScalar<TPrecision>Result)=>TryBinary(Left,Right,3,out Result);
    public static bool TrySquareRoot(WideAngleScalar<TPrecision>Value,out WideAngleScalar<TPrecision>Result){
        Result=default;
        Span<ulong>Input=stackalloc ulong[4];Value.CopyDigits(Input);
        Span<ulong>Output=stackalloc ulong[4];
        if(!FixedArithmetic.TrySquareRoot(Input,Precision,Output)){return false;}
        Result=FromDigits(Output);return true;
    }
    public static bool TryMultiplyInteger(WideAngleScalar<TPrecision>Value,long Factor,out WideAngleScalar<TPrecision>Result)=>TryInteger(Value,Factor,false,out Result);
    public static bool TryDivideInteger(WideAngleScalar<TPrecision>Value,long Divisor,out WideAngleScalar<TPrecision>Result)=>TryInteger(Value,Divisor,true,out Result);
    private static bool TryInteger(WideAngleScalar<TPrecision>Value,long IntegerValue,bool Divide,out WideAngleScalar<TPrecision>Result){
        Result=default;
        Span<ulong>Input=stackalloc ulong[4];Value.CopyDigits(Input);
        Span<ulong>Operand=stackalloc ulong[4];Integer(IntegerValue,Operand);
        Span<ulong>Output=stackalloc ulong[4];
        bool 選んだ真偽値か;
        if(Divide){
            選んだ真偽値か=FixedArithmetic.TryDivide(Input,Operand,0,Output);
        }else{
            選んだ真偽値か=FixedArithmetic.TryMultiply(Input,Operand,0,Output);
        }
        if(!選んだ真偽値か){return false;}
        Result=FromDigits(Output);return true;
    }
    private static bool TryBinary(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right,int Operation,out WideAngleScalar<TPrecision>Result){
        Result=default;
        Span<ulong>A=stackalloc ulong[4];Left.CopyDigits(A);
        Span<ulong>B=stackalloc ulong[4];Right.CopyDigits(B);
        Span<ulong>Output=stackalloc ulong[4];
        var Success=Operation switch{
            0=>FixedArithmetic.TryAdd(A,B,Output),1=>FixedArithmetic.TrySubtract(A,B,Output),
            2=>FixedArithmetic.TryMultiply(A,B,Precision,Output),3=>FixedArithmetic.TryDivide(A,B,Precision,Output),
            _=>FixedArithmetic.TryRemainder(A,B,Output),
        };
        if(!Success){return false;}
        Result=FromDigits(Output);return true;
    }
    public static WideAngleScalar<TPrecision>operator+(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right){
        if(TryAdd(Left,Right,out var Result)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static WideAngleScalar<TPrecision>operator-(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right){
        if(TrySubtract(Left,Right,out var Result)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static WideAngleScalar<TPrecision>operator-(WideAngleScalar<TPrecision>Value)=>Zero-Value;
    public static WideAngleScalar<TPrecision>operator*(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right){
        if(TryMultiply(Left,Right,out var Result)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static WideAngleScalar<TPrecision>operator/(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right){
        if(TryDivide(Left,Right,out var Result)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static WideAngleScalar<TPrecision>operator%(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right){
        if(TryBinary(Left,Right,4,out var Result)){
            return Result;
        }else{
            throw new DivideByZeroException();
        }
    }
    public static bool operator==(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right)=>Left.Low==Right.Low&&Left.Middle1==Right.Middle1&&Left.Middle2==Right.Middle2&&Left.High==Right.High;
    public static bool operator!=(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right)=>!(Left==Right);
    public static bool operator<(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right)=>Left.CompareTo(Right)<0;
    public static bool operator>(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right)=>Left.CompareTo(Right)>0;
    public static bool operator<=(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right)=>Left.CompareTo(Right)<=0;
    public static bool operator>=(WideAngleScalar<TPrecision>Left,WideAngleScalar<TPrecision>Right)=>Left.CompareTo(Right)>=0;
    private int CompareTo(WideAngleScalar<TPrecision>Other){
        if(this.High!=Other.High){return this.High.CompareTo(Other.High);}
        if(this.Middle2!=Other.Middle2){return this.Middle2.CompareTo(Other.Middle2);}
        if(this.Middle1!=Other.Middle1){return this.Middle1.CompareTo(Other.Middle1);}
        return this.Low.CompareTo(Other.Low);
    }
    public override bool Equals(object?Value)=>Value is WideAngleScalar<TPrecision>Other&&this==Other;
    public override int GetHashCode()=>HashCode.Combine(this.Low,this.Middle1,this.Middle2,this.High);
    private void CopyDigits(Span<ulong>Value){Value[0]=this.Low;Value[1]=this.Middle1;Value[2]=this.Middle2;Value[3]=unchecked((ulong)this.High);}
    private static WideAngleScalar<TPrecision>FromDigits(ReadOnlySpan<ulong>Value)=>new(Value[0],Value[1],Value[2],unchecked((long)Value[3]));
    private static void Integer(long Value,Span<ulong>Digits){ulong 選んだ値2;
    if(Value<0){
        選んだ値2=ulong.MaxValue;
    }else{
        選んだ値2=0;
    }
    Digits.Fill(選んだ値2);Digits[0]=unchecked((ulong)Value);}
}
