using System.Numerics;
using System.Runtime.InteropServices;

namespace AIGameEngine.Studio;

/// <summary>
/// 3D ギズモ用のメッシュ頂点一覧。各頂点は WorldPos(3) + WorldNormal(3) + LinearColor(4) の 10 floats。
/// 専用の深度バッファと 3D シェーディングで描画し、軸や円弧の前後関係・交差を正しく表現する。
/// </summary>
internal sealed class SceneGizmo3D{
    internal const int Stride=10;

    private readonly List<float> Opaque=[];
    private readonly List<float> Translucent=[];

    internal int OpaqueCount=>this.Opaque.Count/Stride;
    internal int TranslucentCount=>this.Translucent.Count/Stride;
    internal ReadOnlySpan<float> OpaqueData=>CollectionsMarshal.AsSpan(this.Opaque);
    internal ReadOnlySpan<float> TranslucentData=>CollectionsMarshal.AsSpan(this.Translucent);

    internal void Clear(){
        this.Opaque.Clear();
        this.Translucent.Clear();
    }

    private List<float> Target(MarkColor Color)=>Color.Alpha>=0.999f?this.Opaque:this.Translucent;

    private static void AddVertex(List<float> List,Vector3 Position,Vector3 Normal,MarkColor Color){
        if(Normal.LengthSquared()>1e-12f){Normal=Vector3.Normalize(Normal);}else{Normal=Vector3.UnitY;}
        List.Add(Position.X);List.Add(Position.Y);List.Add(Position.Z);
        List.Add(Normal.X);List.Add(Normal.Y);List.Add(Normal.Z);
        List.Add(Color.Light.X);List.Add(Color.Light.Y);List.Add(Color.Light.Z);List.Add(Color.Alpha);
    }

    private static void AddTri(List<float> List,Vector3 A,Vector3 Na,Vector3 B,Vector3 Nb,Vector3 C,Vector3 Nc,MarkColor Color){
        AddVertex(List,A,Na,Color);
        AddVertex(List,B,Nb,Color);
        AddVertex(List,C,Nc,Color);
    }

    private static (Vector3 U,Vector3 V) Basis(Vector3 Axis){
        var Ref=MathF.Abs(Axis.Y)<0.95f?Vector3.UnitY:Vector3.UnitX;
        var U=Vector3.Normalize(Vector3.Cross(Ref,Axis));
        var V=Vector3.Cross(Axis,U);
        return (U,V);
    }

    /// <summary>3D 円柱。軸の向きと両端の蓋を指定できる。</summary>
    internal void Cylinder(Vector3 From,Vector3 To,float Radius,int Segments,MarkColor Color,bool CapFrom=true,bool CapTo=true){
        var Delta=To-From;
        var Len=Delta.Length();
        if(!(Len>1e-6f)||!(Radius>1e-6f)||Segments<3){return;}
        var Axis=Delta/Len;
        var (U,V)=Basis(Axis);
        var List=this.Target(Color);
        for(var I=0;I<Segments;I++){
            var A0=I*MathF.Tau/Segments;
            var A1=(I+1)*MathF.Tau/Segments;
            var (S0,C0)=MathF.SinCos(A0);
            var (S1,C1)=MathF.SinCos(A1);
            var N0=U*C0+V*S0;
            var N1=U*C1+V*S1;
            var P0=From+N0*Radius;
            var P1=From+N1*Radius;
            var Q0=To+N0*Radius;
            var Q1=To+N1*Radius;
            AddTri(List,P0,N0,Q0,N0,Q1,N1,Color);
            AddTri(List,P0,N0,Q1,N1,P1,N1,Color);
            if(CapFrom){AddTri(List,From,-Axis,P1,-Axis,P0,-Axis,Color);}
            if(CapTo){AddTri(List,To,Axis,Q0,Axis,Q1,Axis,Color);}
        }
    }

    /// <summary>3D 円錐（矢じり）。</summary>
    internal void Cone(Vector3 From,Vector3 To,float Radius,int Segments,MarkColor Color,bool CapBase=true){
        var Delta=To-From;
        var Len=Delta.Length();
        if(!(Len>1e-6f)||!(Radius>1e-6f)||Segments<3){return;}
        var Axis=Delta/Len;
        var (U,V)=Basis(Axis);
        var Slope=Radius/Len;
        var List=this.Target(Color);
        for(var I=0;I<Segments;I++){
            var A0=I*MathF.Tau/Segments;
            var A1=(I+1)*MathF.Tau/Segments;
            var (S0,C0)=MathF.SinCos(A0);
            var (S1,C1)=MathF.SinCos(A1);
            var R0=U*C0+V*S0;
            var R1=U*C1+V*S1;
            var P0=From+R0*Radius;
            var P1=From+R1*Radius;
            var N0=Vector3.Normalize(R0+Axis*Slope);
            var N1=Vector3.Normalize(R1+Axis*Slope);
            var TipNormal=Vector3.Normalize((R0+R1)*.5f+Axis*Slope);
            AddTri(List,P0,N0,To,TipNormal,P1,N1,Color);
            if(CapBase){AddTri(List,From,-Axis,P1,-Axis,P0,-Axis,Color);}
        }
    }

    /// <summary>3D 球（ジョイント・丸端キャップ用）。</summary>
    internal void Sphere(Vector3 Center,float Radius,int Slices,int Stacks,MarkColor Color){
        if(!(Radius>1e-6f)||Slices<4||Stacks<2){return;}
        var List=this.Target(Color);
        for(var Stack=0;Stack<Stacks;Stack++){
            var Phi0=MathF.PI*Stack/Stacks;
            var Phi1=MathF.PI*(Stack+1)/Stacks;
            var (Sp0,Cp0)=MathF.SinCos(Phi0);
            var (Sp1,Cp1)=MathF.SinCos(Phi1);
            for(var Slice=0;Slice<Slices;Slice++){
                var Th0=MathF.Tau*Slice/Slices;
                var Th1=MathF.Tau*(Slice+1)/Slices;
                var (St0,Ct0)=MathF.SinCos(Th0);
                var (St1,Ct1)=MathF.SinCos(Th1);
                var N00=new Vector3(Sp0*Ct0,Cp0,Sp0*St0);
                var N01=new Vector3(Sp0*Ct1,Cp0,Sp0*St1);
                var N10=new Vector3(Sp1*Ct0,Cp1,Sp1*St0);
                var N11=new Vector3(Sp1*Ct1,Cp1,Sp1*St1);
                if(Stack>0){
                    AddTri(List,Center+N00*Radius,N00,Center+N10*Radius,N10,Center+N11*Radius,N11,Color);
                }
                if(Stack<Stacks-1){
                    AddTri(List,Center+N00*Radius,N00,Center+N11*Radius,N11,Center+N01*Radius,N01,Color);
                }
            }
        }
    }

    /// <summary>任意の直交基底に沿った 3D 立方体（拡縮ハンドル用）。</summary>
    internal void Box(Vector3 Center,Vector3 AxisX,Vector3 AxisY,Vector3 AxisZ,Vector3 HalfSize,MarkColor Color){
        var X=Vector3.Normalize(AxisX);
        var Y=Vector3.Normalize(AxisY);
        var Z=Vector3.Normalize(AxisZ);
        var Ex=X*HalfSize.X;
        var Ey=Y*HalfSize.Y;
        var Ez=Z*HalfSize.Z;
        var List=this.Target(Color);
        void Face(Vector3 N,Vector3 Right,Vector3 Up){
            var C=Center+N;
            var Norm=Vector3.Normalize(N);
            var P00=C-Right-Up;
            var P10=C+Right-Up;
            var P11=C+Right+Up;
            var P01=C-Right+Up;
            AddTri(List,P00,Norm,P10,Norm,P11,Norm,Color);
            AddTri(List,P00,Norm,P11,Norm,P01,Norm,Color);
        }
        Face(Ex,Ey,Ez);Face(-Ex,Ez,Ey);
        Face(Ey,Ez,Ex);Face(-Ey,Ex,Ez);
        Face(Ez,Ex,Ey);Face(-Ez,Ey,Ex);
    }

    /// <summary>
    /// 円弧に沿った 3D チューブ（回転ギズモのリング／1/4 弧）。
    /// <paramref name="PlaneAxis"/> は円弧の回転軸（法線）。
    /// </summary>
    internal void TubeArc(Vector3 Center,Vector3 AxisU,Vector3 AxisV,float RingRadius,float TubeRadius,float From,float To,int Steps,int Sides,MarkColor Color,bool RoundEnds=true){
        if(!(RingRadius>1e-6f)||!(TubeRadius>1e-6f)||Steps<2||Sides<4){return;}
        var PlaneNormal=Vector3.Normalize(Vector3.Cross(AxisU,AxisV));
        var List=this.Target(Color);
        Vector3 RadialAt(float Angle){
            var (S,C)=MathF.SinCos(Angle);
            return AxisU*C+AxisV*S;
        }
        Vector3 PointOnRing(Vector3 Radial,float Theta){
            var (St,Ct)=MathF.SinCos(Theta);
            return Center+Radial*(RingRadius+TubeRadius*Ct)+PlaneNormal*(TubeRadius*St);
        }
        Vector3 NormalOnRing(Vector3 Radial,float Theta){
            var (St,Ct)=MathF.SinCos(Theta);
            return Radial*Ct+PlaneNormal*St;
        }
        for(var I=0;I<Steps;I++){
            var A0=From+(To-From)*I/Steps;
            var A1=From+(To-From)*(I+1)/Steps;
            var R0=RadialAt(A0);
            var R1=RadialAt(A1);
            for(var J=0;J<Sides;J++){
                var T0=MathF.Tau*J/Sides;
                var T1=MathF.Tau*(J+1)/Sides;
                var P00=PointOnRing(R0,T0);var N00=NormalOnRing(R0,T0);
                var P01=PointOnRing(R0,T1);var N01=NormalOnRing(R0,T1);
                var P10=PointOnRing(R1,T0);var N10=NormalOnRing(R1,T0);
                var P11=PointOnRing(R1,T1);var N11=NormalOnRing(R1,T1);
                AddTri(List,P00,N00,P10,N10,P11,N11,Color);
                AddTri(List,P00,N00,P11,N11,P01,N01,Color);
            }
        }
        if(RoundEnds){
            this.Sphere(Center+RadialAt(From)*RingRadius,TubeRadius,10,6,Color);
            this.Sphere(Center+RadialAt(To)*RingRadius,TubeRadius,10,6,Color);
        }
    }

    /// <summary>回転角度を示す 3D 扇（半透明）。</summary>
    internal void Fan(Vector3 Center,Vector3 AxisU,Vector3 AxisV,float Radius,float From,float To,int Steps,MarkColor Color){
        if(!(Radius>1e-6f)||Steps<1){return;}
        var Normal=Vector3.Normalize(Vector3.Cross(AxisU,AxisV));
        var List=this.Target(Color);
        for(var I=0;I<Steps;I++){
            var A0=From+(To-From)*I/Steps;
            var A1=From+(To-From)*(I+1)/Steps;
            var (S0,C0)=MathF.SinCos(A0);
            var (S1,C1)=MathF.SinCos(A1);
            var P0=Center+(AxisU*C0+AxisV*S0)*Radius;
            var P1=Center+(AxisU*C1+AxisV*S1)*Radius;
            AddTri(List,Center,Normal,P0,Normal,P1,Normal,Color);
        }
    }

    /// <summary>平面四角形（2 軸ハンドル・視点平面ハンドル用）。法線は面の外積。</summary>
    internal void Quad(Vector3 A,Vector3 B,Vector3 C,Vector3 D,MarkColor Color){
        var N=Vector3.Cross(B-A,C-A);
        if(N.LengthSquared()<1e-12f){N=Vector3.UnitY;}
        var List=this.Target(Color);
        AddTri(List,A,N,B,N,C,N,Color);
        AddTri(List,A,N,C,N,D,N,Color);
    }

    /// <summary>平面三角形（マーカー用）。法線は面の外積。</summary>
    internal void Triangle(Vector3 A,Vector3 B,Vector3 C,MarkColor Color){
        var N=Vector3.Cross(B-A,C-A);
        if(N.LengthSquared()<1e-12f){N=Vector3.UnitY;}
        var List=this.Target(Color);
        AddTri(List,A,N,B,N,C,N,Color);
    }
}
