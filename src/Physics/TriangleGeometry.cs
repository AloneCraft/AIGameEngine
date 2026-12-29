using AIGameEngine.Numerics;

namespace AIGameEngine.Runtime.Physics;

public static class TriangleGeometry {
    public static bool HasArea(in Logical.Vector3 A,in Logical.Vector3 B,in Logical.Vector3 C){
        if(Logical.Vector3.TrySubtract(B,A,out var AB)
            &&Logical.Vector3.TrySubtract(C,A,out var AC)
            &&Logical.Vector3.TryCross(AB,AC,out var Cross)
            &&Cross.TryLengthSquared(out var Squared)){
            return !Squared.IsZero;
        }
#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
        var First=new RawPoint(A);
        return !RawPoint.Cross(new RawPoint(B)-First,new RawPoint(C)-First).IsZero;
#else
        return false;
#endif
    }

#if !CGE_NUMERIC_FLOAT && !CGE_NUMERIC_DOUBLE
    public static bool WideContainsFaceProjection(in Logical.Vector3 Point,in Logical.Vector3 A,
        in Logical.Vector3 B,in Logical.Vector3 C){
        RawPoint Query=new(Point),First=new(A),Second=new(B),Third=new(C);
        var Winding=RawPoint.Cross(Second-First,Third-First);
        return !Winding.IsZero&&OnSide(First,Second)&&OnSide(Second,Third)&&OnSide(Third,First);

        bool OnSide(in RawPoint Start,in RawPoint End)=>
            RawPoint.Dot(RawPoint.Cross(End-Start,Query-Start),Winding).CompareTo(default)>=0;
    }

    public static Logical.Vector3 WideFaceToward(in Logical.Vector3 A,in Logical.Vector3 B,in Logical.Vector3 C,
        in Logical.Vector3 Point,out bool OnPlane){
        var First=new RawPoint(A);
        var Normal=RawPoint.Cross(new RawPoint(B)-First,new RawPoint(C)-First);
        var Side=RawPoint.Dot(Normal,new RawPoint(Point)-First).CompareTo(default);
        OnPlane=Side==0;
        if(Normal.IsZero){return Logical.Vector3.Zero;}

        // Logical192 の外積は最大386ビット。大きさの二乗を取っても、Q96.96への丸めに必要な追加ビットを確保できる。
        const int Fraction=LogicalScalar.FractionalBits;
        const int Guard=Fraction+2;
        var Length=WideFixedInteger.SquareRoot(RawPoint.Dot(Normal,Normal),2*Guard);
        if(Side<0){Normal=default(RawPoint)-Normal;}
        return (Normal<<(Fraction+Guard)).RoundedQuotient(Length).ToLogical();
    }

    public static Logical.Vector3 WideClosestPoint(in Logical.Vector3 Point,in Logical.Vector3 A,
        in Logical.Vector3 B,in Logical.Vector3 C)=>
        ClosestPoint(new(Point),new(A),new(B),new(C)).ToLogical();

    private static RawPoint ClosestPoint(in RawPoint Query,in RawPoint First,in RawPoint Second,in RawPoint Third){
        var AB=Second-First;
        var AC=Third-First;
        var AP=Query-First;
        var D1=RawPoint.Dot(AB,AP);
        var D2=RawPoint.Dot(AC,AP);
        if(D1.CompareTo(default)<=0&&D2.CompareTo(default)<=0){return First;}

        var BP=Query-Second;
        var D3=RawPoint.Dot(AB,BP);
        var D4=RawPoint.Dot(AC,BP);
        if(D3.CompareTo(default)>=0&&D4.CompareTo(D3)<=0){return Second;}
        var VC=D1*D4-D3*D2;
        if(VC.CompareTo(default)<=0&&D1.CompareTo(default)>=0&&D3.CompareTo(default)<=0){
            return Blend(First,Second,D1,D1-D3);
        }

        var CP=Query-Third;
        var D5=RawPoint.Dot(AB,CP);
        var D6=RawPoint.Dot(AC,CP);
        if(D6.CompareTo(default)>=0&&D5.CompareTo(D6)<=0){return Third;}
        var VB=D5*D2-D1*D6;
        if(VB.CompareTo(default)<=0&&D2.CompareTo(default)>=0&&D6.CompareTo(default)<=0){
            return Blend(First,Third,D2,D2-D6);
        }

        var VA=D3*D6-D5*D4;
        var EdgeV=D4-D3;
        var EdgeW=D5-D6;
        if(VA.CompareTo(default)<=0&&EdgeV.CompareTo(default)>=0&&EdgeW.CompareTo(default)>=0){
            return Blend(Second,Third,EdgeV,EdgeV+EdgeW);
        }

        // 座標と重みは、最終座標を除算するまで元の整数精度を維持する。
        var Sum=VA+VB+VC;
        return Sum.IsZero?First:(First*VA+Second*VB+Third*VC).RoundedQuotient(Sum);
    }

    public static bool WideClosestSegment(in Logical.Vector3 SegmentStart,in Logical.Vector3 SegmentEnd,
        in Logical.Vector3 A,in Logical.Vector3 B,in Logical.Vector3 C,out Logical.Vector3 OnSegment,out Logical.Vector3 OnTriangle){
        RawPoint P=new(SegmentStart),Q=new(SegmentEnd),First=new(A),Second=new(B),Third=new(C);
        if(TryCrossing(P,Q,First,Second,Third,out var Intersection)){
            OnSegment=OnTriangle=Intersection.ToLogical();
            return true;
        }
        RawPoint BestSegment=P;
        RawPoint BestTriangle=ClosestPoint(P,First,Second,Third);
        var BestDistance=SquaredDistance(BestSegment,BestTriangle);
        Consider(Q,ClosestPoint(Q,First,Second,Third),ref BestSegment,ref BestTriangle,ref BestDistance);
        CompareEdge(P,Q,First,Second,ref BestSegment,ref BestTriangle,ref BestDistance);
        CompareEdge(P,Q,Second,Third,ref BestSegment,ref BestTriangle,ref BestDistance);
        CompareEdge(P,Q,Third,First,ref BestSegment,ref BestTriangle,ref BestDistance);
        OnSegment=BestSegment.ToLogical();
        OnTriangle=BestTriangle.ToLogical();
        return false;
    }

    private static bool TryCrossing(in RawPoint P,in RawPoint Q,in RawPoint A,in RawPoint B,in RawPoint C,out RawPoint Crossing){
        Crossing=default;
        // Möller–Trumbore の符号判定は、交点を座標格子へ丸める前に行う。
        var D=Q-P;
        var AB=B-A;
        var AC=C-A;
        var Cross=RawPoint.Cross(D,AC);
        var Determinant=RawPoint.Dot(AB,Cross);
        int Facing=Determinant.CompareTo(default);
        if(Facing==0){return false;}
        var Offset=P-A;
        var U=RawPoint.Dot(Offset,Cross);
        var Side=RawPoint.Cross(Offset,AB);
        var V=RawPoint.Dot(D,Side);
        var T=RawPoint.Dot(AC,Side);
        if(Facing<0){
            Determinant=default(WideFixedInteger)-Determinant;
            U=default(WideFixedInteger)-U;
            V=default(WideFixedInteger)-V;
            T=default(WideFixedInteger)-T;
        }
        if(U.CompareTo(default)<0||V.CompareTo(default)<0||(U+V).CompareTo(Determinant)>0
            ||T.CompareTo(default)<0||T.CompareTo(Determinant)>0){return false;}
        Crossing=Blend(P,Q,T,Determinant);
        return true;
    }

    private static void CompareEdge(in RawPoint P,in RawPoint Q,in RawPoint A,in RawPoint B,
        ref RawPoint BestSegment,ref RawPoint BestTriangle,ref WideFixedInteger BestDistance){
        var D=Q-P;
        var E=B-A;
        var Offset=P-A;
        var DD=RawPoint.Dot(D,D);
        var EE=RawPoint.Dot(E,E);
        var C=RawPoint.Dot(D,Offset);
        var F=RawPoint.Dot(E,Offset);
        if(DD.IsZero||EE.IsZero){
            Consider(ClampBlend(P,Q,default(WideFixedInteger)-C,DD),ClampBlend(A,B,F,EE),
                ref BestSegment,ref BestTriangle,ref BestDistance);
            return;
        }
        var DE=RawPoint.Dot(D,E);
        var Denominator=DD*EE-DE*DE;
        var S=DE*F-C*EE;
        RawPoint OnSegment;
        WideFixedInteger T,Divisor;
        if(Denominator.IsZero||S.CompareTo(default)<=0){
            OnSegment=P;
            T=F;
            Divisor=EE;
        }
        else if(S.CompareTo(Denominator)>=0){
            OnSegment=Q;
            T=DE+F;
            Divisor=EE;
        }
        else{
            OnSegment=Blend(P,Q,S,Denominator);
            T=DD*F-DE*C;
            Divisor=Denominator;
        }
        if(T.CompareTo(default)<=0){OnSegment=ClampBlend(P,Q,default(WideFixedInteger)-C,DD);}
        else if(T.CompareTo(Divisor)>=0){OnSegment=ClampBlend(P,Q,DE-C,DD);}
        Consider(OnSegment,ClampBlend(A,B,T,Divisor),ref BestSegment,ref BestTriangle,ref BestDistance);
    }

    private static WideFixedInteger SquaredDistance(in RawPoint Segment,in RawPoint Triangle){
        var Delta=Triangle-Segment;
        return RawPoint.Dot(Delta,Delta);
    }

    private static void Consider(in RawPoint Segment,in RawPoint Triangle,ref RawPoint BestSegment,
        ref RawPoint BestTriangle,ref WideFixedInteger BestDistance){
        var Distance=SquaredDistance(Segment,Triangle);
        if(Distance.CompareTo(BestDistance)>=0){return;}
        BestSegment=Segment;
        BestTriangle=Triangle;
        BestDistance=Distance;
    }

    private static RawPoint ClampBlend(in RawPoint First,in RawPoint Second,in WideFixedInteger Weight,in WideFixedInteger Sum){
        if(Sum.IsZero||Weight.CompareTo(default)<=0){return First;}
        return Weight.CompareTo(Sum)>=0?Second:Blend(First,Second,Weight,Sum);
    }

    private static RawPoint Blend(in RawPoint First,in RawPoint Second,in WideFixedInteger Weight,in WideFixedInteger Sum)=>
        Sum.IsZero?First:(First*(Sum-Weight)+Second*Weight).RoundedQuotient(Sum);

    private readonly record struct RawPoint(WideFixedInteger R,WideFixedInteger U,WideFixedInteger F) {
        public RawPoint(in Logical.Vector3 Point):this(ProfileScalarMath.ReadFixedInteger(Point.R),
            ProfileScalarMath.ReadFixedInteger(Point.U),ProfileScalarMath.ReadFixedInteger(Point.F)){}

        public bool IsZero=>this.R.IsZero&&this.U.IsZero&&this.F.IsZero;

        public RawPoint RoundedQuotient(in WideFixedInteger Divisor)=>
            new(WideFixedInteger.Divide(this.R,Divisor,0),WideFixedInteger.Divide(this.U,Divisor,0),WideFixedInteger.Divide(this.F,Divisor,0));

        public Logical.Vector3 ToLogical()=>new(ToLogical(this.R),ToLogical(this.U),ToLogical(this.F));

        private static LogicalScalar ToLogical(in WideFixedInteger Integer)=>
            ProfileScalarMath.TryCreateFixedInteger(Integer,out var Result)?Result:throw new OverflowException();

        public static WideFixedInteger Dot(in RawPoint Left,in RawPoint Right)=>Left.R*Right.R+Left.U*Right.U+Left.F*Right.F;
        public static RawPoint Cross(in RawPoint Left,in RawPoint Right)=>
            new(Left.U*Right.F-Left.F*Right.U,Left.F*Right.R-Left.R*Right.F,Left.R*Right.U-Left.U*Right.R);

        public static RawPoint operator +(in RawPoint Left,in RawPoint Right)=>new(Left.R+Right.R,Left.U+Right.U,Left.F+Right.F);
        public static RawPoint operator -(in RawPoint Left,in RawPoint Right)=>new(Left.R-Right.R,Left.U-Right.U,Left.F-Right.F);
        public static RawPoint operator *(in RawPoint Point,in WideFixedInteger Weight)=>new(Point.R*Weight,Point.U*Weight,Point.F*Weight);
        public static RawPoint operator <<(in RawPoint Point,int Bits)=>new(Point.R<<Bits,Point.U<<Bits,Point.F<<Bits);
    }
#endif
}
