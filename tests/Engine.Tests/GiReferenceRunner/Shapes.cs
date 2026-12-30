namespace AIGameEngine.GiReference;

internal readonly struct Ray(Vector Origin,Vector Direction){
    internal readonly Vector Origin=Origin,Direction=Direction;
    internal Vector At(double Distance)=>this.Origin+this.Direction*Distance;
}

/// <summary>面の場所と 2 つの法線。<c>Geometric</c> は形そのものの法線、<c>Shading</c> は頂点から補った法線。</summary>
internal readonly record struct Surface(Vector Position,Vector Geometric,Vector Shading);

/// <summary>光る面の上で選んだ点。<c>PerArea</c> は、その点を選ぶ確率の密度（1 m² あたり）。</summary>
internal readonly record struct AreaPoint(Vector Position,Vector Normal,double PerArea);

/// <summary>光線と交わる形。面の両側に材質がある。</summary>
internal abstract class Shape(Material Material){
    internal Material Material{get;}=Material;
    internal abstract (Vector Low,Vector High) Bounds{get;}
    internal abstract double Area{get;}
    /// <summary><paramref name="Nearest"/> より手前で交わるなら、その距離に直して true を返す。<paramref name="Part"/> は面の番号など。</summary>
    internal abstract bool Intersect(in Ray Ray,ref double Nearest,ref int Part);
    internal abstract Surface At(in Ray Ray,double Distance,int Part);
    /// <summary>面の上の 1 点を選ぶ。選べない形は false。</summary>
    internal abstract bool TryPick(double A,double B,out AreaPoint Point);
    /// <summary><see cref="TryPick"/> が、この面の点を選ぶ確率の密度。</summary>
    internal abstract double PickedPerArea(int Part);
}

/// <summary>一辺 1 の立方体を、回して伸ばした箱。</summary>
internal sealed class Box:Shape{
    private readonly Vector Center;
    private readonly Matrix ToWorld,ToLocal;
    private readonly Vector[] Normals;
    private readonly double[] Areas;

    internal Box(Vector Center,Matrix ToWorld,Material Material):base(Material){
        this.Center=Center;
        this.ToWorld=ToWorld;
        this.ToLocal=ToWorld.Inverted();
        // 法線は、逆行列を転置したものの列になる。
        var Turned=this.ToLocal.Transposed;
        this.Normals=[Turned.A.Normalized,Turned.B.Normalized,Turned.C.Normalized];
        this.Areas=[Vector.Cross(ToWorld.B,ToWorld.C).Length,Vector.Cross(ToWorld.C,ToWorld.A).Length,Vector.Cross(ToWorld.A,ToWorld.B).Length];
    }

    internal override double Area=>2*(this.Areas[0]+this.Areas[1]+this.Areas[2]);

    internal override (Vector Low,Vector High) Bounds{
        get{
            var M=this.ToWorld;
            var Half=new Vector(Math.Abs(M.A.X)+Math.Abs(M.B.X)+Math.Abs(M.C.X),Math.Abs(M.A.Y)+Math.Abs(M.B.Y)+Math.Abs(M.C.Y),Math.Abs(M.A.Z)+Math.Abs(M.B.Z)+Math.Abs(M.C.Z))*0.5;
            return (this.Center-Half,this.Center+Half);
        }
    }

    internal override bool Intersect(in Ray Ray,ref double Nearest,ref int Part){
        var O=this.ToLocal*(Ray.Origin-this.Center);
        var D=this.ToLocal*Ray.Direction;
        double Enter=double.NegativeInfinity,Leave=double.PositiveInfinity;
        int EnterAxis=0,LeaveAxis=0;
        for(var Axis=0;Axis<3;Axis++){
            var (Start,Step)=Component(O,D,Axis);
            if(Step==0){
                if(Math.Abs(Start)>0.5){return false;}
                continue;
            }
            var Inverse=1/Step;
            var Near=(-0.5-Start)*Inverse;
            var Far=(0.5-Start)*Inverse;
            if(Near>Far){(Near,Far)=(Far,Near);}
            if(Near>Enter){Enter=Near;EnterAxis=Axis;}
            if(Far<Leave){Leave=Far;LeaveAxis=Axis;}
        }
        if(Enter>Leave){return false;}
        if(Enter>0){
            if(Enter>=Nearest){return false;}
            Nearest=Enter;
            Part=EnterAxis;
            return true;
        }
        // 箱の中から外へ向かう光線。
        if(Leave<=0||Leave>=Nearest){return false;}
        Nearest=Leave;
        Part=LeaveAxis;
        return true;
    }

    private static (double Start,double Step) Component(Vector O,Vector D,int Axis){
        switch(Axis){
            case 0:return (O.X,D.X);
            case 1:return (O.Y,D.Y);
            default:return (O.Z,D.Z);
        }
    }

    internal override Surface At(in Ray Ray,double Distance,int Part){
        var Normal=this.Normals[Part];
        return new(Ray.At(Distance),Normal,Normal);
    }

    internal override bool TryPick(double A,double B,out AreaPoint Point){
        // 6 面を面積の割合で選び、残りの値をその面の中の場所に使う。
        var Target=A*this.Area;
        var Face=0;
        while(Face<5&&Target>=this.Areas[Face>>1]){
            Target-=this.Areas[Face>>1];
            Face++;
        }
        var Axis=Face>>1;
        var First=Math.Clamp(Target/this.Areas[Axis],0,1)-0.5;
        var Second=B-0.5;
        var Side=0.5-(Face&1);
        Vector Local;
        switch(Axis){
            case 0:Local=new(Side,First,Second);break;
            case 1:Local=new(Second,Side,First);break;
            default:Local=new(First,Second,Side);break;
        }
        Point=new(this.Center+this.ToWorld*Local,this.Normals[Axis]*(Side*2),1/this.Area);
        return true;
    }

    internal override double PickedPerArea(int Part)=>1/this.Area;
}

/// <summary>直径 1 の球を、回して伸ばした形。</summary>
internal sealed class Ball:Shape{
    private readonly Vector Center;
    private readonly Matrix ToWorld,ToLocal,Turned;
    /// <summary>どの向きにも同じ大きさの球なら半径。そうでなければ 0。</summary>
    internal readonly double Radius;

    internal Ball(Vector Center,Matrix ToWorld,Material Material):base(Material){
        this.Center=Center;
        this.ToWorld=ToWorld;
        this.ToLocal=ToWorld.Inverted();
        this.Turned=this.ToLocal.Transposed;
        double A=ToWorld.A.Length,B=ToWorld.B.Length,C=ToWorld.C.Length;
        if(Math.Max(A,Math.Max(B,C))-Math.Min(A,Math.Min(B,C))<=1e-12*A){this.Radius=A/2;}
    }

    internal Vector Middle=>this.Center;
    internal override double Area=>4*Math.PI*this.Radius*this.Radius;

    internal override (Vector Low,Vector High) Bounds{
        get{
            var T=this.ToWorld.Transposed;
            var Half=new Vector(T.A.Length,T.B.Length,T.C.Length)*0.5;
            return (this.Center-Half,this.Center+Half);
        }
    }

    internal override bool Intersect(in Ray Ray,ref double Nearest,ref int Part){
        var O=this.ToLocal*(Ray.Origin-this.Center);
        var D=this.ToLocal*Ray.Direction;
        var A=D.LengthSquared;
        var B=Vector.Dot(O,D);
        // 中心に一番近い点から測ると、遠い球でも桁が落ちない。
        var Closest=O-D*(B/A);
        var Rest=0.25-Closest.LengthSquared;
        if(Rest<0){return false;}
        var Root=Math.Sqrt(Rest*A);
        double Q;
        if(B>0){Q=-(B+Root);}else{Q=Root-B;}
        var C=O.LengthSquared-0.25;
        double First=Q/A,Second=First;
        if(Q!=0){Second=C/Q;}
        if(First>Second){(First,Second)=(Second,First);}
        if(First<=0){First=Second;}
        if(First<=0||First>=Nearest){return false;}
        Nearest=First;
        Part=0;
        return true;
    }

    internal override Surface At(in Ray Ray,double Distance,int Part){
        var Local=this.ToLocal*(Ray.At(Distance)-this.Center);
        Local*=0.5/Local.Length;
        var Normal=(this.Turned*Local).Normalized;
        return new(this.Center+this.ToWorld*Local,Normal,Normal);
    }

    internal override bool TryPick(double A,double B,out AreaPoint Point){
        if(this.Radius==0){
            Point=default;
            return false;
        }
        var Up=1-2*A;
        var Around=Math.Sqrt(Math.Max(0,1-Up*Up));
        var (Sin,Cos)=Precise.SinCosTurns(B);
        var Normal=new Vector(Around*Cos,Up,Around*Sin);
        Point=new(this.Center+Normal*this.Radius,Normal,1/this.Area);
        return true;
    }

    internal override double PickedPerArea(int Part){
        if(this.Radius==0){return 0;}
        return 1/this.Area;
    }
}

/// <summary>三角形か平行四辺形。<c>Normals</c> があれば、頂点の法線を補って使う。</summary>
internal sealed class Patch:Shape{
    private readonly Vector Corner,Side1,Side2,Normal;
    private readonly bool Triangle;
    private readonly Vector[]? Normals;

    internal Patch(Vector Corner,Vector Side1,Vector Side2,bool Triangle,Material Material,Vector[]? Normals=null):base(Material){
        this.Corner=Corner;
        this.Side1=Side1;
        this.Side2=Side2;
        this.Triangle=Triangle;
        this.Normals=Normals;
        var Cross=Vector.Cross(Side1,Side2);
        this.Normal=Cross.Normalized;
        this.Area=Cross.Length;
        if(Triangle){this.Area/=2;}
    }

    internal override double Area{get;}

    internal override (Vector Low,Vector High) Bounds{
        get{
            var (P,Q,R)=(this.Corner+this.Side1,this.Corner+this.Side2,this.Corner+this.Side1+this.Side2);
            var (Low,High)=(Vector.Min(this.Corner,Vector.Min(P,Q)),Vector.Max(this.Corner,Vector.Max(P,Q)));
            if(!this.Triangle){(Low,High)=(Vector.Min(Low,R),Vector.Max(High,R));}
            return (Low,High);
        }
    }

    private bool Solve(in Ray Ray,out double Distance,out double U,out double V){
        Distance=U=V=0;
        var P=Vector.Cross(Ray.Direction,this.Side2);
        var Determinant=Vector.Dot(this.Side1,P);
        if(Determinant==0){return false;}
        var T=Ray.Origin-this.Corner;
        U=Vector.Dot(T,P)/Determinant;
        var Q=Vector.Cross(T,this.Side1);
        V=Vector.Dot(Ray.Direction,Q)/Determinant;
        Distance=Vector.Dot(this.Side2,Q)/Determinant;
        return true;
    }

    internal override bool Intersect(in Ray Ray,ref double Nearest,ref int Part){
        if(!this.Solve(Ray,out var Distance,out var U,out var V)||U<0||V<0||Distance<=0||Distance>=Nearest){return false;}
        if(this.Triangle){
            if(U+V>1){return false;}
        }else if(U>1||V>1){
            return false;
        }
        Nearest=Distance;
        Part=0;
        return true;
    }

    internal override Surface At(in Ray Ray,double Distance,int Part){
        var Shading=this.Normal;
        if(this.Normals is [var A,var B,var C]&&this.Solve(Ray,out _,out var U,out var V)){
            Shading=(A*(1-U-V)+B*U+C*V).Normalized;
        }
        return new(Ray.At(Distance),this.Normal,Shading);
    }

    internal override bool TryPick(double A,double B,out AreaPoint Point){
        if(this.Triangle&&A+B>1){(A,B)=(1-A,1-B);}
        Point=new(this.Corner+this.Side1*A+this.Side2*B,this.Normal,1/this.Area);
        return true;
    }

    internal override double PickedPerArea(int Part)=>1/this.Area;
}
