using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Rendering;
/// <summary>
/// 仕上げの色の補正。画面全体・暗い所・中間・明るい所のそれぞれに、鮮やかさ・明暗の差・ガンマ・掛ける色・足す色を持つ。
/// 画面全体の値は、ほかの 3 つに重ねて掛かる。計算は、線形の広い色域（ACEScg）で行う。
/// </summary>
[InlineArray(Areas*Kinds+1)]
public struct ColorGrading:IEquatable<ColorGrading>{
    /// <summary>場所の種類の数。番号の順に、全体・暗い所・中間・明るい所。</summary>
    public const int Areas=4;
    /// <summary>値の種類の数。番号の順に、鮮やかさ・明暗の差・ガンマ・掛ける色・足す色。</summary>
    public const int Kinds=5;
    /// <summary>GPU へ渡す行の数。暗い所・中間・明るい所の値と、境目の明るさ。</summary>
    public const int Rows=(Areas-1)*Kinds+1;
    private const int Limits=Areas*Kinds,Offset=Kinds-1,Gamma=2;
    private Vector4 First;
    /// <summary>何も変えない値。暗い所は輝度 0.09 まで、明るい所は 0.5 から始まり 1 で完全に効く。</summary>
    public static ColorGrading Unchanged{get;}=CreateUnchanged();
    private static ColorGrading CreateUnchanged(){
        var Result=default(ColorGrading);
        for(var Index=0;Index<Limits;Index++){
            if(Index%Kinds!=Offset){Result[Index]=new(1f,1f,1f,0f);}
        }
        Result[Limits]=new(0.09f,0.5f,1f,0f);
        return Result;
    }
    /// <summary>
    /// 「全体|暗い所|中間|明るい所|境目」を読む。1 つの場所は「鮮やかさ;明暗の差;ガンマ;掛ける色;足す色」で、どれも「赤,緑,青」。
    /// 境目は「暗い所の上の端,明るい所の下の端,明るい所の上の端」の輝度。書いていない所は、何も変えない。
    /// </summary>
    public static ColorGrading Parse(string Text){
        var Result=Unchanged;
        if(string.IsNullOrWhiteSpace(Text)){return Result;}
        var Parts=Text.Split('|');
        if(Parts.Length>Areas+1){throw new FormatException(T($"色の補正は「全体|暗い所|中間|明るい所|境目」で書く：{Text}",$"Write color correction as \"global|shadows|midtones|highlights|boundaries\": {Text}",$"Escribe la corrección de color como \"global|sombras|medios|luces|límites\": {Text}",$"色彩校正按「整体|暗部|中间|亮部|分界」书写：{Text}",$"색 보정은 \"전체|어두운 곳|중간|밝은 곳|경계\"로 씁니다: {Text}"));}
        for(var Area=0;Area<Parts.Length;Area++){
            var Cells=Parts[Area].Split(';');
            var Most=Kinds;
            if(Area==Areas){Most=1;}
            if(Cells.Length>Most){throw new FormatException(T($"色の補正の値が多すぎる：{Parts[Area]}",$"Too many color correction values: {Parts[Area]}",$"Demasiados valores de corrección de color: {Parts[Area]}",$"色彩校正的值过多：{Parts[Area]}",$"색 보정 값이 너무 많습니다: {Parts[Area]}"));}
            for(var Kind=0;Kind<Cells.Length;Kind++){
                if(string.IsNullOrWhiteSpace(Cells[Kind])){continue;}
                var Numbers=Cells[Kind].Split(',');
                if(Numbers.Length!=3){throw new FormatException(T($"色の補正の値は「赤,緑,青」で書く：{Cells[Kind]}",$"Write a color correction value as \"red,green,blue\": {Cells[Kind]}",$"Escribe un valor de corrección de color como \"rojo,verde,azul\": {Cells[Kind]}",$"色彩校正的值按「红,绿,蓝」书写：{Cells[Kind]}",$"색 보정 값은 \"빨강,초록,파랑\"으로 씁니다: {Cells[Kind]}"));}
                float Number(int At)=>float.Parse(Numbers[At],NumberStyles.Float,CultureInfo.InvariantCulture);
                Result[Area*Kinds+Kind]=new(Number(0),Number(1),Number(2),0f);
            }
        }
        return Result;
    }
    /// <summary><paramref name="From"/> から <paramref name="To"/> へ、割合 <paramref name="Weight"/> だけ近づけた値。</summary>
    public static ColorGrading Mix(in ColorGrading From,in ColorGrading To,float Weight){
        var Result=From;
        for(var Index=0;Index<=Limits;Index++){Result[Index]=Vector4.Lerp(From[Index],To[Index],Weight);}
        return Result;
    }
    public readonly bool IsValid{
        get{
            foreach(var Value in this){
                if(!(Vector4.Clamp(Value,new(-100f),new(100f))==Value)){return false;}
            }
            return true;
        }
    }
    /// <summary>全体の値を暗い所・中間・明るい所に重ねて、GPU へ渡す行にする。最後の行の W は、補正があるという印の 1。</summary>
    public readonly void Write(Span<Vector4>Target){
        for(var Area=1;Area<Areas;Area++){
            for(var Kind=0;Kind<Kinds;Kind++){
                var (All,Own)=(this[Kind],this[Area*Kinds+Kind]);
                var Value=All*Own;
                if(Kind==Offset){Value=All+Own;}
                if(Kind==Gamma){Value=Vector4.Max(Value,new(0.01f));}
                Target[(Area-1)*Kinds+Kind]=Value;
            }
        }
        Target[Rows-1]=this[Limits] with{W=1f};
    }
    public readonly bool Equals(ColorGrading Other)=>((ReadOnlySpan<Vector4>)this).SequenceEqual(Other);
    public override readonly bool Equals(object?Value)=>Value is ColorGrading Other&&this.Equals(Other);
    public override readonly int GetHashCode(){
        var Hash=new HashCode();
        foreach(var Value in this){Hash.Add(Value);}
        return Hash.ToHashCode();
    }
    public static bool operator==(ColorGrading Left,ColorGrading Right)=>Left.Equals(Right);
    public static bool operator!=(ColorGrading Left,ColorGrading Right)=>!Left.Equals(Right);
}
