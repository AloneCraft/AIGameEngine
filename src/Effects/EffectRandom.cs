using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>
/// 粒ごとの乱数。置いた物の種、粒の通し番号、何回目に使ったかだけから決まる。
/// 時刻や、ほかの粒を計算する順番は混ざらないので、描画の間隔が変わっても同じ粒が出る。
/// </summary>
public struct EffectRandom(uint Seed,uint Serial,uint Turn=0u) {
    public uint Seed=Seed;
    public uint Serial=Serial;
    /// <summary>使った回数。刻みごとに、違う番号から始まる。</summary>
    public uint Turn=Turn;

    /// <summary>0 以上 1 未満。</summary>
    public float Unit(){
        this.Turn++;
        // 3 つの値を互いに混ぜる（PCG3D）。
        var A=this.Seed*1664525u+1013904223u;
        var B=this.Serial*1664525u+1013904223u;
        var C=this.Turn*1664525u+1013904223u;
        A+=B*C;
        B+=C*A;
        C+=A*B;
        A^=A>>16;
        B^=B>>16;
        C^=C>>16;
        A+=B*C;
        return (A>>8)*(1f/16777216f);
    }
    public float Range(float Low,float High)=>Low+(High-Low)*this.Unit();
    /// <summary>-1 から 1。</summary>
    public float Signed()=>this.Unit()*2f-1f;
    /// <summary>長さ 1 の、かたよりのない向き。</summary>
    public Vector3 OnSphere(){
        var Height=this.Signed();
        var Angle=this.Unit()*MathF.Tau;
        var Radius=MathF.Sqrt(MathF.Max(1f-Height*Height,0f));
        return new(Radius*MathF.Cos(Angle),Height,Radius*MathF.Sin(Angle));
    }
    /// <summary>半径 1 の球の中の、かたよりのない場所。</summary>
    public Vector3 InSphere(){
        var Direction=this.OnSphere();
        return Direction*MathF.Pow(this.Unit(),1f/3f);
    }
    /// <summary>どの成分も -1 から 1 の、箱の中の場所。</summary>
    public Vector3 InBox(){
        var X=this.Signed();
        var Y=this.Signed();
        return new(X,Y,this.Signed());
    }
}
