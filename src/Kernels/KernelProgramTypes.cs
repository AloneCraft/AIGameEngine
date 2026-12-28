using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace AIGameEngine.Kernels;

/// <summary>書き出す言語。Windows は HLSL、ブラウザーは WGSL、Android は GLSL ES 3.1 を使う。</summary>
public enum KernelLanguage {
    Hlsl,
    Wgsl,
    Glsl,
    /// <summary>GPU の計算機能がない Android（GLSL ES 3.0）。状態を持たない粒の描く計算だけを、頂点の計算として書く。</summary>
    GlslVertex
}

/// <summary>答え合わせのために、最適化を止められるようにする。ふだんは既定のまま使う。</summary>
public sealed class KernelOptions {
    /// <summary>粒ごとに独立した段を、1 回の計算にまとめる。</summary>
    public bool MergeStages { get; set; }=true;
    /// <summary>どの段も読まない値を、置き場から外す。</summary>
    public bool RemoveUnused { get; set; }=true;
}

/// <summary>粒の値 1 つの場所。粒の番号 I の W 番目の語は <c>Data[(Offset+W)*Capacity+I]</c> にある。</summary>
public readonly struct KernelField(string Name,int Offset,int Words) {
    public string Name { get; }=Name;
    public int Offset { get; }=Offset;
    /// <summary>32 ビットの語の数。</summary>
    public int Words { get; }=Words;
}

/// <summary>段へ渡す、粒によらない値。<see cref="KernelProgram.HeaderWords"/> の後ろに、宣言した順で隙間なく並べる。</summary>
public readonly struct KernelInput(string TypeName,int Offset,int Words) {
    public string TypeName { get; }=TypeName;
    /// <summary>見出しも含めた、先頭からの語の数。</summary>
    public int Offset { get; }=Offset;
    public int Words { get; }=Words;
}

/// <summary>格子 1 つの場所。目の番号 I の W 番目の語は <c>Cells[Offset+I*Words+W]</c> にある。</summary>
public readonly struct KernelCells(string TypeName,int Count,int Offset,int Words) {
    public string TypeName { get; }=TypeName;
    public int Count { get; }=Count;
    public int Offset { get; }=Offset;
    public int Words { get; }=Words;
}

/// <summary>計算 1 回の種類。粒が生まれる効果では、寿命と置き場をエンジンが受け持つので、種類ごとに読み書きの形が違う。</summary>
public enum KernelPassKind {
    /// <summary>決まった数の粒を、その場で計算する。</summary>
    Plain,
    /// <summary>刻みの最初。生き残った粒を詰めた一覧から読み、もう一方の置き場へ書く。粒もここで生まれる。</summary>
    Update,
    /// <summary>刻みの続き。同じ場所を書き換える。</summary>
    Continue,
    /// <summary>奥から順に並べるための鍵を書く。</summary>
    Key,
    /// <summary>描く物を書く。</summary>
    Draw,
    /// <summary>立体の格子の目を 1 つずつ進める。置いた物の箱ごとに動かす。</summary>
    Cells,
    /// <summary>立体の格子から、描く煙を書く。</summary>
    Fog
}

/// <summary>GPU の計算 1 回。中の段は、1 つの粒について書いた順に続けて動く。</summary>
public sealed class KernelPass {
    internal KernelPass(KernelPassKind Kind,ImmutableArray<string>Stages,string?DrawnTypeName,int DrawnWords,ImmutableArray<string>Loads,ImmutableArray<string>Stores,ImmutableArray<string>CellReads,ImmutableArray<string>CellAdds){
        this.Kind=Kind;
        this.Stages=Stages;
        this.DrawnTypeName=DrawnTypeName;
        this.DrawnWords=DrawnWords;
        this.Loads=Loads;
        this.Stores=Stores;
        this.CellReads=CellReads;
        this.CellAdds=CellAdds;
    }
    public KernelPassKind Kind { get; }
    public ImmutableArray<string>Stages { get; }
    /// <summary>描く物を返す段なら、その型。粒の番号 I の W 番目の語は <c>Drawn[I*DrawnWords+W]</c> にある。</summary>
    public string?DrawnTypeName { get; }
    public int DrawnWords { get; }
    /// <summary>置き場から読む、粒の値。</summary>
    public ImmutableArray<string>Loads { get; }
    /// <summary>置き場へ戻す、粒の値。</summary>
    public ImmutableArray<string>Stores { get; }
    public ImmutableArray<string>CellReads { get; }
    public ImmutableArray<string>CellAdds { get; }
    /// <summary>立体の格子の段を、1 刻みに動かす回数。</summary>
    public int Turns { get; internal set; }=1;
}

/// <summary>描き方。値は <c>EffectLook</c> と同じ。</summary>
public enum KernelLook {
    Glow,Smoke,Ribbon,Mesh,Fog,Liquid
}

/// <summary>描く段 1 つの、描き方と形の名前。</summary>
public sealed class KernelDrawing(KernelLook Look,string?Mesh,string?Color,string?Strength) {
    public KernelLook Look { get; }=Look;
    public string?Mesh { get; }=Mesh;
    /// <summary>立体の格子を描くか。</summary>
    public bool IsVolume=>this.Look is KernelLook.Fog or KernelLook.Liquid;
    /// <summary>煙や水の反射率と、炎の明るさか水の濁りを持つ、効果の値の名前。</summary>
    public string?Color { get; }=Color;
    public string?Strength { get; }=Strength;
}

/// <summary>効果が持つ立体の格子の、大きさの決め方。</summary>
/// <param name="Words">目 1 つの、刻みをまたいで残す語の数。</param>
/// <param name="Sums">目 1 つの、刻みごとに 0 に戻す語の数。</param>
/// <param name="Cells">箱 1 つの目の数の上限。</param>
/// <param name="Size">箱の大きさを持つ、効果の値の名前。</param>
/// <param name="Resolution">いちばん長い辺の目の数を持つ、効果の値の名前。</param>
public sealed class KernelBoxes(int Words,int Sums,int Cells,int Boxes,string Size,string Resolution) {
    public int Words { get; }=Words;
    public int Sums { get; }=Sums;
    public int Cells { get; }=Cells;
    public int Boxes { get; }=Boxes;
    public string Size { get; }=Size;
    public string Resolution { get; }=Resolution;
}

/// <summary>粒が生まれる段 1 つ。</summary>
public sealed class KernelBirthStage(string Name,string?PerSecond,string?Count,KernelStruct?Event) {
    public string Name { get; }=Name;
    /// <summary>1 秒に生まれる数を持つ、効果の値の名前。</summary>
    public string?PerSecond { get; }=PerSecond;
    /// <summary>置いたとき、または出来事 1 件につき生まれる数を持つ、効果の値の名前。</summary>
    public string?Count { get; }=Count;
    public KernelStruct?Event { get; }=Event;
}

/// <summary>状態を持たない粒の、数と寿命（秒）を持つ効果の値の名前。</summary>
public sealed class KernelLoopStage(string Count,string Life) {
    public string Count { get; }=Count;
    public string Life { get; }=Life;
}

/// <summary>GPU に送る struct。CPU は、この順に語を並べる。</summary>
public sealed class KernelStruct(string TypeName,int Words,ImmutableArray<string>Members) {
    public string TypeName { get; }=TypeName;
    public int Words { get; }=Words;
    /// <summary>送る値の名前。ここにない値は GPU に送らない。</summary>
    public ImmutableArray<string>Members { get; }=Members;
    internal static KernelStruct?Of(KernelType?Type){
        if(Type==null){ return null; }
        return new(Type.SourceName,Type.Words,[..Type.Members.Select(static Member=>Member.SourceName)]);
    }
}

/// <summary>
/// 粒が生まれる効果の、置き場の形。粒の最後の 2 語は、置いた物の番号と、置いた物ごとの通し番号である。
/// 置いた物ごとの値は <c>Given</c> の行にあり、行の先頭は <see cref="RowHeaderWords"/> 語の見出しである。
/// </summary>
public sealed class KernelParticles {
    /// <summary>行の見出し。語 0 が 1 なら置いてある。語 1 が乱数の種、語 2～4 が描画空間での固定点。状態を持たない粒では、語 5 が進んだ刻みの数、語 6 が 1 刻みの秒。</summary>
    public const int RowHeaderWords=8;
    public const int BirthWords=4;
    public const int TicksWord=5;
    public const int StepWord=6;
    /// <summary>描く物 1 つの語の数。どの描き方でも同じ。</summary>
    public const int DrawnWords=12;
    public const string Owner="(owner)";
    public const string Serial="(serial)";
    internal KernelParticles(ImmutableArray<KernelBirthStage>Births,ImmutableArray<KernelStruct>Inputs,int RowWords,int AgeWord,int LifeWord,int OwnerWord,ImmutableArray<bool>SortedDraws,ImmutableArray<KernelDrawing>Drawings,KernelLoopStage?Loop){
        this.Births=Births;
        this.Inputs=Inputs;
        this.RowWords=RowWords;
        this.AgeWord=AgeWord;
        this.LifeWord=LifeWord;
        this.OwnerWord=OwnerWord;
        this.SortedDraws=SortedDraws;
        this.Drawings=Drawings;
        this.Loop=Loop;
    }
    public ImmutableArray<KernelBirthStage>Births { get; }
    /// <summary>行の見出しの後ろに並ぶ、置いた物の値。</summary>
    public ImmutableArray<KernelStruct>Inputs { get; }
    public int RowWords { get; }
    public int AgeWord { get; }
    public int LifeWord { get; }
    public int OwnerWord { get; }
    /// <summary>描く段ごとに、描く前に並べ替えるか。</summary>
    public ImmutableArray<bool>SortedDraws { get; }
    public ImmutableArray<KernelDrawing>Drawings { get; }
    /// <summary>状態を持たない粒なら、数と寿命の決め方。その場合、粒の置き場はない。</summary>
    public KernelLoopStage?Loop { get; }
}
