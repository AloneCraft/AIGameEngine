namespace AIGameEngine.GiReference;

/// <summary>
/// 標準の PBR の材質。拡散は Lambert、つやは GGX（Smith の相関つきの遮り、Schlick のフレネル）で、エンジンの標準の材質と同じ式を別に書いた。
/// 独自の計算を持つ材質には対応しない。
/// </summary>
internal sealed class Material{
    /// <summary>エンジンが使う粗さの下限。</summary>
    private const double MinimumRoughness=0.045;
    private const double DielectricReflectance=0.04;
    private readonly Vector Diffuse,Reflectance;
    private readonly double Alpha2;
    private readonly bool Matte;
    /// <summary>面が出す光の輝度（nit）。面の両側へ出す。</summary>
    internal readonly Vector Emission;

    internal Material(Vector Color,double Roughness=1,double Metallic=0,Vector Emission=default,bool Matte=false){
        this.Emission=Emission;
        this.Matte=Matte;
        this.Diffuse=Color*(1-Metallic);
        this.Reflectance=Vector.Gray(DielectricReflectance*(1-Metallic))+Color*Metallic;
        var Alpha=Math.Max(Roughness,MinimumRoughness);
        Alpha*=Alpha;
        this.Alpha2=Alpha*Alpha;
        if(Matte){this.Diffuse=Color;}
    }

    /// <summary>つやの無い、完全な拡散の面。式で答えが分かる場面だけで使う。</summary>
    internal static Material Lambert(Vector Color,Vector Emission=default)=>new(Color,1,0,Emission,true);

    /// <summary>光が目へ向かう割合。拡散とつやに分ける。入る光の傾き（余弦）は掛けていない。</summary>
    internal (Vector Diffuse,Vector Specular) Evaluate(Vector N,Vector V,Vector L){
        var NDotL=Vector.Dot(N,L);
        var NDotV=Vector.Dot(N,V);
        if(NDotL<=0||NDotV<=0){return default;}
        if(this.Matte){return (this.Diffuse/Math.PI,default);}
        var H=(V+L).Normalized;
        var Fresnel=this.Fresnel(Math.Clamp(Vector.Dot(V,H),0,1));
        var Masking=NDotL*Math.Sqrt(NDotV*NDotV*(1-this.Alpha2)+this.Alpha2)+NDotV*Math.Sqrt(NDotL*NDotL*(1-this.Alpha2)+this.Alpha2);
        return ((Vector.One-Fresnel)*this.Diffuse/Math.PI,Fresnel*(this.Distribution(Vector.Dot(N,H))*0.5/Masking));
    }

    private Vector Fresnel(double VDotH)=>this.Reflectance+(Vector.One-this.Reflectance)*Precise.Power5(1-VDotH);

    private double Distribution(double NDotH){
        var Denominator=NDotH*NDotH*(this.Alpha2-1)+1;
        return this.Alpha2/(Math.PI*Denominator*Denominator);
    }

    /// <summary>つやの向きを選ぶ割合。拡散だけの面は 0、金属は 1。</summary>
    internal double SpecularChance(double NDotV){
        if(this.Matte){return 0;}
        var Specular=this.Fresnel(NDotV).Luminance;
        var Rest=this.Diffuse.Luminance*(1-Specular);
        if(Rest<=0){return 1;}
        return Math.Clamp(Specular/(Specular+Rest),0.1,0.9);
    }

    /// <summary><see cref="Sample"/> がこの向きを選ぶ確率の密度（1 sr あたり）。</summary>
    internal double Density(Vector N,Vector V,Vector L,double SpecularChance){
        var NDotL=Vector.Dot(N,L);
        var NDotV=Vector.Dot(N,V);
        if(NDotL<=0||NDotV<=0){return 0;}
        var Result=(1-SpecularChance)*NDotL/Math.PI;
        if(SpecularChance>0){
            var H=(V+L).Normalized;
            Result+=SpecularChance*this.Distribution(Vector.Dot(N,H))*0.5/(NDotV+Math.Sqrt(this.Alpha2+(1-this.Alpha2)*NDotV*NDotV));
        }
        return Result;
    }

    /// <summary>次に調べる向きを選ぶ。面の裏へ向かう向きも返すので、呼び出し側で捨てる。</summary>
    internal Vector Sample(Vector N,Vector V,double SpecularChance,double Choice,(double A,double B) At){
        var (X,Y)=N.Tangents();
        if(Choice>=SpecularChance){
            var Radius=Math.Sqrt(At.A);
            var (Sin,Cos)=Precise.SinCosTurns(At.B);
            return X*(Radius*Cos)+Y*(Radius*Sin)+N*Math.Sqrt(Math.Max(0,1-At.A));
        }
        // 目から見える細かい面だけを選ぶ（Heitz 2018）。
        var Alpha=Math.Sqrt(this.Alpha2);
        var Stretched=new Vector(Vector.Dot(V,X)*Alpha,Vector.Dot(V,Y)*Alpha,Vector.Dot(V,N)).Normalized;
        var (S,T)=Stretched.Tangents();
        var R=Math.Sqrt(At.A);
        var (Sine,Cosine)=Precise.SinCosTurns(At.B);
        var P=R*Cosine;
        var Blend=0.5*(1+Stretched.Z);
        // Tangents の 2 つの軸は、上向きの軸と平行とは限らない。見えない側を縮める向きを、上向きの軸から作り直す。
        var Flat=Stretched.X*Stretched.X+Stretched.Y*Stretched.Y;
        if(Flat>0){
            S=new Vector(-Stretched.Y,Stretched.X,0)/Math.Sqrt(Flat);
            T=Vector.Cross(Stretched,S);
        }
        var Q=(1-Blend)*Math.Sqrt(Math.Max(0,1-P*P))+Blend*R*Sine;
        var Micro=S*P+T*Q+Stretched*Math.Sqrt(Math.Max(0,1-P*P-Q*Q));
        var Local=new Vector(Micro.X*Alpha,Micro.Y*Alpha,Math.Max(0,Micro.Z)).Normalized;
        var H=X*Local.X+Y*Local.Y+N*Local.Z;
        return H*(2*Vector.Dot(V,H))-V;
    }
}
