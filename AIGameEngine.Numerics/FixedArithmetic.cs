namespace AIGameEngine.Numerics;
/// <summary>64/128/192bitの符号付き固定小数点演算。桁は下位から並べ、成功時だけ出力を更新する。</summary>
internal static class FixedArithmetic{
    internal static bool TryAdd(ReadOnlySpan<ulong>Left,ReadOnlySpan<ulong>Right,Span<ulong>Destination)=>TryAddSubtract(Left,Right,Destination,false);
    internal static bool TrySubtract(ReadOnlySpan<ulong>Left,ReadOnlySpan<ulong>Right,Span<ulong>Destination)=>TryAddSubtract(Left,Right,Destination,true);
    private static bool TryAddSubtract(ReadOnlySpan<ulong>Left,ReadOnlySpan<ulong>Right,Span<ulong>Destination,bool Subtract){
        Validate(Left,Right,Destination,0,AllowWide:true);
        Span<ulong>Value=stackalloc ulong[Left.Length];
        ulong Carry=0;
        for(var Index=0;Index<Value.Length;Index++){
            if(Subtract){
                var Subtrahend=(UInt128)Right[Index]+Carry;
                Value[Index]=unchecked(Left[Index]-(ulong)Subtrahend);
                if(Subtrahend>Left[Index]){
                    Carry=1UL;
                }else{
                    Carry=0UL;
                }
            }else{
                var Sum=(UInt128)Left[Index]+Right[Index]+Carry;
                Value[Index]=(ulong)Sum;
                Carry=(ulong)(Sum>>64);
            }
        }
        var LeftNegative=IsNegative(Left);
        var RightNegative=IsNegative(Right);
        bool 選んだ真偽値か;
        if(Subtract){
            選んだ真偽値か=LeftNegative!=RightNegative;
        }else{
            選んだ真偽値か=LeftNegative==RightNegative;
        }
        if(選んだ真偽値か&&IsNegative(Value)!=LeftNegative){return false;}
        Value.CopyTo(Destination);
        return true;
    }
    internal static bool TryMultiply(ReadOnlySpan<ulong>Left,ReadOnlySpan<ulong>Right,int FractionalBits,Span<ulong>Destination){
        Validate(Left,Right,Destination,FractionalBits,AllowWide:true);
        Span<ulong>A=stackalloc ulong[Left.Length];
        Span<ulong>B=stackalloc ulong[Left.Length];
        Magnitude(Left,A[..Left.Length]);
        Magnitude(Right,B[..Right.Length]);
        Span<ulong>Product=stackalloc ulong[Left.Length*2];
        Product.Clear();
        int ACount;
        if(Left.Length>4){
            ACount=UsedWords(A);
        }else{
            ACount=Left.Length;
        }
        int BCount;
        if(Right.Length>4){
            BCount=UsedWords(B);
        }else{
            BCount=Right.Length;
        }
        for(var I=0;I<ACount;I++){
            ulong Carry=0;
            for(var J=0;J<BCount;J++){
                var Sum=(UInt128)A[I]*B[J]+Product[I+J]+Carry;
                Product[I+J]=(ulong)Sum;
                Carry=(ulong)(Sum>>64);
            }
            Product[I+BCount]=Carry;
        }
        Span<ulong>Rounded=stackalloc ulong[Left.Length*2];
        ShiftRight(Product,FractionalBits,Rounded);
        if(FractionalBits>0&&Bit(Product,FractionalBits-1)&&(AnyBelow(Product,FractionalBits-1)||(Rounded[0]&1)!=0)&&!Increment(Rounded)){return false;}
        return TryCommit(Rounded,IsNegative(Left)^IsNegative(Right),Destination);
    }
    internal static bool TryDivide(ReadOnlySpan<ulong>Left,ReadOnlySpan<ulong>Right,int FractionalBits,Span<ulong>Destination){
        Validate(Left,Right,Destination,FractionalBits,AllowWide:true);
        Span<ulong>A=stackalloc ulong[Left.Length];
        Span<ulong>B=stackalloc ulong[Left.Length+1];
        A.Clear();B.Clear();
        Magnitude(Left,A[..Left.Length]);
        Magnitude(Right,B[..Right.Length]);
        if(IsZero(B)){return false;}
        Span<ulong>Dividend=stackalloc ulong[Left.Length*2];
        ShiftLeft(A,FractionalBits,Dividend);
        Span<ulong>Quotient=stackalloc ulong[Left.Length*2];
        var DenominatorBits=BitLength(B);
        var Negative=IsNegative(Left)^IsNegative(Right);
        if(!AnyBelow(B,DenominatorBits-1)){
            var Shift=DenominatorBits-1;
            ShiftRight(Dividend,Shift,Quotient);
            if(Shift>0&&Bit(Dividend,Shift-1)
                &&(AnyBelow(Dividend,Shift-1)||(Quotient[0]&1)!=0)&&!Increment(Quotient)){return false;}
            return TryCommit(Quotient,Negative,Destination);
        }
        if(DenominatorBits<=64){
            var Denominator=B[0];
            ulong Extra=0;
            for(var Index=Dividend.Length-1;Index>=0;Index--){
                var Word=((UInt128)Extra<<64)|Dividend[Index];
                Quotient[Index]=(ulong)(Word/Denominator);
                Extra=(ulong)(Word%Denominator);
            }
            var Gap=Denominator-Extra;
            if((Extra>Gap||Extra==Gap&&(Quotient[0]&1)!=0)&&!Increment(Quotient)){return false;}
            return TryCommit(Quotient,Negative,Destination);
        }
        B=B[..((DenominatorBits+63)/64+1)];
        Span<ulong>Remainder=stackalloc ulong[B.Length];
        Quotient.Clear();Remainder.Clear();
        for(var Index=BitLength(Dividend)-1;Index>=0;Index--){
            ShiftSmall(Remainder,1);
            if(Bit(Dividend,Index)){Remainder[0]|=1;}
            if(Compare(Remainder,B)>=0){
                SubtractUnsigned(Remainder,B);
                Quotient[Index/64]|=1UL<<(Index%64);
            }
        }
        Span<ulong>Complement=stackalloc ulong[B.Length];
        B.CopyTo(Complement);
        SubtractUnsigned(Complement,Remainder);
        var Comparison=Compare(Remainder,Complement);
        if((Comparison>0||(Comparison==0&&(Quotient[0]&1)!=0))&&!Increment(Quotient)){return false;}
        return TryCommit(Quotient,Negative,Destination);
    }
    internal static bool TryRemainder(ReadOnlySpan<ulong>Left,ReadOnlySpan<ulong>Right,Span<ulong>Destination){
        Validate(Left,Right,Destination,0);
        Span<ulong>A=stackalloc ulong[4];
        Span<ulong>B=stackalloc ulong[5];
        Span<ulong>Remainder=stackalloc ulong[5];
        B.Clear();Remainder.Clear();
        Magnitude(Left,A[..Left.Length]);
        Magnitude(Right,B[..Right.Length]);
        if(IsZero(B)){return false;}
        for(var Index=BitLength(A[..Left.Length])-1;Index>=0;Index--){
            ShiftSmall(Remainder,1);
            if(Bit(A,Index)){Remainder[0]|=1;}
            if(Compare(Remainder,B)>=0){SubtractUnsigned(Remainder,B);}
        }
        return TryCommit(Remainder,IsNegative(Left),Destination);
    }
    internal static bool TryFloorDivRemToInt64(ReadOnlySpan<ulong>Left,ReadOnlySpan<ulong>Right,out long Quotient,Span<ulong>Destination){
        Quotient=0;Validate(Left,Right,Destination,0);
        if(IsNegative(Right)||IsZero(Right)){return false;}
        Span<ulong>A=stackalloc ulong[4];Magnitude(Left,A[..Left.Length]);
        Span<ulong>B=stackalloc ulong[5];B.Clear();Right.CopyTo(B);
        Span<ulong>Q=stackalloc ulong[8];Q.Clear();
        Span<ulong>R=stackalloc ulong[5];R.Clear();
        for(var Index=BitLength(A[..Left.Length])-1;Index>=0;Index--){
            ShiftSmall(R,1);if(Bit(A,Index)){R[0]|=1;}
            if(Compare(R,B)>=0){SubtractUnsigned(R,B);Q[Index/64]|=1UL<<(Index%64);}
        }
        var Negative=IsNegative(Left);
        if(Negative&&!IsZero(R)){
            if(!Increment(Q)){return false;}
            Span<ulong>Complement=stackalloc ulong[5];B.CopyTo(Complement);SubtractUnsigned(Complement,R);Complement.CopyTo(R);
        }
        Span<ulong>Integer=stackalloc ulong[1];
        if(!TryCommit(Q,Negative,Integer)){return false;}
        Quotient=unchecked((long)Integer[0]);R[..Destination.Length].CopyTo(Destination);return true;
    }
    internal static bool TryFloorIeeeRatio(ulong Numerator,ulong Denominator,int MantissaBits,int ExponentBits,int Bias,long Scale,out long Result){
        Result=0;
        var ExponentMask=(1UL<<ExponentBits)-1;
        var SignMask=1UL<<(MantissaBits+ExponentBits);
        var NE=(int)((Numerator>>MantissaBits)&ExponentMask);
        var DE=(int)((Denominator>>MantissaBits)&ExponentMask);
        ulong 前の値=(Numerator&((1UL<<MantissaBits)-1));
        ulong 選んだ値;
        if(NE==0){
            選んだ値=0;
        }else{
            選んだ値=1UL<<MantissaBits;
        }
        var NS=前の値|選んだ値;
        ulong 前の値2=(Denominator&((1UL<<MantissaBits)-1));
        ulong 選んだ値3;
        if(DE==0){
            選んだ値3=0;
        }else{
            選んだ値3=1UL<<MantissaBits;
        }
        var DS=前の値2|選んだ値3;
        if((ulong)NE==ExponentMask||(ulong)DE==ExponentMask||DS==0||(Denominator&SignMask)!=0){return false;}
        if(NS==0||Scale==0){return true;}
        var Negative=((Numerator&SignMask)!=0)^(Scale<0);
        ulong Factor;
        if(Scale<0){
            Factor=unchecked((ulong)(-(Scale+1)))+1;
        }else{
            Factor=(ulong)Scale;
        }
        UInt128 A=(UInt128)NS*Factor;
        UInt128 B=DS;
        int 選んだ値2;
        if(NE==0){
            選んだ値2=1-Bias-MantissaBits;
        }else{
            選んだ値2=NE-Bias-MantissaBits;
        }
        int 選んだ値4;
        if(DE==0){
            選んだ値4=1-Bias-MantissaBits;
        }else{
            選んだ値4=DE-Bias-MantissaBits;
        }
        var Shift=選んだ値2-選んだ値4;
        var ABits=128-(int)UInt128.LeadingZeroCount(A);
        var BBits=64-System.Numerics.BitOperations.LeadingZeroCount(DS);
        UInt128 Q;
        bool HasRemainder;
        if(Shift>=0){
            if(ABits+Shift-BBits>64||ABits+Shift>128){return false;}
            A<<=Shift;Q=A/B;HasRemainder=A%B!=0;
        }else if(BBits-Shift>ABits){Q=0;HasRemainder=true;}else{
            B<<=-Shift;Q=A/B;HasRemainder=A%B!=0;
        }
        if(Negative&&HasRemainder){Q++;}
        UInt128 Limit;
        if(Negative){
            Limit=(UInt128)long.MaxValue+1;
        }else{
            Limit=(UInt128)long.MaxValue;
        }
        if(Q>Limit){return false;}
        if(Negative){
            if(Q==(UInt128)long.MaxValue+1){
                Result=long.MinValue;
            }else{
                Result=-(long)Q;
            }
        }else{
            Result=(long)Q;
        }return true;
    }
    internal static bool TryRescale(ReadOnlySpan<ulong>Source,int SourceFractionalBits,int TargetFractionalBits,Span<ulong>Destination){
        if(Source.Length is<1 or>4||Destination.Length is<1 or>4){throw new ArgumentException("Fixed storage must be 64 through 256 bits.");}
        if(SourceFractionalBits is<0 or>255||TargetFractionalBits is<0 or>255){throw new ArgumentOutOfRangeException(nameof(SourceFractionalBits));}
        Span<ulong>MagnitudeValue=stackalloc ulong[8];
        MagnitudeValue.Clear();
        Magnitude(Source,MagnitudeValue[..Source.Length]);
        Span<ulong>Scaled=stackalloc ulong[8];
        var Shift=TargetFractionalBits-SourceFractionalBits;
        if(Shift>=0){ShiftLeft(MagnitudeValue,Shift,Scaled);}else{
            ShiftRight(MagnitudeValue,-Shift,Scaled);
            if(Bit(MagnitudeValue,-Shift-1)&&(AnyBelow(MagnitudeValue,-Shift-1)||(Scaled[0]&1)!=0)&&!Increment(Scaled)){return false;}
        }
        return TryCommit(Scaled,IsNegative(Source),Destination);
    }
    internal static bool TryFromSingle(float Value,int FractionalBits,Span<ulong>Destination)=>TryFromIeee(BitConverter.SingleToUInt32Bits(Value),23,8,127,FractionalBits,Destination);
    [AIGameEngine.Contracts.ExternalNumericAdapter]
    internal static bool TryFromDouble(double Value,int FractionalBits,Span<ulong>Destination)=>TryFromIeee(BitConverter.DoubleToUInt64Bits(Value),52,11,1023,FractionalBits,Destination);
    private static bool TryFromIeee(ulong Bits,int MantissaBits,int ExponentBits,int Bias,int FractionalBits,Span<ulong>Destination){
        if(Destination.Length is<1 or>4||FractionalBits is<0 or>255){throw new ArgumentOutOfRangeException(nameof(FractionalBits));}
        var ExponentMask=(1UL<<ExponentBits)-1;
        var Exponent=(int)((Bits>>MantissaBits)&ExponentMask);
        if((ulong)Exponent==ExponentMask){return false;}
        ulong 前の値3=(Bits&((1UL<<MantissaBits)-1));
        ulong 選んだ値2;
        if(Exponent==0){
            選んだ値2=0UL;
        }else{
            選んだ値2=1UL<<MantissaBits;
        }
        var SignificandValue=前の値3|選んだ値2;
        if(SignificandValue==0){Destination.Clear();return true;}
        int 選んだ値3;
        if(Exponent==0){
            選んだ値3=1-Bias-MantissaBits;
        }else{
            選んだ値3=Exponent-Bias-MantissaBits;
        }
        var Shift=FractionalBits+選んだ値3;
        if(Shift>=Destination.Length*64){return false;}
        if(Shift<-64){Destination.Clear();return true;}
        Span<ulong>Significand=stackalloc ulong[8];Significand.Clear();Significand[0]=SignificandValue;
        Span<ulong>Scaled=stackalloc ulong[8];
        if(Shift>=0){ShiftLeft(Significand,Shift,Scaled);}else{
            ShiftRight(Significand,-Shift,Scaled);
            if(Bit(Significand,-Shift-1)&&(AnyBelow(Significand,-Shift-1)||(Scaled[0]&1)!=0)){Increment(Scaled);}
        }
        return TryCommit(Scaled,(Bits&(1UL<<(MantissaBits+ExponentBits)))!=0,Destination);
    }
    internal static bool TryToSingle(ReadOnlySpan<ulong>Source,int FractionalBits,out float Value){
        Value=default;
        if(!TryToIeee(Source,FractionalBits,23,8,127,out var Bits)){return false;}
        Value=BitConverter.UInt32BitsToSingle((uint)Bits);return true;
    }
    [AIGameEngine.Contracts.ExternalNumericAdapter]
    internal static bool TryToDouble(ReadOnlySpan<ulong>Source,int FractionalBits,out double Value){
        Value=default;
        if(!TryToIeee(Source,FractionalBits,52,11,1023,out var Bits)){return false;}
        Value=BitConverter.UInt64BitsToDouble(Bits);return true;
    }
    private static bool TryToIeee(ReadOnlySpan<ulong>Source,int FractionalBits,int MantissaBits,int ExponentBits,int Bias,out ulong Bits){
        Bits=0;
        if(Source.Length is<1 or>4||FractionalBits is<0 or>255){throw new ArgumentOutOfRangeException(nameof(FractionalBits));}
        Span<ulong>MagnitudeValue=stackalloc ulong[4];
        Magnitude(Source,MagnitudeValue[..Source.Length]);MagnitudeValue=MagnitudeValue[..Source.Length];
        var Highest=BitLength(MagnitudeValue)-1;
        if(Highest<0){return true;}
        var Exponent=Highest-FractionalBits;
        int Shift;
        if(Exponent<1-Bias){
            Shift=FractionalBits+1-Bias-MantissaBits;
        }else{
            Shift=Highest-MantissaBits;
        }
        Span<ulong>Rounded=stackalloc ulong[8];
        if(Shift>=0){
            ShiftRight(MagnitudeValue,Shift,Rounded);
            if(Shift>0&&Bit(MagnitudeValue,Shift-1)&&(AnyBelow(MagnitudeValue,Shift-1)||(Rounded[0]&1)!=0)){Increment(Rounded);}
        }else{ShiftLeft(MagnitudeValue,-Shift,Rounded);}
        var Significand=Rounded[0];
        if(Significand==0){return true;}
        if(Exponent<1-Bias){Bits=Significand;}else{
            if(Significand==(1UL<<(MantissaBits+1))){Significand>>=1;Exponent++;}
            if(Exponent>Bias){return false;}
            Bits=(ulong)(Exponent+Bias)<<MantissaBits|(Significand&((1UL<<MantissaBits)-1));
        }
        if(IsNegative(Source)){Bits|=1UL<<(MantissaBits+ExponentBits);}
        return true;
    }
    internal static bool TrySquareRoot(ReadOnlySpan<ulong>Value,int FractionalBits,Span<ulong>Destination){
        Validate(Value,Value,Destination,FractionalBits,AllowWide:true);
        if(IsNegative(Value)){return false;}
        Span<ulong>Radicand=stackalloc ulong[Value.Length*2];
        ShiftLeft(Value,FractionalBits,Radicand);
        var Pairs=(BitLength(Radicand)+1)/2;
        var Words=(Pairs+4+63)/64;
        Span<ulong>Root=stackalloc ulong[Words];
        Span<ulong>Remainder=stackalloc ulong[Words];
        Span<ulong>Trial=stackalloc ulong[Words];
        Root.Clear();Remainder.Clear();
        for(var Pair=Pairs-1;Pair>=0;Pair--){
            ShiftSmall(Remainder,2);
            if(Bit(Radicand,Pair*2)){Remainder[0]|=1;}
            if(Bit(Radicand,Pair*2+1)){Remainder[0]|=2;}
            ShiftSmall(Root,1);
            Root.CopyTo(Trial);
            ShiftSmall(Trial,1);
            Trial[0]|=1;
            if(Compare(Remainder,Trial)>=0){
                SubtractUnsigned(Remainder,Trial);
                Increment(Root);
            }
        }
        Root.CopyTo(Trial);
        ShiftSmall(Trial,1);
        Increment(Trial);
        SubtractUnsigned(Trial,Remainder);
        var Comparison=Compare(Remainder,Trial);
        if((Comparison>0||(Comparison==0&&(Root[0]&1)!=0))&&!Increment(Root)){return false;}
        return TryCommit(Root,false,Destination);
    }
    private static bool TryCommit(ReadOnlySpan<ulong>Magnitude,bool Negative,Span<ulong>Destination){
        if(Magnitude.Length<Destination.Length){
            Magnitude.CopyTo(Destination);
            Destination[Magnitude.Length..].Clear();
            if(Negative){Negate(Destination);}
            return true;
        }
        for(var Index=Destination.Length;Index<Magnitude.Length;Index++){if(Magnitude[Index]!=0){return false;}}
        var Top=Magnitude[Destination.Length-1];
        if(Top>0x8000000000000000UL||(!Negative&&Top==0x8000000000000000UL)){return false;}
        if(Top==0x8000000000000000UL){
            for(var Index=0;Index<Destination.Length-1;Index++){if(Magnitude[Index]!=0){return false;}}
        }
        Magnitude[..Destination.Length].CopyTo(Destination);
        if(Negative){Negate(Destination);}
        return true;
    }
    private static void Validate(ReadOnlySpan<ulong>Left,ReadOnlySpan<ulong>Right,Span<ulong>Destination,int FractionalBits,bool AllowWide=false){
        int 選んだ値;
        if(AllowWide){
            選んだ値=16;
        }else{
            選んだ値=4;
        }
        var SupportedWidth=Left.Length>=1&&(Left.Length<=選んだ値||AllowWide&&Left.Length==WideBinaryInteger.WordCount);
        if(!SupportedWidth||Right.Length!=Left.Length||Destination.Length!=Left.Length){
            throw new ArgumentException("Fixed operands and output must have matching supported widths.");
        }
        if(FractionalBits<0||FractionalBits>=Left.Length*64){throw new ArgumentOutOfRangeException(nameof(FractionalBits));}
    }
    private static bool IsNegative(ReadOnlySpan<ulong>Value)=>(Value[^1]&0x8000000000000000UL)!=0;
    private static bool IsZero(ReadOnlySpan<ulong>Value){foreach(var Digit in Value){if(Digit!=0){return false;}}return true;}
    private static void Magnitude(ReadOnlySpan<ulong>Value,Span<ulong>Destination){Value.CopyTo(Destination);if(IsNegative(Value)){Negate(Destination);}}
    private static void Negate(Span<ulong>Value){
        ulong Carry=1;
        for(var Index=0;Index<Value.Length;Index++){
            var Sum=(UInt128)(~Value[Index])+Carry;
            Value[Index]=(ulong)Sum;
            Carry=(ulong)(Sum>>64);
        }
    }
    private static bool Increment(Span<ulong>Value){
        for(var Index=0;Index<Value.Length;Index++){Value[Index]++;if(Value[Index]!=0){return true;}}
        return false;
    }
    private static bool Bit(ReadOnlySpan<ulong>Value,int Index)=>Index>=0&&Index<Value.Length*64&&(Value[Index/64]&(1UL<<(Index%64)))!=0;
    private static bool AnyBelow(ReadOnlySpan<ulong>Value,int Bits){
        for(var Index=0;Index<Bits/64;Index++){if(Value[Index]!=0){return true;}}
        return Bits%64!=0&&(Value[Bits/64]&((1UL<<(Bits%64))-1))!=0;
    }
    private static int BitLength(ReadOnlySpan<ulong>Value){
        for(var Index=Value.Length-1;Index>=0;Index--){if(Value[Index]!=0){return Index*64+64-System.Numerics.BitOperations.LeadingZeroCount(Value[Index]);}}
        return 0;
    }
    private static int UsedWords(ReadOnlySpan<ulong>Value){
        var Count=Value.Length;
        while(Count>0&&Value[Count-1]==0){Count--;}
        return Count;
    }
    private static int Compare(ReadOnlySpan<ulong>Left,ReadOnlySpan<ulong>Right){
        for(var Index=Left.Length-1;Index>=0;Index--){var Result=Left[Index].CompareTo(Right[Index]);if(Result!=0){return Result;}}
        return 0;
    }
    private static void SubtractUnsigned(Span<ulong>Left,ReadOnlySpan<ulong>Right){
        ulong Borrow=0;
        for(var Index=0;Index<Left.Length;Index++){
            var Subtrahend=(UInt128)Right[Index]+Borrow;
            var Digit=Left[Index];
            Left[Index]=unchecked(Digit-(ulong)Subtrahend);
            if(Subtrahend>Digit){
                Borrow=1UL;
            }else{
                Borrow=0UL;
            }
        }
    }
    private static void ShiftSmall(Span<ulong>Value,int Shift){
        ulong Carry=0;
        for(var Index=0;Index<Value.Length;Index++){
            var Digit=Value[Index];
            Value[Index]=(Digit<<Shift)|Carry;
            Carry=Digit>>(64-Shift);
        }
    }
    private static void ShiftLeft(ReadOnlySpan<ulong>Value,int Shift,Span<ulong>Destination){
        Destination.Clear();
        var Words=Shift/64;
        var Bits=Shift%64;
        for(var Index=0;Index<Value.Length&&Index+Words<Destination.Length;Index++){
            Destination[Index+Words]|=Value[Index]<<Bits;
            if(Bits!=0&&Index+Words+1<Destination.Length){Destination[Index+Words+1]|=Value[Index]>>(64-Bits);}
        }
    }
    private static void ShiftRight(ReadOnlySpan<ulong>Value,int Shift,Span<ulong>Destination){
        Destination.Clear();
        var Words=Shift/64;
        var Bits=Shift%64;
        for(var Index=0;Index<Destination.Length&&Index+Words<Value.Length;Index++){
            Destination[Index]=Value[Index+Words]>>Bits;
            if(Bits!=0&&Index+Words+1<Value.Length){Destination[Index]|=Value[Index+Words+1]<<(64-Bits);}
        }
    }
}
