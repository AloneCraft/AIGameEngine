namespace CSharpGameEngine.Numerics;

public static partial class Space<T> where T:unmanaged {
    /// <summary>RUF の三つの基底軸と並進。合成で発生するせん断も保持する。</summary>
    public readonly record struct AffineTransform(Vector3 RAxis,Vector3 UAxis,Vector3 FAxis,Position Translation) {
        public bool TryTransformVector<TMath>(in Vector3 Vector,out Vector3 Result) where TMath:struct,IScalarMath<T> {
            if(!TryDot<TMath>(Vector,RAxis.R,UAxis.R,FAxis.R,out var R)
                ||!TryDot<TMath>(Vector,RAxis.U,UAxis.U,FAxis.U,out var U)
                ||!TryDot<TMath>(Vector,RAxis.F,UAxis.F,FAxis.F,out var F)){Result=default;return false;}
            Result=new(R,U,F);
            return true;
        }

        public bool TryTransformPoint<TMath>(in Position Point,out Position Result) where TMath:struct,IScalarMath<T> {
            if(!this.TryTransformVector<TMath>(new(Point.R,Point.U,Point.F),out var Vector)
                ||!TMath.TryAdd(Vector.R,Translation.R,out var R)
                ||!TMath.TryAdd(Vector.U,Translation.U,out var U)
                ||!TMath.TryAdd(Vector.F,Translation.F,out var F)){Result=default;return false;}
            Result=new(R,U,F);
            return true;
        }

        /// <summary>この変換を適用した結果に、<paramref name="Next"/> を適用する。</summary>
        public bool TryThen<TMath>(in AffineTransform Next,out AffineTransform Result) where TMath:struct,IScalarMath<T> {
            if(Next.TryTransformVector<TMath>(RAxis,out var R)
                &&Next.TryTransformVector<TMath>(UAxis,out var U)
                &&Next.TryTransformVector<TMath>(FAxis,out var F)
                &&Next.TryTransformPoint<TMath>(Translation,out var Position)){
                Result=new(R,U,F,Position);
                return true;
            }
            Result=default;
            return false;
        }
    }

    /// <summary>拡縮、回転、並進の順に適用するアフィン変換を作る。</summary>
    public static bool TryCreateAffineTransform<TMath>(in Transform Pose,out AffineTransform Result) where TMath:struct,IScalarMath<T> {
        Result=default;
        var Scale=Pose.Scale;
        if(!TMath.IsFinite(Pose.Position.R)||!TMath.IsFinite(Pose.Position.U)||!TMath.IsFinite(Pose.Position.F)
            ||!TMath.IsFinite(Scale.R)||!TMath.IsFinite(Scale.U)||!TMath.IsFinite(Scale.F)
            ||TMath.Compare(Scale.R,TMath.Zero)==0||TMath.Compare(Scale.U,TMath.Zero)==0||TMath.Compare(Scale.F,TMath.Zero)==0){return false;}
        var Rotation=Pose.Rotation;
        if(TMath.Compare(Rotation.R,TMath.Zero)==0&&TMath.Compare(Rotation.U,TMath.Zero)==0
            &&TMath.Compare(Rotation.F,TMath.Zero)==0&&TMath.Compare(Rotation.W,TMath.One)==0){
            var Zero=TMath.Zero;
            Result=new(new(Scale.R,Zero,Zero),new(Zero,Scale.U,Zero),new(Zero,Zero,Scale.F),Pose.Position);
            return true;
        }
        if(!TryNormalizeRotation<TMath>(Rotation,out var Q)
            ||!TryDoubleProduct<TMath>(Q.R,Q.R,out var TwoRR)
            ||!TryDoubleProduct<TMath>(Q.U,Q.U,out var TwoUU)
            ||!TryDoubleProduct<TMath>(Q.F,Q.F,out var TwoFF)
            ||!TryDoubleProduct<TMath>(Q.R,Q.U,out var TwoRU)
            ||!TryDoubleProduct<TMath>(Q.R,Q.F,out var TwoRF)
            ||!TryDoubleProduct<TMath>(Q.U,Q.F,out var TwoUF)
            ||!TryDoubleProduct<TMath>(Q.R,Q.W,out var TwoRW)
            ||!TryDoubleProduct<TMath>(Q.U,Q.W,out var TwoUW)
            ||!TryDoubleProduct<TMath>(Q.F,Q.W,out var TwoFW)
            ||!TMath.TrySubtract(TMath.One,TwoUU,out var M11)
            ||!TMath.TrySubtract(M11,TwoFF,out M11)
            ||!TMath.TryAdd(TwoRU,TwoFW,out var M12)
            ||!TMath.TrySubtract(TwoRF,TwoUW,out var M13)
            ||!TMath.TrySubtract(TwoRU,TwoFW,out var M21)
            ||!TMath.TrySubtract(TMath.One,TwoRR,out var M22)
            ||!TMath.TrySubtract(M22,TwoFF,out M22)
            ||!TMath.TryAdd(TwoUF,TwoRW,out var M23)
            ||!TMath.TryAdd(TwoRF,TwoUW,out var M31)
            ||!TMath.TrySubtract(TwoUF,TwoRW,out var M32)
            ||!TMath.TrySubtract(TMath.One,TwoRR,out var M33)
            ||!TMath.TrySubtract(M33,TwoUU,out M33)
            ||!TryScaleAxis<TMath>(new(M11,M12,M13),Scale.R,out var RAxis)
            ||!TryScaleAxis<TMath>(new(M21,M22,M23),Scale.U,out var UAxis)
            ||!TryScaleAxis<TMath>(new(M31,M32,M33),Scale.F,out var FAxis)){return false;}
        Result=new(RAxis,UAxis,FAxis,Pose.Position);
        return true;
    }

    /// <summary>クォータニオンを単位長に正規化する。</summary>
    public static bool TryNormalizeRotation<TMath>(in Rotation Value,out Rotation Result) where TMath:struct,IScalarMath<T> {
        if(!TryDot<TMath>(new(Value.R,Value.U,Value.F),Value.R,Value.U,Value.F,out var VectorSquared)
            ||!TMath.TryMultiply(Value.W,Value.W,out var RealSquared)
            ||!TMath.TryAdd(VectorSquared,RealSquared,out var Squared)
            ||!TMath.TrySquareRoot(Squared,out var Length)||TMath.Compare(Length,TMath.Zero)==0
            ||!TMath.TryDivide(Value.R,Length,out var R)||!TMath.TryDivide(Value.U,Length,out var U)
            ||!TMath.TryDivide(Value.F,Length,out var F)||!TMath.TryDivide(Value.W,Length,out var W)){
            Result=default;
            return false;
        }
        Result=new(R,U,F,W);
        return true;
    }

    /// <summary>参照座標系の回転を合成する。右の回転を先に適用する。</summary>
    public static bool TryMultiplyRotation<TMath>(in Rotation Left,in Rotation Right,out Rotation Result)
        where TMath:struct,IScalarMath<T>{
        if(TMath.TryMultiply(Left.W,Right.R,out var Wr)&&TMath.TryMultiply(Left.R,Right.W,out var Rw)
            &&TMath.TryMultiply(Left.U,Right.F,out var Uf)&&TMath.TryMultiply(Left.F,Right.U,out var Fu)
            &&TMath.TrySubtract(TMath.Zero,Fu,out var NegativeFu)&&TrySumProducts<TMath>(Wr,Rw,Uf,NegativeFu,out var R)
            &&TMath.TryMultiply(Left.W,Right.U,out var Wu)&&TMath.TryMultiply(Left.R,Right.F,out var Rf)
            &&TMath.TryMultiply(Left.U,Right.W,out var Uw)&&TMath.TryMultiply(Left.F,Right.R,out var Fr)
            &&TMath.TrySubtract(TMath.Zero,Rf,out var NegativeRf)&&TrySumProducts<TMath>(Wu,NegativeRf,Uw,Fr,out var U)
            &&TMath.TryMultiply(Left.W,Right.F,out var Wf)&&TMath.TryMultiply(Left.R,Right.U,out var Ru)
            &&TMath.TryMultiply(Left.U,Right.R,out var Ur)&&TMath.TryMultiply(Left.F,Right.W,out var Fw)
            &&TMath.TrySubtract(TMath.Zero,Ur,out var NegativeUr)&&TrySumProducts<TMath>(Wf,Ru,NegativeUr,Fw,out var F)
            &&TMath.TryMultiply(Left.W,Right.W,out var Ww)&&TMath.TryMultiply(Left.R,Right.R,out var Rr)
            &&TMath.TryMultiply(Left.U,Right.U,out var Uu)&&TMath.TryMultiply(Left.F,Right.F,out var Ff)
            &&TMath.TrySubtract(TMath.Zero,Rr,out var NegativeRr)&&TMath.TrySubtract(TMath.Zero,Uu,out var NegativeUu)
            &&TMath.TrySubtract(TMath.Zero,Ff,out var NegativeFf)&&TrySumProducts<TMath>(Ww,NegativeRr,NegativeUu,NegativeFf,out var W)){
            Result=new(R,U,F,W);
            return true;
        }
        Result=default;
        return false;
    }

    private static bool TrySumProducts<TMath>(T First,T Second,T Third,T Fourth,out T Result) where TMath:struct,IScalarMath<T>{
        Result=default;
        return TMath.TryAdd(First,Second,out var FirstPair)&&TMath.TryAdd(Third,Fourth,out var SecondPair)
            &&TMath.TryAdd(FirstPair,SecondPair,out Result);
    }

    private static bool TryDot<TMath>(in Vector3 V,T R,T U,T F,out T Result) where TMath:struct,IScalarMath<T> {
        Result=default;
        return TMath.TryMultiply(V.R,R,out var VR)&&TMath.TryMultiply(V.U,U,out var VU)
            &&TMath.TryMultiply(V.F,F,out var VF)&&TMath.TryAdd(VR,VU,out var RU)&&TMath.TryAdd(RU,VF,out Result);
    }

    private static bool TryDoubleProduct<TMath>(T Left,T Right,out T Result) where TMath:struct,IScalarMath<T> {
        Result=default;
        return TMath.TryMultiply(Left,Right,out var Value)&&TMath.TryAdd(Value,Value,out Result);
    }

    private static bool TryScaleAxis<TMath>(in Vector3 Axis,T Scale,out Vector3 Result) where TMath:struct,IScalarMath<T> {
        Result=default;
        if(!TMath.TryMultiply(Axis.R,Scale,out var R)||!TMath.TryMultiply(Axis.U,Scale,out var U)
            ||!TMath.TryMultiply(Axis.F,Scale,out var F)){return false;}
        Result=new(R,U,F);
        return true;
    }
}
