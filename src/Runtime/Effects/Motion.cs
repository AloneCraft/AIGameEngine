using System.Numerics;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Effects;

/// <summary>粒を動かす部品。どれもただの静的メソッドで、ゲームやプラグインも同じ形で足せる。</summary>
public static class Motion {
    /// <summary>速さの分だけ進める。</summary>
    public static void Move(ref Vector3 Position,Vector3 Velocity,float Step)=>Position+=Velocity*Step;
    /// <summary>重力の向きへ引く。負なら浮き上がる。</summary>
    /// <param name="Gravity">加速度（m/s²）。</param>
    public static void Fall(ref Vector3 Velocity,float Gravity,float Step)=>Velocity+=GravityQuery.VisualToward(Gravity)*Step;
    /// <summary>空気の抵抗。周りの空気の速さへ近づける。</summary>
    /// <param name="Strength">1 秒あたりの強さ。大きいほど早く空気に乗る。</param>
    public static void Drag(ref Vector3 Velocity,Vector3 Air,float Strength,float Step)=>Velocity=Vector3.Lerp(Air,Velocity,MathF.Exp(-Strength*Step));
    /// <summary>点へ引き寄せる。</summary>
    public static void Attract(ref Vector3 Velocity,Vector3 Position,Vector3 Target,float Strength,float Step){
        var Away=Target-Position;
        Velocity+=Away*(Strength*Step/MathF.Max(Away.Length(),0.0001f));
    }
    /// <summary>点を通る上向きの軸のまわりを回す。</summary>
    public static void Orbit(ref Vector3 Velocity,Vector3 Position,Vector3 Center,float Strength,float Step){
        var Out=Position-Center;
        var Across=new Vector3(-Out.Z,0f,Out.X);
        Velocity+=Across*(Strength*Step/MathF.Max(Across.Length(),0.0001f));
    }

    /// <summary>場面の表面にぶつける。めり込んだ分を押し出し、向かっていく速さを返す。<see cref="Move"/> の後に置く。</summary>
    /// <param name="Radius">粒の半径（m）。</param>
    /// <param name="Bounce">はね返る強さ（0～1）。0 なら、表面に沿ってすべる。</param>
    /// <param name="Friction">表面に沿う速さが、1 回当たるごとに減る割合（0～1）。</param>
    /// <returns>当たったか。</returns>
    public static bool Collide(ref Vector3 Position,ref Vector3 Velocity,in SceneSurface Scene,float Radius,float Bounce,float Friction){
        var Near=Scene.At(Position);
        var Gap=Near.Distance-Radius;
        if(Gap>=0f){ return false; }
        Position-=Near.Normal*Gap;
        var Relative=Velocity-Near.Velocity;
        var Toward=Vector3.Dot(Relative,Near.Normal);
        if(Toward>=0f){ return false; }
        var Along=Relative-Near.Normal*Toward;
        Velocity=Near.Velocity+Along*(1f-Friction)-Near.Normal*(Toward*Bounce);
        return true;
    }

    /// <summary>場所と時刻で決まる、うねる空気の速さ。集まりも散りもしないので、粒が 1 か所に固まらない。</summary>
    /// <param name="Detail">細かさ（1/m）。</param>
    public static Vector3 Turbulence(Vector3 Position,float Detail,float Time){
        const float Offset=0.1f;
        var At=Position*Detail+new Vector3(0f,Time,0f);
        var X=new Vector3(Offset,0f,0f);
        var Y=new Vector3(0f,Offset,0f);
        var Z=new Vector3(0f,0f,Offset);
        var AcrossX=Flow(At+X)-Flow(At-X);
        var AcrossY=Flow(At+Y)-Flow(At-Y);
        var AcrossZ=Flow(At+Z)-Flow(At-Z);
        return new Vector3(AcrossY.Z-AcrossZ.Y,AcrossZ.X-AcrossX.Z,AcrossX.Y-AcrossY.X)*(1f/(2f*Offset));
    }
    /// <summary>場所からなめらかに変わる、3 つの値。どれも -1 から 1。</summary>
    public static Vector3 Flow(Vector3 At){
        var Base=new Vector3(MathF.Floor(At.X),MathF.Floor(At.Y),MathF.Floor(At.Z));
        var Part=At-Base;
        Part=Part*Part*(new Vector3(3f)-2f*Part);
        var X=(int)Base.X;
        var Y=(int)Base.Y;
        var Z=(int)Base.Z;
        var Sum=Vector3.Zero;
        for(var Corner=0;Corner<8;Corner++){
            var I=Corner&1;
            var J=Corner>>1&1;
            var K=Corner>>2;
            Sum+=Lattice(X+I,Y+J,Z+K)*(Weight(Part.X,I)*Weight(Part.Y,J)*Weight(Part.Z,K));
        }
        return Sum;
    }
    private static float Weight(float Part,int Far){
        if(Far==0){ return 1f-Part; }
        return Part;
    }
    private static Vector3 Lattice(int X,int Y,int Z){
        var A=(uint)X*1664525u+1013904223u;
        var B=(uint)Y*1664525u+1013904223u;
        var C=(uint)Z*1664525u+1013904223u;
        A+=B*C;
        B+=C*A;
        C+=A*B;
        A^=A>>16;
        B^=B>>16;
        C^=C>>16;
        A+=B*C;
        B+=C*A;
        C+=A*B;
        const float Scale=2f/16777216f;
        return new Vector3((A>>8)*Scale,(B>>8)*Scale,(C>>8)*Scale)-Vector3.One;
    }
}
