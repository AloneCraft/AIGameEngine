using System.Numerics;
namespace CSharpGameEngine.Runtime.Deformable;
/// <summary>まっすぐ動く 4 点が、同じ面に乗る時刻を求める。通り抜けは、この時刻にだけ起きる。</summary>
internal static class Coplanar {
    /// <summary>(U0+t·U1)×(V0+t·V1)・(W0+t·W1)=0 になる 0～1 の時刻を、早い順に書く。返すのは個数。</summary>
    internal static int Times(Vector3 U0,Vector3 U1,Vector3 V0,Vector3 V1,Vector3 W0,Vector3 W1,Span<float>Result){
        var N0=Vector3.Cross(U0,V0);
        var N1=Vector3.Cross(U0,V1)+Vector3.Cross(U1,V0);
        var N2=Vector3.Cross(U1,V1);
        var K0=Vector3.Dot(N0,W0);
        var K1=Vector3.Dot(N0,W1)+Vector3.Dot(N1,W0);
        var K2=Vector3.Dot(N1,W1)+Vector3.Dot(N2,W0);
        var K3=Vector3.Dot(N2,W1);
        // 傾きが 0 になる時刻で区切ると、区間の中の解は多くても 1 つになる。
        Span<float>Edge=stackalloc float[4];
        var Edges=0;
        Edge[Edges++]=0f;
        var Qa=3f*K3;var Qb=2f*K2;var Qc=K1;
        if(MathF.Abs(Qa)>1e-24f){
            var Inside=Qb*Qb-4f*Qa*Qc;
            if(Inside>0f){
                var Root=MathF.Sqrt(Inside);
                var First=(-Qb-Root)/(2f*Qa);
                var Second=(-Qb+Root)/(2f*Qa);
                if(First>Second){ (First,Second)=(Second,First); }
                if(First>0f&&First<1f){ Edge[Edges++]=First; }
                if(Second>0f&&Second<1f){ Edge[Edges++]=Second; }
            }
        } else if(MathF.Abs(Qb)>1e-24f){
            var Only=-Qc/Qb;
            if(Only>0f&&Only<1f){ Edge[Edges++]=Only; }
        }
        float Value(float T)=>K0+T*(K1+T*(K2+T*K3));
        var Count=0;
        var Low=0f;
        var LowValue=K0;
        for(var Index=1;Index<=Edges&&Count<Result.Length;Index++){
            var High=Index<Edges?Edge[Index]:1f;
            var HighValue=Value(High);
            if(LowValue==0f){
                Result[Count++]=Low;
            } else if(HighValue!=0f&&(LowValue<0f)!=(HighValue<0f)){
                var Left=Low;var Right=High;
                for(var Step=0;Step<24;Step++){
                    var Middle=(Left+Right)*0.5f;
                    if((Value(Middle)<0f)==(LowValue<0f)){ Left=Middle; } else { Right=Middle; }
                }
                Result[Count++]=(Left+Right)*0.5f;
            }
            Low=High;
            LowValue=HighValue;
        }
        if(LowValue==0f&&Count<Result.Length){ Result[Count++]=1f; }
        return Count;
    }
}
