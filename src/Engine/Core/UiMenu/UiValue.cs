using System.Globalization;
using System.Numerics;
namespace CSharpGameEngine.Ui;
/// <summary>繰り返しの行の元。ECS を知らないここでは、Entity を番号と世代の組で表す。</summary>
public readonly record struct UiRow(int Number,uint Generation);
/// <summary>読んだ値の種類。<see cref="Whole"/> より前は、読めなかった理由。</summary>
public enum UiValueKind:byte {
    /// <summary>その型を持つ Entity が無い。</summary>
    None,
    /// <summary>その型を持つ Entity が 2 個以上あり、1 つに決まらない。</summary>
    Many,
    /// <summary>ビルドした後で画面ファイルに書いた型か項目で、読むコードがまだ無い。</summary>
    Unbuilt,
    /// <summary>無限大のように、画面に出せない数。</summary>
    OutOfRange,
    Whole,Fraction,Flag,Words,Row,
}
/// <summary>ECS から読んだ値 1 つ。整数も小数も <see cref="Int128"/> で持ち、桁を落とさない。</summary>
public readonly struct UiValue {
    /// <summary>小数の、点より下のビット数。既定の論理数と同じ。</summary>
    public const int FractionBits=64;
    /// <summary>整数か、入り切りの 1 と 0 か、小数を 2 の <see cref="FractionBits"/> 乗倍した数。</summary>
    private readonly Int128 Raw;
    private readonly string?Text;
    private UiValue(UiValueKind Kind,Int128 Raw=default,string?Text=null,UiRow Row=default){
        this.Kind=Kind;
        this.Raw=Raw;
        this.Text=Text;
        this.Row=Row;
    }
    public static UiValue None { get; }=new(UiValueKind.None);
    public static UiValue Many { get; }=new(UiValueKind.Many);
    public static UiValue Unbuilt { get; }=new(UiValueKind.Unbuilt);
    public static UiValue OutOfRange { get; }=new(UiValueKind.OutOfRange);
    public static UiValue Whole(Int128 Value)=>new(UiValueKind.Whole,Value);
    /// <summary>無限大のような出せない数は、読めない値にする。</summary>
    public static UiValue Fraction(float Value){
        var Scaled=MathF.ScaleB(Value,FractionBits);
        if(!(MathF.Abs(Scaled)<MathF.ScaleB(1f,127))){ return OutOfRange; }
        return Fixed((Int128)Scaled);
    }
    /// <param name="Raw">2 の <see cref="FractionBits"/> 乗倍した数。</param>
    public static UiValue Fixed(Int128 Raw)=>new(UiValueKind.Fraction,Raw);
    public static UiValue Flag(bool Value){
        if(Value){ return new(UiValueKind.Flag,1); }
        return new(UiValueKind.Flag);
    }
    public static UiValue Words(string?Value)=>new(UiValueKind.Words,Text:Value??"");
    public static UiValue Of(UiRow Value)=>new(UiValueKind.Row,Row:Value);
    public UiValueKind Kind { get; }
    public UiRow Row { get; }
    public bool IsRead=>this.Kind>=UiValueKind.Whole;
    /// <summary>入り切り。入り切りでなければ <see langword="null"/>。</summary>
    public bool?IsOn{
        get{
            if(this.Kind!=UiValueKind.Flag){ return null; }
            return this.Raw!=0;
        }
    }
    /// <summary>整数。整数でなければ <see langword="null"/>。</summary>
    public Int128?Integral{
        get{
            if(this.Kind!=UiValueKind.Whole){ return null; }
            return this.Raw;
        }
    }
    /// <summary>2 の <see cref="FractionBits"/> 乗倍した数。数でないか、大き過ぎれば <see langword="null"/>。</summary>
    public Int128?Scaled{
        get{
            if(this.Kind==UiValueKind.Fraction){ return this.Raw; }
            if(this.Kind!=UiValueKind.Whole||this.Raw<long.MinValue||this.Raw>long.MaxValue){ return null; }
            return this.Raw<<FractionBits;
        }
    }
    /// <summary>計算と並べ方に使う数。数でなければ <see cref="float.NaN"/>。</summary>
    public float Number=>this.Kind switch {
        UiValueKind.Whole=>(float)this.Raw,
        UiValueKind.Fraction=>MathF.ScaleB((float)this.Raw,-FractionBits),
        _=>float.NaN,
    };
    /// <summary>画面に出す字。整数はそのまま、小数は四捨五入して小数第 2 位まで。字にも数にもできなければ <see langword="null"/>。</summary>
    public string?Shown=>this.Kind switch {
        UiValueKind.Whole=>this.Raw.ToString(CultureInfo.InvariantCulture),
        UiValueKind.Fraction=>Rounded(this.Raw),
        UiValueKind.Words=>this.Text,
        _=>null,
    };
    private static string Rounded(Int128 Raw){
        var Sign="";
        var Size=(UInt128)Raw;
        if(Raw<0){
            Sign="-";
            Size=unchecked(UInt128.Zero-Size);
        }
        var Whole=Size>>FractionBits;
        // 2 倍の細かさで切り捨ててから半分にすると、ちょうど真ん中も切り上がる。
        var Hundredths=((int)((UInt128)(ulong)Size*200>>FractionBits)+1)/2;
        if(Hundredths==100){
            Whole++;
            Hundredths=0;
        }
        if(Hundredths==0){
            if(Whole==0){ return "0"; }
            return Sign+Whole.ToString(CultureInfo.InvariantCulture);
        }
        return $"{Sign}{Whole.ToString(CultureInfo.InvariantCulture)}.{Hundredths.ToString("00",CultureInfo.InvariantCulture).TrimEnd('0')}";
    }
    /// <summary>ファイルに書いた数を読む。<c>0.35</c> のような数も、いったん <see cref="float"/> にせずに、桁を落とさない。</summary>
    internal static UiValue Parse(UiJsonNode Json){
        const int MostDigits=18;
        if(Int128.TryParse(Json.Text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var Whole)){ return new(UiValueKind.Whole,Whole); }
        var Point=Json.Text.IndexOf('.');
        if(Point>0&&long.TryParse(Json.Text.AsSpan(0,Point),NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var Front)
            &&Json.Text.Length-Point-1<=MostDigits&&ulong.TryParse(Json.Text.AsSpan(Point+1),NumberStyles.None,CultureInfo.InvariantCulture,out var Back)){
            var Scale=UInt128.One;
            for(var Index=Json.Text.Length-Point-1;Index>0;Index--){ Scale*=10; }
            var Rest=(Int128)((((UInt128)Back<<FractionBits)+Scale/2)/Scale);
            if(Json.Text[0]=='-'){ Rest=-Rest; }
            return Fixed(((Int128)Front<<FractionBits)+Rest);
        }
        return Fraction(Json.Number);
    }
    /// <summary>字の中身。字でなければ <see langword="null"/>。</summary>
    public string?Letters=>this.Text;
    /// <summary>並べ替えに使う順。数、入り切り、字の番号の順で比べる。読めない値は先に来る。</summary>
    internal static int Compare(in UiValue Left,in UiValue Right){
        if(Left.Kind!=Right.Kind){ return Left.Kind.CompareTo(Right.Kind); }
        return Left.Kind switch {
            UiValueKind.Whole or UiValueKind.Fraction or UiValueKind.Flag=>Left.Raw.CompareTo(Right.Raw),
            UiValueKind.Words=>string.CompareOrdinal(Left.Text,Right.Text),
            _=>0,
        };
    }
}
/// <summary>画面 1 枚から見える ECS の値。次に <see cref="UiMenu.Refresh"/> を呼ぶまで、同じ答えを返す。</summary>
public interface IUiValues {
    /// <summary>その型を持つ Entity の全部。番号の順に並べる。読むコードが無い型なら <see langword="null"/>。</summary>
    IReadOnlyList<UiRow>?RowsOf(string Type);
    /// <param name="Row">繰り返しの行なら、その元。そうでなければ、画面を持つ Entity、その型を持つただ 1 つの Entity の順に探す。</param>
    UiValue Read(string Type,string Member,UiRow?Row);
}
/// <summary>値を読めなかった所。</summary>
/// <param name="Member">項目の名前。<c>repeat</c> の型なら空。</param>
public readonly record struct UiUnread(UiPart Part,string Type,string Member,UiValueKind Kind) {
    public override string ToString()=>$"{this.Part.Location}: 「{this.Part.Name}」が使う {this.Type} を読めない。"+this.Kind switch {
        UiValueKind.None=>$"{this.Type} を持つ Entity が 1 つも無い。画面を持つ Entity に付けるか、持つ Entity を 1 つ作る。",
        UiValueKind.Many=>$"{this.Type} を持つ Entity が 2 個以上ある。画面を持つ Entity に付けるか、1 つにする。",
        UiValueKind.OutOfRange=>$"項目 {this.Member} が、画面に出せない数になっている。",
        _ when this.Member.Length>0=>$"項目 {this.Member} を読むコードが無い。ゲームをビルドし直す。",
        _=>"この型を読むコードが無い。ゲームをビルドし直す。",
    };
}
/// <summary>画面が送る知らせ 1 つ。項目の値は、押した時に読み終えている。</summary>
public sealed class UiEvent {
    /// <summary><c>toggle</c> と <c>slider</c> の、新しい値の項目の名前。</summary>
    public const string NewValue="値";
    private readonly Dictionary<string,UiValue>Values;
    internal UiEvent(string Name,UiPart Part,Dictionary<string,UiValue>Values){
        this.Name=Name;
        this.Part=Part;
        this.Values=Values;
    }
    /// <summary>C# のイベントの名前。</summary>
    public string Name { get; }
    public UiPart Part { get; }
    public IEnumerable<string>Items=>this.Values.Keys;
    public UiValue this[string Item]=>this.Values.GetValueOrDefault(Item,UiValue.Unbuilt);
    /// <summary>範囲に収まる整数なら渡す。</summary>
    public bool TryWhole<T>(string Item,out T Value) where T:struct,IBinaryInteger<T>,IMinMaxValue<T>{
        Value=default;
        if(this[Item].Integral is not { }Found||Found<Int128.CreateChecked(T.MinValue)||Found>Int128.CreateChecked(T.MaxValue)){ return false; }
        Value=T.CreateChecked(Found);
        return true;
    }
    public bool TryNumber(string Item,out float Value){
        Value=this[Item].Number;
        return float.IsFinite(Value);
    }
    /// <param name="Value">2 の <see cref="UiValue.FractionBits"/> 乗倍した数。</param>
    public bool TryScaled(string Item,out Int128 Value){
        var Found=this[Item].Scaled;
        Value=Found.GetValueOrDefault();
        return Found is not null;
    }
    public bool TryFlag(string Item,out bool Value){
        var Found=this[Item].IsOn;
        Value=Found==true;
        return Found is not null;
    }
    public bool TryWords(string Item,out string Value){
        var Found=this[Item].Letters;
        Value=Found??"";
        return Found is not null;
    }
    public bool TryRow(string Item,out UiRow Value){
        Value=this[Item].Row;
        return this[Item].Kind==UiValueKind.Row;
    }
}
