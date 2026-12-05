using System.Buffers.Binary;
using System.Numerics;
using System.Globalization;
using System.Text;
namespace AIGameEngine.Numerics;
public readonly struct LogicalScalar(Int128 Raw):IComparable<LogicalScalar>,IEquatable<LogicalScalar>,IFixedMathScalar<LogicalScalar>{
    public const int TotalBits=128;
    public const int FractionalBits=64;
    public const int SerializedSize=16;
    private static readonly UInt128 SignMagnitude=(UInt128)1<<127;
    public Int128 Raw{get;}=Raw;
    public static LogicalScalar Zero=>default;
    public static LogicalScalar One=>new((Int128)1<<FractionalBits);
    public static LogicalScalar MinValue=>new(Int128.MinValue);
    public static LogicalScalar MaxValue=>new(Int128.MaxValue);
    public bool IsZero=>this.Raw==0;
    public static LogicalScalar FromRaw(Int128 Raw)=>new(Raw);
    public static LogicalScalar FromInt64(long Value)=>new((Int128)Value<<FractionalBits);
    public static LogicalScalar FromRatio(long Numerator,long Denominator)=>FromInt64(Numerator)/FromInt64(Denominator);
    public static bool TryMultiplyInteger(LogicalScalar Value,long Factor,out LogicalScalar Result)=>TryMultiply(Value,FromInt64(Factor),out Result);
    static int IFixedMathScalar<LogicalScalar>.FractionalPrecision=>FractionalBits;
    static bool IFixedMathScalar<LogicalScalar>.TryDivideInteger(LogicalScalar Value,long Divisor,out LogicalScalar Result)=>TryDivide(Value,FromInt64(Divisor),out Result);
    public static LogicalScalar FromSingle(float Value){
        if(TryFromSingle(Value,out var Result)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static bool TryFromSingle(float Value,out LogicalScalar Result){
        Result=default;
        var Bits=BitConverter.SingleToUInt32Bits(Value);
        var Exponent=(int)((Bits>>23)&0xff);
        var Fraction=Bits&0x7fffff;
        if(Exponent==0xff){return false;}
        if(Exponent==0&&Fraction==0){return true;}
        uint 選んだ値;
        if(Exponent==0){
            選んだ値=Fraction;
        }else{
            選んだ値=Fraction|0x800000;
        }
        var Significand=(UInt128)選んだ値;
        int Shift;
        if(Exponent==0){
            Shift=-85;
        }else{
            Shift=Exponent-86;
        }
        UInt128 Magnitude;
        if(Shift>=0){
            if(Shift>=128||Significand>(UInt128.MaxValue>>Shift)){return false;}
            Magnitude=Significand<<Shift;
        }else{
            Magnitude=RoundRightToEven(Significand,-Shift);
        }
        return TryCreateSigned(Magnitude,(Bits&0x80000000)!=0,out Result);
    }
    public bool TryToSingle(out float Value){
        Value=MathF.ScaleB((float)this.Raw,-FractionalBits);
        return float.IsFinite(Value);
    }
    public static LogicalScalar ParseInvariant(string Text){
        if(TryParseInvariant(Text,out var Result)){
            return Result;
        }else{
            throw new FormatException();
        }
    }
    public static bool TryParseInvariant(string?Text,out LogicalScalar Result){
        Result=default;
        if(string.IsNullOrWhiteSpace(Text)){return false;}
        var Source=Text.AsSpan().Trim();
        var Negative=false;
        if(Source[0]is'+'or'-'){
            Negative=Source[0]=='-';
            Source=Source[1..];
        }
        if(Source.IsEmpty){return false;}
        var Dot=Source.IndexOf('.');
        if(Dot>=0&&Source[(Dot+1)..].IndexOf('.')>=0){return false;}
        ReadOnlySpan<char>IntegerPart;
        if(Dot<0){
            IntegerPart=Source;
        }else{
            IntegerPart=Source[..Dot];
        }
        ReadOnlySpan<char>FractionPart;
        if(Dot<0){
            FractionPart=ReadOnlySpan<char>.Empty;
        }else{
            FractionPart=Source[(Dot+1)..];
        }
        if(IntegerPart.IsEmpty&&FractionPart.IsEmpty){return false;}
        UInt128 IntegerMagnitude=0;
        var MaximumIntegerMagnitude=(UInt128)1<<63;
        foreach(var Character in IntegerPart){
            if(Character<'0'||Character>'9'){return false;}
            var Digit=(uint)(Character-'0');
            if(IntegerMagnitude>(MaximumIntegerMagnitude-Digit)/10){return false;}
            IntegerMagnitude=IntegerMagnitude*10+Digit;
        }
        if(FractionPart.Length>4096){return false;}
        scoped Span<byte>Digits;
        if(FractionPart.Length<=256){
            Digits=stackalloc byte[FractionPart.Length];
        }else{
            Digits=new byte[FractionPart.Length];
        }
        for(var Index=0;Index<FractionPart.Length;Index++){
            var Character=FractionPart[Index];
            if(Character<'0'||Character>'9'){return false;}
            Digits[Index]=(byte)(Character-'0');
        }
        ulong FractionRaw=0;
        for(var Bit=0;Bit<64;Bit++){
            var Carry=MultiplyDecimalByTwo(Digits);
            FractionRaw=(FractionRaw<<1)|(uint)Carry;
        }
        var RoundBit=MultiplyDecimalByTwo(Digits);
        var HasRemainder=false;
        foreach(var Digit in Digits){HasRemainder|=Digit!=0;}
        UInt128 Magnitude=(IntegerMagnitude<<64)|FractionRaw;
        if(RoundBit!=0&&(HasRemainder||(Magnitude&1)!=0)){
            if(Magnitude==UInt128.MaxValue){return false;}
            Magnitude++;
        }
        return TryCreateSigned(Magnitude,Negative,out Result);
    }
    public override string ToString()=>this.ToStringInvariant();
    /// <summary>内部の Q64.64 配置に依存しない数値保存。旧16バイト形式とは別形式。</summary>
    public byte[]ToCanonicalBytes(){
        Span<byte>RawBytes=stackalloc byte[SerializedSize];
        this.WriteLittleEndian(RawBytes);
        return NumericValueCodec.WriteFixed(RawBytes,FractionalBits);
    }
    public static bool TryReadCanonical(ReadOnlySpan<byte>Source,out LogicalScalar Result){
        Result=default;
        Span<byte>RawBytes=stackalloc byte[SerializedSize];
        return NumericValueCodec.TryReadFixed(Source,FractionalBits,RawBytes)&&TryReadLittleEndian(RawBytes,out Result);
    }
    public string ToStringInvariant(){
        var Negative=this.Raw<0;
        var Magnitude=GetMagnitude(this.Raw);
        var IntegerPart=(ulong)(Magnitude>>64);
        var Fraction=(ulong)Magnitude;
        if(Fraction==0){string 選んだ値2;
        if(Negative){
            選んだ値2="-";
        }else{
            選んだ値2=string.Empty;
        }
        return string.Concat(選んだ値2,IntegerPart.ToString(CultureInfo.InvariantCulture));}
        Span<char>FractionDigits=stackalloc char[64];
        var Count=0;
        while(Fraction!=0){
            var Scaled=(UInt128)Fraction*10;
            FractionDigits[Count++]=(char)('0'+(uint)(Scaled>>64));
            Fraction=(ulong)Scaled;
        }
        int 選んだ値3;
        if(Negative){
            選んだ値3=1;
        }else{
            選んだ値3=0;
        }
        var Builder=new StringBuilder(選んだ値3+20+1+Count);
        if(Negative){Builder.Append('-');}
        Builder.Append(IntegerPart.ToString(CultureInfo.InvariantCulture));
        Builder.Append('.');
        Builder.Append(FractionDigits[..Count]);
        return Builder.ToString();
    }
    public void WriteLittleEndian(Span<byte>Destination){
        if(Destination.Length<SerializedSize){throw new ArgumentException("LogicalScalar requires sixteen bytes.",nameof(Destination));}
        var Bits=unchecked((UInt128)this.Raw);
        BinaryPrimitives.WriteUInt64LittleEndian(Destination,(ulong)Bits);
        BinaryPrimitives.WriteUInt64LittleEndian(Destination[8..],(ulong)(Bits>>64));
    }
    public static bool TryReadLittleEndian(ReadOnlySpan<byte>Source,out LogicalScalar Result){
        Result=default;
        if(Source.Length!=SerializedSize){return false;}
        var Bits=(UInt128)BinaryPrimitives.ReadUInt64LittleEndian(Source)|(UInt128)BinaryPrimitives.ReadUInt64LittleEndian(Source[8..])<<64;
        Result=new LogicalScalar(unchecked((Int128)Bits));
        return true;
    }
    public bool TryToScaledInt64(int TargetFractionalBits,out long RawValue){
        RawValue=0;
        if(TargetFractionalBits is<0 or>127){return false;}
        var Negative=this.Raw<0;
        var Magnitude=GetMagnitude(this.Raw);
        if(TargetFractionalBits>=FractionalBits){
            var Shift=TargetFractionalBits-FractionalBits;
            if(Shift>=128||Magnitude>(UInt128.MaxValue>>Shift)){return false;}
            Magnitude<<=Shift;
        }else{
            Magnitude=RoundRightToEven(Magnitude,FractionalBits-TargetFractionalBits);
        }
        UInt128 Maximum;
        if(Negative){
            Maximum=(UInt128)long.MaxValue+1;
        }else{
            Maximum=(UInt128)long.MaxValue;
        }
        if(Magnitude>Maximum){return false;}
        if(Negative){
            if(Magnitude==(UInt128)long.MaxValue+1){
                RawValue=long.MinValue;
            }else{
                RawValue=-(long)Magnitude;
            }
        }else{
            RawValue=(long)Magnitude;
        }
        return true;
    }
    public static bool TryFromScaledInt64(long RawValue,int SourceFractionalBits,out LogicalScalar Result){
        Result=default;
        if(SourceFractionalBits is<0 or>127){return false;}
        var Negative=RawValue<0;
        UInt128 Magnitude;
        if(RawValue==long.MinValue){
            Magnitude=(UInt128)long.MaxValue+1;
        }else{
            Magnitude=(UInt128)Math.Abs(RawValue);
        }
        if(SourceFractionalBits<=FractionalBits){
            var Shift=FractionalBits-SourceFractionalBits;
            if(Shift>=128||Magnitude>(UInt128.MaxValue>>Shift)){return false;}
            Magnitude<<=Shift;
        }else{
            Magnitude=RoundRightToEven(Magnitude,SourceFractionalBits-FractionalBits);
        }
        return TryCreateSigned(Magnitude,Negative,out Result);
    }
    public static bool TryAdd(LogicalScalar Left,LogicalScalar Right,out LogicalScalar Result){
        if((Right.Raw>0&&Left.Raw>Int128.MaxValue-Right.Raw)||(Right.Raw<0&&Left.Raw<Int128.MinValue-Right.Raw)){Result=default;return false;}
        Result=new LogicalScalar(Left.Raw+Right.Raw);
        return true;
    }
    public static bool TrySubtract(LogicalScalar Left,LogicalScalar Right,out LogicalScalar Result){
        if((Right.Raw<0&&Left.Raw>Int128.MaxValue+Right.Raw)||(Right.Raw>0&&Left.Raw<Int128.MinValue+Right.Raw)){Result=default;return false;}
        Result=new LogicalScalar(Left.Raw-Right.Raw);
        return true;
    }
    public static bool TryMultiply(LogicalScalar Left,LogicalScalar Right,out LogicalScalar Result){
        if(Left.IsZero||Right.IsZero){Result=Zero;return true;}
        if(Left==One){Result=Right;return true;}
        if(Right==One){Result=Left;return true;}
        var Product=MultiplyUnsigned(GetMagnitude(Left.Raw),GetMagnitude(Right.Raw));
        if(Product.L3!=0){Result=default;return false;}
        var Low=Product.L1;
        var High=Product.L2;
        if(Product.L0>0x8000000000000000UL||(Product.L0==0x8000000000000000UL&&(Low&1)!=0)){
            Low++;
            if(Low==0){High++;if(High==0){Result=default;return false;}}
        }
        var Magnitude=(UInt128)High<<64|Low;
        return TryCreateSigned(Magnitude,(Left.Raw<0)^(Right.Raw<0),out Result);
    }
    public static bool TryDivide(LogicalScalar Left,LogicalScalar Right,out LogicalScalar Result){
        Result=default;
        if(Right.Raw==0){return false;}
        if(Left.Raw==0){return true;}
        if(Right==One){Result=Left;return true;}
        if(!TryDivideScaled(GetMagnitude(Left.Raw),GetMagnitude(Right.Raw),out var Quotient,out var Remainder)){return false;}
        var Complement=GetMagnitude(Right.Raw)-Remainder;
        if(Remainder>Complement||(Remainder==Complement&&(Quotient&1)!=0)){
            if(Quotient==UInt128.MaxValue){return false;}
            Quotient++;
        }
        return TryCreateSigned(Quotient,(Left.Raw<0)^(Right.Raw<0),out Result);
    }
    public static bool TrySquareRoot(LogicalScalar Value,out LogicalScalar Result){
        Result=default;
        if(Value.Raw<0){return false;}
        if(Value.Raw==0){return true;}
        var Magnitude=(UInt128)Value.Raw;
        var Radicand=new UInt256(0,(ulong)Magnitude,(ulong)(Magnitude>>64),0);
        // 偶数ビットだけ移動し、上位63～64ビットを使って64ビット除算で根を絞る。
        // 整数ニュートン反復は切り捨て平方根を下回らない。上位桁で切り捨てた分を1足して補い、
        // 元の平方根の上限から、残りの桁を求める。
        var Shift=((int)UInt128.LeadingZeroCount(Magnitude)-64)&~1;
        UInt128 選んだ値4;
        if(Shift>=0){
            選んだ値4=Magnitude<<Shift;
        }else{
            選んだ値4=Magnitude>>-Shift;
        }
        var Prefix=(ulong)選んだ値4;
        ulong Estimate=1UL<<32;
        for(int Iteration=0;Iteration<4;Iteration++){
            Estimate=(Estimate+Prefix/Estimate)>>1;
        }
        var Root=(UInt128)(Estimate+1)<<(32-Shift/2);
        while(true){
            TryDivideScaled(Magnitude,Root,out var Quotient,out _);
            var Next=(Root+Quotient)>>1;
            if(Next>=Root){break;}
            Root=Next;
        }
        return TryRoundSquareRoot(Radicand,Root,out Result);
    }
    internal static bool TrySquareRootBinarySearch(LogicalScalar Value,out LogicalScalar Result){
        Result=default;
        if(Value.Raw<0){return false;}
        if(Value.Raw==0){return true;}
        var Magnitude=(UInt128)Value.Raw;
        var Radicand=new UInt256(0,(ulong)Magnitude,(ulong)(Magnitude>>64),0);
        UInt128 Low=0;
        UInt128 High=(UInt128)1<<96;
        while(Low+1<High){
            var Middle=Low+((High-Low)>>1);
            if(MultiplyUnsignedLimbwise(Middle,Middle).CompareTo(Radicand)<=0){Low=Middle;}else{High=Middle;}
        }
        return TryRoundSquareRoot(Radicand,Low,out Result);
    }
    private static bool TryRoundSquareRoot(UInt256 Radicand,UInt128 Low,out LogicalScalar Result){
        Result=default;
        var Remainder256=UInt256.Subtract(Radicand,MultiplyUnsigned(Low,Low));
        if(Remainder256.L2!=0||Remainder256.L3!=0){return false;}
        var Remainder=(UInt128)Remainder256.L1<<64|Remainder256.L0;
        var Gap=(Low<<1)+1;
        var Complement=Gap-Remainder;
        if(Remainder>Complement||(Remainder==Complement&&(Low&1)!=0)){Low++;}
        return TryCreateSigned(Low,false,out Result);
    }
    public int CompareTo(LogicalScalar Other)=>this.Raw.CompareTo(Other.Raw);
    public bool Equals(LogicalScalar Other)=>this.Raw==Other.Raw;
    public override bool Equals(object?Object)=>Object is LogicalScalar Other&&this.Equals(Other);
    public override int GetHashCode()=>this.Raw.GetHashCode();
    public static LogicalScalar operator+(LogicalScalar Left,LogicalScalar Right){
        if(TryAdd(Left,Right,out var Result)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static LogicalScalar operator-(LogicalScalar Left,LogicalScalar Right){
        if(TrySubtract(Left,Right,out var Result)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static LogicalScalar operator-(LogicalScalar Value){
        if(Value.Raw==Int128.MinValue){
            throw new OverflowException();
        }else{
            return new LogicalScalar(-Value.Raw);
        }
    }
    public static LogicalScalar operator*(LogicalScalar Left,LogicalScalar Right){
        if(TryMultiply(Left,Right,out var Result)){
            return Result;
        }else{
            throw new OverflowException();
        }
    }
    public static LogicalScalar operator/(LogicalScalar Left,LogicalScalar Right){
        if(TryDivide(Left,Right,out var Result)){
            return Result;
        }else if(Right.IsZero){
            throw new DivideByZeroException();
        }else{
            throw new OverflowException();
        }
    }
    public static LogicalScalar operator%(LogicalScalar Left,LogicalScalar Right){
        if(Right.Raw==-1){
            return Zero;
        }else{
            return new(Left.Raw%Right.Raw);
        }
    }
    public static implicit operator LogicalScalar(int Value)=>FromInt64(Value);
    public static implicit operator LogicalScalar(long Value)=>FromInt64(Value);
    public static implicit operator LogicalScalar(float Value)=>FromSingle(Value);
    public static bool operator==(LogicalScalar Left,LogicalScalar Right)=>Left.Raw==Right.Raw;
    public static bool operator!=(LogicalScalar Left,LogicalScalar Right)=>Left.Raw!=Right.Raw;
    public static bool operator<(LogicalScalar Left,LogicalScalar Right)=>Left.Raw<Right.Raw;
    public static bool operator>(LogicalScalar Left,LogicalScalar Right)=>Left.Raw>Right.Raw;
    public static bool operator<=(LogicalScalar Left,LogicalScalar Right)=>Left.Raw<=Right.Raw;
    public static bool operator>=(LogicalScalar Left,LogicalScalar Right)=>Left.Raw>=Right.Raw;
    private static int MultiplyDecimalByTwo(Span<byte>Digits){
        var Carry=0;
        for(var Index=Digits.Length-1;Index>=0;Index--){
            var Value=Digits[Index]*2+Carry;
            Digits[Index]=(byte)(Value%10);
            Carry=Value/10;
        }
        return Carry;
    }
    private static UInt128 RoundRightToEven(UInt128 Value,int Shift){
        if(Shift<=0){return Value;}
        if(Shift>128){return 0;}
        if(Shift==128){
            var Half=(UInt128)1<<127;
            if(Value>Half){
                return 1u;
            }else{
                return 0u;
            }
        }
        var Quotient=Value>>Shift;
        var Mask=((UInt128)1<<Shift)-1;
        var Remainder=Value&Mask;
        var HalfValue=(UInt128)1<<(Shift-1);
        if(Remainder>HalfValue||(Remainder==HalfValue&&(Quotient&1)!=0)){Quotient++;}
        return Quotient;
    }
    private static UInt128 GetMagnitude(Int128 Value){
        if(Value<0){
            return unchecked((UInt128)(-(Value+1)))+1;
        }else{
            return(UInt128)Value;
        }
    }
    private static bool TryCreateSigned(UInt128 Magnitude,bool Negative,out LogicalScalar Result){
        Result=default;
        if(Negative){
            if(Magnitude>SignMagnitude){return false;}
            if(Magnitude==SignMagnitude){
                Result=new LogicalScalar(Int128.MinValue);
            }else{
                Result=new LogicalScalar(-(Int128)Magnitude);
            }
            return true;
        }
        if(Magnitude>(UInt128)Int128.MaxValue){return false;}
        Result=new LogicalScalar((Int128)Magnitude);
        return true;
    }
    /// <summary>
    /// 切り捨てた (<paramref name="NumeratorMagnitude"/> · 2^64) / <paramref name="Denominator"/> とその余りを求める。商が
    /// 128ビットを超える場合は false。64ビット桁単位の筆算（Knuth のアルゴリズム D）を使う。整数除算の答えは一意なので、192回のシフト・減算を行う
    /// <see cref="TryDivideScaledBitwise"/> と完全に同じ結果を、より少ない処理で求められる。
    /// </summary>
    internal static bool TryDivideScaled(UInt128 NumeratorMagnitude,UInt128 Denominator,out UInt128 Quotient,out UInt128 Remainder){
        var NumeratorHigh=(ulong)(NumeratorMagnitude>>64);
        var NumeratorLow=(ulong)NumeratorMagnitude;
        if(NumeratorHigh==0){
            // シフトした被除数が128ビットに収まるとき、商と余りを1回の除算で求められる。
            (Quotient,Remainder)=UInt128.DivRem(NumeratorMagnitude<<64,Denominator);
            return true;
        }
        var DenominatorHigh=(ulong)(Denominator>>64);
        var DenominatorLow=(ulong)Denominator;
        if(DenominatorLow==0&&DenominatorHigh!=0){
            // 分母が整数なら、被除数をシフトせずに除算できる。丸め用の余りだけを元の桁に戻す。
            (Quotient,Remainder)=UInt128.DivRem(NumeratorMagnitude,DenominatorHigh);
            Remainder<<=64;
            return true;
        }
        if(DenominatorHigh==0){
            if(BitOperations.IsPow2(DenominatorLow)){
                Remainder=0;
                var ShiftToQuotient=64-BitOperations.TrailingZeroCount(DenominatorLow);
                if((NumeratorMagnitude>>(128-ShiftToQuotient))!=0){Quotient=0;return false;}
                Quotient=NumeratorMagnitude<<ShiftToQuotient;
                return true;
            }
            // 除数が1桁の場合、最上位の桁が除数以上なら商は128ビットを超える。
            var Divisor=DenominatorLow;
            if(NumeratorHigh>=Divisor){
                Quotient=0;
                Remainder=0;
                return false;
            }
            var First=((UInt128)NumeratorHigh<<64)|NumeratorLow;
            var FirstQuotient=First/Divisor;
            var Second=(First-FirstQuotient*Divisor)<<64;
            var SecondQuotient=Second/Divisor;
            Quotient=(FirstQuotient<<64)|SecondQuotient;
            Remainder=Second-SecondQuotient*Divisor;
            return true;
        }
        // 除数が2桁の場合、商は被除数の絶対値より小さいため、必ず収まる。
        var Shift=BitOperations.LeadingZeroCount(DenominatorHigh);
        var Normalized=Denominator<<Shift;
        var DivisorHigh=(ulong)(Normalized>>64);
        var DivisorLow=(ulong)Normalized;
        Span<ulong>Digits=stackalloc ulong[4];
        Digits[0]=0;
        Digits[1]=NumeratorLow<<Shift;
        if(Shift==0){
            Digits[2]=NumeratorHigh;
        }else{
            Digits[2]=(NumeratorHigh<<Shift)|(NumeratorLow>>(64-Shift));
        }
        if(Shift==0){
            Digits[3]=0;
        }else{
            Digits[3]=NumeratorHigh>>(64-Shift);
        }
        Quotient=0;
        for(var Index=1;Index>=0;Index--){
            var Top=((UInt128)Digits[Index+2]<<64)|Digits[Index+1];
            var Estimate=Top/DivisorHigh;
            var EstimateRemainder=Top-Estimate*DivisorHigh;
            while(Estimate>>64!=0||Estimate*DivisorLow>((EstimateRemainder<<64)|Digits[Index])){
                Estimate--;
                EstimateRemainder+=DivisorHigh;
                if(EstimateRemainder>>64!=0){break;}
            }
            var Digit=(ulong)Estimate;
            var LowProduct=(UInt128)Digit*DivisorLow;
            var HighProduct=(UInt128)Digit*DivisorHigh+(LowProduct>>64);
            var Borrow=SubtractBorrow(ref Digits[Index],(ulong)LowProduct,0);
            Borrow=SubtractBorrow(ref Digits[Index+1],(ulong)HighProduct,Borrow);
            Borrow=SubtractBorrow(ref Digits[Index+2],(ulong)(HighProduct>>64),Borrow);
            if(Borrow!=0){
                Digit--;
                var Carry=AddCarry(ref Digits[Index],DivisorLow,0);
                Carry=AddCarry(ref Digits[Index+1],DivisorHigh,Carry);
                Digits[Index+2]=unchecked(Digits[Index+2]+Carry);
            }
            Quotient|=(UInt128)Digit<<(64*Index);
        }
        Remainder=(((UInt128)Digits[1]<<64)|Digits[0])>>Shift;
        return true;
    }
    private static ulong SubtractBorrow(ref ulong Target,ulong Value,ulong Borrow){
        var Difference=unchecked(Target-Value);
        ulong Next;
        if(Target<Value){
            Next=1UL;
        }else{
            Next=0UL;
        }
        var Result=unchecked(Difference-Borrow);
        if(Difference<Borrow){Next=1;}
        Target=Result;
        return Next;
    }
    private static ulong AddCarry(ref ulong Target,ulong Value,ulong Carry){
        var Sum=unchecked(Target+Value);
        ulong Next;
        if(Sum<Target){
            Next=1UL;
        }else{
            Next=0UL;
        }
        var Result=unchecked(Sum+Carry);
        if(Result<Sum){Next=1;}
        Target=Result;
        return Next;
    }
    /// <summary><see cref="TryDivideScaled"/> の参照実装として残している、元のシフト・減算除算。</summary>
    internal static bool TryDivideScaledBitwise(UInt128 NumeratorMagnitude,UInt128 Denominator,out UInt128 Quotient,out UInt128 Remainder){
        Quotient=0;
        Remainder=0;
        var Overflow=false;
        for(var Bit=191;Bit>=0;Bit--){
            var High=(Remainder&SignMagnitude)!=0;
            Remainder=(Remainder<<1)|NumeratorBit(NumeratorMagnitude,Bit);
            if(!High&&Remainder<Denominator){continue;}
            Remainder=unchecked(Remainder-Denominator);
            if(Bit>=128){Overflow=true;}else{Quotient|=(UInt128)1<<Bit;}
        }
        return!Overflow;
    }
    private static UInt128 NumeratorBit(UInt128 Magnitude,int Bit){
        var SourceBit=Bit-64;
        if(SourceBit is>=0 and<128){
            return(Magnitude>>SourceBit)&1;
        }else{
            return 0;
        }
    }
    /// <summary>64×64ビットの部分積4つから得る256ビット全体の積。<see cref="MultiplyUnsignedLimbwise"/> はこの実装を基準にする。</summary>
    internal static(ulong L0,ulong L1,ulong L2,ulong L3)MultiplyUnsignedLimbs(UInt128 Left,UInt128 Right){
        var Product=MultiplyUnsigned(Left,Right);
        return(Product.L0,Product.L1,Product.L2,Product.L3);
    }
    internal static(ulong L0,ulong L1,ulong L2,ulong L3)MultiplyUnsignedLimbwiseLimbs(UInt128 Left,UInt128 Right){
        var Product=MultiplyUnsignedLimbwise(Left,Right);
        return(Product.L0,Product.L1,Product.L2,Product.L3);
    }
    private static UInt256 MultiplyUnsigned(UInt128 Left,UInt128 Right){
        var LeftLow=(ulong)Left;
        var LeftHigh=(ulong)(Left>>64);
        var RightLow=(ulong)Right;
        var RightHigh=(ulong)(Right>>64);
        var LowLow=(UInt128)LeftLow*RightLow;
        if((LeftHigh|RightHigh)==0){return new UInt256((ulong)LowLow,(ulong)(LowLow>>64),0,0);}
        var LowHigh=(UInt128)LeftLow*RightHigh;
        var HighLow=(UInt128)LeftHigh*RightLow;
        var Middle=(LowLow>>64)+(ulong)LowHigh+(ulong)HighLow;
        // 上位半分は積を2^128で割った値で、必ず128ビットに収まる。
        var High=(Middle>>64)+(LowHigh>>64)+(HighLow>>64)+(UInt128)LeftHigh*RightHigh;
        return new UInt256((ulong)LowLow,(ulong)Middle,(ulong)High,(ulong)(High>>64));
    }
    private static UInt256 MultiplyUnsignedLimbwise(UInt128 Left,UInt128 Right){
        Span<ulong>Limbs=stackalloc ulong[4];
        var LeftLow=(ulong)Left;
        var LeftHigh=(ulong)(Left>>64);
        var RightLow=(ulong)Right;
        var RightHigh=(ulong)(Right>>64);
        AddProduct(Limbs,0,LeftLow,RightLow);
        AddProduct(Limbs,1,LeftLow,RightHigh);
        AddProduct(Limbs,1,LeftHigh,RightLow);
        AddProduct(Limbs,2,LeftHigh,RightHigh);
        return new UInt256(Limbs[0],Limbs[1],Limbs[2],Limbs[3]);
    }
    private static void AddProduct(Span<ulong>Limbs,int Index,ulong Left,ulong Right){
        var Product=(UInt128)Left*Right;
        var Sum=(UInt128)Limbs[Index]+(ulong)Product;
        Limbs[Index]=(ulong)Sum;
        var Carry=(Sum>>64)+(Product>>64);
        Index++;
        while(Carry!=0&&Index<Limbs.Length){
            Sum=(UInt128)Limbs[Index]+(ulong)Carry;
            Limbs[Index]=(ulong)Sum;
            Carry=(Carry>>64)+(Sum>>64);
            Index++;
        }
    }
    private readonly record struct UInt256(ulong L0,ulong L1,ulong L2,ulong L3):IComparable<UInt256>{
        public int CompareTo(UInt256 Other){
            var Comparison=this.L3.CompareTo(Other.L3);
            if(Comparison!=0){return Comparison;}
            Comparison=this.L2.CompareTo(Other.L2);
            if(Comparison!=0){return Comparison;}
            Comparison=this.L1.CompareTo(Other.L1);
            if(Comparison!=0){
                return Comparison;
            }else{
                return this.L0.CompareTo(Other.L0);
            }
        }
        public static UInt256 Subtract(UInt256 Left,UInt256 Right){
            var Borrow=0u;
            var L0=SubtractLimb(Left.L0,Right.L0,ref Borrow);
            var L1=SubtractLimb(Left.L1,Right.L1,ref Borrow);
            var L2=SubtractLimb(Left.L2,Right.L2,ref Borrow);
            var L3=SubtractLimb(Left.L3,Right.L3,ref Borrow);
            return new UInt256(L0,L1,L2,L3);
        }
        private static ulong SubtractLimb(ulong Left,ulong Right,ref uint Borrow){
            var Subtrahend=(UInt128)Right+Borrow;
            int 選んだ値5;
            if((UInt128)Left<Subtrahend){
                選んだ値5=1;
            }else{
                選んだ値5=0;
            }
            Borrow=(uint)選んだ値5;
            return unchecked((ulong)((UInt128)Left-Subtrahend));
        }
    }
}
