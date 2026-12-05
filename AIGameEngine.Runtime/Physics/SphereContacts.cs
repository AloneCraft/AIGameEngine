using AIGameEngine.Numerics;
using Fixed128=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q64_64>;
using Fixed192=AIGameEngine.Numerics.FixedScalar<AIGameEngine.Numerics.Q96_96>;
namespace AIGameEngine.Runtime.Physics;
public enum SphereContactStatus:byte{
    Separated,
    Touching,
    Overlapping,
    InvalidGeometry,
    OutOfRange,
    InsufficientPrecision,
}
public enum SphereContactArithmetic:byte{Storage,WideFixed,WideBinary,LocalQ64_64}
public enum FixedSphereContactPrecision:byte{Q64_64,Q96_96}
public enum SphereContactPrecisionReason:byte{
    StorageProfile,
    StorageNeedsWiderArithmetic,
    ExactLocalGeometry,
    LocalGeometryNotExact,
    LocalResultUncertain,
    RetainedHighPrecision,
    ReturnedToLocalPrecision,
}
internal readonly record struct SphereContactPrecisionTransition(ulong Tick,ulong PairId,
    FixedSphereContactPrecision From,FixedSphereContactPrecision To,SphereContactPrecisionReason Reason);
/// <summary>異なる保存型の球に対し、共通の固定小数点作業精度を選ぶ。</summary>
public static class FixedSphereContact{
    internal readonly record struct Pair(
        Space<Fixed192>.Position Origin,Physics<Fixed192>.SphereCollider First,
        Space<Fixed192>.Position SecondCenter,Physics<Fixed192>.SphereCollider Second);
    internal readonly record struct LocalPair(
        Physics<Fixed128>.SphereCollider First,Space<Fixed128>.Position SecondCenter,Physics<Fixed128>.SphereCollider Second);
    /// <summary>通常の判定は Q64.64 で試し、厳密な変換ができない場合や境界付近は Q96.96 で再評価する。</summary>
    public static SphereContactStatus Evaluate<TFirst,TSecond,TFirstEncoding,TSecondEncoding>(
        in Space<TFirst>.Position FirstCenter,in Physics<TFirst>.SphereCollider First,
        in Space<TSecond>.Position SecondCenter,in Physics<TSecond>.SphereCollider Second,
        out Physics<Fixed192>.Contact Contact,out FixedSphereContactPrecision Precision,out SphereContactArithmetic Arithmetic)
        where TFirst:unmanaged where TSecond:unmanaged
        where TFirstEncoding:struct,ICoordinateEncoding<TFirst>
        where TSecondEncoding:struct,ICoordinateEncoding<TSecond>{
        Contact=default;
        Precision=FixedSphereContactPrecision.Q96_96;
        Arithmetic=SphereContactArithmetic.Storage;
        var FirstStatus=Physics<Fixed192>.ConvertSphere<TFirst,TFirstEncoding,Fixed192>(FirstCenter,First,out var A,out var RadiusA);
        var SecondStatus=Physics<Fixed192>.ConvertSphere<TSecond,TSecondEncoding,Fixed192>(SecondCenter,Second,out var B,out var RadiusB);
        var Conversion=(CoordinateConversionStatus)Math.Max((int)FirstStatus,(int)SecondStatus);
        if(Conversion!=CoordinateConversionStatus.Exact){return Physics<Fixed192>.FromConversionFailure(Conversion);}
        return Evaluate(new(A,new(RadiusA),B,new(RadiusB)),out Contact,out Precision,out Arithmetic,out _);
    }
    internal static SphereContactStatus Evaluate(in Pair Geometry,
        out Physics<Fixed192>.Contact Contact,out FixedSphereContactPrecision Precision,out SphereContactArithmetic Arithmetic,
        out SphereContactPrecisionReason Reason){
        Precision=FixedSphereContactPrecision.Q96_96;
        Arithmetic=SphereContactArithmetic.Storage;
        if(TryPrepareLocal(Geometry,out var Local)){
            if(TryEvaluateLocal(Geometry.Origin,Local,out Contact,out var Status)){
                Precision=FixedSphereContactPrecision.Q64_64;
                Reason=SphereContactPrecisionReason.ExactLocalGeometry;
                return Status;
            }
            Reason=SphereContactPrecisionReason.LocalResultUncertain;
        }else{
            Reason=SphereContactPrecisionReason.LocalGeometryNotExact;
        }
        return EvaluateWide(Geometry,out Contact,out Arithmetic);
    }
    internal static bool TryPrepareLocal(in Pair Geometry,out LocalPair Local){
        Local=default;
        // 広域の原点を先に切り離し、球の相対位置だけを狭い作業精度に変換する。
        if(Space<Fixed192>.TryRelativeTo<Fixed192>(Geometry.SecondCenter,Geometry.Origin,out var Delta)
            &&Delta.R.TryConvertExactly<Q64_64>(out var R)&&Delta.U.TryConvertExactly<Q64_64>(out var U)
            &&Delta.F.TryConvertExactly<Q64_64>(out var F)&&Geometry.First.Radius.TryConvertExactly<Q64_64>(out var FirstRadius)
            &&Geometry.Second.Radius.TryConvertExactly<Q64_64>(out var SecondRadius)){
            Local=new(new(FirstRadius),new(R,U,F),new(SecondRadius));
            return true;
        }
        return false;
    }
    internal static bool TryEvaluateLocal(in Space<Fixed192>.Position Origin,in LocalPair Local,
        out Physics<Fixed192>.Contact Contact,out SphereContactStatus Status){
        Contact=default;
        Status=Physics<Fixed128>.EvaluateSpheres<Fixed128>(default,Local.First,Local.SecondCenter,Local.Second,
            out var Candidate,out var Arithmetic,AllowWide:false);
        return Arithmetic==SphereContactArithmetic.Storage
            &&(Status is SphereContactStatus.Separated or SphereContactStatus.InvalidGeometry
                ||(Status is SphereContactStatus.Touching or SphereContactStatus.Overlapping&&TryRestoreContact(Origin,Candidate,out Contact)));
    }
    internal static SphereContactStatus EvaluateWide(in Pair Geometry,out Physics<Fixed192>.Contact Contact,out SphereContactArithmetic Arithmetic)=>
        Physics<Fixed192>.EvaluateSpheres<Fixed192>(Geometry.Origin,Geometry.First,Geometry.SecondCenter,Geometry.Second,out Contact,out Arithmetic);
    private static bool TryRestoreContact(in Space<Fixed192>.Position Origin,in Physics<Fixed128>.Contact Contact,
        out Physics<Fixed192>.Contact Wide){
        Wide=default;
        if(!Contact.Point.R.TryConvertExactly<Q96_96>(out var Dr)||!Fixed192.TryAdd(Origin.R,Dr,out var R)
            ||!Contact.Point.U.TryConvertExactly<Q96_96>(out var Du)||!Fixed192.TryAdd(Origin.U,Du,out var U)
            ||!Contact.Point.F.TryConvertExactly<Q96_96>(out var Df)||!Fixed192.TryAdd(Origin.F,Df,out var F)
            ||!Contact.Normal.R.TryConvertExactly<Q96_96>(out var Nr)||!Contact.Normal.U.TryConvertExactly<Q96_96>(out var Nu)
            ||!Contact.Normal.F.TryConvertExactly<Q96_96>(out var Nf)||!Contact.Penetration.TryConvertExactly<Q96_96>(out var Depth)){
            return false;
        }
        Wide=new(new(R,U,F),new(Nr,Nu,Nf),Depth);
        return true;
    }
}
public static partial class Physics<T>where T:unmanaged{
    public readonly record struct SphereCollider(T Radius);
    /// <summary>接触面の中点と、第1球から第2球を向く法線。</summary>
    public readonly record struct Contact(Space<T>.Position Point,Space<T>.Vector3 Normal,T Penetration);
    /// <summary>異なる型で保持した二球を共通の作業精度で評価する。中心と半径は同じ参照系にそろえて渡す。</summary>
    public static SphereContactStatus EvaluateSpheresFrom<TFirst,TSecond,TFirstEncoding,TSecondEncoding,TWorkEncoding,TWorkMath>(
        in Space<TFirst>.Position FirstCenter,in Physics<TFirst>.SphereCollider First,
        in Space<TSecond>.Position SecondCenter,in Physics<TSecond>.SphereCollider Second,
        out Contact Result,out SphereContactArithmetic Arithmetic)
        where TFirst:unmanaged where TSecond:unmanaged
        where TFirstEncoding:struct,ICoordinateEncoding<TFirst>
        where TSecondEncoding:struct,ICoordinateEncoding<TSecond>
        where TWorkEncoding:struct,ICoordinateEncoding<T>
        where TWorkMath:struct,IScalarMath<T>{
        var FirstStatus=ConvertSphere<TFirst,TFirstEncoding,TWorkEncoding>(FirstCenter,First,out var A,out var RadiusA);
        var SecondStatus=ConvertSphere<TSecond,TSecondEncoding,TWorkEncoding>(SecondCenter,Second,out var B,out var RadiusB);
        var Status=(CoordinateConversionStatus)Math.Max((int)FirstStatus,(int)SecondStatus);
        if(Status==CoordinateConversionStatus.Exact){
            return EvaluateSpheres<TWorkMath>(A,new(RadiusA),B,new(RadiusB),out Result,out Arithmetic);
        }
        Result=default;
        Arithmetic=SphereContactArithmetic.Storage;
        return FromConversionFailure(Status);
    }
    internal static SphereContactStatus FromConversionFailure(CoordinateConversionStatus Status)=>Status switch{
        CoordinateConversionStatus.NonFinite=>SphereContactStatus.InvalidGeometry,
        CoordinateConversionStatus.OutOfRange=>SphereContactStatus.OutOfRange,
        _=>SphereContactStatus.InsufficientPrecision,
    };
    internal static CoordinateConversionStatus ConvertSphere<TSource,TSourceEncoding,TWorkEncoding>(
        in Space<TSource>.Position Center,in Physics<TSource>.SphereCollider Shape,out Space<T>.Position Point,out T Radius)
        where TSource:unmanaged
        where TSourceEncoding:struct,ICoordinateEncoding<TSource>
        where TWorkEncoding:struct,ICoordinateEncoding<T>{
        var PositionStatus=Space<TSource>.ConvertPosition<T,TSourceEncoding,TWorkEncoding>(Center,out Point);
        var RadiusStatus=Space<TSource>.ConvertScalar<T,TSourceEncoding,TWorkEncoding>(Shape.Radius,out Radius);
        return(CoordinateConversionStatus)Math.Max((int)PositionStatus,(int)RadiusStatus);
    }
    /// <summary>同じ参照系の二球を評価する。接触位置は入力と同じ参照系で返す。</summary>
    public static SphereContactStatus EvaluateSpheres<TMath>(
        in Space<T>.Position FirstCenter,in SphereCollider First,
        in Space<T>.Position SecondCenter,in SphereCollider Second,out Contact Result)
        where TMath:struct,IScalarMath<T> =>
        EvaluateSpheres<TMath>(FirstCenter,First,SecondCenter,Second,out Result,out _);
    /// <summary>判定に広い整数演算を使った場合も、入出力は同じ座標型を使う。</summary>
    public static SphereContactStatus EvaluateSpheres<TMath>(
        in Space<T>.Position FirstCenter,in SphereCollider First,
        in Space<T>.Position SecondCenter,in SphereCollider Second,out Contact Result,out SphereContactArithmetic Arithmetic)
        where TMath:struct,IScalarMath<T> =>
        EvaluateSpheres<TMath>(FirstCenter,First,SecondCenter,Second,out Result,out Arithmetic,AllowWide:true);
    internal static SphereContactStatus EvaluateSpheres<TMath>(
        in Space<T>.Position FirstCenter,in SphereCollider First,in Space<T>.Position SecondCenter,in SphereCollider Second,
        out Contact Result,out SphereContactArithmetic Arithmetic,bool AllowWide)
        where TMath:struct,IScalarMath<T>{
        Result=default;
        Arithmetic=SphereContactArithmetic.Storage;
        var Zero=TMath.Zero;
        if(!TMath.IsFinite(First.Radius)||!TMath.IsFinite(Second.Radius)
            ||TMath.Compare(First.Radius,Zero)<=0||TMath.Compare(Second.Radius,Zero)<=0
            ||!IsFinitePosition<TMath>(FirstCenter)||!IsFinitePosition<TMath>(SecondCenter)){
            return SphereContactStatus.InvalidGeometry;
        }
        if(!Space<T>.TryRelativeTo<TMath>(SecondCenter,FirstCenter,out var Delta)
            ||!Space<T>.TryLengthAndDirection<TMath>(Delta,out var Distance,out var Normal)){
            if(AllowWide){
                return EvaluateWideSpheres<TMath>(FirstCenter,First,SecondCenter,Second,out Result,out Arithmetic);
            }else{
                return SphereContactStatus.InsufficientPrecision;
            }
        }
        var FirstIsLarger=TMath.Compare(First.Radius,Second.Radius)>=0;
        T Large;
        if(FirstIsLarger){
            Large=First.Radius;
        }else{
            Large=Second.Radius;
        }
        T Small;
        if(FirstIsLarger){
            Small=Second.Radius;
        }else{
            Small=First.Radius;
        }
        // 大きな半径との距離差を先に求め、小さな半径を加算時の丸めで失わない。
        if(!TMath.TrySubtract(Distance,Large,out var Gap)
            ||NeedsWideComparison<TMath>(Distance,Gap,Small)){
            if(AllowWide){
                return EvaluateWideSpheres<TMath>(FirstCenter,First,SecondCenter,Second,out Result,out Arithmetic);
            }else{
                return SphereContactStatus.InsufficientPrecision;
            }
        }
        var DistanceSpacing=TMath.SpacingAt(Distance);
        if(IsContactIndeterminate<TMath>(FirstCenter,SecondCenter,Normal,DistanceSpacing,Large,Small,Gap)){
            return SphereContactStatus.InsufficientPrecision;
        }
        var Ordering=TMath.Compare(Gap,Small);
        if(TMath.Compare(Gap,Zero)==0&&TMath.TryAdd(Large,Small,out var Surface)
            &&TMath.Compare(Surface,Large)==0){return SphereContactStatus.InsufficientPrecision;}
        // 斜め方向の長さは丸めで接触境界の反対側になり得る。入力精度の判定後、境界付近では距離の二乗を厳密に比較する。
        if(AllowWide&&TMath.FixedFractionBits<0&&(Ordering==0
            ||(TMath.Compare(DistanceSpacing,Zero)>0&&IsWithinRoundoff<TMath>(Gap,Small,DistanceSpacing)))
            &&TryEvaluateBinarySpheres<TMath>(FirstCenter,First.Radius,SecondCenter,Second.Radius,out Result,out var Status)){
            Arithmetic=SphereContactArithmetic.WideBinary;
            return Status;
        }
        if(Ordering>0){return SphereContactStatus.Separated;}
        if(!TMath.TrySubtract(Small,Gap,out var Penetration)
            ||!TryContact<TMath>(FirstCenter,First.Radius,Normal,Distance,Penetration,out Result)){
            if(AllowWide){
                return EvaluateWideSpheres<TMath>(FirstCenter,First,SecondCenter,Second,out Result,out Arithmetic);
            }else{
                return SphereContactStatus.InsufficientPrecision;
            }
        }
        if(Ordering==0){
            return SphereContactStatus.Touching;
        }else{
            return SphereContactStatus.Overlapping;
        }
    }
    private static bool TryEvaluateBinarySpheres<TMath>(in Space<T>.Position First,T FirstRadius,
        in Space<T>.Position Second,T SecondRadius,out Contact Result,out SphereContactStatus Status)
        where TMath:struct,IScalarMath<T>{
        Result=default;
        Status=SphereContactStatus.OutOfRange;
        ReadOnlySpan<T>Values=stackalloc T[]{First.R,First.U,First.F,Second.R,Second.U,Second.F,FirstRadius,SecondRadius};
        Span<(long Significand,int Exponent)>Parts=stackalloc(long,int)[Values.Length];
        var CommonExponent=int.MaxValue;
        for(var Index=0;Index<Values.Length;Index++){
            if(!TMath.TryReadBinaryParts(Values[Index],out var Significand,out var Exponent)
                ||Significand<=-(1L<<53)||Significand>=1L<<53||Exponent is<-1126 or>971){return false;}
            Parts[Index]=(Significand,Exponent);
            if(Significand!=0){CommonExponent=Math.Min(CommonExponent,Exponent);}
        }
        var AR=Align(Parts[0],CommonExponent);var BR=Align(Parts[3],CommonExponent);
        var AU=Align(Parts[1],CommonExponent);var BU=Align(Parts[4],CommonExponent);
        var AF=Align(Parts[2],CommonExponent);var BF=Align(Parts[5],CommonExponent);
        var R=BR-AR;var U=BU-AU;var F=BF-AF;
        var RadiusA=Align(Parts[6],CommonExponent);var RadiusB=Align(Parts[7],CommonExponent);
        var Radius=RadiusA+RadiusB;
        var RadiusDifference=RadiusA-RadiusB;
        var Squared=R*R+U*U+F*F;
        var Difference=Radius*Radius-Squared;
        if(Difference.Sign<0){Status=SphereContactStatus.Separated;return true;}
        if(Squared.IsZero){
            if(TryBinaryRatio<TMath>(Radius,WideBinaryInteger.One,CommonExponent,out var Depth)
                &&TryBinaryRatio<TMath>((AU<<1)+RadiusDifference,WideBinaryInteger.FromInt64(2),CommonExponent,out var Up)){
                Result=new(new(First.R,Up,First.F),new(TMath.Zero,TMath.One,TMath.Zero),Depth);
                Status=SphereContactStatus.Overlapping;
            }
            return true;
        }
        var Touching=Difference.IsZero;
        // 半径差の項を加えて接触点を求めるため、半径が中心間距離より大きい場合は平方根の小数部を増やす。
        var Guard=64+Math.Max(0,Radius.GetBitLength()-(Squared.GetBitLength()+1)/2);
        var ScaledRadius=Radius<<Guard;
        WideBinaryInteger Root;
        if(Touching){
            Root=ScaledRadius;
        }else{
            Root=WideBinaryInteger.SquareRoot(Squared,2*Guard);
        }
        if(!TryBinaryRatio<TMath>(Difference,ScaledRadius+Root,CommonExponent+Guard,out var Penetration)){return true;}
        if(!Touching&&TMath.Compare(Penetration,TMath.Zero)==0){
            Status=SphereContactStatus.InsufficientPrecision;return true;
        }
        if(!TryBinaryContactAxis<TMath>(AR+BR,R,RadiusDifference,Root,CommonExponent,Guard,out var PointR,out var NormalR)
            ||!TryBinaryContactAxis<TMath>(AU+BU,U,RadiusDifference,Root,CommonExponent,Guard,out var PointU,out var NormalU)
            ||!TryBinaryContactAxis<TMath>(AF+BF,F,RadiusDifference,Root,CommonExponent,Guard,out var PointF,out var NormalF)){return true;}
        Result=new(new(PointR,PointU,PointF),new(NormalR,NormalU,NormalF),Penetration);
        if(Touching){
            Status=SphereContactStatus.Touching;
        }else{
            Status=SphereContactStatus.Overlapping;
        }
        return true;
        static WideBinaryInteger Align((long Significand,int Exponent)Part,int Exponent){
            if(Part.Significand==0){
                return WideBinaryInteger.Zero;
            }else{
                return WideBinaryInteger.FromInt64(Part.Significand)<<(Part.Exponent-Exponent);
            }
        }
    }
    private static bool TryBinaryContactAxis<TMath>(WideBinaryInteger CentreSum,WideBinaryInteger Delta,
        WideBinaryInteger RadiusDifference,WideBinaryInteger Root,int Exponent,int Guard,out T Point,out T Normal)
        where TMath:struct,IScalarMath<T>{
        Normal=default;
        // 中心の中点と半径差の項を広い整数で合成してから、接触点だけを保存型へ戻す。
        var Numerator=CentreSum*Root+((RadiusDifference*Delta)<<Guard);
        return TryBinaryRatio<TMath>(Numerator,Root<<1,Exponent,out Point)
            &&TryBinaryRatio<TMath>(Delta,Root,Guard,out Normal);
    }
    private static bool TryBinaryRatio<TMath>(WideBinaryInteger Numerator,WideBinaryInteger Denominator,int Exponent,out T Result)
        where TMath:struct,IScalarMath<T>{
        if(Numerator.IsZero){Result=TMath.Zero;return true;}
        var Shift=60+Denominator.GetBitLength()-Numerator.GetBitLength();
        WideBinaryInteger Quotient;
        if(Shift>=0){
            Quotient=WideBinaryInteger.Divide(Numerator,Denominator,Shift);
        }else{
            Quotient=WideBinaryInteger.Divide(Numerator,Denominator<<-Shift,0);
        }
        return TMath.TryCreateFromBinaryParts(Quotient.ToInt64(),Exponent-Shift,out Result);
    }
    private static class FixedComparison<TMath>where TMath:struct,IScalarMath<T>{
        internal static readonly T Quantum=刻み();
        private static T 刻み(){
            if(TMath.TryCreateFixedInteger(WideFixedInteger.One,out var Unit)){
                return Unit;
            }else{
                return default;
            }
        }
    }
    private static bool NeedsWideComparison<TMath>(T Distance,T Gap,T Small)where TMath:struct,IScalarMath<T>{
        if(TMath.FixedFractionBits<0){return false;}
        var Quantum=FixedComparison<TMath>.Quantum;
        var Magnitude=Max<TMath>(Distance,TMath.One);
        // 距離を正規化するときの3軸の除算・長さ・再スケーリングの丸めを含む幅。
        return!TMath.TryMultiply(Magnitude,Quantum,out var Width)||IsWithinRoundoff<TMath>(Gap,Small,Width);
    }
    private static bool IsWithinRoundoff<TMath>(T Gap,T Small,T Width)where TMath:struct,IScalarMath<T>{
        if(!TMath.TrySubtract(Gap,Small,out var Boundary)
            ||!TMath.TryAdd(Width,Width,out Width)||!TMath.TryAdd(Width,Width,out Width)
            ||!TMath.TryAdd(Width,Width,out Width)||!TMath.TrySubtract(TMath.Zero,Width,out var Lower)){return true;}
        return TMath.Compare(Boundary,Lower)>=0&&TMath.Compare(Boundary,Width)<=0;
    }
    private static SphereContactStatus EvaluateWideSpheres<TMath>(in Space<T>.Position First,in SphereCollider FirstShape,
        in Space<T>.Position Second,in SphereCollider SecondShape,out Contact Result,out SphereContactArithmetic Arithmetic)
        where TMath:struct,IScalarMath<T>{
        Result=default;
        Arithmetic=SphereContactArithmetic.Storage;
        var Fraction=TMath.FixedFractionBits;
        if(Fraction<0){
            if(TryEvaluateBinarySpheres<TMath>(First,FirstShape.Radius,Second,SecondShape.Radius,out Result,out var Status)){
                Arithmetic=SphereContactArithmetic.WideBinary;
                return Status;
            }
            return SphereContactStatus.OutOfRange;
        }
        Arithmetic=SphereContactArithmetic.WideFixed;
        var AR=TMath.ReadFixedInteger(First.R);
        var AU=TMath.ReadFixedInteger(First.U);
        var AF=TMath.ReadFixedInteger(First.F);
        var R=TMath.ReadFixedInteger(Second.R)-AR;
        var U=TMath.ReadFixedInteger(Second.U)-AU;
        var F=TMath.ReadFixedInteger(Second.F)-AF;
        var FirstRadius=TMath.ReadFixedInteger(FirstShape.Radius);
        var SecondRadius=TMath.ReadFixedInteger(SecondShape.Radius);
        var RadiusSum=FirstRadius+SecondRadius;
        var Squared=R*R+U*U+F*F;
        var Ordering=Squared.CompareTo(RadiusSum*RadiusSum);
        if(Ordering>0){return SphereContactStatus.Separated;}
        var Touching=Ordering==0;
        WideFixedInteger Depth;
        if(Touching){
            Depth=default;
        }else{
            Depth=RadiusSum-WideFixedInteger.SquareRoot(Squared,0);
        }
        if(!Touching&&Depth.IsZero){return SphereContactStatus.InsufficientPrecision;}
        if(!TMath.TryCreateFixedInteger(Depth,out var Penetration)){return SphereContactStatus.OutOfRange;}
        var RadiusDifference=FirstRadius-SecondRadius;
        if(Squared.IsZero){
            var MidpointU=WideFixedInteger.Divide((AU<<1)+RadiusDifference,WideFixedInteger.PowerOfTwo(1),0);
            if(!TMath.TryCreateFixedInteger(MidpointU,out var PositionU)){return SphereContactStatus.OutOfRange;}
            Result=new(new(First.R,PositionU,First.F),new(TMath.Zero,TMath.One,TMath.Zero),Penetration);
            return SphereContactStatus.Overlapping;
        }
        // 最大192ビットの半径を法線に掛けるので、法線に196ビットの小数部を確保する。
        const int GuardBits=196;
        // 二乗が厳密に一致した場合、中心距離は半径和。拡張した距離も丸めずに求められる。
        WideFixedInteger Root;
        if(Touching){
            Root=RadiusSum<<GuardBits;
        }else{
            Root=WideFixedInteger.SquareRoot(Squared,2*GuardBits);
        }
        if(!TryWideContactAxis<TMath>(AR,R,RadiusDifference,Root,Fraction,GuardBits,out var PointR,out var NormalR)
            ||!TryWideContactAxis<TMath>(AU,U,RadiusDifference,Root,Fraction,GuardBits,out var PointU,out var NormalU)
            ||!TryWideContactAxis<TMath>(AF,F,RadiusDifference,Root,Fraction,GuardBits,out var PointF,out var NormalF)){
            return SphereContactStatus.OutOfRange;
        }
        Result=new(new(PointR,PointU,PointF),new(NormalR,NormalU,NormalF),Penetration);
        if(Touching){
            return SphereContactStatus.Touching;
        }else{
            return SphereContactStatus.Overlapping;
        }
    }
    private static bool TryWideContactAxis<TMath>(WideFixedInteger Center,WideFixedInteger Delta,WideFixedInteger RadiusDifference,
        WideFixedInteger Root,int Fraction,int GuardBits,out T Position,out T Direction)where TMath:struct,IScalarMath<T>{
        Direction=default;
        var WideDirection=WideFixedInteger.Divide(Delta,Root,2*GuardBits);
        // 点は中心間の中点 + (半径差 / 2) × 法線。
        var Numerator=(((Center<<1)+Delta)<<GuardBits)+RadiusDifference*WideDirection;
        var Point=WideFixedInteger.Divide(Numerator,WideFixedInteger.PowerOfTwo(GuardBits+1),0);
        return TMath.TryCreateFixedInteger(Point,out Position)
            &&TMath.TryCreateFixedInteger(WideFixedInteger.Divide(Delta,Root,Fraction+GuardBits),out Direction);
    }
    private static bool IsContactIndeterminate<TMath>(in Space<T>.Position First,in Space<T>.Position Second,
        in Space<T>.Vector3 Normal,T DistanceSpacing,T Large,T Small,T Gap)where TMath:struct,IScalarMath<T>{
        if(TMath.Compare(DistanceSpacing,TMath.Zero)==0){return false;}
        // 接触法線に直交する座標の丸めは、距離に対して一次の誤差を生まない。
        var Spacing=Max<TMath>(DistanceSpacing,TMath.SpacingAt(Large));
        Spacing=Max<TMath>(Spacing,ProjectedSpacing<TMath>(First.R,Second.R,Normal.R));
        Spacing=Max<TMath>(Spacing,ProjectedSpacing<TMath>(First.U,Second.U,Normal.U));
        Spacing=Max<TMath>(Spacing,ProjectedSpacing<TMath>(First.F,Second.F,Normal.F));
        return TMath.Compare(Small,Spacing)<0&&TMath.TrySubtract(Gap,Small,out var FromBoundary)
            &&TMath.TrySubtract(TMath.Zero,Spacing,out var Lower)
            &&TMath.Compare(FromBoundary,Lower)>=0&&TMath.Compare(FromBoundary,Spacing)<=0;
    }
    private static T ProjectedSpacing<TMath>(T First,T Second,T Direction)where TMath:struct,IScalarMath<T>{
        var Spacing=Max<TMath>(TMath.SpacingAt(First),TMath.SpacingAt(Second));
        if(TMath.Compare(Direction,TMath.Zero)<0&&!TMath.TrySubtract(TMath.Zero,Direction,out Direction)){return Spacing;}
        if(TMath.TryMultiply(Spacing,Direction,out var Projected)){
            return Projected;
        }else{
            return Spacing;
        }
    }
    private static T Max<TMath>(T Left,T Right)where TMath:struct,IScalarMath<T>{
        if(TMath.Compare(Left,Right)>=0){
            return Left;
        }else{
            return Right;
        }
    }
    private static bool IsFinitePosition<TMath>(in Space<T>.Position Position)where TMath:struct,IScalarMath<T> =>
        TMath.IsFinite(Position.R)&&TMath.IsFinite(Position.U)&&TMath.IsFinite(Position.F);
    private static bool TryContact<TMath>(
        in Space<T>.Position Center,T Radius,Space<T>.Vector3 Normal,T Distance,T Penetration,out Contact Result)
        where TMath:struct,IScalarMath<T>{
        Result=default;
        var Zero=TMath.Zero;
        var One=TMath.One;
        if(TMath.Compare(Distance,Zero)==0){Normal=new(Zero,One,Zero);}
        if(!TMath.TryAdd(One,One,out var Two)||!TMath.TryDivide(Penetration,Two,out var Half)
            ||!TMath.TrySubtract(Radius,Half,out var Offset)
            ||!TryOffset<TMath>(Center.R,Normal.R,Offset,out var R)
            ||!TryOffset<TMath>(Center.U,Normal.U,Offset,out var U)
            ||!TryOffset<TMath>(Center.F,Normal.F,Offset,out var F)){return false;}
        Result=new Contact(new(R,U,F),Normal,Penetration);
        return true;
    }
    private static bool TryOffset<TMath>(T Center,T Normal,T Offset,out T Point)where TMath:struct,IScalarMath<T>{
        Point=default;
        return TMath.TryMultiply(Normal,Offset,out var Shift)&&TMath.TryAdd(Center,Shift,out Point);
    }
}
