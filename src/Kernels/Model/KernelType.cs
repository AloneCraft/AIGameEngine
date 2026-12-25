using System.Collections.Immutable;

namespace CSharpGameEngine.Kernels;

internal enum KernelKind { Void,Bool,Int,UInt,Float,Vector,Struct }

/// <summary>struct の値 1 つ、またはベクトルの成分 1 つ。</summary>
internal sealed class KernelMember(string Name,string SourceName,KernelType Type) {
    /// <summary>書き出す名前。</summary>
    internal string Name { get; }=Name;
    internal string SourceName { get; }=SourceName;
    internal KernelType Type { get; }=Type;
}

/// <summary>GPU で使える型。</summary>
internal sealed class KernelType {
    internal static readonly KernelType Void=new(KernelKind.Void,"void","void",[]);
    internal static readonly KernelType Bool=new(KernelKind.Bool,"bool","bool",[]);
    internal static readonly KernelType Int=new(KernelKind.Int,"int","int",[]);
    internal static readonly KernelType UInt=new(KernelKind.UInt,"uint","uint",[]);
    internal static readonly KernelType Float=new(KernelKind.Float,"float","float",[]);
    /// <summary>寿命の間に変わる値。GPU では、曲線の表の場所を持つ 1 語になる。</summary>
    internal static readonly KernelType Curve=new(KernelKind.UInt,"uint","CSharpGameEngine.Effects.OverLife",[]);
    internal static readonly KernelType Curve3=new(KernelKind.UInt,"uint","CSharpGameEngine.Effects.OverLife3",[]);
    /// <summary>CPU が集めた語の列。GPU では、<c>Given</c> の中の先頭を持つ 1 語になる。0 は「ない」。</summary>
    internal static readonly KernelType Table=new(KernelKind.UInt,"uint","CSharpGameEngine.Effects.EffectTable",[]);
    internal static readonly KernelType Vector2=Vector(2);
    internal static readonly KernelType Vector3=Vector(3);
    internal static readonly KernelType Vector4=Vector(4);

    internal KernelType(KernelKind Kind,string Name,string SourceName,ImmutableArray<KernelMember>Members){
        this.Kind=Kind;
        this.Name=Name;
        this.SourceName=SourceName;
        this.Members=Members;
        if(!Members.IsEmpty){
            this.Words=Members.Sum(static Member=>Member.Type.Words);
        }else if(Kind!=KernelKind.Void){
            this.Words=1;
        }
    }
    private static KernelType Vector(int Size)=>new(KernelKind.Vector,"Vector"+Size,"System.Numerics.Vector"+Size,
        [.."XYZW".Substring(0,Size).Select(static Letter=>new KernelMember(char.ToLowerInvariant(Letter).ToString(),Letter.ToString(),Float))]);

    internal KernelKind Kind { get; }
    internal string Name { get; }
    internal string SourceName { get; }
    internal ImmutableArray<KernelMember>Members { get; }
    /// <summary>32 ビットの語の数。</summary>
    internal int Words { get; }
    internal bool HasCurve=>this==Curve||this==Curve3||this.Members.Any(static Member=>Member.Type.HasCurve);
    internal bool HasTable=>this==Table||this.Members.Any(static Member=>Member.Type.HasTable);
    internal KernelMember?Find(string SourceName)=>this.Members.FirstOrDefault(Member=>Member.SourceName==SourceName);
}

/// <summary>
/// 立体の格子。小数の値は <c>Data</c> の箱の置き場に、整数の値は <c>Cells</c> に置く。
/// 値 1 つの分をまとめて並べるので、目の番号 I の W 番目の語は <c>始まり*目の上限+I*値の語の数+W</c> にある。
/// </summary>
internal sealed class KernelVolume(KernelType Cell,int Cells,int Boxes,string Size,string Resolution) {
    /// <summary>行の後ろに付ける、箱の記録の語の数。</summary>
    internal const int RowWords=16;
    internal KernelType Cell { get; }=Cell;
    /// <summary>箱 1 つの目の数の上限。</summary>
    internal int Cells { get; }=Cells;
    internal int Boxes { get; }=Boxes;
    /// <summary>箱の大きさと、いちばん長い辺の目の数を持つ、効果の値の名前。</summary>
    internal string Size { get; }=Size;
    internal string Resolution { get; }=Resolution;
    /// <summary>1 刻みに置き場を入れ替える回数。ここにない値は、置き場が 1 つで足りる。</summary>
    internal Dictionary<KernelMember,int>Swaps { get; }=[];

    internal static bool IsSum(KernelMember Member)=>Member.Type.Kind is KernelKind.Int or KernelKind.UInt;
    private int WordsOf(KernelMember Member){
        if(this.Swaps.ContainsKey(Member)){ return Member.Type.Words*2; }
        return Member.Type.Words;
    }
    /// <summary>値の始まり。同じ置き場の、前にある値の語の数。</summary>
    internal int StartOf(KernelMember Member)=>this.Cell.Members.TakeWhile(Item=>Item!=Member).Where(Item=>IsSum(Item)==IsSum(Member)).Sum(this.WordsOf);
    /// <summary>目 1 つの、刻みをまたいで残す語の数。</summary>
    internal int DataWords=>this.Cell.Members.Where(static Member=>!IsSum(Member)).Sum(this.WordsOf);
    /// <summary>目 1 つの、刻みごとに 0 に戻す語の数。</summary>
    internal int SumWords=>this.Cell.Members.Where(IsSum).Sum(static Member=>Member.Type.Words);
}

/// <summary>格子 1 つ。目の型ごとに 1 つある。</summary>
internal sealed class KernelGrid(int Number,KernelType Cell,int Count,int Offset) {
    internal int Number { get; }=Number;
    internal KernelType Cell { get; }=Cell;
    internal int Count { get; }=Count;
    internal int Offset { get; }=Offset;
}
