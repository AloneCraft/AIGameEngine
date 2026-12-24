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

/// <summary>格子 1 つ。目の型ごとに 1 つある。</summary>
internal sealed class KernelGrid(int Number,KernelType Cell,int Count,int Offset) {
    internal int Number { get; }=Number;
    internal KernelType Cell { get; }=Cell;
    internal int Count { get; }=Count;
    internal int Offset { get; }=Offset;
}
