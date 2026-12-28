using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Runtime.Physics;

public enum SphereContactStatus : byte {
    Separated,
    Touching,
    Overlapping,
    InvalidGeometry,
    OutOfRange,
    InsufficientPrecision,
}

public enum SphereContactArithmetic : byte { Storage,WideFixed }

public static partial class Physics<T> where T:unmanaged {
    public readonly record struct SphereCollider(T Radius);

    /// <summary>接触面の中点と、第1球から第2球を向く法線。</summary>
    public readonly record struct Contact(Space<T>.Position Point,Space<T>.Vector3 Normal,T Penetration);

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
        where TMath:struct,IScalarMath<T> {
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
            return EvaluateWideSpheres<TMath>(FirstCenter,First,SecondCenter,Second,out Result,out Arithmetic);
        }

        var FirstIsLarger=TMath.Compare(First.Radius,Second.Radius)>=0;
        var Large=FirstIsLarger?First.Radius:Second.Radius;
        var Small=FirstIsLarger?Second.Radius:First.Radius;
        // 大きな半径との距離差を先に求め、小さな半径を加算時の丸めで失わない。
        if(!TMath.TrySubtract(Distance,Large,out var Gap)
            ||NeedsWideComparison<TMath>(Distance,Gap,Small)){
            return EvaluateWideSpheres<TMath>(FirstCenter,First,SecondCenter,Second,out Result,out Arithmetic);
        }
        if(IsContactIndeterminate<TMath>(FirstCenter,SecondCenter,Normal,Distance,Large,Small,Gap)){
            return SphereContactStatus.InsufficientPrecision;
        }
        var Ordering=TMath.Compare(Gap,Small);
        if(Ordering>0){return SphereContactStatus.Separated;}
        if(TMath.Compare(Gap,Zero)==0&&TMath.TryAdd(Large,Small,out var Surface)
            &&TMath.Compare(Surface,Large)==0){return SphereContactStatus.InsufficientPrecision;}
        if(!TMath.TrySubtract(Small,Gap,out var Penetration)
            ||!TryContact<TMath>(FirstCenter,First.Radius,Normal,Distance,Penetration,out Result)){
            return EvaluateWideSpheres<TMath>(FirstCenter,First,SecondCenter,Second,out Result,out Arithmetic);
        }
        return Ordering==0?SphereContactStatus.Touching:SphereContactStatus.Overlapping;
    }

    private static class FixedComparison<TMath> where TMath:struct,IScalarMath<T> {
        internal static readonly T Quantum=TMath.TryCreateFixedInteger(WideFixedInteger.One,out var Unit)?Unit:default;
    }

    private static bool NeedsWideComparison<TMath>(T Distance,T Gap,T Small) where TMath:struct,IScalarMath<T> {
        if(TMath.FixedFractionBits<0){return false;}
        var Quantum=FixedComparison<TMath>.Quantum;
        var Magnitude=Max<TMath>(Distance,TMath.One);
        // 距離を正規化するときの3軸の除算・長さ・再スケーリングの丸めを含む幅。
        if(!TMath.TrySubtract(Gap,Small,out var Boundary)||!TMath.TryMultiply(Magnitude,Quantum,out var Width)
            ||!TMath.TryAdd(Width,Width,out Width)||!TMath.TryAdd(Width,Width,out Width)
            ||!TMath.TryAdd(Width,Width,out Width)||!TMath.TrySubtract(TMath.Zero,Width,out var Lower)){return true;}
        return TMath.Compare(Boundary,Lower)>=0&&TMath.Compare(Boundary,Width)<=0;
    }

    private static SphereContactStatus EvaluateWideSpheres<TMath>(in Space<T>.Position First,in SphereCollider FirstShape,
        in Space<T>.Position Second,in SphereCollider SecondShape,out Contact Result,out SphereContactArithmetic Arithmetic)
        where TMath:struct,IScalarMath<T> {
        Result=default;
        Arithmetic=SphereContactArithmetic.Storage;
        var Fraction=TMath.FixedFractionBits;
        if(Fraction<0){return SphereContactStatus.OutOfRange;}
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
        var Depth=Touching?default:RadiusSum-WideFixedInteger.SquareRoot(Squared,0);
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
        var Root=Touching?RadiusSum<<GuardBits:WideFixedInteger.SquareRoot(Squared,2*GuardBits);
        if(!TryWideContactAxis<TMath>(AR,R,RadiusDifference,Root,Fraction,GuardBits,out var PointR,out var NormalR)
            ||!TryWideContactAxis<TMath>(AU,U,RadiusDifference,Root,Fraction,GuardBits,out var PointU,out var NormalU)
            ||!TryWideContactAxis<TMath>(AF,F,RadiusDifference,Root,Fraction,GuardBits,out var PointF,out var NormalF)){
            return SphereContactStatus.OutOfRange;
        }
        Result=new(new(PointR,PointU,PointF),new(NormalR,NormalU,NormalF),Penetration);
        return Touching?SphereContactStatus.Touching:SphereContactStatus.Overlapping;
    }

    private static bool TryWideContactAxis<TMath>(WideFixedInteger Center,WideFixedInteger Delta,WideFixedInteger RadiusDifference,
        WideFixedInteger Root,int Fraction,int GuardBits,out T Position,out T Direction) where TMath:struct,IScalarMath<T> {
        Direction=default;
        var WideDirection=WideFixedInteger.Divide(Delta,Root,2*GuardBits);
        // 点は中心間の中点 + (半径差 / 2) × 法線。
        var Numerator=(((Center<<1)+Delta)<<GuardBits)+RadiusDifference*WideDirection;
        var Point=WideFixedInteger.Divide(Numerator,WideFixedInteger.PowerOfTwo(GuardBits+1),0);
        return TMath.TryCreateFixedInteger(Point,out Position)
            &&TMath.TryCreateFixedInteger(WideFixedInteger.Divide(Delta,Root,Fraction+GuardBits),out Direction);
    }

    private static bool IsContactIndeterminate<TMath>(in Space<T>.Position First,in Space<T>.Position Second,
        in Space<T>.Vector3 Normal,T Distance,T Large,T Small,T Gap) where TMath:struct,IScalarMath<T> {
        var DistanceSpacing=TMath.SpacingAt(Distance);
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

    private static T ProjectedSpacing<TMath>(T First,T Second,T Direction) where TMath:struct,IScalarMath<T> {
        var Spacing=Max<TMath>(TMath.SpacingAt(First),TMath.SpacingAt(Second));
        if(TMath.Compare(Direction,TMath.Zero)<0&&!TMath.TrySubtract(TMath.Zero,Direction,out Direction)){return Spacing;}
        return TMath.TryMultiply(Spacing,Direction,out var Projected)?Projected:Spacing;
    }

    private static T Max<TMath>(T Left,T Right) where TMath:struct,IScalarMath<T> =>TMath.Compare(Left,Right)>=0?Left:Right;

    private static bool IsFinitePosition<TMath>(in Space<T>.Position Position) where TMath:struct,IScalarMath<T> =>
        TMath.IsFinite(Position.R)&&TMath.IsFinite(Position.U)&&TMath.IsFinite(Position.F);

    private static bool TryContact<TMath>(
        in Space<T>.Position Center,T Radius,Space<T>.Vector3 Normal,T Distance,T Penetration,out Contact Result)
        where TMath:struct,IScalarMath<T> {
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

    private static bool TryOffset<TMath>(T Center,T Normal,T Offset,out T Point) where TMath:struct,IScalarMath<T> {
        Point=default;
        return TMath.TryMultiply(Normal,Offset,out var Shift)&&TMath.TryAdd(Center,Shift,out Point);
    }
}
