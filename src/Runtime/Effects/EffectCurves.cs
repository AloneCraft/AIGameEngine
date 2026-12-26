using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>
/// 寿命の間に変わる数。粒ごとのばらつきも持てる。効果の値として宣言し、段の中で <see cref="At"/> を呼ぶ。
/// 点は「寿命の割合 値」をカンマで並べて書き、間は直線で結ぶ。例: <c>"0 0.03, 1 0"</c>。数 1 つなら、ずっとその値になる。
/// 点の数や形を変えても、GPU の計算は翻訳し直さない。
/// </summary>
public struct OverLife {
    /// <summary>値の曲線。「寿命の割合 値」をカンマで並べる。例: "0 0.03, 1 0"。数 1 つなら一定。</summary>
    public string?Keys;
    /// <summary>粒ごとにばらつかせるときの、上の端の曲線。空なら、ばらつかない。</summary>
    public string?High;

    public static implicit operator OverLife(float Value)=>new(){ Keys=CurveTable.Text(Value) };
    /// <summary>寿命によらず、粒ごとに 2 つの数の間のどこかになる。</summary>
    public static OverLife Between(float Low,float High)=>new(){ Keys=CurveTable.Text(Low),High=CurveTable.Text(High) };

    /// <param name="Life">寿命の割合（0～1）。</param>
    /// <param name="Spread">粒ごとに決めた乱数（0～1）。0 なら <see cref="Keys"/>、1 なら <see cref="High"/> の値になる。</param>
    public readonly float At(float Life,float Spread=0f)=>CurveTable.Read(CurveTable.Of(this.Keys,this.High,1),Life,Spread,1,0);
}

/// <summary><see cref="OverLife"/> の、数 3 つの版。色や向きに使う。点は「寿命の割合 X Y Z」と書く。例: <c>"0 1 0.6 0.2, 1 0 0 0"</c>。</summary>
public struct OverLife3 {
    /// <summary>値の曲線。「寿命の割合 X Y Z」をカンマで並べる。例: "0 1 0.6 0.2, 1 0 0 0"。数 3 つなら一定。</summary>
    public string?Keys;
    /// <summary>粒ごとにばらつかせるときの、上の端の曲線。空なら、ばらつかない。</summary>
    public string?High;

    public static implicit operator OverLife3(Vector3 Value)=>new(){ Keys=CurveTable.Text(Value) };
    /// <summary>寿命によらず、粒ごとに 2 つの値を結ぶ線の上のどこかになる。</summary>
    public static OverLife3 Between(Vector3 Low,Vector3 High)=>new(){ Keys=CurveTable.Text(Low),High=CurveTable.Text(High) };

    /// <inheritdoc cref="OverLife.At"/>
    public readonly Vector3 At(float Life,float Spread=0f){
        var Table=CurveTable.Of(this.Keys,this.High,3);
        return new(CurveTable.Read(Table,Life,Spread,3,0),CurveTable.Read(Table,Life,Spread,3,1),CurveTable.Read(Table,Life,Spread,3,2));
    }
}

/// <summary>
/// 曲線を、等しい間隔の値の列に直した表。前半が下の端、後半が上の端。CPU と GPU が同じ表を読むので、答えが合う。
/// 表の大きさは点の数によらないので、点を変えても GPU の計算は変わらない。
/// </summary>
internal static class CurveTable {
    /// <summary>寿命を分ける数。</summary>
    internal const int Steps=64;
    internal const int Samples=Steps+1;
    /// <summary>覚えておく表の数。毎フレーム違う曲線を作るゲームでも、メモリーが増え続けない。</summary>
    private const int MaximumKept=1024;
    private static readonly ConcurrentDictionary<(string Low,string High,int Size),float[]>Kept=new();

    internal static string Text(float Value)=>Value.ToString("R",CultureInfo.InvariantCulture);
    internal static string Text(Vector3 Value)=>Text(Value.X)+" "+Text(Value.Y)+" "+Text(Value.Z);

    /// <param name="Size">1 点の数の個数。</param>
    /// <returns>値がないときは、空の列。</returns>
    internal static float[]Of(string?Low,string?High,int Size){
        if(string.IsNullOrWhiteSpace(Low)){ return []; }
        if(string.IsNullOrWhiteSpace(High)){ High=Low; }
        if(Kept.TryGetValue((Low,High,Size),out var Found)){ return Found; }
        var Made=new float[2*Samples*Size];
        Fill(Low,Size,Made.AsSpan(0,Samples*Size));
        Fill(High,Size,Made.AsSpan(Samples*Size));
        if(Kept.Count>=MaximumKept){ Kept.Clear(); }
        return Kept.GetOrAdd((Low,High,Size),Made);
    }

    private static void Fill(string Text,int Size,Span<float>Target){
        var Keys=Parse(Text,Size);
        var Next=0;
        for(var Index=0;Index<Samples;Index++){
            var Life=Index/(float)Steps;
            while(Next<Keys.Length&&Keys[Next][0]<=Life){ Next++; }
            var Before=Keys[Math.Max(Next-1,0)];
            var After=Keys[Math.Min(Next,Keys.Length-1)];
            var Part=0f;
            if(After[0]>Before[0]){ Part=(Life-Before[0])/(After[0]-Before[0]); }
            for(var Item=0;Item<Size;Item++){ Target[Index*Size+Item]=Before[1+Item]*(1f-Part)+After[1+Item]*Part; }
        }
    }
    /// <summary>点ごとの「寿命の割合、値…」。</summary>
    internal static float[][]Parse(string Text,int Size){
        var Parts=Text.Split(',');
        var Keys=new float[Parts.Length][];
        for(var Index=0;Index<Parts.Length;Index++){
            var Words=Parts[Index].Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            var Numbers=new float[Words.Length];
            for(var Word=0;Word<Words.Length;Word++){
                if(!float.TryParse(Words[Word],NumberStyles.Float,CultureInfo.InvariantCulture,out Numbers[Word])||!float.IsFinite(Numbers[Word])){ throw Wrong(Text,$"'{Words[Word]}' is not a number"); }
            }
            if(Parts.Length==1&&Numbers.Length==Size){
                Numbers=[0f,..Numbers];
            }else if(Numbers.Length!=Size+1){
                throw Wrong(Text,$"each key needs {Size+1} numbers: the part of the life (0 to 1), then {Size} value(s)");
            }
            if(Numbers[0] is <0f or >1f||Index>0&&Numbers[0]<Keys[Index-1][0]){ throw Wrong(Text,"the first number of each key must be 0 to 1, and cannot go back"); }
            Keys[Index]=Numbers;
        }
        return Keys;
    }
    private static FormatException Wrong(string Text,string Reason)=>new($"The curve \"{Text}\" cannot be read: {Reason}. Example: \"0 0.03, 1 0\".");

    /// <summary>表から、数 1 つを読む。GPU の計算（<c>ReadCurve</c>）と同じ順で計算する。</summary>
    internal static float Read(float[]Table,float Life,float Spread,int Size,int Item){
        if(Table.Length==0){ return 0f; }
        var Place=0f;
        if(Life>0f){ Place=MathF.Min(Life,1f)*Steps; }
        var First=Math.Min((int)Place,Steps-1);
        var Part=Place-First;
        var At=First*Size+Item;
        var Low=Table[At]*(1f-Part)+Table[At+Size]*Part;
        At+=Samples*Size;
        var High=Table[At]*(1f-Part)+Table[At+Size]*Part;
        return Low*(1f-Spread)+High*Spread;
    }
}
