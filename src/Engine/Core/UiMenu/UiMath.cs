using System.Numerics;
namespace CSharpGameEngine.Ui;
/// <summary>
/// 画面の並べ方と動きに使う計算。どの環境でも、1 桁も違わない答えを出す。
/// <c>System.Numerics</c> の同じ名前の計算は、掛け算と足し算を 1 度に丸める命令がある環境だけ、最後の桁が変わる。三角関数も、環境の部品で最後の桁が変わる。
/// </summary>
internal static class UiMath {
    /// <summary>小数点から下を捨てる。整数に入らない大きさは、一番近い整数にする。C# の変換は、入らない時の答えが環境で変わる。</summary>
    internal static int Whole(float Value){
        if(Value>=2147483648f){ return int.MaxValue; }
        if(Value<=-2147483648f){ return int.MinValue; }
        if(float.IsNaN(Value)){ return 0; }
        return (int)Value;
    }
    internal static Vector2 Lerp(Vector2 From,Vector2 To,float Share)=>From*(1f-Share)+To*Share;
    internal static Vector4 Lerp(Vector4 From,Vector4 To,float Share)=>From*(1f-Share)+To*Share;
    internal static Vector2 Transform(Vector2 Point,in Matrix3x2 Turn)=>
        new(Point.X*Turn.M11+Point.Y*Turn.M21+Turn.M31,Point.X*Turn.M12+Point.Y*Turn.M22+Turn.M32);
    /// <summary><paramref name="First"/> を先に、<paramref name="Second"/> を後にかける。</summary>
    internal static Matrix3x2 Multiply(in Matrix3x2 First,in Matrix3x2 Second)=>new(
        First.M11*Second.M11+First.M12*Second.M21,First.M11*Second.M12+First.M12*Second.M22,
        First.M21*Second.M11+First.M22*Second.M21,First.M21*Second.M12+First.M22*Second.M22,
        First.M31*Second.M11+First.M32*Second.M21+Second.M31,First.M31*Second.M12+First.M32*Second.M22+Second.M32);
    /// <summary>拡大してから動かす。</summary>
    internal static Matrix3x2 ScaleThenMove(float Scale,Vector2 Shift)=>new(Scale,0f,0f,Scale,Shift.X,Shift.Y);
    /// <summary>原点を中心に、時計回り（画面の下が正）へ回す。90 度ごとの答えは、ちょうどになる。</summary>
    internal static Matrix3x2 Rotation(float Degrees){
        var Quarter=MathF.Round(Degrees/90f);
        var Rest=(Degrees-Quarter*90f)*(MathF.PI/180f);
        var Square=Rest*Rest;
        // 残りは ±45 度に収まるので、この項の数で、答えの最後の桁の近くまで合う。
        var S=Rest*(1f-Square/6f*(1f-Square/20f*(1f-Square/42f*(1f-Square/72f))));
        var C=1f-Square/2f*(1f-Square/12f*(1f-Square/30f*(1f-Square/56f*(1f-Square/90f))));
        (S,C)=((long)Quarter&3) switch{ 0=>(S,C),1=>(C,-S),2=>(-S,-C),_=>(-C,S) };
        // 引き算で作り、0 に負の印を付けない。
        return new(0f+C,0f+S,0f-S,0f+C,0f,0f);
    }
    /// <summary><paramref name="Center"/> を中心に、拡大して回し、その後で動かす。</summary>
    internal static Matrix3x2 Around(Vector2 Center,float Degrees,float Scale=1f,Vector2 Shift=default){
        var Turn=Rotation(Degrees);
        (Turn.M11,Turn.M12,Turn.M21,Turn.M22)=(Turn.M11*Scale,Turn.M12*Scale,Turn.M21*Scale,Turn.M22*Scale);
        Turn.Translation=Center+Shift-Transform(Center,in Turn);
        return Turn;
    }
}
