using System.Numerics;
namespace CSharpGameEngine.Runtime.Deformable;
/// <summary>点、線分、三角形の最も近い場所を求める。</summary>
internal static class Nearest {
    /// <summary>三角形の中で <paramref name="P"/> に最も近い点の、3 つの頂点の重み。</summary>
    internal static Vector3 OnTriangle(Vector3 P,Vector3 A,Vector3 B,Vector3 C){
        var Ab=B-A;var Ac=C-A;var Ap=P-A;
        var D1=Vector3.Dot(Ab,Ap);var D2=Vector3.Dot(Ac,Ap);
        if(D1<=0f&&D2<=0f){ return new(1f,0f,0f); }
        var Bp=P-B;
        var D3=Vector3.Dot(Ab,Bp);var D4=Vector3.Dot(Ac,Bp);
        if(D3>=0f&&D4<=D3){ return new(0f,1f,0f); }
        var Vc=D1*D4-D3*D2;
        if(Vc<=0f&&D1>=0f&&D3<=0f){
            var V=D1-D3>0f?D1/(D1-D3):0f;
            return new(1f-V,V,0f);
        }
        var Cp=P-C;
        var D5=Vector3.Dot(Ab,Cp);var D6=Vector3.Dot(Ac,Cp);
        if(D6>=0f&&D5<=D6){ return new(0f,0f,1f); }
        var Vb=D5*D2-D1*D6;
        if(Vb<=0f&&D2>=0f&&D6<=0f){
            var W=D2-D6>0f?D2/(D2-D6):0f;
            return new(1f-W,0f,W);
        }
        var Va=D3*D6-D5*D4;
        if(Va<=0f&&D4-D3>=0f&&D5-D6>=0f){
            var Sum=D4-D3+(D5-D6);
            var W=Sum>0f?(D4-D3)/Sum:0f;
            return new(0f,1f-W,W);
        }
        var Total=Va+Vb+Vc;
        if(!(MathF.Abs(Total)>0f)){ return new(1f,0f,0f); }
        var Scale=1f/Total;
        return new(1f-(Vb+Vc)*Scale,Vb*Scale,Vc*Scale);
    }
    /// <summary>2 本の線分の最も近い点の、それぞれの線分の中の割合。</summary>
    internal static (float S,float T) OnSegments(Vector3 P1,Vector3 Q1,Vector3 P2,Vector3 Q2){
        var D1=Q1-P1;var D2=Q2-P2;var R=P1-P2;
        var A=D1.LengthSquared();var E=D2.LengthSquared();var F=Vector3.Dot(D2,R);
        if(A<=1e-14f&&E<=1e-14f){ return (0f,0f); }
        if(A<=1e-14f){ return (0f,Math.Clamp(F/E,0f,1f)); }
        var C=Vector3.Dot(D1,R);
        if(E<=1e-14f){ return (Math.Clamp(-C/A,0f,1f),0f); }
        var B=Vector3.Dot(D1,D2);
        var Denominator=A*E-B*B;
        var S=Denominator>1e-14f?Math.Clamp((B*F-C*E)/Denominator,0f,1f):0f;
        var T=(B*S+F)/E;
        if(T<0f){ return (Math.Clamp(-C/A,0f,1f),0f); }
        if(T>1f){ return (Math.Clamp((B-C)/A,0f,1f),1f); }
        return (S,T);
    }
}
