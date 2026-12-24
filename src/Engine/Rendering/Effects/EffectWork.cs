using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>置いた物 1 つから、置いたときに 1 度だけ生まれる粒。</summary>
/// <param name="Row">置いた物の行。</param>
/// <param name="Seed">置いた物の種。行が別の物に使い回されたことを、見分けるために使う。</param>
/// <param name="Serial">最初の粒の通し番号。</param>
/// <param name="Kind">生まれる段の番号。</param>
public readonly record struct EffectBurst(int Row,uint Seed,uint Serial,int Kind,int Count);

/// <summary>置いた物 1 つの、立体の格子の箱。</summary>
/// <param name="Row">箱の記録がある行。</param>
/// <param name="Slot">箱の置き場の番号。</param>
/// <param name="Version">箱を作り直すたびに変わる番号。変わったら、前の値を捨てる。</param>
public readonly record struct EffectBoxPlace(int Row,int Slot,int CountR,int CountU,int CountF,uint Version) {
    public int Count=>this.CountR*this.CountU*this.CountF;
}

/// <summary>描く煙か水の箱 1 つ。</summary>
/// <param name="Drawing">描く段の番号。</param>
/// <param name="Center">描画空間での中心。</param>
/// <param name="Color">煙や水の反射率。</param>
/// <param name="Strength">煙では、いちばん熱い所の明るさ（nit）。水では、1 m あたりの濁り。</param>
public readonly record struct EffectFogPlace(EffectBoxPlace Box,int Drawing,Vector3 Center,Vector3 Size,Vector3 Color,float Strength) {
    /// <summary><c>Drawn</c> の中の、箱の先頭の語。</summary>
    public uint DrawnAt(EffectProgram Program)=>(uint)this.Box.Slot*(uint)Program.Boxes!.Cells*EffectSizes.FogWords;
}

/// <summary>1 刻み分の、GPU に渡す値。<see cref="Given"/> には、置いた物の行、生まれる記録、出来事の値、曲線の表が続く。</summary>
public sealed class EffectTick {
    /// <summary>1 から増える番号。間が空いたことを、GPU の側が見つけるために使う。</summary>
    public required ulong Number { get; init; }
    public required float Step { get; init; }
    public required int Rows { get; init; }
    public required int BirthsAt { get; init; }
    public required int Births { get; init; }
    /// <summary>生まれる粒の合計。</summary>
    public required int Born { get; init; }
    /// <summary>曲線の表の先頭。</summary>
    public int TablesAt { get; init; }
    public required uint[]Given { get; init; }
    /// <summary>生まれる記録のうち、置いたときに 1 度だけの物。</summary>
    public EffectBurst[]Bursts { get; init; }=[];
    /// <summary>この刻みに進める箱。</summary>
    public EffectBoxPlace[]Boxes { get; init; }=[];
    /// <summary><see cref="ReturnTo"/> が置き場の始めの、何もない所を指すときの番号。</summary>
    public const int Start=-1;
    public const int NoSlot=-1;
    /// <summary>この刻みを進める前に、GPU の置き場を戻す写しの番号。続きから進めるなら null。</summary>
    public int?ReturnTo { get; init; }
    /// <summary>この刻みを進めた後に、GPU の置き場の写しを残す番号。残さなければ <see cref="NoSlot"/>。</summary>
    public int KeepAs { get; init; }=NoSlot;
    /// <summary>生まれる記録 1 つの語の数。始まりの番号、行、通し番号、段の番号と出来事の値の場所。</summary>
    private const int BirthWords=4;
    private const int EventShift=4;

    /// <summary>写しの扱いだけを変えた、同じ刻み。</summary>
    public EffectTick With(int?ReturnTo,int KeepAs)=>new(){
        Number=this.Number,Step=this.Step,Rows=this.Rows,BirthsAt=this.BirthsAt,Births=this.Births,Born=this.Born,TablesAt=this.TablesAt,Given=this.Given,Bursts=this.Bursts,Boxes=this.Boxes,
        ReturnTo=ReturnTo,KeepAs=KeepAs
    };
    /// <summary>飛ばされた刻みの <paramref name="Late"/> を、この刻みで先に生む。もうない物の分は捨てる。</summary>
    internal EffectTick With(EffectProgram Program,EffectBurst[]Late){
        var Kept=Late.Where(Item=>Item.Row<this.Rows&&this.Given[Item.Row*Program.RowWords]!=0u&&this.Given[Item.Row*Program.RowWords+1]==Item.Seed).ToArray();
        if(Kept.Length==0){ return this; }
        var Moved=Kept.Length*BirthWords;
        var Given=new uint[this.Given.Length+Moved];
        this.Given.AsSpan(0,this.BirthsAt).CopyTo(Given);
        this.Given.AsSpan(this.BirthsAt).CopyTo(Given.AsSpan(this.BirthsAt+Moved));
        var Born=0;
        for(var Index=0;Index<Kept.Length;Index++){
            var Record=Given.AsSpan(this.BirthsAt+Index*BirthWords,BirthWords);
            Record[0]=(uint)Born;
            Record[1]=(uint)Kept[Index].Row;
            Record[2]=Kept[Index].Serial;
            Record[3]=(uint)Kept[Index].Kind|(uint)(this.BirthsAt+Moved)<<EventShift;
            Born=Math.Min(Born+Kept[Index].Count,Program.Capacity);
        }
        for(var Index=Kept.Length;Index<Kept.Length+this.Births;Index++){
            var Record=Given.AsSpan(this.BirthsAt+Index*BirthWords,BirthWords);
            Record[0]=(uint)Math.Min(Record[0]+Born,Program.Capacity);
            Record[3]+=(uint)Moved<<EventShift;
        }
        return new(){
            Number=this.Number,Step=this.Step,Rows=this.Rows,BirthsAt=this.BirthsAt,Births=this.Births+Kept.Length,Born=Math.Min(this.Born+Born,Program.Capacity),
            TablesAt=this.TablesAt+Moved,Given=Given,Bursts=[..Kept,..this.Bursts],Boxes=this.Boxes
        };
    }
}

/// <summary>効果 1 種類の、1 フレーム分の仕事。</summary>
public sealed class EffectWork {
    public required EffectProgram Program { get; init; }
    /// <summary>時刻を外から決める効果の、置き場の持ち主。ほかの物と置き場を分け合う効果では null。</summary>
    public object?Owner { get; init; }
    /// <summary>GPU の置き場を見分ける印。同じ物を渡し続ける間、置き場が残る。</summary>
    public object Key=>this.Owner??this.Program;
    /// <summary>前の <see cref="EffectWork"/> より後の刻み。古い順。</summary>
    public required EffectTick[]Ticks { get; init; }
    /// <summary>描くときの、置いた物の行。すぐ後ろに、曲線の表が続く。状態を持たない粒では、その後ろに、置いた物ごとの記録（始まりの番号、行、数、寿命の刻み）が続く。</summary>
    public required uint[]Rows { get; init; }
    public required int RowCount { get; init; }
    /// <summary>状態を持たない粒の、記録の先頭と数、描く粒の合計。</summary>
    public int BirthsAt { get; init; }
    public int Births { get; init; }
    public int Born { get; init; }
    /// <summary>最後の 2 刻みの間のどこを描くか（0～1）。</summary>
    public required float Alpha { get; init; }
    /// <summary>描く順を決めるための、置いた物の場所（描画空間）。奥を隠す粒だけで使う。</summary>
    public required Vector3[]Centers { get; init; }
    /// <summary>描く段ごとの形。形を置かない段では null。</summary>
    public EffectShape?[]Shapes { get; init; }=[];
    /// <summary>描く煙の箱。</summary>
    public EffectFogPlace[]Fogs { get; init; }=[];
    /// <summary>刻みだけを入れ替えた、同じ仕事。</summary>
    public EffectWork With(EffectTick[]Ticks)=>new(){ Program=this.Program,Owner=this.Owner,Ticks=Ticks,Rows=this.Rows,RowCount=this.RowCount,Alpha=this.Alpha,Centers=this.Centers,BirthsAt=this.BirthsAt,Births=this.Births,Born=this.Born,Shapes=this.Shapes,Fogs=this.Fogs };
}
